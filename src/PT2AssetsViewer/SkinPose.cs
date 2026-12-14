using PT2PackageHarness.Meshes;

namespace PT2AssetsViewer;

/// <summary>
/// CPU skinning in UE space (conventions verified in GltfSkinExporter): non-root bone quaternions are conjugated, world = parent * local,
/// track times are in frames (seconds = time / rate), root translation is ignored. Output is converted to viewer space (x, z, y).
/// </summary>
public sealed class SkinPose
{
    private readonly PtSkeletalMesh _m;
    private readonly int _nb;
    private readonly double[][] _bq, _bp;          // bind local
    private readonly double[][] _wq0, _wp0;        // bind world
    private readonly (float W, int B)[][] _infl;   // per point
    public readonly float[] BindPositions;         // viewer space per wedge

    public SkinPose(PtSkeletalMesh m)
    {
        _m = m; _nb = m.Bones.Length;
        _bq = new double[_nb][]; _bp = new double[_nb][]; _wq0 = new double[_nb][]; _wp0 = new double[_nb][];
        for (int i = 0; i < _nb; i++)
        {
            var q = GltfSkinExporter.Conj(m.Bones[i].Quat, i > 0);
            _bq[i] = [q[0], q[1], q[2], q[3]]; _bp[i] = [m.Bones[i].Pos[0], m.Bones[i].Pos[1], m.Bones[i].Pos[2]];
        }
        (_wq0, _wp0) = World(_bq, _bp);
        int np = m.Points.Length / 3;
        var tmp = new List<(float, int)>[np];
        foreach (var (w, pt, bn) in m.Influences) if (pt < np && bn < _nb) (tmp[pt] ??= new()).Add((w, bn));
        _infl = new (float, int)[np][];
        for (int p = 0; p < np; p++)
        {
            var l = tmp[p];
            if (l == null || l.Count == 0) { _infl[p] = [(1f, 0)]; continue; }
            var top = l.OrderByDescending(x => x.Item1).Take(4).ToArray(); float s = top.Sum(x => x.Item1); if (s <= 0) s = 1;
            _infl[p] = top.Select(x => (x.Item1 / s, x.Item2)).ToArray();
        }
        BindPositions = new float[m.WedgePoint.Length * 3];
        for (int i = 0; i < m.WedgePoint.Length; i++)
        {
            int p = m.WedgePoint[i];
            BindPositions[i * 3] = m.Points[p * 3]; BindPositions[i * 3 + 1] = m.Points[p * 3 + 2]; BindPositions[i * 3 + 2] = m.Points[p * 3 + 1];
        }
    }

    private (double[][] q, double[][] p) World(double[][] lq, double[][] lp)
    {
        var wq = new double[_nb][]; var wp = new double[_nb][];
        for (int i = 0; i < _nb; i++)
        {
            int par = _m.Bones[i].Parent;
            if (i == 0 || par == i || par < 0 || par >= i) { wq[i] = lq[i]; wp[i] = lp[i]; continue; }   // parents precede children
            var rp = Rot(wq[par], lp[i]);
            wq[i] = QMul(wq[par], lq[i]); wp[i] = [wp[par][0] + rp[0], wp[par][1] + rp[1], wp[par][2] + rp[2]];
        }
        return (wq, wp);
    }

    /// <summary>World positions (viewer space) of every bone for the bind pose or an animated pose, for drawing the skeleton.</summary>
    public (float[] pos, int[] parent) BonePositions(double[][]? wq = null, double[][]? wp = null)
    {
        wp ??= _wp0;
        var r = new float[_nb * 3]; var par = new int[_nb];
        for (int i = 0; i < _nb; i++) { r[i * 3] = (float)wp[i][0]; r[i * 3 + 1] = (float)wp[i][2]; r[i * 3 + 2] = (float)wp[i][1]; par[i] = i == 0 ? -1 : _m.Bones[i].Parent; }
        return (r, par);
    }

    /// <summary>Bind-pose world transform of a bone in UE space (quaternion xyzw, position).</summary>
    public (double[] q, double[] p) BindWorld(int bone) => (_wq0[bone], _wp0[bone]);
    /// <summary>Animated world transform of a bone from the last Evaluate (UE space), or the bind pose.</summary>
    public (double[] q, double[] p) CurrentWorld(int bone) => _curWq != null ? (_curWq[bone], _curWp![bone]) : (_wq0[bone], _wp0[bone]);
    private double[][]? _curWq, _curWp;

    public float[]? LastBones; public int[]? LastBoneParents;

    /// <summary>Seconds for a sequence: last key time / rate.</summary>
    public static float Duration(PtMeshAnimation a, int seq)
    {
        if (seq < 0 || seq >= a.Moves.Length) return 0;
        float rate = seq < a.Seqs.Length && a.Seqs[seq].Rate > 0 ? a.Seqs[seq].Rate : 30f, mx = 0;
        foreach (var t in a.Moves[seq].Tracks) if (t.Time.Length > 0) mx = Math.Max(mx, t.Time[^1]);
        return mx / rate;
    }

    /// <summary>Skin all wedges for time t (seconds) of sequence seq of anim (null = bind pose). Writes viewer-space xyz into dst.</summary>
    public void Evaluate(PtMeshAnimation? anim, int seq, float t, float[] dst)
    {
        if (anim == null || seq < 0 || seq >= anim.Moves.Length) { Array.Copy(BindPositions, dst, dst.Length); (LastBones, LastBoneParents) = BonePositions(); return; }
        var lq = new double[_nb][]; var lp = new double[_nb][];
        for (int i = 0; i < _nb; i++) { lq[i] = _bq[i]; lp[i] = _bp[i]; }
        var ch = anim.Moves[seq];
        float rate = seq < anim.Seqs.Length && anim.Seqs[seq].Rate > 0 ? anim.Seqs[seq].Rate : 30f;
        float frame = t * rate;
        for (int k = 0; k < ch.Tracks.Length; k++)
        {
            int bi = k < ch.BoneIndices.Length ? ch.BoneIndices[k] : k;
            if (bi < 0 || bi >= anim.BoneNames.Length) continue;
            int node = BoneIndex(anim.BoneNames[bi]); if (node < 0) continue;
            var tr = ch.Tracks[k]; int nk = tr.Time.Length;
            if (nk == 0 || tr.Quat.Length / 4 != nk) continue;
            int a = 0; while (a + 1 < nk && tr.Time[a + 1] <= frame) a++;
            int b = Math.Min(a + 1, nk - 1);
            float span = tr.Time[b] - tr.Time[a], f = span > 1e-6f ? Math.Clamp((frame - tr.Time[a]) / span, 0, 1) : 0;
            var qa = GltfSkinExporter.Conj([tr.Quat[a * 4], tr.Quat[a * 4 + 1], tr.Quat[a * 4 + 2], tr.Quat[a * 4 + 3]], node > 0);
            var qb = GltfSkinExporter.Conj([tr.Quat[b * 4], tr.Quat[b * 4 + 1], tr.Quat[b * 4 + 2], tr.Quat[b * 4 + 3]], node > 0);
            lq[node] = Slerp(qa, qb, f);
            if (node > 0 && tr.Pos.Length / 3 == nk)
                lp[node] = [tr.Pos[a * 3] + (tr.Pos[b * 3] - tr.Pos[a * 3]) * f, tr.Pos[a * 3 + 1] + (tr.Pos[b * 3 + 1] - tr.Pos[a * 3 + 1]) * f, tr.Pos[a * 3 + 2] + (tr.Pos[b * 3 + 2] - tr.Pos[a * 3 + 2]) * f];
        }
        var (wq, wp) = World(lq, lp);
        (LastBones, LastBoneParents) = BonePositions(wq, wp); _curWq = wq; _curWp = wp;
        // per bone: v' = R (v) + tr with R = qA * conj(qB), tr = pA - R pB
        var R = new double[_nb][]; var T = new double[_nb][];
        for (int i = 0; i < _nb; i++)
        {
            var r = QMul(wq[i], [-_wq0[i][0], -_wq0[i][1], -_wq0[i][2], _wq0[i][3]]);
            var rp = Rot(r, _wp0[i]);
            R[i] = r; T[i] = [wp[i][0] - rp[0], wp[i][1] - rp[1], wp[i][2] - rp[2]];
        }
        int nv = _m.WedgePoint.Length;
        for (int i = 0; i < nv; i++)
        {
            int p = _m.WedgePoint[i];
            double vx = _m.Points[p * 3], vy = _m.Points[p * 3 + 1], vz = _m.Points[p * 3 + 2], ox = 0, oy = 0, oz = 0;
            foreach (var (w, b) in _infl[p])
            {
                var r = Rot(R[b], [vx, vy, vz]);
                ox += w * (r[0] + T[b][0]); oy += w * (r[1] + T[b][1]); oz += w * (r[2] + T[b][2]);
            }
            dst[i * 3] = (float)ox; dst[i * 3 + 1] = (float)oz; dst[i * 3 + 2] = (float)oy;
        }
    }

    private Dictionary<string, int>? _names;
    private int BoneIndex(string n)
    {
        if (_names == null) { _names = new(); for (int i = 0; i < _nb; i++) _names.TryAdd(_m.Bones[i].Name, i); }
        return _names.TryGetValue(n, out var v) ? v : -1;
    }

    private static double[] Slerp(float[] a, float[] b, float f)
    {
        double dot = a[0] * b[0] + a[1] * b[1] + a[2] * b[2] + a[3] * b[3], s = dot < 0 ? -1 : 1; dot *= s;
        double wa, wb;
        if (dot > 0.9995) { wa = 1 - f; wb = f * s; }
        else { double th = Math.Acos(Math.Clamp(dot, -1, 1)), sn = Math.Sin(th); wa = Math.Sin((1 - f) * th) / sn; wb = Math.Sin(f * th) / sn * s; }
        double x = wa * a[0] + wb * b[0], y = wa * a[1] + wb * b[1], z = wa * a[2] + wb * b[2], w = wa * a[3] + wb * b[3], n = Math.Sqrt(x * x + y * y + z * z + w * w);
        return n < 1e-9 ? [0, 0, 0, 1] : [x / n, y / n, z / n, w / n];
    }

    private static double[] QMul(double[] a, double[] b) =>
        [a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1], a[3] * b[1] - a[0] * b[2] + a[1] * b[3] + a[2] * b[0],
         a[3] * b[2] + a[0] * b[1] - a[1] * b[0] + a[2] * b[3], a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2]];

    private static double[] Rot(double[] q, double[] v)
    {
        double x = q[0], y = q[1], z = q[2], w = q[3];
        double tx = 2 * (y * v[2] - z * v[1]), ty = 2 * (z * v[0] - x * v[2]), tz = 2 * (x * v[1] - y * v[0]);
        return [v[0] + w * tx + (y * tz - z * ty), v[1] + w * ty + (z * tx - x * tz), v[2] + w * tz + (x * ty - y * tx)];
    }
}
