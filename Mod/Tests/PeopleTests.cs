using System;
using System.Linq;
using System.Threading;
using Eskinita.Core;
using Unity.Mathematics;
using Xunit;
using Xunit.Abstractions;

namespace Eskinita.Tests
{
    /// <summary>The author's figures: about five hectares hold 1,000 to 3,000 households of three to nine people.</summary>
    public class PeopleTests
    {
        private readonly ITestOutputHelper _out;
        public PeopleTests(ITestOutputHelper o) => _out = o;

        [Fact]
        public void Families_have_three_to_nine_people()
        {
            var sizes = Enumerable.Range(0, 1000).Select(i => People.FamilySize(i / 1000f)).ToList();
            Assert.Equal(3, sizes.Min()); Assert.Equal(9, sizes.Max()); Assert.InRange(sizes.Average(), 4.6, 5.4); Assert.Equal(People.AverageFamily, sizes.Average(), 1);
            Assert.Equal(9, People.FamilySize(1f)); Assert.Equal(3, People.FamilySize(0f));
            Assert.Equal(new short[] { 1, 2, 3 }, Enumerable.Range(0, 100).Select(i => People.Relative(i / 100f)).Distinct().OrderBy(x => x));
        }

        [Theory, InlineData(LayoutStyle.Organic), InlineData(LayoutStyle.Grid), InlineData(LayoutStyle.Messy)]
        public void Five_hectares_hold_a_real_settlement(LayoutStyle style)
        {
            var ring = new[] { new float2(0, 0), new float2(280, 0), new float2(280, 180), new float2(0, 180) };   // 5.04 ha
            var floors = new[] { 2, 3, 4, 3, 2, 1, 3, 4 };
            var blocks = Enumerable.Range(0, 24).Select(i => new ClusterBlock { Size = new float2(4.9f + i % 5 * 0.15f, 5.2f), Floors = floors[i % 8] }).ToArray();
            var homes = new System.Collections.Generic.List<HomeType>(); uint seed = 0x51u;
            foreach (var loose in new[] { false, true })
                foreach (var (w, d, count) in loose ? ClusterPacker.LooseLots : ClusterPacker.Lots.Concat(ClusterPacker.Fillers).ToArray())
                    for (int n = 1; n <= count; n++)
                    {
                        seed = seed * 2654435761u + 1u; var group = loose ? ClusterPacker.Scatter(w, d, blocks, seed) : ClusterPacker.Pack(w, d, blocks, false, seed);
                        homes.Add(new HomeType { Prefab = $"{loose}{w}x{d}-{n}", Width = w, Depth = d, Floors = 4, Loose = loose, Dwellings = group.Count, Households = group.Sum(h => People.Households(blocks[h.Block].Floors)), Spill = loose ? ClusterPacker.LooseSpill : ClusterPacker.SideSpill });
                    }
            foreach (var grouping in new[] { Grouping.Packed, Grouping.Loose })
            {
                var input = new SettlementInput { Style = style, Ring = ring, Seed = 3, Homes = homes, Grouping = grouping, LaneWidth = 4f, PathWidth = 1.6f, Density = 0.97f, Winding = 0.8f, MaxFloors = 4, Infill = blocks.Select((b, i) => new InfillType { Prefab = "S" + i, Size = b.Size, Floors = b.Floors }).ToArray() };
                input.Existing.Add(new SitePath { Points = new[] { new float2(-60, -9), new float2(340, -9) }, Half = 8f, Road = true, Id = 7 });
                var s = SettlementPlanner.Plan(input, CancellationToken.None); int households = s.Homes.Sum(h => h.Type.Households);
                _out.WriteLine($"PEOPLE {style} {grouping}: {s.Homes.Sum(h => h.Type.Dwellings)} houses, {households} households, about {households * People.AverageFamily:0} people on 5 ha");
                Assert.InRange(households, 900, 3300); Assert.InRange(households * People.AverageFamily, 5000, 17000);
            }
        }
    }
}
