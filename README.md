# Lutt Map Editor

Windows x64 C# and WPF editor for Light Up The Town. It mounts the local cooked Unreal files read-only, opens a game level as a 3D scene, and exports changes for [Lutt Map Loader](https://github.com/BadSignal-Software/Lutt-Map-Loader). Everything runs offline. Game assets and property mappings are never bundled.

## Start

Run **dist/Portable/LuttStudio.exe** alongside its support files. To build from source, install the .NET 10 SDK and run **.\Build.ps1 -Portable** from the repository root. Build.ps1 without the flag creates a smaller dist/Editor build requiring the .NET 10 Desktop Runtime.

The editor searches common Steam directories. Use **Locate game** to select the LUTT installation or its Win64 folder. You can also set LUTT_WIN64. The reader targets the Unreal 5.4 Windows build. It requires a matching local .usmap (for instance a UE4SS property mapping) anywhere under that Win64 directory, or a path in LUTT_USMAP. It does not require UE4SS running to edit. An incompatible mapping or game update can prevent imports. The reader uses CUE4Parse and AssetRipper.TextureDecoder.

## Edit a level

1. Studio opens Suburb02. Choose a different area from **Game levels** and select **Open game level**. The first load reads cooked mesh buffers, skeletal reference poses, material textures, landscape heights and foliage.
2. Right drag orbits. Middle drag pans. Scroll zooms. Select an object or pick it from **Level objects**. Press F to frame it. Home returns to the starting view. Drag to move along the ground plane or Shift-drag for height. Edit centimetres, rotation, scale, collision and visibility in the inspector. Ctrl+D duplicates, Delete removes, Ctrl+Z undoes.
3. Search and drag library entries directly into the level. You can also choose a tile and click a surface to place it. **Chamber** creates a rectangular perimeter on the construction grid. Presets read LUTT lighting scenario properties. The sky preview uses the installed sphere, clouds and star texture where supported.
4. **New** starts an independent layout with a walkable floor. Keep the original centered floor or an equivalent flat collision-enabled cube with its top at Z=0. Island mode describes a layout above the host world for future isolated play. There is no separate cooked travel destination.
5. Save an editable .luttproj with Ctrl+S. **Export .luttmap** creates the offline [v2 container](Format/SPEC.md). Both store references and changes only. **Open** accepts either. Original actors are matched by object name and asset. Use a matching game build.
6. Close the game. In **Injector**, choose LightUpTheTown/Binaries/Win64. Install a compatible UE4SS and the companion loader. The optional Install loader action copies only the four loader files from a sibling Loader/Binaries/Win64 or a chosen built package. It refuses to overwrite existing loader files. Choose **Add to library** to store a copy under maps using a content-derived filename. Open **Custom Levels** on the title screen. Play stays disabled until separate saves are implemented. The menu never launches a map into your campaign. Game view mirrors a running windowed game using Windows DWM.

## Scope and checks

Mesh and NPC geometry comes from the local install. Preview materials, lighting and sky shading approximate Unreal. NPCs are in bind pose. Landscape and instanced foliage serve as scene context. Spline deformation, complex materials, construction scripts, arbitrary Blueprint logic, landscape sculpting and precomputed lighting are outside this editor. Missing geometry is skipped. The loader retains game scripts and cannot guarantee an NPC's quests, dialogue or navigation in a new location.

From the root, create a target directory, then run the executable with **--smoke target/scene.png** to render Suburb02, check picking, apply three edits, export, stage under target/Win64, reopen and create an island sample. The test uses your local game files. Keep rendered previews and local maps out of source control. This repository contains no game assets.

[MIT license](LICENSE)
