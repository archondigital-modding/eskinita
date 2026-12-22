// Eskinita: how many people live in a settlement. Figures the author gave for Metro Manila: 1,000 to 3,000 households on an
// area of about five hectares, three to nine people in each.
using System;

namespace Eskinita.Core
{
    public static class People
    {
        /// <summary>
        /// One household in a house of one or two floors, two in three floors, three in four. Five hectares hold about 1,500 houses,
        /// so this already gives the upper end of the author's figures.
        /// </summary>
        public static int Households(int floors) => Math.Max(1, floors - 1);

        public const int Smallest = 3, Largest = 9;
        private static readonly int[] Share = { 17, 23, 22, 16, 11, 6, 5 };   // of 100 households: with 3, 4, ... 9 people

        /// <summary>Size of a family, from an even roll of 0 up to 1. Five on average.</summary>
        public static int FamilySize(float roll)
        {
            float at = Math.Min(Math.Max(roll, 0f), 0.9999f) * 100f;
            for (int i = 0; i < Share.Length; i++) { if (at < Share[i]) return Smallest + i; at -= Share[i]; }
            return Largest;
        }

        public static float AverageFamily { get { float sum = 0f; for (int i = 0; i < Share.Length; i++) sum += Share[i] * (Smallest + i); return sum / 100f; } }

        /// <summary>The game's age groups for a citizen it has yet to finish: 1 adult, 2 child or teenager, 3 elder.</summary>
        public static short Relative(float roll) => roll < 0.55f ? (short)2 : roll < 0.88f ? (short)1 : (short)3;

        /// <summary>
        /// Floor space per household as the game counts it (lot cells times this, shared by all). About what vanilla dense low rent
        /// homes leave: crowded, but not so that people move out again.
        /// </summary>
        public static float SpaceMultiplier(int households, int cells) => Math.Max(1f, 0.4f * households / Math.Max(1, cells));
    }
}
