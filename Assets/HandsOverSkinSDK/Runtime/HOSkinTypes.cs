using System;
using System.Collections.Generic;
using UnityEngine;

namespace HandsOverSkinSDK
{
    /// <summary>Mirror of Jaws.Characters.ECharacterType (values match the game).</summary>
    public enum HOCharacter
    {
        Ben = 1,
        Garp = 2,
        Gloria = 3,
        Lisa = 4,
        Livia = 5,
        Lucas = 6,
        [InspectorName("CJ")] Cj = 7,   // added in the December 2026 update (same face rig as Lucas)
    }

    /// <summary>Mirror of Jaws.Characters.ESkinBodyPart (values match the game).</summary>
    public enum HOBodyPart
    {
        Hat = 0,
        Hair = 1,
        Outfit = 2,
        HandL = 3,
        HandR = 4,
        GloveL = 5,
        GloveR = 6,
        Head = 7,
        Body = 8,
        [Tooltip("Shown on the left wrist only while the left hand is cut off (SDK/plugin slot, not a game body part).")]
        StumpL = 100,
        [Tooltip("Shown on the right wrist only while the right hand is cut off.")]
        StumpR = 101,
    }

    /// <summary>Game shaders a skin material can be bound to at runtime.</summary>
    public enum HOGameShader
    {
        [Tooltip("Keep whatever shader the material uses (its name is resolved against the game at runtime).")]
        KeepMaterialShader = 0,
        [Tooltip("Universal Render Pipeline/Lit: what every base-game skin uses.")]
        URPLit = 1,
        [Tooltip("Dissolve/SH_Dissolve_Lit5: dead body dissolve.")]
        DissolveLit = 2,
        [Tooltip("Dissolve/SH_Dissolve_SimpleLit")]
        DissolveSimpleLit = 3,
        [Tooltip("MS/Ghost Unlit: ghost look.")]
        GhostUnlit = 4,
        [Tooltip("Shader Graphs/SG_AStencilLIt5: stencil lit (jaw/teeth blocker).")]
        StencilLit = 5,
        [Tooltip("Shader Graphs/LitTranspWithFog")]
        LitTransparentFog = 6,
        [Tooltip("Shader Graphs/UnlitTranspWithFog5")]
        UnlitTransparentFog = 7,
        [Tooltip("Type any shader name that exists in the game build.")]
        Custom = 99,
    }

    public static class HOGameShaders
    {
        public static readonly Dictionary<HOGameShader, string> Names = new Dictionary<HOGameShader, string>
        {
            { HOGameShader.URPLit, "Universal Render Pipeline/Lit" },
            { HOGameShader.DissolveLit, "Dissolve/SH_Dissolve_Lit5" },
            { HOGameShader.DissolveSimpleLit, "Dissolve/SH_Dissolve_SimpleLit" },
            { HOGameShader.GhostUnlit, "MS/Ghost Unlit" },
            { HOGameShader.StencilLit, "Shader Graphs/SG_AStencilLIt5" },
            { HOGameShader.LitTransparentFog, "Shader Graphs/LitTranspWithFog" },
            { HOGameShader.UnlitTransparentFog, "Shader Graphs/UnlitTranspWithFog5" },
        };

        /// <summary>Default body parts the base characters ship with (a skin entry for one of these replaces it).</summary>
        public static readonly HOBodyPart[] DefaultParts = { HOBodyPart.Hair, HOBodyPart.Head, HOBodyPart.Outfit, HOBodyPart.HandL, HOBodyPart.HandR };

        public const int PortraitWidth = 288;
        public const int PortraitHeight = 512;
        public const float PortraitPixelsPerUnit = 20f;
    }

    [Serializable]
    public class HOBodyPartMapping
    {
        public HOBodyPart part = HOBodyPart.Outfit;
        public List<SkinnedMeshRenderer> renderers = new List<SkinnedMeshRenderer>();
    }

    [Serializable]
    public class HOMaterialSettings
    {
        public Material material;
        public HOGameShader gameShader = HOGameShader.KeepMaterialShader;
        [Tooltip("Only used when Game Shader = Custom.")]
        public string customShaderName;
        [Tooltip("Optional hand-made material for the ghost state. Leave empty to auto-generate from the character's ghost material.")]
        public Material ghostOverride;
        [Tooltip("Optional hand-made material for the dead body. Leave empty to auto-generate from the character's dissolve material.")]
        public Material deadOverride;
        public bool autoGhost = true;
        public bool autoDead = true;
        [Tooltip("URP/Lit materials with a Metallic/Smoothness map: also send the map's average smoothness and metallic, used in game " +
                 "instead of the map. The game's build of URP/Lit lacks the metallic-map variant, so the map is ignored there and " +
                 "Smoothness (often 1) is used as is: the model comes out mirror-glossy.")]
        public bool flattenGlossMap = true;

        public string ResolveShaderName()
        {
            if (gameShader == HOGameShader.KeepMaterialShader) return null;
            if (gameShader == HOGameShader.Custom) return string.IsNullOrWhiteSpace(customShaderName) ? null : customShaderName.Trim();
            return HOGameShaders.Names.TryGetValue(gameShader, out var n) ? n : null;
        }
    }

    /// <summary>What a retargeted Humanoid model replaces.</summary>
    public enum HORetargetMode
    {
        [Tooltip("The model is clothing/accessories worn over the character. Renderers are mapped by name; the character's head and hands stay.")]
        Outfit = 0,
        [Tooltip("The model replaces the whole character. It is split by bone weights into Head / HandL / HandR / Outfit so first-person head hiding and hand cutting keep working; default Hair is hidden.")]
        FullBodyReplacement = 1,
    }

    /// <summary>How the Humanoid model is posed to match the game rig's rest pose before baking.</summary>
    public enum HOPoseMatch
    {
        [Tooltip("Copy the game rig's rest pose in Unity muscle space (HumanPoseHandler). Best for most rigs.")]
        MuscleSpace = 0,
        [Tooltip("Rotate each limb so it points the same way as the game rig's limb. Use when muscle limits clamp the pose.")]
        BoneDirections = 1,
        [Tooltip("Keep the model's own rest pose (only when it is already authored in the game rig's pose).")]
        None = 2,
    }

    /// <summary>How the retargeted model is attached to the game skeleton.</summary>
    public enum HORigMode
    {
        [Tooltip("Keep the model's own skeleton and proportions; at runtime each bone copies its game bone's rotation. " +
                 "Use for creatures and anything not shaped like the base characters (e.g. Agumon).")]
        FollowRig = 0,
        [Tooltip("Re-skin the mesh directly onto the game skeleton. Best for human-proportioned models; " +
                 "non-human proportions will stretch.")]
        BakeToGameRig = 1,
    }

    /// <summary>What the model's size is matched against.</summary>
    public enum HOScaleBy
    {
        [Tooltip("Head height above the feet (good default, also for creatures).")]
        HeadHeight = 0,
        [Tooltip("Hip height above the feet (good for humans with different torso length).")]
        HipHeight = 1,
        [Tooltip("Keep the model's imported size (only Scale Multiplier applies).")]
        None = 2,
    }

    [Serializable]
    public class HORetargetSettings
    {
        public HORetargetMode mode = HORetargetMode.FullBodyReplacement;
        public HORigMode rigMode = HORigMode.FollowRig;
        public HOPoseMatch poseMatch = HOPoseMatch.MuscleSpace;
        [Tooltip("Bake mode only: move the mesh so each joint lands on the game rig's joint (adapts proportions).")]
        public bool fitToRig = true;
        public HOScaleBy scaleBy = HOScaleBy.HeadHeight;
        [Min(0.01f)] public float scaleMultiplier = 1f;
        [Tooltip("Also convert MeshRenderers parented to bones (glasses, hats as props) into skinned parts.")]
        public bool includeStaticMeshes = true;
        [Tooltip("Full Body Replacement: generate wrist caps (StumpL/StumpR) shown when a hand is cut off. In game they use the " +
                 "character's own stump material. Replace them with your own meshes in the StumpL/StumpR body parts, or turn this off.")]
        public bool autoStumps = true;
        [Tooltip("Follow Rig: let the model's toe bones copy the game's toes. Off (default) keeps the toes at their rest angle on the foot: " +
                 "the game's two toe bones don't have mirrored axes, so following them can twist one of the model's toes.")]
        public bool followToes = false;
        [Tooltip("Folder for the generated prefab/meshes. Empty = next to the source model.")]
        public string outputFolder = "";
        [Tooltip("Follow Rig: make extra bones of your model copy a game bone, e.g. an unnamed 'Bone003' → eyelid_top.l, " +
                 "a jaw → c_jawbone.x, a tail root → spine_01.x. Eyelids named like eyelid/lid + upper/lower are found automatically. " +
                 "Game face bones: eyelid_top.l/.r, eyelid_bot.l/.r, c_eye.l/.r, c_jawbone.x, c_eyebrow_full.l/.r.")]
        public List<HOBoneLink> extraLinks = new List<HOBoneLink>();
        [Tooltip("Follow Rig: before retargeting, look for model bones the Avatar doesn't map (tongue, jaw, teeth, lips, brows, ears, " +
                 "cheeks, nose, chest jiggle bones…) and add Extra Links to the matching game bones by name. Added links stay in the list.")]
        public bool autoSuggestLinks = true;
    }

    public enum HOJigglePreset { Custom, Soft, Bouncy, Stiff, Floppy }

    /// <summary>A bone (and optionally everything under it) that springs around instead of moving rigidly. Follow Rig skins only.</summary>
    [Serializable]
    public class HOJiggleChain
    {
        [Tooltip("Exact name of a bone in your model: hair root, tail base, ear, breast, skirt panel, …")]
        public string rootBone;
        [Tooltip("Also jiggle every bone under it (tails, hair strands). Bones that follow a game bone are never jiggled.")]
        public bool includeChildren = true;
        public HOJigglePreset preset = HOJigglePreset.Soft;
        [Tooltip("How hard it springs back to its rest shape.")] [Range(0f, 1f)] public float stiffness = 0.35f;
        [Tooltip("How quickly the wobble dies down. Low = bouncy.")] [Range(0f, 1f)] public float damping = 0.25f;
        [Tooltip("How much it droops/swings with gravity.")] [Range(0f, 1f)] public float gravity = 0f;

        public void ApplyPreset()
        {
            switch (preset)
            {
                case HOJigglePreset.Soft:   stiffness = 0.35f; damping = 0.25f; gravity = 0f;   break;
                case HOJigglePreset.Bouncy: stiffness = 0.25f; damping = 0.08f; gravity = 0f;   break;
                case HOJigglePreset.Stiff:  stiffness = 0.75f; damping = 0.40f; gravity = 0f;   break;
                case HOJigglePreset.Floppy: stiffness = 0.10f; damping = 0.20f; gravity = 0.5f; break;
            }
        }
    }

    /// <summary>
    /// Moves something the character holds (the card holders Cards_left / Cards_right, or any other game transform)
    /// relative to where the game puts it, for models with bigger hands, paws or claws. Offsets are in the target's
    /// own axes and units, on top of its rest pose.
    /// </summary>
    [Serializable]
    public class HOHeldOffset
    {
        [Tooltip("Game transform to move. Cards_left / Cards_right hold the player's cards.")]
        public string target = "Cards_left";
        public Vector3 position;
        [Tooltip("Euler angles (degrees), applied in the target's own axes.")]
        public Vector3 rotation;
        [Min(0.01f)] public float scale = 1f;
        [Tooltip("Follow Rig skins: place the holder relative to the MODEL's own hand (edited on the model's A-pose in the Workbench) " +
                 "and keep it there in game, whatever the model's hand size or bone axes. Off = relative to the game's hand (older skins).")]
        public bool followSkinHand = true;
    }

    [Serializable]
    public class HOMaterialVariant
    {
        [Tooltip("Shown in the log and the Workbench preview, e.g. 'Red', 'Winter'.")]
        public string name = "Variant";
        [Tooltip("Materials to replace in this variant. Materials not listed keep the skin's own.")]
        public List<HOMaterialSwap> swaps = new List<HOMaterialSwap>();
    }

    [Serializable]
    public class HOMaterialSwap
    {
        [Tooltip("One of the skin's own materials (as used by its renderers).")]
        public Material from;
        [Tooltip("The material to use instead in this variant.")]
        public Material to;
    }

    [Serializable]
    public class HOBoneLink
    {
        [Tooltip("Exact name of a bone in your model.")] public string sourceBone;
        [Tooltip("Exact name of the game bone to copy, e.g. eyelid_top.l.")] public string gameBone;
    }

    [Serializable]
    public class HOLocalizedText
    {
        [Tooltip("Locale code used by the game, e.g. fr, de, es-ES, pt-BR, ja, zh, ru.")]
        public string localeCode = "fr";
        public string displayName;
        [TextArea(2, 6)] public string description;
    }
}
