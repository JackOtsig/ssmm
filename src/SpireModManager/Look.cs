using Godot;
using Sts2Ui;

namespace SpireModManager;

// SMM's colours in one place: the API's Palette reads them, and so do the files as they're touched (no sweeping change).
// Cream and Gold are the game's text and title colours, as the shared style (Sts2Ui) has them.
static class Look
{
    public static readonly Color Cream = new(1, 0.964706f, 0.886275f);
    public static readonly Color Gold = new(0.937f, 0.784f, 0.318f);
    public static readonly Color Navy = new(0.0756f, 0.12084f, 0.18f);
    public static readonly Color DeepNavy = new(0.05f, 0.08f, 0.12f);
    public static readonly Color Warning = new(0.6f, 0.44f, 0.06f, 0.9f);
    public static readonly Color Problem = new(0.45f, 0.1f, 0.1f, 0.6f);

    // The smallest text on the mod list's page.
    public const int Smallest = 18;

    // A panel lighter than the style's stone frame, for the list, the info panel and the bars on them: the style's text
    // box look (dark and see-through, a muted rim), with no padding of its own so what's in it stays where it was.
    public static StyleBoxFlat Inner()
    {
        var box = (StyleBoxFlat)Field().Duplicate();
        box.SetContentMarginAll(0);
        return box;
    }

    // The style's text box at rest (LineEdit "normal"), and focused (gold rim).
    public static StyleBoxFlat Field(bool focus = false) =>
        Ui.Theme.GetStylebox(focus ? "focus" : "normal", "LineEdit") as StyleBoxFlat ?? new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0.4f) };

    // A popup's box (menus, hover cards, suggestion lists): the style's slate, with a gold rim.
    public static StyleBoxFlat Popup(float margin)
    {
        var box = new StyleBoxFlat { BgColor = new Color(0.15f, 0.22f, 0.26f, 0.97f), BorderColor = new Color(Ui.Gold, 0.5f), ShadowColor = new Color(0, 0, 0, 0.4f), ShadowSize = 8 };
        box.SetBorderWidthAll(2);
        box.SetCornerRadiusAll(6);
        box.SetContentMarginAll(margin);
        return box;
    }
}
