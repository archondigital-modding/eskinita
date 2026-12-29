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
    /// <summary>Houses with a triangular plan, in the corners between lanes that meet at an angle.</summary>
    public class WedgeTests
    {
        private readonly ITestOutputHelper _out;
        public WedgeTests(ITestOutputHelper o) => _out = o;

        private static readonly InfillType Kanto = new InfillType { Prefab = "KANTO", Size = new float2(7.6f, 7.6f), Floors = 2, Wedge = true }, Slim = new InfillType { Prefab = "SLIM", Size = new float2(3.6f, 6.235f), Floors = 2, Wedge = true };
        private static readonly InfillType[] Shacks = { S("A", 3.49f, 3.99f), S("B", 4.25f, 5.49f), S("C", 3.03f, 5.73f), S("D", 2.49f, 2.59f), S("E", 5.4f, 6.63f) };
        private static InfillType S(string n, float x, float z) => new InfillType { Prefab = n, Size = new float2(x, z), Floors = 1 };

        private static Settlement Plan(LayoutStyle style, string shape, uint seed, bool wedges, int floors = 4, float density = 0.97f)
        {
            var ring = PlannerTests.Ring(shape); float2 a = ring[0], b = ring[1], n = math.normalize(new float2(b.y - a.y, a.x - b.x));
            var input = new SettlementInput { Style = style, Ring = ring, Seed = seed, Homes = ClusterSettlementTests.Clusters(), Infill = wedges ? Shacks.Concat(new[] { Kanto, Slim }).ToArray() : Shacks, LaneWidth = 4f, PathWidth = 1.6f, Density = density, Winding = 0.8f, MaxFloors = floors };
            input.Existing.Add(new SitePath { Points = new[] { a + n * 9f - (b - a) * 0.2f, b + n * 9f + (b - a) * 0.2f }, Half = 8f, Road = true, Id = 7 });
            return SettlementPlanner.Plan(input, CancellationToken.None);
        }

        public static IEnumerable<object[]> Cases() => from st in (LayoutStyle[])Enum.GetValues(typeof(LayoutStyle)) from sh in new[] { "block", "bent", "ell" } from seed in new[] { 1u, 2u, 3u } select new object[] { st, sh, seed };

        [Theory, MemberData(nameof(Cases))]
        public void Wedges_stand_clear_of_lanes_and_houses(LayoutStyle style, string shape, uint seed)
        {
            var s = Plan(style, shape, seed, true); var ring = PlannerTests.Ring(shape);
            var wedges = s.Infill.Where(i => i.Type.Wedge).ToList(); var others = s.Homes.Select(h => h.Lot).Concat(s.Infill.Where(i => !i.Type.Wedge).Select(i => i.Box.Grow(-0.02f))).Concat(s.Lamps).ToList();
            _out.WriteLine($"WEDGE {style} {shape} {seed}: {wedges.Count(i => i.Type == Kanto)} kanto, {wedges.Count(i => i.Type == Slim)} slim, {s.Infill.Count - wedges.Count} shacks, homes {s.Homes.Count}");
            Dump(s, ring, $"wedge-{style}-{shape}-{seed}");
            foreach (var g in wedges)
            {
                var t = Wedge.Of(g.Box);
                foreach (var n in s.Nets) Assert.True(t.Distance(n.A, n.B) >= (n.Road ? 2f : 0.8f), "a wedge stands on a lane");
                foreach (var b in others) Assert.False(t.Overlaps(b), "a wedge stands in a house");
                for (int i = 0; i < 3; i++) Assert.True(Geo.Inside(t.Point(i), ring));
                foreach (var o in wedges) if (!o.Equals(g)) { var u = Wedge.Of(o.Box); Assert.False(u.Holds((t.A + t.B + t.C) / 3f)); for (int i = 0; i < 3; i++) Assert.True(u.Distance(t.Point(i), t.Point((i + 1) % 3)) > 0f, "two wedges meet"); }
                // The game's own check: a round shape of this size at the object's place must not reach a lane or a neighbour.
                float2 at = Wedge.Middle(g.Box); float r = Wedge.Radius(g.Type.Size) - 0.1f;
                foreach (var n in s.Nets) Assert.True(Geo.SegDist(at, n.A, n.B, out _) > r + (n.Road ? 2f : 0.8f));
                foreach (var b in others) Assert.True(Geo.BoxSeg(b, at, at) > r);
            }
        }

        [Theory, MemberData(nameof(Cases))]
        public void Lanes_and_homes_stay_the_same(LayoutStyle style, string shape, uint seed)
        {
            var a = Plan(style, shape, seed, false); var b = Plan(style, shape, seed, true);
            Assert.Equal(a.Nets.Select(n => (n.A, n.B, n.Road, n.OneWay)), b.Nets.Select(n => (n.A, n.B, n.Road, n.OneWay)));
            Assert.Equal(a.Homes.Select(h => (h.Type.Prefab, h.Lot.Center, h.Lot.Z)), b.Homes.Select(h => (h.Type.Prefab, h.Lot.Center, h.Lot.Z)));
        }

        [Fact]
        public void Bent_layouts_use_them()
        {
            foreach (var style in new[] { LayoutStyle.Organic, LayoutStyle.Messy, LayoutStyle.Skewed })
            {
                var all = new uint[] { 1, 2, 3 }.SelectMany(x => new[] { "block", "bent", "ell" }.SelectMany(sh => Plan(style, sh, x, true).Infill)).ToList();
                Assert.True(all.Count(i => i.Type == Kanto) >= 3, $"{style}: {all.Count(i => i.Type == Kanto)} big wedges"); Assert.True(all.Count(i => i.Type == Slim) >= 3, $"{style}: {all.Count(i => i.Type == Slim)} slim wedges");
            }
        }

        [Fact]
        public void Floor_limit_and_open_settlements_leave_them_out()
        {
            Assert.DoesNotContain(Plan(LayoutStyle.Messy, "bent", 1, true, floors: 1).Infill, i => i.Type.Wedge);
            Assert.DoesNotContain(Plan(LayoutStyle.Messy, "bent", 1, true, density: 0.4f).Infill, i => i.Type.Wedge);
        }

        [Fact]
        public void Middle_is_as_far_from_every_wall()
        {
            var b = Box.Of(new float2(3f, -2f), math.normalize(new float2(1f, 2f)), new float2(1.8f, 3.1175f)); var t = Wedge.Of(b); float2 m = Wedge.Middle(b);
            for (int i = 0; i < 3; i++) Assert.Equal(Wedge.Radius(b.Half * 2f), Geo.SegDist(m, t.Point(i), t.Point((i + 1) % 3), out _), 3);
            Assert.True(t.Holds(m));
            for (int k = 0; k <= 20; k++) for (int j = 0; j <= 20 - k; j++)
            { float2 p = t.A + (t.B - t.A) * k / 20f + (t.C - t.A) * j / 20f; Assert.Contains(Enumerable.Range(0, 6), i => Geo.BoxSeg(Wedge.Slice(b, i, 6).Grow(0.01f), p, p) <= 0f); }
        }

        private static void Dump(Settlement s, float2[] ring, string name)
        {
            string dir = Environment.GetEnvironmentVariable("ESK_OUT"); if (string.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir); var sb = new StringBuilder(); float2 lo = ring[0], hi = lo; foreach (var p in ring) { lo = math.min(lo, p); hi = math.max(hi, p); }
            string F(float v) => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            void Poly(IEnumerable<float2> pts, string c) => sb.Append($"<polygon points='{string.Join(" ", pts.Select(p => F(p.x) + "," + F(-p.y)))}' fill='{c}' stroke='#333' stroke-width='.12'/>");
            sb.Append($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='{F(lo.x)} {F(-hi.y)} {F(hi.x - lo.x)} {F(hi.y - lo.y)}' width='1400'>"); Poly(ring, "#e8e0d0");
            foreach (var n in s.Nets) sb.Append($"<line x1='{F(n.A.x)}' y1='{F(-n.A.y)}' x2='{F(n.B.x)}' y2='{F(-n.B.y)}' stroke='{(n.Road ? "#777" : "#aaa")}' stroke-width='{(n.Road ? 4 : 1.6)}' stroke-linecap='round'/>");
            foreach (var h in s.Homes) Poly(Enumerable.Range(0, 4).Select(h.Lot.Corner), "#c9b08a");
            foreach (var i in s.Infill)
                if (!i.Type.Wedge) Poly(Enumerable.Range(0, 4).Select(i.Box.Corner), "#e6d3b0");
                else { var t = Wedge.Of(i.Box); Poly(new[] { t.A, t.B, t.C }, i.Type == Kanto ? "#d6402b" : "#2b6fd6"); sb.Append($"<line x1='{F(t.A.x)}' y1='{F(-t.A.y)}' x2='{F(t.B.x)}' y2='{F(-t.B.y)}' stroke='#ffe14d' stroke-width='.6'/>"); }
            File.WriteAllText(Path.Combine(dir, name + ".svg"), sb.Append("</svg>").ToString());
        }
    }
}
