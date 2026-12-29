using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;

namespace SpireModManager;

// The self-test's checks of the mods' own pages: reading one and saving its settings (ModPages), then the Control Panel
// and the settings dialog (ControlPanel), used as a player would.
static partial class SelfTest
{
    enum Pace { Slow, Normal, Fast, Faster, Fastest }

    // A mod's page with one of everything. Nested, so it isn't taken for our own (ModPages.Load).
    static class MadePage
    {
        [DisplayName("Skip the intro"), Description("Goes straight to the main menu."), Category("Startup")] public static bool SkipIntro { get; set; } = true;
        [Category("Play")] public static Pace GameSpeed { get; set; } = Pace.Normal;
        [Range(0, 10), Category("Play")] public static int ExtraCards { get; set; } = 3;
        [Range(0.5, 2.0), Category("Play")] public static double Scale { get; set; } = 1;
        [AllowedValues("Red", "Blue"), Category("Play")] public static string Colour { get; set; } = "Red";
        [Category("Play")] public static string name { get; set; } = "Ironclad"; // as a manifest's, for the game's scan of the folder
        [Category("Play")] public static int Seed { get; set; } = 42;
        public static bool Fixed { get; } = true;
        public static bool OurOwn { get; private set; } = true;
        public static List<int> NotASetting { get; set; } = [];

        public static int Told;
        static void SettingsChanged() => Told++;
        static string Translate(string text) => text == "Skip the intro" ? "Skip the opening" : text;

        public static TaskCompletionSource<string> Slow = new();
        [DisplayName("Copy the save"), Description("Takes a moment.")] public static Task<string> CopySave() => Slow.Task;
        [DisplayName("Break")] public static void Break() => throw new InvalidOperationException("made up");
        [DisplayName("Quiet")] public static void Quiet() { }
        public static void NotAnAction() { }
        [DisplayName("Not this one")] public static void TakesSomething(int number) => Told = number;

        public static void Fresh() => (SkipIntro, GameSpeed, ExtraCards, Scale, Colour, name, Seed, Told) = (true, Pace.Normal, 3, 1, "Red", "Ironclad", 42, 0);
    }

    static async Task TestControlPanel(Node menu, NModdingScreen screen, string outDir)
    {
        var root = Path.Combine(outDir, "pages");
        var backups = Path.Combine(root, "backups");
        Mod Made(string folder) => new()
        {
            path = Path.Combine(root, folder), modSource = ModSource.ModsDirectory, state = ModLoadState.Loaded,
            manifest = new ModManifest { id = "SmmTestPage", name = "Test Page", author = "Someone Careful" },
        };
        ModPages.Page Read(string folder = "mod")
        {
            MadePage.Fresh();
            return ModPages.Read(Made(folder), typeof(MadePage), backups) ?? throw new InvalidOperationException("no page read");
        }
        ModPages.Setting Of(ModPages.Page page, string key) => page.Settings.First(s => s.Key == key);

        // What's read from the class.
        var page = Read();
        var keys = page.Settings.Select(s => s.Key).ToList();
        Check("Mod pages: the settings are the public properties of the types we know, in the class's order",
            keys.SequenceEqual(["SkipIntro", "GameSpeed", "ExtraCards", "Scale", "Colour", "name", "Seed"]), string.Join(", ", keys));
        Check("Mod pages: the actions are the named methods that take nothing, in the class's order",
            page.Actions.Select(a => a.Key).SequenceEqual(["CopySave", "Break", "Quiet"]), string.Join(", ", page.Actions.Select(a => a.Key)));
        Check("Mod pages: a label is the [DisplayName], in the mod's own translation, or the property's name in words",
            page.Say(Of(page, "SkipIntro").Label) == "Skip the opening" && Of(page, "ExtraCards").Label == "Extra Cards", Of(page, "ExtraCards").Label);
        Check("Mod pages: the mod is told once its settings are loaded; nothing is written until one changes", MadePage.Told == 1 && !File.Exists(page.File), $"told {MadePage.Told}");
        Check("Mod pages: our own page is read as any mod's is", ModPages.All.Any(p => p.Id == ModEntry.ModId && p.Actions.Count == 3), string.Join(", ", ModPages.All.Select(p => p.Id)));
        Check("Mod pages: the mod report names the game's version and our mod", ModMenuPage.Report() is var report && report.StartsWith("Slay the Spire 2 v") && report.Contains(ModEntry.ModId),
            ModMenuPage.Report().Split('\n')[0]);

        // Saving: in the mod's folder, read back on the next start.
        var saved = ModPages.Set(page, Of(page, "GameSpeed"), Pace.Fast) && ModPages.Set(page, Of(page, "ExtraCards"), 99) && ModPages.Set(page, Of(page, "name"), "Silent")
            && ModPages.Set(page, Of(page, "Scale"), 1.5);
        Check("Mod pages: a change is saved in the mod's own folder, a number kept in its range", saved && page.File == Path.Combine(root, "mod", "SmmTestPage.settings.json")
            && File.Exists(page.File) && MadePage.ExtraCards == 10, $"{page.File}, {MadePage.ExtraCards}");
        Check("Mod pages: a value that isn't one of the choices is refused", !ModPages.Set(page, Of(page, "Colour"), "Green") && MadePage.Colour == "Red", MadePage.Colour);
        using (var stream = File.OpenRead(page.File))
        {
            var manifest = ModManifest.ReadFromStream(stream, out _);
            Check("Mod pages: the game's scan of the folder doesn't take the file for a manifest, with a setting called name in it",
                manifest is { id: null, name: null, author: null, description: null, version: null }, $"{manifest?.id}, {manifest?.name}");
        }
        page = Read();
        Check("Mod pages: the next start has the saved values, the rest as the mod has them", (MadePage.GameSpeed, MadePage.ExtraCards, MadePage.name, MadePage.Scale, MadePage.SkipIntro)
            == (Pace.Fast, 10, "Silent", 1.5, true), $"{MadePage.GameSpeed}, {MadePage.ExtraCards}, {MadePage.name}, {MadePage.Scale}");

        // Steam replaced the mod's folder: our copy, written back.
        Directory.Delete(Path.Combine(root, "mod"), recursive: true);
        page = Read();
        Check("Mod pages: with the mod's folder gone, the settings come back from our copy", MadePage.GameSpeed == Pace.Fast && File.Exists(page.File), $"{MadePage.GameSpeed}");

        // Edited by hand: values that don't fit, a setting this version doesn't have, then a broken file.
        File.WriteAllText(page.File, """{ "settings": { "GameSpeed": "Sideways", "ExtraCards": "many", "Colour": "Blue", "FromLater": 7 } }""");
        page = Read();
        Check("Mod pages: saved values that don't fit leave the mod's own, the others apply", (MadePage.GameSpeed, MadePage.ExtraCards, MadePage.Colour) == (Pace.Normal, 3, "Blue"),
            $"{MadePage.GameSpeed}, {MadePage.ExtraCards}, {MadePage.Colour}");
        ModPages.Set(page, Of(page, "Seed"), 7);
        Check("Mod pages: a setting this version of the mod doesn't have is kept in the file", (int?)JsonNode.Parse(File.ReadAllText(page.File))?["settings"]?["FromLater"] == 7, File.ReadAllText(page.File));
        File.WriteAllText(page.File, "{ \"settings\": { \"Seed\": 8, ");
        page = Read();
        Check("Mod pages: a broken file is kept aside and our copy read instead", MadePage.Seed == 7 && File.Exists(page.File + ".broken"), $"seed {MadePage.Seed}");
        File.Delete(page.File);
        Directory.Delete(Path.Combine(root, "mod"), recursive: true);
        File.WriteAllText(Path.Combine(root, "mod"), "in the way"); // no folder can be made there
        Check("Mod pages: with the mod's folder not writable, our copy still saves", ModPages.Set(page, Of(page, "Seed"), 9) && File.ReadAllText(page.Backup).Contains('9'), File.ReadAllText(page.Backup));
        File.Delete(Path.Combine(root, "mod"));

        // The dialogs.
        page = Read();
        ModPages.TestAdd(page);
        try
        {
            Control? Panel(string path) => menu.GetTree().Root.GetNodeOrNull(ControlPanel.Name) is { } layer ? layer.FindChild(path.Split('/')[0], owned: false) is { } at
                ? path.Contains('/') ? at.GetNodeOrNull<Control>(path[(path.IndexOf('/') + 1)..]) : at as Control : null : null;
            async Task Press(string path)
            {
                if (Panel(path) is BaseButton { Disabled: false } button)
                    Click(button);
                else
                    Results.Add($"FAIL Control Panel: nothing to press at {path}");
                await Wait(menu, 0.2);
            }
            var open = screen.GetNodeOrNull<Control>(ControlPanel.ButtonName);
            Check("Control Panel: its button is on our page", open is { Visible: true }, $"{open}");
            await TestFindPlayers(menu, screen, outDir);
            if (open is MegaCrit.Sts2.Core.Nodes.GodotExtensions.NButton opener)
                Click(opener);
            else
                ControlPanel.Show(screen);
            await Wait(menu, 0.3);
            Check("Control Panel: every mod with a page, its actions and the way to its settings", Panel("SmmTestPage_CopySave") != null && Panel("SmmTestPage_Break") != null
                && Panel("Head_SmmTestPage/SettingsButton") != null && Panel($"{ModEntry.ModId}_CopyReport") != null && Panel($"Head_{ModEntry.ModId}/SettingsButton") == null);

            await Press("SmmTestPage_CopySave/Row/RunButton");
            Check("Control Panel: while one runs, none can be started", Panel("SmmTestPage_CopySave/Row/RunButton") is Button { Disabled: true, Text: "Running.." }
                && Panel("SmmTestPage_Break/Row/RunButton") is Button { Disabled: true });
            await Capture(menu, outDir, "60-control-panel-running");
            MadePage.Slow.SetResult("Copied progress for 1 profile.");
            await Wait(menu, 0.3);
            Check("Control Panel: what the action says when it's done", Panel("SmmTestPage_CopySave/Result") is Label { Text: "Copied progress for 1 profile." });
            await Press("SmmTestPage_Break/Row/RunButton");
            Check("Control Panel: an action that throws says so, and the panel goes on", Panel("SmmTestPage_Break/Result") is Label { Text: "Failed: made up" }
                && Panel("SmmTestPage_Quiet/Row/RunButton") is Button { Disabled: false });
            await Press("SmmTestPage_Quiet/Row/RunButton");
            Check("Control Panel: one that says nothing is done", Panel("SmmTestPage_Quiet/Result") is Label { Text: "Done." });
            await Capture(menu, outDir, "61-control-panel");

            MadePage.Slow = new();
            await Press("SmmTestPage_CopySave/Row/RunButton");
            ControlPanel.Close();
            MadePage.Slow.SetResult("Late.");
            await Wait(menu, 0.2);
            var stayedClosed = !ControlPanel.IsOpen;
            ControlPanel.Show(screen);
            await Wait(menu, 0.2);
            Check("Control Panel: closed while one runs, it stays closed, and says what came of it when opened again", stayedClosed && Panel("SmmTestPage_CopySave/Result") is Label { Text: "Late." });

            await Press("Head_SmmTestPage/SettingsButton");
            await Capture(menu, outDir, "62-mod-settings");
            await Press("SkipIntro/Choices/Choice_False");
            await Press("GameSpeed/Choices/Choice_Fastest");
            Check("Mod settings: a press sets it and lights the choice", !MadePage.SkipIntro && MadePage.GameSpeed == Pace.Fastest
                && Panel("GameSpeed/Choices/Choice_Fastest") is Button lit && lit.ThemeTypeVariation == "Sts2Primary", $"{MadePage.SkipIntro}, {MadePage.GameSpeed}");
            if (Panel("ExtraCards/Slider/Bar") is HSlider bar)
            {
                bar.Value = 6;
                var moving = MadePage.ExtraCards;
                bar.EmitSignal(Godot.Slider.SignalName.DragEnded, true);
                Check("Mod settings: a slider sets when it's let go, its number following", moving == 3 && MadePage.ExtraCards == 6 && Panel("ExtraCards/Slider/Number") is Label { Text: "6" },
                    $"{moving}, then {MadePage.ExtraCards}");
            }
            else
                Results.Add("FAIL Mod settings: no slider for a number with a range");
            if (Panel("Seed/Text") is LineEdit seed && Panel("name/Text") is LineEdit named)
            {
                seed.Text = "not a number";
                seed.EmitSignal(LineEdit.SignalName.TextSubmitted, seed.Text);
                Check("Mod settings: a number that isn't one goes back", MadePage.Seed == 9 && seed.Text == "9", $"{MadePage.Seed}, \"{seed.Text}\"");
                named.Text = "Defect";
            }
            else
                Results.Add("FAIL Mod settings: no text boxes");
            await Capture(menu, outDir, "63-mod-settings-changed");
            ControlPanel.Close();
            Check("Mod settings: closing sets what was typed", MadePage.name == "Defect" && File.ReadAllText(page.File).Contains("Defect"), MadePage.name);

            ControlPanel.ShowSettings(screen, page);
            await Wait(menu, 0.2);
            await Press("ResetButton");
            await Press("YesButton");
            Check("Mod settings: Reset puts the mod's own values back, in the file too", (MadePage.SkipIntro, MadePage.GameSpeed, MadePage.ExtraCards, MadePage.name, MadePage.Seed)
                == (true, Pace.Normal, 3, "Ironclad", 42) && !File.ReadAllText(page.File).Contains("Defect"), File.ReadAllText(page.File));
            Check("Mod settings: the info panel's Settings button opens them for a mod that has some", page.Mod is { } itsMod && SettingsLink.For(itsMod) is { Library: SettingsLink.Library.ModMenu });

            // The pause menu, as a run alone builds it (made here on the main menu, with a run's network service).
            var run = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            var service = HarmonyLib.AccessTools.Property(typeof(MegaCrit.Sts2.Core.Runs.RunManager), nameof(run.NetService));
            var was = run.NetService;
            var pause = ModEntry.Load<PackedScene>("res://scenes/screens/pause_menu/pause_menu.tscn")?.Instantiate<Control>();
            try
            {
                service.SetValue(run, new MegaCrit.Sts2.Core.Multiplayer.NetSingleplayerGameService());
                menu.GetTree().Root.AddChild(pause);
                await Wait(menu, 0.3);
                var buttons = pause?.GetNode("%ButtonContainer");
                var mods = buttons?.GetNodeOrNull<MegaCrit.Sts2.Core.Nodes.GodotExtensions.NButton>(ControlPanel.ButtonName);
                Check("Pause menu: Mods, right under Settings", mods != null && mods.GetIndex() == buttons?.GetNode("Settings").GetIndex() + 1, $"{mods}");
                await Capture(menu, outDir, "64-pause-menu");
                if (mods != null)
                    Click(mods);
                await Wait(menu, 0.3);
                Check("Pause menu: Mods opens the Control Panel", ControlPanel.IsOpen && Panel("SmmTestPage_Quiet") != null);
                await Capture(menu, outDir, "65-pause-menu-control-panel");
                pause?.GetParent().RemoveChild(pause);
                await Wait(menu, 0.1);
                Check("Pause menu: leaving it closes the panel", !ControlPanel.IsOpen);
            }
            finally
            {
                pause?.QueueFree();
                service.SetValue(run, was);
            }
        }
        finally
        {
            ControlPanel.Close();
            ModPages.TestRemove(page);
        }
    }
}
