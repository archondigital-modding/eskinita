using System;
using System.Linq;
using System.Threading;
using Eskinita.Core;
using Unity.Mathematics;
using Xunit;
using Xunit.Abstractions;

namespace Eskinita.Tests
{
    /// <summary>The author's figures: about five hectares hold 1,000 to 3,000 households. Their size follows the census: a little over four.</summary>
    public class PeopleTests
    {
        private readonly ITestOutputHelper _out;
        public PeopleTests(ITestOutputHelper o) => _out = o;

        [Fact]
        public void Families_have_one_to_nine_people_and_about_four_on_average()
        {
            var sizes = Enumerable.Range(0, 65536).Select(i => People.FamilySize((ushort)i)).ToList();
            Assert.Equal(1, sizes.Min()); Assert.Equal(People.Largest, sizes.Max());
            Assert.Equal(Enumerable.Range(1, 9), sizes.Distinct().OrderBy(x => x));
            Assert.InRange(People.AverageFamily, 4.1f, 4.3f);   // Baseco, census 2015: 4.24
            // The game's own arrivals of 1 to 5 people, filled up: as the panel promises.
            int[] arriving = { 36, 30, 18, 11, 5 };
            double filled = arriving.Select((share, i) => share / 100.0 * sizes.Average(s => (double)Math.Max(s, i + 1))).Sum();
            Assert.InRange(filled, People.AverageFamily - 0.05, People.AverageFamily + 0.05);
        }

        [Fact]
        public void Loading_a_city_again_and_again_does_not_make_families_grow()
        {
            for (int first = 0; first < 65536; first += 13)
                for (int arrived = 1; arrived <= 5; arrived++)
                {
                    int size = Math.Max(arrived, People.FamilySize((ushort)first));
                    for (int load = 0; load < 5; load++) Assert.Equal(size, size >= People.Settled ? size : Math.Max(size, People.FamilySize((ushort)first)));
                }
        }

        [Fact]
        public void Relatives_are_adults_children_and_elders() =>
            Assert.Equal(new short[] { 1, 2, 3 }, Enumerable.Range(0, 100).Select(i => People.Relative(i / 100f)).Distinct().OrderBy(x => x));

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
                Assert.InRange(households, 900, 3300); Assert.InRange(households * People.AverageFamily, 3700, 14500);
            }
        }
    }
}
