using System;
using System.Linq;
using Biosphere.Sim;
using Biosphere.View;
using Godot;

namespace Biosphere.UI;

/// <summary>
/// The Layout Book (L): copied layouts the player keeps for later, in this game or any other.
/// Stored in user://layout_book.json, not in saves. Starts empty.
/// </summary>
public partial class Hud
{
    private PanelContainer _layoutBook;
    private Label _layoutInHand;
    private LineEdit _layoutName;
    private Button _layoutSave;
    private VBoxContainer _layoutList;
    private Label _layoutNote;
    private Layout _layoutShownInHand;

    public bool LayoutBookOpen => _layoutBook?.Visible == true;

    private void BuildLayoutBook()
    {
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(470, 0) };
        v.AddThemeConstantOverride("separation", 6);
        var head = new HBoxContainer();
        var title = Ui.Label("LAYOUT BOOK", Ui.TitleFont, Palette.Accent);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(title);
        head.AddChild(SmallButton("Close (L)", ToggleLayoutBook, null));
        v.AddChild(head);
        v.AddChild(Ui.Label("Layouts kept here work in every game, on every biosphere.", Ui.SmallFont, Palette.TextDim));

        // The copy in hand, and a name to save it under.
        _layoutInHand = Ui.Label("", Ui.SmallFont);
        _layoutInHand.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        v.AddChild(_layoutInHand);
        var save = new HBoxContainer();
        save.AddThemeConstantOverride("separation", 6);
        _layoutName = new LineEdit
        {
            PlaceholderText = "Name this layout",
            MaxLength = LayoutBook.MaxNameLength,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        _layoutName.TextSubmitted += _ => SaveCopyToBook();
        save.AddChild(_layoutName);
        _layoutSave = Ui.Button("Save copy", SaveCopyToBook, "Keeps the last thing you copied (Ctrl+C) in the book under this name.");
        save.AddChild(_layoutSave);
        v.AddChild(save);

        v.AddChild(new HSeparator());
        var scroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(0, 260),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        _layoutList = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _layoutList.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(_layoutList);
        v.AddChild(scroll);
        _layoutNote = Ui.Label("", Ui.SmallFont, Palette.Bad);
        _layoutNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        v.AddChild(_layoutNote);

        _layoutBook = Ui.Panel(v);
        _layoutBook.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop);
        _layoutBook.GrowHorizontal = Control.GrowDirection.Both;
        _layoutBook.OffsetTop = 92;
        _layoutBook.Visible = false;
        _root.AddChild(_layoutBook);
    }

    public void ToggleLayoutBook()
    {
        if (_layoutBook == null) return;
        _layoutBook.Visible = !_layoutBook.Visible;
        if (_layoutBook.Visible) RefreshLayoutBook();
        else _layoutName.ReleaseFocus();
    }

    private void SaveCopyToBook()
    {
        var copy = GameScreen.Clipboard;
        if (copy == null || copy.IsEmpty) { Toast("Copy something first: Ctrl+C, then drag over it", true); return; }
        try
        {
            var l = GameSettings.Layouts.Add(copy, string.IsNullOrWhiteSpace(_layoutName.Text) ? "Layout" : _layoutName.Text);
            _layoutName.Text = "";
            _layoutName.ReleaseFocus();
            Toast($"Saved \"{l.Name}\" to the Layout Book");
        }
        catch (Exception e) { Toast("Couldn't save the Layout Book: " + e.Message, true); }
        RefreshLayoutBook();
    }

    private void RefreshLayoutBook()
    {
        var book = GameSettings.Layouts;
        var copy = GameScreen.Clipboard;
        _layoutShownInHand = copy;
        Ui.Set(_layoutInHand, copy == null
            ? "Nothing copied yet. Press Ctrl+C and drag over buildings, belts, poles and pipes to copy them."
            : $"Last copy: {copy.Summary()} ({copy.W}x{copy.H} tiles)");
        _layoutSave.Disabled = copy == null;
        _layoutName.Editable = copy != null;
        Ui.Set(_layoutNote, book.LoadError != null ? $"The Layout Book file couldn't be read ({book.LoadError}). Saving a layout starts a new book." : "");

        foreach (var c in _layoutList.GetChildren()) c.QueueFree();
        if (book.Layouts.Count == 0)
        {
            _layoutList.AddChild(Ui.Label("No layouts yet. Copy something you like, name it above and save it here.", Ui.SmallFont, Palette.TextDim));
            return;
        }
        foreach (var layout in book.Layouts)
        {
            var l = layout;
            var row = new VBoxContainer();
            row.AddThemeConstantOverride("separation", 2);
            var top = new HBoxContainer();
            top.AddThemeConstantOverride("separation", 4);
            var name = new LineEdit
            {
                Text = l.Name,
                MaxLength = LayoutBook.MaxNameLength,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                TooltipText = "Type a new name and press Enter to rename",
            };
            void Rename()
            {
                if (name.Text == l.Name) return;
                try { book.Rename(l, name.Text); } catch (Exception e) { Toast("Couldn't save the Layout Book: " + e.Message, true); }
                name.Text = l.Name;
            }
            name.TextSubmitted += _ => { Rename(); name.ReleaseFocus(); };
            name.FocusExited += Rename;
            top.AddChild(name);
            top.AddChild(SmallButton("Use", () => UseLayout(l), "Pick this layout up and paste it: click to place, R to turn."));
            top.AddChild(SmallButton("Delete", () => Ui.Confirm(_root, $"Delete \"{l.Name}\" from the Layout Book? This can't be undone.", "Delete", () =>
            {
                try { book.Delete(l); } catch (Exception e) { Toast("Couldn't save the Layout Book: " + e.Message, true); }
                RefreshLayoutBook();
            }, danger: true), "Remove this layout from the book"));
            row.AddChild(top);
            var cost = l.TotalCost();
            string costText = string.Join(", ", Enum.GetValues<Res>().Where(r => r != Res.Count && cost[r] > 0).Select(r => $"{cost[r]:0} {ResInfo.Name(r)}"));
            var info = Ui.Label($"{l.W}x{l.H} · {l.Summary()}" + (costText.Length > 0 ? $"\nCosts {costText}" : ""), Ui.SmallFont, Palette.TextDim);
            info.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            row.AddChild(info);
            _layoutList.AddChild(row);
        }
    }

    private void UseLayout(Layout l)
    {
        _game.BeginPaste(l);
        _layoutBook.Visible = false;
        Toast($"Pasting \"{l.Name}\": click to place, R to turn, right-click to put it away");
    }

    /// <summary>Keeps the "last copy" line current while the book is open.</summary>
    private void RefreshLayoutBookLive()
    {
        if (LayoutBookOpen && _layoutShownInHand != GameScreen.Clipboard) RefreshLayoutBook();
    }
}
