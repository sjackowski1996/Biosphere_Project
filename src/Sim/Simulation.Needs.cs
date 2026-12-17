using System;
using System.Collections.Generic;
using System.IO;

namespace Biosphere.Sim;

/// <summary>
/// Day-based colonist needs, in the slow Song of Syx / Manor Lords style.
/// Food: one meal a day at breakfast (one raw item or one prepared meal).
/// Water: two drinks a day, with breakfast and after the shift.
/// Rest: a minimum amount of sleep each night, or the next day is spent Exhausted.
/// Morale is worked out once each morning from how yesterday went.
/// </summary>
public sealed partial class Simulation
{
    // ---- needs tuning (placeholders, see the PR for which ones Sean set)
    public const int DrinksPerDay = 2;
    /// <summary>Morale starts each morning from this and adds yesterday's reasons.</summary>
    public const int MoraleBase = 50;
    public const int MoraleHigh = 70, MoraleLow = 30;
    /// <summary>Best and worst work speed from morale: +15% at 100, -15% at 0.</summary>
    public const float MoraleBestBonus = 0.15f, MoraleWorstPenalty = 0.15f;
    public const float ExhaustedSpeed = 0.75f;
    public const float HungryWork = 0.85f, StarvingWork = 0.7f;
    /// <summary>Health lost per in-game day while Starving (dies about 2 days after starving starts, ~day 4).</summary>
    public const float StarveHpPerDay = 50f;
    /// <summary>Health lost per in-game day while Dehydrated (2+ drinks missed in a row; dies about day 2).</summary>
    public const float ThirstHpPerDay = 100f;
    /// <summary>Sleep on the ground counts half, so it takes the whole night.</summary>
    public const float GroundSleepRate = 0.5f;
    /// <summary>Days counted for the variety bonus, and how many kinds of food it takes.</summary>
    public const int VarietyDays = 7, VarietyKinds = 3;

    public static class MoraleValues
    {
        public const int Prepared = 10, Raw = 0, Hungry = -10, Starving = -25, Grocery = 10, Warehouse = -5, Variety = 10;
        public const int MissedDrink = -10;
        public const int Bed = 5, Ground = -5, Exhausted = -15;
    }

    /// <summary>Seconds of in-bed sleep needed each night: half the night phase. Ground sleep counts half.</summary>
    public float MinSleepSeconds => 0.5f * (1f - Day.NightStart) * Day.DayLengthSeconds;

    /// <summary>One in-game hour in seconds (30 s on a 12-minute day).</summary>
    public float HourSeconds => Day.DayLengthSeconds / 24f;

    public static bool IsHungry(Colonist c) => c.DaysHungry == 1;
    public static bool IsStarving(Colonist c) => c.DaysHungry >= 2;
    public static bool IsDehydrated(Colonist c) => c.MissedDrinks >= 2;

    /// <summary>Drinks a colonist should have had by now: one from dawn, the second from the end of the shift.</summary>
    private int DrinksDue => Day.Phase is DayPhase.Dusk or DayPhase.Night ? 2 : 1;

    private bool WantsMeal(Colonist c) => !c.AteToday;
    private bool WantsDrink(Colonist c) => c.DrinksToday < DrinksDue;

    /// <summary>A brand-new colonist (start of game or a new arrival) has already had breakfast.</summary>
    private void InitNeeds(Colonist c)
    {
        c.AteToday = true;
        c.DrinksToday = Day.Phase is DayPhase.Dusk or DayPhase.Night ? 2 : 1;
        c.MoraleScore = MoraleBase;
        c.MoraleReasons.Clear();
        c.MoraleReasons.Add(new MoraleReason("Just arrived", 0));
        // Arriving at night: count the night as already slept so nobody starts Exhausted.
        if (Day.Phase is DayPhase.Dusk or DayPhase.Night) c.SleepBed = MinSleepSeconds;
        SyncNeedMeters(c);
    }

    /// <summary>Per tick: sleep time, health loss and the 0..1 meters. Nothing drains any more.</summary>
    private void UpdateNeeds(Colonist c)
    {
        if (c.State == ColonistState.Sleeping)
        {
            bool inBed = c.Patient >= 0 || (c.Bed >= 0 && GetBuilding(c.Bed) is { } bed && bed.Operational &&
                         Dist2(c.X, c.Y, bed.CenterX, bed.CenterY) < (bed.W + 1) * (bed.W + 1));
            if (inBed) c.SleepBed += Dt; else c.SleepGround += Dt;
            if (!IsStarving(c) && !IsDehydrated(c)) c.Hp = Math.Min(100, c.Hp + 0.3f * Dt);
        }

        float loss = (IsStarving(c) ? StarveHpPerDay : 0f) + (IsDehydrated(c) ? ThirstHpPerDay : 0f);
        if (loss > 0)
        {
            c.Hp -= loss / Day.DayLengthSeconds * Dt;
            if (c.Hp <= 0) KillColonist(c, IsDehydrated(c) ? "died of thirst" : "starved");
        }
        SyncNeedMeters(c);
    }

    /// <summary>The bars and charts: full when the need is met for now, lower the worse it gets.</summary>
    private void SyncNeedMeters(Colonist c)
    {
        c.Food = c.DaysHungry >= 3 ? 0.05f : IsStarving(c) ? 0.15f : IsHungry(c) ? 0.4f : c.AteToday ? 1f : 0.7f;
        int missed = c.MissedDrinks + Math.Max(0, DrinksDue - c.DrinksToday - c.DrinksCharged);
        c.Water = missed <= 0 ? 1f : missed == 1 ? 0.6f : missed == 2 ? 0.3f : 0.1f;
        c.Rest = c.Exhausted ? 0.25f : 1f;
        c.Morale = c.MoraleScore / 100f;
    }

    /// <summary>Called when a meal is eaten (one item, whatever kind).</summary>
    private void OnAte(Colonist c, Res food, bool atShop)
    {
        c.AteToday = true;
        c.MealToday = food;
        c.MealAtShop = atShop;
        c.DaysHungry = 0;
        c.LastAte[(int)food] = Day.Day;
        SyncNeedMeters(c);
    }

    private void OnDrank(Colonist c)
    {
        c.DrinksToday++;
        c.MissedDrinks = 0;
        SyncNeedMeters(c);
    }

    /// <summary>
    /// Dawn: settle yesterday (meal, drinks, last night's sleep), work out each
    /// colonist's morale with its reasons, then start a fresh day.
    /// </summary>
    private void MorningNeeds()
    {
        int yesterday = Day.Day - 1;
        int hungry = 0, starving = 0, thirsty = 0, tired = 0;
        foreach (var c in Colonists)
        {
            if (!c.Alive) continue;
            var why = c.MoraleReasons;
            why.Clear();

            // Food
            if (c.AteToday && c.MealToday == Res.Count) why.Add(new MoraleReason("Ate before landing", 0));
            else if (c.AteToday)
            {
                bool prepared = ResInfo.IsPrepared(c.MealToday);
                why.Add(prepared ? new MoraleReason($"Prepared meal ({ResInfo.Name(c.MealToday).ToLowerInvariant()})", MoraleValues.Prepared)
                                 : new MoraleReason($"Plain meal ({ResInfo.Name(c.MealToday).ToLowerInvariant()})", MoraleValues.Raw));
                why.Add(c.MealAtShop ? new MoraleReason("Ate at a grocery store", MoraleValues.Grocery)
                                     : new MoraleReason("Ate out of a warehouse", MoraleValues.Warehouse));
            }
            else c.DaysHungry++;
            if (IsHungry(c)) { why.Add(new MoraleReason("Hungry: missed yesterday's meal", MoraleValues.Hungry)); hungry++; }
            else if (IsStarving(c)) { why.Add(new MoraleReason($"Starving: no meal for {c.DaysHungry} days", MoraleValues.Starving)); starving++; }

            int kinds = 0;
            foreach (var r in ResInfo.Edible) if (c.LastAte[(int)r] > yesterday - VarietyDays) kinds++;
            if (kinds >= VarietyKinds) why.Add(new MoraleReason($"Varied diet ({kinds} kinds of food this week)", MoraleValues.Variety));

            // Water (a missed breakfast drink was already counted at dusk)
            int missed = Math.Max(0, DrinksPerDay - c.DrinksToday);
            if (missed > c.DrinksCharged) c.MissedDrinks += missed - c.DrinksCharged;
            if (missed > 0)
            {
                why.Add(new MoraleReason(missed == 1 ? "Missed a drink" : $"Missed {missed} drinks", MoraleValues.MissedDrink * missed));
                thirsty++;
            }

            // Rest (the night that just ended)
            float slept = c.SleepBed + GroundSleepRate * c.SleepGround;
            c.Exhausted = slept < MinSleepSeconds * 0.999f;
            if (c.SleepBed + c.SleepGround > 0)
                why.Add(c.SleepBed >= c.SleepGround ? new MoraleReason("Slept in a bed", MoraleValues.Bed)
                                                     : new MoraleReason("Slept on the ground", MoraleValues.Ground));
            if (c.Exhausted) { why.Add(new MoraleReason("Exhausted: not enough sleep", MoraleValues.Exhausted)); tired++; }

            int score = MoraleBase;
            foreach (var m in why) score += m.Value;
            c.MoraleScore = Math.Clamp(score, 0, 100);

            // New day
            c.AteToday = false;
            c.MealToday = Res.Count;
            c.MealAtShop = false;
            c.DrinksToday = 0;
            c.DrinksCharged = 0;
            c.SleepBed = c.SleepGround = 0;
            SyncNeedMeters(c);
        }
        if (starving > 0) AddEvent(EventLevel.Danger, $"{starving} colonists are starving and losing health. Get food into storage.");
        else if (hungry > 0) AddEvent(EventLevel.Warning, $"{hungry} colonists went without a meal yesterday and are hungry.");
        if (thirsty > 0) AddEvent(EventLevel.Warning, $"{thirsty} colonists missed a drink yesterday.");
        if (tired > 0) AddEvent(EventLevel.Warning, $"{tired} colonists didn't sleep enough and are exhausted today (slower work and walking).");
    }

    /// <summary>Dusk: whoever never got the breakfast drink has now missed it (two missed in a row = Dehydrated).</summary>
    private void DuskNeeds()
    {
        foreach (var c in Colonists)
        {
            if (!c.Alive || c.DrinksToday >= 1 || c.DrinksCharged >= 1) continue;
            c.MissedDrinks++;
            c.DrinksCharged = 1;
            SyncNeedMeters(c);
        }
    }

    /// <summary>Work speed from morale: +15% at 100 (from 70 up), -15% at 0 (from 30 down), normal in between.</summary>
    public static float MoraleFactor(Colonist c)
    {
        int m = c.MoraleScore;
        if (m >= MoraleHigh) return 1f + MoraleBestBonus * (m - MoraleHigh) / (100f - MoraleHigh);
        if (m < MoraleLow) return 1f - MoraleWorstPenalty * (MoraleLow - m) / (float)MoraleLow;
        return 1f;
    }

    /// <summary>Work speed from hunger: Hungry and Starving colonists work slower.</summary>
    public static float HungerFactor(Colonist c) => IsStarving(c) ? StarvingWork : IsHungry(c) ? HungryWork : 1f;

    /// <summary>Colonists below 30 morale refuse to be drafted.</summary>
    public static bool RefusesDraft(Colonist c) => c.MoraleScore < MoraleLow;

    /// <summary>Short status words for the colonist panel.</summary>
    public string NeedsStatus(Colonist c)
    {
        var parts = new List<string>();
        if (IsStarving(c)) parts.Add("Starving");
        else if (IsHungry(c)) parts.Add("Hungry");
        if (IsDehydrated(c)) parts.Add("Dehydrated");
        parts.Add(c.Exhausted ? "Exhausted" : "Well rested");
        return string.Join(" · ", parts);
    }

    // ------------------------------------------------------------------ stock in days

    /// <summary>Food in storage that colonists are allowed to eat.</summary>
    public double EdibleInStock
    {
        get
        {
            double t = 0;
            foreach (var r in ResInfo.Edible) if (!IsForbidden(r)) t += Stock[r] + InBinsShops(r);
            return t;
        }
    }

    private double InBinsShops(Res r)
    {
        double t = 0;
        foreach (var b in Buildings) if (b != null && b.Operational && b.Def.IsShop) t += b.Store[r];
        return t;
    }

    /// <summary>Water colonists can drink: tanks plus wells and drink stations.</summary>
    public double DrinkableWater
    {
        get
        {
            double t = Stock[Res.Water];
            // Wells and drink stations (the lander is a warehouse, so it is already in the stock).
            foreach (var b in Buildings)
                if (b != null && b.Operational && b.Def.DrinkSource && !b.Def.IsWarehouse && !b.Def.IsWaterTank) t += b.Store[Res.Water];
            return t;
        }
    }

    /// <summary>Days the stored food lasts at one meal per colonist per day.</summary>
    public double DaysOfFood => Population > 0 ? EdibleInStock / Population : 0;
    /// <summary>Days the stored water lasts at two drinks per colonist per day.</summary>
    public double DaysOfWater => Population > 0 ? (IsForbidden(Res.Water) ? 0 : DrinkableWater) / (Population * (double)DrinksPerDay) : 0;

    // ------------------------------------------------------------------ save (version 8)

    private void WriteNeedsState(BinaryWriter w)
    {
        w.Write(Colonists.Count);
        foreach (var c in Colonists)
        {
            w.Write(c.Id);
            w.Write(c.MoraleScore);
            w.Write(c.AteToday);
            w.Write((int)c.MealToday);
            w.Write(c.MealAtShop);
            w.Write(c.DrinksToday);
            w.Write(c.DaysHungry);
            w.Write(c.MissedDrinks);
            w.Write(c.DrinksCharged);
            w.Write(c.SleepBed);
            w.Write(c.SleepGround);
            w.Write(c.Exhausted);
            w.Write(ResInfo.Edible.Length);
            foreach (var r in ResInfo.Edible) { w.Write((int)r); w.Write(c.LastAte[(int)r]); }
            w.Write(c.MoraleReasons.Count);
            foreach (var m in c.MoraleReasons) { w.Write(m.Text); w.Write(m.Value); }
        }
        int nb = 0;
        foreach (var b in Buildings) if (b != null && (b.CrewCount > 0 || b.FedGrain > 0)) nb++;
        w.Write(nb);
        foreach (var b in Buildings)
            if (b != null && (b.CrewCount > 0 || b.FedGrain > 0)) { w.Write(b.Id); w.Write(b.CrewCount); w.Write(b.CrewSum); w.Write(b.FedGrain); }
    }

    private void ReadNeedsState(BinaryReader r)
    {
        var byId = new Dictionary<int, Colonist>();
        foreach (var c in Colonists) byId[c.Id] = c;
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            byId.TryGetValue(r.ReadInt32(), out var c);
            c ??= new Colonist(); // unknown id: read into a throwaway
            c.MoraleScore = r.ReadInt32();
            c.AteToday = r.ReadBoolean();
            c.MealToday = (Res)r.ReadInt32();
            c.MealAtShop = r.ReadBoolean();
            c.DrinksToday = r.ReadInt32();
            c.DaysHungry = r.ReadInt32();
            c.MissedDrinks = r.ReadInt32();
            c.DrinksCharged = r.ReadInt32();
            c.SleepBed = r.ReadSingle();
            c.SleepGround = r.ReadSingle();
            c.Exhausted = r.ReadBoolean();
            int kinds = r.ReadInt32();
            for (int k = 0; k < kinds; k++)
            {
                int res = r.ReadInt32(), day = r.ReadInt32();
                if (res >= 0 && res < c.LastAte.Length) c.LastAte[res] = day;
            }
            int reasons = r.ReadInt32();
            c.MoraleReasons.Clear();
            for (int k = 0; k < reasons; k++) c.MoraleReasons.Add(new MoraleReason(r.ReadString(), r.ReadInt32()));
        }
        int nb = r.ReadInt32();
        for (int i = 0; i < nb; i++)
        {
            var b = GetBuilding(r.ReadInt32());
            int count = r.ReadInt32();
            float sum = r.ReadSingle(), fed = r.ReadSingle();
            if (b != null) { b.CrewCount = count; b.CrewSum = sum; b.FedGrain = fed; }
        }
    }

    /// <summary>
    /// Saves from before the needs rework: start everyone on today's meal and drinks
    /// as if they'd been looked after, keeping their old morale and health.
    /// </summary>
    private void UpgradeVersion7Needs()
    {
        foreach (var c in Colonists)
        {
            if (!c.Alive) continue;
            c.MoraleScore = Math.Clamp((int)MathF.Round(c.Morale * 100f), 0, 100);
            c.AteToday = true;
            c.MealToday = Res.Food;
            c.DrinksToday = DrinksDue;
            c.DaysHungry = 0;
            c.MissedDrinks = 0;
            c.DrinksCharged = 0;
            c.Exhausted = false;
            c.SleepBed = Day.Phase is DayPhase.Dusk or DayPhase.Night ? MinSleepSeconds : 0f;
            c.SleepGround = 0;
            c.MoraleReasons.Clear();
            c.MoraleReasons.Add(new MoraleReason("Carried over from an older save", c.MoraleScore - MoraleBase));
            SyncNeedMeters(c);
        }
    }
}
