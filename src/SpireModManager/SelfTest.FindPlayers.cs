using Godot;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;

namespace SpireModManager;

// The self-test's checks of our own Find co-op players button: its link is only asked for when it's pressed, by mouse or
// controller, and its words are true where the game can't open links. No link is really opened (Links.TestOpen).
static partial class SelfTest
{
    static async Task TestFindPlayers(Node menu, NModdingScreen screen, string outDir)
    {
        var asked = new List<string>();
        CanvasLayer? Dialog() => menu.GetTree().Root.GetNodeOrNull<CanvasLayer>(ControlPanel.Name);
        T? Get<T>(string path) where T : Node => Dialog()?.FindChild($"{ModEntry.ModId}_FindPlayers", owned: false)?.GetNodeOrNull<T>(path);
        bool Says(string text) => Get<Node>("Row/Label")?.GetChildren().OfType<Label>().Any(l => l.Text == text) == true;
        var root = Path.Combine(outDir, "last-pages");
        var others = Enumerable.Range(0, 13).Select(n => ModPages.Read(new Mod
        {
            path = Path.Combine(root, $"{n}"), modSource = ModSource.ModsDirectory, state = ModLoadState.Loaded,
            manifest = new ModManifest { id = $"SmmTestLast{n}", name = $"Zz Test {n}", author = "Someone Careful" },
        }, typeof(SaveButtonPage), Path.Combine(root, "backups"))).OfType<ModPages.Page>().ToList();
        (Links.TestOpen, Links.TestCanOpen) = (url => { asked.Add(url); return Links.TestCanOpen; }, true);
        try
        {
            ControlPanel.Show(screen);
            await Wait(menu, 0.3);
            Check("Find co-op players: a row of ours, and nothing asked for by showing it", Says("Find co-op players")
                && Says("Opens our Discord, which has a party finder for Slay the Spire 2.") && asked.Count == 0, string.Join(", ", asked));
            if (Get<BaseButton>("Row/RunButton") is { } run)
                Click(run);
            await Wait(menu, 0.3);
            Check("Find co-op players: pressed once, the invite is opened once", asked.SequenceEqual([ModMenuPage.Discord]) && Get<Label>("Result")?.Text == "Opened.",
                $"{string.Join(", ", asked)}, {Get<Label>("Result")?.Text}");
            await Capture(menu, outDir, "79-find-players");

            // With a controller: the focus on it, and accept pressed and let go.
            PanelFocus.TestDirectional = true;
            ControlPanel.Close();
            ControlPanel.Show(screen);
            await Wait(menu, 0.3);
            var button = Get<BaseButton>("Row/RunButton");
            button?.GrabFocus();
            await Wait(menu, 0.1);
            var focused = button != null && button.HasFocus();
            foreach (var pressed in new[] { true, false })
                button?.EmitSignal(Control.SignalName.GuiInput, new InputEventAction { Action = "ui_select", Pressed = pressed });
            await Wait(menu, 0.3);
            Check("Find co-op players: with a controller too", focused && asked.Count == 2, $"focus {focused}, asked {asked.Count}");
            PanelFocus.TestDirectional = false;

            // Under every other mod's, after a line; and found by its own words, not SSMM's name.
            foreach (var page in others)
                ModPages.TestAdd(page);
            ControlPanel.Close();
            ControlPanel.Show(screen);
            await Wait(menu, 0.3);
            var row = Get<Control>(".");
            Check("Find co-op players: the very last entry, below every other mod's", row != null && row.GetIndex() == row.GetParent().GetChildCount() - 1
                && row.GetParent().GetChild(row.GetIndex() - 1) is HSeparator && Dialog()?.FindChild("Head_SmmTestLast12", owned: false) != null, $"{row?.GetIndex()} of {row?.GetParent().GetChildCount()}");
            if (Dialog()?.FindChild("Find", owned: false) is LineEdit find)
            {
                find.Text = "co-op players";
                find.EmitSignal(LineEdit.SignalName.TextChanged, find.Text);
                Check("Find co-op players: the panel's search finds it alone", row?.GetParent().GetChildren().OfType<Control>().Count(c => c.Visible && c is not HSeparator) == 1 && row.Visible);
            }
            else
                Results.Add("FAIL Find co-op players: no search box with 13 mods");
            foreach (var page in others)
                ModPages.TestRemove(page);

            Links.TestCanOpen = false;
            ControlPanel.Close();
            ControlPanel.Show(screen);
            await Wait(menu, 0.3);
            Check("Find co-op players: says it copies the link where the game can't open one", Says("Copies the link to our Discord, which has a party finder for Slay the Spire 2."));
            if (Get<BaseButton>("Row/RunButton") is { } copy)
                Click(copy);
            await Wait(menu, 0.3);
            Check("Find co-op players: and then does", Get<Label>("Result")?.Text == "Copied the link. Paste it into your web browser.", Get<Label>("Result")?.Text ?? "none");
        }
        finally
        {
            (Links.TestOpen, Links.TestCanOpen, PanelFocus.TestDirectional) = (null, true, false);
            foreach (var page in others)
                ModPages.TestRemove(page);
            ControlPanel.Close();
        }
    }
}
