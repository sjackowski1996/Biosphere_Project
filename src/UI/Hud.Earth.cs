using System;
using System.Collections.Generic;
using System.Text;
using Biosphere.Sim;
using Biosphere.View;
using Godot;

namespace Biosphere.UI;

/// <summary>Earth panel (K): standing, the current quota, the launch pad and special offers.</summary>
public partial class Hud
{
    private PanelContainer _earth;
    private Label _earthStanding, _earthQuota, _earthPad, _earthRules;
    private ProgressBar _repBar;
    private Button _launchButton;
    private VBoxContainer _offerList;
    private string _offerKey;
    private Label _earthStat;

    private void BuildEarth()
    {
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(560, 0) };
        v.AddThemeConstantOverride("separation", 6);
        v.AddChild(Ui.Label("Earth", Ui.TitleFont, Palette.Accent));

        _earthStanding = Ui.Label("", Ui.FontSize);
        v.AddChild(_earthStanding);
        _repBar = Ui.Bar(Palette.Good, 540);
        v.AddChild(_repBar);

        v.AddChild(Ui.Label("Current quota", Ui.FontSize, Palette.Accent));
        _earthQuota = Wrapped(Ui.FontSize);
        v.AddChild(_earthQuota);

        v.AddChild(Ui.Label("Launch pad", Ui.FontSize, Palette.Accent));
        _earthPad = Wrapped(Ui.SmallFont);
        v.AddChild(_earthPad);
        _launchButton = Ui.Button("Launch now", () => Sim.Launch(Sim.LaunchPad), "Send whatever is loaded right away. The rocket then needs time to come back.");
        v.AddChild(_launchButton);

        v.AddChild(Ui.Label("Special offers", Ui.FontSize, Palette.Accent));
        _offerList = new VBoxContainer();
        _offerList.AddThemeConstantOverride("separation", 4);
        v.AddChild(_offerList);

        _earthRules = Wrapped(Ui.SmallFont, Palette.TextDim);
        _earthRules.Text =
            $"Meeting a quota: +{EarthRules.MetReputation:0} reputation (+{EarthRules.EarlyBonus:0} more with over half the time left) and a supply drop at the pad. " +
            $"Missing one: up to -{EarthRules.MissedReputation:0}, less for what you did ship. Extra cargo: +1 per {EarthRules.SurplusPerRep:0} items. " +
            $"Below {EarthRules.AidSuspendedBelow:0} reputation Earth suspends aid (no drops, no offers). Below {EarthRules.PunishBelow:0}, a missed quota gets the shield cut for a night: " +
            "the whole dome edge opens, not just the weak spots. The shield runs on Earth's power, not yours.";
        v.AddChild(_earthRules);
        v.AddChild(Ui.Button("Close (K)", ToggleEarth));
        _earth = CenterPanel(v);
    }

    private static Label Wrapped(int size, Color? color = null)
    {
        var l = Ui.Label("", size, color);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(540, 0);
        return l;
    }

    public void ToggleEarth()
    {
        _earth.Visible = !_earth.Visible;
        if (_earth.Visible) { _rules.Visible = false; _research.Visible = false; _offerKey = null; RefreshEarth(); }
    }

    private string TimeLeft(float seconds)
    {
        seconds = Math.Max(0, seconds);
        float day = Sim.Day.DayLengthSeconds;
        int days = (int)(seconds / day);
        int min = (int)(seconds % day / 60f);
        return days > 0 ? $"{days}d {min}m" : $"{min}m {(int)(seconds % 60):00}s";
    }

    private void RefreshEarth()
    {
        float rep = Sim.Reputation;
        Ui.Set(_earthStanding, $"{EarthRules.Director} · Standing: {Sim.Standing} ({rep:0}/100)" + (Sim.AidSuspended ? " · AID SUSPENDED" : "") +
            $" · quotas met {Sim.QuotasMet}, missed {Sim.QuotasMissed}");
        Ui.SetColor(_earthStanding, rep < EarthRules.PunishBelow ? Palette.Bad : Sim.AidSuspended ? Palette.Warn : Ui.Text);
        _repBar.Value = rep / 100f;

        var pad = Sim.LaunchPad;
        var q = Sim.CurrentQuota;
        var sb = new StringBuilder();
        if (q == null) sb.Append("No quota right now. The next one comes soon.");
        else
        {
            sb.Append($"Quota #{q.Number} · due in {TimeLeft(q.DueTime - Sim.Time)} (game time at 1x)");
            foreach (var l in q.Lines)
            {
                int loaded = pad != null ? pad.Input.Whole(l.Res) : 0;
                sb.Append($"\n  {ResInfo.Name(l.Res)}: {l.Shipped}/{l.Amount} shipped" + (loaded > 0 ? $" · {loaded} loaded" : "") + $" · {Sim.Stock.Whole(l.Res)} in warehouses");
            }
        }
        if (Sim.ShutoffScheduled) sb.Append("\nEarth will cut shield power tonight!");
        if (Sim.ShieldDown) sb.Append("\nShield power is cut until dawn!");
        Ui.Set(_earthQuota, sb.ToString());
        Ui.SetColor(_earthQuota, Sim.ShutoffScheduled || Sim.ShieldDown ? Palette.Bad : Ui.Text);

        if (pad == null)
        {
            Ui.Set(_earthPad, "No launch pad yet. Build one from the Logistics tab: haulers load what Earth wants, and it launches on its own.");
            _launchButton.Disabled = true;
        }
        else
        {
            bool can = Sim.CanLaunch(pad, out string why);
            Ui.Set(_earthPad, $"Cargo ({pad.Input.Total():0}/{EarthRules.PadCapacity}): {InvText(pad.Input)}" +
                (pad.Cooldown > 0 ? $" · rocket back in {pad.Cooldown:0} s" : "") + (pad.AutoLaunch ? " · auto-launch on" : " · auto-launch off"));
            _launchButton.Disabled = !can;
            _launchButton.TooltipText = can ? "Send whatever is loaded right away." : why;
        }

        // Rebuild the offer rows only when the offers change.
        var key = new StringBuilder();
        foreach (var o in Sim.Offers) key.Append(o.Id).Append(o.Accepted ? 'a' : 'o').Append(',');
        if (key.ToString() != _offerKey)
        {
            _offerKey = key.ToString();
            foreach (var child in _offerList.GetChildren()) child.QueueFree();
            _offerLabels.Clear();
            if (Sim.Offers.Count == 0)
                _offerList.AddChild(Ui.Label(Sim.AidSuspended ? "None while aid is suspended." : "None right now. Earth makes offers at dawn now and then.", Ui.SmallFont, Palette.TextDim));
            foreach (var o in Sim.Offers)
            {
                var offer = o;
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 6);
                var text = Ui.Label("", Ui.SmallFont);
                text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                text.CustomMinimumSize = new Vector2(380, 0);
                text.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                row.AddChild(text);
                _offerLabels.Add((offer, text));
                row.AddChild(Ui.Button(offer.Accepted ? "Withdraw" : "Accept", () => Sim.AcceptOffer(offer, !offer.Accepted),
                    "Accepted offers get loaded on the launch pad after the quota."));
                row.AddChild(Ui.Button("Decline", () => Sim.DeclineOffer(offer), "Remove this offer."));
                _offerList.AddChild(row);
            }
        }
        foreach (var (o, label) in _offerLabels)
        {
            var lines = new List<string>();
            foreach (var l in o.Lines) lines.Add($"{l.Shipped}/{l.Amount} {ResInfo.Name(l.Res).ToLowerInvariant()}");
            Ui.Set(label, $"{o.Title}{(o.Accepted ? " (accepted)" : "")}: ship {string.Join(", ", lines)} for {o.RewardText()} · {TimeLeft(o.ExpiresTime - Sim.Time)} left\n\"{o.Pitch}\"");
            Ui.SetColor(label, o.Accepted ? Palette.Good : Ui.Text);
        }
    }

    private readonly List<(SpecialOffer offer, Label label)> _offerLabels = new();

    /// <summary>Short Earth line for the top bar.</summary>
    private void RefreshEarthStat()
    {
        var q = Sim.CurrentQuota;
        string quota = q == null ? "no quota" : $"quota {(int)(q.Share * 100)}% · {TimeLeft(q.DueTime - Sim.Time)}";
        string text = $"Earth {Sim.Standing} {Sim.Reputation:0} · {quota}";
        if (Sim.ShieldDown) text = "SHIELD POWER CUT · " + text;
        else if (Sim.ShutoffScheduled) text = "Shield cut tonight · " + text;
        Ui.Set(_earthStat, text);
        Ui.SetColor(_earthStat, Sim.ShieldDown || Sim.ShutoffScheduled || Sim.Reputation < EarthRules.PunishBelow ? Palette.Bad
            : Sim.AidSuspended || (q != null && q.DueTime - Sim.Time < Sim.Day.DayLengthSeconds * 0.5f) ? Palette.Warn : Ui.Text);
    }
}
