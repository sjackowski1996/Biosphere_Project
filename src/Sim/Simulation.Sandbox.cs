using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

/// <summary>
/// Developer sandbox helpers for playtesting. The game only offers these when it
/// runs from the Godot editor (see UI/SandboxPanel.cs); nothing here is saved,
/// so a save made in sandbox keeps whatever was built but not the free build switch.
/// </summary>
public sealed partial class Simulation
{
    /// <summary>
    /// Sandbox free build: placing ignores research, construction sites and upgrades
    /// finish at once without materials, and ordered repairs heal at once.
    /// </summary>
    public bool FreeBuild;

    /// <summary>A raid size the sandbox asked for, used at the next nightfall instead of the planned size.</summary>
    private int _sandboxRaid;

    /// <summary>
    /// Finishes every started construction site, pending upgrade and ordered repair.
    /// Plans stay plans until a Start Job order. Called every tick while free build
    /// is on, and every frame by the game screen so it also works while paused.
    /// </summary>
    public int SandboxFinishSites()
    {
        int n = 0;
        foreach (var b in Buildings)
        {
            if (b == null || !b.Alive || b.Planned) continue;
            if (b.UnderConstruction)
            {
                ReleaseWorkOn(b);
                FinishConstruction(b);
                n++;
            }
            else if (b.UpgradePending)
            {
                ReleaseWorkOn(b);
                FinishUpgrade(b);
                n++;
            }
            else if (b.RepairOrdered && (b.Repairing || b.Hp < b.Def.MaxHp))
            {
                ReleaseWorkOn(b);
                b.Repairing = false;
                b.RepairOrdered = false;
                b.Hp = b.Def.MaxHp;
                b.Materials.Clear();
                n++;
            }
        }
        if (n > 0) { BuildingsVisualVersion++; _boardTimer = 0; }
        return n;
    }

    /// <summary>Cancels deliveries and work aimed at a building the sandbox just finished.</summary>
    private void ReleaseWorkOn(Building b)
    {
        foreach (var c in Colonists)
            if (c.Job != null && (c.Job.Target == b.Id || c.Job.Source == b.Id)) AbortJob(c);
        foreach (var m in Mechs)
            if (m.Job != null && (m.Job.Target == b.Id || m.Job.Source == b.Id)) AbortJob(m);
    }

    /// <summary>Marks every tech in every tier as researched, stubs included, so every building and upgrade opens.</summary>
    public int SandboxUnlockAllResearch()
    {
        int n = 0;
        foreach (var t in Techs.All)
            if (!_researched.Contains(t.Id)) { GrantTech(t.Id); n++; }
        _techProgress.Clear();
        if (CurrentResearch != null) SetResearch(null);
        if (n > 0) AddEvent(EventLevel.Good, $"Sandbox: {n} techs unlocked.");
        return n;
    }

    /// <summary>
    /// Tops up every warehouse with every item it accepts (respecting its per-item
    /// limits) and fills every water tank. Returns how many items were added.
    /// </summary>
    public long SandboxFillWarehouses()
    {
        long added = 0;
        foreach (var b in Buildings)
        {
            if (b == null || !b.Operational) continue;
            if (b.Def.IsWaterTank)
            {
                double room = b.Capacity - b.Store[Res.Water];
                if (room > 0) { b.Store.Add(Res.Water, room); added += (long)room; }
                continue;
            }
            if (!b.Def.IsWarehouse || b.Def.TakeOnly) continue;
            // A warehouse with nothing allocated gets every item, evenly.
            if (AllocatedSpace(b) == 0)
            {
                var all = new List<Res>();
                for (int r = 0; r < (int)Res.Count; r++) if (r != (int)Res.Water) all.Add((Res)r);
                AllocateEvenly(b, all);
            }
            // Share the space out evenly so one item doesn't take the whole warehouse.
            int kinds = 0;
            for (int r = 0; r < (int)Res.Count; r++)
                if (r != (int)Res.Water && SpaceFor(b, (Res)r) > 0) kinds++;
            if (kinds == 0) continue;
            int share = Math.Max(1, FreeSpace(b) / kinds);
            for (int r = 0; r < (int)Res.Count; r++)
            {
                if (r == (int)Res.Water) continue;
                int put = Math.Min(share, SpaceFor(b, (Res)r));
                if (put <= 0) continue;
                b.Store.Add((Res)r, put);
                added += put;
            }
        }
        _boardTimer = 0;
        UpdateStock();
        if (added > 0) AddEvent(EventLevel.Good, $"Sandbox: added {added:N0} items to storage.");
        return added;
    }

    /// <summary>Jumps the clock to late dusk so the dusk warning fires and night falls a moment later.</summary>
    public void SandboxSkipToNight()
    {
        if (Day.Phase == DayPhase.Night) return;
        Day.TimeOfDay = Day.Phase == DayPhase.Dusk ? Math.Max(Day.TimeOfDay, Day.NightStart - 0.003f) : Day.NightStart - 0.003f;
    }

    /// <summary>At night, jumps the clock to just before dawn; dawn comes a moment later and the shield seals.</summary>
    public void SandboxSkipToDawn()
    {
        if (Day.Phase == DayPhase.Night) Day.TimeOfDay = Math.Max(Day.TimeOfDay, 0.997f);
    }

    /// <summary>
    /// Sends a raid of this size: at once if it is already night, otherwise the
    /// clock jumps to late dusk and the raid comes at nightfall.
    /// </summary>
    public void SandboxRaid(int size)
    {
        size = Math.Clamp(size, 1, 500);
        if (Day.Phase == DayPhase.Night)
        {
            int left = RaidLeftToSpawn;
            SpawnRaid(size + left);
            // Everything still waiting plus the new aliens comes out now.
            UpdateRaidWaves();
            return;
        }
        _sandboxRaid = size;
        SandboxSkipToNight();
    }

    /// <summary>Replaces tonight's planned raid with one the sandbox asked for.</summary>
    private void ApplySandboxRaid()
    {
        if (_sandboxRaid <= 0) return;
        NextRaidSize = _sandboxRaid;
        _sandboxRaid = 0;
    }
}
