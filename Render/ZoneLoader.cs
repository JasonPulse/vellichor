using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Vellichor.Dat;

namespace Vellichor.Render;

/// <summary>
/// Loads a zone DAT into a Godot node tree: decode every MMB once into a shared ArrayMesh,
/// then instance each mesh at every MZB placement (position / rotation-radians / scale).
///
/// Coordinate note (to verify visually): FFXI is right-handed and widely documented as
/// Y-DOWN; Godot is Y-up. We flip Y once at the zone root (scale (1,-1,1)) and render
/// double-sided so the winding flip doesn't hide faces. Rotation euler order is the
/// working hypothesis (XYZ) from the source — expect to tune this against the render.
/// </summary>
public static class ZoneLoader
{
    public static Node3D Load(string datPath, out string report, out Aabb worldBounds)
    {
        var sw = Stopwatch.StartNew();
        var root = new Node3D { Name = "Zone" };
        // The Y-flip is baked into the meshes (ZoneRenderer), so the root is identity — no
        // negative-scale mirror in the scene graph.

        var data = System.IO.File.ReadAllBytes(datPath);
        double readMs = sw.Elapsed.TotalMilliseconds;
        var chunks = ChunkReader.Walk(data);
        // The file's first chunk is a header tag naming the zone (e.g. "f_ro" = field zone).
        string zoneCode = chunks.Count > 0 ? chunks[0].Name : "?";
        string zoneName = ZoneName(zoneCode);

        // Decode + build a shared ArrayMesh list per MMB id. Each mesh keeps its texture id
        // so the right material can be bound per surface.
        // Raw (FFXI-local) mesh data per id; instances are baked to world space on the CPU below.
        var meshesById = new Dictionary<string, List<MeshData>>();
        int models = 0;
        foreach (var c in chunks)
        {
            if (c.Type != 0x2e) continue;
            var payload = data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray();
            var mmb = MmbDecoder.Decode(payload);
            if (mmb.Meshes.Count == 0) continue;
            meshesById[mmb.MmbId] = mmb.Meshes;
            models += mmb.Meshes.Count;
        }
        double decodeMs = sw.Elapsed.TotalMilliseconds - readMs;

        bool unlit = System.Environment.GetEnvironmentVariable("VELLICHOR_UNLIT") != null;

        // Decode IMG (0x20) textures and build one material per texture id. Also pick the
        // biggest bright texture as a grass proxy for the collision-ground fill.
        var texMat = new Dictionary<string, StandardMaterial3D>();
        Texture2D? grassTex = null;
        long grassScore = 0;
        int texChunks = 0, texThrew = 0, texNull = 0, texDupe = 0;
        foreach (var c in chunks)
        {
            if (c.Type != 0x20) continue;
            texChunks++;
            ImgTexture? img;
            try { img = ImgDecoder.Decode(data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray()); }
            catch { texThrew++; continue; } // a malformed texture must never crash the whole zone load
            if (img is null) { texNull++; continue; }
            if (texMat.ContainsKey(img.Id)) { texDupe++; continue; }
            var gimg = Image.CreateFromData(img.Width, img.Height, false, Image.Format.Rgba8, img.Rgba);
            gimg.GenerateMipmaps(); // low-res FFXI textures alias badly without mips
            var itex = ImageTexture.CreateFromImage(gimg);
            // grass proxy: prefer the largest green-dominant, mid-bright texture.
            // Also count transparent texels to decide alpha-cutout (foliage/fences) vs opaque.
            long sr = 0, sg = 0, sb = 0; int n = img.Width * img.Height;
            int clear = 0, edge = 0;   // fully-transparent texels, and partial-alpha "edge" texels
            for (int i = 0; i < n; i++)
            {
                sr += img.Rgba[i * 4]; sg += img.Rgba[i * 4 + 1]; sb += img.Rgba[i * 4 + 2];
                byte a = img.Rgba[i * 4 + 3];
                if (a < 24) clear++; else if (a < 232) edge++;
            }
            double avgLum = (sr + sg + sb) / (double)(n * 3);
            if (n > 0 && avgLum is > 50 and < 210 && sg > sr * 1.05 && sg > sb * 1.05)
            {
                long score = (long)img.Width * img.Height;
                if (score > grassScore) { grassScore = score; grassTex = itex; }
            }
            // Foliage / fence / decal cutout: a texture with a MEANINGFUL block of fully-transparent texels
            // (>18%) but few partial-alpha texels is a hole-punch sprite (palm fronds, grates), not ground.
            // Ground DXT3 alpha is near-opaque (tiny clear fraction) so it stays opaque and doesn't speckle.
            double clearFrac = n > 0 ? clear / (double)n : 0;
            double edgeFrac = n > 0 ? edge / (double)n : 0;
            // Require a LARGE clear fraction (real sprites — fronds/grates — are mostly empty) so bimodal
            // ground (which has a small clear fraction) never qualifies and the terrain doesn't speckle.
            bool cutout = clearFrac > 0.40 && edgeFrac < 0.30;
            texMat[img.Id] = new StandardMaterial3D
            {
                AlbedoTexture = itex,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
                ShadingMode = unlit ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel,
                // Alpha-scissor only classified cutout textures; ground stays opaque (avoids the speckle).
                Transparency = cutout ? BaseMaterial3D.TransparencyEnum.AlphaScissor : BaseMaterial3D.TransparencyEnum.Disabled,
                AlphaScissorThreshold = cutout ? 0.5f : 0f,
            };
        }

        // Fallback material for meshes with no matching texture.
        var mat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.72f, 0.73f, 0.70f),
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        if (unlit) mat.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
        // Count how often a mesh falls back to the flat grey. That fallback IS the grey wash seen in game,
        // so the number says whether the zone is missing textures or merely missing a few ids.
        int fellBack = 0; int untexturedVerts = 0; int totalVerts = 0;
        var missedIds = new HashSet<string>();
        StandardMaterial3D MatFor(string? tex)
        {
            if (tex != null && texMat.TryGetValue(tex, out var m)) return m;
            fellBack++;
            if (tex != null) missedIds.Add(tex);
            return mat;
        }

        // Bake every instance to world space on the CPU: apply teschnei's exact transform
        // translate·rotate(euler XYZ)·scale in FFXI coords (REAL scale — no conjugation, no
        // abs, so heights are exactly right and negative-scale tiles contour correctly), then
        // ONE Y-flip to Godot. Accumulate per texture; normals are computed from the final
        // geometry so lighting is always correct regardless of any per-instance reflection.
        var acc = new Dictionary<string?, (List<float> pos, List<float> uv, List<int> idx)>();
        (List<float> pos, List<float> uv, List<int> idx) AccFor(string? t)
        {
            if (!acc.TryGetValue(t, out var a)) { a = (new(), new(), new()); acc[t] = a; }
            return a;
        }

        int placed = 0, missing = 0;
        Vector3 min = new(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 max = new(float.MinValue, float.MinValue, float.MinValue);
        var mzb = chunks.FirstOrDefault(c => c.Type == 0x1c);
        if (mzb.LengthBytes > 0)
        {
            var payload = data.AsSpan(mzb.PayloadOffset, mzb.PayloadLength).ToArray();
            foreach (var inst in MzbDecoder.Decode(payload))
            {
                if (!meshesById.TryGetValue(inst.Id, out var meshList)) { missing++; continue; }
                // teschnei: model = translate · rotate · scale, i.e. scale is applied to the
                // vertex FIRST (local). Godot's Basis.Scaled() scales in GLOBAL space (S·R),
                // which misplaces non-uniform/negative-scale tiles — that was the sink/raise
                // bug. Build R·S explicitly instead.
                var rot = Basis.FromEuler(new Vector3(inst.RotX, inst.RotY, inst.RotZ), EulerOrder.Xyz);
                var fbasis = rot * Basis.Identity.Scaled(new Vector3(inst.ScaleX, inst.ScaleY, inst.ScaleZ));
                var xform = new Transform3D(fbasis, new Vector3(inst.PosX, inst.PosY, inst.PosZ));
                // net world = flipXY(det +1) · fbasis. FFXI is LEFT-handed; we negate BOTH X (un-mirror
                // vs retail) and Y (Y-down -> Godot Y-up). Two flips preserve winding parity, so reverse
                // when fbasis itself is a reflection, keeping baked triangles consistent for normals.
                bool reverse = fbasis.Determinant() < 0;
                foreach (var md in meshList)
                {
                    var a = AccFor(md.TextureId);
                    int baseIdx = a.pos.Count / 3;
                    for (int v = 0; v < md.VertexCount; v++)
                    {
                        var wf = xform * new Vector3(md.Positions[v * 3], md.Positions[v * 3 + 1], md.Positions[v * 3 + 2]);
                        float wx = -wf.X, wy = -wf.Y, wz = wf.Z; // negate X (un-mirror) + Y (up)
                        a.pos.Add(wx); a.pos.Add(wy); a.pos.Add(wz);
                        a.uv.Add(md.Uvs is { Length: > 0 } ? md.Uvs[v * 2] : 0);
                        a.uv.Add(md.Uvs is { Length: > 0 } ? md.Uvs[v * 2 + 1] : 0);
                        if (wx < min.X) min.X = wx; if (wy < min.Y) min.Y = wy; if (wz < min.Z) min.Z = wz;
                        if (wx > max.X) max.X = wx; if (wy > max.Y) max.Y = wy; if (wz > max.Z) max.Z = wz;
                    }
                    var s = md.Indices;
                    for (int t = 0; t + 2 < s.Length; t += 3)
                    {
                        a.idx.Add(baseIdx + s[t]);
                        a.idx.Add(baseIdx + s[t + (reverse ? 2 : 1)]);
                        a.idx.Add(baseIdx + s[t + (reverse ? 1 : 2)]);
                    }
                }
                placed++;
            }
        }

        // One mesh per texture with normals computed from the baked world geometry.
        foreach (var (tex, a) in acc)
        {
            if (a.pos.Count == 0) continue;
            totalVerts += a.pos.Count / 3;
            var md = new MeshData
            {
                Positions = a.pos.ToArray(),
                Normals = SmoothNormals(a.pos, a.idx),
                Uvs = a.uv.ToArray(),
                Indices = a.idx.ToArray(),
            };
            var chosen = MatFor(tex);
            // The untextured bucket is ONE surface holding every mesh with no texture id, so the surface
            // count alone hides how much of the zone it covers. Record its size.
            if (ReferenceEquals(chosen, mat)) untexturedVerts += a.pos.Count / 3;
            root.AddChild(new MeshInstance3D { Mesh = ZoneRenderer.BuildRawMesh(md), MaterialOverride = chosen });
        }
        // Collision-mesh ground fill: the continuous walkable surface, rendered untextured
        // just below the visual tiles so textures win where they exist and this fills the
        // gaps/paths (no more see-through holes). Already world-space + Y-flipped in the decoder.
        int collVerts = 0; string fillBounds = "fill none";
        // ALWAYS build the collision-ground fill. It is not a debug aid: the visual MMB tiles have gaps
        // between them by design, and this continuous walkable surface is what closes them. Gated behind
        // an opt-in env var it defaulted OFF, so every zone rendered with see-through holes showing the
        // flat grey background through the floor. Measured in Windurst Woods: 80,458 ground verts that
        // simply were not there, while the textured geometry was complete (235,385 verts, 0.0% untextured),
        // which is why chasing missing textures and missing meshes both came up empty.
        // OPT-IN, and it must stay that way. This is a diagnostic overlay, not terrain. Turning it on by
        // default was measured covering 60% of the frame in Tahrongi Canyon while the holes it supposedly
        // closes measure 0.11% with it off and 0.11% with it on. It closes nothing and buries the real
        // ground under large flat blotches of one colour.
        bool fillEnabled = System.Environment.GetEnvironmentVariable("VELLICHOR_FILL") != null;
        if (mzb.LengthBytes > 0 && fillEnabled)
        {
            var coll = MzbCollisionDecoder.Decode(data.AsSpan(mzb.PayloadOffset, mzb.PayloadLength).ToArray());
            if (coll is { VertexCount: > 0 })
            {
                collVerts = coll.VertexCount;
                // Prove the fill lands on the terrain instead of mirrored away from it: its X/Z extent has
                // to overlap the visual geometry's. A mirrored mesh shows up here as an X range that is the
                // negation of the tiles' range, which is exactly the bug that made it close no holes.
                float cx0 = float.MaxValue, cx1 = float.MinValue, cz0 = float.MaxValue, cz1 = float.MinValue;
                for (int i = 0; i + 2 < coll.Positions.Length; i += 3)
                {
                    if (coll.Positions[i] < cx0) cx0 = coll.Positions[i];
                    if (coll.Positions[i] > cx1) cx1 = coll.Positions[i];
                    if (coll.Positions[i + 2] < cz0) cz0 = coll.Positions[i + 2];
                    if (coll.Positions[i + 2] > cz1) cz1 = coll.Positions[i + 2];
                }
                fillBounds = $"fill X[{cx0:0},{cx1:0}] Z[{cz0:0},{cz1:0}] vs tiles X[{min.X:0},{max.X:0}] Z[{min.Z:0},{max.Z:0}]";
                var groundMat = new StandardMaterial3D
                {
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                    ShadingMode = unlit ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel,
                };
                if (grassTex is not null)
                {
                    // Triplanar grass so the fill reads as ground following the curved
                    // walkable surface, not a flat coloured patch that pokes up.
                    groundMat.AlbedoTexture = grassTex;
                    groundMat.Uv1Triplanar = true;
                    groundMat.Uv1Scale = new Vector3(0.03f, 0.03f, 0.03f);
                }
                else groundMat.AlbedoColor = new Color(0.42f, 0.44f, 0.34f);

                root.AddChild(new MeshInstance3D
                {
                    Mesh = ZoneRenderer.BuildRawMesh(coll),
                    MaterialOverride = groundMat,
                    Position = new Vector3(0, -0.3f, 0),            // just under the visual tiles
                });
            }
        }

        sw.Stop();

        worldBounds = placed > 0 ? new Aabb(min, max - min) : new Aabb(Vector3.Zero, Vector3.One);

        report = $"{zoneName} [{zoneCode}] loaded in {sw.Elapsed.TotalMilliseconds:0} ms " +
                 $"(read {readMs:0}, decode {decodeMs:0}) — {meshesById.Count} MMB ids / {models} meshes, " +
                 $"{texMat.Count} textures, {placed} instances placed, {missing} unresolved, " +
                 $"{(fillEnabled ? $"{collVerts:N0} collision-ground verts." : "collision fill off (VELLICHOR_FILL).")}" +
                 $" | tex chunks={texChunks} decoded={texMat.Count} threw={texThrew} null={texNull} dupe={texDupe}" +
                 $" | {fillBounds}" +
                 $" | UNTEXTURED surfaces={fellBack} verts={untexturedVerts:N0}/{totalVerts:N0}" +
                 $" ({(totalVerts > 0 ? untexturedVerts * 100.0 / totalVerts : 0):0.0}% of the zone) ids={missedIds.Count}" +
                 (missedIds.Count > 0 ? $" e.g. {string.Join(",", System.Linq.Enumerable.Take(missedIds, 6))}" : "");
        return root;
    }

    /// <summary>
    /// Friendly zone name from its 4-char code. Provisional stub — replace with the full
    /// zone-id↔file↔name table when zone selection lands. Falls back to the raw code.
    /// </summary>
    private static string ZoneName(string code) => code switch
    {
        "f_ro" => "Ronfaure",
        _ => code,
    };

    /// <summary>Smooth per-vertex normals from positions + triangle-list indices.</summary>
    private static float[] SmoothNormals(System.Collections.Generic.List<float> pos, System.Collections.Generic.List<int> idx)
    {
        var nrm = new float[pos.Count];
        for (int t = 0; t + 2 < idx.Count; t += 3)
        {
            int a = idx[t], b = idx[t + 1], c = idx[t + 2];
            float ax = pos[a * 3], ay = pos[a * 3 + 1], az = pos[a * 3 + 2];
            float ux = pos[b * 3] - ax, uy = pos[b * 3 + 1] - ay, uz = pos[b * 3 + 2] - az;
            float vx = pos[c * 3] - ax, vy = pos[c * 3 + 1] - ay, vz = pos[c * 3 + 2] - az;
            float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            foreach (int i in stackalloc[] { a, b, c }) { nrm[i * 3] += nx; nrm[i * 3 + 1] += ny; nrm[i * 3 + 2] += nz; }
        }
        for (int v = 0; v < pos.Count / 3; v++)
        {
            float nx = nrm[v * 3], ny = nrm[v * 3 + 1], nz = nrm[v * 3 + 2];
            float len = (float)System.Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len > 1e-6f) { nrm[v * 3] = nx / len; nrm[v * 3 + 1] = ny / len; nrm[v * 3 + 2] = nz / len; }
        }
        return nrm;
    }
}
