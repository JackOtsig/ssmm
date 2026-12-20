using System.Collections;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;

namespace SpireModManager;

// Settings a mod made with another library, as pages of ours (ModPages.Page): the same rows, in the pause menu too. The
// library still has the value, saves it and tells the mod, through the calls its own menu makes. RitsuLib isn't here: its
// own page opens anywhere (SettingsLink).
//
// All by reflection and only what each library's own menu uses. What isn't there (a version without it) leaves out that
// setting, that mod or that library, never more. Read anew each time they're shown: mods register when they like, and
// the words follow the game's language. Main thread only.
static partial class Imported
{
    // In the order they're asked: the first that has a mod's settings is the one used.
    public enum Library { BaseLib, JmcModLib, ModConfig, KitLib }

    static string Prefix =>
#if DEVTOOLS
        SettingsLink.TestPrefix;
#else
        "";
#endif

    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.FlattenHierarchy;

    static readonly HashSet<string> Said = []; // failures, each logged once
    static readonly Dictionary<string, object?> First = []; // each value as it first was here, for "needs a restart"

    // Every mod's settings in these libraries, one page for a mod.
    public static List<ModPages.Page> All()
    {
        var pages = new List<ModPages.Page>();
        foreach (var (library, read) in new (Library, Func<IEnumerable<Func<ModPages.Page?>>>)[]
            { (Library.BaseLib, BaseLib), (Library.JmcModLib, JmcModLib), (Library.ModConfig, ModConfig), (Library.KitLib, KitLib) })
            Try(library.ToString(), () =>
            {
                foreach (var one in read())
                    Try($"a mod's settings in {library}", () =>
                    {
                        if (one() is { HasSettings: true } page && !pages.Any(p => p.Mod != null ? p.Mod == page.Mod : p.Id == page.Id))
                            pages.Add(page);
                    });
            });
        return pages;
    }

    public static ModPages.Page? For(Mod mod) => All().FirstOrDefault(p => p.Mod == mod);

    static void Try(string what, Action act)
    {
        try
        {
            act();
        }
        catch (Exception e)
        {
            var cause = e is TargetInvocationException { InnerException: { } inner } ? inner : e;
            if (Said.Add(what + cause.Message))
                Log.Warn($"[{ModEntry.ModId}] Couldn't read {what}, so it's left out (logged once): {cause}");
        }
    }

    // One setting, or null where it can't be read.
    static ModPages.Setting? One(string? name, Func<ModPages.Setting?> read)
    {
        ModPages.Setting? setting = null;
        Try($"the setting {name}", () => setting = read());
        return setting;
    }

    // Changes when a mod registers with one of them, for what's kept of which mods have settings.
    public static int Count()
    {
        var count = 0;
        Try("how many mods have settings", () => count = new[]
        {
            Call(Named("BaseLib.Config.ModConfigRegistry"), null, "GetAll"), Named("JmcModLib.Config.ConfigManager")?.GetField("Entries", Any)?.GetValue(null),
            Named("ModConfig.ModConfigManager")?.GetProperty("Registrations", Any)?.GetValue(null), Call(Named("KitLib.Abstractions.Modding.KitLibModSettingsRegistry"), null, "GetRegisteredModIds"),
        }.Sum(all => (all as ICollection)?.Count ?? 0));
        return count;
    }

    static readonly Dictionary<string, Type?> Types = [];
    static int _assemblies;

    // Kept, as looking through every assembly is slow. One that isn't there is looked for again once more are loaded.
    static Type? Named(string name)
    {
        var loaded = AppDomain.CurrentDomain.GetAssemblies().Length;
        if (loaded != _assemblies)
        {
            _assemblies = loaded;
            foreach (var missing in Types.Where(t => t.Value == null).Select(t => t.Key).ToList())
                Types.Remove(missing);
        }
        if (!Types.TryGetValue(Prefix + name, out var type))
            Types[Prefix + name] = type = Bmm.TypeNamed(Prefix + name);
        return type;
    }

    static object? Get(object? of, string name) => of?.GetType().GetProperty(name, Any)?.GetValue(of);
    static T? Get<T>(object? of, string name) => Get(of, name) is T value ? value : default;

    // A method by its name and how many arguments it takes; null if it isn't there.
    static object? Call(Type? type, object? on, string name, params object?[] args) =>
        type?.GetMethods(Any).FirstOrDefault(m => m.Name == name && !m.IsGenericMethod && m.GetParameters() is var takes && takes.Length == args.Length
            && takes.Zip(args).All(p => p.Second == null || p.First.ParameterType.IsInstanceOfType(p.Second)))?.Invoke(on, args);

    static string? Words(Type? type, object? on, string name, params object?[] args) => Plain(Call(type, on, name, args) as string);

    // Without the game's markup ([gold]...[/gold]), and null for nothing.
    static string? Plain(string? text) => text == null ? null : Markup().Replace(text, "").Trim() is { Length: > 0 } plain ? plain : null;

    [System.Text.RegularExpressions.GeneratedRegex(@"\[/?[a-zA-Z_]+(=[^\]]*)?\]")]
    private static partial System.Text.RegularExpressions.Regex Markup();

    // The mod with an id, or the one whose code this is.
    static Mod? ModOf(string? id, Assembly? code) =>
        ModManager.Mods.FirstOrDefault(m => m.state == ModLoadState.Loaded && string.Equals(m.manifest?.id, id, StringComparison.OrdinalIgnoreCase))
        ?? (code == null ? null : SettingsLink.OwnerOf(code));

    static ModPages.Page Page(Library library, Mod? mod, string id, string? name, List<ModPages.Setting> settings, Action<bool>? changed = null, bool partly = false)
    {
        foreach (var setting in settings.Where(s => s.Applies == ModPages.When.Restart))
        {
            var key = $"{library}/{id}/{setting.Key}";
            First.TryAdd(key, setting.Value);
            setting.AtLaunch = First[key];
        }
        return new(mod, null, settings, [], "")
        {
            Id = mod?.manifest?.id ?? id, Name = mod?.manifest?.name ?? name ?? id, From = library, Changed = changed, Partly = partly,
        };
    }

    // Whole numbers as int, others as they are or as double; null for one that doesn't fit.
    static Type? NumberType(Type type, object? value)
    {
        if (type == typeof(int) || type == typeof(float) || type == typeof(double))
            return type;
        if (type == typeof(decimal))
            return typeof(double);
        var whole = type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort)
            || (type == typeof(uint) || type == typeof(long) || type == typeof(ulong)) && Math.Abs(Convert.ToDouble(value)) <= int.MaxValue;
        return whole ? typeof(int) : null;
    }

    static object? As(object? value, Type type) => value == null || value.GetType() == type ? value : Convert.ChangeType(value, type, System.Globalization.CultureInfo.InvariantCulture);

    static (double, double)? Ends(double min, double max) => min < max && double.IsFinite(min) && double.IsFinite(max) ? (min, max) : null;
    static double StepOf(double step, double min, double max) => step > 0 && double.IsFinite(step) ? step : (max - min) / 100;

    static Color? Hex(string? text) => text is { Length: > 0 } && Color.HtmlIsValid(text) ? Color.FromHtml(text) : null;

    // --- BaseLib: a class with static properties, described by attributes and the game's text files.

    static IEnumerable<Func<ModPages.Page?>> BaseLib() =>
        Call(Named("BaseLib.Config.ModConfigRegistry"), null, "GetAll") is IEnumerable all ? all.Cast<object>().Select<object, Func<ModPages.Page?>>(c => () => BaseLibPage(c)) : [];

    static object? Attribute(MemberInfo member, string name)
    {
        foreach (var attribute in member.GetCustomAttributes(true))
            for (var type = attribute.GetType(); type != null; type = type.BaseType)
                if (type.FullName == Prefix + "BaseLib.Config." + name)
                    return attribute;
        return null;
    }

    static ModPages.Page? BaseLibPage(object config)
    {
        var type = config.GetType();
        // One that draws its own page has to be opened in BaseLib.
        if (type.GetMethod("SetupConfigUI", Any)?.DeclaringType != Named("BaseLib.Config.SimpleModConfig") || Call(type, config, "VisibleInModList") is false
            || type.GetField("ConfigProperties", Any)?.GetValue(config) is not IEnumerable<PropertyInfo> properties)
            return null;
        var prefix = Get<string>(config, "ModPrefix") ?? "";
        var owner = type.Assembly.GetName().Name ?? "";
        string? Game(string key) => LocString.Exists("settings_ui", prefix + key) ? new LocString("settings_ui", prefix + key).GetRawText() : null;
        string Label(string name) => Words(type, config, "GetLabelText", name) ?? name;

        var settings = new List<ModPages.Setting>();
        var partly = false;
        string? heading = null;
        var members = properties.Where(p => Attribute(p, "ConfigHideInUI") == null).Select(p => (Member: (MemberInfo)p, Order: p.GetMethod?.MetadataToken ?? 0))
            .Concat(type.GetMethods(Any).Where(m => Attribute(m, "ConfigButtonAttribute") != null).Select(m => (Member: (MemberInfo)m, Order: m.MetadataToken))).OrderBy(m => m.Order);
        foreach (var (member, _) in members)
        {
            if (Get<string>(Attribute(member, "ConfigSectionAttribute"), "Name") is { } section)
                heading = Label(section);
            var slug = StringHelper.Slugify(member.Name);
            var tip = Get(Attribute(member, "ConfigHoverTipAttribute"), "Enabled") is bool on ? on : Attribute(type, "ConfigHoverTipsByDefaultAttribute") != null;
            var about = tip ? Plain(Game(slug + ".hover.desc")) : null;
            var shown = Attribute(member, "ConfigVisibleIfAttribute") is { } when ? Call(Named("BaseLib.Config.SimpleModConfig"), config, "BuildVisibilityCondition", when, member) as Func<bool> : null;
            ModPages.Setting? setting = null;
            if (member is MethodInfo method)
            {
                // It may ask for its config, but not for the row and button of BaseLib's own page.
                if (method.GetParameters().All(p => p.ParameterType.IsInstanceOfType(config)))
                    setting = new(method.Name, typeof(void), owner, () => null, _ => method.Invoke(method.IsStatic ? null : config, [.. method.GetParameters().Select(_ => config)]))
                    {
                        Label = Label(method.Name), About = about, Heading = heading, ShownWhen = shown,
                        ButtonWords = Label(Get<string>(Attribute(method, "ConfigButtonAttribute"), "ButtonLabelKey") ?? method.Name),
                    };
            }
            else if (member is PropertyInfo property)
                setting = One(property.Name, () => BaseLibSetting(config, property, owner, Label(property.Name), about, heading, shown, Game));
            if (setting != null)
                settings.Add(setting);
            else
                partly = true;
        }
        var id = Get<string>(config, "ModId") ?? owner;
        return Page(Library.BaseLib, ModOf(id, type.Assembly), id, null, settings, all =>
        {
            Call(type, config, "Changed");
            if (all)
                Call(type, config, "ConfigReloaded");
            Call(type, config, "SaveDebounced", 500);
        }, partly);
    }

    static ModPages.Setting? BaseLibSetting(object config, PropertyInfo property, string owner, string label, string? about, string? heading, Func<bool>? shown, Func<string, string?> game)
    {
        var type = property.PropertyType;
        var slug = StringHelper.Slugify(property.Name);
        var initial = (config.GetType().GetMethod("GetDefaultValue", Any)?.MakeGenericMethod(typeof(object)))?.Invoke(config, [property.Name]);
        var resets = Attribute(property, "ConfigIgnoreRestoreDefaultsAttribute") == null;
        Func<object?> get = () => property.GetValue(null);
        Action<object?> set = value => property.SetValue(null, value);

        if (type == typeof(string) && Attribute(property, "ConfigColorPickerAttribute") != null)
            return new(property.Name, typeof(Color), owner, () => Hex(get() as string) ?? Colors.White, value => set(value is Color c ? "#" + c.ToHtml() : null))
                { Label = label, About = about, Heading = heading, ShownWhen = shown, Default = Hex(initial as string), Resets = resets && Hex(initial as string) != null };
        if (type == typeof(bool) || type == typeof(Color))
            return new(property.Name, type, owner, get, set) { Label = label, About = about, Heading = heading, ShownWhen = shown, Default = initial, Resets = resets };
        if (type == typeof(string))
        {
            var text = Attribute(property, "ConfigTextInputAttribute");
            var pattern = Get<string>(text, "AllowedCharactersRegex") is { } allowed ? new System.Text.RegularExpressions.Regex($"^(?:{allowed})$") : null;
            return new(property.Name, type, owner, get, set)
            {
                Label = label, About = about, Heading = heading, ShownWhen = shown, Default = initial, Resets = resets && initial != null,
                MostLetters = Get<int>(text, "MaxLength"), Accepts = value => pattern?.IsMatch((string)value) != false,
            };
        }
        if (type == typeof(int) || type == typeof(float) || type == typeof(double))
        {
            var slider = Attribute(property, "ConfigSliderAttribute");
            var (min, max, step) = slider == null ? (0, 100, 1) : (Get<double>(slider, "Min"), Get<double>(slider, "Max"), Get<double>(slider, "Step"));
            var format = game(slug + ".sliderFormat") ?? Get<string>(slider, "Format") ?? Get<string>(Attribute(property, "SliderLabelFormatAttribute"), "Format");
            return new(property.Name, type, owner, get, set)
            {
                Label = label, About = about, Heading = heading, ShownWhen = shown, Default = initial, Resets = resets,
                Range = Ends(min, max), Step = StepOf(step, min, max), NumberWords = format == null ? null : value => string.Format(Menus.Culture, format, value),
            };
        }
        if (!type.IsEnum)
            return null;
        var named = Get<string>(Attribute(property, "ConfigDropdownOverrideLocalizationAttribute"), "OverridePropertyName") ?? slug;
        return new(property.Name, type, owner, get, set)
        {
            Label = label, About = about, Heading = heading, ShownWhen = shown, Default = initial, Resets = resets,
            Dropdown = true, Choices = [.. Enum.GetValues(type).Cast<object>()], ChoiceWords = choice => Plain(game($"{named}.{choice}")) ?? choice.ToString() ?? "",
        };
    }

    // --- JmcModLib: entries by the mod's assembly, each with a value, a type and an attribute for its control.

    static IEnumerable<Func<ModPages.Page?>> JmcModLib()
    {
        if (Named("JmcModLib.Config.ConfigManager") is not { } manager || Named("JmcModLib.Config.Entry.ConfigEntry") is not { } entry)
            return [];
        var groups = manager.GetMethod("GetGroups", [typeof(Assembly)]);
        var entries = manager.GetMethod("GetEntries", [typeof(string), typeof(Assembly)]);
        if (groups == null || entries == null)
            return [];
        return AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic).Select<Assembly, Func<ModPages.Page?>>(assembly => () =>
        {
            var settings = new List<ModPages.Setting>();
            var partly = false;
            var names = (groups.Invoke(null, [assembly]) as IEnumerable<string> ?? []).ToList();
            foreach (var group in names)
            {
                var all = (entries.Invoke(null, [group, assembly]) as IEnumerable ?? Array.Empty<object>()).Cast<object>().ToList();
                var typed = Array.CreateInstance(entry, all.Count);
                for (var i = 0; i < all.Count; i++)
                    typed.SetValue(all[i], i);
                var heading = group == "DefaultGroup" && names.Count == 1 ? null : Words(Named("JmcModLib.Config.ConfigLocalization"), null, "GetGroupName", assembly, group, typed) ?? group;
                foreach (var one in all)
                    if (One(Get<string>(one, "Key"), () => JmcSetting(one, heading == "DefaultGroup" ? null : heading, assembly)) is { } setting)
                        settings.Add(setting);
                    else
                        partly = true;
            }
            if (settings.Count == 0)
                return null;
            var registry = Named("JmcModLib.Core.ModRegistry") ?? Named("JmcModLib.ModRegistry");
            var id = Words(registry, null, "GetModId", assembly) ?? assembly.GetName().Name ?? "";
            return Page(Library.JmcModLib, ModOf(id, assembly), id, Words(registry, null, "GetDisplayName", assembly), settings, partly: partly);
        });
    }

    static ModPages.Setting? JmcSetting(object entry, string? heading, Assembly assembly)
    {
        var words = Named("JmcModLib.Config.ConfigLocalization");
        var key = Get<string>(entry, "Key") ?? "";
        var (kind, attribute) = (Get(entry, "UIAttribute"), Get(entry, "Attribute"));
        var label = Words(words, null, "GetDisplayName", entry) ?? Get<string>(entry, "DisplayName") ?? key;
        var about = Words(words, null, "GetDescription", entry) ?? Plain(Get<string>(attribute, "Description"));
        var applies = Get<bool>(attribute, "RestartRequired") ? ModPages.When.Restart : ModPages.When.Now;
        var owner = assembly.GetName().Name ?? "";
        Func<bool> shown = () => Call(Named("JmcModLib.Config.UI.UIVisibilityResolver"), null, "IsVisible", entry) is not false;
        Func<object?> get = () => Call(entry.GetType(), entry, "GetValue");
        Action<object?> set = value => Call(entry.GetType(), entry, "SetValue", value);
        var type = Get<Type>(entry, "ValueType") is { } given ? Nullable.GetUnderlyingType(given) ?? given : typeof(object);
        var initial = Get(entry, "DefaultValue");

        if (type == typeof(void))
            return Get<string>(entry, "ButtonText") is not { } text ? null // a password or the like: only in its own menu
                : new(key, type, owner, () => null, set) { Label = label, About = about, Heading = heading, ShownWhen = shown, ButtonWords = Words(words, null, "GetButtonText", entry) ?? text };

        ModPages.Setting Made(Type shownAs, Func<object?, object?> from, Func<object?, object?> to, IReadOnlyList<object>? choices = null, Func<object, string>? choiceWords = null,
            (double, double)? range = null, double step = 0, int letters = 0, bool keys = false) =>
            new(key, shownAs, owner, () => from(get()), value => set(to(value)))
            {
                Label = label, About = about, Heading = heading, ShownWhen = shown, Applies = applies, Default = from(initial), Resets = from(initial) != null,
                Choices = choices, ChoiceWords = choiceWords, Dropdown = choices != null, Range = range, Step = step, MostLetters = letters, AnyKeys = keys,
            };
        static object? Same(object? value) => value;

        if (type == typeof(bool) || type == typeof(Color))
            return Made(type, Same, Same);
        if (type == typeof(Key))
            return Made(type, Same, Same, keys: true);
        if (type.FullName == Prefix + "JmcModLib.Config.UI.JmcKeyBinding")
            return Get(kind, "AllowKeyboard") is false ? null : Made(typeof(Key), KeyOf, value => WithKey(get(), value), keys: true);
        var dropdown = kind?.GetType().Name == "UIDropdownAttribute";
        if (type.IsEnum || type == typeof(string) && dropdown)
        {
            var names = Call(Named("JmcModLib.Config.UI.DropdownOptionsResolver"), null, "Resolve", entry, dropdown ? kind : null, type) as IEnumerable<string>
                ?? (type.IsEnum ? Enum.GetNames(type) : Get<IEnumerable<string>>(kind, "Options") ?? []);
            List<object> choices = type.IsEnum ? [.. names.Where(n => Enum.IsDefined(type, n)).Select(n => Enum.Parse(type, n))] : [.. names.Distinct()];
            return choices.Count == 0 ? null : Made(type, Same, Same, choices, choice => Words(words, null, "GetOptionText", entry, choice.ToString()) ?? choice.ToString() ?? "");
        }
        if (type == typeof(string))
            return get() is string lines && lines.Contains('\n') ? null : Made(type, Same, Same, letters: Get<int>(kind, "CharacterLimit"));
        if (!type.IsPrimitive && type != typeof(decimal) || type == typeof(char) || NumberType(type, get()) is not { } number)
            return null;
        var slider = Get(kind, "Min") is double && Get(kind, "Max") is double;
        var (min, max) = (Get<double>(kind, "Min"), Get<double>(kind, "Max"));
        return Made(number, value => As(value, number), value => As(value, type), range: slider ? Ends(min, max) : null, step: StepOf(Get<double>(kind, "Step"), min, max));
    }

    // Its Ctrl, Shift, Alt and Meta, as bits 1, 2, 4 and 8, and Godot's.
    static readonly (int Theirs, Key Ours)[] Modifiers = [(1, (Key)KeyModifierMask.MaskCtrl), (2, (Key)KeyModifierMask.MaskShift), (4, (Key)KeyModifierMask.MaskAlt), (8, (Key)KeyModifierMask.MaskMeta)];

    static object? KeyOf(object? binding)
    {
        var modifiers = Convert.ToInt32(Get(binding, "Modifiers") ?? 0);
        return Modifiers.Where(m => (modifiers & m.Theirs) != 0).Aggregate(Get<Key>(binding, "Keyboard"), (key, m) => key | m.Ours);
    }

    // Its controller button and whether it's on stay as they are.
    static object? WithKey(object? binding, object? value)
    {
        var key = value is Key given ? given : Key.None;
        var with = binding?.GetType().GetMethods().FirstOrDefault(m => m.Name == "WithKeyboard" && m.GetParameters().Length == 2)
            ?? throw new MissingMethodException("JmcKeyBinding.WithKeyboard");
        var modifiers = Modifiers.Where(m => (key & m.Ours) != 0).Sum(m => m.Theirs);
        return with.Invoke(binding, [key & (Key)KeyModifierMask.CodeMask, Enum.ToObject(with.GetParameters()[1].ParameterType, modifiers)]);
    }

    // --- ModConfig: a list of entries for each mod id, the values by name.

    static IEnumerable<Func<ModPages.Page?>> ModConfig() =>
        Named("ModConfig.ModConfigManager")?.GetProperty("Registrations", Any)?.GetValue(null) is IDictionary all ? all.Values.Cast<object>().Select<object, Func<ModPages.Page?>>(r => () => ModConfigPage(r)) : [];

    static ModPages.Page? ModConfigPage(object registration)
    {
        var id = Get<string>(registration, "ModId") ?? "";
        var settings = new List<ModPages.Setting>();
        var partly = false;
        string? heading = null;
        Assembly? code = null;
        foreach (var entry in (Get<IEnumerable>(registration, "Entries") ?? Array.Empty<object>()).Cast<object>())
        {
            code ??= Get<Delegate>(entry, "OnChanged")?.Method.DeclaringType?.Assembly;
            var kind = Get(entry, "Type")?.ToString();
            if (kind == "Header")
                heading = ModConfigWords("ResolveLabel", entry) ?? Plain(Get<string>(entry, "Label"));
            else if (kind != "Separator")
            {
                if (One($"{id} {Get<string>(entry, "Key")}", () => ModConfigSetting(id, entry, kind, heading)) is { } setting)
                    settings.Add(setting);
                else
                    partly = true;
            }
        }
        return Page(Library.ModConfig, ModOf(id, code), id, Words(registration.GetType(), registration, "GetLocalizedName") ?? Get<string>(registration, "DisplayName"), settings, partly: partly);
    }

    static string? ModConfigWords(string method, params object?[] args) => Words(Named("ModConfig.SettingsTabInjector"), null, method, args);

    static ModPages.Setting? ModConfigSetting(string id, object entry, string? kind, string? heading)
    {
        var api = Named("ModConfig.ModConfigApi");
        var key = Get<string>(entry, "Key") ?? "";
        var label = ModConfigWords("ResolveLabel", entry) ?? Plain(Get<string>(entry, "Label")) ?? key;
        var about = ModConfigWords("ResolveDescription", entry) ?? Plain(Get<string>(entry, "Description"));
        var initial = Get(entry, "DefaultValue");
        var read = api?.GetMethod("GetValue", BindingFlags.Public | BindingFlags.Static);
        object? Value(Type type) => read?.MakeGenericMethod(type).Invoke(null, [id, key]);
        void Set(object? value) => Call(api, null, "SetValue", id, key, value);

        if (kind == "Button")
            return new(key.Length > 0 ? key : label, typeof(void), id, () => null, _ => Get<Delegate>(entry, "OnChanged")?.DynamicInvoke(true))
                { Label = label, About = about, Heading = heading, ButtonWords = ModConfigWords("ResolveButtonText", entry) ?? Plain(Get<string>(entry, "ButtonText")) ?? label };
        if (read == null || key.Length == 0)
            return null;
        switch (kind)
        {
            case "Toggle":
                return new(key, typeof(bool), id, () => Value(typeof(bool)), Set) { Label = label, About = about, Heading = heading, Default = As(initial, typeof(bool)), Resets = true };
            case "Slider":
                var (min, max) = (Get<float>(entry, "Min"), Get<float>(entry, "Max"));
                var format = Get<string>(entry, "Format") ?? "F0";
                return new(key, typeof(float), id, () => Value(typeof(float)), Set)
                {
                    Label = label, About = about, Heading = heading, Default = As(initial, typeof(float)), Resets = true,
                    Range = Ends(min, max), Step = StepOf(Exact(Get<float>(entry, "Step")), min, max), NumberWords = value => value.ToString(format, Menus.Culture),
                };
            case "Dropdown":
                var options = Get<string[]>(entry, "Options") ?? [];
                return options.Length == 0 ? null : new(key, typeof(string), id, () => Value(typeof(string)), Set)
                {
                    Label = label, About = about, Heading = heading, Default = initial as string, Resets = initial is string, Dropdown = true, Choices = [.. options.Distinct()],
                    ChoiceWords = choice => ModConfigWords("ResolveDropdownOption", entry, Array.IndexOf(options, choice)) ?? (string)choice,
                };
            case "KeyBind":
                return new(key, typeof(Key), id, () => (Key)(Value(typeof(long)) is long code ? code : 0), value => Set(value is Key pressed ? (long)pressed : 0L))
                    { Label = label, About = about, Heading = heading, Default = (Key)Convert.ToInt64(initial), Resets = true, AnyKeys = true };
            case "TextInput":
                return new(key, typeof(string), id, () => Value(typeof(string)), Set)
                {
                    Label = label, About = about, Heading = heading, Default = initial as string, Resets = initial is string, MostLetters = Get<int>(entry, "MaxLength"),
                    Accepts = value => Get<Func<object, bool>>(entry, "Validator")?.Invoke(value) != false,
                };
            case "ColorPicker":
                return new(key, typeof(Color), id, () => Hex(Value(typeof(string)) as string) ?? Colors.White, value => Set(value is Color c ? "#" + c.ToHtml(false).ToUpperInvariant() : "#FFFFFF"))
                    { Label = label, About = about, Heading = heading, Default = Hex(initial as string), Resets = Hex(initial as string) != null };
            default:
                return null;
        }
    }

    // 0.1f as 0.1, not 0.10000000149: a slider's steps add up.
    static double Exact(float value) => double.Parse(value.ToString("R", System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture);

    // --- KitLib: each page draws itself.

    static IEnumerable<Func<ModPages.Page?>> KitLib()
    {
        var registry = Named("KitLib.Abstractions.Modding.KitLibModSettingsRegistry");
        // Without its panel there's nothing to draw them with.
        if (Named("KitLib.Abstractions.Modding.KitLibModSettingsUiApi")?.GetProperty("IsAvailable", Any)?.GetValue(null) is not true
            || Call(registry, null, "GetRegisteredModIds") is not IEnumerable<string> ids)
            return [];
        return ids.Select<string, Func<ModPages.Page?>>(id => () =>
        {
            var pages = (Call(registry, null, "GetPages", id) as IEnumerable ?? Array.Empty<object>()).Cast<object>().ToList();
            var code = pages.Select(p => Get<Delegate>(p, "BuildBody")?.Method.DeclaringType?.Assembly).FirstOrDefault(a => a != null);
            var mod = ModOf(id, code);
            return new(mod, null, [], [], "")
            {
                Id = mod?.manifest?.id ?? id, Name = mod?.manifest?.name ?? id, From = Library.KitLib,
                Drawn = [.. pages.Select(p => (Plain(Get<string>(p, "Title")) ?? "", (Func<object?>)(() => Get<Func<object>>(p, "BuildBody")?.Invoke())))],
            };
        });
    }
}
