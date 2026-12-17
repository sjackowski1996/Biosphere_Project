using System;

namespace Biosphere.Sim;

/// <summary>
/// Tier 2 ("Prototypes") rules: landmines, rifles from the Armory, the Infirmary,
/// Cargo Harnesses and the Earth Uplink. Irrigation lives with the farms and the
/// pipes; geothermal power is a plain generator on a vent. All numbers are placeholders.
/// </summary>
public sealed partial class Simulation
{
    // ---- rifles
    public const float SoldierRange = 7f;
    public const float RifleRange = 9f;
    public const float SoldierDamage = 7f, RifleDamage = 12f;

    public static float SoldierRangeOf(Colonist c) => c.Armed ? RifleRange : SoldierRange;
    public static float SoldierDamageOf(Colonist c) => c.Armed ? RifleDamage : SoldierDamage;

    // ---- infirmary
    /// <summary>Colonists below this health go to an infirmary with a free cot.</summary>
    public const float InjuredAt = 70f;
    /// <summary>Extra healing per second in a powered, watered infirmary (a bunk gives 0.3).</summary>
    public const float InfirmaryHeal = 1.7f;

    // ---- cargo harnesses
    public int CarryCapacityOf(Unit u) => u is Mech m ? MechCarryOf(m) : IsResearched(Techs.CargoHarnesses) ? CarryCapacity * 2 : CarryCapacity;
    public int HarvestCarry(Unit u) => u is Mech m ? MechCarryOf(m) : IsResearched(Techs.CargoHarnesses) ? HandCarry * 2 : HandCarry;

    // ---- earth uplink
    public int MaxOpenOffers => IsResearched(Techs.EarthUplink) ? 3 : 2;
    public float OfferDays => EarthRules.OfferDays * (IsResearched(Techs.EarthUplink) ? 1.5f : 1f);

    // ------------------------------------------------------------------ landmines

    /// <summary>Armed mines go off under the first alien that steps on them, then wait to be re-armed by builders.</summary>
    private void UpdateMines()
    {
        if (Aliens.Count == 0) return;
        for (int k = 0, n = Buildings.Count; k < n; k++)
        {
            var b = Buildings[k];
            if (b == null || !b.Operational || !b.Def.IsMine) continue;
            float cx = b.CenterX, cy = b.CenterY;
            bool stepped = false;
            foreach (var a in Aliens)
                if (a.Alive && Dist2(cx, cy, a.X, a.Y) < 0.6f * 0.6f) { stepped = true; break; }
            if (!stepped) continue;
            DetonateMine(b);
        }
    }

    private void DetonateMine(Building b)
    {
        float cx = b.CenterX, cy = b.CenterY, r2 = b.Def.MineRadius * b.Def.MineRadius;
        int hit = 0;
        foreach (var a in Aliens)
        {
            if (!a.Alive || Dist2(cx, cy, a.X, a.Y) > r2) continue;
            // Full damage at the centre, half at the edge.
            float falloff = 1f - 0.5f * MathF.Sqrt(Dist2(cx, cy, a.X, a.Y) / r2);
            DamageAlien(a, b.Def.MineDamage * falloff);
            hit++;
        }
        // A ring of short shots draws the blast until there is a proper effect.
        for (int i = 0; i < 8; i++)
        {
            float ang = i * MathF.Tau / 8f;
            PendingShots.Add(new Shot(cx, cy, cx + MathF.Cos(ang) * b.Def.MineRadius, cy + MathF.Sin(ang) * b.Def.MineRadius, false));
        }
        MinesDetonated++;
        // The mine is spent: it turns back into a construction site, and builders re-arm it with fresh materials.
        b.UnderConstruction = true;
        b.BuildProgress = 0;
        b.Materials.Clear();
        b.Hp = b.Def.MaxHp * 0.25f;
        b.Status = BuildingStatus.WaitingForMaterials;
        BuildingsVersion++;
        BuildingsVisualVersion++;
        _boardTimer = 0;
        if (Time - _lastMineEvent > 20f)
        {
            _lastMineEvent = Time;
            AddEvent(EventLevel.Good, $"A landmine went off under the raid ({hit} hit). Builders will re-arm it.", cx, cy);
        }
    }

    public int MinesDetonated;
    private float _lastMineEvent = -999f;

    // ------------------------------------------------------------------ rifles

    /// <summary>A colonist with no rifle, and a rifle sitting in storage: go and pick it up.</summary>
    private bool TryClaimRifle(Colonist c)
    {
        if (c.Armed || Stock[Res.Rifles] < 1) return false;
        if (((TickCount + c.Id) % 40) != 0) return false; // look now and then, not every tick
        Building best = null;
        float bestD = float.MaxValue;
        foreach (var b in Buildings)
        {
            if (b == null || !b.Operational || !b.Def.IsWarehouse) continue;
            if (Available(b, Res.Rifles) < 1) continue;
            float d = Dist2(c.X, c.Y, b.CenterX, b.CenterY);
            if (d < bestD) { bestD = d; best = b; }
        }
        if (best == null) return false;
        best.Reserved.Add(Res.Rifles, 1);
        c.Job = new Job { Kind = JobKind.Equip, Target = best.Id, Source = best.Id, Res = Res.Rifles, Amount = 1 };
        return true;
    }

    private bool RunEquipJob(Colonist c, Building target)
    {
        var j = c.Job;
        c.State = ColonistState.Hauling;
        c.Activity = $"Picking up a rifle at the {target.Def.Name}";
        if (!MoveTowardBuilding(c, target, 1, JobKey(c, 0))) return true;
        target.Reserved.Add(j.Res, -j.Amount);
        if (target.Store[Res.Rifles] >= 1 - 1e-6)
        {
            target.Store.Add(Res.Rifles, -1);
            c.Armed = true;
        }
        c.Job = null;
        return false;
    }

    public int ArmedColonists
    {
        get
        {
            int n = 0;
            foreach (var c in Colonists) if (c.Alive && c.Armed) n++;
            return n;
        }
    }

    // ------------------------------------------------------------------ saving (version 6)

    private void WritePrototypeState(System.IO.BinaryWriter w)
    {
        w.Write(Run.Biosphere);
        w.Write(MinesDetonated);
        w.Write(_lastMineEvent);
        w.Write(Colonists.Count);
        foreach (var c in Colonists) { w.Write(c.Id); w.Write(c.Armed); w.Write(c.Patient); }
        int n = 0;
        foreach (var b in Buildings) if (b != null && b.Type == BType.Farm) n++;
        w.Write(n);
        foreach (var b in Buildings)
        {
            if (b == null || b.Type != BType.Farm) continue;
            w.Write(b.Id);
            w.Write(b.WaterSum);
        }
    }

    private void ReadPrototypeState(System.IO.BinaryReader r)
    {
        Run.Biosphere = r.ReadInt32();
        MinesDetonated = r.ReadInt32();
        _lastMineEvent = r.ReadSingle();
        int nc = r.ReadInt32();
        for (int i = 0; i < nc; i++)
        {
            int id = r.ReadInt32();
            bool armed = r.ReadBoolean();
            int patient = r.ReadInt32();
            var c = Colonists.Find(x => x.Id == id);
            if (c != null) { c.Armed = armed; c.Patient = patient; }
        }
        int nf = r.ReadInt32();
        for (int i = 0; i < nf; i++)
        {
            var b = GetBuilding(r.ReadInt32());
            float sum = r.ReadSingle();
            if (b != null) b.WaterSum = sum;
        }
    }

    // ------------------------------------------------------------------ infirmary

    public int PatientsOf(Building b)
    {
        int n = 0;
        foreach (var c in Colonists) if (c.Alive && c.Patient == b.Id) n++;
        return n;
    }

    /// <summary>
    /// Hurt colonists take a cot in the nearest infirmary with room and rest there until healed.
    /// They still leave to eat and drink. Returns true when the colonist spent this tick as a patient.
    /// </summary>
    private bool UpdatePatient(Colonist c)
    {
        if (c.Patient >= 0 && GetBuilding(c.Patient) is not { Operational: true, Def.PatientBeds: > 0 }) c.Patient = -1;
        if (c.Patient < 0)
        {
            if (c.Hp >= InjuredAt || ((TickCount + c.Id) % 20) != 0) return false;
            if (c.Job is { Kind: JobKind.Haul, Stage: 1 } or { Kind: JobKind.Eat or JobKind.Drink or JobKind.Equip }) return false;
            Building best = null;
            float bestD = float.MaxValue;
            foreach (var b in Buildings)
            {
                if (b == null || !b.Operational || b.Def.PatientBeds <= 0 || b.Paused) continue;
                if (PatientsOf(b) >= b.Def.PatientBeds) continue;
                float d = Dist2(c.X, c.Y, b.CenterX, b.CenterY);
                if (d < bestD) { bestD = d; best = b; }
            }
            if (best == null) return false;
            c.Patient = best.Id;
        }

        if (c.Hp >= 99.5f) { c.Patient = -1; return false; }
        // Meals and drinks come first; the cot stays theirs.
        if (c.Food < HungryAt || c.Water < HungryAt || c.Job is { Kind: JobKind.Eat or JobKind.Drink }) return false;
        if (c.Job != null) AbortJob(c);

        var inf = GetBuilding(c.Patient);
        if (!MoveTowardBuilding(c, inf, 1, 6000 + inf.Id))
        {
            c.State = ColonistState.Idle;
            c.Activity = "Hurt: heading to the infirmary";
            return true;
        }
        c.State = ColonistState.Sleeping; // resting: slow metabolism, regains rest
        c.Indoors = true;
        float care = InfirmaryCare(inf);
        if (c.Food > 0 && c.Water > 0) c.Hp = Math.Min(100f, c.Hp + InfirmaryHeal * care * Dt);
        c.Rest = Math.Min(1f, c.Rest + RestGainBed * 0.5f * Dt); // with the sleeping rate, as good as a bunk
        c.Activity = care > 0.99f ? $"Recovering in the infirmary ({c.Hp:0}%)" : $"In the infirmary ({c.Hp:0}%), healing slowly: it needs {(inf.Network < 0 || inf.PowerSatisfaction < 0.5f ? "power" : "piped water")}";
        return true;
    }

    /// <summary>How well an infirmary can treat (0..1): power times water.</summary>
    public float InfirmaryCare(Building b)
    {
        float power = b.Network >= 0 ? b.PowerSatisfaction : 0f;
        float water = b.FluidNetwork >= 0 ? (b.WaterWant > 0 ? b.WaterSat : 1f) : 0f;
        return power * water;
    }

    private void InfirmaryTick(Building b)
    {
        int patients = PatientsOf(b);
        BuildingStatus s;
        if (b.Paused) s = BuildingStatus.Idle;
        else if (b.Network < 0 || b.PowerSatisfaction <= 0.01f) s = BuildingStatus.NoPower;
        else if (b.FluidNetwork < 0 || (b.WaterWant > 0 && b.WaterSat < 0.5f)) s = BuildingStatus.MissingInput;
        else if (patients == 0) s = BuildingStatus.Idle;
        else s = b.PowerSatisfaction < 0.99f ? BuildingStatus.LowPower : BuildingStatus.Ok;
        SetStatus(b, s);
    }
}
