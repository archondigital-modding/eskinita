using System.Collections.Generic;
using Unity.Mathematics;

namespace Eskinita.Core
{
    /// <summary>Oriented rectangle on the ground (x, z).</summary>
    public struct Box
    {
        public float2 Center, X, Z, Half;   // Z = the way the front faces

        public static Box Of(float2 center, float2 front, float2 half) =>
            new Box { Center = center, Z = front, X = new float2(front.y, -front.x), Half = half };

        public float2 Corner(int i)
        {
            float sx = i == 0 || i == 3 ? -1f : 1f, sz = i < 2 ? -1f : 1f;
            return Center + X * (Half.x * sx) + Z * (Half.y * sz);
        }

        public float Radius => math.length(Half);
        public Box Grow(float by) { var b = this; b.Half += by; return b; }
    }

    public static class Geo
    {
        public static float2 Perp(float2 v) => new float2(-v.y, v.x);

        public static bool Overlap(in Box a, in Box b)
        {
            float2 d = b.Center - a.Center;
            float r = a.Radius + b.Radius;
            if (math.lengthsq(d) > r * r) return false;
            return !Apart(a.X, d, a, b) && !Apart(a.Z, d, a, b) && !Apart(b.X, d, a, b) && !Apart(b.Z, d, a, b);
        }

        private static bool Apart(float2 axis, float2 d, in Box a, in Box b)
        {
            float ra = a.Half.x * math.abs(math.dot(axis, a.X)) + a.Half.y * math.abs(math.dot(axis, a.Z));
            float rb = b.Half.x * math.abs(math.dot(axis, b.X)) + b.Half.y * math.abs(math.dot(axis, b.Z));
            return math.abs(math.dot(axis, d)) >= ra + rb;
        }

        public static bool Inside(float2 p, float2[] poly)
        {
            bool c = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                if ((poly[i].y > p.y) != (poly[j].y > p.y) &&
                    p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x) c = !c;
            return c;
        }

        public static float SegDist(float2 p, float2 a, float2 b, out float t)
        {
            float2 ab = b - a;
            float l = math.lengthsq(ab);
            t = l > 1e-8f ? math.saturate(math.dot(p - a, ab) / l) : 0f;
            return math.distance(p, a + ab * t);
        }

        public static bool Cross(float2 a, float2 b, float2 c, float2 d, out float t, out float u)
        {
            float2 r = b - a, s = d - c;
            float den = r.x * s.y - r.y * s.x;
            t = u = 0f;
            if (math.abs(den) < 1e-8f) return false;
            float2 q = c - a;
            t = (q.x * s.y - q.y * s.x) / den;
            u = (q.x * r.y - q.y * r.x) / den;
            return t >= 0f && t <= 1f && u >= 0f && u <= 1f;
        }

        /// <summary>Distance from a rectangle to a segment (0 when they touch).</summary>
        public static float BoxSeg(in Box b, float2 p, float2 q)
        {
            float2 lp = new float2(math.dot(p - b.Center, b.X), math.dot(p - b.Center, b.Z));
            float2 lq = new float2(math.dot(q - b.Center, b.X), math.dot(q - b.Center, b.Z));
            if (math.all(math.abs(lp) <= b.Half) || math.all(math.abs(lq) <= b.Half)) return 0f;
            float best = math.min(math.length(math.max(math.abs(lp) - b.Half, 0f)), math.length(math.max(math.abs(lq) - b.Half, 0f)));
            for (int i = 0; i < 4; i++)
            {
                float2 c0 = Local(b.Half, i), c1 = Local(b.Half, (i + 1) & 3);
                if (Cross(lp, lq, c0, c1, out _, out _)) return 0f;
                best = math.min(best, SegDist(c0, lp, lq, out _));
            }
            return best;
        }

        private static float2 Local(float2 h, int i) => new float2(i == 0 || i == 3 ? -h.x : h.x, i < 2 ? -h.y : h.y);

        public static float Area(float2[] r)
        {
            float a = 0f;
            for (int i = 0, j = r.Length - 1; i < r.Length; j = i++) a += r[j].x * r[i].y - r[i].x * r[j].y;
            return math.abs(a) * 0.5f;
        }

        /// <summary>Parameters 0..1 where a segment enters or leaves the outline, sorted.</summary>
        public static List<float> Hits(float2 a, float2 b, float2[] ring)
        {
            var l = new List<float>();
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                if (Cross(a, b, ring[j], ring[i], out float t, out _)) l.Add(t);
            l.Sort();
            return l;
        }

        /// <summary>Whether a segment stays inside the outline and at least <paramref name="margin"/> m off it.</summary>
        public static bool Within(float2 a, float2 b, float2[] ring, float margin)
        {
            int n = math.max(1, (int)math.ceil(math.distance(a, b) / 3f));
            for (int i = 0; i <= n; i++)
            {
                float2 p = math.lerp(a, b, i / (float)n);
                if (!Inside(p, ring) || EdgeDist(p, ring) < margin) return false;
            }
            return true;
        }

        public static float EdgeDist(float2 p, float2[] ring)
        {
            float d = float.MaxValue;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++) d = math.min(d, SegDist(p, ring[j], ring[i], out _));
            return d;
        }
    }
}
