using System;
using System.Collections.Generic;
using System.Linq;
using Eskinita.Core;
using Unity.Mathematics;
using Xunit;

namespace Eskinita.Tests
{
    public class ClusterTests
    {
        /// <summary>About the player's own PH houses: 4.4 to 5.8 m.</summary>
        internal static readonly ClusterBlock[] Blocks =
        {
            new ClusterBlock { Size = new float2(4.6f, 4.9f) }, new ClusterBlock { Size = new float2(5.2f, 4.4f), Store = true }, new ClusterBlock { Size = new float2(4.9f, 5.3f) },
            new ClusterBlock { Size = new float2(5.8f, 5.0f) }, new ClusterBlock { Size = new float2(4.4f, 4.6f), Store = true }, new ClusterBlock { Size = new float2(5.4f, 5.6f) },
        };

        public static IEnumerable<object[]> All() => from l in ClusterPacker.Lots from n in Enumerable.Range(1, 12) select new object[] { l.width, l.depth, (uint)(n * 7919) };

        [Theory, MemberData(nameof(All))]
        public void Cluster_is_dense_and_stays_on_its_lot(int width, int depth, uint seed)
        {
            var homes = ClusterPacker.Pack(width, depth, Blocks, true, seed);
            Assert.InRange(homes.Count, ClusterPacker.Fewest, ClusterPacker.Most + 6);
            float w = width * 8f, d = depth * 8f;
            var boxes = homes.Select(h => { math.sincos(h.Yaw, out float s, out float c); return Box.Of(h.Center, new float2(s, c), Blocks[h.Block].Size * 0.5f); }).ToList();
            foreach (var b in boxes)
                for (int i = 0; i < 4; i++)
                {
                    var c = b.Corner(i);
                    Assert.InRange(math.abs(c.x), 0f, w / 2 + ClusterPacker.SideSpill + 0.45f);
                    Assert.InRange(c.y, -d / 2 - ClusterPacker.BackSpill - 0.45f, d / 2 + 0.15f);
                }
            int covered = 0, all = 0; float edge = 0f;
            for (float x = -w / 2 + 0.25f; x < w / 2; x += 0.5f)
                for (float y = -d / 2 + 0.25f; y < d / 2; y += 0.5f, all++)
                    if (boxes.Any(b => math.abs(math.dot(new float2(x, y) - b.Center, b.X)) <= b.Half.x && math.abs(math.dot(new float2(x, y) - b.Center, b.Z)) <= b.Half.y)) covered++;
            edge = boxes.Max(b => Enumerable.Range(0, 4).Max(i => b.Corner(i).x));
            Assert.True(covered >= 0.9f * all, $"{covered * 100 / all}% covered by {homes.Count} houses");
            Assert.True(edge > w / 2 + 0.3f, "the houses do not reach over the side of the lot");
            Assert.Contains(homes, h => Blocks[h.Block].Store && h.Yaw < 0.1f);
        }

        /// <summary>Two, three and four floors stand side by side: a row of one height reads as one long box.</summary>
        [Fact]
        public void Neighbours_differ_in_height()
        {
            var blocks = Enumerable.Range(0, 24).Select(i => new ClusterBlock { Size = new float2(4.9f + i % 5 * 0.15f, 5.2f), Floors = new[] { 2, 3, 4, 3, 2, 4, 1, 3 }[i % 8] }).ToArray(); int same = 0, pairs = 0;
            for (uint seed = 1; seed <= 40; seed++)
            {
                var front = ClusterPacker.Pack(4, 3, blocks, false, seed).Where(h => h.Center.y > 7f).OrderBy(h => h.Center.x).ToList();
                Assert.True(front.Select(h => blocks[h.Block].Floors).Distinct().Count() >= 3, "too few heights in one row"); Assert.True(front.Max(h => h.Center.y) - front.Min(h => h.Center.y) > 0.15f, "the fronts are in one line");
                for (int i = 1; i < front.Count; i++, pairs++) if (blocks[front[i].Block].Floors == blocks[front[i - 1].Block].Floors) same++;
            }
            Assert.True(same < 0.08f * pairs, $"{same} of {pairs} neighbours have the same height");
        }

        [Fact]
        public void Same_seed_same_cluster() =>
            Assert.Equal(ClusterPacker.Pack(3, 3, Blocks, false, 5).Select(h => h.Center.x), ClusterPacker.Pack(3, 3, Blocks, false, 5).Select(h => h.Center.x));
    }
}
