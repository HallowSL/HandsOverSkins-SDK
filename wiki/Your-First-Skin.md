# Your First Skin

This walks through a full-body replacement from a Humanoid model, the most common case. Count on 15–30 minutes.

## 1. Import the model

1. Drag your model (FBX, or VRM with UniVRM) into `Assets/_Skins/<YourSkin>/`.
2. Select it ▸ Inspector ▸ **Rig** ▸ **Animation Type: Humanoid** ▸ **Apply**.
3. Click **Configure…** and check the bone mapping: hips, spine, head, arms, legs, hands should be green. Fix anything red,
   then **Done**. (Fingers are optional.)

## 2. Create the skin definition

1. Right-click the model ▸ **HANDS OVER ▸ Create Skin From Model**.
2. A `<Model>_Skin` asset appears and the **Skin Creator** opens. The model isn't on the game's skeleton, so it is
   retargeted automatically (the Console lists what happened).
3. Pick the **Character** whose seat this skin takes (Ben, Garp, Gloria, Lisa, Livia, Lucas).

### Retarget Settings worth knowing

| Setting | Use |
|---|---|
| Rig Mode **Follow Rig** | Keeps your model's own skeleton and proportions. Best for creatures and stylised characters. |
| Rig Mode **Bake To Game Rig** | Re-skins onto the game's skeleton. Best for human-proportioned outfits. |
| Mode **Full Body Replacement** | Replaces everything (splits head and hands so head hiding and hand cutting work). |
| Mode **Outfit** | Keeps the character's own head and hands. |
| Scale Multiplier | Make the model bigger or smaller than the character. |
| Auto Stumps | Generates wrist caps for when a hand is cut off. |
| Auto Suggest Links | Links tongue, jaw, ears, brows… to the game's face bones by name. |

Change a setting? Click **Retarget Humanoid → <Character> game rig** again.

## 3. Fill in the card

In the Skin Creator:

1. **Skin Id**: unique and permanent, like `yourname.agumon`. Changing it later makes it a different skin.
2. **Display Name**, **Description**, **Author**, **Version**, **Required Level**.
3. Translations (optional).

## 4. Check it

1. **Validate**: fixes or explains bone, shader, script and portrait problems.
2. **Preview in Workbench**: the model appears on the workbench, following the game rig.
3. **Workbench ▸ Pose Test**: drop in any Humanoid animation and scrub it to check deformation
   (**HANDS OVER ▸ Create Test Humanoid Clip** makes one with sitting, reaching and hanging poses).
4. **Render Portrait**: makes the 288×512 wardrobe card.

## 5. Cards in hand (optional)

**Held Items (cards) ▸ Edit Held Items in Scene** shows the cards on the model's hand. Move/rotate them until they sit in
the hand. See [Cards and Held Items](Cards-and-Held-Items).

## 6. Build and try it

1. **Build & Install** writes `<id>.hoskin` into the game's `BepInEx/plugins/HandsOverSkins_Custom/`.
   (Set the game folder once in the Skin Creator's settings.)
2. Start the game, open the wardrobe, pick the character: your card is there.
3. Check: wardrobe, a match, a cut hand, dying (dead body) and the ghost.

## 7. Share it

See [Publishing](Publishing).
