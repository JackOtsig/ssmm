using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Godot;
using MegaCrit.Sts2.Core.Logging;
using RangeAttribute = System.ComponentModel.DataAnnotations.RangeAttribute;

namespace SpireModManager;

// A page's settings and actions, as read from their properties and methods.
static partial class ModPages
{
    // The attributes of docs/ModMenu.cs, which an author copies into their mod: found by name, as each mod has its own.
    // Never instantiated, so none of the mod's code runs, and an argument from a later file is never asked for.
    public sealed class Extras(MemberInfo member, string attribute)
    {
        readonly CustomAttributeData? _data = member.GetCustomAttributesData().FirstOrDefault(a => a.AttributeType.FullName == attribute);

        public const string Setting = "ModMenu.SettingAttribute", Action = "ModMenu.ActionAttribute", SettingsIn = "ModMenu.SettingsInAttribute";

        public bool Given => _data != null;

        public T? Get<T>(string name) => _data?.NamedArguments.FirstOrDefault(a => a.MemberName == name).TypedValue.Value is T value ? value : default;
    }

    // When a change is felt, by the numbers of the copied file's Applies.
    public enum When { Now = 0, NextRun = 1, Restart = 2 }

    // One thing to tick in a checklist. Group: its heading, " / " between a heading and one under it.
    public sealed record Option(string Value, string Label, string Group);

    // A class or an object of the mod's that its page points at with [SettingsIn]: its public fields and properties are
    // settings. at: the page's property.
    public sealed class Source(PropertyInfo at, Type owner, bool isObject)
    {
        public string Name => at.Name;
        public string SavedAs => NameSaved(at);
        public bool Stored => !Ignored(at);
        public string? Heading => at.GetCustomAttribute<CategoryAttribute>()?.Category;
        public Type Owner => owner;
        public bool IsObject => isObject;

        // The object as the mod has it now (it can put in another), or null for a class's statics.
        public object? Target() => !isObject ? null : at.GetValue(null) is { } now && owner.IsInstanceOfType(now) ? now
            : throw new InvalidOperationException($"{at.Name} returned nothing");
    }

    static bool Ignored(MemberInfo member) => member.GetCustomAttribute<JsonIgnoreAttribute>() is { Condition: JsonIgnoreCondition.Always };
    static string NameSaved(MemberInfo member) => member.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name is { Length: > 0 } saved ? saved : member.Name;

    public sealed class Setting
    {
        readonly Func<object?> _get;
        readonly Action<object?> _set;
        readonly MemberInfo? _member;
        readonly Type? _page;
        readonly string _owner; // whose it is, for the log
        readonly Func<string?>? _blocked;
        readonly MethodInfo? _options, _check;
        readonly HashSet<string> _failed = []; // what failed, each logged once

        public string Key { get; }
        public Type Type { get; }
        // Its name in the file: [JsonPropertyName] keeps the old one when a property is renamed.
        public string SavedAs { get; }
        // False with [JsonIgnore]: the mod keeps the value itself.
        public bool Stored { get; }
        public object? Default { get; set; }
        // Reset leaves a value the mod keeps itself alone, unless it says the default or a new object has one (DefaultFrom).
        public bool Resets { get; set; }
        public string Label { get; init; }
        public string? About { get; init; }
        public string? Heading { get; init; }
        public (double Min, double Max)? Range { get; init; }
        public double Step { get; init; }
        public When Applies { get; init; }
        public bool HostDecides { get; }
        // Its choices shown as a dropdown, not a button each: asked for by the page, or a dropdown in another library.
        public bool Dropdown { get; init; }
        // The values to pick from: an enum's, or [AllowedValues]; null for any.
        public IReadOnlyList<object>? Choices { get; init; }
        public bool IsChecklist => Type == typeof(HashSet<string>);
        // One of the mod's list as it is now (Options), for a string.
        public bool IsPick => Type == typeof(string) && _options != null;
        // A key nobody has to have set: its default is none.
        public bool CanBeNone { get; private set; }
        // What it was once the saved settings were applied: what a mod that reads it at startup has.
        public object? AtLaunch { get; set; }

        // Only where another library has them (Imported). Whether it's shown now; whether it takes a value; a choice's
        // words; a slider's number in words; the longest text; a key with Ctrl and such, or none at all.
        public Func<bool>? ShownWhen { get; init; }
        public Func<object, bool>? Accepts { get; init; }
        public Func<object, string>? ChoiceWords { get; init; }
        public Func<double, string>? NumberWords { get; init; }
        public int MostLetters { get; init; }
        public bool AnyKeys { get; init; }
        // A button among the settings (its type is void): its words. Give runs it.
        public string? ButtonWords { get; init; }
        public bool IsButton => Type == typeof(void);

        // One that another library keeps, saves and describes.
        public Setting(string key, Type type, string owner, Func<object?> get, Action<object?> set)
        {
            (Key, Type, SavedAs, Label, _owner, _get, _set) = (key, type, key, Spaced(key), owner, get, set);
        }

        // A property of the page's, or a field or property of a source's. Throws what the mod's getter does: such a setting
        // is left out (Read). Attributes that make no sense are left out and said (problem).
        public Setting(MemberInfo member, Action<string> problem, Source? source = null)
        {
            (_member, Key, _page, _owner) = (member, source == null ? member.Name : $"{source.Name}.{member.Name}", member.DeclaringType, member.DeclaringType?.Assembly.GetName().Name ?? "");
            (Type, _get, _set) = member switch
            {
                FieldInfo field => (field.FieldType, () => field.GetValue(source?.Target()), value => field.SetValue(source?.Target(), value)),
                PropertyInfo property => (property.PropertyType, (Func<object?>)(() => property.GetValue(source?.Target())), (Action<object?>)(value => property.SetValue(source?.Target(), value))),
                _ => throw new ArgumentException("neither a field nor a property", nameof(member)),
            };
            var initial = Copy(_get());
            var extras = new Extras(member, Extras.Setting);
            SavedAs = source == null ? NameSaved(member) : $"{source.SavedAs}.{NameSaved(member)}";
            Stored = !Ignored(member) && source is not { Stored: false };
            Label = member.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName is { Length: > 0 } name ? name : source == null ? Spaced(member.Name) : InWords(member.Name);
            About = member.GetCustomAttribute<DescriptionAttribute>()?.Description;
            Heading = member.GetCustomAttribute<CategoryAttribute>()?.Category ?? source?.Heading;
            Range = member.GetCustomAttribute<RangeAttribute>() is { } range ? Ends(range, problem) : null;
            Choices = Type == typeof(Key) ? null : Type.IsEnum ? [.. Enum.GetValues(Type).Cast<object>()]
                : member.GetCustomAttribute<AllowedValuesAttribute>() is { } allowed ? Allowed(allowed, problem) : null;
            Applies = (When)extras.Get<int>("Applies");
            HostDecides = extras.Get<bool>("HostDecides");
            Dropdown = extras.Get<bool>("Dropdown");
            if (Dropdown && Type == typeof(bool) || Dropdown && Choices == null && extras.Get<string>("Choices") == null)
            {
                problem($"{Key}: Dropdown is for a setting with choices (an enum, [AllowedValues] or Choices), so it's left out");
                Dropdown = false;
            }
            _blocked = Reason(member.DeclaringType, extras.Get<string>("BlockedBy"), Key, "BlockedBy", problem);

            var step = extras.Get<double>("Step");
            if (step != 0 && (Range == null || !(step > 0) || !double.IsFinite(step)))
            {
                problem($"{Key}: Step needs a [Range] and has to be above 0, so it's left out");
                step = 0;
            }
            Step = step != 0 ? step : Type == typeof(int) ? 1 : Range is { } ends ? (ends.Max - ends.Min) / 100 : 0;

            if (IsChecklist)
            {
                _options = Method(extras.Get<string>("Choices"), typeof(IEnumerable<(string, string, string)>), []);
                if (_options == null)
                    throw new InvalidOperationException("Choices has to name a static method that takes nothing and returns IEnumerable<(string Value, string Label, string Group)>");
                if (extras.Get<string>("Check") is { } check && (_check = Method(check, typeof(string), [Type])) == null)
                    problem($"{Key}: Check names {check}, which has to be a static method: string? {check}(HashSet<string> next)");
            }
            else if (extras.Get<string>("Choices") is { } choices)
            {
                if (Type != typeof(string))
                    problem($"{Key}: Choices is for a string or a HashSet<string>, so it's left out");
                else if (Choices != null)
                    problem($"{Key}: Choices is left out, because it has [AllowedValues]");
                else if ((_options = Method(choices, typeof(IEnumerable<(string, string, string)>), [])) == null)
                    problem($"{Key}: Choices names {choices}, which has to be a static method that takes nothing and returns IEnumerable<(string Value, string Label, string Group)>");
            }

            (Default, Resets) = (initial, Stored);
            var given = member.GetCustomAttribute<DefaultValueAttribute>();
            CanBeNone = initial is Godot.Key.None || given?.Value is Godot.Key.None;
            if (given != null)
            {
                if (As(given.Value) is { } value && Fit(value) is { } fits)
                    (Default, Resets) = (fits, true);
                else
                    problem($"{Key}: [DefaultValue({given.Value ?? "null"})] isn't a value it takes, so it's left out");
            }
            // One the mod keeps is the player's own, from the mod's file.
            if (Stored && initial != null && !Same(Fit(initial), initial))
                problem($"{Key}: its own default ({initial}) isn't a value it takes");
        }

        // Takes the default from an object of its class as the mod makes one, where it's a value it takes.
        public void DefaultFrom(object made)
        {
            var value = Copy(_member is FieldInfo field ? field.GetValue(made) : (_member as PropertyInfo)?.GetValue(made));
            CanBeNone |= value is Godot.Key.None;
            if (Fit(value) is { } fits)
                (Default, Resets) = (fits, true);
        }

        MethodInfo? Method(string? name, Type returns, Type[] takes) => name != null && _page is { } page && Hook(page, name, takes) is { } method
            && returns.IsAssignableFrom(method.ReturnType) ? method : null;

        // A value as the property's type: [AllowedValues(1, 2)] and [DefaultValue(1)] on a double give ints. Null if it
        // isn't one.
        object? As(object? value)
        {
            try
            {
                if (value == null || value.GetType() == Type)
                    return value;
                if (Type == typeof(Color))
                    return value is string code && Color.HtmlIsValid(code) ? Color.FromHtml(code) : null;
                if (Type.IsEnum || IsChecklist)
                    return null;
                var converted = Convert.ChangeType(value, Type, Invariant);
                return Type != typeof(int) || Convert.ToDouble(value, Invariant) == Convert.ToDouble(converted, Invariant) ? converted : null;
            }
            catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException)
            {
                return null;
            }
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

        List<object>? Allowed(AllowedValuesAttribute allowed, Action<string> problem)
        {
            var values = new List<object>();
            foreach (var value in allowed.Values)
                if (As(value) is { } converted)
                    values.Add(converted);
                else
                    problem($"{Key}: [AllowedValues] has {value ?? "null"}, which isn't a value of {Type.Name}");
            if (values.Count > 0)
                return values;
            problem($"{Key}: [AllowedValues] has no value it can use, so it's left out");
            return null;
        }

        // A choice's words: an enum member's [Description], or its name.
        public string ChoiceLabel(object choice) => ChoiceWords != null ? Try("a choice's words", () => ChoiceWords(choice), null) ?? choice.ToString() ?? "" : (Type.IsEnum && Type.GetField(choice.ToString() ?? "") is { } field
            ? field.GetCustomAttribute<DescriptionAttribute>()?.Description : null) ?? choice.ToString() ?? "";

        // The mod's getter may throw later on: then the default.
        public object? Value => Try("its getter", _get, Default);

        public bool Shown => ShownWhen == null || Try<object>("its condition", () => ShownWhen(), true) is true;

        // What a checklist has ticked; a copy, so ours isn't the mod's own set.
        public HashSet<string> Ticked => Copy(Value) as HashSet<string> ?? [];

        // Null when it was set, else what the mod's setter threw.
        public string? Give(object? value)
        {
            try
            {
                _set(Copy(value));
                return null;
            }
            catch (Exception e)
            {
                Log.Error($"[{ModEntry.ModId}] {_owner}'s setting {Key} refused {value}: {Cause(e)}");
                return Cause(e).Message;
            }
        }

        // Why it can't be changed now, or null.
        public string? Blocked() => _blocked?.Invoke();

        // What a checklist has to tick, or a string to pick from, as the mod has it now.
        public IReadOnlyList<Option> Options() => Try("Choices", () => (_options?.Invoke(null, null) as IEnumerable<(string Value, string Label, string Group)>)?
            .Where(o => o.Value != null).Select(o => new Option(o.Value, o.Label ?? o.Value, o.Group ?? "")).ToList(), null) ?? [];

        // Why a checklist can't be like this, or null.
        public string? Refuses(HashSet<string> next) => Try("Check", () => _check?.Invoke(null, [Copy(next)]) as string, null);

        T? Try<T>(string what, Func<T?> get, T? otherwise)
        {
            try
            {
                return get();
            }
            catch (Exception e)
            {
                if (_failed.Add(what))
                    Log.Error($"[{ModEntry.ModId}] {_owner}'s setting {Key}: {what} failed (logged once): {Cause(e)}");
                return otherwise;
            }
        }

        // A value as this setting takes it: in its range, one of its choices; null if it can't be.
        public object? Fit(object? value)
        {
            if (value == null || value.GetType() != Type || Choices is { } choices && !choices.Contains(value)
                || Accepts != null && Try<object>("its check", () => Accepts(value), true) is false)
                return null;
            if (IsChecklist)
                return new HashSet<string>(((HashSet<string>)value).Where(v => v != null), StringComparer.Ordinal); // one no option has is kept: from another mod, or another version
            if (Type == typeof(Key))
                return AnyKeys || ((Key)value == Godot.Key.None ? CanBeNone : Enum.IsDefined((Key)value)) ? value : null;
            if (!Number(Type))
                return value;
            var number = Convert.ToDouble(value, Invariant);
            return !double.IsFinite(number) ? null : Range is { } range ? Convert.ChangeType(Math.Clamp(number, range.Min, range.Max), Type, Invariant) : value;
        }

        public JsonNode? ToJson(object value) => value is HashSet<string> set
            ? new JsonArray([.. set.Order(StringComparer.Ordinal).Select(v => (JsonNode?)JsonValue.Create(v))]) : JsonSerializer.SerializeToNode(value, Type, Json);
    }

    // A set is compared by what's in it, and never shared.
    public static bool Same(object? a, object? b) => a is HashSet<string> x && b is HashSet<string> y ? x.SetEquals(y) : Equals(a, b);
    static object? Copy(object? value) => value is HashSet<string> set ? new HashSet<string>(set, StringComparer.Ordinal) : value;

    // The method BlockedBy names, safe to call: what it returns, or null where it throws (logged once).
    static Func<string?>? Reason(Type? page, string? name, string member, string argument, Action<string> problem)
    {
        if (name == null || page == null)
            return null;
        if (Hook(page, name) is not { } method || method.ReturnType != typeof(string))
        {
            problem($"{member}: {argument} names {name}, which has to be a static method: string? {name}()");
            return null;
        }
        var failed = false;
        return () =>
        {
            try
            {
                return method.Invoke(null, null) is string { Length: > 0 } why ? why : null;
            }
            catch (Exception e)
            {
                if (!failed)
                    Log.Error($"[{ModEntry.ModId}] {page.Assembly.GetName().Name}'s {ClassName}.{name} failed, which counts as nothing in the way (logged once): {Cause(e)}");
                failed = true;
                return null;
            }
        };
    }

    public sealed class ModAction
    {
        readonly MethodInfo _method;
        readonly Func<string?>? _blocked;

        public ModAction(MethodInfo method, Action<string>? problem = null)
        {
            _method = method;
            Label = method.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName ?? method.Name;
            About = method.GetCustomAttribute<DescriptionAttribute>()?.Description;
            var extras = new Extras(method, Extras.Action);
            Confirm = extras.Get<string>("Confirm") is { Length: > 0 } confirm ? confirm : null;
            _blocked = Reason(method.DeclaringType, extras.Get<string>("BlockedBy"), method.Name, "BlockedBy", problem ?? (_ => { }));
        }

        public string Key => _method.Name;
        public string Label { get; }
        public string? About { get; }
        // Asked before it runs, or null.
        public string? Confirm { get; }

        // Why it can't run now, or null.
        public string? Blocked() => _blocked?.Invoke();

        // Runs it: whether it worked, and what it says came of it (or null). Never throws.
        public async Task<(bool Worked, string? Said)> Run()
        {
            try
            {
                var result = _method.Invoke(null, null);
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
                Log.Error($"[{ModEntry.ModId}] {_method.DeclaringType?.Assembly.GetName().Name}'s action {_method.Name} failed: {cause}");
                return (false, cause.Message);
            }
        }
    }
}
