// Eskinita: the homes the planner may place. The game side publishes the list (loaded prefabs), tests publish
// their own. Immutable snapshots, so the planner can read it from Placemaker's worker thread.
using System;
using System.Collections.Generic;

namespace Eskinita.Core
{
    public sealed class HomeType
    {
        /// <summary>Prefab name that is actually placed.</summary>
        public string Prefab = "";
        /// <summary>Lot size in the game's 8 m cells: along the lane, and away from it.</summary>
        public int Width = 1, Depth = 1;
        public int Households = 1;
        public int Floors = 1;
        /// <summary>Separate houses on the lot. From <see cref="ClusterPacker.Fewest"/> on it counts as a cluster: the planner uses those first.</summary>
        public int Dwellings = 1;
        public bool Cluster => Dwellings >= ClusterPacker.Fewest;
        /// <summary>A group of houses the player put together: always used, whatever its size, and more often than ours.</summary>
        public bool Own;
        /// <summary>How far the houses stand over the sides of the lot.</summary>
        public float Spill;
        /// <summary>Stands on posts: for shallow water and steep ground. Placed under the name <see cref="Posts.Name"/> gives for its height.</summary>
        public bool Stilts;
        /// <summary>Separate shacks with passages between them, instead of wall to wall.</summary>
        public bool Loose;
        public bool Store;
        /// <summary>One of the shanty assets (this kit's or the player's own PH set), not a stand-in from the base game.</summary>
        public bool Themed = true;
    }

    /// <summary>A small shack placed as scenery in the gaps: no lot, no residents.</summary>
    public sealed class InfillType
    {
        public string Prefab = "";
        /// <summary>Ground it covers: x across the front, y deep.</summary>
        public Unity.Mathematics.float2 Size;
        public int Floors = 1;
        /// <summary>Stands on posts, like <see cref="HomeType.Stilts"/>.</summary>
        public bool Stilts;
        /// <summary>Triangular plan, see <see cref="Eskinita.Core.Wedge"/>: only for the corners that no rectangle fits.</summary>
        public bool Wedge;
    }

    /// <summary>
    /// Heights of a floor on posts over the ground at the middle of the lot. The game puts every object on the ground (under
    /// water: on the bed), so each height is a prefab of its own.
    /// </summary>
    public static class Posts
    {
        /// <summary>Half a metre apart up to 5.5 m, then a metre: over deep water nobody sees the difference, and every height costs a prefab.</summary>
        private const int Fine = 11; private const float Step = 0.5f, Coarse = 1f;
        public const int Count = Fine + 6;
        public static float Height(int i) => i < Fine ? Step * (i + 1) : Step * Fine + Coarse * (i - Fine + 1);
        public static readonly float Lowest = Height(0), Highest = Height(Count - 1);
        /// <summary>How far the floor stands over the water.</summary>
        public const float OverWater = 0.9f;
        /// <summary>The next height that there is a prefab for.</summary>
        public static float Round(float height)
        {
            for (int i = 0; i < Count; i++) if (Height(i) >= height - 0.03f) return Height(i);
            return Highest;
        }
        public static string Name(string prefab, float height) => prefab + " Posts " + height.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
    }

    public static class HomePool
    {
        private static volatile HomeType[] _homes = Array.Empty<HomeType>();
        public static IReadOnlyList<HomeType> Homes => _homes;
        public static void Publish(IEnumerable<HomeType> homes) => _homes = homes == null ? Array.Empty<HomeType>() : new List<HomeType>(homes).ToArray();

        private static volatile InfillType[] _infill = Array.Empty<InfillType>();
        public static IReadOnlyList<InfillType> Infill => _infill;
        public static void PublishInfill(IEnumerable<InfillType> infill) => _infill = infill == null ? Array.Empty<InfillType>() : new List<InfillType>(infill).ToArray();
        public const string InfillCategory = "eskinita.infill";

        /// <summary>Asset category of a planned home: tells Placemaker's catalog (through our hook) that a building is meant.</summary>
        public const string Category = "eskinita.home";
    }
}
