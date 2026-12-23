# Idle Pocket

A private Dalamud plugin by Chocomisu for building one standing-idle collection from multiple Penumbra mods. Uses Dalamud API 15 and Penumbra API 5.19 or newer in the 5.x series. Requires both plugins to be running.

## Load

1. Keep IdlePocket.dll and IdlePocket.json together. The local Release folder is ready to use.
2. Open Dalamud Settings with /xlsettings. Under Experimental → Dev Plugin Locations, add the full path to IdlePocket.dll, press the plus button and save. Open /xlplugins and enable Idle Pocket under Dev Tools. If it is missing, use Scan Dev Plugins or restart the game.
3. Log into the character you want to use. Enter `/ip` or `/idlepocket`. If another plugin uses `/ip`, use `/idlepocket`.

[Dalamud development plugin setup](https://dalamud.dev/faq/getting-started/)

## Add expressions to an installed mod

**Current Idle** at the top of Expressions shows the standing pose playing now. If you are moving or waiting for a pose to start, it also shows your selected pose. Use **Refresh** to update the mod names after changing Penumbra settings.

1. Open **Expressions** in `/ip`. Click **Refresh** and select the standing pose. The owner shown is the mod that supplies its loop. If it says Pocket, the target is your combined copy. Vanilla and external files are read-only.
2. Check faces to include and choose **Add selected to mod**. The plugin adds an expression selector to that mod for the current race model, pose and matching animation file. Only the selected expressions take space. Each needs a copy of the loop and, where it follows the same selection, the entry. The estimated size is shown before saving.
3. Choose one face in that mod’s Penumbra settings or from **Current collection** in Idle Pocket. Re-enter the idle. **Original** restores the mod’s own face, even if it is already smiling. **Straight Face** requests a neutral expression. Refresh after changing mods or options elsewhere.

The selector uses Penumbra’s own conditions and works with Idle Pocket unloaded. A different mod winning the pose supplies its own expression. An independent entry transition stays untouched and may use a different face until the loop begins. As in the builder, a new expression timeline can omit extra cues such as props or effects. The original animation files are retained.

Adding choices edits the winning mod’s metadata and adds files under IdlePocketFaces. Everyone using this mod can see the choices. Changing the selection applies to the current collection, including characters sharing it. Replacing the installed mod from another package can remove these local edits. The previous metadata and a list of added files are saved under Idle Pocket Data in the character’s Expression backups folder. Failed registration triggers a rollback unless the metadata changed concurrently. Builder rebuilds carry choices forward for unchanged assignments, including changes to the builder’s default face.

## Add expressions to dances

1. Open **Dances** in `/ip`. Search by mod name or folder, then select the dance and variant. The list includes disabled mods. **Active** marks the file that Penumbra currently resolves for that route. **Select playing** jumps to the current emote when an installed mod supplies it.
2. For a dance on a different looping emote, turn on **Include other looping emotes**. The default list includes named dances, Hum, Songbird, Wasshoi and Little Ladies' Dance. A shared entry can affect other character models that use the same file.
3. If a variant is inactive, enable it in Penumbra and click **Refresh**. Browsing never switches your mods. Check the selected mod and file before adding faces.
4. Choose faces and click **Add selected to mod**. This adds an expression selector to the active mod and saves its previous metadata in the character's Expression backups folder. Generated files are separate from the original animations. The entry changes only when it follows the same selection as the loop.
5. Choose a face under **Current collection** and restart the dance. Select **Original** and restart to return to the original animation. Everyone using the same collection shares the selection.

The dance editor keeps the motion, non-facial cues and additional animation tracks. Some mods supply facial movement through other files or use a separate entry, so check the result in game.

### Offline checks

Run `dotnet run --project Checks/DanceChecks.csproj -c Release -- "<path to game/sqpack>"` on a machine with the Dalamud development libraries. The checks use the local game files and a temporary test mod. They do not need access to your installed mods.

## Check active idles

Click **Refresh** to read all 13 standing animation paths from Penumbra for your current character. The **Active in Penumbra** column shows the mod supplying each loop. **Vanilla** means Penumbra is using the original game path. **Split** means the entry transition and loop come from different sources. Select that row to see both names or hover over it to see the resolved file paths. For your own generated set, **Pocket** identifies the saved source when available.

Refresh leaves the draft, mod priorities and enable settings alone. It reads which files win in Penumbra, so a cached animation can look different until you step away or change poses. **Rescan library** updates the list of available source mods.

## Make a set

1. Choose Default or a numbered Pose row. These are the standing /cpose slots. The scanner checks the current character model's exact file paths, including mods that are disabled. It ignores sitting, lying down, weapon stances and the plugin's own output.
2. Search by title or directory. Choose the source mod, then select its pose and variant. Use the variant filter for large collections. Show all mods lets you inspect entries without a matching standing loop. Rescan after installing or editing a source.
3. Choose Keep original or one of the 29 vanilla faces. A face override builds a fresh face and movement timeline for that pose. It can omit extra cues such as VFX or props. A separate facial mod may change how the game renders a vanilla face. Source mods with other files, such as sound, props, outfit replacements or custom skeletons, may still need those dependencies enabled.
4. Repeat for any other slots. Empty rows leave their original Penumbra paths alone. Clear slot removes the row from the next build. Reset draft reloads the last saved assignments.
5. Click Build / update combined mod. The plugin copies the selected animations into one new mod under mod testing. To activate it from the plugin, check Enable the copy in my current collection before building. New automatic activations use priority 1000. Shared collections affect other characters using the same model. If automatic activation is unchecked, manage the copy in Penumbra. Rebuilding an already enabled copy keeps it enabled.
6. Move a few steps or cycle /cpose to enter the new idle. If another mod wins, inspect the copy's conflicts in Penumbra. A source mod that stays enabled can still play on its own slot. Turn it off if you only want to see the combined set.

Only the selected standing PAPs are copied. When the source has a matching entry transition it travels with the loop. If there is no unambiguous entry, the destination's vanilla entry is used. The default stance has no separate entry. Its hit reaction is kept when a pose moves into that slot. Some unusual animations may be rejected during conversion. The plugin leaves the existing set in place if conversion fails.

## Revert

Disable the generated Idle Pocket mod in Penumbra to return to the other mods' normal behavior. Disabling the plugin alone leaves the combined mod in place. The builder leaves source packages and settings intact. Adding expressions in the separate Expressions tab edits the selected mod directly. The combined mod is a generated copy. Rebuilds replace its contents, so keep manual changes in another mod.

Saved choices and backups are under Idle Pocket Data next to the Penumbra mod root. Each character and race model gets its own generated folder. Prior builds live under History. The source mods must still be installed when rebuilding. They are not read continuously during gameplay.

## Checks on 0.1.3

For female Miqo’te, 39 installed mods supplied 461 selectable variants. The offline test completed all 3,227 variant and slot pairs with original and overridden expressions. A separate test built a seven-slot set, checked its 13 PAP routes, changed the set and simulated a failed update. The expression tests also prepared a face for all 461 variants, exercised all 29 faces on the 13 vanilla routes, and tested expression selection metadata, appending choices and rollback on copies of Bootyful Lift and a generated bundle. The in-game interface, live Penumbra registration and playback still need a live test. No source animations or game files are included in the plugin package.

