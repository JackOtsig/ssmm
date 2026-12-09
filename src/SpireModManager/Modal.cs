using Godot;
using Sts2Ui;

namespace SpireModManager;

// Our dialogs' frame (RelaunchCheck, ProfileShare, MissingMods, ModifiedContent, ControlPanel): a dimming layer that takes
// the page's clicks, with a centred panel in the shared mod style (Ui.Theme, which everything in it inherits). One open at a
// time; Esc and F3 close it (ShortcutsPatch.CloseOurs), and so does its owner leaving.
static class Modal
{
    // What callers count as the panel's margin either side of the column: the column is the dialog's width less two of
    // these. The style's frame can have wider margins; the panel grows by the difference, so the column keeps its width.
    public const int Side = 26;

    // Each open dialog's owner and its leave handler.
    static readonly Dictionary<string, (Node Owner, Callable Gone)> _owners = [];

#if DEVTOOLS
    // Self-test: the screen a dialog is centred in, in place of the viewport's (a headless run's is square, 1920 tall,
    // so a dialog's fit to a player's 1080 can't be seen there); null: the viewport's.
    public static Vector2? TestScreen { get; set; }
#endif

    // Opens a dialog and returns the column to fill, or null if there's nowhere to show it.
    public static VBoxContainer? Open(Node owner, string name, float width, int separation, bool page = false)
    {
        foreach (var open in _owners.Keys.ToList())
            Close(open);
        if (Root() is not { } root)
            return null;
        var layer = new CanvasLayer { Name = name, Layer = 85, ProcessMode = Node.ProcessModeEnum.Always };
        root.AddChild(layer);
        var gone = Callable.From(() => Close(name));
        owner.Connect(Node.SignalName.TreeExiting, gone, (uint)GodotObject.ConnectFlags.OneShot);
        _owners[name] = (owner, gone);
        owner.GetViewport().GuiReleaseFocus();

        // Dim everything behind, and take its clicks.
        var size = owner.GetViewport().GetVisibleRect().Size; // anchors don't size controls right under a CanvasLayer here
#if DEVTOOLS
        size = TestScreen ?? size;
#endif
        layer.AddChild(new ColorRect { Color = Ui.Backdrop, MouseFilter = Control.MouseFilterEnum.Stop, Size = size });
        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Size = size };
        layer.AddChild(center);

        // The frame is the theme's PanelContainer look.
        var look = page ? Ui.PageTheme : Ui.Theme; // the Control Panel is a page; the rest are popups
        var frame = look.GetStylebox("panel", "PanelContainer");
        var sides = frame.GetMargin(Godot.Side.Left) + frame.GetMargin(Godot.Side.Right);
        var panel = new PanelContainer { Theme = look, CustomMinimumSize = new Vector2(width - 2 * Modal.Side + sides, 0) };
        center.AddChild(panel);
        var column = new VBoxContainer { Name = "Column" };
        column.AddThemeConstantOverride("separation", separation);
        panel.AddChild(column);
        return column;
    }

    // The dialog's title, for the top of its column; with values, its text filled in with them (a name in it wraps).
    public static Label Title(string key, params (string Name, string Value)[] values)
    {
        var title = Heading(values.Length > 0 ? Menus.Format(key, values) : Menus.Text(key));
        title.AutowrapMode = values.Length > 0 ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off;
        return title;
    }

    // A title from text already in the player's language, in the style's title look, centred (ControlPanel's).
    public static Label Heading(string text) => new()
    {
        Name = "Title", Text = text, ThemeTypeVariation = "Sts2Title", HorizontalAlignment = HorizontalAlignment.Center,
        AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
    };

    // The same title with its one value picked out in a colour (the modified content dialog's mod name). A RichTextLabel,
    // as a Label has one colour: the title's font, size and outline from the theme's title look, the rest of the words in
    // the style's text colour.
    public static RichTextLabel Title(string key, (string Name, string Value) value, Color color)
    {
        static string Escape(string text) => text.Replace("[", "[lb]");
        var title = new RichTextLabel
        {
            Name = "Title", BbcodeEnabled = true, FitContent = true, ScrollActive = false, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center,
            Text = Escape(Menus.Format(key, (value.Name, "\u0001"))).Replace("\u0001", $"[color=#{color.ToHtml(false)}]{Escape(value.Value)}[/color]"),
        };
        var theme = Ui.Theme;
        title.AddThemeFontOverride("normal_font", theme.GetFont("font", "Sts2Title"));
        title.AddThemeFontSizeOverride("normal_font_size", theme.GetFontSize("font_size", "Sts2Title"));
        title.AddThemeColorOverride("default_color", Ui.TextColor);
        title.AddThemeColorOverride("font_outline_color", theme.GetColor("font_outline_color", "Sts2Title"));
        title.AddThemeConstantOverride("outline_size", theme.GetConstant("outline_size", "Sts2Title"));
        return title;
    }

    // A button for a dialog's row of buttons, in the style's look: kind Cancel for what closes or goes back, Primary for
    // the dialog's main action. Not focusable with the mouse, as before; ControlPanel's PanelFocus sets that for
    // controllers. Escape and a controller's back stay with ShortcutsPatch.CloseOurs and PanelFocus (which act on the
    // key's release where it matters), so no Ui.BackOn here: it would act on the press, and first.
    public static Button Button(string text, Action pressed, Kind kind, string name)
    {
        var button = Ui.Button(text, pressed, kind);
        (button.Name, button.FocusMode, button.CustomMinimumSize) = (name, Control.FocusModeEnum.None, new Vector2(120, 0));
        return button;
    }

    public static bool IsOpen(string name) => Root()?.GetNodeOrNull(name) != null;

    // True when there was one to close.
    public static bool Close(string name)
    {
        if (_owners.Remove(name, out var owner) && GodotObject.IsInstanceValid(owner.Owner)
            && owner.Owner.IsConnected(Node.SignalName.TreeExiting, owner.Gone))
            owner.Owner.Disconnect(Node.SignalName.TreeExiting, owner.Gone);
        if (Root()?.GetNodeOrNull(name) is not { } layer)
            return false;
        layer.GetParent().RemoveChild(layer);
        layer.QueueFree();
        return true;
    }

    static Node? Root() => (Engine.GetMainLoop() as SceneTree)?.Root;
}
