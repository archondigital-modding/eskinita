using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Eskinita.Core;
using Placemaker.Core;
using Placemaker.Core.Build;
using Unity.Mathematics;
using Xunit;
using Xunit.Abstractions;

namespace Eskinita.Tests
{
    /// <summary>Loose groups: separate shacks that people live in, and areas that must never come out as scenery alone.</summary>
    public class LooseTests
    {
        private readonly ITestOutputHelper _out;
        public LooseTests(ITestOutputHelper o) => _out = o;

        private static readonly ClusterBlock[] Low =
        {
            new ClusterBlock { Size = new float2(3.49f, 3.99f) }, new ClusterBlock { Size = new float2(4.25f, 5.49f) }, new ClusterBlock { Size = new float2(3.03f, 5.73f) },
            new ClusterBlock { Size = new float2(2.49f, 2.59f) }, new ClusterBlock { Size = new float2(5.4f, 6.63f) },
        };
        private static readonly ClusterBlock[] Mixed = Low.Concat(Enumerable.Range(0, 24).Select(i => new ClusterBlock { Size = new float2(5.43f - i % 4 * 0.2f, 4.37f + i % 5 * 0.25f) })).ToArray();
        private static readonly Dictionary<string, (List<ClusterHome> homes, ClusterBlock[] blocks)> Layout = new Dictionary<string, (List<ClusterHome>, ClusterBlock[])>();

        private static Box BoxOf(ClusterHome h, ClusterBlock[] blocks) { math.sincos(h.Yaw, out float s, out float c); return Box.Of(h.Center, new float2(s, c), blocks[h.Block].Size * 0.5f); }

        private static readonly Lazy<List<HomeType>> Known = new Lazy<List<HomeType>>(() => Homes(true));

        private static List<HomeType> Homes(bool packed)
        {
            var all = new List<HomeType>(); uint seed = 0x4Bu;
            foreach (var (kind, blocks, floors) in new[] { ("Low ", Low, 2), ("", Mixed, 3) })
                foreach (var (w, d, count) in ClusterPacker.LooseLots)
                    for (int n = 1; n <= count; n++)
                    {
                        seed = seed * 2654435761u + 1u; string name = $"Loose {kind}{w}x{d} {n}"; var homes = ClusterPacker.Scatter(w, d, blocks, seed);
                        lock (Layout) Layout[name] = (homes, blocks);
                        int lived = homes.Count(h => blocks[h.Block].Size.x * blocks[h.Block].Size.y >= ClusterPacker.SmallestHome);
                        all.Add(new HomeType { Prefab = name, Width = w, Depth = d, Floors = floors, Store = n == 1, Loose = true, Dwellings = lived, Households = 2 * lived, Spill = ClusterPacker.LooseSpill });
                    }
            if (packed) all.AddRange(ClusterSettlementTests.Clusters().Where(h => !h.Own));
            all.Add(new HomeType { Prefab = "Shore", Width = 2, Depth = 2, Floors = 1, Stilts = true, Dwellings = 9, Households = 18 });
            return all;
        }

        [Fact]
        public void Making_all_groups_is_quick() { var t = System.Diagnostics.Stopwatch.StartNew(); Homes(false); _out.WriteLine($"SCATTER {t.ElapsedMilliseconds} ms"); Assert.True(t.ElapsedMilliseconds < 4000); }

        public static IEnumerable<object[]> Lots() => from l in ClusterPacker.LooseLots from n in Enumerable.Range(1, 12) from low in new[] { true, false } select new object[] { l.width, l.depth, (uint)(n * 7919), low };

        [Theory, MemberData(nameof(Lots))]
        public void Shacks_stand_apart_on_their_lot(int width, int depth, uint seed, bool low)
        {
            var blocks = low ? Low : Mixed; var homes = ClusterPacker.Scatter(width, depth, blocks, seed); var boxes = homes.Select(h => BoxOf(h, blocks)).ToList();
            for (int i = 0; i < boxes.Count; i++)
            {
                for (int k = i + 1; k < boxes.Count; k++) Assert.False(Geo.Overlap(boxes[i], boxes[k]), "two shacks stand in each other");
                for (int c = 0; c < 4; c++) { var p = boxes[i].Corner(c); Assert.InRange(math.abs(p.x), 0f, width * 4f + ClusterPacker.LooseSpill + 0.01f); Assert.InRange(p.y, -depth * 4f - ClusterPacker.BackSpill - 0.01f, depth * 4f + 0.01f); }
            }
            float built = boxes.Sum(b => 4f * b.Half.x * b.Half.y) / (width * depth * 64f);
            Assert.InRange(built, width * depth == 1 ? 0.2f : 0.35f, 0.85f); Assert.True(homes.Any(h => blocks[h.Block].Size.x * blocks[h.Block].Size.y >= ClusterPacker.SmallestHome), "nobody can live here");
            Assert.Equal(homes.Select(h => h.Center.x), ClusterPacker.Scatter(width, depth, blocks, seed).Select(h => h.Center.x));
        }

        private static Settlement Plan(LayoutStyle style, string shape, uint seed, Grouping grouping, int floors, float lane, bool looseKnown = true)
        {
            var ring = PlannerTests.Ring(shape); float2 a = ring[0], b = ring[1], n = math.normalize(new float2(b.y - a.y, a.x - b.x));
            var homes = new List<HomeType>(Known.Value); if (!looseKnown) homes.RemoveAll(h => h.Loose);
            var input = new SettlementInput
            {
                Style = style, Ring = ring, Seed = seed, Homes = homes, Grouping = grouping, LaneWidth = lane, PathWidth = lane < 6f ? 1.6f : 3f, Density = 0.97f, Winding = 0.8f, MaxFloors = floors,
                Infill = Mixed.Select((x, i) => new InfillType { Prefab = "S" + i, Size = x.Size, Floors = i < Low.Length ? 2 : 3 }).ToArray(),
            };
            input.Existing.Add(new SitePath { Points = new[] { a + n * 9f - (b - a) * 0.2f, b + n * 9f + (b - a) * 0.2f }, Half = 8f, Road = true, Id = 7 });
            return SettlementPlanner.Plan(input, CancellationToken.None);
        }

        public static IEnumerable<object[]> Cases() => from st in (LayoutStyle[])Enum.GetValues(typeof(LayoutStyle)) from sh in new[] { "block", "bent", "ell" } from f in new[] { 1, 2, 4 } from lane in new[] { 4f, 8f } select new object[] { st, sh, f, lane };

        [Theory, MemberData(nameof(Cases))]
        public void People_live_in_most_of_the_shacks(LayoutStyle style, string shape, int floors, float lane)
        {
            foreach (var grouping in (Grouping[])Enum.GetValues(typeof(Grouping)))
            {
                var s = Plan(style, shape, 3, grouping, floors, lane);
                int lived = s.Homes.Sum(h => h.Type.Dwellings), empty = s.Infill.Count(i => i.Type.Size.x * i.Type.Size.y >= ClusterPacker.SmallestHome);
                _out.WriteLine($"LOOSE {style} {shape} {grouping} floors {floors} lane {lane}: lots {s.Homes.Count}, lived in {lived}, scenery {empty} ({100 * lived / math.max(1, lived + empty)}% lived in), households {s.Homes.Sum(h => h.Type.Households)}");
                if (grouping == Grouping.Loose) Dump(s, PlannerTests.Ring(shape), $"loose-{style}-{shape}-{floors}-{lane}", lane);
                Assert.True(lived > 1.5f * empty, $"{lived} homes, {empty} empty shacks");
                if (floors >= 2) Assert.All(s.Homes, h => Assert.True(h.Type.Floors <= floors));
                if (grouping == Grouping.Loose) Assert.All(s.Homes, h => Assert.True(h.Type.Loose));
                if (grouping == Grouping.Packed && floors == 4) Assert.All(s.Homes, h => Assert.False(h.Type.Loose));
            }
        }

        /// <summary>The author's screenshot: two floors at most and only taller clusters loaded gave an area of scenery alone.</summary>
        [Theory, InlineData(1), InlineData(2)]
        public void Low_limit_without_low_homes_still_houses_people(int floors) => Assert.NotEmpty(Plan(LayoutStyle.Messy, "block", 3, Grouping.Packed, floors, 8f, false).Homes);

        private static void Dump(Settlement s, float2[] ring, string name, float lane)
        {
            var dir = Environment.GetEnvironmentVariable("ESK_OUT"); if (string.IsNullOrEmpty(dir)) return;
            var sb = new StringBuilder("<svg xmlns='http://www.w3.org/2000/svg' viewBox='-15 -40 290 300' width='1160' height='1200'><rect x='-15' y='-40' width='290' height='300' fill='#a89f8c'/>");
            foreach (var n in s.Nets) sb.Append(FormattableString.Invariant($"<line x1='{n.A.x}' y1='{n.A.y}' x2='{n.B.x}' y2='{n.B.y}' stroke='{(n.Road ? "#444" : "#d9d2c0")}' stroke-width='{(n.Road ? lane : 1.6)}'/>"));
            void Draw(Box b, string fill) => sb.Append("<polygon points='" + string.Join(" ", Enumerable.Range(0, 4).Select(i => FormattableString.Invariant($"{b.Corner(i).x:0.00},{b.Corner(i).y:0.00}"))) + $"' fill='{fill}' stroke='#222' stroke-width='.2'/>");
            string[] c = { "#b5563f", "#8d9aa5", "#5f8f8a", "#c9b88f", "#7a4a4a", "#9c7a55" }; int k = 0;
            foreach (var h in s.Homes)
            {
                var (homes, blocks) = Layout[h.Type.Prefab];
                foreach (var one in homes)
                {
                    var b = BoxOf(one, blocks);
                    Draw(Box.Of(h.Lot.Center + h.Lot.X * -b.Center.x + h.Lot.Z * b.Center.y, h.Lot.X * -b.Z.x + h.Lot.Z * b.Z.y, b.Half), c[k++ * 7 % 6]);
                }
            }
            foreach (var i in s.Infill) Draw(i.Box, "#ffffff");
            File.WriteAllText(Path.Combine(dir, name + ".svg"), sb.Append("</svg>").ToString());
        }
    }
}
