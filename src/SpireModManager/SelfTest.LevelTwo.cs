using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Godot;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;
using ModMenu;

namespace SpireModManager;

// The self-test's checks of level 2 of the contract (docs/MOD-PAGES.md), with the file authors copy in (docs/ModMenu.cs,
// compiled into dev builds): what a page can say, then the dialogs used with the mouse's presses and a controller's.
static partial class SelfTest
{
    enum Tempo { Slow, [Description("As fast as it goes")] Fastest }

    static class TwoPage
    {
        static int _apiAtFirstGet = -1, _own = 7, _kept = 7;
        internal static int ApiWhenFirstTold = -1, Told;
        internal static int MenuApi { get; private set; }

        [DisplayName("On"), Category("Main")] public static bool On { get; set; } = true;
        [Category("Main"), Setting(BlockedBy = nameof(WhyNoTempo))] public static Tempo Tempo { get; set; }
        [Range(5, 120), Setting(Step = 5)] public static int Minutes { get; set; } = 30;
        [JsonPropertyName("OldName")] public static bool NewName { get; set; }
        [JsonIgnore, DefaultValue(2)] public static int Own { get { if (_apiAtFirstGet < 0) _apiAtFirstGet = MenuApi; return _own; } set => _own = value; }
        [JsonIgnore] public static int Kept { get => _kept; set => _kept = value; }
        public static Key Hold { get; set; } = Key.F9;
        [Setting(Applies = Applies.Restart)] public static bool Renderer { get; set; }
        [Setting(Applies = Applies.NextRun, HostDecides = true)] public static bool Rooms { get; set; }
        [DisplayName("Rooms that can appear"), Setting(Choices = nameof(AllRooms), Check = nameof(WhyNot))]
        public static HashSet<string> Allowed { get; set; } = ["nest", "nibbit", "boss1", "boss2"];
        [Setting(BlockedBy = nameof(Throws))] public static bool Odd { get; set; }

        static IEnumerable<(string Value, string Label, string Group)> AllRooms() =>
        [
            ("nest", "Byrdonis Nest", "Act 1 / Events"), ("nibbit", "A Lone Nibbit", "Act 1 / Fights"), ("boss1", "The First", "Act 1 / Bosses"), ("boss2", "The Second", "Act 1 / Bosses"),
            ("nest", "Byrdonis Nest", "Act 2 / Events"), .. Enumerable.Range(1, 30).Select(i => ($"e{i}", $"Event {i}", "Act 2 / Events")),
        ];

        static string? WhyNot(HashSet<string> next) => next.Contains("boss1") || next.Contains("boss2") ? null : "One boss has to stay.";
        static string? WhyNoTempo() => On ? null : "Turn it on first.";
        static string? Throws() => throw new InvalidOperationException("made up");

        internal static int Wiped;
        internal static bool Empty;
        public static TaskCompletionSource<string> Slow = new();
        [DisplayName("Wipe"), Action(Confirm = "This deletes everything.", BlockedBy = nameof(WhyNoWipe))] public static string Wipe() => $"Wiped {++Wiped}.";
        static string? WhyNoWipe() => Empty ? "There is nothing to wipe." : null;
        [DisplayName("Wait")] public static Task<string> WaitLong() => Slow.Task;
        [DisplayName("Say a lot")] public static string SayALot() => string.Join("\n", Enumerable.Range(1, 40).Select(i => $"Line {i}"));
        [DisplayName("Say nothing")] public static string SayNothing() => "";

        static void SettingsChanged()
        {
            if (Told++ == 0)
                ApiWhenFirstTold = MenuApi;
        }

        public static int ApiAtFirstGet => _apiAtFirstGet;
        public static void Fresh() => (On, Tempo, Minutes, NewName, _own, _kept, Hold, Renderer, Rooms, Allowed, Told, Empty) =
            (true, Tempo.Slow, 30, false, 7, 7, Key.F9, false, false, ["nest", "nibbit", "boss1", "boss2"], 0, false);
    }

    // Level 2's slips.
    static class TwoBadPage
    {
        public static int MenuApi { get; set; }
        [Setting(Step = 5)] public static int NoRange { get; set; }
        [Setting(BlockedBy = "Nowhere")] public static bool Lost { get; set; }
        public static bool First { get; set; }
        [JsonPropertyName("First")] public static bool Second { get; set; }
        [Setting(Applies = Applies.Restart)] public static DateTime Odd { get; set; }
        [DisplayName("List")] public static HashSet<string> Listless { get; set; } = [];
        [Setting(Choices = nameof(Wrong))] public static HashSet<string> WrongList { get; set; } = [];
        public static string[] Wrong() => [];
        [Action(Confirm = "Sure?")] public static void Unnamed() { }
        [DefaultValue("x")] public static int BadDefault { get; set; }
    }

    static async Task TestLevelTwo(Node menu, NModdingScreen screen, string outDir)
    {
        var root = Path.Combine(outDir, "two-pages");
        Mod Made(string id) => new()
        {
            path = Path.Combine(root, id), modSource = ModSource.ModsDirectory, state = ModLoadState.Loaded,
            manifest = new ModManifest { id = id, name = "Level Two", author = "Someone Careful" },
        };
        var (mod, other) = (Made("SmmTestTwo"), Made("SmmTestOther"));
        ModPages.Page Read()
        {
            TwoPage.Fresh();
            return ModPages.Read(mod, typeof(TwoPage), Path.Combine(root, "backups")) ?? throw new InvalidOperationException("no page read");
        }
        ModPages.Setting Of(ModPages.Page from, string key) => from.Settings.First(s => s.Key == key);
        JsonNode? InFile(ModPages.Page from, string key) => JsonNode.Parse(File.ReadAllText(from.File))?["settings"]?[key];

        // What's read.
        var page = Read();
        Check("Level 2: nothing to say about a page as it should be", page.Problems.Count == 0, string.Join(" | ", page.Problems));
        Check("Level 2: MenuApi is the level before anything of the page's is used, and no setting", TwoPage.ApiAtFirstGet == ModPages.Level && TwoPage.ApiWhenFirstTold == ModPages.Level
            && page.Settings.All(s => s.Key != "MenuApi"), $"{TwoPage.ApiAtFirstGet}, {TwoPage.ApiWhenFirstTold}");
        Check("Level 2: an enum member's [Description] is its choice's words", Of(page, "Tempo").ChoiceLabel(Tempo.Fastest) == "As fast as it goes" && Of(page, "Tempo").ChoiceLabel(Tempo.Slow) == "Slow");
        Check("Level 2: a key is taken as one, not as a choice of two hundred", Of(page, "Hold").Choices == null && ModPages.Set(page, Of(page, "Hold"), Key.G) && TwoPage.Hold == Key.G
            && (string?)InFile(page, "Hold") == "G" && !ModPages.Set(page, Of(page, "Hold"), Key.None));
        ModPages.Set(page, Of(page, "NewName"), true);
        Check("Level 2: [JsonPropertyName] is its name in the file", (bool?)InFile(page, "OldName") == true && InFile(page, "NewName") == null, File.ReadAllText(page.File));
        ModPages.Set(page, Of(page, "Own"), 5);
        ModPages.Set(page, Of(page, "Kept"), 5);
        Check("Level 2: a [JsonIgnore] setting is set and never saved", TwoPage.Own == 5 && TwoPage.Kept == 5 && InFile(page, "Own") == null && InFile(page, "Kept") == null);

        // A checklist.
        var list = Of(page, "Allowed");
        var without = ModPages.Set(page, list, new HashSet<string> { "boss1", "elsewhere" });
        Check("Level 2: a checklist is saved as a sorted list, with what no option has kept", without && InFile(page, "Allowed")?.ToJsonString() == """["boss1","elsewhere"]""", File.ReadAllText(page.File));
        var refused = ModPages.Set(page, list, new HashSet<string> { "nest" });
        Check("Level 2: Check refuses a change, in the mod's words", refused is { Outcome: ModPages.Outcome.Blocked, Message: "One boss has to stay." } && TwoPage.Allowed.SetEquals(["boss1", "elsewhere"]), $"{refused}");
        list.Ticked.Add("ours");
        Check("Level 2: the mod's own set isn't shared", !TwoPage.Allowed.Contains("ours"));

        page = Read();
        Check("Level 2: the next start has them", TwoPage.Hold == Key.G && TwoPage.NewName && TwoPage.Allowed.SetEquals(["boss1", "elsewhere"]) && TwoPage.Own == 7, $"{TwoPage.Hold}, {TwoPage.NewName}");
        TwoPage.On = false;
        Check("Level 2: a blocked setting isn't changed, and says why", ModPages.Set(page, Of(page, "Tempo"), Tempo.Fastest) is { Outcome: ModPages.Outcome.Blocked, Message: "Turn it on first." });
        TwoPage.On = true;
        Check("Level 2: a BlockedBy that throws blocks nothing", ModPages.Set(page, Of(page, "Odd"), true) && TwoPage.Odd);
        ModPages.Reset(page);
        Check("Level 2: Reset gives [DefaultValue], and leaves a value the mod keeps alone without one", TwoPage.Own == 2 && TwoPage.Kept == 7 && TwoPage.Allowed.Count == 4 && TwoPage.Hold == Key.F9,
            $"{TwoPage.Own}, {TwoPage.Kept}, {TwoPage.Allowed.Count}");
        File.WriteAllText(page.File, """{ "settings": { "Minutes": 7, "Allowed": "boss1", "Hold": "Nonsense" } }""");
        page = Read();
        Check("Level 2: a saved value between two steps is kept; a list and a key that don't read as one aren't", TwoPage.Minutes == 7 && TwoPage.Allowed.Count == 4 && TwoPage.Hold == Key.F9,
            $"{TwoPage.Minutes}, {TwoPage.Allowed.Count}, {TwoPage.Hold}");

        var bad = ModPages.Read(Made("SmmTestTwoBad"), typeof(TwoBadPage), Path.Combine(root, "backups"));
        string[] expected = ["MenuApi", "NoRange", "Lost", "Second", "Odd", "Listless", "WrongList", "Unnamed", "BadDefault"];
        var said = bad?.Problems.Select(p => p.Split(':')[0]).Distinct().ToList() ?? [];
        Check("Level 2: each slip is said, and costs only itself", said.Order().SequenceEqual(expected.Order()) && bad?.Settings.Select(s => s.Key).SequenceEqual(["NoRange", "Lost", "First", "BadDefault"]) == true,
            string.Join(" | ", bad?.Problems ?? []));

        // The dialogs.
        CanvasLayer? Dialog() => menu.GetTree().Root.GetNodeOrNull<CanvasLayer>(ControlPanel.Name);
        T? Get<T>(string row, string? path = null) where T : Node => Dialog()?.FindChild(row, owned: false) is { } at ? path == null ? at as T : at.GetNodeOrNull<T>(path) : null;
        async Task Press(string row, string? path = null)
        {
            if (Get<BaseButton>(row, path) is { Disabled: false } button)
                Click(button);
            else
                Results.Add($"FAIL Level 2: nothing to press at {row}/{path}");
            await Wait(menu, 0.2);
        }
        var second = ModPages.Read(other, typeof(MadePage), Path.Combine(root, "backups")) ?? throw new InvalidOperationException("no page read");
        MadePage.Slow = new();
        ModPages.TestAdd(page);
        ModPages.TestAdd(second);
        try
        {
            ControlPanel.Show(screen);
            await Wait(menu, 0.2);
            await Press("SmmTestTwo_Wipe", "Row/RunButton");
            Check("Control Panel: an action with Confirm asks first", TwoPage.Wiped == 0 && Get<Label>("Question")?.Text == "This deletes everything." && Get<Button>("YesButton") != null);
            await Capture(menu, outDir, "70-ask");
            await Press("NoButton");
            Check("Control Panel: Cancel goes back to the panel, with nothing run", TwoPage.Wiped == 0 && Get<Node>("SmmTestTwo_Wipe") != null);
            await Press("SmmTestTwo_Wipe", "Row/RunButton");
            await Press("YesButton");
            Check("Control Panel: yes runs it", TwoPage.Wiped == 1 && Get<Label>("SmmTestTwo_Wipe", "Result")?.Text == "Wiped 1.");
            await Press("SmmTestTwo_Wipe", "Row/RunButton");
            TwoPage.Empty = true; // while the question is up
            await Press("YesButton");
            Check("Control Panel: an action blocked since it was asked about doesn't run, its button off and the reason there", TwoPage.Wiped == 1
                && Get<Button>("SmmTestTwo_Wipe", "Row/RunButton") is { Disabled: true } && Get<Label>("SmmTestTwo_Wipe", "Row/Label/Why")?.Text == "There is nothing to wipe.");

            ControlPanel.TestLongAfter = 0.5;
            await Press("SmmTestTwo_WaitLong", "Row/RunButton");
            Check("Control Panel: one action at a time for a mod, others' go on", Get<Button>("SmmTestTwo_SayALot", "Row/RunButton") is { Disabled: true }
                && Get<Button>("SmmTestOther_Quiet", "Row/RunButton") is { Disabled: false } && Get<Button>("SmmTestTwo_WaitLong", "Row/StopButton") == null);
            await WaitReal(menu, 0.8);
            await Press("SmmTestTwo_WaitLong", "Row/StopButton");
            Check("Control Panel: after a while, not waiting gives the mod's buttons back", Get<Button>("SmmTestTwo_SayALot", "Row/RunButton") is { Disabled: false });
            await Press("SmmTestTwo_SayALot", "Row/RunButton");
            Check("Control Panel: a long result is cut, with the whole to copy", Get<Label>("SmmTestTwo_SayALot", "Result")?.Text is { } cut && cut.StartsWith("Line 1\n") && !cut.Contains("Line 7")
                && Get<Button>("SmmTestTwo_SayALot", "CopyButton") != null, Get<Label>("SmmTestTwo_SayALot", "Result")?.Text ?? "none");
            await Press("SmmTestTwo_SayNothing", "Row/RunButton");
            Check("Control Panel: an empty result shows nothing", Get<Label>("SmmTestTwo_SayNothing", "Result") == null);
            TwoPage.Slow.SetResult("Late, but here.");
            await Wait(menu, 0.2);
            Check("Control Panel: what wasn't waited for still says what came of it", Get<Label>("SmmTestTwo_WaitLong", "Result")?.Text == "Late, but here.");
            await Capture(menu, outDir, "71-panel");

            // Settings.
            await Press("Head_SmmTestTwo", "SettingsButton");
            await Capture(menu, outDir, "72-settings");
            Check("Mod settings: the notes: restart, next run and the host's", Get<Label>("Renderer", "Label/Notes")?.Text == "Needs a restart."
                && Get<Label>("Rooms", "Label/Notes")?.Text == "Applies from your next run. In co-op, the host's setting is used." && Get<Label>("On", "Label/Notes") is { Visible: false });
            await Press("Renderer", "Choices/Choice_True");
            Check("Mod settings: changed from what the game started with, it says to restart now", Get<Label>("Renderer", "Label/Notes")?.Text == "Restart the game to apply this.");
            await Press("Renderer", "Choices/Choice_False");
            await Press("On", "Choices/Choice_False");
            Check("Mod settings: one setting turns another off at once, with the reason", Get<Button>("Tempo", "Choices/Choice_Fastest") is { Disabled: true }
                && Get<Label>("Tempo", "Label/Why") is { Visible: true, Text: "Turn it on first." });
            await Press("On", "Choices/Choice_True");
            Check("Mod settings: and on again", Get<Button>("Tempo", "Choices/Choice_Fastest") is { Disabled: false } && Get<Label>("Tempo", "Label/Why") is { Visible: false });
            Check("Mod settings: a value between two steps is shown as it is", Get<Label>("Minutes", "Slider/Number")?.Text == "7");
            if (Get<HSlider>("Minutes", "Slider/Bar") is { } bar)
            {
                bar.Value = 43;
                bar.EmitSignal(Godot.Slider.SignalName.DragEnded, true);
            }
            Check("Mod settings: the slider keeps to its steps", TwoPage.Minutes == 45, $"{TwoPage.Minutes}");
            await Press("Hold", "Key");
            var asking = Get<Button>("Hold", "Key")?.Text;
            menu.GetViewport().PushInput(new InputEventKey { Keycode = Key.Down, Pressed = true });
            await Wait(menu, 0.2);
            Check("Mod settings: a key's button takes the next key, an arrow too", asking == "Press a key.." && TwoPage.Hold == Key.Down && Get<Button>("Hold", "Key")?.Text == "Down", $"{asking}, {TwoPage.Hold}");

            // A checklist.
            CheckBox? Tick(string value, int at = 0) => Dialog()?.FindChildren("*", "CheckBox", true, false).OfType<CheckBox>().Where(b => b.GetMeta(ControlPanel.ValueMeta, "").AsString() == value).ElementAtOrDefault(at);
            Node? Group(string name) => Dialog()?.FindChildren("*", "HBoxContainer", true, false).FirstOrDefault(g => g.GetMeta(ControlPanel.ValueMeta, "").AsString() == name);
            Check("Checklist: its row has how many are ticked, one under two headings counted once", Get<Button>("Allowed", "ListButton")?.Text == "4 of 34", Get<Button>("Allowed", "ListButton")?.Text ?? "none");
            await Press("Allowed", "ListButton");
            Check("Checklist: a long one starts folded, each heading with its count", Tick("nest") == null && Group("Act 1 / Bosses")?.GetNode<Button>("FoldButton").Text.Contains("Bosses  (2 of 2)") == true
                && Get<Label>("Total")?.Text == "4 of 34", Group("Act 1 / Bosses")?.GetNode<Button>("FoldButton").Text ?? "no group");
            foreach (var group in new[] { "Act 1 / Events", "Act 2 / Events", "Act 1 / Bosses" })
                if (Group(group)?.GetNode<Button>("FoldButton") is { } fold)
                    Click(fold);
            await Wait(menu, 0.2);
            await Capture(menu, outDir, "73-checklist");
            if (Tick("nest") is { } nest)
                nest.ButtonPressed = false;
            await Wait(menu, 0.1);
            Check("Checklist: a tick sets it, in both places it's listed", !TwoPage.Allowed.Contains("nest") && Tick("nest", 1) is { ButtonPressed: false } && Get<Label>("Total")?.Text == "3 of 34");
            if (Group("Act 1 / Bosses")?.GetNode<Button>("NoneButton") is { } none)
                Click(none);
            await Wait(menu, 0.2);
            Check("Checklist: a refused change goes back and says why", TwoPage.Allowed.Contains("boss1") && Tick("boss1") is { ButtonPressed: true } && Get<Label>("NotSaved") is { Visible: true, Text: "One boss has to stay." });
            if (Group("Act 2 / Events")?.GetNode<Button>("AllButton") is { } all)
                Click(all);
            await Wait(menu, 0.2);
            Check("Checklist: All ticks a whole heading", TwoPage.Allowed.Count == 34 && Get<Label>("NotSaved") is { Visible: false }, $"{TwoPage.Allowed.Count}");
            if (Get<LineEdit>("Find") is { } find)
            {
                find.Text = "nibbit";
                find.EmitSignal(LineEdit.SignalName.TextChanged, find.Text);
            }
            await Wait(menu, 0.2);
            Check("Checklist: searching opens what it finds and hides the rest", Tick("nibbit") is { } hit && hit.IsVisibleInTree() && Tick("boss1")?.IsVisibleInTree() == false);
            if (Get<LineEdit>("Find") is { } again)
            {
                again.Text = "event 1";
                again.EmitSignal(LineEdit.SignalName.TextChanged, again.Text);
            }
            if (Group("Act 2 / Events")?.GetNode<Button>("NoneButton") is { } found)
                Click(found);
            await Wait(menu, 0.2);
            Check("Checklist: while searching, None is for what's found", !TwoPage.Allowed.Contains("e1") && !TwoPage.Allowed.Contains("e19") && TwoPage.Allowed.Contains("e2") && TwoPage.Allowed.Contains("nest"), $"{TwoPage.Allowed.Count}");
            TwoPage.Allowed = [.. page.Settings.First(s => s.Key == "Allowed").Options().Select(o => o.Value)];
            ControlPanel.Back();
            await Wait(menu, 0.2);
            Check("Control Panel: back goes to the mod's settings, then the panel, then closes", Get<Button>("Allowed", "ListButton")?.Text == "34 of 34");
            ControlPanel.Back();
            await Wait(menu, 0.2);
            var atPanel = Get<Node>("SmmTestTwo_Wipe") != null;
            ControlPanel.Back();
            Check("Control Panel: the panel, then closed", atPanel && !ControlPanel.IsOpen);

            await TestController(menu, screen, outDir, page, Get<Control>);
        }
        finally
        {
            PanelFocus.TestDirectional = false;
            ControlPanel.TestLongAfter = 10;
            ControlPanel.Close();
            ModPages.TestRemove(page);
            ModPages.TestRemove(second);
            MadePage.Slow = new();
        }
    }

    // With the actions the game makes of a controller's buttons.
    static async Task TestController(Node menu, NModdingScreen screen, string outDir, ModPages.Page page, Func<string, string?, Control?> get)
    {
        var viewport = menu.GetViewport();
        Control? Focus() => viewport.GuiGetFocusOwner();
        string At() => Focus() is { } owner ? $"{owner.GetParent()?.GetParent()?.Name}/{owner.GetParent()?.Name}/{owner.Name}" : "nothing";
        void Send(string action, bool pressed) => viewport.PushInput(new InputEventAction { Action = action, Pressed = pressed });
        async Task Button(string action)
        {
            Send(action, true);
            await Wait(menu, 0.05);
            Send(action, false);
            await Wait(menu, 0.2);
        }
        PanelFocus.TestDirectional = true;
        TwoPage.Empty = false;
        var under = new Godot.Button { Name = "SmmTestUnder", FocusMode = Control.FocusModeEnum.All };
        var leaked = 0;
        under.GuiInput += input => leaked += input.IsActionType() ? 1 : 0;
        screen.AddChild(under);
        under.GrabFocus();
        try
        {
            ControlPanel.ShowSettings(screen, page);
            await Wait(menu, 0.3);
            Check("Controller: a dialog has the focus from the start", Focus() == get("On", "Choices/Choice_True"), At());
            await Button("ui_right");
            var right = At();
            await Button("ui_select");
            Check("Controller: right, then select: the next choice, which keeps the focus", right.EndsWith("On/Choices/Choice_False") && !TwoPage.On && Focus() == get("On", "Choices/Choice_False"), $"{right}, then {At()}");
            await Button("ui_down");
            Check("Controller: down skips what's blocked", At().Contains("Minutes/Slider/Bar"), At());
            TwoPage.Minutes = 45;
            await Button("ui_right");
            Check("Controller: right on a slider moves it a step and sets it", TwoPage.Minutes % 5 == 0 && TwoPage.Minutes > 45 && At().Contains("Minutes/Slider/Bar"), $"{TwoPage.Minutes}, {At()}");
            await Button("ui_up");
            await Button("ui_left");
            await Button("ui_select");
            Check("Controller: back up and on again", TwoPage.On, At());
            await Capture(menu, outDir, "74-controller");

            under.GrabFocus(); // as the game does when a controller is picked up
            await Wait(menu, 0.2);
            Check("Controller: the focus doesn't stray to the screen under the dialog", Focus() is { } kept && kept != under && menu.GetTree().Root.GetNode(ControlPanel.Name).IsAncestorOf(kept), At());

            leaked = 0;
            Send("ui_cancel", true);
            await Wait(menu, 0.1);
            var still = ControlPanel.IsOpen;
            Send("ui_cancel", false);
            await Wait(menu, 0.3);
            Check("Controller: cancel closes it when it's let go, and none of it reaches the screen under it", still && !ControlPanel.IsOpen && leaked == 0, $"open at the press {still}, leaked {leaked}");
            Check("Controller: what had the focus has it back", Focus() == under, At());

            ControlPanel.Show(screen);
            await Wait(menu, 0.3);
            get("SmmTestTwo_Wipe", "Row/RunButton")?.GrabFocus();
            var wiped = TwoPage.Wiped;
            await Button("ui_select");
            Check("Controller: a question has Cancel chosen", Focus() == get("NoButton", null), At());
            await Button("ui_select");
            Check("Controller: cancelled, the focus is where it was in the panel", TwoPage.Wiped == wiped && Focus() == get("SmmTestTwo_Wipe", "Row/RunButton"), At());
            ControlPanel.Close();
            await Wait(menu, 0.2);

            PanelFocus.TestDirectional = false;
            ControlPanel.Show(screen);
            await Wait(menu, 0.2);
            Check("Controller: with the mouse, no button takes the focus", get("SmmTestTwo_Wipe", "Row/RunButton") is { FocusMode: Control.FocusModeEnum.None });
        }
        finally
        {
            ControlPanel.Close();
            under.QueueFree();
        }
    }
}
