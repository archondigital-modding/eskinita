using System;
using System.Linq;
using System.Threading;
using Eskinita.Core;
using Placemaker.Core;
using Placemaker.Core.Build;
using Xunit;

namespace Eskinita.Tests
{
    /// <summary>The pack is optional twice over: people may not have it, and people who have it may switch it off.</summary>
    public class RealVisionTests
    {
        private const string Surface = "Test Cobble 027 Surface";
        private static string Installed(string name) => "RealVision Decals Ground " + name + " Decal";

        private static AreaPlan Plan(bool installed, bool? on)
        {
            var input = PlannerTests.Input("bent", "magulo", 7);
            LanePool.Publish(installed ? RealVision.Decals.Select(d => new GroundDecal { Prefab = Installed(d.name), Kind = d.kind, Length = d.length, Width = d.width }) : Array.Empty<GroundDecal>(), installed ? Surface : "");
            try
            {
                input.Settings.Values["courts"] = true;
                if (on.HasValue) input.Settings.Values["realvision"] = on.Value;
                return new EskinitaLayer().Plan(input, CancellationToken.None);
            }
            finally { LanePool.Publish(Array.Empty<GroundDecal>(), ""); }
        }

        private static int Decals(AreaPlan p) => p.Objects.Count(o => o.Role == ObjectRole.Decal);
        private static int FromPack(AreaPlan p) => p.Objects.Count(o => o.Asset.Id.StartsWith("RealVision", StringComparison.Ordinal)) + p.Surfaces.Count(s => s.Asset.Id == Surface);

        [Fact]
        public void UsedWhenInstalledUnlessSwitchedOff()
        {
            Assert.True(FromPack(Plan(true, null)) > 20);
            var off = Plan(true, false);
            Assert.Equal(0, FromPack(off));
            Assert.True(Decals(off) > 20, "the lanes still get decals");
        }

        [Fact]
        public void NothingIsAskedForThatIsNotInstalled()
        {
            foreach (bool on in new[] { true, false })
            {
                var plan = Plan(false, on);
                Assert.False(plan.HasErrors);
                Assert.Equal(0, FromPack(plan));
                Assert.True(Decals(plan) > 20);
            }
        }

        /// <summary>With the switch off Placemaker picks the decals: it must not pick the pack's after all.</summary>
        [Fact]
        public void AutomaticPicksNeverTakeThePack()
        {
            foreach (var d in RealVision.Decals)
                foreach (var category in new[] { AssetCategories.DecalCracks, AssetCategories.DecalDirt, AssetCategories.DecalPuddles, AssetCategories.DecalLitter })
                    Assert.False(AssetHeuristics.AutoEligible(category, Installed(d.name), AssetTraits.DecalMesh), d.name + " in " + category);
        }
    }
}
