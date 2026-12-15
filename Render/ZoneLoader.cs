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
    /// The invisible node holding the zone's collision mesh, which physics is built from.
    public const string CollisionNodeName = "MzbCollision";

    /// A zone surface's material: texture times baked vertex colour, alpha off, a test, or a blend by the MMB's
    /// flags.
    /// The wind sway every swaying zone mesh shares (GordianXI ZoneWind, MIT, fitted to retail video of the Valkurm palms):
    /// a 5.15 s gust cycle, four harmonics, leaning 0.54 of the authored offset at most, each placement at its own phase.
    private const string WindFunction = @"
float zone_wind(float phase) {
    float a = 6.28318530718 * phase;
    float f = 0.5811
        + (-0.3292) * cos(a) + (0.0804) * sin(a)
        + (-0.2476) * cos(2.0 * a) + (-0.049) * sin(2.0 * a)
        + (0.0147) * cos(3.0 * a) + (0.0719) * sin(3.0 * a)
        + (-0.0191) * cos(4.0 * a) + (-0.0495) * sin(4.0 * a);
    return 0.54 * clamp(f, 0.0, 1.0);
}";

    /// A placement's point in the wind cycle, 0 to 1: a hash of its position to the hundredth of a yalm (GordianXI
    /// ZoneWind.PlacementPhase; provisional there too, since which tree gets which phase in retail is not known).
    public static float WindPhase(float x, float y, float z)
    {
        unchecked
        {
            uint h = 2166136261u;
            foreach (float v in new[] { x, y, z })
            {
                h = (h ^ (uint)(int)System.MathF.Round(v * 100f)) * 16777619u;
                h ^= h >> 15;
            }
            h *= 0x2C1B3C6Du;
            h ^= h >> 12;
            return (h >> 8) / 16777216f;
        }
    }

    private static readonly Dictionary<(int blend, bool unlit, bool doubleSided), Shader> WindShaders = new();
    /// Diagnosis hook: VELLICHOR_WIND=<scale> multiplies the sway (10 makes it obvious in a still); 0 draws swaying
    /// meshes with the plain surface material, for A/B renders.
    private static readonly float WindScale = float.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_WIND"),
        System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ws) ? ws : 1f;
    private static readonly bool WindOn = WindScale != 0f;

    /// The surface material for a swaying mesh: what SurfaceMaterial draws (texture x baked vertex colour in sRGB x the
    /// sky's tint, the same alpha test or blend and culling), plus the sway: VERTEX += CUSTOM0.xyz x the wind factor at
    /// the placement's phase (CUSTOM0.w). The sky sets "albedo_color" as it sets AlbedoColor on the others.
    public static ShaderMaterial WindMaterial(Texture2D tex, bool alpha, int mult, bool unlit, bool doubleSided, bool lights = false)
    {
        bool blendMode = alpha && (mult & 8) != 0;
        int blend = !alpha ? 0 : blendMode ? 2 : 1;
        if (unlit) return RetailMaterial(tex, blend, mult, doubleSided, true, lights);
        if (!WindShaders.TryGetValue((blend, unlit, doubleSided), out var shader))
        {
            var modes = new List<string> { doubleSided ? "cull_disabled" : "cull_back" };
            if (unlit) modes.Add("unshaded");
            if (blend == 2) modes.Add("depth_prepass_alpha");
            string code = "shader_type spatial;\nrender_mode " + string.Join(", ", modes) + ";\n"
                + "uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;\n"
                + "uniform vec4 albedo_color : source_color = vec4(1.0);\n"
                + "uniform float alpha_scissor = 0.5;\n"
                + "uniform float wind_scale = 1.0;\n"
                + WindFunction + "\n"
                + "float to_linear(float c) { return c < 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4); }\n"
                + "void vertex() { VERTEX += CUSTOM0.xyz * wind_scale * zone_wind(fract(TIME / 5.15 + CUSTOM0.w)); }\n"
                + "void fragment() {\n"
                + "    vec4 t = texture(albedo_tex, UV);\n"
                + "    vec3 vc = vec3(to_linear(COLOR.r), to_linear(COLOR.g), to_linear(COLOR.b));\n"
                + "    ALBEDO = t.rgb * vc * albedo_color.rgb;\n"
                + (blend == 0 ? "" : "    ALPHA = t.a * albedo_color.a;\n")
                + (blend == 1 ? "    ALPHA_SCISSOR_THRESHOLD = alpha_scissor;\n" : "")
                + "}\n";
            WindShaders[(blend, unlit, doubleSided)] = shader = new Shader { Code = code };
        }
        var m = new ShaderMaterial { Shader = shader };
        m.SetShaderParameter("albedo_tex", tex);
        m.SetShaderParameter("alpha_scissor", blend == 1 ? 0.1f / mult : 0.5f);
        m.SetShaderParameter("wind_scale", WindScale);
        return m;
    }

    /// How a single-sided zone submesh culls. Our triangles reach Godot with the game's winding preserved through two
    /// axis flips, so the game's front face is Godot's front face.
    public const BaseMaterial3D.CullModeEnum SingleSidedCull = BaseMaterial3D.CullModeEnum.Back;

    /// The retail look's zone surface: lit per vertex from the zone's own light table (XiLighting).
    private static ShaderMaterial RetailMaterial(Texture2D tex, int blend, int mult, bool doubleSided, bool wind, bool lights)
    {
        var m = new ShaderMaterial { Shader = XiLighting.TerrainShader(blend, doubleSided, wind, lights, WindFunction) };
        m.SetShaderParameter("albedo_tex", tex);
        m.SetShaderParameter("alpha_scissor", blend == 1 ? 0.1f / mult : 0.5f);
        if (wind) m.SetShaderParameter("wind_scale", WindScale);
        return m;
    }

    /// How much the baked vertex colour is scaled when it is stored. The retail shader does the game's modulate-2x
    /// itself, after lighting, so it takes the colour as stored; Godot's own materials take it at twice its value
    /// (0x80 is 1.0), as the game applies it.
    public static float VertexColorScale(bool unlit) => unlit ? 1f : 2f;

    /// lights: the mesh carries point-light slots in CUSTOM1 (zone batches and moving parts; not ships).
    public static Material SurfaceMaterial(Texture2D tex, bool alpha, int mult, bool unlit, bool doubleSided = true, bool lights = false)
    {
        bool blend = alpha && (mult & 8) != 0;
        if (unlit) return RetailMaterial(tex, !alpha ? 0 : blend ? 2 : 1, mult, doubleSided, false, lights);
        return new StandardMaterial3D
        {
            AlbedoTexture = tex,
            // The vertex colour is the zone's baked lighting and shadow (MmbDecoder), in sRGB.
            VertexColorUseAsAlbedo = true,
            VertexColorIsSrgb = true,
            CullMode = doubleSided ? BaseMaterial3D.CullModeEnum.Disabled : SingleSidedCull,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
            ShadingMode = unlit ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel,
            // Alpha test keeps what passes 0.1 after the multiplier; a blend still writes depth for
            // its solid texels (depth pre-pass) so overlapping blended tiles do not sort badly.
            Transparency = !alpha ? BaseMaterial3D.TransparencyEnum.Disabled
                         : blend ? BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass
                         : BaseMaterial3D.TransparencyEnum.AlphaScissor,
            AlphaScissorThreshold = alpha && !blend ? 0.1f / mult : 0.5f,
        };
    }
    /// Meta on the zone root: its surface materials (StandardMaterial3D), which the sky tints by the hour.
    public const string TintMaterialsMeta = "tint_materials";
    /// Meta on the zone root: its point lights (OmniLight3D); on each light its day curve and full energy.
    public const string PointLightsMeta = "point_lights", LightCurveMeta = "day_curve", LightEnergyMeta = "full_energy";
    /// Meta on the collision node: its triangles as a flat Vector3 face list, ready for ConcavePolygonShape3D.
    public const string CollisionFacesMeta = "collision_faces";
    /// Meta on the collision node, and on each collider body Main builds from it: one material byte per triangle
    /// (MeshData.TriangleMaterial), in face order.
    public const string CollisionMaterialMeta = "collision_material";
    /// The node holding the zone's ambient effects (lamps, birds, fish, rivers, point lights).
    public const string AmbientEffectsName = "AmbientEffects";

    /// Positions, normals and indices of several meshes as one (null when none has any vertices).
    private static MeshData? MergeMeshes(IEnumerable<MeshData?> meshes)
    {
        var parts = meshes.Where(m => m is { Positions.Length: > 0 }).Select(m => m!).ToList();
        if (parts.Count <= 1) return parts.FirstOrDefault();
        var pos = new List<float>(); var nrm = new List<float>(); var idx = new List<int>(); var mat = new List<byte>();
        bool normals = parts.All(m => m.Normals is not null);
        bool materials = parts.All(m => m.TriangleMaterial is not null);
        foreach (var m in parts)
        {
            int baseVertex = pos.Count / 3;
            pos.AddRange(m.Positions);
            if (normals) nrm.AddRange(m.Normals!);
            idx.AddRange(m.Indices.Select(i => i + baseVertex));
            if (materials) mat.AddRange(m.TriangleMaterial!);
        }
        return new MeshData { Positions = pos.ToArray(), Normals = normals ? nrm.ToArray() : null, Indices = idx.ToArray(),
                              TriangleMaterial = materials ? mat.ToArray() : null };
    }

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
            // Water records (PlacementRecord) name a model by its four-character chunk name, which is not
            // always its id: Jugner Forest's chunk "suim" carries id "suimen" and "sui1" carries "suimen2".
            meshesById.TryAdd(c.Name.ToLowerInvariant(), mmb.Meshes);
            models += mmb.Meshes.Count;
        }
        double decodeMs = sw.Elapsed.TotalMilliseconds - readMs;

        // The retail look (graphics.modern off) draws zone surfaces with the game's baked vertex lighting alone.
        // Shading them with our sun, fill and ambient as well lit them twice: a cliff facing away from our sun
        // went near black at noon and Windurst Woods at night averaged 6 of 255 (Jason: "darker than it
        // should be"). Modern mode keeps per-pixel shading for its lights and shadows.
        bool unlit = System.Environment.GetEnvironmentVariable("VELLICHOR_UNLIT") != null
                     || Vellichor.Controls.ClientSettings.GetInt("graphics.modern", 0) == 0;
        float colorScale = VertexColorScale(unlit);

        // Decode IMG (0x20) textures and build one material per texture id. Also pick the
        // biggest bright texture as a grass proxy for the collision-ground fill.
        // Transparency is the MESH's property in the data, not the texture's: one texture is drawn both
        // ways in a zone, and ground drawn opaque with a mostly-clear texture is ordinary (East
        // Sarutabaruta's savanna). Guessing from the texture's alpha statistics cut those tiles out and left
        // sky-coloured holes. Materials are made per texture and per way of drawing it (MeshData.UsesAlpha,
        // AlphaMultiplier), following galkareeve's map viewer: opaque, alpha-tested at 0.1 after the
        // multiplier, or blended when the multiplier has bit 8.
        var texImage = new Dictionary<string, Texture2D>();
        var texMat = new Dictionary<(string tex, bool alpha, int mult, bool twoSided), Material>();
        // Diagnosis (VELLICHOR_BLENDDIAG=1): each texture's clear-texel fraction and the blending values of
        // the meshes that draw it, to read what the MMB field means against what renders.
        var texClear = new Dictionary<string, double>();
        var texBlend = new Dictionary<string, SortedSet<ushort>>();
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
            if (texImage.ContainsKey(img.Id)) { texDupe++; continue; }
            var gimg = Image.CreateFromData(img.Width, img.Height, false, Image.Format.Rgba8, img.Rgba);
            gimg.GenerateMipmaps(); // low-res FFXI textures alias badly without mips
            var itex = ImageTexture.CreateFromImage(gimg);
            // grass proxy: prefer the largest green-dominant, mid-bright texture.
            long sr = 0, sg = 0, sb = 0; int n = img.Width * img.Height, clear = 0;
            for (int i = 0; i < n; i++)
            {
                sr += img.Rgba[i * 4]; sg += img.Rgba[i * 4 + 1]; sb += img.Rgba[i * 4 + 2];
                if (img.Rgba[i * 4 + 3] < 24) clear++;
            }
            texClear[img.Id] = n > 0 ? clear / (double)n : 0;
            double avgLum = (sr + sg + sb) / (double)(n * 3);
            if (n > 0 && avgLum is > 50 and < 210 && sg > sr * 1.05 && sg > sb * 1.05)
            {
                long score = (long)img.Width * img.Height;
                if (score > grassScore) { grassScore = score; grassTex = itex; }
            }
            texImage[img.Id] = itex;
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
        Material MatFor(string? tex, bool alpha, int mult, bool twoSided)
        {
            if (tex != null && texImage.TryGetValue(tex, out var itex))
            {
                if (!alpha) mult = 1;
                if (!texMat.TryGetValue((tex, alpha, mult, twoSided), out var m))
                {
                    texMat[(tex, alpha, mult, twoSided)] = m = SurfaceMaterial(itex, alpha, mult, unlit, twoSided, lights: true);
                }
                return m;
            }
            fellBack++;
            if (tex != null) missedIds.Add(tex);
            return mat;
        }

        // Bake every instance to world space on the CPU: apply teschnei's exact transform
        // translate·rotate(euler XYZ)·scale in FFXI coords (REAL scale — no conjugation, no
        // abs, so heights are exactly right and negative-scale tiles contour correctly), then
        // ONE Y-flip to Godot. Accumulate per texture; normals are computed from the final
        // geometry so lighting is always correct regardless of any per-instance reflection.
        // Swaying meshes (MeshData.WindOffsets) batch apart: their wind offset and phase ride along as CUSTOM0.
        // Normals are the meshes' own, carried through the placement (nrm), when every mesh in the batch has them.
        // In the retail look each vertex also carries its placement's point-light slots (lit, CUSTOM1).
        var acc = new Dictionary<(string? tex, bool alpha, int mult, bool twoSided, bool sway), (List<float> pos, List<float> uv, List<int> idx, List<float> col, List<float> wind, List<float> nrm, List<float> lit)>();
        (List<float> pos, List<float> uv, List<int> idx, List<float> col, List<float> wind, List<float> nrm, List<float> lit) AccFor(string? t, bool alpha, int mult, bool twoSided, bool sway = false)
        {
            if (!acc.TryGetValue((t, alpha, mult, twoSided, sway), out var a)) { a = (new(), new(), new(), new(), new(), new(), new()); acc[(t, alpha, mult, twoSided, sway)] = a; }
            return a;
        }

        // Point lights by generator name, numbered in the order placements first reference them (1-based, 0 none).
        var lightSlot = new Dictionary<string, int>(System.StringComparer.Ordinal);
        float[] SlotsFor(MzbInstance inst)
        {
            var slots = new float[4];
            // Bit 0: no point lights. Bit 1: point lights only in an interior's DAT, and this is a zone's own DAT.
            if (!unlit || inst.Lights is null || (inst.LightFlags & 3) != 0) return slots;
            for (int k = 0; k < inst.Lights.Length && k < 4; k++)
            {
                if (!lightSlot.TryGetValue(inst.Lights[k], out int sl))
                {
                    if (lightSlot.Count >= XiLighting.MaxPointLights) continue;
                    lightSlot[inst.Lights[k]] = sl = lightSlot.Count + 1;
                }
                slots[k] = sl;
            }
            return slots;
        }

        int placed = 0, missing = 0, proxies = 0, swayVerts = 0;
        int litPlacements = 0, flaggedOff = 0;
        float maxWind = 0f;
        var windMat = new Dictionary<(string tex, bool alpha, int mult, bool twoSided), ShaderMaterial>();
        var waterIds = new HashSet<string>();
        var riverIds = new HashSet<string>();
        int waterPlaced = 0;
        var effectGens = new List<EffectGenerator>();
        bool riverWater = false;
        Vector3 min = new(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 max = new(float.MinValue, float.MinValue, float.MinValue);
        double texMs = sw.Elapsed.TotalMilliseconds;
        // Every MZB chunk places models: the ferry and airship zones carry a second one, "ship", that holds
        // the vessel itself (probe mzbscan: 19 zone DATs).
        var mzbs = chunks.Where(c => c.Type == 0x1c && c.LengthBytes > 0).ToList();
        var elementInsts = new List<(MzbInstance Inst, List<MeshData> Meshes)>();
        List<MzbInstance> mzbPlaced = new();
        if (mzbs.Count > 0)
        {
            var placements = mzbs.SelectMany(c => MzbDecoder.Decode(data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray())).ToList();
            mzbPlaced = placements;
            foreach (var inst in placements.Concat(WaterInstances(chunks, data, meshesById, waterIds, riverIds, effectGens)))
            {
                // Diagnosis: VELLICHOR_INSTDIAG=1 lists every placement (small zones only; a town has thousands).
                if (System.Environment.GetEnvironmentVariable("VELLICHOR_INSTDIAG") == "1")
                    Godot.GD.Print($"[inst] '{inst.Id}' pos ({inst.PosX:F1},{inst.PosY:F1},{inst.PosZ:F1}) scale ({inst.ScaleX:F2},{inst.ScaleY:F2},{inst.ScaleZ:F2}) mesh {(meshesById.ContainsKey(inst.Id) ? "found" : "MISSING")}");
                // A collision-only proxy (own draw distance exactly 1.0) is never drawn by retail.
                if (inst.CollisionProxy) { proxies++; continue; }
                if (!meshesById.TryGetValue(inst.Id, out var meshList)) { missing++; continue; }
                // Doors, gates and lifts move, so they stay out of the merged batches (ZoneElements).
                if (inst.Element.Length > 0) { elementInsts.Add((inst, meshList)); placed++; continue; }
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
                var instSlots = SlotsFor(inst);
                if (instSlots[0] > 0) litPlacements++;
                else if (inst.Lights is not null) flaggedOff++;
                // A placement flattened to zero scale on an axis has no inverse; its normals keep the rotation alone.
                var nbasis = System.Math.Abs(fbasis.Determinant()) > 1e-12f ? fbasis.Inverse().Transposed() : rot;
                foreach (var md in meshList)
                {
                    if (md.TextureId is { } tb) { if (!texBlend.TryGetValue(tb, out var set)) texBlend[tb] = set = new(); set.Add(md.Blending); }
                    // Water batches by its own texture too, so each draws it over the water shader (WaterMaterial).
                    var a = waterIds.Contains(inst.Id) ? AccFor(WaterKey + WaterTexSep + (md.TextureId ?? ""), false, 1, true)
                          : AccFor(md.TextureId, md.UsesAlpha, md.UsesAlpha ? md.AlphaMultiplier : 1, md.DoubleSided, md.WindOffsets is not null && WindOn);
                    bool sway = md.WindOffsets is not null && WindOn && !waterIds.Contains(inst.Id);
                    float windPhase = sway ? WindPhase(inst.PosX, inst.PosY, inst.PosZ) : 0f;
                    int baseIdx = a.pos.Count / 3;
                    for (int v = 0; v < md.VertexCount; v++)
                    {
                        var wf = xform * new Vector3(md.Positions[v * 3], md.Positions[v * 3 + 1], md.Positions[v * 3 + 2]);
                        float wx = -wf.X, wy = -wf.Y, wz = wf.Z; // negate X (un-mirror) + Y (up)
                        a.pos.Add(wx); a.pos.Add(wy); a.pos.Add(wz);
                        if (md.Normals is { Length: > 0 } && md.Normals.Length >= (v + 1) * 3)
                        {
                            // A normal goes through the inverse transpose of the placement, then the same X / Y flip.
                            var wn = (nbasis * new Vector3(md.Normals[v * 3], md.Normals[v * 3 + 1], md.Normals[v * 3 + 2])).Normalized();
                            a.nrm.Add(-wn.X); a.nrm.Add(-wn.Y); a.nrm.Add(wn.Z);
                        }
                        a.uv.Add(md.Uvs is { Length: > 0 } ? md.Uvs[v * 2] : 0);
                        a.uv.Add(md.Uvs is { Length: > 0 } ? md.Uvs[v * 2 + 1] : 0);
                        for (int k = 0; k < 3; k++) a.col.Add(md.Colors is { Length: > 0 } ? md.Colors[v * 3 + k] * colorScale : 0.5f * colorScale);
                        if (unlit) a.lit.AddRange(instSlots);
                        if (sway)
                        {
                            // The offset is a direction: the placement's rotation and scale, then the same X / Y flip.
                            var wo = fbasis * new Vector3(md.WindOffsets![v * 3], md.WindOffsets[v * 3 + 1], md.WindOffsets[v * 3 + 2]);
                            a.wind.Add(-wo.X); a.wind.Add(-wo.Y); a.wind.Add(wo.Z); a.wind.Add(windPhase);
                            maxWind = System.Math.Max(maxWind, wo.Length());
                        }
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
                if (waterIds.Contains(inst.Id)) waterPlaced++;
                if (riverIds.Contains(inst.Id)) riverWater = true;
            }
        }

        double placeMs = sw.Elapsed.TotalMilliseconds;
        // Rivers and canals (mizu) are whole water surfaces, so a zone that has them needs no stand-in plane.
        // Sea zones (umi1, umi2, "umi ") place only surf and shore patches here; their open sea is not
        // found yet, so they keep the plane.
        if (riverWater) root.AddChild(new Node3D { Name = WaterNodeName });
        // Water-directory generators that draw effect meshes or sprites run in place.
        if (unlit) GD.Print($"[zone] {litPlacements} placements take point lights, {flaggedOff} reference lights but opt out");
        EffectData? eff = null;
        if (effectGens.Count > 0)
        {
            // The zone's textures are decoded above already; decoding them again here cost ~45 ms per zone load.
            eff = EffectDecoder.Decode(data, textures: false);
            var byId = new Dictionary<string, Texture2D>();
            foreach (var (id, t) in texImage) byId.TryAdd(id.Trim(), t);
            var flip = Vellichor.Render.EffectPlayer.Flipped();
            flip.Name = AmbientEffectsName;   // Main shows or hides it by graphics.environment_animation
            int running = 0;
            int lights = 0, sounds = 0;
            var pointLights = new Godot.Collections.Array();
            float lightScale = Vellichor.Controls.ClientSettings.GetInt("graphics.point_lights", 100) / 100f;
            foreach (var g in effectGens)
            {
                // A generator drawing a zone model the MZB layout already has at its origin would draw it twice:
                // 71 records do (zones 0..255), Gustaberg's effe/ligh lamps (li00..li05 "ligh") among them.
                if (meshesById.TryGetValue(g.DrawId.ToLowerInvariant(), out var gm)
                    && mzbPlaced.Any(m => meshesById.TryGetValue(m.Id, out var mm) && mm == gm
                                          && new Vector3(m.PosX - g.OriginX, m.PosY - g.OriginY, m.PosZ - g.OriginZ).LengthSquared() < 1f))
                    continue;
                if (Vellichor.Render.EffectPlayer.View(g, eff, byId, zoneModels: meshesById) is { } view) { flip.AddChild(view); running++; }
                // Drawable type 0x3D is a sound: the zone's 0x3D "SeSep" chunk it names holds the .spw id.
                else if (g.DrawType == 0x3D && eff.SoundIds.TryGetValue(g.DrawId, out int soundId))
                {
                    flip.AddChild(new Vellichor.Render.SoundEffects.Emitter(soundId, g.Interval)
                    { Name = $"Sound_{g.Name.Trim()}", Position = new Vector3(g.OriginX, g.OriginY, g.OriginZ) });
                    sounds++;
                    if (sounds <= 12) GD.Print($"[zone] sound {g.Name.Trim()} se{soundId:D6} every {g.Interval:0.##}s at ({g.OriginX:0}, {g.OriginY:0}, {g.OriginZ:0})");
                }
                // Drawable type 0x47 with no drawable is a point light (Windurst Woods' LT01..LT47 under effe/poin):
                // init op 0x16 its colour (RGBA bytes, 0x80 full), op 0x58 its inner and outer range in yalms.
                // Only modern mode shades surfaces, so only it gets them; the retail look is the baked lighting.
                else if (g.DrawType == 0x47 && !unlit && lightScale > 0f && PointLight(g) is { } light)
                {
                    light.LightEnergy *= lightScale;
                    // Op 0x6C names a 0x19 curve over the day (Windurst Woods' "tilt": 5 at night, 0 from about
                    // 07:25 to 17:37), so lamps are off in daylight. SkyDriver applies it by the hour.
                    foreach (var op in g.Init)
                        if (op.Op == 0x6C && op.Words.Length > 1)
                        {
                            string cname = System.Text.Encoding.ASCII.GetString(System.BitConverter.GetBytes(op.Words[1])).TrimEnd('\0', ' ');
                            if (eff.Curves.TryGetValue(cname, out var curve)) light.SetMeta(LightCurveMeta, curve);
                        }
                    light.SetMeta(LightEnergyMeta, light.LightEnergy);
                    flip.AddChild(light); lights++;
                    pointLights.Add(light);
                }
            }
            if (lights > 0) { GD.Print($"[zone] {lights} point lights"); root.SetMeta(PointLightsMeta, pointLights); }
            if (sounds > 0) GD.Print($"[zone] {sounds} sound emitters");
            if (running > 0 || sounds > 0) root.AddChild(flip);
            GD.Print($"[zone] {running} of {effectGens.Count} water and ambient generators running as effects");
        }
        if (unlit)
        {
            float pointScale = Vellichor.Controls.ClientSettings.GetInt("graphics.point_lights", 100) / 100f;
            SetRetailPointLights(pointScale > 0f ? LightGenerators(chunks, data) : new List<EffectGenerator>(),
                                 lightSlot.Count > 0 ? eff ??= EffectDecoder.Decode(data, textures: false) : null, lightSlot, pointScale);
        }
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_BLENDDIAG") == "1")
            foreach (var (t, set) in texBlend)
                GD.Print($"[blenddiag] {t} clear={(texClear.TryGetValue(t, out var cf) ? cf : -1):0.00} blending={string.Join(",", System.Linq.Enumerable.Select(set, b => b.ToString("X4")))}");
        double effectMs = sw.Elapsed.TotalMilliseconds;
        // One mesh per texture with normals computed from the baked world geometry.
        foreach (var ((tex, alpha, mult, twoSided, sway), a) in acc)
        {
            if (a.pos.Count == 0) continue;
            totalVerts += a.pos.Count / 3;
            var md = new MeshData
            {
                Positions = a.pos.ToArray(),
                Normals = a.nrm.Count == a.pos.Count ? a.nrm.ToArray()
                        : Vellichor.Dat.MeshNormals.Smooth(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(a.pos),
                                                           System.Runtime.InteropServices.CollectionsMarshal.AsSpan(a.idx)),
                Uvs = a.uv.ToArray(),
                Colors = a.col.ToArray(),
                Indices = a.idx.ToArray(),
                Custom0 = sway && a.wind.Count == a.pos.Count / 3 * 4 ? a.wind.ToArray() : null,
                Custom1 = unlit && a.lit.Count == a.pos.Count / 3 * 4 ? a.lit.ToArray() : null,
            };
            bool water = tex is not null && tex.StartsWith(WaterKey);
            Material chosen = water
                ? WaterMaterial(texImage.TryGetValue(tex![(tex.IndexOf(WaterTexSep) + 1)..], out var wt) ? wt : null)
                : sway && md.Custom0 is not null && tex is not null && texImage.TryGetValue(tex, out var stex)
                    ? (windMat.TryGetValue((tex, alpha, mult, twoSided), out var wm) ? wm
                       : windMat[(tex, alpha, mult, twoSided)] = WindMaterial(stex, alpha, alpha ? mult : 1, unlit, twoSided, lights: true))
                : MatFor(tex, alpha, mult, twoSided);
            if (sway && md.Custom0 is not null) swayVerts += a.pos.Count / 3;
            // The untextured bucket is ONE surface holding every mesh with no texture id, so the surface
            // count alone hides how much of the zone it covers. Record its size.
            if (ReferenceEquals(chosen, mat)) untexturedVerts += a.pos.Count / 3;
            root.AddChild(new MeshInstance3D { Mesh = ZoneRenderer.BuildRawMesh(md), MaterialOverride = chosen });
        }
        double meshMs = sw.Elapsed.TotalMilliseconds;
        // The zone's surface materials, for SkyDriver to tint by the hour.
        var tintable = new Godot.Collections.Array();
        foreach (var m in texMat.Values) tintable.Add(m);
        foreach (var m in windMat.Values) tintable.Add(m);
        root.SetMeta(TintMaterialsMeta, tintable);
        if (elementInsts.Count > 0)
        {
            var elements = new ZoneElements { Name = "ZoneElements" };
            foreach (var (inst, meshList) in elementInsts)
            {
                var node = new Node3D { Name = inst.Element };
                var elemSlots = SlotsFor(inst);
                foreach (var md in meshList)
                {
                    // Baked lighting scaled as for the merged scenery.
                    var lit = new MeshData
                    {
                        Positions = md.Positions, Normals = md.Normals, Uvs = md.Uvs, Indices = md.Indices,
                        Colors = md.Colors is { Length: > 0 } ? System.Array.ConvertAll(md.Colors, c => c * colorScale)
                                 : System.Linq.Enumerable.Repeat(0.5f * colorScale, md.VertexCount * 3).ToArray(),
                        Custom1 = unlit ? System.Linq.Enumerable.Range(0, md.VertexCount).SelectMany(_ => elemSlots).ToArray() : null,
                    };
                    node.AddChild(new MeshInstance3D
                    {
                        Mesh = ZoneRenderer.BuildRawMesh(lit),
                        MaterialOverride = MatFor(md.TextureId, md.UsesAlpha, md.UsesAlpha ? md.AlphaMultiplier : 1, md.DoubleSided),
                    });
                }
                elements.AddPart(inst, node);
            }
            elements.LoadSchedulers(chunks, data);
            root.AddChild(elements);
            GD.Print($"[zone] {elements.PartCount} moving parts, {elements.SchedulerCount} schedulers: {string.Join(" ", elements.ElementNames)}");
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
        // The collision mesh is ALWAYS decoded now, because it is what the player collides with. Retail
        // walks on and bumps into this mesh, not the visual tiles: trees, fences, foliage cards and lamp
        // posts are drawn but are not solid. Building physics from the visual meshes stopped a character
        // dead 17.8 yalms short of a zone line in Windurst Woods, pressing into something retail walks
        // through. Drawing it stays opt-in (VELLICHOR_FILL) as a debug overlay.
        // Each MZB chunk brings its own collision (the ship's deck is in the "ship" chunk), merged into one mesh.
        if (mzbs.Count > 0)
        {
            var coll = MergeMeshes(mzbs.Select(c => MzbCollisionDecoder.Decode(data.AsSpan(c.PayloadOffset, c.PayloadLength).ToArray())));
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
                float cy0 = float.MaxValue, cy1 = float.MinValue;
                for (int i = 1; i < coll.Positions.Length; i += 3) { cy0 = Math.Min(cy0, coll.Positions[i]); cy1 = Math.Max(cy1, coll.Positions[i]); }
                fillBounds = $"fill X[{cx0:0},{cx1:0}] Y[{cy0:0.0},{cy1:0.0}] Z[{cz0:0},{cz1:0}] vs tiles X[{min.X:0},{max.X:0}] Y[{min.Y:0.0},{max.Y:0.0}] Z[{min.Z:0},{max.Z:0}]";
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

                var collMesh = ZoneRenderer.BuildRawMesh(coll);
                // Invisible, unoffset copy for physics; Main.BuildColliders looks for it by name.
                var collNode = new MeshInstance3D { Name = CollisionNodeName, Mesh = collMesh, Visible = false };
                // The triangles as a flat face list, built here (off the frame on a background load) so the
                // collider build does not read them back from the rendering server on the main thread.
                var faces = new Vector3[coll.Indices.Length];
                for (int i = 0; i < faces.Length; i++)
                {
                    int v = coll.Indices[i] * 3;
                    faces[i] = new Vector3(coll.Positions[v], coll.Positions[v + 1], coll.Positions[v + 2]);
                }
                collNode.SetMeta(CollisionFacesMeta, faces);
                if (coll.TriangleMaterial is { } cm && cm.Length == faces.Length / 3) collNode.SetMeta(CollisionMaterialMeta, cm);
                root.AddChild(collNode);
                if (fillEnabled)
                    root.AddChild(new MeshInstance3D
                    {
                        Mesh = collMesh,
                        MaterialOverride = groundMat,
                        Position = new Vector3(0, -0.3f, 0),        // just under the visual tiles
                    });
            }
        }

        sw.Stop();

        worldBounds = placed > 0 ? new Aabb(min, max - min) : new Aabb(Vector3.Zero, Vector3.One);

        report = $"{zoneName} [{zoneCode}] loaded in {sw.Elapsed.TotalMilliseconds:0} ms " +
                 $"(read {readMs:0}, decode {decodeMs:0}, textures {texMs - readMs - decodeMs:0}, placement {placeMs - texMs:0}, " +
                 $"effects {effectMs - placeMs:0}, meshes {meshMs - effectMs:0}, rest {sw.Elapsed.TotalMilliseconds - meshMs:0}): " +
                 $"{meshesById.Count} MMB ids / {models} meshes, " +
                 $"{texImage.Count} textures, {placed} instances placed ({waterPlaced} water), {missing} unresolved, {proxies} collision proxies skipped, {swayVerts:N0} swaying verts (largest offset {maxWind:0.00}), " +
                 $"{(fillEnabled ? $"{collVerts:N0} collision-ground verts." : "collision fill off (VELLICHOR_FILL).")}" +
                 $" | tex chunks={texChunks} decoded={texImage.Count} threw={texThrew} null={texNull} dupe={texDupe}" +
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


    /// A marker child added when the zone's own river or canal water was placed, so the caller knows not to
    /// add the flat stand-in plane.
    public const string WaterNodeName = "ZoneWater";
    private const string WaterKey = "\u0001water";
    private const char WaterTexSep = '\u0002';

    /// The water look, shared by the zone's water models and the flat stand-in plane: translucent dark
    /// blue, smooth and metallic so it reflects the sky. The game's own water texture is animated through
    /// the mizu directory's texture-motion chunk (mztm), which is not decoded yet.
    /// The water surface, one material shared by every water mesh and the sea plane so the sky colour can be
    /// set once a frame (SetWaterSky). xi-on-mac's water and its defaults: refraction 0.015, clarity depth
    /// 3.0, soft edge 0.15, foam 0.6 up to depth 0.8, ripple tilt 0.25 at 0.6 per unit, sky reflection 0.6,
    /// sun specular 2.0. Depth is the distance from the surface to what the depth buffer holds below it.
    private static ShaderMaterial? _water;
    /// The water shader for one water model's texture: the model's own image (a river's "riv01", DXT3 with alpha
    /// about 0.28) scrolls over the shaded water, blended by its alpha. Null gives the plain shader (the sea plane).
    /// One copy per texture, and the sky and sun reach every copy.
    public static Material WaterMaterial(Texture2D? tex)
    {
        if (tex is null) return WaterMaterial();
        // No Godot call under the lock. This runs on the zone-build worker, where Duplicate asks the rendering
        // server for the shader's uniforms and waits for the main thread; the main thread's SetWaterSky waiting
        // on the same lock froze the client for good at zone-in (2026-10-11).
        lock (_waterByTex) if (_waterByTex.TryGetValue(tex, out var have)) return have;
        var m = (ShaderMaterial)WaterMaterial().Duplicate();
        m.SetShaderParameter("surface_tex", tex);
        m.SetShaderParameter("tex_mix", 1.0f);
        lock (_waterByTex) return _waterByTex.TryAdd(tex, m) ? m : _waterByTex[tex];
    }
    private static ShaderMaterial[] WaterCopies() { lock (_waterByTex) return System.Linq.Enumerable.ToArray(_waterByTex.Values); }
    private static readonly Dictionary<Texture2D, ShaderMaterial> _waterByTex = new();

    public static Material WaterMaterial() => _water ??= new ShaderMaterial
    {
        Shader = new Shader
        {
            Code = """
                shader_type spatial;
                render_mode blend_mix, cull_disabled, depth_draw_opaque, unshaded, fog_disabled;
                uniform sampler2D screen : hint_screen_texture, filter_linear_mipmap;
                uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
                uniform vec3 deep_color = vec3(0.008, 0.035, 0.06);   // linear; the day exposure lifts it
                uniform vec3 sky_color = vec3(0.45, 0.6, 0.8);
                uniform float refraction = 0.015;
                uniform float clarity_depth = 3.0;
                uniform float soft_edge = 0.15;
                uniform float foam = 0.6;
                uniform float foam_depth = 0.8;
                uniform float ripple_tilt = 0.25;
                uniform float ripple_freq = 0.6;
                uniform float sky_reflection = 0.6;
                uniform float sun_specular = 2.0;
                uniform vec3 sun_dir = vec3(0.0, 1.0, 0.0);   // toward the sun, world space
                uniform vec3 sun_color = vec3(1.0);
                uniform sampler2D surface_tex : source_color, filter_linear_mipmap, repeat_enable;
                uniform float tex_mix = 0.0;                     // 1 for a water model with its own texture
                uniform vec2 tex_scroll = vec2(0.0, 0.04);       // the texture drifts, as running water does
                varying vec3 world_pos;
                void vertex() { world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }
                void fragment() {
                    vec2 p = world_pos.xz * ripple_freq;
                    float t = TIME;
                    vec2 slope = vec2(cos(p.x * 1.7 + t * 1.3) + 0.6 * cos(p.y * 2.3 - t * 0.9 + p.x * 0.5),
                                      cos(p.y * 1.9 + t * 1.1) + 0.6 * cos(p.x * 2.1 + t * 0.7 - p.y * 0.4)) * 0.5;
                    vec3 n_world = normalize(vec3(-slope.x * ripple_tilt, 1.0, -slope.y * ripple_tilt));
                    NORMAL = normalize((VIEW_MATRIX * vec4(n_world, 0.0)).xyz);
                    float scene = texture(depth_tex, SCREEN_UV).r;
                    vec4 sv = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, scene, 1.0);
                    float depth = max(0.0, -sv.z / sv.w + VERTEX.z);   // below the surface, in yalms
                    vec2 uv = SCREEN_UV + slope * refraction * clamp(depth, 0.0, 1.0);
                    vec3 below = textureLod(screen, uv, 0.0).rgb;
                    vec3 col = mix(below, deep_color, clamp(depth / clarity_depth, 0.0, 1.0));
                    // Schlick fresnel from water's 0.02 base, so only grazing views turn to the sky.
                    float fresnel = 0.02 + 0.98 * pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 5.0);
                    col = mix(col, sky_color, fresnel * sky_reflection);
                    // Foam only in the shallows at the edge, broken up so it reads as froth, not paint.
                    float froth = smoothstep(0.55, 1.0, 0.5 + 0.5 * sin(p.x * 6.0 + p.y * 5.0 + t * 2.0) * cos(p.y * 4.3 - p.x * 2.1 - t * 1.4));
                    col = mix(col, vec3(0.9), foam * froth * (1.0 - smoothstep(0.0, foam_depth, depth)));
                    // The model's own water texture over it, blended by its alpha (0x80 colour is 1.0, so doubled).
                    vec4 tc = texture(surface_tex, UV + tex_scroll * t);
                    col = mix(col, tc.rgb * 2.0, tc.a * tex_mix);
                    // Sun glint: the reflected view ray against the sun's direction (set from the sky driver).
                    vec3 refl = reflect(-VIEW, NORMAL);
                    vec3 sun_view = normalize((VIEW_MATRIX * vec4(sun_dir, 0.0)).xyz);
                    col += sun_color * sun_specular * pow(max(dot(refl, sun_view), 0.0), 400.0);
                    // Unshaded: Godot's own lighting would add the environment's reflection on top and wash the
                    // surface out; the reflection here is the sky term above.
                    ALBEDO = col;
                    ALPHA = clamp(depth / soft_edge, 0.0, 1.0);
                }
                """,
        },
    };

    /// The colour the water reflects, from the sky driver.
    public static void SetWaterSky(Color c)
    {
        _water?.SetShaderParameter("sky_color", new Vector3(c.R, c.G, c.B));
        foreach (var m in WaterCopies()) m.SetShaderParameter("sky_color", new Vector3(c.R, c.G, c.B));
    }

    /// The sun the water glints with: the direction toward it and its colour.
    public static void SetWaterSun(Vector3 toSun, Color c)
    {
        _water?.SetShaderParameter("sun_dir", toSun.Normalized());
        _water?.SetShaderParameter("sun_color", new Vector3(c.R, c.G, c.B));
        foreach (var m in WaterCopies())
        {
            m.SetShaderParameter("sun_dir", toSun.Normalized());
            m.SetShaderParameter("sun_color", new Vector3(c.R, c.G, c.B));
        }
    }

    /// Every point-light generator (drawable type 0x47) in the zone DAT, wherever it sits: Windurst Woods keeps them
    /// under effe/poin, Mhaura under mode/pl. A light under a weather directory runs only in that weather, so those stay
    /// out until weather-scoped generators are handled.
    private static List<EffectGenerator> LightGenerators(List<DatChunk> chunks, byte[] data)
    {
        var list = new List<EffectGenerator>();
        var dirs = new List<string>();
        foreach (var c in chunks)
        {
            if (c.Type == 0x01) { dirs.Add(c.Name.Trim().ToLowerInvariant()); continue; }
            if (c.Type == 0x00) { if (dirs.Count > 0) dirs.RemoveAt(dirs.Count - 1); continue; }
            if (c.Type != 0x05 || dirs.Contains("weat")) continue;
            var g = EffectDecoder.Generator(c.Name, data[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)], string.Join("/", dirs));
            if (g.DrawType == 0x47) list.Add(g);
        }
        return list;
    }

    /// The retail look's point lights: each light the placements reference, from its 0x47 generator. Op 0x16 is the
    /// colour (bytes over 128, 0x80 neutral), op 0x58 the range, theta (power), range multiplier and theta multiplier
    /// (stored as x, applied as 2^x, or 1 + x between -1 and 0), op 0x6C binds the clock curve update op 0x49 sets the
    /// theta from (Windurst Woods' "tilt": 5 at night, 0 by day). GordianXI lighting.md #428.
    /// scale is retail's point-light setting (graphics.point_lights, 100 = as authored; 0 none).
    private static void SetRetailPointLights(List<EffectGenerator> gens, EffectData? eff, Dictionary<string, int> slots, float scale)
    {
        static float Mult(float x) => x >= 0f ? Mathf.Pow(2f, x) : x >= -1f ? 1f + x : 0f;
        var lights = new List<XiLighting.PointLight>();
        int found = 0, missingGen = 0, incomplete = 0;
        foreach (var (name, slot) in slots)
        {
            // A three-character name's fourth byte is a null, which the chunk walker prints as '.' ("253."), where the
            // light table stops at the null ("253", Castle Zvahl Baileys).
            var g = gens.FirstOrDefault(x => x.DrawType == 0x47 && x.Name.TrimEnd('.', ' ') == name);
            if (g is null) { missingGen++; continue; }
            uint? colour = null; float range = 0f, theta = 0f, rm = 1f, tm = 1f; float[]? curve = null;
            foreach (var op in g.Init)
            {
                if (op.Op == 0x16 && op.Words.Length > 0) colour = op.Words[0];
                if (op.Op == 0x58 && op.Words.Length > 1)
                {
                    range = op.F(0); theta = op.F(1);
                    if (op.Words.Length > 3) { rm = Mult(op.F(2)); tm = Mult(op.F(3)); }
                }
                if (op.Op == 0x6C && op.Words.Length > 1)
                {
                    string cname = System.Text.Encoding.ASCII.GetString(System.BitConverter.GetBytes(op.Words[1])).TrimEnd('\0', ' ');
                    eff?.Curves.TryGetValue(cname, out curve);
                }
            }
            if (colour is not { } c || range <= 0f) { if (incomplete++ < 3) GD.Print($"[zone] light {name} lacks {(colour is null ? "a colour" : "a range")}: {string.Join(" ", g.Init.Select(o => o.Op.ToString("x2")))}"); continue; }
            float Ch(int shift) => ((c >> shift) & 0xFF) / 128f;
            // The generator's origin is in FFXI space; the zone batches are in ours (X and Y negated).
            lights.Add(new XiLighting.PointLight(slot, new Vector3(-g.OriginX, -g.OriginY, g.OriginZ),
                new Vector3(Ch(0), Ch(8), Ch(16)), range * rm, theta, tm * scale, curve));
            found++;
        }
        XiLighting.SetPointLights(lights);
        GD.Print($"[zone] retail point lights: {found} of {slots.Count} referenced lights found ({missingGen} with no generator, {incomplete} incomplete)");
    }

    /// A zone point light from its generator record, or null when the record lacks a colour or a range.
    private static OmniLight3D? PointLight(EffectGenerator g)
    {
        uint? colour = null; float range = 0f, inner = 0f;
        foreach (var op in g.Init)
        {
            if (op.Op == 0x16 && op.Words.Length > 0) colour = op.Words[0];
            if (op.Op == 0x58 && op.Words.Length > 1) { inner = op.F(0); range = op.F(1); }
        }
        if (colour is not { } c || range <= 0f) return null;
        float Ch(int shift) => ((c >> shift) & 0xFF) / 128f;   // 0x80 is full, as the game's colours are
        return new OmniLight3D
        {
            Position = new Vector3(g.OriginX, g.OriginY, g.OriginZ),
            LightColor = new Color(Mathf.Min(Ch(0), 1f), Mathf.Min(Ch(8), 1f), Mathf.Min(Ch(16), 1f)),
            LightEnergy = Mathf.Max(Mathf.Max(Ch(0), Ch(8)), Ch(16)),
            OmniRange = range,
            // Full strength out to the inner range, fading to nothing at the outer one.
            OmniAttenuation = inner > 0f && inner < range ? Mathf.Clamp(range / inner * 0.5f, 0.5f, 3f) : 1f,
            ShadowEnabled = false,
        };
    }

    /// The zone's water surfaces. They are not in the MZB layout: water models sit in the zone's water
    /// directories (mizu, rive, umi1, umi2, "umi ", taki), each placed by a 0x05 record there that names it
    /// (PlacementRecord: Windurst Waters' WT01 places wt01 at (41.8, 0, -206.8), scale 10).
    private static IEnumerable<MzbInstance> WaterInstances(List<DatChunk> chunks, byte[] data, Dictionary<string, List<MeshData>> meshesById, HashSet<string> waterIds, HashSet<string> riverIds, List<EffectGenerator> generators)
    {
        var dirs = new Stack<string>();
        foreach (var c in chunks)
        {
            if (c.Type == 0x01) { dirs.Push(c.Name.ToLowerInvariant()); continue; }
            if (c.Type == 0x00) { if (dirs.Count > 0) dirs.Pop(); continue; }
            if (c.Type != 0x05 || dirs.Count == 0) continue;
            // The zone's ambient effects (Windurst Woods' t_wi/effe/hana flowers, ligh lights, winr windmill, poin,
            // hous...) are generators too, and run like the water directories' do. That includes records whose
            // drawable is a zone model (EffectPlayer.View draws it): of 6,059 in zones 0..255 the MZB places the
            // model for only 340, and Valkurm Dunes' sea and surf (f_ki/effe/umi3) are among the rest.
            if (dirs.Contains("effe") && dirs.Peek() is not ("mizu" or "rive" or "umi1" or "umi2" or "umi " or "taki"))
            {
                generators.Add(EffectDecoder.Generator(c.Name, data[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)], string.Join("/", dirs.Reverse())));
                continue;
            }
            // "rive" is a river under the effects directory (Windurst Woods: t_wi/effe/rive, 21 records); without
            // it the town's stream was the flat stand-in plane over an empty channel.
            if (dirs.Peek() is not ("mizu" or "rive" or "umi1" or "umi2" or "umi " or "taki")) continue;
            if (PlacementRecord.Parse(data.AsSpan(c.PayloadOffset, c.PayloadLength)) is not { } r) continue;
            string id = r.Model.ToLowerInvariant();
            // A record whose drawable is not a zone model is a generator drawing an effect mesh or sprite
            // (Ghoyu's Reverie's falls draw 0x1F meshes); it runs as one (EffectSim) instead.
            if (!meshesById.ContainsKey(id))
            {
                generators.Add(EffectDecoder.Generator(c.Name, data[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)], string.Join("/", dirs.Reverse())));
                continue;
            }
            waterIds.Add(id);
            if (dirs.Peek() is "mizu" or "rive") riverIds.Add(id);
            yield return new MzbInstance(id, r.X, r.Y, r.Z, r.RotX, r.RotY, r.RotZ, r.ScaleX, r.ScaleY, r.ScaleZ);
        }
    }
}
