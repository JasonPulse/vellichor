using System.Collections.Generic;

namespace Vellichor.Dat;

/// The game's per-zone entity name lists: every NPC and monster in a zone, by entity id. The client names
/// entities from these; the server's 0x00E carries a name only sometimes, and never for many town NPCs,
/// which is why they showed as hex indexes.
///
/// Layout, read off file 6961 (Windurst Woods, zone 241): 32-byte records of a 28-byte NUL-padded name and
/// a u32 entity id (0x010F1001 is zone 0x0F1, index 1). The file for zone z below 256 is 6720 + z.
public sealed class EntityNames
{
    private const int FirstZoneFile = 6720;
    private readonly DatArchive _dat;
    private readonly Dictionary<ushort, Dictionary<uint, string>?> _zones = new();

    public EntityNames(DatArchive dat) => _dat = dat;

    /// The name the game gives this entity in this zone, or null when the list has none for it.
    public string? For(ushort zone, uint id)
    {
        Dictionary<uint, string>? names;
        lock (_zones)
            if (!_zones.TryGetValue(zone, out names)) _zones[zone] = names = Load(zone);
        return names is not null && names.TryGetValue(id, out var n) ? n : null;
    }

    private Dictionary<uint, string>? Load(ushort zone)
    {
        // Zones from 256 up keep their lists elsewhere, not yet located.
        if (zone >= 256) return null;
        byte[] raw;
        try { raw = _dat.ReadFileId(FirstZoneFile + zone); }
        catch { return null; }
        var names = new Dictionary<uint, string>();
        for (int o = 0; o + 32 <= raw.Length; o += 32)
        {
            int len = 0;
            while (len < 28 && raw[o + len] != 0) len++;
            uint id = System.BitConverter.ToUInt32(raw, o + 28);
            if (len > 0 && id != 0) names[id] = System.Text.Encoding.Latin1.GetString(raw, o, len);
        }
        return names;
    }
}
