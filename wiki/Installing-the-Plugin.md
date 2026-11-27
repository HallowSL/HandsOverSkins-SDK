# Installing the Plugin

1. Install BepInEx 6 IL2CPP (bleeding edge) into the HANDS OVER folder and start the game once.
2. Put `HandsOverSkins.dll` in `BepInEx/plugins/HandsOverSkins/` (or install the Thunderstore package with a mod manager).
3. Put skin packs (`*.hoskin`, or their Thunderstore packages) anywhere under `BepInEx/plugins/`.

## In the wardrobe

- Custom skins appear after the base skins, with their own card and description.
- **Random** card: a different skin every match (Random Skin.Pool: Unlocked, CustomOnly, Favorites, All).
- **Favourites**: click the star on a card. Starred skins move to the front.

## In a match: change costume

| Key | Action |
|---|---|
| F6 / F7 | previous / next skin |
| F10 | random unlocked skin |
| F11 | random favourite |

Other players with the mod see the change. Players without it see a short `HOSKIN …` line in chat.

## Config

`BepInEx/config/com.handsover.customskins.cfg`

| Section | Keys |
|---|---|
| Skins | UnlockCustomSkins |
| Random Skin | Enabled, Pool, RerollEachMatch |
| Live Change | Enabled, SyncToOthers, NextSkinKey, PreviousSkinKey, RandomSkinKey, RandomFavoriteKey |
| Favorites | Enabled, PinToTop, RandomCardFirst, StarSize |
| Follow Rig | HangingHandAnchor, ArmIK, ArmIKAlways, Jiggle, blend distances |
| Materials | AutoGhostMaterials, AutoDeadMaterials |
| Developer | DumpGameData, ExtraSkinFolder, VerboseLogging |
