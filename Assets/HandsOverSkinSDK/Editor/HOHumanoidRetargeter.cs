using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HandsOverSkinSDK.Editor
{
    /// <summary>
    /// Bakes any Unity Humanoid model onto a HANDS OVER character rig.
    ///
    /// Why bake instead of driving the model at runtime: the game binds skin renderers to its own rig
    /// *by bone name* (CharacterSkinLogic.MapBones). By re-skinning the model to the game's bone names
    /// in the editor, the result is a normal skin: no runtime cost, works in wardrobe/lobby/gameplay/dead
    /// body, and needs nothing extra in the plugin.
    ///
    /// Steps
    ///  1. Instantiate the model and the game rig (exact rest pose from Data/character_rigs.json).
    ///  2. Face the same way, scale to the character's hip height.
    ///  3. Pose the model into the rig's rest pose (Humanoid muscle space via HumanPoseHandler,
    ///     then a per-limb direction pass so every bone lines up exactly).
    ///  4. Bake every SkinnedMeshRenderer (and optionally bone-parented MeshRenderers) in that pose.
    ///  5. Re-weight: each source bone → its Humanoid bone → the game bone (non-humanoid bones such as
    ///     hair/skirt/twist bones collapse onto their nearest mapped ancestor).
    ///  6. Optionally "fit to rig": move vertices with their joints onto the game rig's joints.
    ///  7. Optionally split by bone weights into Head / HandL / HandR / Outfit (full-body replacement).
    ///  8. Write meshes with bind poses for the game rig + a prefab whose skeleton uses the game's bone names.
    /// </summary>
    public static class HOHumanoidRetargeter
    {
        public class Result
        {
            public GameObject Prefab;
            public List<HOBodyPartMapping> Parts = new List<HOBodyPartMapping>();
            public List<HOBodyPart> HiddenParts = new List<HOBodyPart>();
            public List<string> Log = new List<string>();
            /// <summary>Set in Follow Rig mode.</summary>
            public HOFollowRigData FollowRig;
        }

        private enum Region { Outfit, Head, HandL, HandR }

        private class VertexWeights { public Transform[] Bones; public float[] W; }

        private class BakedPiece
        {
            public string Name;
            public Mesh Source;
            public Vector3[] Pos, Nrm;
            public Vector4[] Tan;
            public VertexWeights[] Weights;
            public Material[] Materials;
            public bool FromMeshRenderer;
        }

        // ------------------------------------------------------------------------------ checks
        public static Avatar FindHumanoidAvatar(GameObject model)
        {
            if (model == null) return null;
            var anim = model.GetComponentInChildren<Animator>(true);
            if (anim != null && anim.avatar != null && anim.avatar.isHuman && anim.avatar.isValid) return anim.avatar;
            string path = AssetDatabase.GetAssetPath(model);
            if (string.IsNullOrEmpty(path)) return null;
            return AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault(a => a.isHuman && a.isValid);
        }

        /// <summary>Null when usable, otherwise what to fix.</summary>
        public static string CheckSource(GameObject model)
        {
            if (model == null) return "No Humanoid source model set.";
            if (string.IsNullOrEmpty(AssetDatabase.GetAssetPath(model))) return "The Humanoid source must be a model/prefab asset from the Project window.";
            if (AssetDatabase.GetAssetPath(model).StartsWith(HORigBuilder.RigFolder + "/"))
                return $"'{model.name}' is an SDK reference rig (skeleton only, no meshes). Use your own model as the Humanoid Source " +
                       "and pick the target with the Character field. Reference rigs are for weighting in Blender and for Pose Test previews.";
            if (FindHumanoidAvatar(model) == null)
                return $"'{model.name}' has no Humanoid Avatar. Select the model ▸ Inspector ▸ Rig ▸ Animation Type = Humanoid ▸ Apply (and fix the bone mapping if Unity asks).";
            if (!model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any() && !model.GetComponentsInChildren<MeshFilter>(true).Any())
                return $"'{model.name}' has no meshes.";
            return null;
        }

        // -------------------------------------------------------------------------------- main
        public static Result Retarget(GameObject sourceModel, HOCharacter character, HORetargetSettings s)
        {
            var result = new Result();
            string problem = CheckSource(sourceModel);
            if (problem != null) throw new InvalidOperationException(problem);
            s = s ?? new HORetargetSettings();
            EnsureReadable(sourceModel, result.Log);

            var srcAvatar = FindHumanoidAvatar(sourceModel);
            var tgtAvatar = HORigBuilder.GetOrCreateAvatarAsset(character);

            GameObject src = null, tgt = null, outRoot = null;
            var tempMeshes = new List<Mesh>();
            try
            {
                EditorUtility.DisplayProgressBar("Humanoid retarget", "Preparing rigs…", 0.05f);

                // 1) instances ------------------------------------------------------------------
                src = (GameObject)PrefabUtility.InstantiatePrefab(sourceModel) ?? Object.Instantiate(sourceModel);
                if (PrefabUtility.IsPartOfPrefabInstance(src)) PrefabUtility.UnpackPrefabInstance(src, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                src.hideFlags = HideFlags.HideAndDontSave;
                src.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                src.transform.localScale = Vector3.one;

                tgt = HORigBuilder.BuildSkeleton(character);
                tgt.hideFlags = HideFlags.HideAndDontSave;

                var srcHuman = MapSourceHuman(src, srcAvatar);
                FixMetacarpalFingers(srcHuman, result.Log);
                var tgtByName = tgt.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
                var tgtHuman = HOHumanoidMap.ToRig.Where(kv => tgtByName.ContainsKey(kv.Value)).ToDictionary(kv => kv.Key, kv => tgtByName[kv.Value]);

                foreach (var req in new[] { HumanBodyBones.Hips, HumanBodyBones.Head, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg })
                    if (!srcHuman.ContainsKey(req)) throw new InvalidOperationException($"The source Avatar has no {req} bone.");

                // 2) facing + scale -------------------------------------------------------------
                float yaw = Vector3.SignedAngle(Facing(srcHuman), Facing(tgtHuman), Vector3.up);
                src.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                float scale = s.scaleMultiplier;
                if (s.scaleBy != HOScaleBy.None)
                {
                    float hs = s.scaleBy == HOScaleBy.HipHeight ? HipHeight(srcHuman) : HeadHeight(srcHuman);
                    float ht = s.scaleBy == HOScaleBy.HipHeight ? HipHeight(tgtHuman) : HeadHeight(tgtHuman);
                    if (hs > 1e-4f) scale *= ht / hs;
                }
                src.transform.localScale = Vector3.one * scale;
                result.Log.Add($"Facing correction {yaw:0.#}°, scale ×{scale:0.###}.");

                // 3) pose match -----------------------------------------------------------------
                EditorUtility.DisplayProgressBar("Humanoid retarget", "Matching the game rig's rest pose…", 0.2f);
                if (s.poseMatch == HOPoseMatch.MuscleSpace)
                {
                    // Keep the model's own hands and fingers through muscle posing. The game's reference Avatar has no
                    // fingers, and Unity derives a hand's twist/bend axes from the finger bones, so creature hands
                    // whose claws or palm bones Unity mapped as fingers (Gatomon: one claw as Index Proximal, another
                    // as Middle Intermediate) come out turned ~90°, and odd finger axes can fold joints backwards.
                    // The direction and palm-roll passes below then line hands and fingers up with the game's where
                    // the model has real fingers; otherwise the hand keeps its natural angle to the forearm.
                    var handLocal = new List<(Transform t, Quaternion r)>();
                    // The whole arm keeps its model pose: the arm twists also come from those hand axes. The direction pass
                    // below then swings each segment onto the game's with the smallest rotation, the way you'd lower your
                    // arms from a T-pose, so palms that face down in the model's pose end up facing the body, like the game's.
                    foreach (var lb in new[] { HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder, HumanBodyBones.LeftUpperArm,
                                               HumanBodyBones.RightUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm })
                        if (srcHuman.TryGetValue(lb, out var armBone)) handLocal.Add((armBone, armBone.localRotation));
                    foreach (var hb in new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand })
                        if (srcHuman.TryGetValue(hb, out var hand))
                            foreach (var t in hand.GetComponentsInChildren<Transform>(true))
                                handLocal.Add((t, t.localRotation)); // the hand itself too: see below
                    // Jaw and eyes: the game's reference Avatar has no face bones either, so muscle posing sets them to
                    // Unity's "neutral" (jaw muscle 0) along axes guessed from the model, which drops the jaw open on many
                    // models (Minervamon: mouth hanging open at rest, and so in game). Keep the model's own face pose.
                    // Neck and head: the same goes for the head's "neutral" on creatures (snouts, heads inside a hood or pelt):
                    // posing the game's neck/head muscles tipped Gabumon's head back ~55°. Keep the model's own head angle
                    // relative to its chest; the game's head motion is still applied on top in game.
                    foreach (var nb in new[] { HumanBodyBones.Neck, HumanBodyBones.Head })
                        if (srcHuman.TryGetValue(nb, out var nt)) handLocal.Add((nt, nt.localRotation));
                    foreach (var fb in new[] { HumanBodyBones.Jaw, HumanBodyBones.LeftEye, HumanBodyBones.RightEye })
                        if (srcHuman.TryGetValue(fb, out var face))
                            foreach (var t in face.GetComponentsInChildren<Transform>(true))
                                handLocal.Add((t, t.localRotation));
                    try
                    {
                        using (var th = new HumanPoseHandler(tgtAvatar, tgt.transform))
                        using (var sh = new HumanPoseHandler(srcAvatar, src.transform))
                        {
                            var pose = new HumanPose();
                            th.GetHumanPose(ref pose);
                            sh.SetHumanPose(ref pose);
                        }
                        result.Log.Add("Posed in muscle space (HumanPoseHandler).");
                    }
                    catch (Exception e) { result.Log.Add("Muscle-space posing failed (" + e.Message + "), using bone directions."); }
                    foreach (var (t, r) in handLocal) t.localRotation = r;
                    if (handLocal.Count > 0) result.Log.Add($"Kept the model's own arm, hand, finger, neck, head, jaw and eye angles ({handLocal.Count} bones); arms aligned by direction.");
                }
                // HumanPose carries its own body facing, so re-check facing after posing.
                float yaw2 = Vector3.SignedAngle(Facing(srcHuman), Facing(tgtHuman), Vector3.up);
                if (Mathf.Abs(yaw2) > 0.01f) src.transform.rotation = Quaternion.Euler(0f, yaw2, 0f) * src.transform.rotation;
                if (s.poseMatch != HOPoseMatch.None)
                {
                    LastPalmRollL = LastPalmRollR = 0f;
                    AlignDirections(srcHuman, tgtHuman);
                    if (Mathf.Abs(LastPalmRollL) >= 0.5f || Mathf.Abs(LastPalmRollR) >= 0.5f)
                        result.Log.Add($"Palm roll matched to the game's hands: left {LastPalmRollL:0.#}°, right {LastPalmRollR:0.#}° (twist spread along the forearm).");
                }
                src.transform.position += tgtHuman[HumanBodyBones.Hips].position - srcHuman[HumanBodyBones.Hips].position;

                // 4+5) bake & re-weight --------------------------------------------------------
                EditorUtility.DisplayProgressBar("Humanoid retarget", "Baking meshes…", 0.4f);
                var srcToHuman = srcHuman.ToDictionary(kv => kv.Value, kv => kv.Key);

                // Follow Rig: keep the model's own skeleton as a proxy rig driven by the game bones.
                bool follow = s.rigMode == HORigMode.FollowRig;
                var proxyIndex = new Dictionary<Transform, int>();
                var proxyList = new List<Transform>();
                var proxyGameBone = new Dictionary<Transform, string>(); // nearest mapped game bone (self or ancestor)
                HOFollowRigData followData = null;
                if (follow)
                {
                    var set = new HashSet<Transform>();
                    foreach (var smr in src.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        foreach (var b in smr.bones) if (b != null) set.Add(b);
                        if (smr.rootBone != null) set.Add(smr.rootBone);
                    }
                    foreach (var b in srcHuman.Values) set.Add(b);
                    if (s.includeStaticMeshes)
                        foreach (var mf in src.GetComponentsInChildren<MeshFilter>(true))
                            if (mf.transform.parent != null && mf.transform.parent != src.transform) set.Add(mf.transform.parent);
                    foreach (var b in set.ToList())
                        for (var pp = b.parent; pp != null && pp != src.transform; pp = pp.parent) set.Add(pp);
                    set.Remove(src.transform);

                    proxyList = src.GetComponentsInChildren<Transform>(true).Where(set.Contains).ToList(); // parent-first
                    for (int i = 0; i < proxyList.Count; i++) proxyIndex[proxyList[i]] = i;

                    followData = ScriptableObject.CreateInstance<HOFollowRigData>();
                    followData.character = character;
                    foreach (var b in proxyList)
                    {
                        int parent = -1;
                        for (var pp = b.parent; pp != null && pp != src.transform; pp = pp.parent)
                            if (proxyIndex.TryGetValue(pp, out var pi)) { parent = pi; break; }

                        Vector3 lp; Quaternion lr;
                        if (parent < 0) { lp = b.position; lr = b.rotation; } // game rig "root" sits at the origin
                        else
                        {
                            var pt = proxyList[parent];
                            var inv = Quaternion.Inverse(pt.rotation);
                            lp = inv * (b.position - pt.position);
                            lr = inv * b.rotation;
                        }

                        string gameBone = null;
                        var offset = Quaternion.identity;
                        if (srcToHuman.TryGetValue(b, out var hb) && HOHumanoidMap.ToRig.TryGetValue(hb, out var rn) && tgtByName.TryGetValue(rn, out var gt)
                            && (s.followToes || (hb != HumanBodyBones.LeftToes && hb != HumanBodyBones.RightToes)))
                        {
                            gameBone = rn;
                            offset = Quaternion.Inverse(gt.rotation) * b.rotation;
                        }
                        proxyGameBone[b] = gameBone ?? (parent >= 0 ? proxyGameBone[proxyList[parent]] : "root.x");

                        followData.bones.Add(new HOFollowBone
                        {
                            name = b.name, parent = parent, localPosition = lp, localRotation = lr,
                            gameBone = gameBone, offset = offset,
                        });
                    }
                    foreach (var side in new[] { "Left", "Right" })
                    {
                        var parts = new List<string>();
                        foreach (var f in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
                        {
                            var segs = new[] { "Proximal", "Intermediate", "Distal" }
                                .Select(sg => Enum.TryParse<HumanBodyBones>(side + f + sg, out var hb) && srcHuman.TryGetValue(hb, out var tb) ? tb.name : "-");
                            parts.Add($"{f.ToLower()}={string.Join("/", segs)}");
                        }
                        result.Log.Add($"Humanoid fingers {side}: {string.Join("  ", parts)}");
                    }
                    int fingers = AutoMapFingers(proxyList, followData, srcHuman, tgtByName, proxyGameBone, result.Log);
                    if (fingers > 0) result.Log.Add($"Fingers: {fingers} finger bone(s) the Humanoid Avatar didn't map now follow the game's fingers.");
                    AutoMapEyelids(proxyList, followData, srcHuman, tgtByName, proxyGameBone, result.Log);
                    foreach (var link in s.extraLinks ?? new List<HOBoneLink>())
                    {
                        if (link == null || string.IsNullOrWhiteSpace(link.sourceBone) || string.IsNullOrWhiteSpace(link.gameBone)) continue;
                        var sb = proxyList.FirstOrDefault(x => x.name == link.sourceBone.Trim());
                        if (sb == null) { result.Log.Add($"Extra link: no bone '{link.sourceBone}' in the follow rig (it must be weighted or be a parent of a weighted bone)."); continue; }
                        if (!tgtByName.TryGetValue(link.gameBone.Trim(), out var gb)) { result.Log.Add($"Extra link: the {character} rig has no bone '{link.gameBone}'."); continue; }
                        var fb = followData.bones[proxyIndex[sb]];
                        fb.gameBone = gb.name;
                        fb.offset = Quaternion.Inverse(gb.rotation) * sb.rotation;
                        proxyGameBone[sb] = gb.name;
                        result.Log.Add($"Extra link: {sb.name} → {gb.name}.");
                    }
                    result.Log.Add($"Follow rig: {proxyList.Count} bones ({followData.bones.Count(x => x.gameBone != null)} follow game bones, the rest keep their shape).");
                }

                (Transform tgt, Vector3 delta) ResolveFollow(Transform b)
                {
                    var t = b;
                    while (t != null && !proxyIndex.ContainsKey(t)) t = t.parent;
                    return (t != null ? t : srcHuman[HumanBodyBones.Hips], Vector3.zero);
                }
                var resolveCache = new Dictionary<Transform, (Transform tgt, Vector3 delta)>();
                int collapsed = 0;
                (Transform tgt, Vector3 delta) Resolve(Transform b)
                {
                    if (b == null) b = srcHuman[HumanBodyBones.Hips];
                    if (resolveCache.TryGetValue(b, out var hit)) return hit;
                    var t = b;
                    while (t != null && t != src.transform)
                    {
                        if (srcToHuman.TryGetValue(t, out var hb) && HOHumanoidMap.ToRig.TryGetValue(hb, out var rn) && tgtByName.TryGetValue(rn, out var tt))
                        {
                            if (t != b) collapsed++;
                            return resolveCache[b] = (tt, tt.position - t.position);
                        }
                        t = t.parent;
                    }
                    collapsed++;
                    var hips = tgtHuman[HumanBodyBones.Hips];
                    return resolveCache[b] = (hips, hips.position - srcHuman[HumanBodyBones.Hips].position);
                }

                var pieces = new List<BakedPiece>();
                foreach (var smr in src.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr.sharedMesh == null) continue;
                    var p = follow ? BakeSkinned(smr, ResolveFollow, false, tempMeshes) : BakeSkinned(smr, Resolve, s.fitToRig, tempMeshes);
                    if (p != null) pieces.Add(p);
                }
                if (s.includeStaticMeshes)
                    foreach (var mf in src.GetComponentsInChildren<MeshFilter>(true))
                    {
                        var mr = mf.GetComponent<MeshRenderer>();
                        if (mf.sharedMesh == null || mr == null) continue;
                        pieces.Add(follow ? BakeRigid(mf, mr, ResolveFollow, false) : BakeRigid(mf, mr, Resolve, s.fitToRig));
                    }
                if (pieces.Count == 0) throw new InvalidOperationException("Nothing to bake.");
                if (!follow && collapsed > 0) result.Log.Add($"{collapsed} non-humanoid bone(s) (hair, cloth, twist, …) were merged into their nearest Humanoid parent.");

                // 6+7+8) build output ----------------------------------------------------------
                EditorUtility.DisplayProgressBar("Humanoid retarget", "Writing meshes and prefab…", 0.7f);
                string baseName = $"{sourceModel.name}_HO_{character}";
                outRoot = new GameObject(baseName);
                var skel = HORigBuilder.BuildSkeleton(character);
                skel.transform.GetChild(0).SetParent(outRoot.transform, false); // "root"
                Object.DestroyImmediate(skel);
                var outByName = outRoot.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
                var rootBone = outByName.TryGetValue("root.x", out var rx) ? rx : outRoot.transform;

                var regionSets = new Dictionary<Region, HashSet<Transform>>
                {
                    { Region.Head, Descendants(tgtByName, "head.x") },
                    { Region.HandL, Descendants(tgtByName, "hand.l") },
                    { Region.HandR, Descendants(tgtByName, "hand.r") },
                };
                bool split = s.mode == HORetargetMode.FullBodyReplacement;

                Region RegionOfGameBone(Transform g)
                {
                    foreach (var kv in regionSets) if (kv.Value.Contains(g)) return kv.Key;
                    return Region.Outfit;
                }
                // Weights point at game bones (bake) or at proxy bones (follow).
                Func<Transform, Region> regionOf = follow
                    ? (Func<Transform, Region>)(b => RegionOfGameBone(tgtByName.TryGetValue(proxyGameBone[b], out var g) ? g : null))
                    : RegionOfGameBone;
                Func<Transform, Matrix4x4> bindposeOf = follow
                    ? (Func<Transform, Matrix4x4>)(b => Matrix4x4.TRS(b.position, b.rotation, Vector3.one).inverse)
                    : (b => outByName[b.name].worldToLocalMatrix);
                Func<Transform, Transform> slotBone = follow
                    ? (Func<Transform, Transform>)(b => outByName[proxyGameBone[b]])   // name the game can map; re-pointed to the proxy at runtime
                    : (b => outByName[b.name]);

                var outMeshes = new List<Mesh>();
                var partOf = new Dictionary<string, HOBodyPart>();
                foreach (var piece in pieces)
                {
                    var regions = split ? new[] { Region.Outfit, Region.Head, Region.HandL, Region.HandR } : new[] { Region.Outfit };
                    foreach (var region in regions)
                    {
                        string name = split && region != Region.Outfit ? $"{piece.Name}_{region}" : piece.Name;
                        var mesh = BuildMesh(piece, region, split, regionOf, bindposeOf, name, out var mats, out var boneList);
                        if (mesh == null) continue;
                        HOBodyPart part;
                        if (!split) part = HOSkinAutoMapper.Guess(piece.Name);
                        else part = region == Region.Head ? HOBodyPart.Head : region == Region.HandL ? HOBodyPart.HandL : region == Region.HandR ? HOBodyPart.HandR : HOBodyPart.Outfit;
                        AddOutput(name, mesh, mats, boneList, part);
                    }
                    // wrist caps for the hand-cut mechanic
                    if (split && s.autoStumps)
                        foreach (var hand in new[] { Region.HandL, Region.HandR })
                        {
                            string name = $"{piece.Name}_Stump{(hand == Region.HandL ? "L" : "R")}";
                            var mesh = BuildStumpMesh(piece, hand, regionOf, bindposeOf, name, out var boneList, out int loops);
                            if (mesh == null) continue;
                            AddOutput(name, mesh, new[] { AutoStumpMaterial() }, boneList, hand == Region.HandL ? HOBodyPart.StumpL : HOBodyPart.StumpR);
                            result.Log[result.Log.Count - 1] += $" (wrist cap, {loops} opening(s))";
                        }
                }

                void AddOutput(string name, Mesh mesh, Material[] mats, List<Transform> boneList, HOBodyPart part)
                {
                    outMeshes.Add(mesh);
                    var go = new GameObject(name);
                    go.transform.SetParent(outRoot.transform, false);
                    var smr = go.AddComponent<SkinnedMeshRenderer>();
                    smr.sharedMesh = mesh;
                    smr.bones = boneList.Select(slotBone).ToArray();
                    if (follow) followData.renderers.Add(new HOFollowRenderer { renderer = name, bones = boneList.Select(b => proxyIndex[b]).ToList() });
                    smr.rootBone = rootBone;
                    smr.sharedMaterials = mats;
                    smr.localBounds = BoundsIn(rootBone, mesh.bounds);
                    partOf[name] = part;
                    result.Log.Add($"{name}: {mesh.vertexCount} verts, {mesh.bindposes.Length} bones → {part}");
                }

                var anim = outRoot.AddComponent<Animator>();
                anim.avatar = tgtAvatar;
                anim.applyRootMotion = false;

                // save
                string folder = OutputFolder(sourceModel, s, baseName);
                string meshPath = $"{folder}/{baseName}_meshes.asset";
                if (AssetDatabase.LoadMainAssetAtPath(meshPath) != null) AssetDatabase.DeleteAsset(meshPath);
                AssetDatabase.CreateAsset(outMeshes[0], meshPath);
                for (int i = 1; i < outMeshes.Count; i++) AssetDatabase.AddObjectToAsset(outMeshes[i], meshPath);
                AssetDatabase.SaveAssets();

                if (follow)
                {
                    string rigPath = $"{folder}/{baseName}_followrig.asset";
                    var old = AssetDatabase.LoadAssetAtPath<HOFollowRigData>(rigPath);
                    if (old != null) { EditorUtility.CopySerialized(followData, old); Object.DestroyImmediate(followData); followData = old; EditorUtility.SetDirty(old); }
                    else AssetDatabase.CreateAsset(followData, rigPath);
                    result.FollowRig = followData;
                }

                string prefabPath = $"{folder}/{baseName}.prefab";
                result.Prefab = PrefabUtility.SaveAsPrefabAsset(outRoot, prefabPath);

                // mapping against the saved prefab's renderers
                var saved = result.Prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                foreach (var g in saved.GroupBy(r => partOf.TryGetValue(r.name, out var pp) ? pp : HOBodyPart.Outfit).OrderBy(g => (int)g.Key))
                    result.Parts.Add(new HOBodyPartMapping { part = g.Key, renderers = g.ToList() });

                if (split)
                {
                    result.HiddenParts.Add(HOBodyPart.Hair);
                    foreach (var p in new[] { HOBodyPart.Head, HOBodyPart.HandL, HOBodyPart.HandR, HOBodyPart.Outfit })
                        if (result.Parts.All(x => x.part != p)) result.HiddenParts.Add(p);
                }
                result.Log.Add($"Saved {prefabPath}");
                return result;
            }
            finally
            {
                if (src != null) Object.DestroyImmediate(src);
                if (tgt != null) Object.DestroyImmediate(tgt);
                if (outRoot != null) Object.DestroyImmediate(outRoot);
                foreach (var m in tempMeshes) if (m != null) Object.DestroyImmediate(m);
                EditorUtility.ClearProgressBar();
            }
        }

        /// <summary>Retarget the definition's Humanoid source and wire the result into it.</summary>
        public static Result RetargetInto(HOSkinDefinition def)
        {
            var suggested = new List<string>();
            if (def.retarget.autoSuggestLinks && def.retarget.rigMode == HORigMode.FollowRig)
                HOLinkSuggester.Suggest(def, suggested);
            var r = Retarget(def.humanoidSource, def.character, def.retarget);
            foreach (var l in suggested) r.Log.Insert(0, "Extra link suggested by name: " + l + " (edit or remove it in Retarget Settings → Extra Links).");
            Undo.RecordObject(def, "Humanoid retarget");
            def.skinPrefab = r.Prefab;
            def.followRig = r.FollowRig;
            def.bodyParts = r.Parts;
            def.hiddenDefaultParts = r.HiddenParts.Distinct().ToList();
            def.SyncMaterialRows();
            EditorUtility.SetDirty(def);
            AssetDatabase.SaveAssets();
            foreach (var l in r.Log) Debug.Log("[HOSkinSDK] " + l);
            return r;
        }

        // ---------------------------------------------------------------------------- posing
        private static Dictionary<HumanBodyBones, Transform> MapSourceHuman(GameObject src, Avatar avatar)
        {
            var byName = src.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
            var map = new Dictionary<HumanBodyBones, Transform>();
            foreach (var hb in avatar.humanDescription.human)
                if (HOHumanoidMap.FromHumanName.TryGetValue(hb.humanName, out var b) && byName.TryGetValue(hb.boneName, out var t))
                    map[b] = t;
            return map;
        }

        /// <summary>
        /// Unity's Humanoid auto-mapper often maps the palm (metacarpal) bone as a finger's Proximal on Unreal-style
        /// skeletons (index_metacarpal_l / index_01_l / index_02_l), shifting the whole finger by one joint. The game
        /// then bends the palm instead of the knuckle and the fingertip never moves. Detect that (by name, or by a
        /// long first segment with a spare bone after Distal) and shift the finger back onto its real joints.
        /// </summary>
        private static void FixMetacarpalFingers(Dictionary<HumanBodyBones, Transform> h, List<string> log)
        {
            foreach (var side in new[] { "Left", "Right" })
            foreach (var finger in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
            {
                if (!Enum.TryParse(side + finger + "Proximal", out HumanBodyBones bp) ||
                    !Enum.TryParse(side + finger + "Intermediate", out HumanBodyBones bi) ||
                    !Enum.TryParse(side + finger + "Distal", out HumanBodyBones bd)) continue;
                if (!h.TryGetValue(bp, out var p) || !h.TryGetValue(bi, out var i)) continue;
                h.TryGetValue(bd, out var d);

                string n = p.name.ToLowerInvariant();
                bool byName = n.Contains("metacarpal") || n.Contains("_meta") || n.StartsWith("meta");
                Transform next = d != null && d.childCount > 0
                    ? d.Cast<Transform>().OrderByDescending(c => c.GetComponentsInChildren<Transform>(true).Length).First()
                    : null;
                bool byShape = false;
                if (!byName && d != null && next != null && finger != "Thumb")
                {
                    float first = Vector3.Distance(p.position, i.position);
                    float second = Vector3.Distance(i.position, d.position);
                    byShape = second > 1e-5f && first > 1.6f * second;
                }
                if (!byName && !byShape) continue;
                if (d == null) continue; // nothing to shift onto

                h[bp] = i;
                h[bi] = d;
                if (next != null) h[bd] = next; else h.Remove(bd);
                log.Add($"Fixed {side} {finger}: Unity mapped the palm bone '{p.name}' as the first joint; finger shifted to {i.name}/{d.name}/{(next != null ? next.name : "-")}.");
            }
        }

        private static Vector3 Facing(Dictionary<HumanBodyBones, Transform> h)
        {
            var right = h[HumanBodyBones.RightUpperLeg].position - h[HumanBodyBones.LeftUpperLeg].position;
            var f = Vector3.Cross(right, Vector3.up);
            f.y = 0;
            return f.sqrMagnitude > 1e-8f ? f.normalized : Vector3.forward;
        }

        private static float HeadHeight(Dictionary<HumanBodyBones, Transform> h) =>
            h[HumanBodyBones.Head].position.y - 0.5f * (h[HumanBodyBones.LeftFoot].position.y + h[HumanBodyBones.RightFoot].position.y);

        private static float HipHeight(Dictionary<HumanBodyBones, Transform> h) =>
            h[HumanBodyBones.Hips].position.y - 0.5f * (h[HumanBodyBones.LeftFoot].position.y + h[HumanBodyBones.RightFoot].position.y);

        private static void AlignDirections(Dictionary<HumanBodyBones, Transform> src, Dictionary<HumanBodyBones, Transform> tgt)
        {
            foreach (var (bone, child) in HOHumanoidMap.DirectionChain)
            {
                var b = bone;
                if (b == HumanBodyBones.Chest && !src.ContainsKey(b)) continue;
                // the neck is often a stub on creatures (Gabumon: 3 cm), so lining it up with the game's tips the whole head
                if (b == HumanBodyBones.Neck) continue;
                if (!src.TryGetValue(b, out var sb) || !tgt.TryGetValue(b, out var tb)) continue;
                var c = child;
                if (!src.TryGetValue(c, out var sc) || !tgt.TryGetValue(c, out var tc)) continue;
                var sd = sc.position - sb.position;
                var td = tc.position - tb.position;
                if (sd.sqrMagnitude < 1e-10f || td.sqrMagnitude < 1e-10f) continue;
                sb.rotation = Quaternion.FromToRotation(sd, td) * sb.rotation;
                if (b == HumanBodyBones.LeftHand) MatchPalmRoll(src, tgt, true);
                else if (b == HumanBodyBones.RightHand) MatchPalmRoll(src, tgt, false);
            }
        }

        /// <summary>
        /// Lining up the hand's direction leaves its roll (palm facing) as muscle posing left it, which on many models is
        /// way off (Unreal palms-down vs the game's palms-in: ~97°). Fingers are then aligned one by one and come out of a
        /// palm turned the wrong way, so every curl twists the knuckles. Roll the hand about its own axis until the palm
        /// faces like the game's, and spread the same twist along the forearm's twist bones so the wrist doesn't wring.
        /// </summary>
        public static float LastPalmRollL, LastPalmRollR;
        private static void MatchPalmRoll(Dictionary<HumanBodyBones, Transform> src, Dictionary<HumanBodyBones, Transform> tgt, bool left)
        {
            HumanBodyBones H(string n) => (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), (left ? "Left" : "Right") + n);
            Vector3? Normal(Dictionary<HumanBodyBones, Transform> h)
            {
                if (!h.TryGetValue(H("Hand"), out var hand) || !h.TryGetValue(H("MiddleProximal"), out var mid)) return null;
                Transform a = null, b = null;
                foreach (var n in new[] { "IndexProximal", "MiddleProximal" }) if (a == null && h.TryGetValue(H(n), out var t)) a = t;
                foreach (var n in new[] { "LittleProximal", "RingProximal" }) if (b == null && h.TryGetValue(H(n), out var t)) b = t;
                if (a == null || b == null || a == b) return null;
                var nrm = Vector3.Cross(a.position - b.position, mid.position - hand.position);
                return nrm.sqrMagnitude > 1e-12f ? nrm.normalized : (Vector3?)null;
            }
            var sn = Normal(src); var tn = Normal(tgt);
            if (sn == null || tn == null) return;
            var sHand = src[H("Hand")];
            var axis = (src[H("MiddleProximal")].position - sHand.position).normalized;
            float angle = Vector3.SignedAngle(Vector3.ProjectOnPlane(sn.Value, axis), Vector3.ProjectOnPlane(tn.Value, axis), axis);
            if (left) LastPalmRollL = angle; else LastPalmRollR = angle;
            if (Mathf.Abs(angle) < 0.5f) return;

            sHand.rotation = Quaternion.AngleAxis(angle, axis) * sHand.rotation;

            // Forearm twist bones (children of the lower arm that aren't the hand): roll by how far along the forearm they sit.
            if (!src.TryGetValue(H("LowerArm"), out var lower)) return;
            var fa = sHand.position - lower.position;
            float len = fa.magnitude;
            if (len < 1e-6f) return;
            var faDir = fa / len;
            var twist = lower.GetComponentsInChildren<Transform>(true)
                .Where(t => t != lower && t != sHand && !t.IsChildOf(sHand)).ToList(); // parent-first
            var orig = twist.ToDictionary(t => t, t => t.rotation);
            foreach (var t in twist)
            {
                float k = Mathf.Clamp01(Vector3.Dot(t.position - lower.position, faDir) / len);
                t.rotation = Quaternion.AngleAxis(angle * k, faDir) * orig[t];
            }
        }


        /// <summary>
        /// The game blinks and emotes with keyframed eyelid bones (Auto-Rig Pro eyelid_top/eyelid_bot.l/.r, which pivot
        /// on the eye centre). They aren't Humanoid bones, so a model's own eyelid bones would stay frozen. Find them by
        /// name under the head (eyelid / lid / blink + upper/lower), pick the side from their position, and make the
        /// topmost bone of each group follow the matching game eyelid. Children ride along.
        /// </summary>
        private static void AutoMapEyelids(List<Transform> proxies, HOFollowRigData data, Dictionary<HumanBodyBones, Transform> srcHuman,
            Dictionary<string, Transform> tgtByName, Dictionary<Transform, string> proxyGameBone, List<string> log)
        {
            if (!srcHuman.TryGetValue(HumanBodyBones.Head, out var sHead)) return;
            if (!tgtByName.TryGetValue("eyelid_top.l", out var gTopL) || !tgtByName.TryGetValue("eyelid_top.r", out var gTopR)) return;
            var index = new Dictionary<Transform, int>();
            for (int i = 0; i < proxies.Count; i++) index[proxies[i]] = i;

            var splitter = new System.Text.RegularExpressions.Regex(@"[^A-Za-z0-9]+|(?<=[a-z])(?=[A-Z])|(?<=[A-Za-z])(?=[0-9])");
            List<string> Tok(string n) => splitter.Split(n).Where(s => s.Length > 0).Select(s => s.ToLowerInvariant()).ToList();
            bool HasAny(List<string> tk, params string[] w) => w.Any(tk.Contains);

            // lateral axis from the game's eyes (character's left = .l)
            var lateral = (gTopL.position - gTopR.position).normalized;
            var headPos = sHead.position;

            var candidates = new List<(Transform b, bool top, bool left)>();
            foreach (var b in proxies)
            {
                if (b == sHead || !b.IsChildOf(sHead)) continue;
                var fb = data.bones[index[b]];
                if (!string.IsNullOrEmpty(fb.gameBone)) continue;
                var tk = Tok(b.name);
                string joined = string.Concat(tk);
                bool lid = joined.Contains("eyelid") || HasAny(tk, "lid", "lids", "blink", "palpebra");
                if (!lid) continue;
                bool top = HasAny(tk, "top", "upper", "up", "upr", "t", "u", "hi", "high");
                bool bot = HasAny(tk, "bot", "bottom", "lower", "low", "lwr", "b", "lo", "down", "dn", "d");
                if (top == bot) { log.Add($"Eyelids: '{b.name}' doesn't say upper or lower in its name, skipped."); continue; }
                bool left = Vector3.Dot(b.position - headPos, lateral) > 0f;
                if (HasAny(tk, "l", "left", "lft") && !HasAny(tk, "r", "right", "rgt")) left = true;
                else if (HasAny(tk, "r", "right", "rgt") && !HasAny(tk, "l", "left", "lft")) left = false;
                candidates.Add((b, top, left));
            }
            if (candidates.Count == 0) return;

            var set = new HashSet<Transform>(candidates.Select(c => c.b));
            int mapped = 0;
            var summary = new List<string>();
            foreach (var c in candidates)
            {
                // only the topmost lid bone of a chain; its children follow it
                bool nested = false;
                for (var pp = c.b.parent; pp != null && pp != sHead; pp = pp.parent) if (set.Contains(pp)) { nested = true; break; }
                if (nested) continue;
                string g = $"eyelid_{(c.top ? "top" : "bot")}.{(c.left ? "l" : "r")}";
                if (!tgtByName.TryGetValue(g, out var gt)) continue;
                var fb = data.bones[index[c.b]];
                fb.gameBone = g;
                fb.offset = Quaternion.Inverse(gt.rotation) * c.b.rotation;
                proxyGameBone[c.b] = g;
                mapped++;
                summary.Add($"{c.b.name}→{g}");
            }
            if (mapped > 0) log.Add($"Eyelids: {mapped} bone(s) follow the game's eyelids (blinking/expressions): {string.Join(", ", summary)}.");
        }

        /// <summary>
        /// Unity's Humanoid setup often leaves fingers unmapped (gloves, mittens, simplified hands). Unmapped
        /// finger bones would stay frozen while the hand moves. Match each leftover finger chain under a hand
        /// to the game finger (thumb/index/middle/ring/pinky) that points the same way out of the hand in the
        /// aligned rest pose, then follow it bone by bone. Also continues partially mapped fingers
        /// (e.g. only Proximal mapped) down the chain.
        /// </summary>
        private static int AutoMapFingers(List<Transform> proxies, HOFollowRigData data, Dictionary<HumanBodyBones, Transform> srcHuman,
            Dictionary<string, Transform> tgtByName, Dictionary<Transform, string> proxyGameBone, List<string> log)
        {
            var index = new Dictionary<Transform, int>();
            for (int i = 0; i < proxies.Count; i++) index[proxies[i]] = i;
            string[] names = { "thumb", "index", "middle", "ring", "pinky" };
            int mapped = 0;

            void Map(Transform b, Transform game)
            {
                var fb = data.bones[index[b]];
                fb.gameBone = game.name;
                fb.offset = Quaternion.Inverse(game.rotation) * b.rotation;
                proxyGameBone[b] = game.name;
                mapped++;
            }

            foreach (var (side, handBone) in new[] { ("l", HumanBodyBones.LeftHand), ("r", HumanBodyBones.RightHand) })
            {
                if (!srcHuman.TryGetValue(handBone, out var sHand) || !tgtByName.TryGetValue("hand." + side, out var tHand)) continue;

                var gameChains = new Dictionary<string, List<Transform>>();
                foreach (var n in names)
                {
                    var chain = new List<Transform>();
                    for (int k = 1; k <= 3; k++) if (tgtByName.TryGetValue($"c_{n}{k}.{side}", out var gt)) chain.Add(gt);
                    if (chain.Count > 0) gameChains[n] = chain;
                }
                if (gameChains.Count == 0) continue;

                // 1) continue partially mapped fingers down their chain
                foreach (var b in proxies)
                {
                    if (data.bones[index[b]].gameBone != null || b.parent == null || !index.TryGetValue(b.parent, out var pi)) continue;
                    string pg = data.bones[pi].gameBone;
                    if (string.IsNullOrEmpty(pg) || !pg.StartsWith("c_") || !pg.EndsWith("." + side)) continue;
                    foreach (var kv in gameChains)
                    {
                        int at = kv.Value.FindIndex(x => x.name == pg);
                        if (at >= 0 && at + 1 < kv.Value.Count) { Map(b, kv.Value[at + 1]); break; }
                    }
                }

                // 2) whole unmapped chains directly under the hand
                var taken = new HashSet<string>(gameChains.Where(kv => kv.Value.Any(g => data.bones.Any(fb => fb.gameBone == g.name))).Select(kv => kv.Key));
                var srcChains = new List<List<Transform>>();
                foreach (var b in proxies)
                {
                    if (b.parent != sHand || data.bones[index[b]].gameBone != null) continue;
                    var chain = new List<Transform> { b };
                    var cur = b;
                    while (true)
                    {
                        var next = proxies.Where(x => x.parent == cur && data.bones[index[x]].gameBone == null)
                                          .OrderByDescending(x => x.GetComponentsInChildren<Transform>(true).Length).FirstOrDefault();
                        if (next == null) break;
                        chain.Add(next); cur = next;
                    }
                    srcChains.Add(chain);
                }
                if (srcChains.Count == 0) continue;

                Vector3 Dir(IEnumerable<Transform> c, Transform hand)
                {
                    var avg = Vector3.zero; int n = 0;
                    foreach (var x in c) { avg += x.position; n++; }
                    var d = avg / Mathf.Max(1, n) - hand.position;
                    return d.sqrMagnitude > 1e-10f ? d.normalized : Vector3.zero;
                }

                // Thumb = the chain pointing most differently from the others; the rest are matched by their
                // order across the palm (index → pinky). Direction alone confuses index/middle/ring.
                var freeGame = gameChains.Keys.Where(k => !taken.Contains(k)).ToList();
                var remaining = new List<List<Transform>>(srcChains);
                if (freeGame.Contains("thumb") && remaining.Count >= 2)
                {
                    List<Transform> thumb = null; float worst = float.MaxValue;
                    foreach (var c in remaining)
                    {
                        var d = Dir(c, sHand);
                        float avg = remaining.Where(o => o != c).Average(o => Vector3.Dot(d, Dir(o, sHand)));
                        if (avg < worst) { worst = avg; thumb = c; }
                    }
                    if (thumb != null && worst < 0.85f)
                    {
                        MapChain(thumb, "thumb");
                        remaining.Remove(thumb);
                        freeGame.Remove("thumb");
                    }
                }
                var fingerOrder = new[] { "index", "middle", "ring", "pinky" }.Where(freeGame.Contains).ToList();
                if (remaining.Count > 0 && fingerOrder.Count > 0)
                {
                    // across-the-palm axis from the game hand (index base → pinky base)
                    Vector3 across = Vector3.zero;
                    if (gameChains.TryGetValue("index", out var gi) && gameChains.TryGetValue("pinky", out var gp))
                        across = (gp[0].position - gi[0].position).normalized;
                    if (across == Vector3.zero) across = tHand.right;
                    float Proj(List<Transform> c, Transform hand) => Vector3.Dot(c[0].position - hand.position, across);

                    var srcSorted = remaining.OrderBy(c => Proj(c, sHand)).ToList();
                    // spread the source chains over the free game fingers in order
                    for (int k = 0; k < srcSorted.Count; k++)
                    {
                        int gIdx = srcSorted.Count == 1 ? fingerOrder.IndexOf("middle") >= 0 ? fingerOrder.IndexOf("middle") : 0
                                 : Mathf.RoundToInt(k * (fingerOrder.Count - 1) / (float)(srcSorted.Count - 1));
                        MapChain(srcSorted[k], fingerOrder[Mathf.Clamp(gIdx, 0, fingerOrder.Count - 1)]);
                    }
                }

                void MapChain(List<Transform> sc, string g)
                {
                    var gc = gameChains[g];
                    int skip = Math.Max(0, sc.Count - gc.Count); // extra (metacarpal) bones stay with the hand
                    for (int k = skip; k < sc.Count; k++) Map(sc[k], gc[Math.Min(k - skip, gc.Count - 1)]);
                    taken.Add(g);
                    log.Add($"  {side.ToUpper()} hand (auto): '{sc[0].name}' chain ({sc.Count} bones) → {g}");
                }
            }
            return mapped;
        }

        // ---------------------------------------------------------------------------- baking
        /// <summary>
        /// Skin the source mesh in its current (posed + scaled) state, in world space, by hand:
        ///   v' = Σ wᵢ · (boneᵢ.localToWorld · bindposeᵢ) · v
        /// SkinnedMeshRenderer.BakeMesh is not used because it ignores scale that sits on an ancestor of the
        /// renderer (the retarget scale is applied to the model root), which left the mesh at its original
        /// size while the bones were scaled; limbs then stretched as soon as they rotated.
        /// </summary>
        private static BakedPiece BakeSkinned(SkinnedMeshRenderer smr, Func<Transform, (Transform tgt, Vector3 delta)> resolve, bool fit, List<Mesh> temps)
        {
            var mesh = smr.sharedMesh;
            var srcV = mesh.vertices;
            var srcN = mesh.normals;
            var srcT = mesh.tangents;
            int count = srcV.Length;

            // current blendshape weights, applied before skinning
            if (mesh.blendShapeCount > 0)
            {
                var dv = new Vector3[count]; var dn = new Vector3[count]; var dt = new Vector3[count];
                for (int s = 0; s < mesh.blendShapeCount; s++)
                {
                    float w = smr.GetBlendShapeWeight(s);
                    if (Mathf.Abs(w) < 1e-4f) continue;
                    int last = mesh.GetBlendShapeFrameCount(s) - 1;
                    if (last < 0) continue;
                    float fw = mesh.GetBlendShapeFrameWeight(s, last);
                    float k = Mathf.Abs(fw) > 1e-4f ? w / fw : 0f;
                    mesh.GetBlendShapeFrameVertices(s, last, dv, dn, dt);
                    for (int i = 0; i < count; i++)
                    {
                        srcV[i] += dv[i] * k;
                        if (srcN.Length == count) srcN[i] += dn[i] * k;
                        if (srcT.Length == count) { var tt = srcT[i]; srcT[i] = new Vector4(tt.x + dt[i].x * k, tt.y + dt[i].y * k, tt.z + dt[i].z * k, tt.w); }
                    }
                }
            }

            var piece = new BakedPiece
            {
                Name = smr.name, Source = mesh, Materials = smr.sharedMaterials,
                Pos = new Vector3[count], Nrm = new Vector3[count], Tan = new Vector4[count], Weights = new VertexWeights[count],
            };

            var bones = smr.bones;
            var bind = mesh.bindposes;
            var skin = new Matrix4x4[bones.Length];
            for (int b = 0; b < bones.Length; b++)
                skin[b] = bones[b] != null && b < bind.Length ? bones[b].localToWorldMatrix * bind[b] : smr.transform.localToWorldMatrix;

            var bpv = mesh.GetBonesPerVertex();
            var bw = mesh.GetAllBoneWeights();
            bool hasWeights = bpv.Length == count && bones.Length > 0;
            var rigidMatrix = smr.transform.localToWorldMatrix;
            var rigid = resolve(smr.rootBone != null ? smr.rootBone : smr.transform.parent);

            int cursor = 0;
            for (int i = 0; i < count; i++)
            {
                var acc = new Dictionary<Transform, float>();
                Vector3 delta = Vector3.zero, pos = Vector3.zero, nrm = Vector3.zero, tan = Vector3.zero;
                float total = 0f;
                if (hasWeights)
                {
                    int k = bpv[i];
                    for (int j = 0; j < k; j++)
                    {
                        var w = bw[cursor + j];
                        if (w.weight <= 0f || w.boneIndex >= bones.Length || bones[w.boneIndex] == null) continue;
                        var m = skin[w.boneIndex];
                        pos += m.MultiplyPoint3x4(srcV[i]) * w.weight;
                        if (srcN.Length == count) nrm += m.MultiplyVector(srcN[i]) * w.weight;
                        if (srcT.Length == count) tan += m.MultiplyVector(srcT[i]) * w.weight;

                        var r = resolve(bones[w.boneIndex]);
                        acc[r.tgt] = (acc.TryGetValue(r.tgt, out var e) ? e : 0f) + w.weight;
                        delta += r.delta * w.weight;
                        total += w.weight;
                    }
                    cursor += k;
                }
                if (total <= 0f)
                {
                    pos = rigidMatrix.MultiplyPoint3x4(srcV[i]);
                    if (srcN.Length == count) nrm = rigidMatrix.MultiplyVector(srcN[i]);
                    if (srcT.Length == count) tan = rigidMatrix.MultiplyVector(srcT[i]);
                    acc.Clear(); acc[rigid.tgt] = 1f; delta = rigid.delta;
                }
                else { pos /= total; delta /= total; }

                piece.Pos[i] = fit ? pos + delta : pos;
                piece.Nrm[i] = nrm.sqrMagnitude > 1e-12f ? nrm.normalized : Vector3.up;
                if (srcT.Length == count)
                {
                    var tn = tan.sqrMagnitude > 1e-12f ? tan.normalized : Vector3.right;
                    piece.Tan[i] = new Vector4(tn.x, tn.y, tn.z, srcT[i].w);
                }
                piece.Weights[i] = Normalize(acc);
            }
            return piece;
        }

        private static BakedPiece BakeRigid(MeshFilter mf, MeshRenderer mr, Func<Transform, (Transform tgt, Vector3 delta)> resolve, bool fit)
        {
            var mesh = mf.sharedMesh;
            var m = mf.transform.localToWorldMatrix;
            var r = resolve(mf.transform.parent);
            var v = mesh.vertices; var n = mesh.normals; var t = mesh.tangents;
            int count = v.Length;
            var piece = new BakedPiece
            {
                Name = mf.name, Source = mesh, Materials = mr.sharedMaterials, FromMeshRenderer = true,
                Pos = new Vector3[count], Nrm = new Vector3[count], Tan = new Vector4[count], Weights = new VertexWeights[count],
            };
            var w = new VertexWeights { Bones = new[] { r.tgt }, W = new[] { 1f } };
            for (int i = 0; i < count; i++)
            {
                var p = m.MultiplyPoint3x4(v[i]);
                piece.Pos[i] = fit ? p + r.delta : p;
                piece.Nrm[i] = n.Length == count ? m.MultiplyVector(n[i]).normalized : Vector3.up;
                if (t.Length == count) { var tw = m.MultiplyVector(t[i]).normalized; piece.Tan[i] = new Vector4(tw.x, tw.y, tw.z, t[i].w); }
                piece.Weights[i] = w;
            }
            return piece;
        }

        private static VertexWeights Normalize(Dictionary<Transform, float> acc)
        {
            var top = acc.OrderByDescending(kv => kv.Value).Take(4).ToArray();
            float sum = top.Sum(kv => kv.Value);
            if (sum <= 0f) sum = 1f;
            return new VertexWeights { Bones = top.Select(kv => kv.Key).ToArray(), W = top.Select(kv => kv.Value / sum).ToArray() };
        }

        // -------------------------------------------------------------------------- mesh out
        private static Mesh BuildMesh(BakedPiece p, Region region, bool split, Func<Transform, Region> regionOf,
            Func<Transform, Matrix4x4> bindposeOf, string name, out Material[] mats, out List<Transform> boneList)
        {
            mats = null;
            boneList = null;
            var src = p.Source;
            int vCount = p.Pos.Length;

            Region RegionOf(int vi) => regionOf(p.Weights[vi].Bones[0]);
            Region[] vRegion = split ? Enumerable.Range(0, vCount).Select(RegionOf).ToArray() : null;

            var remap = new Dictionary<int, int>();
            var subTris = new List<List<int>>();
            var subMats = new List<Material>();
            for (int sm = 0; sm < src.subMeshCount; sm++)
            {
                var topo = src.GetTopology(sm);
                var idx = src.GetIndices(sm);
                var keep = new List<int>();
                if (topo == MeshTopology.Triangles)
                {
                    for (int i = 0; i + 2 < idx.Length; i += 3)
                    {
                        if (split && TriRegion(vRegion, idx[i], idx[i + 1], idx[i + 2]) != region) continue;
                        keep.Add(idx[i]); keep.Add(idx[i + 1]); keep.Add(idx[i + 2]);
                    }
                }
                else if (!split || region == Region.Outfit) keep.AddRange(idx);
                if (keep.Count == 0) continue;
                for (int i = 0; i < keep.Count; i++)
                {
                    if (!remap.TryGetValue(keep[i], out var ni)) { ni = remap.Count; remap[keep[i]] = ni; }
                    keep[i] = ni;
                }
                subTris.Add(keep);
                subMats.Add(p.Materials != null && sm < p.Materials.Length ? p.Materials[sm] : null);
            }
            if (remap.Count == 0) return null;

            var order = new int[remap.Count];
            foreach (var kv in remap) order[kv.Value] = kv.Key;

            var mesh = new Mesh { name = name, indexFormat = order.Length > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            mesh.SetVertices(order.Select(i => p.Pos[i]).ToList());
            mesh.SetNormals(order.Select(i => p.Nrm[i]).ToList());
            if (src.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Tangent))
                mesh.SetTangents(order.Select(i => p.Tan[i]).ToList());
            for (int ch = 0; ch < 8; ch++)
            {
                if (!src.HasVertexAttribute((UnityEngine.Rendering.VertexAttribute)((int)UnityEngine.Rendering.VertexAttribute.TexCoord0 + ch))) continue;
                var uv = new List<Vector4>();
                src.GetUVs(ch, uv);
                if (uv.Count == vCount) mesh.SetUVs(ch, order.Select(i => uv[i]).ToList());
            }
            if (src.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Color))
            {
                var col = src.colors32;
                if (col.Length == vCount) mesh.SetColors(order.Select(i => col[i]).ToList());
            }
            mesh.subMeshCount = subTris.Count;
            for (int i = 0; i < subTris.Count; i++) mesh.SetTriangles(subTris[i], i, false);

            // bones + bind poses for the game rig (output skeleton sits at the origin, renderers at identity)
            boneList = new List<Transform>();
            var boneIndex = new Dictionary<Transform, int>();
            var perVertex = new byte[order.Length];
            var all = new List<BoneWeight1>();
            for (int v = 0; v < order.Length; v++)
            {
                var w = p.Weights[order[v]];
                var entries = new List<BoneWeight1>();
                for (int k = 0; k < w.Bones.Length; k++)
                {
                    var b = w.Bones[k];
                    if (!boneIndex.TryGetValue(b, out var bi)) { bi = boneList.Count; boneList.Add(b); boneIndex[b] = bi; }
                    entries.Add(new BoneWeight1 { boneIndex = bi, weight = w.W[k] });
                }
                perVertex[v] = (byte)entries.Count;
                all.AddRange(entries); // already sorted by descending weight
            }
            mesh.bindposes = boneList.Select(bindposeOf).ToArray();
            using (var nb = new NativeArray<byte>(perVertex, Allocator.Temp))
            using (var nw = new NativeArray<BoneWeight1>(all.ToArray(), Allocator.Temp))
                mesh.SetBoneWeights(nb, nw);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(false);

            mats = subMats.ToArray();
            return mesh;
        }


        public const string AutoStumpMaterialName = "HO_AutoStump";

        /// <summary>Placeholder material of generated wrist caps; the plugin swaps in the character's own stump material.</summary>
        public static Material AutoStumpMaterial()
        {
            string folder = HOSDKSettings.SdkRoot + "/Materials";
            string path = $"{folder}/{AutoStumpMaterialName}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(HOSDKSettings.SdkRoot, "Materials");
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            mat = new Material(shader) { name = AutoStumpMaterialName };
            var red = new Color(0.45f, 0.05f, 0.05f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", red);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", red);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.6f);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        /// <summary>
        /// Cap the opening the hand region leaves in the rest of the mesh (the wrist/sleeve edge): find the edges shared by
        /// hand triangles and non-hand triangles (vertices welded by position so UV seams don't break the loop), chain them
        /// into loops and fan-fill each loop, facing where the hand was. Rim vertices keep the body's skin weights, so the
        /// cap stays glued to the sleeve; the centre gets the rim's averaged weights.
        /// </summary>
        private static Mesh BuildStumpMesh(BakedPiece p, Region hand, Func<Transform, Region> regionOf,
            Func<Transform, Matrix4x4> bindposeOf, string name, out List<Transform> boneList, out int loopCount)
        {
            boneList = null; loopCount = 0;
            var src = p.Source;
            int vc = p.Pos.Length;
            var vRegion = new Region[vc];
            for (int v = 0; v < vc; v++) vRegion[v] = regionOf(p.Weights[v].Bones[0]);

            // weld by position (0.1 mm)
            var weld = new int[vc];
            var keyToId = new Dictionary<Vector3Int, int>();
            var rep = new List<int>();
            for (int v = 0; v < vc; v++)
            {
                var q = p.Pos[v] * 10000f;
                var k = new Vector3Int(Mathf.RoundToInt(q.x), Mathf.RoundToInt(q.y), Mathf.RoundToInt(q.z));
                if (!keyToId.TryGetValue(k, out var id)) { id = rep.Count; keyToId[k] = id; rep.Add(v); }
                weld[v] = id;
            }

            var handEdges = new HashSet<(int, int)>();
            var otherEdges = new HashSet<(int, int)>();
            Vector3 handSum = Vector3.zero; int handN = 0;
            for (int sm = 0; sm < src.subMeshCount; sm++)
            {
                if (src.GetTopology(sm) != MeshTopology.Triangles) continue;
                var idx = src.GetIndices(sm);
                for (int i = 0; i + 2 < idx.Length; i += 3)
                {
                    var r = TriRegion(vRegion, idx[i], idx[i + 1], idx[i + 2]);
                    var set = r == hand ? handEdges : otherEdges;
                    if (r == hand) { handSum += p.Pos[idx[i]]; handN++; }
                    for (int e = 0; e < 3; e++)
                    {
                        int a = weld[idx[i + e]], b = weld[idx[i + (e + 1) % 3]];
                        if (a == b) continue;
                        set.Add(a < b ? (a, b) : (b, a));
                    }
                }
            }
            if (handN == 0) return null;
            var boundary = handEdges.Where(otherEdges.Contains).ToList();
            if (boundary.Count < 3) return null;
            Vector3 handCentre = handSum / handN;

            // chain into loops
            var adj = new Dictionary<int, List<int>>();
            foreach (var (a, b) in boundary)
            {
                if (!adj.TryGetValue(a, out var la)) adj[a] = la = new List<int>();
                if (!adj.TryGetValue(b, out var lb)) adj[b] = lb = new List<int>();
                la.Add(b); lb.Add(a);
            }
            var usedEdges = new HashSet<(int, int)>();
            var loops = new List<List<int>>();
            foreach (var (a0, b0) in boundary)
            {
                if (usedEdges.Contains((a0, b0))) continue;
                var loop = new List<int> { a0 };
                int prev = a0, cur = b0;
                usedEdges.Add((a0, b0));
                for (int guard = 0; guard < 100000 && cur != a0; guard++)
                {
                    loop.Add(cur);
                    int next = -1;
                    foreach (var n in adj[cur])
                    {
                        var key = cur < n ? (cur, n) : (n, cur);
                        if (n == prev || usedEdges.Contains(key)) continue;
                        next = n; usedEdges.Add(key); break;
                    }
                    if (next < 0) break;
                    prev = cur; cur = next;
                }
                if (loop.Count >= 3) loops.Add(loop);
            }
            if (loops.Count == 0) return null;
            loopCount = loops.Count;

            // build: per loop rim vertices + centre, fan triangles facing the hand side
            var pos = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>();
            var wts = new List<VertexWeights>(); var tris = new List<int>();
            foreach (var loop in loops)
            {
                var rim = loop.Select(id => rep[id]).ToList();
                Vector3 c = Vector3.zero; foreach (var v in rim) c += p.Pos[v]; c /= rim.Count;
                Vector3 outward = handCentre - c;
                // fit the loop's plane normal (Newell) and point it toward the hand
                Vector3 pn = Vector3.zero;
                for (int i = 0; i < rim.Count; i++) { var a = p.Pos[rim[i]] - c; var b = p.Pos[rim[(i + 1) % rim.Count]] - c; pn += Vector3.Cross(a, b); }
                if (pn.sqrMagnitude < 1e-12f) pn = outward;
                pn.Normalize();
                if (Vector3.Dot(pn, outward) < 0f) { pn = -pn; rim.Reverse(); }   // fan (c, a, b) now faces +pn

                var ax = Vector3.Cross(pn, Mathf.Abs(pn.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                var ay = Vector3.Cross(pn, ax);
                float rad = rim.Max(v => (p.Pos[v] - c).magnitude);
                if (rad < 1e-6f) rad = 1f;

                var acc = new Dictionary<Transform, float>();
                foreach (var v in rim) for (int k = 0; k < p.Weights[v].Bones.Length; k++)
                    { var b = p.Weights[v].Bones[k]; acc[b] = (acc.TryGetValue(b, out var x) ? x : 0f) + p.Weights[v].W[k]; }

                int ci = pos.Count;
                pos.Add(c); nrm.Add(pn); uv.Add(new Vector2(0.5f, 0.5f)); wts.Add(Normalize(acc));
                int first = pos.Count;
                foreach (var v in rim)
                {
                    var d = p.Pos[v] - c;
                    pos.Add(p.Pos[v]); nrm.Add(pn); wts.Add(p.Weights[v]);
                    uv.Add(new Vector2(0.5f + 0.5f * Vector3.Dot(d, ax) / rad, 0.5f + 0.5f * Vector3.Dot(d, ay) / rad));
                }
                for (int i = 0; i < rim.Count; i++) { tris.Add(ci); tris.Add(first + i); tris.Add(first + (i + 1) % rim.Count); }
            }

            var mesh = new Mesh { name = name, indexFormat = pos.Count > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            mesh.SetVertices(pos); mesh.SetNormals(nrm); mesh.SetUVs(0, uv);
            mesh.SetTriangles(tris, 0, false);
            mesh.RecalculateTangents();

            boneList = new List<Transform>();
            var boneIndex = new Dictionary<Transform, int>();
            var perVertex = new byte[pos.Count];
            var all = new List<BoneWeight1>();
            for (int v = 0; v < pos.Count; v++)
            {
                var w = wts[v];
                var entries = new List<BoneWeight1>();
                for (int k = 0; k < w.Bones.Length; k++)
                {
                    var b = w.Bones[k];
                    if (!boneIndex.TryGetValue(b, out var bi)) { bi = boneList.Count; boneList.Add(b); boneIndex[b] = bi; }
                    entries.Add(new BoneWeight1 { boneIndex = bi, weight = w.W[k] });
                }
                entries.Sort((x, y) => y.weight.CompareTo(x.weight));
                perVertex[v] = (byte)entries.Count;
                all.AddRange(entries);
            }
            mesh.bindposes = boneList.Select(bindposeOf).ToArray();
            using (var nb = new NativeArray<byte>(perVertex, Allocator.Temp))
            using (var nw = new NativeArray<BoneWeight1>(all.ToArray(), Allocator.Temp))
                mesh.SetBoneWeights(nb, nw);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(false);
            return mesh;
        }

        private static Region TriRegion(Region[] r, int a, int b, int c)
        {
            if (r[a] == r[b] || r[a] == r[c]) return r[a];
            if (r[b] == r[c]) return r[b];
            return Region.Outfit;
        }

        private static HashSet<Transform> Descendants(Dictionary<string, Transform> byName, string rootName)
        {
            var set = new HashSet<Transform>();
            if (byName.TryGetValue(rootName, out var t)) foreach (var x in t.GetComponentsInChildren<Transform>(true)) set.Add(x);
            return set;
        }

        private static Bounds BoundsIn(Transform space, Bounds worldBounds)
        {
            var m = space.worldToLocalMatrix;
            var c = worldBounds.center; var e = worldBounds.extents;
            var b = new Bounds(m.MultiplyPoint3x4(c), Vector3.zero);
            for (int i = 0; i < 8; i++)
                b.Encapsulate(m.MultiplyPoint3x4(c + Vector3.Scale(e, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
            return b;
        }

        // ---------------------------------------------------------------------------- assets
        private static string OutputFolder(GameObject source, HORetargetSettings s, string baseName)
        {
            string folder = s.outputFolder;
            if (string.IsNullOrWhiteSpace(folder))
            {
                string dir = Path.GetDirectoryName(AssetDatabase.GetAssetPath(source))?.Replace('\\', '/') ?? "Assets";
                folder = $"{dir}/{baseName}";
            }
            folder = folder.Replace('\\', '/').TrimEnd('/');
            if (!folder.StartsWith("Assets")) throw new InvalidOperationException("Output Folder must be inside Assets/.");
            if (!AssetDatabase.IsValidFolder(folder))
            {
                Directory.CreateDirectory(folder);
                AssetDatabase.Refresh();
            }
            return folder;
        }

        private static void EnsureReadable(GameObject model, List<string> log)
        {
            string path = AssetDatabase.GetAssetPath(model);
            if (AssetImporter.GetAtPath(path) is ModelImporter mi && !mi.isReadable)
            {
                mi.isReadable = true;
                mi.SaveAndReimport();
                log.Add($"Enabled Read/Write on '{Path.GetFileName(path)}' so its meshes can be baked.");
            }
        }
    }
}
