using Godot;

namespace Vellichor;

/// <summary>
/// Entity resync: an entity we keep getting updates for but never got a proper spawn for (no name, or no
/// model) is asked for again with 0x016, once each per zone, as the retail client does for an entity it
/// does not know. Without it a missed spawn packet stayed missing for as long as the entity was in range.
/// </summary>
public partial class Main
{
    private readonly System.Collections.Generic.HashSet<uint> _resyncAsked = new();
    private readonly System.Collections.Generic.HashSet<uint> _resyncPending = new();
    private int _resyncZone = -1;
    private ulong _resyncNextMs;

    private void EntityResyncTick(XiHeadless.Game.WorldState ws)
    {
        if (_bridge is null) return;
        if (ws.ZoneId != _resyncZone) { _resyncZone = ws.ZoneId; _resyncAsked.Clear(); _resyncPending.Clear(); }
        ulong now = Time.GetTicksMsec();
        if (now < _resyncNextMs) return;
        _resyncNextMs = now + 250;   // at most four a second
        XiHeadless.Game.Entity[] all;
        try { all = System.Linq.Enumerable.ToArray(ws.Entities.Values); } catch { return; }
        // Say when an entity we asked about comes back complete, so the resync is seen to work.
        foreach (var id in System.Linq.Enumerable.ToArray(_resyncPending))
            if (ws.Entities.TryGetValue(id, out var got) && got.Name.Length > 0 && got.Look.Known)
            {
                _resyncPending.Remove(id);
                GD.Print($"[entities] 0x{id:X} filled in after the request: '{got.Name}'");
            }
        foreach (var e in all)
        {
            if (e.Id == ws.MyId || e.Index == 0 || _resyncAsked.Contains(e.Id)) continue;
            // Held long enough that the spawn should have come, and still nameless or without a model.
            if (e.Name.Length > 0 && e.Look.Known) continue;
            if (ws.NowMs - e.FirstSeenMs < 2000) continue;
            _resyncAsked.Add(e.Id);
            _resyncPending.Add(e.Id);
            _bridge.RequestEntity(e.Index);
            GD.Print($"[entities] asked the server again for 0x{e.Id:X}#{e.Index} (name '{e.Name}', model {(e.Look.Known ? "known" : "unknown")})");
            return;
        }
    }
}
