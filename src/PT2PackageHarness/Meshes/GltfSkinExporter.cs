using System.Text.Json;

namespace PT2PackageHarness.Meshes;

/// <summary>
/// Writes a skinned SkeletalMesh (+ optional MeshAnimation) as glTF 2.0 (.gltf + .bin).
/// UE (left-handed, Z up) -> glTF (right-handed, Y up) via the reflection C: (x,y,z) -> (x,z,y); rotations map as q' = (-qx,-qz,-qy,qw); triangle winding is flipped.
/// Bone convention (verified against vertex clusters): non-root bone quaternions are conjugated; world = parent * local.
/// </summary>
public static class GltfSkinExporter
{
    public static float[] Conj(float[] q, bool nonRoot) => nonRoot ? [-q[0], -q[1], -q[2], q[3]] : q;
    public static float[] ToGltfQ(float[] q) => [-q[0], -q[2], -q[1], q[3]];
    public static float[] ToGltfV(float[] v) => [v[0], v[2], v[1]];

    private static double[] QMul(double[] a, double[] b) =>
        [a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1], a[3] * b[1] - a[0] * b[2] + a[1] * b[3] + a[2] * b[0],
         a[3] * b[2] + a[0] * b[1] - a[1] * b[0] + a[2] * b[3], a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2]];

    private static double[] Rot(double[] q, double[] v)
    {
        double x = q[0], y = q[1], z = q[2], w = q[3];
        double tx = 2 * (y * v[2] - z * v[1]), ty = 2 * (z * v[0] - x * v[2]), tz = 2 * (x * v[1] - y * v[0]);
        return [v[0] + w * tx + (y * tz - z * ty), v[1] + w * ty + (z * tx - x * tz), v[2] + w * tz + (x * ty - y * tx)];
    }

    /// <summary>Returns a short report string.</summary>
    public static string Write(PtSkeletalMesh m, PtMeshAnimation? anim, string path, string?[]? matTex = null, bool[]? matBlend = null, (string Mode, float Cutoff)[]? matAlpha = null)
    {
        var bones = m.Bones;
        int nb = bones.Length;
        // ---- world bind (UE space), then column-major IBM in glTF space
        var wq = new double[nb][]; var wp = new double[nb][];
        for (int i = 0; i < nb; i++)
        {
            var lq = Conj(bones[i].Quat, i > 0); var q = new double[] { lq[0], lq[1], lq[2], lq[3] };
            var lp = new double[] { bones[i].Pos[0], bones[i].Pos[1], bones[i].Pos[2] };
            if (i == 0 || bones[i].Parent == i) { wq[i] = q; wp[i] = lp; }
            else
            {
                int p = bones[i].Parent;
                var rp = Rot(wq[p], lp);
                wq[i] = QMul(wq[p], q); wp[i] = [wp[p][0] + rp[0], wp[p][1] + rp[1], wp[p][2] + rp[2]];
            }
        }
        var ibm = new float[nb * 16];
        for (int i = 0; i < nb; i++)
        {
            var q = ToGltfQ([(float)wq[i][0], (float)wq[i][1], (float)wq[i][2], (float)wq[i][3]]);
            var t = ToGltfV([(float)wp[i][0], (float)wp[i][1], (float)wp[i][2]]);
            // world matrix W = [R t]; IBM = [R^T, -R^T t], stored column-major
            double x = q[0], y = q[1], z = q[2], w = q[3];
            double[,] R = {
                { 1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w) },
                { 2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w) },
                { 2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y) } };
            for (int c = 0; c < 3; c++)
            {
                for (int r = 0; r < 3; r++) ibm[i * 16 + c * 4 + r] = (float)R[c, r];   // R^T[r,c] = R[c,r]
                ibm[i * 16 + c * 4 + 3] = 0;
            }
            for (int r = 0; r < 3; r++) ibm[i * 16 + 12 + r] = (float)-(R[0, r] * t[0] + R[1, r] * t[1] + R[2, r] * t[2]);
            ibm[i * 16 + 15] = 1;
        }

        // ---- vertices: one per wedge, up to 4 influences per point
        int nv = m.WedgePoint.Length;
        var infl = new List<(float W, int B)>[m.Points.Length / 3];
        foreach (var (wgt, pt, bn) in m.Influences) if (pt < infl.Length && bn < nb) (infl[pt] ??= new()).Add((wgt, bn));
        var pos = new float[nv * 3]; var uv = new float[nv * 2]; var joints = new ushort[nv * 4]; var weights = new float[nv * 4];
        for (int i = 0; i < nv; i++)
        {
            int p = m.WedgePoint[i];
            var v = ToGltfV([m.Points[p * 3], m.Points[p * 3 + 1], m.Points[p * 3 + 2]]);
            pos[i * 3] = v[0]; pos[i * 3 + 1] = v[1]; pos[i * 3 + 2] = v[2];
            uv[i * 2] = m.WedgeUv[i * 2]; uv[i * 2 + 1] = m.WedgeUv[i * 2 + 1];
            var l = infl[p];
            if (l == null || l.Count == 0) { weights[i * 4] = 1; continue; }
            var top = l.OrderByDescending(x => x.W).Take(4).ToList();
            float sum = top.Sum(x => x.W); if (sum <= 0) sum = 1;
            for (int k = 0; k < top.Count; k++) { joints[i * 4 + k] = (ushort)top[k].B; weights[i * 4 + k] = top[k].W / sum; }
        }
        int nf = m.Faces.Length / 4;
        var byMat = new SortedDictionary<int, List<uint>>();
        for (int f = 0; f < nf; f++)
        {
            int mat = m.Faces[f * 4 + 3];
            if (!byMat.TryGetValue(mat, out var l)) byMat[mat] = l = new();
            l.Add(m.Faces[f * 4]); l.Add(m.Faces[f * 4 + 2]); l.Add(m.Faces[f * 4 + 1]);   // winding flipped
        }

        // ---- binary buffer
        var bin = new MemoryStream();
        var views = new List<object>(); var accs = new List<object>();
        int View(byte[] data, int? target)
        {
            while (bin.Length % 4 != 0) bin.WriteByte(0);
            int off = (int)bin.Length; bin.Write(data);
            views.Add(target == null ? new { buffer = 0, byteOffset = off, byteLength = data.Length } : (object)new { buffer = 0, byteOffset = off, byteLength = data.Length, target = target.Value });
            return views.Count - 1;
        }
        static byte[] B(float[] a) { var r = new byte[a.Length * 4]; Buffer.BlockCopy(a, 0, r, 0, r.Length); return r; }
        static byte[] BU(ushort[] a) { var r = new byte[a.Length * 2]; Buffer.BlockCopy(a, 0, r, 0, r.Length); return r; }
        static byte[] BI(uint[] a) { var r = new byte[a.Length * 4]; Buffer.BlockCopy(a, 0, r, 0, r.Length); return r; }
        int Acc(int view, int comp, int count, string type, float[]? min = null, float[]? max = null)
        {
            accs.Add(min != null ? new { bufferView = view, componentType = comp, count, type, min, max } : (object)new { bufferView = view, componentType = comp, count, type });
            return accs.Count - 1;
        }
        float[] mn = [float.MaxValue, float.MaxValue, float.MaxValue], mx = [float.MinValue, float.MinValue, float.MinValue];
        for (int i = 0; i < nv; i++) for (int k = 0; k < 3; k++) { mn[k] = Math.Min(mn[k], pos[i * 3 + k]); mx[k] = Math.Max(mx[k], pos[i * 3 + k]); }
        int aPos = Acc(View(B(pos), 34962), 5126, nv, "VEC3", mn, mx);
        int aUv = Acc(View(B(uv), 34962), 5126, nv, "VEC2");
        int aJ = Acc(View(BU(joints), 34962), 5123, nv, "VEC4");
        int aW = Acc(View(B(weights), 34962), 5126, nv, "VEC4");
        var prims = new List<object>(); var gMats = new List<object>(); var gTex = new List<object>(); var gImg = new List<object>();
        var matIndex = new Dictionary<int, int>(); int texturedPrims = 0;
        foreach (var (mat, list) in byMat)
        {
            int aIdx = Acc(View(BI(list.ToArray()), 34963), 5125, list.Count, "SCALAR");
            string? tex = matTex != null && mat < matTex.Length ? matTex[mat] : null;
            int gm;
            if (!matIndex.TryGetValue(mat, out gm))
            {
                gm = gMats.Count; matIndex[mat] = gm;
                bool blend = matBlend != null && mat < matBlend.Length && matBlend[mat];
                string amode = blend ? "MASK" : "OPAQUE"; float acut = 0.5f;
                if (matAlpha != null && mat < matAlpha.Length && matAlpha[mat].Mode != null) { amode = matAlpha[mat].Mode; acut = matAlpha[mat].Cutoff; }
                if (tex != null)
                {
                    gImg.Add(new { uri = tex }); gTex.Add(new { source = gImg.Count - 1 });
                    gMats.Add(new { name = "mat" + mat, doubleSided = true, alphaMode = amode, alphaCutoff = acut, pbrMetallicRoughness = new { baseColorTexture = new { index = gTex.Count - 1 }, metallicFactor = 0f, roughnessFactor = 1f } });
                    texturedPrims++;
                }
                else gMats.Add(new { name = "mat" + mat, doubleSided = true, pbrMetallicRoughness = new { baseColorFactor = new[] { 0.7f, 0.7f, 0.7f, 1f }, metallicFactor = 0f, roughnessFactor = 1f } });
            }
            prims.Add(new { attributes = new { POSITION = aPos, TEXCOORD_0 = aUv, JOINTS_0 = aJ, WEIGHTS_0 = aW }, indices = aIdx, material = gm });
        }
        int aIbm = Acc(View(B(ibm), null), 5126, nb, "MAT4");

        // ---- nodes: bones first (node i == bone i), then mesh node
        var nodes = new List<object>(); var children = new List<int>[nb];
        for (int i = 0; i < nb; i++) if (i > 0 && bones[i].Parent != i) (children[bones[i].Parent] ??= new()).Add(i);
        for (int i = 0; i < nb; i++)
        {
            var q = ToGltfQ(Conj(bones[i].Quat, i > 0)); var t = ToGltfV(bones[i].Pos);
            nodes.Add(children[i] is { Count: > 0 } c ? new { name = bones[i].Name, translation = t, rotation = q, children = c } : (object)new { name = bones[i].Name, translation = t, rotation = q });
        }
        var roots = Enumerable.Range(0, nb).Where(i => i == 0 || bones[i].Parent == i).ToList();
        nodes.Add(new { name = m.Name, mesh = 0, skin = 0 });
        var sceneNodes = roots.Concat([nb]).ToList();

        // ---- animations
        var anims = new List<object>(); int animChan = 0, animMissing = 0;
        if (anim != null)
        {
            var nameToBone = new Dictionary<string, int>();
            for (int i = 0; i < nb; i++) nameToBone.TryAdd(bones[i].Name, i);
            for (int mi = 0; mi < anim.Moves.Length; mi++)
            {
                var ch = anim.Moves[mi];
                string sname = mi < anim.Seqs.Length ? anim.Seqs[mi].Name : "move" + mi;
                float rate = mi < anim.Seqs.Length && anim.Seqs[mi].Rate > 0 ? anim.Seqs[mi].Rate : 30f;
                var channels = new List<object>(); var samplers = new List<object>();
                for (int t = 0; t < ch.Tracks.Length; t++)
                {
                    int bi = t < ch.BoneIndices.Length ? ch.BoneIndices[t] : t;
                    if (bi < 0 || bi >= anim.BoneNames.Length || !nameToBone.TryGetValue(anim.BoneNames[bi], out int node)) { animMissing++; continue; }
                    var tr = ch.Tracks[t];
                    int nk = tr.Time.Length;
                    if (nk == 0 || tr.Quat.Length / 4 != nk) continue;
                    var times = tr.Time.Select(x => x / rate).ToArray();
                    float tmin = times.Min(), tmax = times.Max();
                    int aT = Acc(View(B(times), null), 5126, nk, "SCALAR", [tmin], [tmax]);
                    var qs = new float[nk * 4];
                    for (int k = 0; k < nk; k++)
                    {
                        var q = ToGltfQ(Conj([tr.Quat[k * 4], tr.Quat[k * 4 + 1], tr.Quat[k * 4 + 2], tr.Quat[k * 4 + 3]], node > 0));
                        Array.Copy(q, 0, qs, k * 4, 4);
                    }
                    int aQ = Acc(View(B(qs), null), 5126, nk, "VEC4");
                    samplers.Add(new { input = aT, output = aQ, interpolation = "LINEAR" });
                    channels.Add(new { sampler = samplers.Count - 1, target = new { node, path = "rotation" } });
                    if (tr.Pos.Length / 3 == nk && node > 0)
                    {
                        var ps = new float[nk * 3];
                        for (int k = 0; k < nk; k++) { var p = ToGltfV([tr.Pos[k * 3], tr.Pos[k * 3 + 1], tr.Pos[k * 3 + 2]]); Array.Copy(p, 0, ps, k * 3, 3); }
                        int aP = Acc(View(B(ps), null), 5126, nk, "VEC3");
                        samplers.Add(new { input = aT, output = aP, interpolation = "LINEAR" });
                        channels.Add(new { sampler = samplers.Count - 1, target = new { node, path = "translation" } });
                    }
                }
                if (channels.Count > 0) { anims.Add(new { name = sname, channels, samplers }); animChan += channels.Count; }
            }
        }

        var root = new Dictionary<string, object>
        {
            ["asset"] = new { version = "2.0", generator = "PT2PackageHarness" },
            ["scene"] = 0,
            ["scenes"] = new[] { new { nodes = sceneNodes } },
            ["nodes"] = nodes,
            ["skins"] = new[] { new { joints = Enumerable.Range(0, nb).ToArray(), inverseBindMatrices = aIbm, skeleton = roots[0] } },
            ["meshes"] = new[] { new { name = m.Name, primitives = prims } },
            ["materials"] = gMats,
            ["buffers"] = new[] { new { uri = Path.GetFileNameWithoutExtension(path) + ".bin", byteLength = (int)bin.Length } },
            ["bufferViews"] = views,
            ["accessors"] = accs,
        };
        if (gTex.Count > 0) { root["textures"] = gTex; root["images"] = gImg; }
        if (anims.Count > 0) root["animations"] = anims;
        File.WriteAllBytes(Path.ChangeExtension(path, ".bin"), bin.ToArray());
        File.WriteAllText(path, JsonSerializer.Serialize(root, new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never }));
        return $"textured={texturedPrims}/{byMat.Count} bones={nb} verts={nv} tris={nf} anims={anims.Count} channels={animChan} unmappedTracks={animMissing}";
    }
}
