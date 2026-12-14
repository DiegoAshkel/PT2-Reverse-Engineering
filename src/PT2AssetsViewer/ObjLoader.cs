using System.Globalization;
using System.IO;

namespace PT2AssetsViewer;

/// <summary>Minimal OBJ/MTL reader for the exporter's files: v/vt/f (+usemtl, map_Kd). Output in viewer space: (x, z, -y) from the exporters' (x, -y_ue, z).</summary>
public static class ObjLoader
{
    public sealed class Part
    {
        public string Material = ""; public string? Texture;
        public List<float> Pos = new(), Uv = new(); public List<int> Idx = new();
        public bool HasUv;
    }

    public static List<Part> Load(string objPath, bool wantUv = true)
    {
        var ci = CultureInfo.InvariantCulture;
        string dir = Path.GetDirectoryName(objPath)!;
        var mtlTex = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var v = new List<float>(); var vt = new List<float>();
        var parts = new Dictionary<string, Part>(StringComparer.OrdinalIgnoreCase);
        var remaps = new Dictionary<string, Dictionary<long, int>>(StringComparer.OrdinalIgnoreCase);
        Part? cur = null; Dictionary<long, int>? remap = null;
        string curName = "";

        foreach (var raw in File.ReadLines(objPath))
        {
            if (raw.Length < 2) continue;
            if (raw[0] == 'v' && raw[1] == ' ')
            {
                var t = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                v.Add(float.Parse(t[1], ci)); v.Add(float.Parse(t[2], ci)); v.Add(float.Parse(t[3], ci));
            }
            else if (raw[0] == 'v' && raw[1] == 't')
            {
                var t = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                vt.Add(float.Parse(t[1], ci)); vt.Add(float.Parse(t[2], ci));
            }
            else if (raw.StartsWith("mtllib "))
            {
                string mp = Path.Combine(dir, raw[7..].Trim());
                if (File.Exists(mp)) ParseMtl(mp, mtlTex);
            }
            else if (raw.StartsWith("usemtl "))
            {
                curName = raw[7..].Trim();
                if (!parts.TryGetValue(curName, out cur))
                {
                    cur = new Part { Material = curName, Texture = mtlTex.TryGetValue(curName, out var tx) ? Path.GetFullPath(Path.Combine(dir, tx)) : null };
                    parts[curName] = cur; remaps[curName] = new();
                }
                remap = remaps[curName];
            }
            else if (raw[0] == 'f' && raw[1] == ' ')
            {
                if (cur == null) { cur = new Part { Material = "" }; parts[""] = cur; remaps[""] = new(); remap = remaps[""]; }
                var t = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                int n = t.Length - 1; if (n < 3) continue;
                var ids = new int[n];
                for (int k = 0; k < n; k++)
                {
                    var c = t[k + 1].Split('/');
                    int vi = int.Parse(c[0], ci), ti = c.Length > 1 && c[1].Length > 0 ? int.Parse(c[1], ci) : 0;
                    if (vi < 0) vi = v.Count / 3 + vi + 1; if (ti < 0) ti = vt.Count / 2 + ti + 1;
                    long key = ((long)vi << 32) | (uint)ti;
                    if (!remap!.TryGetValue(key, out int id))
                    {
                        id = cur.Pos.Count / 3; remap[key] = id;
                        float x = v[(vi - 1) * 3], y = v[(vi - 1) * 3 + 1], z = v[(vi - 1) * 3 + 2];
                        cur.Pos.Add(x); cur.Pos.Add(z); cur.Pos.Add(-y);
                        if (ti > 0 && wantUv) { cur.Uv.Add(vt[(ti - 1) * 2]); cur.Uv.Add(1 - vt[(ti - 1) * 2 + 1]); cur.HasUv = true; }
                        else { cur.Uv.Add(0); cur.Uv.Add(0); }
                    }
                    ids[k] = id;
                }
                for (int k = 1; k + 1 < n; k++) { cur.Idx.Add(ids[0]); cur.Idx.Add(ids[k]); cur.Idx.Add(ids[k + 1]); }
            }
        }
        return parts.Values.Where(p => p.Idx.Count > 0).ToList();
    }

    static void ParseMtl(string path, Dictionary<string, string> map)
    {
        string? name = null;
        foreach (var l in File.ReadLines(path))
        {
            if (l.StartsWith("newmtl ")) name = l[7..].Trim();
            else if (l.StartsWith("map_Kd ") && name != null) map[name] = l[7..].Trim();
        }
    }
}
