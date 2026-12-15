using System.Text;
using Vellichor.Dat;

// Headless probes for the DAT layer. Modes:
//   (default) index   validate file-id -> path resolution against a real install
//   scan  <ROMdir>     walk every N.DAT in a folder, histogram chunk types (find zones)
//   dump  <file.DAT>   list every chunk in one file (name/type/size)
//
// Root order for `index`: arg -> $VELLICHOR_DAT_ROOT -> built-in default.

const string DefaultRoot =
    "/Volumes/[C] Windows 11.hidden/Program Files (x86)/PlayOnline/SquareEnix/FINAL FANTASY XI";

string mode = args.Length > 0 && !Directory.Exists(args[0]) && !File.Exists(args[0]) ? args[0] : "index";

switch (mode)
{
    case "scan": return Scan(args.ElementAtOrDefault(1));
case "sound": return Sound(args.ElementAtOrDefault(1), args.ElementAtOrDefault(2));
    case "dump": return Dump(args.ElementAtOrDefault(1));
    case "hunt": return Hunt(args.ElementAtOrDefault(1));
    case "zones": return Zones(args.ElementAtOrDefault(1));
    case "models": return Models(args.ElementAtOrDefault(1), args.ElementAtOrDefault(2));
    case "skel": return Skel(args.ElementAtOrDefault(1));
    case "fid": return Fid(args);
    case "pathid": return PathId(args);
    case "fpath": return FPath(args);
    case "mapfit": return MapFit(args);
    case "placedump": return PlaceDump(args);
    case "mmbids": return MmbIds(args);
    case "fxdump": return FxDump(args);
    case "sndops": return SndOps(args);
    case "sndref": return SndRef(args);
    case "vmrun": return VmRun(args);
    case "fxtex":
    {
        // fxtex <dat>: the textures an effect's sprites and meshes name, and whether the DAT holds each.
        var e = EffectDecoder.Decode(File.ReadAllBytes(args[1]));
        var have = new HashSet<string>(e.Textures.Select(t => t.Id.Trim()));
        Console.WriteLine($"textures: {string.Join(", ", have)}");
        foreach (var (n, sp) in e.Sprites) Console.WriteLine($"sprite {n}: '{sp.Texture}' {(have.Contains(sp.Texture.Trim()) ? "found" : "MISSING")}");
        foreach (var (n, me) in e.Meshes) foreach (var (tex, _) in me.Groups) Console.WriteLine($"mesh {n}: '{tex}' {(have.Contains(tex.Trim()) ? "found" : "MISSING")}");
        foreach (var g in e.Generators) Console.WriteLine($"gen {g.Name} draws '{g.DrawId}' type 0x{g.DrawType:x}");
        return 0;
    }
    case "light": return Light(args);
    case "catscan": return CatScan(args);
    case "hex": return Hex(args);
    case "anim": return Anim(args.ElementAtOrDefault(1), args.ElementAtOrDefault(2));
    case "mmb": return Mmb(args.ElementAtOrDefault(1), args.ElementAtOrDefault(2));
    case "mzb": return Mzb(args.ElementAtOrDefault(1), args.ElementAtOrDefault(2));
    case "mzbscan": return MzbScan(args.ElementAtOrDefault(1));
    case "mzbfind":
    {
        // mzbfind <file.DAT> <text>: MZB records (100 bytes) whose bytes contain the text, with the record's id
        // and where in it the text sits.
        var d = File.ReadAllBytes(args[1]);
        var needle = Encoding.ASCII.GetBytes(args[2]);
        foreach (var c in ChunkReader.Walk(d).Where(c => c.Type == 0x1c))
        {
            var p = d.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray();
            DatCrypt.DecodeMzb(p, p.Length);
            int count = (int)(BitConverter.ToUInt32(p, 4) & 0xFFFFFF);
            for (int i = 0, o = 32; i < count && o + 100 <= p.Length; i++, o += 100)
            {
                int at = p.AsSpan(o, 100).IndexOf(needle);
                if (at >= 0) Console.WriteLine($"{c.Name} #{i} id '{Encoding.ASCII.GetString(p, o, 16).TrimEnd('\0', ' ')}' text at +0x{at:x}: "
                    + $"pos/rot/scale {string.Join(" ", Enumerable.Range(0, 9).Select(k => BitConverter.ToSingle(p, o + 0x10 + k * 4).ToString("0.##")))} | {Convert.ToHexString(p, o + 0x34, 0x30)}");
            }
        }
        return 0;
    }
    case "mmbscan": return MmbScan(args.ElementAtOrDefault(1));
    case "texscan": return TexScan(args.ElementAtOrDefault(1));
    case "cmd4353": return Cmd4353(args.ElementAtOrDefault(1));
    case "meshcount":
    {
        var ms = ModelDecoder.DecodeCharacterMeshes(File.ReadAllBytes(args[1]));
        Console.WriteLine($"{ms.Count} meshes, {ms.Sum(m => m.Indices.Length / 3)} triangles");
        return 0;
    }
    case "tex": return Tex(args.ElementAtOrDefault(1));
    case "mapimg": return MapImg(args);
    case "teximg": return TexImg(args);
    case "dmsg": return DMsg(args);
    case "dmsgtypes": return DMsgTypes(args);
    case "dmsgfind": return DMsgFind(args);
    case "lines": return Lines(args);
    case "events": return Events(args);
    case "event": return RunEvent(args);
    case "evdis": return EvDis(args);
    case "evall": return EvAll(args);
    case "coll": return Coll(args.ElementAtOrDefault(1));
    case "lifts": return Lifts(args.ElementAtOrDefault(1));
    case "meshrank": return MeshRank(args.ElementAtOrDefault(1));
    case "windids": return WindIds(args.ElementAtOrDefault(1));
    case "dmsg08": return Dmsg08(args.ElementAtOrDefault(1));
    case "animbone": return AnimBone(args.Skip(1).ToArray());
    case "wjoints": return WJoints(args.ElementAtOrDefault(1), args.ElementAtOrDefault(2));
    case "bench": return Bench(args.ElementAtOrDefault(1), args.ElementAtOrDefault(2));
    default: return IndexValidate(args);
}

// ---- mode: index ----------------------------------------------------------
int IndexValidate(string[] a)
{
    string root = (a.Length > 0 && a[0] != "index" ? a[0] : null)
        ?? Environment.GetEnvironmentVariable("VELLICHOR_DAT_ROOT") ?? DefaultRoot;
    int maxId = a.Length > 1 && int.TryParse(a[1], out var m) ? m : 60000;
    if (!Directory.Exists(root)) { Console.Error.WriteLine($"!! root not found: {root}"); return 1; }

    var dat = new DatArchive(root);
    Console.WriteLine($"ROM sets: [{string.Join(", ", dat.LoadedSets)}]");
    int resolved = 0, exists = 0;
    for (int id = 0; id < maxId; id++)
    {
        var p = dat.ResolveFileId(id);
        if (p is null) continue;
        resolved++;
        if (File.Exists(p)) exists++;
    }
    Console.WriteLine($"resolved={resolved} exists={exists} rate={(resolved == 0 ? 0 : 100.0 * exists / resolved):0.00}%");
    return 0;
}

// ---- mode: scan -----------------------------------------------------------
int Scan(string? dir)
{
    if (dir is null || !Directory.Exists(dir)) { Console.Error.WriteLine("usage: scan <ROMdir>"); return 1; }
    var files = Directory.GetFiles(dir, "*.DAT")
        .OrderBy(f => int.TryParse(Path.GetFileNameWithoutExtension(f), out var n) ? n : int.MaxValue)
        .ToList();
    Console.WriteLine($"scanning {files.Count} DATs in {dir}\n");
    Console.WriteLine($"{"file",-10}{"chunks",-8}{"chunked",-9}zone?  types (hex:count)");
    foreach (var f in files)
    {
        byte[] data;
        try { data = File.ReadAllBytes(f); } catch { continue; }
        var chunks = ChunkReader.Walk(data);
        var hist = chunks.GroupBy(c => c.Type).OrderBy(g => g.Key)
            .Select(g => $"{g.Key:x2}:{g.Count()}");
        bool chunked = ChunkReader.LooksChunked(data);
        var types = chunks.Select(c => c.Type).ToHashSet();
        bool zoneish = types.Contains(0x1c) || types.Contains(0x2e) || types.Contains(0x20);
        Console.WriteLine($"{Path.GetFileName(f),-10}{chunks.Count,-8}{(chunked ? "yes" : "-"),-9}{(zoneish ? "ZONE" : ""),-7}{string.Join(" ", hist)}");
    }
    return 0;
}

// ---- mode: hunt -----------------------------------------------------------
// Discover where the zone terrain geometry lives, without assuming a chunk-type
// constant. Walks every DAT under a root, aggregates total BYTES per chunk type
// (geometry/textures dominate byte volume), and lists the largest chunked files as
// terrain candidates. Meant to run against a LOCAL copy (SMB would be far too slow).
int Hunt(string? root)
{
    if (root is null || !Directory.Exists(root)) { Console.Error.WriteLine("usage: hunt <ROMtreeRoot>"); return 1; }
    var files = Directory.EnumerateFiles(root, "*.DAT", SearchOption.AllDirectories).ToList();
    Console.WriteLine($"hunting {files.Count} DATs under {root}\n");

    var typeBytes = new Dictionary<int, long>();
    var typeCount = new Dictionary<int, long>();
    int chunked = 0, raw = 0;
    long withMMB = 0, withMZB = 0;
    var candidates = new List<(long size, string rel, int domType, string names)>();

    foreach (var f in files)
    {
        byte[] data;
        try { data = File.ReadAllBytes(f); } catch { continue; }
        var chunks = ChunkReader.Walk(data);
        if (chunks.Count == 0 || !ChunkReader.LooksChunked(data)) { raw++; continue; }
        chunked++;

        var byType = new Dictionary<int, long>();
        bool hasMmb = false, hasMzb = false;
        foreach (var c in chunks)
        {
            typeBytes[c.Type] = typeBytes.GetValueOrDefault(c.Type) + c.LengthBytes;
            typeCount[c.Type] = typeCount.GetValueOrDefault(c.Type) + 1;
            byType[c.Type] = byType.GetValueOrDefault(c.Type) + c.LengthBytes;
            if (c.Type == 0x2e) hasMmb = true;
            if (c.Type == 0x1c) hasMzb = true;
        }
        if (hasMmb) withMMB++;
        if (hasMzb) withMZB++;
        int dom = byType.OrderByDescending(kv => kv.Value).First().Key;
        candidates.Add((data.Length, f[(root.Length + 1)..], dom, string.Join(",", chunks.Take(5).Select(c => c.Name))));
    }

    Console.WriteLine($"chunked={chunked}  raw/other={raw}  files-with-MMB(0x2e)={withMMB}  files-with-MZB(0x1c)={withMZB}\n");
    Console.WriteLine("global chunk types by TOTAL BYTES (terrain geometry should dominate):");
    foreach (var kv in typeBytes.OrderByDescending(kv => kv.Value).Take(15))
        Console.WriteLine($"  0x{kv.Key:x2}  {kv.Value / 1024 / 1024,7} MB   {typeCount[kv.Key],7} chunks");

    Console.WriteLine("\nlargest chunked files (terrain candidates):");
    foreach (var c in candidates.OrderByDescending(c => c.size).Take(20))
        Console.WriteLine($"  {c.size / 1024,8} KB  dom=0x{c.domType:x2}  {c.rel}  [{c.names}]");
    return 0;
}

// ---- mode: fid ------------------------------------------------------------
// Verify the xi-tinkerer zone-data id formula on THIS install: for each zone id given (or a
// default sweep), file id = 100+id (0..255) / 83891+(id-256) (256+); resolve via FTABLE and
// report the path + its zone-code tag. `fid <corpusRoot> [id ...]`
// light <zone...>: each zone's per-hour lighting keys, and how many distinct sun colours the day goes
// through (one means the light ignores the clock).
int Light(string[] a)
{
    string root = Environment.GetEnvironmentVariable("VELLICHOR_DAT_ROOT") ?? DefaultRoot;
    var dat = new DatArchive(root);
    foreach (var id in a.Skip(1).Where(s => int.TryParse(s, out _)).Select(int.Parse))
    {
        int fileId = id <= 255 ? 100 + id : 83891 + (id - 256);
        var p = dat.ResolveFileId(fileId);
        if (p is null || !File.Exists(p)) { Console.WriteLine($"{id}: unresolved"); continue; }
        var table = Vellichor.Dat.ZoneLighting.Decode(File.ReadAllBytes(p));
        Console.WriteLine($"{id}: {table.Count} keys{(table.IndoorOnly ? " INDOORS" : "")}, weathers " +
            string.Join(" ", table.Weather.Select(w => $"{w.Key}({w.Value.Count})")) +
            (table.SubEnvironments.Count > 0 ? ", sub-environments " + string.Join(" ", table.SubEnvironments.Keys) : ""));
        // VELLICHOR_LIGHTALL=1: what the lights resolve to at a few hours in fine weather, for comparing hours.
        if (Environment.GetEnvironmentVariable("VELLICHOR_LIGHTALL") == "1")
            foreach (float h in new[] { 0f, 6f, 12f, 18f })
                if (table.At(h, 0) is { } k)
                {
                    var s = Vellichor.Dat.ZoneLighting.Resolve(k, h);
                    string V(System.Numerics.Vector3 v) => $"({v.X:0.00},{v.Y:0.00},{v.Z:0.00})";
                    Console.WriteLine($"  {h:00}:00 sun {V(s.Sun)} moon {V(s.Moon)} amb {V(s.Ambient)} actor sun {V(s.ActorSun)} amb {V(s.ActorAmbient)} " +
                        $"fog {(s.FogOn ? $"{s.FogStart:0}-{s.FogEnd:0}" : "off")} dir {V(s.SunDirection)}");
                }
    }
    return 0;
}

// fxdump <file.DAT> : every 0x05 generator with its header (docs/effect-format.md) and its four op streams.
int FxDump(string[] a)
{
    var d = File.ReadAllBytes(a[1]);
    string[] streamName = { "gen", "init", "update", "expiry" };
    foreach (var c in ChunkReader.Walk(d))
    {
        if (c.Type != 0x05) continue;
        int b = c.PayloadOffset - 16;   // the chunk's own start; header offsets count from here
        if (c.PayloadLength < 0x80) continue;
        ushort interval = BitConverter.ToUInt16(d, b + 0x76);
        Console.WriteLine($"== {c.Name} flags 0x{BitConverter.ToUInt32(d, b + 0x10):x} interval {interval} burst {d[b + 0x78] + 1} b79 0x{d[b + 0x79]:x}");
        for (int si = 0; si < 4; si++)
        {
            int o = b + (int)BitConverter.ToUInt32(d, b + 0x80 + si * 4);
            var ops = new List<string>();
            for (int guard = 0; o >= b + 0x90 && o + 4 <= c.PayloadOffset + c.PayloadLength && guard < 80; guard++)
            {
                uint w = BitConverter.ToUInt32(d, o);
                int op = (int)(w & 0xFF), words = (int)((w >> 8) & 0x1F), field = (int)(w >> 13);
                if (op == 0 || words == 0) break;
                var args = new List<string>();
                for (int k = 1; k < words && k < 9; k++)
                {
                    float f = BitConverter.ToSingle(d, o + k * 4);
                    uint u = BitConverter.ToUInt32(d, o + k * 4);
                    bool ascii = u > 0x20202020 && Enumerable.Range(0, 4).All(i => { byte ch = (byte)(u >> (8 * i)); return ch is >= 0x20 and < 0x7F; });
                    args.Add(ascii ? "'" + System.Text.Encoding.ASCII.GetString(d, o + k * 4, 4) + "'"
                        : float.IsFinite(f) && Math.Abs(f) > 1e-4 && Math.Abs(f) < 1e5 ? f.ToString("0.###") : $"#{u:x}");
                }
                ops.Add($"{op:x2}{(field != 0 ? "@" + field : "")}({string.Join(",", args)})");
                o += words * 4;
            }
            if (ops.Count > 0) Console.WriteLine($"   {streamName[si],-6} {string.Join(" ", ops)}");
        }
    }
    return 0;
}

// mmbids <file.DAT> : each MMB chunk's name next to the id its header carries and its mesh count.
int MmbIds(string[] a)
{
    var data = File.ReadAllBytes(a[1]);
    foreach (var c in ChunkReader.Walk(data))
    {
        if (c.Type != 0x2e) continue;
        var m = MmbDecoder.Decode(data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray());
        Console.WriteLine($"{c.Name,-6} id='{m.MmbId}' meshes={m.Meshes.Count}");
    }
    return 0;
}

// placedump <zoneId> : every 0x05 record in the zone's water directories (mizu, umi1, umi2, "umi ", taki)
// with its opcode stream: op, length in words, and the words as floats, to decode the ops not yet known.
int PlaceDump(string[] a)
{
    string root = Environment.GetEnvironmentVariable("VELLICHOR_DAT_ROOT") ?? DefaultRoot;
    var dat = new DatArchive(root);
    int z = int.Parse(a[1]);
    var data = dat.ReadFileId(z <= 255 ? 100 + z : 83891 + (z - 256));
    var dirs = new Stack<string>();
    foreach (var c in ChunkReader.Walk(data))
    {
        if (c.Type == 0x01) { dirs.Push(c.Name.ToLowerInvariant()); continue; }
        if (c.Type == 0x00) { if (dirs.Count > 0) dirs.Pop(); continue; }
        if (c.Type != 0x05 || dirs.Count == 0 || dirs.Peek() is not ("mizu" or "umi1" or "umi2" or "umi " or "taki")) continue;
        var p = data.AsSpan(c.PayloadOffset, c.PayloadLength);
        if (p.Length < 120) continue;
        Console.WriteLine($"== {dirs.Peek()}/{c.Name} ({p.Length}B)");
        // Up to four streams; their starts (u32s from 112) count from the chunk start, 16 bytes earlier.
        for (int si = 0; si < 4; si++)
        {
        int o = (int)BitConverter.ToUInt32(p[(112 + si * 4)..]) - 16;
        if (o < 128) continue;
        Console.WriteLine($"  -- stream {si} @{o}");
        for (int guard = 0; o + 4 <= p.Length && guard < 64; guard++)
        {
            int op = p[o], words = p[o + 1] & 0x1F;   // top three bits are flags
            if (op == 0 || words == 0 || o + words * 4 > p.Length) break;
            var fl = new List<string>();
            for (int w = 1; w < words; w++) { float f = BitConverter.ToSingle(p[(o + w * 4)..]); fl.Add(float.IsFinite(f) && Math.Abs(f) < 1e5 && Math.Abs(f) > 1e-4 ? f.ToString("0.###") : $"#{BitConverter.ToUInt32(p[(o + w * 4)..]):x}"); }
            Console.WriteLine($"  op {op:x2} w{words} b{p[o + 2]:x2}{p[o + 3]:x2}: {string.Join(" ", fl)}");
            o += words * 4;
        }
        }
    }
    return 0;
}

// mapfit <map-images.json> <map-scales.json> [zone...] : how well each candidate map scale fits the zone's
// collision mesh. For each image and scale s in 1.25/2.5/5 the world rectangle is the 0x31 corners times s;
// "in" is the share of collision vertices inside it, "fill" the share of the rectangle their bounds cover.
int MapFit(string[] a)
{
    string root = Environment.GetEnvironmentVariable("VELLICHOR_DAT_ROOT") ?? DefaultRoot;
    var dat = new DatArchive(root);
    using var imgs = System.Text.Json.JsonDocument.Parse(File.ReadAllText(a[1]));
    using var scl = System.Text.Json.JsonDocument.Parse(File.ReadAllText(a[2]));
    var only = a.Skip(3).Select(int.Parse).ToHashSet();
    foreach (var zone in imgs.RootElement.EnumerateObject())
    {
        int z = int.Parse(zone.Name);
        if (only.Count > 0 && !only.Contains(z)) continue;
        int fid = z <= 255 ? 100 + z : 83891 + (z - 256);
        var path = dat.ResolveFileId(fid);
        if (path is null) continue;
        var data = File.ReadAllBytes(path);
        var mzb = ChunkReader.Walk(data).FirstOrDefault(c => c.Type == 0x1c);
        if (mzb.LengthBytes == 0) continue;
        var m = MzbCollisionDecoder.Decode(data.AsSpan(mzb.PayloadOffset, mzb.PayloadLength).ToArray());
        if (m is null || m.VertexCount == 0) continue;
        foreach (var e in zone.Value.EnumerateArray())
        {
            int idx = e.GetProperty("index").GetInt32();
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            foreach (var c in e.GetProperty("corners").EnumerateArray())
            { float cx = c[0].GetSingle(), cy = c[1].GetSingle(); x0 = Math.Min(x0, cx); y0 = Math.Min(y0, cy); x1 = Math.Max(x1, cx); y1 = Math.Max(y1, cy); }
            if (x1 - x0 < 100) continue;
            string known = "";
            if (scl.RootElement.TryGetProperty(zone.Name, out var zs) && zs.TryGetProperty(idx.ToString(), out var es))
                known = $"{es.GetProperty("scale").GetSingle()} ({es.GetProperty("source").GetString()})";
            var parts = new List<string>();
            foreach (float sc in new[] { 1.25f, 2.5f, 5f })
            {
                // px = x / s - x0  and  py = -z / s - y0, so inside means x0 <= x/s <= x1 and y0 <= -z/s <= y1.
                int inside = 0; float bx0 = float.MaxValue, bx1 = float.MinValue, by0 = float.MaxValue, by1 = float.MinValue;
                for (int v = 0; v < m.VertexCount; v++)
                {
                    float px = m.Positions[v * 3] / sc, py = -m.Positions[v * 3 + 2] / sc;
                    if (px < x0 || px > x1 || py < y0 || py > y1) continue;
                    inside++; bx0 = Math.Min(bx0, px); bx1 = Math.Max(bx1, px); by0 = Math.Min(by0, py); by1 = Math.Max(by1, py);
                }
                float fill = inside == 0 ? 0 : (bx1 - bx0) * (by1 - by0) / ((x1 - x0) * (y1 - y0));
                parts.Add($"s{sc}: in {inside * 100f / m.VertexCount:0}% fill {fill * 100:0}%");
            }
            Console.WriteLine($"{z} {idx} | {string.Join(" | ", parts)} | known {known}");
        }
    }
    return 0;
}

// fpath <fileId>... : the path and size each raw file id resolves to (fid takes zone ids instead).
int FPath(string[] a)
{
    string root = Environment.GetEnvironmentVariable("VELLICHOR_DAT_ROOT") ?? DefaultRoot;
    var dat = new DatArchive(root);
    foreach (var id in a.Skip(1).Where(x => int.TryParse(x, out _)).Select(int.Parse))
    {
        var p = dat.ResolveFileId(id);
        long size = p is not null && File.Exists(p) ? new FileInfo(p).Length : -1;
        int mmb = 0;
        if (size > 0) foreach (var c in ChunkReader.Walk(File.ReadAllBytes(p!))) if (c.Type == 0x2e) mmb++;
        Console.WriteLine($"{id} {(p is null ? "-" : Path.GetRelativePath(root, p))} {size} mmb={mmb}");
    }
    return 0;
}

// pathid <ROMn/dir/file.DAT>... : the file id(s) a VTABLE maps to that path (the reverse of fid).
int PathId(string[] a)
{
    string root = Environment.GetEnvironmentVariable("VELLICHOR_DAT_ROOT") ?? DefaultRoot;
    var dat = new DatArchive(root);
    var want = a.Skip(1).Select(x => x.Replace('\\', '/').ToUpperInvariant()).ToHashSet();
    foreach (var (id, path) in dat.EnumerateAll())
    {
        string rel = Path.GetRelativePath(root, path).Replace('\\', '/').ToUpperInvariant();
        if (want.Contains(rel)) Console.WriteLine($"{rel} -> {id}");
    }
    return 0;
}

int Fid(string[] a)
{
    string root = a.Length > 1 && Directory.Exists(a[1]) ? a[1]
        : Environment.GetEnvironmentVariable("VELLICHOR_DAT_ROOT") ?? DefaultRoot;
    if (!Directory.Exists(root)) { Console.Error.WriteLine($"!! root not found: {root}"); return 1; }
    var dat = new DatArchive(root);

    var ids = a.Skip(1).Where(s => int.TryParse(s, out _)).Select(int.Parse).ToList();
    if (ids.Count == 0) ids = new List<int> { 100, 101, 102, 103, 104, 105, 106, 107, 115, 116, 117, 118, 122, 123, 124, 125, 126, 127 };

    Console.WriteLine($"{"zone",-6}{"fileid",-8}{"code",-8}{"path",-24}mmb");
    foreach (var id in ids)
    {
        int fileId = id <= 255 ? 100 + id : 83891 + (id - 256);
        var p = dat.ResolveFileId(fileId);
        if (p is null || !File.Exists(p)) { Console.WriteLine($"{id,-6}{fileId,-8}(unresolved)"); continue; }
        byte[] data = File.ReadAllBytes(p);
        var chunks = ChunkReader.Walk(data);
        string code = chunks.Select(c => c.Name).FirstOrDefault(n => n.StartsWith("f_") || n.StartsWith("d_"))
            ?? (chunks.Count > 0 ? chunks[0].Name : "?");
        int mmb = chunks.Count(c => c.Type == 0x2e);
        string rel = p.StartsWith(root) ? p[(root.Length + 1)..] : p;
        Console.WriteLine($"{id,-6}{fileId,-8}{code,-8}{rel,-24}{mmb}");
    }
    return 0;
}

// ---- mode: skel -----------------------------------------------------------
// Decode the 0x29 skeleton in a model DAT, validate quaternions, compose world bind-pose joint
// positions, and report the spread — a humanoid should be ~2 units tall, wider than deep.
int Skel(string? file)
{
    if (file is null || !File.Exists(file)) { Console.Error.WriteLine("usage: skel <file.DAT>"); return 1; }
    var data = File.ReadAllBytes(file);
    var chunk = ChunkReader.Walk(data).FirstOrDefault(c => c.Type == 0x29);
    if (chunk.LengthBytes == 0) { Console.Error.WriteLine("no 0x29 skeleton chunk"); return 1; }
    var payload = data.AsSpan(chunk.PayloadOffset, chunk.PayloadLength).ToArray();
    var sk = Vellichor.Dat.ModelDecoder.DecodeSkeleton(payload);
    Console.WriteLine($"skeleton '{chunk.Name}': {sk.Diag}");

    // Compose world bind pose: world = parent_world * (translate * rotate).
    int n = sk.Bones.Length;
    var wr = new System.Numerics.Quaternion[n];
    var wp = new System.Numerics.Vector3[n];
    var min = new System.Numerics.Vector3(float.MaxValue);
    var max = new System.Numerics.Vector3(float.MinValue);
    for (int i = 0; i < n; i++)
    {
        var b = sk.Bones[i];
        var lq = new System.Numerics.Quaternion(b.Qx, b.Qy, b.Qz, b.Qw);
        var lt = new System.Numerics.Vector3(b.Tx, b.Ty, b.Tz);
        if (b.Parent >= 0 && b.Parent < i)
        {
            wr[i] = wr[b.Parent] * lq;
            wp[i] = wp[b.Parent] + System.Numerics.Vector3.Transform(lt, wr[b.Parent]);
        }
        else { wr[i] = lq; wp[i] = lt; }
        min = System.Numerics.Vector3.Min(min, wp[i]);
        max = System.Numerics.Vector3.Max(max, wp[i]);
    }
    var size = max - min;
    Console.WriteLine($"joint spread: size=({size.X:0.00},{size.Y:0.00},{size.Z:0.00}) min=({min.X:0.0},{min.Y:0.0},{min.Z:0.0}) max=({max.X:0.0},{max.Y:0.0},{max.Z:0.0})");
    for (int i = 0; i < Math.Min(6, n); i++)
        Console.WriteLine($"  bone{i} parent={sk.Bones[i].Parent} t=({sk.Bones[i].Tx:0.00},{sk.Bones[i].Ty:0.00},{sk.Bones[i].Tz:0.00})");
    return 0;
}

// ---- mode: models ---------------------------------------------------------
// Model DATs: have MMB (0x2e) geometry but NO MZB (0x1c) — i.e. objects/creatures/NPCs, not zones.
// `models <ROMtreeRoot> [nameFilter]`. Lists rel path, first chunk name (model id), mmb + img counts.
int Models(string? root, string? filter)
{
    if (root is null || !Directory.Exists(root)) { Console.Error.WriteLine("usage: models <ROMtreeRoot> [nameFilter]"); return 1; }
    var rows = new List<(string name, string rel, int mmb, int img, long kb)>();
    foreach (var f in Directory.EnumerateFiles(root, "*.DAT", SearchOption.AllDirectories))
    {
        byte[] data;
        try { data = File.ReadAllBytes(f); } catch { continue; }
        var chunks = ChunkReader.Walk(data);
        if (chunks.Count == 0 || !ChunkReader.LooksChunked(data)) continue;
        int mmb = chunks.Count(c => c.Type == 0x2e), mzb = chunks.Count(c => c.Type == 0x1c);
        if (mmb == 0 || mzb > 0) continue; // want MMB-only (models), not zones
        int img = chunks.Count(c => c.Type == 0x20);
        string name = chunks.Count > 0 ? chunks[0].Name : "?";
        if (filter != null && !name.Contains(filter) && !f.Contains(filter)) continue;
        rows.Add((name, f[(root.Length + 1)..], mmb, img, data.Length / 1024));
    }
    Console.WriteLine($"{rows.Count} model DATs (MMB, no MZB) under {root}\n{"name",-10}{"path",-22}{"mmb",5}{"img",5}{"size",9}");
    foreach (var r in rows.OrderByDescending(r => r.mmb).Take(60))
        Console.WriteLine($"{r.name,-10}{r.rel,-22}{r.mmb,5}{r.img,5}{r.kb,7} KB");
    return 0;
}

// ---- mode: zones ----------------------------------------------------------
// Every zone-geometry DAT (has an MZB 0x1c) with its zone-code tag (f_xx field /
// d_xx dungeon, from the first chunk name) and its relative ROM path. This is the
// raw material for the zone-id -> DAT table (join the code to a zone-id list).
int Zones(string? root)
{
    if (root is null || !Directory.Exists(root)) { Console.Error.WriteLine("usage: zones <ROMtreeRoot>"); return 1; }
    var rows = new List<(string code, string rel, long kb, int mmb)>();
    foreach (var f in Directory.EnumerateFiles(root, "*.DAT", SearchOption.AllDirectories))
    {
        byte[] data;
        try { data = File.ReadAllBytes(f); } catch { continue; }
        var chunks = ChunkReader.Walk(data);
        if (chunks.Count == 0 || !ChunkReader.LooksChunked(data)) continue;
        if (!chunks.Any(c => c.Type == 0x1c)) continue; // MZB = a placed zone
        // Zone code = the first f_/d_ tagged chunk name (falls back to the first name).
        string code = chunks.Select(c => c.Name)
            .FirstOrDefault(n => n.StartsWith("f_") || n.StartsWith("d_"))
            ?? chunks[0].Name;
        rows.Add((code, f[(root.Length + 1)..], data.Length / 1024, chunks.Count(c => c.Type == 0x2e)));
    }
    Console.WriteLine($"{rows.Count} zone-geometry DATs (MZB-bearing) under {root}\n");
    Console.WriteLine($"{"code",-8}{"path",-22}{"size",10}  mmb");
    foreach (var r in rows.OrderBy(r => r.code, StringComparer.Ordinal))
        Console.WriteLine($"{r.code,-8}{r.rel,-22}{r.kb,8} KB  {r.mmb}");
    return 0;
}

// ---- mode: mmb ------------------------------------------------------------
// Decode every MMB (0x2e) chunk in a zone file and report health: models, verts,
// tris, clean vs failed, and the overall position bounding box. Sane numbers +
// high clean-parse rate = the MMB layout is correct (before rendering).
int Mmb(string? file, string? filter)
{
    if (file is null || !File.Exists(file)) { Console.Error.WriteLine("usage: mmb <file.DAT> [nameFilter]"); return 1; }
    var data = File.ReadAllBytes(file);
    var chunks = ChunkReader.Walk(data).Where(c => c.Type == 0x2e).ToList();

    if (filter != null)
    {
        // Detailed per-chunk dump for MMBs whose id contains the filter.
        foreach (var c in chunks)
        {
            var pl = data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray();
            var m = MmbDecoder.Decode(pl); // decrypts in place
            if (!m.MmbId.Contains(filter)) continue;
            uint pieces = BitConverter.ToUInt32(pl, 0x20);
            Console.WriteLine($"'{m.MmbId}'  payloadLen={c.PayloadLength}  flagByte(p[3])=0x{pl[3]:x2}  kind(p[4])={pl[4]}  " +
                              $"pieces@0x20={pieces}  meshes={m.Meshes.Count}  diag='{m.Diag}'");
            Console.WriteLine($"  textures: {string.Join(", ", m.Meshes.Select(x => $"'{x.TextureId}' blend 0x{x.Blending:x4}"))}");
            Console.Write("  header bytes: ");
            for (int i = 0; i < 40 && i < pl.Length; i++) Console.Write($"{pl[i]:x2} ");
            Console.WriteLine();
        }
        return 0;
    }

    int okChunks = 0, failChunks = 0, models = 0, verts = 0, tris = 0;
    int spuriousTris = 0, badNormals = 0, badIdx = 0, meshesWithBadIdx = 0;
    float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
    float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
    var sampleDiags = new List<string>();

    foreach (var c in chunks)
    {
        var payload = data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray();
        var m = MmbDecoder.Decode(payload);
        if (m.Ok) okChunks++; else { failChunks++; if (sampleDiags.Count < 8) sampleDiags.Add($"{m.MmbId}: {m.Diag}"); }
        foreach (var mesh in m.Meshes)
        {
            models++; verts += mesh.VertexCount; tris += mesh.TriangleCount;
            // per-mesh bbox diagonal (a legit triangle can't have an edge longer than this)
            float mnx = float.MaxValue, mny = float.MaxValue, mnz = float.MaxValue;
            float mxx = float.MinValue, mxy = float.MinValue, mxz = float.MinValue;
            for (int v = 0; v < mesh.VertexCount; v++)
            {
                float x = mesh.Positions[v * 3], y = mesh.Positions[v * 3 + 1], z = mesh.Positions[v * 3 + 2];
                if (x < minX) minX = x; if (y < minY) minY = y; if (z < minZ) minZ = z;
                if (x > maxX) maxX = x; if (y > maxY) maxY = y; if (z > maxZ) maxZ = z;
                if (x < mnx) mnx = x; if (y < mny) mny = y; if (z < mnz) mnz = z;
                if (x > mxx) mxx = x; if (y > mxy) mxy = y; if (z > mxz) mxz = z;
            }
            double diag = Math.Sqrt((mxx-mnx)*(mxx-mnx) + (mxy-mny)*(mxy-mny) + (mxz-mnz)*(mxz-mnz)) + 1e-3;
            // bad normals (zero / non-finite)
            if (mesh.Normals is { } nrm)
                for (int v = 0; v < mesh.VertexCount; v++)
                {
                    float nx = nrm[v*3], ny = nrm[v*3+1], nz = nrm[v*3+2];
                    if (!float.IsFinite(nx+ny+nz) || (nx*nx+ny*ny+nz*nz) < 1e-6f) badNormals++;
                }
            // out-of-range indices (galkareeve validates & skips the mesh if any index >= vertexCount)
            int mbad = 0;
            foreach (int ix in mesh.Indices) if (ix < 0 || ix >= mesh.VertexCount) mbad++;
            if (mbad > 0) { badIdx += mbad; meshesWithBadIdx++; }
            // spurious triangles: any edge longer than the mesh itself
            var idx = mesh.Indices;
            for (int t = 0; t + 2 < idx.Length; t += 3)
                if (EdgeLen(mesh.Positions, idx[t], idx[t+1]) > diag ||
                    EdgeLen(mesh.Positions, idx[t+1], idx[t+2]) > diag ||
                    EdgeLen(mesh.Positions, idx[t], idx[t+2]) > diag)
                    spuriousTris++;
        }
    }

    Console.WriteLine($"MMB chunks   : {chunks.Count}  (clean={okChunks} failed={failChunks})");
    Console.WriteLine($"models       : {models}");
    Console.WriteLine($"vertices     : {verts:N0}");
    Console.WriteLine($"triangles    : {tris:N0}");
    Console.WriteLine($"bad indices  : {badIdx:N0} in {meshesWithBadIdx} meshes   (index >= vertexCount = garbage/spike triangles)");
    Console.WriteLine($"spurious tris: {spuriousTris:N0}   (edge longer than the model itself = strip bridge artifact)");
    Console.WriteLine($"bad normals  : {badNormals:N0}   (zero/NaN → renders black)");
    if (verts > 0)
        Console.WriteLine($"position AABB: X[{minX:0.#}..{maxX:0.#}] Y[{minY:0.#}..{maxY:0.#}] Z[{minZ:0.#}..{maxZ:0.#}]");
    if (sampleDiags.Count > 0) { Console.WriteLine("failure samples:"); sampleDiags.ForEach(d => Console.WriteLine("  " + d)); }
    return 0;
}

static double EdgeLen(float[] p, int a, int b)
{
    double dx = p[a*3] - p[b*3], dy = p[a*3+1] - p[b*3+1], dz = p[a*3+2] - p[b*3+2];
    return Math.Sqrt(dx*dx + dy*dy + dz*dz);
}

// ---- mode: mzb ------------------------------------------------------------
// ---- mode: mzbscan ----------------------------------------------------------
// Every zone DAT under a root: how many MZB (0x1c) chunks it has, and which record size its object list
// uses. galkareeve (FFXILandscapeMesh.cpp) finds 84, 92 or 100 by count * size + 32 == the u32 at 0x14.
// ---- mode: mmbscan ----------------------------------------------------------
// Every MMB in every zone DAT: how many decode clean, and why the rest stop (MmbModel.Diag, the code before
// '=' or ';'), with an example model per reason.
// ---- mode: texscan ----------------------------------------------------------
// Every IMG (0x20) chunk under a root: which DXT FourCCs occur, and the largest alpha each texture holds
// (a paletted entry's alpha byte, a DXT3 nibble), to check the alpha scale ImgDecoder applies.
// ---- mode: cmd4353 ----------------------------------------------------------
// Settles the length of the 0x2A draw command 0x4353 (Noesis: 12 + 2n bytes; ModelDecoder: 12 + 20n). For every
// aligned 0x4353 word in a mesh chunk, which reading lands on a known command (0x8000, 0x0054, 0x5453, 0x4353,
// 0x0043, 0xFFFF)? Raw search, so some hits are not commands; the counts decide.
int Cmd4353(string? root)
{
    if (root is null || !Directory.Exists(root)) { Console.Error.WriteLine("usage: cmd4353 <ROMtreeRoot>"); return 1; }
    var known = new HashSet<int> { 0x8000, 0x0054, 0x5453, 0x4353, 0x0043, 0xFFFF };
    int hits = 0, two = 0, twenty = 0, both = 0;
    string example = "";
    foreach (var f in Directory.EnumerateFiles(root, "*.DAT", SearchOption.AllDirectories))
    {
        byte[] data;
        try { data = File.ReadAllBytes(f); } catch { continue; }
        if (!ChunkReader.LooksChunked(data)) continue;
        foreach (var c in ChunkReader.Walk(data).Where(c => c.Type == 0x2a))
        {
            var p = data.AsSpan(c.PayloadOffset, c.PayloadLength);
            for (int q = 0; q + 4 <= p.Length; q += 2)
            {
                if (BitConverter.ToUInt16(p[q..]) != 0x4353) continue;
                int n = BitConverter.ToUInt16(p[(q + 2)..]);
                if (n is 0 or > 5000) continue;
                int a = q + 12 + 2 * n, b = q + 12 + 20 * n;
                bool ka = a + 2 <= p.Length && known.Contains(BitConverter.ToUInt16(p[a..]));
                bool kb = b + 2 <= p.Length && known.Contains(BitConverter.ToUInt16(p[b..]));
                if (!ka && !kb) continue;
                hits++;
                if (Environment.GetEnvironmentVariable("CMD4353_ALL") == "1") Console.WriteLine($"at {f[(root.Length + 1)..]} {c.Name} +0x{q:x} n={n}"); if (ka && kb) both++; else if (ka) { two++; if (example.Length == 0) example = $"{f[(root.Length + 1)..]} {c.Name} +0x{q:x} n={n}"; } else twenty++;
            }
        }
    }
    Console.WriteLine($"{hits} 0x4353 words followed by a command: 12+2n {two}, 12+20n {twenty}, both {both}; e.g. {example}");
    return 0;
}

int TexScan(string? root)
{
    if (root is null || !Directory.Exists(root)) { Console.Error.WriteLine("usage: texscan <ROMtreeRoot>"); return 1; }
    var fourccs = new Dictionary<string, int>();
    var palMax = new SortedDictionary<int, int>();   // max alpha byte, bucketed by 16
    var dxt3Max = new SortedDictionary<int, int>();  // max nibble
    foreach (var f in Directory.EnumerateFiles(root, "*.DAT", SearchOption.AllDirectories))
    {
        byte[] data;
        try { data = File.ReadAllBytes(f); } catch { continue; }
        if (!ChunkReader.LooksChunked(data)) continue;
        foreach (var c in ChunkReader.Walk(data).Where(c => c.Type == 0x20))
        {
            var p = data.AsSpan(c.PayloadOffset, c.PayloadLength);
            if (p.Length < 0x45 + 8 || BitConverter.ToInt32(p[0x11..]) != 40) continue;
            int w = BitConverter.ToInt32(p[0x15..]), h = BitConverter.ToInt32(p[0x19..]);
            uint cc = BitConverter.ToUInt32(p[0x39..]);
            string name = cc >> 8 == 0x445854 ? "DXT" + (char)(cc & 0xFF) : "other";
            fourccs[name] = fourccs.GetValueOrDefault(name) + 1;
            if (name == "DXT3")
            {
                int mx = 0;
                for (int b = 0x45; b + 16 <= p.Length && b < 0x45 + (w / 4) * (h / 4) * 16; b += 16)
                    for (int k = 0; k < 8; k++) mx = Math.Max(mx, Math.Max(p[b + k] & 0xF, p[b + k] >> 4));
                dxt3Max[mx] = dxt3Max.GetValueOrDefault(mx) + 1;
                if (Environment.GetEnvironmentVariable("TEXSCAN_LIST") == mx.ToString()) Console.WriteLine($"tex{mx} {f[(root.Length + 1)..]} {Encoding.ASCII.GetString(p.Slice(1, 16)).Trim()} {w}x{h}");
            }
            if (name == "other") { string k = "bpp " + BitConverter.ToUInt32(p[0x35..]) + " flag 0x" + p[0].ToString("x2"); fourccs[k] = fourccs.GetValueOrDefault(k) + 1; }
            if (name == "other" && BitConverter.ToUInt32(p[0x35..]) == 8 && p.Length >= 0x39 + 1024 + w * h)
            {
                // 8-bit paletted: 256 BGRA entries at 0x39; only the entries the pixels use count.
                var used = new bool[256];
                for (int i = 0; i < w * h; i++) used[p[0x439 + i]] = true;
                int mx = 0;
                for (int e = 0; e < 256; e++) if (used[e]) mx = Math.Max(mx, p[0x39 + e * 4 + 3]);
                palMax[mx / 16 * 16] = palMax.GetValueOrDefault(mx / 16 * 16) + 1;
            }
        }
    }
    Console.WriteLine("formats: " + string.Join(", ", fourccs.Select(kv => $"{kv.Key} x{kv.Value}")));
    Console.WriteLine("DXT3 max alpha nibble: " + string.Join(", ", dxt3Max.Select(kv => $"{kv.Key}:{kv.Value}")));
    Console.WriteLine("8-bit paletted max alpha (by 16): " + string.Join(", ", palMax.Select(kv => $"0x{kv.Key:x2}:{kv.Value}")));
    return 0;
}

int MmbScan(string? root)
{
    if (root is null || !Directory.Exists(root)) { Console.Error.WriteLine("usage: mmbscan <ROMtreeRoot>"); return 1; }
    int total = 0, clean = 0;
    var reasons = new Dictionary<string, (int n, string example)>();
    var faces = new Dictionary<string, int>();
    var longTris = new Dictionary<string, (double strip, double list, int n)>();
    var idxShape = new Dictionary<string, (int div3, int stitched, int n)>();
    foreach (var f in Directory.EnumerateFiles(root, "*.DAT", SearchOption.AllDirectories))
    {
        byte[] data;
        try { data = File.ReadAllBytes(f); } catch { continue; }
        if (!ChunkReader.LooksChunked(data)) continue;
        var chunks = ChunkReader.Walk(data);
        if (!chunks.Any(c => c.Type == 0x1c)) continue;
        foreach (var c in chunks.Where(c => c.Type == 0x2e))
        {
            total++;
            var raw = data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray();
            var m = MmbDecoder.Decode(raw);   // decrypts raw in place
            // Noesis picks list or strip per block by the u32 at block+0x1C; tally it for each vertex kind.
            if (raw.Length >= 0x44 && BitConverter.ToInt32(raw, 0x20) is > 0 and <= 0xFF)
            {
                int pieces = BitConverter.ToInt32(raw, 0x20);
                int mp = pieces == 1 ? 0x40 : pieces <= 16 ? 0x60 : 0x20 + pieces * 4;
                if (mp + 0x20 <= raw.Length)
                {
                    string k = $"kind {raw[4]} face {(BitConverter.ToUInt32(raw, mp + 0x1C) == 0 ? "0" : "non-0")}";
                    faces[k] = faces.GetValueOrDefault(k) + 1;
                    if (Environment.GetEnvironmentVariable("MMBSCAN_KIND") == raw[4].ToString()) Console.WriteLine($"kind{raw[4]} {f[(root.Length + 1)..]} '{m.MmbId}' meshes {m.Meshes.Count}");
                    // First model of the block, read both ways: the share of triangles longer than half the
                    // model's extent. The wrong primitive type makes many of those.
                    int stride = raw[4] == 2 ? 48 : 36, vc = BitConverter.ToUInt16(raw, mp + 0x20 + 0x10), vs = mp + 0x20 + 0x14;
                    int ic0 = vs + vc * stride;
                    if (vc > 2 && ic0 + 4 <= raw.Length)
                    {
                        int ic = BitConverter.ToUInt16(raw, ic0);
                        if (ic > 2 && ic0 + 4 + ic * 2 <= raw.Length)
                        {
                            System.Numerics.Vector3 V(int i) => new(BitConverter.ToSingle(raw, vs + i * stride), BitConverter.ToSingle(raw, vs + i * stride + 4), BitConverter.ToSingle(raw, vs + i * stride + 8));
                            int I(int i) => BitConverter.ToUInt16(raw, ic0 + 4 + i * 2);
                            int no = raw[4] == 2 ? 0x18 : 0x0C;
                            System.Numerics.Vector3 N(int i) => new(BitConverter.ToSingle(raw, vs + i * stride + no), BitConverter.ToSingle(raw, vs + i * stride + no + 4), BitConverter.ToSingle(raw, vs + i * stride + no + 8));
                            var lo = V(0); var hi = V(0);
                            for (int i = 1; i < vc; i++) { lo = System.Numerics.Vector3.Min(lo, V(i)); hi = System.Numerics.Vector3.Max(hi, V(i)); }
                            float lim = (hi - lo).Length() * 0.5f;
                            double Long(IEnumerable<(int, int, int)> tris)
                            {
                                int n = 0, bad = 0;
                                foreach (var (a, b, cc) in tris)
                                {
                                    if (a >= vc || b >= vc || cc >= vc) { bad++; n++; continue; }
                                    if (a == b || b == cc || a == cc) continue;
                                    var fn = System.Numerics.Vector3.Cross(V(b) - V(a), V(cc) - V(a));
                                    if (fn.LengthSquared() < 1e-12f) continue;
                                    n++;
                                    var vn = N(a) + N(b) + N(cc);
                                    if (vn.LengthSquared() < 1e-12f) continue;
                                    if (Math.Abs(System.Numerics.Vector3.Dot(System.Numerics.Vector3.Normalize(fn), System.Numerics.Vector3.Normalize(vn))) < 0.7f) bad++;
                                }
                                return n == 0 ? 0 : (double)bad / n;
                            }
                            var strip = Enumerable.Range(0, ic - 2).Select(i => (I(i), I(i + 1), I(i + 2)));
                            var list = Enumerable.Range(0, ic / 3).Select(i => (I(3 * i), I(3 * i + 1), I(3 * i + 2)));
                            int rep = 0; for (int i = 1; i < ic; i++) if (I(i) == I(i - 1)) rep++;
                            var ia = idxShape.GetValueOrDefault(k);
                            idxShape[k] = (ia.div3 + (ic % 3 == 0 ? 1 : 0), ia.stitched + (rep > 0 ? 1 : 0), ia.n + 1);
                            var acc = longTris.GetValueOrDefault(k);
                            longTris[k] = (acc.strip + Long(strip), acc.list + Long(list), acc.n + 1);
                        }
                    }
                }
            }
            if (string.IsNullOrEmpty(m.Diag)) { clean++; continue; }
            foreach (var d in m.Diag.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string key = d.Split('=')[0];
                if (Environment.GetEnvironmentVariable("MMBSCAN_ALL") == "1") Console.WriteLine($"fail {key} {f[(root.Length + 1)..]} '{m.MmbId}' {d}");
                var r = reasons.GetValueOrDefault(key, (n: 0, example: $"{f[(root.Length + 1)..]} '{m.MmbId}' {d}"));
                reasons[key] = (r.n + 1, r.example);
            }
        }
    }
    Console.WriteLine($"{total} MMBs in zone DATs, {clean} clean; first block: {string.Join(", ", faces.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} x{kv.Value}"))}");
    foreach (var kv in longTris.OrderBy(kv => kv.Key))
        Console.WriteLine($"  {kv.Key}: normal-mismatched triangles as strip {kv.Value.strip / kv.Value.n:P1}, as list {kv.Value.list / kv.Value.n:P1} ({kv.Value.n} models)");
    foreach (var kv in idxShape.OrderBy(kv => kv.Key))
        Console.WriteLine($"  {kv.Key}: index count divisible by 3 in {kv.Value.div3}/{kv.Value.n}, repeated neighbour (strip stitch) in {kv.Value.stitched}/{kv.Value.n}");
    foreach (var kv in reasons.OrderByDescending(kv => kv.Value.n)) Console.WriteLine($"  {kv.Key,-10} x{kv.Value.n,-6} e.g. {kv.Value.example}");
    return 0;
}

int MzbScan(string? root)
{
    if (root is null || !Directory.Exists(root)) { Console.Error.WriteLine("usage: mzbscan <ROMtreeRoot>"); return 1; }
    var sizes = new Dictionary<string, int>();
    var fours = new Dictionary<string, int>();
    var flagBits = new SortedDictionary<int, int>();
    var transparentIds = new HashSet<string>();
    long instances = 0;
    int dats = 0, multi = 0;
    foreach (var f in Directory.EnumerateFiles(root, "*.DAT", SearchOption.AllDirectories))
    {
        byte[] data;
        try { data = File.ReadAllBytes(f); } catch { continue; }
        if (!ChunkReader.LooksChunked(data)) continue;
        var mzbs = ChunkReader.Walk(data).Where(c => c.Type == 0x1c).ToList();
        if (mzbs.Count == 0) continue;
        dats++;
        if (mzbs.Count > 1) { multi++; Console.WriteLine($"multi  {f[(root.Length + 1)..]}  {mzbs.Count} MZB chunks: {string.Join(", ", mzbs.Select(c => c.Name))}"); }
        foreach (var c in mzbs)
        {
            var p = data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray();
            if (p.Length < 32) continue;
            DatCrypt.DecodeMzb(p, p.Length);
            long count = BitConverter.ToUInt32(p, 4) & 0xFFFFFF, end = BitConverter.ToUInt32(p, 0x14);
            string size = new[] { 100, 92, 84 }.Where(s => count * s + 32 == end).Select(s => s.ToString()).FirstOrDefault() ?? "none";
            sizes[size] = sizes.GetValueOrDefault(size) + 1;
            if (size != "100") Console.WriteLine($"size {size,-4} {f[(root.Length + 1)..]}  {c.Name}  count {count}  end 0x{end:x}  len 0x{p.Length:x}");
            if (size == "100")
                for (int i = 0, o = 32; i < count && o + 100 <= p.Length; i++, o += 100)
                {
                    string four = string.Join("/", Enumerable.Range(0, 4).Select(k => BitConverter.ToSingle(p, o + 0x34 + 4 * k).ToString("0.#")));
                    fours[four] = fours.GetValueOrDefault(four) + 1;
                    uint fl = BitConverter.ToUInt32(p, o + 0x44);
                    for (int bit = 0; bit < 32; bit++) if ((fl >> bit & 1) != 0) flagBits[bit] = flagBits.GetValueOrDefault(bit) + 1;
                    if ((fl & 0x01000000) != 0) transparentIds.Add(Encoding.ASCII.GetString(p, o, 16).Trim('\0', ' '));
                    instances++;
                }
        }
    }
    Console.WriteLine($"{instances} instances; floats 0x34..0x43 top: " + string.Join(", ", fours.OrderByDescending(kv => kv.Value).Take(8).Select(kv => $"{kv.Key} x{kv.Value}")));
    Console.WriteLine("flag bits at 0x44: " + string.Join(", ", flagBits.Select(kv => $"{kv.Key}:{kv.Value}")));
    Console.WriteLine($"ids with 0x01000000: {transparentIds.Count}, of them starting '_': {transparentIds.Count(i => i.StartsWith('_'))}; e.g. {string.Join(" ", transparentIds.Where(i => !i.StartsWith('_')).Take(12))}");
    Console.WriteLine($"{dats} zone DATs, {multi} with more than one MZB; record sizes: {string.Join(", ", sizes.Select(kv => $"{kv.Key} x{kv.Value}"))}");
    return 0;
}

int Mzb(string? file, string? chunkName)
{
    if (file is null || !File.Exists(file)) { Console.Error.WriteLine("usage: mzb <file.DAT> [chunk name]"); return 1; }
    var data = File.ReadAllBytes(file);
    var mzbChunk = ChunkReader.Walk(data).FirstOrDefault(c => c.Type == 0x1c && (chunkName is null || c.Name.Trim() == chunkName));
    if (mzbChunk.LengthBytes == 0) { Console.Error.WriteLine("no MZB (0x1c) chunk"); return 1; }
    var payload = data.AsSpan(mzbChunk.PayloadOffset, mzbChunk.PayloadLength).ToArray();
    var insts = MzbDecoder.Decode(payload); // decrypts payload in place
    // The MZB header may hold offsets to OTHER record arrays (terrain grid) beyond the
    // SMZBBlock100 object list. Dump the header + what follows the object list to find them.
    Console.WriteLine($"payload len  : {payload.Length:N0}");
    Console.WriteLine("header (decrypted, first 48 bytes as u32 LE):");
    for (int o = 0; o + 4 <= 48; o += 4)
        Console.WriteLine($"  +0x{o:x2} = {BitConverter.ToUInt32(payload, o),12}  (0x{BitConverter.ToUInt32(payload, o):x8})");
    int objEnd = 32 + insts.Count * 100;
    Console.WriteLine($"object list ends at 0x{objEnd:x} ({objEnd:N0}); {payload.Length - objEnd:N0} bytes remain after it");
    if (objEnd + 32 <= payload.Length)
    {
        Console.Write("  bytes after object list: ");
        for (int i = 0; i < 32; i++) Console.Write($"{payload[objEnd + i]:x2} ");
        Console.WriteLine();
    }

    Console.WriteLine($"MZB instances: {insts.Count}");
    Console.WriteLine($"unique ids   : {insts.Select(i => i.Id).Distinct().Count()}");
    // Outliers: extreme/degenerate transforms that could stretch one model across the view.
    float maxAbsScale = insts.Count == 0 ? 0 : insts.Max(i => Math.Max(Math.Abs(i.ScaleX), Math.Max(Math.Abs(i.ScaleY), Math.Abs(i.ScaleZ))));
    int nonFinite = insts.Count(i => !float.IsFinite(i.PosX+i.PosY+i.PosZ+i.RotX+i.RotY+i.RotZ+i.ScaleX+i.ScaleY+i.ScaleZ));
    int bigScale = insts.Count(i => Math.Abs(i.ScaleX) > 4 || Math.Abs(i.ScaleY) > 4 || Math.Abs(i.ScaleZ) > 4);
    int negScale = insts.Count(i => i.ScaleX * i.ScaleY * i.ScaleZ < 0);
    Console.WriteLine($"max |scale|  : {maxAbsScale:0.##}   non-finite xf: {nonFinite}   |scale|>4: {bigScale}   neg-scale (mirrored): {negScale}");

    // Which placements reference MMBs that produce NO renderable mesh (the potential holes)?
    var withMesh = new HashSet<string>();
    var zeroMesh = new HashSet<string>();
    foreach (var c in ChunkReader.Walk(data).Where(c => c.Type == 0x2e))
    {
        var m = MmbDecoder.Decode(data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray());
        if (m.Meshes.Count > 0) withMesh.Add(m.MmbId); else zeroMesh.Add(m.MmbId);
    }
    var unresolved = insts.Where(i => !withMesh.Contains(i.Id)).ToList();
    Console.WriteLine($"placements with NO renderable mesh: {unresolved.Count} ({unresolved.Select(i => i.Id).Distinct().Count()} distinct ids)");
    Console.WriteLine("  distinct zero-mesh ids referenced by placements:");
    foreach (var g in unresolved.GroupBy(i => i.Id).OrderByDescending(g => g.Count()))
        Console.WriteLine($"    '{g.Key}'  x{g.Count()}");
    if (insts.Count > 0)
    {
        Console.WriteLine($"pos AABB     : X[{insts.Min(i => i.PosX):0.#}..{insts.Max(i => i.PosX):0.#}] " +
                          $"Y[{insts.Min(i => i.PosY):0.#}..{insts.Max(i => i.PosY):0.#}] " +
                          $"Z[{insts.Min(i => i.PosZ):0.#}..{insts.Max(i => i.PosZ):0.#}]");
        Console.WriteLine("samples:");
        foreach (var i in insts.Take(6))
            Console.WriteLine($"  id='{i.Id}' pos=({i.PosX:0.#},{i.PosY:0.#},{i.PosZ:0.#}) " +
                              $"rot=({i.RotX:0.##},{i.RotY:0.##},{i.RotZ:0.##}) scale=({i.ScaleX:0.##},{i.ScaleY:0.##},{i.ScaleZ:0.##})");
    }
    return 0;
}

// ---- mode: bench ----------------------------------------------------------
// Time the full decode pipeline (read + chunk walk + all MMB + MZB) over N iterations,
// reporting the median. This is the "DAT bytes -> renderable geometry" cost; the Godot
// mesh/GPU build adds on top but the decode is the part that killed retail zoning.
int Bench(string? file, string? iters)
{
    if (file is null || !File.Exists(file)) { Console.Error.WriteLine("usage: bench <file.DAT> [iterations]"); return 1; }
    int n = int.TryParse(iters, out var x) ? x : 15;
    var times = new List<double>();
    int verts = 0, tris = 0, meshes = 0, insts = 0;
    var sw = new System.Diagnostics.Stopwatch();
    for (int it = 0; it < n; it++)
    {
        sw.Restart();
        var data = File.ReadAllBytes(file);
        var chunks = ChunkReader.Walk(data);
        int v = 0, t = 0, m = 0, ni = 0;
        foreach (var c in chunks.Where(c => c.Type == 0x2e))
        {
            var mmb = MmbDecoder.Decode(data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray());
            foreach (var md in mmb.Meshes) { m++; v += md.VertexCount; t += md.TriangleCount; }
        }
        var mzb = chunks.FirstOrDefault(c => c.Type == 0x1c);
        if (mzb.LengthBytes > 0) ni = MzbDecoder.Decode(data.AsSpan(mzb.PayloadOffset, mzb.PayloadLength).ToArray()).Count;
        sw.Stop();
        times.Add(sw.Elapsed.TotalMilliseconds);
        verts = v; tris = t; meshes = m; insts = ni;
    }
    times.Sort();
    Console.WriteLine($"decode benchmark: {Path.GetFileName(file)}  ({n} runs)");
    Console.WriteLine($"  meshes={meshes} verts={verts:N0} tris={tris:N0} placements={insts:N0}");
    Console.WriteLine($"  median={times[n / 2]:0.0} ms   min={times[0]:0.0} ms   max={times[^1]:0.0} ms");
    Console.WriteLine($"  (retail client zone-in is multiple SECONDS; this is the decode only)");
    return 0;
}

// ---- mode: coll -----------------------------------------------------------
// wjoints <skeleton.DAT> <part.DAT>: the skeleton's bone count (header and payload) and the joint indices a part's
// vertices name before any clamp, to see whether a weapon's joints fall past the bones we decode.
int WJoints(string? skelFile, string? partFile)
{
    if (skelFile is null || partFile is null) { Console.Error.WriteLine("usage: wjoints <skel.DAT> <part.DAT>"); return 1; }
    var sd = File.ReadAllBytes(skelFile);
    foreach (var c in ChunkReader.Walk(sd).Where(c => c.Type == 0x29))
    {
        var p = sd.AsSpan(c.PayloadOffset, c.PayloadLength);
        int hdrCount = BitConverter.ToUInt16(p.Slice(2, 2));
        int after = 4 + hdrCount * 30;
        Console.WriteLine($"skeleton 0x29 '{c.Name}': payload {p.Length} bytes, header bones {hdrCount}, bytes after bones {p.Length - after}");
        if (after + 4 <= p.Length)
        {
            int refs = BitConverter.ToUInt16(p.Slice(after, 2));
            Console.WriteLine($"  after the bones: u16 {refs} (Gordian: joint-reference count, 26-byte records after 2 pad)");
            for (int r = 120; r < refs && r < 128; r++)
            {
                int o = after + 4 + r * 26;
                if (o + 26 > p.Length) break;
                Console.WriteLine($"  ref {r}: joint {BitConverter.ToUInt16(p.Slice(o, 2))} offset ({BitConverter.ToSingle(p.Slice(o + 14, 4)):0.###}, {BitConverter.ToSingle(p.Slice(o + 18, 4)):0.###}, {BitConverter.ToSingle(p.Slice(o + 22, 4)):0.###})");
            }
        }
    }
    var pd = File.ReadAllBytes(partFile);
    foreach (var c in ChunkReader.Walk(pd).Where(c => c.Type == 0x2A))
    {
        var p = pd.AsSpan(c.PayloadOffset, c.PayloadLength);
        ushort type = BitConverter.ToUInt16(p.Slice(2, 2));
        bool indirect = (type & 0x80) != 0;
        int offBoneTbl = BitConverter.ToInt32(p.Slice(0x0C, 4)) * 2, suu = BitConverter.ToUInt16(p.Slice(0x10, 2));
        var tbl = new List<int>();
        for (int i = 0; i < suu && offBoneTbl + i * 2 + 2 <= p.Length; i++) tbl.Add(BitConverter.ToUInt16(p.Slice(offBoneTbl + i * 2, 2)));
        Console.WriteLine($"part 0x2A '{c.Name}': type 0x{type:x4} indirect={indirect} bone table [{string.Join(",", tbl)}]");
    }
    return 0;
}

// animbone <bone> <file.DAT...>: which 0x2b clips key a bone, and its first key's translation and scale.
int AnimBone(string[] a)
{
    if (a.Length < 2 || !int.TryParse(a[0], out int bone)) { Console.Error.WriteLine("usage: animbone <bone> <file.DAT...>"); return 1; }
    foreach (var f in a.Skip(1))
    {
        var data = File.ReadAllBytes(f);
        foreach (var c in ChunkReader.Walk(data).Where(c => c.Type == 0x2b))
        {
            var anim = ModelDecoder.DecodeAnimation(data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray());
            var tr = anim.Tracks.FirstOrDefault(t => t.Bone == bone);
            if (tr is null || tr.Keys.Length == 0) continue;
            var k = tr.Keys[0];
            Console.WriteLine($"{Path.GetFileName(f)} '{c.Name}': bone {bone} keyed, trans ({k.Trans.X:0.##},{k.Trans.Y:0.##},{k.Trans.Z:0.##}) scale ({k.Scale.X:0.##},{k.Scale.Y:0.##},{k.Scale.Z:0.##})");
        }
    }
    return 0;
}

// dmsg08 <dialog.DAT>: the first lines that name the player (code 08), as the event path renders them.
int Dmsg08(string? file)
{
    if (file is null || !File.Exists(file)) { Console.Error.WriteLine("usage: dmsg08 <dialog.DAT>"); return 1; }
    var t = DMsgDecoder.Decode(File.ReadAllBytes(file));
    if (t is null) { Console.WriteLine("not a dialog table"); return 1; }
    var names = new DMsgDecoder.Names("Zzthenenfen", "Pattsu-Yabittsu", false, false, Player: "Zzthenenfen", Speaker: "Pattsu-Yabittsu");
    int shown = 0;
    for (int i = 0; i < t.Count && shown < 5; i++)
    {
        string with = t.Text(i, null, names), without = t.Text(i);
        if (with != without && with.Contains("Zzthenenfen")) { Console.WriteLine($"#{i}: {without}\n  -> {with}"); shown++; }
    }
    return 0;
}

// windids <zone.DAT>: the MMB ids whose meshes carry wind offsets, and the placements nearest a point that do not.
int WindIds(string? file)
{
    if (file is null || !File.Exists(file)) { Console.Error.WriteLine("usage: windids <zone.DAT>"); return 1; }
    var data = File.ReadAllBytes(file);
    var sway = new SortedSet<string>(); var still = new SortedSet<string>();
    foreach (var c in ChunkReader.Walk(data).Where(c => c.Type == 0x2e))
    {
        var m = MmbDecoder.Decode(data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray());
        if (m.Meshes.Any(x => x.WindOffsets is not null)) sway.Add(m.MmbId); else still.Add(m.MmbId);
    }
    Console.WriteLine($"swaying ids ({sway.Count}): {string.Join(" ", sway)}");
    var mzb = ChunkReader.Walk(data).Where(c => c.Type == 0x1c).SelectMany(c => MzbDecoder.Decode(data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray()));
    var near = mzb.Where(i => !sway.Contains(i.Id)).OrderBy(i => Math.Abs(i.PosX - 84) + Math.Abs(i.PosZ + 69)).Take(12);
    Console.WriteLine("nearest still placements to (84,-69): " + string.Join(" ", near.Select(i => $"{i.Id}@({i.PosX:0},{i.PosZ:0})")));
    return 0;
}

// meshrank <zone.DAT>: placements whose mesh differs between the old lookup (last id wins, then first chunk name) and the
// ranked one (own name > name tail > chunk name; same as ZoneLoader).
int MeshRank(string? file)
{
    if (file is null || !File.Exists(file)) { Console.Error.WriteLine("usage: meshrank <zone.DAT>"); return 1; }
    var data = File.ReadAllBytes(file);
    var oldMap = new Dictionary<string, List<MeshData>>();
    var map = new Dictionary<string, List<MeshData>>(StringComparer.OrdinalIgnoreCase);
    var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    void Reg(string k, List<MeshData> m, int r)
    {
        if (string.IsNullOrWhiteSpace(k)) return;
        if (rank.TryGetValue(k, out int h) && (r < h || (r == h && (r == 0 || m.Sum(x => x.VertexCount) <= map[k].Sum(x => x.VertexCount))))) return;
        map[k] = m; rank[k] = r;
    }
    foreach (var c in ChunkReader.Walk(data).Where(c => c.Type == 0x2e))
    {
        var mmb = MmbDecoder.Decode(data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray());
        if (mmb.Meshes.Count == 0) continue;
        oldMap[mmb.MmbId] = mmb.Meshes; oldMap.TryAdd(c.Name.ToLowerInvariant(), mmb.Meshes);
        Reg(mmb.MmbId, mmb.Meshes, 2);
        if (mmb.MmbId.Trim().LastIndexOf(' ') is int sp and > 0) Reg(mmb.MmbId.Trim()[(sp + 1)..], mmb.Meshes, 1);
        Reg(c.Name, mmb.Meshes, 0);
    }
    var diff = new Dictionary<string, int>();
    int resolvedNew = 0, resolvedOld = 0;
    foreach (var i in ChunkReader.Walk(data).Where(c => c.Type == 0x1c).SelectMany(c => MzbDecoder.Decode(data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray())))
    {
        oldMap.TryGetValue(i.Id, out var o); map.TryGetValue(i.Id, out var n);
        if (o is not null) resolvedOld++; if (n is not null) resolvedNew++;
        if (!ReferenceEquals(o, n)) diff[i.Id] = diff.GetValueOrDefault(i.Id) + 1;
    }
    Console.WriteLine($"placements resolved old {resolvedOld}, new {resolvedNew}; differing ids: {string.Join(" ", diff.Select(kv => $"{kv.Key}x{kv.Value}"))}");
    return 0;
}

int Lifts(string? file)
{
    if (file is null || !File.Exists(file)) { Console.Error.WriteLine("usage: lifts <zone.DAT>"); return 1; }
    foreach (var b in ZoneLineBoxes.Decode(File.ReadAllBytes(file)))
        if (b.Name.StartsWith('@'))
            Console.WriteLine($"{b.Name} centre y {b.Y:0.###} floors {b.Floor0}/{b.Floor1} -> stops {(b.LiftStops is { } s ? $"{s.Floor0:0.####} / {s.Floor1:0.####}" : "none")}");
    return 0;
}

int Coll(string? file)
{
    if (file is null || !File.Exists(file)) { Console.Error.WriteLine("usage: coll <file.DAT>"); return 1; }
    var data = File.ReadAllBytes(file);
    var mzb = ChunkReader.Walk(data).FirstOrDefault(c => c.Type == 0x1c);
    if (mzb.LengthBytes == 0) { Console.Error.WriteLine("no MZB"); return 1; }
    // Header grid params (decrypt a copy) — the ×10 grid formula assumes bucketWidth==40.
    var hp = data.AsSpan(mzb.PayloadOffset, mzb.PayloadLength).ToArray();
    DatCrypt.DecodeMzb(hp, hp.Length);
    int collOff = (int)BitConverter.ToUInt32(hp, 0x08);
    Console.WriteLine($"gridWidth(0x0C)={hp[0x0C]} gridHeight(0x0D)={hp[0x0D]} bucketWidth(0x0E)={hp[0x0E]} bucketHeight(0x0F)={hp[0x0F]}");
    Console.WriteLine($"grid via ×10 = {hp[0x0C] * 10} x {hp[0x0D] * 10};  via (cells*bucket)>>2 = {(hp[0x0C] * hp[0x0E]) >> 2} x {(hp[0x0D] * hp[0x0F]) >> 2}");
    Console.WriteLine($"collisionMeshOffset=0x{collOff:x}  mesh_count={BitConverter.ToUInt32(hp, collOff):N0}  grid_offset=0x{BitConverter.ToUInt32(hp, collOff + 0x10):x}");

    var m = MzbCollisionDecoder.Decode(data.AsSpan(mzb.PayloadOffset, mzb.PayloadLength).ToArray());
    if (m is null) { Console.WriteLine("collision decode returned null"); return 0; }
    float mnx = float.MaxValue, mny = float.MaxValue, mnz = float.MaxValue, mxx = float.MinValue, mxy = float.MinValue, mxz = float.MinValue;
    for (int v = 0; v < m.VertexCount; v++)
    {
        float x = m.Positions[v * 3], y = m.Positions[v * 3 + 1], z = m.Positions[v * 3 + 2];
        if (x < mnx) mnx = x; if (y < mny) mny = y; if (z < mnz) mnz = z;
        if (x > mxx) mxx = x; if (y > mxy) mxy = y; if (z > mxz) mxz = z;
    }
    Console.WriteLine($"collision mesh: {m.VertexCount:N0} verts, {m.TriangleCount:N0} tris");
    Console.WriteLine($"world AABB: X[{mnx:0.#}..{mxx:0.#}] Y[{mny:0.#}..{mxy:0.#}] Z[{mnz:0.#}..{mxz:0.#}]");
    if (m.TriangleMaterial is { } mats)
    {
        string[] names = { "Object", "Path", "Grass", "Sand", "Snow", "Stone", "Metal", "Wood", "ShallowWater", "DeepWater", "10", "11", "12", "13", "14", "15" };
        var hist = new int[16];
        int walls = 0, cam = 0;
        foreach (var b in mats) { hist[b & 0x0F]++; if ((b & MeshData.WallBit) != 0) walls++; if ((b & MeshData.CameraTransparentBit) != 0) cam++; }
        Console.WriteLine("terrain: " + string.Join(", ", Enumerable.Range(0, 16).Where(i => hist[i] > 0).OrderByDescending(i => hist[i]).Select(i => $"{names[i]} {hist[i]:N0}")));
        Console.WriteLine($"walls {walls:N0}, camera-transparent {cam:N0}");
    }
    return 0;
}

// ---- mode: tex ------------------------------------------------------------
// Audit every IMG texture: format, size, and average luminance — to find black ones.
int Tex(string? file)
{
    if (file is null || !File.Exists(file)) { Console.Error.WriteLine("usage: tex <file.DAT>"); return 1; }
    var data = File.ReadAllBytes(file);
    int black = 0, total = 0;
    Console.WriteLine($"{"id",-18}{"fmt",-8}{"size",-12}{"avgLum",-8}avgA");
    foreach (var c in ChunkReader.Walk(data).Where(c => c.Type == 0x20))
    {
        var p = data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray();
        ImgTexture? t;
        try { t = ImgDecoder.Decode(p); } catch { continue; }
        if (t is null) continue;
        total++;
        // format tag
        string fmt;
        uint fourcc = p.Length >= 0x3D ? (uint)(p[0x39] | p[0x3A] << 8 | p[0x3B] << 16 | p[0x3C] << 24) : 0;
        if (fourcc == 0x44585431) fmt = "DXT1";
        else if (fourcc == 0x44585433) fmt = "DXT3";
        else fmt = (BitConverter.ToUInt32(p, 0x1D) == 0x200001 ? "direct32" : $"pal{BitConverter.ToUInt32(p, 0x35)}");
        long lum = 0, alpha = 0; int n = t.Width * t.Height;
        for (int i = 0; i < n; i++) { lum += t.Rgba[i * 4] + t.Rgba[i * 4 + 1] + t.Rgba[i * 4 + 2]; alpha += t.Rgba[i * 4 + 3]; }
        int avgLum = (int)(lum / (n * 3)); int avgA = (int)(alpha / n);
        if (avgLum < 12) black++;
        if (avgLum < 40 || total <= 8)
            Console.WriteLine($"{t.Id,-18}{fmt,-8}{t.Width + "x" + t.Height,-12}{avgLum,-8}{avgA}");
    }
    Console.WriteLine($"\n{total} textures, {black} near-black (avgLum<12)");
    return 0;
}

// ---- mode: dmsg -----------------------------------------------------------
// dmsg <fileId> <message> [root] — one message from a d_msg bank: its raw bytes and how it decodes
// with no arguments, so a control code the decoder skips can be seen.
int DMsg(string[] a)
{
    if (a.Length < 3 || !int.TryParse(a[1], out var fid) || !int.TryParse(a[2], out var msg))
    { Console.Error.WriteLine("usage: dmsg <fileId> <message> [root]"); return 1; }
    var dat = new DatArchive(a.ElementAtOrDefault(3) ?? "corpus");
    var t = DMsgDecoder.Decode(dat.ReadFileId(fid));
    if (t is null || msg >= t.Count) { Console.Error.WriteLine("no such message"); return 1; }
    int b = t.Offsets[msg], e = msg + 1 < t.Count ? t.Offsets[msg + 1] : t.Data.Length;
    Console.WriteLine($"raw  : {Convert.ToHexString(t.Data.AsSpan(b, e - b)).ToLowerInvariant()}");
    Console.WriteLine($"text : {t.Text(msg)}");
    return 0;
}

// dmsgtypes <fileId> [root] — every typed reference (01 05 <type> 82 <slot>) in a bank: how many
// messages use each type and one example, which is how the type numbers get their meanings.
int DMsgTypes(string[] a)
{
    if (a.Length < 2 || !int.TryParse(a[1], out var fid)) { Console.Error.WriteLine("usage: dmsgtypes <fileId> [root]"); return 1; }
    var dat = new DatArchive(a.ElementAtOrDefault(2) ?? "corpus");
    var t = DMsgDecoder.Decode(dat.ReadFileId(fid));
    if (t is null) return 1;
    var seen = new SortedDictionary<int, (int n, int msg)>();
    for (int m = 0; m < t.Count; m++)
    {
        int b = t.Offsets[m], e = m + 1 < t.Count ? t.Offsets[m + 1] + 4 : t.Data.Length;
        e = Math.Min(e, t.Data.Length);
        for (int i = b; i + 4 < e; i++)
            if (t.Data[i] == 0x01 && t.Data[i + 1] == 0x05)
            {
                int ty = t.Data[i + 2];
                seen[ty] = seen.TryGetValue(ty, out var v) ? (v.n + 1, v.msg) : (1, m);
            }
    }
    foreach (var (ty, v) in seen)
        Console.WriteLine($"type 0x{ty:x2}  {v.n,4} uses  e.g. #{v.msg}: {t.Text(v.msg)}");
    // VELLICHOR_DMSGTYPE=0x24 lists the first dozen entries using that type, to read the form it takes.
    if (Environment.GetEnvironmentVariable("VELLICHOR_DMSGTYPE") is { Length: > 0 } want)
    {
        int wt = Convert.ToInt32(want, 16), shown = 0;
        for (int m = 0; m < t.Count && shown < 12; m++)
        {
            int b = t.Offsets[m], e = Math.Min(m + 1 < t.Count ? t.Offsets[m + 1] + 4 : t.Data.Length, t.Data.Length);
            for (int i = b; i + 4 < e; i++)
                if (t.Data[i] == 0x01 && t.Data[i + 1] == 0x05 && t.Data[i + 2] == wt)
                { Console.WriteLine($"  #{m}: {t.Text(m).Replace('\n', ' ')}"); shown++; break; }
        }
    }
    return 0;
}

// dmsgfind <text> <fromId> <toId> [root] — which d_msg banks in a file-id range hold a phrase, and
// the entries that do. For finding where a kind of message lives (emotes, chat modes) by its words.
int DMsgFind(string[] a)
{
    if (a.Length < 4 || !int.TryParse(a[2], out var from) || !int.TryParse(a[3], out var to))
    { Console.Error.WriteLine("usage: dmsgfind <text> <fromId> <toId> [root]"); return 1; }
    var dat = new DatArchive(a.ElementAtOrDefault(4) ?? "corpus");
    int hits = 0;
    for (int fid = from; fid <= to; fid++)
    {
        byte[]? raw; try { raw = dat.ReadFileId(fid); } catch { continue; }
        if (raw is null || !DMsgDecoder.Looks(raw)) continue;
        var t = DMsgDecoder.Decode(raw);
        if (t is null) continue;
        for (int m = 0; m < t.Count && hits < 60; m++)
        {
            string txt = t.Text(m);
            if (txt.Contains(a[1], StringComparison.OrdinalIgnoreCase)) { Console.WriteLine($"{fid}#{m}: {txt.Replace('\n', '|')}"); hits++; }
        }
    }
    return hits > 0 ? 0 : 1;
}

// lines <zoneId> [root] — the trigger boxes in a zone's DAT (chunk 0x36): code, linked code, centre,
// turn and size. A zone line's code is the server's zoneline id.
int Lines(string[] a)
{
    if (a.Length < 2 || !int.TryParse(a[1], out var zone)) { Console.Error.WriteLine("usage: lines <zoneId> [root]"); return 1; }
    var dat = new DatArchive(a.ElementAtOrDefault(2) ?? "corpus");
    int fid = zone <= 255 ? 100 + zone : 83891 + (zone - 256);
    var boxes = ZoneLineBoxes.Decode(dat.ReadFileId(fid));
    foreach (var b in boxes)
        Console.WriteLine($"{b.Name} ({b.Code,10}) link {new ZoneLineBoxes.Box(b.Link, 0, 0, 0, 0, 0, 0, 0, 0).Name}  centre ({b.X:0.0}, {b.Y:0.0}, {b.Z:0.0})  turn {b.RotY:0.00}  size {b.SizeX:0.#} x {b.SizeY:0.#} x {b.SizeZ:0.#}");
    Console.WriteLine($"{boxes.Count} boxes");
    return 0;
}

// ---- mode: events ---------------------------------------------------------
// events <zone> [root] — every entity with an event program in the zone, and its event ids.
int Events(string[] a)
{
    if (a.Length < 2 || !int.TryParse(a[1], out var zone)) { Console.Error.WriteLine("usage: events <zoneId> [root]"); return 1; }
    var dat = new DatArchive(a.ElementAtOrDefault(2) ?? "corpus");
    var blocks = EventDat.Decode(dat.ReadFileId(EventDat.FileIdFor(zone)));
    foreach (var b in blocks)
        Console.WriteLine($"{b.EntityId,10}  code {b.Code.Length,6}  refs {b.References.Length,4}  ids {string.Join(",", b.Ids.Take(24))}{(b.Ids.Length > 24 ? ",..." : "")}");
    Console.WriteLine($"{blocks.Count} blocks");
    return 0;
}

// ---- mode: event ----------------------------------------------------------
// event <zone> <entity> <csid> [choice ...] — run one event through the VM, print every line and menu
// with its text from the zone's dialog bank. Menus take the listed choices in order (0 when they run out).
// Arguments go in VELLICHOR_EVARGS=a,b,c (the eight numbers 0x034 carries).
int RunEvent(string[] a)
{
    if (a.Length < 4 || !int.TryParse(a[1], out var zone) || !uint.TryParse(a[2], out var entity) || !int.TryParse(a[3], out var csid))
    { Console.Error.WriteLine("usage: event <zone> <entity> <csid> [choice ...]"); return 1; }
    var dat = new DatArchive("corpus");
    var blocks = EventDat.Decode(dat.ReadFileId(EventDat.FileIdFor(zone)));
    var block = blocks.FirstOrDefault(b => b.EntityId == entity);
    if (block is null) { Console.Error.WriteLine($"no block for entity {entity}"); return 1; }
    int entry = block.EntryFor(csid);
    if (entry < 0) { Console.Error.WriteLine($"entity {entity} has no event {csid}"); return 1; }
    var sizes = EventDat.OpSizes.Load("data/event-opcodes.json");
    var dialog = new ZoneDialog(dat);
    var evArgs = (Environment.GetEnvironmentVariable("VELLICHOR_EVARGS") ?? "")
        .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList();
    var vm = new EventVm(block, entry, sizes, new int[96], evArgs);
    if (Environment.GetEnvironmentVariable("VELLICHOR_EVTRACE") == "1") vm.Trace = (pc, op) => Console.WriteLine($"    {pc,5} {op:X2}  z0={vm.Result}");
    var choices = new Queue<int>(a.Skip(4).Select(int.Parse));
    string Text(int id, IReadOnlyList<int> args) => dialog.Text(zone, id, args) ?? $"<no text {id}>";
    Console.WriteLine($"entity {entity} event {csid} at {entry}");
    for (int turn = 0; turn < 200; turn++)
    {
        var stop = vm.Run();
        foreach (var l in vm.Lines)
            Console.WriteLine($"  [{l.MessageId}] {(l.Speaker is { } s ? s.ToString() : "-")}: {Text(l.MessageId, l.Args)}");
        if (vm.UpdateRequested) Console.WriteLine($"  (update to server: {vm.Result})");
        if (vm.TextToSend is { } tts) Console.WriteLine($"  (text to server: '{tts}')");
        switch (stop)
        {
            case EventVm.Stop.WaitAdvance: vm.Advance(); continue;
            case EventVm.Stop.WaitInput:
            {
                string typed = Environment.GetEnvironmentVariable("VELLICHOR_EVINPUT") ?? "0";
                Console.WriteLine($"  INPUT ({(vm.InputIsNumber ? $"number to {vm.InputMax}" : "text")}) -> '{typed}'");
                vm.GiveInput(typed);
                continue;
            }
            case EventVm.Stop.WaitServer: Console.WriteLine("  (waiting on the server's reply; replying with the same arguments)"); vm.ServerReplied(evArgs); continue;
            case EventVm.Stop.WaitChoice:
            {
                var m = vm.PendingMenu!.Value;
                int pick = choices.Count > 0 ? choices.Dequeue() : 0;
                Console.WriteLine($"  MENU [{m.MessageId}] cursor {m.Cursor} mask {m.Mask:X}: {Text(m.MessageId, m.Args)}  -> {pick}  args {string.Join(",", m.Args)}");
                vm.Choose(pick);
                continue;
            }
            case EventVm.Stop.Faulted: Console.WriteLine($"  FAULT {vm.Fault} (pc {vm.Pc})"); return 1;
            default: Console.WriteLine($"  END result {vm.Result} (pc {vm.Pc})"); return 0;
        }
    }
    return 0;
}

// evall <zone> ... — every event of every entity through the VM, choosing 0 at each menu, to count how
// many end cleanly and list the ones that fault or print a message id the bank does not have.
int EvAll(string[] a)
{
    var dat = new DatArchive("corpus");
    var sizes = EventDat.OpSizes.Load("data/event-opcodes.json");
    var dialog = new ZoneDialog(dat);
    var faults = new Dictionary<string, int>();
    // VELLICHOR_EVCOUNT=0x47 also counts, per zone, the events that execute that opcode.
    int countOp = Environment.GetEnvironmentVariable("VELLICHOR_EVCOUNT") is { Length: > 0 } co ? Convert.ToInt32(co, 16) : -1;
    foreach (var zs in a.Skip(1))
    {
        int zone = int.Parse(zs);
        int total = 0, ended = 0, lines = 0, missing = 0, menus = 0, faulted = 0, opEvents = 0;
        foreach (var b in EventDat.Decode(dat.ReadFileId(EventDat.FileIdFor(zone))))
            for (int i = 0; i < b.Ids.Length; i++)
            {
                if (b.Ids[i] == 0xFFFF) continue;
                total++;
                var vm = new EventVm(b, b.Offsets[i], sizes, new int[96]);
                // VELLICHOR_EVPOS=1 lists the events that read a position or facing (0x7F00-03, 0x7F80-83).
                if (Environment.GetEnvironmentVariable("VELLICHOR_EVPOS") == "1")
                {
                    uint entId = b.EntityId; int evId = b.Ids[i];
                    vm.GameValue = v => { if (v is >= 0x7F00 and <= 0x7F03 or >= 0x7F80 and <= 0x7F83) Console.WriteLine($"  reads 0x{v:X4}: zone {zone} entity {entId} event {evId}"); return 0; };
                }
                bool hit = false;
                if (countOp >= 0) vm.Trace = (_, op) => { if (op == countOp) hit = true; };
                for (int turn = 0; turn < 300; turn++)
                {
                    var stop = vm.Run();
                    foreach (var l in vm.Lines) { lines++; if (dialog.Text(zone, l.MessageId) is null) missing++; }
                    // VELLICHOR_EVSCHED=1 lists the schedulers events run on entities (opcode 0x2C).
                    if (Environment.GetEnvironmentVariable("VELLICHOR_EVSCHED") == "1")
                        foreach (var (c, t, n) in vm.Schedulers) Console.WriteLine($"  scheduler '{n}' on {c} (target {t}): zone {zone} entity {b.EntityId} event {b.Ids[i]}");
                    // VELLICHOR_EVLOOK=1 lists the turns to face someone (opcodes 0x1E, 0x4A, 0x79).
                    if (Environment.GetEnvironmentVariable("VELLICHOR_EVLOOK") == "1")
                        foreach (var (who, at) in vm.LookAts) Console.WriteLine($"  look {who} at {at}: zone {zone} entity {b.EntityId} event {b.Ids[i]}");
                    if (Environment.GetEnvironmentVariable("VELLICHOR_EVLOOK") == "1")
                        foreach (var (who, mo) in vm.IdleMotions) Console.WriteLine($"  rest {who} '{mo}': zone {zone} entity {b.EntityId} event {b.Ids[i]}");
                    if (Environment.GetEnvironmentVariable("VELLICHOR_EVLOOK") == "1")
                        foreach (var (ma, mb) in vm.MapOpens) Console.WriteLine($"  map {ma} {mb}: zone {zone} entity {b.EntityId} event {b.Ids[i]}");
                    if (Environment.GetEnvironmentVariable("VELLICHOR_EVLOOK") == "1")
                        foreach (var (slot, song) in vm.MusicSongs) Console.WriteLine($"  music slot {slot} = {song}: zone {zone} entity {b.EntityId} event {b.Ids[i]}");
                    if (vm.UpdatePosition is not null && Environment.GetEnvironmentVariable("VELLICHOR_EVXYZ") == "1") Console.WriteLine($"  sends a position: zone {zone} entity {b.EntityId} event {b.Ids[i]}");
                    if (stop == EventVm.Stop.WaitAdvance) { vm.Advance(); continue; }
                    if (stop == EventVm.Stop.WaitChoice) { menus++; vm.Choose(0); continue; }
                    if (stop == EventVm.Stop.WaitServer) { vm.ServerReplied(); continue; }
                    if (stop == EventVm.Stop.WaitInput)
                    {
                        if (Environment.GetEnvironmentVariable("VELLICHOR_EVINPUTS") == "1") Console.WriteLine($"  asks for {(vm.InputIsNumber ? "a number" : "text")}: zone {zone} entity {b.EntityId} event {b.Ids[i]}");
                        vm.GiveInput("0"); continue;
                    }
                    if (stop == EventVm.Stop.Ended) ended++;
                    else
                    {
                        faulted++;
                        string k = vm.Fault!.Split(" at ")[0];
                        faults[k] = faults.GetValueOrDefault(k) + 1;
                        if (faulted <= 3) Console.WriteLine($"  zone {zone} entity {b.EntityId} event {b.Ids[i]}: {vm.Fault}");
                    }
                    break;
                }
                if (hit && ++opEvents <= 12) Console.WriteLine($"    hit: entity {b.EntityId} event {b.Ids[i]}");
            }
        if (countOp >= 0 && opEvents > 0) Console.WriteLine($"  zone {zone}: {opEvents} events execute 0x{countOp:X2}");
        Console.WriteLine($"zone {zone}: {total} events, {ended} ended, {faulted} faulted, {lines} lines ({missing} without text), {menus} menus");
    }
    foreach (var (k, n) in faults.OrderByDescending(kv => kv.Value).Take(15)) Console.WriteLine($"  {n,5}  {k}");
    return 0;
}

// evdis <zone> <entity> [from] [to] — the entity's code as raw instructions, one per line.
int EvDis(string[] a)
{
    var dat = new DatArchive("corpus");
    var block = EventDat.Decode(dat.ReadFileId(EventDat.FileIdFor(int.Parse(a[1])))).First(b => b.EntityId == uint.Parse(a[2]));
    var sizes = EventDat.OpSizes.Load("data/event-opcodes.json");
    int pc = a.Length > 3 ? int.Parse(a[3]) : 0, to = a.Length > 4 ? int.Parse(a[4]) : block.Code.Length;
    Console.WriteLine($"refs: {string.Join(",", block.References)}");
    while (pc < to && pc < block.Code.Length)
    {
        int n = Math.Max(1, sizes.SizeAt(block.Code, pc));
        Console.WriteLine($"{pc,5}: {Convert.ToHexString(block.Code, pc, Math.Min(n, block.Code.Length - pc))}");
        pc += n;
    }
    return 0;
}

// ---- mode: teximg ---------------------------------------------------------
// teximg <file.DAT> [outDir] — every IMG chunk in one DAT written as a BMP, so a texture can be
// looked at without the client. Same writer as mapimg.
int TexImg(string[] a)
{
    if (a.Length < 2 || !File.Exists(a[1])) { Console.Error.WriteLine("usage: teximg <file.DAT> [outDir]"); return 1; }
    string outDir = a.ElementAtOrDefault(2) ?? "/tmp";
    var data = File.ReadAllBytes(a[1]);
    int n = 0;
    foreach (var c in ChunkReader.Walk(data).Where(c => c.Type == 0x20))
    {
        ImgTexture? t;
        try { t = ImgDecoder.Decode(data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray()); }
        catch { continue; }
        if (t is null) continue;
        string safe = string.Concat(t.Id.Trim().Select(ch => char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_'));
        string outPath = Path.Combine(outDir, $"{safe}.bmp");
        WriteBmp(outPath, t);
        Console.WriteLine($"  {t.Id.Trim()}  {t.Width}x{t.Height} -> {outPath}");
        n++;
    }
    Console.WriteLine($"{n} image(s) written");
    return n > 0 ? 0 : 1;
}

// ---- mode: mapimg ---------------------------------------------------------
// mapimg <zone> [outDir] [root] — write the game's own map art for a zone as BMPs, straight out
// of the DATs, using the index tools/map-images.py builds. Exists so the map pipeline can be
// proved without starting the client: if this writes a readable map of Windurst Woods, the index,
// the file lookup and the IMG decode are all right and only the on-screen placement is left.
int MapImg(string[] a)
{
    if (a.Length < 2 || !int.TryParse(a[1], out var zone))
    { Console.Error.WriteLine("usage: mapimg <zoneId> [outDir] [root]"); return 1; }
    string outDir = a.ElementAtOrDefault(2) ?? "/tmp";
    string root = a.ElementAtOrDefault(3) ?? "corpus";
    string indexPath = Path.Combine("data", "map-images.json");
    if (!File.Exists(indexPath)) { Console.Error.WriteLine($"no {indexPath}; run tools/map-images.py first"); return 1; }

    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(indexPath));
    if (!doc.RootElement.TryGetProperty(zone.ToString(), out var entries))
    { Console.Error.WriteLine($"zone {zone} has no map image in the index"); return 1; }

    int written = 0;
    foreach (var e in entries.EnumerateArray())
    {
        string rel = e.GetProperty("dat").GetString()!;
        string path = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path)) { Console.WriteLine($"  {rel}: not in this install"); continue; }
        var data = File.ReadAllBytes(path);
        foreach (var c in ChunkReader.Walk(data).Where(c => c.Type == 0x20))
        {
            ImgTexture? t;
            try { t = ImgDecoder.Decode(data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray()); }
            catch { continue; }
            if (t is null) continue;
            string name = e.GetProperty("image").GetString() ?? t.Id.Trim();
            // Several images share a name (all seven zone-less maps are m_000_00), so the file id goes in too.
            string fid = e.TryGetProperty("fileId", out var fe) && fe.ValueKind == System.Text.Json.JsonValueKind.Number ? $"_{fe.GetInt32()}" : "";
            string outPath = Path.Combine(outDir, $"{name}{fid}.bmp");
            WriteBmp(outPath, t);
            var corners = e.GetProperty("corners");
            Console.WriteLine($"  {name}  {t.Width}x{t.Height}  {rel}  corners {corners}  -> {outPath}");
            written++;
        }
    }
    Console.WriteLine($"{written} image(s) written");
    return written > 0 ? 0 : 1;
}

// A 32-bit BMP, bottom-up, because .NET has no image encoder on this platform and the point is to
// look at the pixels (`sips -s format png` converts it if a PNG is wanted).
void WriteBmp(string path, ImgTexture t)
{
    int w = t.Width, h = t.Height, stride = w * 4;
    using var fs = File.Create(path);
    using var bw = new BinaryWriter(fs);
    bw.Write((ushort)0x4D42);                 // "BM"
    bw.Write(14 + 40 + stride * h);
    bw.Write(0); bw.Write(14 + 40);
    bw.Write(40); bw.Write(w); bw.Write(h);
    bw.Write((ushort)1); bw.Write((ushort)32);
    bw.Write(0); bw.Write(stride * h);
    bw.Write(2835); bw.Write(2835); bw.Write(0); bw.Write(0);
    var row = new byte[stride];
    for (int y = h - 1; y >= 0; y--)          // BMP rows run bottom-up; ImgDecoder hands back top-down
    {
        for (int x = 0; x < w; x++)
        {
            int i = (y * w + x) * 4;
            row[x * 4 + 0] = t.Rgba[i + 2];   // B
            row[x * 4 + 1] = t.Rgba[i + 1];   // G
            row[x * 4 + 2] = t.Rgba[i + 0];   // R
            row[x * 4 + 3] = t.Rgba[i + 3];
        }
        bw.Write(row);
    }
}

// ---- mode: hex ------------------------------------------------------------
// hex <file> <typeHex> <which> [payloadBytes] — dump the payload head of the
// `which`-th chunk of a given type, as hex + ascii, to eyeball a raw structure.
int Hex(string[] a)
{
    if (a.Length < 4) { Console.Error.WriteLine("usage: hex <file> <typeHex> <which> [bytes]"); return 1; }
    string file = a[1];
    int wantType = Convert.ToInt32(a[2], 16);
    int which = int.Parse(a[3]);
    int nBytes = a.Length > 4 ? int.Parse(a[4]) : 96;
    int startOff = a.Length > 5 ? int.Parse(a[5]) : 0;
    if (!File.Exists(file)) { Console.Error.WriteLine("no such file"); return 1; }

    var data = File.ReadAllBytes(file);
    var chunks = ChunkReader.Walk(data);
    var matches = chunks.Where(c => c.Type == wantType).ToList();
    if (which >= matches.Count) { Console.Error.WriteLine($"only {matches.Count} chunks of type 0x{wantType:x2}"); return 1; }
    var ch = matches[which];
    Console.WriteLine($"chunk '{ch.Name}' type=0x{ch.Type:x2} len={ch.LengthBytes} payload@{ch.PayloadOffset} payloadLen={ch.PayloadLength} startOff={startOff}");
    int start = ch.PayloadOffset + startOff, count = Math.Min(nBytes, ch.PayloadLength - startOff);
    for (int row = 0; row < count; row += 16)
    {
        var hex = new System.Text.StringBuilder();
        var asc = new System.Text.StringBuilder();
        for (int i = 0; i < 16 && row + i < count; i++)
        {
            byte b = data[start + row + i];
            hex.Append($"{b:x2} ");
            asc.Append(b is >= 0x20 and < 0x7F ? (char)b : '.');
        }
        Console.WriteLine($"  +{row,-4:D4} {hex,-48} {asc}");
    }
    // Also interpret a few little-endian scalars at the front to help spot counts.
    Console.WriteLine($"  as LE: i16@+0={BitConverter.ToInt16(data, start)}  " +
                      $"i16@+16={BitConverter.ToInt16(data, start + 16)}  " +
                      $"i32@+16={BitConverter.ToInt32(data, start + 16)}  " +
                      $"f32@+20={BitConverter.ToSingle(data, start + 20):0.###}");
    return 0;
}

// ---- mode: anim -----------------------------------------------------------
// Decode a 0x2b skeletal animation chunk and report validation stats. `anim <file.DAT> [which]`.
// The strongest correctness signal is that EVERY baked rotation quaternion has |q| ~ 1.
int Anim(string? file, string? whichArg)
{
    if (file is null || !File.Exists(file)) { Console.Error.WriteLine("usage: anim <file.DAT> [which]"); return 1; }
    var data = File.ReadAllBytes(file);
    var anims = ChunkReader.Walk(data).Where(c => c.Type == 0x2b).ToList();
    if (anims.Count == 0) { Console.Error.WriteLine("no 0x2b animation chunk"); return 1; }

    int only = int.TryParse(whichArg, out var w) ? w : -1;
    for (int idx = 0; idx < anims.Count; idx++)
    {
        if (only >= 0 && idx != only) continue;
        var c = anims[idx];
        var payload = data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray();
        Vellichor.Dat.ModelDecoder.Animation anim;
        try { anim = Vellichor.Dat.ModelDecoder.DecodeAnimation(payload); }
        catch (Exception ex) { Console.WriteLine($"[{idx}] '{c.Name}' DECODE ERROR: {ex.GetType().Name}: {ex.Message}"); continue; }

        // Quaternion norm stats + per-bone keyframe / animated-channel counts.
        double minN = double.MaxValue, maxN = double.MinValue, sumN = 0; int nq = 0, badN = 0;
        int animatedTracks = 0, constTracks = 0;
        int minFr = int.MaxValue, maxFr = int.MinValue; bool monotonic = true;
        foreach (var tr in anim.Tracks)
        {
            bool anyMove = false;
            int prev = -1;
            foreach (var k in tr.Keys)
            {
                var q = k.Rot;
                double m = Math.Sqrt((double)q.X * q.X + (double)q.Y * q.Y + (double)q.Z * q.Z + (double)q.W * q.W);
                minN = Math.Min(minN, m); maxN = Math.Max(maxN, m); sumN += m; nq++;
                if (m < 0.98 || m > 1.02) badN++;
                if (k.Frame < minFr) minFr = k.Frame;
                if (k.Frame > maxFr) maxFr = k.Frame;
                if (k.Frame <= prev) monotonic = prev == -1 || k.Frame > prev ? monotonic : false;
                if (prev >= 0 && k.Frame <= prev) monotonic = false;
                prev = k.Frame;
            }
            // track is "animated" if any rotation varies across frames
            if (tr.Keys.Length > 1)
                for (int i = 1; i < tr.Keys.Length; i++)
                    if (tr.Keys[i].Rot != tr.Keys[0].Rot || tr.Keys[i].Trans != tr.Keys[0].Trans) { anyMove = true; break; }
            if (anyMove) animatedTracks++; else constTracks++;
        }

        Console.WriteLine($"[{idx}] '{c.Name}'  {anim.Diag}");
        Console.WriteLine($"      payloadLen={payload.Length}  tracks={anim.Tracks.Length}  animated={animatedTracks} const={constTracks}");
        Console.WriteLine($"      frameIdx range=[{minFr}..{maxFr}] (expect [0..{anim.NumFrames - 1}]) monotonic={monotonic}");
        Console.WriteLine($"      quat |q|: min={minN:0.0000} max={maxN:0.0000} mean={(nq == 0 ? 0 : sumN / nq):0.0000}  nonUnit={badN}/{nq}");

        // Sample a couple of animated bones at frame 0 and mid-frame.
        int shown = 0;
        foreach (var tr in anim.Tracks)
        {
            if (shown >= 3) break;
            bool moves = false;
            for (int i = 1; i < tr.Keys.Length; i++) if (tr.Keys[i].Rot != tr.Keys[0].Rot) { moves = true; break; }
            if (!moves) continue;
            var k0 = tr.Keys[0]; var km = tr.Keys[tr.Keys.Length / 2];
            Console.WriteLine($"        bone{tr.Bone} f0 rot=({k0.Rot.X:0.###},{k0.Rot.Y:0.###},{k0.Rot.Z:0.###},{k0.Rot.W:0.###}) t=({k0.Trans.X:0.##},{k0.Trans.Y:0.##},{k0.Trans.Z:0.##})");
            Console.WriteLine($"        bone{tr.Bone} f{tr.Keys.Length / 2} rot=({km.Rot.X:0.###},{km.Rot.Y:0.###},{km.Rot.Z:0.###},{km.Rot.W:0.###}) t=({km.Trans.X:0.##},{km.Trans.Y:0.##},{km.Trans.Z:0.##})");
            shown++;
        }
    }
    return 0;
}

// ---- mode: dump -----------------------------------------------------------
int Dump(string? file)
{
    if (file is null || !File.Exists(file)) { Console.Error.WriteLine("usage: dump <file.DAT>"); return 1; }
    var data = File.ReadAllBytes(file);
    var chunks = ChunkReader.Walk(data);
    Console.WriteLine($"{file}  ({data.Length} bytes)  chunked={ChunkReader.LooksChunked(data)}");
    Console.WriteLine($"{"#",-5}{"name",-8}{"type",-8}{"bytes",-10}offset");
    for (int i = 0; i < chunks.Count; i++)
    {
        var c = chunks[i];
        Console.WriteLine($"{i,-5}{c.Name,-8}0x{c.Type:x2}    {c.LengthBytes,-10}{c.Offset}");
    }
    return 0;
}

// ---- mode: catscan --------------------------------------------------------
// RAW file-id -> path resolver + category classifier. For every file id in
// [0,maxId), resolve via VTABLE/FTABLE, read the DAT, and classify by chunk
// types present:
//   MODEL   = has 0x29 (skeleton) AND 0x2a (mesh)  -> character/creature/PC-equip model
//   MMBONLY = has 0x2e (MMB) and NO 0x1c (MZB)      -> static object model
//   ZONE    = has 0x1c (MZB)                        -> placed zone geometry
// Emits contiguous file-id ranges per category, and reverse-resolves a set of
// known sample paths back to their file ids.  usage: catscan <corpusRoot> [maxId]
int CatScan(string[] a)
{
    string root = a.Length > 1 && Directory.Exists(a[1]) ? a[1]
        : Environment.GetEnvironmentVariable("VELLICHOR_DAT_ROOT") ?? DefaultRoot;
    if (!Directory.Exists(root)) { Console.Error.WriteLine($"!! root not found: {root}"); return 1; }
    int maxId = a.Length > 2 && int.TryParse(a[2], out var m) ? m : 120000;
    var dat = new DatArchive(root);
    Console.WriteLine($"catscan root={root} maxId={maxId} sets=[{string.Join(",", dat.LoadedSets)}]");

    // targets to reverse-resolve (ROM-relative, forward slashes)
    string[] targets = { "ROM9/2/8.DAT", "ROM9/0/70.DAT", "ROM9/1/0.DAT" };
    var found = new Dictionary<string, int>();

    // classification per id: 0 none,1 ENTITY(0x29+0x2a),5 MESH(0x2a no 0x29),
    //   2 MMB(0x2e no MZB),3 ZONE(0x1c),4 chunked-other
    var cls = new byte[maxId];
    int nEntity = 0, nMesh = 0, nMmb = 0, nZone = 0;
    // per-ROM-set tallies of each category (index by set 1..9)
    var setEntity = new int[20];
    var setMesh = new int[20];
    for (int id = 0; id < maxId; id++)
    {
        var p = dat.ResolveFileId(id);
        if (p is null || !File.Exists(p)) continue;
        // reverse map for targets
        string rel = p[(root.Length + 1)..].Replace('\\', '/');
        if (Array.IndexOf(targets, rel) >= 0) found[rel] = id;
        int set = int.Parse(rel.Split('/')[0].Substring(3) is "" ? "1" : rel.Split('/')[0].Substring(3));

        byte[] data;
        try { data = File.ReadAllBytes(p); } catch { continue; }
        var chunks = ChunkReader.Walk(data);
        if (chunks.Count == 0 || !ChunkReader.LooksChunked(data)) continue;
        var types = chunks.Select(c => c.Type).ToHashSet();
        if (types.Contains(0x29) && types.Contains(0x2a)) { cls[id] = 1; nEntity++; setEntity[set]++; }
        else if (types.Contains(0x2a)) { cls[id] = 5; nMesh++; setMesh[set]++; }
        else if (types.Contains(0x1c)) { cls[id] = 3; nZone++; }
        else if (types.Contains(0x2e)) { cls[id] = 2; nMmb++; }
        else cls[id] = 4;
    }
    Console.WriteLine($"totals: ENTITY(0x29+0x2a)={nEntity}  MESH(0x2a,no0x29)={nMesh}  MMB(0x2e,noMZB)={nMmb}  ZONE(0x1c)={nZone}\n");
    Console.WriteLine("per ROM-set: " + string.Join("  ", Enumerable.Range(1, 9)
        .Select(s => $"ROM{(s == 1 ? "" : s.ToString())}:ent={setEntity[s]},mesh={setMesh[s]}")));

    Console.WriteLine("\n== ENTITY file-id ranges (0x29+0x2a: race base / monster / NPC) ==");
    EmitRanges(cls, 1, dat, root, maxId);
    Console.WriteLine("\n== MESH file-id ranges (0x2a only: equipment / weapon / attachment) ==");
    EmitRanges(cls, 5, dat, root, maxId);
    Console.WriteLine("\n== ZONE file-id ranges ==");
    EmitRanges(cls, 3, dat, root, maxId);

    Console.WriteLine("\n== reverse-resolve of sample creature-model paths ==");
    foreach (var t in targets)
        Console.WriteLine(found.TryGetValue(t, out var fid)
            ? $"  {t,-16} -> fileId {fid}  (class={ClsName(cls[fid])})"
            : $"  {t,-16} -> NOT FOUND in [0,{maxId})");
    return 0;
}

void EmitRanges(byte[] cls, byte want, DatArchive dat, string root, int maxId)
{
    int runStart = -1, count = 0;
    for (int id = 0; id <= maxId; id++)
    {
        bool hit = id < maxId && cls[id] == want;
        if (hit && runStart < 0) runStart = id;
        else if (!hit && runStart >= 0)
        {
            int runEnd = id - 1;
            int n = runEnd - runStart + 1;
            string ps = RelOf(dat, root, runStart), pe = RelOf(dat, root, runEnd);
            Console.WriteLine($"  [{runStart}..{runEnd}]  n={n,-6} {ps} .. {pe}");
            runStart = -1; count += n;
        }
    }
}

string RelOf(DatArchive dat, string root, int id)
{
    var p = dat.ResolveFileId(id);
    return p is null ? "?" : p[(root.Length + 1)..].Replace('\\', '/');
}

string ClsName(byte c) => c switch { 1 => "ENTITY", 5 => "MESH", 2 => "MMB", 3 => "ZONE", 4 => "chunked-other", _ => "none" };

// sound <file.bgw|file.spw> [out.wav]: decode one music or effect file, print its shape and level, and
// optionally write it as a WAV to listen to.
static int Sound(string? path, string? wav)
{
    if (path is null || !File.Exists(path)) { Console.WriteLine("usage: sound <file> [out.wav]"); return 2; }
    var s = SoundDecoder.Decode(File.ReadAllBytes(path));
    if (s is null) { Console.WriteLine("FAIL: not a sound file this decoder reads"); return 1; }
    double sum = 0; int peak = 0;
    foreach (var v in s.Pcm) { sum += (double)v * v; peak = Math.Max(peak, Math.Abs((int)v)); }
    Console.WriteLine($"{Path.GetFileName(path)}: {s.Channels} ch, {s.Rate} Hz, {s.Frames} frames ({s.Frames / (double)s.Rate:0.0} s), " +
                      $"loop {s.LoopStart}, rms {Math.Sqrt(sum / s.Pcm.Length):0}, peak {peak}");
    if (wav is not null)
    {
        using var w = new BinaryWriter(File.Create(wav));
        int bytes = s.Pcm.Length * 2;
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1);
        w.Write((short)s.Channels); w.Write(s.Rate); w.Write(s.Rate * s.Channels * 2); w.Write((short)(s.Channels * 2));
        w.Write((short)16); w.Write("data"u8); w.Write(bytes);
        foreach (var v in s.Pcm) w.Write(v);
    }
    return 0;
}


// sndops <install> [romdir...]: which scheduler op names a sound. For every 0x07 scheduler in the DATs, count each
// op and how often one of its words (whole, or either u16 half) is the id of a .spw file in the install.
static int SndOps(string[] a)
{
    string root = a[1];
    var ids = new HashSet<uint>();
    foreach (var f in Directory.EnumerateFiles(root, "se*.spw", SearchOption.AllDirectories))
        if (uint.TryParse(Path.GetFileNameWithoutExtension(f)[2..], out var id)) ids.Add(id);
    Console.WriteLine($"{ids.Count} sound effect files");
    var total = new Dictionary<int, int>(); var hits = new Dictionary<(int op, int word, int part), int>();
    var examples = new Dictionary<int, List<string>>();
    var dirs = a.Length > 2 ? a[2..] : new[] { "ROM" };
    int files = 0;
    foreach (var d in dirs)
    foreach (var file in Directory.EnumerateFiles(Path.Combine(root, d), "*.DAT", SearchOption.AllDirectories))
    {
        byte[] dat; try { dat = File.ReadAllBytes(file); } catch { continue; }
        files++;
        foreach (var c in ChunkReader.Walk(dat))
        {
            if (c.Type != 0x07 || c.PayloadLength < 0x18 || c.PayloadOffset + c.PayloadLength > dat.Length) continue;
            var p = dat.AsSpan(c.PayloadOffset, c.PayloadLength);
            int o = (int)BitConverter.ToUInt32(p.Slice(0x14, 4)) - 16;
            for (int guard = 0; o >= 0 && o + 4 <= p.Length && guard < 256; guard++)
            {
                uint w = BitConverter.ToUInt32(p.Slice(o, 4));
                int op = (int)(w & 0xFF), words = (int)((w >> 8) & 0x1F);
                if (op == 0 || words == 0 || o + words * 4 > p.Length) break;
                total[op] = total.GetValueOrDefault(op) + 1;
                for (int k = 1; k < words; k++)
                {
                    uint v = BitConverter.ToUInt32(p.Slice(o + k * 4, 4));
                    void Hit(int part, uint val)
                    {
                        if (val < 1000 || !ids.Contains(val)) return;
                        hits[(op, k, part)] = hits.GetValueOrDefault((op, k, part)) + 1;
                        var ex = examples.TryGetValue(op, out var l) ? l : examples[op] = new();
                        if (ex.Count < 4) ex.Add($"{Path.GetRelativePath(root, file)}:{c.Name.TrimEnd()} w{k}.{part}={val}");
                    }
                    Hit(0, v); Hit(1, v & 0xFFFF); Hit(2, v >> 16);
                }
                o += words * 4;
            }
        }
    }
    Console.WriteLine($"{files} DATs");
    foreach (var ((op, word, part), n) in hits.OrderByDescending(kv => (double)kv.Value / total[kv.Key.op]).Take(25))
        Console.WriteLine($"op 0x{op:X2} word {word} part {part}: {n} of {total[op]} ({100.0 * n / total[op]:0}%)  e.g. {string.Join("; ", examples[op].Take(2))}");
    return 0;
}

// sndref <install> [romdir...]: which scheduler op names a type 0x3D ("SeSep") chunk of the same DAT by its 4-char id.
static int SndRef(string[] a)
{
    string root = a[1];
    var total = new Dictionary<int, int>(); var hits = new Dictionary<(int op, int word), int>();
    var examples = new Dictionary<(int, int), List<string>>();
    int files = 0, withSe = 0;
    foreach (var d in a.Length > 2 ? a[2..] : new[] { "ROM" })
    foreach (var file in Directory.EnumerateFiles(Path.Combine(root, d), "*.DAT", SearchOption.AllDirectories))
    {
        byte[] dat; try { dat = File.ReadAllBytes(file); } catch { continue; }
        files++;
        var chunks = ChunkReader.Walk(dat).ToList();
        var se = new HashSet<string>(chunks.Where(c => c.Type == 0x3D).Select(c => c.Name.TrimEnd('\0', ' ')));
        if (se.Count == 0) continue;
        withSe++;
        foreach (var c in chunks)
        {
            if (c.Type != 0x07 || c.PayloadLength < 0x18 || c.PayloadOffset + c.PayloadLength > dat.Length) continue;
            var p = dat.AsSpan(c.PayloadOffset, c.PayloadLength);
            int o = (int)BitConverter.ToUInt32(p.Slice(0x14, 4)) - 16;
            for (int guard = 0; o >= 0 && o + 4 <= p.Length && guard < 256; guard++)
            {
                uint w = BitConverter.ToUInt32(p.Slice(o, 4));
                int op = (int)(w & 0xFF), words = (int)((w >> 8) & 0x1F);
                if (op == 0 || words == 0 || o + words * 4 > p.Length) break;
                total[op] = total.GetValueOrDefault(op) + 1;
                for (int k = 1; k < words; k++)
                {
                    string id = Encoding.ASCII.GetString(p.Slice(o + k * 4, 4)).TrimEnd('\0', ' ');
                    if (!se.Contains(id)) continue;
                    hits[(op, k)] = hits.GetValueOrDefault((op, k)) + 1;
                    var ex = examples.TryGetValue((op, k), out var l) ? l : examples[(op, k)] = new();
                    if (ex.Count < 3) ex.Add($"{Path.GetRelativePath(root, file)}:{c.Name.TrimEnd()} '{id}' words={words}");
                }
                o += words * 4;
            }
        }
    }
    Console.WriteLine($"{files} DATs, {withSe} with 0x3D chunks");
    foreach (var ((op, k), n) in hits.OrderByDescending(kv => kv.Value).Take(15))
        Console.WriteLine($"op 0x{op:X2} word {k}: {n} (op seen {total[op]})  e.g. {string.Join("; ", examples[(op, k)])}");
    return 0;
}

// vmrun <name> <caster dat>[,<dat>...] [<target dat>[,<dat>...]] [var=value ...]: run scheduler <name> through the
// interpreter (ROM/0/0 is added to both actors as the common DAT) and print what plays on each side.
static int VmRun(string[] a)
{
    string root = "corpus";
    EffectData Load(string rel) => EffectDecoder.Decode(File.ReadAllBytes(Path.Combine(root, rel)), textures: false);
    var common = Load("ROM/0/0.DAT");
    var caster = a[2].Split(',').Select(Load).Append(common).ToList();
    var target = a.Length > 3 && !a[3].Contains('=') ? a[3].Split(',').Select(Load).Append(common).ToList() : new List<EffectData> { common };
    var vars = new Dictionary<int, int>();
    foreach (var kv in a.Skip(3).Where(x => x.Contains('=')))
    {
        var parts = kv.Split('=');
        vars[Convert.ToInt32(parts[0], 16)] = int.Parse(parts[1]);
    }
    if (a[1] == "main")
    {
        var e = Load(a[2]);
        foreach (var (g, st, d) in e.Timeline) Console.WriteLine($"main: gen {g} at {st * 60:0} for {d * 60:0} frames");
        foreach (var (id, st) in e.Sounds) Console.WriteLine($"main: sound se{id:D6} at {st * 60:0}");
        return 0;
    }
    if (SchedulerVm.Run(new SchedulerVm.Actor(caster), new SchedulerVm.Actor(target), a[1], vars) is not { } r) { Console.WriteLine("no such scheduler"); return 1; }
    foreach (var (side, e) in new[] { ("caster", r.Caster), ("target", r.Target) })
    {
        foreach (var (g, st, d) in e.Timeline) Console.WriteLine($"{side}: gen {g} at {st * 60:0} for {d * 60:0} frames");
        foreach (var (m, st) in e.Motions) Console.WriteLine($"{side}: motion {m} at {st * 60:0}");
        foreach (var (id, st) in e.Sounds) Console.WriteLine($"{side}: sound se{id:D6} at {st * 60:0}");
    }
    return 0;
}
