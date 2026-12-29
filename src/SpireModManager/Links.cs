using Godot;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;

namespace SpireModManager;

// Links and folders. The Workshop's rules (megacrit.com/sts2-mod-rules) don't let a mod start another program, the
// system's file browser included: OS.ShellOpen and Process get an upload rejected.
static class Links
{
    static readonly System.Reflection.MethodInfo? GameOpens = typeof(ModHelper).GetMethod("OpenLink", [typeof(string)]);

    // Whether this version of the game can open one for a mod.
    public static bool CanOpen =>
#if DEVTOOLS
        TestOpen != null ? TestCanOpen :
#endif
        GameOpens != null;

#if DEVTOOLS
    // Self-test: what's asked for goes here, not to a browser.
    public static Func<string, bool>? TestOpen;
    public static bool TestCanOpen = true;
#endif

    // A web page, through the game (ModHelper.OpenLink, new in v0.115.0); copied where the game can't open it. True if it
    // was opened.
    public static bool Open(string url)
    {
#if DEVTOOLS
        var opened = TestOpen != null ? TestOpen(url) : GameOpens?.Invoke(null, [url]) is true;
#else
        var opened = GameOpens?.Invoke(null, [url]) is true;
#endif
        if (!opened)
            Copy(url);
        return opened;
    }

    // To paste, with a message that says what was copied.
    public static void Copy(string text)
    {
        DisplayServer.ClipboardSet(text);
        if (NGame.Instance is { } game)
            Sts2Ui.Ui.Toast(game, Menus.Format("SPIRE_MOD_MANAGER.COPIED_TEXT", ("text", text)));
    }
}
