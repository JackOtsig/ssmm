# Adding settings and buttons to your mod

Put a static class named `ModMenuPage` in your mod. SSMM finds it by name when the game starts. Your mod doesn't
reference SSMM or depend on it, and runs the same without it, with the values in your code.

```csharp
using System.ComponentModel;

internal static class ModMenuPage
{
    [DisplayName("Skip the intro")]
    public static bool SkipIntro { get; set; } = true;

    [DisplayName("Copy my progress"), Description("Backs up the old file first.")]
    public static async Task<string> CopyProgress()
    {
        await DoTheCopy();
        return "Copied. Restart the game to finish.";
    }
}
```

Public static properties with a public get and set are settings. Public static methods with a `[DisplayName]` and no
parameters are buttons in the Control Panel, which SSMM calls actions. Both appear in the order you write them.

- [Settings](#settings)
- [Actions](#actions)
- [Extras: ModMenu.cs](#extras-modmenucs)
- [Checklists](#checklists)
- [When your code runs](#when-your-code-runs)
- [Co-op](#co-op)
- [Where settings are saved](#where-settings-are-saved)
- [Translations](#translations)
- [If something doesn't show up](#if-something-doesnt-show-up)
- [Versions](#versions)

If your mod's settings already use BaseLib or RitsuLib, you don't have to move them. SSMM's Settings button opens those
pages. You can still add a `ModMenuPage` with only actions.

## Settings

| Property type | Shown as |
|---|---|
| `bool` | On / Off |
| an `enum`, or `int`, `float`, `double` or `string` with `[AllowedValues(...)]` | a button per choice |
| `int`, `float`, `double` with `[Range(min, max)]` | a slider |
| `int`, `float`, `double`, `string` | a text box |
| `Godot.Key` | a button that takes the next key pressed |
| `HashSet<string>` | a [checklist](#checklists) |

The attributes are .NET's own:

| Attribute | What it does |
|---|---|
| `[DisplayName("...")]` | The label. Without it, `ExtraCards` shows as "Extra Cards". |
| `[Description("...")]` | A line under the label. On an enum member, that choice's label. |
| `[Category("...")]` | A heading above this setting, if the one before it has another. |
| `[Range(min, max)]` | Limits a number. A value outside is moved to the nearest end. |
| `[AllowedValues(...)]` | The only values it takes. |
| `[JsonPropertyName("...")]` | The name it's saved under. When you rename a property, put its old name here and players keep their value. |
| `[JsonIgnore]` | SSMM shows and sets it but doesn't save it. Use this for a value your mod keeps in its own file, with a get and set that read and write it. |
| `[DefaultValue(...)]` | What "Reset to defaults" sets. Without it, the value your code starts with. A `[JsonIgnore]` setting is only reset if it has this. |

They're in `System.ComponentModel`, `System.ComponentModel.DataAnnotations` and `System.Text.Json.Serialization`.

## Actions

An action can return nothing, a `string`, a `Task` or a `Task<string>`. The player sees the text you return, or "Done."
If it throws, they see the exception's message and the log has the rest.

- Your method runs on the main thread. If it takes more than a moment, make it `async`, or the game freezes until it's done.
- A mod has one action running at a time. After 10 seconds the player can choose to stop waiting for it. That doesn't stop
  your code, and what it returns is still shown.
- Players can press it during a run. If that's a problem, use `BlockedBy` (below) and also check in the method itself.

## Extras: ModMenu.cs

For the rest, copy [ModMenu.cs](ModMenu.cs) into your mod as it is. It's a small file with two attributes, and it doesn't
add a dependency. Skip it if you don't need any of this.

```csharp
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ModMenu;

internal static class ModMenuPage
{
    [DisplayName("Minutes to wait"), Range(5, 120), Setting(Step = 5)]
    public static int WaitMinutes { get; set; } = 30;

    [DisplayName("New card renderer"), Setting(Applies = Applies.Restart)]
    public static bool NewRenderer { get; set; }

    [DisplayName("Delete my timings")]
    [Action(Confirm = "This deletes the timings of all your past fights.", BlockedBy = nameof(WhyNotDelete))]
    public static string DeleteTimings() => $"Deleted {Timings.Clear()} timings.";

    static string? WhyNotDelete() => Timings.Count == 0 ? "There are no timings yet." : null;
}
```

On a setting:

| | |
|---|---|
| `Step` | How far a slider moves at a time. |
| `Applies` | `Applies.NextRun` shows "Applies from your next run." `Applies.Restart` shows "Needs a restart." |
| `HostDecides` | Shows "In co-op, the host's setting is used." |
| `BlockedBy` | Names a method that says why the setting can't be changed now, or returns null when it can. |
| `Choices`, `Check` | For [checklists](#checklists). |

On an action:

| | |
|---|---|
| `Confirm` | A question asked before it runs. Say what gets replaced or lost. |
| `BlockedBy` | Names a method that says why the action can't run now, or returns null when it can. |

`Applies` and `HostDecides` only tell the player. Making them true is up to your mod.

The methods you name are static, can be private, and are called whenever the page is drawn. Keep them quick, and don't
change anything in them. Use `nameof`, so a typo is a compile error.

## Checklists

For a long list of things to turn on and off, use a `HashSet<string>` holding the ticked ones, and name a method that
returns everything there is to tick. This needs [ModMenu.cs](ModMenu.cs).

```csharp
[DisplayName("Rooms that can appear"), Setting(Choices = nameof(Rooms), Check = nameof(WhyNot))]
public static HashSet<string> Allowed { get; set; } = ["nest", "boss1", "boss2"];

static IEnumerable<(string Value, string Label, string Group)> Rooms() =>
[
    ("nest", "Byrdonis Nest", "Act 1 / Events"),
    ("boss1", "The First", "Act 1 / Bosses"),
    ("boss2", "The Second", "Act 1 / Bosses"),
];

static string? WhyNot(HashSet<string> next) =>
    next.Contains("boss1") || next.Contains("boss2") ? null : "One boss has to stay.";
```

- `Value` is what's saved, `Label` is what the player reads, and `Group` is the heading. `" / "` in a group makes a heading
  with smaller ones under it. Use `""` for no heading.
- The method is called each time the list is opened, so it can use game data and the player's language.
- The same value can be under two headings. It's one thing, and both boxes follow each other.
- `Check` is optional. It gets the set as it would become, and returns why that isn't allowed, or null.
- Ticked values that aren't in your list are kept. They may belong to another version of your mod.

## When your code runs

1. The game calls your mod's initializer. Settings still have the values in your code.
2. SSMM applies the saved values, after every mod has loaded and before the game builds its cards, relics and rooms.
3. From then on, a change in the menu sets your property straight away, during a run too.

So don't read a setting in your initializer. Read it where you use it. If a Harmony patch depends on a setting, always
apply the patch and check the setting inside it.

To react to changes, add `static void SettingsChanged()`. It's called once after the saved values are applied and again
after every change. To react to one setting, use that property's own `set`.

Without SSMM, none of this is called. Don't put anything in `SettingsChanged` that your mod needs in order to work.

## Co-op

SSMM doesn't send settings between players.

- If a setting only changes what this player sees or is asked, players can have different values and there's nothing to do.
- If it changes what happens in the game, everyone needs the same value. Take the host's when the run starts, send it to
  the others with your mod's own message, and use that copy for the whole run. Mark the setting
  `Setting(HostDecides = true, Applies = Applies.NextRun)` so players know.

## Where settings are saved

In your mod's own folder, as `<your mod id>.settings.json`:

```json
{
  "format": 1,
  "settings": {
    "SkipIntro": false,
    "WaitMinutes": 45
  }
}
```

SSMM keeps a second copy in its data folder and restores it if Steam replaces your mod's folder. That also means deleting
the file doesn't reset anything: use "Reset to defaults".

- Don't ship a file with this name in your mod.
- A saved value that no longer fits (another type, or not one of the choices) is ignored, and your default is used.
- Values for settings your mod no longer has stay in the file.
- The file is shared by everyone who plays on that PC, and it isn't in Steam Cloud.

## Translations

Add `static string Translate(string english)`. SSMM passes it your labels, descriptions, headings, choices and `Confirm`
texts, exactly as written, and shows what it returns. Text your methods return is shown as it is, so translate that
yourself.

## If something doesn't show up

SSMM writes what it left out of your page, and why, in the game's log (`[SSMM] YourMod ModMenuPage: ...`). "Copy a mod
report" in the Control Panel includes the same lines.

`SettingsChanged`, `Translate` and the methods you name are called by SSMM through reflection, so your editor may mark
them as unused.

## Versions

This guide is level 2, which SSMM has from 0.2.0. Level 1 was the first version: pages written for it work unchanged, and
always will.

An older SSMM ignores what it doesn't know. It shows your setting without its step or its note, and runs an action without
asking first. Two things need care with SSMM 0.1:

- It saves and restores a `[JsonIgnore]` setting like any other.
- It shows a `Godot.Key` as a button for every key there is.

To find out what your page is being read by, add this. SSMM sets it before it uses anything else on the page. It's 0
without SSMM and with SSMM 0.1.

```csharp
internal static int MenuApi { get; private set; }
```
