using Godot;
using Vellichor.Dat;

namespace Vellichor;

/// <summary>
/// NPC events run through the client's own event VM: the server only names the event (0x032/0x034), and
/// what the NPC says and asks is in the zone's event file. Lines go to the chat log as NPC lines, one at a
/// time with Enter to go on; a question opens a menu with the script's own labels; the script's answer goes
/// back in 0x05B, as an update when it asks the server mid-event and as the end when it finishes. When no
/// script is found or the VM stops on something it does not model, the numbered prompt is left in place.
/// </summary>
public partial class Main
{
    private enum EventWait { None, Advance, Choice, Server, Input, Scheduler }

    private EventVm? _evVm;
    private EventWait _evWait;
    private int _evSerialSeen, _evReplySeen;
    private int _evZone = -1;
    private System.Collections.Generic.List<EventDat.Block>? _evBlocks;
    private EventDat.OpSizes? _evSizes;
    private int[] _evWorkZone = new int[96];   // Work_Zone lives as long as the zone, as in the client
    private (string Speaker, string Text)? _evLine;   // the line on screen, for the HUD's dialog box

    /// The zone, item and system message banks, opened on first use.
    private ZoneDialog? ZoneDialogs => _zoneDialog ??= _dat is null ? null : new ZoneDialog(_dat);

    private void EventTick(XiHeadless.Game.WorldState ws)
    {
        if (ws.EventSerial != _evSerialSeen)
        {
            _evSerialSeen = ws.EventSerial;
            _evReplySeen = ws.EventReplySerial;
            StartEventVm(ws);
        }
        if (_evVm is not null && !ws.EventActive)
        {
            GD.Print("[event] server released the event; VM stopped");
            StopEventVm();
        }
        if (_evVm is not null && _evWait == EventWait.Scheduler) StepEventVm(ws);
        if (_evVm is not null && _evWait == EventWait.Server && ws.EventReplySerial != _evReplySeen)
        {
            _evReplySeen = ws.EventReplySerial;
            _evVm.ServerReplied(ws.EventParams);
            StepEventVm(ws);
        }
        if (_hud is not null)
        {
            _hud.EventHint = _evVm is null ? null : _evWait == EventWait.Server ? "Waiting for the server..." : "";
            _hud.DialogLine = _evVm is not null && _evWait == EventWait.Advance ? _evLine : null;
        }
    }

    private void StartEventVm(XiHeadless.Game.WorldState ws)
    {
        StopEventVm();
        if (_dat is null) return;
        int zone = ws.EventZone != 0 ? ws.EventZone : ws.ZoneId;
        if (zone != _evZone)
        {
            _evZone = zone;
            _evWorkZone = new int[96];
            int fid = EventDat.FileIdFor(zone);
            try { _evBlocks = fid > 0 ? EventDat.Decode(_dat.ReadFileId(fid)) : null; }
            catch (System.Exception e) { GD.Print($"[event] event file for zone {zone} unreadable: {e.Message}"); _evBlocks = null; }
        }
        try { _evSizes ??= EventDat.OpSizes.Load(ProjectSettings.GlobalizePath("res://data/event-opcodes.json")); }
        catch (System.Exception e) { GD.Print($"[event] opcode table missing: {e.Message}"); return; }
        // A zone event (stepping on a trigger, a cutscene on arrival) names the player, and its script is the
        // zone actor's.
        var block = _evBlocks?.Find(b => b.EntityId == ws.EventNpcId)
                    ?? (ws.EventNpcId == ws.MyId ? _evBlocks?.Find(b => b.EntityId == EventDat.ZoneActor) : null);
        int entry = block?.EntryFor(ws.EventId) ?? -1;
        if (block is null || entry < 0)
        {
            GD.Print($"[event] no script for event {ws.EventId} of 0x{ws.EventNpcId:X} in zone {zone}; numbered prompt");
            return;
        }
        GD.Print($"[event] at {Time.GetTicksMsec()} ms running event {ws.EventId} of 0x{ws.EventNpcId:X} (zone {zone}, entry {entry}, args {string.Join(",", ws.EventParams)})");
        _evVm = new EventVm(block, entry, _evSizes, _evWorkZone, ws.EventParams) { GameValue = v => EventGameValue(ws, v), PlayerId = ws.MyId, SchedulerBusy = (who, name) => _entityRenderer?.SchedulerBusy(ws, who, name) ?? false };
        StepEventVm(ws);
    }

    private bool _cutsceneCamera;   // an event took the camera (EventVm.CameraLocked)

    private void StopEventVm()
    {
        if (_cutsceneCamera) { _cutsceneCamera = false; GD.Print("[event] cutscene camera off (event ended)"); }
        _evVm = null;
        _evWait = EventWait.None;
        _evLine = null;
        if (_menus?.Top is Vellichor.UI.Menus.EventMenu) _menus.Back();
    }

    /// Run the VM until it needs the player or the server, and act on where it stopped.
    private void StepEventVm(XiHeadless.Game.WorldState ws)
    {
        if (_evVm is not { } vm) return;
        var stop = vm.Run();
        // A scheduler the event runs plays the same way as one the server sends (EntityRenderer.RunSchedulers).
        foreach (var (caster, _, name) in vm.Schedulers)
        {
            ws.SchedulerRuns.Enqueue((caster, name, false));
            GD.Print($"[event] scheduler '{name}' on 0x{caster:X}");
        }
        foreach (var (who, toward) in vm.LookAts) _entityRenderer?.FaceDuringEvent(who, toward);
        foreach (var (who, motion) in vm.IdleMotions) _entityRenderer?.RestEntity(ws, who, motion);
        foreach (var (who, alpha, frames) in vm.Fades) _entityRenderer?.FadeEntity(who, alpha, frames);
        // An event changing the music (0x5C) writes the same slots the server's 0x00A and 0x05F do; MusicTick plays them.
        foreach (var (slot, song) in vm.MusicSongs)
        {
            if (slot < ws.ZoneMusic.Length) ws.ZoneMusic[slot] = (ushort)song;
            GD.Print($"[event] music slot {slot} = track {song}");
        }
        // An NPC opening the map (0x8D): the first value is a zone id or a negative area code (-4 and -5 in the town
        // events), the second a map index. Our map shows the current zone, so it opens for that zone or an area code.
        foreach (var (mapZone, mapIndex) in vm.MapOpens)
        {
            bool here = mapZone < 0 || mapZone == ws.ZoneId;
            if (here && _map is not null && !_map.Visible) _map.Toggle();
            GD.Print($"[event] map {mapZone} {mapIndex}: {(here ? "opened" : "another zone's map, not shown")}");
        }
        // Cutscene camera (0x46): the player loses the camera and the menu windows close, as retail does.
        if (vm.CameraLocked != _cutsceneCamera)
        {
            _cutsceneCamera = vm.CameraLocked;
            if (_cutsceneCamera)
                while (_menus?.Top is { } top && top is not Vellichor.UI.Menus.EventMenu) _menus.Back();
            GD.Print($"[event] cutscene camera {(_cutsceneCamera ? "on" : "off")}");
        }
        foreach (var (caster, _, name) in vm.MapSchedulers)
        {
            ws.SchedulerRuns.Enqueue((caster, name, true));
            GD.Print($"[event] zone scheduler '{name}' at 0x{caster:X}");
        }
        foreach (var l in vm.Lines)
        {
            string text = ZoneDialogs?.Text(_evZone, l.MessageId, l.Args, EventNames(ws)) ?? $"(line {l.MessageId})";
            string speaker = SpeakerName(ws, l.Speaker);
            ws.AddChat(speaker.Length > 0 ? XiHeadless.Game.ChatModes.Npc : XiHeadless.Game.ChatModes.Unknown, speaker, text, ws.NowMs);
            _evLine = (speaker, text);
        }
        if (vm.TextToSend is { } typed)
        {
            _bridge?.EventText(ws.EventNpcId, ws.EventNpcIndex, typed);
            GD.Print($"[event] typed text to the server: '{typed}'");
        }
        if (vm.UpdateRequested && vm.UpdatePosition is { } at)
        {
            // Facing: the script's 4096-per-turn units to the packet's 256-per-turn byte.
            _bridge?.EventUpdateAt(ws.EventNpcId, ws.EventNpcIndex, ws.EventId, (uint)vm.Result, at.X, at.Y, at.Z, unchecked((sbyte)(at.Dir / 16)));
            GD.Print($"[event] update to the server: {vm.Result} at ({at.X:0.00}, {at.Y:0.00}, {at.Z:0.00})");
        }
        else if (vm.UpdateRequested)
        {
            _bridge?.EndEvent(ws.EventNpcId, ws.EventNpcIndex, ws.EventId, mode: 1, endPara: (uint)vm.Result);
            GD.Print($"[event] update to the server: {vm.Result}");
        }
        switch (stop)
        {
            case EventVm.Stop.WaitAdvance:
                _evWait = EventWait.Advance;
                break;
            case EventVm.Stop.WaitServer:
                _evWait = EventWait.Server;
                break;
            case EventVm.Stop.WaitScheduler:
                _evWait = EventWait.Scheduler;   // polled every frame until the scheduler is done
                break;
            case EventVm.Stop.WaitInput:
                _evWait = EventWait.Input;
                _menuCtx?.CaptureNextLine(vm.InputIsNumber ? $"Type a number (0 to {vm.InputMax})." : "Type your answer.", text =>
                {
                    if (_evVm != vm) return;
                    GD.Print($"[event] input '{text}'");
                    vm.GiveInput(text.Trim());
                    StepEventVm(ws);
                });
                break;
            case EventVm.Stop.WaitChoice:
            {
                _evWait = EventWait.Choice;
                var m = vm.PendingMenu!.Value;
                string all = ZoneDialogs?.Text(_evZone, m.MessageId, m.Args, EventNames(ws)) ?? "";
                var parts = all.Split('\n');
                string prompt = parts.Length > 0 ? parts[0] : "";
                string[] options = parts.Length > 1 ? parts[1..] : new[] { "Yes.", "No." };
                GD.Print($"[event] menu {m.MessageId}: {prompt} [{string.Join(" | ", options)}]");
                _menus?.Open(new Vellichor.UI.Menus.EventMenu(prompt, options, m.Mask, n =>
                {
                    if (_evVm != vm) return;
                    GD.Print($"[event] picked {(n < 0 ? "cancel" : options[n])}");
                    vm.Choose(n);
                    StepEventVm(ws);
                }));
                break;
            }
            case EventVm.Stop.Ended:
                _bridge?.EndEvent(ws.EventNpcId, ws.EventNpcIndex, ws.EventId, mode: 0, endPara: (uint)vm.Result);
                GD.Print($"[event] event {ws.EventId} finished with {vm.Result}");
                StopEventVm();
                ws.ClearEvent();
                break;
            default:
                GD.Print($"[event] VM stopped: {vm.Fault}; numbered prompt");
                StopEventVm();
                break;
        }
    }

    /// Enter while an event's line is up: go on to the next.
    private bool AdvanceEventVm(XiHeadless.Game.WorldState ws)
    {
        if (_evVm is null) return false;
        if (_evWait == EventWait.Advance)
        {
            _evVm.Advance();
            StepEventVm(ws);
        }
        return true;
    }

    /// What a script reads from the game itself (getworkofs 0x7Fxx, per the XiEvents documentation): 0x7F0x
    /// asks about the event's entity, 0x7F8x about the player. Positions are thousandths of a yalm in the
    /// server's x, y (height), z order; facing is 4096 to the turn, where our rotation byte is 256.
    private static int EventGameValue(XiHeadless.Game.WorldState ws, int v)
    {
        bool self = ws.EventNpcId == ws.MyId;
        int Race(uint id) => ws.Entities.TryGetValue(id, out var e) ? e.Look.Race : 0;
        ws.Entities.TryGetValue(ws.EventNpcId, out var who);
        (float x, float y, float z, int dir) ent = self || who is null ? (ws.X, ws.Y, ws.Z, ws.Rotation) : (who.X, who.Y, who.Z, who.Rotation);
        return v switch
        {
            0x7F00 => (int)(ent.x * 1000), 0x7F01 => (int)(ent.y * 1000), 0x7F02 => (int)(ent.z * 1000), 0x7F03 => ent.dir * 16,
            0x7F80 => (int)(ws.X * 1000), 0x7F81 => (int)(ws.Y * 1000), 0x7F82 => (int)(ws.Z * 1000), 0x7F83 => ws.Rotation * 16,
            0x7F06 => self ? ws.MainJob : 0,
            0x7F07 => Race(ws.EventNpcId),
            0x7F08 => self ? ws.MainJobLevel : 1,
            0x7F0A => (int)ws.EventNpcId,
            0x7F86 => ws.MainJob,
            0x7F87 => Race(ws.MyId),
            0x7F88 => ws.MainJobLevel,
            0x7F8A => (int)ws.MyId,
            _ => 0,
        };
    }

    /// Names for an event's lines: the player and the NPC, and the item and count references filled from
    /// the event's numbers the same way combat and zone lines fill theirs.
    private static DMsgDecoder.Names EventNames(XiHeadless.Game.WorldState ws)
    {
        string npc = ws.Entities.TryGetValue(ws.EventNpcId, out var e) ? e.Name : "";
        return new DMsgDecoder.Names(ws.MyName, npc, false, false, Typed: TypedName, Counted: CountedName,
                                     PlayerFemale: FemaleRace(ws.MyLook.Race), Player: ws.MyName, Speaker: npc);
    }

    private int _sortSeenArrivals = -1;
    private ulong _sortDueMs, _sortZoneInMs;
    private int _sortZone = -1;

    /// Sort Auto: a few seconds after items arrive (so a burst of drops sorts once), sort the inventory.
    /// The first 15 s after a zone-in are ignored: the server lists the whole inventory then (several times
    /// over, as it answers the startup gameok resends), and no packet marks the end of that listing.
    private void AutoSortTick(XiHeadless.Game.WorldState ws)
    {
        if (ws.ZoneId != _sortZone) { _sortZone = ws.ZoneId; _sortZoneInMs = Time.GetTicksMsec(); }
        if (_sortSeenArrivals < 0 || Time.GetTicksMsec() - _sortZoneInMs < 15000) _sortSeenArrivals = ws.ItemArrivals;
        if (ws.ItemArrivals != _sortSeenArrivals)
        {
            _sortSeenArrivals = ws.ItemArrivals;
            if (Vellichor.Controls.ClientSettings.GetInt("misc.auto_sort_inventory", 0) == 1)
                _sortDueMs = Time.GetTicksMsec() + 3000;
        }
        if (_sortDueMs != 0 && Time.GetTicksMsec() >= _sortDueMs)
        {
            _sortDueMs = 0;
            _menuCtx?.SortBag(0);
        }
    }

    /// Who says a line: the entity the script names, or the NPC the event belongs to when it names one of
    /// the special actors (0x7FFFFFF0 and up stand for the event's own parties).
    private static string SpeakerName(XiHeadless.Game.WorldState ws, uint? id)
    {
        if (id is not { } who) return "";
        if (who >= 0x7FFFFFF0) who = ws.EventNpcId;
        return ws.Entities.TryGetValue(who, out var e) ? e.Name : "";
    }
}
