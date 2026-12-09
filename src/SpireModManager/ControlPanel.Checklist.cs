using Godot;

namespace SpireModManager;

// A checklist setting: its row has a button with how many are ticked, which opens the list in the Control Panel's dialog.
// Its options are the mod's, asked for each time it opens; grouped under headings that fold, with a box to search.
static partial class ControlPanel
{
    // Up to this many options, every group starts open.
    const int FewOptions = 20;
    // The groups open in the list now shown, kept while the dialog is open (as Places is).
    static readonly HashSet<string> OpenGroups = [];

    static (Control, Action<bool>) ChecklistButton(Node owner, ModPages.Page page, ModPages.Setting setting, Action again)
    {
        var options = setting.Options();
        var button = Button("SPIRE_MOD_MANAGER.SETTINGS", () =>
        {
            OpenGroups.Clear();
            ShowChecklist(owner, page, setting, again);
        }, "ListButton");
        button.CustomMinimumSize = new Vector2(160, 32);
        return (button, allowed =>
        {
            button.Text = Count(options, setting.Ticked);
            button.Disabled = !allowed || options.Count == 0;
        });
    }

    // An option can be under two headings: it's one thing, counted once.
    static string Count(IEnumerable<ModPages.Option> options, HashSet<string> ticked)
    {
        var values = options.Select(o => o.Value).ToHashSet();
        return Menus.Format("SPIRE_MOD_MANAGER.CHECKLIST_COUNT", ("on", Menus.Number(values.Count(ticked.Contains))), ("all", Menus.Number(values.Count)));
    }

    static void ShowChecklist(Node owner, ModPages.Page page, ModPages.Setting setting, Action back)
    {
        if (Frame(owner, $"list:{page.Id}:{setting.Key}", page.Say(setting.Label), back) is not { } frame)
            return;
        frame.Rows.AddThemeConstantOverride("separation", 4);
        var options = setting.Options();
        var total = Named(Words("", 17, Dim), "Total");
        frame.Column.AddChild(total);
        frame.Column.MoveChild(total, 1);
        var problem = Named(Words("", 17, Failed), "NotSaved");
        frame.Column.AddChild(problem);
        frame.Column.MoveChild(problem, frame.Buttons.GetIndex());

        var find = "";
        var boxes = new List<(CheckBox Box, string Value)>();
        var refresh = new List<Action>();

        // Every box and count as the setting is now: a refused tick goes back, and an option listed twice stays in step.
        void Look()
        {
            var ticked = setting.Ticked;
            foreach (var (box, value) in boxes.Where(b => GodotObject.IsInstanceValid(b.Box)))
                box.SetPressedNoSignal(ticked.Contains(value));
            total.Text = Count(options, ticked);
            foreach (var group in refresh)
                group();
        }
        void Put(IEnumerable<string> values, bool on)
        {
            var next = setting.Ticked;
            if (on)
                next.UnionWith(values);
            else
                next.ExceptWith(values);
            Tell(problem, ModPages.Set(page, setting, next));
            Look();
        }
        CheckBox Box(ModPages.Option option)
        {
            var box = new CheckBox { Text = option.Label, FocusMode = Control.FocusModeEnum.None, MouseDefaultCursorShape = Control.CursorShape.PointingHand };
            box.SetMeta(ValueMeta, option.Value);
            Lettering(box, 18, Modal.Cream);
            foreach (var state in new[] { "font_pressed_color", "font_hover_color", "font_hover_pressed_color", "font_focus_color" })
                box.AddThemeColorOverride(state, Modal.Cream);
            box.AddThemeIconOverride("unchecked", EmptyBox.Value); // the game's is dark on our dark panel
            box.Toggled += on => Put([option.Value], on);
            boxes.Add((box, option.Value));
            return box;
        }

        string? above = null;
        var groups = new List<(Control Head, Label? Above, Action Show)>();
        foreach (var group in options.GroupBy(o => o.Group))
        {
            var all = group.ToList();
            // While searching, All and None are for what's found: the rest can't be seen.
            List<ModPages.Option> Found() => [.. all.Where(o => Has(find, o.Label, o.Group))];
            // "Act 1 / Elites": Act 1 once, over its groups.
            var cut = group.Key.IndexOf(" / ", StringComparison.Ordinal);
            var (top, name) = cut < 0 ? ("", group.Key) : (group.Key[..cut], group.Key[(cut + 3)..]);
            Label? heading = null;
            if (top != above && top.Length > 0)
                frame.Rows.AddChild(heading = Words(top, 20, Modal.Gold, bold: true));
            else if (top == above)
                heading = groups.LastOrDefault().Above;
            above = top;

            var head = Row("Group");
            head.SetMeta(ValueMeta, group.Key);
            var list = new VBoxContainer { Name = "Options" };
            list.AddThemeConstantOverride("separation", 0);
            var fold = Menus.SmallButton("", () => { }, name: "FoldButton");
            Menus.Flatten(fold);
            (fold.Alignment, fold.SizeFlagsHorizontal) = (HorizontalAlignment.Left, Control.SizeFlags.ExpandFill);
            fold.AddThemeFontSizeOverride("font_size", 19);
            head.AddChild(fold);
            head.AddChild(Button("SPIRE_MOD_MANAGER.CHECKLIST_ALL", () => Put(Found().Select(o => o.Value), true), "AllButton"));
            head.AddChild(Button("SPIRE_MOD_MANAGER.CHECKLIST_NONE", () => Put(Found().Select(o => o.Value), false), "NoneButton"));

            var start = options.Count <= FewOptions || name.Length == 0;
            void Show()
            {
                var ticked = setting.Ticked;
                var matches = Found();
                var open = find.Length > 0 || start || OpenGroups.Contains(group.Key);
                // Made the first time they're seen: a list can have hundreds.
                if (open && list.GetChildCount() == 0)
                {
                    foreach (var option in all)
                    {
                        var box = Box(option);
                        box.SetPressedNoSignal(ticked.Contains(option.Value));
                        list.AddChild(box);
                    }
                    PanelFocus.Wire(list);
                }
                foreach (var (box, option) in list.GetChildren().OfType<CheckBox>().Zip(all))
                    box.Visible = matches.Contains(option);
                (head.Visible, list.Visible) = (matches.Count > 0 && name.Length > 0, open && matches.Count > 0);
                fold.Text = $"{(open ? "▾" : "▸")} {name}  ({Count(all, ticked)})";
            }
            fold.Pressed += () =>
            {
                if (start)
                    start = false;
                else if (!OpenGroups.Remove(group.Key))
                    OpenGroups.Add(group.Key);
                Show();
            };
            frame.Rows.AddChild(head);
            frame.Rows.AddChild(list);
            refresh.Add(Show);
            groups.Add((head, heading, Show));
        }
        var nothing = Words(Menus.Text("SPIRE_MOD_MANAGER.FIND_NONE"), 18, Dim);
        nothing.Visible = false;
        frame.Rows.AddChild(nothing);
        Find(frame, text =>
        {
            find = text;
            foreach (var group in groups)
                group.Show();
            bool Matches((Control Head, Label? Above, Action Show) g) => options.Any(o => o.Group == g.Head.GetMeta(ValueMeta).AsString() && Has(find, o.Label, o.Group));
            foreach (var heading in groups.Select(g => g.Above).OfType<Label>().Distinct())
                heading.Visible = groups.Any(g => g.Above == heading && Matches(g));
            nothing.Visible = !groups.Any(Matches);
        });
        Look();
        Tell(problem, default);
        frame.Buttons.AddChild(Button("SPIRE_MOD_MANAGER.BACK", back, "BackButton"));
        frame.Buttons.AddChild(Button("SPIRE_MOD_MANAGER.CLOSE", () => Close(), "CloseButton"));
        frame.Ready();
    }

    static readonly Lazy<ImageTexture> EmptyBox = new(() =>
    {
        const int size = 16;
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        for (var x = 1; x < size - 1; x++)
            for (var y = 1; y < size - 1; y++)
                if (x is 1 or size - 2 || y is 1 or size - 2)
                    image.SetPixel(x, y, new Color(Modal.Cream, 0.75f));
        return ImageTexture.CreateFromImage(image);
    });

    // On a checklist's box: its option; on a group's heading: the group.
    public const string ValueMeta = "spire_mod_manager_value";
}
