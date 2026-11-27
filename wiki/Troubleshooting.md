# Troubleshooting

| Problem | Fix |
|---|---|
| Skin doesn't appear | Check `BepInEx/LogOutput.log` for `Injected N/N custom skin(s)`. A bundle built with another Unity version won't load: use 6000.3.12f1. |
| Pink/black materials | Use URP/Lit or one of the SDK's game shaders; custom shaders can't load in the game. |
| Ghost or dead body shows normal materials | Update the plugin to 1.1.0+. Ship your own ghost/dead materials in the material rows if the generated ones look wrong. |
| Hands or fingers twisted | Check the Avatar's hand mapping (Rig ▸ Configure ▸ Hand), retarget, and read the retarget log. |
| A toe twists | Leave **Follow Toes** off (default). |
| Model faces backwards or lies down | Check the Avatar in Rig ▸ Configure: legs and arms on the correct sides, then retarget. Post the retarget log if it persists. |
| Cards float away from big hands | Use Held Items with **Follow Model Hand** on. |
| Other players see the default skin | They need the same skin pack installed. |
| `Method not found …` in the log | A game update stripped something; report it with the log. |
| After a game update | Set `Developer.DumpGameData = true`, start the game, then **Import Rig Data From Game Dump** in the Skin Creator. |
