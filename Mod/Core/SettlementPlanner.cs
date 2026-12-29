// Eskinita: the settlement planner. Pure geometry: no game types, no Placemaker types.
//
// The layout follows from three measured rules of CS2 (decompiled from the player's own version):
//  1. A home works (power, water, sewage, garbage, fire, ambulance, residents) only while the FRONT of its lot is within
//     8.4 m of the edge of a road (RoadConnectionSystem). A footpath does not count.
//  2. The game reserves the whole lot (8 m cells) minus 0.4 m, whatever the size of the mesh. Lots may touch.
//  3. Pieces of road and path join only where they share a node.
// So the lanes carry everything, and what lies between them is filled from both sides: deep clusters (one building, many
// shanties with their own passages) where there is room, small homes in two rows elsewhere (a second row's front is 7.75 m
// from the lane, inside rule 1), and a footpath down the middle.
//
// Nothing is a grid: lanes are drawn in a warped space, so they bend, pinch and spread, and the passages of neighbouring
// blocks are half a step apart, so they meet the lanes in T-junctions.
using System;
using System.Collections.Generic;
using System.Threading;
using Unity.Mathematics;
using Random = Unity.Mathematics.Random;

namespace Eskinita.Core
{
    public sealed class SitePath { public float2[] Points; public float Half; public bool Road; public long Id; }

    /// <summary>How the houses of a lot stand: wall to wall, apart with crooked passages, or both side by side.</summary>
    public enum Grouping { Packed, Mixed, Loose }

    /// <summary>Grid: straight blocks. Skewed: straight parallel lanes, but no two cross streets are parallel. Spine: straight parallel lanes and one cross street. Organic: lanes bend, pinch and spread. Messy: the same, much stronger, with dead ends and shacks at any angle.</summary>
    public enum LayoutStyle { Grid, Organic, Messy, Skewed, Spine }

    public sealed class SettlementInput
    {
        public LayoutStyle Style = LayoutStyle.Organic;
        /// <summary>Straight lanes, whatever the cross streets do.</summary>
        public bool Straight => Style == LayoutStyle.Grid || Style == LayoutStyle.Skewed || Style == LayoutStyle.Spine;
        public float2[] Ring;
        public List<SitePath> Existing = new List<SitePath>();
        public List<Box> Blocked = new List<Box>();
        public Func<float2, float> Height = _ => 0f;
        public Func<float2, float> Water = _ => 0f;
        public IReadOnlyList<HomeType> Homes = Array.Empty<HomeType>();
        public IReadOnlyList<InfillType> Infill = Array.Empty<InfillType>();
        public uint Seed = 1;

        /// <summary>Kerb pieces along the lanes; null = none.</summary>
        public InfillType Kerb;
        public float LaneWidth = 8f, PathWidth = 3f;
        /// <summary>0..1: 1 = wall to wall, lower leaves yards between the homes.</summary>
        public float Density = 0.9f;
        /// <summary>0..1: how much the lanes bend.</summary>
        public float Winding = 0.6f;
        public float PathEvery = 44f, LinkEvery = 130f;
        /// <summary>Extra turn of the lanes, degrees.</summary>
        public float Angle;
        public float StoreShare = 0.12f;
        public int MaxFloors = 9;
        public Grouping Grouping = Grouping.Packed;
        public bool SecondRow = true, Courts;
        /// <summary>A lamp post here and there where the homes leave a gap beside a lane.</summary>
        public bool Lamps = true;
        /// <summary>Trees per hectare, only in ground no home could use.</summary>
        public float Trees = 14f;
        /// <summary>Lanes run along slopes instead of straight over them.</summary>
        public bool FollowSlopes = true;
        /// <summary>Homes on posts may stand in water up to this deep.</summary>
        public float DeepestWater = 3f;
        /// <summary>Width of the piers that are the alleys over the water.</summary>
        public float PierWidth = 3f;
    }

    public struct PlacedHome { public HomeType Type; public Box Lot; public int Row; /// <summary>Height of the floor over the ground in the middle, for homes on posts.</summary>
        public float Raise; }
    public struct PlacedInfill { public InfillType Type; public Box Box; public float Raise; }
    public struct NetPiece { public float2 A, B; public bool Road; public long AttachA, AttachB; /// <summary>Roads: cars only from A to B. False = both ways (a dead end or the only way through).</summary>
        public bool OneWay; /// <summary>A boardwalk on posts over water.</summary>
        public bool Deck; }

    public sealed class Settlement
    {
        public readonly List<NetPiece> Nets = new List<NetPiece>();
        public readonly List<PlacedHome> Homes = new List<PlacedHome>();
        public readonly List<Box> Courts = new List<Box>();
        public readonly List<float2> Trees = new List<float2>();
        public readonly List<PlacedInfill> Infill = new List<PlacedInfill>();
        public readonly List<Box> Kerbs = new List<Box>();
        /// <summary>Lamp posts, facing their lane.</summary>
        public readonly List<Box> Lamps = new List<Box>();
        /// <summary>Lanes joined to the city's roads / separate groups of lanes that no city road reaches.</summary>
        public int Entrances, CutOff;
        public float LaneLength, PathLength;
    }

    public static class SettlementPlanner
    {
        /// <summary>The game's reach from a lot's front to a road edge is 8.4 m; the margin covers its curve sampling.</summary>
        public const float Reach = 8.3f;
        public const float Cell = 8f;
        private const float KerbGap = 0.05f, LotSlack = 0.2f;
        /// <summary>Lots reach this far into each other: less than the 0.4 m the game leaves free, so walls meet without a seam.</summary>
        private const float Lap = 0.3f;
        /// <summary>Cells a lot may reach back from its lane.</summary>
        private const int DeepestLot = 4;
        /// <summary>How much more often the player's own groups are tried first.</summary>
        private const float OwnFirst = 4f;
        private const float MinPiece = 10f, MaxFall = 2.5f, MaxPostFall = 5.5f;
        private const float Wet = 0.2f;

        private sealed class Lane
        {
            public int Index; public float S0, S1; public int Group;
            public readonly List<float> Cuts = new List<float>();
            public readonly List<float2> Line = new List<float2>();
        }

        private sealed class Work
        {
            public SettlementInput In; public Settlement Out = new Settlement(); public CancellationToken Stop;
            public int Count; public float2 Origin, U, V; public float Pitch;
            public readonly (float2 k, float2 d, float ph)[] Waves = new (float2, float2, float)[4];
            public readonly List<List<float2>> Links = new List<List<float2>>();
            public readonly List<(float2 a, float2 b, float half, bool road)> Segs = new List<(float2, float2, float, bool)>();
            public readonly Dictionary<long, List<int>> SegGrid = new Dictionary<long, List<int>>(), BoxGrid = new Dictionary<long, List<int>>();
            public readonly List<Box> Boxes = new List<Box>();
            public Random Rng;
            /// <summary>Hills: how far each lane is moved sideways so it keeps its height; [lane + 1, step along it].</summary>
            public float[,] Slide; public float SlideFrom; public const float SlideStep = 4f;
            /// <summary>Some of the area is shallow water, and there are homes on posts for it.</summary>
            public bool Shore; public bool Hilly => Slide != null;
            public readonly List<List<float2>> Walks = new List<List<float2>>();
            /// <summary>Joints of the piers, with the way each looks out: where the network over the water grows on.</summary>
            public readonly List<(float2 at, float2 dir)> Joints = new List<(float2, float2)>();

            private float Slid(float index, float s)
            {
                float a = math.clamp(index + 1f, 0f, Slide.GetLength(0) - 1.001f), b = math.clamp((s - SlideFrom) / SlideStep, 0f, Slide.GetLength(1) - 1.001f);
                int i = (int)a, k = (int)b;
                return math.lerp(math.lerp(Slide[i, k], Slide[i, k + 1], b - k), math.lerp(Slide[i + 1, k], Slide[i + 1, k + 1], b - k), a - i);
            }

            /// <summary>Settlement space (lane number, metres along it) to the ground.</summary>
            public float2 P(float index, float s)
            {
                float2 p = Origin + U * s + V * (index * Pitch + (Slide == null ? 0f : Slid(index, s))), q = p;
                foreach (var w in Waves) q += w.d * math.sin(math.dot(w.k, p) + w.ph);
                return q;
            }

            public void Net(float2 a, float2 b, bool road, long atA = -1, long atB = -1, bool deck = false)
            {
                Out.Nets.Add(new NetPiece { A = a, B = b, Road = road, AttachA = atA, AttachB = atB, Deck = deck });
                AddSeg(a, b, deck ? In.PierWidth * 0.5f : (road ? In.LaneWidth : In.PathWidth) * 0.5f, road);
                if (road) Out.LaneLength += math.distance(a, b); else Out.PathLength += math.distance(a, b);
            }

            public void AddSeg(float2 a, float2 b, float half, bool road)
            {
                Segs.Add((a, b, half, road));
                Put(SegGrid, math.min(a, b) - half - Reach, math.max(a, b) + half + Reach, Segs.Count - 1);
            }

            public void AddBox(Box b) { Boxes.Add(b); Put(BoxGrid, b.Center - b.Radius, b.Center + b.Radius, Boxes.Count - 1); }

            private const float G = 24f;
            private static long Key(int x, int y) => ((long)x << 32) ^ (uint)y;
            private static void Put(Dictionary<long, List<int>> g, float2 lo, float2 hi, int id)
            {
                int2 a = (int2)math.floor(lo / G), b = (int2)math.floor(hi / G);
                for (int x = a.x; x <= b.x; x++) for (int y = a.y; y <= b.y; y++)
                {
                    if (!g.TryGetValue(Key(x, y), out var l)) g[Key(x, y)] = l = new List<int>();
                    l.Add(id);
                }
            }
            public HashSet<int> Near(Dictionary<long, List<int>> g, float2 lo, float2 hi)
            {
                var r = new HashSet<int>();
                int2 a = (int2)math.floor(lo / G), b = (int2)math.floor(hi / G);
                for (int x = a.x; x <= b.x; x++) for (int y = a.y; y <= b.y; y++)
                    if (g.TryGetValue(Key(x, y), out var l)) foreach (int i in l) r.Add(i);
                return r;
            }
        }

        public static Settlement Plan(SettlementInput input, CancellationToken stop)
        {
            var w = new Work { In = input, Stop = stop, Rng = new Random(input.Seed == 0 ? 0x5EEDu : input.Seed) };
            for (int i = 0; i < 4; i++) w.Rng.NextUInt();   // neighbouring seeds start alike
            if (input.Ring == null || input.Ring.Length < 3) return w.Out;
            foreach (var b in input.Blocked) w.AddBox(b);
            foreach (var e in input.Existing)
                for (int i = 0; i + 1 < e.Points.Length; i++) w.AddSeg(e.Points[i], e.Points[i + 1], e.Half, e.Road);

            Orient(w);
            if (input.FollowSlopes) FollowSlopes(w);
            w.Shore = HasShore(w);
            var lanes = Lanes(w);
            stop.ThrowIfCancellationRequested();
            Connect(w, lanes);
            DropCutOff(w, lanes);
            if (w.Shore) Boardwalks(w, lanes);
            stop.ThrowIfCancellationRequested();
            Directions(w.Out.Nets);
            Kerbs(w);
            Fill(w, lanes);
            if (w.Shore) Piers(w);
            Lamps(w);
            stop.ThrowIfCancellationRequested();
            Corners(w);
            Infill(w);
            if (w.Shore) AlongPiers(w);
            if (w.Shore || w.Hilly) OnPosts(w);
            Trees(w);   // last: they take only what no house can use
            return w.Out;
        }

        // ── Lanes ──

        private static void Orient(Work w)
        {
            var ring = w.In.Ring;
            // Lanes run away from the street that borders the site the longest: every lane then has an entrance.
            float2 dir = default; float best = 0f;
            foreach (var e in w.In.Existing)
            {
                if (!e.Road) continue;
                float len = 0f; float2 sum = default;
                for (int i = 0; i + 1 < e.Points.Length; i++)
                {
                    float2 m = (e.Points[i] + e.Points[i + 1]) * 0.5f, d = e.Points[i + 1] - e.Points[i];
                    if (Geo.EdgeDist(m, ring) > e.Half + 12f) continue;
                    len += math.length(d); sum += math.dot(sum, d) < 0f ? -d : d;
                }
                if (len > best && math.lengthsq(sum) > 1f) { best = len; dir = math.normalize(sum); }
            }
            float2 u = w.In.FollowSlopes && AlongHill(w, out float2 level) ? level : best > 0f ? Geo.Perp(dir) : LongAxis(ring);
            math.sincos(math.radians(w.In.Angle), out float sn, out float cs);
            u = new float2(u.x * cs - u.y * sn, u.x * sn + u.y * cs);
            w.U = u; w.V = Geo.Perp(u);
            float2 c = default;
            foreach (var p in ring) c += p;
            w.Origin = c / ring.Length;

            int cells = 1;
            foreach (var h in w.In.Homes) cells = math.max(cells, math.min(DeepestLot, h.Depth));
            float depth = w.In.SecondRow ? math.max(cells * Cell, 2f * Cell - Lap) : Cell;
            w.Pitch = w.In.LaneWidth + w.In.PathWidth + 2f * (KerbGap + (w.In.Kerb != null ? w.In.Kerb.Size.y + 0.1f : 0f) + depth + 0.2f);
            float bend = w.In.Straight ? 0f : math.saturate(w.In.Winding) * (w.In.Style == LayoutStyle.Messy ? 1.35f : 1f);
            for (int i = 0; i < w.Waves.Length; i++)
            {
                float turn = w.Rng.NextFloat(0f, 2f * math.PI), length = i < 2 ? w.Rng.NextFloat(130f, 190f) : w.Rng.NextFloat(60f, 85f);
                math.sincos(turn, out float ws, out float wc);
                math.sincos(turn + w.Rng.NextFloat(0.9f, 2.2f), out float ds, out float dc);
                w.Waves[i] = (new float2(wc, ws) * (2f * math.PI / length), new float2(dc, ds) * (i < 2 ? 7.5f : 2.2f) * bend, w.Rng.NextFloat(0f, 6.28f));
            }

            // Shift the lanes so the outermost ones sit one block inside the outline on both sides.
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var p in ring) { float v = math.dot(p - w.Origin, w.V); lo = math.min(lo, v); hi = math.max(hi, v); }
            int count = math.max(1, (int)math.floor((hi - lo) / w.Pitch + 0.45f));
            w.Origin += w.V * ((lo + hi) * 0.5f - (count - 1) * 0.5f * w.Pitch);
            w.Count = count;
        }


        /// <summary>Mean slope from which the lay of the land decides, not the street beside it.</summary>
        private const float HillSlope = 0.07f;

        /// <summary>The direction that stays level on average, if the area is a hillside at all.</summary>
        private static bool AlongHill(Work w, out float2 level)
        {
            level = new float2(1f, 0f);
            float2 lo = w.In.Ring[0], hi = lo; foreach (var p in w.In.Ring) { lo = math.min(lo, p); hi = math.max(hi, p); }
            float step = math.max(6f, math.cmax(hi - lo) / 40f), sum = 0f, xx = 0f, yy = 0f, xy = 0f; int n = 0;
            for (float x = lo.x; x <= hi.x; x += step)
                for (float y = lo.y; y <= hi.y; y += step)
                {
                    var p = new float2(x, y); if (!Geo.Inside(p, w.In.Ring) || w.In.Water(p) > Wet) continue;
                    float2 g = Slope(w, p, 8f);
                    sum += math.length(g); xx += g.x * g.x; yy += g.y * g.y; xy += g.x * g.y; n++;
                }
            if (n == 0 || sum / n < HillSlope) return false;
            float up = 0.5f * math.atan2(2f * xy, xx - yy);   // the main direction of the slopes, whichever way they fall
            math.sincos(up + math.PI * 0.5f, out float s, out float c); level = new float2(c, s);
            return true;
        }

        private static float2 Slope(Work w, float2 p, float d) => new float2(
            w.In.Height(p + new float2(d, 0f)) - w.In.Height(p - new float2(d, 0f)), w.In.Height(p + new float2(0f, d)) - w.In.Height(p - new float2(0f, d))) / (2f * d);

        /// <summary>
        /// Slides every lane sideways, bit by bit, until it runs along the hillside: each point moves to where the ground is as high as
        /// the lane's average for 40 m either way. Neighbours keep their distance, and a lane never bends sharply.
        /// </summary>
        private static void FollowSlopes(Work w)
        {
            if (!AlongHill(w, out _)) return;
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var p in w.In.Ring) { float s = math.dot(p - w.Origin, w.U); lo = math.min(lo, s); hi = math.max(hi, s); }
            const float Step = Work.SlideStep; const int Reach = 10, Rounds = 70;
            int lanes = w.Count + 2, steps = (int)math.ceil((hi - lo + 32f) / Step) + 2;
            var slide = new float[lanes, steps]; var height = new float[steps]; var next = new float[steps];
            float from = lo - 14f;
            for (int round = 0; round < Rounds; round++)
            {
                w.Stop.ThrowIfCancellationRequested();
                for (int i = 0; i < lanes; i++)
                {
                    float2 At(int k, float off) => w.Origin + w.U * (from + k * Step) + w.V * ((i - 1) * w.Pitch + off);
                    for (int k = 0; k < steps; k++) height[k] = w.In.Height(At(k, slide[i, k]));
                    for (int k = 0; k < steps; k++)
                    {
                        float sum = 0f; int n = 0;
                        for (int j = math.max(0, k - Reach); j <= math.min(steps - 1, k + Reach); j++) { sum += height[j]; n++; }
                        float rise = (w.In.Height(At(k, slide[i, k] + 3f)) - w.In.Height(At(k, slide[i, k] - 3f))) / 6f;
                        next[k] = slide[i, k] + 0.35f * math.clamp((sum / n - height[k]) * rise / (rise * rise + 0.01f), -8f, 8f);
                    }
                    for (int k = 0; k < steps; k++)
                    {
                        float a = next[math.max(0, k - 1)], b = next[math.min(steps - 1, k + 1)], o = math.lerp(next[k], (a + b) * 0.5f, 0.6f);
                        if (i > 0) o = math.max(o, slide[i - 1, k] - w.Pitch * 0.25f);
                        if (i < lanes - 1) o = math.min(o, slide[i + 1, k] + w.Pitch * 0.25f);
                        float beside = 0.5f * (slide[math.max(0, i - 1), k] + slide[math.min(lanes - 1, i + 1), k]);
                        slide[i, k] = math.clamp(math.lerp(o, beside, 0.06f), -1.4f * w.Pitch, 1.4f * w.Pitch);
                    }
                    for (int k = 1; k < steps; k++) slide[i, k] = math.clamp(slide[i, k], slide[i, k - 1] - Step * 0.9f, slide[i, k - 1] + Step * 0.9f);
                }
            }
            w.Slide = slide; w.SlideFrom = from;
            for (int i = 0; i < w.Waves.Length; i++) w.Waves[i].d *= 0.3f;   // the hill bends the lanes enough
        }

        /// <summary>On a slope: ends of a crossing chosen so that it climbs at an angle, as gently as its neighbours allow.</summary>
        private static void Climb(Work w, Lane a, Lane b, float s, float half, float room, out float sa, out float sb)
        {
            sa = sb = s; float best = Steepness(w, a, b, s, s);
            if (best < 0.09f) return;
            float most = math.min(w.Pitch * 0.8f, room);
            for (float d = -most; d <= most; d += 3f)
            {
                float x = Snap(a, s - d * 0.5f), y = Snap(b, s + d * 0.5f);
                if (x < a.S0 + 10f || x > a.S1 - 10f || y < b.S0 + 10f || y > b.S1 - 10f || math.abs(x - s) > most * 0.5f + MinPiece || math.abs(y - s) > most * 0.5f + MinPiece) continue;
                float score = Steepness(w, a, b, x, y);
                if (score >= best - 0.005f || !FreeLine(w, w.P(a.Index, x), w.P(b.Index, y), half)) continue;
                best = score; sa = x; sb = y;
            }
        }

        private static float Steepness(Work w, Lane a, Lane b, float sa, float sb)
        {
            float most = 0f; float2 p = w.P(a.Index, sa); float h = w.In.Height(p);
            for (int i = 1; i <= 4; i++)
            {
                float2 q = w.P(a.Index + i / 4f, math.lerp(sa, sb, i / 4f)); float g = w.In.Height(q);
                most = math.max(most, math.abs(g - h) / math.max(1f, math.distance(p, q))); p = q; h = g;
            }
            return most;
        }

        // ── Water ──

        private static bool HasShore(Work w)
        {
            bool any = false; foreach (var h in w.In.Homes) any |= h.Stilts; foreach (var i in w.In.Infill) any |= i.Stilts;
            if (!any || w.In.DeepestWater <= 0f) return false;
            float2 lo = w.In.Ring[0], hi = lo; foreach (var p in w.In.Ring) { lo = math.min(lo, p); hi = math.max(hi, p); }
            for (float x = lo.x; x <= hi.x; x += 6f)
                for (float y = lo.y; y <= hi.y; y += 6f)
                { var p = new float2(x, y); float d = w.In.Water(p); if (d > Wet && d <= w.In.DeepestWater && Geo.Inside(p, w.In.Ring)) return true; }
            return false;
        }

        private const float WalkEvery = 30f, WalkLongest = 64f, JointEvery = 21f;

        /// <summary>
        /// The first stretch of the piers: from the lanes and streets on land straight out over the water. The homes with a lot come
        /// next, between them and as far out as a lot reaches; then <see cref="Piers"/> goes on from here.
        /// </summary>
        private static void Boardwalks(Work w, List<Lane> lanes)
        {
            var from = new List<(List<float2> line, float half, bool street)>();
            foreach (var l in lanes) from.Add((l.Line, w.In.LaneWidth * 0.5f, false));
            foreach (var l in w.Links) from.Add((l, w.In.LaneWidth * 0.5f, false));
            foreach (var e in w.In.Existing) if (e.Road) from.Add((new List<float2>(e.Points), e.Half, true));
            foreach (bool straightOn in new[] { true, false })
            foreach (var (line, half, street) in from)
            {
                float length = 0f; for (int i = 0; i + 1 < line.Count; i++) length += math.distance(line[i], line[i + 1]);
                if (straightOn && line.Count > 1)
                    foreach (bool start in new[] { true, false })   // straight on where a lane stops at the water
                    {
                        float2 p = start ? line[0] : line[line.Count - 1], q = start ? line[1] : line[line.Count - 2];
                        if (!street) Walk(w, p, math.normalize(p - q), 0.5f, false);
                    }
                for (float s = 6f; !straightOn && s < length; s += 8f)
                {
                    w.Stop.ThrowIfCancellationRequested();
                    At(line, s - 1f, out float2 a); At(line, s + 1f, out float2 b); At(line, s, out float2 p);
                    if (math.distancesq(a, b) < 0.01f) continue;
                    foreach (float side in new[] { 1f, -1f }) Walk(w, p, Geo.Perp(math.normalize(b - a)) * side, half + 0.3f, street);
                }
            }
        }

        private static void Walk(Work w, float2 from, float2 dir, float skip, bool street)
        {
            const float Look = 45f, Shortest = 14f;
            float shore = -1f, end = -1f, WalkHalf = w.In.PierWidth * 0.5f;
            for (float t = skip + 1f; t < Look + WalkLongest; t += 1f)
            {
                float2 p = from + dir * t; float depth = w.In.Water(p);
                bool inside = Geo.Inside(p, w.In.Ring) && Geo.EdgeDist(p, w.In.Ring) > WalkHalf;
                if (shore < 0f)
                {
                    if (t > Look || !inside && !(street && t < 16f)) return;
                    if (depth > Wet) { if (!inside || !Seaward(w, p, dir)) return; shore = t; }
                }
                else if (!inside || depth > w.In.DeepestWater || t - shore > WalkLongest) break;
                if (t > skip + 2f && !WalkFree(w, p)) { if (shore < 0f) return; break; }
                end = t;
            }
            if (shore < 0f || end - shore < Shortest) return;
            foreach (var o in w.Walks)
                for (float t = shore; t <= end; t += 4f) if (Geo.SegDist(from + dir * t, o[0], o[1], out _) < WalkEvery - 2f) return;
            var stops = new List<float>(); float land = shore - 1.5f;
            for (float t = shore + 9f; t < end - 9f; t += JointEvery) stops.Add(t);
            float at = skip;
            void Piece(float to, bool deck)
            {
                float2 a = from + dir * at, b = from + dir * to;
                int n = math.max(1, (int)math.round((to - at) / 14f));
                for (int i = 0; i < n; i++) w.Net(math.lerp(a, b, i / (float)n), math.lerp(a, b, (i + 1) / (float)n), false, deck: deck);
                at = to;
            }
            if (land - skip >= 6f) Piece(land, false);
            foreach (float t in stops) Piece(t, true);
            Piece(end, true);
            w.Walks.Add(new List<float2> { from + dir * shore, from + dir * end });
            foreach (float t in stops) w.Joints.Add((from + dir * t, dir));
            w.Joints.Add((from + dir * end, dir));
        }

        /// <summary>
        /// The alleys over the water: from every joint piers grow on, ahead and to both sides, as far as the area and the depth allow.
        /// They keep room for a row of houses on each side, join up where they meet, and leave some dead ends.
        /// </summary>
        private static void Piers(Work w)
        {
            const float Shortest = 13f, Longest = 25f, Join = 11f; const int Most = 900;
            float half = w.In.PierWidth * 0.5f, apart = 2f * half + 12.5f;
            var open = new Queue<(float2 at, float2 dir)>(w.Joints); var joints = new List<float2>(); foreach (var j in w.Joints) joints.Add(j.at);
            int made = 0;
            while (open.Count > 0 && made < Most)
            {
                w.Stop.ThrowIfCancellationRequested();
                var (from, ahead) = open.Dequeue();
                bool turnFirst = w.Rng.NextBool();
                foreach (int way in turnFirst ? new[] { 0, 1, -1 } : new[] { 0, -1, 1 })
                {
                    float turn = way * math.PI * 0.5f + (w.In.Straight ? 0f : math.radians(w.Rng.NextFloat(-1f, 1f) * (w.In.Style == LayoutStyle.Messy ? 16f : 8f)));
                    math.sincos(turn, out float sn, out float cs); var dir = new float2(ahead.x * cs - ahead.y * sn, ahead.x * sn + ahead.y * cs);
                    float length = w.In.Straight ? 21f : w.Rng.NextFloat(17f, Longest), reach = 0f;
                    for (float t = 1f; t <= length; t += 1f) { if (!OverWater(w, from + dir * t, half)) break; reach = t; }
                    if (reach < Shortest) continue;
                    float2 to = from + dir * reach; int meet = -1; float near = Join;
                    for (int i = 0; i < joints.Count; i++)
                    {
                        float d = math.distance(joints[i], to), l = math.distance(joints[i], from);
                        if (d < near && l >= Shortest && math.dot(math.normalize(joints[i] - from), dir) > 0.8f) { near = d; meet = i; }
                    }
                    if (meet >= 0) to = joints[meet];
                    if (!PierFits(w, from, to, meet >= 0, half, apart)) continue;
                    w.Net(from, to, false, deck: true); w.Walks.Add(new List<float2> { from, to }); made++;
                    if (meet >= 0) continue;
                    joints.Add(to); open.Enqueue((to, dir));
                }
            }
        }

        private static bool OverWater(Work w, float2 p, float half)
        {
            float d = w.In.Water(p); return d > Wet && d <= w.In.DeepestWater && Geo.Inside(p, w.In.Ring) && Geo.EdgeDist(p, w.In.Ring) > half;
        }

        /// <summary>Clear of houses, and away from every other pier except those it starts from or runs into, which it meets at a fair angle.</summary>
        private static bool PierFits(Work w, float2 a, float2 b, bool joins, float half, float apart)
        {
            float2 dir = math.normalize(b - a), lo = math.min(a, b) - apart, hi = math.max(a, b) + apart; float length = math.distance(a, b);
            for (float t = 1f; t < length; t += 1f) if (!OverWater(w, a + dir * t, half)) return false;
            foreach (int i in w.Near(w.BoxGrid, lo, hi)) if (Geo.BoxSeg(w.Boxes[i], a, b) < half + 0.3f) return false;
            foreach (int i in w.Near(w.SegGrid, lo, hi))
            {
                var g = w.Segs[i]; bool atA = Same(g.a, a) || Same(g.b, a), atB = joins && (Same(g.a, b) || Same(g.b, b));
                if (atA && math.dot(math.normalize((Same(g.a, a) ? g.b : g.a) - a), dir) > 0.5f || atB && math.dot(math.normalize((Same(g.a, b) ? g.b : g.a) - b), -dir) > 0.5f) return false;
                if (atA && atB) return false;
                if (atA || atB) continue;
                // Near its own ends a pier may be as close to another as the joint it shares already is.
                float free = g.road ? g.half + half + 1f : apart, fromA = Geo.SegDist(a, g.a, g.b, out _) - 0.3f, fromB = joins ? Geo.SegDist(b, g.a, g.b, out _) - 0.3f : float.MaxValue;
                for (float t = 1f; t <= length; t += 1.5f) if (Geo.SegDist(a + dir * t, g.a, g.b, out _) < math.min(free, math.min(fromA, fromB))) return false;
                if (Cross(a, b, g.a, g.b)) return false;
            }
            return true;
        }

        private static bool Same(float2 a, float2 b) => math.distancesq(a, b) < 0.01f;

        private static bool Cross(float2 a, float2 b, float2 c, float2 d)
        {
            float Side(float2 p, float2 q, float2 r) => (q.x - p.x) * (r.y - p.y) - (q.y - p.y) * (r.x - p.x);
            return Side(a, b, c) * Side(a, b, d) < 0f && Side(c, d, a) * Side(c, d, b) < 0f;
        }

        /// <summary>Out over the water, not along the coast.</summary>
        private static bool Seaward(Work w, float2 p, float2 dir)
        {
            float2 deeper = default;   // away from the land around: the middle of the water nearby
            for (int i = 0; i < 24; i++)
            {
                math.sincos(i * math.PI / 12f, out float s, out float c); var d = new float2(c, s);
                foreach (float r in new[] { 8f, 16f }) if (w.In.Water(p + d * r) > Wet) deeper += d;
            }
            return math.lengthsq(deeper) < 1f || math.dot(math.normalize(deeper), dir) > 0.55f;
        }

        private static bool WalkFree(Work w, float2 p, float apart = 0.5f)
        {
            float WalkHalf = w.In.PierWidth * 0.5f;
            foreach (int i in w.Near(w.BoxGrid, p - 4f, p + 4f)) if (Geo.BoxSeg(w.Boxes[i], p, p) < WalkHalf + 0.3f) return false;
            foreach (int i in w.Near(w.SegGrid, p, p)) { var g = w.Segs[i]; if (Geo.SegDist(p, g.a, g.b, out _) < g.half + WalkHalf + apart) return false; }
            return true;
        }

        /// <summary>Two rows of shacks on posts along both sides of every pier, side by side and with their porches on it.</summary>
        private static void AlongPiers(Work w)
        {
            var sizes = new List<InfillType>(); foreach (var i in w.In.Infill) if (i.Stilts && i.Floors <= w.In.MaxFloors) sizes.Add(i);
            if (sizes.Count == 0) return;
            const float Between = 0.25f; float half = w.In.PierWidth * 0.5f + 0.35f;
            for (int row = 0; row < 2; row++)
                foreach (var l in w.Walks)
                {
                    w.Stop.ThrowIfCancellationRequested();
                    float length = math.distance(l[0], l[1]); float2 along = (l[1] - l[0]) / length;
                    foreach (float side in new[] { 1f, -1f })
                    {
                        float2 z = -Geo.Perp(along) * side;   // looks at the pier
                        for (float s = 0f; s < length - 1f;)
                        {
                            bool done = false; int first = w.Rng.NextInt(sizes.Count);
                            for (int k = 0; k < sizes.Count && !done; k++)
                            {
                                var type = sizes[(first + k) % sizes.Count]; if (s + type.Size.x > length + 2f) continue;
                                float back = half + row * 6.6f + (row > 0 || !w.In.Straight ? w.Rng.NextFloat(0f, 0.5f) : 0f), tilt = math.radians(w.Rng.NextFloat(-1f, 1f) * (w.In.Straight ? 1f : row == 0 ? 3f : 8f));
                                math.sincos(tilt, out float sn, out float cs); var f = new float2(z.x * cs - z.y * sn, z.x * sn + z.y * cs);
                                var box = Box.Of(l[0] + along * (s + type.Size.x * 0.5f) - z * (back + type.Size.y * 0.5f), f, type.Size * 0.5f - 0.1f);
                                if (!PostsFit(w, box, true, out float raise) || !Clear(w, box, false)) continue;
                                w.AddBox(box); w.Out.Infill.Add(new PlacedInfill { Type = type, Box = box, Raise = raise }); s += type.Size.x + Between; done = true;
                            }
                            if (!done) s += 0.7f;
                            else if (w.Rng.NextFloat() > w.In.Density) s += w.Rng.NextFloat(1f, 4f);
                        }
                    }
                }
        }

        /// <summary>Shacks on posts: along the boardwalks, and on slopes too steep for a shack on the ground.</summary>
        private static void OnPosts(Work w)
        {
            var sizes = new List<InfillType>(); foreach (var i in w.In.Infill) if (i.Stilts && i.Floors <= w.In.MaxFloors) sizes.Add(i);
            if (sizes.Count == 0) return;
            const float Step = 0.9f, FromWalk = 15f;
            float2 lo = w.In.Ring[0], hi = lo; foreach (var p in w.In.Ring) { lo = math.min(lo, p); hi = math.max(hi, p); }
            float least = float.MaxValue; foreach (var t in sizes) least = math.min(least, math.cmin(t.Size));
            int count = 0;
            for (float x = lo.x; x <= hi.x; x += Step)
                for (float y = lo.y; y <= hi.y; y += Step)
                {
                    if ((count++ & 255) == 0) w.Stop.ThrowIfCancellationRequested();
                    var p = new float2(x, y); if (!Geo.Inside(p, w.In.Ring)) continue;
                    float depth = w.In.Water(p); bool wet = depth > Wet; float2 z = w.U;
                    if (wet)
                    {
                        if (depth > w.In.DeepestWater) continue;
                        float near = FromWalk;
                        foreach (var l in w.Walks) { float d = Geo.SegDist(p, l[0], l[1], out float t); if (d < near) { near = d; z = math.normalizesafe(math.lerp(l[0], l[1], t) - p, w.U); } }
                        if (near >= FromWalk) continue;
                    }
                    else
                    {
                        if (!w.Hilly || !Free(w, p, least * 0.45f)) continue;
                        float2 up = Slope(w, p, 3f); if (math.lengthsq(up) < 0.02f) continue;
                        z = -math.normalize(up);   // looks out over the valley
                    }
                    if (w.Rng.NextFloat() > 0.25f + 0.75f * w.In.Density) continue;
                    int first = w.Rng.NextInt(sizes.Count); float tilt = math.radians(w.Rng.NextFloat(-1f, 1f) * (w.In.Straight ? 2f : 7f));
                    math.sincos(tilt, out float sn, out float cs); z = new float2(z.x * cs - z.y * sn, z.x * sn + z.y * cs);
                    for (int k = 0; k < sizes.Count; k++)
                    {
                        var type = sizes[(first + k) % sizes.Count]; var box = Box.Of(p, z, type.Size * 0.5f - 0.15f);
                        if (!PostsFit(w, box, wet, out float raise) || !Clear(w, box, false)) continue;
                        w.AddBox(box); w.Out.Infill.Add(new PlacedInfill { Type = type, Box = box, Raise = raise });
                        break;
                    }
                }
        }

        /// <summary>Whether a floor on posts can stand here, and how high it has to be: over the water, and over the highest ground under it.</summary>
        private static bool PostsFit(Work w, in Box box, bool wet, out float raise)
        {
            float ground = w.In.Height(box.Center), depth = w.In.Water(box.Center), top = float.MinValue, low = float.MaxValue; raise = 0f;
            if (wet && depth <= Wet || !wet && depth > Wet) return false;
            for (int i = 0; i < 4; i++)
            {
                float2 c = box.Corner(i); float h = w.In.Height(c), d = w.In.Water(c);
                if (!Geo.Inside(c, w.In.Ring) || d > w.In.DeepestWater || !wet && d > Wet) return false;
                top = math.max(top, h); low = math.min(low, h);
            }
            if (top - low > MaxPostFall) return false;
            float need = top - ground + 0.1f; if (depth > Wet) need = math.max(need, depth + Posts.OverWater);
            if (need > Posts.Highest + 0.05f) return false;
            raise = Posts.Round(need); return true;
        }

        private static float2 LongAxis(float2[] ring)
        {
            float2 best = new float2(1f, 0f); float width = float.MaxValue;
            for (int k = 0; k < 36; k++)
            {
                math.sincos(k * math.PI / 36f, out float s, out float c);
                float2 n = new float2(-s, c); float lo = float.MaxValue, hi = float.MinValue;
                foreach (var p in ring) { float d = math.dot(p, n); lo = math.min(lo, d); hi = math.max(hi, d); }
                if (hi - lo < width - 0.01f) { width = hi - lo; best = new float2(c, s); }
            }
            return best;
        }

        private static List<Lane> Lanes(Work w)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var p in w.In.Ring) { float s = math.dot(p - w.Origin, w.U); lo = math.min(lo, s); hi = math.max(hi, s); }
            var lanes = new List<Lane>();
            float half = w.In.LaneWidth * 0.5f;
            for (int i = 0; i < w.Count; i++)
            {
                float start = float.NaN, last = 0f;
                for (float s = lo - 12f; s <= hi + 14f; s += 2f)
                {
                    float2 p = w.P(i, s);
                    bool ok = s <= hi + 12f && Geo.Inside(p, w.In.Ring) && Geo.EdgeDist(p, w.In.Ring) >= half * 0.5f && Free(w, p, half + 0.5f);
                    if (ok) { if (float.IsNaN(start)) start = s; last = s; }
                    else if (!float.IsNaN(start))
                    {
                        if (last - start >= 24f) lanes.Add(new Lane { Index = i, S0 = start, S1 = last, Group = lanes.Count });
                        start = float.NaN;
                    }
                }
            }
            // Some lanes give up before the far side. Never on the side that has the entrance.
            if (w.In.Style == LayoutStyle.Messy)
                foreach (var l in lanes)
                {
                    bool atStart = FindRoad(w, l, true, out _, out _), atEnd = FindRoad(w, l, false, out _, out _);
                    float cut = (l.S1 - l.S0) * w.Rng.NextFloat(0.08f, 0.24f);
                    if (w.Shore && AtWater(w, l, atStart ? l.S1 : l.S0, atStart ? 1f : -1f)) continue;   // the homes over the water need it
                    if (atStart == atEnd || w.Rng.NextFloat() < 0.4f || l.S1 - l.S0 - cut < 60f) continue;
                    if (atStart) l.S1 -= cut; else l.S0 += cut;
                }
            return lanes;
        }

        private static bool Free(Work w, float2 p, float r)
        {
            if (w.In.Water(p) > 0.2f) return false;
            foreach (int i in w.Near(w.BoxGrid, p - r, p + r)) if (Geo.BoxSeg(w.Boxes[i], p, p) < r) return false;
            foreach (int i in w.Near(w.SegGrid, p, p))
            { var g = w.Segs[i]; if (Geo.SegDist(p, g.a, g.b, out _) < g.half + r) return false; }
            return true;
        }

        private static bool FreeLine(Work w, float2 a, float2 b, float half)
        {
            int n = math.max(1, (int)math.ceil(math.distance(a, b) / 3f));
            for (int i = 0; i <= n; i++)
            {
                float2 p = math.lerp(a, b, i / (float)n);
                if (!Geo.Inside(p, w.In.Ring) || !Free(w, p, half)) return false;
            }
            return true;
        }

        /// <summary>A crossing between two neighbouring lanes, from SA on the first to SB on the second.</summary>
        private struct Link { public Lane A, B; public float SA, SB; public bool Road; public float S => (SA + SB) * 0.5f; }

        /// <summary>The nearest spot at or near s where a crossing can meet the lane: on an existing node, or far enough from every one.</summary>
        private static float Snap(Lane l, float s)
        {
            float best = s, d = MinPiece;
            foreach (float c in l.Cuts) if (math.abs(c - s) < d) { d = math.abs(c - s); best = c; }
            return best;
        }

        /// <summary>Tilts a crossing so it is parallel to no other one; those close by count most.</summary>
        private static bool Tilt(Work w, Lane a, Lane b, float s, float half, float room, List<(float2 at, float slope)> used, out float sa, out float sb)
        {
            sa = sb = s; float best = -1f;
            float most = math.min(w.Pitch * 0.42f, room);
            for (int t = 0; t < 32; t++)
            {
                float d = w.Rng.NextFloat(-0.5f, 0.5f) * most;
                float x = Snap(a, s - d), y = Snap(b, s + d);
                if (math.abs(x - s) > most * 0.5f + MinPiece || math.abs(y - s) > most * 0.5f + MinPiece) continue;
                if (x < a.S0 + 10f || x > a.S1 - 10f || y < b.S0 + 10f || y > b.S1 - 10f) continue;
                float slope = math.degrees(math.atan2(y - x, w.Pitch)), score = 45f;
                float2 p = w.P(a.Index + 0.5f, (x + y) * 0.5f);
                foreach (var u in used) score = math.min(score, math.abs(u.slope - slope) * (math.distance(u.at, p) < 110f ? 1f : 6f));
                if (score <= best || !FreeLine(w, w.P(a.Index, x), w.P(b.Index, y), half)) continue;
                best = score; sa = x; sb = y;
            }
            return best >= 1f;
        }

        /// <summary>One street across all lanes: as close to one straight line as the ground allows.</summary>
        private static bool Across(Work w, Lane a, Lane b, float want, float s0, float s1, out float at)
        {
            for (float off = 0f; off <= s1 - s0; off += 3f)
                foreach (int side in new[] { 1, -1 })
                {
                    at = math.clamp(want, s0, s1) + off * side;
                    if (at < s0 || at > s1) continue;
                    if (math.abs(Snap(a, at) - at) > 0.01f || math.abs(Snap(b, at) - at) > 0.01f) continue;
                    if (FreeLine(w, w.P(a.Index, at), w.P(b.Index, at), w.In.LaneWidth * 0.5f + 0.5f)) return true;
                }
            at = 0f; return false;
        }

        private static void Connect(Work w, List<Lane> lanes)
        {
            // Links between neighbouring lanes: a road every LinkEvery metres (at least one: no dead-end is the only way in
            // for a fire engine), footpaths between them.
            var links = new List<Link>();
            float skip = w.In.Straight ? 0f : w.In.Style == LayoutStyle.Messy ? 0.4f : 0.25f;
            // One series of crossings for the whole settlement, spaced so whole lots fit between two of them; each pair of
            // lanes leaves some out, which keeps the passages from lining up into straight streets.
            float first = float.MaxValue, last = float.MinValue;
            foreach (var l in lanes) { first = math.min(first, l.S0); last = math.max(last, l.S1); }
            int cells = math.max(2, (int)math.round((w.In.PathEvery - w.In.PathWidth) / (Cell - Lap)));
            float step = cells * (Cell - Lap) + Lap + w.In.PathWidth + 0.3f, origin = first + 14f + w.Rng.NextFloat(0f, 8f);
            var slopes = new List<(float2 at, float slope)>();
            float spine = (first + last) * 0.5f;
            if (w.In.Style == LayoutStyle.Spine)
            {
                // Where the most neighbouring lanes can be joined by one straight street.
                float most = -1f;
                for (float s = first + 12f; s <= last - 12f; s += 4f)
                {
                    float n = -math.abs(s - (first + last) * 0.5f) / (last - first + 1f);
                    foreach (var a in lanes)
                        foreach (var b in lanes)
                            if (b.Index == a.Index + 1 && s >= math.max(a.S0, b.S0) + 12f && s <= math.min(a.S1, b.S1) - 12f && FreeLine(w, w.P(a.Index, s), w.P(b.Index, s), w.In.LaneWidth * 0.5f + 0.5f)) n += 1f;
                    if (n > most) { most = n; spine = s; }
                }
            }
            foreach (var a in lanes)
                foreach (var b in lanes)
                {
                    if (b.Index != a.Index + 1) continue;
                    float s0 = math.max(a.S0, b.S0) + 12f, s1 = math.min(a.S1, b.S1) - 12f;
                    if (s1 < s0) continue;
                    if (w.In.Style == LayoutStyle.Spine)
                    {
                        if (!Across(w, a, b, spine, s0, s1, out float x)) continue;
                        links.Add(new Link { A = a, B = b, SA = x, SB = x, Road = true });
                        if (!a.Cuts.Contains(x)) a.Cuts.Add(x);
                        if (!b.Cuts.Contains(x)) b.Cuts.Add(x);
                        int gone = b.Group, kept = a.Group; foreach (var l in lanes) if (l.Group == gone) l.Group = kept;
                        continue;
                    }
                    var at = new List<float>();
                    for (float s = origin + ((a.Index & 1) == 0 || w.In.Straight ? 0f : step * 0.5f); s <= s1; s += step) if (s >= s0) at.Add(s);
                    if (at.Count == 0)
                    {
                        // Too short for the series: one crossing in the middle, on an existing node when one is close.
                        float m = (s0 + s1) * 0.5f;
                        foreach (var cuts in new[] { a.Cuts, b.Cuts })
                            foreach (float c in cuts) if (math.abs(c - m) < MinPiece + 4f) m = c;
                        at.Add(m);
                    }
                    int roads = math.max(1, (int)math.round((s1 - s0) / math.max(40f, w.In.LinkEvery)));
                    var road = new HashSet<int>();
                    for (int k = 0; k < roads; k++)
                    {
                        // Staggered from pair to pair, so no straight street cuts through the whole settlement.
                        float want = math.lerp(s0, s1, (k + 0.5f + (w.In.Straight ? 0f : (a.Index & 1) == 0 ? -0.16f : 0.16f)) / roads);
                        int pick = -1; float d = float.MaxValue;
                        for (int q = 0; q < at.Count; q++)
                            if (!road.Contains(q) && math.abs(at[q] - want) < d && FreeLine(w, w.P(a.Index, at[q]), w.P(b.Index, at[q]), w.In.LaneWidth * 0.5f + 0.5f))
                            { d = math.abs(at[q] - want); pick = q; }
                        if (pick >= 0) road.Add(pick);
                    }
                    for (int q = 0; q < at.Count; q++)
                    {
                        bool isRoad = road.Contains(q);
                        if (!isRoad && at.Count > 2 && w.Rng.NextFloat() < skip) continue;
                        if (!isRoad && !FreeLine(w, w.P(a.Index, at[q]), w.P(b.Index, at[q]), w.In.PathWidth * 0.5f + 0.3f)) continue;
                        float sa = at[q], sb = at[q];
                        if (w.In.Style == LayoutStyle.Skewed)
                        {
                            float room = at.Count > 1 ? math.max(6f, step - 2f * MinPiece - w.In.LaneWidth) : 40f;
                            if (!Tilt(w, a, b, at[q], (isRoad ? w.In.LaneWidth * 0.5f + 0.5f : w.In.PathWidth * 0.5f + 0.3f), room, slopes, out sa, out sb) && !isRoad) continue;
                            // Two crossings of one pair never share an end: that would be a sliver of a block.
                            bool shared = false;
                            foreach (var o in links) if (o.A == a && o.B == b && (math.abs(o.SA - sa) < MinPiece || math.abs(o.SB - sb) < MinPiece)) shared = true;
                            if (shared && !isRoad) continue;
                            slopes.Add((w.P(a.Index + 0.5f, (sa + sb) * 0.5f), math.degrees(math.atan2(sb - sa, w.Pitch))));
                        }
                        else if (w.Hilly)
                        {
                            float room = at.Count > 1 ? math.max(6f, step - 2f * MinPiece - w.In.LaneWidth) : 40f;
                            if (isRoad) room = math.max(room, w.Pitch * 0.8f);
                            Climb(w, a, b, at[q], (isRoad ? w.In.LaneWidth * 0.5f + 0.5f : w.In.PathWidth * 0.5f + 0.3f), room, out sa, out sb);
                            bool shared = false;
                            foreach (var o in links) if (o.A == a && o.B == b && (math.abs(o.SA - sa) < MinPiece || math.abs(o.SB - sb) < MinPiece || (o.SA < sa) != (o.SB < sb))) shared = true;
                            if (shared) { if (!isRoad) continue; sa = sb = at[q]; }
                        }
                        links.Add(new Link { A = a, B = b, SA = sa, SB = sb, Road = isRoad });
                        if (!a.Cuts.Contains(sa)) a.Cuts.Add(sa);
                        if (!b.Cuts.Contains(sb)) b.Cuts.Add(sb);
                        if (isRoad) { int from = b.Group, to = a.Group; foreach (var l in lanes) if (l.Group == from) l.Group = to; }
                    }
                }

            if (w.Shore) Waterfront(w, lanes, links);

            // Entrances are looked up before any of our own pieces exist, so a lane never "joins" another lane by accident.
            var reached = new HashSet<int>(); var angled = new HashSet<(Lane, bool, float2, long)>();
            var ends = new List<(Lane lane, bool start, float2 at, long id)>();
            foreach (var l in lanes)
                foreach (bool start in new[] { true, false })
                    if (FindRoad(w, l, start, out float2 at, out long id) && !CrossesExit(w, ends, w.P(l.Index, start ? l.S0 : l.S1), at)) { ends.Add((l, start, at, id)); reached.Add(l.Group); }
            var groups = new HashSet<int>();
            foreach (var l in lanes) groups.Add(l.Group);
            // Existing buildings can block the straight way out: then the shortest clear way at an angle.
            foreach (int g in groups) if (!reached.Contains(g) && FindWayOut(w, lanes, links, g, out var exit)) { ends.Add(exit); reached.Add(g); angled.Add(exit); }
            // Homes on a lane no car can get to have no services: without a way out the lane is not built. When nothing at
            // all reaches a road the plan stays whole, with a warning, because the road may come later.
            var spurs = Spurs(w, lanes, links, reached, ends);
            if (reached.Count > 0)
            {
                lanes.RemoveAll(l => !reached.Contains(l.Group));
                links.RemoveAll(k => !reached.Contains(k.A.Group) || !reached.Contains(k.B.Group));
            }
            else w.Out.CutOff = groups.Count;
            spurs.RemoveAll(x => !reached.Contains(x.lane.Group));
            w.Out.Entrances = ends.Count + spurs.Count;

            foreach (var l in lanes)
            {
                l.Cuts.Sort();
                var s = new List<float> { l.S0 };
                foreach (float c in l.Cuts)
                {
                    Bends(s, c);
                    if (c - s[s.Count - 1] >= MinPiece || s.Count == 1 && c > l.S0 + 0.1f) s.Add(c);
                }
                Bends(s, l.S1);
                if (l.S1 - s[s.Count - 1] < MinPiece && s.Count > 1 && !l.Cuts.Contains(s[s.Count - 1])) s.RemoveAt(s.Count - 1);
                if (l.S1 - s[s.Count - 1] > 0.1f) s.Add(l.S1);
                foreach (float q in s) l.Line.Add(w.P(l.Index, q));
                long idA = -1, idB = -1;
                foreach (var e in ends)
                {
                    if (e.lane != l) continue;
                    if (e.start) { Join(l.Line, 0, e.at, angled.Contains(e)); idA = e.id; } else { Join(l.Line, l.Line.Count - 1, e.at, angled.Contains(e)); idB = e.id; }
                }
                for (int i = 0; i + 1 < l.Line.Count; i++)
                    w.Net(l.Line[i], l.Line[i + 1], true, i == 0 ? idA : -1, i + 2 == l.Line.Count ? idB : -1);
            }

            foreach (var (lane, s, at, id) in spurs)
            {
                float2 p = w.P(lane.Index, s); int n = math.max(1, (int)math.floor(math.distance(p, at) / 16f)); var line = new List<float2>();
                for (int i = 0; i <= n; i++) line.Add(math.lerp(p, at, i / (float)n));
                for (int i = 0; i < n; i++) w.Net(line[i], line[i + 1], true, -1, i == n - 1 ? id : -1);
                w.Links.Add(line);
            }

            // Footpath behind the homes, joined to every link.
            links.Sort((x, y) => x.A.Index != y.A.Index ? x.A.Index.CompareTo(y.A.Index) : x.S.CompareTo(y.S));
            var made = new bool[links.Count];
            // Roads first, so a path gives way to a road and never the other way round.
            foreach (bool roads in new[] { true, false })
            for (int i = 0; i < links.Count; i++)
            {
                var k = links[i];
                if (k.Road != roads) continue;
                float2 mid = w.P(k.A.Index + 0.5f, k.S);
                float2 a0 = w.P(k.A.Index, k.SA), b0 = w.P(k.B.Index, k.SB), qa = w.P(k.A.Index + 0.25f, math.lerp(k.SA, k.SB, 0.25f)), qb = w.P(k.A.Index + 0.75f, math.lerp(k.SA, k.SB, 0.75f));
                var line = new List<float2> { a0, qa, mid, qb, b0 };
                if (math.distance(a0, qa) < 9f || math.distance(qa, mid) < 9f) line.Remove(qa);
                if (math.distance(b0, qb) < 9f || math.distance(qb, mid) < 9f) line.Remove(qb);
                if (Crosses(w, line)) continue;
                made[i] = true;
                for (int q = 0; q + 1 < line.Count; q++) w.Net(line[q], line[q + 1], k.Road);
                if (k.Road) w.Links.Add(line);
            }
            for (int i = 0; i < links.Count; i++)
            {
                var k = links[i];
                if (i + 1 >= links.Count || links[i + 1].A != k.A || links[i + 1].B != k.B || !made[i] || !made[i + 1]) continue;
                var s = new List<float> { k.S };
                Bends(s, links[i + 1].S);
                s.Add(links[i + 1].S);
                bool ok = true;
                for (int q = 0; q + 1 < s.Count && ok; q++)
                {
                    float2 a = w.P(k.A.Index + 0.5f, s[q]), b = w.P(k.A.Index + 0.5f, s[q + 1]);
                    for (int t = 0; t <= 6 && ok; t++)
                    {
                        float2 p = math.lerp(a, b, t / 6f);
                        ok = Geo.Inside(p, w.In.Ring) && w.In.Water(p) <= 0.2f && !HitsBox(w, p, w.In.PathWidth * 0.5f + 0.3f);
                    }
                }
                var back = new List<float2>();
                foreach (float q in s) back.Add(w.P(k.A.Index + 0.5f, q));
                if (ok && !Crosses(w, back)) for (int q = 0; q + 1 < back.Count; q++) w.Net(back[q], back[q + 1], false);
            }
        }

        /// <summary>
        /// The last word on access: whatever a car cannot reach from an entrance is taken out again, and so are paths that lead
        /// nowhere. A planned cross street can still fail late (it would cross something), so this looks at what was really made.
        /// </summary>
        private static void DropCutOff(Work w, List<Lane> lanes)
        {
            if (w.Out.Entrances == 0) return;
            var nets = w.Out.Nets; var at = new Dictionary<long, List<int>>();
            long Node(float2 p) => ((long)math.round(p.x * 50f) << 32) ^ (uint)(int)math.round(p.y * 50f);
            for (int i = 0; i < nets.Count; i++)
                foreach (var p in new[] { nets[i].A, nets[i].B })
                { if (!at.TryGetValue(Node(p), out var l)) at[Node(p)] = l = new List<int>(); l.Add(i); }
            var keep = new HashSet<int>();
            foreach (bool paths in new[] { false, true })   // roads by road only, then the paths that join them
            {
                var open = new Queue<int>(keep);
                if (!paths) for (int i = 0; i < nets.Count; i++) if (nets[i].Road && (nets[i].AttachA >= 0 || nets[i].AttachB >= 0)) { keep.Add(i); open.Enqueue(i); }
                while (open.Count > 0)
                {
                    var n = nets[open.Dequeue()];
                    foreach (var p in new[] { n.A, n.B }) foreach (int j in at[Node(p)]) if (nets[j].Road != paths && keep.Add(j)) open.Enqueue(j);
                }
            }
            if (keep.Count == nets.Count) return;
            var kept = new List<NetPiece>(); var ends = new HashSet<(long, long)>();
            for (int i = 0; i < nets.Count; i++) if (keep.Contains(i)) { kept.Add(nets[i]); ends.Add((Node(nets[i].A), Node(nets[i].B))); }
            bool Gone(List<float2> line) => line.Count < 2 || !ends.Contains((Node(line[0]), Node(line[1])));
            lanes.RemoveAll(l => Gone(l.Line)); w.Links.RemoveAll(Gone);
            nets.Clear(); w.Segs.Clear(); w.SegGrid.Clear(); w.Out.LaneLength = w.Out.PathLength = 0f;
            foreach (var e in w.In.Existing) for (int i = 0; i + 1 < e.Points.Length; i++) w.AddSeg(e.Points[i], e.Points[i + 1], e.Half, e.Road);
            foreach (var n in kept) w.Net(n.A, n.B, n.Road, n.AttachA, n.AttachB);
        }

        /// <summary>Whether a line meets existing pieces anywhere but at a shared node: the game would not join them there.</summary>
        private static bool Crosses(Work w, List<float2> line)
        {
            for (int q = 0; q + 1 < line.Count; q++)
                foreach (var n in w.Out.Nets)
                {
                    float2 a = line[q], b = line[q + 1];
                    if (math.distancesq(a, n.A) < 1e-4f || math.distancesq(a, n.B) < 1e-4f || math.distancesq(b, n.A) < 1e-4f || math.distancesq(b, n.B) < 1e-4f) continue;
                    if (Geo.Cross(a, b, n.A, n.B, out _, out _)) return true;
                }
            return false;
        }

        private static bool HitsBox(Work w, float2 p, float r)
        {
            foreach (int i in w.Near(w.BoxGrid, p - r, p + r)) if (Geo.BoxSeg(w.Boxes[i], p, p) < r) return true;
            return false;
        }

        /// <summary>Extra nodes between the last cut and <paramref name="to"/>, so a bending lane follows its curve.</summary>
        private static void Bends(List<float> s, float to)
        {
            float from = s[s.Count - 1];
            int n = (int)math.floor((to - from) / 14f);
            for (int k = 1; k < n; k++) s.Add(math.lerp(from, to, k / (float)n));
        }

        private static void Join(List<float2> line, int end, float2 at, bool angled)
        {
            // The lane's own end is only the outline: go straight to the city road unless that would make a stub.
            if (!angled && (line.Count > 2 || math.distance(line[end], at) < MinPiece)) line[end] = at;
            else if (end == 0) line.Insert(0, at);
            else line.Add(at);
        }

        /// <summary>The shortest way from either end of a group's lanes to a city road that touches no building and no other lane.</summary>
        private static bool FindWayOut(Work w, List<Lane> lanes, List<Link> links, int group, out (Lane lane, bool start, float2 at, long id) exit)
        {
            exit = default; float best = float.MaxValue;
            foreach (var l in lanes)
            {
                if (l.Group != group) continue;
                foreach (bool start in new[] { true, false })
                    for (int turn = -75; turn <= 75; turn += 15)
                    {
                        if (turn == 0 || !FindRoad(w, l, start, out float2 at, out long id, turn)) continue;
                        float2 p = w.P(l.Index, start ? l.S0 : l.S1); float d = math.distance(p, at);
                        if (d < 6f || d >= best || HitsLane(w, lanes, l, p, at) || HitsLink(w, links, p, at)) continue;
                        best = d; exit = (l, start, at, id);
                    }
            }
            return best < float.MaxValue;
        }

        /// <summary>
        /// On a hillside the lanes run beside the street instead of away from it, so their ends may not meet it: then a lane is
        /// joined to the street from somewhere along its length. A large hillside gets up to three ways in.
        /// </summary>
        private static List<(Lane lane, float s, float2 at, long id)> Spurs(Work w, List<Lane> lanes, List<Link> links, HashSet<int> reached, List<(Lane lane, bool start, float2 at, long id)> ends)
        {
            const float Apart = 70f, Longest = 70f; const int Enough = 3;
            var spurs = new List<(Lane lane, float s, float2 at, long id)>();
            if (!w.Hilly) return spurs;
            for (int round = 0; round < 6 && ends.Count + spurs.Count < Enough + round; round++)
            {
                float best = float.MaxValue; (Lane lane, float s, float2 at, long id) pick = default;
                foreach (var l in lanes)
                {
                    bool lost = !reached.Contains(l.Group);
                    if (!lost && ends.Count + spurs.Count >= Enough) continue;
                    for (float s0 = l.S0 + 12f; s0 <= l.S1 - 12f; s0 += 6f)
                    {
                        float s = Snap(l, s0); if (s < l.S0 + 10f || s > l.S1 - 10f) continue;
                        float2 p = w.P(l.Index, s), t = math.normalize(w.P(l.Index, s + 1f) - w.P(l.Index, s - 1f));
                        bool near = false;
                        foreach (var e in ends) near |= math.distance(e.at, p) < Apart; foreach (var o in spurs) near |= math.distance(o.at, p) < Apart;
                        if (near && !lost) continue;
                        for (int turn = 45; turn <= 135; turn += 15)
                            foreach (float side in new[] { 1f, -1f })
                            {
                                math.sincos(math.radians(turn * side), out float sn, out float cs); var dir = new float2(t.x * cs - t.y * sn, t.x * sn + t.y * cs);
                                if (!RoadAhead(w, p, dir, Longest, out float2 at, out long id)) continue;
                                float d = math.distance(p, at), cost = (lost ? 0f : 1000f) + d + 150f * math.abs(w.In.Height(at) - w.In.Height(p)) / d;
                                if (d < 10f || cost >= best || HitsLane(w, lanes, l, p, at) || HitsLink(w, links, l, s, p, at) || CrossesExit(w, ends, p, at)) continue;
                                bool cross = false; foreach (var o in spurs) cross |= Geo.Cross(w.P(o.lane.Index, o.s), o.at, p, at, out _, out _);
                                if (cross) continue;
                                best = cost; pick = (l, s, at, id);
                            }
                    }
                }
                if (pick.lane == null) break;
                spurs.Add(pick); reached.Add(pick.lane.Group);
                if (!pick.lane.Cuts.Contains(pick.s)) pick.lane.Cuts.Add(pick.s);
            }
            return spurs;
        }

        private static bool RoadAhead(Work w, float2 p, float2 dir, float far, out float2 at, out long id)
        {
            at = default; id = -1; float best = 2f; float2 q = p + dir * far;
            foreach (var e in w.In.Existing)
            {
                if (!e.Road) continue;
                for (int i = 0; i + 1 < e.Points.Length; i++)
                    if (Geo.Cross(p, q, e.Points[i], e.Points[i + 1], out float t, out _) && t < best) { best = t; at = p + (q - p) * t; id = e.Id; }
            }
            if (best > 1f) return false;
            foreach (int i in w.Near(w.BoxGrid, math.min(p, at), math.max(p, at))) if (Geo.BoxSeg(w.Boxes[i], p, at) < w.In.LaneWidth * 0.5f + 0.3f) return false;
            for (float t = 0f; t < 1f; t += 0.1f) if (w.In.Water(math.lerp(p, at, t)) > Wet) return false;
            return true;
        }

        private static bool CrossesExit(Work w, List<(Lane lane, bool start, float2 at, long id)> ends, float2 p, float2 at)
        {
            foreach (var e in ends)
            {
                float2 q = w.P(e.lane.Index, e.start ? e.lane.S0 : e.lane.S1);
                if (math.distancesq(q, p) > 0.01f && (Geo.Cross(q, e.at, p, at, out _, out _) || math.distance(e.at, at) < MinPiece)) return true;
            }
            return false;
        }

        /// <summary>A lane along the water between lanes that stop there: homes on posts then stand in the water with their door on it.</summary>
        private static void Waterfront(Work w, List<Lane> lanes, List<Link> links)
        {
            foreach (var a in lanes)
                foreach (var b in lanes)
                {
                    if (b.Index != a.Index + 1) continue;
                    foreach (bool end in new[] { true, false })
                    {
                        float ea = end ? a.S1 : a.S0, eb = end ? b.S1 : b.S0, inland = end ? -1f : 1f;
                        if (!AtWater(w, a, ea, -inland) || !AtWater(w, b, eb, -inland)) continue;
                        for (float back = 0f; back <= 32f; back += 4f)
                        {
                            float x = back < 0.1f ? ea : Snap(a, ea + inland * back), y = back < 0.1f ? eb : Snap(b, eb + inland * back);
                            if (back > 0.1f && (math.abs(x - ea) < MinPiece || math.abs(y - eb) < MinPiece)) continue;
                            bool taken = false;
                            foreach (var o in links) if (o.A == a && o.B == b && (math.abs(o.SA - x) < 18f || math.abs(o.SB - y) < 18f) && o.Road) taken = true;
                            if (taken) break;
                            bool dry = true;   // along the bends it will really have
                            for (int i = 0; i < 4 && dry; i++)
                                dry = FreeLine(w, w.P(a.Index + i / 4f, math.lerp(x, y, i / 4f)), w.P(a.Index + (i + 1) / 4f, math.lerp(x, y, (i + 1) / 4f)), w.In.LaneWidth * 0.5f + 0.3f);
                            if (!dry) continue;
                            links.RemoveAll(o => o.A == a && o.B == b && !o.Road && (math.abs(o.SA - x) < 14f || math.abs(o.SB - y) < 14f));
                            links.Add(new Link { A = a, B = b, SA = x, SB = y, Road = true });
                            if (!a.Cuts.Contains(x)) a.Cuts.Add(x);
                            if (!b.Cuts.Contains(y)) b.Cuts.Add(y);
                            int from = b.Group, to = a.Group; foreach (var l in lanes) if (l.Group == from) l.Group = to;
                            break;
                        }
                    }
                }
        }

        private static bool AtWater(Work w, Lane l, float s, float outward)
        {
            for (float d = 2f; d <= 10f; d += 2f) if (w.In.Water(w.P(l.Index, s + outward * d)) > Wet) return true;
            return false;
        }

        /// <summary>A way out that crosses a planned cross street would stop that street from being built.</summary>
        private static bool HitsLink(Work w, List<Link> links, float2 p, float2 q) => HitsLink(w, links, null, 0f, p, q);

        /// <summary>Leaves out the links that start at the very spot the way out starts from.</summary>
        private static bool HitsLink(Work w, List<Link> links, Lane own, float s, float2 p, float2 q)
        {
            foreach (var k in links)
            {
                if (own != null && (k.A == own && math.abs(k.SA - s) < 0.1f || k.B == own && math.abs(k.SB - s) < 0.1f))
                {
                    float2 o = k.A == own ? w.P(k.B.Index, k.SB) : w.P(k.A.Index, k.SA);
                    if (math.dot(math.normalize(o - p), math.normalize(q - p)) > 0.5f) return true;   // too sharp a fork
                    continue;
                }
                for (int i = 0; i < 8; i++)
                    if (Geo.SegDist(w.P(k.A.Index + (i + 0.5f) / 8f, math.lerp(k.SA, k.SB, (i + 0.5f) / 8f)), p, q, out _) < w.In.LaneWidth + 1f) return true;
            }
            return false;
        }

        private static bool HitsLane(Work w, List<Lane> lanes, Lane own, float2 p, float2 q)
        {
            foreach (var l in lanes)
            {
                if (l == own) continue;
                for (float s = l.S0; s < l.S1; s += 4f)
                    if (Geo.SegDist(w.P(l.Index, s), p, q, out _) < w.In.LaneWidth + 1f) return true;
            }
            return false;
        }

        private static bool FindRoad(Work w, Lane l, bool start, out float2 at, out long id, float turn = 0f)
        {
            float s = start ? l.S0 : l.S1;
            float2 p = w.P(l.Index, s), dir = math.normalize(p - w.P(l.Index, start ? s + 6f : s - 6f));
            math.sincos(math.radians(turn), out float sn, out float cs); dir = new float2(dir.x * cs - dir.y * sn, dir.x * sn + dir.y * cs);
            at = default; id = -1; float best = 2f;
            float2 q = p + dir * 40f;
            foreach (var e in w.In.Existing)
            {
                if (!e.Road) continue;
                for (int i = 0; i + 1 < e.Points.Length; i++)
                    if (Geo.Cross(p, q, e.Points[i], e.Points[i + 1], out float t, out _) && t < best) { best = t; at = p + (q - p) * t; id = e.Id; }
            }
            if (best > 1f) return false;
            foreach (int i in w.Near(w.BoxGrid, math.min(p, at), math.max(p, at)))
                if (Geo.BoxSeg(w.Boxes[i], p, at) < w.In.LaneWidth * 0.5f + 0.3f) return false;
            return true;
        }

        // ── Directions ──

        /// <summary>
        /// Gives every road piece a direction so that a car can always get from anywhere to anywhere (Robbins: a network has
        /// such one-way directions exactly where no single piece is the only way through). Those single ways and dead ends
        /// stay open both ways. All entrances count as one place: the city outside joins them.
        /// </summary>
        private static void Directions(List<NetPiece> nets)
        {
            var ids = new Dictionary<int2, int>(); var next = new List<List<(int to, int edge)>> { new List<(int, int)>() };
            int Node(float2 p, long attach)
            {
                if (attach >= 0) return 0;   // the city
                var key = (int2)math.round(p * 100f);
                if (!ids.TryGetValue(key, out int id)) { ids[key] = id = next.Count; next.Add(new List<(int, int)>()); }
                return id;
            }
            var from = new int[nets.Count];
            for (int i = 0; i < nets.Count; i++)
            {
                if (!nets[i].Road) continue;
                int a = from[i] = Node(nets[i].A, nets[i].AttachA), b = Node(nets[i].B, nets[i].AttachB);
                next[a].Add((b, i)); next[b].Add((a, i));
            }
            var seen = new int[next.Count]; var low = new int[next.Count]; var at = new int[next.Count]; var used = new bool[nets.Count]; var way = new bool[nets.Count]; var start = new int[nets.Count];
            int time = 0;
            for (int root = 0; root < next.Count; root++)
            {
                if (seen[root] != 0) continue;
                var stack = new Stack<(int node, int edge, int parent)>();
                stack.Push((root, -1, -1)); seen[root] = low[root] = ++time;
                while (stack.Count > 0)
                {
                    var (u, via, parent) = stack.Peek();
                    if (at[u] < next[u].Count)
                    {
                        var (v, e) = next[u][at[u]++];
                        if (used[e]) continue;
                        used[e] = true; start[e] = u; way[e] = true;   // down the tree, or back up a loop
                        if (seen[v] == 0) { seen[v] = low[v] = ++time; stack.Push((v, e, u)); }
                        else low[u] = math.min(low[u], seen[v]);
                    }
                    else
                    {
                        stack.Pop();
                        if (parent < 0) continue;
                        low[parent] = math.min(low[parent], low[u]);
                        if (low[u] > seen[parent]) way[via] = false;
                    }
                }
            }
            for (int i = 0; i < nets.Count; i++)
            {
                var n = nets[i];
                if (!n.Road) continue;
                n.OneWay = way[i];
                if (n.OneWay && start[i] != from[i]) { (n.A, n.B) = (n.B, n.A); (n.AttachA, n.AttachB) = (n.AttachB, n.AttachA); }
                nets[i] = n;
            }
        }

        /// <summary>Broken kerb: 4 m pieces along the lanes, some missing, none across a junction.</summary>
        private static void Kerbs(Work w)
        {
            var k = w.In.Kerb;
            if (k == null) return;
            foreach (var n in w.Out.Nets)
            {
                if (!n.Road) continue;
                float length = math.distance(n.A, n.B);
                float2 t = (n.B - n.A) / length;
                foreach (float side in new[] { 1f, -1f })
                    for (float s = 0.3f; s + k.Size.x <= length - 0.2f; s += k.Size.x + 0.08f)
                    {
                        if (w.Rng.NextFloat() < 0.2f) continue;
                        float2 c = n.A + t * (s + k.Size.x * 0.5f) + Geo.Perp(t) * side * (w.In.LaneWidth * 0.5f + 0.08f + k.Size.y * 0.5f);
                        var box = Box.Of(c, Geo.Perp(t) * -side, k.Size * 0.5f);
                        if (!Clear(w, box)) continue;
                        w.AddBox(box);
                        w.Out.Kerbs.Add(box);
                    }
            }
        }

        // ── Homes ──

        private static void Fill(Work w, List<Lane> lanes)
        {
            if (w.In.Courts) Courts(w, lanes);
            var all = new List<HomeType>();
            foreach (var h in Allowed(w.In)) all.Add(h);
            if (all.Count == 0) return;

            var fronts = new List<(List<float2> line, float half)>();
            foreach (var l in lanes) fronts.Add((l.Line, w.In.LaneWidth * 0.5f));
            foreach (var l in w.Links) fronts.Add((l, w.In.LaneWidth * 0.5f));
            foreach (var e in w.In.Existing) if (e.Road) fronts.Add((new List<float2>(e.Points), e.Half));

            for (int row = 0; row < (w.In.SecondRow ? 2 : 1); row++)
                foreach (var (line, half) in fronts)
                    foreach (float side in new[] { 1f, -1f })
                    {
                        w.Stop.ThrowIfCancellationRequested();
                        Row(w, all, line, half, side, row);
                    }
        }

        /// <summary>
        /// The homes for the chosen grouping and height. When none on the ground is left, first the grouping gives way, then the
        /// height: an area of nothing but scenery is never what was asked for. Homes on posts do not count, they cannot stand on dry land.
        /// </summary>
        private static List<HomeType> Allowed(SettlementInput input)
        {
            bool Kind(HomeType h) => h.Stilts || input.Grouping == Grouping.Mixed || h.Loose == (input.Grouping == Grouping.Loose);
            var homes = new List<HomeType>(input.Homes);
            foreach (var fits in new Predicate<HomeType>[] { h => Kind(h) && h.Floors <= input.MaxFloors, h => h.Floors <= input.MaxFloors, Kind })
            { var some = homes.FindAll(fits); if (some.Exists(h => !h.Stilts)) return some; }
            return homes;
        }

        private static void Row(Work w, List<HomeType> homes, List<float2> line, float half, float side, int row)
        {
            float length = 0f;
            for (int i = 0; i + 1 < line.Count; i++) length += math.distance(line[i], line[i + 1]);
            HomeType previous = null; bool clusters = false;
            foreach (var h in homes) clusters |= h.Cluster;
            var keys = new (float key, int at)[homes.Count];
            float s = 0f;
            while (s < length - 4f)
            {
                HomeType got = null; Box lot = default;
                bool store = row == 0 && w.Rng.NextFloat() < w.In.StoreShare;
                // A shuffle that favours big clusters: they carry the density, small homes close the gaps around them.
                for (int k = 0; k < homes.Count; k++)
                    keys[k] = (math.pow(w.Rng.NextFloat(0.0001f, 1f), 1f / (math.pow(homes[k].Width * homes[k].Depth, w.In.Style == LayoutStyle.Messy ? 0.55f : 1f) * (homes[k].Own ? OwnFirst : 1f))), k);
                Array.Sort(keys, (x, y) => y.key.CompareTo(x.key));
                // Clusters first, single houses only where none fits: the kind we want, any cluster, then anything.
                for (int pass = 0; pass < 3 && got == null; pass++)
                    for (int k = 0; k < homes.Count && got == null; k++)
                    {
                        var h = homes[keys[k].at];
                        if (h.Width * Cell > length - s + 4f || h.Stilts && !w.Shore && !w.Hilly) continue;
                        if (pass < 2 && clusters && !h.Cluster && !h.Own && !h.Stilts) continue;
                        if (pass == 0 && (h.Store != store && !h.Own || h == previous && homes.Count > 3)) continue;
                        if (pass == 2 && h.Store && !store && !h.Own) continue;
                        if (Fit(w, line, half, side, row, s, h.Width * Cell, h.Depth * Cell, out lot, h.Spill, h.Stilts)) got = h;
                    }
                if (got == null) { s += 1f; continue; }
                w.AddBox(lot);
                float raise = 0f; if (got.Stilts) PostsFit(w, lot, w.In.Water(lot.Center) > Wet, out raise);
                w.Out.Homes.Add(new PlacedHome { Type = got, Lot = lot, Row = row, Raise = raise });
                previous = got;
                s += got.Width * Cell - Lap;
                if (w.Rng.NextFloat() > w.In.Density) s += w.Rng.NextFloat(1.5f, 6f);
            }
        }

        private static bool Fit(Work w, List<float2> line, float half, float side, int row, float s, float width, float depth, out Box lot, float spill = 0f, bool stilts = false)
        {
            lot = default;
            At(line, s, out float2 a); At(line, s + width, out float2 b);
            if (math.distance(a, b) < width * 0.6f) return false;
            float2 t = math.normalize(b - a), n = Geo.Perp(t) * side, m = (a + b) * 0.5f;
            float back = half + KerbGap + (w.In.Kerb != null ? w.In.Kerb.Size.y + 0.1f : 0f) + row * (Cell - Lap);
            for (int k = 0; k < (row == 0 ? 4 : 1); k++)
            {
                float2 front = m + n * (back + k * 0.4f);
                // The collision box: the lot minus 0.4 m.
                var box = Box.Of(front + n * (depth * 0.5f), -n, new float2(width, depth) * 0.5f - LotSlack);
                if (!Ok(w, box, front, spill, stilts)) continue;
                lot = box;
                return true;
            }
            return false;
        }

        private static bool Ok(Work w, in Box box, float2 front, float spill, bool stilts = false)
        {
            // A home on posts only where one on the ground cannot stand: over water, or on ground too steep to level.
            if (stilts && !PostsFit(w, box, w.In.Water(box.Center) > Wet, out _)) return false;
            bool wet = false;
            float lo = float.MaxValue, hi = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                float2 c = box.Corner(i);
                bool under = w.In.Water(c) > Wet; wet |= under;
                if (!Geo.Inside(c, w.In.Ring) || under && !stilts) return false;
                float h = w.In.Height(c);
                lo = math.min(lo, h); hi = math.max(hi, h);
            }
            if (stilts ? !wet && hi - lo <= MaxFall : hi - lo > MaxFall) return false;
            foreach (int i in w.Near(w.BoxGrid, box.Center - box.Radius, box.Center + box.Radius)) if (Geo.Overlap(box, w.Boxes[i])) return false;
            float reach = float.MaxValue; var wide = box; wide.Half.x += spill;
            foreach (int i in w.Near(w.SegGrid, box.Center - box.Radius, box.Center + box.Radius))
            {
                var g = w.Segs[i];
                // Houses that stand over the lot's sides must not stand on a cross street.
                if (Geo.BoxSeg(g.road ? wide : box, g.a, g.b) < g.half + 0.05f) return false;
                if (g.road) reach = math.min(reach, Geo.SegDist(front, g.a, g.b, out _) - g.half);
            }
            return reach <= Reach;
        }

        private static void At(List<float2> line, float s, out float2 p)
        {
            for (int i = 0; i + 1 < line.Count; i++)
            {
                float d = math.distance(line[i], line[i + 1]);
                if (s <= d || i + 2 == line.Count) { p = line[i] + (line[i + 1] - line[i]) * (d > 0f ? s / d : 0f); return; }
                s -= d;
            }
            p = line[line.Count - 1];
        }

        /// <summary>
        /// Houses with a triangular plan in the corners between lanes that meet at an angle and along a slanted outline, before the shacks take the ground. Each
        /// has one wall along a lane, a house or the outline and a second one close to another, and stands only where its whole rectangle would not fit.
        /// </summary>
        private static void Corners(Work w)
        {
            var types = new List<InfillType>(); foreach (var i in w.In.Infill) if (i.Wedge && i.Floors <= w.In.MaxFloors) types.Add(i);
            if (types.Count == 0 || w.In.Density < 0.5f) return;
            types.Sort((a, b) => (b.Size.x * b.Size.y).CompareTo(a.Size.x * a.Size.y));
            // Its own dice: the rest of the plan stays as it is without these houses.
            var rng = new Random(math.max(1u, w.In.Seed * 0x9E3779B1u ^ 0xC04Eu)); rng.NextUInt();
            float2 lo = w.In.Ring[0], hi = lo;
            foreach (var p in w.In.Ring) { lo = math.min(lo, p); hi = math.max(hi, p); }
            const float Step = 1f, Twins = 12f;   // the same house twice side by side looks copied
            foreach (var type in types)
            {
                int count = 0; float room = Wedge.Radius(type.Size) * 0.8f;
                for (float x = lo.x; x <= hi.x; x += Step)
                    for (float y = lo.y; y <= hi.y; y += Step)
                    {
                        if ((count++ & 255) == 0) w.Stop.ThrowIfCancellationRequested();
                        var p = new float2(x, y);
                        if (!Geo.Inside(p, w.In.Ring) || !Free(w, p, room) || !Corner(w, type, p, out Box box)) continue;
                        if (rng.NextFloat() > 0.35f + 0.65f * w.In.Density) continue;
                        bool twin = false; foreach (var o in w.Out.Infill) if (o.Type == type && math.distancesq(o.Box.Center, box.Center) < Twins * Twins) { twin = true; break; }
                        if (twin) continue;
                        const int Slices = 6;
                        for (int i = 0; i < Slices; i++) w.AddBox(Wedge.Slice(box, i, Slices));
                        w.Out.Infill.Add(new PlacedInfill { Type = type, Box = box });
                    }
            }
        }

        /// <summary>The best way to stand a wedge around a point: against each wall and lane beside it, with each of its three sides.</summary>
        private static bool Corner(Work w, InfillType type, float2 p, out Box best)
        {
            const float Gap = 0.1f, Snug = 0.7f;
            best = default; float most = 0f;
            float2 half = type.Size * 0.5f, middle = Wedge.Middle(type.Size); float radius = Wedge.Radius(type.Size), look = radius + 3f;
            // Sides to stand against: which way they are, and how far. Lanes first, they are where the doors belong.
            var sides = new List<(float2 to, float far, bool lane)>();
            foreach (int i in w.Near(w.SegGrid, p - look, p + look))
            {
                var g = w.Segs[i]; float d = Geo.SegDist(p, g.a, g.b, out float t); float far = d - g.half;
                if (far > look || far <= 0f || t <= 0f || t >= 1f) continue;
                sides.Add((math.normalize(g.a + (g.b - g.a) * t - p), far, true));
            }
            foreach (int i in w.Near(w.BoxGrid, p - look, p + look))
            {
                var b = w.Boxes[i]; float2 d = b.Center - p, at = new float2(math.dot(d, b.X), math.dot(d, b.Z));
                if (math.abs(at.y) < b.Half.y && math.abs(at.x) - b.Half.x is float fx && fx > 0f && fx < look) sides.Add((b.X * math.sign(at.x), fx, false));
                if (math.abs(at.x) < b.Half.x && math.abs(at.y) - b.Half.y is float fz && fz > 0f && fz < look) sides.Add((b.Z * math.sign(at.y), fz, false));
            }
            for (int i = 0, j = w.In.Ring.Length - 1; i < w.In.Ring.Length; j = i++)
            {
                float d = Geo.SegDist(p, w.In.Ring[j], w.In.Ring[i], out float t);
                if (d < look && d > 0.01f && t > 0f && t < 1f) sides.Add(((w.In.Ring[j] + (w.In.Ring[i] - w.In.Ring[j]) * t - p) / d, d, false));
            }
            // Outward normal of the long wall, across and along the front.
            float2 slope = math.normalize(new float2(-type.Size.y, -type.Size.x));
            foreach (var s in sides)
                for (int wall = 0; wall < 3; wall++)
                {
                    float2 n = wall == 0 ? new float2(0f, 1f) : wall == 1 ? new float2(1f, 0f) : slope;
                    // Turn the wedge so that this wall looks at the side: n.x * X + n.y * Z = to, with X = (Z.y, -Z.x).
                    float2 z = new float2(n.y * s.to.x - n.x * s.to.y, n.x * s.to.x + n.y * s.to.y);
                    float2 xAxis = new float2(z.y, -z.x), stand = p + s.to * (s.far - radius - Gap), along = Geo.Perp(s.to);
                    for (int k = 0; k < 7; k++)
                    {
                        float2 at = stand + along * ((k + 1) / 2 * (k % 2 == 0 ? 0.5f : -0.5f));
                        var box = Box.Of(at - xAxis * middle.x - z * middle.y, z, half);
                        if (!Stands(w, box) || Clear(w, box)) continue;
                        float close = 0f; var tri = Wedge.Of(box);
                        for (int e = 0; e < 3; e++)
                        {
                            float2 a = tri.Point(e), b = tri.Point((e + 1) % 3), o = math.normalize(Geo.Perp(b - a)), m = (a + b) * 0.5f;
                            if (math.dot(o, Wedge.Middle(box) - m) > 0f) o = -o;
                            float2 beside = m + o * Snug;
                            if (!Geo.Inside(beside, w.In.Ring) || !Free(w, beside, 0f)) close += 1f;
                        }
                        if (close < 2f) continue;
                        float score = close + (s.lane ? wall == 0 ? 0.9f : wall == 2 ? 0.5f : 0.2f : 0f) - 0.02f * k;
                        if (score > most) { most = score; best = box; }
                    }
                }
            return most > 0f;
        }

        /// <summary>Like <see cref="Clear"/>, for the triangle in the rectangle.</summary>
        private static bool Stands(Work w, in Box box)
        {
            var tri = Wedge.Of(box); float lo = float.MaxValue, hi = float.MinValue;
            for (int i = 0; i < 3; i++)
            {
                float2 c = tri.Point(i);
                if (!Geo.Inside(c, w.In.Ring) || w.In.Water(c) > Wet) return false;
                float h = w.In.Height(c); lo = math.min(lo, h); hi = math.max(hi, h);
            }
            if (hi - lo > 1.2f) return false;
            foreach (int i in w.Near(w.BoxGrid, box.Center - box.Radius, box.Center + box.Radius)) if (tri.Overlaps(w.Boxes[i])) return false;
            foreach (int i in w.Near(w.SegGrid, box.Center - box.Radius, box.Center + box.Radius))
            { var g = w.Segs[i]; if (tri.Distance(g.a, g.b) < g.half + 0.06f) return false; }
            return true;
        }

        /// <summary>
        /// Small shacks in the ground no working home can use (out of a road's reach, or narrower than a lot). They are scenery:
        /// no lot, no residents, any angle. The passages that stay open between them are as narrow and crooked as real ones.
        /// </summary>
        private static void Infill(Work w)
        {
            if (w.In.Infill.Count == 0 || w.In.Density < 0.5f) return;
            var sizes = new List<InfillType>(); foreach (var i in w.In.Infill) if (!i.Stilts && !i.Wedge && i.Floors <= w.In.MaxFloors) sizes.Add(i);
            if (sizes.Count == 0) return;
            sizes.Sort((a, b) => (b.Size.x * b.Size.y).CompareTo(a.Size.x * a.Size.y));
            float2 lo = w.In.Ring[0], hi = lo;
            foreach (var p in w.In.Ring) { lo = math.min(lo, p); hi = math.max(hi, p); }
            var spots = new List<float2>();
            const float Step = 1.6f;
            for (float x = lo.x; x <= hi.x; x += Step)
                for (float y = lo.y; y <= hi.y; y += Step)
                {
                    float2 p = new float2(x, y) + w.Rng.NextFloat2(-0.6f, 0.6f);
                    if (Geo.Inside(p, w.In.Ring) && Free(w, p, 1.3f)) spots.Add(p);
                }
            for (int i = spots.Count - 1; i > 0; i--) { int j = w.Rng.NextInt(i + 1); var q = spots[i]; spots[i] = spots[j]; spots[j] = q; }
            foreach (var p in spots)
            {
                if ((w.Out.Infill.Count & 31) == 0) w.Stop.ThrowIfCancellationRequested();
                if (!Free(w, p, 1.2f)) continue;
                if (w.Rng.NextFloat() > 0.35f + 0.65f * w.In.Density) continue;
                // Lined up with the neighbours, more or less.
                float2 z = w.U; float near = 144f;
                foreach (int i in w.Near(w.BoxGrid, p - 10f, p + 10f))
                { float d = math.distancesq(w.Boxes[i].Center, p) / math.max(1f, w.Boxes[i].Radius); if (d < near) { near = d; z = w.Boxes[i].Z; } }
                bool done = false;
                for (int k = 0; k < sizes.Count * 2 && !done; k++)
                {
                    var type = sizes[k / 2];
                    if (k / 2 < sizes.Count - 1 && w.Rng.NextFloat() < 0.25f) continue;   // not always the biggest that fits
                    math.sincos(math.radians(w.Rng.NextFloat(-1f, 1f) * (w.In.Straight ? 2f : w.In.Style == LayoutStyle.Messy ? 42f : 14f)) + (k % 2) * math.PI * 0.5f, out float sn, out float cs);
                    var box = Box.Of(p, new float2(z.x * cs - z.y * sn, z.x * sn + z.y * cs), type.Size * 0.5f);
                    // A few nudges towards free ground.
                    for (int t = 0; t < 5 && !done; t++)
                    {
                        if (t > 0) box.Center = p + w.Rng.NextFloat2(-1.6f, 1.6f);
                        if (!Clear(w, box)) continue;
                        w.AddBox(box.Grow(0.02f));
                        w.Out.Infill.Add(new PlacedInfill { Type = type, Box = box });
                        done = true;
                    }
                }
            }
            if (w.In.Density >= FillHolesFrom) Holes(w, sizes, lo, hi);
        }

        private const float FillHolesFrom = 0.8f;

        /// <summary>The last holes: goes over the ground in small steps and turns every shack until one fits. Nothing big stays open.</summary>
        private static void Holes(Work w, List<InfillType> sizes, float2 lo, float2 hi)
        {
            const float Step = 0.8f; const int Turns = 6;
            float least = float.MaxValue;
            foreach (var t in sizes) least = math.min(least, math.cmin(t.Size));
            int count = 0;
            for (float x = lo.x; x <= hi.x; x += Step)
                for (float y = lo.y; y <= hi.y; y += Step)
                {
                    if ((count++ & 255) == 0) w.Stop.ThrowIfCancellationRequested();
                    var p = new float2(x, y);
                    if (!Geo.Inside(p, w.In.Ring) || !Free(w, p, least * 0.49f)) continue;
                    float2 z = w.U; float near = float.MaxValue;
                    foreach (int i in w.Near(w.BoxGrid, p - 8f, p + 8f))
                    { float d = math.distancesq(w.Boxes[i].Center, p); if (d < near) { near = d; z = w.Boxes[i].Z; } }
                    bool done = false;
                    foreach (var type in sizes)
                        for (int k = 0; k < Turns && !done; k++)
                        {
                            math.sincos(k * math.PI / Turns, out float sn, out float cs);
                            var box = Box.Of(p, new float2(z.x * cs - z.y * sn, z.x * sn + z.y * cs), type.Size * 0.5f);
                            if (!Clear(w, box)) continue;
                            w.AddBox(box);
                            w.Out.Infill.Add(new PlacedInfill { Type = type, Box = box });
                            done = true;
                        }
                }
        }

        private static bool Clear(Work w, in Box box, bool ground = true)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            for (int i = 0; ground && i < 4; i++)
            {
                float2 c = box.Corner(i);
                if (!Geo.Inside(c, w.In.Ring) || w.In.Water(c) > 0.2f) return false;
                float h = w.In.Height(c); lo = math.min(lo, h); hi = math.max(hi, h);
            }
            if (hi - lo > 1.2f) return false;
            foreach (int i in w.Near(w.BoxGrid, box.Center - box.Radius, box.Center + box.Radius)) if (Geo.Overlap(box, w.Boxes[i])) return false;
            foreach (int i in w.Near(w.SegGrid, box.Center - box.Radius, box.Center + box.Radius))
            { var g = w.Segs[i]; if (Geo.BoxSeg(box, g.a, g.b) < g.half + 0.06f) return false; }
            return true;
        }

        private static void Lamps(Work w)
        {
            if (!w.In.Lamps) return;
            foreach (bool roads in new[] { true, false })
                foreach (var n in w.Out.Nets)
                {
                    w.Stop.ThrowIfCancellationRequested();
                    if (n.Road != roads) continue;
                    float length = math.distance(n.A, n.B), half = (n.Road ? w.In.LaneWidth : w.In.PathWidth) * 0.5f;
                    float2 t = (n.B - n.A) / math.max(0.01f, length), o = Geo.Perp(t);
                    for (float at = 0.5f; at < length; at += 0.75f)
                        foreach (float side in new[] { 1f, -1f })
                        {
                            float2 p = n.A + t * at + o * side * (half + 0.42f);
                            bool close = false;
                            foreach (var q in w.Out.Lamps) if (math.distancesq(q.Center, p) < 28f * 28f) { close = true; break; }
                            if (close) continue;
                            var box = Box.Of(p, -o * side, new float2(0.3f, 0.3f));
                            if (!Clear(w, box)) continue;
                            w.Out.Lamps.Add(box);
                            w.AddBox(box);
                        }
                }
        }

        private static void Trees(Work w)
        {
            float2 lo = w.In.Ring[0], hi = lo;
            foreach (var p in w.In.Ring) { lo = math.min(lo, p); hi = math.max(hi, p); }
            int want = (int)math.round(Geo.Area(w.In.Ring) / 10000f * w.In.Trees);
            for (int tries = 0; tries < want * 60 && w.Out.Trees.Count < want; tries++)
            {
                if ((tries & 255) == 0) w.Stop.ThrowIfCancellationRequested();
                float2 p = w.Rng.NextFloat2(lo, hi);
                if (!Geo.Inside(p, w.In.Ring) || !Free(w, p, 1.3f)) continue;
                bool close = false;
                foreach (var q in w.Out.Trees) if (math.distancesq(p, q) < 9f) { close = true; break; }
                if (close) continue;
                w.Out.Trees.Add(p);
                w.AddBox(Box.Of(p, new float2(0f, 1f), 0.9f));
            }
        }

        /// <summary>A half basketball court per ~1.2 ha, on a lane: the one open space every barangay keeps.</summary>
        private static void Courts(Work w, List<Lane> lanes)
        {
            int want = (int)math.floor(Geo.Area(w.In.Ring) / 12000f);
            for (int tries = 0; tries < 60 && w.Out.Courts.Count < want && lanes.Count > 0; tries++)
            {
                var l = lanes[w.Rng.NextInt(lanes.Count)];
                float s = w.Rng.NextFloat(6f, math.max(7f, l.S1 - l.S0 - 24f));
                if (!Fit(w, l.Line, w.In.LaneWidth * 0.5f, w.Rng.NextBool() ? 1f : -1f, 0, s, 16f, 12f, out Box court)) continue;
                bool close = false;
                foreach (var c in w.Out.Courts) close |= math.distance(c.Center, court.Center) < 70f;
                if (close) continue;
                w.Out.Courts.Add(court);
                w.AddBox(court);
            }
        }
    }
}
