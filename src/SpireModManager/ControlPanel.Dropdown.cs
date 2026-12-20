using Godot;
using Sts2Ui;

namespace SpireModManager;

// A setting with many choices, where its page asks for it (Setting(Dropdown = true)): one button with the chosen one's words, which opens the choices as a list in the dialog,
// with a box to search a long one. Picking one sets it and goes back to the settings.
static partial class ControlPanel
{
    static (Control, Action<bool>) Pick(Node owner, ModPages.Page page, ModPages.Setting setting, Func<List<(string Label, object Value)>> list, Action<object?> set, Action back) =>
        setting.Dropdown ? Dropdown(owner, page, setting, list, back) : Choices(list, setting, set);

    static (Control, Action<bool>) Dropdown(Node owner, ModPages.Page page, ModPages.Setting setting, Func<List<(string Label, object Value)>> list, Action back)
    {
        var button = Button("SPIRE_MOD_MANAGER.SETTINGS", () => ShowDropdown(owner, page, setting, list, back), "Dropdown");
        (button.CustomMinimumSize, button.Alignment, button.ClipText) = (new Vector2(Inner / 2 - 40, 0), HorizontalAlignment.Left, true);
        return (button, allowed =>
        {
            button.Disabled = !allowed;
            var now = setting.Value;
            button.Text = $"{list().FirstOrDefault(c => Equals(c.Value, now)).Label ?? Convert.ToString(now, Menus.Culture) ?? ""}  ▾";
        });
    }

    static void ShowDropdown(Node owner, ModPages.Page page, ModPages.Setting setting, Func<List<(string Label, object Value)>> list, Action back)
    {
        if (Frame(owner, $"pick:{page.Id}:{setting.Key}", page.Say(setting.Label), back) is not { } frame)
            return;
        frame.Rows.AddThemeConstantOverride("separation", 4);
        var problem = Named(Words("", Small, Failed), "NotSaved");
        frame.Column.AddChild(problem);
        frame.Column.MoveChild(problem, frame.Buttons.GetIndex());
        var choices = list();
        var now = setting.Value;
        var rows = new List<(Button Row, string Label)>();
        foreach (var (label, value) in choices)
        {
            var chosen = Equals(now, value);
            var row = Menus.ChoiceButton(chosen ? "✓ " + label : label, chosen, () =>
            {
                var result = ModPages.Set(page, setting, value);
                if (result.Outcome == ModPages.Outcome.Changed)
                    back();
                else
                    Tell(problem, result); // a refused value needs no words: nothing changed, the list stays
            }, $"Pick_{value}");
            (row.Alignment, row.SizeFlagsHorizontal) = (HorizontalAlignment.Left, Control.SizeFlags.ExpandFill);
            frame.Rows.AddChild(row);
            rows.Add((row, label));
        }
        if (choices.Count > ManySettings)
            Find(frame, text =>
            {
                foreach (var (row, label) in rows)
                    row.Visible = Has(text, label);
            });
        Tell(problem, default);
        frame.Buttons.AddChild(Button("SPIRE_MOD_MANAGER.BACK", back, "BackButton", Kind.Cancel));
        frame.Buttons.AddChild(Button("SPIRE_MOD_MANAGER.CLOSE", () => Close(), "CloseButton", Kind.Cancel));
        frame.Ready();
        // The chosen one, where a controller starts.
        if (rows.FirstOrDefault(r => r.Row.ButtonPressed || r.Row.Text.StartsWith('✓')).Row is { } chosenRow)
            Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(chosenRow) && PanelFocus.Directional)
                    chosenRow.GrabFocus();
            }).CallDeferred();
    }
}
