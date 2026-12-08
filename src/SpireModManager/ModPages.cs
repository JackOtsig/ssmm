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

    // What came of a change: made and saved; a value the setting doesn't take; made, but it only lasts until the game
    // closes; the mod's own setter threw (Message says why).
    public enum Outcome { Changed, Refused, NotSaved, Failed }

    public readonly record struct Result(Outcome Outcome, string? Message = null)
    {
        public static implicit operator bool(Result result) => result.Outcome == Outcome.Changed;
    }

    public sealed class Setting
    {
        readonly PropertyInfo _member;
        bool _getterFailed;

        public string Key => _member.Name;
        public Type Type => _member.PropertyType;
        public object? Default { get; }
        public string Label { get; }
        public string? About { get; }
        public string? Heading { get; }
        public (double Min, double Max)? Range { get; }
        // The values to pick from: an enum's, or [AllowedValues]; null for any.
        public IReadOnlyList<object>? Choices { get; }

        // Throws what the mod's getter does: such a setting is left out (Read). Attributes that make no sense are left
        // out and said (problem).
        public Setting(PropertyInfo member, Action<string> problem)
        {
            _member = member;
            Default = member.GetValue(null);
            Label = member.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName is { Length: > 0 } name ? name : Spaced(member.Name);
            About = member.GetCustomAttribute<DescriptionAttribute>()?.Description;
            Heading = member.GetCustomAttribute<CategoryAttribute>()?.Category;
            Range = member.GetCustomAttribute<RangeAttribute>() is { } range ? Ends(range, problem) : null;
            Choices = Type.IsEnum ? [.. Enum.GetValues(Type).Cast<object>()]
                : member.GetCustomAttribute<AllowedValuesAttribute>() is { } allowed ? Allowed(allowed, problem) : null;
            if (Default != null && !Equals(Fit(Default), Default))
                problem($"{Key}: its own default ({Default}) isn't a value it takes");
        }

        (double, double)? Ends(RangeAttribute range, Action<string> problem)
        {
            if (!Number(Type))
            {
                problem($"{Key}: [Range] is only for int, float and double, so it's left out");
                return null;
            }
            try
            {
                var (min, max) = (Convert.ToDouble(range.Minimum, Invariant), Convert.ToDouble(range.Maximum, Invariant));
                if (min < max && double.IsFinite(min) && double.IsFinite(max))
                    return (min, max);
                problem($"{Key}: [Range]'s minimum has to be below its maximum, so it's left out");
            }
            catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException)
            {
                problem($"{Key}: [Range]'s ends can't be read as numbers, so it's left out");
            }
            return null;
        }

        // Each as the property's type: [AllowedValues(1, 2)] on a double gives ints.
        List<object>? Allowed(AllowedValuesAttribute allowed, Action<string> problem)
        {
            var values = new List<object>();
            foreach (var value in allowed.Values)
                try
                {
                    if (value != null && Convert.ChangeType(value, Type, Invariant) is { } converted
                        && (Type != typeof(int) || Convert.ToDouble(value, Invariant) == Convert.ToDouble(converted, Invariant)))
                        values.Add(converted);
                    else
                        problem($"{Key}: [AllowedValues] has {value ?? "null"}, which isn't a value of {Type.Name}");
                }
                catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException)
                {
                    problem($"{Key}: [AllowedValues] has {value}, which isn't a value of {Type.Name}");
                }
            if (values.Count > 0)
                return values;
            problem($"{Key}: [AllowedValues] has no value it can use, so it's left out");
            return null;
        }

        // The mod's getter may throw later on: then the default, said once.
        public object? Value
        {
            get
            {
                try
                {
                    return _member.GetValue(null);
                }
                catch (Exception e)
                {
                    if (!_getterFailed)
                        Log.Error($"[{ModEntry.ModId}] {_member.DeclaringType?.Assembly.GetName().Name}'s setting {Key} can't be read (logged once): {Cause(e)}");
                    _getterFailed = true;
                    return Default;
                }
            }
        }

        // Null when it was set, else what the mod's setter threw.
        public string? Give(object? value)
        {
            try
            {
                _member.SetValue(null, value);
                return null;
            }
            catch (Exception e)
            {
                Log.Error($"[{ModEntry.ModId}] {_member.DeclaringType?.Assembly.GetName().Name}'s setting {Key} refused {value}: {Cause(e)}");
                return Cause(e).Message;
            }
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
                if ((result switch { Task t => t, ValueTask t => t.AsTask(), ValueTask<string> t => t.AsTask(), _ => null }) is { } task)
                {
                    await task;
                    result = (task as Task<string>)?.Result;
                }
                return (true, result as string);
            }
            catch (Exception e)
            {
                var cause = Cause(e);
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
        // What else the file has at its top, kept as it is.
        public List<KeyValuePair<string, JsonNode?>> Others { get; set; } = [];
        // What was left out of the page or had to be guessed, for its author (PageCheck).
        public IReadOnlyList<string> Problems { get; init; } = [];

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
                Log.Error($"[{ModEntry.ModId}] {Id}'s {ClassName}.{ChangedHook} failed: {Cause(e)}");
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
                // Of several, the first by full name (PageCheck says so).
                var types = Compat.Assemblies(mod).SelectMany(AccessTools.GetTypesFromAssembly).Where(t => t is { Name: ClassName, IsNested: false })
                    .OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();
                if (types.Count > 0 && Read(mod, types[0], Path.Combine(Store.Dir, "settings"), types) is { } page)
                    Pages.Add(page);
            }
            catch (Exception e)
            {
                Log.Error($"[{ModEntry.ModId}] Could not read {mod.manifest?.id}'s {ClassName}, so it has no settings or actions here: {e}");
            }
        Log.Info($"[{ModEntry.ModId}] Mod pages: {(Pages.Count == 0 ? "none" : string.Join(", ", Pages.Select(p => $"{p.Id} ({p.Settings.Count} settings, {p.Actions.Count} actions)")))}");
    }

    // A mod's page with its saved settings applied, or null if it offers nothing. One member that can't be read is left
    // out, and the rest stays. all: every class of the mod's with the name.
    public static Page? Read(Mod mod, Type type, string backups, IReadOnlyList<Type>? all = null)
    {
        var problems = PageCheck.Of(type, all ?? [type]).ToList();
        var settings = new List<Setting>();
        // In the order they're written in the class.
        foreach (var property in type.GetProperties(Members).Where(p => WhyNotSetting(p) == null).OrderBy(p => p.MetadataToken))
            try
            {
                settings.Add(new Setting(property, problems.Add));
            }
            catch (Exception e)
            {
                problems.Add($"{property.Name}: it can't be read, so it's left out ({Cause(e).Message})");
            }
        var actions = type.GetMethods(Members).Where(m => m.IsDefined(typeof(DisplayNameAttribute)) && WhyNotAction(m) == null)
            .OrderBy(m => m.MetadataToken).Select(m => new ModAction(m)).ToList();
        foreach (var problem in problems)
            Log.Warn($"[{ModEntry.ModId}] {mod.manifest?.id} {ClassName}: {problem}");
        if (settings.Count + actions.Count + problems.Count == 0)
            return null;
        var page = new Page(mod, type, settings, actions, Path.Combine(backups, $"{mod.manifest?.id}.settings.json")) { Problems = problems };
        if (settings.Count > 0)
        {
            Restore(page);
            page.Tell();
        }
        return page;
    }

    const BindingFlags Members = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;

    // Why a property isn't a setting, or null if it is one.
    public static string? WhyNotSetting(PropertyInfo property) =>
        property.GetMethod is not { IsStatic: true } ? "it has to be static, with a get"
        : property is not { GetMethod.IsPublic: true, SetMethod.IsPublic: true } ? "it needs a public get and a public set"
        : property.GetIndexParameters().Length > 0 ? "it takes an index"
        : property.PropertyType == typeof(bool) || property.PropertyType == typeof(string) || property.PropertyType.IsEnum || Number(property.PropertyType) ? null
        : $"its type, {property.PropertyType.Name}, isn't one SSMM can show";

    // Why a method with a [DisplayName] isn't an action, or null if it is one.
    public static string? WhyNotAction(MethodInfo method) =>
        method is not { IsStatic: true, IsPublic: true } ? "it has to be public and static"
        : method.GetParameters().Length > 0 ? "it can't take parameters"
        : method.ContainsGenericParameters ? "it can't be generic" : null;

    // Gives a setting a value, saves it and tells the mod.
    public static Result Set(Page page, Setting setting, object? value)
    {
        if (setting.Fit(value) is not { } fits)
            return new(Outcome.Refused);
        if (Equals(setting.Value, fits))
            return new(Outcome.Changed);
        if (setting.Give(fits) is { } why)
            return new(Outcome.Failed, why);
        page.Saved[setting.Key] = JsonSerializer.SerializeToNode(fits, setting.Type, Json);
        return Done(page);
    }

    // Every setting as the mod has it. One whose setter throws keeps its value, and the rest are still reset.
    public static Result Reset(Page page)
    {
        string? failed = null;
        foreach (var setting in page.Settings)
            if (setting.Give(setting.Default) is { } why)
                failed ??= why;
            else
                page.Saved.Remove(setting.Key);
        var done = Done(page);
        return failed == null ? done : new(Outcome.Failed, failed);
    }

    static Result Done(Page page)
    {
        var saved = Save(page);
        page.Tell();
        return new(saved ? Outcome.Changed : Outcome.NotSaved);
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
                var root = JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? throw new JsonException("it isn't an object");
                var settings = root["settings"] as JsonObject ?? throw new JsonException("no \"settings\" in it");
                _ = settings.Count; // reads its keys now: one written twice throws here, not later
                (page.Saved, page.Others) = (settings, [.. root.Where(m => m.Key != "settings")]);
            }
            // ArgumentException: a key written twice
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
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
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException or FormatException)
        {
            // another type than the setting's: said below
        }
        if (value == null)
            Log.Warn($"[{ModEntry.ModId}] {page.Id}'s saved {setting.Key} ({saved.ToJsonString()}) doesn't fit the setting, so it starts at {setting.Default}");
        else
            setting.Give(value); // a setter that throws is logged there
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
    // .json in a mod's folder at launch, can't take one called "id" or "name" for a mod's manifest. Nothing at the top may
    // have a manifest's names either, so "format", not "version".
    static bool Save(Page page)
    {
        var root = new JsonObject { ["format"] = 1, ["settings"] = page.Saved.DeepClone() };
        foreach (var (name, value) in page.Others.Where(m => m.Key is not ("id" or "name" or "author" or "description" or "version")))
            root[name] = value?.DeepClone();
        var text = root.ToJsonString(Json);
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

    static Exception Cause(Exception e) => e is TargetInvocationException { InnerException: { } inner } ? inner : e;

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
