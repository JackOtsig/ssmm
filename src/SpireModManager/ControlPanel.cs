using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu;
using Sts2Ui;

namespace SpireModManager;

// The mods' own pages (ModPages), in our dialog: the Control Panel, with every mod's actions and the way to its
// settings; one mod's settings (ControlPanel.Settings.cs); a checklist's options (ControlPanel.Checklist.cs); and a
// question before something is replaced. Opened from our Modding page and, in a run, from the pause menu. Its looks are
// the shared mod style's (Modal puts Ui.Theme on the dialog): labels, buttons, sliders, boxes and scroll bars take the
// theme; only what a status says is picked out in a colour of its own.
static partial class ControlPanel
{
    public const string Name = "SpireModManagerControlPanel", ButtonName = "SpireModManagerControlPanelButton";
    const float Width = 760, Inner = Width - 2 * Modal.Side, MostHeight = 620;
    // The theme's looks for a line under another (what it's about, notes) and a section's heading: the title look,
    // smaller than a dialog's title.
    const string Small = "Sts2Small", Title = "Sts2Title";
    const int HeadingSize = 26;
    // Status colours: what blocks something or asks first, what worked, what failed.
    static Color Waits => Ui.Gold;
    static Color Done => Ui.Green;
    static Color Failed => Ui.Red;

    sealed class Running(ModPages.ModAction action)
    {
        public ModPages.ModAction Action => action;
        public bool Long { get; set; } // long enough to offer not waiting for it
    }

    // The action each mod has running, by its id: one at a time for a mod, across openings of the panel.
    static readonly Dictionary<string, Running> Runs = [];
    // What each action last said, kept while the game runs, so one that finishes with the panel closed is still told.
    static readonly Dictionary<ModPages.ModAction, (bool Worked, string Said)> Results = [];

    // How long until "Stop waiting" is offered, in seconds.
    static double _longAfter = 10;
#if DEVTOOLS
    public static double TestLongAfter { set => _longAfter = value; }
#endif

    public static bool IsOpen => Modal.IsOpen(Name);

    // A mod besides ours has something here.
    public static bool AnyOthers => Listed().Any(m => m.Id != ModEntry.ModId);

    // A mod in the panel: its actions, and what opens its settings (null for none).
    sealed record Entry(string Id, string Name, ModPages.Page? Page, Action<Node>? Settings);

    // Every loaded mod with something here: a page of its own, or settings in a library (SettingsLink). Ours first, then by name.
    static List<Entry> Listed()
    {
        var entries = new List<Entry>();
        foreach (var mod in ModManager.Mods.Where(m => m.state == ModLoadState.Loaded && m.manifest?.id != null))
        {
            var target = SettingsLink.For(mod);
            var page = ModPages.For(mod);
            if (target != null || page is { Actions.Count: > 0 })
                entries.Add(new(mod.manifest?.id ?? "", mod.manifest?.name ?? mod.manifest?.id ?? "", page, target == null || SettingsLink.FailedFor(mod) ? null : owner => OpenSettings(owner, mod, target)));
        }
        // Made-up mods of the self-test's, which the game doesn't have.
        entries.AddRange(ModPages.All.Where(p => (p.HasSettings || p.Actions.Count > 0) && entries.All(e => e.Page != p))
            .Select(p => new Entry(p.Id, p.Name, p, p.HasSettings ? owner => ShowSettings(owner, p, fromPanel: true) : null)));
        entries.AddRange(SettingsLink.Strays.Select(p => new Entry(p.Id, p.Name, null, owner => ShowSettings(owner, p, fromPanel: true))));
        return [.. entries.OrderBy(e => e.Id != ModEntry.ModId).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    static void OpenSettings(Node owner, Mod mod, SettingsLink.Target target)
    {
        if ((target.Library == SettingsLink.Library.ModMenu ? ModPages.For(mod) : target.Library == SettingsLink.Library.Imported ? Imported.For(mod) : null) is { } page)
            ShowSettings(owner, page, fromPanel: true);
        else if (target.Library is SettingsLink.Library.ModMenu or SettingsLink.Library.Imported || !SettingsLink.OpenFromPanel(owner, mod, target))
            Show(owner); // gone, or it didn't open: without its button
    }

    public static bool Close() => Modal.Close(Name);

    // Escape, F3 and a controller's cancel: back to what this was opened from, or closed. True when there was one.
    public static bool Back()
    {
        if (!IsOpen)
            return false;
        _back();
        return true;
    }

    static Action _back = () => Close();

    public static void Show(Node owner)
    {
        if (Frame(owner, PanelView, Menus.Text("SPIRE_MOD_MANAGER.CONTROL_PANEL"), () => Close()) is not { } frame)
            return;
        var mods = Listed();
        var found = new List<(Control Row, string[] Texts)>();
        // Ours, but about playing and not about mods: under every mod's, set apart.
        var players = ModPages.All.FirstOrDefault(p => p.Id == ModEntry.ModId)?.Actions.FirstOrDefault(a => a.Key == nameof(ModMenuPage.FindPlayers));
        foreach (var mod in mods)
        {
            var head = Row($"Head_{mod.Id}");
            head.AddChild(Heading(mod.Name));
            if (mod.Settings is { } open)
                head.AddChild(Button("SPIRE_MOD_MANAGER.SETTINGS", () => open(owner), "SettingsButton"));
            frame.Rows.AddChild(head);
            string[] actions = [.. mod.Page?.Actions.Where(a => a != players).Select(a => mod.Page.Say(a.Label)) ?? []];
            found.Add((head, [mod.Name, .. actions]));
            foreach (var action in mod.Page?.Actions.Where(a => a != players) ?? [])
                if (mod.Page is { } page)
                {
                    var row = ActionRow(owner, page, action);
                    frame.Rows.AddChild(row);
                    found.Add((row, [mod.Name, page.Say(action.Label)]));
                }
        }
        if (mods.Count > ManySettings)
            Find(frame, text =>
            {
                foreach (var (row, texts) in found)
                    row.Visible = Has(text, texts);
            });
        if (mods.All(m => m.Id == ModEntry.ModId))
            frame.Rows.AddChild(Words(Menus.Text("SPIRE_MOD_MANAGER.CONTROL_PANEL_NONE"), Small));
        if (players != null && ModPages.All.FirstOrDefault(p => p.Id == ModEntry.ModId) is { } ours)
            foreach (var row in new[] { new HSeparator { Name = "LastLine" }, ActionRow(owner, ours, players) })
            {
                frame.Rows.AddChild(row);
                found.Add((row, [ours.Say(players.Label)]));
            }
        frame.Buttons.AddChild(Button("SPIRE_MOD_MANAGER.CLOSE", () => Close(), "CloseButton", Kind.Cancel));
        frame.Ready();
    }

    static Control ActionRow(Node owner, ModPages.Page page, ModPages.ModAction action)
    {
        var box = new VBoxContainer { Name = $"{page.Id}_{action.Key}" };
        var row = Row("Row");
        var label = Labelled(page, action.Label, action.About);
        row.AddChild(label);
        var running = Runs.GetValueOrDefault(page.Id);
        var mine = running?.Action == action;
        var blocked = mine ? null : action.Blocked();
        if (blocked != null)
            label.AddChild(Named(Words(blocked, Small, Waits), "Why"));
        if (mine && running is { Long: true })
            row.AddChild(Button("SPIRE_MOD_MANAGER.STOP_WAITING", () =>
            {
                if (Runs.GetValueOrDefault(page.Id) == running)
                    Runs.Remove(page.Id); // it goes on, and says what came of it when it's done
                Show(owner);
            }, "StopButton"));
        var run = Button(mine ? "SPIRE_MOD_MANAGER.RUNNING" : "SPIRE_MOD_MANAGER.RUN", () => Press(owner, page, action), "RunButton");
        run.Disabled = running != null || blocked != null;
        if (action.Confirm != null && !run.Disabled)
            run.AddThemeColorOverride("font_color", Waits);
        row.AddChild(run);
        box.AddChild(row);
        if (Results.TryGetValue(action, out var result) && result.Said.Length > 0)
        {
            var shown = Cut(result.Said);
            box.AddChild(Named(Words(shown, Small, result.Worked ? Done : Failed), "Result"));
            if (shown != result.Said)
            {
                var copy = Button("SPIRE_MOD_MANAGER.COPY", () => DisplayServer.ClipboardSet(result.Said), "CopyButton");
                copy.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
                box.AddChild(copy);
            }
        }
        return box;
    }

    // A long result's start: the whole would push everything else off the panel.
    const int MostSaid = 400, MostLines = 6;

    static string Cut(string said)
    {
        var lines = said.Split('\n');
        var start = lines.Length > MostLines ? string.Join('\n', lines.Take(MostLines)) : said;
        return start.Length > MostSaid ? Menus.CutShort(Menus.Prefix(start, MostSaid)) : start.Length < said.Length ? Menus.CutShort(start) : said;
    }

    static void Press(Node owner, ModPages.Page page, ModPages.ModAction action)
    {
        if (action.Confirm is { } question)
            Ask(owner, page.Say(action.Label), page.Say(question), "SPIRE_MOD_MANAGER.RUN", () => Run(owner, page, action), () => Show(owner));
        else
            Run(owner, page, action);
    }

    static async void Run(Node owner, ModPages.Page page, ModPages.ModAction action)
    {
        // Asked again: the panel was drawn, and the question answered, a while ago.
        if (Runs.ContainsKey(page.Id) || action.Blocked() != null)
        {
            Show(owner);
            return;
        }
        var run = Runs[page.Id] = new Running(action);
        Results.Remove(action);
        Show(owner);
        owner.GetTree().CreateTimer(_longAfter).Timeout += () =>
        {
            if (Runs.GetValueOrDefault(page.Id) != run)
                return;
            run.Long = true;
            Again(owner);
        };
        var (worked, said) = await action.Run();
        if (Runs.GetValueOrDefault(page.Id) == run)
            Runs.Remove(page.Id);
        Results[action] = (worked, worked ? said ?? Menus.Text("SPIRE_MOD_MANAGER.RUN_DONE") : Menus.Format("SPIRE_MOD_MANAGER.RUN_FAILED", ("error", said ?? "")));
        Again(owner);
    }

    // The panel made again, only where it's what's up: not over a mod's settings opened meanwhile, nor after it was closed.
    static void Again(Node owner)
    {
        if (GodotObject.IsInstanceValid(owner) && owner.IsInsideTree() && Dialog() is { } open && ViewOf(open) == PanelView)
            Show(owner);
    }

    // A question, with the way out chosen first.
    static void Ask(Node owner, string title, string body, string yesKey, Action yes, Action no)
    {
        if (Frame(owner, "ask", title, no) is not { } frame)
            return;
        frame.Rows.AddChild(Named(Words(body), "Question"));
        frame.Buttons.AddChild(Button("SPIRE_MOD_MANAGER.CANCEL", no, "NoButton", Kind.Cancel));
        frame.Buttons.AddChild(Button(yesKey, yes, "YesButton", Kind.Primary));
        frame.Ready();
    }

    // Which of them the dialog shows, on its layer; and where each was scrolled to and what had the focus, while one is
    // open: for when it's made again in place, or come back to.
    const string ViewMeta = "spire_mod_manager_view", PanelView = "panel";
    static readonly Dictionary<string, (int Scroll, NodePath? Focus)> Places = [];

    static CanvasLayer? Dialog() => (Engine.GetMainLoop() as SceneTree)?.Root.GetNodeOrNull<CanvasLayer>(Name);
    static string ViewOf(CanvasLayer dialog) => dialog.GetMeta(ViewMeta, "").AsString();
    static ScrollContainer? ListOf(CanvasLayer dialog) => dialog.FindChild("Scroll", owned: false) as ScrollContainer;

    // Ready: once it's filled.
    sealed record Framed(VBoxContainer Column, VBoxContainer Rows, HBoxContainer Buttons, Action Ready);

    // The dialog with its title, the rows to fill (they scroll past MostHeight) and its buttons' row.
    static Framed? Frame(Node owner, string view, string title, Action back)
    {
        if (Dialog() is { } was)
            Places[ViewOf(was)] = (ListOf(was) is { } list ? Scrolled(list) : 0, PanelFocus.Focused(was));
        else
            Places.Clear();
        PanelFocus.Opening(owner.GetViewport(), first: !IsOpen);
        if (Modal.Open(owner, Name, Width, 14) is not { } column || Dialog() is not { } dialog)
            return null;
        _back = back;
        dialog.SetMeta(ViewMeta, view);
        column.AddChild(Modal.Heading(title));
        var scroll = new ScrollContainer
        {
            Name = "Scroll", CustomMinimumSize = new Vector2(Inner, 0), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true,
        };
        var rows = new VBoxContainer { Name = "Rows", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", 14);
        var margin = new MarginContainer { Name = "Margin", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        foreach (var side in new[] { "margin_left", "margin_top", "margin_bottom" })
            margin.AddThemeConstantOverride(side, 4); // room for the focus ring
        margin.AddChild(rows);
        void Fit()
        {
            var height = rows.GetCombinedMinimumSize().Y + 8;
            margin.AddThemeConstantOverride("margin_right", height > MostHeight ? 18 : 4); // clear of the scroll bar
            scroll.CustomMinimumSize = new Vector2(Inner, Math.Min(MostHeight, height));
        }
        rows.MinimumSizeChanged += Fit;
        scroll.AddChild(margin);
        column.AddChild(scroll);
        var buttons = new HBoxContainer { Name = "Buttons", Alignment = BoxContainer.AlignmentMode.End };
        buttons.AddThemeConstantOverride("separation", Ui.Gap);
        column.AddChild(buttons);
        return new(column, rows, buttons, () =>
        {
            var place = Places.GetValueOrDefault(view);
            if (place.Scroll > 0)
                ScrollTo(scroll, place.Scroll);
            PanelFocus.Opened(dialog, () => Back(), place.Focus);
        });
    }

    const string ScrollMeta = "spire_mod_manager_scroll"; // on a list not laid out yet: where it will be scrolled to

    static int Scrolled(ScrollContainer list) => list.GetMeta(ScrollMeta, list.ScrollVertical).AsInt32();

    // Once the new list is laid out (a shorter one goes to its end).
    static async void ScrollTo(ScrollContainer list, int to)
    {
        list.SetMeta(ScrollMeta, to);
        var tree = list.GetTree(); // the list may be gone by the next frame
        for (var frame = 0; frame < 2; frame++)
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        if (!GodotObject.IsInstanceValid(list) || !list.IsInsideTree())
            return;
        list.ScrollVertical = to;
        list.RemoveMeta(ScrollMeta);
    }

    static HBoxContainer Row(string name)
    {
        var row = new HBoxContainer { Name = name };
        row.AddThemeConstantOverride("separation", 16);
        return row;
    }

    static VBoxContainer Labelled(ModPages.Page page, string label, string? about)
    {
        var box = new VBoxContainer { Name = "Label", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        box.AddThemeConstantOverride("separation", 0);
        box.AddChild(Words(page.Say(label)));
        if (about is { Length: > 0 })
            box.AddChild(Words(page.Say(about), Small));
        return box;
    }

    static T Named<T>(T node, string name) where T : Node
    {
        node.Name = name;
        return node;
    }

    // A label in one of the theme's looks ("" plain, Small, Title), in a status colour if one is given.
    static Label Words(string text, string look = "", Color? accent = null)
    {
        var label = new Label { Text = text, ThemeTypeVariation = look, AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        if (accent is { } color)
            label.AddThemeColorOverride("font_color", color);
        return label;
    }

    // A section's heading: a mod's name, a group of settings or options.
    static Label Heading(string text)
    {
        var label = Words(text, Title);
        label.AddThemeFontSizeOverride("font_size", HeadingSize);
        return label;
    }

    static Button Button(string key, Action pressed, string name, Kind kind = Kind.Normal)
    {
        // After this press: most of these replace the dialog the button is in.
        var button = Modal.Button(Menus.Text(key), () => Callable.From(pressed).CallDeferred(), kind, name);
        button.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        return button;
    }

    // A box to search a long list with, above it.
    static LineEdit Find(Framed frame, Action<string> find)
    {
        var box = new LineEdit { Name = "Find", PlaceholderText = Menus.Text("SPIRE_MOD_MANAGER.SEARCH"), ClearButtonEnabled = true };
        box.TextChanged += text => find(text.Trim());
        frame.Column.AddChild(box);
        frame.Column.MoveChild(box, 1); // under the title
        return box;
    }

    static bool Has(string find, params string?[] texts) => find.Length == 0 || texts.Any(t => t?.Contains(find, StringComparison.CurrentCultureIgnoreCase) == true);
}

// "Mods" in the pause menu, under Settings, where another mod has a page.
[HarmonyPatch(typeof(NPauseMenu), nameof(NPauseMenu._Ready))]
static class PauseMenuPatch
{
    static void Postfix(NPauseMenu __instance)
    {
        try
        {
            if (!ControlPanel.AnyOthers)
                return;
            var container = __instance.GetNode<Control>("%ButtonContainer");
            var settings = container.GetNode("Settings");
            var button = (NPauseMenuButton)settings.Duplicate();
            button.Name = ControlPanel.ButtonName;
            // Hovering changes the picture's material, so it can't be shared with Settings.
            if (button.GetNodeOrNull<TextureRect>("ButtonImage") is { Material: { } material } image)
                image.Material = (Material)material.Duplicate();
            container.AddChild(button);
            container.MoveChild(button, settings.GetIndex() + 1);
            button.GetNode<MegaLabel>("Label").SetTextAutoSize(Menus.Text("SPIRE_MOD_MANAGER.PAUSE_MODS"));
            button.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => ControlPanel.Show(__instance)));
            // Up and down on a controller, as the game sets them, with ours included.
            var all = container.GetChildren().OfType<NPauseMenuButton>().Where(b => b.Visible).ToList();
            for (var i = 0; i < all.Count; i++)
            {
                all[i].FocusNeighborTop = all[(i + all.Count - 1) % all.Count].GetPath();
                all[i].FocusNeighborBottom = all[(i + 1) % all.Count].GetPath();
            }
        }
        catch (Exception e)
        {
            Log.Error($"[{ModEntry.ModId}] Could not add Mods to the pause menu: {e}");
        }
    }
}
