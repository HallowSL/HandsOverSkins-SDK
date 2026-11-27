# Installing the SDK

## Option A: the .unitypackage (into your own project)

1. In Unity Hub create a new project with the **Universal 3D** template, editor **6000.3.12f1**.
2. **Window ▸ Package Manager ▸ + ▸ Add package by name…** → `com.unity.nuget.newtonsoft-json` (version 3.2.1).
3. **Assets ▸ Import Package ▸ Custom Package…** → `HandsOverSkinSDK-<version>.unitypackage` → Import everything.
4. The SDK configures URP and Linear colour on first load (**HANDS OVER ▸ Project Setup** runs it again).
5. **HANDS OVER ▸ Reference Rigs ▸ Create All Reference Rigs** builds the six game skeletons and their Humanoid Avatars from `Data/character_rigs.json`.

## Option B: the SDK project from the repository

1. Clone or download the repository and open the `SDK` folder in Unity Hub (**Add ▸ Add project from disk**), editor 6000.3.12f1.
2. Let Unity import; the SDK sets itself up the same way.

## Updating

Import the newer .unitypackage over the old one. Your skin definitions, models and builds live outside
`Assets/HandsOverSkinSDK`, so they're kept. Don't edit files inside the SDK folder or an update will overwrite them.

## What's in the SDK folder

| Folder | Contents |
|---|---|
| `Editor/` | Skin Creator window, retargeter, validator, builder, Thunderstore packager |
| `Runtime/` | `HOSkinDefinition`, `HOSkinPack` and preview components (editor-only, never in your bundles) |
| `Data/` | The game's skeletons, shaders and base skins (bone names, rest poses, shader property names) |
| `Shaders/` | Stand-ins with the game's exact shader names and properties |
| `Materials/` | `HO_AutoStump` (placeholder for the game's own stump material) |
