using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace HandsOverSkinSDK.Editor
{
    /// <summary>
    /// Suggests Follow Rig extra links for model bones the Humanoid Avatar doesn't cover (tongue, jaw, ears, brows,
    /// cheeks, lips, teeth, nose, hair, chest jiggle bones…) by matching their names to the game rig's face/extra bones.
    /// Chains are matched in order (Tongue1/2/3 → tong_01.x/02.x/03.x) and sides are respected (.L/_l/Left…).
    /// Suggestions are only added to the list: review them before retargeting.
    /// </summary>
    public static class HOLinkSuggester
    {
        // concept → words that mean it in model bone names
        private static readonly (string concept, string[] words)[] Concepts =
        {
            ("tongue", new[] { "tongue", "tong", "tounge", "lang" }),
            ("jaw",    new[] { "jaw", "jawbone", "mandible", "mouth", "chin" }),
            ("teethT", new[] { "teethtop", "teethupper", "upperteeth", "topteeth", "teethup" }),
            ("teethB", new[] { "teethbot", "teethlower", "lowerteeth", "bottomteeth", "teethdown", "teeth", "tooth" }),
            ("lipT",   new[] { "liptop", "lipupper", "upperlip", "toplip" }),
            ("lipB",   new[] { "lipbot", "liplower", "lowerlip", "bottomlip" }),
            ("brow",   new[] { "brow", "eyebrow" }),
            ("ear",    new[] { "ear", "ears" }),
            ("cheek",  new[] { "cheek" }),
            ("nose",   new[] { "nose", "snout", "muzzle" }),
            ("eye",    new[] { "eye", "eyeball" }),
            ("hair",   new[] { "hair", "pigtail", "ponytail", "braid", "bang", "bangs" }),
            ("breast", new[] { "breast", "boob", "booba", "bust", "chestjiggle", "oppai" }),
        };

        // concept → game bones per side, in chain order (first existing chain in the character's rig wins)
        private static readonly Dictionary<string, Dictionary<char, string[][]>> GameChains = new Dictionary<string, Dictionary<char, string[][]>>
        {
            ["tongue"] = new Dictionary<char, string[][]> { ['X'] = new[] { new[] { "tong_01.x", "tong_02.x", "tong_03.x" }, new[] { "tongue", "tongue.001", "tongue.002", "tongue.003" } } },
            ["jaw"]    = new Dictionary<char, string[][]> { ['X'] = new[] { new[] { "c_jawbone.x" }, new[] { "jaw" } } },
            ["teethT"] = new Dictionary<char, string[][]> { ['X'] = new[] { new[] { "c_teeth_top.x" } }, ['L'] = new[] { new[] { "c_teeth_top.l" } }, ['R'] = new[] { new[] { "c_teeth_top.r" } } },
            ["teethB"] = new Dictionary<char, string[][]> { ['X'] = new[] { new[] { "c_teeth_bot.x" } }, ['L'] = new[] { new[] { "c_teeth_bot.l" } }, ['R'] = new[] { new[] { "c_teeth_bot.r" } } },
            ["lipT"]   = new Dictionary<char, string[][]> { ['X'] = new[] { new[] { "c_lips_top.x" } }, ['L'] = new[] { new[] { "c_lips_top.l", "c_lips_top_01.l" } }, ['R'] = new[] { new[] { "c_lips_top.r", "c_lips_top_01.r" } } },
            ["lipB"]   = new Dictionary<char, string[][]> { ['X'] = new[] { new[] { "c_lips_bot.x" } }, ['L'] = new[] { new[] { "c_lips_bot.l", "c_lips_bot_01.l" } }, ['R'] = new[] { new[] { "c_lips_bot.r", "c_lips_bot_01.r" } } },
            ["brow"]   = new Dictionary<char, string[][]> { ['L'] = new[] { new[] { "c_eyebrow_full.l", "c_eyebrow_01.l", "c_eyebrow_02.l", "c_eyebrow_03.l" }, new[] { "brow.T.L" } }, ['R'] = new[] { new[] { "c_eyebrow_full.r", "c_eyebrow_01.r", "c_eyebrow_02.r", "c_eyebrow_03.r" }, new[] { "brow.T.R" } } },
            ["ear"]    = new Dictionary<char, string[][]> { ['L'] = new[] { new[] { "c_ear_01.l", "c_ear_02.l" } }, ['R'] = new[] { new[] { "c_ear_01.r", "c_ear_02.r" } } },
            ["cheek"]  = new Dictionary<char, string[][]> { ['L'] = new[] { new[] { "c_cheek_smile.l", "c_cheek_inflate.l" }, new[] { "cheek.T.L.001" } }, ['R'] = new[] { new[] { "c_cheek_smile.r", "c_cheek_inflate.r" }, new[] { "cheek.T.R.001" } } },
            ["nose"]   = new Dictionary<char, string[][]> { ['X'] = new[] { new[] { "c_nose_01.x", "c_nose_02.x", "c_nose_03.x" }, new[] { "nose", "nose.001" } } },
            ["eye"]    = new Dictionary<char, string[][]> { ['L'] = new[] { new[] { "c_eye.l" } }, ['R'] = new[] { new[] { "c_eye.r" } } },
            ["hair"]   = new Dictionary<char, string[][]> { ['L'] = new[] { new[] { "Hair_left", "Hair_left.001" } }, ['R'] = new[] { new[] { "Hair_right", "Hair_right.001" } } },
            ["breast"] = new Dictionary<char, string[][]> { ['L'] = new[] { new[] { "Booba.l" } }, ['R'] = new[] { new[] { "Booba.r" } } },
        };

        /// <summary>Add suggested links to the definition. Returns how many were added.</summary>
        public static int Suggest(HOSkinDefinition def, List<string> log = null)
        {
            if (def == null || def.humanoidSource == null) return 0;
            var model = def.humanoidSource;
            var rig = HORigDatabase.Get(def.character);
            if (rig == null) return 0;
            var gameBones = new HashSet<string>(rig.Bones);

            // bones already covered: Humanoid-mapped, already linked
            var mapped = new HashSet<string>();
            var anim = model.GetComponentInChildren<Animator>(true);
            if (anim != null && anim.avatar != null && anim.avatar.isHuman)
                foreach (var hb in anim.avatar.humanDescription.human) mapped.Add(hb.boneName);
            def.retarget.extraLinks ??= new List<HOBoneLink>();
            var linkedSrc = new HashSet<string>(def.retarget.extraLinks.Where(l => l != null && !string.IsNullOrEmpty(l.sourceBone)).Select(l => l.sourceBone.Trim()));
            var linkedGame = new HashSet<string>(def.retarget.extraLinks.Where(l => l != null && !string.IsNullOrEmpty(l.gameBone)).Select(l => l.gameBone.Trim()));

            var candidates = HOBoneLinkDrawer.SourceBones(model);
            if (candidates == null) return 0;

            // group candidates by (concept, side) keeping hierarchy order, so chains line up
            var groups = new Dictionary<(string, char), List<(string name, int index, int order)>>();
            int order = 0;
            foreach (var (_, name) in candidates)
            {
                order++;
                if (mapped.Contains(name) || linkedSrc.Contains(name)) continue;
                if (!Classify(name, out var concept, out var side, out var index)) continue;
                if (!groups.TryGetValue((concept, side), out var g)) groups[(concept, side)] = g = new List<(string, int, int)>();
                g.Add((name, index, order));
            }

            int added = 0;
            Undo.RecordObject(def, "Suggest extra links");
            foreach (var kv in groups)
            {
                var (concept, side) = kv.Key;
                if (!GameChains.TryGetValue(concept, out var bySide)) continue;
                if (!bySide.TryGetValue(side, out var chains) && !(side != 'X' && bySide.TryGetValue('X', out chains))) continue;
                var chain = chains.Select(c => c.Where(gameBones.Contains).ToArray()).FirstOrDefault(c => c.Length > 0);
                if (chain == null) continue;
                // model bones in chain order: explicit numbers first, then hierarchy order
                var src = kv.Value.OrderBy(x => x.index < 0 ? int.MaxValue : x.index).ThenBy(x => x.order).ToList();
                for (int i = 0; i < src.Count && i < chain.Length; i++)
                {
                    if (linkedGame.Contains(chain[i])) continue;
                    def.retarget.extraLinks.Add(new HOBoneLink { sourceBone = src[i].name, gameBone = chain[i] });
                    linkedGame.Add(chain[i]);
                    log?.Add($"{src[i].name} → {chain[i]}");
                    added++;
                }
            }
            if (added > 0) EditorUtility.SetDirty(def);
            return added;
        }

        /// <summary>Concept, side (L/R/X) and chain number from a bone name; false if it isn't a known extra bone.</summary>
        internal static bool Classify(string name, out string concept, out char side, out int index)
        {
            concept = null; side = 'X'; index = -1;
            if (string.IsNullOrEmpty(name)) return false;
            string n = Regex.Replace(name, @"^(mixamorig\d*:|bip\d*[ _]|def[-_]|skinned_|c_|j_|b_|bone_|jnt_)", "", RegexOptions.IgnoreCase);
            // split camelCase and separators
            n = Regex.Replace(n, @"([a-z])([A-Z])", "$1 $2");
            var tokens = Regex.Split(n.ToLowerInvariant(), @"[^a-z0-9]+").Where(t => t.Length > 0).ToList();
            if (tokens.Count == 0) return false;

            // side
            foreach (var t in tokens)
            {
                if (t == "l" || t == "left" || t == "lt") side = 'L';
                else if (t == "r" || t == "right" || t == "rt") side = 'R';
            }
            if (side == 'X')
            {
                if (Regex.IsMatch(name, @"(^|[._\- ])(L|l)$|Left|_L_|\.L\.|^L[_ ]")) side = 'L';
                else if (Regex.IsMatch(name, @"(^|[._\- ])(R|r)$|Right|_R_|\.R\.|^R[_ ]")) side = 'R';
            }

            // chain number: last number in the name
            var m = Regex.Match(name, @"(\d+)(?!.*\d)");
            if (m.Success && int.TryParse(m.Groups[1].Value, out var num)) index = num;

            string joined = string.Concat(tokens.Where(t => !Regex.IsMatch(t, @"^\d+$") && t != "l" && t != "r" && t != "left" && t != "right"));
            // words with numbers glued on: "tongue1" → "tongue"
            var words = tokens.Select(t => Regex.Replace(t, @"\d+$", "")).Where(t => t.Length > 0).ToList();
            foreach (var (c, ws) in Concepts)
            {
                // multi-word concepts first need the joined form ("upper lip" → "upperlip" / "lipupper")
                if (ws.Any(w => joined.Contains(w) && w.Length > 5) || ws.Any(w => words.Contains(w)))
                {
                    // "eye" must not catch eyelids/eyebrows/eye ends (eyelids are auto-mapped, brows have their own concept)
                    if (c == "eye" && Regex.IsMatch(joined, "lid|brow|lash|end|target|track")) continue;
                    if (c == "ear" && Regex.IsMatch(joined, "earring|year|gear|wear|bear")) continue;
                    concept = c;
                    return true;
                }
            }
            return false;
        }
    }
}
