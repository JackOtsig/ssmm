# Adding settings and actions to your mod

Put a static class named `ModMenuPage` in your mod. SSMM finds it by name when the game starts. Your mod doesn't
reference SSMM or depend on it, and runs the same without it, with the default values.

```csharp
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

internal static class ModMenuPage
{
    // Settings: public static properties with a public get and set.
    [DisplayName("Skip the intro"), Description("Goes straight to the main menu."), Category("Startup")]
    public static bool SkipIntro { get; set; } = true;

    [Range(0, 10), Category("Play")]
    public static int ExtraCards { get; set; } = 3;

    // Actions: public static methods with a [DisplayName] and no parameters.
    [DisplayName("Copy my progress"), Description("Backs up the old file first.")]
    public static async Task<string> CopyProgress()
    {
        await DoTheCopy();
        return "Copied. Restart the game to finish.";
    }
}
```

## Settings

| Property type | Shown as |
|---|---|
| `bool` | On / Off |
| an `enum`, or any type below with `[AllowedValues(...)]` | a button per choice |
| `int`, `float`, `double` with `[Range(min, max)]` | a slider |
| `int`, `float`, `double`, `string` | a text box |

Properties of other types are ignored. `[DisplayName]` sets the label (without it, `ExtraCards` shows as "Extra Cards"),
`[Description]` the line under it, and `[Category]` the heading. They appear in the order you write them.

Saved values are set after every mod's initializer has run, so read a setting when you need it, not in your initializer.
To act on a change, add `static void SettingsChanged()`. It's called once after loading and again after each change.

Players can open settings during a run. If a setting affects gameplay in co-op, read it when the run starts and send the
host's value to the other players. SSMM doesn't sync settings.

## Actions

Actions are listed under your mod's name in the Control Panel, on the modding page and in the pause menu. They can
return nothing, a `string`, a `Task` or a `Task<string>`. The text you return is shown to the player. If the action
throws, the player sees the exception's message. Only one action runs at a time.

Actions can be run during a run. If yours can't, check for that and return a message saying so.

## If something doesn't show up

SSMM writes what it left out of your page, and why, in the game's log (`[SSMM] YourMod ModMenuPage: ...`). "Copy a mod
report" in the Control Panel includes the same lines.

## Where settings are saved

In your mod's own folder, as `<your mod id>.settings.json`:

```json
{
  "settings": {
    "SkipIntro": false,
    "ExtraCards": 5
  }
}
```

SSMM keeps a second copy in its data folder and restores it if Steam replaces your mod's folder. Don't ship a file
with that name in your mod. Renaming a property loses its saved value.

## Translations

Add `static string Translate(string english)`. SSMM passes it your labels, descriptions, headings and choices, and
shows what it returns.
