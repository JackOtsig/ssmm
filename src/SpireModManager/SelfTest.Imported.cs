using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;
using Base = SmmTest.BaseLib.Config;
using Conf = SmmTest.ModConfig;
using Jmc = SmmTest.JmcModLib.Config;
using Kit = SmmTest.KitLib.Abstractions.Modding;

// Stand-ins of the libraries Imported reads: the members it reaches, as their releases have them (BaseLib 3.4.9,
// JmcModLib 1.10.0, ModConfig 0.2.2, KitLib 0.52.1).

namespace SmmTest.BaseLib.Config
{
    sealed class ConfigSectionAttribute(string name) : Attribute { public string Name => name; }
    sealed class ConfigSliderAttribute(double min, double max, double step) : Attribute { public double Min => min; public double Max => max; public double Step => step; public string? Format { get; set; } }
    sealed class ConfigHideInUI : Attribute;
    sealed class ConfigButtonAttribute(string label) : Attribute { public string ButtonLabelKey => label; }
    sealed class ConfigVisibleIfAttribute(string target) : Attribute { public string TargetName => target; }

    internal class SimpleModConfig
    {
        protected readonly List<PropertyInfo> ConfigProperties;
        readonly Dictionary<string, object?> _defaults;
        public int Told, Reloaded, Saved;
        public string ModId => "SmmTestImported";
        public string ModPrefix => "SMMTEST-";
        public SimpleModConfig()
        {
            ConfigProperties = [.. GetType().GetProperties(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)];
            _defaults = ConfigProperties.ToDictionary(p => p.Name, p => p.GetValue(null));
        }
        public bool VisibleInModList() => true;
        public virtual void SetupConfigUI(Control container) { }
        public T? GetDefaultValue<T>(string name) => _defaults.GetValueOrDefault(name) is T value ? value : default;
        protected string GetLabelText(string name) => $"[gold]{name}[/gold] label";
        public void Changed() => Told++;
        public void ConfigReloaded() => Reloaded++;
        public void SaveDebounced(int delay = 1000) => Saved += delay > 0 ? 1 : 0;
        Func<bool>? BuildVisibilityCondition(ConfigVisibleIfAttribute when, MemberInfo member) => () => GetType().GetProperty(when.TargetName)?.GetValue(null) is true;
    }

    sealed class PlainConfig : SimpleModConfig
    {
        [ConfigSection("General")] public static bool On { get; set; } = true;
        [ConfigVisibleIf(nameof(On)), ConfigSlider(0, 2, 0.5, Format = "{0:0.0}x")] public static float Scale { get; set; } = 1;
        [ConfigHideInUI] public static int Hidden { get; set; }
        [ConfigButton("Go")] public static void Run(SimpleModConfig config) => Runs += config != null ? 1 : 100;
        public static int Runs;
    }

    sealed class DrawnConfig : SimpleModConfig
    {
        public static bool On { get; set; }
        public override void SetupConfigUI(Control container) { }
    }
}

namespace SmmTest.JmcModLib.Config
{
    internal static class ConfigManager
    {
        public static List<Entry.ConfigEntry> Entries = [];
        public static IEnumerable<string> GetGroups(Assembly? assembly = null) => assembly == typeof(ConfigManager).Assembly ? Entries.Select(e => e.Group).Distinct() : [];
        public static IEnumerable<Entry.ConfigEntry> GetEntries(string group, Assembly? assembly = null) => Entries.Where(e => e.Group == group);
    }

    sealed class ConfigAttribute { public bool RestartRequired { get; init; } public string? Description { get; init; } }
}

namespace SmmTest.JmcModLib.Config.Entry
{
    internal class ConfigEntry(string group, string key, Type type, object? value)
    {
        object? _value = value;
        public string Group => group;
        public string Key => $"{group}.{key}";
        public string DisplayName => key;
        public ConfigAttribute Attribute { get; init; } = new();
        public object? UIAttribute { get; init; }
        public Type ValueType => type;
        public object? DefaultValue { get; } = value;
        public object? GetValue() => _value;
        public void SetValue(object? value) => _value = type.IsInstanceOfType(value) ? value : throw new InvalidCastException($"{value} isn't a {type.Name}");
    }

    sealed class SecretEntry() : ConfigEntry("DefaultGroup", "secret", typeof(void), null);
}

namespace SmmTest.JmcModLib.Config.UI
{
    [Flags] enum JmcKeyModifiers { None = 0, Ctrl = 1, Shift = 2, Alt = 4, Meta = 8 }

    readonly record struct JmcKeyBinding(Key Keyboard, string Controller, JmcKeyModifiers Modifiers)
    {
        public JmcKeyBinding WithKeyboard(Key keyboard, JmcKeyModifiers modifiers) => this with { Keyboard = keyboard, Modifiers = modifiers };
    }
}

namespace SmmTest.ModConfig
{
    enum ConfigType { Toggle, Slider, Dropdown, KeyBind, TextInput, Header, Separator, Button, ColorPicker }

    sealed class ConfigEntry
    {
        public string Key { get; set; } = "";
        public string Label { get; set; } = "";
        public string Description { get; set; } = "";
        public ConfigType Type { get; set; }
        public object DefaultValue { get; set; } = false;
        public float Min { get; set; }
        public float Max { get; set; } = 100;
        public float Step { get; set; } = 1;
        public string Format { get; set; } = "F0";
        public string[]? Options { get; set; }
        public int MaxLength { get; set; } = 64;
        public string ButtonText { get; set; } = "";
        public Func<object, bool>? Validator { get; set; }
        public Action<object>? OnChanged { get; set; }
    }

    sealed class ModRegistration
    {
        public string ModId { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public ConfigEntry[] Entries { get; set; } = [];
        internal string GetLocalizedName() => DisplayName;
    }

    static class ModConfigManager
    {
        public static readonly Dictionary<string, ModRegistration> All = [];
        internal static IReadOnlyDictionary<string, ModRegistration> Registrations => All;
    }

    static class ModConfigApi
    {
        public static readonly Dictionary<string, object> Values = [];
        static ConfigEntry Entry(string mod, string key) => ModConfigManager.All[mod].Entries.First(e => e.Key == key);
        public static T GetValue<T>(string modId, string key) => (T)Convert.ChangeType(Values.GetValueOrDefault(key) ?? Entry(modId, key).DefaultValue, typeof(T));
        public static void SetValue(string modId, string key, object value)
        {
            Values[key] = value;
            Entry(modId, key).OnChanged?.Invoke(value);
        }
    }
}

namespace SmmTest.KitLib.Abstractions.Modding
{
    sealed class KitLibModSettingsPageRegistration
    {
        public string ModId { get; init; } = "";
        public string Title { get; init; } = "";
        public Func<object> BuildBody { get; init; } = () => new object();
    }

    static class KitLibModSettingsUiApi { public static bool IsAvailable => true; }

    static class KitLibModSettingsRegistry
    {
        public static readonly List<KitLibModSettingsPageRegistration> Pages = [];
        public static IReadOnlyList<KitLibModSettingsPageRegistration> GetPages(string modId) => [.. Pages.Where(p => p.ModId == modId)];
        public static IReadOnlyList<string> GetRegisteredModIds() => [.. Pages.Select(p => p.ModId).Distinct()];
    }
}

namespace SpireModManager
{
    // The self-test's checks of settings other libraries have, shown as ours (Imported).
    static partial class SelfTest
    {
        static async Task TestImported(Node menu, NModdingScreen screen, string outDir)
        {
            CanvasLayer? Dialog() => menu.GetTree().Root.GetNodeOrNull<CanvasLayer>(ControlPanel.Name);
            T? Get<T>(string row, string? path = null) where T : Node => Dialog()?.FindChild(row, owned: false) is { } at ? path == null ? at as T : at.GetNodeOrNull<T>(path) : null;
            async Task Press(string row, string? path = null)
            {
                if (Get<BaseButton>(row, path) is { Disabled: false } button)
                    Click(button);
                else
                    Results.Add($"FAIL Imported: nothing to press at {row}/{path}");
                await Wait(menu, 0.2);
            }
            static ModPages.Setting? Of(ModPages.Page? page, string key) => page?.Settings.FirstOrDefault(s => s.Key == key);
            ModPages.Page? From(Imported.Library library) => Imported.All().FirstOrDefault(p => p.From == library);

            SettingsLink.TestPrefix = "SmmTest.";
            SettingsLink.TestReset();
            try
            {
                Check("Imported: nothing where no library has anything", Imported.All().Count == 0);

                // ModConfig.
                var told = new List<object>();
                Conf.ModConfigManager.All["SmmTestConf"] = new()
                {
                    ModId = "SmmTestConf", DisplayName = "Made With ModConfig", Entries =
                    [
                        new() { Type = Conf.ConfigType.Header, Label = "General" },
                        new() { Key = "on", Label = "[gold]Switch[/gold]", Description = "What it does", Type = Conf.ConfigType.Toggle, DefaultValue = true, OnChanged = told.Add },
                        new() { Key = "speed", Label = "Speed", Type = Conf.ConfigType.Slider, DefaultValue = 1, Min = 0.5f, Max = 5, Step = 0.1f, Format = "F1", OnChanged = told.Add },
                        new() { Type = Conf.ConfigType.Separator },
                        new() { Key = "mode", Label = "Mode", Type = Conf.ConfigType.Dropdown, DefaultValue = "Normal", Options = ["Easy", "Normal"], OnChanged = told.Add },
                        new() { Key = "key", Label = "Key", Type = Conf.ConfigType.KeyBind, DefaultValue = (long)Key.F9, OnChanged = told.Add },
                        new() { Key = "name", Label = "Name", Type = Conf.ConfigType.TextInput, DefaultValue = "Ann", MaxLength = 5, Validator = v => v is string { Length: > 0 }, OnChanged = told.Add },
                        new() { Key = "tint", Label = "Tint", Type = Conf.ConfigType.ColorPicker, DefaultValue = "#FF6600", OnChanged = told.Add },
                        new() { Key = "go", Label = "Go", Type = Conf.ConfigType.Button, ButtonText = "Now", OnChanged = told.Add },
                        new() { Key = "odd", Label = "Odd", Type = Conf.ConfigType.Toggle, DefaultValue = "not a switch" },
                    ],
                };
                var page = From(Imported.Library.ModConfig);
                Check("Imported: ModConfig's entries are settings, under their headers, one that can't be read left out and said", page is { Name: "Made With ModConfig", Partly: true }
                    && page.Settings.Select(s => s.Key).SequenceEqual(["on", "speed", "mode", "key", "name", "tint", "go"]) && page.Settings.All(s => s.Heading == "General")
                    && Of(page, "on") is { Label: "Switch", About: "What it does" }, string.Join(", ", page?.Settings.Select(s => $"{s.Heading}/{s.Label}") ?? []));
                ControlPanel.Show(screen);
                await Wait(menu, 0.2);
                await Press("Head_SmmTestConf", "SettingsButton");
                await Capture(menu, outDir, "76-imported");
                await Press("on", "Choices/Choice_False");
                await Press("mode", "Dropdown"); // a dropdown in ModConfig, so one here
                await Press("Pick_Easy");
                await Press("key", "KeyRow/ClearKey");
                await Press("go", "Press");
                Check("Imported: pressed here, the library has the value, in the type it keeps, and the mod is told", told.SequenceEqual([false, "Easy", 0L, true]), string.Join(", ", told));
                Check("Imported: a key can be none, and says so", Get<Button>("key", "KeyRow/Key")?.Text == "None" && Get<Button>("key", "KeyRow/ClearKey") is { Disabled: true });
                await Press("key", "KeyRow/Key");
                if (Get<Button>("key", "KeyRow/Key") is { } waiting)
                    waiting.EmitSignal(Control.SignalName.GuiInput, new InputEventKey { Keycode = Key.M, CtrlPressed = true, Pressed = true });
                await Wait(menu, 0.2);
                Check("Imported: a key with Ctrl is taken as ModConfig keeps it", told[^1] is long code && code == ((long)Key.M | (long)KeyModifierMask.MaskCtrl) && Get<Button>("key", "KeyRow/Key")?.Text == "Ctrl+M",
                    $"{told[^1]}, {Get<Button>("key", "KeyRow/Key")?.Text}");
                Check("Imported: a slider's number is in the mod's format", Get<Label>("speed", "Slider/Number")?.Text == "1.0" && Of(page, "speed") is { Step: 0.1 }, Get<Label>("speed", "Slider/Number")?.Text ?? "none");
                Check("Imported: what the mod's check refuses isn't set", page != null && Of(page, "name") is { } name && ModPages.Set(page, name, "") is { Outcome: ModPages.Outcome.Refused } && Get<LineEdit>("name", "Text") is { MaxLength: 5 });
                Check("Imported: says where the rest is", Get<Label>("Partly")?.Text.Contains("ModConfig") == true);
                told.Clear();
                await Press("ResetButton");
                await Press("YesButton");
                Check("Imported: Reset tells the mod only of what changed", told.SequenceEqual([true, "Normal", (long)Key.F9]), string.Join(", ", told));
                ControlPanel.Close();

                // BaseLib.
                var plain = new Base.PlainConfig();
                Base.ModConfigRegistry.TestAdd("SmmTestImported", plain);
                page = From(Imported.Library.BaseLib);
                Check("Imported: BaseLib's properties and buttons are settings, in the order written, but those it hides",
                    page?.Settings.Select(s => (s.Key, s.Label, s.Heading)).SequenceEqual([("On", "On label", "General label"), ("Scale", "Scale label", "General label"), ("Run", "Run label", "General label")]) == true,
                    string.Join(", ", page?.Settings.Select(s => $"{s.Key} {s.Label} {s.Heading}") ?? []));
                if (page != null)
                {
                    ControlPanel.ShowSettings(screen, page);
                    await Wait(menu, 0.2);
                    Check("Imported: BaseLib's number format", Get<Label>("Scale", "Slider/Number")?.Text == "1.0x");
                    await Press("On", "Choices/Choice_False");
                    Check("Imported: BaseLib is told and saves, and its condition hides a row", !Base.PlainConfig.On && plain is { Told: 1, Saved: 1, Reloaded: 0 } && Get<Control>("Scale") is { Visible: false }, $"{plain.Told}, {plain.Saved}");
                    await Press("Run", "Press");
                    Check("Imported: BaseLib's button is given its config", Base.PlainConfig.Runs == 1 && plain.Reloaded == 1, $"{Base.PlainConfig.Runs}");
                    ModPages.Reset(page);
                    Check("Imported: BaseLib's defaults", Base.PlainConfig.On && plain.Reloaded == 2);
                    ControlPanel.Close();
                }
                Base.ModConfigRegistry.Clear();
                Base.ModConfigRegistry.TestAdd("SmmTestImported", new Base.DrawnConfig());
                Check("Imported: a BaseLib page its mod draws itself isn't ours to show", From(Imported.Library.BaseLib) == null);

                // JmcModLib.
                var bound = new Jmc.UI.JmcKeyBinding(Key.F8, "pad_a", Jmc.UI.JmcKeyModifiers.Shift);
                Jmc.ConfigManager.Entries =
                [
                    new("DefaultGroup", "on", typeof(bool), true) { Attribute = new() { RestartRequired = true, Description = "About it" } }, new("DefaultGroup", "big", typeof(long), 5L),
                    new("DefaultGroup", "key", typeof(Jmc.UI.JmcKeyBinding), bound), new("DefaultGroup", "when", typeof(DateTime), default(DateTime)), new Jmc.Entry.SecretEntry(),
                ];
                page = From(Imported.Library.JmcModLib);
                Check("Imported: JmcModLib's entries are settings, but a password and a type there's no row for", page is { Partly: true }
                    && page.Settings.Select(s => (s.Key, s.Type.Name)).SequenceEqual([("DefaultGroup.on", "Boolean"), ("DefaultGroup.big", "Int32"), ("DefaultGroup.key", "Key")])
                    && page.Settings[0] is { Applies: ModPages.When.Restart, About: "About it", Heading: null }, string.Join(", ", page?.Settings.Select(s => $"{s.Key} {s.Type.Name}") ?? []));
                if (page is { Settings.Count: 3 })
                {
                    var set = (ModPages.Set(page, page.Settings[1], 7), ModPages.Set(page, page.Settings[2], Key.M | (Key)KeyModifierMask.MaskCtrl));
                    Check("Imported: JmcModLib gets its own types back, a key's controller button as it was", Equals(Jmc.ConfigManager.Entries[1].GetValue(), 7L)
                        && Equals(Jmc.ConfigManager.Entries[2].GetValue(), bound with { Keyboard = Key.M, Modifiers = Jmc.UI.JmcKeyModifiers.Ctrl }), $"{set}, {Jmc.ConfigManager.Entries[2].GetValue()}");
                }

                // KitLib. (JmcModLib's go first: the code of both is ours, and a mod has one page.)
                Jmc.ConfigManager.Entries = [];
                Kit.KitLibModSettingsRegistry.Pages.AddRange([new() { ModId = "SmmTestKit", Title = "One", BuildBody = () => new Label { Name = "KitBody", Text = "drawn by KitLib" } },
                    new() { ModId = "SmmTestKit", Title = "Two", BuildBody = () => throw new InvalidOperationException("made up") }]);
                page = From(Imported.Library.KitLib);
                if (page != null)
                {
                    ControlPanel.ShowSettings(screen, page);
                    await Wait(menu, 0.2);
                }
                Check("Imported: what KitLib draws is shown, and a page of it that fails says so", page is { Drawn.Count: 2 } && Get<Label>("KitBody")?.Text == "drawn by KitLib"
                    && Dialog()?.FindChildren("*", "Label", true, false).OfType<Label>().Any(l => l.Text == "Failed: made up") == true);
            }
            finally
            {
                ControlPanel.Close();
                Conf.ModConfigManager.All.Clear();
                Conf.ModConfigApi.Values.Clear();
                Base.ModConfigRegistry.Clear();
                Jmc.ConfigManager.Entries = [];
                Kit.KitLibModSettingsRegistry.Pages.Clear();
                SettingsLink.TestPrefix = "";
                SettingsLink.TestReset();
            }
        }
    }
}
