// Eskinita: what the game side offers for lanes: narrow roads, decals, kerb pieces. Published like the homes.
using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace Eskinita.Core
{
    /// <summary>Names of the narrow roads (one car lane and one walking strip) and their real width.</summary>
    public sealed class NarrowLanes
    {
        public const string OneWay = "Eskinita One-Way", TwoWay = "Eskinita Two-Way", OneWayBare = OneWay + " Bare", TwoWayBare = TwoWay + " Bare";
        /// <summary>The narrowest: only the car strip and the walking strip, no edges; trimmed as well when invisible.</summary>
        public const string TightOneWay = "Eskinita Tight One-Way", TightTwoWay = "Eskinita Tight Two-Way";
        public float Width;
        /// <summary>Widths of the tight lanes, visible and bare; 0 = they could not be made.</summary>
        public float TightWidth, TightBareWidth;
        /// <summary>A footpath as wide as the alleys really are, never drawn itself; 0 = it could not be made.</summary>
        public const string Footpath = "Eskinita Footpath Bare";
        public float FootpathWidth;

        public static string Name(bool tight, bool oneWay, bool bare) => (tight ? oneWay ? TightOneWay : TightTwoWay : oneWay ? OneWay : TwoWay) + (bare ? " Bare" : "");
    }

    public enum GroundKind { Paving, Edge, Stain, Drain, Dirt }

    public sealed class GroundDecal
    {
        public string Prefab = ""; public GroundKind Kind; public float Length, Width;
    }

    /// <summary>
    /// Decals of the RealVision pack (Miguel Rita, github.com/MiguelRita/RealVision-Decals) that suit an alley and project on
    /// the ground only. The files are not part of Eskinita: they are used when the player has the pack installed through
    /// ExtraAssetsImporter, and found by the pack's own names.
    /// </summary>
    public static class RealVision
    {
        public static readonly (string name, GroundKind kind, float length, float width)[] Decals =
        {
            ("Texture143 - Pavement", GroundKind.Paving, 10f, 5f), ("Texture144 - Pavement", GroundKind.Paving, 8f, 8f), ("Texture68 - Curb and Pavement", GroundKind.Paving, 10f, 5f),
            ("Texture134 - Dirt Broken Pavement", GroundKind.Paving, 20f, 5f), ("Texture71 - Road Texture", GroundKind.Paving, 12f, 6f), ("Texture59 - Pavement", GroundKind.Paving, 20f, 20f),
            ("Texture131 - Road Side Curb", GroundKind.Edge, 15f, 3f), ("Texture130 - Road Side Dirt", GroundKind.Edge, 10f, 2f), ("Texture145 - Road Side Dirt", GroundKind.Edge, 20f, 5f), ("Texture142 - Road Side", GroundKind.Edge, 22f, 7f),
            ("Texture125 - Oil", GroundKind.Stain, 10f, 5f), ("Texture126 - Oil", GroundKind.Stain, 10f, 5f), ("Texture98 - Road Water Drain", GroundKind.Drain, 10f, 5f),
            ("Texture82 - Dirt Patch", GroundKind.Dirt, 20f, 20f), ("Texture44 - Dirt", GroundKind.Dirt, 15f, 10f), ("Texture118 - Dirt Patch", GroundKind.Dirt, 25f, 15f), ("Texture146 - Dirty Road", GroundKind.Dirt, 25f, 15f),
        };
        /// <summary>Surfaces for the lane itself, best first.</summary>
        public static readonly string[] Surfaces = { "Cobble 027", "Cobble 033", "Cobble 029" };
    }

    public static class LanePool
    {
        private static volatile NarrowLanes _narrow;
        private static volatile GroundDecal[] _decals = Array.Empty<GroundDecal>();
        private static volatile string _surface = "";
        private static volatile InfillType _kerb;

        /// <summary>Null while the narrow roads do not exist (the base roads changed too much to build them).</summary>
        public static NarrowLanes Narrow => _narrow;
        public static IReadOnlyList<GroundDecal> Decals => _decals;
        public static string Surface => _surface;
        /// <summary>A 4 m piece of broken kerb, long side across its front; null when the asset is not loaded.</summary>
        public static InfillType Kerb => _kerb;

        public static void Publish(NarrowLanes narrow) => _narrow = narrow;
        public static void Publish(IEnumerable<GroundDecal> decals, string surface) { _decals = new List<GroundDecal>(decals).ToArray(); _surface = surface ?? ""; }
        public static void PublishKerb(InfillType kerb) => _kerb = kerb;
    }
}
