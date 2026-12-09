using Godot;
using MegaCrit.Sts2.Core.Logging;

namespace SpireModManager;

// One mod's settings in the Control Panel's dialog: a row for each, with the control its type calls for.
static partial class ControlPanel
{
    // Above this many settings, a box to search them.
    const int ManySettings = 12;

    // before: what came of the change that had this made again (Reset).
    public static void ShowSettings(Node owner, ModPages.Page page, bool fromPanel = false, ModPages.Result? before = null)
    {
        var view = "settings:" + page.Id;
        Action back = fromPanel ? () => Show(owner) : () => Close();
        if (Frame(owner, view, Menus.Format("SPIRE_MOD_MANAGER.MOD_SETTINGS", ("mod", page.Name)), back) is not { } frame)
            return;
        var problem = Named(Words("", 17, Failed), "NotSaved");
        void Say(ModPages.Result result) => Tell(problem, result);

        // One setting can turn others off or on (BlockedBy), so every row looks again after a change.
        var refresh = new List<Action>();
        var find = "";
        var found = new List<(Control Row, ModPages.Setting Setting, Label? Heading)>();
        void Look()
        {
            foreach (var row in refresh)
                row();
            foreach (var (row, setting, _) in found)
                if (GodotObject.IsInstanceValid(row))
                    row.Visible = setting.Shown && Has(find, page.Say(setting.Label), setting.About is { } about ? page.Say(about) : null, setting.Heading is { } h ? page.Say(h) : null);
            foreach (var title in found.Select(f => f.Heading).OfType<Label>().Distinct())
                if (GodotObject.IsInstanceValid(title))
                    title.Visible = found.Any(f => f.Heading == title && f.Row.Visible);
        }
        void Set(ModPages.Setting setting, object? value)
        {
            Say(setting.IsButton ? ModPages.Press(page, setting) : ModPages.Set(page, setting, value));
            Look();
        }

        string? heading = null;
        Label? under = null;
        foreach (var setting in page.Settings)
        {
            if (setting.Heading != heading)
            {
                under = setting.Heading is { } next ? Words(page.Say(next), 20, Modal.Gold, bold: true) : null;
                if (under != null)
                    frame.Rows.AddChild(under);
            }
            heading = setting.Heading;
            var row = SettingRow(owner, page, setting, value => Set(setting, value), refresh,
                () => ShowSettings(owner, page, fromPanel));
            frame.Rows.AddChild(row);
            found.Add((row, setting, under));
        }
        if (page.Settings.Count > ManySettings)
            Find(frame, text =>
            {
                find = text;
                Look();
            });
        Look();
        foreach (var (title, build) in page.Drawn)
            frame.Rows.AddChild(Drawn(page, title, build));
        if (page.Partly)
            frame.Rows.AddChild(Named(Words(Menus.Format("SPIRE_MOD_MANAGER.SETTINGS_PARTLY", ("library", page.From?.ToString() ?? "")), 16, Dim), "Partly"));
        frame.Column.AddChild(problem);
        frame.Column.MoveChild(problem, frame.Buttons.GetIndex());
        Say(before ?? default);

        if (page.Settings.Any(s => s.Resets))
            frame.Buttons.AddChild(Button("SPIRE_MOD_MANAGER.SETTINGS_RESET", () =>
                // Closed first by the question: closing sets what was typed, which would undo the reset.
                Ask(owner, Menus.Text("SPIRE_MOD_MANAGER.SETTINGS_RESET"), Menus.Format("SPIRE_MOD_MANAGER.ASK_RESET", ("mod", page.Name)), "SPIRE_MOD_MANAGER.ASK_RESET_YES",
                    () => ShowSettings(owner, page, fromPanel, ModPages.Reset(page)), () => ShowSettings(owner, page, fromPanel)), "ResetButton"));
        if (fromPanel)
            frame.Buttons.AddChild(Button("SPIRE_MOD_MANAGER.BACK", () => Show(owner), "BackButton"));
        frame.Buttons.AddChild(Button("SPIRE_MOD_MANAGER.CLOSE", () => Close(), "CloseButton"));
        frame.Ready();
    }

    // What came of a change, where the player has to know. A refused value needs no words: what the row shows goes back.
    static void Tell(Label problem, ModPages.Result result)
    {
        problem.Text = result.Outcome switch
        {
            ModPages.Outcome.NotSaved => Menus.Text("SPIRE_MOD_MANAGER.SETTINGS_NOT_SAVED"),
            ModPages.Outcome.Failed => Menus.Format("SPIRE_MOD_MANAGER.RUN_FAILED", ("error", result.Message ?? "")),
            ModPages.Outcome.Blocked => result.Message ?? "",
            _ => "",
        };
        problem.Visible = problem.Text.Length > 0;
    }

    // A page a library draws itself, under its title.
    static Control Drawn(ModPages.Page page, string title, Func<object?> build)
    {
        var box = new VBoxContainer { Name = "Drawn", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        if (page.Drawn.Count > 1)
            box.AddChild(Words(title, 20, Modal.Gold, bold: true));
        try
        {
            if (build() is not Control body)
                throw new InvalidOperationException("it made nothing to show");
            body.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            box.AddChild(body);
        }
        catch (Exception e)
        {
            Log.Warn($"[{ModEntry.ModId}] Couldn't show {page.Id}'s {title} ({page.From}): {e}");
            box.AddChild(Words(Menus.Format("SPIRE_MOD_MANAGER.RUN_FAILED", ("error", e.Message)), 17, Failed));
        }
        return box;
    }

    static Control SettingRow(Node owner, ModPages.Page page, ModPages.Setting setting, Action<object?> set, List<Action> refresh, Action again)
    {
        var row = Row(setting.Key.Replace('.', '_')); // a node's name can't have a dot
        var label = Labelled(page, setting.Label, setting.About);
        var notes = Named(Words("", 16, Dim), "Notes");
        var why = Named(Words("", 16, Waits), "Why");
        label.AddChild(notes);
        label.AddChild(why);
        row.AddChild(label);
        // Its control, and what brings it in line: whether it can be changed, and the value as it is now.
        var (control, update) =
            setting.IsChecklist ? ChecklistButton(owner, page, setting, again)
            : setting.IsButton ? PressButton(setting, set)
            : setting.Type == typeof(bool) ? Choices(() => [(Menus.Text("SPIRE_MOD_MANAGER.SETTING_ON"), true), (Menus.Text("SPIRE_MOD_MANAGER.SETTING_OFF"), false)], setting, set)
            : setting.Choices is { } choices ? Choices(() => [.. choices.Select(c => (page.Say(setting.ChoiceLabel(c)), c))], setting, set)
            : setting.IsPick ? Choices(() => Picks(setting), setting, set)
            : setting.Type == typeof(Key) ? KeyButton(setting, set)
            : setting.Type == typeof(Color) ? ColorButton(setting, set)
            : setting.Range is { } range ? Slider(setting, range, set)
            : TextBox(setting, set);
        row.AddChild(control);
        void Look()
        {
            if (!GodotObject.IsInstanceValid(row))
                return;
            var blocked = setting.Blocked();
            (why.Text, why.Visible) = (blocked ?? "", blocked != null);
            string?[] says =
            [
                setting.Applies switch
                {
                    ModPages.When.NextRun => Menus.Text("SPIRE_MOD_MANAGER.NOTE_NEXT_RUN"),
                    ModPages.When.Restart => Menus.Text(ModPages.Same(setting.Value, setting.AtLaunch) ? "SPIRE_MOD_MANAGER.NOTE_RESTART" : "SPIRE_MOD_MANAGER.NOTE_RESTART_NOW"),
                    _ => null,
                },
                setting.HostDecides ? Menus.Text("SPIRE_MOD_MANAGER.NOTE_HOST") : null,
            ];
            notes.Text = string.Join(" ", says.Where(s => s != null));
            notes.Visible = notes.Text.Length > 0;
            update(blocked == null);
        }
        Look();
        refresh.Add(Look);
        return row;
    }

    // The mod's list as it is now, and what's picked where that isn't in it: it stays until the player picks another.
    static List<(string Label, object Value)> Picks(ModPages.Setting setting)
    {
        List<(string Label, object Value)> picks = [.. setting.Options().DistinctBy(o => o.Value).Select(o => (o.Label, (object)o.Value))];
        if (setting.Value is string { Length: > 0 } now && !picks.Any(p => Equals(p.Value, now)))
            picks.Add((now, now));
        return picks;
    }

    // Side by side, the chosen one lit and ticked; a long list wraps.
    static (Control, Action<bool>) Choices(Func<List<(string Label, object Value)>> list, ModPages.Setting setting, Action<object?> set)
    {
        var choices = list();
        Container box = choices.Count > 3 || setting.IsPick ? new HFlowContainer { CustomMinimumSize = new Vector2(Inner / 2, 0), Alignment = FlowContainer.AlignmentMode.End } : new HBoxContainer();
        (box.Name, box.SizeFlagsVertical) = ("Choices", Control.SizeFlags.ShrinkCenter);
        object? shown = null;
        var can = true;
        void Fill()
        {
            if (!GodotObject.IsInstanceValid(box))
                return;
            var focused = box.IsInsideTree() && box.GetViewport().GuiGetFocusOwner() is { } owner && box.IsAncestorOf(owner) ? owner.Name : null;
            foreach (var old in box.GetChildren())
            {
                box.RemoveChild(old);
                old.QueueFree();
            }
            shown = setting.Value;
            foreach (var (label, value) in choices)
            {
                var chosen = Equals(shown, value);
                var button = Menus.ChoiceButton(chosen ? "✓ " + label : label, chosen, () => set(value), $"Choice_{value}");
                (button.CustomMinimumSize, button.SizeFlagsVertical, button.Disabled) = (new Vector2(64, 30), Control.SizeFlags.ShrinkCenter, !can);
                box.AddChild(button);
            }
            PanelFocus.Wire(box);
            if (focused != null)
                box.GetNodeOrNull<Control>(new NodePath(focused))?.GrabFocus();
        }
        Fill();
        return (box, allowed =>
        {
            can = allowed;
            foreach (var button in box.GetChildren().OfType<Button>())
                button.Disabled = !allowed;
            var now = list();
            if (Equals(shown, setting.Value) && now.SequenceEqual(choices))
                return;
            choices = now;
            Callable.From(Fill).CallDeferred(); // after this press: the pressed button is made again
        });
    }

    // Shown as it moves, set when it's let go.
    static (Control, Action<bool>) Slider(ModPages.Setting setting, (double Min, double Max) range, Action<object?> set)
    {
        var whole = setting.Type == typeof(int);
        var box = new HBoxContainer { Name = "Slider", SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        box.AddThemeConstantOverride("separation", 10);
        var slider = new HSlider
        {
            Name = "Bar", MinValue = range.Min, MaxValue = range.Max, Step = setting.Step, CustomMinimumSize = new Vector2(220, 24), FocusMode = Control.FocusModeEnum.None,
            Scrollable = false, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        string Text(double value)
        {
            try
            {
                if (setting.NumberWords != null)
                    return setting.NumberWords(value);
            }
            catch (FormatException)
            {
                // the mod's format isn't one: the plain number
            }
            return value.ToString(whole ? "0" : "0.####", Menus.Culture);
        }
        var number = Named(Words("", 18, Modal.Cream), "Number");
        (number.CustomMinimumSize, number.HorizontalAlignment, number.SizeFlagsHorizontal) = (new Vector2(64, 0), HorizontalAlignment.Right, Control.SizeFlags.Fill);
        // A value between two stops (from the file, or the mod's own) is shown as it is until the slider is moved.
        void Put()
        {
            var value = Convert.ToDouble(setting.Value);
            slider.SetValueNoSignal(value);
            number.Text = Text(value);
        }
        Put();
        slider.ValueChanged += value => number.Text = Text(value);
        slider.DragEnded += _ => set(Convert.ChangeType(Math.Round(slider.Value, 10), setting.Type));
        box.AddChild(slider);
        box.AddChild(number);
        return (box, allowed =>
        {
            slider.Editable = allowed;
            Put();
        });
    }

    // Set on Enter, on leaving the box and on closing the dialog. A number that doesn't read as one goes back.
    static (Control, Action<bool>) TextBox(ModPages.Setting setting, Action<object?> set)
    {
        string Shown() => Convert.ToString(setting.Value, Menus.Culture) ?? "";
        var box = new LineEdit { Name = "Text", Text = Shown(), CustomMinimumSize = new Vector2(Inner / 2 - 40, 0), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        Lettering(box, 18);
        void Commit()
        {
            if (box.Text == Shown())
                return;
            if (setting.Type == typeof(string))
                set(box.Text);
            else if (double.TryParse(box.Text, System.Globalization.NumberStyles.Float, Menus.Culture, out var number)
                && (setting.Type != typeof(int) || Math.Abs(number) <= int.MaxValue))
                set(Convert.ChangeType(setting.Type == typeof(int) ? Math.Round(number, MidpointRounding.AwayFromZero) : number, setting.Type));
            box.Text = Shown();
        }
        box.MaxLength = setting.MostLetters;
        box.TextSubmitted += _ => Commit();
        box.FocusExited += Commit;
        box.TreeExiting += Commit;
        return (box, allowed =>
        {
            box.Editable = allowed;
            if (!box.HasFocus())
                box.Text = Shown();
        });
    }

    static (Control, Action<bool>) PressButton(ModPages.Setting setting, Action<object?> set)
    {
        var button = Menus.SmallButton(setting.ButtonWords ?? setting.Label, () => Callable.From(() => set(null)).CallDeferred(), name: "Press");
        button.AddThemeFontSizeOverride("font_size", 18);
        (button.SizeFlagsVertical, button.CustomMinimumSize) = (Control.SizeFlags.ShrinkCenter, new Vector2(84, 32));
        return (button, allowed => button.Disabled = !allowed);
    }

    // The colour, which opens Godot's picker, and its code to type: the picker needs a mouse.
    static (Control, Action<bool>) ColorButton(ModPages.Setting setting, Action<object?> set)
    {
        var box = new HBoxContainer { Name = "Color", SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        box.AddThemeConstantOverride("separation", 10);
        Color Now() => setting.Value is Color color ? color : Colors.White;
        static string Code(Color color) => "#" + color.ToHtml(color.A < 1);
        var picker = new ColorPickerButton { Name = "Picker", Color = Now(), CustomMinimumSize = new Vector2(64, 32), FocusMode = Control.FocusModeEnum.None };
        var code = new LineEdit { Name = "Code", Text = Code(Now()), MaxLength = 9, CustomMinimumSize = new Vector2(120, 0) };
        Lettering(code, 18);
        void Commit()
        {
            if (code.Text != Code(Now()) && Color.HtmlIsValid(code.Text))
                set(Color.FromHtml(code.Text));
            code.Text = Code(Now());
        }
        picker.PopupClosed += () =>
        {
            if (picker.Color != Now())
                set(picker.Color);
        };
        code.TextSubmitted += _ => Commit();
        code.FocusExited += Commit;
        code.TreeExiting += Commit;
        box.AddChild(picker);
        box.AddChild(code);
        return (box, allowed =>
        {
            (picker.Disabled, code.Editable, picker.Color) = (!allowed, allowed, Now());
            if (!code.HasFocus())
                code.Text = Code(Now());
        });
    }

    // Shows its key; pressed, it takes the next one. Escape, or the focus going elsewhere, keeps the old one.
    static (Control, Action<bool>) KeyButton(ModPages.Setting setting, Action<object?> set)
    {
        var button = Menus.SmallButton("", () => { }, name: "Key");
        button.AddThemeFontSizeOverride("font_size", 18);
        (button.SizeFlagsVertical, button.CustomMinimumSize) = (Control.SizeFlags.ShrinkCenter, new Vector2(160, 32));
        var waiting = false;
        // Where it can be none.
        var clear = setting.AnyKeys || setting.CanBeNone ? Button("SPIRE_MOD_MANAGER.CLEAR", () => set(Key.None), "ClearKey") : null;
        void Put()
        {
            waiting = false;
            button.Text = setting.Value is not Key key ? "" : key == Key.None ? Menus.Text("SPIRE_MOD_MANAGER.NO_KEY") : OS.GetKeycodeString(key);
            if (clear != null)
                clear.Disabled = button.Disabled || setting.Value is Key.None;
        }
        Put();
        button.Pressed += () =>
        {
            if (waiting)
            {
                Put();
                return;
            }
            (waiting, button.Text) = (true, Menus.Text("SPIRE_MOD_MANAGER.PRESS_KEY"));
            button.FocusMode = Control.FocusModeEnum.All; // with the mouse too: the key comes to what has the focus
            button.GrabFocus();
        };
        button.FocusExited += Put;
        // Before PanelFocus takes it for an arrow or Enter: this is connected first.
        button.GuiInput += input =>
        {
            if (!waiting || input is not InputEventKey { Echo: false } key)
                return;
            button.AcceptEvent();
            if (!key.Pressed || key.Keycode is Key.Shift or Key.Ctrl or Key.Alt or Key.Meta)
                return;
            var pressed = setting.AnyKeys && key.Keycode != Key.Escape ? key.GetKeycodeWithModifiers() : key.Keycode;
            Callable.From(() =>
            {
                if (!GodotObject.IsInstanceValid(button))
                    return;
                Put();
                if (pressed != Key.Escape)
                    set(pressed);
            }).CallDeferred(); // the key is still PanelFocus's to see, as one this is waiting for
        };
        button.SetMeta(WaitingMeta, Callable.From(() => waiting));
        Control control = button;
        if (clear != null)
        {
            control = new HBoxContainer { Name = "KeyRow", SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
            control.AddChild(button);
            control.AddChild(clear);
        }
        return (control, allowed =>
        {
            button.Disabled = !allowed;
            if (!waiting)
                Put();
        });
    }

    // On a key's button: whether it's waiting for one, when the keys are its own.
    public const string WaitingMeta = "spire_mod_manager_waiting";
}
