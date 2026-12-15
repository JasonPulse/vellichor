namespace Vellichor.Dat;

/// <summary>
/// Engine-agnostic decoded mesh: flat float arrays so the Dat library stays free of any
/// Godot dependency (the Render layer converts this to an ArrayMesh). Indices are a plain
/// triangle list — the MMB decoder is responsible for converting the source triangle-strip
/// topology into a list here.
/// </summary>
public sealed class MeshData
{
    /// <summary>Vertex positions, 3 floats (x,y,z) per vertex.</summary>
    public required float[] Positions { get; init; }

    /// <summary>Vertex normals, 3 floats per vertex. Null if not decoded.</summary>
    public float[]? Normals { get; init; }

    /// <summary>Optional UVs, 2 floats (u,v) per vertex. Null if untextured.</summary>
    public float[]? Uvs { get; init; }

    /// <summary>Optional per-vertex colour, 3 floats (r,g,b) per vertex in 0..1 as stored. For zone geometry
    /// this is the game's baked lighting and shadow, applied at twice its value (0x80 is neutral).</summary>
    public float[]? Colors { get; init; }

    /// <summary>Optional per-vertex alpha, 1 float per vertex in 0..1 as stored (the colour's fourth byte; 0x80
    /// is neutral). Zone surfaces ignore it; a generator drawing a zone model fades by it (North Gustaberg's
    /// ghu1 tunnel glow: 125 inside, 0 on its rim).</summary>
    public float[]? Alphas { get; init; }

    /// <summary>The MMB model's 16-bit field after its vertex count (0x12): how the model blends. Zero
    /// for meshes that do not come from an MMB.</summary>
    public ushort Blending { get; init; }

    /// <summary>Blending bit 0x2000: the submesh draws both faces. Every other zone submesh culls its back faces,
    /// front being the side its normals point out of (GordianXI docs/rendering/viewport-and-terrain.md).</summary>
    public bool DoubleSided => (Blending & 0x2000) != 0;

    /// <summary>Whether the texture's alpha applies at all. galkareeve's map viewer (FFXILandscapeMesh.cpp)
    /// turns it on when the MMB's own id starts with '_' or Blending has bit 0x8000, and draws everything
    /// else opaque whatever the texture holds.</summary>
    public bool UsesAlpha { get; init; }

    /// <summary>Blending's top nibble: the alpha multiplier (0 reads as 1). Bit 8 of it (0x8000) means a
    /// real blend rather than an alpha test.</summary>
    public int AlphaMultiplier => System.Math.Max(1, (Blending & 0xF000) >> 12);

    /// <summary>Collision meshes only: one byte per triangle. Low 4 bits are the terrain type (CollisionTerrain),
    /// <see cref="WallBit"/> marks a wall and <see cref="CameraTransparentBit"/> a face the camera passes through.
    /// Null for drawn meshes.</summary>
    public byte[]? TriangleMaterial { get; init; }
    public const byte WallBit = 0x10, CameraTransparentBit = 0x20;

    /// <summary>Character parts only (GordianXI gear occlusion, after xi-tools docs/gear/pose.md): the 0x2A mesh's
    /// header byte 3, what it hides on other pieces, and this piece's display type, byte 13 of the 0x8010 block in
    /// force when it was read (0 before any). See <see cref="GearHides"/>.</summary>
    public byte OccludeType { get; init; }
    public byte DisplayType { get; init; }

    /// <summary>Whether a worn set whose occlude types are <paramref name="occlude"/> hides a piece of display type
    /// <paramref name="displayType"/>: hair (1) under 0x02-0x06, hair (2, 3) under 0x04-0x06, the face (4) under 0x05,
    /// wrists (5) under 0x12, pants (6) under 0x32, shins (7) under 0x22. Checked by Gordian on Hume male DATs: a full
    /// helm (0x05) with a sleeved body (0x12) hides 14 face pieces and 2 hand pieces.</summary>
    public static bool GearHides(System.Collections.Generic.ISet<byte> occlude, byte displayType) => displayType switch
    {
        1 => occlude.Overlaps(new byte[] { 0x02, 0x03, 0x04, 0x05, 0x06 }),
        2 or 3 => occlude.Overlaps(new byte[] { 0x04, 0x05, 0x06 }),
        4 => occlude.Contains(0x05),
        5 => occlude.Contains(0x12),
        6 => occlude.Contains(0x32),
        7 => occlude.Contains(0x22),
        _ => false,
    };

    /// <summary>Zone meshes with the 48-byte vertex: the per-vertex wind offset at 0x0C, 3 floats per vertex in the
    /// mesh's own space. Retail draws such a vertex at position + factor x offset, one factor for the zone (GordianXI
    /// ZoneWind, after xi-tools docs/zone/format.md). Null for meshes that do not sway.</summary>
    public float[]? WindOffsets { get; init; }

    /// <summary>A free vertex attribute, 4 floats per vertex, passed to the shader as CUSTOM0 (the batched zone mesh
    /// puts each vertex's world wind offset and its placement's wind phase here). Null when unused.</summary>
    public float[]? Custom0 { get; init; }
    /// Zone meshes in the retail look: the point lights that reach each vertex, four 1-based slots in the zone's light
    /// table per vertex (0 none), from the placement's own light references (XiLighting.TerrainShader).
    public float[]? Custom1 { get; init; }

    /// <summary>Triangle-list indices into the vertex arrays.</summary>
    public required int[] Indices { get; init; }

    /// <summary>Hex of the 16-byte texture id this mesh binds (matched against IMG chunks), if any.</summary>
    public string? TextureId { get; init; }

    /// <summary>Skinning: 4 skeleton bone indices per vertex (null for unskinned zone meshes).</summary>
    public int[]? BoneIndices { get; init; }

    /// <summary>Skinning: 4 bone weights per vertex, summing to 1 (parallel to BoneIndices).</summary>
    public float[]? BoneWeights { get; init; }

    public int VertexCount => Positions.Length / 3;
    public int TriangleCount => Indices.Length / 3;
}
