using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Eskinita.Core;
using Unity.Mathematics;
using Xunit;
using Xunit.Abstractions;

namespace Eskinita.Tests
{
    public class ClusterSettlementTests
    {
        private readonly ITestOutputHelper _out;
        public ClusterSettlementTests(ITestOutputHelper o) => _out = o;

        private static readonly InfillType[] Shacks = ClusterTests.Blocks.Select((b, i) => new InfillType { Prefab = "PH" + i, Size = b.Size }).ToArray();
        private static List<HomeType> Singles() => ClusterTests.Blocks.Select((b, i) => new HomeType { Prefab = "PH" + i, Floors = 3, Households = 3, Store = b.Store }).ToList();
        /// <summary>Groups a player made by hand in the asset editor: lot in cells, then x, z and turn of every house.</summary>
        private static readonly (string name, int width, int depth, (float x, float z, float turn)[] houses)[] Own =
        {
            ("PHStore01cor 1x2", 1, 2, new[] { (-1.48f, 4.5f, 0.0f), (-1.88f, 0.0f, 1.571f), (-1.91f, -3.76f, 1.571f) }),
            ("PHStore01cor", 1, 4, new[] { (-1.48f, 12.5f, 0.0f), (-1.88f, 8.0f, 1.571f), (-1.91f, 4.24f, 1.571f), (-2.0f, -0.6f, 1.571f), (-2.0f, -5.8f, 1.571f), (-2.0f, -11.0f, 1.571f) }),
            ("PHStore02row 2x2", 2, 2, new[] { (5.0f, 4.5f, 0.0f), (-5.15f, 5.1f, 0.0f), (-6.0f, 1.5f, 1.571f), (-6.0f, -3.5f, 1.571f), (-6.0f, -8.0f, 3.142f), (4.0f, -0.2f, -1.571f), (3.8f, -6.0f, 0.0f) }),
            ("PHStore02row", 2, 4, new[] { (5.0f, 12.5f, 0.0f), (-5.15f, 13.1f, 0.0f), (-6.0f, 9.5f, 1.571f), (-6.0f, 4.5f, 1.571f), (-6.0f, 0.0f, 3.142f), (4.0f, 7.8f, -1.571f), (3.8f, 2.0f, 0.0f), (3.8f, -3.95f, -1.571f), (-3.8f, -3.94f, 1.571f), (3.8f, -9.0f, 3.142f), (-3.8f, 0.18f, 1.571f), (-5.8f, -8.0f, 1.571f) }),
            ("PHStore03 Corner 2x3", 3, 3, new[] { (0.75f, 8.5f, 3.142f), (-4.06f, 9.1f, 0.0f), (-5.0f, -1.2f, 3.142f), (-4.5f, 4.0f, -1.571f), (2.0f, -4.6f, 2.88f), (10.2f, 9.0f, 1.571f), (10.5f, 4.3f, 1.745f), (8.2f, 1.2f, -2.356f), (5.5f, 10.0f, 0.0f), (5.0f, -2.5f, 2.356f), (0.0f, 5.5f, 1.571f) }),
            ("PHStore03row", 2, 4, new[] { (5.0f, 12.5f, 0.0f), (-0.06f, 13.1f, 0.0f), (-6.0f, 13.0f, 1.571f), (-6.0f, 7.5f, 1.571f), (-6.0f, 2.0f, 1.571f), (-6.0f, -3.0f, 3.142f), (4.0f, 7.8f, -1.571f), (3.8f, 2.0f, 0.0f), (3.8f, -3.95f, -1.571f), (3.8f, -9.0f, 3.142f), (-5.8f, -8.0f, 1.571f), (-1.0f, -9.0f, 3.142f) }),
            ("PHStore04cor", 1, 4, new[] { (1.8f, 13.5f, -1.571f), (1.58f, 8.0f, -1.571f), (1.51f, 3.24f, 1.571f), (1.5f, -1.6f, -1.571f), (1.0f, -6.8f, -1.571f), (2.0f, -11.5f, -1.571f) }),
        };
        private static readonly Dictionary<string, List<ClusterHome>> Layout = new Dictionary<string, List<ClusterHome>>();

        internal static List<HomeType> Clusters()
        {
            var all = new List<HomeType>(); uint seed = 0x51u;
            foreach (var (w, d, count) in ClusterPacker.Lots.Concat(ClusterPacker.Fillers))
                for (int n = 1; n <= count; n++)
                {
                    seed = seed * 2654435761u + 1u;
                    var homes = ClusterPacker.Pack(w, d, ClusterTests.Blocks, n == 1, seed); string name = $"C{w}x{d}-{n}";
                    lock (Layout) Layout[name] = homes;
                    all.Add(new HomeType { Prefab = name, Width = w, Depth = d, Floors = 3, Store = n == 1, Dwellings = homes.Count, Spill = ClusterPacker.SideSpill, Households = 2 * homes.Count });
                }
            foreach (var (name, w, d, houses) in Own)
            {
                var homes = houses.Select((h, i) => new ClusterHome { Block = i % ClusterTests.Blocks.Length, Center = new float2(h.x, h.z), Yaw = h.turn }).ToList();
                var taken = homes.Select(h => { math.sincos(h.Yaw, out float s, out float c); return Box.Of(h.Center, new float2(s, c), ClusterTests.Blocks[h.Block].Size * 0.5f); }).ToList();
                float back = ClusterPacker.OverFront(d, taken);
                homes = homes.Select(h => { h.Center.y -= back; return h; }).ToList(); taken = taken.Select(b => { b.Center.y -= back; return b; }).ToList();
                float spill = math.max(0f, taken.Max(b => Enumerable.Range(0, 4).Max(i => math.abs(b.Corner(i).x))) - w * 4f);
                homes.AddRange(ClusterPacker.FillIn(w, d, taken, ClusterTests.Blocks, (uint)(name.Length * 7919 + d)));
                lock (Layout) Layout[name] = homes;
                all.Add(new HomeType { Prefab = name, Width = w, Depth = d, Floors = 3, Store = true, Own = true, Dwellings = homes.Count, Spill = math.min(2f, spill), Households = 2 * homes.Count });
            }
            return all;
        }

        private static IEnumerable<Box> Houses(Settlement s)
        {
            foreach (var h in s.Homes)
                if (h.Type.Dwellings > 1)
                    foreach (var c in Layout[h.Type.Prefab])
                    {
                        math.sincos(c.Yaw, out float sn, out float cs); float2 f = h.Lot.X * -sn + h.Lot.Z * cs;
                        yield return Box.Of(h.Lot.Center + h.Lot.X * -c.Center.x + h.Lot.Z * c.Center.y, f, ClusterTests.Blocks[c.Block].Size * 0.5f);
                    }
                else yield return Box.Of(h.Lot.Center, h.Lot.Z, ClusterTests.Blocks[int.Parse(h.Type.Prefab.Substring(2))].Size * 0.5f);
            foreach (var i in s.Infill) yield return i.Box;
        }

        private static Settlement Plan(LayoutStyle style, string shape, uint seed, bool clusters, float lane = 4f)
        {
            var ring = PlannerTests.Ring(shape); float2 a = ring[0], b = ring[1], n = math.normalize(new float2(b.y - a.y, a.x - b.x));
            var input = new SettlementInput { Style = style, Ring = ring, Seed = seed, Homes = clusters ? Clusters() : Singles(), Infill = clusters ? Shacks : Array.Empty<InfillType>(), LaneWidth = lane, PathWidth = lane < 6f ? 1.6f : 3f, Density = 0.97f, Winding = 0.8f, MaxFloors = 4 };
            input.Existing.Add(new SitePath { Points = new[] { a + n * 9f - (b - a) * 0.2f, b + n * 9f + (b - a) * 0.2f }, Half = 8f, Road = true, Id = 7 });
            return SettlementPlanner.Plan(input, CancellationToken.None);
        }

        private static float Built(Settlement s, float2[] ring)
        {
            var boxes = Houses(s).ToList(); int hit = 0, all = 0; float2 lo = ring[0], hi = lo;
            foreach (var p in ring) { lo = math.min(lo, p); hi = math.max(hi, p); }
            for (float x = lo.x; x < hi.x; x += 1.5f) for (float y = lo.y; y < hi.y; y += 1.5f)
            {
                var p = new float2(x, y); if (!Geo.Inside(p, ring)) continue; all++;
                if (boxes.Any(b => math.distancesq(b.Center, p) < 25f && Geo.BoxSeg(b, p, p) <= 0f)) hit++;
            }
            return hit / (float)all;
        }

        public static IEnumerable<object[]> Cases() => from st in (LayoutStyle[])Enum.GetValues(typeof(LayoutStyle)) from sh in new[] { "block", "bent", "ell" } select new object[] { st, sh };

        [Theory, MemberData(nameof(Cases))]
        public void Clusters_fill_the_settlement(LayoutStyle style, string shape)
        {
            var ring = PlannerTests.Ring(shape);
            var before = Plan(style, shape, 3, false); var after = Plan(style, shape, 3, true);
            float b0 = Built(before, ring), b1 = Built(after, ring);
            int inClusters = after.Homes.Where(h => h.Type.Cluster || h.Type.Own).Sum(h => h.Type.Dwellings), houses = Houses(after).Count();
            _out.WriteLine($"{style} {shape}: built {b0:P0} -> {b1:P0}, houses {Houses(before).Count()} -> {houses}, clusters {after.Homes.Count(h => h.Type.Cluster)}, own {after.Homes.Count(h => h.Type.Own)} of {after.Homes.Where(h => h.Type.Own).Select(h => h.Type.Prefab).Distinct().Count()} kinds, single {after.Homes.Count(h => !h.Type.Cluster)}, infill {after.Infill.Count}");
            Dump(before, ring, $"{style}-{shape}-before"); Dump(after, ring, $"{style}-{shape}-after");
            // No house wall stands on a lane's car strip.
            foreach (var h in Houses(after)) foreach (var n in after.Nets) if (n.Road) Assert.True(Geo.BoxSeg(h, n.A, n.B) > 1.3f, $"a house stands {Geo.BoxSeg(h, n.A, n.B):0.00} m from the middle of a lane");
            Assert.True(inClusters > houses * 0.5f, "most houses must be in clusters"); Assert.True(b1 > 0.58f, $"only {b1:P0} built");
        }

        /// <summary>Radius of the largest open circle: no house, lane or path in it, and all of it inside the area.</summary>
        private static float Hole(Settlement s, float2[] ring, float lane, out float2 at)
        {
            var boxes = Houses(s).ToList(); float best = 0f; at = default; float2 lo = ring[0], hi = lo;
            foreach (var p in ring) { lo = math.min(lo, p); hi = math.max(hi, p); }
            for (float x = lo.x; x < hi.x; x += 1f) for (float y = lo.y; y < hi.y; y += 1f)
            {
                var p = new float2(x, y); if (!Geo.Inside(p, ring)) continue;
                float r = Geo.EdgeDist(p, ring); if (r <= best) continue;
                foreach (var n in s.Nets) r = math.min(r, Geo.SegDist(p, n.A, n.B, out _) - (n.Road ? lane : lane < 6f ? 1.6f : 3f) / 2);
                if (r <= best) continue;
                foreach (var b in boxes) if (math.distancesq(b.Center, p) < (r + 5f) * (r + 5f)) { r = math.min(r, Geo.BoxSeg(b, p, p)); if (r <= best) break; }
                if (r > best) { best = r; at = p; }
            }
            return best;
        }

        [Theory, MemberData(nameof(Cases))]
        public void No_large_open_space(LayoutStyle style, string shape)
        {
            var ring = PlannerTests.Ring(shape); float old = Hole(Plan(style, shape, 3, false), ring, 4f, out _);
            foreach (float lane in new[] { 4f, 8f })
                for (uint seed = 1; seed <= 4; seed++)
                {
                    float r = Hole(Plan(style, shape, seed, true, lane), ring, lane, out var at);
                    _out.WriteLine($"HOLE {style} {shape} lane {lane}: {old * 2:0.0} m -> {r * 2:0.0} m");
                    // The author approved a plan with pockets of up to 8.2 m between the clusters: no block of open ground beyond that order.
                    Assert.True(r <= 5f, $"open circle of {r * 2:0.0} m at {at}, lane {lane}, seed {seed}");
                }
        }

        private static void Dump(Settlement s, float2[] ring, string name)
        {
            var dir = Environment.GetEnvironmentVariable("ESK_OUT"); if (string.IsNullOrEmpty(dir)) return;
            var sb = new StringBuilder("<svg xmlns='http://www.w3.org/2000/svg' viewBox='-15 -40 290 300' width='1160' height='1200'><rect x='-15' y='-40' width='290' height='300' fill='#a89f8c'/>");
            foreach (var n in s.Nets) sb.Append(FormattableString.Invariant($"<line x1='{n.A.x}' y1='{n.A.y}' x2='{n.B.x}' y2='{n.B.y}' stroke='{(n.Road ? "#444" : "#d9d2c0")}' stroke-width='{(n.Road ? 4 : 1.6)}'/>"));
            string[] c = { "#b5563f", "#8d9aa5", "#5f8f8a", "#c9b88f", "#7a4a4a", "#9c7a55" }; int k = 0;
            foreach (var h in Houses(s)) sb.Append("<polygon points='" + string.Join(" ", Enumerable.Range(0, 4).Select(i => FormattableString.Invariant($"{h.Corner(i).x:0.00},{h.Corner(i).y:0.00}"))) + $"' fill='{c[k++ * 7 % 6]}' stroke='#222' stroke-width='.2'/>");
            File.WriteAllText(Path.Combine(dir, name + ".svg"), sb.Append("</svg>").ToString());
        }
    }
}
