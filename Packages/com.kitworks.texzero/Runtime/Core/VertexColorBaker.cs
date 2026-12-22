using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace KitWorks.TexZero.Core
{
    public readonly struct BoneWeightData
    {
        public readonly int Bone0, Bone1, Bone2, Bone3;
        public readonly float Weight0, Weight1, Weight2, Weight3;

        public BoneWeightData(int b0, int b1, int b2, int b3, float w0, float w1, float w2, float w3)
        {
            Bone0 = b0; Bone1 = b1; Bone2 = b2; Bone3 = b3;
            Weight0 = w0; Weight1 = w1; Weight2 = w2; Weight3 = w3;
        }
    }

    public sealed class BlendShapeFrameData
    {
        public string ShapeName;
        public float FrameWeight;
        public List<Float3> DeltaVertices = new List<Float3>();
        public List<Float3> DeltaNormals = new List<Float3>();
        public List<Float3> DeltaTangents = new List<Float3>();
    }

    public sealed class MeshGeometryData
    {
        public List<Float3> Positions = new List<Float3>();
        public List<Float3> Normals = new List<Float3>();
        public List<Float4> Tangents = new List<Float4>();
        public List<Float2> Uv0 = new List<Float2>();
        public List<Float2> Uv1 = new List<Float2>();
        public List<Float2> Uv2 = new List<Float2>();
        public List<Float2> Uv3 = new List<Float2>();
        public List<Float4> Colors = new List<Float4>();
        public List<BoneWeightData> BoneWeights = new List<BoneWeightData>();
        public List<BlendShapeFrameData> BlendShapes = new List<BlendShapeFrameData>();
        public List<int[]> SubmeshTriangles = new List<int[]>();
    }

    public sealed class VertexColorBakeResult
    {
        public MeshGeometryData BakedMesh;
        public int OriginalTriangleCount;
        public int FinalTriangleCount;
        public int AddedTriangles;
        public int AddedVertices;
        public bool HitTriangleGuard;
        public double EncodeTimeMs;
    }

    /// <summary>
    /// Bakes texture colors into mesh vertex colors with optional manifold edge-bisection along high-contrast color boundaries.
    /// Strictly enforces maxAddedTriangles and interpolates all vertex attributes including skinning and blendshapes.
    /// </summary>
    public static class VertexColorBaker
    {
        private struct TriangleRecord
        {
            public int Submesh;
            public int A, B, C;
            public bool Alive;
        }

        public static VertexColorBakeResult Bake(
            MeshGeometryData source,
            RgbaImage texture,
            int targetSubmeshIndex = -1,
            int maxAddedTriangles = 1500,
            float colorErrorThreshold = 0.05f)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (texture == null) throw new ArgumentNullException(nameof(texture));
            var sw = Stopwatch.StartNew();

            var mesh = CloneMesh(source);
            int vCount = mesh.Positions.Count;
            if (mesh.Colors.Count != vCount)
            {
                mesh.Colors = new List<Float4>(vCount);
                for (int i = 0; i < vCount; i++) mesh.Colors.Add(Float4.One);
            }

            // Track vertices belonging to target submesh(es)
            var targetVertices = new HashSet<int>();
            int origTris = 0;
            var allTris = new List<TriangleRecord>();

            for (int sm = 0; sm < mesh.SubmeshTriangles.Count; sm++)
            {
                int[] tris = mesh.SubmeshTriangles[sm];
                if (tris == null) continue;
                int triCount = tris.Length / 3;
                origTris += triCount;
                bool isTargetSm = targetSubmeshIndex < 0 || sm == targetSubmeshIndex;
                for (int t = 0; t < triCount; t++)
                {
                    int a = tris[t * 3];
                    int b = tris[t * 3 + 1];
                    int c = tris[t * 3 + 2];
                    allTris.Add(new TriangleRecord { Submesh = sm, A = a, B = b, C = c, Alive = true });
                    if (isTargetSm)
                    {
                        targetVertices.Add(a);
                        targetVertices.Add(b);
                        targetVertices.Add(c);
                    }
                }
            }

            // Sample vertex colors at UV0 for target vertices (clamped so u=1/v=1 border vertices never wrap to opposite edge)
            foreach (int vi in targetVertices)
            {
                if (vi >= 0 && vi < mesh.Uv0.Count)
                {
                    Float2 uv = mesh.Uv0[vi];
                    mesh.Colors[vi] = texture.SampleBilinearClamped(uv.X, uv.Y);
                }
            }

            int addedTris = 0;
            int addedVerts = 0;
            bool hitGuard = false;

            if (maxAddedTriangles > 0 && colorErrorThreshold > 0f && mesh.Uv0.Count == vCount)
            {
                // Build edge -> incident triangle list for manifold edge bisection (prevents T-junctions)
                var edgeToTris = new Dictionary<long, List<int>>();
                for (int ti = 0; ti < allTris.Count; ti++)
                {
                    TriangleRecord tr = allTris[ti];
                    AddEdgeTri(edgeToTris, tr.A, tr.B, ti);
                    AddEdgeTri(edgeToTris, tr.B, tr.C, ti);
                    AddEdgeTri(edgeToTris, tr.C, tr.A, ti);
                }

                // Candidate edge evaluation cache
                var edgeErrors = new Dictionary<long, float>();
                foreach (var kv in edgeToTris)
                {
                    UnpackEdge(kv.Key, out int u, out int v);
                    if (targetVertices.Contains(u) && targetVertices.Contains(v))
                    {
                        edgeErrors[kv.Key] = EvaluateEdgeColorError(mesh, texture, u, v);
                    }
                }

                while (true)
                {
                    long bestEdge = -1;
                    float bestErr = colorErrorThreshold;
                    foreach (var kv in edgeErrors)
                    {
                        if (kv.Value > bestErr)
                        {
                            bestErr = kv.Value;
                            bestEdge = kv.Key;
                        }
                    }

                    if (bestEdge < 0) break;

                    if (!edgeToTris.TryGetValue(bestEdge, out List<int> incident) || incident.Count == 0)
                    {
                        edgeErrors.Remove(bestEdge);
                        continue;
                    }

                    // Count alive incident triangles
                    int aliveIncident = 0;
                    for (int i = 0; i < incident.Count; i++)
                    {
                        if (allTris[incident[i]].Alive) aliveIncident++;
                    }
                    if (aliveIncident == 0)
                    {
                        edgeErrors.Remove(bestEdge);
                        continue;
                    }

                    // Each bisected triangle adds +1 net triangle (replaces 1 with 2)
                    if (addedTris + aliveIncident > maxAddedTriangles)
                    {
                        hitGuard = true;
                        break;
                    }

                    UnpackEdge(bestEdge, out int va, out int vb);
                    // Only split if vertices belong to same UV island (prevent stretching across UV seams)
                    Float2 uvA = mesh.Uv0[va];
                    Float2 uvB = mesh.Uv0[vb];
                    float uvDist2 = (uvA.X - uvB.X) * (uvA.X - uvB.X) + (uvA.Y - uvB.Y) * (uvA.Y - uvB.Y);
                    if (uvDist2 > 0.5f || uvDist2 < 1e-6f)
                    {
                        edgeErrors.Remove(bestEdge);
                        continue;
                    }

                    int midIdx = AppendMidpointVertex(mesh, va, vb, texture);
                    targetVertices.Add(midIdx);
                    addedVerts++;

                    // Split every alive incident triangle across (va, vb) -> two triangles sharing midIdx
                    var incidentSnapshot = new List<int>(incident);
                    edgeErrors.Remove(bestEdge);
                    edgeToTris.Remove(bestEdge);

                    for (int i = 0; i < incidentSnapshot.Count; i++)
                    {
                        int ti = incidentSnapshot[i];
                        TriangleRecord tr = allTris[ti];
                        if (!tr.Alive) continue;

                        int opp = GetOppositeVertex(tr, va, vb);
                        if (opp < 0) continue;

                        tr.Alive = false;
                        allTris[ti] = tr;

                        // Preserve winding order!
                        TriangleRecord t1, t2;
                        if ((tr.A == va && tr.B == vb) || (tr.B == va && tr.C == vb) || (tr.C == va && tr.A == vb))
                        {
                            t1 = new TriangleRecord { Submesh = tr.Submesh, A = va, B = midIdx, C = opp, Alive = true };
                            t2 = new TriangleRecord { Submesh = tr.Submesh, A = midIdx, B = vb, C = opp, Alive = true };
                        }
                        else
                        {
                            t1 = new TriangleRecord { Submesh = tr.Submesh, A = vb, B = midIdx, C = opp, Alive = true };
                            t2 = new TriangleRecord { Submesh = tr.Submesh, A = midIdx, B = va, C = opp, Alive = true };
                        }

                        int idx1 = allTris.Count;
                        allTris.Add(t1);
                        int idx2 = allTris.Count;
                        allTris.Add(t2);
                        addedTris++;

                        RegisterNewTriangleEdges(edgeToTris, edgeErrors, mesh, texture, targetVertices, idx1, t1);
                        RegisterNewTriangleEdges(edgeToTris, edgeErrors, mesh, texture, targetVertices, idx2, t2);
                    }
                }

                // Rebuild submesh index buffers
                var rebuilt = new List<int>[mesh.SubmeshTriangles.Count];
                for (int sm = 0; sm < rebuilt.Length; sm++) rebuilt[sm] = new List<int>();
                for (int ti = 0; ti < allTris.Count; ti++)
                {
                    TriangleRecord tr = allTris[ti];
                    if (!tr.Alive) continue;
                    var list = rebuilt[tr.Submesh];
                    list.Add(tr.A);
                    list.Add(tr.B);
                    list.Add(tr.C);
                }
                for (int sm = 0; sm < rebuilt.Length; sm++)
                {
                    mesh.SubmeshTriangles[sm] = rebuilt[sm].ToArray();
                }
            }

            sw.Stop();
            return new VertexColorBakeResult
            {
                BakedMesh = mesh,
                OriginalTriangleCount = origTris,
                FinalTriangleCount = origTris + addedTris,
                AddedTriangles = addedTris,
                AddedVertices = addedVerts,
                HitTriangleGuard = hitGuard,
                EncodeTimeMs = sw.Elapsed.TotalMilliseconds
            };
        }

        /// <summary>
        /// Rasterizes a baked mesh's UV0 triangles with Gouraud-interpolated vertex colors into a texture image for PSNR/SSIM evaluation.
        /// </summary>
        public static RgbaImage RasterizeUvColorMap(MeshGeometryData mesh, int width, int height, int targetSubmeshIndex = -1)
        {
            var img = new RgbaImage(width, height);
            var covered = new bool[width * height];

            for (int sm = 0; sm < mesh.SubmeshTriangles.Count; sm++)
            {
                if (targetSubmeshIndex >= 0 && sm != targetSubmeshIndex) continue;
                int[] tris = mesh.SubmeshTriangles[sm];
                if (tris == null) continue;

                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                    Float2 uv0 = mesh.Uv0[i0], uv1 = mesh.Uv0[i1], uv2 = mesh.Uv0[i2];
                    Float4 c0 = mesh.Colors[i0], c1 = mesh.Colors[i1], c2 = mesh.Colors[i2];

                    float x0 = uv0.X * width, y0 = uv0.Y * height;
                    float x1 = uv1.X * width, y1 = uv1.Y * height;
                    float x2 = uv2.X * width, y2 = uv2.Y * height;

                    int minX = Math.Max(0, (int)Math.Floor(Math.Min(x0, Math.Min(x1, x2))));
                    int maxX = Math.Min(width - 1, (int)Math.Ceiling(Math.Max(x0, Math.Max(x1, x2))));
                    int minY = Math.Max(0, (int)Math.Floor(Math.Min(y0, Math.Min(y1, y2))));
                    int maxY = Math.Min(height - 1, (int)Math.Ceiling(Math.Max(y0, Math.Max(y1, y2))));

                    float denom = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2);
                    if (Math.Abs(denom) < 1e-8f) continue;
                    float invDenom = 1f / denom;

                    for (int py = minY; py <= maxY; py++)
                    {
                        float fy = py + 0.5f;
                        for (int px = minX; px <= maxX; px++)
                        {
                            float fx = px + 0.5f;
                            float w0 = ((y1 - y2) * (fx - x2) + (x2 - x1) * (fy - y2)) * invDenom;
                            float w1 = ((y2 - y0) * (fx - x2) + (x0 - x2) * (fy - y2)) * invDenom;
                            float w2 = 1f - w0 - w1;
                            if (w0 >= -1e-4f && w1 >= -1e-4f && w2 >= -1e-4f)
                            {
                                var col = new Float4(
                                    Clamp01(w0 * c0.X + w1 * c1.X + w2 * c2.X),
                                    Clamp01(w0 * c0.Y + w1 * c1.Y + w2 * c2.Y),
                                    Clamp01(w0 * c0.Z + w1 * c1.Z + w2 * c2.Z),
                                    Clamp01(w0 * c0.W + w1 * c1.W + w2 * c2.W));
                                img.SetPixel(px, py, col);
                                covered[py * width + px] = true;
                            }
                        }
                    }
                }
            }

            return img;
        }

        private static float EvaluateEdgeColorError(MeshGeometryData mesh, RgbaImage tex, int va, int vb)
        {
            Float2 uvA = mesh.Uv0[va];
            Float2 uvB = mesh.Uv0[vb];
            float du = uvB.X - uvA.X;
            float dv = uvB.Y - uvA.Y;
            float uvLen = (float)Math.Sqrt(du * du + dv * dv);
            if (uvLen < 1e-4f || uvLen > 0.7f) return 0f;

            Float4 cA = mesh.Colors[va];
            Float4 cB = mesh.Colors[vb];

            // Check both endpoint contrast (which creates Gouraud blur bands) and interior sample deviation (thin stripes).
            float endDiff = (float)Math.Sqrt(
                (cB.X - cA.X) * (cB.X - cA.X) +
                (cB.Y - cA.Y) * (cB.Y - cA.Y) +
                (cB.Z - cA.Z) * (cB.Z - cA.Z) +
                (cB.W - cA.W) * (cB.W - cA.W));
            float maxErr = endDiff * 0.75f;
            float[] ts = { 0.25f, 0.5f, 0.75f };
            for (int i = 0; i < ts.Length; i++)
            {
                float t = ts[i];
                float u = uvA.X + du * t;
                float v = uvA.Y + dv * t;
                Float4 actual = tex.SampleBilinearClamped(u, v);
                float ir = cA.X + (cB.X - cA.X) * t;
                float ig = cA.Y + (cB.Y - cA.Y) * t;
                float ib = cA.Z + (cB.Z - cA.Z) * t;
                float ia = cA.W + (cB.W - cA.W) * t;
                float err = (float)Math.Sqrt(
                    (actual.X - ir) * (actual.X - ir) +
                    (actual.Y - ig) * (actual.Y - ig) +
                    (actual.Z - ib) * (actual.Z - ib) +
                    (actual.W - ia) * (actual.W - ia));
                if (err > maxErr) maxErr = err;
            }
            return maxErr * uvLen * 4f;
        }

        private static int AppendMidpointVertex(MeshGeometryData mesh, int va, int vb, RgbaImage texture)
        {
            int idx = mesh.Positions.Count;
            mesh.Positions.Add(Lerp3(mesh.Positions[va], mesh.Positions[vb]));
            if (mesh.Normals.Count == idx)
                mesh.Normals.Add(Normalize3(Lerp3(mesh.Normals[va], mesh.Normals[vb])));
            if (mesh.Tangents.Count == idx)
            {
                Float4 ta = mesh.Tangents[va], tb = mesh.Tangents[vb];
                Float3 tn = Normalize3(new Float3((ta.X + tb.X) * 0.5f, (ta.Y + tb.Y) * 0.5f, (ta.Z + tb.Z) * 0.5f));
                mesh.Tangents.Add(new Float4(tn.X, tn.Y, tn.Z, ta.W));
            }
            Float2 midUv = Lerp2(mesh.Uv0[va], mesh.Uv0[vb]);
            mesh.Uv0.Add(midUv);
            if (mesh.Uv1.Count == idx) mesh.Uv1.Add(Lerp2(mesh.Uv1[va], mesh.Uv1[vb]));
            if (mesh.Uv2.Count == idx) mesh.Uv2.Add(Lerp2(mesh.Uv2[va], mesh.Uv2[vb]));
            if (mesh.Uv3.Count == idx) mesh.Uv3.Add(Lerp2(mesh.Uv3[va], mesh.Uv3[vb]));

            mesh.Colors.Add(texture.SampleBilinearClamped(midUv.X, midUv.Y));

            if (mesh.BoneWeights.Count == idx)
                mesh.BoneWeights.Add(MergeBoneWeights(mesh.BoneWeights[va], mesh.BoneWeights[vb]));

            for (int bs = 0; bs < mesh.BlendShapes.Count; bs++)
            {
                BlendShapeFrameData frame = mesh.BlendShapes[bs];
                if (frame.DeltaVertices.Count == idx)
                    frame.DeltaVertices.Add(Lerp3(frame.DeltaVertices[va], frame.DeltaVertices[vb]));
                if (frame.DeltaNormals.Count == idx)
                    frame.DeltaNormals.Add(Lerp3(frame.DeltaNormals[va], frame.DeltaNormals[vb]));
                if (frame.DeltaTangents.Count == idx)
                    frame.DeltaTangents.Add(Lerp3(frame.DeltaTangents[va], frame.DeltaTangents[vb]));
            }

            return idx;
        }

        private static BoneWeightData MergeBoneWeights(BoneWeightData a, BoneWeightData b)
        {
            var accum = new Dictionary<int, float>(8);
            AddBw(accum, a.Bone0, a.Weight0 * 0.5f);
            AddBw(accum, a.Bone1, a.Weight1 * 0.5f);
            AddBw(accum, a.Bone2, a.Weight2 * 0.5f);
            AddBw(accum, a.Bone3, a.Weight3 * 0.5f);
            AddBw(accum, b.Bone0, b.Weight0 * 0.5f);
            AddBw(accum, b.Bone1, b.Weight1 * 0.5f);
            AddBw(accum, b.Bone2, b.Weight2 * 0.5f);
            AddBw(accum, b.Bone3, b.Weight3 * 0.5f);

            var list = new List<KeyValuePair<int, float>>(accum);
            list.Sort((x, y) => y.Value.CompareTo(x.Value));
            int count = Math.Min(4, list.Count);
            int[] bones = new int[4];
            float[] weights = new float[4];
            float sum = 0f;
            for (int i = 0; i < count; i++)
            {
                bones[i] = list[i].Key;
                weights[i] = list[i].Value;
                sum += weights[i];
            }
            if (sum > 1e-6f)
            {
                for (int i = 0; i < 4; i++) weights[i] /= sum;
            }
            else
            {
                weights[0] = 1f;
            }
            return new BoneWeightData(bones[0], bones[1], bones[2], bones[3], weights[0], weights[1], weights[2], weights[3]);
        }

        private static void AddBw(Dictionary<int, float> map, int bone, float weight)
        {
            if (weight <= 0f) return;
            if (map.TryGetValue(bone, out float cur)) map[bone] = cur + weight;
            else map[bone] = weight;
        }

        private static void RegisterNewTriangleEdges(
            Dictionary<long, List<int>> edgeToTris,
            Dictionary<long, float> edgeErrors,
            MeshGeometryData mesh,
            RgbaImage texture,
            HashSet<int> targetVertices,
            int triIdx,
            TriangleRecord tr)
        {
            AddAndScoreEdge(edgeToTris, edgeErrors, mesh, texture, targetVertices, tr.A, tr.B, triIdx);
            AddAndScoreEdge(edgeToTris, edgeErrors, mesh, texture, targetVertices, tr.B, tr.C, triIdx);
            AddAndScoreEdge(edgeToTris, edgeErrors, mesh, texture, targetVertices, tr.C, tr.A, triIdx);
        }

        private static void AddAndScoreEdge(
            Dictionary<long, List<int>> edgeToTris,
            Dictionary<long, float> edgeErrors,
            MeshGeometryData mesh,
            RgbaImage texture,
            HashSet<int> targetVertices,
            int u, int v, int triIdx)
        {
            long key = PackEdge(u, v);
            AddEdgeTri(edgeToTris, u, v, triIdx);
            if (targetVertices.Contains(u) && targetVertices.Contains(v))
            {
                edgeErrors[key] = EvaluateEdgeColorError(mesh, texture, u, v);
            }
        }

        private static void AddEdgeTri(Dictionary<long, List<int>> edgeToTris, int u, int v, int triIdx)
        {
            long key = PackEdge(u, v);
            if (!edgeToTris.TryGetValue(key, out List<int> list))
            {
                list = new List<int>(2);
                edgeToTris[key] = list;
            }
            list.Add(triIdx);
        }

        private static long PackEdge(int a, int b)
        {
            int lo = a < b ? a : b;
            int hi = a < b ? b : a;
            return ((long)lo << 32) | (uint)hi;
        }

        private static void UnpackEdge(long key, out int a, out int b)
        {
            a = (int)(key >> 32);
            b = (int)(key & 0xFFFFFFFFL);
        }

        private static int GetOppositeVertex(TriangleRecord tr, int va, int vb)
        {
            if (tr.A != va && tr.A != vb) return tr.A;
            if (tr.B != va && tr.B != vb) return tr.B;
            if (tr.C != va && tr.C != vb) return tr.C;
            return -1;
        }

        private static MeshGeometryData CloneMesh(MeshGeometryData s)
        {
            var m = new MeshGeometryData
            {
                Positions = new List<Float3>(s.Positions),
                Normals = new List<Float3>(s.Normals),
                Tangents = new List<Float4>(s.Tangents),
                Uv0 = new List<Float2>(s.Uv0),
                Uv1 = new List<Float2>(s.Uv1),
                Uv2 = new List<Float2>(s.Uv2),
                Uv3 = new List<Float2>(s.Uv3),
                Colors = new List<Float4>(s.Colors),
                BoneWeights = new List<BoneWeightData>(s.BoneWeights)
            };
            for (int i = 0; i < s.BlendShapes.Count; i++)
            {
                var sf = s.BlendShapes[i];
                m.BlendShapes.Add(new BlendShapeFrameData
                {
                    ShapeName = sf.ShapeName,
                    FrameWeight = sf.FrameWeight,
                    DeltaVertices = new List<Float3>(sf.DeltaVertices),
                    DeltaNormals = new List<Float3>(sf.DeltaNormals),
                    DeltaTangents = new List<Float3>(sf.DeltaTangents)
                });
            }
            for (int i = 0; i < s.SubmeshTriangles.Count; i++)
            {
                int[] src = s.SubmeshTriangles[i];
                var copy = src != null ? new int[src.Length] : Array.Empty<int>();
                if (src != null) Array.Copy(src, copy, src.Length);
                m.SubmeshTriangles.Add(copy);
            }
            return m;
        }

        private static Float2 Lerp2(Float2 a, Float2 b) => new Float2((a.X + b.X) * 0.5f, (a.Y + b.Y) * 0.5f);
        private static Float3 Lerp3(Float3 a, Float3 b) => new Float3((a.X + b.X) * 0.5f, (a.Y + b.Y) * 0.5f, (a.Z + b.Z) * 0.5f);

        private static Float3 Normalize3(Float3 v)
        {
            float len = (float)Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
            return len > 1e-6f ? new Float3(v.X / len, v.Y / len, v.Z / len) : new Float3(0f, 1f, 0f);
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}
