using System.ComponentModel;
using System.Text;
using Godot;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Modding;

namespace SpireModManager;

// Our own page, read as any mod's is (ModPages).
static class ModMenuPage
{
    [DisplayName("Copy a mod report"), Description("Copies your game version, your mods and their errors, to paste when you ask for help.")]
    public static string CopyReport()
    {
        DisplayServer.ClipboardSet(Report());
        return "Copied. Paste it with Ctrl+V.";
    }

    [DisplayName("Copy the log folder's path"), Description("Paste it into your file browser's address bar. The newest log is godot.log. Logs can show your Windows user name.")]
    public static string CopyLogPath()
    {
        DisplayServer.ClipboardSet(Path.Combine(OS.GetUserDataDir(), "logs"));
        return "Copied. Paste it with Ctrl+V.";
    }

    // An invite only this button has, so who joins by it can be told apart there. Nothing is counted here.
    public const string Discord = "https://discord.gg/SFx4jETa8s";
    const string DiscordAbout = "Opens our Discord, which has a party finder for Slay the Spire 2.";

    [DisplayName("Find co-op players"), Description(DiscordAbout)]
    public static string FindPlayers() => Links.Open(Discord) ? "Opened." : "Copied the link. Paste it into your web browser.";

    // The words under it where the game can't open links.
    static string Translate(string english) =>
        english == DiscordAbout && !Links.CanOpen ? "Copies the link to our Discord, which has a party finder for Slay the Spire 2." : english;

    public static string Report()
    {
        var text = new StringBuilder($"Slay the Spire 2 {ReleaseInfoManager.Instance.ReleaseInfo?.Version ?? "(unknown version)"}, {OS.GetName()}\n");
        foreach (var mod in ModManager.Mods)
        {
            text.Append($"{mod.state}: {mod.manifest?.name} {mod.manifest?.version} ({mod.manifest?.id}, {mod.modSource}{(Compat.WorkshopId(mod) is { } item ? $" {item}" : "")})\n");
            foreach (var error in mod.errors ?? [])
                text.Append($"    {error.GetFormattedText()}\n");
        }
        foreach (var page in ModPages.All.Where(p => p.Problems.Count > 0))
        {
            text.Append($"For the author of {page.Name} ({page.Id}), about its {ModPages.ClassName}:\n");
            foreach (var problem in page.Problems)
                text.Append($"    {problem}\n");
        }
        return text.ToString();
    }
}
