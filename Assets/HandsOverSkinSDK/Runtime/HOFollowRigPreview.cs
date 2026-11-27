using System;
using System.Collections.Generic;
using UnityEngine;

namespace HandsOverSkinSDK
{
    /// <summary>
    /// Editor preview of a follow rig (same math as the plugin). Added only to workbench preview
    /// instances, never saved into skin prefabs (custom scripts can't run in the IL2CPP game).
    /// </summary>
    [ExecuteAlways]
    public class HOFollowRigPreview : MonoBehaviour
    {
        public HOFollowRigData data;
        [Tooltip("Same as the plugin's Follow Rig/HangingHandAnchor: when both game hands are above the head, hang the model from its hands.")]
        public bool hangingHandAnchor = true;
        [Tooltip("Same as the plugin's Follow Rig/ArmIK: bend the arms so the hands reach the character's hands when they're in front of the chest or raised.")]
        public bool armIK = true;
        [Tooltip("Same as the plugin's Follow Rig/ArmIKAlways: always reach the character's hand positions (held props line up).")]
        public bool armIKAlways = true;
        [Tooltip("Jiggle chains from the skin definition (preview only).")]
        public List<HOJiggleChain> jiggle = new List<HOJiggleChain>();
        public bool previewJiggle = true;
        [NonSerialized] private HOJiggleSim _jiggle;
        [NonSerialized] private float _lastTime = -1f;
        [NonSerialized] public Transform[] proxies;
        [Tooltip("Keep the model in its own rest (A-)pose instead of following the game rig. Used while placing held items.")]
        [NonSerialized] public bool holdRestPose;
        [NonSerialized] private Transform[] _game;
        [NonSerialized] private int _hips = -1;
        [NonSerialized] private int _handL = -1, _handR = -1;
        [NonSerialized] private Transform _gameHead, _gameRoot, _gameChest, _gameThighL, _gameThighR;
        [NonSerialized] private int _upperL = -1, _upperR = -1, _lowerL = -1, _lowerR = -1;
        [NonSerialized] private List<int> _top = new List<int>();
        [NonSerialized] private List<Vector3> _anchorPos = new List<Vector3>();
        [NonSerialized] private List<Quaternion> _anchorRot = new List<Quaternion>();

        public void Build()
        {
            if (data == null) return;
            var existing = transform.Find("[FollowRig]");
            if (existing != null) DestroyImmediate(existing.gameObject);

            var all = GetComponentsInChildren<Transform>(true);
            var byName = new Dictionary<string, Transform>();
            foreach (var t in all) if (!byName.ContainsKey(t.name)) byName[t.name] = t;
            var gameRoot = byName.TryGetValue("root", out var r) ? r : transform;
            _gameRoot = gameRoot;
            _gameHead = byName.TryGetValue("head.x", out var hd) ? hd : null;
            _gameChest = byName.TryGetValue("spine_03.x", out var ch) ? ch : null;
            _gameThighL = byName.TryGetValue("thigh_stretch.l", out var tl) ? tl : null;
            _gameThighR = byName.TryGetValue("thigh_stretch.r", out var tr) ? tr : null;
            _handL = _handR = _upperL = _upperR = _lowerL = _lowerR = -1;

            var holder = new GameObject("[FollowRig]") { hideFlags = HideFlags.DontSave };
            holder.transform.SetParent(gameRoot, false);
            proxies = new Transform[data.bones.Count];
            _game = new Transform[data.bones.Count];
            for (int i = 0; i < data.bones.Count; i++)
            {
                var b = data.bones[i];
                var t = new GameObject(b.name) { hideFlags = HideFlags.DontSave }.transform;
                t.SetParent(b.parent >= 0 && b.parent < i ? proxies[b.parent] : holder.transform, false);
                t.localPosition = b.localPosition;
                t.localRotation = b.localRotation;
                proxies[i] = t;
                if (!string.IsNullOrEmpty(b.gameBone) && byName.TryGetValue(b.gameBone, out var g))
                {
                    _game[i] = g;
                    if (b.gameBone == "root.x") _hips = i;
                    else if (b.gameBone == "hand.l") _handL = i;
                    else if (b.gameBone == "hand.r") _handR = i;
                    else if (b.gameBone == "arm_stretch.l") _upperL = i;
                    else if (b.gameBone == "arm_stretch.r") _upperR = i;
                    else if (b.gameBone == "forearm_stretch.l") _lowerL = i;
                    else if (b.gameBone == "forearm_stretch.r") _lowerR = i;
                }
            }

            // Anchor top-level bones to the game hips (same as the plugin).
            _top.Clear(); _anchorPos.Clear(); _anchorRot.Clear();
            if (_hips >= 0)
            {
                var hipsPos = proxies[_hips].position;
                var hipsRotInv = Quaternion.Inverse(proxies[_hips].rotation * Quaternion.Inverse(data.bones[_hips].offset));
                for (int i = 0; i < data.bones.Count; i++)
                {
                    var b = data.bones[i];
                    if (b.parent >= 0 && b.parent < i) continue;
                    _top.Add(i);
                    _anchorPos.Add(hipsRotInv * (proxies[i].position - hipsPos));
                    _anchorRot.Add(hipsRotInv * proxies[i].rotation);
                }
            }

            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var fr = data.renderers.Find(x => x.renderer == smr.name);
                if (fr == null) continue;
                var bones = new Transform[fr.bones.Count];
                for (int i = 0; i < bones.Length; i++) bones[i] = proxies[fr.bones[i]];
                smr.bones = bones;
                smr.rootBone = proxies[_hips >= 0 ? _hips : 0];
                smr.updateWhenOffscreen = true;
            }
            BuildJiggle();
            Drive();
        }

        public void BuildJiggle()
        {
            _jiggle = null;
            if (proxies == null || data == null || jiggle == null || jiggle.Count == 0) return;
            var sim = new HOJiggleSim();
            var items = new List<(int i, Vector3 tip, HOJiggleChain c)>();
            foreach (var g in HOJiggle.Resolve(data, jiggle))
                for (int k = 0; k < g.bones.Count; k++) items.Add((g.bones[k], g.tips[k], g.chain));
            items.Sort((x, y) => x.i.CompareTo(y.i));
            foreach (var it in items)
                sim.Add(proxies[it.i], data.bones[it.i].localRotation, it.tip, it.c.stiffness, it.c.damping, it.c.gravity);
            _jiggle = sim;
            _lastTime = -1f;
        }

        /// <summary>Proxy bone that follows <paramref name="gameBone"/> (or the nearest of its parents), with its offset.</summary>
        public bool TryGetProxyFor(Transform gameBone, out int index)
        {
            index = -1;
            if (proxies == null || _game == null) return false;
            for (var t = gameBone; t != null; t = t.parent)
                for (int i = 0; i < _game.Length; i++)
                    if (_game[i] == t && proxies[i] != null) { index = i; return true; }
            return false;
        }

        public Transform GameBone(int i) => _game != null && i >= 0 && i < _game.Length ? _game[i] : null;

        /// <summary>Put every proxy back at the model's rest pose (its own A-pose, as built).</summary>
        public void ResetToRest()
        {
            if (proxies == null || data == null) return;
            for (int i = 0; i < proxies.Length && i < data.bones.Count; i++)
            {
                if (proxies[i] == null) continue;
                proxies[i].localPosition = data.bones[i].localPosition;
                proxies[i].localRotation = data.bones[i].localRotation;
            }
        }

        public void Drive()
        {
            if (proxies == null || _game == null) return;
            if (holdRestPose) { ResetToRest(); return; }
            if (_hips >= 0 && _game[_hips] != null)
            {
                var gh = _game[_hips];
                for (int k = 0; k < _top.Count; k++)
                    proxies[_top[k]].SetPositionAndRotation(gh.position + gh.rotation * _anchorPos[k], gh.rotation * _anchorRot[k]);
            }
            for (int i = 0; i < proxies.Length; i++)
            {
                var g = _game[i];
                if (g == null || proxies[i] == null) continue;
                proxies[i].rotation = g.rotation * data.bones[i].offset;
                if (i == _hips) proxies[i].position = g.position;
            }

            float hang = 0f;
            if (hangingHandAnchor && _handL >= 0 && _handR >= 0 && _gameHead != null && _game[_handL] != null && _game[_handR] != null)
            {
                Vector3 up = _gameRoot != null ? _gameRoot.up : Vector3.up;
                float above = Mathf.Min(Vector3.Dot(_game[_handL].position - _gameHead.position, up),
                                        Vector3.Dot(_game[_handR].position - _gameHead.position, up));
                float w = Mathf.InverseLerp(0.02f, 0.15f, above);
                if (w > 0f)
                {
                    w = w * w * (3f - 2f * w);
                    hang = w;
                    Vector3 delta = ((_game[_handL].position + _game[_handR].position) - (proxies[_handL].position + proxies[_handR].position)) * 0.5f * w;
                    for (int k = 0; k < _top.Count; k++) proxies[_top[k]].position += delta;
                }
            }
            if (armIK)
            {
                ArmIK(_upperL, _lowerL, _handL, hang);
                ArmIK(_upperR, _lowerR, _handR, hang);
            }
            if (_jiggle != null && previewJiggle)
            {
                float now = Time.realtimeSinceStartup;
                float dt = _lastTime < 0f ? 0f : now - _lastTime;
                _lastTime = now;
                _jiggle.Update(dt);
            }
        }

        private void ArmIK(int upper, int lower, int hand, float hang)
        {
            if (upper < 0 || lower < 0 || hand < 0 || _game[hand] == null) return;
            float w = armIKAlways ? 1f : hang;
            if (w < 1f && _gameChest != null && _gameThighL != null && _gameThighR != null)
            {
                Vector3 up = _gameRoot != null ? _gameRoot.up : Vector3.up;
                Vector3 fwd = Vector3.Cross(_gameThighR.position - _gameThighL.position, up);
                if (fwd.sqrMagnitude > 1e-8f)
                {
                    float f = Mathf.InverseLerp(0.10f, 0.25f, Vector3.Dot(_game[hand].position - _gameChest.position, fwd.normalized));
                    w = Mathf.Max(w, f * f * (3f - 2f * f));
                }
            }
            if (w > 0.001f) SolveTwoBone(proxies[upper], proxies[lower], proxies[hand], _game[hand].position, w);
        }

        /// <summary>Same solver as the plugin (HandsOverSkins.Core.FollowRigs.SolveTwoBone).</summary>
        public static void SolveTwoBone(Transform upper, Transform lower, Transform hand, Vector3 target, float weight)
        {
            Quaternion handRot = hand.rotation;
            Vector3 s = upper.position, e = lower.position, h = hand.position;
            float a = Vector3.Distance(s, e), b = Vector3.Distance(e, h);
            if (a < 1e-5f || b < 1e-5f) return;
            Vector3 toT = target - s;
            float d = Mathf.Clamp(toT.magnitude, Mathf.Abs(a - b) + 1e-4f, a + b - 1e-4f);
            Vector3 u = toT.sqrMagnitude > 1e-10f ? toT.normalized : (h - s).normalized;
            Vector3 bend = (e - s) - Vector3.Dot(e - s, u) * u;
            if (bend.sqrMagnitude < 1e-10f) bend = Vector3.Cross(u, upper.right);
            if (bend.sqrMagnitude < 1e-10f) bend = Vector3.Cross(u, Vector3.up);
            bend.Normalize();
            float cosA = Mathf.Clamp((a * a + d * d - b * b) / (2f * a * d), -1f, 1f);
            Vector3 elbow = s + u * (a * cosA) + bend * (a * Mathf.Sqrt(1f - cosA * cosA));
            Vector3 wrist = s + u * d;
            var rUpper = Quaternion.FromToRotation(e - s, elbow - s);
            upper.rotation = Quaternion.Slerp(Quaternion.identity, rUpper, weight) * upper.rotation;
            e = lower.position; h = hand.position;
            Vector3 wristW = Vector3.Lerp(h, wrist, weight);
            lower.rotation = Quaternion.FromToRotation(h - e, wristW - e) * lower.rotation;
            hand.rotation = handRot;
        }

        private void OnEnable() { if (proxies == null) Build(); }
        private void LateUpdate()
        {
            Drive();
            var held = GetComponent<HOHeldItemPreview>();
            if (held != null) held.Apply();
        }
    }
}
