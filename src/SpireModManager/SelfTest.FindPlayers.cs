using Godot;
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
            ControlPanel.Close();
        }
    }
}
