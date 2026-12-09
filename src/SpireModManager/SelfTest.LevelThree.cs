using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Godot;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;
using ModMenu;

#pragma warning disable CS0649 // fields only SSMM sets, or that it has to leave alone

namespace SpireModManager;

// The self-test's checks of level 3 of the contract (docs/MOD-PAGES.md): settings in a class or an object the mod already
// has, which its page points at with [SettingsIn].
static partial class SelfTest
{
    // A mod's settings as they were before it had a page.
    static class Tuning
    {
        public static bool FastMap = true;
        [Range(0, 5), Setting(BlockedBy = nameof(WhyNoSlots))] public static int extraPotionSlots = 1;
        public static float Shake { get; set; } = 0.5f; // where it's written, among the fields
        public static Color map_tint = Colors.Red;
        [Category("Rooms"), Setting(Choices = nameof(AllRooms), Check = nameof(WhyNotRooms))] public static HashSet<string> Allowed = ["nest", "boss"];
        [JsonIgnore] public static int Session = 3;
        public static bool Coded { get => FastMap; set => FastMap = value; } // after the fields
        public const int Most = 5;
        public static readonly bool Fixed = true;
        [Browsable(false)] public static List<string> Names = [];
        internal static bool Loaded;
        static string? WhyNoSlots() => FastMap ? null : "Needs the fast map.";
        static IEnumerable<(string, string, string)> AllRooms() => [("nest", "Nest", ""), ("boss", "Boss", "")];
        static string? WhyNotRooms(HashSet<string> next) => next.Contains("boss") ? null : "The boss stays.";
    }

    sealed class Kept
    {
        public bool Shown = true;
        [DefaultValue(5)] public int Bars { get; set; } = 5;
        public static bool Shared;
    }

    static class ThreePage
    {
        internal static Kept? Now = new();
        internal static int Told, ApiAtSource = -1;
        internal static int MenuApi { get; private set; }
        public static bool Before { get; set; }
        [SettingsIn, Category("Tuning")] public static Type Options { get { if (ApiAtSource < 0) ApiAtSource = MenuApi; return typeof(Tuning); } }
        [SettingsIn, JsonIgnore, JsonPropertyName("kept")] public static Kept? Config => Now;
        public static bool after { get; set; }
        static void SettingsChanged() => Told++;

        public static void Fresh()
        {
            (Before, after, Now, Told) = (false, false, new(), 0);
            (Tuning.FastMap, Tuning.extraPotionSlots, Tuning.Shake, Tuning.map_tint, Tuning.Allowed, Tuning.Session) = (true, 1, 0.5f, Colors.Red, ["nest", "boss"], 3);
        }
    }

    static class KeptPage
    {
        [SettingsIn, JsonIgnore] public static Kept? Config => ThreePage.Now;
    }

    static class OnePage
    {
        public static int Players { get; set; } = 4;
    }

    static class Inside { internal static bool Fast = true; internal static int Slots = 1; }
    static class Mixed { public static bool A = true; public static List<string> Names = []; public static long Big; [Range(0, 3)] internal static int Hidden; }
    struct Boxed { public bool A; }

    static class ThreeBadPage
    {
        [SettingsIn] public static Type Internals => typeof(Inside);
        [SettingsIn] public static Type Mix => typeof(Mixed);
        [SettingsIn] public static Kept? Missing => null;
        [SettingsIn] public static bool Single { get; set; }
        [SettingsIn] public static Boxed Box => default;
        [SettingsIn] public static Type Throws => throw new InvalidOperationException("made up");
        [SettingsIn] internal static Type NotPublic => typeof(Mixed);
        [Setting] public static Kept? WrongAttribute => null;
        [SettingsIn, JsonPropertyName("Mix")] public static Type Clash => typeof(Mixed);
    }

    static async Task TestLevelThree(Node menu, NModdingScreen screen, string outDir)
    {
        var root = Path.Combine(outDir, "three-pages");
        var backups = Path.Combine(root, "backups");
        Mod Made(string id) => new()
        {
            path = Directory.CreateDirectory(Path.Combine(root, id)).FullName, modSource = ModSource.ModsDirectory, state = ModLoadState.Loaded,
            manifest = new ModManifest { id = id, name = "Level Three", author = "Someone Careful" },
        };
        var mod = Made("SmmTestThree");
        ModPages.Page Read()
        {
            ThreePage.Fresh();
            return ModPages.Read(mod, typeof(ThreePage), backups) ?? throw new InvalidOperationException("no page read");
        }
        ModPages.Setting Of(ModPages.Page from, string key) => from.Settings.First(s => s.Key == key);
        JsonNode? InFile(ModPages.Page from, string key) => JsonNode.Parse(File.ReadAllText(from.File))?["settings"]?[key];

        var page = Read();
        Check("Level 3: nothing to say about a page as it should be", page.Problems.Count == 0, string.Join(" | ", page.Problems));
        string[] keys = ["Before", "Options.FastMap", "Options.extraPotionSlots", "Options.Shake", "Options.map_tint", "Options.Allowed", "Options.Session", "Options.Coded", "Config.Shown", "Config.Bars", "after"];
        Check("Level 3: a class's and an object's public fields and properties are settings, where the page points at them and in the order written",
            page.Settings.Select(s => s.Key).SequenceEqual(keys), string.Join(", ", page.Settings.Select(s => s.Key)));
        Check("Level 3: labelled with their names in words; the page's own labels are as they were", Of(page, "Options.extraPotionSlots").Label == "Extra Potion Slots" && Of(page, "Options.map_tint").Label == "Map Tint"
            && Of(page, "after").Label == "after", $"{Of(page, "Options.map_tint").Label}, {Of(page, "after").Label}");
        Check("Level 3: under the page's heading for them, or their own", Of(page, "Options.FastMap").Heading == "Tuning" && Of(page, "Options.Allowed").Heading == "Rooms" && Of(page, "Config.Shown").Heading == null);
        Check("Level 3: MenuApi is the level before a source is asked for", ThreePage.ApiAtSource == 3, $"{ThreePage.ApiAtSource}");

        // Who saves.
        var told = ThreePage.Told;
        var set = (ModPages.Set(page, Of(page, "Options.FastMap"), false), ModPages.Set(page, Of(page, "Options.map_tint"), new Color("336699")), ModPages.Set(page, Of(page, "Options.Session"), 8), ModPages.Set(page, Of(page, "Config.Shown"), false));
        Check("Level 3: a change sets the mod's own field, and tells it", set is ({ Outcome: ModPages.Outcome.Changed }, { Outcome: ModPages.Outcome.Changed }, { Outcome: ModPages.Outcome.Changed }, { Outcome: ModPages.Outcome.Changed })
            && !Tuning.FastMap && Tuning.map_tint.ToHtml(false) == "336699" && Tuning.Session == 8 && ThreePage.Now is { Shown: false } && ThreePage.Told == told + 4, $"{set}, told {ThreePage.Told - told}");
        Check("Level 3: saved under both names, a colour as its code; what the mod keeps isn't", (bool?)InFile(page, "Options.FastMap") == false && (string?)InFile(page, "Options.map_tint") == "#336699ff"
            && InFile(page, "Options.Session") == null && !File.ReadAllText(page.File).Contains("Shown"), File.ReadAllText(page.File));
        Check("Level 3: BlockedBy and Check are found in the setting's own class", ModPages.Set(page, Of(page, "Options.extraPotionSlots"), 2) is { Outcome: ModPages.Outcome.Blocked, Message: "Needs the fast map." }
            && ModPages.Set(page, Of(page, "Options.Allowed"), new HashSet<string> { "nest" }) is { Outcome: ModPages.Outcome.Blocked, Message: "The boss stays." });
        page = Read();
        Check("Level 3: the next start has them", !Tuning.FastMap && Tuning.map_tint.ToHtml(false) == "336699" && Tuning.Session == 3 && ThreePage.Now is { Shown: true }, $"{Tuning.FastMap}, {Tuning.map_tint}");

        // The object is asked for each time.
        ThreePage.Now = new Kept { Bars = 9 };
        Check("Level 3: an object the mod put in later is the one shown and set", Equals(Of(page, "Config.Bars").Value, 9) && ModPages.Set(page, Of(page, "Config.Bars"), 4) && ThreePage.Now.Bars == 4);
        ThreePage.Now.Shown = false;
        ModPages.Reset(page);
        Check("Level 3: Reset gives the class its values back, and the mod's own only where it says the default", Tuning.FastMap && Tuning.map_tint == Colors.Red && ThreePage.Now is { Bars: 5, Shown: false }, $"{Tuning.FastMap}, {ThreePage.Now.Bars}");
        ThreePage.Now = null;
        Check("Level 3: with the object gone, the default is shown and a change fails with the reason", Equals(Of(page, "Config.Bars").Value, 5)
            && ModPages.Set(page, Of(page, "Config.Bars"), 6) is { Outcome: ModPages.Outcome.Failed, Message: "Config returned nothing" });

        // Files that aren't ours.
        ThreePage.Now = new();
        var keeps = Made("SmmTestKept");
        var file = Path.Combine(keeps.path, "SmmTestKept.settings.json");
        File.WriteAllText(file, "{ broken");
        var kept = ModPages.Read(keeps, typeof(KeptPage), backups);
        Check("Level 3: where the mod saves everything itself, the file with our name isn't looked at", kept is { Settings.Count: 2 } && ModPages.Set(kept, kept.Settings[0], false)
            && File.ReadAllText(file) == "{ broken" && !File.Exists(file + ".broken"));
        var owns = Made("SmmTestOwnFile");
        file = Path.Combine(owns.path, "SmmTestOwnFile.settings.json");
        const string theirs = """{"MaxPlayers":8}""";
        File.WriteAllText(file, theirs);
        OnePage.Players = 4;
        var one = ModPages.Read(owns, typeof(OnePage), backups) ?? throw new InvalidOperationException("no page read");
        var changed = ModPages.Set(one, one.Settings[0], 6);
        OnePage.Players = 4;
        var again = ModPages.Read(owns, typeof(OnePage), backups);
        Check("Level 3: a mod's own file with our name is left as it is, its author told, and the value kept in our copy", changed && File.ReadAllText(file) == theirs && !File.Exists(file + ".broken")
            && OnePage.Players == 6 && again?.Problems.Any(p => p.Contains("isn't SSMM's")) == true, $"{changed}, {OnePage.Players}, {File.ReadAllText(file)}");
        foreach (var ours in new[] { "{}", """{"format":1}""" })
        {
            File.Delete(file + ".broken");
            File.WriteAllText(file, ours);
            ModPages.Read(owns, typeof(OnePage), backups);
            Check($"Level 3: {ours} is still one of ours that broke, kept aside", File.Exists(file + ".broken") && File.ReadAllText(file) != ours);
        }

        // Its slips.
        var bad = ModPages.Read(Made("SmmTestThreeBad"), typeof(ThreeBadPage), backups);
        string[] expected =
        [
            "Internals: nothing in Inside is a setting; its fields and properties have to be public, and not const or readonly (internal: Fast, Slots)",
            "Mix.Hidden: not a setting, because it isn't public",
            "Mix: left out, because SSMM can't show their type: Names (List`1), Big (Int64)",
            "Missing: it returned nothing when the game started, so its settings are left out",
            "Single: [SettingsIn] is for a property that returns typeof(a class) or one of your objects; for one setting use [Setting]",
            "Box: [SettingsIn] is for a property that returns typeof(a class) or one of your objects; for one setting use [Setting]",
            "Throws: it can't be read, so its settings are left out (made up)",
            "NotPublic: [SettingsIn] has to be on a public static property with a get",
            "WrongAttribute: not a setting, because its type, Kept, isn't one SSMM can show; for a class of settings use [SettingsIn]",
            "Clash.A: saved as Mix.A, as Mix.A is, so it's left out",
            "Clash.Hidden: not a setting, because it isn't public",
            "Clash: left out, because SSMM can't show their type: Names (List`1), Big (Int64)",
        ];
        Check("Level 3: each slip is said, and costs only itself", bad?.Problems.Order().SequenceEqual(expected.Order()) == true && bad.Settings.Select(s => s.Key).SequenceEqual(["Mix.A"]),
            string.Join(" | ", (bad?.Problems ?? []).Except(expected).Concat(expected.Except(bad?.Problems ?? []).Select(e => "MISSING " + e))));

        // The dialog.
        page = Read();
        ModPages.TestAdd(page);
        try
        {
            CanvasLayer? Dialog() => menu.GetTree().Root.GetNodeOrNull<CanvasLayer>(ControlPanel.Name);
            T? Get<T>(string row, string path) where T : Node => Dialog()?.FindChild(row, owned: false)?.GetNodeOrNull<T>(path);
            ControlPanel.ShowSettings(screen, page);
            await Wait(menu, 0.3);
            await Capture(menu, outDir, "75-level-three");
            if (Get<BaseButton>("Options_FastMap", "Choices/Choice_False") is { } off)
                Click(off);
            await Wait(menu, 0.2);
            Check("Level 3: pressed in the dialog, the mod's field is set, and what that blocks says so", !Tuning.FastMap && Get<Label>("Options_extraPotionSlots", "Label/Why") is { Visible: true, Text: "Needs the fast map." });
            if (Get<LineEdit>("Options_map_tint", "Color/Code") is { } code)
            {
                code.Text = "#00ff00";
                code.EmitSignal(LineEdit.SignalName.TextSubmitted, code.Text);
                Check("Mod settings: a colour's code, typed, sets it", Tuning.map_tint == new Color(0, 1, 0) && Get<ColorPickerButton>("Options_map_tint", "Color/Picker")?.Color == new Color(0, 1, 0), $"{Tuning.map_tint}");
                code.Text = "greenish";
                code.EmitSignal(LineEdit.SignalName.TextSubmitted, code.Text);
                Check("Mod settings: what isn't a colour's code goes back", code.Text == "#00ff00" && Tuning.map_tint == new Color(0, 1, 0), code.Text);
            }
            else
                Results.Add("FAIL Mod settings: no box for a colour");
        }
        finally
        {
            ControlPanel.Close();
            ModPages.TestRemove(page);
        }
    }
}
