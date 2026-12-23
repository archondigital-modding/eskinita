// Eskinita: how many people live in a settlement. About five hectares hold 1,000 to 3,000 households, as the author gave for
// Metro Manila; Baseco has some 1,300 in that space, Parola some 2,300. People in a household: 4.24 in Baseco (census 2015).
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

        /// <summary>A family of this many counts as complete after loading, so that one that lost somebody is not filled up again.</summary>
        public const int Settled = 3;
        public const int Largest = 9;
        private static readonly int[] Share = { 15, 15, 16, 18, 14, 10, 6, 4, 2 };   // of 100 households: to be filled up to 1, 2, ... 9 people
        /// <summary>How the game's own households arrive, of 100: 1, 2, ... 5 people. Estimated: 2.2 on average in the author's cities.</summary>
        private static readonly int[] Arriving = { 36, 30, 18, 11, 5 };

        /// <summary>
        /// The size a household is filled up to, from the number the game gave its first member. That number is in the save, so a
        /// household of one or two is not filled up anew each time the city is loaded.
        /// </summary>
        public static int FamilySize(ushort firstMember)
        {
            uint at = (firstMember * 2654435761u >> 16) * 100u >> 16;
            for (int i = 0; i < Share.Length; i++) { if (at < Share[i]) return i + 1; at -= (uint)Share[i]; }
            return Largest;
        }

        /// <summary>People in a household once filled up: about 4.2. Those that arrive larger stay as they are.</summary>
        public static float AverageFamily
        {
            get
            {
                float sum = 0f;
                for (int i = 0; i < Arriving.Length; i++) for (int k = 0; k < Share.Length; k++) sum += Arriving[i] * Share[k] * (Math.Max(i, k) + 1);
                return sum / 10_000f;
            }
        }

        /// <summary>The game's age groups for a citizen it has yet to finish: 1 adult, 2 child or teenager, 3 elder.</summary>
        public static short Relative(float roll) => roll < 0.55f ? (short)2 : roll < 0.88f ? (short)1 : (short)3;

        /// <summary>
        /// Floor space per household as the game counts it (lot cells times this, shared by all). About what vanilla dense low rent
        /// homes leave: crowded, but not so that people move out again.
        /// </summary>
        public static float SpaceMultiplier(int households, int cells) => Math.Max(1f, 0.4f * households / Math.Max(1, cells));
    }
}
