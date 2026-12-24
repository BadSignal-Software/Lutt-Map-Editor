# LUTTMAP v2

A map is an offline change set. The editor and loader use a fixed 16-byte little-endian header. Version 1 files require re-export from the editable project.

| Offset | Size | Contents |
|---|---|---|
| 0 | 8 | ASCII LUTTMAP followed by NUL |
| 8 | 4 | uint32 version 2 |
| 12 | 4 | uint32 N, payload length up to 8 MiB |
| 16 | N | UTF-8 JSON |
| 16+N | 32 | SHA-256 of the preceding 16+N bytes |

Reject trailing bytes. The checksum detects corruption only. Anyone can create maps. Use trusted sources and back up game saves. No server, credentials, private keys, scripts or mesh bytes are required by the format.

```json
{"meta":{"name":"Test"},"environment":{"preset":"Original","anchor":"World","level":"Suburb02","sky":null},"actors":[{"asset":"/Game/Blueprints/BP_Lamp.BP_Lamp_C","pos":[100,200,3100],"rot":[0,90,0],"scale":[1,1,1],"properties":{"collision":true,"hidden":false},"target":null,"remove":false}]}
```

A .luttproj is the same editable JSON without framing. Preserve edit order. Fields outside the schema are rejected. Names have 1–96 UTF-16 units and no controls. Level and preset use ASCII alphanumerics or underscore, up to 80 and 128 characters respectively. Sky is null or 11 integers. The first nine are sRGB zenith, horizon and fog color channels (0–255). The last two are fog density times 10,000 and skylight intensity times 1,000, each in 0–10,000.

## Map operations

- Up to 8,192 changes. Positions are XYZ centimetres (integer ±2,000,000), rotations are pitch, yaw, roll (integer degrees ±360), scale XYZ is finite with absolute values 0.00001–2,000. Negative scale allows mirrored objects.
- A null target adds a mesh or Blueprint. New meshes use a native StaticMeshActor, and NPCs use their generated Blueprint classes. A target names an existing actor in the named persistent level. It must match the expected class prefix and numeric suffix, e.g. StaticMeshActor_42 or Character_Holly_C_1. Each target can occur once. An edit updates the transform and flags. Removal hides and disables collision while retaining references. Originals require World coordinates and a named level.
- Mesh references follow /Game/folder/name.name. The built-in cube is /Engine/BasicShapes/Cube.Cube. Actor references are restricted to palette.json and /Game/AI/Character_Name.Character_Name_C. The bridge checks actual Unreal types and the original mesh identity.
- World is absolute in the loaded level. Player adds an offset from the pawn's feet. Island places new objects 15,000 cm above the pawn and attempts to move the player onto the island after a clean batch with a suitable floor under the origin. Current uses the ready gameplay world in the custom session. Named levels require the matching loaded level. The loader requests native travel for supported locations.

The bridge passes the exact validated selection to the DLL and returns its data-only plan to UE4SS. The profile ID is the lowercase hex SHA-256 of the filename (including extension, Rust Windows OS string encoding), one zero byte, and the complete container. The selection is checked again at play time. The legacy active.luttmap reader is for standalone diagnostics. The lines are an OK2 header with preset, anchor, level and operation count, then DEFAULT or SKY followed by eleven values, then one record per operation. Each record gives action, kind, target or dash, asset, nine transform values, collision and hidden (0 or 1). No map field is used as code or a shell command.

## Optional landscape

Existing v2 maps omit the top-level landscape field. Maps using it need a matching loader. A landscape object requires all five fields.

| Field | Values |
|---|---|
| origin | Three integer centimetres relative to the anchor, each within ±1,970,000 |
| size | Tile edge length in centimetres, 200, 400 or 800 |
| heights | 625 integer offsets in centimetres within ±5,000 |
| paint | 625 names, each Grass, Dirt or Road |
| snow | 625 booleans, true displays snow over the stored paint |

Each array is row-major, index x + 25y. The centre sample at (12,12) sits over the origin. Island requires origin [0,0,0] and zero height in the central 3 × 3. The DLL emits 625 collision-enabled cube spawns before regular edits, included in the 8,192 limit. Tile tops follow centred height differences clamped to ±0.65 per axis. These plan rows append a sixteenth token Grass, Dirt, Road or Snow. UE4SS resolves materials from a fixed lookup. No external material paths are accepted.

## Optional spawn point

The top-level spawn value is an optional array of three signed integer centimetre coordinates, each within ±2,000,000. These specify the position of Bean's feet in the same frame as the edits. The DLL appends a space followed by START X Y Z to the OK2 header only for an explicit spawn. It does not change the edit count. An omitted or null field preserves the default start.

Island placement needs a solid landscape sample or horizontal floor with room around the point. The runtime adds the character capsule height and a small clearance before teleporting. Current islands stream Suburb02 for the host. This does not change stored map coordinates.
