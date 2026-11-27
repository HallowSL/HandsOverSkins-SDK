using System;
using System.Collections.Generic;
using UnityEngine;

namespace HandsOverSkinSDK
{
    /// <summary>
    /// Workbench preview of held-item offsets (same formula as the plugin): moves the preview's card holders and draws
    /// a card where each card placeholder sits. Added only to preview instances, never saved into skin prefabs.
    /// </summary>
    [ExecuteAlways]
    public class HOHeldItemPreview : MonoBehaviour
    {
        public List<HOHeldOffset> offsets = new List<HOHeldOffset>();
        [Tooltip("The skin prefab this preview was made from (rest poses are read from it).")] public GameObject source;
        [Tooltip("Draw card outlines at the card placeholders.")] public bool drawCards = true;

        public struct Rest { public Transform t; public Vector3 p; public Quaternion r; public Vector3 s; }
        [NonSerialized] private readonly Dictionary<string, Rest> _rest = new Dictionary<string, Rest>();

        /// <summary>The target transform and its rest pose (captured the first time it's seen).</summary>
        public bool TryGetRest(string target, out Rest rest)
        {
            rest = default;
            if (string.IsNullOrEmpty(target)) return false;
            if (_rest.TryGetValue(target, out rest) && rest.t != null) return true;
            foreach (var t in GetComponentsInChildren<Transform>(true))
                if (t.name == target)
                {
                    rest = new Rest { t = t, p = t.localPosition, r = t.localRotation, s = t.localScale };
                    // prefer the prefab's values: the preview's own copy may still carry an offset from before a script reload
                    if (source != null)
                        foreach (var st in source.GetComponentsInChildren<Transform>(true))
                            if (st.name == target) { rest.p = st.localPosition; rest.r = st.localRotation; rest.s = st.localScale; break; }
                    _rest[target] = rest;
                    return true;
                }
            return false;
        }

        /// <summary>Same as the plugin: local = rest + rest.rotation * position, rest.rotation * Euler(rotation), rest.scale * scale.</summary>
        public static void Compose(Rest rest, HOHeldOffset o, out Vector3 p, out Quaternion r, out Vector3 s)
        {
            p = rest.p + rest.r * o.position;
            r = rest.r * Quaternion.Euler(o.rotation);
            s = rest.s * Mathf.Max(0.01f, o.scale);
        }

        public void Apply()
        {
            // reset everything first, so removed entries go back to rest
            foreach (var kv in _rest)
                if (kv.Value.t != null) { kv.Value.t.localPosition = kv.Value.p; kv.Value.t.localRotation = kv.Value.r; kv.Value.t.localScale = kv.Value.s; }
            if (offsets == null) return;
            foreach (var o in offsets)
            {
                if (o == null || !TryGetRest(o.target, out var rest)) continue;
                Compose(rest, o, out var p, out var r, out var s);
                rest.t.localScale = s;
                if (TryGetSkinHand(o, rest, out var hand))
                {
                    // the holders' bind pose is far from the hand (the game animates them into it), so on the model's
                    // hand the base is the hand bone itself with the bind rotation; same as the plugin's fallback
                    hand.ToWorld(rest.r * o.position, rest.r * Quaternion.Euler(o.rotation), out var wp, out var wr);
                    rest.t.SetPositionAndRotation(wp, wr);
                }
                else { rest.t.localPosition = p; rest.t.localRotation = r; }
            }
        }

        /// <summary>
        /// Follow Rig skins with <see cref="HOHeldOffset.followSkinHand"/>: the holder rides on the model's hand bone (the
        /// proxy that follows the holder's game parent), keeping the pose it has relative to the game hand. Same math
        /// as the plugin (HeldItems.Follow): world = proxy ∘ (k · offset⁻¹ · c, offset⁻¹ · r), k = game scale / proxy scale.
        /// </summary>
        public struct SkinHand
        {
            public Transform proxy, game, parent; public Quaternion offset;
            float K => Mathf.Abs(proxy.lossyScale.x) > 1e-6f ? game.lossyScale.x / proxy.lossyScale.x : 1f;

            /// <summary>(p, r) local to the holder's parent → world pose on the model's hand.</summary>
            public void ToWorld(Vector3 p, Quaternion r, out Vector3 wp, out Quaternion wr)
            {
                Vector3 c = p; Quaternion q = r;
                if (game != parent)
                {
                    c = game.InverseTransformPoint(parent.TransformPoint(p));
                    q = Quaternion.Inverse(game.rotation) * (parent.rotation * r);
                }
                var inv = Quaternion.Inverse(offset);
                wp = proxy.TransformPoint(K * (inv * c));
                wr = proxy.rotation * inv * q;
            }

            /// <summary>Inverse of <see cref="ToWorld"/>.</summary>
            public void FromWorld(Vector3 wp, Quaternion wr, out Vector3 p, out Quaternion r)
            {
                Vector3 c = offset * (proxy.InverseTransformPoint(wp) / K);
                Quaternion q = offset * (Quaternion.Inverse(proxy.rotation) * wr);
                if (game != parent)
                {
                    p = parent.InverseTransformPoint(game.TransformPoint(c));
                    r = Quaternion.Inverse(parent.rotation) * (game.rotation * q);
                }
                else { p = c; r = q; }
            }
        }

        public bool TryGetSkinHand(HOHeldOffset o, Rest rest, out SkinHand hand)
        {
            hand = default;
            if (o == null || !o.followSkinHand || rest.t == null || rest.t.parent == null) return false;
            var fp = GetComponent<HOFollowRigPreview>();
            if (fp == null || fp.data == null || !fp.TryGetProxyFor(rest.t.parent, out int i)) return false;
            hand = new SkinHand { proxy = fp.proxies[i], game = fp.GameBone(i), parent = rest.t.parent, offset = fp.data.bones[i].offset };
            return hand.proxy != null && hand.game != null;
        }

        private void LateUpdate() => Apply();

        private void OnDrawGizmos()
        {
            if (!drawCards || offsets == null) return;
            foreach (var o in offsets)
            {
                if (o == null || !TryGetRest(o.target, out var rest)) continue;
                bool any = false;
                foreach (Transform c in rest.t)
                    if (c.name.StartsWith("Place_holder", StringComparison.OrdinalIgnoreCase)) { DrawCard(c); any = true; }
                if (!any) DrawCard(rest.t);
            }
        }

        // a playing card (63 × 88 mm) in the placeholder's local X/Y plane, plus its axes
        private static void DrawCard(Transform t)
        {
            var m = Gizmos.matrix;
            Gizmos.matrix = Matrix4x4.TRS(t.position, t.rotation, Vector3.one * Mathf.Max(0.0001f, t.lossyScale.x));
            Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.9f);
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(0.063f, 0.088f, 0.002f));
            Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.25f);
            Gizmos.DrawCube(Vector3.zero, new Vector3(0.063f, 0.088f, 0.002f));
            Gizmos.matrix = m;
            Gizmos.color = Color.red; Gizmos.DrawLine(t.position, t.position + t.right * 0.04f);
            Gizmos.color = Color.green; Gizmos.DrawLine(t.position, t.position + t.up * 0.04f);
            Gizmos.color = Color.blue; Gizmos.DrawLine(t.position, t.position + t.forward * 0.04f);
        }
    }
}
