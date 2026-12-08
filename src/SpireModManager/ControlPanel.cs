using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu;

namespace SpireModManager;

// The mods' own pages (ModPages), in our dialog: the Control Panel, with every mod's actions and the way to its
// settings, and one mod's settings. Opened from our Modding page and, in a run, from the pause menu.
static class ControlPanel
{
    public const string Name = "SpireModManagerControlPanel", ButtonName = "SpireModManagerControlPanelButton";
    const float Width = 760, Inner = Width - 2 * Modal.Side, MostHeight = 620;
    const string SettingsMeta = "spire_mod_manager_settings_of"; // on the dialog while it shows one mod's settings
    static readonly Color Dim = new(Modal.Cream, 0.6f), Failed = new(1, 0.5f, 0.44f), Done = new(0.6f, 0.86f, 0.55f);

    // The action running now: one at a time, across openings of the panel.
    static ModPages.ModAction? _running;
    // What each action last said, kept while the game runs, so one that finishes with the panel closed is still told.
    static readonly Dictionary<ModPages.ModAction, (bool Worked, string Said)> Results = [];

    public static bool IsOpen => Modal.IsOpen(Name);

    // A mod besides ours has something here.
    public static bool AnyOthers => ModPages.All.Any(p => p.Id != ModEntry.ModId && p.Settings.Count + p.Actions.Count > 0);
    public static bool Close() => Modal.Close(Name);

    // Where its list was scrolled to, where it's made again in place (an action started or done).
    public static void Show(Node owner)
    {
        var scrolled = Dialog() is { } shown && !shown.HasMeta(SettingsMeta) && shown.FindChild("Scroll", owned: false) is ScrollContainer was ? Scrolled(was) : 0;
        if (Frame(owner, "SPIRE_MOD_MANAGER.CONTROL_PANEL") is not var (rows, buttons))
            return;
        if (scrolled > 0 && Dialog()?.FindChild("Scroll", owned: false) is ScrollContainer scroll)
            ScrollTo(scroll, scrolled);
        // Ours first, then by name.
        foreach (var page in ModPages.All.Where(p => p.Settings.Count + p.Actions.Count > 0).OrderBy(p => p.Id != ModEntry.ModId).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var head = Row($"Head_{page.Id}");
            head.AddChild(Words(page.Name, 22, Modal.Gold, bold: true));
            if (page.Settings.Count > 0)
                head.AddChild(Button("SPIRE_MOD_MANAGER.SETTINGS", () => ShowSettings(owner, page, fromPanel: true), "SettingsButton"));
            rows.AddChild(head);
            foreach (var action in page.Actions)
                rows.AddChild(ActionRow(owner, page, action));
        }
        if (!AnyOthers)
            rows.AddChild(Words(Menus.Text("SPIRE_MOD_MANAGER.CONTROL_PANEL_NONE"), 18, Dim));
        buttons.AddChild(Button("SPIRE_MOD_MANAGER.CLOSE", () => Close(), "CloseButton"));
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

    static Control ActionRow(Node owner, ModPages.Page page, ModPages.ModAction action)
    {
        var box = new VBoxContainer { Name = $"{page.Id}_{action.Key}" };
        var row = Row("Row");
        row.AddChild(Labelled(page, action.Label, action.About));
        var run = Button(_running == action ? "SPIRE_MOD_MANAGER.RUNNING" : "SPIRE_MOD_MANAGER.RUN", () => Run(owner, action), "RunButton");
        run.Disabled = _running != null;
        row.AddChild(run);
        box.AddChild(row);
        if (Results.TryGetValue(action, out var result))
        {
            var said = Words(result.Said, 17, result.Worked ? Done : Failed);
            said.Name = "Result";
            box.AddChild(said);
        }
        return box;
    }

    static async void Run(Node owner, ModPages.ModAction action)
    {
        if (_running != null)
            return;
        _running = action;
        Results.Remove(action);
        Show(owner);
        var (worked, said) = await action.Run();
        _running = null;
        Results[action] = (worked, worked ? said ?? Menus.Text("SPIRE_MOD_MANAGER.RUN_DONE") : Menus.Format("SPIRE_MOD_MANAGER.RUN_FAILED", ("error", said ?? "")));
        // Only where the panel is still up: not over a mod's settings opened meanwhile, nor after it was closed.
        if (GodotObject.IsInstanceValid(owner) && owner.IsInsideTree() && Dialog() is { } open && !open.HasMeta(SettingsMeta))
            Show(owner);
    }

    static Node? Dialog() => (Engine.GetMainLoop() as SceneTree)?.Root.GetNodeOrNull(Name);

    // before: what came of the change that had this made again (Reset).
    public static void ShowSettings(Node owner, ModPages.Page page, bool fromPanel = false, ModPages.Result? before = null)
    {
        if (Frame(owner, "SPIRE_MOD_MANAGER.MOD_SETTINGS", ("mod", page.Name)) is not var (rows, buttons))
            return;
        Dialog()?.SetMeta(SettingsMeta, page.Id);
        var problem = Words("", 17, Failed);
        problem.Name = "NotSaved";
        // A refused value needs no words: what the row shows goes back.
        void Say(ModPages.Result result)
        {
            problem.Text = result.Outcome switch
            {
                ModPages.Outcome.NotSaved => Menus.Text("SPIRE_MOD_MANAGER.SETTINGS_NOT_SAVED"),
                ModPages.Outcome.Failed => Menus.Format("SPIRE_MOD_MANAGER.RUN_FAILED", ("error", result.Message ?? "")),
                _ => "",
            };
            problem.Visible = problem.Text.Length > 0;
        }
        Say(before ?? default);

        string? heading = null;
        foreach (var setting in page.Settings)
        {
            if (setting.Heading != heading && setting.Heading is { } next)
                rows.AddChild(Words(page.Say(next), 20, Modal.Gold, bold: true));
            heading = setting.Heading;
            rows.AddChild(SettingRow(page, setting, value => Say(ModPages.Set(page, setting, value))));
        }
        rows.AddChild(problem);
        buttons.AddChild(Button("SPIRE_MOD_MANAGER.SETTINGS_RESET", () =>
        {
            Close(); // first: closing sets what was typed, which would undo the reset
            ShowSettings(owner, page, fromPanel, ModPages.Reset(page));
        }, "ResetButton"));
        if (fromPanel)
            buttons.AddChild(Button("SPIRE_MOD_MANAGER.BACK", () => Show(owner), "BackButton"));
        buttons.AddChild(Button("SPIRE_MOD_MANAGER.CLOSE", () => Close(), "CloseButton"));
    }

    static Control SettingRow(ModPages.Page page, ModPages.Setting setting, Action<object> set)
    {
        var row = Row(setting.Key);
        row.AddChild(Labelled(page, setting.Label, setting.About));
        row.AddChild(
            setting.Type == typeof(bool) ? Choices([(Menus.Text("SPIRE_MOD_MANAGER.SETTING_ON"), true), (Menus.Text("SPIRE_MOD_MANAGER.SETTING_OFF"), false)], setting, set)
            : setting.Choices is { } choices ? Choices([.. choices.Select(c => (page.Say(c.ToString() ?? ""), c))], setting, set)
            : setting.Range is { } range ? Slider(setting, range, set)
            : TextBox(setting, set));
        return row;
    }

    // Side by side, the chosen one lit; a long list wraps.
    static Container Choices(List<(string Label, object Value)> choices, ModPages.Setting setting, Action<object> set)
    {
        Container box = choices.Count > 3 ? new HFlowContainer { CustomMinimumSize = new Vector2(Inner / 2, 0), Alignment = FlowContainer.AlignmentMode.End } : new HBoxContainer();
        (box.Name, box.SizeFlagsVertical) = ("Choices", Control.SizeFlags.ShrinkCenter);
        void Fill()
        {
            if (!GodotObject.IsInstanceValid(box))
                return;
            foreach (var old in box.GetChildren())
            {
                box.RemoveChild(old);
                old.QueueFree();
            }
            foreach (var (label, value) in choices)
            {
                var button = Menus.ChoiceButton(label, Equals(setting.Value, value), () =>
                {
                    set(value);
                    Callable.From(Fill).CallDeferred(); // after this press: the pressed button is made again
                }, $"Choice_{value}");
                (button.CustomMinimumSize, button.SizeFlagsVertical) = (new Vector2(56, 30), Control.SizeFlags.ShrinkCenter);
                box.AddChild(button);
            }
        }
        Fill();
        return box;
    }

    // Shown as it moves, set when it's let go.
    static HBoxContainer Slider(ModPages.Setting setting, (double Min, double Max) range, Action<object> set)
    {
        var whole = setting.Type == typeof(int);
        var box = new HBoxContainer { Name = "Slider", SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        box.AddThemeConstantOverride("separation", 10);
        var slider = new HSlider
        {
            Name = "Bar", MinValue = range.Min, MaxValue = range.Max, Step = whole ? 1 : (range.Max - range.Min) / 100, Value = Convert.ToDouble(setting.Value),
            CustomMinimumSize = new Vector2(220, 24), FocusMode = Control.FocusModeEnum.None, Scrollable = false, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        string Shown() => slider.Value.ToString(whole ? "0" : "0.##", Menus.Culture);
        var number = Words(Shown(), 18, Modal.Cream);
        (number.Name, number.CustomMinimumSize, number.HorizontalAlignment) = ("Number", new Vector2(64, 0), HorizontalAlignment.Right);
        number.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        slider.ValueChanged += _ => number.Text = Shown();
        slider.DragEnded += _ => set(Convert.ChangeType(slider.Value, setting.Type));
        box.AddChild(slider);
        box.AddChild(number);
        return box;
    }

    // Set on Enter, on leaving the box and on closing the dialog. A number that doesn't read as one goes back.
    static LineEdit TextBox(ModPages.Setting setting, Action<object> set)
    {
        string Shown() => Convert.ToString(setting.Value, Menus.Culture) ?? "";
        var box = new LineEdit { Name = "Text", Text = Shown(), CustomMinimumSize = new Vector2(Inner / 2 - 40, 0), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        box.AddThemeFontOverride("font", ModEntry.Font("res://themes/kreon_regular_shared.tres"));
        box.AddThemeFontSizeOverride("font_size", 18);
        void Commit()
        {
            if (box.Text == Shown())
                return;
            if (setting.Type == typeof(string))
                set(box.Text);
            else if (double.TryParse(box.Text, System.Globalization.NumberStyles.Float, Menus.Culture, out var number)
                && (setting.Type != typeof(int) || Math.Abs(number) <= int.MaxValue))
                set(Convert.ChangeType(setting.Type == typeof(int) ? Math.Round(number, MidpointRounding.AwayFromZero) : number, setting.Type));
            box.Text = Shown();
        }
        box.TextSubmitted += _ => Commit();
        box.FocusExited += Commit;
        box.TreeExiting += Commit;
        return box;
    }

    // The dialog with its title, the rows to fill (they scroll past MostHeight) and its buttons' row.
    static (VBoxContainer Rows, HBoxContainer Buttons)? Frame(Node owner, string title, params (string Name, string Value)[] values)
    {
        if (Modal.Open(owner, Name, Width, 14) is not { } column)
            return null;
        column.AddChild(Modal.Title(title, values));
        var scroll = new ScrollContainer { Name = "Scroll", CustomMinimumSize = new Vector2(Inner, 0), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var rows = new VBoxContainer { Name = "Rows", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", 14);
        var margin = new MarginContainer { Name = "Margin", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        margin.AddChild(rows);
        rows.MinimumSizeChanged += () =>
        {
            var height = rows.GetCombinedMinimumSize().Y;
            margin.AddThemeConstantOverride("margin_right", height > MostHeight ? 16 : 0); // clear of the scroll bar
            scroll.CustomMinimumSize = new Vector2(Inner, Math.Min(MostHeight, height));
        };
        scroll.AddChild(margin);
        column.AddChild(scroll);
        var buttons = new HBoxContainer { Name = "Buttons", Alignment = BoxContainer.AlignmentMode.End };
        buttons.AddThemeConstantOverride("separation", 8);
        column.AddChild(buttons);
        return (rows, buttons);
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
        box.AddChild(Words(page.Say(label), 19, Modal.Cream));
        if (about is { Length: > 0 })
            box.AddChild(Words(page.Say(about), 16, Dim));
        return box;
    }

    static Label Words(string text, int size, Color color, bool bold = false)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        label.AddThemeFontOverride("font", ModEntry.Font(bold ? "res://themes/kreon_bold_shared.tres" : "res://themes/kreon_regular_shared.tres"));
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    static Button Button(string key, Action pressed, string name)
    {
        // After this press: most of these replace the dialog the button is in.
        var button = Menus.SmallButton(Menus.Text(key), () => Callable.From(pressed).CallDeferred(), name: name);
        button.AddThemeFontSizeOverride("font_size", 18);
        (button.SizeFlagsVertical, button.CustomMinimumSize) = (Control.SizeFlags.ShrinkCenter, new Vector2(84, 32));
        return button;
    }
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
