using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

/// <summary>One resource line of a quota or an offer.</summary>
public sealed class ShipLine
{
    public Res Res;
    public int Amount;
    public int Shipped;
    public int Left => Math.Max(0, Amount - Shipped);
}

public enum QuotaReward
{
    /// <summary>Not picked yet: a supply crate is sent if the quota is met before the player picks.</summary>
    None,
    Colonists,
    Supplies,
}

/// <summary>A quota from the Earth director: ship these before the deadline.</summary>
public sealed class Quota
{
    public int Number;
    public readonly List<ShipLine> Lines = new();
    public float IssuedTime, DueTime;
    /// <summary>The payout the player picked when the quota arrived.</summary>
    public QuotaReward Reward;
    /// <summary>What each payout would be (set when the quota arrives, from its number and Earth standing then).</summary>
    public int RewardColonists;
    public readonly Inventory RewardSupplies = new();
    public bool Done => Lines.TrueForAll(l => l.Left == 0);

    public float Share
    {
        get
        {
            float s = 0;
            foreach (var l in Lines) s += Math.Min(1f, l.Shipped / (float)Math.Max(1, l.Amount));
            return Lines.Count == 0 ? 1f : s / Lines.Count;
        }
    }
}

public enum OfferReward
{
    Items,
    Colonists,
}

/// <summary>A limited-time special offer: ship this, get that.</summary>
public sealed class SpecialOffer
{
    public int Id;
    public string Title;
    public string Pitch;
    public readonly List<ShipLine> Lines = new();
    public OfferReward RewardKind;
    public readonly List<Cost> RewardItems = new();
    public int RewardColonists;
    public float ExpiresTime;
    public bool Accepted;
    public bool Done => Lines.TrueForAll(l => l.Left == 0);

    public string RewardText()
    {
        if (RewardKind == OfferReward.Colonists) return $"{RewardColonists} new colonists";
        var parts = new List<string>();
        foreach (var c in RewardItems) parts.Add($"{c.Amount} {ResInfo.Name(c.Res).ToLowerInvariant()}");
        return string.Join(", ", parts);
    }
}

/// <summary>Earth director numbers. All placeholders.</summary>
public static class EarthRules
{
    public const string Director = "Director Hale";
    public const float StartReputation = 60f;
    public const float QuotaDays = 3f;           // time to fill each quota (dawn to dawn)
    public const float FirstQuotaDays = 3f;
    public const int FirstQuotaDay = 2;          // day 1 has no quota; the first arrives at dawn on day 2
    // Quotas arrive at dawn: the next one comes the first dawn after the last was met or missed.
    // Payout choice. Colonists: 3, 4 when Favored, 2 when Strained or worse, +1 from quota 6 on.
    public const int RewardColonists = 3;
    public const int RewardColonistsLateBonusFrom = 6;
    public const float QuotaGrowth = 0.3f;       // each quota is 30% bigger than the first
    public const float MetReputation = 8f;
    public const float EarlyBonus = 4f;          // finished with more than half the time left
    public const float MissedReputation = 16f;   // lost for a quota with nothing shipped (scaled by what's missing)
    public const float SurplusPerRep = 50f;      // extra items shipped per reputation point
    public const float OfferReputation = 3f;
    public const float AidSuspendedBelow = 25f;  // no supply drops or offers
    public const float PunishBelow = 15f;        // a missed quota cuts shield power for a night
    public const int PadCapacity = 200;
    public const float PadCooldown = 90f;        // seconds before the pad can launch again
    public const float OfferDays = 1f;

    public static string Standing(float rep) => rep switch
    {
        >= 80 => "Favored",
        >= 60 => "Friendly",
        >= 40 => "Neutral",
        >= 20 => "Strained",
        _ => "Hostile",
    };
}

/// <summary>
/// Earth: the director sets quotas, the launch pad ships cargo, reputation
/// rises and falls. Good standing brings supply drops and special offers; bad
/// standing suspends aid and can cut the Earth-powered shield for a night.
/// </summary>
public sealed partial class Simulation
{
    public float Reputation { get; private set; } = EarthRules.StartReputation;
    public Quota CurrentQuota { get; private set; }
    public readonly List<SpecialOffer> Offers = new();
    public int QuotasMet, QuotasMissed;
    /// <summary>Earth cut shield power tonight: the whole dome edge is open, not just the weak spots.</summary>
    public bool ShieldDown { get; private set; }
    /// <summary>A shutoff is scheduled for the coming night.</summary>
    public bool ShutoffScheduled { get; private set; }
    private float _nextQuotaTime = -1;
    private int _nextOfferId;

    public bool AidSuspended => Reputation < EarthRules.AidSuspendedBelow;
    public string Standing => EarthRules.Standing(Reputation);

    private void SetupEarth()
    {
        _nextQuotaTime = -1;
        AddEvent(EventLevel.Info, $"Earth: \"{EarthRules.Director} here. Welcome to the contract. Settle in today; your first quota arrives at dawn tomorrow.\" Press K for the Earth panel.");
    }

    /// <summary>Issues the next quota right now (tests and dev flags).</summary>
    public void DebugIssueQuota() { if (CurrentQuota == null) IssueQuota(QuotasMet + QuotasMissed == 0 ? EarthRules.FirstQuotaDays : EarthRules.QuotaDays); }

    /// <summary>Picks the payout for the current quota. It can be changed until the quota is met.</summary>
    public void ChooseQuotaReward(QuotaReward reward)
    {
        if (CurrentQuota == null || reward == QuotaReward.None) return;
        CurrentQuota.Reward = reward;
    }

    /// <summary>Sets what each payout of a quota would be, from its number and Earth's standing now.</summary>
    private void SetQuotaRewards(Quota q)
    {
        int n = q.Number;
        int col = EarthRules.RewardColonists;
        if (Reputation >= 80) col++;
        else if (Reputation < 40) col--;
        if (n >= EarthRules.RewardColonistsLateBonusFrom) col++;
        q.RewardColonists = Math.Max(1, col);
        // About 150 items for the first quota at Friendly; +25% per quota, and up to +20% (or -20%) for standing.
        float s = (1f + 0.25f * (n - 1)) * (0.7f + Reputation / 200f);
        var inv = q.RewardSupplies;
        inv.Clear();
        inv.Add(Res.Food, (int)(20 * s));
        inv.Add(Res.Stone, (int)(40 * s));
        inv.Add(Res.Resin, (int)(30 * s));
        inv.Add(Res.RefIron, (int)(35 * s));
        inv.Add(Res.RefCopper, (int)(25 * s));
        if (n >= 2) inv.Add(Res.Blueprints, 5);
    }

    public static string RewardSuppliesText(Quota q) => InvText(q.RewardSupplies);

    /// <summary>Sets reputation directly (tests and dev flags).</summary>
    public void DebugSetReputation(float value) => Reputation = Math.Clamp(value, 0f, 100f);

    private void ChangeReputation(float delta)
    {
        float before = Reputation;
        Reputation = Math.Clamp(Reputation + delta, 0f, 100f);
        string a = EarthRules.Standing(before), b = EarthRules.Standing(Reputation);
        if (a != b)
            AddEvent(delta > 0 ? EventLevel.Good : EventLevel.Warning, $"Earth standing: {a} -> {b}.");
        if (before >= EarthRules.AidSuspendedBelow && Reputation < EarthRules.AidSuspendedBelow)
            AddEvent(EventLevel.Danger, $"Earth: \"Aid is suspended until you show results.\" No supply drops or special offers.");
        else if (before < EarthRules.AidSuspendedBelow && Reputation >= EarthRules.AidSuspendedBelow)
            AddEvent(EventLevel.Good, "Earth: \"Aid restored. Keep it up.\"");
    }

    private float DayLen => Day.DayLengthSeconds;

    // ------------------------------------------------------------------ quotas

    private void IssueQuota(float days)
    {
        int n = QuotasMet + QuotasMissed + 1;
        var q = new Quota { Number = n, IssuedTime = Time, DueTime = Time + days * DayLen };
        float scale = 1f + EarthRules.QuotaGrowth * (n - 1);
        // What Earth asks for moves up the production chain as the contract goes on.
        var pool = new List<(Res res, int amount)>
        {
            (Res.Stone, 60), (Res.Iron, 40), (Res.Copper, 30), (Res.Resin, 30),
        };
        if (n >= 2) { pool.Add((Res.RefIron, 20)); pool.Add((Res.RefCopper, 15)); }
        if (n >= 3) pool.Add((Res.RefStone, 25));
        if (n >= 4) { pool.Add((Res.Xeno, 15)); pool.Add((Res.AlienRemains, 10)); }
        if (n >= 6) pool.Add((Res.RefXeno, 6));
        int lines = n == 1 ? 2 : n < 5 ? 2 + (n % 2) : 3;
        for (int k = 0; k < lines && pool.Count > 0; k++)
        {
            // Later quotas lean on the newest items in the pool.
            int pick = n >= 2 && k == 0 ? pool.Count - 1 - _rng.Range(0, Math.Min(3, pool.Count)) : _rng.Range(0, pool.Count);
            var (res, amount) = pool[pick];
            pool.RemoveAt(pick);
            q.Lines.Add(new ShipLine { Res = res, Amount = Math.Max(5, (int)(MathF.Round(amount * scale / 5f) * 5)) });
        }
        SetQuotaRewards(q);
        CurrentQuota = q;
        _nextQuotaTime = -1;
        AddEvent(EventLevel.Warning, $"Earth: quota #{n} is in: {LinesText(q.Lines)} within {days:0.#} days. Pick your payout in the Earth panel (K): {q.RewardColonists} colonists or a supply crate.");
        _boardTimer = 0;
    }

    public static string LinesText(IEnumerable<ShipLine> lines)
    {
        var parts = new List<string>();
        foreach (var l in lines) parts.Add($"{l.Amount} {ResInfo.Name(l.Res).ToLowerInvariant()}");
        return string.Join(", ", parts);
    }

    private void UpdateEarth()
    {
        var q = CurrentQuota;
        if (q != null && !q.Done && Time >= q.DueTime) MissQuota(q);

        for (int i = Offers.Count - 1; i >= 0; i--)
        {
            var o = Offers[i];
            if (Time < o.ExpiresTime) continue;
            Offers.RemoveAt(i);
            if (o.Accepted)
            {
                ChangeReputation(-EarthRules.OfferReputation);
                AddEvent(EventLevel.Warning, $"Earth: the \"{o.Title}\" offer ran out before you shipped it.");
            }
            _boardTimer = 0;
        }
    }

    private void MeetQuota(Quota q)
    {
        float delta = EarthRules.MetReputation;
        bool early = Time < q.IssuedTime + (q.DueTime - q.IssuedTime) * 0.5f;
        if (early) delta += EarthRules.EarlyBonus;
        ChangeReputation(delta);
        QuotasMet++;
        AddEvent(EventLevel.Good, $"Earth: \"Quota #{q.Number} received{(early ? ", and early" : "")}. Good work.\" Reputation +{delta:0}.");
        DeliverQuotaReward(q);
        CurrentQuota = null;
        _nextQuotaTime = -1;
        AddEvent(EventLevel.Info, "Earth: the next quota arrives at dawn.");
        _boardTimer = 0;
    }

    private void MissQuota(Quota q)
    {
        float share = q.Share;
        float delta = -EarthRules.MissedReputation * (1f - share);
        ChangeReputation(delta);
        QuotasMissed++;
        AddEvent(EventLevel.Danger, $"Earth: \"Quota #{q.Number} is overdue. You shipped {share * 100:0}% of it.\" Reputation {delta:0}.");
        if (Reputation < EarthRules.PunishBelow && !ShutoffScheduled && !ShieldDown)
        {
            ShutoffScheduled = true;
            AddEvent(EventLevel.Danger, $"Earth: \"{EarthRules.Director} has authorised a power cut. Your shield goes dark tonight.\" The whole dome edge will be open.");
        }
        // Partial shipments don't carry over: the next quota starts fresh at dawn.
        CurrentQuota = null;
        _nextQuotaTime = -1;
        _boardTimer = 0;
    }

    /// <summary>Reward for a quota: the payout the player picked lands at the launch pad (or the lander).</summary>
    private void DeliverQuotaReward(Quota q)
    {
        if (AidSuspended)
        {
            AddEvent(EventLevel.Warning, "Earth: no payout while aid is suspended.");
            return;
        }
        // Payouts arrive at the lander.
        var at = Lander is { Alive: true } ? Lander : LaunchPad;
        float x = at?.CenterX ?? Map.CenterX, y = at?.CenterY ?? Map.CenterY;
        if (q.Reward == QuotaReward.Colonists)
        {
            for (int i = 0; i < q.RewardColonists; i++)
                SpawnColonist(x + _rng.Range(-1.5f, 1.5f), y + (at?.H ?? 2) * 0.5f + 1f);
            AddEvent(EventLevel.Good, $"Quota payout: {q.RewardColonists} new colonists stepped off the drop pod.", x, y);
            return;
        }
        var drop = new Inventory();
        drop.AddAll(q.RewardSupplies);
        var text = InvText(drop);
        LandDropPod(drop, x, y);
        AddEvent(EventLevel.Good, (q.Reward == QuotaReward.None ? "No payout picked, so Earth sent supplies. " : "") +
            $"Supply drop landed at the {(at?.Def.Name ?? "colony").ToLowerInvariant()}: {text}. Take it from there.", x, y);
    }

    private static string InvText(Inventory inv)
    {
        var parts = new List<string>();
        for (int i = 0; i < (int)Res.Count; i++)
        {
            int n = inv.Whole((Res)i);
            if (n > 0) parts.Add($"{n} {ResInfo.Name((Res)i).ToLowerInvariant()}");
        }
        return string.Join(", ", parts);
    }

    // ------------------------------------------------------------------ dusk/dawn hooks

    private void EarthOnDusk()
    {
        if (ShutoffScheduled)
            AddEvent(EventLevel.Danger, "Earth has cut shield power for tonight. Aliens can come through anywhere on the dome edge.");
    }

    private void EarthOnNight()
    {
        if (!ShutoffScheduled) return;
        ShutoffScheduled = false;
        ShieldDown = true;
    }

    private void EarthOnDawn()
    {
        // Quotas run dawn to dawn: settle an overdue one, then the next arrives.
        if (CurrentQuota is { } due && !due.Done && Time >= due.DueTime - DayLen * 0.05f) MissQuota(due);
        if (CurrentQuota == null && Day.Day >= EarthRules.FirstQuotaDay)
            IssueQuota(QuotasMet + QuotasMissed == 0 ? EarthRules.FirstQuotaDays : EarthRules.QuotaDays);
        if (ShieldDown)
        {
            ShieldDown = false;
            AddEvent(EventLevel.Info, "Earth restored shield power.");
        }
        MaybeMakeOffer();
    }

    // ------------------------------------------------------------------ special offers

    private void MaybeMakeOffer()
    {
        if (AidSuspended || Offers.Count >= MaxOpenOffers || Day.Day < 2) return;
        // Better standing, more offers.
        float chance = 0.25f + Reputation / 200f;
        if (_rng.NextFloat() > chance) return;
        Offers.Add(MakeOffer(_rng.Range(0, 4)));
    }

    /// <summary>Builds one of the offer templates (placeholders).</summary>
    public SpecialOffer MakeOffer(int kind)
    {
        var o = new SpecialOffer { Id = _nextOfferId++, ExpiresTime = Time + OfferDays * DayLen };
        switch (kind)
        {
            case 0:
                o.Title = "Colonist transfer";
                o.Pitch = "A transport has spare berths. Pay for the fuel and they're yours.";
                o.Lines.Add(new ShipLine { Res = Res.RefIron, Amount = 40 });
                o.RewardKind = OfferReward.Colonists;
                o.RewardColonists = 3;
                break;
            case 1:
                o.Title = "Bulk trade";
                o.Pitch = "Earth needs raw stone and resin in a hurry. We'll pay in refined copper.";
                o.Lines.Add(new ShipLine { Res = Res.Stone, Amount = 80 });
                o.Lines.Add(new ShipLine { Res = Res.Resin, Amount = 30 });
                o.RewardItems.Add(new Cost(Res.RefCopper, 30));
                break;
            case 2:
                o.Title = "Emergency rations";
                o.Pitch = "A relief ship has rations to spare, if you cover the copper.";
                o.Lines.Add(new ShipLine { Res = Res.Copper, Amount = 30 });
                o.RewardItems.Add(new Cost(Res.Food, 30));
                break;
            default:
                o.Title = "Research grant";
                o.Pitch = "The institute wants refined stone samples. They'll send blueprints back.";
                o.Lines.Add(new ShipLine { Res = Res.RefStone, Amount = 40 });
                o.RewardItems.Add(new Cost(Res.Blueprints, 12));
                break;
        }
        AddEvent(EventLevel.Info, $"Earth special offer: {o.Title}. Ship {LinesText(o.Lines)} within {OfferDays:0.#} day{(OfferDays > 1 ? "s" : "")} for {o.RewardText()}. Accept it in the Earth panel (K).");
        return o;
    }

    public void AcceptOffer(SpecialOffer o, bool accept)
    {
        if (o == null || !Offers.Contains(o) || o.Accepted == accept) return;
        o.Accepted = accept;
        _boardTimer = 0;
    }

    public void DeclineOffer(SpecialOffer o)
    {
        if (o == null) return;
        Offers.Remove(o);
        _boardTimer = 0;
    }

    private void CompleteOffer(SpecialOffer o)
    {
        Offers.Remove(o);
        ChangeReputation(EarthRules.OfferReputation);
        // Payouts arrive at the lander.
        var at = Lander is { Alive: true } ? Lander : LaunchPad;
        float x = at?.CenterX ?? Map.CenterX, y = at?.CenterY ?? Map.CenterY;
        if (o.RewardKind == OfferReward.Colonists)
        {
            for (int i = 0; i < o.RewardColonists; i++)
                SpawnColonist(x + _rng.Range(-1.5f, 1.5f), y + (at?.H ?? 2) * 0.5f + 1f);
            AddEvent(EventLevel.Good, $"Earth delivered: {o.RewardColonists} new colonists stepped off the drop pod.", x, y);
        }
        else
        {
            var inv = new Inventory();
            foreach (var c in o.RewardItems) inv.Add(c.Res, c.Amount);
            LandDropPod(inv, x, y);
            AddEvent(EventLevel.Good, $"Earth delivered: {o.RewardText()} ({o.Title}).", x, y);
        }
    }

    // ------------------------------------------------------------------ launch pad

    public Building LaunchPad
    {
        get
        {
            foreach (var b in Buildings) if (b != null && b.Operational && b.Def.IsPad) return b;
            return null;
        }
    }

    /// <summary>What still has to be shipped, quota first, then accepted offers.</summary>
    public Inventory ShippingNeeds()
    {
        var need = new Inventory();
        if (CurrentQuota != null) foreach (var l in CurrentQuota.Lines) need.Add(l.Res, l.Left);
        foreach (var o in Offers)
            if (o.Accepted) foreach (var l in o.Lines) need.Add(l.Res, l.Left);
        return need;
    }

    /// <summary>Cargo the pads should load: what's still needed minus what's already loaded on any pad.</summary>
    private IEnumerable<Cost> PadInputTargets(Building pad)
    {
        var need = ShippingNeeds();
        foreach (var b in Buildings)
            if (b != null && b.Operational && b.Def.IsPad && b != pad)
                for (int r = 0; r < (int)Res.Count; r++) need[(Res)r] -= b.Input[(Res)r] + b.InputIncoming[(Res)r];
        int room = EarthRules.PadCapacity;
        for (int r = 0; r < (int)Res.Count && room > 0; r++)
        {
            int n = (int)Math.Floor(need[(Res)r] + 1e-6);
            if (n <= 0) continue;
            n = Math.Min(n, room);
            room -= n;
            yield return new Cost((Res)r, n);
        }
    }

    public bool CanLaunch(Building pad, out string reason)
    {
        reason = null;
        if (pad == null || !pad.Operational) { reason = "No launch pad"; return false; }
        if (pad.Paused) { reason = "Holding cargo: press Resume loading first"; return false; }
        if (pad.Cooldown > 0) { reason = $"Refuelling: {pad.Cooldown:0} s"; return false; }
        if (pad.Input.Total() < 1 - 1e-6) { reason = "No cargo loaded"; return false; }
        return true;
    }

    /// <summary>Launches everything loaded on the pad. Quota lines are filled first, then accepted offers.</summary>
    public bool Launch(Building pad)
    {
        if (!CanLaunch(pad, out _)) return false;
        // Haulers on their way to this pad drop their loads elsewhere.
        foreach (var c in Colonists)
            if (c.Job != null && c.Job.Target == pad.Id && c.Job.Slot == Slot.Input) AbortJob(c);
        foreach (var m in Mechs)
            if (m.Alive && m.Job != null && m.Job.Target == pad.Id && m.Job.Slot == Slot.Input) AbortJob(m);
        var cargo = new Inventory();
        cargo.AddAll(pad.Input);
        pad.Input.Clear();
        double total = cargo.Total();
        pad.Cooldown = EarthRules.PadCooldown;

        void Fill(List<ShipLine> lines)
        {
            foreach (var l in lines)
            {
                int n = (int)Math.Min(l.Left, Math.Floor(cargo[l.Res] + 1e-6));
                if (n <= 0) continue;
                l.Shipped += n;
                cargo[l.Res] -= n;
            }
        }
        var q = CurrentQuota;
        if (q != null) Fill(q.Lines);
        foreach (var o in Offers) if (o.Accepted) Fill(o.Lines);
        double surplus = cargo.Total();
        AddEvent(EventLevel.Good, $"Cargo rocket away: {total:0} items for Earth.", pad.CenterX, pad.CenterY);
        if (surplus >= 1) ChangeReputation((float)(surplus / EarthRules.SurplusPerRep));

        if (q != null && q.Done) MeetQuota(q);
        foreach (var o in Offers.ToArray()) if (o.Accepted && o.Done) CompleteOffer(o);
        BuildingsVisualVersion++;
        _boardTimer = 0;
        return true;
    }

    /// <summary>
    /// Pad: counts down its refuel timer. Auto-launch fires once the quota is fully loaded
    /// (accepted offers ride along with whatever of them is loaded), everything is loaded, or it's full.
    /// Holding cargo (paused) stops loading and launching.
    /// </summary>
    private void PadTick(Building b)
    {
        if (b.Cooldown > 0) b.Cooldown = Math.Max(0, b.Cooldown - Dt);
        double loaded = b.Input.Total();
        bool waiting = b.InputIncoming.Total() > 0;
        if (b.Paused) { SetStatus(b, BuildingStatus.Idle); return; }
        SetStatus(b, b.Cooldown > 0 ? BuildingStatus.Idle : loaded > 0 ? BuildingStatus.Ok : ShippingNeeds().Total() >= 1 ? BuildingStatus.MissingInput : BuildingStatus.Idle);
        if (!b.AutoLaunch || b.Cooldown > 0 || loaded < 1) return;
        if (waiting && loaded < EarthRules.PadCapacity) return;
        bool everything = true;
        var need = ShippingNeeds();
        for (int r = 0; r < (int)Res.Count; r++)
            if (b.Input[(Res)r] + 1e-6 < Math.Min(need[(Res)r], EarthRules.PadCapacity)) everything = false;
        if (everything || QuotaLoaded(b) || loaded >= EarthRules.PadCapacity) Launch(b);
    }

    /// <summary>Everything the current quota still needs is on this pad.</summary>
    private bool QuotaLoaded(Building pad)
    {
        var q = CurrentQuota;
        if (q == null || q.Done) return false;
        foreach (var l in q.Lines)
            if (l.Left > 0 && pad.Input[l.Res] + 1e-6 < l.Left) return false;
        return true;
    }

    public void SetAutoLaunch(Building b, bool on)
    {
        if (b == null) return;
        b.AutoLaunch = on;
    }
}
