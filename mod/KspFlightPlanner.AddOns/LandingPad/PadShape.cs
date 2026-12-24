using System.Collections.Generic;
using UnityEngine;

namespace KspFlightPlanner.LandingPad
{
    /// <summary>The pad's shapes, built from code: corners, normals, texture spots and triangles (clockwise seen from outside, as Unity draws them).</summary>
    internal sealed class PadShape
    {
        internal readonly List<Vector3> Points = new List<Vector3>(), Normals = new List<Vector3>();
        internal readonly List<Vector2> Uv = new List<Vector2>();
        internal readonly List<int> Triangles = new List<int>();

        internal Mesh ToMesh(string name)
        {
            var m = new Mesh { name = name };
            m.SetVertices(Points);
            m.SetNormals(Normals);
            m.SetUVs(0, Uv);
            m.SetTriangles(Triangles, 0);
            m.RecalculateBounds();
            return m;
        }

        private int Add(Vector3 p, Vector3 n, float u, float v)
        {
            Points.Add(p);
            Normals.Add(n);
            Uv.Add(new Vector2(u, v));
            return Points.Count - 1;
        }

        /// <summary>
        /// A round face. Its texture is square around the circle, turned so the texture's up is <paramref name="north"/>
        /// (rad clockwise from +Z).
        /// </summary>
        internal PadShape Disc(Vector3 c, float r, bool up, int sides, float north = 0)
        {
            float ns = Mathf.Sin(north), nc = Mathf.Cos(north);
            var n = up ? Vector3.up : Vector3.down;
            var hub = Add(c, n, 0.5f, 0.5f);
            for (var i = 0; i <= sides; i++)
            {
                var a = 2 * Mathf.PI * i / sides;
                float x = Mathf.Sin(a), z = Mathf.Cos(a);
                Add(c + new Vector3(x * r, 0, z * r), n, 0.5f + (x * nc - z * ns) / 2, 0.5f + (x * ns + z * nc) / 2);
            }
            for (var i = 1; i <= sides; i++) Triangles.AddRange(up ? new[] { hub, hub + i, hub + i + 1 } : new[] { hub, hub + i + 1, hub + i });
            return this;
        }

        /// <summary>The side of an upright round tube, from <paramref name="low"/> up to <paramref name="high"/>.</summary>
        internal PadShape Tube(Vector3 c, float r, float low, float high, int sides)
        {
            var first = Points.Count;
            for (var i = 0; i <= sides; i++)
            {
                var a = 2 * Mathf.PI * i / sides;
                var n = new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a));
                Add(c + n * r + Vector3.up * low, n, -a * r, low);
                Add(c + n * r + Vector3.up * high, n, -a * r, high);
            }
            for (var i = 0; i < sides; i++)
            {
                var a = first + 2 * i;
                Triangles.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 });
            }
            return this;
        }

        internal PadShape Drum(Vector3 c, float r, float low, float high, int sides) =>
            Tube(c, r, low, high, sides).Disc(c + Vector3.up * high, r, true, sides).Disc(c + Vector3.up * low, r, false, sides);

        /// <summary>A flat four-cornered face, its corners clockwise seen from outside, the texture's own corners given with them.</summary>
        internal PadShape Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
        {
            var n = Vector3.Cross(b - a, c - a).normalized;
            var i = Add(a, n, ua.x, ua.y);
            Add(b, n, ub.x, ub.y);
            Add(c, n, uc.x, uc.y);
            Add(d, n, ud.x, ud.y);
            Triangles.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
            return this;
        }

        /// <summary>The ramp, running along +Z from under the deck's edge to the ground, its top level with the deck (y = 0 there).</summary>
        internal static PadShape Ramp(float length)
        {
            const float w = PadGround.RampHalfWidth, lip = -0.02f, thick = 0.15f, wide = 2 * w;
            var fall = PadGround.RampFall(length);
            float z0 = PadGround.RampStart, z1 = PadGround.Radius, z2 = PadGround.Radius + length;
            float y1 = lip, y2 = lip - fall;
            var s = new PadShape();
            Vector3 P(float x, float y, float z) => new Vector3(x, y, z);
            Vector2 T(float x, float z) => new Vector2((x + w) / wide, z / wide);
            void Top(float ya, float za, float yb, float zb) =>
                s.Face(P(-w, ya, za), P(-w, yb, zb), P(w, yb, zb), P(w, ya, za), T(-w, za), T(-w, zb), T(w, zb), T(w, za));
            void Sides(float ya, float za, float yb, float zb)
            {
                s.Face(P(w, ya, za), P(w, yb, zb), P(w, yb - thick, zb), P(w, ya - thick, za), T(0, za), T(0, zb), T(.1f, zb), T(.1f, za));
                s.Face(P(-w, ya - thick, za), P(-w, yb - thick, zb), P(-w, yb, zb), P(-w, ya, za), T(.1f, za), T(.1f, zb), T(0, zb), T(0, za));
                s.Face(P(-w, yb - thick, zb), P(-w, ya - thick, za), P(w, ya - thick, za), P(w, yb - thick, zb), T(-w, zb), T(-w, za), T(w, za), T(w, zb));
            }
            Top(y1, z0, y1, z1);
            Top(y1, z1, y2, z2);
            Sides(y1, z0, y1, z1);
            Sides(y1, z1, y2, z2);
            s.Face(P(w, y2, z2), P(-w, y2, z2), P(-w, y2 - thick, z2), P(w, y2 - thick, z2), T(w, 0), T(-w, 0), T(-w, .1f), T(w, .1f));
            return s;
        }
    }
}
