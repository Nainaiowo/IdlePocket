# Idle Pocket

A Dalamud plugin by Chocomisu. Choose which mod plays each of your poses and dances, and give any of them a face, several faces over time, or no intro.

Needs Dalamud API 15 and Penumbra (API 5.19 or newer).

## Open it

Type `/ip` or `/idlepocket`. If another plugin already uses `/ip`, only the long one works.

## Pages

| Page | What it is for |
| --- | --- |
| **Now** | What your character is doing right now, with its looks. |
| **Poses** | Every standing, chair, ground and sleeping pose. Pick one and press **Change animation** to put anything there, from any pose. |
| **Dances** | All your dance and emote mods. |
| **Looks** | Every look in every mod. Tick the ones you do not need and remove them together. |
| **History** | Every change to your mods, with **Undo**. |
| **Settings** | Whether your character shows each change right away, whether sync plugins are told about it, and where the undo data is. |

## Play and Turn on

- **Play** shows an animation on your character. If it is not turned on, this is only a quick look: nothing is changed, and players you sync with do not get it.
- **Turn on** switches it on in Penumbra and makes sure it wins. It stays, and sync plugins send it like any other mod.

Sync plugins only notice a mod being switched on or off, not a changed option. So after a change, Idle Pocket quickly switches that mod off and on again. You can turn this off in the settings.

## Looks

A look is a version of an animation with your own touches. Press **New look**, choose what you want and press **Save and use**.

- **One face** wears the same face the whole time.
- **Several faces** opens a timeline. Click an empty spot, then a face. Drag a face to move it and drag its edges to change its length.
- **Intro** can be skipped or replaced for emotes that have one.
- **Bones** appears when a mod pulls joints far away from where they belong. Pick the ones to put back.

**Play** shows the look on your character without saving it.

A look is named after what is in it, and the name follows your changes. A name you type stays. The arrow next to it brings the automatic name back.

### Bones that are off

If a joint is about 4 cm or more out of place, the list of looks says so. **Fix** adds a look with the bones put back and uses it. **Ignore** hides the line for good. The original animation stays either way.

Animations made on another race's body are normal and not reported. Some animations are stored in a compressed form that cannot be checked.

## What happens to your mods

- Looks are saved inside the mod as a normal Penumbra option, with their files in the folder `IdlePocketFaces`. The original animations are never changed. Looks keep working when Idle Pocket is off.
- Poses you choose are copied into one mod of your own, in `mod testing`. Each character has their own.
- Everything needed for undo is kept in `Idle Pocket Data`, next to your Penumbra mod folder. Backups from version 1 stay there too.
- Updating or reinstalling a mod can remove the looks saved in it.
- Changes apply to your character's Penumbra collection, so everyone in that collection gets them.

Looks and sets made with version 1 keep working and can be edited.

## For development

| Folder | Contents |
| --- | --- |
| `Animations` | The animation files: faces, timelines, playback and the bone check. |
| `Mods` | Poses and dances, Penumbra's mod files, looks, the pose set and undo. |
| `App` | What the plugin does, without any interface or game code. |
| `UI` | The pages. |
| `Game` | The connection to Dalamud, the game and Penumbra. |
| `Checks` | Tests that run without the game. |
| `Preview` | Draws every page to a picture, or clicks around at random on copies of mods. |

Build the two tools into a folder outside the project, because `bin/Release` is where the plugin is loaded from:

```
dotnet build Checks/Checks.csproj -c Release -o <folder>
<folder>/Checks <game/sqpack> all
<folder>/Checks <game/sqpack> mods <Penumbra mod folder>
```

`mods` reads every installed animation and never writes to one. The usage of each tool is at the top of its `Program.cs`.
