using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;

namespace SpireModManager;

// The self-test's checks of pages with mistakes in them: each costs its own member at most, and its author is told.
static partial class SelfTest
{
    static class BadPage
    {
        // A good one between the bad ones.
        public static int Cards { get; set; } = 3;
        [AllowedValues(1, 2)] public static double Twice { get; set; } = 1;
        [Range(10, 0)] public static int Backwards { get; set; } = 5;
        [Range(typeof(int), "few", "many")] public static int Words { get; set; } = 5;
        [AllowedValues("a")] public static int NoneLeft { get; set; } = 5;
        [Range(0, 3)] public static int OutsideItself { get; set; } = 9;
        public static int Unreadable { get => throw new InvalidOperationException("no getting"); set { } }
        static int _stubborn = 1;
        public static int Stubborn { get => _stubborn; set => _stubborn = value == 1 ? 1 : throw new InvalidOperationException("no setting"); }
        public static double Free { get; set; } = 1;

        public static bool JustAField = true;
        [DisplayName("Half")] public static int Half { get; } = 1;
        [DisplayName("Odd")] public static DateTime Odd { get; set; }
        static void SettingChanged() { }
        static int Translate(string english) => english.Length;

        [DisplayName("Later")] public static async ValueTask<string> Later() { await Gate.Task; return "Came later."; }
        [DisplayName("Late trouble")] public static async ValueTask LateTrouble() { await Task.Yield(); throw new InvalidOperationException("late"); }
        [DisplayName("Takes")] public static void Takes(int number) => Cards = number;
        [DisplayName("Counts")] public static int Counts() => 4;
        public static TaskCompletionSource Gate = new();

        public static void Fresh() => (Cards, Twice, Backwards, Words, NoneLeft, OutsideItself, Free, _stubborn) = (3, 1, 5, 5, 5, 9, 1, 1);
    }

    static async Task TestPageCheck(Node menu, NModdingScreen screen, string outDir)
    {
        var root = Path.Combine(outDir, "bad-pages");
        var mod = new Mod
        {
            path = Path.Combine(root, "mod"), modSource = ModSource.ModsDirectory, state = ModLoadState.Loaded,
            manifest = new ModManifest { id = "SmmTestBadPage", name = "Bad Page", author = "Someone Careless" },
        };
        ModPages.Page Read()
        {
            BadPage.Fresh();
            return ModPages.Read(mod, typeof(BadPage), Path.Combine(root, "backups")) ?? throw new InvalidOperationException("no page read");
        }
        ModPages.Setting Of(ModPages.Page from, string key) => from.Settings.First(s => s.Key == key);

        var page = Read();
        Check("Page check: a setting that can't be read costs only itself",
            page.Settings.Select(s => s.Key).SequenceEqual(["Cards", "Twice", "Backwards", "Words", "NoneLeft", "OutsideItself", "Stubborn", "Free"])
            && page.Actions.Select(a => a.Key).SequenceEqual(["Later", "LateTrouble", "Counts"]),
            $"{string.Join(", ", page.Settings.Select(s => s.Key))} / {string.Join(", ", page.Actions.Select(a => a.Key))}");
        Check("Page check: a range that makes no sense is left out, not the setting", Of(page, "Backwards").Range == null && Of(page, "Words").Range == null
            && ModPages.Set(page, Of(page, "Backwards"), 40) && BadPage.Backwards == 40);
        Check("Page check: [AllowedValues] of another number type are taken as the property's", Of(page, "Twice").Choices is [1.0, 2.0]
            && ModPages.Set(page, Of(page, "Twice"), 2.0) && BadPage.Twice == 2, string.Join(", ", Of(page, "Twice").Choices ?? []));
        (string Member, string Says)[] expected =
        [
            ("JustAField", "{ get; set; }"), ("Half", "public set"), ("Odd", "DateTime"), ("Takes", "parameters"), ("Counts", "Int32"), ("SettingChanged", "SettingsChanged"),
            ("Translate", "string english"), ("Backwards", "below its maximum"), ("Words", "read as numbers"), ("NoneLeft", "no value it can use"), ("OutsideItself", "default"), ("Unreadable", "no getting"),
        ];
        var unsaid = expected.Where(e => !page.Problems.Any(p => p.StartsWith(e.Member + ":") && p.Contains(e.Says))).Select(e => e.Member).ToList();
        var extra = page.Problems.Where(p => !expected.Any(e => p.StartsWith(e.Member + ":"))).ToList();
        Check("Page check: every mistake is said, and nothing else", unsaid.Count == 0 && extra.Count == 0, $"unsaid {string.Join(", ", unsaid)}; extra {string.Join(" | ", extra)}");
        Check("Page check: two classes with the name are said", PageCheck.Of(typeof(MadePage), [typeof(MadePage), typeof(BadPage)]).Any(p => p.Contains("2 classes")));
        Check("Page check: a page as it should be has nothing to say", !PageCheck.Of(typeof(MadePage), [typeof(MadePage)]).Any(p => !p.StartsWith("Told:") && !p.StartsWith("TakesSomething:")),
            string.Join(" | ", PageCheck.Of(typeof(MadePage), [typeof(MadePage)])));
        ModPages.TestAdd(page);
        Check("Page check: the mod report tells the author", ModMenuPage.Report() is var report && report.Contains("For the author of Bad Page") && report.Contains("JustAField:"));

        // The file: a key twice, then what SSMM doesn't know at its top.
        ModPages.Set(page, Of(page, "Cards"), 6);
        File.WriteAllText(page.File, """{ "settings": { "Cards": 4, "Cards": 5 } }""");
        ModPages.TestRemove(page);
        page = Read();
        Check("Mod pages: a key written twice is a broken file: kept aside, our copy read, the page whole", BadPage.Cards == 6 && File.Exists(page.File + ".broken") && page.Actions.Count == 3, $"{BadPage.Cards}");
        File.WriteAllText(page.File, """{ "settings": {}, "settings": { "Cards": 4 } }""");
        page = Read();
        Check("Mod pages: \"settings\" written twice, the same", BadPage.Cards == 6, $"{BadPage.Cards}");
        File.WriteAllText(page.File, """{ "format": 7, "later": { "a": [1] }, "version": "x", "settings": { "Cards": 4 } }""");
        page = Read();
        ModPages.Set(page, Of(page, "Cards"), 8);
        var saved = JsonNode.Parse(File.ReadAllText(page.File));
        Check("Mod pages: what else a file has at its top is kept, a later format's number too, but none of a manifest's names",
            (int?)saved?["format"] == 7 && saved?["later"]?["a"]?.AsArray().Count == 1 && saved?["version"] == null && (int?)saved?["settings"]?["Cards"] == 8, File.ReadAllText(page.File));

        // A setter that throws.
        var refused = ModPages.Set(page, Of(page, "Stubborn"), 2);
        Check("Mod pages: a setter that throws changes nothing, and says why", refused is { Outcome: ModPages.Outcome.Failed, Message: "no setting" } && BadPage.Stubborn == 1
            && !File.ReadAllText(page.File).Contains("Stubborn"), $"{refused}");

        // In the dialogs.
        ModPages.TestAdd(page);
        try
        {
            T? Find<T>(string row, string path) where T : Node =>
                menu.GetTree().Root.GetNodeOrNull(ControlPanel.Name)?.FindChild(row, owned: false)?.GetNodeOrNull<T>(path);
            Label? Problem() => menu.GetTree().Root.GetNodeOrNull(ControlPanel.Name)?.FindChild("NotSaved", owned: false) as Label;
            async Task Type(string row, string text)
            {
                if (Find<LineEdit>(row, "Text") is not { } box)
                {
                    Results.Add($"FAIL Mod settings: no text box for {row}");
                    return;
                }
                box.Text = text;
                box.EmitSignal(LineEdit.SignalName.TextSubmitted, text);
                await Wait(menu, 0.1);
            }
            ControlPanel.ShowSettings(screen, page);
            await Wait(menu, 0.2);
            await Type("Free", "NaN");
            Check("Mod settings: a number no setting takes goes back, with nothing said about saving", Find<LineEdit>("Free", "Text")?.Text == "1" && Problem() is { Visible: false });
            await Type("Cards", "2.5");
            Check("Mod settings: 2.5 for a whole number is 3", BadPage.Cards == 3, $"{BadPage.Cards}");
            await Type("Stubborn", "2");
            Check("Mod settings: what the mod's setter threw is shown, the old value back", Problem() is { Visible: true, Text: "Failed: no setting" } && Find<LineEdit>("Stubborn", "Text")?.Text == "1",
                $"{Problem()?.Text}");
            ControlPanel.Show(screen);
            await Wait(menu, 0.2);
            if (Find<BaseButton>("SmmTestBadPage_Later", "Row/RunButton") is { } run)
                Click(run);
            await Wait(menu, 0.2);
            var running = Find<Button>("SmmTestBadPage_Later", "Row/RunButton")?.Text;
            BadPage.Gate.SetResult();
            await Wait(menu, 0.2);
            Check("Control Panel: a ValueTask is waited for, and its text shown", running == "Running.." && Find<Label>("SmmTestBadPage_Later", "Result")?.Text == "Came later.", $"{running}");
            if (Find<BaseButton>("SmmTestBadPage_LateTrouble", "Row/RunButton") is { } trouble)
                Click(trouble);
            await Wait(menu, 0.3);
            Check("Control Panel: what a ValueTask throws later is shown", Find<Label>("SmmTestBadPage_LateTrouble", "Result")?.Text == "Failed: late");
        }
        finally
        {
            ControlPanel.Close();
            ModPages.TestRemove(page);
            BadPage.Gate = new();
        }
    }
}
