# Adding settings and buttons to your mod

Put a static class named `ModMenuPage` in your mod. SSMM finds it by name when the game starts. Your mod doesn't
reference SSMM or depend on it, and runs the same without it, with the values in your code.

```csharp
using System.ComponentModel;

internal static class ModMenuPage
{
    [DisplayName("Skip the intro")]
    public static bool SkipIntro { get; set; } = true;

    [DisplayName("Copy the log folder's path"), Description("The newest log is godot.log.")]
    public static string CopyLogPath()
    {
        Godot.DisplayServer.ClipboardSet(System.IO.Path.Combine(Godot.OS.GetUserDataDir(), "logs"));
        return "Copied.";
    }
}
```

The Workshop [rejects mods](https://megacrit.com/sts2-mod-rules/) that start other programs, so a button can't open a
folder with `OS.ShellOpen`. For web pages there's the game's `ModHelper.OpenLink`.

Public static properties with a public get and set are settings. Public static methods with a `[DisplayName]` and no
parameters are buttons in the Control Panel, which SSMM calls actions. Both appear in the order you write them.

The class can be `internal` and in any namespace, but not inside another class. One per mod.

- [Your mod already has settings](#your-mod-already-has-settings)
- [See it in the game](#see-it-in-the-game)
- [Settings](#settings)
- [Actions](#actions)
- [Extras: ModMenu.cs](#extras-modmenucs)
- [Lists made at run time](#lists-made-at-run-time)
- [Keys](#keys)
- [When your code runs](#when-your-code-runs)
- [Co-op](#co-op)
- [Where settings are saved](#where-settings-are-saved)
- [Translations](#translations)
- [If something doesn't show up](#if-something-doesnt-show-up)
- [Releasing and updating](#releasing-and-updating)
- [Versions](#versions)
- [Mods that use a settings library](#mods-that-use-a-settings-library)

## Your mod already has settings

You don't rewrite them as properties of the page. Point the page at where they are. This needs
[ModMenu.cs](ModMenu.cs) copied into your mod, for `[SettingsIn]`.

**They're static, in a class.** Add a property that returns `typeof` that class:

```csharp
using System;
using ModMenu;

// Your mod, as it is today.
internal static class Tuning
{
    public static bool FastMap = true;
    public static int ExtraPotionSlots = 1;
    public static float ShakeStrength = 0.5f;
}

// What you add.
internal static class ModMenuPage
{
    [SettingsIn] public static Type Options => typeof(Tuning);
}
```

**They're in an object.** Add a property that returns the object:

```csharp
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModMenu;

// Your mod, as it is today: an object read from your own file.
public sealed class Config
{
    public bool ShowDamage { get; set; } = true;
    public int BarCount { get; set; } = 5;
    public List<string> Pinned { get; set; } = new();      // not a type SSMM shows, so it's skipped

    public static Config Current = Load();
    public void Save() => File.WriteAllText(Where, JsonSerializer.Serialize(this));
    static Config Load() => File.Exists(Where) ? JsonSerializer.Deserialize<Config>(File.ReadAllText(Where))! : new();
    static string Where => Path.Combine(Path.GetDirectoryName(typeof(Config).Assembly.Location) ?? ".", "MyMod.cfg");
}

// What you add.
internal static class ModMenuPage
{
    [SettingsIn, JsonIgnore] public static Config Config => Config.Current;

    static void SaveSettings() => Config.Current.Save();
}
```

**They're spread over several classes.** Use one `[SettingsIn]` property for each class. For a single value in a class
full of other things, write one property on the page that passes it through:

```csharp
[DisplayName("Player limit"), Range(4, 16), JsonIgnore]
public static int PlayerLimit { get => LobbyPatch.PlayerLimit; set => LobbyPatch.SetPlayerLimit(value); }
```

### Who saves them

Decide once for each `[SettingsIn]` property:

- **Your mod loads and saves them itself:** add `[JsonIgnore]`, as in the second example. SSMM only reads and sets the
  values. Add `static void SaveSettings()` to the page and save your file there. SSMM calls it after the player changes
  one of these values and after a reset, never when the game starts. Leave it out if your setters already save.
- **Your mod reads them from a file it never writes:** leave `[JsonIgnore]` out. SSMM saves only the values the player
  changes in the menu, and puts those on top of your file's at each launch. A value the player never touched still
  follows your file.
- **They're only values in your code:** leave `[JsonIgnore]` out, as in the first example. SSMM saves what the player
  changes and puts it back at each launch, after your mod's initializer has run.

Three ways to lose a player's values without noticing:

- **A file your mod couldn't read.** If your mod goes on with defaults, the first change the player makes calls
  `SaveSettings`, and your save replaces the file. Rename or copy a file you can't read before going on.
- **A value your initializer uses.** SSMM's saved values arrive after it. Take the first bullet for those and save them
  yourself, so your mod has them when it starts.
- **Json attributes on your own class.** They mean the same to System.Text.Json as to SSMM. On a member of a class your
  mod reads or writes with it, `[JsonIgnore]` stops your mod saving that member and `[JsonPropertyName]` renames it in
  your file. Put them on the `[SettingsIn]` property.

SSMM sets a value only when the player changes it, when it puts back one it saved for them, and on a reset. A value
that's outside its `[Range]` or isn't one of its `[AllowedValues]` stays as your mod set it, and is shown as it is,
until the player picks another.

### What becomes a setting

In the class you point at, every field and property that is all of these:

- public. A `const` or `readonly` field is left out, and so is a property without a public get and a public `set` or `init`.
- static if you gave `typeof(...)`, not static if you gave an object.
- written in that class itself, not in a class it inherits from.
- one of the types in [Settings](#settings).

Anything else is skipped. The log names the public ones skipped for their type, once per launch. To leave one out
without a word, whether it qualifies or not, put `[Browsable(false)]` on it.

They appear where the `[SettingsIn]` property is on the page, in the order they're written in their class. If a class
has both fields and properties with their own get and set code, those properties come after the fields.

### Labels

A setting found this way is labelled with its name in words: `ExtraPotionSlots`, `extraPotionSlots` and
`extra_potion_slots` all show as "Extra Potion Slots". That's often enough.

For anything more, put the attributes from [Settings](#settings) and `[Setting(...)]` from
[Extras](#extras-modmenucs) on the field or property in your own class, exactly as you would on the page:

```csharp
[Range(0, 5), Description("On top of the three you start with.")]
public static int ExtraPotionSlots = 1;

[DisplayName("Faster map")]
public static bool FastMap { get; set; } = true;
```

`[DisplayName]` doesn't compile on a field. Add `{ get; set; }` after the field's name, as above, and it does. Fields
declared together (`public bool A = true, B = true;`) have to be split into one declaration each first.

`[Category("...")]` on the `[SettingsIn]` property is the heading for everything in it that has no `[Category]` of its
own. Methods you name with `BlockedBy`, `Choices` or `Check` are looked for in the class the setting is written in.

### Things to know

- A static class with `[JsonIgnore]` isn't touched by "Reset to defaults", except members with a `[DefaultValue]`.
- If it's an object, SSMM asks your property for it every time it reads or sets a value. So create it in your mod's
  initializer, and you can replace it with a new one later. If the property returns null when the game starts, its
  settings are left out and the log says so.
- A saved value's name is the page property's name, a dot, and the member's name (`Options.FastMap`). If you rename the
  page property, put its old name in `[JsonPropertyName("...")]` on it.

## See it in the game

1. Install SSMM and build your mod into the `mods` folder next to the game's exe, as you do now. Nothing has to be on
   the Workshop.
2. Start the game and open SSMM: F3 on the main menu, or the button there that names your mod profile.
3. Click your mod in the list. If its page has settings, its info panel has a **Settings** button.
4. **Control Panel**, on the same screen, lists every mod's actions, with a Settings button next to each mod that has
   settings. During a run it's in the pause menu, as **Mods**.

Pages are read once, when the game starts, so restart it after you rebuild. To check that SSMM found your page, look
in the log for this line, which names every mod with a page by its id:

```
[INFO] [SSMM] Mod pages: YourMod (3 settings, 1 actions), SSMM (0 settings, 2 actions)
```

The log is `godot.log` in the game's `logs` folder (`%APPDATA%\SlayTheSpire2\logs` on Windows). "Copy the log
folder's path", under SSMM in the Control Panel, copies where that is.

## Settings

| Type | Shown as | Set when |
|---|---|---|
| `bool` | On / Off | pressed |
| an `enum`, or `int`, `float`, `double` or `string` with `[AllowedValues(...)]` | a button per choice, or a dropdown with `Setting(Dropdown = true)` | pressed |
| `int`, `float`, `double` with `[Range(min, max)]` | a slider | let go, not while dragging |
| `int`, `float`, `double`, `string` | a text box. A null string shows as empty. | Enter, leaving the box, or closing |
| `Godot.Key` | a button that takes the next key pressed. See [Keys](#keys). | the key is pressed |
| `Godot.Color` | a colour picker | the picker closes |
| `HashSet<string>`, or a `string` with `Choices` | a [list made at run time](#lists-made-at-run-time) | ticked or picked |

After every change, each row on the open page reads its value and its `BlockedBy` again.

The attributes are .NET's own:

| Attribute | What it does | `using` |
|---|---|---|
| `[DisplayName("...")]` | The label. Without it, `ExtraCards` shows as "Extra Cards". | `System.ComponentModel` |
| `[Description("...")]` | A line under the label. On an enum member, that choice's label. | `System.ComponentModel` |
| `[Category("...")]` | A heading above this setting, if the one before it has another. | `System.ComponentModel` |
| `[DefaultValue(...)]` | What "Reset to defaults" sets. See below for what it sets without this. | `System.ComponentModel` |
| `[Browsable(false)]` | In a `[SettingsIn]` class: not a setting. | `System.ComponentModel` |
| `[Range(min, max)]` | The lowest and highest the player can set. | `System.ComponentModel.DataAnnotations` |
| `[AllowedValues(...)]` | The only values the player can pick. | `System.ComponentModel.DataAnnotations` |
| `[JsonPropertyName("...")]` | The name it's saved under. When you rename a setting, put its old name here and players keep their value. | `System.Text.Json.Serialization` |
| `[JsonIgnore]` | SSMM shows and sets it but doesn't save it. For a value your mod keeps in its own file. | `System.Text.Json.Serialization` |

**Reset to defaults** sets each setting to the first of these it has, and leaves it alone if it has none:

1. its `[DefaultValue]`
2. for a setting SSMM saves: the value it had when SSMM first read your page. That's after your initializer, so after
   your mod loaded its own file, and before SSMM put the player's saved value on top.
3. for a `[JsonIgnore]` setting in a `[SettingsIn]` object: the value a new object of that class has. SSMM makes one,
   once, when the game starts, if the class has a public constructor without parameters.

## Actions

An action can return nothing, a `string`, a `Task` or a `Task<string>`. The player sees the text you return, or "Done."
if it returns nothing. If it throws, they see the exception's message and the log has the rest.

- Your method runs on the main thread. If it takes more than a moment, make it `async`, or the game freezes until it's done.
- A mod has one action running at a time. After 10 seconds the player can choose to stop waiting for it. That doesn't stop
  your code, and what it returns is still shown.
- Players can press it during a run. If that's a problem, use `BlockedBy` (below) and also check in the method itself.

Actions are written on the page. To offer something another class does, call it from a method here.

## Extras: ModMenu.cs

For the rest, copy [ModMenu.cs](ModMenu.cs) into your mod as it is. It's a small file of attributes, and it doesn't add
a dependency. Skip it if you don't need any of this.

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
| `Step` | How far a slider moves at a time, counted from the `[Range]` minimum: from 5 in steps of 25 it stops at 5, 30, 55 and so on. Without it, 1 for an `int` and a hundredth of the range otherwise. |
| `Applies` | `Applies.NextRun` shows "Applies from your next run." `Applies.Restart` shows "Needs a restart." |
| `HostDecides` | Shows "In co-op, the host's setting is used." |
| `Dropdown` | Shows the choices in a dropdown, with a search box when there are many, instead of a button each. For an enum, `[AllowedValues]` or `Choices` with more than a few. |
| `BlockedBy` | Names a method that says why the setting can't be changed now, or returns null when it can. |
| `Choices`, `Check` | For [lists made at run time](#lists-made-at-run-time). |

On an action:

| | |
|---|---|
| `Confirm` | A question asked before it runs. Say what gets replaced or lost. |
| `BlockedBy` | Names a method that says why the action can't run now, or returns null when it can. |

On a property of the page: `[SettingsIn]`, for [settings your mod already has](#your-mod-already-has-settings).

`Applies` and `HostDecides` only tell the player. Making them true is up to your mod.

The methods you name are static, can be private, and are called whenever the page is drawn. Keep them quick, and don't
change anything in them. Use `nameof`, so a typo is a compile error.

## Lists made at run time

Both need [ModMenu.cs](ModMenu.cs), and a method that returns what there is to choose from. It's called each time the
page or the list is opened, so it can use files, game data and the player's language.

**Many things to turn on and off:** a `HashSet<string>` holding the ticked ones, shown as a checklist with a search box.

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

**One to pick:** a `string` holding the picked `Value`, shown as a button per choice, or as a dropdown with `Dropdown = true`.

```csharp
[DisplayName("Waveform"), Setting(Choices = nameof(Waveforms))]
public static string Waveform { get; set; } = "Pulse";
```

- `Value` is what's saved, `Label` is what the player reads, and `Group` is the heading. `" / "` in a group makes a heading
  with smaller ones under it. Use `""` for no heading. A `string`'s choices have no headings.
- In a checklist the same value can be under two headings. It's one thing, and both boxes follow each other.
- `Check` is optional and for checklists. It gets the set as it would become, and returns why that isn't allowed, or null.
- Values that aren't in your list are kept: a ticked one stays ticked, and a `string` that isn't a choice stays until the
  player picks one.

If your mod keeps a list of switches by name already (a dictionary, or a list of option objects), a checklist with
`[JsonIgnore]` and a get and set that read and write that list shows all of them with one property.

## Keys

A `Godot.Key` setting holds the key by what's printed on it (`InputEventKey.Keycode`), so "A" is the key marked A on
any keyboard layout. Check it the same way:

```csharp
public static bool OverlayHeld => Input.IsKeyPressed(ModMenuPage.OverlayKey);

public static bool IsPanic(InputEvent input) =>
    input is InputEventKey { Pressed: true, Echo: false } key && key.Keycode == ModMenuPage.PanicKey;
```

If your mod reads physical keys (`PhysicalKeycode`, `Input.IsPhysicalKeyPressed`), switch to the checks above, or
compare `DisplayServer.KeyboardGetKeycodeFromPhysical(key.PhysicalKeycode)` with the setting. Otherwise the menu and
the game disagree on keyboards that aren't QWERTY.

A key whose default is `Key.None` can be left unset: that shows as "None", and the row has a Clear button. A key with
another default can't be cleared. If your mod loads the key into a static class itself, add `[DefaultValue(Key.None)]`,
because SSMM can't tell the default from the value you loaded. Modifier keys alone aren't taken, and Escape cancels.

## When your code runs

1. The game calls your mod's initializer. Settings have the values in your code, or the ones your mod loaded itself.
2. SSMM reads every page and applies the values it saved. This is after every mod has loaded and before the game's
   first frame, so before it builds its cards, relics and rooms.
3. From then on, a change in the menu sets your property or field straight away, during a run too.

So don't read a setting that SSMM saves in your initializer. Read it where you use it. If a Harmony patch depends on a
setting, always apply the patch and check the setting inside it.

Two methods you can add to the page:

- `static void SettingsChanged()` is for applying settings. It's called once at the end of step 2, and after every change
  and reset. Don't save your own file here: the call in step 2 would write over a file your mod failed to read.
- `static void SaveSettings()` is for saving your own file. It's called after `SettingsChanged`, only when the player
  changed or reset a `[JsonIgnore]` setting, once however many a reset touched. If it throws, the player is told the
  change wasn't saved.

To react to one setting, use that property's own `set`. Without SSMM, none of this is called. Don't put anything in
these methods that your mod needs in order to work.

## Co-op

Only players who want SSMM need it: someone without it can join, and your mod uses its own values there. SSMM doesn't
send settings between players.

- If a setting only changes what this player sees or is asked, players can have different values and there's nothing to do.
- If it changes what happens in the game, everyone needs the same value. Take the host's when the run starts, send it to
  the others with your mod's own message, and use that copy for the whole run. Mark the setting
  `Setting(HostDecides = true, Applies = Applies.NextRun)` so players know.

## Where settings are saved

The settings SSMM saves are in your mod's own folder, as `<your mod id>.settings.json`. Only values the player has
changed are in it. "Reset to defaults" takes them out again.

```json
{
  "format": 1,
  "settings": {
    "SkipIntro": false,
    "WaitMinutes": 45,
    "Options.FastMap": true
  }
}
```

SSMM keeps a second copy in its data folder and restores it if Steam replaces your mod's folder. That also means deleting
the file doesn't reset anything: use "Reset to defaults".

- Don't ship a file with this name in your mod.
- If your mod already writes a file with exactly this name, mark every setting `[JsonIgnore]`, so SSMM has nothing to
  save there. SSMM from 0.3 leaves such a file alone in any case and keeps its values only in its own copy. SSMM 0.2 and
  0.1 would write over it.
- A saved value is put within `[Range]` when it's applied. One that no longer fits (another type, or not one of the
  choices) is ignored, and the setting keeps the value your mod gave it.
- Values for settings your mod no longer has stay in the file.
- The file is shared by everyone who plays on that PC, and it isn't in Steam Cloud.

## Translations

Add `static string Translate(string english)` to the page. SSMM passes it your labels, descriptions, headings, choices
and `Confirm` texts, exactly as it would show them, and shows what it returns. A label made from a name is passed as
the words ("Extra Potion Slots"). Text your methods return is shown as it is, so translate that yourself.

```csharp
static string Translate(string english) =>
    LocManager.Instance.Language == "zhs" && Chinese.TryGetValue(english, out var text) ? text : english;
```

`LocManager` is the game's, in `MegaCrit.Sts2.Core.Localization`. Its `Language` is `"eng"` for English and `"zhs"` for
Simplified Chinese. SSMM's own words (Run, Done, the notes) are in English for now.

## If something doesn't show up

SSMM writes what it left out of your page, and why, in the game's log:

```
[WARN] [SSMM] YourMod ModMenuPage: Config: left out, because SSMM can't show their type: Pinned (List`1)
```

"Copy a mod report", under SSMM in the Control Panel, copies the same lines. The usual causes: something isn't
`public`, a setting on the page is a field, an action has a parameter or no `[DisplayName]`, or a method SSMM calls by
name (`SettingsChanged`, `SaveSettings`, `Translate`, the ones you name) is spelled or shaped differently. Your editor
may mark those methods as unused, since SSMM calls them through reflection.

## Releasing and updating

Nothing goes in your mod's manifest: SSMM isn't a dependency. Players without it get the values in your code, or the
ones your mod loads itself, so tell them the settings are in SSMM if your mod has no other way to change them.

Later versions of your mod:

| You | Players |
|---|---|
| add a setting | get its default |
| remove a setting | nothing; its saved value stays in the file, unused |
| rename a setting | keep their value if you put the old name in `[JsonPropertyName]`, else get the default |
| change a setting's type or choices | keep their value if it still fits, else get the default |
| change a default | get the new one, unless they had changed that setting |

## Versions

This guide is level 4, which SSMM has from 0.4.0. Level 3 came with 0.3.0, level 2 with 0.2.0 and level 1 with 0.1. Pages written for an
earlier level work unchanged, and always will.

An older SSMM ignores what it doesn't know:

- **SSMM 0.3** shows a `Dropdown` setting's choices as buttons.
- **SSMM 0.2 and 0.1** don't know `[SettingsIn]`: those settings aren't shown, and keep the values in your code or
  your own file. They don't show a `Godot.Color`, show a `string` with `Choices` as a text box, and don't accept
  `Key.None`. They never call `SaveSettings`, so a `[JsonIgnore]` property on the page itself should save in its own
  `set`. The rest of the page works.
- **SSMM 0.1** shows a setting without its step or its note, and runs an action without asking first. It saves and
  restores a `[JsonIgnore]` setting like any other, and shows a `Godot.Key` as a button for every key there is.

To find out what your page is being read by, add this. It's 0 without SSMM and with SSMM 0.1.

```csharp
internal static int MenuApi { get; private set; }
```

SSMM sets it to its level in step 2 of [When your code runs](#when-your-code-runs), before it uses anything else on
the page, so it's still 0 in your initializer. If you keep your mod's own settings screen for players without SSMM,
show it when `MenuApi` is less than the level your page needs.

## Mods that use a settings library

If your mod's settings are already in one of these, players find them in SSMM with nothing for you to do. The library
still has the values, saves them and calls your code when one changes.

| Library | In SSMM |
|---|---|
| BaseLib | Shown as SSMM's own settings, in the pause menu too. A config with its own `SetupConfigUI` opens in BaseLib's menu instead, from the main menu only. |
| ModConfig | Shown as SSMM's own settings. |
| JmcModLib | Shown as SSMM's own settings, except `[Secret]` ones. |
| KitLib | Your pages are shown as KitLib draws them. |
| RitsuLib | SSMM's Settings button opens your RitsuLib page. |

You can still add a `ModMenuPage` for actions. If it has settings too, SSMM shows those and not the library's, so keep
each mod's settings in one place.

**If your mod uses a library only when it's installed**, and its own file otherwise, leave the settings to the
library when it's there, by returning null from the `[SettingsIn]` property:

```csharp
using System.Linq;

[SettingsIn, JsonIgnore] public static Config? Options => ModConfigIsThere ? null : Config.Current;

static bool ModConfigIsThere =>
    AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetType("ModConfig.ModConfigApi") != null);
```

With the library, your page then has no settings, so SSMM shows the ones your mod registered with the library, and
changes go through the library as they always did. Without it, SSMM shows your own object's. Your actions are in the
Control Panel either way, and your mod registers as before.

- Every setting has to come through that property. A page with any other setting hides the library's.
- With the library there, the log warns that `Options` "returned nothing when the game started". That's expected.
- Use the same check your mod uses to decide whether to register, or the settings show in both places or in neither.
- Keep the check a property, as above, not a field: it has to run when SSMM reads the page, once every mod has loaded.
