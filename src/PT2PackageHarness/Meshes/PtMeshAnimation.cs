using PT2PackageHarness.Package;

namespace PT2PackageHarness.Meshes;

/// <summary>
/// MeshAnimation (.ptk), layout verified by parsing the whole object to its last byte:
/// None | u32 0 | RefBones: ci n x {FName ci, u32 flags, i32 parent} | Moves: ci n x MotionChunk | AnimSeqs: ci n x {u32 0, FName, groups ci(+names), i32 start, i32 frames, notifys ci, float rate}.
/// MotionChunk = RootSpeed3D vec3, float TrackTime, i32 StartBone, u32 Flags, BoneIndices ci + i32[], AnimTracks ci x Track, RootTrack.
/// Track = u32 flags, KeyQuat ci x 16 B, KeyPos ci x 12 B, KeyTime ci x float (frames).
/// Rotations of non-root bones use the conjugate convention (same as the mesh RefSkeleton).
/// </summary>
public sealed class PtMeshAnimation
{
    public sealed record Track(float[] Quat, float[] Pos, float[] Time);   // Quat 4/key, Pos 3/key
    public sealed record Chunk(float TrackTime, int[] BoneIndices, Track[] Tracks) { public float[] RootSpeed = new float[3]; }
    public sealed record Seq(string Name, int Start, int Frames, float Rate) { public string[] Groups = []; public (float Time, string Func, int Obj)[] Notifys = []; }

    public string Name = "";
    public string[] BoneNames = [];
    public int[] BoneParents = [];
    public Chunk[] Moves = [];
    public Seq[] Seqs = [];

    public static PtMeshAnimation Read(PtPackage pkg, PtExport e)
    {
        var r = new ByteReader(pkg.Data, e.Offset + 1);   // after 'None'
        r.Position += 4;
        var a = new PtMeshAnimation { Name = e.Name };
        int nb = r.CompactIndex();
        a.BoneNames = new string[nb]; a.BoneParents = new int[nb];
        for (int i = 0; i < nb; i++) { int nm = r.CompactIndex(); r.U32(); a.BoneParents[i] = r.I32(); a.BoneNames[i] = pkg.Names[nm]; }
        int nm2 = r.CompactIndex();
        var d = pkg.Data;
        a.Moves = new Chunk[nm2];
        for (int m = 0; m < nm2; m++)
        {
            var rs = new float[3]; for (int k = 0; k < 3; k++) rs[k] = BitConverter.ToSingle(d, r.Position + k * 4);
            r.Position += 12;
            float tt = BitConverter.ToSingle(d, r.Position); r.Position += 4;
            r.U32(); r.U32();
            int nbi = r.CompactIndex(); var bi = new int[nbi];
            for (int i = 0; i < nbi; i++) bi[i] = r.I32();
            int nt = r.CompactIndex(); var tr = new Track[nt];
            for (int t = 0; t < nt; t++) tr[t] = ReadTrack(r, d);
            ReadTrack(r, d);   // RootTrack
            a.Moves[m] = new Chunk(tt, bi, tr) { RootSpeed = rs };
        }
        int ns = r.CompactIndex();
        a.Seqs = new Seq[ns];
        for (int i = 0; i < ns; i++)
        {
            r.U32();
            int nm = r.CompactIndex();
            int ng = r.CompactIndex(); var gr = new string[ng]; for (int g = 0; g < ng; g++) gr[g] = pkg.Names[r.CompactIndex()];
            int start = r.I32(), frames = r.I32();
            int nn = r.CompactIndex();
            var nts = new (float, string, int)[nn];
            for (int k = 0; k < nn; k++) { float nt0 = BitConverter.ToSingle(d, r.Position); r.Position += 4; int fn = r.CompactIndex(); int ob = r.CompactIndex(); nts[k] = (nt0, pkg.Names[fn], ob); }   // Notify {float time, FName function, object ref}
            float rate = BitConverter.ToSingle(d, r.Position); r.Position += 4;
            a.Seqs[i] = new Seq(pkg.Names[nm], start, frames, rate) { Groups = gr, Notifys = nts };
        }
        if (r.Position != e.Offset + e.Size) throw new InvalidDataException($"MeshAnimation {e.Name}: parse ended at {r.Position - e.Offset} of {e.Size}");
        return a;
    }

    private static Track ReadTrack(ByteReader r, byte[] d)
    {
        r.U32();
        int nq = r.CompactIndex(); var q = new float[nq * 4];
        for (int i = 0; i < q.Length; i++) { q[i] = BitConverter.ToSingle(d, r.Position); r.Position += 4; }
        int np = r.CompactIndex(); var p = new float[np * 3];
        for (int i = 0; i < p.Length; i++) { p[i] = BitConverter.ToSingle(d, r.Position); r.Position += 4; }
        int nt = r.CompactIndex(); var t = new float[nt];
        for (int i = 0; i < nt; i++) { t[i] = BitConverter.ToSingle(d, r.Position); r.Position += 4; }
        return new Track(q, p, t);
    }
}
