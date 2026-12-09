using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace SpireModManager;

// A dialog used with a controller or the keyboard alone (ControlPanel's): its controls take the focus while the game is in
// one of those modes, the arrows move between them by where they are on screen, and the game's own screen under it gets
// none of the input. With the mouse nothing here shows.
//
// Accept and cancel act when the button is let go, as the game's menus do: acting on the press would leave its release to
// the screen under the dialog, which would take it for its own (closing the pause menu, or opening the dialog again).
static class PanelFocus
{
    const string WiredMeta = "spire_mod_manager_focus";
    static readonly StringName Up = "ui_up", Down = "ui_down", Left = "ui_left", Right = "ui_right";
    static readonly StringName[] Accept = ["ui_select", "ui_accept"], Cancel = ["ui_cancel", "mega_back", "mega_pause_and_back"];
    static readonly StringName ToController = "ControllerDetected", ToMouse = "MouseDetected";

    static CanvasLayer? _dialog;
    static Action? _back;
    static Control? _before;   // what had the focus before the first dialog, given it back
    static Control? _accepting; // pressed on it, not let go yet
    static bool _cancelling;

#if DEVTOOLS
    // Self-test: as if a controller were in use.
    public static bool TestDirectional { get; set; }
#endif

    public static bool Directional
    {
        get
        {
#if DEVTOOLS
            if (TestDirectional)
                return true;
#endif
            return NControllerManager.Instance is { IsUsingDirectionalNavigation: true };
        }
    }

    // Before a dialog opens, which lets go of the focus. first: no dialog of these is open yet.
    public static void Opening(Viewport viewport, bool first)
    {
        if (first)
            _before = Directional ? viewport.GuiGetFocusOwner() : null;
    }

    // A dialog that's been filled. back: what cancel does. focus: what had it when this dialog was last shown, by path.
    public static void Opened(CanvasLayer dialog, Action back, NodePath? focus)
    {
        (_dialog, _back, _accepting, _cancelling) = (dialog, back, null, false);
        Wire(dialog);
        var viewport = dialog.GetViewport();
        var blocker = dialog.GetChildOrNull<Control>(0);
        var strayed = Callable.From<Control>(to => Strayed(dialog, to));
        var controller = Callable.From(() => Switch(dialog, true));
        var mouse = Callable.From(() => Switch(dialog, false));
        viewport.Connect(Viewport.SignalName.GuiFocusChanged, strayed);
        var modes = NControllerManager.Instance;
        modes?.Connect(ToController, controller);
        modes?.Connect(ToMouse, mouse);
        Block(blocker, true);
        dialog.TreeExiting += () =>
        {
            viewport.Disconnect(Viewport.SignalName.GuiFocusChanged, strayed);
            if (GodotObject.IsInstanceValid(modes))
            {
                modes?.Disconnect(ToController, controller);
                modes?.Disconnect(ToMouse, mouse);
            }
            Block(blocker, false);
            if (_dialog == dialog)
                _dialog = null;
            Callable.From(GiveBack).CallDeferred(); // once the next dialog, if there is one, is open
        };
        if (Directional)
            Callable.From(() => Enter(dialog, focus)).CallDeferred(); // once it's laid out
    }

    static void GiveBack()
    {
        if (_dialog == null && Directional && _before is { } before && GodotObject.IsInstanceValid(before) && before.IsVisibleInTree())
            before.GrabFocus();
    }

    static void Switch(CanvasLayer dialog, bool directional)
    {
        if (!GodotObject.IsInstanceValid(dialog) || !dialog.IsInsideTree())
            return;
        foreach (var control in Wired(dialog))
            Mode(control, directional);
        if (directional)
            Callable.From(() => Enter(dialog, null)).CallDeferred();
    }

    // The game puts the focus on its own screen's first control when a controller is picked up: back to the dialog.
    static void Strayed(CanvasLayer dialog, Control to)
    {
        if (Directional && dialog.IsInsideTree() && !dialog.IsAncestorOf(to))
            Callable.From(() => Enter(dialog, null)).CallDeferred();
    }

    static void Enter(CanvasLayer dialog, NodePath? focus)
    {
        if (!GodotObject.IsInstanceValid(dialog) || !dialog.IsInsideTree())
            return;
        var usable = Usable(dialog);
        var to = focus != null && Column(dialog)?.GetNodeOrNull<Control>(focus) is { } kept && usable.Contains(kept) ? kept : usable.FirstOrDefault();
        to?.GrabFocus();
    }

    // What has the focus in a dialog, for Opened when it's made again. From its column: the nodes around that have no names
    // of ours, so others each time.
    public static NodePath? Focused(CanvasLayer dialog) => dialog.GetViewport().GuiGetFocusOwner() is { } owner && Column(dialog) is { } column && column.IsAncestorOf(owner)
        ? column.GetPathTo(owner) : null;

    static Node? Column(CanvasLayer dialog) => dialog.FindChild("Column", owned: false);

    // The controls under a node that aren't yet (more are added to a dialog that's open: a checklist's groups).
    public static void Wire(Node under)
    {
        foreach (var node in under.FindChildren("*", "Control", true, false))
            if (node is BaseButton and not ColorPickerButton or LineEdit or Slider && node is Control control && !control.HasMeta(WiredMeta))
            {
                control.SetMeta(WiredMeta, true);
                Mode(control, Directional);
                if (control is Slider) // the dialog's theme rings focused buttons and boxes, not sliders
                    control.AddThemeStyleboxOverride("focus", Ring);
                control.GuiInput += input => Take(control, input);
            }
    }

    static readonly StyleBoxFlat Ring = MakeRing();

    static StyleBoxFlat MakeRing()
    {
        // As the theme's ring: gold, just outside the control.
        var ring = new StyleBoxFlat { DrawCenter = false, BorderColor = Sts2Ui.Ui.Gold };
        ring.SetBorderWidthAll(3);
        ring.SetCornerRadiusAll(8);
        ring.SetExpandMarginAll(5);
        return ring;
    }

    // A text box takes the focus with the mouse too, to type in.
    static void Mode(Control control, bool directional) =>
        control.FocusMode = directional || control is LineEdit ? Control.FocusModeEnum.All : Control.FocusModeEnum.None;

    static IEnumerable<Control> Wired(Node dialog) => dialog.FindChildren("*", "Control", true, false).OfType<Control>().Where(c => c.HasMeta(WiredMeta));

    static List<Control> Usable(Node dialog) => [.. Wired(dialog).Where(c => c.IsVisibleInTree() && c is not BaseButton { Disabled: true } and not Slider { Editable: false } and not LineEdit { Editable: false })];

    static void Take(Control control, InputEvent input)
    {
        // Typing: the box has the keys, and its own Enter and Escape.
        if (_dialog == null || !input.IsActionType() || control is LineEdit box && box.IsEditing()
            || control.HasMeta(ControlPanel.WaitingMeta) && input is InputEventKey && control.GetMeta(ControlPanel.WaitingMeta).AsCallable().Call().AsBool())
            return;
        if (Accept.Any(a => input.IsAction(a)))
        {
            control.AcceptEvent();
            if (input.IsPressed())
                _accepting = input.IsEcho() ? _accepting : control;
            else if (_accepting == control)
            {
                _accepting = null;
                Press(control);
            }
        }
        else if (Cancel.Any(a => input.IsAction(a)))
        {
            control.AcceptEvent();
            if (input.IsPressed())
                _cancelling = true;
            else if (_cancelling)
            {
                _cancelling = false;
                _back?.Invoke();
            }
        }
        else if (new[] { Up, Down, Left, Right }.FirstOrDefault(a => input.IsAction(a)) is { } way)
        {
            control.AcceptEvent();
            if (!input.IsPressed())
                return;
            if (control is Slider slider && (way == Left || way == Right))
            {
                slider.Value += way == Left ? -slider.Step : slider.Step;
                slider.EmitSignal(Slider.SignalName.DragEnded, true);
            }
            else
                Next(_dialog, control, way)?.GrabFocus();
        }
    }

    static void Press(Control control)
    {
        switch (control)
        {
            case BaseButton { Disabled: true }:
                break;
            case BaseButton { ToggleMode: true } toggle:
                toggle.ButtonPressed = !toggle.ButtonPressed;
                break;
            case BaseButton button:
                button.EmitSignal(BaseButton.SignalName.Pressed);
                break;
            case LineEdit box:
                box.Edit();
                break;
        }
    }

    // The closest one that way: on another line for up and down, on the same line for left and right.
    static Control? Next(Node dialog, Control from, StringName way)
    {
        var at = from.GetGlobalRect();
        bool SameLine(Rect2 other) => Math.Abs(other.GetCenter().Y - at.GetCenter().Y) < Math.Max(8, Math.Min(at.Size.Y, other.Size.Y) / 2);
        var others = Usable(dialog).Where(c => c != from).Select(c => (Control: c, Rect: c.GetGlobalRect()));
        float X(Rect2 r) => r.GetCenter().X - at.GetCenter().X;
        float Y(Rect2 r) => r.GetCenter().Y - at.GetCenter().Y;
        return (way == Up ? others.Where(o => !SameLine(o.Rect) && Y(o.Rect) < 0).OrderByDescending(o => MathF.Round(Y(o.Rect) / 8)).ThenBy(o => Math.Abs(X(o.Rect)))
            : way == Down ? others.Where(o => !SameLine(o.Rect) && Y(o.Rect) > 0).OrderBy(o => MathF.Round(Y(o.Rect) / 8)).ThenBy(o => Math.Abs(X(o.Rect)))
            : way == Left ? others.Where(o => SameLine(o.Rect) && X(o.Rect) < 0).OrderByDescending(o => X(o.Rect))
            : others.Where(o => SameLine(o.Rect) && X(o.Rect) > 0).OrderBy(o => X(o.Rect))).FirstOrDefault().Control;
    }

    static bool _noBlocking;

    // The game's hotkeys (the map, the deck, back) wait while the dialog is open.
    static void Block(Control? blocker, bool on)
    {
        if (blocker == null || _noBlocking)
            return;
        try
        {
            GameBlock(blocker, on);
        }
        catch (Exception e)
        {
            _noBlocking = true;
            Log.Warn($"[{ModEntry.ModId}] The game's hotkeys can't be held back while our dialog is open (logged once): {e.Message}");
        }
    }

    // On its own, so a game update without it fails in Block's try.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void GameBlock(Control blocker, bool on)
    {
        if (on)
            NHotkeyManager.Instance?.AddBlockingScreen(blocker);
        else
            NHotkeyManager.Instance?.RemoveBlockingScreen(blocker);
    }
}
