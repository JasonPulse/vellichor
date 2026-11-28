using Godot;

namespace Vellichor.Render;

/// <summary>
/// The round dark patch under a character's feet, as the game draws it. graphics.blob_shadows picks when:
/// "auto" (the default) draws them only while the sun is not casting a character's real shadow, so a
/// character never has both; "always" and "never" are what they say.
/// </summary>
public static class BlobShadow
{
    /// Set by Main every frame from the sun light.
    public static bool SunShadowsOn;

    private static StandardMaterial3D? _mat;

    public static bool Wanted() => Vellichor.Controls.ClientSettings.GetInt("graphics.shadows", 1) != 0
        && (Vellichor.Controls.ClientSettings.Get("graphics.blob_shadows") ?? "auto") switch
    {
        "always" => true,
        "never" => false,
        _ => !SunShadowsOn || Vellichor.Controls.ClientSettings.Get("graphics.shadow_casters") == "zone",
    };

    /// The patch's shape as an alpha mask, 0.6 at the centre fading to nothing at the rim; the material's
    /// colour makes it black. (A black texture drew nothing at all.)
    private static ImageTexture Patch()
    {
        const int n = 64;
        var img = Image.CreateEmpty(n, n, false, Image.Format.Rgba8);
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = new Vector2(x + 0.5f - n / 2f, y + 0.5f - n / 2f).Length() / (n / 2f);
                img.SetPixel(x, y, new Color(1, 1, 1, 0.6f * Mathf.Clamp(1f - d * d, 0f, 1f)));
            }
        return ImageTexture.CreateFromImage(img);
    }

    /// A flat round patch just above the feet. A decal would follow the ground better, but Godot does not
    /// put decals on transparent surfaces, and the zone's blended ground tiles are transparent.
    public static MeshInstance3D Make()
    {
        _mat ??= new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
            // The blended ground tiles are transparent too; drawn before them, the patch was painted over.
            RenderPriority = 10,
            AlbedoTexture = Patch(),
            AlbedoColor = Colors.Black,
        };
        return new MeshInstance3D
        {
            Name = "BlobShadow",
            Mesh = new PlaneMesh { Size = new Vector2(1.2f, 1.2f) },
            MaterialOverride = _mat,
            Position = new Vector3(0, 0.12f, 0),   // the drawn ground can sit a little above the collision the feet stand on
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }
}
