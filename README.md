# Lutt Map Editor

Windows x64 C# and WPF editor for Light Up The Town. It mounts the local cooked Unreal files read-only, opens a game level as a 3D scene, and exports changes for [Lutt Map Loader](https://github.com/BadSignal-Software/Lutt-Map-Loader). Editing and installation run offline. Game assets and property mappings are never bundled.

## Start

Run **dist/Portable/LuttStudio.exe** alongside its support files. To build from source, install the .NET 10 SDK and run **.\Build.ps1 -Portable** from the repository root. Build.ps1 without the flag creates a smaller dist/Editor build requiring the .NET 10 Desktop Runtime.

The editor searches common Steam directories. Use **Locate game** to select the LUTT installation or its Win64 folder. You can also set LUTT_WIN64. The reader targets the Unreal 5.4 Windows build. It requires a matching local .usmap (for instance a UE4SS property mapping) anywhere under that Win64 directory, or a path in LUTT_USMAP. It does not require UE4SS running to edit. An incompatible mapping or game update can prevent imports. The reader uses CUE4Parse and AssetRipper.TextureDecoder.

## Edit a level

1. Studio opens Suburb02. Choose a different area from **Game levels** and select **Open game level**. The first load reads cooked mesh buffers, skeletal reference poses, material textures, landscape heights and foliage.
2. Right drag orbits. Middle drag pans. Scroll zooms. Select an object or pick it from **Level objects**. Press F to frame it. Home returns to the starting view. Drag to move along the ground plane or Shift-drag for height. Edit centimetres, rotation, scale, collision and visibility in the inspector. Ctrl+D duplicates, Delete removes, Ctrl+Z undoes.
3. Search and drag library entries directly into the level. You can also choose a tile and click a surface to place it. **Chamber** creates a rectangular perimeter on the construction grid. Presets read LUTT lighting scenario properties. The sky preview uses the installed sphere, clouds and star texture where supported.
4. **New** starts an independent layout with a walkable floor. Keep the original centered floor or an equivalent flat collision-enabled cube with its top at Z=0. Island mode builds above the host world in a separate custom session. There is no separate cooked travel destination.
5. Save an editable .luttproj with Ctrl+S. **Export .luttmap** creates the offline [v2 container](Format/SPEC.md). Both store references and changes only. **Open** accepts either. Original actors are matched by object name and asset. Use a matching game build.
6. Close LUTT. In **Injector**, check the detected Win64 path and click **Install / update UE4SS mod**. The full build embeds the six LuttMaps files. It saves previous versions under Win64/LuttMaps-Backups and leaves UE4SS, other mods, maps and saves in place. A working UE4SS installation with UEHelpers is required. Explicitly disabled mods stay disabled.
7. Drop your export in Injector and click **Add to library**. Start LUTT and choose **Custom Levels → Play**. The experimental loader opens a second game window with its own profile under Win64/maps/Profiles. Pause there and choose **Return to Menu**. F10 exits without requesting a save. Changing the filename or bytes creates a separate profile. See the [loader documentation](https://github.com/BadSignal-Software/Lutt-Map-Loader) for safety boundaries and supported gameplay. Use a disposable Windows account for initial testing.

## Packaging the installer

For source builds, keep a checkout of Lutt-Map-Loader beside this repository. The build script builds the companion project automatically when there is no local loader package. Alternatively, pass **-LoaderDir** pointing to the built loader's Binaries/Win64 directory. Without either, the editor builds without installer payloads. Run **.\Build.ps1** and **.\tests\install.ps1** in PowerShell 7 to check the framework-dependent package against a fake installation.

## Build a landscape

1. Choose **New → Landscape → Add main ground**. Choose 50, 100 or 200 metres before adding the ground. On an imported level, centre the camera over the desired site first. The new layer sits on top of the existing level. Lowering it cannot excavate the original terrain.
2. Drag **Raise** or **Lower** to shape hills and valleys. Use **Smooth** to soften ridges or **Flatten** to match the height where a stroke began. Radius 0 edits one tile. Press Ctrl+Z to undo a stroke. Island mode keeps the central nine tiles flat for landing.
3. Paint **Grass**, **Dirt** or **Road**, then brush on **Add snow** or **Clear snow**. **Cover all** and **Clear all** change the entire layer while retaining its paint. Painting a new surface also removes snow there. Snow cover affects this ground only.
4. Drag complete models from **Houses**, **Trees**, **Fences**, **Roads** and **Snow**. The tree list includes a pine without snow. Use **Erase** to remove placed drifts. Centre the view and press **Home** to frame a new island.

Both project and compiled files retain the sculptable grid. The 25 × 25 ground counts as 625 changes. The loader builds sloped, solid tiles in batches. Very sharp steps can produce seams. Use Smooth for walkable paths. Install the matching loader before playing maps with ground or market buildings.

## Choose where Bean starts

Select **Spawn** on the toolbar or **Place spawn** on the right. Click a clear surface. A gold marker shows Bean’s starting point and the inspector shows the coordinates. Use **Reset** to restore the normal start or Ctrl+Z to undo. Save and export again to use the new start. Changing the map creates a separate custom profile.

On an island the marker snaps to a landscape tile centre or the top of a solid floor block. Sculpting that tile moves the marker with it. Leave room around Bean and keep the area overhead clear. The loader returns Bean to the start after a fall below the island. On an imported game level, use a flat walkable surface. The game may reject an obstructed teleport.

## Scope and checks

Mesh and NPC geometry comes from the local install. Preview materials, lighting and sky shading approximate Unreal. NPCs are in bind pose. The original landscape and instanced foliage serve as scene context. Spline deformation, complex materials, construction scripts, arbitrary Blueprint logic, rewriting cooked terrain and precomputed lighting are outside this editor. Missing geometry is skipped. The loader retains game scripts and cannot guarantee an NPC's quests, dialogue or navigation in a new location.

From the root, create a target directory, then run the executable with **--smoke target/scene.png** to render Suburb02, check picking, apply three edits, export, stage under target/Win64, reopen and create an island sample. It also checks the local outdoor categories, picking, sculpting, snow, undo and round-trip export to land.luttmap. The test uses your local game files. Keep rendered previews and local maps out of source control. This repository contains no game assets.

[MIT license](LICENSE)
