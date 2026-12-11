using Godot;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;

namespace SpireModManager;

// Links and folders. The Workshop's rules (megacrit.com/sts2-mod-rules) don't let a mod start another program, the
// system's file browser included: OS.ShellOpen and Process get an upload rejected.
static class Links
{
    // A web page, through the game (ModHelper.OpenLink, new in v0.115.0); copied where the game can't open it.
    public static void Open(string url)
    {
        if (typeof(ModHelper).GetMethod("OpenLink", [typeof(string)])?.Invoke(null, [url]) is not true)
            Copy(url);
    }

    // To paste, with a message that says what was copied.
    public static void Copy(string text)
    {
        DisplayServer.ClipboardSet(text);
        if (NGame.Instance is { } game)
            Sts2Ui.Ui.Toast(game, Menus.Format("SPIRE_MOD_MANAGER.COPIED_TEXT", ("text", text)));
    }
}
