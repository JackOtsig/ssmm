using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Reflection;

namespace SpireModManager;

// What the author of a mod's page (ModPages) meant to have on it and doesn't: SSMM finds a page's parts by their names
// and shapes, so a slip would otherwise say nothing. Each goes in the log, and in the mod report. ModPages.Setting adds
// what's wrong with a setting's own attributes.
static class PageCheck
{
    public const BindingFlags Anything = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    // Names close to a hook's that do nothing.
    static readonly Dictionary<string, string> NearMisses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SettingChanged"] = ModPages.ChangedHook, ["OnSettingsChanged"] = ModPages.ChangedHook, ["OnSettingChanged"] = ModPages.ChangedHook,
        ["SaveSetting"] = ModPages.SaveHook, ["OnSaveSettings"] = ModPages.SaveHook, ["SettingsSaved"] = ModPages.SaveHook,
        ["Translation"] = ModPages.TranslateHook, ["Localize"] = ModPages.TranslateHook,
    };

    public static IEnumerable<string> Of(Type page, IReadOnlyList<Type> all)
    {
        if (all.Count > 1)
            yield return $"the mod has {all.Count} classes named {ModPages.ClassName}; {page.FullName} is used, not {string.Join(" or ", all.Where(t => t != page).Select(t => t.FullName))}";

        foreach (var field in page.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly).Where(f => f is { IsInitOnly: false, IsLiteral: false }))
            if (field.FieldType == typeof(bool) || field.FieldType == typeof(string) || field.FieldType.IsEnum || ModPages.Number(field.FieldType))
                yield return $"{field.Name}: a field isn't a setting; add {{ get; set; }} to make it one";

        if (page.GetProperty(ModPages.LevelSlot, Anything) is { } slot && !(slot.PropertyType == typeof(int) && slot.SetMethod is { IsStatic: true, IsPublic: false }))
            yield return $"{slot.Name}: it has to be static int {slot.Name} {{ get; private set; }}";

        // What [SettingsIn] points at is checked as it's read.
        foreach (var property in page.GetProperties(Anything).Where(p => p.Name != ModPages.LevelSlot && !new ModPages.Extras(p, ModPages.Extras.SettingsIn).Given))
            if (Meant(property) && ModPages.WhyNotSetting(property) is { } why)
                yield return $"{property.Name}: not a setting, because {why}";

        foreach (var method in page.GetMethods(Anything))
        {
            if (method.IsDefined(typeof(DisplayNameAttribute)))
            {
                if (ModPages.WhyNotAction(method) is { } why)
                    yield return $"{method.Name}: not an action, because {why}";
                else if (!Returns.Contains(method.ReturnType))
                    yield return $"{method.Name}: what it returns ({method.ReturnType.Name}) isn't shown; return a string or a Task<string>";
            }
            else if (new ModPages.Extras(method, ModPages.Extras.Action).Given)
                yield return $"{method.Name}: not an action, because it has no [DisplayName]";
            if ((method.Name == ModPages.ChangedHook || method.Name == ModPages.SaveHook && !method.IsDefined(typeof(DisplayNameAttribute))) && !(method.IsStatic && method.GetParameters().Length == 0))
                yield return $"{method.Name}: never called; it has to be static void {method.Name}()";
            else if (method.Name == ModPages.TranslateHook
                && !(method.IsStatic && method.ReturnType == typeof(string) && method.GetParameters() is [{ ParameterType: var takes }] && takes == typeof(string)))
                yield return $"{method.Name}: never called; it has to be static string {method.Name}(string english)";
            else if (NearMisses.GetValueOrDefault(method.Name) is { } hook && !method.IsDefined(typeof(DisplayNameAttribute)))
                yield return $"{method.Name}: never called; did you mean {hook}?";
        }
    }

    static readonly HashSet<Type> Returns = [typeof(void), typeof(string), typeof(Task), typeof(Task<string>), typeof(ValueTask), typeof(ValueTask<string>)];

    // It has an attribute only a setting would.
    public static bool Meant(MemberInfo member) => member.IsDefined(typeof(DisplayNameAttribute)) || member.IsDefined(typeof(RangeAttribute))
        || member.IsDefined(typeof(AllowedValuesAttribute)) || member.IsDefined(typeof(CategoryAttribute))
        || new ModPages.Extras(member, ModPages.Extras.Setting).Given;
}
