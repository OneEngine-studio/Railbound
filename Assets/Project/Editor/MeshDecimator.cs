using System.Collections.Generic;
using UnityEngine;

namespace Railbound.Editor
{
    /// <summary>
    /// Lowers the triangle count of a (skinned) mesh for character skins that come in heavier than the game's budget.
    ///
    /// Quadric error metric (Garland-Heckbert) with half-edge collapses: an edge u-v is removed by moving u ONTO v, so every vertex
    /// that survives keeps its own position, UV, normal, tangent and bone weights exactly; nothing is interpolated. Vertices on an
    /// open edge (mesh borders and UV seams, which are open edges in index space) and vertices shared by two sub-meshes never move, so
    /// UV islands and material borders stay intact. A collapse is refused when it would flip a triangle or make the surface non-manifold,
    /// and costs a little more across a big change of bone weights, so joints keep their edge loops longest.
    /// Blend shapes are not kept (the skins do not use them).
    /// </summary>
    public static class MeshDecimator
    {
        private struct Entry { public double cost; public int u, v, verU, verV; }

        private sealed class Heap
        {
            private readonly List<Entry> items = new List<Entry>();
            public int Count => items.Count;
            public void Push(Entry e)
            {
                items.Add(e); int i = items.Count - 1;
                while (i > 0) { int p = (i - 1) / 2; if (items[p].cost <= items[i].cost) break; (items[p], items[i]) = (items[i], items[p]); i = p; }
            }
            public Entry Pop()
            {
                var top = items[0]; int last = items.Count - 1; items[0] = items[last]; items.RemoveAt(last);
                int i = 0, n = items.Count;
                while (true)
                {
                    int l = 2 * i + 1, r = l + 1, m = i;
                    if (l < n && items[l].cost < items[m].cost) m = l;
                    if (r < n && items[r].cost < items[m].cost) m = r;
                    if (m == i) break;
                    (items[m], items[i]) = (items[i], items[m]); i = m;
                }
                return top;
            }
        }

        /// <summary>A new mesh with about <paramref name="ratio"/> of the triangles of <paramref name="src"/> (0..1).</summary>
        public static Mesh Decimate(Mesh src, float ratio, out string report)
        {
            var pos = src.vertices;
            int vc = pos.Length;
            var weights = src.boneWeights;
            bool hasW = weights.Length == vc;

            // ---- faces
            var faceList = new List<int>(); var faceSub = new List<int>();
            for (int s = 0; s < src.subMeshCount; s++)
            {
                var t = src.GetTriangles(s);
                for (int i = 0; i + 2 < t.Length; i += 3) { faceList.Add(t[i]); faceList.Add(t[i + 1]); faceList.Add(t[i + 2]); faceSub.Add(s); }
            }
            int fc = faceSub.Count;
            int[] fv = faceList.ToArray();
            var faceAlive = new bool[fc];
            var vFaces = new List<int>[vc];
            for (int i = 0; i < vc; i++) vFaces[i] = new List<int>(6);
            int alive = 0;
            for (int f = 0; f < fc; f++)
            {
                int a = fv[3 * f], b = fv[3 * f + 1], c = fv[3 * f + 2];
                if (a == b || b == c || a == c) continue;
                faceAlive[f] = true; alive++;
                vFaces[a].Add(f); vFaces[b].Add(f); vFaces[c].Add(f);
            }
            int startFaces = alive;
            int target = Mathf.Max(4, Mathf.RoundToInt(startFaces * Mathf.Clamp01(ratio)));

            // ---- locked vertices: open edges (borders, UV seams) and sub-mesh borders
            var locked = new bool[vc];
            var edgeCount = new Dictionary<long, int>();
            long Key(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
            for (int f = 0; f < fc; f++)
            {
                if (!faceAlive[f]) continue;
                for (int k = 0; k < 3; k++)
                {
                    long key = Key(fv[3 * f + k], fv[3 * f + (k + 1) % 3]);
                    edgeCount.TryGetValue(key, out int n); edgeCount[key] = n + 1;
                }
            }
            foreach (var kv in edgeCount)
                if (kv.Value == 1) { locked[(int)(kv.Key >> 32)] = true; locked[(int)(kv.Key & 0xffffffff)] = true; }
            var vSub = new int[vc];
            for (int i = 0; i < vc; i++) vSub[i] = -1;
            for (int f = 0; f < fc; f++)
            {
                if (!faceAlive[f]) continue;
                for (int k = 0; k < 3; k++)
                {
                    int v = fv[3 * f + k];
                    if (vSub[v] == -1) vSub[v] = faceSub[f]; else if (vSub[v] != faceSub[f]) locked[v] = true;
                }
            }
            int lockedCount = 0; for (int i = 0; i < vc; i++) if (locked[i]) lockedCount++;

            // ---- quadrics
            var q = new double[vc * 10];
            for (int f = 0; f < fc; f++)
            {
                if (!faceAlive[f]) continue;
                Vector3 p0 = pos[fv[3 * f]], p1 = pos[fv[3 * f + 1]], p2 = pos[fv[3 * f + 2]];
                Vector3 n = Vector3.Cross(p1 - p0, p2 - p0);
                float area = n.magnitude;
                if (area < 1e-12f) continue;
                n /= area;
                double a = n.x, b = n.y, c = n.z, d = -Vector3.Dot(n, p0);
                double w = area;   // bigger triangles weigh more
                double[] pq = { a * a, a * b, a * c, a * d, b * b, b * c, b * d, c * c, c * d, d * d };
                for (int k = 0; k < 3; k++) { int v = fv[3 * f + k]; for (int j = 0; j < 10; j++) q[v * 10 + j] += pq[j] * w; }
            }

            Bounds bb = src.bounds; double scale = bb.size.magnitude;
            double weightPenalty = scale * scale * 1e-3;
            var version = new int[vc];
            var vAlive = new bool[vc];
            for (int i = 0; i < vc; i++) vAlive[i] = vFaces[i].Count > 0;

            double Cost(int u, int v)
            {
                // error of moving u onto v under (Qu + Qv)
                double x = pos[v].x, y = pos[v].y, z = pos[v].z;
                double e = 0;
                for (int pass = 0; pass < 2; pass++)
                {
                    int o = (pass == 0 ? u : v) * 10;
                    e += q[o] * x * x + 2 * q[o + 1] * x * y + 2 * q[o + 2] * x * z + 2 * q[o + 3] * x
                       + q[o + 4] * y * y + 2 * q[o + 5] * y * z + 2 * q[o + 6] * y
                       + q[o + 7] * z * z + 2 * q[o + 8] * z + q[o + 9];
                }
                if (hasW) e += weightPenalty * WeightDistance(weights[u], weights[v]);
                return e;
            }

            var heap = new Heap();
            void PushEdge(int a, int b)
            {
                if (!locked[a]) heap.Push(new Entry { cost = Cost(a, b), u = a, v = b, verU = version[a], verV = version[b] });
                if (!locked[b]) heap.Push(new Entry { cost = Cost(b, a), u = b, v = a, verU = version[b], verV = version[a] });
            }
            foreach (var kv in edgeCount) PushEdge((int)(kv.Key >> 32), (int)(kv.Key & 0xffffffff));

            var nbU = new HashSet<int>(); var nbV = new HashSet<int>(); var pushed = new HashSet<long>();
            int collapses = 0, refused = 0;
            while (alive > target && heap.Count > 0)
            {
                var e = heap.Pop();
                int u = e.u, v = e.v;
                if (!vAlive[u] || !vAlive[v] || version[u] != e.verU || version[v] != e.verV || locked[u]) continue;

                // faces shared by u and v (they disappear) and the link condition
                int shared = 0;
                nbU.Clear(); nbV.Clear();
                foreach (int f in vFaces[u])
                {
                    bool hasV = false;
                    for (int k = 0; k < 3; k++) { int w = fv[3 * f + k]; if (w == v) hasV = true; else if (w != u) nbU.Add(w); }
                    if (hasV) shared++;
                }
                if (shared == 0) continue;   // no longer an edge
                foreach (int f in vFaces[v]) for (int k = 0; k < 3; k++) { int w = fv[3 * f + k]; if (w != v && w != u) nbV.Add(w); }
                int common = 0; foreach (int w in nbU) if (nbV.Contains(w)) common++;
                if (common > shared) { refused++; continue; }

                // no triangle may flip or collapse to a sliver
                bool ok = true;
                foreach (int f in vFaces[u])
                {
                    int a = fv[3 * f], b = fv[3 * f + 1], c = fv[3 * f + 2];
                    if (a == v || b == v || c == v) continue;
                    Vector3 pa = pos[a], pb = pos[b], pc = pos[c];
                    Vector3 before = Vector3.Cross(pb - pa, pc - pa);
                    if (a == u) pa = pos[v]; if (b == u) pb = pos[v]; if (c == u) pc = pos[v];
                    Vector3 after = Vector3.Cross(pb - pa, pc - pa);
                    if (after.sqrMagnitude < 1e-14f || Vector3.Dot(before.normalized, after.normalized) < 0.3f) { ok = false; break; }
                }
                if (!ok) { refused++; continue; }

                // collapse u -> v
                var uFaces = vFaces[u];
                foreach (int f in uFaces)
                {
                    bool hasV = fv[3 * f] == v || fv[3 * f + 1] == v || fv[3 * f + 2] == v;
                    if (hasV)
                    {
                        faceAlive[f] = false; alive--;
                        for (int k = 0; k < 3; k++) { int w = fv[3 * f + k]; if (w != u) vFaces[w].Remove(f); }
                    }
                    else
                    {
                        for (int k = 0; k < 3; k++) if (fv[3 * f + k] == u) fv[3 * f + k] = v;
                        vFaces[v].Add(f);
                    }
                }
                uFaces.Clear();
                vAlive[u] = false;
                for (int j = 0; j < 10; j++) q[v * 10 + j] += q[u * 10 + j];
                version[v]++;
                collapses++;
                nbV.Clear();
                foreach (int f in vFaces[v]) for (int k = 0; k < 3; k++) { int w = fv[3 * f + k]; if (w != v) nbV.Add(w); }
                // v's quadric changed and its neighbours' entries are stale: bump their versions and queue every edge that touches them again
                foreach (int w in nbV) version[w]++;
                pushed.Clear();
                nbV.Add(v);
                foreach (int w in nbV)
                    foreach (int f in vFaces[w])
                        for (int k = 0; k < 3; k++)
                        {
                            int x = fv[3 * f + k];
                            if (x != w && pushed.Add(Key(w, x))) PushEdge(w, x);
                        }
            }

            // ---- compact
            var remap = new int[vc];
            for (int i = 0; i < vc; i++) remap[i] = -1;
            var keep = new List<int>();
            for (int f = 0; f < fc; f++)
            {
                if (!faceAlive[f]) continue;
                for (int k = 0; k < 3; k++) { int w = fv[3 * f + k]; if (remap[w] < 0) { remap[w] = keep.Count; keep.Add(w); } }
            }
            var mesh = new Mesh { name = src.name + "_lod", indexFormat = keep.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            T[] Pick<T>(T[] a) { if (a == null || a.Length != vc) return null; var o = new T[keep.Count]; for (int i = 0; i < o.Length; i++) o[i] = a[keep[i]]; return o; }
            mesh.vertices = Pick(pos);
            var nrm = Pick(src.normals); if (nrm != null) mesh.normals = nrm;
            var tan = Pick(src.tangents); if (tan != null) mesh.tangents = tan;
            var uv0 = Pick(src.uv); if (uv0 != null) mesh.uv = uv0;
            var uv1 = Pick(src.uv2); if (uv1 != null) mesh.uv2 = uv1;
            var col = Pick(src.colors); if (col != null) mesh.colors = col;
            if (hasW) mesh.boneWeights = Pick(weights);
            mesh.bindposes = src.bindposes;
            mesh.subMeshCount = src.subMeshCount;
            for (int s = 0; s < src.subMeshCount; s++)
            {
                var tris = new List<int>();
                for (int f = 0; f < fc; f++) if (faceAlive[f] && faceSub[f] == s) { tris.Add(remap[fv[3 * f]]); tris.Add(remap[fv[3 * f + 1]]); tris.Add(remap[fv[3 * f + 2]]); }
                mesh.SetTriangles(tris, s);
            }
            mesh.RecalculateBounds();
            report = $"{src.name}: {startFaces} -> {alive} triangles ({collapses} collapses, {refused} refused, {lockedCount}/{vc} vertices locked)";
            return mesh;
        }

        private static float WeightDistance(BoneWeight a, BoneWeight b)
        {
            // L1 distance between the two weight sets (0 = same bones, same weights; 2 = nothing in common)
            float d = 0f;
            void Acc(int idx, float w, BoneWeight o)
            {
                if (w <= 0f) return;
                float ow = o.boneIndex0 == idx ? o.weight0 : o.boneIndex1 == idx ? o.weight1 : o.boneIndex2 == idx ? o.weight2 : o.boneIndex3 == idx ? o.weight3 : 0f;
                d += Mathf.Abs(w - ow);
            }
            Acc(a.boneIndex0, a.weight0, b); Acc(a.boneIndex1, a.weight1, b); Acc(a.boneIndex2, a.weight2, b); Acc(a.boneIndex3, a.weight3, b);
            void OnlyB(int idx, float w)
            {
                if (w <= 0f) return;
                bool inA = a.boneIndex0 == idx && a.weight0 > 0f || a.boneIndex1 == idx && a.weight1 > 0f || a.boneIndex2 == idx && a.weight2 > 0f || a.boneIndex3 == idx && a.weight3 > 0f;
                if (!inA) d += w;
            }
            OnlyB(b.boneIndex0, b.weight0); OnlyB(b.boneIndex1, b.weight1); OnlyB(b.boneIndex2, b.weight2); OnlyB(b.boneIndex3, b.weight3);
            return d;
        }
    }
}
