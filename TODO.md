> **The checkmarks below are not evidence.** They were ticked under the old standard, where an offline
> harness counted as verification. Under the in-game rule in `CLAUDE.md`, a `[x]` here means only "someone
> once believed this worked". Every one of them needs re-confirming in a live session on a real character
> against the server before it can be trusted.
>
> Verified IN GAME so far (2026-09-13), on the live server with real characters:
>
> - Login, character select, zone load from the server's zone id
> - Entity table populates and tracks (1 to 10 entities, matches XiHeadless in the same zone)
> - Inventory and gil from the server (19 items, 5,018 gil on Zzthenenfen)
> - Equipment readout (the phantom "16 items equipped" sentinel bug is gone)
> - Character position survives a round trip: two consecutive logins read byte-identical coordinates
> - Combat: target select, approach, face, engage accepted, 0x028 action packets, swing animations
> - Terrain: collision-ground fill restored, Tahrongi Canyon renders in full
> - Character is grounded and stays grounded (bodyY flat over 40s of walking)
>
> Those are DATA checks: the right values arrived and the right packets flowed. They are NOT a claim that
> the game looks correct. Nothing above has been signed off for visual correctness, and the screenshots
> taken so far still contain artifacts (an NPC rendering as a red placeholder capsule, a town interior that
> reads as enclosed). Running and walking animations have only ever been checked by an offline harness,
> never watched in game.
>
> Written but NOT demonstrated in game: wall collision (the body is now a CharacterBody3D using
> MoveAndSlide, but no character has been seen stopping at a wall).

# Vellichor client TODO

The tracked, external checklist for the client. This file is the source of truth for what is
left, not any list an agent invents in a session. See the rules at the bottom.

End goal: a full playable FFXI client against the LSB server that can run GearSwap (Windower 4)
and Ashita v4 Lua addons unmodified. Playable first, architected for addons now.

Legend: `[x]` done and verified. `[ ]` not started or partial. A `(partial: ...)` note says what
exists. A `(BLOCKED: ...)` note says what is needed from Jason before it can proceed.

---

## Phase 0. Connection and protocol

- [x] Lobby / world / map connection handshake
- [x] Blowfish + zlib packet crypto/compression
- [x] Zone-in (0x00A) and zone transition
- [x] Incoming packet dispatch framework (~30 field-parsers wired)
- [x] Outgoing packet builder (SubPacket.WriteHeader + Enqueue)
- [x] Graceful logout (0x0E7, ~40s hold)
- [x] Reconnect after a dropped map connection. The link is UDP, so a drop is silence rather than an
      error: a watchdog on LastInboundMs trips after 10s, the curtain says Reconnecting, and recovery
      re-runs the whole login (the server has already torn the session down, so there is nothing to
      resume into). Session details are remembered at login from both the UI and the auto-login path.
      Backoff waits out the session-clear window before the first attempt. VELLICHOR_LINKTEST=1 covers
      the timeout predicate and the gating, 10/10.
- [x] Live-run tooling that actually captures output (tools/live-run.sh). A live attempt this fire produced
      an empty transcript: the command piped Godot through grep, which block-buffers on a pipe, so a session
      that reached the zone load flushed one line and nothing else. That is a harness fault, not a client
      fault, and it would have repeated every time. The script redirects raw output to a timestamped log
      first and filters the file afterwards, waits out the session plus the ~40s logout on a budget, and
      escalates to SIGTERM only (never SIGKILL) if it overruns.
- [x] [live] Live login works and the earlier "failure" was diagnosed. Neither of the first two attempts
      ever contacted the server: VELLICHOR_ZONE forces the offline branch, and I had passed it alongside
      VELLICHOR_AUTOLOGIN, so the client sat in the offline harness with no exit condition. No session was
      opened, so there was never an unclean session or a cooldown. Removing VELLICHOR_ZONE gives a real
      login. tools/live-run.sh now documents that the two are mutually exclusive.
- [x] Zone-in handshake no longer dies on one transient send failure. Real bug, found by live testing and
      fixed regardless of what is causing the failures: the retry loop had the _udp.Send OUTSIDE its try, so
      a single datagram that failed to leave the machine aborted the whole enter-world even though the loop
      exists to retry. It now sends inside the try, counts the socket errors, and when it does give up says
      which of the two things went wrong: "gave up after N attempts with M socket error(s), the route is
      failing, not the handshake". Verified live: the run before the fix reported "enter world failed:
      SocketException: Network is unreachable" after one bad send; the run after it made 48 attempts,
      absorbed 16 socket errors, and reported the route.
- [ ] [live] BLOCKED ON JASON (his network, not the server software and not this client). Every live item
      below is gated on this. UDP to the map server at 172.25.75.80:54230 fails roughly half the time with
      NetworkUnreachable and the datagrams that do leave are never answered. What rules the client out:
      the reference bot at ~/Code/C#/Personal/XiHeadless, the implementation this one was vendored from,
      fails at the identical line with the identical error on the same account, and plain Python reproduces
      it with no FFXI code involved (6 of 12 sends failed in one sweep). The route is the Tailscale one:
      ffxi.network-gnomes.com is 172.25.75.80, route get picks utun4, the source address is 100.88.231.75,
      and binding to a LAN address instead (172.25.15.159 or 172.25.45.89) makes every send succeed. TCP to
      the same host is healthy on 54001, 54002, 54230 and 54231, and a closed port such as 9999 times out,
      so those are real listeners and not a proxy. No ICMP comes back at all: a datagram to a definitely
      closed UDP port (54999) never produces ECONNREFUSED, so silence on 54230 says nothing about whether
      the map server is listening. Knock-on effect worth knowing before the next attempt: because the map
      server never sees us, it never cleans up, so the accounts_sessions row from character select survives
      and the NEXT login for that character is refused with CHARACTER_ALREADY_LOGGED_IN (the 0xA2 36-byte
      0x24 error). Every character used this way is locked out until that row clears. What is needed from
      Jason is a working UDP path to 172.25.75.80:54230 from this machine.
- [ ] [live] Live-verify a real mid-session drop and recovery. Not exercised: severing a live link costs a
      five minute session-clear wait on the server, so this wants a deliberate slot rather than a
      casual test run.
- [x] Zone-change loading screen + state reset audit. A short curtain (fade, hold, fade) shows the
      destination zone name and the real swap time rather than a fake progress bar, because a swap is ~120 to
      150 ms not several seconds. VELLICHOR_ZONETEST=1 seeds state that must not cross a zone line
      (entities, shop, target, con target) next to state that must (party, inventory, gil, buffs), drives
      the real 0x00A parser, and checks all eight plus the clock/weather arrival and the curtain lifecycle.
      All 10 checks pass; the player is also re-grounded after the new collider lands.

## Phase 1. World, entities, rendering

- [x] Character model build (race / face / body / bones)
- [x] Equipment appearance on the model (worn pieces)
- [x] Weapon rendering + sheath/unsheath by category
- [x] Animation: idle/move, upper/lower split, overlay layer
- [x] BUG: locomotion played while the body faced ~90 deg left of travel. The earlier guess (a twist in the
      wlk0 clip) was wrong: idle and run carry the same -90 deg root-bone yaw, so it was a constant offset in
      EntityRenderer.HeadingOffset, which was Pi and should be Pi/2. Verified by VELLICHOR_WALKTEST=1, which
      runs all four directions and compares the rendered forward vector to the travel vector: forward, back,
      left and right all report forwardDot 1.00 (0 deg off).
- [x] BUG: played the walk clip at run speed. Clip selection prefers run0 over wlk0 in both the self and
      entity paths; VELLICHOR_WALKTEST reports clip=run0 on every leg.
- [x] Entity spawn/despawn/update parsing (0x00D/0x00E)
- [x] Camera: orbit, zoom, pan; player movement (WASD)
- [x] Radar / minimap (nearby entities, allegiance colours)
- [~] Combat animations (DONE: target hit-reaction 'rx' wired to damage events + EntityRenderer.PlayAction one-shot infra.
      TODO: ACTOR swing/cast/WS motion needs the FFXI weapon->motion-set mapping table, not present yet)
- [x] Spell/ability visual effects. The action packet's cmd_arg (the spell/ability being used) is now
      captured instead of discarded and carried on the combat event, so an impact burst can be coloured
      by the spell's real element: data/spell-elements.json holds all 923 spells, generated from
      spell_list.sql with the @ELEMENT_* macros resolved. Magic, weaponskills and plain swings get
      different burst sizes; heals read green. These are procedural bursts, not the retail DAT effects,
      whose scheduler format is still undocumented. VELLICHOR_SPELLFX=1 checks all eight elements
      against the table and that the emitters spawn.
- [x] NPC/mob idle + path animation. Server positions arrive a couple of times a second, so nodes now
      chase the reported position and turn toward the reported heading instead of snapping, which is
      what makes a patrolling mob read as walking rather than teleporting; a jump over 12y (spawn,
      warp, zone line) is still applied instantly. Looping clips also start at a per-entity phase
      derived from the entity id, so a crowd does not breathe in lockstep. VELLICHOR_NPCTEST=1 checks
      all four: 0.19y largest render step against 2y server steps, walk while moving, idle when
      stopped, and an instant 60y warp.
- [x] Weather + day/night cycle. 0x00A carries GameTime (Earth seconds since the Vana'diel epoch),
      WeatherNumber and the five MusicNum slots; 0x057 carries weather changes. A Vana'diel minute is
      2.4 Earth seconds, so the clock runs on locally between packets. SkyDriver moves the sun, tints
      the sky, and (because FFXI textures are pre-lit and render unshaded, where lights barely register)
      drives post-process exposure and saturation, which is what actually reads. 13 of 20 weather ids
      change the look, with rain/snow/sand particles anchored to the player.
      VELLICHOR_SKYTEST=1 sweeps 24 hours and all 20 ids; VELLICHOR_HOUR / VELLICHOR_WEATHER force them.
- [x] The sky is the game's sky now, not an approximation of it. FFXI does not compute its sky: every zone
      DAT carries a handful of chunks named for a time of day ("0000", "0500", "0600", "1200", "1700",
      "1800", "2100") holding that hour's sun colour, ambient colour, fog colour, fog distance and a
      seven-stop sky gradient, and the client blends between them. Vellichor.Dat/ZoneLighting.cs decodes
      them and SkyDriver blends between the two keys either side of the current hour, wrapping through
      midnight. The field meanings were established by reading the same offsets across every hour and
      checking they tell the right story rather than merely looking like colours: the sun is pure black at
      "0000", turns warm (220, 214, 169) at "0600" over warm fog (120, 103, 71), and the "1200" gradient is
      the blue ramp (85, 120, 191) down to (45, 49, 125) while "1800" is red-orange (151, 102, 83) over
      violet. Clear weather now also hazes the far field at the zone's OWN distance (396 yalms in Ronfaure)
      instead of having no fog at all, so the density comes from the table rather than another hand-picked
      number. Deliberately NOT changed: post-process exposure, which is what actually reads on pre-lit
      unshaded terrain and is already tuned. VELLICHOR_LIGHTTEST=<zone> passes 7/7 with assertions only a
      real table can satisfy, and VELLICHOR_SKYTEST gained a check that the colours the driver sets match
      the table decoded from the DAT, 4/4 hours.
- [x] Kept the weather assertion honest while doing it. "N of 20 weather ids change the sky" counted ids
      with any fog at all, and once clear weather grew its own fog that would have been all twenty, reading
      as an improvement while proving less. It now counts ids that differ from the CLEAR baseline, and still
      reports 13 of 20 with 10 distinct fog levels.
- [x] Surveyed the zone DAT container properly, which had been treated as "MZB and MMB" and is much more.
      Southern San d'Oria's file holds thirteen chunk types: type 5 "entd" is 602 decorative emitter
      placements tagged "emlc"/"eml0", type 7 is door open/close pairs, type 25 "pttm" is 57 path or timing
      records, type 33 binds named effects ("effect/light2", "moon/moonshap"), type 47 is the per-hour
      lighting table above, type 54 is a single "RID" chunk of 74 fixed 64-byte records that reads like a
      region or trigger table, type 61 is 848 chunks whose payload opens "SeSep" and whose names are things
      like "open", "clos", "9021", which makes it the zone's SOUND EFFECT binding table, and type 74 is
      "RAB" animation data present only in zones that need it. None of them is the event script.
- [ ] Ambient sound, music, SFX. Still BLOCKED on files only Jason has, but the shape of the gap is now
      known rather than assumed. FFXI keeps music in sound/win/music/data/*.bgw and effects in *.spw, and
      the corpus here is a DAT-only extraction (ROM..ROM9 plus FTABLE/VTABLE, 10 GB, no sound directory).
      The client side is ready: 0x00A's MusicNum[5] is parsed into WorldState.ZoneMusic (day, night, solo
      battle, party battle, mount), so wiring playback is short once the sound folder is available.
      NEW: part of the sound data IS in the DATs after all. Chunk type 61 in every zone file is a sequence
      whose payload opens with the tag "SeSep" followed by a u32 that is the sound's id, and that id is the
      chunk's own name in decimal (chunk "9021" carries 0x233d = 9021). Southern San d'Oria has 848 of
      them, named things like "open", "clos" and four-digit ids, which makes this the zone's sound-effect
      sequence table. So what is missing is the waveform and music files the sequences reference, not the
      per-zone wiring. Need the sound/ tree copied next to the ROM dirs, or a path to the full install.
- [x] LOD / draw-distance tuning: measured, not needed. VELLICHOR_PERF=<seconds> samples frame time and
      the render counters. Four zones (West Ronfaure 8,118 instances, Windurst Woods, Bastok Mines,
      Tahrongi Canyon) all hold a vsync-locked 8.33 ms median AND p95, with 94 to 158 draw calls and
      150 to 209 MB of video memory. The zone loader merging geometry per texture is what makes the
      instance count irrelevant. The only slow frame is the load itself (~145 ms), which the zone
      curtain already covers. Adding visibility ranges would be speculative work against a
      non-problem; revisit if a zone ever measures worse.

## Phase 2. Core play actions (the verb layer)

- [x] Engage / disengage auto-attack (0x01A)
- [x] Cast magic menu (0x01A cat 3)
- [x] Job abilities menu (0x01A cat 9), job/level filtered
- [x] Weapon skills menu (0x01A cat 7), weapon/TP gated
- [x] Use item (0x037)
- [x] Equipment display + gear swap (0x050)
- [x] Inventory (main bag) display
- [x] Shop buy (0x083)
- [x] Shop sell, 2-step appraise/confirm (0x084 / 0x085)
- [x] Chat channels: say / shout / party / linkshell / linkshell2 / yell / tell
- [x] Status-effect display + cancel (0x0F1)
- [x] Emotes + sit (0x05D / 0x0EA)
- [x] Rest / heal (0x0E8)
- [x] Check / con a target (0x0DD)
- [x] Targeting: cycle (Tab), click-to-target, click party member
- [x] Config / rebindable keybinds (persisted to user://keybinds.cfg)
- [x] Ranged attack / shoot flow (0x01A cat 0x10), gated on a ranged weapon; server enforces ammo
- [x] Sub-target cursor for beneficial spells (ally-target spells open a self+party picker; casts on choice)
- [x] Server-driven recast timers (0x119 ABIL_RECAST parsed; ability menu prefers it, client clock as fallback)
- [x] Buff display as icons. The earlier premise was wrong and that is why this sat blocked: corpus/ROM/280/15
      .DAT was taken for a status-icon sheet, but it is the SPELL AND ABILITY sheet, which is exactly why only
      24 of 635 status ids matched by name. FFXI ships no separate status sheet. The icon an effect shows is
      the icon of the spell that causes it, so Stoneskin borrows "stoneski" and Paralysis borrows "paralyze".
      Also ruled out along the way: "ustatshd" in file 39542, which sounds right, is the party and social flag
      set (leader, GM, seeking party, bazaar), not effects. Vellichor.Dat/StatusIcons.cs now carries a status
      id to spell-family table covering the 36 icons that account for the everyday buff bar (protect, shell,
      haste, regen, refresh, blink, stoneskin, aquaveil, phalanx, reraise, sneak, invisible, deodorize, the
      whole en-spell and bar-spell families, gain, boost, spikes) and the common debuffs (poison, paralysis,
      blindness, silence, slow, weight, bind, sleep, stun, dia, bio, addle, rasp, flash, petrification). The
      HUD draws them as a wrapping 11-wide grid; anything unmapped still shows as a name underneath, so no
      effect is ever silently dropped. VELLICHOR_BUFFTEST=<ids> reports coverage and PASSES 18/18 mapped with
      both deliberately unmapped ids falling back to names; screenshot confirms two rows of real icons.
- [x] Job-ability buff icons (Berserk, Defender, Sentinel, Provoke, the Corsair rolls, the Puppetmaster
      maneuvers and the rest). The jobabi group names its icons by ABILITY id rather than by name, which is
      why matching on names found nothing. The numbering fell out once both ends were checked: the 137 icons
      run jobab_10 to jobab146 with no gaps, and the server's job abilities run 16 to 152, so icon = ability
      id minus 6, pinned at both ends (Mighty Strikes is ability 16 and icon 10, Formless Strikes is ability
      152 and icon 146) and abilities above 152 postdate the sheet. Each effect is then matched to the
      ability of the same name, adding 84 rows for a total of 118 icons. Verified: 46/46 requested effects
      resolved, 0 broken, and a screenshot shows 22 distinct hexagonal ability icons in the bar. Caveat
      recorded honestly: the minus-6 offset is inferred from the endpoints, not confirmed icon by icon,
      because a 32x32 DXT3 icon is not legible enough to name on sight.
- [x] Target-of-target readout. The earlier note was wrong that the field does not exist: BtTargetID sits
      at 0x2C of the entity-update packet, after Flags0..Flags3, and is present whenever the HP block is.
      Now parsed onto Entity.BtTargetId and shown as an arrow line under the target readout, resolving
      the id to a name when that entity is in zone. CAVEAT, and it is a server-side one: LandSandBoat
      never assigns the field (entity_update.cpp declares it, char_update.cpp sets it to 0 with a TODO
      saying claim status is not tracked for players), so it reads 0 against this server and the line
      stays hidden. VELLICHOR_TOTTEST=1 feeds a real 0x00E with the field set through the actual parser
      and confirms both the offset and that the surrounding HP block still parses.

## Phase 3. NPC interaction, events, dialog (the current wall)

- [x] Talk to NPC (0x01A cat Talk) + escape an event (0x05B) so you never soft-lock
- [x] Event start parsed for id only (0x032/0x033/0x034)
- [x] Dialog-string DAT decoder. Format recovered from the shipped tables and written up in
      docs/dmsg-format.md: whole file XOR 0x80, u32 header, then a u32 offset table whose first entry
      doubles as the table length so count = (offsets[0]-4)/4, each entry a 4-byte header then text
      with FFXI's inline control codes and 0x00 padding. Vellichor.Dat/DMsgDecoder.cs implements it;
      VELLICHOR_DMSGTEST=1 decodes two real files and passes 6/6, including a 15,869-entry table with
      readable text in 15,419 of them. Also censused the install: 948 d_msg files, 188 English (ids
      6500-6666, 68511-68543, 85615-85634), 478 French, 279 German.
  (BLOCKED: needs the DATs in hand + a known-good reference to verify against)
- [x] One-liner NPC messages shown, end to end from the wire to the chat window. The last missing piece was
      which dialog file belongs to a zone, and it turned out to be arithmetic after all, just not on the id
      anyone would try first: file id = 6420 + zoneId. Established, not guessed. The server's own
      scripts/zones/<Zone>/IDs.lua files give each zone a fingerprint of (entry index, exact text) pairs that
      only its own table can satisfy, so VELLICHOR_DMSGMAP scores every fingerprinted zone against the single
      file the rule predicts: 246 of 251 zones matched at least one line and 125 matched every line. Built on
      that: four opcodes carry a message NUMBER and no text (0x036, 0x027, 0x043 share a layout; 0x02A puts
      four numeric params in front of the ids), so one parser reads both shapes into a WorldState queue, and
      the game layer drains it and resolves each through Vellichor.Dat/ZoneDialog.cs. VELLICHOR_DIALOGTEST=1
      builds real 0x036 and 0x02A packets, runs them through the real dispatch and the real DATs, and passes
      6/6 on lines from three zones.
- [ ] Zone dialog for zone ids above 255 (Adoulin and later). Harder than it looked, and the reason is now
      understood rather than guessed at. The English zone bank block is exactly 6420-6675, 256 files for
      zones 0-255, and scoring EVERY d_msg file in the install (928 of them) against the zone fingerprints
      puts 78 of the 169 matches at delta 6420 and nothing else at a consistent delta. Two candidate high
      blocks do exist, 68511-68543 (33 files) and 85613-85634 (22 files), sized about right for zones 256
      and up, but nothing identifies which zone each holds: every one scores 2 of 3 against the same zone
      on the same two generic system lines. The reason is that the lines the server references for those
      zones are not in the banks at all. "Hi there, pioneer!", which Western Adoulin's own IDs.lua names at
      index 9876, appears NOWHERE in the corpus, and the shop line at index 9851 turns up only in file 7039,
      a 550-entry table far too small to be that index. So Adoulin-era dialog is event text, not bank text,
      and matching it needs the event script route rather than another arithmetic base. Also worth keeping:
      6164-6419 is a full 256-file block of the same shape in another language, and base 56285 is the French
      set, so the per-zone-per-language layout is confirmed from three directions.
- [x] Inline parameter substitution in dialog text, for numbers. The control codes were recovered by lining
      real entries up against the server's IDs.lua comments for the same indexes, so each placeholder is
      matched to text already known to belong there: 0x07 is the line break (not 0x0A), 0x0A followed by a
      slot index inserts a number from the packet, 0x1F sets colour, 0x11 inserts a name, and 0x01 0x05 plus
      a type byte is a typed reference (0x23 item, 0x33 key item). Written up in docs/dmsg-format.md. The
      decoder now fills the numeric slots, so GIL_OBTAINED renders "Obtained 1,234 gil." from a real 0x02A
      packet; VELLICHOR_DIALOGTEST covers it and passes 8/8.
- [x] The bracketed selectors in dialog text. Earlier this looked unsolvable because one indexing rule could
      not cover both "[day/days]" (which wants the first option when the value is 1) and
      "[/January/February/...]" (which wants index 12 for December). The answer is that they are two
      different codes, which only showed up after dumping every entry in a zone bank that carries a bracket
      group: 0x0C followed by a slot picks the option the value indexes counting from zero, and 0x7F 0x92
      followed by a slot is the plural form, option 0 when the value is 1 and option 1 otherwise. Both are
      implemented, with the group left fully visible when no arguments were supplied so a message rendered
      without its numbers is never silently wrong. VELLICHOR_DIALOGTEST now covers singular, plural and
      by-value selection and passes 14/14; VELLICHOR_DMSGTEST still passes 6/6.
- [ ] Event-script interpreter (VM) to render cutscene dialog + menu choices. Still the biggest single piece
      of work left, and the first step is finding the scripts, which has NOT happened yet. Ruled out so far,
      so none of it is searched again: the zone geometry file (100 + zoneId), the dialog bank (6420 +
      zoneId, pure d_msg text), the 0x032 and 0x033 packets (an event number and up to four 16-byte string
      parameters, no script and no text), and the global system table (file 7031, which is where 0x009 and
      0x053 number into). Structural searches also came up empty: contiguous 256-long runs of file ids turn
      up exactly one, base 56285, which is the FRENCH dialog set, and a sweep for "u32 count then that many
      increasing u32 offsets" across every file in the install found zero candidates in either the plain or
      the XOR 0x80 view.
      NEW this fire, and the most useful thing to build on: the zone DAT is a much richer chunk container
      than "MZB and MMB". A census of Southern San d'Oria's file shows thirteen distinct chunk types, and
      two of them appear exactly ONCE per zone. Type 54 is a chunk tagged "RID" holding 74 fixed 64-byte
      records of floats and four-character tags, which reads like a region or trigger table. Type 74 is
      tagged "RAB" and only appears in zones that have the relevant entities. Type 33 chunks name effect
      bindings by group and name ("effect/light2", "moon/moonshap"), and type 47 chunks are named by
      TIME OF DAY ("0000", "0500", "1200", "1800", "2100") and hold RGB triplets plus a float, which is
      almost certainly the zone's per-hour lighting and fog table. None of those is the event script, but
      the event data is far more likely to be another chunk type in this same file than a separate file,
      and types 5, 25, 61 (602, 57 and 848 chunks in one zone) have not been looked at yet.
- [x] Real bug found offline, in the escape packet every NPC interaction depends on. 0x05B carried the event
      id in the field called EventNum, but the server reads EventPara and validates the reply with
      isInEvent(PChar, EventPara). EventNum is the ZONE id, which is how the server itself fills the pair in
      when it sends 0x032 and 0x034. With the id in the wrong field every escape failed validation, and
      because validation happens before the zone script ever sees the packet the only symptom is a character
      stuck in an event with no movement and no menus. The placement now matches
      XiHeadless/Capabilities/Events.cs, which is live-proven: the map server's own rejection text
      ("Event ID mismatch 30000 != 368") is quoted in Game/NewCharCutscene.cs. VELLICHOR_EVTFIELDS=1 runs
      both event starts through the real parser and reads the escape packet back field by field, 9/9.
- [x] Answering an NPC option menu. While an event is running a bare number key 0-9 sends that option as a
      mode 1 mid-event reply and Esc still ends the event. The option TEXT is not available (it lives in the
      event script, which is the open item below), so the prompt offers the choices by number and says
      exactly that rather than pretending to know them. The number is what the server acts on either way: it
      validates against the event id and hands the option straight to the zone script, so a quest branch
      taken by number is the branch a labelled menu would take. Screenshot confirms the prompt.
- [x] Audited every outgoing packet's field offsets against the server's own c2s headers, and built
      tools/packet-offset-audit.py so it can be re-run rather than re-done. It parses GP_CLI_PACKET out of
      the server tree (116 layouts, bitfields, unions and enum-typed fields included, since mis-sizing any
      of those shifts every offset after it) and checks all 38 packet builders in this client. Result:
      clean, so the 0x05B event id was the only one of its kind. The tool is proved rather than trusted: fed
      two deliberately broken builders it reports both, one landing mid-field and one past the end of the
      struct. Its limit is stated in its own docstring, that it cannot catch the right size written to the
      wrong field, which is exactly what the 0x05B bug was, so it covers the mechanical half only.
- [x] Mirrored the offset audit on INCOMING packets, as tools/packet-read-audit.py. Worse failure mode than
      the outgoing side, since a bad read is never rejected, it just shows the player a wrong number. It maps
      each opcode to its parser through the switch in PacketParsers.DispatchInner, scans that method's reads,
      and checks them against the server's s2c struct. Making it trustworthy took three fixes, each of which
      would otherwise have produced confident nonsense: plain "enum NAME : uint8" is as common as
      "enum class" and the server uses uint8 alongside uint8_t; structs declared in the same header are
      sized by walking their own fields rather than skipped; and a field that is itself a struct or an array
      is a REGION, so reading a member inside it is normal and must not be flagged. One more case needed
      care: a parser serving several opcodes branches internally (GroupMember handles 0x0DD and 0x0DF, whose
      HP byte sits at a different offset in each), so a read counts as correct if it fits ANY of that
      method's layouts, and if one of those layouts is unreadable the method is skipped rather than judged
      against the wrong branch. Result: 113 usable layouts, 30 parsers audited, clean, 9 skipped each with a
      named reason. Proved rather than trusted: fed a read at a nonsense offset it reports it.
- [x] Closed the read audit's blind spot by hand: 0x00D, 0x00E, 0x037 and 0x028 have no PacketData struct
      the tool can read, because the server builds them field by field in char_update.cpp,
      entity_update.cpp and char_status.cpp (0x028 is bitpacked by design and is already covered by its own
      12/12 decoder test). Those are the four packets that matter most, so they were read against the
      server's builders line by line. 0x00E and 0x037 came out correct in every field, including the two
      bit-shifts in 0x037 (hpp at bits 16-23 of Flags0, GmLevel at 29-31). Three real bugs came out of the
      other two, all of them invisible offline and none of which live testing had reached:
      1. A PC's appearance was read at the NPC offset. GP_SERV_CHAR_PC puts CostumeId, BallistaInfo,
         CustomProperties, PetActIndex, MonstrosityFlags, ModelHitboxSize and three flag words between the
         claim target and the model, so GrapIDTbl sits at 0x48 for a PC and 0x30 for an NPC. Reading a PC at
         0x30 took its costume id and custom properties as race, face and gear. The anchor that pins 0x48 is
         the PC name at 0x5A, which is live-verified, and 0x5A minus the 18-byte table is exactly 0x48. A PC
         also has no size field there: the server puts it in Flags1.GraphSize, bits 9-10 of Flags1@0x20.
         This would have shown as every other player rendering with garbage gear, and it had never shown
         because a live session has never had a second player in it.
      2. Status effect ids above 255 were all wrong. 0x037 stores only the LOW BYTE of each id in
         BufStatus[32], with two more bits per slot in BufStatusBits@0x4C (bit 2i adds 256, bit 2i+1 adds
         512, per the server's own packing). Every Corsair roll, every Puppetmaster maneuver, Aftermath and
         the en-spell II line decoded as a different effect entirely, which also meant the icon table
         finished earlier today was showing the wrong icon for all of them. StatusIcons is now ushort and
         both halves are recombined, in this repo and in XiHeadless, which carried the same bug.
      3. The claim target at 0x2C was read under UPDATE_HP, but the server writes it under UPDATE_STATUS.
         It happened to work because the server keeps one packet buffer per entity and the old value
         survives, which is luck rather than a guarantee.
      VELLICHOR_PCFIELDS=1 covers all three and passes 8/8; VELLICHOR_TOTTEST now also asserts the negative,
      that the claim field is NOT read when UPDATE_STATUS is absent, and passes 3/3.
      The five parsers the tool skipped for lesser reasons were checked the same way and are all correct:
      0x061 CLISTATUS (hpmax@4, mpmax@8, mjob@0x0C, exp@0x10/0x12, BindZoneNo@0x4A, nation@0x50, every
      offset summing cleanly through bp_base[7], bp_adj[7] and def_elem[8]), 0x0AA MAGIC_DATA (a flat
      128-byte table at 4), 0x0AE MOUNT_DATA (8 bytes at 4), 0x08D JOB_POINTS (all four bit widths in
      jobpoint_t match: index:5, job_no:11, next:10, level:6) and 0x04C AUC (Result@6, and ItemNo@12 is
      correct for the bid variant of the GP_AUC_PARAM union, which is the one we send).
- [x] Semantic pass over the parsers the offset tool already passes, checking each read against the RIGHT
      field rather than merely a field of the right size. Sixteen more parsers read against the server's own
      structs: 0x01E, 0x01F, 0x020 (item), 0x017 chat, 0x029 battle message, 0x057 weather, 0x0F4 widescan,
      0x062 skills, 0x115 fishing, 0x105 bazaar, 0x01B job info, 0x08C merits, 0x08D job points, 0x06F
      synthesis, 0x0DC party invite and 0x061 status. Every offset and every bit width checks out, including
      the ones that are easy to get wrong: jobpoint_t's index:5/job_no:11/next:10/level:6, the 0x0F4 widescan
      bitfield, and 0x062's skill table starting at 128 after CommandRecast[31]. One real bug: the merit
      mode flag was read from bit 14, which is xpCappedOrMeritMode, when meritModeEnabled is bit 15.
- [x] Buff durations, which the client previously had no source for at all. Found while auditing 0x063
      MISCDATA, which is a tagged union on a type at offset 4 and has a variant nobody had looked at: type
      0x09 STATUS_ICONS carries FULL-WIDTH effect ids at 8 and an expiry per slot at 72. That makes it a
      strictly better source than 0x037, which splits an id across two places and carries no timing at all.
      The expiry needed care: the server builds it as (seconds left + its Vana'diel timestamp) * 60, which
      does not fit in the 32 bits it is sent in, and the server's own comment says the client is expected to
      correct the overflow. Widening to 64 bits first makes every timer read as absent; the subtraction has
      to be done in wrapping unsigned arithmetic so the overflow cancels. The Vana'diel timestamp is unix
      time minus a fixed epoch, so no clock from the server is needed. Countdowns now draw on the buff icons
      as retail does, in seconds, minutes or hours, and an untimed effect shows no number rather than an
      invented one. VELLICHOR_PCFIELDS passes 12/12 and a screenshot shows 42, 12m, 24m, 47m, 59m and 1h on
      real icons with the untimed slot correctly blank.
- [x] Kept the outgoing audit honest. Adding inbound test fixtures made tools/packet-offset-audit.py report
      the FIXTURES as client bugs, because they called SubPacket.WriteHeader and the tool reads every call to
      that as a packet this client sends. The fixtures now write their own header through a clearly named
      helper, which is also the truer description: they are building server packets, not client ones. Both
      audits are clean again, 38 outgoing builders and 30 incoming parsers.
- [x] Pinned the position axis convention, which is correct but fragile and has already cost one live
      debugging session. The server writes the character's position at the same three offsets in the zone-in
      packet and in an entity update (x, then loc.p.y, then loc.p.z), but the two parsers land them in
      DIFFERENT WorldState fields: an entity takes Y from the second and Z from the third, the self takes Z
      from the second and Y from the third. The conversion to Godot compensates, and the outbound position
      packet compensates again in the other direction, so the whole arrangement works. It is also exactly
      what breaks when someone tidies one of the three halves. VELLICHOR_AXISTEST=1 now holds all three in
      place: the same wire bytes read as the self and as an entity must land at the same point in the world,
      and a Godot point pushed out through the outbound convention and read back from a zone-in must return
      to itself. Writing that second check the obvious way FAILED, and correctly so: GodotToSelf and
      SelfToGodot are deliberately not inverses, and only the full loop through the wire means anything.
      Left the convention alone rather than unifying it, since the refactor would touch the movement path
      and live verification is blocked.
- [x] Party list shows real names and jobs. The audit turned up two fields the server has been sending all
      along and nothing was reading: 0x0DD GROUP_LIST carries the member's four job bytes at 34 and a
      16-byte Name at 40, and 0x0DF GROUP_ATTR carries the same four jobs at 32 and no name, the offsets
      differing for the same reason the HP byte does (0x0DD has a four-byte GAttr and the name block that
      0x0DF lacks). The panel used to fall back to "Member 3E7" with no job, and it fell back hardest in the
      case that matters most: an out-of-zone member has no entity to look the name up from. The name now
      comes off the party packet itself, and a 0x0DF update deliberately leaves it alone rather than
      blanking it, since those arrive far more often. VELLICHOR_PCFIELDS covers both layouts and passes
      18/18; the screenshot shows Vaughnn WAR75/NIN37, Lola WHM73/RDM36 and a dimmed out-of-zone
      Zeke DRK71/WAR35.
- [x] Delivery box no longer reports refusals as successes. 0x04B PBX_RESULT was being read as "the server
      only answers a successful action", and the comment in this repo said so outright. It is not true: the
      server answers a failed action too, with Result@12 set to an error message id instead of 0x01, and its
      own source says as much ("success: 0x01, else error message"). Every refused Set was therefore
      confirmed as sent. The ack is now raised only on success and the raw result is kept alongside it, so a
      caller can tell a refusal from silence. Ported to XiHeadless, which is where this actually bites: its
      Delivery waiter now returns false immediately on a refusal for the action it asked about, instead of
      returning true on a send that never happened. VELLICHOR_PCFIELDS covers success and refusal and passes
      21/21.
- [x] Finished the semantic sweep over the remaining parsers. 0x03C shop list (GP_SHOP is 12 bytes: price,
      item, index, then the two later fields), 0x03D sell reply, 0x050 and 0x04F equip, 0x056 quest log
      (Data[8] then Port@36), 0x0DD and 0x0DF party (both HP and job offsets), and 0x04B above. Everything
      except 0x04B was already correct.
- [x] The two most common things the server says to a player are now rendered. 0x009 MESSAGE has 58 call
      sites in the server and 0x053 SYSTEMMES has 27, and neither was parsed at all, so every "You are not
      the party leader", "Event skipped", "You must wait longer to perform that action" and the fifty-odd
      others simply never appeared. Both number into a GLOBAL table rather than any zone's dialog bank,
      which is why the zone-bank work did not already cover them. That table is file 7031, found by content
      rather than guessed: it is the only d_msg in the install whose entries line up with the server's
      MsgStd enum, scoring 5 of 5 on the ids checked (38, 89, 117, 21, 36) and holding 325 entries. The
      existing message queue carries them with a flag for which table to use, so nothing was duplicated.
- [x] Fixed a decoder bug the system table exposed: a colour code leaked a character into every line it
      opened. 0x1F takes an argument byte and that byte is frequently printable (0x7B is "{", 0x79 is "y"),
      so skipping only the marker put a stray brace on the front of the text. Nearly every entry in the
      system table opens with 1F 7B, which is how it became obvious. Written up in docs/dmsg-format.md.
      VELLICHOR_DIALOGTEST passes 20/20 and VELLICHOR_DMSGTEST still passes 6/6.
- [ ] Labelled NPC option menus, which need the event script decoded (see the event VM item). Until then the
      numeric picker above is the whole of it.
- [x] Combat messages render, which is the other half of "why did nothing happen". 0x029 BATTLE_MESSAGE has
      113 call sites in the server, more than any other packet, and 0x02D BATTLE_MESSAGE2 has 11; 0x029 was
      parsed only for skill-ups and /check replies and its text was never shown, and 0x02D was not parsed at
      all. They number into a THIRD bank, the combat table, file 7027 with 1,023 entries, found by content
      the same way as the system table (match on "skill rises" at 38, "no effect on" at 75, "gains the
      effect of" at 186). The 0x029 header declares that field's type as MsgStd, and that is wrong: every
      call site passes a MsgBasic value, so trusting the declared type would have rendered the wrong line
      every time. The two packets also order their fields differently from each other, 0x02D putting the
      ActIndex pair BEFORE Data/Data2 and 0x029 after. Written up in docs/dmsg-format.md, which now
      describes all three banks and how each was pinned.
- [x] Bag capacities and the end of an inventory listing. 0x01C ITEM_MAX carries all eighteen container
      sizes twice, once as bytes for the PS2 and once as 16-bit values, and the wide table is the one to
      read since the byte one saturates. 0x01D ITEM_SAME is the server saying a listing is COMPLETE, which
      is not the same as a bag being empty and is the difference between "you have nothing" and "we have
      not been told yet". Neither was parsed. VELLICHOR_DIALOGTEST covers both and the whole suite passes
- [x] The bag menu uses both. The title reads against the container's real capacity ("Inventory (15/80)")
      instead of a bare count, and an empty bag now says either "(empty)" or "(waiting for the server)"
      rather than hedging with "empty / not yet received", because the client can finally tell the two
      apart. Screenshot confirms it.
- [x] The ability and weapon-skill menus now list what the character ACTUALLY knows. 0x0AC COMMAND_DATA is
      32 call sites in the server and was not parsed: it carries four bitmaps, WeaponSkills[64]@4,
      JobAbilities[64]@68, PetAbilities[64]@132 and Traits[32]@196, in the server's own addBit layout (bit N
      of byte N>>3). Both menus were inferring their contents from job and level, which misses everything
      granted by merits, job points and quests and includes things the character was never given. They now
      prefer the bitmap and keep the inference as the fallback for before the packet arrives, because an
      empty bitmap and "knows nothing" look identical and are not the same thing. The offline demo has no
      0x0AC, so the abilities screenshot also confirms the fallback path still works.
- [x] The local character's model follows its gear now. 0x051 GRAP_LIST carries GrapIDTbl[9] and the server
      sends it every time the appearance changes, which is the ONLY way the local player learns about a gear
      swap after zone-in; without it the model kept whatever it wore when it zoned in no matter what was
      equipped. That matters for a client whose point is running a gear-swapping addon. The same table also
      rides the zone-in packet, so there is one decoder and both callers use it, and it still REJECTS a
      table whose slot tags are absent rather than decoding whatever bytes it finds as a face, which is what
      makes scanning the zone-in packet for it safe. VELLICHOR_DIALOGTEST covers all of it and passes 34/34;
      both packet audits stay clean.
- [x] Player-to-player trade works both ways. All four inbound packets were unhandled, so a trade request
      from another player was simply invisible: 0x021 is the request, 0x022 carries the state (Start opens
      the window, Make is the partner confirming, MakeCancel un-confirms, Cancell and every error end it),
      0x023 is each slot of what THEY put up and 0x025 is the server confirming what WE put up, which is the
      only authority on our own offer since a send can be refused. The three outgoing packets already
      existed and were correct, so nothing was rewritten: I wrote a second copy of all three by reflex,
      noticed the compiler complaining about duplicates, deleted mine and kept named Kind constants next to
      the originals instead. The HUD shows one prompt line, shared with the party invite so two banners can
      never overlap, naming the partner and listing what they have offered, and Y/N accept the request and
      then confirm or cancel the contents. VELLICHOR_DIALOGTEST walks the whole state machine including the
      cancel-clears-everything case and passes 39/39.
- [x] Offering your own items into an open trade, and a correction to how I did it. A TradeMenu and a
      TradeOfferMenu already existed, wired to the three outgoing packets; I did not look first and added a
      second way to do it on the item menu, which is the same reflex that produced duplicate trade senders
      an hour earlier. Both duplicates are deleted. What the existing path genuinely lacked was the trade
      SLOT: it used a local counter that incremented per offer and reset on cancel, which drifts the moment
      the server refuses an offer and has no way to know the real state of the window. It now takes the
      first free slot out of WorldState.TradeMine, which only 0x025 fills, so it is the server's own view.
      The HUD line shows BOTH sides, since a trade where you can only see what the other person put up is a
      trade you should not be accepting. VELLICHOR_TRADEDEMO=1 stages an open window and the screenshot
      shows "they offer: Fire Crystal, Ether x3   you offer: Instant Warp x12".
- [x] Key items. 0x055 SCENARIOITEM was unparsed, so the client had no idea what the character held, which
      is a visible gap on its own and a hard blocker for quests. The server sends one 512-bit table at a
      time with the table index in the packet and there are eight of them, so an id is table * 512 plus the
      bit. Both lists are kept: keyList is what you HOLD and seenList is what you have EXAMINED, and a few
      quests check the second separately. Names come from a new data/keyitem_names.json generated from the
      server's own key_item enum, 3,204 of them. A Key Items entry on the main menu lists what you hold,
      sorted, with the examined state in the detail pane. VELLICHOR_DIALOGTEST covers the bit layout and
      that a second table does not clobber the first, 52/52; the screenshot shows six real key items.
- [x] The delivery box lists its contents. The menu's own comment said the item-list replies were not
      parsed, so it could only fire commands blind, with a hard-coded "Get item from slot 0" because
      nothing knew what was in any slot. There is no separate listing packet: the LONG form of 0x04B (0x58
      bytes, the same opcode as the ack) carries one slot per packet. Inside the union at 16 the layout is
      Stat@16, a sixteen-byte name at 20 (the sender for the incoming box and the recipient for the
      outgoing one, the server writing whichever applies into the same bytes), ItemNo@48 and Stack@56, and
      it closes on two independent checks: the struct's own "padding22" field name puts ItemNo two bytes
      ahead of it, and 60 plus the 28-byte tail is exactly the 0x58 size the server sets. Both boxes are
      kept separately. The menu now lists each parcel with its sender and takes it out of the box when
      selected. VELLICHOR_DIALOGTEST covers the layout, the two boxes not writing into each other, and a
      slot with no item id emptying that slot, 56/56; the screenshot shows two real parcels.
- [x] Party members' status effects are on screen. 0x076 GROUP_EFFECTS was unparsed, so nothing anywhere
      showed that the healer was silenced, which is the whole basis of playing a support job. Members[5]@4
      at 48 bytes each, UniqueNo@0, Bits@8 and Buffs@32-bytes@16 within the entry, and 4 plus 5 times 48 is
      244, the size the server's own comment names. It uses the SAME split encoding as our own 0x037 (low
      byte per slot, two high bits each), so the recombination was pulled out into one decoder that both
      call: getting that wrong in one place and right in the other would be worse than getting it wrong in
      both. The party panel draws each member's effects as half-size icons under their bars, showing only
      the ones the sheet has rather than blank squares for the rest. VELLICHOR_DIALOGTEST covers the
      48-byte stride, an id past 255 and the empty member slots being skipped, 60/60; the screenshot shows
      Vaughnn carrying Protect, Haste and Silence.
- [x] Currencies. The server sends nearly two hundred of them across 0x113 and 0x118 and neither was
      parsed, so conquest points, sparks, bayld, cruor and every seal were invisible. Transcribing that many
      offsets by hand would have been a hundred chances to be quietly wrong, so the field table is GENERATED
      from the server's own headers into data/currencies.json and the parser walks it, which also means it
      can be regenerated when the server adds a currency. Only non-zero entries are kept: a screen listing
      two hundred zeroes is not a screen. Names are the server's field names title-cased, since that is the
      only name these actually have. VELLICHOR_DIALOGTEST checks a signed currency, a 16-bit one, that a
      zero is left out and that the second block lands separately; the screenshot shows five.
- [x] The treasure pool works. After a party kill the drops land in ten shared slots and every member lots
      or passes, and neither packet was parsed, so the pool was invisible and nothing could be lotted.
      0x0D2 TROPHY_LIST is one slot (quantity@4, what dropped it@8, item@16, slot@20) and 0x0D3
      TROPHY_SOLUTION is the lot results (current high roll@14, whoever just acted@8, their roll@18,
      slot@20, the leader's name@22). The server calls the pool the "trophy" list, which is why it did not
      turn up when searching for loot. One thing needed care: the server RE-SENDS a slot as lots come in, so
      a re-listing of the same item must keep the lots already recorded on it or the screen flickers back
      to blank on every roll. That case is in the harness. Lotting and passing go out on 0x041 and 0x042,
      which carry no roll value because the server rolls for you. Menu shows each item with your lot, the
      current high roll and who holds it, which is the only thing that decides whether lotting is worth it.
      VELLICHOR_DIALOGTEST 75/75; screenshot shows three pool items mid-lot.
- [x] Records of Eminence. 0x111 ROE_ACTIVELOG carries all 64 slots at once, each a packed u32 of Id:12
      and Count:20, and it was unparsed so the objectives a character had taken were invisible. The whole
      set REPLACES what was there rather than merging: an objective that drops off the list is gone, and
      merging would leave it on screen forever, which the harness checks explicitly along with both fields
      at their maximum. Names come from the comment the server's own record table carries on each entry,
      which is the only place they exist, generated into data/roe_names.json (1,118 of them). Screenshot
      shows three taken objectives with progress.
- [x] Job emotes, which could not be sent at all. The emote packet has a Param field and the client never
      wrote it, so the one emote that needs it was unreachable: the job emote is emote number 74 with
      Param set to 0x1E plus the job index, which the server subtracts before testing the character's
      unlocked jobs. 0x11A EMOTE_LIST says which are unlocked (bit 0 is WAR, so job id 1 is bit 0) along
      with the chair emotes, and it was unparsed too. The menu lists all twenty-two and greys the locked
      ones rather than hiding them, since a player wants to see that the emote exists and is not theirs
      yet. Before the packet arrives they are all assumed available, because an unset bitmask and "none
      unlocked" are not the same thing. Covered by the harness on both the bit order and the Param value.
- [x] A player's inspect line shows when you target them. 0x0CA INSPECT_MESSAGE carries the line a player
      sets for others to see plus their bazaar flag, and it had nowhere to appear. It now sits under the
      target readout. The bazaar flag is the useful half: it is how you know there is something to buy
      before walking over. Screenshot shows the flag and the message under the target name.
- [x] Shop open and buy confirmations. 0x03E SHOP_OPEN says how many rows the listing will have and 0x03F
      SHOP_BUY confirms a purchase, and neither was parsed. Opening a shop also CLEARS the previous one,
      which matters: walking from one vendor to another otherwise leaves the first one's stock in the list,
      and that case is in the harness.
- [x] Widescan finishes. 0x0F4 filled the list but 0x0F6 TRACKING_STATE and 0x0F5 TRACKING_POS were both
      unparsed, so a second scan stacked its results on top of the first and they never aged out. A
      ListStart now clears the list, and the separate single-mob tracking position lands too, with its
      vertical in the middle field like every other straight-axis packet.
- [x] The alliance roster and who leads it. 0x0C8 GROUP_TBL carries all twenty slots at a 12-byte stride
      with the party number in the low two bits of a flags byte, then the party-leader and alliance-leader
      flags, and it was unparsed. It is the ONLY place either of those appears: the 0x0DD roster covers our
      own party and says nothing about the party number or about who leads. The party panel marks the leader
      with a star. Harness covers the bit positions, the stride and the empty rows being skipped.
- [x] Unity and sparks. 0x110 was unparsed, and sparks is a 24-BIT field rather than a 32-bit one, so
      reading it as a dword drags the byte above it into the number. It rides its own packet rather than
      either currency block, so the currencies screen adds it explicitly instead of silently omitting it
      from a screen that claims to list what you have. Screenshot shows Sparks of Eminence alongside the
      generated currencies.
- [x] Which linkshell you are wearing. 0x0E0 GROUP_COMLINK is the server's answer to "am I equipped", with
      the linkshell number and the bag and slot it came from, and it was unparsed, so the menu could only
      offer Unequip and hope. It now states what is worn, or says plainly that nothing is.
- [x] The crafting guild shop, both directions. Five packets were unparsed: 0x083 is what the guild SELLS,
      0x085 is what it BUYS, and the two share their layout exactly (thirty 8-byte rows of item, stock, max
      stock and a signed price, then the row count at 244), so they share a parser and differ only in which
      list they fill. 0x086 carries the shop state, which has a holiday value as well as open and closed.
      Requests and trades go out on 0x0AB/0x0AD and 0x0AA/0x0AC. Stock matters at a guild in a way it does
      not at an ordinary vendor: the guild holds only so many of a thing, so an out-of-stock row is kept and
      greyed rather than dropped, because "they have none right now" and "they do not sell it" are different
      answers. The harness covers the row count being authoritative, a shorter list replacing a longer one,
      and the two lists not writing into each other. Screenshot shows the sell list with stock counts.
- [x] The player bazaar answers back. Five replies were unhandled (0x106 buy result, 0x107 the bazaar you
      were browsing closing, 0x108 somebody browsing YOURS, 0x109 a sale from yours, 0x10A the item that
      sold), so selling something out of your own bazaar produced no line at all. They now write the
      sentence the player needs into the chat log, and 0x108 records who is looking, clearing it on Exit
      rather than leaving the last visitor there forever.
      Worth recording how the one bug in this was found: my first 0x10A fixture wrote the item id at 6 and
      the name at 8, which is where I had wrongly put them in the parser, so the test PASSED while the
      quantity read as 268,435,459. ItemNum is a u32, so the item id is at 8 and the name at 10. A fixture
      that mirrors the parser proves nothing; it has to follow the server's layout, and the assertion now
      checks the whole rendered sentence rather than just looking for the name in it.
- [x] Audited every inbound test FIXTURE against the server layout, and kept it as
      tools/fixture-audit.py. This exists because of the bug it would have caught: the 0x10A fixture was
      written to the parser's wrong offsets rather than the server's, so the test agreed with the bug and
      passed. Ninety-odd assertions had been added today the same way, and any of them could have been
      wrong in the same silent manner. The tool finds every ServerPacketHeader in the self tests and checks
      the writes that follow against the server's own struct. Result: 40 of the 51 fixtures checkable, all
      clean, 11 skipped with a named reason. It is proved rather than trusted: fed the original broken
      fixture it reports "0x10A writes 2B at 6, inside uint32_t ItemNum@4".
- [x] Both packet tools now understand that one opcode can have SEVERAL layouts. 0x063 MISCDATA is a tagged
      union with a file per variant, and the first pass reported the status-icons fixture as writing past
      the end of the struct because it was being judged against the homepoints variant. An offset is now
      accepted if it is valid in ANY variant, and where a single layout is still wanted the largest one
      wins, so a checker never rejects a field that genuinely exists.
- [x] Closed the audits' biggest blind spot. 0x00D, 0x00E and 0x037 were skipped by both tools because the
      server builds them field by field instead of declaring a struct, and those are the three packets that
      matter most: entity updates, the local character and char status. Their layouts, read out of the
      server's own builders during the hand audit earlier today, now live in tools/hand-layouts.json with
      the source file named on each, and both tools merge them in without ever overriding a real struct.
      Spans that are legitimately addressable inside (a name, a table, a union) are marked as regions so an
      offset within them is accepted. Coverage went from 30 parsers to 58 and from 40 checkable fixtures to
      all 51. It bites: a deliberately bad read at offset 900 in the 0x037 parser is now reported as past
      the end of a 96-byte struct, where before it would have been skipped in silence.
- [x] The logout state reaches the UI. 0x00B was handled only inside the connection, which needs the
      zone-change case synchronously to re-handshake, so nothing above it ever learned that a logout had
      been accepted or cancelled. The state is now recorded for the UI as well, with the connection keeping
      its own handling because the two need it at different times.
- [x] The linkshell message of the day appears. 0x0CC was unparsed and the message had nowhere to go. The
      packed bitfield byte at 5 carries the linkshell index in its top two bits, then sMessage[128]@8 and
      encodedLsName[16]@160. It sits at the top of the Linkshell menu, where retail puts it, and only when
      there is one. Covered by the harness including that it writes only the linkshell the packet names.
- [ ] Quest and mission flow (depends on the event VM)

## Phase 4. Economy and social

- [x] Trade with a player (0x032 request / 0x034 offer / 0x033 accept-confirm-cancel; Trade menu)
- [x] Trade / turn-in to an NPC (same 0x032/0x034/0x033 verbs; target an NPC and offer)
- [~] Delivery box: 0x04D PBX command protocol + menu (open/post/get/accept/reject/close) DONE.
      TODO: parse the box-contents reply so mail can be listed, and the full send flow (name+item+confirm)
- [x] Auction house (bid, sell, sales status) over the map server's 0x04E/0x04C
- [x] Auction house browse: category tree, per-item listing counts and sale history over the search
      server (TCP_AH_REQUEST 0x15, TCP_AH_HISTORY 0x05/0x06); live-verified, real prices and names
- [x] Bazaar: browse a target's (0x105) + buy (0x106) + open/close own (0x109/0x104); menu lists items with price/qty
- [~] Linkshell equip/unequip via 0x0C4 + menu (finds pearls/sacks in the bag) DONE. TODO: create/break/manage
- [x] Search: /sea, /who, job/level/race/nation filters (search server, port 54002; live-verified
      against real players; bit stream pinned byte-for-byte to the server's own packBitsLE)
- [ ] [live] Search comment reply parse. The request goes out on the same verified framing, but no player on
      the server has a comment set, and the server answers a blank comment with silence, so the reply
      layout cannot be confirmed. Needs a character with a search comment set.
- [x] Widescan (c2s 0x0F4 request + s2c 0x0F4 entry parse; menu lists nearest-first with Lv + compass bearing)
- [x] Chat channel filters (button cycles All/Party/Tell/LS/Say; log re-renders filtered)
- [x] Chat log tabs (All/Party/Tell/LS/Say tab strip, active highlighted) + 200-line scrollback

## Phase 5. Character systems

- [x] Job change + subjob (0x100 MYROOM_JOB; two-step main->sub menu over all 22 jobs; server gates location)
- [x] Retail macro system: Ctrl/Alt palettes x10 slots persisted (user://macros.cfg), Ctrl+1..0 / Alt+1..0 fire them, command parser routes /ma //ja /ws /item /equipset /lockstyle /attack /check /heal /sit /follow /echo /say /p /sh /l to the verb layer; Macros menu
- [x] Equipment sets (10 numbered gear presets, persisted to user://gearsets.cfg; equip finds items by id)
- [x] Lockstyle (0x053 Set/Disable; "Lockstyle: off" + per-set "Lockstyle to this set")
- [x] Merit points UI (0x063 MISCDATA pool + 0x08C merit list parsed, 0x0BE spend/mode verb,
      300 merit names generated from the server's MERIT_TYPE enum into data/merits.json)
- [x] Job points UI (0x063 MISCDATA pools + 0x08D gift list parsed, 0x0BF spend + 0x0C0 request
      verbs, 220 gift names generated from JOBPOINT_TYPE into data/jobpoints.json)
- [x] Storage containers beyond main bag (Items menu "Other bags..." -> ContainersMenu -> per-container ItemsMenu; all 17 LOC_ containers)
- [x] Item drop + put-away (ItemActionMenu: Use / Move to bag / Drop; 0x028 dump + 0x029 move verbs)
- [x] Item auto-sort + stack-merge (0x03A per-container; "Sort / merge stacks" in each bag)
- [x] Menu framework hardening (found while wiring the death menu): reparent guards on the real parent,
      MenuManager.HasOpen<T> so an auto-opened modal never stacks a second copy, and focus only grabbed
      if the panel is still in the tree. A 31-menu sweep now reports zero runtime errors.
- [x] Death / KO handling. HP% 0 opens the death menu (wait / accept or decline Raise / accept Tractor /
      return to home point) and holds the corpse pose; revive closes it and resumes locomotion. Verbs are
      0x01A categories 0x0B homepoint, 0x0C tractor, 0x0D raise, choice in the param field. Dead entities
      hold the ded clip instead of idling. Found and fixed an offline-state bug on the way: Hpp was left
      at 0 while the HP bar said 940/1109, so every demo looked dead to anything keying off HP.
- [x] Chocobo / mount summon and dismount. 0x0AE MOUNT_DATA is an 8-byte owned-mount bitmask over the
      server's MOUNTTYPE enum, so the menu lists only what the character actually has (and says so when
      the table has not arrived yet). Summon is 0x01A category 0x1A with the mount id in the param
      field, dismount is category 0x12. All 38 names generated into data/mounts.json.
- [x] Crafting / synthesis UI. FFXI's flow is crystal, then up to eight materials, then combine: the
      server matches the recipe itself and answers 0x06F, so no recipe book is needed client side.
      Crystal picker filters the elemental crystals and clusters by item id, the material stage marks
      what is already added and caps at eight, and 0x096 COMBINE_ASK carries the item ids and their
      inventory slots. Consolidated onto the 0x06F parser that already existed rather than adding a
      second one, extending it with the HQ grade byte, the desynth success code and the 0x070 party view.
- [x] Fishing and gathering UI. Cast is 0x01A category 0x0E; the server answers 0x115 with the mini-game
      parameters (stamina, arrow delay and damage, time limit, angler sense) which is what tells the
      client a fish is on, and the mini-game itself runs over 0x110 modes 2 check hook, 3 end, 4
      release. Chocobo digging is 0x063. HELM has no packet of its own: it is a trade of the right
      tool to the point, so those rows route through the existing trade verb and grey out when the
      tool is not in the bag, rather than inventing a protocol that does not exist.
- [x] Region / conquest standings. 0x05E carries the whole table and its own padding field names give the
      absolute offsets away: Regions[27] at 0x1A (influence with beastmen, influence without, graphic,
      owner), the three nations' shares at 0x89, days to the next tally at 0x8C, conquest points at
      0x90, and Besieged's imperial standing at 0xB0. Region names generated into data/regions.json
      from the server's region enum. Signet and Sanction are buffs and already show in the effects strip.

## Phase 6. Map and navigation

- [x] Full zone map screen. Rather than decoding the retail hand-drawn map DATs, it renders the live
      zone geometry from straight overhead through a second camera sharing the same 3D world, then draws
      markers on top: the player as a heading wedge, party and nearby entities coloured by allegiance.
      Works in every zone with no per-zone art and traces the real walkable geometry. Bound to M,
      wheel zooms, arrows pan. Verified in West Ronfaure, Windurst Woods and Bastok Mines.
- [x] Map flag / waypoint marker. Left click on the map places a flag, right click clears it. Found a
      real bug proving the maths: a point exactly on the view edge divided to 1.0000001 at high zoom and
      was dropped as off-screen, so a flag placed at the edge vanished. MapScreen.CoordSelfTest()
      round-trips screen -> world -> screen over four zoom levels and two pan offsets and now passes.
- [x] World map / region map. FFXI draws a per-continent overview; this shows the structure the game
      actually keys off, the region tree: 45 regions over 235 zones, each region carrying its zone count
      and its controlling nation from the live conquest standings, with the region and zone you are in
      marked, and a drill-down listing that region's zones. Membership is generated from the server's
      own zoneutils::GetCurrentRegion switch into data/zone-regions.json, so the grouping is the real
      one rather than a guess.
- [x] Auto-run + /follow (Follow tracks target and stops at ~3.5y; auto-run holds forward; both rebindable)

## Phase 7. Addon compatibility (the end goal)

DECISION (Jason): real LuaJIT, not a pure-C# Lua. Goal is that ANY Windower 4 or Ashita addon found in the
wild runs unmodified because the hooks + API surface match; we never fork per-addon. LuaJIT 5.1 + ffi + bit
are required (GearSwap and many addons use them). Native LuaJIT lib per platform (mac arm64 / win) is needed.

- [x] Packet hook layer in C# (PacketHooks: in/out observe/modify/block/chain; wired into MapConnection; 7/7 self-test)
- [x] Embedded LuaJIT runtime + C# binding (LuaState over libluajit.dylib; runs ffi+bit, verified from C#)
- [x] Per-addon Lua sandbox (AddonLoader creates one AddonHost = one isolated LuaState per addon)
- [ ] LuaJIT native packaging for win-x64 + export bundling (dev is osx-arm64 by absolute path)
- [x] Resource tables to Lua (res.items/spells/abilities/buffs lazy via require('resources'); verified)
- [x] Auto-translate {token} encode/decode. Wire form is 0xFD + 4 key bytes LE + 0xFD; table of 28,347
      phrases generated from the server's autotranslate.cpp into data/autotranslate.json. Incoming chat
      decodes tokens to {Phrase} (was ASCII-mangling them to '?'), outgoing SendChat encodes them, and
      addons get res.auto_translates, windower.auto_translate_key and windower.chat.input.
      VELLICHOR_ATTEST=1 round-trips 27,219 phrases plus 8 edge cases; addontest covers the Lua side.
- [x] Packet hook API exposed to Lua (register_incoming/outgoing; rewrite=inject, false=block; addon self-test)
- [x] Serialise every entry into a LuaJIT state behind one reentrant gate, so network-thread packet hooks
      cannot overlap main-thread prerender ticks. Windower needs a hook's block/rewrite answer
      synchronously, so this serialises rather than deferring. VELLICHOR_LUARACE=1 races 4000 hook
      calls against 2000 ticks: passes with the gate (max wait 0.37ms), SIGSEGV without it.
- [~] Windower 4 API surface (DONE: register_event('incoming chunk'/'outgoing chunk') via Lua prelude, addon-verified.
      DONE: get_player/get_mob_by_target/get_mob_by_id/get_items, add_to_chat, register_event(prerender), packets.inject_in/out, set_equip. TODO: resources/res tables)
- [x] Ashita v4 API surface: AshitaCore memory reads + ashita.events.register + packet hooks (verified; full event-object fidelity is a refinement)
- [x] Equipment/gear API addons drive (windower.ffxi.set_equip -> AddonBridge.Equip -> 0x050; verified)
- [x] GearSwap loads and initialises UNMODIFIED. Verified by VELLICHOR_GSPROBE=<path>: the real GearSwap
      0.940 from Windower's repository loads with no error, sets its own gearswap_disabled flag, builds its
      player table, keeps _raw intact, and the res query API answers. Nothing in GearSwap was edited.
      What it took, each piece verified as it landed:
      1. Windower 4 ships a PATCHED Lua and its libraries use the extensions, so GearSwap could not parse
         its own dependencies. LuaJIT's parser is patched to match in
         native/patches/luajit-windower-syntax.patch: method calls on string/number/bool/nil literals, and
         calling a function literal directly. A 12-case sweep confirms stock syntax is untouched.
      2. windower.ffxi.get_player() returned an empty table when not in world where Windower returns nil.
         Real bug; GearSwap's config library branches on it.
      3. The native `pack` module reimplemented in addons/libs/pack.lua over LuaJIT's bit library, bN
         bitfields included. 20/20 tests, including the real b9b7H FFXI packet header round-tripping.
      4. socket and mime stubs. GearSwap requires both and calls neither; the stubs raise rather than guess.
      5. The nineteen res tables it checks at startup, built from our data (jobs, elements, slots, bags,
         races, weather, moon phases, skills real; five present but empty).
      6. addons/libs/resources.lua, reproducing Windower's query API (res.bags:equippable(true):extract())
         as a column filter over the rows plus a fallthrough to the table library. Needed because Windower
         ships its resource data as generated files absent from its Lua repo.
      7. windower.ffxi.get_bag_info, windower.ffxi.get_info, windower.packets.last_incoming.
      8. package.path now includes our shim libs in every addon host, and the require override no longer
         short-circuits 'resources' past the shim.
- [x] Windower lifecycle events reach addons. register_event was routing only three of the eight events
      GearSwap registers, so it loaded and then never reacted. There is now a general registry plus
      windower.raise_event, the client fires login, zone change and status change on real transitions, and a
      leading // in the chat line dispatches an addon command. Verified two ways: GearSwap registers seven
      event kinds and both //gs validate and login dispatch and are handled, and VELLICHOR_EVENTTEST=1 runs
      a real addon through the real loader and confirms all four events arrive exactly once with correct
      arguments.
- [x] windower.packets.parse_action decodes 0x028 for real. It is a bit stream, not byte fields: actor(32),
      target_count(6), pad(4), category(4), param(32), info(32), then per target id(32) and action_count(4),
      then an 85-bit result block per action with optional add-effect and spike blocks. Field names match
      Windower's because that is what an addon reads. VELLICHOR_ACTTEST=1 builds a packet with an
      independent bit writer and checks all 12 fields an addon consumes, so a drift in the reader fails the
      round trip instead of agreeing with itself. GearSwap still loads and dispatches //gs after the change.
- [ ] GearSwap actually swapping gear end to end. Loading, command dispatch and action decoding all work now.
      What remains is a user job file defining sets and a live session to drive it. Not blocked on Jason.
- [x] Representative Ashita addons running unmodified. Nine of ten real addons from the Ashita-v4beta
      repository load with no error and register real handlers: autorespond v1.1 (command + packet_in),
      tokens v1.1 (text_out), timestamp, chatmon, stfu, logs, repeater, nokb, itemwatch. Verified by
      VELLICHOR_ASHPROBE=<addon path>. Added on the way: ashita.events.register records EVERY event by name
      rather than only the three that map to hooks (an addon registering an unrouted event looked loaded
      while doing nothing), AshitaCore:GetInstallPath pointed at our user directory, ashita.fs, ashita.time
      (the QueryPerformanceCounter pair), GetPlayer():GetLoginStatus reporting real state, and a
      GetGuiManager whose every draw call is a no-op returning false, so an ImGui addon loads and draws
      nothing rather than acting on a fabricated value. Ashita's own annotations/constants.lua is executed
      for the core enums, exact where transcribing hex risks a wrong value.
      The tenth, `move`, fails in Ashita's win32types.lua on a Windows integer literal (0x8000FFFFL); that
      library is Windows interop by nature.
- [x] Recorded boundary, not a gap: Ashita addons that scan the retail client's process memory cannot work
      here by construction. libs/scaling.lua calls ashita.memory.find with a byte signature to locate FFXI's
      CYmdb object, and there is no FFXI.exe to scan, so any addon pulling in fonts or scaling (distance,
      for one) is in that class. 44 of the repository's addons never touch ashita.memory and are the
      workable set. The two smaller gaps this line used to carry are both closed: chatmon's GetGuiManager
      and repeater's ashita.time are implemented and both addons load (see the entry above). Kept as a
      checked line because it is a conclusion worth not re-deriving, not outstanding work.
---

## Rules for working this list

- Work against this file, not a self-made list. If a needed task is missing here, add it, then do it.
- Check an item off (`[ ]` to `[x]`) only when it is done AND verified against the real artifact,
  in the same change that finishes it.
- Finishing one item is the signal to pick the next one on the list, not to stop.
- If an item is genuinely blocked, annotate it `(BLOCKED: ...)` and move to the next unblocked item.
- The run ends only at a true blocker (an irreversible action needing approval, a missing
  secret/file/access only Jason can provide, or a product decision only Jason can make).

## Phase 8. Modern UI layout (WoW-style movable HUD)

- [x] Edit-HUD mode: Insert key / Config menu toggles draggable handles + banner
- [x] Drag any element to reposition (stats, chat, party, radar, buffs, target; more can be registered)
- [x] Persist layout to user://hudlayout.cfg (per-element offset, applied on load; verified)
- [x] Lock/unlock (edit toggle) + reset-to-default (Config menu)
- [x] Element scale / opacity (wheel = scale, shift+wheel = opacity, persisted; verified)
- [x] Snap-to-grid on drag (8px). Screen-edge re-anchoring still TODO (offsets are anchor-relative)

## Phase 9. Live-verified (bot account, real server)

- [x] Login + character select (headlesstesting -> Zzthenenfen), no UI path
- [x] Zone-in + zone load (Windurst Woods 241); ZoneIn state-reset change did not break live login/zoning
- [x] Entity receive + render (33 entities)
- [x] Graceful logout path reached (0x0E7 sent)
- [x] BUG: character had no floor and the camera clipped into geometry. Not a collision decode failure:
      the zone collider is built on a worker and attached a frame or two after the player spawns, so the
      spawn raycast found nothing and the PC stood at the raw server Y, inside the terrain. Fixed with a
      ground settle pass once the collider attaches (West Ronfaure -0.0 -> 40.1, Windurst Woods -0.0 -> 2.6).
- [ ] [live] Live-verify action packets (equip/cast/WS/engage/emote) accepted by server. Use
      `.claude/skills/verify-vellichor/bin/live.sh OUT.png headlesstesting --stage War 240 --secs 40 VELLICHOR_AUTOENGAGE=1`
      so XiHeadless parks the character at a camp first; then read the [autoengage] and 0x028 action lines.
- [x] Verify run-clip + facing (the ground settle fix gave the camera a framed PC; VELLICHOR_WALKTEST
      measures it objectively rather than by eye)

## Phase 9 (cont). Live verification findings (session 2)

- [x] Live network layer end-to-end: login + char + zone + parse + graceful logout, twice, clean
- [x] Live combat action path exercised (VELLICHOR_AUTOENGAGE target/check/engage; no mobs in town zone)
- [ ] [live] Test char 'Zzthenenfen' (headlesstesting) is currently BST lv1 with WAR32 sub and empty bags. NOT
      blocked: XiHeadless brains fix that on the same account (JobChange back to PLD/WAR32, War/Pld brain to
      buy gear and level, ClearBag/Equip). Run them via `live.sh --stage <Brain> <secs>` before the live test.
      bot1 (THF20) and testheal (WHM) are also usable; passwords are in XiHeadless/ACCOUNTS.md.
- [x] BUG (high, live playability): the PC had no floor and the camera clipped into terrain. Root cause was
      the spawn-before-collider race, not the collision decode; the "0 collision-ground verts" line was only
      ever the optional VELLICHOR_FILL debug mesh, which is off by default. Fixed and the report no longer
      misreports it as zero.
- [x] Live-play capture path (VELLICHOR_LIVEPLAY builds HUD + runs play loop during a timed live session)
- [x] HUD verified LIVE: stats/chat/radar/location/chat-filter/buffs all render against the real server
- [x] Buff display verified LIVE (Effects: Dedication parsed from live 0x037)
- [x] Movable HUD persistence verified LIVE (saved offset applied to the live HUD)
- [x] Character renders grounded in live-play (autowalk + ground-snap; some world-edge clipping remains)

## Phase 10. Addon runtime layout (Jason directive)

Organize so it is obvious what invokes what:
- [x] `addons/` folder created (Windower Lua addons; README)
- [x] `plugins/` folder created (Ashita addons; README)
- [x] Code split: Addon/Windower/WindowerApi + Addon/Ashita/AshitaApi; shared LuaState/AddonHost under Addon/
- [x] Addon loader: scans addons/+plugins/, one isolated AddonHost (LuaState) per addon, wires hooks; play-loop Tick; opt-in VELLICHOR_ADDONS=1; sample addons/ping verified
- [x] Ashita API surface (ashita.events.register packet_in/out/d3d_present + AshitaCore:GetMemoryManager():GetPlayer()/GetTarget(); verified)
- [x] Packet inject from Lua (windower.packets.inject_incoming/outgoing -> AddonBridge -> connection/parser; verified)

- [x] Auto-translate picker menu (retail's Communication page). Categories come out of the token table
      itself, since index 0 of each category is its own display name: 42 categories over 28,347 phrases.
      Choosing one drops {Phrase} into the chat line, which SendChat encodes as a real token.
- [x] Recast timer menu. 0x119 is the server's own cooldown list, keyed by recast id rather than ability id,
      so names come from a data/recast-ids.json generated from abilities.sql (230 ids). Counts down live off
      the arrival timestamp with a progress bar. Found a clock bug doing it: the offline demo stamped recasts
      with WorldState.NowMs while the parser uses TickCount64, so every timer read as expired.

## Phase 11. Called-out gaps (Jason)

- [x] Run/walk toggle (Backslash / Config; walk = 0.45x speed + wlk clip, run = full + run clip)
- [x] Actor attack/cast/WS motion. The "weapon->motion-set map" turned out to be data we already ship:
      data/models/animation-paths.json lists a "Battle Stance" set per race, and every set defines the same
      clip names (at00/at01 .. at40/at41 swings, btl0/btl1 combat stance, in*/ot* unsheath). Merging one of
      those DATs into the assembled PC model gives attacks; the attacker now swings (cycling swing variants),
      casts play "mb", and engaged-and-still uses the btl stance. VELLICHOR_SWINGTEST=1 verifies all three.
- [x] Battle motion set selection by fingerprint, replacing a selection that was wrong for most races.
      Loading index 0 for everyone was a real bug: the sets are ordered differently per race, so the same
      index is a different weapon style for each. Proved by reading the draw/sheath clip names out of the
      DATs across three races: the five-swing hand-to-hand set is index 2 for Hume male, 3 for Hume female
      and 1 for Mithra, and the two-swing ranged set is last for some races but not others. Selection is now
      by fingerprint (swing count) rather than index: unarmed picks the five-swing set, armed picks a
      three-swing set, with a fallback to the first set defining any swing. Verified: the armed demo
      character loads exactly 3 distinct swings.
- [ ] Per-weapon battle motion, remaining half. NEGATIVE RESULT that closes the route I expected to take:
      the draw-clip letter is NOT a global weapon-family key. Dumped the draw clips of every battle set for
      three races and the letters do not agree. For Hume male the five-swing hand-to-hand set carries "ina",
      for Hume female it carries "ine", and a single set often covers several letters at once (one Mithra
      set carries b, c and d; another carries e, f, g and h). So the letters are a per-race local index, not
      a style code, and no letter-to-weapon table exists to be found. Two markers ARE stable across races
      and both are now used: the hand-to-hand set is the only one carrying the unarmed draw clip "in0"
      (selection now tests that directly rather than inferring it from the swing count, which stays as the
      fallback), and the ranged set is the only two-swing one. What remains is telling the ordinary melee
      families apart, which needs the client's weapon-model to carry-style table. Low value: it picks
      between similar three-swing melee animations. Verified after the change: VELLICHOR_SWINGTEST passes
      3/3, stance btl0 and swing clip at10.
- [ ] [live] Live-verify targeting + attacking + animations on a staged test character (no GM needed: stage
      with `live.sh --stage War 240`, then VELLICHOR_AUTOENGAGE=1 VELLICHOR_LIVEPLAY=1).
- [x] Enumerate account characters at select with enough detail to pick the geared one. The lobby slot
      carries job, sub job, level and zone, not just id and name, and none of it was being read. CharSlot now
      exposes all four and the bridge logs every slot at login, so one login names the geared character
      instead of a login attempt per guess (each wrong guess costing a session-clear wait). Offsets derived
      from the server's lpkt_chr_info_sub2 anchored on the name being at +8, which the existing parser
      already proved: mjob +42, sjob +43, zone +68, level +69 within the 140-byte slot.
- [x] [live] Slot job/level offsets CONFIRMED against the live server. A real login enumerated four
      characters with sensible values: Zzthenenfen reads job 7 sub 1 (PLD/WAR, matching ACCOUNTS.md) in
      zone 241 (Windurst Woods), and three bot characters read job 1 (WAR) at levels 1, 1 and 5 in zones
      236, 235 and 107. All are real jobs, levels and zone ids, so mjob +42, sjob +43, zone +68 and level
      +69 within the 140-byte slot are right. The session logged out cleanly.
- [x] Non-finite vertex normals: guard added, and the report's attribution corrected. ModelDecoder called
      System.Numerics.Vector3.Normalize at four sites with no zero check, which returns NaN for a
      zero-length or non-finite input. That is a genuine latent NaN source and is now one shared SafeNormal
      (four call sites routed through it, every substitution counted in ModelDecoder.DegenerateNormals).
      VELLICHOR_NORMTEST proves the guard handles zero, tiny, NaN and infinite inputs and leaves a healthy
      normal untouched.
      CORRECTION to VELLICHOR-ISSUES.md: the root is NOT Vellichor's decoder for the two pinned culprits.
      Decoding Small Skirt Lilisette.dat and Perih Vashai 1-95-69.DAT through BOTH paths (self-contained and
      skeleton-bound) across four forced-bone settings yields 215,007 normals with ZERO degenerate and ZERO
      non-finite. The report itself hedged that it might be a DAT Viewer issue; the evidence says it is. The
      NaN is introduced in the viewer's own SlotMetrics code, not in the decoded geometry.
- [x] DAT Viewer SLOTSCAN now shares one classifier with the interactive path. It was calling
      DeduceByBones directly while the app's open path used DeduceEquip (catalog, then filename keyword,
      then bones, then geometry): two implementations of one job, with the batch oracle the less accurate.
      SlotScan now calls DeduceEquip and prints the bone and aabb metrics beside the answer as diagnostics,
      plus a DIFFERS flag where the bone metric alone would have disagreed, so the remaining gap stays
      measurable. The file the report cited (Traya's Ninja Mask, Elvaan Male Head) now reports
      Elvaan head instead of feet. Sweeping Devifoxx (1134 files): 73 would have differed under the old
      bone-only path. Behaviour change worth knowing: 301 of those now print "(unclassified)" where the old
      path always emitted a bone guess, so a caller expecting an answer for every file will see that instead
      of a confident wrong one.
- [x] DAT Viewer single-file mode quits under headless. DATVIEWER_OPEN loaded, printed, then sat there, so
      it hung until killed and every scripted caller needed a timeout wrapper. It now quits on the same
      contract SLOTSCAN already used, deferred twice so the load and any deferred print land first, with
      DATVIEWER_STAY=1 to keep the old behaviour interactively. Verified: the previously hanging command now
      exits in 1 second with its full debug dump intact.
- [x] Answered Jason's playability question with an audit rather than from memory (see the reply). Result:
      targeting, spellcasting, macros, movable UI, combat, death, equipment and status are all built and
      verified offline. Two honest gaps came out of it and are listed below.
- [x] Hotbar. A clickable always-visible bar of ten slots at the bottom, driven by the SAME macro store the
      Ctrl and Alt number keys use, so a slot means one thing whether it is clicked or keyed and there is no
      second parallel list to drift. Slots show the macro name (or its first line), empty ones are disabled
      rather than silently clickable, the tooltip is the full macro body, Tab cycles palettes, and the whole
      bar is registered with the existing HUD layout system so it drags and persists like every other
      element. VELLICHOR_HOTBARTEST=1 checks five things: a store write shows up on the bar, cycling swaps
      to the other palette's macros, cycling wraps, an empty slot is disabled, and a click actually runs the
      macro (watched via the chat log, not via the click handler).
- [x] Third instance of test pollution, fixed with the existing pattern rather than a new one. The hotbar
      test wrote probe macros through Macros.Set, which persists, so they landed in the real macros.cfg.
      Same class as window.width in settings.cfg and the hudlayout.cfg case before it. Macros.Transient now
      mirrors ClientSettings.Transient, the harness sets it and reloads the store afterwards, and the file is
      verified absent after a run.
- [ ] Nothing in the combat path has been proven against the live server end to end. Every verb is built to
      the server's own packet layouts and every menu is verified offline, but the six [live] items below are
      what would turn "built" into "proven playable". That is the single biggest caveat on any claim that
      this is a playable client.

## Phase 12. Client settings surface (Jason directive)

Principle: the FULL retail-client settings surface must exist as **API calls** even where our UI presents them
differently (or not at all). Some settings are nonsense for us (split chat windows) but addons require them to
exist and be readable/settable. How we display them is our choice; the API must be complete.

- [x] Window size persisted + settable (ClientSettings; applied at startup, auto-saved on resize, Config cycles presets; verified 1280x720 survived relaunch)
- [x] Windowed / borderless / fullscreen mode, persisted (Config cycles; applied at startup)
- [x] UI scale (global, ui.scale setting) applied per-element so anchors are preserved; per-element scale multiplies on top
- [x] Settings store + persistence (ClientSettings key/value -> user://settings.cfg; typed helpers; enumerable Keys for the addon API)
- [x] Retail config surface enumerated + stubbed (60 keys: window/graphics/sound/ui/chat filters/misc; defaults readable, all get/settable, enumerable from Lua)
- [x] Expose settings to addons: windower.settings/settings_get/set + get_windower_settings, AshitaCore:GetConfigurationManager() (verified; change events TODO)
- [x] Settings screen with categories + inline edit (Config > All settings; 59 keys across 6 categories)
- [x] Settings screen polish. Search cycles the term prefixes the keys actually contain and opens a
      cross-category results page (18 keys match 'chat'), the root shows how many keys are changed per
      category and offers a reset-all, and each category lists a per-setting reset for exactly the keys
      that differ from their shipped default. ClientSettings gained Default/IsModified/Reset/ResetAll/
      Search to back it.
- [x] Stop offline demos writing to the player's real config. Found while capturing the settings screen:
      the demo seeded window.width=2560 and it persisted to user://settings.cfg, resizing the window on
      the next run. Same class of bug as the hudlayout.cfg pollution earlier. ClientSettings.Transient
      now makes Set/Reset in-memory only and the demos set it, verified by deleting the file and
      confirming two demo runs write nothing back.
