// Eskinita: packs single houses into one cluster of 9 to 36 homes on one lot, wall to wall, the way a slum block grows:
// uneven rows, houses turned any way round, walls inside each other, and the outer ones standing a little over the edge of
// the lot, so that two clusters side by side have no seam. Pure geometry, tested without the game.
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Mathematics;
using Random = Unity.Mathematics.Random;

namespace Eskinita.Core
{
    /// <summary>A house a cluster may use: the ground it covers (x across its front, y deep).</summary>
    public struct ClusterBlock { public float2 Size; public bool Store; public int Floors; }

    /// <summary>One house of a cluster: position on the lot (x across, y towards the lane) and turn in radians.</summary>
    public struct ClusterHome { public int Block; public float2 Center; public float Yaw; }

    public static class ClusterPacker
    {
        /// <summary>How far houses stand over the lot: to the neighbours, and to the alley behind.</summary>
        public const float SideSpill = 0.6f, BackSpill = 0.2f;
        /// <summary>Walls overlap by up to this share of a house; never less than none.</summary>
        private const float Tightest = 0.8f;
        /// <summary>The houses at the lane stand back by up to this much, each by its own: no straight wall of fronts.</summary>
        private const float FrontStep = 0.7f;
        public const int Fewest = 9, Most = 36;

        /// <summary>Lots a cluster can have, in 8 m cells, and how many different ones of each.</summary>
        public static readonly (int width, int depth, int count)[] Lots = { (2, 2, 3), (3, 2, 2), (4, 2, 2), (2, 3, 3), (3, 3, 4), (4, 3, 3), (1, 3, 2), (1, 4, 2), (2, 4, 3), (3, 4, 3) };
        /// <summary>Small groups of the same kind, for the places no cluster fits: a single house would leave holes around it.</summary>
        public static readonly (int width, int depth, int count)[] Fillers = { (1, 1, 4), (2, 1, 3), (1, 2, 3) };

        public static List<ClusterHome> Pack(int width, int depth, IReadOnlyList<ClusterBlock> blocks, bool store, uint seed)
        {
            var homes = new List<ClusterHome>();
            if (blocks.Count == 0) return homes;
            var rng = new Random(seed == 0 ? 1u : seed);
            for (int i = 0; i < 4; i++) rng.NextUInt();
            float mean = 0f;
            foreach (var b in blocks) mean += (b.Size.x + b.Size.y) * 0.5f;
            mean /= blocks.Count;
            float across = width * SettlementPlanner.Cell + 2f * SideSpill, deep = depth * SettlementPlanner.Cell + BackSpill;
            // Small houses would give more homes than a cluster should have: then the rows are looser, still without gaps.
            int rows = math.max(2, (int)math.ceil(deep / mean)), perRow = math.max(2, (int)math.ceil(across / mean));
            while (rows * perRow > Most && perRow > 2 && across / (perRow - 1) < mean * 1.02f) perRow--;

            var line = new List<(int block, int turn, float2 size)>[rows];
            var rowDepth = new float[rows]; float total = 0f;
            for (int r = 0; r < rows; r++)
            {
                line[r] = Row(blocks, rng.NextUInt() | 1u, r == 0, r == rows - 1, store && r == 0, across, perRow);
                foreach (var h in line[r]) rowDepth[r] += h.size.y;
                rowDepth[r] /= line[r].Count;
                total += rowDepth[r];
            }
            float squeeze = math.min(1f, deep / total), z = depth * SettlementPlanner.Cell * 0.5f - 0.1f;
            for (int r = 0; r < rows; r++)
            {
                float sum = 0f;
                foreach (var h in line[r]) sum += h.size.x;
                float f = across / sum, x = -across * 0.5f, step = rowDepth[r] * squeeze;
                foreach (var (block, turn, size) in line[r])
                {
                    // The front row keeps to the line of the lane; the others stand as they like.
                    float y = r == 0 ? z - size.y * 0.5f - rng.NextFloat(0f, FrontStep) : r == rows - 1 ? -deep + depth * SettlementPlanner.Cell * 0.5f + size.y * 0.5f : z - step * 0.5f + rng.NextFloat(-0.35f, 0.35f);
                    float cx = math.clamp(x + size.x * f * 0.5f, (size.x - across) * 0.5f, (across - size.x) * 0.5f);
                    homes.Add(new ClusterHome { Block = block, Center = new float2(cx, y), Yaw = turn * math.PI * 0.5f + math.radians(rng.NextFloat(-1f, 1f) * (r == 0 ? 1.5f : 4f)) });
                    x += size.x * f;
                }
                z -= step;
            }
            return homes;
        }

        /// <summary>Loose groups: the same lots, but separate shacks at odd angles with crooked passages between them.</summary>
        // Deep ones reach the middle of a block: nobody can live where no lot with a front on a lane reaches.
        public static readonly (int width, int depth, int count)[] LooseLots = { (1, 1, 3), (2, 1, 2), (1, 2, 2), (2, 2, 2), (3, 2, 1), (1, 3, 2), (2, 3, 2), (3, 3, 2), (1, 4, 2), (2, 4, 3), (3, 4, 3), (1, 5, 1), (2, 5, 2), (3, 5, 1), (1, 6, 1), (2, 6, 2), (3, 6, 1) };
        public const float LooseSpill = 0.3f;
        /// <summary>Smaller than this it is a shed: it stands there, but nobody is counted in it.</summary>
        public const float SmallestHome = 9f;

        /// <summary>Shacks scattered over a lot until none fits any more. They never touch; the ones at the lane face it.</summary>
        public static List<ClusterHome> Scatter(int width, int depth, IReadOnlyList<ClusterBlock> blocks, uint seed)
        {
            const float Step = 0.5f, Gap = 0.12f, Skip = 0.35f, SomeSheds = 0.03f, Odd = 13f, OddAtLane = 5f;
            var homes = new List<ClusterHome>();
            if (blocks.Count == 0) return homes;
            var rng = new Random(seed == 0 ? 1u : seed);
            for (int i = 0; i < 4; i++) rng.NextUInt();
            float2 half = new float2(width, depth) * SettlementPlanner.Cell * 0.5f, lo = -half - new float2(LooseSpill, BackSpill), hi = half + new float2(LooseSpill, 0f);
            var order = new List<int>(); for (int i = 0; i < blocks.Count; i++) order.Add(i);
            var spots = new List<float2>();
            for (float x = lo.x; x <= hi.x; x += Step) for (float y = lo.y; y <= hi.y; y += Step) spots.Add(new float2(x, y));
            Shuffle(spots, ref rng);
            var taken = new List<Box>();
            // Houses first, big before small with some left to chance; then what still fits, and a few sheds.
            for (int pass = 0; pass < 2; pass++)
                foreach (var spot in spots)
                {
                    if (taken.Exists(b => Geo.BoxSeg(b, spot, spot) < 1f)) continue;
                    Shuffle(order, ref rng);
                    // A handful is choice enough; stable, so equals stay shuffled.
                    foreach (int k in order.Take(pass == 0 ? 6 : order.Count).OrderByDescending(i => Class(blocks[i])))
                    {
                        bool shed = blocks[k].Size.x * blocks[k].Size.y < SmallestHome;
                        if (pass == 0 ? shed || rng.NextFloat() < Skip : shed && rng.NextFloat() > SomeSheds) continue;
                        bool atLane = spot.y > half.y - 5f; int turn = atLane ? 0 : rng.NextInt(4);
                        float yaw = turn * math.PI * 0.5f + math.radians(rng.NextFloat(-1f, 1f) * (atLane ? OddAtLane : Odd));
                        math.sincos(yaw, out float sn, out float cs);
                        var box = Box.Of(spot, new float2(sn, cs), blocks[k].Size * 0.5f); bool inside = true;
                        for (int i = 0; i < 4; i++) { float2 c = box.Corner(i); inside &= math.all(c >= lo) && math.all(c <= hi); }
                        if (!inside || taken.Exists(b => Geo.Overlap(box, b))) continue;
                        taken.Add(box.Grow(Gap));
                        homes.Add(new ClusterHome { Block = k, Center = spot, Yaw = yaw });
                        break;
                    }
                }
            return homes;
        }

        /// <summary>Houses of about one size are equals, so that all of them get used.</summary>
        private static int Class(in ClusterBlock b) => (int)(b.Size.x * b.Size.y / 9f);

        private static void Shuffle<T>(List<T> list, ref Random rng)
        {
            for (int i = list.Count - 1; i > 0; i--) { int j = rng.NextInt(i + 1); (list[i], list[j]) = (list[j], list[i]); }
        }

        /// <summary>How far houses stand over the front of their lot, on the lane: a group has to move back by this much.</summary>
        public static float OverFront(int depth, IReadOnlyList<Box> taken)
        {
            float most = 0f;
            foreach (var b in taken) for (int i = 0; i < 4; i++) most = math.max(most, b.Corner(i).y - depth * SettlementPlanner.Cell * 0.5f);
            return most;
        }

        /// <summary>More houses for a lot that already has some: one wherever it fits without standing deep inside another.</summary>
        public static List<ClusterHome> FillIn(int width, int depth, IReadOnlyList<Box> taken, IReadOnlyList<ClusterBlock> blocks, uint seed)
        {
            const float Step = 0.5f, Into = 0.35f;
            var rng = new Random(seed == 0 ? 1u : seed); rng.NextUInt();
            var all = new List<Box>(taken); var homes = new List<ClusterHome>();
            float2 half = new float2(width, depth) * SettlementPlanner.Cell * 0.5f, lo = -half - new float2(SideSpill, BackSpill), hi = half + new float2(SideSpill, 0f);
            for (float y = hi.y; y >= lo.y; y -= Step)
                for (float x = lo.x; x <= hi.x; x += Step)
                {
                    int first = rng.NextInt(math.max(1, blocks.Count));
                    for (int k = 0; k < blocks.Count * 2; k++)
                    {
                        int b = (first + k / 2) % blocks.Count, turn = y > half.y - 6f ? 0 : (k & 1) + 1;
                        float2 size = (turn & 1) == 0 ? blocks[b].Size : blocks[b].Size.yx, at = new float2(x, y);
                        if (math.any(at - size * 0.5f < lo) || math.any(at + size * 0.5f > hi)) continue;
                        var box = Box.Of(at, new float2(0f, 1f), size * 0.5f - Into);
                        if (all.Exists(o => Geo.Overlap(box, o))) continue;
                        all.Add(box);
                        homes.Add(new ClusterHome { Block = b, Center = at, Yaw = turn * math.PI * 0.5f });
                        break;
                    }
                }
            return homes;
        }

        /// <summary>Houses for one row: at least enough to close it, at most so many that they overlap by a fifth.</summary>
        private static List<(int, int, float2)> Row(IReadOnlyList<ClusterBlock> blocks, uint seed, bool front, bool back, bool store, float across, int about)
        {
            var rng = new Random(seed);
            var row = new List<(int block, int turn, float2 size)>(); float sum = 0f; int last = -1;
            int shop = store ? rng.NextInt(math.max(1, about - 1)) : -1;   // the last place may stay empty
            for (int guard = 0; guard < 200 && sum < across; guard++)
            {
                int b = rng.NextInt(blocks.Count);
                if (b == last && blocks.Count > 1) b = (b + 1) % blocks.Count;
                // Not the same height twice in a row, when there is a choice.
                for (int k = 0; k < 3 && last >= 0 && blocks[b].Floors > 0 && blocks[b].Floors == blocks[last].Floors; k++) b = rng.NextInt(blocks.Count);
                if (row.Count == shop) for (int k = 0; k < blocks.Count; k++) if (blocks[(b + k) % blocks.Count].Store) { b = (b + k) % blocks.Count; break; }
                int turn = front ? 0 : back ? 2 : rng.NextInt(4);
                float2 size = (turn & 1) == 0 ? blocks[b].Size : blocks[b].Size.yx;
                if (sum > 0f && across / (sum + size.x) < Tightest && sum >= across * 0.95f) break;
                row.Add((b, turn, size)); sum += size.x; last = b;
            }
            return row;
        }
    }
}
