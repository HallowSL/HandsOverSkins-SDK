using System.Collections.Generic;
using UnityEngine;

namespace HandsOverSkinSDK
{
    /// <summary>Groups several skins into one .hoskin bundle and one Thunderstore package.</summary>
    [CreateAssetMenu(menuName = "HANDS OVER/Skin Pack", fileName = "NewSkinPack", order = 1)]
    public class HOSkinPack : ScriptableObject
    {
        [Tooltip("Package/bundle name: letters, digits and underscores (Thunderstore rule).")]
        public string packName = "MySkinPack";
        public string author = "YourName";
        public string version = "1.0.0";
        [TextArea(2, 4)] public string packDescription = "Custom skins for HANDS OVER.";
        public string websiteUrl = "";
        [Tooltip("256x256 Thunderstore icon. Generated from the first skin's portrait when empty.")]
        public Texture2D icon;
        public List<HOSkinDefinition> skins = new List<HOSkinDefinition>();

        [Header("Changelog")]
        [Tooltip("What's new in this version (optional, one change per line). Used when the version number changed since the last " +
                 "Thunderstore build, together with the skins that were added, removed or had their own version bumped.")]
        [TextArea(2, 6)] public string releaseNotes = "";
        [Tooltip("Written by Thunderstore Zip builds (newest first) and shipped as CHANGELOG.md. You can edit the text.")]
        public List<HOChangelogEntry> changelog = new List<HOChangelogEntry>();
    }

    [System.Serializable]
    public class HOChangelogEntry
    {
        public string version;
        public string date;
        [TextArea(2, 8)] public string text;
        [Tooltip("Skins in the pack at that version (id@version), used to work out what changed next time.")]
        public List<string> snapshot = new List<string>();
    }
}
