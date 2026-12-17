using System;
using System.Collections.Generic;
using System.Linq;
using Peacekeeper.SEFormats;
using UnityEngine;

namespace Peacekeeper.Editor
{
    /// <summary>
    /// Bores the suppressor through (user, 2026-12-13: "the suppresor should have a hole going through it all the way
    /// down ... the one in the peacekeeper is just a black hole and solid on the other side"). The original's suppressor
    /// is closed along its axis by three plates: the back cap, a disc inside it and the floor of the cup behind the front
    /// opening. Every face that crosses the bore (a circle round the axis, seen along it) is cut round that circle, and a
    /// tube joins the rearmost plate to the frontmost, lined in the dark the cup's floor already used, so you can see
    /// straight through it from either end. Works on the attachment's own SEModel (raw units, cm; the axis is +X through
    /// the origin), before it's merged into the gun, so the gun and the loose suppressor both get it.
    /// </summary>
    public static class PeacekeeperBore
    {
        /// <summary>The bore's radius in cm: 8 mm across, a 5.56 suppressor's.</summary>
        public const float Radius = 0.4f;
        private const int Sides = 24;
        // A face crosses the bore as a plate when its normal leans this much along the axis (the outer shell runs along it)
        private const float PlateLean = 0.2f;

        /// <summary>Bores the mesh with the most faces (the suppressor's body). Returns how many faces were cut.</summary>
        public static int Bore(SEModel se)
        {
            SEMesh mesh = se.Meshes.OrderByDescending(m => m.Faces.Length).FirstOrDefault();
            if (mesh == null || mesh.Normals == null || mesh.UVs == null)
                return 0;
            var circle = new Vector2[Sides];
            for (int k = 0; k < Sides; k++)
            {
                float a = k * Mathf.PI * 2f / Sides;
                circle[k] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Radius;
            }

            var pos = mesh.Positions.Select(p => new Vector3(p.X, p.Y, p.Z)).ToList();
            var nrm = mesh.Normals.Select(p => new Vector3(p.X, p.Y, p.Z)).ToList();
            var uv = new List<Vector2>();
            for (int v = 0; v < mesh.VertexCount; v++)
                uv.Add(new Vector2(mesh.UVs[v * 2], mesh.UVs[v * 2 + 1]));
            var weightBones = mesh.WeightBones.ToList();
            var weightValues = mesh.WeightValues.ToList();
            var faces = new List<int>();

            // The winding the mesh uses: whether (b - a) x (c - a) points along its stored normals
            int along = 0;
            for (int f = 0; f < mesh.Faces.Length; f += 3)
            {
                Vector3 a = pos[mesh.Faces[f]], b = pos[mesh.Faces[f + 1]], c = pos[mesh.Faces[f + 2]];
                along += Vector3.Dot(Vector3.Cross(b - a, c - a), nrm[mesh.Faces[f]] + nrm[mesh.Faces[f + 1]] + nrm[mesh.Faces[f + 2]]) >= 0f ? 1 : -1;
            }
            bool crossIsFront = along >= 0;

            // The plates, the cup floor's dark (its UV where the axis meets it), and where each tube line meets them
            var plates = new List<int>();
            Vector2 darkUv = Vector2.zero;
            float frontAtAxis = float.MinValue;
            int cut = 0;
            for (int f = 0; f < mesh.Faces.Length; f += 3)
            {
                int i0 = mesh.Faces[f], i1 = mesh.Faces[f + 1], i2 = mesh.Faces[f + 2];
                Vector3 a = pos[i0], b = pos[i1], c = pos[i2];
                Vector3 n = Vector3.Cross(b - a, c - a);
                bool plate = n.sqrMagnitude > 1e-12f && Mathf.Abs(n.normalized.x) >= PlateLean;
                Vector2 a2 = YZ(a), b2 = YZ(b), c2 = YZ(c);
                if (plate && Barycentric(Vector2.zero, a2, b2, c2, out Vector3 onAxis) && Lerp(a.x, b.x, c.x, onAxis) > frontAtAxis)
                {
                    frontAtAxis = Lerp(a.x, b.x, c.x, onAxis);
                    darkUv = uv[i0] * onAxis.x + uv[i1] * onAxis.y + uv[i2] * onAxis.z;
                }
                if (!plate || !Overlaps(new List<Vector2> { a2, b2, c2 }, circle))
                {
                    faces.Add(i0);
                    faces.Add(i1);
                    faces.Add(i2);
                    continue;
                }
                plates.Add(f);
                cut++;
                float area = Cross(b2 - a2, c2 - a2);
                // The triangle less the circle: one convex piece outside each of its edges (and inside the ones before)
                for (int e = 0; e < Sides; e++)
                {
                    List<Vector2> piece = new List<Vector2> { a2, b2, c2 };
                    piece = Clip(piece, circle[(e + 1) % Sides], circle[e]);
                    for (int before = 0; before < e && piece.Count >= 3; before++)
                        piece = Clip(piece, circle[before], circle[(before + 1) % Sides]);
                    if (piece.Count < 3 || Mathf.Abs(PolygonArea(piece)) < 1e-8f)
                        continue;
                    var ids = new List<int>();
                    foreach (Vector2 p in piece)
                    {
                        Barycentric(p, a2, b2, c2, out Vector3 w);
                        ids.Add(AddVertex(pos, nrm, uv, weightBones, weightValues, mesh.MaxInfluence,
                            new Vector3(Lerp(a.x, b.x, c.x, w), p.x, p.y),
                            (nrm[i0] * w.x + nrm[i1] * w.y + nrm[i2] * w.z).normalized,
                            uv[i0] * w.x + uv[i1] * w.y + uv[i2] * w.z, i0));
                    }
                    // Same turn as the original triangle (seen along the axis)
                    bool flip = Mathf.Sign(PolygonArea(piece)) != Mathf.Sign(area);
                    for (int t = 1; t + 1 < ids.Count; t++)
                    {
                        faces.Add(ids[0]);
                        faces.Add(flip ? ids[t + 1] : ids[t]);
                        faces.Add(flip ? ids[t] : ids[t + 1]);
                    }
                }
            }
            if (cut == 0)
            {
                Debug.LogWarning("[Peacekeeper] Bore: nothing crosses the suppressor's axis");
                return 0;
            }

            // The tube: along each side line from the rearmost plate to the frontmost, facing in
            var rear = new int[Sides];
            var front = new int[Sides];
            float shortest = float.MaxValue, longest = 0f;
            for (int k = 0; k < Sides; k++)
            {
                var hits = new List<float>();
                foreach (int f in plates)
                {
                    Vector3 a = mesh.Positions[mesh.Faces[f]].ToV(), b = mesh.Positions[mesh.Faces[f + 1]].ToV(), c = mesh.Positions[mesh.Faces[f + 2]].ToV();
                    if (Barycentric(circle[k], YZ(a), YZ(b), YZ(c), out Vector3 w))
                        hits.Add(Lerp(a.x, b.x, c.x, w));
                }
                if (hits.Count < 2)
                {
                    Debug.LogWarning($"[Peacekeeper] Bore: side line {k} meets {hits.Count} plate(s); no tube");
                    return cut;
                }
                Vector3 inward = -new Vector3(0f, circle[k].x, circle[k].y).normalized;
                rear[k] = AddVertex(pos, nrm, uv, weightBones, weightValues, mesh.MaxInfluence, new Vector3(hits.Min(), circle[k].x, circle[k].y), inward, darkUv, mesh.Faces[plates[0]]);
                front[k] = AddVertex(pos, nrm, uv, weightBones, weightValues, mesh.MaxInfluence, new Vector3(hits.Max(), circle[k].x, circle[k].y), inward, darkUv, mesh.Faces[plates[0]]);
                shortest = Mathf.Min(shortest, hits.Max() - hits.Min());
                longest = Mathf.Max(longest, hits.Max() - hits.Min());
            }
            for (int k = 0; k < Sides; k++)
            {
                int k1 = (k + 1) % Sides;
                foreach (var (p, q, r) in new[] { (rear[k], front[k], front[k1]), (rear[k], front[k1], rear[k1]) })
                {
                    // Turned so the face looks in, toward the axis
                    Vector3 n = Vector3.Cross(pos[q] - pos[p], pos[r] - pos[p]);
                    bool looksIn = Vector3.Dot(crossIsFront ? n : -n, nrm[p]) > 0f;
                    faces.Add(p);
                    faces.Add(looksIn ? q : r);
                    faces.Add(looksIn ? r : q);
                }
            }

            mesh.VertexCount = pos.Count;
            mesh.Positions = pos.Select(p => new SEVec3 { X = p.x, Y = p.y, Z = p.z }).ToArray();
            mesh.Normals = nrm.Select(p => new SEVec3 { X = p.x, Y = p.y, Z = p.z }).ToArray();
            mesh.UVs = uv.SelectMany(t => new[] { t.x, t.y }).ToArray();
            mesh.WeightBones = weightBones.ToArray();
            mesh.WeightValues = weightValues.ToArray();
            mesh.Faces = faces.ToArray();
            Debug.Log($"[Peacekeeper] Bore: {cut} faces cut round {Radius * 20f:F0} mm, a tube {shortest:F1}..{longest:F1} cm long");
            return cut;
        }

        /// <summary>
        /// A bore along a line parallel to +X through (y0, z0), for the gun's own barrel and the barrel and handguard
        /// attachments (user, 2026-12-14: "looking down the barrel of the gun model i cant see down to the bullet"): in
        /// every mesh, each face between cutFrom and cutTo (by its middle) that crosses the bore is cut round it, and each
        /// tube (from, to, bone) is added facing in, on that bone alone, in the mesh that had the most faces cut, lined
        /// in the dark its frontmost cut face had on the line. Units are the SEModel's (cm). Returns the faces cut.
        /// </summary>
        public static int BoreLine(SEModel se, string what, float y0, float z0, float cutFrom, float cutTo, params (float from, float to, int bone)[] tubes)
        {
            var circle = new Vector2[Sides];
            for (int k = 0; k < Sides; k++)
            {
                float a = k * Mathf.PI * 2f / Sides;
                circle[k] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Radius;
            }
            var centre = new Vector2(y0, z0);
            int total = 0, bestCut = -1;
            SEMesh tubeMesh = null;
            Vector2 darkUv = Vector2.zero;
            float frontAtAxis = float.MinValue;
            var built = new Dictionary<SEMesh, (List<Vector3> pos, List<Vector3> nrm, List<Vector2> uv, List<int> wb, List<float> wv, List<int> faces, bool crossIsFront)>();
            foreach (SEMesh mesh in se.Meshes)
            {
                if (mesh.Normals == null || mesh.UVs == null || mesh.Faces.Length == 0)
                    continue;
                var pos = mesh.Positions.Select(p => new Vector3(p.X, p.Y, p.Z)).ToList();
                var nrm = mesh.Normals.Select(p => new Vector3(p.X, p.Y, p.Z)).ToList();
                var uv = new List<Vector2>();
                for (int v = 0; v < mesh.VertexCount; v++)
                    uv.Add(new Vector2(mesh.UVs[v * 2], mesh.UVs[v * 2 + 1]));
                var wb = mesh.WeightBones.ToList();
                var wv = mesh.WeightValues.ToList();
                var faces = new List<int>();
                int along = 0;
                for (int f = 0; f < mesh.Faces.Length; f += 3)
                {
                    Vector3 a = pos[mesh.Faces[f]], b = pos[mesh.Faces[f + 1]], c = pos[mesh.Faces[f + 2]];
                    along += Vector3.Dot(Vector3.Cross(b - a, c - a), nrm[mesh.Faces[f]] + nrm[mesh.Faces[f + 1]] + nrm[mesh.Faces[f + 2]]) >= 0f ? 1 : -1;
                }
                int cut = 0;
                for (int f = 0; f < mesh.Faces.Length; f += 3)
                {
                    int i0 = mesh.Faces[f], i1 = mesh.Faces[f + 1], i2 = mesh.Faces[f + 2];
                    Vector3 a = pos[i0], b = pos[i1], c = pos[i2];
                    float mid = (a.x + b.x + c.x) / 3f;
                    Vector2 a2 = YZ(a) - centre, b2 = YZ(b) - centre, c2 = YZ(c) - centre;
                    if (mid < cutFrom || mid > cutTo || !Overlaps(new List<Vector2> { a2, b2, c2 }, circle))
                    {
                        faces.Add(i0);
                        faces.Add(i1);
                        faces.Add(i2);
                        continue;
                    }
                    if (Barycentric(Vector2.zero, a2, b2, c2, out Vector3 onAxis) && Lerp(a.x, b.x, c.x, onAxis) > frontAtAxis)
                    {
                        frontAtAxis = Lerp(a.x, b.x, c.x, onAxis);
                        darkUv = uv[i0] * onAxis.x + uv[i1] * onAxis.y + uv[i2] * onAxis.z;
                    }
                    cut++;
                    float area = Cross(b2 - a2, c2 - a2);
                    for (int e = 0; e < Sides; e++)
                    {
                        List<Vector2> piece = new List<Vector2> { a2, b2, c2 };
                        piece = Clip(piece, circle[(e + 1) % Sides], circle[e]);
                        for (int before = 0; before < e && piece.Count >= 3; before++)
                            piece = Clip(piece, circle[before], circle[(before + 1) % Sides]);
                        if (piece.Count < 3 || Mathf.Abs(PolygonArea(piece)) < 1e-8f)
                            continue;
                        var ids = new List<int>();
                        foreach (Vector2 q in piece)
                        {
                            Barycentric(q, a2, b2, c2, out Vector3 w);
                            ids.Add(AddVertex(pos, nrm, uv, wb, wv, mesh.MaxInfluence,
                                new Vector3(Lerp(a.x, b.x, c.x, w), q.x + y0, q.y + z0),
                                (nrm[i0] * w.x + nrm[i1] * w.y + nrm[i2] * w.z).normalized,
                                uv[i0] * w.x + uv[i1] * w.y + uv[i2] * w.z, i0));
                        }
                        bool flip = Mathf.Sign(PolygonArea(piece)) != Mathf.Sign(area);
                        for (int t = 1; t + 1 < ids.Count; t++)
                        {
                            faces.Add(ids[0]);
                            faces.Add(flip ? ids[t + 1] : ids[t]);
                            faces.Add(flip ? ids[t] : ids[t + 1]);
                        }
                    }
                }
                built[mesh] = (pos, nrm, uv, wb, wv, faces, along >= 0);
                total += cut;
                if (cut > bestCut)
                {
                    bestCut = cut;
                    tubeMesh = mesh;
                }
            }
            if (tubeMesh != null && tubes.Length > 0)
            {
                var (pos, nrm, uv, wb, wv, faces, crossIsFront) = built[tubeMesh];
                int influence = tubeMesh.MaxInfluence;
                foreach (var (from, to, bone) in tubes)
                {
                    var rear = new int[Sides];
                    var front = new int[Sides];
                    for (int k = 0; k < Sides; k++)
                    {
                        Vector3 inward = -new Vector3(0f, circle[k].x, circle[k].y).normalized;
                        rear[k] = AddBoneVertex(pos, nrm, uv, wb, wv, influence, new Vector3(from, circle[k].x + y0, circle[k].y + z0), inward, darkUv, bone);
                        front[k] = AddBoneVertex(pos, nrm, uv, wb, wv, influence, new Vector3(to, circle[k].x + y0, circle[k].y + z0), inward, darkUv, bone);
                    }
                    for (int k = 0; k < Sides; k++)
                    {
                        int k1 = (k + 1) % Sides;
                        foreach (var (p, q, r) in new[] { (rear[k], front[k], front[k1]), (rear[k], front[k1], rear[k1]) })
                        {
                            Vector3 n = Vector3.Cross(pos[q] - pos[p], pos[r] - pos[p]);
                            bool looksIn = Vector3.Dot(crossIsFront ? n : -n, nrm[p]) > 0f;
                            faces.Add(p);
                            faces.Add(looksIn ? q : r);
                            faces.Add(looksIn ? r : q);
                        }
                    }
                }
            }
            foreach (var (mesh, (pos, nrm, uv, wb, wv, faces, _)) in built)
            {
                if (faces.Count == mesh.Faces.Length && pos.Count == mesh.VertexCount)
                    continue;
                mesh.VertexCount = pos.Count;
                mesh.Positions = pos.Select(p => new SEVec3 { X = p.x, Y = p.y, Z = p.z }).ToArray();
                mesh.Normals = nrm.Select(p => new SEVec3 { X = p.x, Y = p.y, Z = p.z }).ToArray();
                mesh.UVs = uv.SelectMany(t => new[] { t.x, t.y }).ToArray();
                mesh.WeightBones = wb.ToArray();
                mesh.WeightValues = wv.ToArray();
                mesh.Faces = faces.ToArray();
            }
            Debug.Log($"[Peacekeeper] Bore ({what}): {total} faces cut round {Radius * 20f:F0} mm between x {cutFrom:F1} and {cutTo:F1} cm"
                      + (tubes.Length > 0 ? $", tubes {string.Join(", ", tubes.Select(t => $"{t.from:F1}..{t.to:F1} on bone {t.bone}"))}" : ""));
            return total;
        }

        private static int AddBoneVertex(List<Vector3> pos, List<Vector3> nrm, List<Vector2> uv, List<int> weightBones, List<float> weightValues,
            int influence, Vector3 p, Vector3 n, Vector2 t, int bone)
        {
            pos.Add(p);
            nrm.Add(n);
            uv.Add(t);
            for (int i = 0; i < influence; i++)
            {
                weightBones.Add(i == 0 ? bone : 0);
                weightValues.Add(i == 0 ? 1f : 0f);
            }
            return pos.Count - 1;
        }

        private static Vector3 ToV(this SEVec3 v) => new Vector3(v.X, v.Y, v.Z);

        private static Vector2 YZ(Vector3 v) => new Vector2(v.y, v.z);

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        private static float Lerp(float a, float b, float c, Vector3 w) => a * w.x + b * w.y + c * w.z;

        private static float PolygonArea(List<Vector2> p)
        {
            float s = 0f;
            for (int i = 0; i < p.Count; i++)
                s += Cross(p[i], p[(i + 1) % p.Count]);
            return s * 0.5f;
        }

        /// <summary>Weights of point p in triangle abc (2D); false when it lies outside (or the triangle is flat).</summary>
        private static bool Barycentric(Vector2 p, Vector2 a, Vector2 b, Vector2 c, out Vector3 w)
        {
            float d = Cross(b - a, c - a);
            w = Vector3.zero;
            if (Mathf.Abs(d) < 1e-10f)
                return false;
            float wb = Cross(p - a, c - a) / d, wc = Cross(b - a, p - a) / d;
            w = new Vector3(1f - wb - wc, wb, wc);
            const float eps = -1e-5f;
            return w.x >= eps && w.y >= eps && w.z >= eps;
        }

        /// <summary>The polygon cut to the left of the line from <paramref name="p"/> to <paramref name="q"/> (Sutherland-Hodgman).</summary>
        private static List<Vector2> Clip(List<Vector2> poly, Vector2 p, Vector2 q)
        {
            var result = new List<Vector2>();
            Vector2 d = q - p;
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 s = poly[i], e = poly[(i + 1) % poly.Count];
                float ds = Cross(d, s - p), de = Cross(d, e - p);
                if (ds >= 0f)
                    result.Add(s);
                if ((ds >= 0f) != (de >= 0f))
                    result.Add(s + (e - s) * (ds / (ds - de)));
            }
            return result;
        }

        /// <summary>Whether a triangle and the (counter-clockwise) circle polygon overlap by more than a sliver.</summary>
        private static bool Overlaps(List<Vector2> tri, Vector2[] circle)
        {
            if (PolygonArea(tri) < 0f)
                tri.Reverse();
            List<Vector2> inside = tri;
            for (int e = 0; e < circle.Length && inside.Count >= 3; e++)
                inside = Clip(inside, circle[e], circle[(e + 1) % circle.Length]);
            return inside.Count >= 3 && Mathf.Abs(PolygonArea(inside)) > 1e-6f;
        }

        private static int AddVertex(List<Vector3> pos, List<Vector3> nrm, List<Vector2> uv, List<int> weightBones, List<float> weightValues,
            int influence, Vector3 p, Vector3 n, Vector2 t, int weightsFrom)
        {
            pos.Add(p);
            nrm.Add(n);
            uv.Add(t);
            for (int i = 0; i < influence; i++)
            {
                weightBones.Add(weightBones[weightsFrom * influence + i]);
                weightValues.Add(weightValues[weightsFrom * influence + i]);
            }
            return pos.Count - 1;
        }
    }
}
