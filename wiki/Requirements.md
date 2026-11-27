# Requirements

## To play with custom skins

| What | Version |
|---|---|
| HANDS OVER | current Steam version |
| BepInEx | 6.0.0 bleeding edge, **Unity IL2CPP win-x64** build (e.g. `BepInExPack_IL2CPP` 6.0.788) |
| HandsOverSkins plugin | 1.1.0 or newer |

## To make skins

| What | Version | Why |
|---|---|---|
| Unity Editor | **6000.3.12f1** exactly (same as the game) | Asset bundles only load in the Unity version they were built with |
| Windows Build Support module | (Unity Hub ▸ Installs ▸ Add modules) | Bundles are built for Windows |
| Universal Render Pipeline | 17.3.0 (comes with a "Universal 3D" project) | The game renders with URP |
| Newtonsoft Json (`com.unity.nuget.newtonsoft-json`) | 3.2.1 | Manifest writing |
| A 3D model | FBX/VRM/…; Humanoid-compatible models are easiest | |
| Optional: Blender | any recent | Fixing rigs and weights |
| Optional: FBX Exporter package | | Exporting the game's reference skeletons to FBX |

## To build the plugin from source

| What | Version |
|---|---|
| .NET SDK | 6.0 or newer |
| BepInEx 6 IL2CPP installed in the game, game launched once | generates `BepInEx/interop/*.dll`, which the project references |
