# HandsOverSkins SDK

Unity SDK for making custom character skins for **HANDS OVER** (loaded in game by the
[HandsOverSkins plugin](https://github.com/HallowSL/HandsOverSkins-Plugin)).

- Skin Creator window: definition, body-part mapping, validation, portrait rendering, one-click build and install.
- Humanoid retargeting of any Unity-Humanoid model onto the game's six characters, or **Follow Rig** skins that keep their
  own skeleton (creatures, odd proportions) with arm IK, extra bone links, jiggle and auto stumps.
- Card holder placement on the model's own hand, Skin Packs, Thunderstore zips with an automatic changelog.

## Requirements

| What | Version |
|---|---|
| Unity Editor | **6000.3.12f1** (must match the game) + Windows Build Support |
| Universal Render Pipeline | 17.3.0 |
| Newtonsoft Json | `com.unity.nuget.newtonsoft-json` 3.2.1 |
| To test in game | HANDS OVER, BepInEx 6 IL2CPP (bleeding edge), HandsOverSkins plugin 1.1.0+ |

## Install

- **Into your own project:** import `HandsOverSkinSDK-<version>.unitypackage` (from Releases) into a *Universal 3D* project
  made with Unity 6000.3.12f1, after adding the Newtonsoft Json package.
- **Or** open this repository's root folder as a Unity project.

Then follow the wiki: **Your First Skin**.

## Wiki

The `wiki/` folder holds the wiki pages. To publish them as the GitHub wiki: enable the wiki on the repository, create
any first page in the browser, then

```
git clone https://github.com/<you>/<repo>.wiki.git
copy wiki\*.md <repo>.wiki\
cd <repo>.wiki && git add . && git commit -m "Wiki" && git push
```

## Generated folders

`Rigs/`, `Settings/`, `Scenes/` and `Animations/` inside `Assets/HandsOverSkinSDK` are created by the SDK on first use and
aren't part of the repository or the .unitypackage.
