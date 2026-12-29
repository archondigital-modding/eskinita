// Eskinita: houses with a triangular plan, for the corners where two lanes meet at an angle.
using Unity.Mathematics;

namespace Eskinita.Core
{
    /// <summary>
    /// The ground under a wedge: half of its rectangle. The square corner is at the front, on the +X side; the long wall runs from
    /// the other end of the front to the back.
    /// </summary>
    public struct Wedge
    {
        /// <summary>Square corner, end of the front, end of the back.</summary>
        public float2 A, B, C;

        public static Wedge Of(in Box b) => new Wedge
        {
            A = b.Center + b.X * b.Half.x + b.Z * b.Half.y,
            B = b.Center - b.X * b.Half.x + b.Z * b.Half.y,
            C = b.Center + b.X * b.Half.x - b.Z * b.Half.y,
        };

        /// <summary>Radius of the largest circle inside a wedge of this size.</summary>
        public static float Radius(float2 size) => (size.x + size.y - math.length(size)) * 0.5f;

        /// <summary>Middle of that circle, seen from the middle of the rectangle. The placed object stands here: the rectangle's own middle is on the long wall.</summary>
        public static float2 Middle(float2 size) => size * 0.5f - Radius(size);

        public static float2 Middle(in Box b) { float2 m = Middle(b.Half * 2f); return b.Center + b.X * m.x + b.Z * m.y; }

        public float2 Point(int i) => i == 0 ? A : i == 1 ? B : C;

        public bool Holds(float2 p)
        {
            float a = Side(A, B, p), b = Side(B, C, p), c = Side(C, A, p);
            return a >= 0f && b >= 0f && c >= 0f || a <= 0f && b <= 0f && c <= 0f;
        }

        private static float Side(float2 a, float2 b, float2 p) => (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);

        public bool Overlaps(in Box b)
        {
            if (Apart(b.X, b) || Apart(b.Z, b)) return false;
            for (int i = 0; i < 3; i++) if (Apart(math.normalize(Geo.Perp(Point((i + 1) % 3) - Point(i))), b)) return false;
            return true;
        }

        private bool Apart(float2 axis, in Box b)
        {
            float a0 = math.dot(axis, A), a1 = math.dot(axis, B), a2 = math.dot(axis, C), m = math.dot(axis, b.Center);
            float r = b.Half.x * math.abs(math.dot(axis, b.X)) + b.Half.y * math.abs(math.dot(axis, b.Z));
            return math.min(a0, math.min(a1, a2)) >= m + r || math.max(a0, math.max(a1, a2)) <= m - r;
        }

        /// <summary>Distance to a segment, 0 when they touch.</summary>
        public float Distance(float2 p, float2 q)
        {
            if (Holds(p) || Holds(q)) return 0f;
            float best = float.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                float2 a = Point(i), b = Point((i + 1) % 3);
                if (Geo.Cross(a, b, p, q, out _, out _)) return 0f;
                best = math.min(best, math.min(Geo.SegDist(a, p, q, out _), math.min(Geo.SegDist(p, a, b, out _), Geo.SegDist(q, a, b, out _))));
            }
            return best;
        }

        /// <summary>Slice of the wedge's rectangle that covers part <paramref name="i"/> of <paramref name="n"/> of it: what other houses must keep off.</summary>
        public static Box Slice(in Box b, int i, int n)
        {
            float z0 = -b.Half.y + 2f * b.Half.y * i / n, z1 = -b.Half.y + 2f * b.Half.y * (i + 1) / n, x0 = -b.Half.x * z1 / b.Half.y;
            return new Box { X = b.X, Z = b.Z, Center = b.Center + b.X * ((x0 + b.Half.x) * 0.5f) + b.Z * ((z0 + z1) * 0.5f), Half = new float2(b.Half.x - x0, z1 - z0) * 0.5f };
        }
    }
}
