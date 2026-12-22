using System;

namespace Eskinita.Core
{
    /// <summary>What the kit's own assets hold (AssetKit/build_kit.py makes the meshes with these names).</summary>
    public sealed class HomeSpec
    {
        public string Name; public int Width, Depth, Households, Floors; public bool Store;
        /// <summary>Separate houses on the lot.</summary>
        public int Dwellings = 1;

        public static HomeSpec Of(string name, int width, int depth, int households, int floors, bool store = false, int dwellings = 1) =>
            new HomeSpec { Name = name, Width = width, Depth = depth, Households = households, Floors = floors, Store = store, Dwellings = dwellings };
    }

    public static class HomeSpecs
    {
        public static readonly HomeSpec[] All =
        {
            HomeSpec.Of("ESKKubo01", 1, 1, 4, 1),
            HomeSpec.Of("ESKBarong01", 1, 1, 5, 2),
            HomeSpec.Of("ESKBarong02", 1, 1, 5, 2),
            HomeSpec.Of("ESKPatong01", 1, 1, 7, 3),
            HomeSpec.Of("ESKPatong02", 1, 1, 7, 3),
            HomeSpec.Of("ESKTindahan01", 1, 1, 5, 2, true),
            HomeSpec.Of("ESKTindahan02", 1, 1, 7, 3, true),
            HomeSpec.Of("ESKHilera01", 2, 1, 11, 2),
            HomeSpec.Of("ESKHilera02", 2, 1, 14, 3),
            HomeSpec.Of("ESKHilera03", 2, 1, 14, 3, true),
            HomeSpec.Of("ESKLooban01", 1, 2, 14, 2),
            HomeSpec.Of("ESKLooban02", 1, 2, 14, 3),
            HomeSpec.Of("ESKLooban03", 1, 3, 19, 3),
            HomeSpec.Of("ESKKumpol01", 2, 2, 17, 4, false, 9),
            HomeSpec.Of("ESKKumpol02", 2, 2, 17, 4, true, 9),
            HomeSpec.Of("ESKPurok01", 2, 3, 28, 4, true, 15),
            HomeSpec.Of("ESKPurok02", 2, 3, 28, 4, false, 15),
            HomeSpec.Of("ESKPurok03", 3, 3, 43, 4, true, 23),
            HomeSpec.Of("ESKPurok04", 3, 3, 43, 4, false, 23),
            HomeSpec.Of("ESKPurok05", 4, 3, 65, 4, true, 35),
            HomeSpec.Of("ESKPurok06", 4, 3, 67, 4, false, 36),
            // Single small houses, one and two floors
            HomeSpec.Of("ESKKubo02", 1, 1, 3, 1),
            HomeSpec.Of("ESKKubo03", 1, 1, 3, 1),
            HomeSpec.Of("ESKKubo04", 1, 1, 3, 1),
            HomeSpec.Of("ESKKubo05", 1, 1, 3, 1),
            HomeSpec.Of("ESKKubo06", 1, 1, 3, 1),
            HomeSpec.Of("ESKKubo07", 1, 1, 3, 1),
            HomeSpec.Of("ESKTindahan03", 1, 1, 3, 1, true),
            HomeSpec.Of("ESKHilera04", 2, 1, 6, 1),
            HomeSpec.Of("ESKLooban04", 1, 2, 6, 1),
            HomeSpec.Of("ESKBakuran01", 1, 1, 3, 1),
            HomeSpec.Of("ESKBakuran02", 1, 1, 5, 2),
            HomeSpec.Of("ESKBarong03", 1, 1, 5, 2),
            HomeSpec.Of("ESKBarong04", 1, 1, 5, 2),
            HomeSpec.Of("ESKBarong05", 1, 1, 6, 2),
            HomeSpec.Of("ESKBarong06", 1, 1, 5, 2),
            HomeSpec.Of("ESKBarong07", 1, 1, 5, 2),
            HomeSpec.Of("ESKBarong08", 1, 1, 5, 2),
            HomeSpec.Of("ESKTindahan04", 1, 1, 5, 2, true),
            HomeSpec.Of("ESKHilera05", 2, 1, 11, 2),
            HomeSpec.Of("ESKHilera06", 2, 1, 10, 2),
            HomeSpec.Of("ESKLooban05", 1, 2, 11, 2),
        };

        public static HomeSpec Find(string prefab)
        {
            foreach (var s in All) if (prefab != null && prefab.StartsWith(s.Name, StringComparison.Ordinal)) return s;
            return null;
        }
    }
}
