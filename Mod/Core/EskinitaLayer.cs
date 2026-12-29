// Eskinita: the "Informal settlement" type in Placemaker's Make row. Turns Placemaker's area into planner input and the
// settlement into Placemaker's plan. Loose: what it builds is ordinary city content (roads are roads, homes are homes).
using System;
using System.Collections.Generic;
using Placemaker.Core;
using Placemaker.Core.Layers.Common;
using Unity.Mathematics;

namespace Eskinita.Core
{
    [AreaGenerator(410, Group = "roads", Loose = true)]
    public sealed class EskinitaLayer : LayerBase
    {
        public const string LayerId = "eskinita";
        /// <summary>The base game's small pier: the alleys over the water.</summary>
        private const string Pier = "LeisurePier01Small01";
        protected override string Area => "Eskinita";
        public override string Id => LayerId;
        public override string Icon => "Media/Game/Icons/Zones.svg";
        public override LayerKind Kind => LayerKind.Fill;
        public override float MinArea => 1200f;
        public override float MaxArea => 600_000f;
        protected override float ObjectsPerHectare => 1500f;

        private static readonly Dictionary<string, (string id, string[] fallbacks, float width)> LaneNets =
            new Dictionary<string, (string, string[], float)>(StringComparer.Ordinal)
            {
                // Pedestrian streets admit service and emergency vehicles only.
                ["foot"] = ("Pedestrian Street Small", new[] { "Alley", "Gravel Road" }, 8f),
                ["alley"] = ("Alley", new[] { "Pedestrian Street Small", "Gravel Road" }, 8f),
                ["dirt"] = ("Gravel Road", new[] { "Alley", "Pedestrian Street Small" }, 8f),
            };

        protected override void DefineControls(ControlSet c)
        {
            c.Choice("style", "organic", ControlTier.Essential, "layout", "grid", "skewed", "spine", "organic", "messy").Tip();
            c.Choice("grouping", "packed", ControlTier.Essential, "layout", "packed", "mixed", "loose").Tip();
            c.Slider("density", 97, 40, 100, 1, "%", ControlTier.Essential, "layout").Tip();
            c.Slider("winding", 80, 0, 100, 5, "%", ControlTier.Essential, "layout").When("style=organic|messy").Tip();
            c.Slider("maxFloors", 4, 1, 6, 1, "count", ControlTier.Essential, "layout").Tip();
            c.Slider("stores", 12, 0, 50, 1, "%", ControlTier.Essential, "layout").Tip();
            c.Choice("lane", "tight", ControlTier.Essential, "layout", "tight", "narrow", "foot", "alley", "dirt").Tip();
            c.Choice("look", "decals", ControlTier.Essential, "layout", "decals", "road").When("lane=tight|narrow").Tip();
            c.Slider("wear", 60, 0, 100, 5, "%", ControlTier.More, "layout").When("lane=tight|narrow&look=decals").Tip();
            c.Toggle("realvision", true, ControlTier.More, "layout").Tip();
            c.Slider("pathEvery", 44, 20, 100, 4, "m", ControlTier.More, "layout").Tip();
            c.Slider("linkEvery", 130, 60, 300, 10, "m", ControlTier.More, "layout").Tip();
            c.Slider("angle", 0, -90, 90, 5, "deg", ControlTier.More, "layout").Tip();
            c.Toggle("secondRow", true, ControlTier.More, "layout").Tip();
            c.Toggle("infill", true, ControlTier.More, "layout").Tip();
            c.Toggle("courts", false, ControlTier.More, "layout").Tip();
            c.Toggle("slopes", true, ControlTier.More, "layout").Tip();
            c.Toggle("stilts", true, ControlTier.More, "layout").Tip();
            c.Slider("waterDepth", 8, 1, 10, 0.5, "m", ControlTier.More, "layout").When("stilts").Tip();
            c.Toggle("lamps", true, ControlTier.More, "layout").Tip();
            c.Slider("trees", 14, 0, 40, 1, "count", ControlTier.More, "layout").Tip();
            c.Toggle("dirtGround", true, ControlTier.More, "layout").Tip();
            foreach (var id in new[] { "style", "grouping", "look", "wear", "realvision", "angle", "lane", "secondRow", "linkEvery", "dirtGround", "infill", "slopes", "stilts", "waterDepth" }) c.Fixed(id);
            c.RandomRange("density", 80, 100);
            c.RandomRange("stores", 5, 20);
        }

        protected override void DefinePresets()
        {
            Preset("looban", ("density", 96.0), ("winding", 100.0), ("maxFloors", 4.0), ("stores", 10.0), ("lane", "tight"));
            Preset("magulo", ("style", "messy"), ("density", 98.0), ("winding", 100.0), ("maxFloors", 4.0), ("stores", 12.0), ("lane", "tight"), ("wear", 90.0), ("trees", 18.0));
            Preset("roadside", ("density", 94.0), ("winding", 50.0), ("maxFloors", 4.0), ("stores", 30.0), ("lane", "alley"), ("courts", false));
            Preset("scattered", ("grouping", "loose"), ("density", 98.0), ("winding", 90.0), ("maxFloors", 4.0), ("stores", 12.0), ("lane", "tight"), ("wear", 80.0));
            Preset("edge", ("style", "messy"), ("grouping", "loose"), ("density", 65.0), ("winding", 100.0), ("maxFloors", 3.0), ("stores", 6.0), ("lane", "narrow"), ("wear", 80.0), ("pathEvery", 52.0));
            Preset("blocks", ("style", "grid"), ("density", 98.0), ("maxFloors", 4.0), ("stores", 14.0), ("lane", "narrow"), ("wear", 35.0));
            Preset("slanted", ("style", "skewed"), ("density", 98.0), ("maxFloors", 4.0), ("stores", 12.0), ("lane", "tight"), ("wear", 60.0));
            Preset("spine", ("style", "spine"), ("density", 98.0), ("maxFloors", 4.0), ("stores", 12.0), ("lane", "tight"), ("wear", 60.0));
            Preset("relocation", ("style", "grid"), ("grouping", "loose"), ("density", 100.0), ("winding", 0.0), ("maxFloors", 3.0), ("stores", 8.0), ("lane", "alley"), ("pathEvery", 60.0), ("dirtGround", false));
        }

        protected override void PlanCore(LayerContext ctx)
        {
            bool wantNarrow = ctx.S("lane") == "narrow" || ctx.S("lane") == "tight";
            var narrow = wantNarrow ? LanePool.Narrow : null;
            bool bare = narrow != null && ctx.S("look") == "decals";
            float tightWidth = narrow == null || ctx.S("lane") != "tight" ? 0f : bare ? narrow.TightBareWidth : narrow.TightWidth;
            bool tight = tightWidth > 0f, thinPath = bare && narrow.FootpathWidth > 0f;
            var lane = LaneNets.TryGetValue(ctx.S("lane"), out var ln) ? ln : LaneNets["foot"];
            var ring = ctx.Input.Shape.Ring2D();
            bool stilts = ctx.B("stilts");
            var homes = stilts ? HomePool.Homes : new List<HomeType>(HomePool.Homes).FindAll(h => !h.Stilts);
            var infill = !ctx.B("infill") ? new List<InfillType>() : new List<InfillType>(HomePool.Infill).FindAll(i => stilts || !i.Stilts);
            var input = new SettlementInput
            {
                Style = ctx.S("style") == "grid" ? LayoutStyle.Grid : ctx.S("style") == "skewed" ? LayoutStyle.Skewed : ctx.S("style") == "spine" ? LayoutStyle.Spine : ctx.S("style") == "messy" ? LayoutStyle.Messy : LayoutStyle.Organic, Ring = ring, Seed = ctx.Seed, Homes = homes, Infill = infill, FollowSlopes = ctx.B("slopes"), DeepestWater = stilts ? ctx.Raw("waterDepth") : 0f,
                Kerb = bare ? LanePool.Kerb : null, LaneWidth = narrow != null ? NetWidth(ctx.Site, NarrowLanes.Name(tight, true, bare), tight ? tightWidth : narrow.Width) : NetWidth(ctx.Site, lane.id, lane.width), PathWidth = thinPath ? NetWidth(ctx.Site, NarrowLanes.Footpath, narrow.FootpathWidth) : NetWidth(ctx.Site, "Pavement Path", 3f), Lamps = ctx.B("lamps"),
                Density = ctx.Raw("density") / 100f, Winding = ctx.Raw("winding") / 100f, StoreShare = ctx.Raw("stores") / 100f,
                Grouping = ctx.S("grouping") == "loose" ? Grouping.Loose : ctx.S("grouping") == "mixed" ? Grouping.Mixed : Grouping.Packed,
                MaxFloors = ctx.I("maxFloors"), PathEvery = ctx.Raw("pathEvery"), LinkEvery = ctx.Raw("linkEvery"), Angle = ctx.Raw("angle"),
                Trees = ctx.Raw("trees"), SecondRow = ctx.B("secondRow"), Courts = ctx.B("courts"),
                Height = ctx.H, Water = ctx.Site?.WaterDepthAt ?? (_ => 0f),
            };
            if (ctx.Site != null)
            {
                foreach (var n in ctx.Site.NearbyNets)
                {
                    var pts = new float2[9];
                    for (int i = 0; i < 9; i++) pts[i] = Bezier(n.A.xz, n.B.xz, n.C.xz, n.D.xz, i / 8f);
                    input.Existing.Add(new SitePath { Points = pts, Half = math.max(1f, n.Width * 0.5f), Road = n.Category == NetCategory.Road, Id = n.ExternalId });
                }
                foreach (var o in ctx.Site.Obstacles)
                {
                    float2 c = (o.A + o.B + o.C + o.D) * 0.25f, x = o.B - o.A, z = o.D - o.A;
                    if (math.lengthsq(x) < 0.01f || math.lengthsq(z) < 0.01f) continue;
                    input.Blocked.Add(Box.Of(c, math.normalize(z), new float2(math.length(x), math.length(z)) * 0.5f));
                }
            }
            foreach (var p in ctx.Input.Reserved.Polygons)
            {
                float2 lo = p[0], hi = p[0];
                foreach (var q in p) { lo = math.min(lo, q); hi = math.max(hi, q); }
                input.Blocked.Add(Box.Of((lo + hi) * 0.5f, new float2(0f, 1f), (hi - lo) * 0.5f));
            }

            input.PierWidth = math.clamp(NetWidth(ctx.Site, Pier, 3f), 2f, 6f);
            var s = SettlementPlanner.Plan(input, ctx.Cancel);

            float deck = float.MinValue;   // one level for all boardwalks: just over the highest water under them
            foreach (var n in s.Nets) if (n.Deck) foreach (var p in new[] { n.A, n.B }) deck = math.max(deck, ctx.H(p) + input.Water(p) + Posts.OverWater);
            foreach (var n in s.Nets)
            {
                if (n.Deck)
                {
                    float Level(float2 p) => input.Water(p) > 0.2f ? deck : math.min(deck, ctx.H(p) + 0.1f);
                    float ya = Level(n.A), yb = Level(n.B); float3 a = new float3(n.A.x, ya, n.A.y), d = new float3(n.B.x, yb, n.B.y);
                    ctx.Plan.Nets.Add(new PlannedNet { A = a, B = math.lerp(a, d, 1f / 3f), C = math.lerp(a, d, 2f / 3f), D = d, Role = NetRole.Pathway, Asset = new AssetRef(Pier), Category = AssetCategories.NetPier, FollowTerrain = false });
                    continue;
                }
                var net = n.Road
                    ? ctx.StraightNet(n.A, n.B, NetRole.Alley, narrow == null ? new AssetRef(lane.id, lane.fallbacks)
                        : new AssetRef(NarrowLanes.Name(tight, n.OneWay, bare)))
                    : ctx.StraightNet(n.A, n.B, NetRole.Pathway, new AssetRef(thinPath ? NarrowLanes.Footpath : "Pavement Path"));
                net.StartAttach = n.AttachA; net.EndAttach = n.AttachB;
            }
            bool pack = ctx.B("realvision");
            if (bare) Dress(ctx, s, pack, input.LaneWidth, thinPath ? input.PathWidth : 0f, ctx.Raw("wear") / 100f);
            foreach (var l in s.Lamps) ctx.Object(l.Center, math.atan2(l.Z.x, l.Z.y), ObjectRole.Lamp, new AssetRef(""), 1u, -1, AssetCategories.Lamp);
            if (wantNarrow && narrow == null && homes.Count > 0) ctx.Issue(IssueSeverity.Info, "Placemaker.Eskinita.Issue.NoNarrow");
            int stores = 0, households = 0; uint v = ctx.Seed;
            foreach (var h in s.Homes)
            {
                ctx.Object(h.Lot.Center, math.atan2(h.Lot.Z.x, h.Lot.Z.y), ObjectRole.Furniture, new AssetRef(h.Type.Stilts ? Posts.Name(h.Type.Prefab, h.Raise) : h.Type.Prefab), v = Hashing.Mix(v, 0x9E37u), -1, HomePool.Category);
                households += h.Type.Households;
                if (h.Type.Store) stores++;
            }
            foreach (var f in s.Infill)
                ctx.Object(f.Type.Wedge ? Wedge.Middle(f.Box) : f.Box.Center, math.atan2(f.Box.Z.x, f.Box.Z.y), ObjectRole.Furniture, new AssetRef(f.Type.Stilts ? Posts.Name(f.Type.Prefab, f.Raise) : f.Type.Prefab), v = Hashing.Mix(v, 0x51Cu), -1, HomePool.InfillCategory);
            foreach (var c in s.Courts)
            {
                DressCourt(ctx, c, pack, ctx.Raw("wear") / 100f);
                ctx.Object(c.Center - c.X * (c.Half.x - 1.2f), math.atan2(c.X.x, c.X.y), ObjectRole.Furniture, new AssetRef(""), 1u, -1, AssetCategories.SportsBasketball);
            }
            foreach (var p in s.Trees)
                ctx.Object(p, (v & 1023) * 0.00614f, ObjectRole.Tree, new AssetRef(""), v = Hashing.Mix(v, 0x7EEu), 2 + (int)(v % 2));
            if (ctx.B("dirtGround"))
                ctx.Plan.Paint.Add(new PlannedPaint { Ring = Placemaker.Core.Geometry.Poly.To3D(ring, ctx.G), Layer = TerrainMaterials.Dirt, Strength = 0.85f, Feather = 3f, Noise = 1.5f, Seed = ctx.Seed });

            ctx.Stat("Placemaker.Eskinita.Stat.Homes", s.Homes.Count, Keys.UnitCount);
            ctx.Stat("Placemaker.Eskinita.Stat.Infill", s.Infill.Count, Keys.UnitCount);
            ctx.Stat("Placemaker.Eskinita.Stat.Households", households, Keys.UnitCount);
            ctx.Stat("Placemaker.Eskinita.Stat.People", math.round(households * People.AverageFamily), Keys.UnitCount);
            ctx.Stat("Placemaker.Eskinita.Stat.Stores", stores, Keys.UnitCount);
            ctx.Stat("Placemaker.Eskinita.Stat.Lanes", math.round(s.LaneLength), Keys.UnitM);
            ctx.Stat(Keys.StatPathLength, math.round(s.PathLength), Keys.UnitM);

            if (homes.Count == 0) ctx.Issue(IssueSeverity.Error, "Placemaker.Eskinita.Issue.NoHomes");
            else if (s.Homes.Count == 0 && s.Infill.Count == 0) ctx.Issue(IssueSeverity.Error, Keys.NoSpace);
            else
            {
                bool themed = false;
                foreach (var h in homes) themed |= h.Themed;
                if (!themed) ctx.Issue(IssueSeverity.Warning, "Placemaker.Eskinita.Issue.StandIns");
            }
            if (s.Nets.Count > 0 && s.Entrances == 0) ctx.Issue(IssueSeverity.Warning, "Placemaker.Eskinita.Issue.NoEntrance");
            else if (s.CutOff > 0) ctx.Issue(IssueSeverity.Warning, "Placemaker.Eskinita.Issue.CutOff", s.CutOff);
        }

        /// <summary>
        /// The look of an invisible lane: a strip of worn concrete, then decals in layers (paving scars, dirty edges, cracks, oil,
        /// puddles, litter). RealVision decals where installed, else whatever the playset has of the same kind. Decals only
        /// colour the ground: homes cover what reaches under them.
        /// </summary>
        private static void Dress(LayerContext ctx, Settlement s, bool pack, float width, float path, float wear)
        {
            var rng = ctx.Rng("lane dressing");
            uint v = ctx.Seed;
            void Put(float2 p, float2 along, GroundKind kind, string category, float2 jitter, float turn)
            {
                p += along * rng.NextFloat(-jitter.x, jitter.x) + Geo.Perp(along) * rng.NextFloat(-jitter.y, jitter.y);
                var fit = new List<GroundDecal>();
                foreach (var d in Ground(pack)) if (d.Kind == kind) fit.Add(d);
                var pick = fit.Count > 0 && rng.NextFloat() < 0.85f ? fit[rng.NextInt(fit.Count)] : null;
                // The long side of a decal is its x axis: lay it along the lane, either way round.
                float2 z = Geo.Perp(along) * (rng.NextBool() ? 1f : -1f);
                float yaw = math.atan2(z.x, z.y) + math.radians(rng.NextFloat(-turn, turn));
                ctx.Object(p, yaw, ObjectRole.Decal, new AssetRef(pick?.Prefab ?? ""), v = Hashing.Mix(v, 0xDECu), -1, category);
            }
            foreach (var n in s.Nets)
            {
                if (!n.Road) continue;
                float length = math.distance(n.A, n.B);
                float2 t = (n.B - n.A) / length, side = Geo.Perp(t) * (width * 0.5f + 0.15f), end = t * (width * 0.35f);
                ctx.Surface(new[] { n.A - end - side, n.B + end - side, n.B + end + side, n.A - end + side }, SurfaceRole.Paving, new AssetRef(pack ? LanePool.Surface : ""));
                for (float at = rng.NextFloat(0f, 5f); at < length; at += rng.NextFloat(6f, 11f) / math.max(0.25f, wear))
                {
                    float2 p = n.A + t * at;
                    float r = rng.NextFloat();
                    if (r < 0.34f) Put(p, t, GroundKind.Paving, AssetCategories.DecalCracks, new float2(1f, 0.5f), 6f);
                    else if (r < 0.58f) Put(p + side * (rng.NextBool() ? 0.9f : -0.9f), t, GroundKind.Edge, AssetCategories.DecalDirt, new float2(1f, 0.2f), 3f);
                    else if (r < 0.7f) Put(p, t, GroundKind.Stain, AssetCategories.DecalPuddles, new float2(1f, 1f), 40f);
                    else if (r < 0.76f) Put(p, t, GroundKind.Drain, AssetCategories.DecalPuddles, new float2(1f, 1f), 4f);
                    else if (r < 0.9f) ctx.Object(p + side * rng.NextFloat(-0.8f, 0.8f), rng.NextFloat(0f, 6.28f), ObjectRole.Decal, new AssetRef(""), v = Hashing.Mix(v, 0xDECu), -1, AssetCategories.DecalLitter);
                    else ctx.Object(p, rng.NextFloat(0f, 6.28f), ObjectRole.Decal, new AssetRef(""), v = Hashing.Mix(v, 0xDECu), -1, AssetCategories.DecalCracks);
                }
            }
            foreach (var n in s.Nets)   // the walking alleys: bare concrete, cracks, litter
            {
                if (n.Road || n.Deck || path <= 0f) continue;
                float length = math.distance(n.A, n.B);
                float2 t = (n.B - n.A) / length, side = Geo.Perp(t) * (path * 0.5f + 0.1f), end = t * (path * 0.3f);
                ctx.Surface(new[] { n.A - end - side, n.B + end - side, n.B + end + side, n.A - end + side }, SurfaceRole.Paving, new AssetRef(pack ? LanePool.Surface : ""));
                for (float at = rng.NextFloat(0f, 9f); at < length; at += rng.NextFloat(9f, 16f) / math.max(0.25f, wear))
                    ctx.Object(n.A + t * at, rng.NextFloat(0f, 6.28f), ObjectRole.Decal, new AssetRef(""), v = Hashing.Mix(v, 0xDECu), -1, rng.NextBool() ? AssetCategories.DecalCracks : AssetCategories.DecalLitter);
            }
            foreach (var n in s.Nets)   // trodden dirt around the footpaths
                if (!n.Road && !n.Deck && rng.NextFloat() < wear * 0.5f) Put((n.A + n.B) * 0.5f, math.normalize(n.B - n.A), GroundKind.Dirt, AssetCategories.DecalDirt, new float2(2f, 2f), 25f);
            foreach (var k in s.Kerbs)
                ctx.Object(k.Center, math.atan2(k.Z.x, k.Z.y), ObjectRole.Furniture, new AssetRef(LanePool.Kerb.Prefab), v = Hashing.Mix(v, 0xCEBu), -1, HomePool.InfillCategory);
        }

        /// <summary>A court's slab: the lanes' worn concrete by name (an automatic pick can be grass), old patches, cracks, stains, dirt along the edges.</summary>
        private static void DressCourt(LayerContext ctx, in Box court, bool pack, float wear)
        {
            const float Widest = 10f;   // a longer decal would reach far beyond the slab
            var rng = ctx.Rng("court dressing"); uint v = Hashing.Mix(ctx.Seed, (uint)(court.Center.x * 31f + court.Center.y * 17f));
            float2 middle = court.Center, x = court.X, z = court.Z, half = court.Half;
            ctx.Surface(new[] { court.Corner(0), court.Corner(1), court.Corner(2), court.Corner(3) }, SurfaceRole.Paving, new AssetRef(pack ? LanePool.Surface : ""));
            void Put(float2 at, float yaw, GroundKind kind, string category)
            {
                var fit = new List<GroundDecal>();
                foreach (var d in Ground(pack)) if (d.Kind == kind && d.Length <= Widest) fit.Add(d);
                ctx.Object(at, yaw, ObjectRole.Decal, new AssetRef(fit.Count > 0 ? fit[rng.NextInt(fit.Count)].Prefab : ""), v = Hashing.Mix(v, 0xC0u), -1, category);
            }
            float2 Spot(float inside) => middle + x * rng.NextFloat(-1f, 1f) * (half.x - inside) + z * rng.NextFloat(-1f, 1f) * (half.y - inside);
            float along = math.atan2(z.x, z.y); int worn = 1 + (int)math.round(wear * 3f);
            for (int i = 0; i < worn; i++) Put(Spot(4f), along + (rng.NextBool() ? math.PI : 0f), GroundKind.Paving, AssetCategories.DecalCracks);
            for (int i = 0; i < 2 + worn * 2; i++) ctx.Object(Spot(1f), rng.NextFloat(0f, 6.28f), ObjectRole.Decal, new AssetRef(""), v = Hashing.Mix(v, 0xC1u), -1, AssetCategories.DecalCracks);
            for (int i = 0; i < worn; i++) Put(Spot(3f), rng.NextFloat(0f, 6.28f), GroundKind.Stain, AssetCategories.DecalPuddles);
            foreach (float side in new[] { 1f, -1f }) Put(middle + z * side * (half.y - 0.6f), side > 0f ? along : along + math.PI, GroundKind.Edge, AssetCategories.DecalDirt);
            for (int i = 0; i < worn; i++) ctx.Object(Spot(0.5f), rng.NextFloat(0f, 6.28f), ObjectRole.Decal, new AssetRef(""), v = Hashing.Mix(v, 0xC2u), -1, AssetCategories.DecalLitter);
        }

        /// <summary>
        /// The pack's decals, unless the player switched them off: a city without them opens unchanged for people who do not have
        /// the pack. Placemaker's own picks never take the pack's ground textures, so nothing else has to be filtered.
        /// </summary>
        private static IReadOnlyList<GroundDecal> Ground(bool pack) => pack ? LanePool.Decals : Array.Empty<GroundDecal>();

        private static float NetWidth(SiteContext site, string id, float fallback) =>
            site?.Assets != null && site.Assets.TryGetValue(id, out var i) && i.NetWidth > 0.5f ? i.NetWidth : fallback;

        private static float2 Bezier(float2 a, float2 b, float2 c, float2 d, float t)
        {
            float u = 1f - t;
            return a * (u * u * u) + b * (3f * u * u * t) + c * (3f * u * t * t) + d * (t * t * t);
        }
    }
}
