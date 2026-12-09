using System.ComponentModel;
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
// reference or register: its public properties are settings, or point at the class the settings are in, and its public
// methods with a [DisplayName] are the Control Panel's actions, described with .NET's own attributes.
//
// Settings are saved in the mod's own folder, as <mod id>.settings.json, with a copy in our data folder: Steam deletes
// the mod's folder when it's unsubscribed or downloaded afresh.
static partial class ModPages
{
    public const string ClassName = "ModMenuPage", ChangedHook = "SettingsChanged", SaveHook = "SaveSettings", TranslateHook = "Translate";

    // The level of the contract (docs/MOD-PAGES.md) this SSMM speaks, given to a page that has a place for it. Pages of
    // every level up to it work as they did then: what's added has to be something an older SSMM passes over.
    public const int Level = 3;
    public const string LevelSlot = "MenuApi";

    // What came of a change: made and saved; a value the setting doesn't take; made, but it only lasts until the game
    // closes; the mod's own setter threw; the mod says not now, or not like this (Message says why).
    public enum Outcome { Changed, Refused, NotSaved, Failed, Blocked }

    public readonly record struct Result(Outcome Outcome, string? Message = null)
    {
        public static implicit operator bool(Result result) => result.Outcome == Outcome.Changed;
    }

    // type: the mod's class, or null for settings another library has (Imported).
    public sealed class Page(Mod? mod, Type? type, IReadOnlyList<Setting> settings, IReadOnlyList<ModAction> actions, string backup)
    {
        public Mod? Mod => mod;
        public string Id { get; init; } = mod?.manifest?.id ?? "";
        public string Name { get; init; } = mod?.manifest?.name ?? mod?.manifest?.id ?? "";
        public IReadOnlyList<Setting> Settings => settings;
        public IReadOnlyList<ModAction> Actions => actions;
        public string File { get; } = Path.Combine(mod?.path ?? "", $"{mod?.manifest?.id}.settings.json");
        public string Backup => backup;
        // The file with our name in the mod's folder is the mod's own: never written.
        public bool Foreign { get; set; }
        // The saved values, with those of settings this version of the mod doesn't have.
        public JsonObject Saved { get; set; } = [];
        // What else the file has at its top, kept as it is.
        public List<KeyValuePair<string, JsonNode?>> Others { get; set; } = [];
        // What was left out of the page or had to be guessed, for its author (PageCheck).
        public IReadOnlyList<string> Problems { get; init; } = [];
        // Where another library has the settings: which; what it does after a change; its own drawn pages; and whether it
        // has more than can be shown here.
        public Imported.Library? From { get; init; }
        public Action<bool>? Changed { get; init; } // true: more than the one setting
        public IReadOnlyList<(string Title, Func<object?> Build)> Drawn { get; init; } = [];
        public bool Partly { get; init; }
        public bool HasSettings => settings.Count + Drawn.Count > 0;

        // The mod's own translation of its labels, where it has one.
        public string Say(string text)
        {
            try
            {
                return type == null ? text : Hook(type, TranslateHook, typeof(string))?.Invoke(null, [text]) as string ?? text;
            }
            catch (Exception)
            {
                return text;
            }
        }

        // Has the mod save the settings it keeps itself; false if that failed. A button of that name is only a button.
        public bool Keep()
        {
            try
            {
                if (type != null && Hook(type, SaveHook) is { } save && !save.IsDefined(typeof(DisplayNameAttribute)))
                    save.Invoke(null, null);
                return true;
            }
            catch (Exception e)
            {
                Log.Error($"[{ModEntry.ModId}] {Id}'s {ClassName}.{SaveHook} failed: {Cause(e)}");
                return false;
            }
        }

        // Tells the mod its settings were loaded or changed.
        public void Tell(bool all = false)
        {
            try
            {
                Changed?.Invoke(all);
                if (type != null)
                    Hook(type, ChangedHook)?.Invoke(null, null);
            }
            catch (Exception e)
            {
                Log.Error($"[{ModEntry.ModId}] {Id}'s {(type == null ? From?.ToString() : $"{ClassName}.{ChangedHook}")} failed: {Cause(e)}");
            }
        }
    }

    static readonly System.Globalization.CultureInfo Invariant = System.Globalization.CultureInfo.InvariantCulture;
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter(), new ColorCode() } };
    static readonly List<Page> Pages = [];

    // A colour as "#rrggbbaa".
    sealed class ColorCode : JsonConverter<Godot.Color>
    {
        public override Godot.Color Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String && reader.GetString() is { } code && Godot.Color.HtmlIsValid(code) ? Godot.Color.FromHtml(code) : throw new JsonException("not a colour");

        public override void Write(Utf8JsonWriter writer, Godot.Color value, JsonSerializerOptions options) => writer.WriteStringValue("#" + value.ToHtml());
    }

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
        TellLevel(type);
        bool Add(MemberInfo member, Source? source)
        {
            try
            {
                var setting = new Setting(member, problems.Add, source);
                if (setting.Stored && settings.FirstOrDefault(s => s.Stored && s.SavedAs == setting.SavedAs) is { } other)
                    problems.Add($"{setting.Key}: saved as {setting.SavedAs}, as {other.Key} is, so it's left out");
                else
                    settings.Add(setting);
                return true;
            }
            catch (Exception e)
            {
                problems.Add($"{(source == null ? "" : source.Name + ".")}{member.Name}: it can't be read, so it's left out ({Cause(e).Message})");
                return false;
            }
        }
        // In the order they're written in the class.
        foreach (var property in type.GetProperties(PageCheck.Anything).Where(p => p.Name != LevelSlot).OrderBy(p => p.MetadataToken))
            if (new Extras(property, Extras.SettingsIn).Given)
            {
                if (SourceAt(property, problems.Add) is { } source)
                {
                    var before = settings.Count;
                    Expand(source, member => Add(member, source), problems.Add);
                    Defaults(source, settings.Skip(before).Where(s => s is { Stored: false, Resets: false }).ToList(), problems.Add);
                }
            }
            else if (WhyNotSetting(property) == null)
                Add(property, null);
        var actions = type.GetMethods(Members).Where(m => m.IsDefined(typeof(DisplayNameAttribute)) && WhyNotAction(m) == null)
            .OrderBy(m => m.MetadataToken).Select(m => new ModAction(m, problems.Add)).ToList();
        foreach (var problem in problems)
            Log.Warn($"[{ModEntry.ModId}] {mod.manifest?.id} {ClassName}: {problem}");
        if (settings.Count + actions.Count + problems.Count == 0)
            return null;
        var page = new Page(mod, type, settings, actions, Path.Combine(backups, $"{mod.manifest?.id}.settings.json")) { Problems = problems };
        if (settings.Count > 0)
        {
            if (settings.Any(s => s.Stored))
                Restore(page);
            if (page.Foreign)
            {
                problems.Add($"{Path.GetFileName(page.File)} in the mod's folder isn't SSMM's (no \"settings\" in it), so it's left alone and this mod's settings are kept only in SSMM's own folder; rename that file or mark the settings [JsonIgnore]");
                Log.Warn($"[{ModEntry.ModId}] {mod.manifest?.id} {ClassName}: {problems[^1]}");
            }
            foreach (var setting in settings)
                setting.AtLaunch = Copy(setting.Value);
            page.Tell();
        }
        return page;
    }

    // What a page's [SettingsIn] property points at, or null, having said why.
    static Source? SourceAt(PropertyInfo property, Action<string> problem)
    {
        var type = property.PropertyType;
        string? why = null;
        if (property.GetMethod is not { IsPublic: true, IsStatic: true } || property.GetIndexParameters().Length > 0)
            why = "[SettingsIn] has to be on a public static property with a get";
        else if (type != typeof(Type) && (type.IsValueType || type == typeof(string) || type == typeof(HashSet<string>)))
            why = "[SettingsIn] is for a property that returns typeof(a class) or one of your objects; for one setting use [Setting]";
        else
            try
            {
                if (property.GetValue(null) is { } found)
                    return type == typeof(Type) ? new(property, (Type)found, isObject: false) : new(property, found.GetType(), isObject: true);
                why = "it returned nothing when the game started, so its settings are left out";
            }
            catch (Exception e)
            {
                why = $"it can't be read, so its settings are left out ({Cause(e).Message})";
            }
        problem($"{property.Name}: {why}");
        return null;
    }

    // A source's fields and properties: each that's a setting is added (add: whether it could be read), and the author is
    // told of those left out that look meant, or that only their type keeps out.
    static void Expand(Source source, Func<MemberInfo, bool> add, Action<string> problem)
    {
        var owner = source.Owner;
        var members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly | (source.IsObject ? BindingFlags.Instance : BindingFlags.Static);
        // In the order they're written: a { get; set; } property is where its hidden field is. One with code of its own has
        // no place among the fields, so it comes after them.
        (int, int) Place(MemberInfo member) => member is FieldInfo ? (0, member.MetadataToken)
            : owner.GetField($"<{member.Name}>k__BackingField", members) is { } hidden ? (0, hidden.MetadataToken) : (1, member.MetadataToken);
        var all = owner.GetFields(members).Where(f => !f.Name.StartsWith('<')).Concat<MemberInfo>(owner.GetProperties(members))
            .Where(m => m.GetCustomAttribute<BrowsableAttribute>() is not { Browsable: false }).OrderBy(Place).ToList();
        var any = false;
        var unshown = new List<string>();
        foreach (var member in all)
        {
            var type = TypeOf(member);
            var given = new Extras(member, Extras.Setting);
            var why = member switch
            {
                FieldInfo { IsPublic: false } => "it isn't public",
                FieldInfo { IsInitOnly: true } or FieldInfo { IsLiteral: true } => "a const or readonly can't be changed",
                PropertyInfo and not PropertyInfo { GetMethod.IsPublic: true, SetMethod.IsPublic: true } => "it needs a public get and a public set",
                PropertyInfo property when property.GetIndexParameters().Length > 0 => "it takes an index",
                _ => type == typeof(HashSet<string>) && given.Given && given.Get<string>("Choices") == null ? NoChoices : null,
            };
            if (why != null)
            {
                if (PageCheck.Meant(member))
                    problem($"{source.Name}.{member.Name}: not a setting, because {why}");
            }
            else if (Simple(type) || type == typeof(HashSet<string>) && given.Given)
                any |= add(member);
            else
                unshown.Add($"{member.Name} ({type.Name})");
        }
        if (unshown.Count > 0)
            problem($"{source.Name}: left out, because SSMM can't show their type: {string.Join(", ", unshown)}");
        if (any)
            return;
        var inside = all.Where(m => m is FieldInfo { IsAssembly: true, IsInitOnly: false, IsLiteral: false } or PropertyInfo { GetMethod.IsAssembly: true } && Simple(TypeOf(m))).Select(m => m.Name).ToList();
        problem($"{source.Name}: nothing in {owner.Name} is a setting; its fields and properties have to be public, and not const or readonly"
            + (inside.Count > 0 ? $" (internal: {string.Join(", ", inside)})" : ""));
    }

    // The defaults of an object the mod keeps are what a new one has: what it loads its file into is made the same way.
    static void Defaults(Source source, List<Setting> settings, Action<string> problem)
    {
        if (!source.IsObject || settings.Count == 0 || source.Owner.IsAbstract || source.Owner.GetConstructor(Type.EmptyTypes) is not { } make)
            return;
        try
        {
            var made = make.Invoke(null);
            foreach (var setting in settings)
                setting.DefaultFrom(made);
        }
        catch (Exception e)
        {
            foreach (var setting in settings)
                setting.Resets = false;
            problem($"{source.Name}: a new {source.Owner.Name} couldn't be made for its defaults, so \"Reset to defaults\" leaves its settings alone ({Cause(e).Message})");
        }
    }

    static Type TypeOf(MemberInfo member) => member is FieldInfo field ? field.FieldType : ((PropertyInfo)member).PropertyType;

    // Before anything else of the page's is used: its getters and setters may ask.
    static void TellLevel(Type type)
    {
        try
        {
            if (type.GetProperty(LevelSlot, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly) is { } slot && slot.PropertyType == typeof(int))
                slot.SetMethod?.Invoke(null, [Level]);
        }
        catch (Exception e)
        {
            Log.Error($"[{ModEntry.ModId}] {type.Assembly.GetName().Name}'s {ClassName}.{LevelSlot} failed: {Cause(e)}");
        }
    }

    const BindingFlags Members = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;
    const string NoChoices = "a HashSet<string> needs [Setting(Choices = nameof(...))]";

    // A type one value of is a setting.
    static bool Simple(Type type) => type == typeof(bool) || type == typeof(string) || type.IsEnum || Number(type) || type == typeof(Godot.Color);

    // Why a property isn't a setting, or null if it is one.
    public static string? WhyNotSetting(PropertyInfo property) =>
        property.PropertyType.IsClass && !Simple(property.PropertyType) && property.PropertyType != typeof(HashSet<string>) && new Extras(property, Extras.Setting).Given
            ? $"its type, {property.PropertyType.Name}, isn't one SSMM can show; for a class of settings use [SettingsIn]"
        : property.GetMethod is not { IsStatic: true } ? "it has to be static, with a get"
        : property is not { GetMethod.IsPublic: true, SetMethod.IsPublic: true } ? "it needs a public get and a public set"
        : property.GetIndexParameters().Length > 0 ? "it takes an index"
        : Simple(property.PropertyType) ? null
        : property.PropertyType != typeof(HashSet<string>) ? $"its type, {property.PropertyType.Name}, isn't one SSMM can show"
        : new Extras(property, Extras.Setting).Get<string>("Choices") == null ? NoChoices : null;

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
        if (Same(setting.Value, fits))
            return new(Outcome.Changed);
        // Asked again: it was drawn a while ago.
        if ((setting.Blocked() ?? (fits is HashSet<string> next ? setting.Refuses(next) : null)) is { } not)
            return new(Outcome.Blocked, not);
        if (setting.Give(fits) is { } why)
            return new(Outcome.Failed, why);
        if (setting.Stored)
            page.Saved[setting.SavedAs] = setting.ToJson(fits);
        return Done(page, kept: !setting.Stored);
    }

    // Every setting as the mod has it, but those that can't be changed now. One whose setter throws keeps its value, and
    // the rest are still reset.
    public static Result Reset(Page page)
    {
        string? failed = null;
        var kept = false;
        // Another library's mods are only told of values that change, as by its own menu.
        foreach (var setting in page.Settings.Where(s => s.Resets && s.Blocked() == null && (page.From == null || !Same(s.Value, s.Default))))
            if (setting.Give(setting.Default) is { } why)
                failed ??= why;
            else if (setting.Stored)
                page.Saved.Remove(setting.SavedAs);
            else
                kept = true;
        var done = Done(page, kept, all: true);
        return failed == null ? done : new(Outcome.Failed, failed);
    }

    // Runs a button among another library's settings.
    public static Result Press(Page page, Setting button)
    {
        if (button.Give(null) is { } why)
            return new(Outcome.Failed, why);
        page.Tell(all: true);
        return new(Outcome.Changed);
    }

    // kept: a setting the mod keeps itself was changed. It's told first, so it saves them as it left them.
    static Result Done(Page page, bool kept, bool all = false)
    {
        var saved = !page.Settings.Any(s => s.Stored) || Save(page);
        page.Tell(all);
        if (kept)
            saved &= page.Keep();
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
                if (file == page.File && root.Count > 0 && !root.ContainsKey("settings") && !root.ContainsKey("format"))
                {
                    page.Foreign = true;
                    continue;
                }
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
            foreach (var setting in page.Settings.Where(s => s.Stored))
                if (page.Saved[setting.SavedAs] is { } saved)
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
            Log.Warn($"[{ModEntry.ModId}] {page.Id}'s saved {setting.SavedAs} ({saved.ToJsonString()}) doesn't fit the setting, so it starts at {setting.Default}");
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
        foreach (var file in page.Foreign ? new[] { page.Backup } : [page.File, page.Backup])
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

    // "extraPotionSlots" and "extra_potion_slots" as "Extra Potion Slots", for one in a source. The page's own keep Spaced:
    // mods translate those labels by their text.
    static string InWords(string name) =>
        string.Join(" ", Spaced(name.Replace('_', ' ')).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..])) is { Length: > 0 } words ? words : name;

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
