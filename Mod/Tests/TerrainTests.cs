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
    /// <summary>Hills, shores and homes on posts.</summary>
    public class TerrainTests
    {
        private readonly ITestOutputHelper _out;
        public TerrainTests(ITestOutputHelper o) => _out = o;

        private static readonly float2[] Ring = { new float2(0, 0), new float2(300, 0), new float2(300, 240), new float2(0, 240) };
        private static List<HomeType> Homes() => ClusterSettlementTests.Clusters().Concat(new[] { (1, 1), (2, 1), (1, 2), (2, 2), (3, 2), (2, 3), (3, 3), (2, 4), (3, 4), (2, 5), (2, 6), (3, 6) }
            .Select(l => new HomeType { Prefab = $"S{l.Item1}x{l.Item2}", Width = l.Item1, Depth = l.Item2, Stilts = true, Dwellings = 3 * l.Item1 * l.Item2, Spill = 0.6f })).ToList();
        private static InfillType[] Shacks() => ClusterTests.Blocks.Select((b, i) => new InfillType { Prefab = "PH" + i, Size = b.Size })
            .Concat(new[] { new float2(4.7f, 5.7f), new float2(5.3f, 6f), new float2(4.4f, 6f) }.Select((z, i) => new InfillType { Prefab = "T" + i, Size = z, Stilts = true })).ToArray();

        private static float Hill(float2 p, string shape) => shape switch
        {
            "hill" => 38f * math.exp(-math.distancesq(p, new float2(150, 150)) / (2f * 75f * 75f)),
            "side" => 0.22f * p.y + 4f * math.sin(p.x * 0.035f),
            "bumps" => 0.1f * p.y + 9f * math.sin(p.x * 0.03f) * math.sin(p.y * 0.035f),
            _ => 0f,
        };
        /// <summary>A bed that falls from y = 90 on, to 7.5 m deep; the surface is at 0.</summary>
        private static float Bed(float2 p) => math.clamp((92f + 12f * math.sin(p.x * 0.03f) - p.y) * 0.05f, -7.5f, 1.2f);

        private static SettlementInput Input(LayoutStyle style, uint seed, Func<float2, float> height, Func<float2, float> water, bool follow = true)
        {
            var input = new SettlementInput { Style = style, Ring = Ring, Seed = seed, Homes = Homes(), Infill = Shacks(), LaneWidth = 4f, PathWidth = 1.6f, Density = 0.97f, Winding = 0.8f, Height = height, Water = water, FollowSlopes = follow, DeepestWater = 8f };
            input.Existing.Add(new SitePath { Points = new[] { new float2(-60, -9), new float2(360, -9) }, Half = 8f, Road = true, Id = 7 });
            return input;
        }

        /// <summary>Mean and 90th percentile climb of the lanes, metre by metre.</summary>
        private static (float mean, float high) Climb(Settlement s, Func<float2, float> h)
        {
            var all = new List<float>();
            foreach (var n in s.Nets.Where(n => n.Road))
            { float l = math.distance(n.A, n.B); int k = math.max(1, (int)(l / 4f)); for (int i = 0; i < k; i++) all.Add(math.abs(h(math.lerp(n.A, n.B, (i + 1f) / k)) - h(math.lerp(n.A, n.B, i / (float)k))) / (l / k)); }
            all.Sort(); return (all.Average(), all[(int)(all.Count * 0.9f)]);
        }

        private static float Covered(Settlement s, Func<float2, bool> where)
        {
            var boxes = s.Homes.Select(h => h.Lot).Concat(s.Infill.Select(i => i.Box)).ToList(); int hit = 0, all = 0;
            for (float x = 2; x < 300; x += 3) for (float y = 2; y < 240; y += 3)
            { var p = new float2(x, y); if (!where(p)) continue; all++; if (boxes.Any(b => math.distancesq(b.Center, p) < 900f && Geo.BoxSeg(b, p, p) <= 0f)) hit++; }
            return hit / math.max(1f, all);
        }

        private static void Connected(Settlement s)
        {
            if (s.Entrances == 0) return;
            var roads = s.Nets.Where(n => n.Road).ToList(); var seen = new HashSet<int>(); var open = new Queue<int>();
            for (int i = 0; i < roads.Count; i++) if (roads[i].AttachA >= 0 || roads[i].AttachB >= 0) { seen.Add(i); open.Enqueue(i); }
            bool Same(float2 a, float2 b) => math.distancesq(a, b) < 0.01f;
            while (open.Count > 0) { var a = roads[open.Dequeue()]; for (int j = 0; j < roads.Count; j++) if (!seen.Contains(j) && (Same(a.A, roads[j].A) || Same(a.A, roads[j].B) || Same(a.B, roads[j].A) || Same(a.B, roads[j].B))) { seen.Add(j); open.Enqueue(j); } }
            Assert.Equal(roads.Count, seen.Count);
        }

        private static void NothingCollides(Settlement s)
        {
            var boxes = s.Homes.Select(h => h.Lot).Concat(s.Infill.Select(i => i.Box.Grow(-0.05f))).ToList();
            for (int i = 0; i < boxes.Count; i++) for (int j = i + 1; j < boxes.Count; j++) if (math.distancesq(boxes[i].Center, boxes[j].Center) < 1600f) Assert.False(Geo.Overlap(boxes[i], boxes[j]), "lots or shacks overlap");
            foreach (var h in s.Homes) foreach (var n in s.Nets) Assert.True(Geo.BoxSeg(h.Lot, n.A, n.B) > (n.Road ? 1.9f : n.Deck ? 1.4f : 0.75f), "a home stands on a way");
        }

        public static IEnumerable<object[]> Hills() => from h in new[] { "hill", "side", "bumps" } from st in new[] { LayoutStyle.Grid, LayoutStyle.Organic, LayoutStyle.Messy } select new object[] { h, st };

        [Theory, MemberData(nameof(Hills))]
        public void Lanes_follow_the_hill(string shape, LayoutStyle style)
        {
            float H(float2 p) => Hill(p, shape);
            foreach (uint seed in new uint[] { 1, 2 })
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var over = SettlementPlanner.Plan(Input(style, seed, H, _ => 0f, false), CancellationToken.None); long t0 = watch.ElapsedMilliseconds;
                var along = SettlementPlanner.Plan(Input(style, seed, H, _ => 0f), CancellationToken.None); long t1 = watch.ElapsedMilliseconds - t0;
                var (m0, h0) = Climb(over, H); var (m1, h1) = Climb(along, H); float c0 = Covered(over, _ => true), c1 = Covered(along, _ => true);
                _out.WriteLine($"HILL {shape} {style} {seed}: climb mean {m0:P0} -> {m1:P0}, 90% under {h0:P0} -> {h1:P0}; covered {c0:P0} -> {c1:P0}; lanes {over.LaneLength:0} -> {along.LaneLength:0} m; entrances {over.Entrances}/{along.Entrances}; homes {along.Homes.Count} ({along.Homes.Count(x => x.Type.Stilts)} on posts), shacks {along.Infill.Count} ({along.Infill.Count(x => x.Type.Stilts)}); {t0}/{t1} ms");
                if (seed == 1) { Dump(over, H, null, $"T-{shape}-{style}-over"); Dump(along, H, null, $"T-{shape}-{style}-along"); }
                Assert.True(along.Entrances > 0, "no entrance"); Connected(along); NothingCollides(along);
                Assert.True(m1 < m0 * 0.85f, "the lanes do not climb less"); Assert.True(c1 > 0.5f, "too little built");
                foreach (var h in along.Homes.Where(x => x.Type.Stilts)) Assert.InRange(h.Raise, Posts.Lowest, Posts.Highest);
            }
        }

        [Theory, InlineData(LayoutStyle.Organic), InlineData(LayoutStyle.Grid), InlineData(LayoutStyle.Messy)]
        public void Homes_stand_over_shallow_water(LayoutStyle style)
        {
            float W(float2 p) => math.max(0f, -Bed(p));
            foreach (uint seed in new uint[] { 1, 2, 3 })
            {
                var s = SettlementPlanner.Plan(Input(style, seed, Bed, W), CancellationToken.None);
                float wet = Covered(s, p => W(p) > 0.3f), far = Covered(s, p => p.y > 170f), way = s.Nets.Where(n => n.Deck).Max(n => math.max(n.A.y, n.B.y)); int lived = s.Homes.Where(h => h.Type.Stilts).Sum(h => h.Type.Dwellings);
                _out.WriteLine($"SHORE {style} {seed}: homes over water {s.Homes.Count(h => h.Type.Stilts)}, shacks {s.Infill.Count(i => i.Type.Stilts)}, boardwalk pieces {s.Nets.Count(n => n.Deck)}, water built {wet:P0}, far out {far:P0}, piers to y = {way:0}, houses lived in over water {lived}, entrances {s.Entrances}");
                if (seed == 1) Dump(s, Bed, W, $"T-shore-{style}");
                Assert.True(s.Homes.Any(h => h.Type.Stilts), "no home over water"); Assert.True(s.Nets.Any(n => n.Deck), "no boardwalk"); Assert.True(wet > 0.45f, $"only {wet:P0} over water"); Assert.True(far > 0.4f && way > 215f, $"the piers stop at y = {way:0}, {far:P0} built far out");
                PiersHangTogether(s, W);
                Connected(s); NothingCollides(s);
                foreach (var h in s.Homes)
                {
                    for (int i = 0; i < 4; i++) Assert.True(W(h.Lot.Corner(i)) <= (h.Type.Stilts ? 8f : 0.2f), "a home in the wrong depth");
                    if (h.Type.Stilts && W(h.Lot.Center) > 0.2f) Assert.InRange(h.Raise, W(h.Lot.Center) + Posts.OverWater - 0.05f, W(h.Lot.Center) + Posts.OverWater + 2f);
                    // The game connects a home to a lane within 8.4 m of its front: also from over the water.
                    float2 front = h.Lot.Center + h.Lot.Z * h.Lot.Half.y;
                    Assert.True(s.Nets.Where(n => n.Road).Min(n => Geo.SegDist(front, n.A, n.B, out _) - 2f) <= 8.4f || math.abs(front.y + 9f) - 8f <= 8.4f, "no lane within reach");
                }
                foreach (var n in s.Nets.Where(n => n.Road)) Assert.True(W(n.A) <= 0.2f && W(n.B) <= 0.2f, "a lane under water");
                foreach (var i in s.Infill) Assert.Equal(i.Type.Stilts, W(i.Box.Center) > 0.2f);
            }
        }

        /// <summary>Every pier can be walked to from land, and none runs through another.</summary>
        private static void PiersHangTogether(Settlement s, Func<float2, float> w)
        {
            var d = s.Nets.Where(n => n.Deck).ToList(); var seen = new HashSet<int>(); var open = new Queue<int>(); bool Same(float2 a, float2 b) => math.distancesq(a, b) < 0.01f;
            for (int i = 0; i < d.Count; i++) if (w(d[i].A) <= 0.2f || w(d[i].B) <= 0.2f) { seen.Add(i); open.Enqueue(i); }
            while (open.Count > 0) { var a = d[open.Dequeue()]; for (int j = 0; j < d.Count; j++) if (!seen.Contains(j) && (Same(a.A, d[j].A) || Same(a.A, d[j].B) || Same(a.B, d[j].A) || Same(a.B, d[j].B))) { seen.Add(j); open.Enqueue(j); } }
            Assert.Equal(d.Count, seen.Count);
            float Side(float2 p, float2 q, float2 r) => (q.x - p.x) * (r.y - p.y) - (q.y - p.y) * (r.x - p.x);
            for (int i = 0; i < d.Count; i++) for (int j = i + 1; j < d.Count; j++) Assert.False(Side(d[i].A, d[i].B, d[j].A) * Side(d[i].A, d[i].B, d[j].B) < -1e-3f && Side(d[j].A, d[j].B, d[i].A) * Side(d[j].A, d[j].B, d[i].B) < -1e-3f, "two piers cross");
        }

        [Fact]
        public void Without_homes_on_posts_nothing_stands_in_water()
        {
            float W(float2 p) => math.max(0f, -Bed(p));
            var input = Input(LayoutStyle.Organic, 1, Bed, W); input.Homes = ClusterSettlementTests.Clusters(); input.Infill = Shacks().Where(i => !i.Stilts).ToArray();
            var s = SettlementPlanner.Plan(input, CancellationToken.None);
            Assert.DoesNotContain(s.Nets, n => n.Deck); Assert.DoesNotContain(s.Homes, h => W(h.Lot.Center) > 0.2f); Assert.DoesNotContain(s.Infill, i => W(i.Box.Center) > 0.2f);
        }

        [Fact]
        public void Every_height_has_a_prefab()
        {
            var names = Enumerable.Range(0, Posts.Count).Select(i => Posts.Name("x", Posts.Height(i))).ToHashSet();
            for (float h = 0f; h <= Posts.Highest; h += 0.07f) { Assert.Contains(Posts.Name("x", Posts.Round(h)), names); Assert.True(Posts.Round(h) >= h - 0.05f); }
        }

        private static void Dump(Settlement s, Func<float2, float> h, Func<float2, float> w, string name)
        {
            var dir = Environment.GetEnvironmentVariable("ESK_OUT"); if (string.IsNullOrEmpty(dir)) return;
            var sb = new StringBuilder("<svg xmlns='http://www.w3.org/2000/svg' viewBox='-10 -30 320 280' width='1160' height='1015'><rect x='-10' y='-30' width='320' height='280' fill='#a89f8c'/>");
            for (float x = 0; x < 300; x += 4) for (float y = 0; y < 240; y += 4)
            {
                var p = new float2(x + 2, y + 2); float g = h(p); bool wet = w != null && w(p) > 0.2f; bool line = math.floor(g / 3f) != math.floor(h(p + new float2(4, 0)) / 3f) || math.floor(g / 3f) != math.floor(h(p + new float2(0, 4)) / 3f);
                if (wet || line) sb.Append(FormattableString.Invariant($"<rect x='{x}' y='{y}' width='4.1' height='4.1' fill='{(wet ? w(p) > 3f ? "#2f4f5c" : "#5b8794" : "#8b8068")}'/>"));
            }
            foreach (var n in s.Nets) sb.Append(FormattableString.Invariant($"<line x1='{n.A.x}' y1='{n.A.y}' x2='{n.B.x}' y2='{n.B.y}' stroke='{(n.Road ? "#333" : n.Deck ? "#7a5a34" : "#e5decb")}' stroke-width='{(n.Road ? 4 : n.Deck ? 3 : 1.6)}'/>"));
            void Box(Box b, string c, float o) => sb.Append("<polygon points='" + string.Join(" ", Enumerable.Range(0, 4).Select(i => FormattableString.Invariant($"{b.Corner(i).x:0.0},{b.Corner(i).y:0.0}"))) + $"' fill='{c}' fill-opacity='{o.ToString(System.Globalization.CultureInfo.InvariantCulture)}' stroke='#222' stroke-width='.3'/>");
            foreach (var q in s.Homes) Box(q.Lot, q.Type.Stilts ? "#e0b04a" : "#b5563f", 0.85f);
            foreach (var q in s.Infill) Box(q.Box, q.Type.Stilts ? "#f0dca0" : "#c98f7a", 0.9f);
            File.WriteAllText(Path.Combine(dir, name + ".svg"), sb.Append("</svg>").ToString());
        }
    }
}
