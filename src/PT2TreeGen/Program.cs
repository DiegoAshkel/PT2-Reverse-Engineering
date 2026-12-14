// PT2TreeGen: generates SpeedTree (.spt) geometry by driving the original 32-bit SpeedTreeRT.dll (v4.0 RC0).
// Usage:
//   PT2TreeGen gen   <spt> <seed> <out.obj> [dll]
//   PT2TreeGen batch <manifest.txt> <outdir> [dll]     manifest lines: <spt path>|<seed>   -> <outdir>/<name>_<seed>.obj
// Output: OBJ in tree-local (Z-up, UE-like) space with groups "branch", "frond", "leaf".
// Must run as x86 (dotnet.exe from "C:\Program Files (x86)\dotnet").
//
// SGeometry layout (dwords) recovered by experiment:
//   [0..21]  branches  SIndexed {nLods, int* stripsPerLod, int** stripLens, ushort*** strips, nVerts, ?, normals, binormals, tangents, coords, ?x4, texcoords[7], ...}
//   [22..43] fronds    same SIndexed layout
//   [44]     nLeafLods, [45] -> SLeaf[nLods], each 18 dwords:
//              +0 vtable, +8 nLeaves, +20 byte* texQuadrant, +24 byte* cardIndex, +28 float3* centers,
//              +32 rgba*4 per leaf, +36 float* dimming, +40/44/48 normals/binormals/tangents (x4 per leaf), +68 SCard* cards
//   SCard (9 dwords): w, h, pivotX, pivotY, rot0, rot1, float2* uv[4], float4* corners[4] (already rotated + scaled, relative to leaf centre)
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

if (args.Length < 1) { Console.Error.WriteLine("usage: gen <spt> <seed> <out.obj> | batch <manifest> <outdir>"); return 2; }
// [dll] argument wins; otherwise <game folder>\Bin\SpeedTreeRT.dll (game folder: PT2_GAME_DIR/PT2_DATA, saved setting, registry, common locations).
string dllPath = PT2PackageHarness.GameLocation.FindGameDir() is { } gameDir ? Path.Combine(gameDir, "Bin", "SpeedTreeRT.dll") : "SpeedTreeRT.dll";
var gen = new Gen(args.Length > (args[0] == "gen" ? 4 : 3) ? args[args[0] == "gen" ? 4 : 3] : dllPath);
if (args[0] == "gen") return gen.Run(args[1], uint.Parse(args[2]), args[3]) ? 0 : 1;
if (args[0] == "batch")
{
    Directory.CreateDirectory(args[2]);
    int ok = 0, bad = 0;
    foreach (var line in File.ReadAllLines(args[1]))
    {
        var p = line.Split('|'); if (p.Length < 2) continue;
        string o = Path.Combine(args[2], Path.GetFileNameWithoutExtension(p[0]) + "_" + p[1] + ".obj");
        if (gen.Run(p[0], uint.Parse(p[1]), o)) ok++; else bad++;
    }
    Console.WriteLine($"batch: {ok} ok, {bad} failed");
    return bad == 0 ? 0 : 1;
}
return 2;

unsafe class Gen
{
    readonly nint h;
    nint X(string n) => NativeLibrary.GetExport(h, n);
    readonly delegate* unmanaged[Thiscall]<nint, nint> ctor, gctor;
    readonly delegate* unmanaged[Thiscall]<nint, nint> dtor;
    readonly delegate* unmanaged[Thiscall]<nint, byte*, byte> load;
    readonly delegate* unmanaged[Thiscall]<nint, float*, uint, byte, byte> compute;
    readonly delegate* unmanaged[Thiscall]<nint, nint, uint, void> getGeom;
    readonly delegate* unmanaged[Cdecl]<byte*> getErr;

    public Gen(string dll)
    {
        h = NativeLibrary.Load(dll);
        ctor = (delegate* unmanaged[Thiscall]<nint, nint>)X("??0CSpeedTreeRT@@QAE@XZ");
        dtor = (delegate* unmanaged[Thiscall]<nint, nint>)X("??1CSpeedTreeRT@@QAE@XZ");
        gctor = (delegate* unmanaged[Thiscall]<nint, nint>)X("??0SGeometry@CSpeedTreeRT@@QAE@XZ");
        load = (delegate* unmanaged[Thiscall]<nint, byte*, byte>)X("?LoadTree@CSpeedTreeRT@@QAE_NPBD@Z");
        compute = (delegate* unmanaged[Thiscall]<nint, float*, uint, byte, byte>)X("?Compute@CSpeedTreeRT@@QAE_NPBMI_N@Z");
        getGeom = (delegate* unmanaged[Thiscall]<nint, nint, uint, void>)X("?GetGeometry@CSpeedTreeRT@@QAEXAAUSGeometry@1@I@Z");
        getErr = (delegate* unmanaged[Cdecl]<byte*>)X("?GetCurrentError@CSpeedTreeRT@@SAPBDXZ");
    }

    static string F(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

    bool Valid(nint p) => p > 0x10000;

    public bool Run(string spt, uint seed, string outObj)
    {
        const int TreeBytes = 1 << 20, GeoBytes = 8192;
        nint tree = Marshal.AllocHGlobal(TreeBytes); new Span<byte>((void*)tree, TreeBytes).Clear();
        nint g = Marshal.AllocHGlobal(GeoBytes);
        try
        {
            ctor(tree);
            fixed (byte* p = Encoding.Default.GetBytes(spt + "\0"))
                if (load(tree, p) == 0) { Console.Error.WriteLine($"LoadTree failed: {spt}: {Marshal.PtrToStringAnsi((nint)getErr())}"); return false; }
            if (compute(tree, null, seed, 1) == 0) { Console.Error.WriteLine($"Compute failed: {spt}: {Marshal.PtrToStringAnsi((nint)getErr())}"); return false; }

            var sb = new StringBuilder();
            var verts = new StringBuilder(); var uvs = new StringBuilder(); var norms = new StringBuilder();
            var faces = new Dictionary<string, StringBuilder>();
            int vBase = 0; // running 1-based offset (all attribute lists advance together)
            int nBranchTri = 0, nFrondTri = 0, nLeafTri = 0;

            void Fresh(uint flags)
            {
                new Span<byte>((void*)g, GeoBytes).Clear(); gctor(g);
                getGeom(tree, g, flags);
            }

            // ---- indexed (branches / fronds)
            int Indexed(uint flags, int dw, string grp)
            {
                Fresh(flags);
                uint* d = (uint*)g + dw;
                int nLods = (int)d[0], nv = (int)d[4], tris = 0;
                if (nLods <= 0 || nLods > 32 || nv <= 0 || nv > 1_000_000) return 0;
                float* pos = (float*)d[9], nor = (float*)d[6], uv = (float*)d[14];
                int* nStrips = (int*)d[1]; int** lens = (int**)d[2]; uint*** strips = (uint***)d[3];
                if (!Valid((nint)pos) || nStrips == null || lens == null || strips == null) return 0;
                // vertices
                for (int i = 0; i < nv; i++)
                {
                    verts.Append("v ").Append(F(pos[i * 3])).Append(' ').Append(F(pos[i * 3 + 1])).Append(' ').Append(F(pos[i * 3 + 2])).Append('\n');
                    if (Valid((nint)nor)) norms.Append("vn ").Append(F(nor[i * 3])).Append(' ').Append(F(nor[i * 3 + 1])).Append(' ').Append(F(nor[i * 3 + 2])).Append('\n');
                    else norms.Append("vn 0 0 1\n");
                    if (Valid((nint)uv)) uvs.Append("vt ").Append(F(uv[i * 2])).Append(' ').Append(F(uv[i * 2 + 1])).Append('\n');
                    else uvs.Append("vt 0 0\n");
                }
                if (!faces.TryGetValue(grp, out var fb)) faces[grp] = fb = new StringBuilder();
                for (int s = 0; s < nStrips[0]; s++)   // LOD 0
                {
                    int len = lens[0][s]; uint* idx = strips[0][s]; { uint mx = 0; for (int z = 0; z < len; z++) mx = Math.Max(mx, idx[z]); if (mx >= nv) { Console.Error.WriteLine($"strip index out of range: max {mx} nv {nv} len {len}"); continue; } }
                    for (int k = 0; k + 2 < len; k++)
                    {
                        int a = (int)idx[k], b = (int)idx[k + 1], c = (int)idx[k + 2];
                        if (a == b || b == c || a == c) continue;
                        if ((k & 1) != 0) (b, c) = (c, b);
                        a += vBase + 1; b += vBase + 1; c += vBase + 1;
                        fb.Append("f ").Append(a).Append('/').Append(a).Append('/').Append(a).Append(' ')
                          .Append(b).Append('/').Append(b).Append('/').Append(b).Append(' ')
                          .Append(c).Append('/').Append(c).Append('/').Append(c).Append('\n');
                        tris++;
                    }
                }
                vBase += nv;
                return tris;
            }
            nBranchTri = Indexed(1, 0, "branch");
            nFrondTri = Indexed(2, 22, "frond");

            // ---- leaves (camera cards: centre + pre-rotated corner offsets)
            Fresh(4);
            {
                uint* d = (uint*)g;
                int nLods = (int)d[44];
                if (nLods > 0 && nLods <= 32 && Valid((nint)d[45]))
                {
                    uint* L = (uint*)d[45];
                    int n = (int)L[2];
                    byte* cardIdx = (byte*)L[6];
                    float* centers = (float*)L[7];
                    uint* cards = (uint*)L[17];
                    if (n > 0 && n < 100000 && Valid((nint)centers) && Valid((nint)cardIdx) && Valid((nint)cards))
                    {
                        if (!faces.TryGetValue("leaf", out var fb)) faces["leaf"] = fb = new StringBuilder();
                        for (int i = 0; i < n; i++)
                        {
                            uint* c = cards + cardIdx[i] * 9;
                            float* uv = (float*)c[6], cor = (float*)c[7];
                            for (int q = 0; q < 4; q++)
                            {
                                verts.Append("v ").Append(F(centers[i * 3] + cor[q * 4])).Append(' ').Append(F(centers[i * 3 + 1] + cor[q * 4 + 1])).Append(' ').Append(F(centers[i * 3 + 2] + cor[q * 4 + 2])).Append('\n');
                                uvs.Append("vt ").Append(F(uv[q * 2])).Append(' ').Append(F(uv[q * 2 + 1])).Append('\n');
                                norms.Append("vn 0 0 1\n");
                            }
                            int a = vBase + 1, b = a + 1, cc = a + 2, dd = a + 3;
                            fb.Append($"f {a}/{a}/{a} {b}/{b}/{b} {cc}/{cc}/{cc}\nf {a}/{a}/{a} {cc}/{cc}/{cc} {dd}/{dd}/{dd}\n");
                            vBase += 4; nLeafTri += 2;
                        }
                    }
                }
            }

            sb.Append("# PT2TreeGen ").Append(Path.GetFileName(spt)).Append(" seed ").Append(seed).Append('\n');
            sb.Append("# tris branch=").Append(nBranchTri).Append(" frond=").Append(nFrondTri).Append(" leaf=").Append(nLeafTri).Append('\n');
            sb.Append(verts).Append(uvs).Append(norms);
            foreach (var kv in faces) sb.Append("g ").Append(kv.Key).Append('\n').Append(kv.Value);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outObj))!);
            File.WriteAllText(outObj, sb.ToString());
            Console.WriteLine($"{Path.GetFileName(spt)} seed {seed}: branch {nBranchTri} frond {nFrondTri} leaf {nLeafTri} tris -> {outObj}");
            return true;
        }
        finally { Marshal.FreeHGlobal(g); /* tree intentionally leaked: dtor of the 4.0 RC0 build is not verified safe */ }
    }
}
