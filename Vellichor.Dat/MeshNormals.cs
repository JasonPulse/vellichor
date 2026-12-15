namespace Vellichor.Dat;

/// Per-vertex normals for a triangle list that carries none: each triangle's face normal (unnormalised, so
/// bigger faces weigh more) is added to its three corners, then every vertex normal is normalised. Used for
/// the zone geometry fallback and the collision fill.
public static class MeshNormals
{
    public static float[] Smooth(ReadOnlySpan<float> pos, ReadOnlySpan<int> idx)
    {
        var nrm = new float[pos.Length];
        for (int t = 0; t + 2 < idx.Length; t += 3)
        {
            int a = idx[t], b = idx[t + 1], c = idx[t + 2];
            float ax = pos[a * 3], ay = pos[a * 3 + 1], az = pos[a * 3 + 2];
            float ux = pos[b * 3] - ax, uy = pos[b * 3 + 1] - ay, uz = pos[b * 3 + 2] - az;
            float vx = pos[c * 3] - ax, vy = pos[c * 3 + 1] - ay, vz = pos[c * 3 + 2] - az;
            // v x u, not u x v: Godot's front face is the clockwise one, and u x v points out of the back.
            // With u x v the zone's ground came out lit from below (its normals pointed down).
            float nx = vy * uz - vz * uy, ny = vz * ux - vx * uz, nz = vx * uy - vy * ux;
            // Three plain adds. A stackalloc'd corner list here grew the stack every triangle (stackalloc is
            // only released when the method returns) and overflowed it on Buburimu Peninsula's collision.
            Add(nrm, a, nx, ny, nz);
            Add(nrm, b, nx, ny, nz);
            Add(nrm, c, nx, ny, nz);
        }
        for (int v = 0; v < pos.Length / 3; v++)
        {
            float nx = nrm[v * 3], ny = nrm[v * 3 + 1], nz = nrm[v * 3 + 2];
            float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len > 1e-6f) { nrm[v * 3] = nx / len; nrm[v * 3 + 1] = ny / len; nrm[v * 3 + 2] = nz / len; }
        }
        return nrm;
    }

    private static void Add(float[] nrm, int i, float nx, float ny, float nz)
    {
        nrm[i * 3] += nx; nrm[i * 3 + 1] += ny; nrm[i * 3 + 2] += nz;
    }
}
