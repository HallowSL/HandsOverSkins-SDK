# Follow Rig Skins

Follow Rig keeps your model's own skeleton. In game every mapped bone copies its game bone's rotation every frame, the hips
follow the game hips, arm IK puts the hands where the game's hands are, and the model hangs from the rope by its hands.

## Extra links

Bones the Humanoid Avatar doesn't know (tongue, jaw, ears, brows, tails…) keep their shape relative to their parent.
To make one move with a game bone, add an **Extra Link** (Retarget Settings ▸ Extra Links): pick your bone on the left and
the game bone on the right from the searchable dropdowns.

- **Auto Suggest Links** (default on) and the **Suggest Extra Links** button find likely pairs by name:

| Your bone looks like | Linked to |
|---|---|
| tongue, tong (numbered chains in order) | `tong_01.x`, `tong_02.x`, `tong_03.x` |
| jaw, mandible, mouth | `c_jawbone.x` |
| teeth top/bottom, lips top/bottom | `c_teeth_*`, `c_lips_*` |
| brow / eyebrow (L/R) | `c_eyebrow_full`, `c_eyebrow_01..03` |
| ear (L/R) | `c_ear_01`, `c_ear_02` |
| cheek, nose | `c_cheek_*`, `c_nose_01..03` |
| breast / boob | `Booba.l/.r` |

- Eyelids (`eyelid`/`lid` + upper/lower) are linked automatically so the model blinks with the character.
- Suggestions only add rows to the list. Delete any you don't want and retarget again.

## Jiggle

**Find Jiggle Bones** adds spring chains for hair, tails, ears, skirts and so on. Each chain: root bone, include children,
preset (Soft, Bouncy, Stiff, Floppy), stiffness, damping, gravity. No colliders. It previews while scrubbing the Pose Test.

## Toes

Toes don't follow the game's toes by default (**Follow Toes** off): the game's two toe bones aren't mirrored, which can twist
one of your model's toes. Turn it on if your model needs toe animation.

## Tips

- If arms come out twisted, check the Avatar's hand and finger mapping, then retarget. The log reports any palm-roll fix.
- If the model is too low or high, change Scale Multiplier and retarget.
