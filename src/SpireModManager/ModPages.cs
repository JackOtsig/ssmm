using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;

namespace SpireModManager;

// What a mod offers here, read from a static class of its own named ModMenuPage (docs/MOD-PAGES.md). Nothing to
// reference or register: its public properties are settings, its public methods with a [DisplayName] are
// the Control Panel's actions, described with .NET's own attributes.
//
// Settings are saved in the mod's own folder, as <mod id>.settings.json, with a copy in our data folder: Steam deletes
// the mod's folder when it's unsubscribed or downloaded afresh.
static class ModPages
{
    public const string ClassName = "ModMenuPage", ChangedHook = "SettingsChanged", TranslateHook = "Translate";

    public sealed class Setting(PropertyInfo member, object? initial)
    {
        public string Key => member.Name;
        public Type Type { get; } = member.PropertyType;
        public object? Default => initial;
        public string Label { get; } = member.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName is { Length: > 0 } name ? name : Spaced(member.Name);
        public string? About { get; } = member.GetCustomAttribute<DescriptionAttribute>()?.Description;
        public string? Heading { get; } = member.GetCustomAttribute<CategoryAttribute>()?.Category;
        public (double Min, double Max)? Range { get; } = Number(member.PropertyType) && member.GetCustomAttribute<RangeAttribute>() is { } range
            ? (Convert.ToDouble(range.Minimum, Invariant), Convert.ToDouble(range.Maximum, Invariant)) : null;
        // The values to pick from: an enum's, or [AllowedValues]; null for any.
        public IReadOnlyList<object>? Choices { get; } = member.PropertyType.IsEnum ? [.. Enum.GetValues(member.PropertyType).Cast<object>()]
            : member.GetCustomAttribute<AllowedValuesAttribute>() is { } allowed ? [.. allowed.Values.OfType<object>().Where(v => v.GetType() == member.PropertyType)] : null;

        public object? Value
        {
            get => member.GetValue(null);
            set => member.SetValue(null, value);
        }

        // A value as this setting takes it: in its range, one of its choices; null if it can't be.
        public object? Fit(object? value)
        {
            if (value == null || value.GetType() != Type || Choices is { } choices && !choices.Contains(value))
                return null;
            if (!Number(Type))
                return value;
            var number = Convert.ToDouble(value, Invariant);
            return !double.IsFinite(number) ? null : Range is { } range ? Convert.ChangeType(Math.Clamp(number, range.Min, range.Max), Type, Invariant) : value;
        }
    }

    public sealed class ModAction(MethodInfo method)
    {
        public string Key => method.Name;
        public string Label { get; } = method.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName ?? method.Name;
        public string? About { get; } = method.GetCustomAttribute<DescriptionAttribute>()?.Description;

        // Runs it: whether it worked, and what it says came of it (or null). Never throws.
        public async Task<(bool Worked, string? Said)> Run()
        {
            try
            {
                var result = method.Invoke(null, null);
                if (result is Task task)
                {
                    await task;
                    result = (task as Task<string>)?.Result;
                }
                return (true, result as string);
            }
            catch (Exception e)
            {
                var cause = e is TargetInvocationException { InnerException: { } inner } ? inner : e;
                Log.Error($"[{ModEntry.ModId}] {method.DeclaringType?.Assembly.GetName().Name}'s action {method.Name} failed: {cause}");
                return (false, cause.Message);
            }
        }
    }

    public sealed class Page(Mod mod, Type type, List<Setting> settings, List<ModAction> actions, string backup)
    {
        public Mod Mod => mod;
        public string Id => mod.manifest?.id ?? "";
        public string Name => mod.manifest?.name ?? Id;
        public IReadOnlyList<Setting> Settings => settings;
        public IReadOnlyList<ModAction> Actions => actions;
        public string File { get; } = Path.Combine(mod.path, $"{mod.manifest?.id}.settings.json");
        public string Backup => backup;
        // The saved values, with those of settings this version of the mod doesn't have.
        public JsonObject Saved { get; set; } = [];

        // The mod's own translation of its labels, where it has one.
        public string Say(string text)
        {
            try
            {
                return Hook(type, TranslateHook, typeof(string))?.Invoke(null, [text]) as string ?? text;
            }
            catch (Exception)
            {
                return text;
            }
        }

        // Tells the mod its settings were loaded or changed.
        public void Tell()
        {
            try
            {
                Hook(type, ChangedHook)?.Invoke(null, null);
            }
            catch (Exception e)
            {
                Log.Error($"[{ModEntry.ModId}] {Id}'s {ClassName}.{ChangedHook} failed: {(e as TargetInvocationException)?.InnerException ?? e}");
            }
        }
    }

    static readonly System.Globalization.CultureInfo Invariant = System.Globalization.CultureInfo.InvariantCulture;
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    static readonly List<Page> Pages = [];

    public static IReadOnlyList<Page> All => Pages;
    public static Page? For(Mod mod) => Pages.FirstOrDefault(p => p.Mod == mod);

#if DEVTOOLS
    // Self-test: a made-up mod's page among the others, then gone.
    public static void TestAdd(Page page) => Pages.Add(page);
    public static void TestRemove(Page page) => Pages.Remove(page);
#endif

    // Every loaded mod's page, its saved settings applied. Once, when the game has loaded all mods.
    public static void Load()
    {
        foreach (var mod in ModManager.Mods.Where(m => m.state == ModLoadState.Loaded && m.manifest?.id != null))
            try
            {
                if (Compat.Assemblies(mod).SelectMany(AccessTools.GetTypesFromAssembly).FirstOrDefault(t => t is { Name: ClassName, IsNested: false }) is { } type
                    && Read(mod, type, Path.Combine(Store.Dir, "settings")) is { } page)
                    Pages.Add(page);
            }
            catch (Exception e)
            {
                Log.Error($"[{ModEntry.ModId}] Could not read {mod.manifest?.id}'s {ClassName}, so it has no settings or actions here: {e}");
            }
        Log.Info($"[{ModEntry.ModId}] Mod pages: {(Pages.Count == 0 ? "none" : string.Join(", ", Pages.Select(p => $"{p.Id} ({p.Settings.Count} settings, {p.Actions.Count} actions)")))}");
    }

    // A mod's page with its saved settings applied, or null if it offers nothing.
    public static Page? Read(Mod mod, Type type, string backups)
    {
        const BindingFlags members = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;
        // In the order they're written in the class.
        var settings = type.GetProperties(members).Where(p => p is { GetMethod.IsPublic: true, SetMethod.IsPublic: true } && p.GetIndexParameters().Length == 0
                && (p.PropertyType == typeof(bool) || p.PropertyType == typeof(string) || p.PropertyType.IsEnum || Number(p.PropertyType)))
            .OrderBy(p => p.MetadataToken).Select(p => new Setting(p, p.GetValue(null))).ToList();
        var actions = type.GetMethods(members).Where(m => m.GetParameters().Length == 0 && !m.ContainsGenericParameters && m.IsDefined(typeof(DisplayNameAttribute)))
            .OrderBy(m => m.MetadataToken).Select(m => new ModAction(m)).ToList();
        if (settings.Count + actions.Count == 0)
            return null;
        var page = new Page(mod, type, settings, actions, Path.Combine(backups, $"{mod.manifest?.id}.settings.json"));
        if (settings.Count > 0)
        {
            Restore(page);
            page.Tell();
        }
        return page;
    }

    // Gives a setting a value, saves it and tells the mod. False if it doesn't fit, or it couldn't be saved anywhere
    // (then it holds until the game closes).
    public static bool Set(Page page, Setting setting, object? value)
    {
        if (setting.Fit(value) is not { } fits)
            return false;
        if (Equals(setting.Value, fits))
            return true;
        setting.Value = fits;
        page.Saved[setting.Key] = JsonSerializer.SerializeToNode(fits, setting.Type, Json);
        var saved = Save(page);
        page.Tell();
        return saved;
    }

    public static bool Reset(Page page)
    {
        foreach (var setting in page.Settings)
        {
            setting.Value = setting.Default;
            page.Saved.Remove(setting.Key);
        }
        var saved = Save(page);
        page.Tell();
        return saved;
    }

    // The mod folder's file, else our copy of it (then written back).
    static void Restore(Page page)
    {
        foreach (var file in new[] { page.File, page.Backup })
        {
            if (!File.Exists(file))
                continue;
            try
            {
                page.Saved = JsonNode.Parse(File.ReadAllText(file))?["settings"] as JsonObject ?? throw new JsonException("no \"settings\" in it");
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                Log.Warn($"[{ModEntry.ModId}] Could not read {file}, so it's left out: {e.Message}");
                KeepBroken(file);
                continue;
            }
            foreach (var setting in page.Settings)
                if (page.Saved[setting.Key] is { } saved)
                    Apply(page, setting, saved);
            if (file == page.Backup)
                Save(page);
            return;
        }
    }

    static void Apply(Page page, Setting setting, JsonNode saved)
    {
        object? value = null;
        try
        {
            value = setting.Fit(saved.Deserialize(setting.Type, Json));
        }
        catch (JsonException)
        {
            // another type than the setting's: said below
        }
        if (value != null)
            setting.Value = value;
        else
            Log.Warn($"[{ModEntry.ModId}] {page.Id}'s saved {setting.Key} ({saved.ToJsonString()}) doesn't fit the setting, so it starts at {setting.Default}");
    }

    // A file edited by hand with a slip in it: kept aside, as the next change writes over it.
    static void KeepBroken(string file)
    {
        try
        {
            File.Copy(file, file + ".broken", overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"[{ModEntry.ModId}] Could not keep a copy of {file}: {e.Message}");
        }
    }

    // True if it was saved in at least one of its two places. "settings" holds the values so the game, which reads every
    // .json in a mod's folder at launch, can't take one called "id" or "name" for a mod's manifest.
    static bool Save(Page page)
    {
        var text = new JsonObject { ["settings"] = page.Saved.DeepClone() }.ToJsonString(Json);
        var saved = false;
        foreach (var file in new[] { page.File, page.Backup })
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file) ?? ".");
                File.WriteAllText(file + ".tmp", text);
                File.Move(file + ".tmp", file, overwrite: true);
                saved = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"[{ModEntry.ModId}] Could not save {file}: {e.Message}");
            }
        return saved;
    }

    public static bool Number(Type type) => type == typeof(int) || type == typeof(float) || type == typeof(double);

    static MethodInfo? Hook(Type type, string name, params Type[] takes) =>
        type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, takes);

    // "SkipIntro" as "Skip Intro", for a property without a [DisplayName].
    static string Spaced(string name) => System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z0-9])(?=[A-Z])", " ");
}

// Right after the game has loaded every mod, before it builds its content from them.
[HarmonyPatch(typeof(OneTimeInitialization), nameof(OneTimeInitialization.ExecuteEssential))]
static class ModPagesPatch
{
    static void Prefix()
    {
        try
        {
            ModPages.Load();
        }
        catch (Exception e)
        {
            Log.Error($"[{ModEntry.ModId}] Could not load the mods' settings: {e}");
        }
    }
}
