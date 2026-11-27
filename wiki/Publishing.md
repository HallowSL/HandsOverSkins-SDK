# Publishing

## Skin packs

Several skins can ship in one bundle: **Create ▸ HANDS OVER ▸ Skin Pack**, add the skins, set Pack Name (letters, digits,
underscores), Author, Version and Description.

- **Build & Install** builds the pack into the game for testing.
- **Thunderstore Zip** builds `<Author>-<Pack>-<Version>.zip` with `manifest.json`, `README.md` (table of skins),
  `CHANGELOG.md`, `icon.png` (from the pack icon or the first portrait) and `plugins/<Pack>/<pack>.hoskin`.

## Changelog

The pack keeps a changelog. When you bump **Version** and build the Thunderstore zip, a new entry is added with:

- your **Release Notes** (one change per line; the field is cleared afterwards),
- every skin added, removed, or whose own Version changed since the last build.

Rebuilding the same version doesn't add an entry. Past entries can be edited in the pack's **Changelog** list.

## Thunderstore dependencies

Set them once in the Skin Creator's settings (comma separated), for example the plugin and BepInEx:
`Hallow-HandsOverSkins-1.1.0, BepInEx-BepInExPack_IL2CPP-6.0.788`. Use the dependency strings shown on the
Thunderstore pages of the community you upload to.

## Rules of thumb

- Don't change a published skin's **Skin Id**; it decides the network skin number.
- Don't include the game's own meshes or textures.
