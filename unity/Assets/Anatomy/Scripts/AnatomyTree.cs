using System;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// The body as nested sets, not a flat bag of 3,800 meshes.
    ///
    ///   Human
    ///     tissue   (Bones, Muscle, Vessels, Nerves, …)
    ///       region (Left hand, Chest, Brain-side Head, …)
    ///         group (Radius.r, Flexor digitorum …)
    ///           part (one atlas mesh)
    ///
    /// A volume is a set: the left hand is every structure whose name or
    /// centroid belongs to that region. A tissue inside that volume is a
    /// subset. Gesture walks one level per trigger: pull the volume, peel
    /// the tissue, peel the named group, peel the last mesh.
    ///
    /// Limbs keep laterality. Head, chest, belly, pelvis are single volumes.
    /// </summary>
    public static class AnatomyTree
    {
        public const string LevelHuman = "human";
        public const string LevelTissue = "tissue";
        public const string LevelRegion = "region";
        public const string LevelGroup = "group";
        public const string LevelPart = "part";

        public static string TissueKey(string systemName)
        {
            if (string.IsNullOrEmpty(systemName)) return "";
            int colon = systemName.IndexOf(':');
            return colon > 0 ? systemName.Substring(0, colon + 1) : systemName;
        }

        public static string TissueTitle(string systemName) =>
            AnatomyLibrary.KindTitle(systemName);

        public static string GroupOf(StructureEntry e)
        {
            if (e == null) return "";
            return AnatomyLibrary.GroupKey(e.name);
        }

        /// <summary>
        /// Deepest volume that still contains this structure. A finger is the
        /// hand, not the arm; a humerus is the arm; a rib is the chest.
        /// </summary>
        public static string RegionOf(StructureEntry e, Vector3 boundsCenter) =>
            AnatomyLibrary.RegionOf(e, boundsCenter);

        public static string NextLevel(string level)
        {
            if (level == LevelRegion) return LevelTissue;
            if (level == LevelTissue) return LevelGroup;
            if (level == LevelGroup) return LevelPart;
            return LevelPart;
        }

        public static string LevelOfCube(bool manyMembers, bool manySystems, int groups)
        {
            if (!manyMembers) return LevelPart;
            if (manySystems) return LevelRegion;
            if (groups > 1) return LevelTissue;
            return LevelGroup;
        }

        public static string Title(string region, string tissue, string group, string level)
        {
            if (level == LevelPart && !string.IsNullOrEmpty(group))
                return AnatomyLibrary.GroupTitle(group);
            if (level == LevelGroup)
                return AnatomyLibrary.CubeTitle(region, tissue, group);
            if (level == LevelTissue)
                return AnatomyLibrary.CubeTitle(region, tissue);
            return AnatomyLibrary.CubeTitle(region, null);
        }
    }
}
