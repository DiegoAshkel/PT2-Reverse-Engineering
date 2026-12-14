using PT2PackageHarness.Package;
using PT2PackageHarness.Textures;

namespace PT2PackageHarness.Meshes;

/// <summary>
/// Placed StaticMeshActor in a .ptm level. Actor objects start with a state-frame header:
/// Node ci, StateNode ci, ProbeMask 8 bytes, then 5 more bytes (LatentAction etc.), then the tag stream (verified on 869/869 actors of map 1913).
/// Rotation units: 65536 = 360 degrees (Pitch, Yaw, Roll).
/// </summary>
public sealed record PtActor(string Name, int MeshRef, float[] Location, int[] Rotation, float[] Scale3D, float DrawScale, float[] PrePivot)
{
    public static PtActor Read(PtPackage pkg, PtExport e)
    {
        var r = new ByteReader(pkg.Data, e.Offset);
        r.CompactIndex(); r.CompactIndex(); r.Position += 8 + 5;
        var props = new Dictionary<string, string>();
        PtTexture.ReadPropertyBlock(pkg, r, e.Offset + e.Size, props, out _);

        float[] Floats(string n, int count, float def)
        {
            var a = Enumerable.Repeat(def, count).ToArray();
            if (props.TryGetValue(n, out var h) && h.Length == count * 8)
            {
                var b = Convert.FromHexString(h);
                for (int i = 0; i < count; i++) a[i] = BitConverter.ToSingle(b, i * 4);
            }
            return a;
        }
        int[] rot = new int[3];
        if (props.TryGetValue("Rotation", out var rh) && rh.Length == 24)
        {
            var b = Convert.FromHexString(rh);
            for (int i = 0; i < 3; i++) rot[i] = BitConverter.ToInt32(b, i * 4);
        }
        int meshRef = 0;
        if (props.TryGetValue("StaticMesh", out var mh)) meshRef = new ByteReader(Convert.FromHexString(mh)).CompactIndex();
        float ds = Floats("DrawScale", 1, 1f)[0];
        return new PtActor(e.Name, meshRef, Floats("Location", 3, 0), rot, Floats("DrawScale3D", 3, 1f), ds, Floats("PrePivot", 3, 0));
    }

    /// <summary>UT-style LocalToWorld: v' = ((v - PrePivot) * Scale) * R + Location (row-vector convention).</summary>
    public void Transform(ReadOnlySpan<float> p, Span<float> o)
    {
        const double k = 2.0 * Math.PI / 65536.0;
        double sp = Math.Sin(Rotation[0] * k), cp = Math.Cos(Rotation[0] * k);
        double sy = Math.Sin(Rotation[1] * k), cy = Math.Cos(Rotation[1] * k);
        double sr = Math.Sin(Rotation[2] * k), cr = Math.Cos(Rotation[2] * k);
        double x = (p[0] - PrePivot[0]) * Scale3D[0] * DrawScale, y = (p[1] - PrePivot[1]) * Scale3D[1] * DrawScale, z = (p[2] - PrePivot[2]) * Scale3D[2] * DrawScale;
        double m00 = cp * cy, m01 = cp * sy, m02 = sp;
        double m10 = sr * sp * cy - cr * sy, m11 = sr * sp * sy + cr * cy, m12 = -sr * cp;
        double m20 = -(cr * sp * cy + sr * sy), m21 = cy * sr - cr * sp * sy, m22 = cr * cp;
        o[0] = (float)(x * m00 + y * m10 + z * m20 + Location[0]);
        o[1] = (float)(x * m01 + y * m11 + z * m21 + Location[1]);
        o[2] = (float)(x * m02 + y * m12 + z * m22 + Location[2]);
    }
}
