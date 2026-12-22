using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Eskinita.Core;
using Placemaker.Core;
using Unity.Mathematics;
using Xunit;

namespace Eskinita.Tests
{
    public class PlannerTests
    {
        /// <summary>The kit's own assets (AssetKit/build_kit.py).</summary>
        private static readonly HomeType[] Homes = Array.ConvertAll(Array.FindAll(HomeSpecs.All, s => true), s => new HomeType { Prefab = s.Name, Width = s.Width, Depth = s.Depth, Households = s.Households, Floors = s.Floors, Store = s.Store, Dwellings = s.Dwellings, Spill = s.Dwellings >= ClusterPacker.Fewest ? ClusterPacker.SideSpill : 0f });

        private static readonly InfillType[] Small =
        {
            new InfillType { Prefab = "ESKSiksik01", Size = new float2(3.49f, 3.99f) },
            new InfillType { Prefab = "ESKSiksik02", Size = new float2(4.25f, 5.49f) },
            new InfillType { Prefab = "ESKSiksik03", Size = new float2(3.03f, 5.73f) },
            new InfillType { Prefab = "ESKSiksik04", Size = new float2(2.49f, 2.59f) },
            new InfillType { Prefab = "ESKSiksik05", Size = new float2(5.4f, 6.63f) },
        };

        private const float Narrow = 5.5f, TightSeen = 4.9f, TightBare = 4f;
        private static float Half(PlannedNet n) => n.Role != NetRole.Alley ? (n.Asset.Id == NarrowLanes.Footpath ? 0.8f : 1.5f) : n.Asset.Id.StartsWith("Eskinita") ? (!n.Asset.Id.Contains("Tight") ? Narrow : n.Asset.Id.EndsWith("Bare") ? TightBare : TightSeen) / 2 : 4f;

        private static NearbyNet Road(float2 a, float2 b, long id) => new NearbyNet
        {
            ExternalId = id, A = V(a), B = V(math.lerp(a, b, 1 / 3f)), C = V(math.lerp(a, b, 2 / 3f)), D = V(b), Width = 16f, Category = NetCategory.Road, HasSidewalk = true,
        };
        private static float3 V(float2 p) => new float3(p.x, 0, p.y);

        public static float2[] Ring(string name)
        {
            switch (name)
            {
                case "small": return new[] { new float2(0, 0), new float2(56, 0), new float2(56, 48), new float2(0, 48) };
                case "block": return new[] { new float2(0, 0), new float2(140, 0), new float2(140, 90), new float2(0, 90) };
                case "bent": return new[] { new float2(0, 0), new float2(230, -20), new float2(260, 120), new float2(150, 210), new float2(20, 170) };
                case "ell": return new[] { new float2(0, 0), new float2(240, 0), new float2(240, 90), new float2(110, 90), new float2(110, 240), new float2(0, 240) };
                case "strip": return new[] { new float2(0, 0), new float2(320, 0), new float2(320, 34), new float2(0, 34) };
                default: return new[] { new float2(0, 0), new float2(400, 0), new float2(400, 300), new float2(0, 300) };
            }
        }

        public static AreaInput Input(string name, string preset, uint seed)
        {
            HomePool.Publish(Homes);
            HomePool.PublishInfill(Small);
            LanePool.Publish(new NarrowLanes { Width = Narrow, TightWidth = TightSeen, TightBareWidth = TightBare, FootpathWidth = 1.6f });
            LanePool.PublishKerb(new InfillType { Prefab = "KERB", Size = new float2(4f, 0.22f) });
            var ring = Ring(name);
            var input = new AreaInput { Seed = seed };
            input.Shape.Ring = Array.ConvertAll(ring, V);
            float2 d = math.normalize(ring[1] - ring[0]), n = new float2(-d.y, d.x);
            input.Site.NearbyNets.Add(Road(ring[0] - n * 8.5f - d * 40, ring[1] - n * 8.5f + d * 40, 11));
            var g = new EskinitaLayer();
            foreach (var p in g.Presets) if (p.Id == preset) input.Settings = p.Values.Clone();
            return input;
        }

        public static IEnumerable<object[]> Cases()
        {
            foreach (var s in new[] { "small", "block", "bent", "ell", "strip", "big" })
                foreach (var p in new[] { "looban", "magulo", "blocks", "slanted", "spine", "roadside", "edge", "relocation" })
                    foreach (uint seed in new uint[] { 1, 7, 99 }) yield return new object[] { s, p, seed };
        }

        private struct Seg { public float2 A, B; public float Half; public bool Road; }

        private static void Read(AreaInput input, AreaPlan plan, out List<Seg> segs, out List<Box> lots)
        {
            segs = new List<Seg>(); lots = new List<Box>();
            foreach (var n in plan.Nets) segs.Add(new Seg { A = n.A.xz, B = n.D.xz, Half = Half(n), Road = n.Role == NetRole.Alley });
            foreach (var n in input.Site.NearbyNets) segs.Add(new Seg { A = n.A.xz, B = n.D.xz, Half = n.Width / 2, Road = true });
            foreach (var o in plan.Objects)
            {
                if (o.Category != HomePool.Category) continue;
                var h = Array.Find(Homes, x => x.Prefab == o.Asset.Id);
                // From the emitted yaw, the way the game reads it: front = RotateY(yaw) * +Z.
                lots.Add(Box.Of(o.Position.xz, new float2(math.sin(o.Yaw), math.cos(o.Yaw)), new float2(h.Width, h.Depth) * 4f));
            }
        }

        private static List<Box> Shacks(AreaPlan plan)
        {
            var r = new List<Box>();
            foreach (var o in plan.Objects)
                if (o.Category == HomePool.InfillCategory) r.Add(o.Asset.Id == "KERB" ? Box.Of(o.Position.xz, new float2(math.sin(o.Yaw), math.cos(o.Yaw)), new float2(2f, 0.11f)) : Box.Of(o.Position.xz, new float2(math.sin(o.Yaw), math.cos(o.Yaw)), Array.Find(Small, x => x.Prefab == o.Asset.Id).Size * 0.5f));
            return r;
        }

        [Theory, MemberData(nameof(Cases))]
        public void EveryHomeWorksAndNothingCollides(string shape, string preset, uint seed)
        {
            var input = Input(shape, preset, seed);
            var plan = new EskinitaLayer().Plan(input, CancellationToken.None);
            Assert.False(plan.HasErrors, plan.Issues.Count > 0 ? plan.Issues[0].Key : "");
            Read(input, plan, out var segs, out var lots);
            Assert.NotEmpty(lots);
            var ring = Ring(shape);
            for (int i = 0; i < lots.Count; i++)
            {
                var lot = lots[i];
                var hit = lot.Grow(-0.2f);
                float2 front = lot.Center + lot.Z * lot.Half.y;
                float reach = float.MaxValue;
                foreach (var s in segs)
                {
                    Assert.True(Geo.BoxSeg(hit, s.A, s.B) >= s.Half - 0.001f, "home on a road or path");
                    if (s.Road) reach = math.min(reach, Geo.SegDist(front, s.A, s.B, out _) - s.Half);
                }
                Assert.True(reach < 8.4f, "home without road access: " + reach);
                for (int c = 0; c < 4; c++) Assert.True(Geo.Inside(hit.Corner(c), ring), "home outside the area");
                for (int j = i + 1; j < lots.Count; j++) Assert.False(Geo.Overlap(hit, lots[j].Grow(-0.2f)), "homes overlap");
            }
            // The game hides props that touch a home, a road or each other.
            var small = Shacks(plan);
            Assert.NotEmpty(small);
            for (int i = 0; i < small.Count; i++)
            {
                foreach (var s in segs) Assert.True(Geo.BoxSeg(small[i], s.A, s.B) >= s.Half, "shack on a road or path");
                foreach (var l in lots) Assert.False(Geo.Overlap(small[i], l.Grow(-0.2f)), "shack in a home");
                for (int j = i + 1; j < small.Count; j++) Assert.False(Geo.Overlap(small[i], small[j]), "shacks overlap");
            }
        }

        [Theory, MemberData(nameof(Cases))]
        public void EveryLaneAndPathIsOneNetwork(string shape, string preset, uint seed)
        {
            var input = Input(shape, preset, seed);
            var plan = new EskinitaLayer().Plan(input, CancellationToken.None);
            Assert.NotEmpty(plan.Nets);
            // Walk the shared nodes from the entrances: first by road only (vehicles), then with the footpaths.
            foreach (bool withPaths in new[] { false, true })
            {
                var seen = new HashSet<int>(); var open = new Queue<int>();
                for (int i = 0; i < plan.Nets.Count; i++)
                    if (plan.Nets[i].StartAttach >= 0 || plan.Nets[i].EndAttach >= 0) { seen.Add(i); open.Enqueue(i); }
                Assert.NotEmpty(seen);
                while (open.Count > 0)
                {
                    var a = plan.Nets[open.Dequeue()];
                    for (int j = 0; j < plan.Nets.Count; j++)
                    {
                        var b = plan.Nets[j];
                        if (seen.Contains(j) || !withPaths && b.Role != NetRole.Alley) continue;
                        if (Same(a.A, b.A) || Same(a.A, b.D) || Same(a.D, b.A) || Same(a.D, b.D)) { seen.Add(j); open.Enqueue(j); }
                    }
                }
                for (int i = 0; i < plan.Nets.Count; i++)
                    if (withPaths || plan.Nets[i].Role == NetRole.Alley) Assert.True(seen.Contains(i), "cut off piece");
            }
            // Pieces may only meet at their ends: anything else is a crossing the game would not join.
            for (int i = 0; i < plan.Nets.Count; i++)
                for (int j = i + 1; j < plan.Nets.Count; j++)
                {
                    var a = plan.Nets[i]; var b = plan.Nets[j];
                    if (Same(a.A, b.A) || Same(a.A, b.D) || Same(a.D, b.A) || Same(a.D, b.D)) continue;
                    Assert.False(Geo.Cross(a.A.xz, a.D.xz, b.A.xz, b.D.xz, out _, out _), "pieces cross without a junction");
                }
            foreach (var n in plan.Nets) Assert.True(math.distance(n.A.xz, n.D.xz) >= 6f, "stub " + math.distance(n.A.xz, n.D.xz));
        }

        /// <summary>Between buildings that stand in the way every lane still reaches a city road, or it is not built.</summary>
        [Theory, MemberData(nameof(BlockedCases))]
        public void NoLaneIsCutOffByBuildings(string preset, uint seed)
        {
            var input = Input("big", preset, seed); var rng = new Unity.Mathematics.Random(seed * 7919u);
            for (int i = 0; i < 26; i++)
            {
                float2 p = new float2(rng.NextFloat(0f, 260f), i < 12 ? rng.NextFloat(-6f, 30f) : rng.NextFloat(0f, 240f)); float r = rng.NextFloat(6f, 18f);
                input.Site.Obstacles.Add(new Obstacle { A = p - r, B = p + new float2(r, -r), C = p + r, D = p + new float2(-r, r) });
            }
            var plan = new EskinitaLayer().Plan(input, CancellationToken.None);
            var roads = plan.Nets.Where(n => n.Role == NetRole.Alley).ToList();
            var seen = new HashSet<int>(); var open = new Queue<int>();
            for (int i = 0; i < roads.Count; i++) if (roads[i].StartAttach >= 0 || roads[i].EndAttach >= 0) { seen.Add(i); open.Enqueue(i); }
            if (seen.Count == 0) return;   // nothing reaches a road: the plan says so
            while (open.Count > 0)
            {
                var a = roads[open.Dequeue()];
                for (int j = 0; j < roads.Count; j++)
                    if (!seen.Contains(j) && (Same(a.A, roads[j].A) || Same(a.A, roads[j].D) || Same(a.D, roads[j].A) || Same(a.D, roads[j].D))) { seen.Add(j); open.Enqueue(j); }
            }
            Assert.True(seen.Count == roads.Count, $"{roads.Count - seen.Count} of {roads.Count} road pieces are cut off");
            Read(input, plan, out var segs, out _);
            for (int i = 0; i < plan.Nets.Count; i++)
                for (int j = i + 1; j < plan.Nets.Count; j++)
                {
                    var a = plan.Nets[i]; var b = plan.Nets[j];
                    if (Same(a.A, b.A) || Same(a.A, b.D) || Same(a.D, b.A) || Same(a.D, b.D)) continue;
                    Assert.False(Geo.Cross(a.A.xz, a.D.xz, b.A.xz, b.D.xz, out _, out _), "pieces cross without a junction");
                }
        }

        public static IEnumerable<object[]> BlockedCases() => from p in new[] { "looban", "edge", "blocks", "slanted", "spine" } from s in Enumerable.Range(1, 8) select new object[] { p, (uint)s };

        /// <summary>From every lane a car reaches a city road, and from the city road every lane: nothing is trapped.</summary>
        [Theory, MemberData(nameof(Cases))]
        public void OneWayLanesNeverTrapACar(string shape, string preset, uint seed)
        {
            var plan = new EskinitaLayer().Plan(Input(shape, preset, seed), CancellationToken.None);
            var roads = plan.Nets.FindAll(n => n.Role == NetRole.Alley);
            string Key(float3 p, long attach) => attach >= 0 ? "city" : $"{math.round(p.x * 100)},{math.round(p.z * 100)}";
            foreach (bool back in new[] { false, true })
            {
                var reached = new HashSet<string> { "city" };
                for (bool more = true; more;)
                {
                    more = false;
                    foreach (var n in roads)
                    {
                        string a = Key(n.A, n.StartAttach), b = Key(n.D, n.EndAttach);
                        if (back) (a, b) = (b, a);
                        if (reached.Contains(a) && reached.Add(b)) more = true;
                        if (!n.Asset.Id.Contains("One-Way") && reached.Contains(b) && reached.Add(a)) more = true;
                    }
                }
                foreach (var n in roads) Assert.True(reached.Contains(Key(n.A, n.StartAttach)) && reached.Contains(Key(n.D, n.EndAttach)), back ? "a car cannot leave" : "a car cannot get in");
            }
            if (preset == "looban" && shape == "big") Assert.Contains(roads, n => n.Asset.Id.Contains("One-Way"));
        }

        private static bool Same(float3 a, float3 b) => math.distancesq(a.xz, b.xz) < 1e-6f;

        [Fact]
        public void SameSeedSamePlan()
        {
            var a = new EskinitaLayer().Plan(Input("bent", "looban", 5), CancellationToken.None);
            var b = new EskinitaLayer().Plan(Input("bent", "looban", 5), CancellationToken.None);
            Assert.Equal(a.Objects.Count, b.Objects.Count);
            for (int i = 0; i < a.Objects.Count; i++) { Assert.Equal(a.Objects[i].Position, b.Objects[i].Position); Assert.Equal(a.Objects[i].Asset.Id, b.Objects[i].Asset.Id); }
        }

        /// <summary>Placemaker's own passes (harmony, safety, zone guard, declutter) must leave the settlement whole.</summary>
        [Theory, InlineData("bent", "looban"), InlineData("ell", "edge"), InlineData("block", "relocation"), InlineData("strip", "roadside")]
        public void SurvivesPlacemakersPipeline(string shape, string preset)
        {
            var input = Input(shape, preset, 7);
            var recipe = new Recipe { Id = EskinitaLayer.LayerId, Root = new RecipeStep { Layer = EskinitaLayer.LayerId, Settings = input.Settings, Seed = 7 } };
            var done = Composer.Compose(recipe, input.Shape, input.Site, CancellationToken.None);
            Assert.False(done.HasErrors);
            var plan = Assert.Single(done.Layers);
            Read(input, plan, out _, out var lots);
            int planned = 0; foreach (var s in plan.Stats) if (s.Key == "Placemaker.Eskinita.Stat.Homes") planned = (int)s.Value;
            Assert.Equal(planned, lots.Count);
            // Homes have no size in Placemaker's catalog (buildings are not catalogued): declutter must keep them all the same.
            var sizes = new Dictionary<string, AssetInfo>();
            Placemaker.Core.Build.Declutter.Run(done, sizes);
            Read(input, plan, out _, out lots);
            Assert.Equal(planned, lots.Count);
            Assert.Empty(done.Footprints);   // loose: no owner lot over the homes
            Assert.Empty(done.ZoneBlockers);
        }

        [Fact]
        public void KeepsOffBuildingsAndWater()
        {
            var input = Input("big", "looban", 3);
            input.Site.Obstacles.Add(new Obstacle { A = new float2(180, 120), B = new float2(228, 120), C = new float2(228, 168), D = new float2(180, 168) });
            input.Site.WaterDepthAt = p => p.x < 60 && p.y > 200 ? 2f : 0f;
            var plan = new EskinitaLayer().Plan(input, CancellationToken.None);
            Read(input, plan, out var segs, out var lots);
            var house = Box.Of(new float2(204, 144), new float2(0, 1), new float2(24, 24));
            foreach (var l in lots) { Assert.False(Geo.Overlap(l.Grow(-0.2f), house)); Assert.False(l.Center.x < 60 && l.Center.y > 200); }
            foreach (var s in segs) Assert.True(Geo.BoxSeg(house, s.A, s.B) >= s.Half);
        }

        [Fact]
        public void EveryTextExists()
        {
            string json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "../../../../Lang/en-US.json"));
            var g = new EskinitaLayer();
            foreach (var c in g.Controls)
            {
                Assert.Contains("\"" + c.LabelKey + "\"", json);
                if (c.TooltipKey != "") Assert.Contains("\"" + c.TooltipKey + "\"", json);
                foreach (var o in c.Options) Assert.Contains("\"" + o.LabelKey + "\"", json);
            }
            foreach (var p in g.Presets) Assert.Contains("\"" + p.LabelKey + "\"", json);
        }

        [Theory, InlineData("block", 1), InlineData("block", 7), InlineData("bent", 1), InlineData("bent", 7), InlineData("bent", 99), InlineData("ell", 7), InlineData("big", 1), InlineData("big", 7), InlineData("big", 99)]
        public void OneAxisHasNoParallelRoads(string shape, uint seed)
        {
            foreach (string preset in new[] { "slanted", "spine" })
            {
                var input = Input(shape, preset, seed);
                Read(input, new EskinitaLayer().Plan(input, CancellationToken.None), out var segs, out _);
                segs.RemoveAll(s => s.Half > 7.9f);
                // Degrees from the lanes' own direction, which is square to the street outside.
                float2 e = math.normalize(Ring(shape)[1] - Ring(shape)[0]);
                float Off(Seg s) { float2 d = s.B - s.A; float g = math.degrees(math.atan2(d.y, d.x) - math.atan2(e.y, e.x)); g %= 180f; if (g > 90f) g -= 180f; if (g <= -90f) g += 180f; return g; }
                var cross = new List<(float angle, float2 at, float2 dir)>(); int lanes = 0;
                foreach (var s in segs)
                {
                    float g = Off(s);
                    if (math.abs(g) > 50f) { if (s.Road) lanes++; continue; }
                    float2 dir = math.normalize(s.B - s.A); bool same = false;
                    foreach (var c in cross) if (math.abs(math.dot(s.A - c.at, new float2(-c.dir.y, c.dir.x))) < 0.3f && math.abs(math.dot(s.B - c.at, new float2(-c.dir.y, c.dir.x))) < 0.3f) same = true;
                    if (!same) cross.Add((g, s.A, dir));
                }
                Assert.True(lanes > 0 && cross.Count > 0, preset);
                if (preset == "spine") { Assert.True(cross.Count == 1, "cross streets: " + cross.Count); continue; }
                for (int i = 0; i < cross.Count; i++)
                    for (int j = i + 1; j < cross.Count; j++)
                        Assert.True(math.abs(cross[i].angle - cross[j].angle) > 0.1f, $"parallel cross streets {cross[i].angle} {cross[j].angle} of {cross.Count}");
            }
        }

        /// <summary>Not a check: writes plan pictures when ESKINITA_SVG names a folder.</summary>
        [Fact]
        public void Pictures()
        {
            string dir = Environment.GetEnvironmentVariable("ESKINITA_SVG");
            if (string.IsNullOrEmpty(dir)) return;
            foreach (var (shape, preset) in new[] { ("bent", "looban"), ("bent", "magulo"), ("bent", "blocks"), ("bent", "slanted"), ("bent", "spine"), ("big", "slanted"), ("big", "magulo"), ("ell", "edge"), ("strip", "roadside"), ("block", "relocation"), ("small", "looban") })
            {
                var input = Input(shape, preset, 7);
                var t = Stopwatch.StartNew();
                var plan = new EskinitaLayer().Plan(input, CancellationToken.None);
                t.Stop();
                Read(input, plan, out var segs, out var lots);
                var ring = Ring(shape);
                float lotArea = 0; foreach (var l in lots) lotArea += l.Half.x * l.Half.y * 4;
                var small = Shacks(plan); foreach (var b in small) lotArea += b.Half.x * b.Half.y * 4;
                float2 lo = ring[0], hi = ring[0]; foreach (var p in ring) { lo = math.min(lo, p); hi = math.max(hi, p); }
                lo -= 26; hi += 14;
                var sb = new StringBuilder();
                string F(float f) => f.ToString("0.##", CultureInfo.InvariantCulture);
                string P(float2 p) => F(p.x - lo.x) + "," + F(hi.y - p.y);
                sb.Append($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 {F(hi.x - lo.x)} {F(hi.y - lo.y)}' width='{F((hi.x - lo.x) * 3)}'><rect width='100%' height='100%' fill='#8fa57b'/><polygon fill='#b49c78' points='{string.Join(" ", Array.ConvertAll(ring, P))}'/>");
                foreach (var s in segs) sb.Append($"<line x1='{F(s.A.x - lo.x)}' y1='{F(hi.y - s.A.y)}' x2='{F(s.B.x - lo.x)}' y2='{F(hi.y - s.B.y)}' stroke='{(s.Half > 6 ? "#4b4f55" : s.Road ? "#8d8f92" : "#e9ddb8")}' stroke-width='{F(s.Half * 2)}' stroke-linecap='round'/>");
                foreach (var o in plan.Objects)
                {
                    if (o.Category != HomePool.Category) continue;
                    var h = Array.Find(Homes, x => x.Prefab == o.Asset.Id);
                    var b = Box.Of(o.Position.xz, new float2(math.sin(o.Yaw), math.cos(o.Yaw)), new float2(h.Width, h.Depth) * 4f);
                    sb.Append($"<polygon points='{P(b.Corner(0))} {P(b.Corner(1))} {P(b.Corner(2))} {P(b.Corner(3))}' fill='{(h.Store ? "#e8b52f" : h.Floors > 3 ? "#7d4a35" : h.Floors > 2 ? "#a5583a" : "#c0765a")}' stroke='#3b2a22' stroke-width='.35'/>");
                    float2 f = b.Center + b.Z * (b.Half.y - 0.8f);
                    sb.Append($"<circle cx='{F(f.x - lo.x)}' cy='{F(hi.y - f.y)}' r='.7' fill='#fff'/>");
                }
                foreach (var b in small) sb.Append($"<polygon points='{P(b.Corner(0))} {P(b.Corner(1))} {P(b.Corner(2))} {P(b.Corner(3))}' fill='#9a9084' stroke='#3b2a22' stroke-width='.3'/>");
                foreach (var n in plan.Nets) if (n.Asset.Id.Contains("One-Way")) { float2 m = (n.A.xz + n.D.xz) / 2, d = math.normalize(n.D.xz - n.A.xz), q = Geo.Perp(d); sb.Append($"<polygon fill='#ffe27a' points='{P(m + d * 1.6f)} {P(m - d + q)} {P(m - d - q)}'/>"); }
                foreach (var o in plan.Objects) if (o.Role == ObjectRole.Tree) sb.Append($"<circle cx='{F(o.Position.x - lo.x)}' cy='{F(hi.y - o.Position.z)}' r='2.6' fill='#3f6b3a' fill-opacity='.85'/>");
                foreach (var s in plan.Surfaces) sb.Append($"<polygon fill='#4f7f6a' stroke='#fff' stroke-width='.5' points='{string.Join(" ", Array.ConvertAll(s.Ring, p => P(p.xz)))}'/>");
                sb.Append("</svg>");
                // For the renders: every net and object with its place.
                var nets = segs.ConvertAll(s => string.Format(CultureInfo.InvariantCulture, "[{0},{1},{2},{3},{4},{5}]", s.A.x, s.A.y, s.B.x, s.B.y, s.Half, s.Road ? 1 : 0));
                var things = plan.Objects.ConvertAll(o => string.Format(CultureInfo.InvariantCulture, "[\"{0}\",{1},{2},{3}]", o.Role == ObjectRole.Tree ? "tree" : o.Asset.Id, o.Position.x, o.Position.z, o.Yaw));
                string js = "{\"nets\":[" + string.Join(",", nets) + "],\"objects\":[" + string.Join(",", things) + "]}";
                File.WriteAllText(Path.Combine(dir, shape + "-" + preset + ".json"), js);
                File.WriteAllText(Path.Combine(dir, shape + "-" + preset + ".svg"), sb.ToString());
                int hh = 0; foreach (var s in plan.Stats) if (s.Key.EndsWith("Households")) hh = (int)s.Value;
                File.AppendAllText(Path.Combine(dir, "stats.txt"), $"{shape}-{preset}: {Geo.Area(ring) / 1e4:0.00} ha, {lots.Count} homes, {small.Count} shacks, {hh} households, built up {lotArea / Geo.Area(ring) * 100:0}%, {t.ElapsedMilliseconds} ms, issues {string.Join(",", plan.Issues.ConvertAll(i => i.Key))}\n");
            }
        }
    }
}
