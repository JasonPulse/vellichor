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

**Retail files are on this machine (2026-10-17).** Many notes below say "BLOCKED on Jason" for files that
were here all along. They are not blocked. Before keeping or writing any such note, check these:

- Retail install with FFXiMain.dll, the sound folders (win/music, win/se) and `USER/<id>/cnf.dat`:
  `/Volumes/[C] Windows 11.hidden/Program Files (x86)/PlayOnline/SquareEnix/FINAL FANTASY XI`. This is the
  Parallels Windows 11 VM's C: drive, so it is mounted only while that VM runs.
- Windower with its real `addons/libs`, battlemod and GearSwap: `/Volumes/[C] Windows 11.hidden/Xi WIndower`.
- `~/Code/RE/xi-on-anything/repo` recompiles FFXiMain.dll to C and has Ghidra discovery scripts and an SE
  wave decoder (`host/sewave.c`). That is the way into the DLL's tables.
- Unpacked DLL ready to decompile: `~/Code/RE/ffxi-retail/FFXiMain_u.dll`. Ghidra is installed
  (`/opt/homebrew/Cellar/ghidra`), and so is radare2. A note saying "needs a decompile of the X handler"
  is work, not a block.
- Ashita v4: `~/Downloads/Ashita-v4beta-main.zip` (added 2026-10-17). Its libs come from there.
- A second player: the rule is one session per ACCOUNT, not one client. `bot1` (Zenku) and `testheal`
  (Zutu) can run an XiHeadless brain while Vellichor is on `headlesstesting`. Trade, party kick, party
  and linkshell settings are not blocked on a second character. `live.sh` has no concurrent-bot option
  yet; adding one is the first step.
- The VM can be driven (2026-10-17). `~/.local/bin/vm-exec <cmd>` runs a command over SSH (host `win11`),
  and `scp win11:C:/path` copies files. SSH runs outside the desktop, so anything with a window (retail,
  a screenshot) must run in console session 1 through a scheduled task with an Interactive principal.
  `C:\Temp\reg.ps1` + `C:\Temp\shot.ps1` do that and write `C:\Temp\vmshot.png`. `~/.local/bin/vm-capture`
  grabs the Parallels window from macOS, but returns black while the Mac is locked.
- Running retail in the VM (Jason, 2026-10-17): retail only reaches retail servers, so launch it through
  xiloader with server, username and password parameters. Test accounts from ACCOUNTS.md only, never
  Jason's own logins, and never open files that may hold them. The agent drives the opening menus (start
  game, select character) itself. Never close the window or kill the process: `/logout`, wait, then the
  exit command. The harness is `.claude/skills/verify-vellichor/bin/retail.sh` (built 2026-11-26; read
  `features/retail-session.md`). Verified end to end: login, screenshot, chat, /logout and clean exit.

Unblocked by this: sound, music and SFX; the chat palette; the per-weapon motion table; cutscene camera
moves; the river's motion; the type-4 number-to-file table; dungeon floor regions; chair animations;
cnf.dat import; finding Windower's libs; Ashita's libs; the 0x05 effect generators; the 0x077 hide flag;
ship motion; what sends 0x01C; the battlemod acceptance test (the palette is done); and every two-player
item. Still with Jason: product decisions, server changes and deploys, his own hardware, GM grants, and his own
look at bugs he reported. Watching the running retail client is agent work, through xiloader at
`C:\Xi WIndower\xiloader.exe`, found there 2026-11-26, and the screenshot task above. See `## Needs Jason` below.

---

## Needs Jason

Reclassified 2026-11-26. Only items that cannot move until Jason acts are here. The item bodies stay in
place below with their notes updated; every retail look, retail capture, DLL lookup and second-player test
was moved back to agent work as an `UNBLOCKED 2026-11-26` note.

- [ ] Run the release workflow with a push, so release.yml's LuaJIT copy steps run in CI.
      Item: "LuaJIT native packaging for win-x64 + export bundling".
- [ ] Decide whether to keep shipping the battle-mode table derived from Windower's BSD-licensed
      action_messages.lua in data/, or drop modes for battle lines unless the user has Windower's res folder.
      Item: "Battle lines carry retail modes".
- [ ] Look at the graphics.modern effects in game and say whether each default looks right. Retail has none
      of these, so there is nothing to compare against. Items: "Sun shadows that don't self-shadow
      characters", "Ambient occlusion", "Height fog with sun in-scattering", "God rays", "Bloom",
      "Colour grading", "Bounce light (GI)".
- [ ] Update the deployed server image (ghcr.io/jasonpulse/xiserver) to current LandSandBoat. It lacks
      0x08E, 0x09B's 0x073/0x074 replies, the Monipulator look and upstream's /jobemote echo.
      Items: "Status > Alter Ego Points", "Chocobo racing", "Extended job systems", "Monster skills".
- [ ] Decide whether to change the server's 0x061 builder to fill mastery_info, since no packet carries a
      master level today. Item: "Status > Master Levels".
- [ ] Decide whether to implement the server's 0x11C party request handler, which is "Not implemented".
      Item: "Party > Request / View Request, Alarm Type".
- [ ] Decide whether the server gains search entries for master level, Ballista and Monstrosity
      (search_type.h stops at Language). Item: "Search with every filter".
- [ ] Decide whether to re-enable the server's campaign packets in 0x05A and fill its Campaign mission block.
      Items: "Region Info > Campaign", "Missions: the Campaign detail".
- [ ] Decide whether to drop Vana'Bout or wait for the server to gain it. Item: "Records of Eminence >
      Vana'Bout".
- [ ] Decide whether to implement the server's 0x0D3, 0x0D4 and 0x0D5 Help Desk handlers. Item: "Help Desk".
- [ ] Decide whether to implement the server's 0x0F0 rescue handler. Item: "Unstuck".
- [ ] Decide on a server-side design for friends and messages, or drop them. Item: "Communication >
      Friend List".
- [ ] Set main.ASSIST_CHANNEL_ENABLED to true on the server, or say it stays off. Item: "Assist channel".
- [ ] Approve a GM grant of a battlefield orb or key item to a test character, or say no. Item: "Event
      registration with NPCs".
- [ ] Plug a gamepad into this machine for a verification run. Item: "Gamepad with retail-style controls".
- [ ] Decide between themed window art with open/close effects and the current single style.
      Item: "Window themes and open/close effects".
- [ ] Decide whether Vellichor wants an on-screen keyboard. Item: "Software keyboard".
- [ ] Decide whether to honour the MZB per-object draw distances, so props pop in at 40 to 120 yalms as in
      retail, or keep drawing the whole zone. Items: "MZB instance fields", "Zone visibility data in the MZB".
- [ ] Decide whether the zone-in swap frame, 75 to 130 ms, is pushed further. Retail stalls longer.
      Item: "Zone-in still freezes for two frames".
- [ ] Say which view showed Zenku under the floor and stuck running: ours, the bot's, or retail's.
      Item: "zenku is under the floor and stuck running".
- [ ] Look in game at a defeated monster and confirm the death clip plays once. Item: "Death animation plays
      several times".
- [ ] Look in game at a non-Mithra character's weapon and confirm it is held right. Item: "Weapons are held wrong".
- [ ] Follow and attack a monster in game and confirm no manual walk-in is needed. Item: "Melee reach".
- [ ] Look in game at another player and confirm the body draws. Item: "other players are not rendered".
- [ ] Look in game at the target ring and confirm it lies flat. Item: "the target ring was half a circle".
- [ ] Watch monsters move over uneven ground in game and confirm they no longer sink. Item: "enemy movement
      animations clip through the floor".
- [ ] Look in game at weapons on the back of a Hume or Galka and confirm they rest on it and unsheathe for
      combat. Item: "weapons are just floating on the back".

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
- [x] [live] (Resolved: every live run on 2026-10-09 connected; the UDP path works now.) BLOCKED ON JASON (his network, not the server software and not this client). Every live item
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
- [x] [live] Live-verify a real mid-session drop and recovery. Not exercised: severing a live link costs a
      five minute session-clear wait on the server, so this wants a deliberate slot rather than a
      casual test run.
      VERIFIED IN GAME 2026-10-10 (Zzthenenfen, East Sarutabaruta): a new test hook, VELLICHOR_DROP_AT /
      VELLICHOR_DROP_FOR (MapConnection, once per process), killed the link 20 s in for 30 s: nothing sent,
      everything received discarded. At t=34 s the client logged "[link] server silent, reconnecting" and
      showed the Reconnecting curtain; at t=141 s "[link] reconnected", the zone rebuilt, and play went on
      until a clean logout at t=200 s. The account then sat out the five-minute dirty-session wait.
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
- [x] Combat animations (DONE: target hit-reaction 'rx' wired to damage events + EntityRenderer.PlayAction one-shot infra.
      TODO: ACTOR swing/cast/WS motion needs the FFXI weapon->motion-set mapping table, not present yet)
      2026-10-10: done as far as data allows. Swings play the battle set's at* clips, casts the race schedulers the
      server and the spell name (cawh/cabk start, shwh/shbk finish), item use cait/shit, weapon and monster skills
      their own DATs' motions, hits rx; frame captures of each in this file. Per-weapon swing sets are the separate
      "Per-weapon battle motion" item.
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
- [ ] Ambient sound, music, SFX. UNBLOCKED 2026-11-26: the files are on the VM install. Checked over vm-exec: sound/win/music/data holds 128
      files and sound/win/se exists; copy them with scp win11:. The shape of the gap is now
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
      2026-10-17: the sound files were on this machine all along (the VM install the client already reads its
      DATs from; see the note at the top). MUSIC DONE, VERIFIED IN GAME (Zzthenenfen, East Sarutabaruta,
      artifacts/live/music.png): Vellichor.Dat.SoundDecoder reads BGMStream and SeWave (PS2 ADPCM, filters
      from xi-on-anything's sewave.c), MainMusic plays the slot that fits (day 06-18, night, solo or party
      battle when engaged, mounted) looping from the file's loop point, at sound.master x sound.bgm. Live:
      "[music] slot 0 track 113" on zone-in, "slot 2 track 101" on engage, back to 113 on the kill; a
      VELLICHOR_AUDIOREC take of the master bus held 10.7 s of stereo at RMS 3500-4500. Left: sound effects
      (the zone's SeSep sequences and the .spw files they name), ambient, and retail's crossfade.
      2026-11-26: music had silently stopped ("[music] track 113: no file in the install") because it read the
      sound folders over the VM's SMB mount, which is only there while that share is mounted. Copied sound,
      sound2-6 and sound9 (3.2 GB) into corpus/ beside the ROM dirs; live run: "slot 0 track 113 playing".
      MENU SOUNDS DONE, VERIFIED IN GAME 2026-11-26 (Zzthenenfen, artifacts/live/menu-sounds.png):
      UI/Menus/MenuSound.cs plays se000001 cursor move, se000002 pick, se000003 back, se000004 error (the
      ids xi-on-anything's sign-in screen found in ROM/0/0.DAT), at sound.master x sound.se. Live, with
      VELLICHOR_TYPE "@key Minus|Down|Down|Up|Enter|Escape|Escape": "[sound] menu se000001" three times,
      se000002 on Enter, se000003 twice.
      EFFECT SOUNDS DONE, VERIFIED IN GAME 2026-11-26 (artifacts/live/effect-sounds.png): an effect DAT's 0x3D
      "SeSep" chunk holds the id of the .spw it plays (Provoke's "7053" is se007053), and two things play one.
      Timeline ops 0x0A, 0x0B, 0x53, 0x60 and 0xB3 name the chunk in word 2 (found by counting, over all 48,848
      DATs in ROM/, which op words name a 0x3D chunk of the same DAT: 0x0A in 87,826 of its 88,549 uses; tools/probe
      sndref). And a generator whose draw type is 0x3D draws the sequence its DrawId names, each time the timeline
      starts it (Berserk's g00s draws 7001). EffectDecoder collects both into EffectData.Sounds for a DAT's main and
      for Scheduled runs; Render/SoundEffects.cs (one cache, shared with the menus) plays each at the effect's
      position. Live: /ja Provoke played "[sound] se007053" and "se007012" at the target.
      Still left, each its own gap:
      - The sequence's own program (the bytes after the id: pitch and volume steps) is not run; the .spw plays flat.
      - Melee swings and hits run no effect timeline in Vellichor, so they are silent. Retail's come from the
        attacker's DAT schedulers ("atk0", "sdam", "shit" in a monster DAT such as ROM/95/68).
      - Footsteps, and retail's music crossfade.
      ZONE AMBIENCE DONE, VERIFIED IN GAME 2026-11-26 (artifacts/live/zone-sounds.png): ZoneLoader places a
      SoundEffects.Emitter at every 0x3D generator's origin, the zone's own SeSep chunk naming the file. Files with
      a loop point loop (East Sarutabaruta's se002024 and se002030, 9.4 s and 4.9 s); the rest replay after the
      generator's burst interval. Live in East Sarutabaruta: "[zone] 97 sound emitters", "[sound] ambient se002024
      looping", "se002084 every 0.5s". Not known: whether retail repeats the non-looping ones that often. The
      interval is a particle rate (0.02 to 0.5 s), so a slower retail rhythm would come from the sequence program
      above, which is not run.
      [~] EVENT MUSIC, built 2026-11-26, live check pending. Event opcode 0x5C (XiEvents: PTR_MusicSongIds[slot] = work
      value 2) now reaches WorldState.ZoneMusic through EventVm.MusicSongs, and MusicTick plays the slot as it does the
      server's. Probe (VELLICHOR_EVLOOK=1 probe evall 230..241 116): 2,174 slot writes, most "slot 0 = 0" (silence for
      a scene) and Southern San d'Oria's events putting back its town track 107; zone 238 entity 17752342 event 991
      sets 105. Left: run one of those events live and see "[event] music slot 0 = track N" then "[music] slot 0
      track N playing". The volume ops (0x5C 0xA0/0xA1, 0x5D, 0x69, 0x6A) are not followed.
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
  Stale 2026-11-26, not blocked: the DATs are in hand and the decoder passes. The known-good reference is the
  same NPC line shown by the retail client in the VM.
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
- [x] Zone dialog for zone ids above 255 (Adoulin and later). Harder than it looked, and the reason is now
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
      SOLVED 2026-10-10, VERIFIED IN GAME (Zenku in Western Adoulin): zones 256-299 use file 85335 + zone.
      Source: atom0s's XiEvents "Event DAT Files" lists each zone's NA strings DAT (Western Adoulin
      ROM9/5/101.DAT), and all 43 of its paths for 256-299 map through the VTABLEs to 85335 + zone (new
      `probe pathid` does the reverse lookup). The earlier search missed the line because the probe printed
      only an entry's last line: entry 9876 is "Hi there, pioneer!" then the bread text. ZoneDialog.FileIdFor
      covers 256-299; DMSGTEST checks that line and passes. Live: /target Defliaa and @talk logged
      "Defliaa : Hi there, pioneer! We wouldn't want you going out to the scary jungle..." and her shop
      opened (/tmp/adoulin.png). Upstream IDs.lua has since moved these ids up by 6 (9882); our server and
      DATs agree on 9876.
      Same gap in the event scripts, fixed with it: EventDat.FileIdFor now gives 84735 + zone for 256-299
      (43 of 43 XiEvents paths; 5820 + zone holds for all 256 lower zones, and so does 6420 + zone for the
      strings). DMSGTEST: zone 256's event file decodes, 287 blocks. VERIFIED IN GAME: Zenku at the Porter
      Moogle ran "event 41 of 0x110017C (zone 256)", printed "Welcome to the MHMU's porter service, kupo!"
      and opened its menu [Porter service? | Buy a storage slip. | No, thank you.].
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
- [x] **Event VM: the scripts are FOUND (2026-10-10).** Each zone's event programs live in their own DAT,
      unencrypted: Windurst Woods is file 6061 (corpus ROM/21/50.DAT) and Mhaura 6069, so 5820 + zone for
      the base game; atom0s's XiEvents (github.com/atom0s/XiEvents, AGPL documentation, cloned to
      /tmp/xievents/repo) lists the DAT for every zone (expansion zones live in ROM3/ROM4 under other ids)
      and documents the container, the VM state and all 218 opcodes. Found by searching the corpus for a
      Windurst Woods program out of Jason's POLUtils dump (~/Code/Lua/Personal/UpdateExtractor/
      FFXI_DATs_Decoded/raw_data/events/*.yml), whose xidat tools already disassemble some of it.
      Container, verified against that dump (4,495 of 4,818 programs byte for byte; the rest are each
      block's last program running into padding): u32 block count, that many u32 block sizes, then per
      block: u32 entity id (0x7FFFFFF0 the zone-wide actor), u32 event count, u16 entry offsets[count],
      u16 event ids (csids)[count], u32 reference count, u32 references[count] (the 0x8000|n operands index
      these: message ids and the like), one u32, then the bytecode.
      Plan, in order: (1) decoder in Vellichor.Dat plus a probe disassembler; (2) an interpreter for the
      dialog subset (control flow, work variables, comparisons, print message, menu, wait, end with the
      result) that treats camera, motion and effect opcodes as timed no-ops; (3) drive it from 0x032/0x034
      so NPC lines show and option menus carry their real labels; (4) the cutscene half later.
- [~] **NPC dialog and option menus through the event VM (2026-10-09).** Talking to an NPC
      now runs its script out of the zone's event file (Vellichor.Dat/EventDat.cs container,
      Vellichor.Dat/EventVm.cs interpreter, MainEvents.cs host). Lines print to the chat log as NPC lines,
      one at a time with Enter, and the current one shows in the HUD's event line; a question opens a menu
      with the script's own labels; the script's answer goes back in 0x05B (mode 1 when it asks the server
      mid-event and waits for the 0x05C reply, mode 0 at the end). No script or a VM stop falls back to the
      numbered prompt. Facts settled on the way: the answer the server gets is Work_Zone[1], not [0] (the
      menu lands in [0] and the script maps it; Pattsu's warp stores 1 for "Yes." and 2 for "No."); 0x43
      with 0 sends the update and 0x43 with 1 waits for the reply; 0x9D sub-ops 5..8 and 0x5F were sized
      wrong (tools/event-opcodes.py now reads "ExecPointer = ptr + N" and the 0x5F wrappers).
      Proof, offline: probe `evall 241 238 230 231 245 246` runs every event of six towns (7,949) choosing
      0 at each menu: 13 fault, every printed line has text. Proof, live: Zzthenenfen talked to
      Pattsu-Yabittsu (Windurst Woods), got "Wee... We're now waltzing in Windurst Woods...", the menu
      read "Warp to Windurst Waters? [Yes. | No.]", picking Yes sent 1 and the server put the character at
      (-2.203, 103.226) in Windurst Waters, the exact spot its Lua names. Home Point #1 (Windurst Waters,
      event 8700) also runs live: the update goes out (8, the server's SHOW_MENU), the reply comes back,
      the menu reads "What will you do? [Travel to another home point. | Set this as your home point. |
      Other settings. | On second thought, never mind.]", and Travel opens "Teleport to which region?"
      with the regions this character has not unlocked masked off. The event's numbers go in
      Work_Zone[2..9] (not the local work values): the script copies Work_Zone[3..9] into locals and
      reads its "newly registered" flag from Work_Zone[9], so the registration line now shows on the
      first visit only. Added 0x19, 0x3C/0x3D, 0x40/0x41, 0x44, 0x9C.
      UNBLOCKED 2026-11-26: the look is a side by side with the retail client in the VM, talking to the same NPC on a
      test account.
- [ ] Event VM follow-ups, found while building it:
      (a) [x] the six-town faults are fixed (0x75 2 is two bytes net, 0xD4 2 is a menu, 0x9D 0 and 5
          read and write tables, the step budget is per Run and large enough for counted loops): six
          towns 0 faults. Every base zone (probe `evall $(seq 1 255)`): 56,162 events, 51 stop. 43 of
          those are loops waiting on a Work_Zone value another request sets (the client runs several
          requests at once; e.g. zone 94 entity 17162929 event 20 polls Work_Zone[9]); 8 reach 0xF0,
          0xFF, 0xFC, 0xF8, 0xDA or 0xAE (zones 84, 85 and others in /tmp/evall.txt). 420 of 217,393
          printed lines name an id the zone bank does not have.
      (b) [x] 0x7Fxx game values: job, race, level and server id are served from WorldState (0x7F06/07/
          08/0A for the event's entity, 0x7F86/87/88/8A for the player). Positions and facing (0x7F00..03,
          0x7F80..83) still read 0. Not yet seen to change a branch live;
          2026-10-10: positions and facing served too, per the XiEvents notes: thousandths of a yalm in
          x, y (height), z order, facing 4096 to the turn (our byte x16), for the event's entity and the
          player. Who reads them (probe evall with VELLICHOR_EVPOS=1 over six towns and East
          Sarutabaruta): only Chabobo (Windurst Woods, events 841-843) and Niscoliette (San d'Oria,
          988-990), both status 2 in npc_list, so not reachable for a live check now;
      (c) [x] the 0x05C reply's numbers go where the start's do, Work_Zone[2..9]; the home point's
          second-level menu masks come out right after its update replies;
      (d) [~] UNBLOCKED 2026-11-26: compare against the same NPC's dialog box in the retail client in the VM. Dialog box (GameHud, bottom-centre above the hotbar, movable as
          "dialog"): speaker name, the full line, an [Enter] prompt, shown while the line waits; the chat
          log keeps every line too. Seen live (/tmp/vel-live-0021.png: the home point line in the box;
          /tmp/vel-live-0027.png: the labelled menu after Enter). Not retail's frame art;
      (e) cutscene staging (camera, motion, effect opcodes) is still skipped by size.
          2026-10-10, motion part started: opcode 0x2C (the client's CodeSCHEDULOR, from atom0s's xievents
          notes: actor, actor, FourCC action) now runs. EventVm.Schedulers collects each (actors resolved as
          GetActorIndex does: 0x7FFFFFF8 the event's entity, 0x7FFFFFC0/F0/F9 the player, a server id as it
          stands) and the host queues them with the server's 0x038 runs, so EntityRenderer.RunSchedulers plays
          them from the entity's own DAT. Over eleven towns and East Sarutabaruta (probe evall with
          VELLICHOR_EVSCHED=1) events run 1,508 schedulers: gak0/gak1 650, clp0 135, tlk0/tlk1 218, hap0/hap1
          159, exp0/exp1 103, the NPC gestures of retail dialog. They live in NPCs' own model DATs (184 DATs
          hold a tlk0; the Mog House moogle's is model 82, file 1382). DIALOGTEST: the moogle's event 884 runs
          hap0, tlk0, exp0, gak0 and more on the moogle, and its DAT's gak0 plays motions gak then ga1 (PASS).
          NOT seen live: the moogle's plain Mog House event (30023) runs none, and 884/885 are quest dialogs.
          Dressed NPCs (race looks) have no gesture schedulers in their race DATs; where theirs live is not
          found. Left: camera and effect opcodes (the waits: see below).
          2026-10-10, map schedulers: 0x039 and event opcode 0x2D (CodeMAPSCHEDULOR, XiZone::SetAction) name a
          scheduler in the ZONE's DAT, not the entity's. The queue now carries a Map flag and EntityRenderer
          resolves those against the loaded zone's DAT (decoded once on first need, Main.ZoneEffects) and
          plays them at the entity. The server's only 0x039 sender is Dangruf Wadi's geysers ('kkj1..3', all
          in zone 191's DAT; DIALOGTEST "kkj2 starts generators (5)" PASS). LIVE (Zzthenenfen in the I-8
          geyser's trigger area): "[sched] 'kkj2' on blank: 5 generator run(s)" (it used to be "not in its
          DAT"). On screen a white column stands over the spot, but it was there before kkj2 fired too, so it
          is likely the zone's ambient steam; kkj2's own spray is not told apart in the frames. Only two town
          events use 0x2D (zones 238 and 241).
          2026-10-10, NPCs turn to the player in dialog: opcodes 0x1E (the event's entity faces the one it talks
          to), 0x4A (CodeDTURA: the first entity's yaw set toward the second) and 0x79's plain forms now give
          EventVm.LookAts, and EntityRenderer holds that facing while the event lasts, then eases back to the
          server's heading (FaceDuringEvent). In Windurst Woods 689 events use 0x1E and 155 use 0x4A; probe evall
          with VELLICHOR_EVLOOK=1 shows 70 NPCs' default talk events turning them to the player (Mul Betreh 431,
          Kohpe Takhabio 423, Apururu 274 and on). LIVE (Zzthenenfen talking to Mul Betreh): "[event] 0x10F1096
          turns to face 0x1E" and her line in the dialog box. SEEN IN GAME (rerun with "/target Mul Betreh" and
          "/lockon" to aim the camera): side-on before the talk, facing Zzthenenfen during her line
          (/tmp/vel-face-cmp.png).
          2026-10-10, cutscene camera: opcode 0x46 (CodeDEFCAMERA) 1 takes the camera from the player and hides the
          menu windows, 0 gives it back, 2 reports whether the player has it (EventVm.CameraLocked). The host now
          closes open menus (not the event's own) and stops keyboard and mouse camera input while it is on, and
          frees it when the event ends. Camera MOVES are not opcodes (xievents lists none); they would come from
          scheduler ops, not decoded. DIALOGTEST: Rakoh Buuma's event 121 engages the lock (PASS). NOT seen live
          (no reachable event uses it on demand).
          2026-10-10, rest motions: 0x5E (the event's entity) and 0x6B (another) stop what an entity plays and set its
          resting motion to a FourCC (EventVm.IdleMotions). Over ten towns events do it 784 times, 756 of them
          "idl0" (end a gesture), the rest "dft0", "id10", "cry0" and a few others. EntityRenderer.RestEntity
          cancels the entity's pending scheduler motions, lets a held pose go, and rests it in any motion that is
          not the plain idle. Probe-level only (no live event picked yet).
          2026-10-10, the scheduler wait: opcode 0x53 (CodeWAITSCHEDULOR) holds the script while an entity still plays
          a named scheduler. The VM asks the host (SchedulerBusy) and stops with WaitScheduler, re-run every frame;
          EntityRenderer counts a run as busy while queued or until its last motion's clip ends. So an NPC's line
          now waits for the gesture before it. DIALOGTEST: event 942 of 17764393 waits on "thk2" for three asks,
          then ends (PASS). 0x54 and 0x55 (zone and main schedulers) still step over. Not seen live.
          2026-10-10, fades and the map: opcode 0x6C (CodeTRANSPAR) fades an actor's alpha (0x80 opaque) over a number
          of frames; EventVm.Fades runs it through the shared TintTrack (EntityRenderer.FadeEntity), without the
          client's yield, so the script runs on while it fades. DIALOGTEST: event 869 of 17764470 sets its entity to
          128 (PASS). Opcode 0x8D opens the map window (OpenMap2): the first value a zone id or an area code (-4, -5
          in town events), the second a map index; our map shows the current zone, so it opens for that zone or an
          area code and logs the rest. IN GAME (Zzthenenfen, Lago-Charago in Windurst Waters, "See the stellar map?"
          then "Stellar!"): "[event] map -4 0: opened" and the Windurst Waters map on screen (/tmp/vel-live-0032.png).
          Left in this item: camera moves (inside schedulers, not decoded) and the event's sound opcodes.
          UNBLOCKED 2026-11-26: cutscene camera moves are scheduler ops nobody has documented (xievents has no
          camera-move opcode, AltanaView draws no cameras). Decompile the scheduler's camera case in
          ~/Code/RE/ffxi-retail/FFXiMain_u.dll with Ghidra. Sound files and playback exist now (2026-11-26, see the
          sound item: corpus/sound*, Render/SoundEffects.cs); what is left is which event opcodes play one.
- [x] **Using an item did nothing.** FIXED 2026-10-10, VERIFIED IN GAME (Zzthenenfen, /item "Silent Oil" <me>). The
      server's 0x037 validator drops any packet whose ItemNum@8 is not 0 ("ItemNum not 0", c2s/0x037_item_use.cpp;
      it finds the item by container and slot), and we sent the item id there, so every item use vanished without a
      word; the old check-off predates that validator. ItemNum is 0 now and the log reads "Zzthenenfen uses a pot of
      silent oil." Found while adding start and finish motions for every action, not only casts: a start action
      (category 7 "cate", 8 the spell's, 9 "cait", 12 "calg", interrupts "sp..") queues its FourCC as a scheduler,
      an item's finish (category 5, now an event like the no-number spells) runs "shit", a finish with no scheduler
      of its own (2, 3, 6, 11) lets go of the start's held pose, and a newer scheduler on an actor cancels the
      older one's unplayed motions. Frame capture of the item use: idl0, mi00+mi01 (cait), mi20+mi21, mi30+mi31
      (shit), idl0 (Silent Oil count put back after three runs).
- [x] **Two offline self-tests had gone stale.** FIXED 2026-10-10, all self-tests rerun. LOADERTEST read ping's
      counters from Hosts[0], but since the load list (scripts/init.txt puts timestamp first) ping is not first,
      so it failed with "attempt to concatenate global '_ping_pkts' (a nil value)"; it now asks every host.
      SWINGTEST read the stance half a second after engaging, during the weapon draw (in*) added this session,
      and failed with "engaged stance is 'ina0'"; it now waits for the draw to end. Results: DIALOGTEST,
      DMSGTEST, LOADERTEST, ADDONTEST, EVENTTEST, LUATEST, HOOKTEST, BUFFTEST, HOTBARTEST, LINKTEST,
      SEARCHTEST, TOTTEST, ACTTEST, SKYTEST, SPELLFX, NPCTEST and SWINGTEST (3/3) all pass, 0 FAIL.
- [x] **The "In event" prompt stayed up after every event the client ended.** FIXED 2026-10-10, VERIFIED IN
      GAME. Found on the geyser run: after "[event] event 10 finished with 0" the HUD kept "In event #10 press
      0-9 to answer, Esc to leave". The client ends an event with 0x05B mode 0 and the server answers only
      0x052 mode 1 (receive-pending; LandSandBoat 0x05b_eventend process), never a release, while we
      cleared the event only on a release. WorldState.ClearEvent is the one way out now: the release path
      uses it and both client end paths (the VM's end, EndCurrentEvent) call it after sending the end. Rerun
      in the same spot: no prompt after the event (/tmp/vel-geyser2.png).
- [ ] **Invisible helper NPCs show nameplates** ("blank", model 50: Dangruf Wadi's geysers read "blank" in
      green). NEGATIVE RESULT 2026-10-10: retail's Flags1 TargetOffFlag (bit 19, 0x22 bit 3, XiPackets) is
      set by the server's entity_flags 2051 on these, but also by 2075 and 6147 on Unity Masters, Mog House
      moogles and 1,810 doors, all targetable in retail, so for NPCs that bit does not mean untargetable
      (XiPackets warns the NPC packet reuses the flags). Reverted. What retail keys on (model 50 itself, the
      name, or another bit) needs a look at one of these in retail.
      UNBLOCKED 2026-11-26: target a "blank" helper NPC in the retail client in the VM and screenshot it.
- [x] An NPC's event started 5 s after talking to it in the first half minute after zone-in. The server
      sends one datagram per datagram it receives (map_networking.cpp), each filled to ~2,500 bytes, so its
      zone-in backlog drained at our 400 ms send cadence: 23 s, with the 0x032 queued behind it. The send
      loop now answers at once (100 ms floor) whenever a datagram arrives full; the startup gameok resends
      still count in 400 ms steps. Verified live: talk to Home Point #1 at 18,399 ms, event running at
      18,629 ms (was 18,793 to 23,862), no md5 failures, clean logout.
- [x] Talking to an NPC more than 6 yalms away did nothing: the server ignores the 0x01A silently
      (0x01a_action.cpp checks distance <= 6). Main.TalkToNpc (now the one path for Enter and @talk) prints
      the system table's "Target out of range." (7031 #9) and sends nothing. Verified live from 12.6
      yalms. Whether retail uses that exact line for NPCs is my best match from the banks, not confirmed.
- [x] Enter-to-talk targeted no town NPC at all: TargetedNpc required allegiance 2..4, but the server only
      sends allegiance with an HP update, so every Windurst Woods NPC read 0 (seen with @ents). Now a zone
      entity that is neither a player nor a combatant. Verified live: talked to Pattsu-Yabittsu (above).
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
- [~] AWAITING Jason. Labelled NPC option menus: done through the event VM (see "NPC dialog and option
      menus through the event VM", verified live on Pattsu-Yabittsu and Home Point #1). The numeric picker
      stays as the fallback when no script resolves.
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
      CORRECTION 2026-10-10: that covered the parse only. The self model was built once at zone-in and never
      again (UpdatePlayerModel was a one-shot), so a gear swap changed MyLook and nothing on screen; other
      players' models were the same (EntityRenderer.EnsureVisual returned once a model existed). FIXED, VERIFIED
      IN GAME: both now rebuild when the look changes, decoding the new model on a worker while the old one
      stays up (Main.AttachPlayerModel, EntityNode.BuiltLook). Zzthenenfen, "/equip body" then "/equip body
      \"Leather Vest\"": "[self-model] built: ... body=1", "... body=0", "... body=1".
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
- [~] AWAITING Jason. Quest and mission flow (depends on the event VM). 2026-10-09: one quest done end to
      end live: Paying Lip Service (Tapoh Lihzeh, Windurst Woods): offer event 477 with its labelled
      Yes/No, accept, hand three beehive chips over 0x036, reward event 479, +150 gil in the database.
      Missions and cutscene-heavy quests (zone-actor events, 0x47 position updates) not yet tried.

## Phase 4. Economy and social

- [x] Trade with a player (0x032 request / 0x034 offer / 0x033 accept-confirm-cancel; Trade menu)
- [x] Trade / turn-in to an NPC (same 0x032/0x034/0x033 verbs; target an NPC and offer)
- [x] Delivery box. Receiving DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen in the Mog House, a Bronze
      Ingot put in delivery_box from Zenku): opening the box pulled the parcel in from the queue (slot 8 to
      slot 0), the page listed "Bronze Ingot from Zenku", and Take moved it to inventory slot 20 (server
      result 0x01, the box row gone). It had never worked against this server. Bugs fixed: the server
      validates every 0x04D field per command and unused ones must be -1, where we sent 0; the slot belongs
      in PostWorkNo, not ItemWorkNo; 0x0E opens the incoming box and 0x0D the outgoing (ours were swapped);
      0x04B box numbers are 1 incoming and 2 outgoing (the parser read 0 as incoming); and opening needs
      retail's sequence (open, Work to list, Check for new parcels, Recv each into a free slot). Each parcel
      now offers Take or Return to sender. Sending DONE too, VERIFIED IN GAME the same day: Delivery > Send
      opens the outgoing box (0x0D, Work on box 2) and lists it; an unsent parcel can be taken back (one of
      the old unsent gil parcels came back, gil 5018 to 5019); "Send an item" picks an inventory stack,
      takes the recipient from the next typed line, and sends Set + Send. A Bronze Ingot went to Zenku:
      delivery_box has it queued for Zenku (box 1, from Zzthenenfen) and Zzthenenfen's outgoing slot 2
      marked sent. A successful Get, Clear or Reject now empties its slot (the reply still names the item,
      so the slot used to stay full). Return to sender VERIFIED IN GAME as well: Zenku, logged into its Mog
      House, pulled the ingot in and returned it (0x09, result 0x01), and it now waits in Zzthenenfen's
      incoming queue. Zenku's position and flag are restored.
- [x] Auction house (bid, sell, sales status) over the map server's 0x04E/0x04C
- [x] Auction house browse: category tree, per-item listing counts and sale history over the search
      server (TCP_AH_REQUEST 0x15, TCP_AH_HISTORY 0x05/0x06); live-verified, real prices and names
- [x] Bazaar: browse a target's (0x105) + buy (0x106) + open/close own (0x109/0x104); menu lists items with price/qty
- [~] Linkshell equip/unequip via 0x0C4 + menu DONE, create DONE (see Linkshell under section 3). TODO: break
      a linkshell, and manage (kick a member, 0x071 kinds 1 and 2, needs a second member)
      2026-10-10: breaking a linkshell is dropping its shell (the server's 0x028 item-dump handler calls
      BreakLinkshell), and dropping items is built (EntityBridge.DropItem); not done live because it would destroy
      the test linkshell for good, so create a throwaway linkshell and break that one. Kicking needs the member online (CLinkshell::RemoveMemberByName walks
      the online members only).
      UNBLOCKED 2026-11-26: bot1 or testheal runs an XiHeadless brain in the linkshell while Vellichor is on
      headlesstesting. First step: a concurrent-bot option in live.sh.
- [x] Search: /sea, /who, job/level/race/nation filters (search server, port 54002; live-verified
      against real players; bit stream pinned byte-for-byte to the server's own packBitsLE)
- [x] [live] Search comment reply parse. Verified in game: Zzthenenfen set the comment "Vellichor comment
      read back test" through the Search comment menu (0x0E0), and SearchClient.SearchComment read the
      same text back from the search server five seconds later.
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
- [~] LuaJIT native packaging for win-x64 + export bundling (dev is osx-arm64 by absolute path)
      2026-10-10, BUILT: native/win-x64/lua51.dll is the same Windower-syntax-patched LuaJIT v2.1,
      cross-compiled with mingw-w64 (recipe in native/patches/README.md); objdump shows the Lua C API
      exported and only KERNEL32 and the Universal CRT imported. LuaState resolves per platform, beside the
      executable first (an exported build cannot load out of its .pck) then native/<rid>/; the mac dev path
      still loads (addon test clean). release.yml copies the library beside Vellichor.exe and into
      Vellichor.app/Contents/MacOS. A local "Windows Desktop" export gave Vellichor.exe, .pck, the .NET
      data folder and lua51.dll side by side. UNVERIFIED: running it on Windows (no Windows machine here;
      Jason's), and the CI steps themselves (they run on a release, which needs a push).
      2026-10-10: the macOS library is now universal (arm64 + x86_64, lipo of two builds from the same
      patched tree) at native/osx/ (was native/osx-arm64/), matching the universal app; the addon self-test
      passes 44 checks on it here (arm64 slice). The x86_64 slice is unexercised (no Intel Mac).
      UNBLOCKED 2026-11-26: the VM is Windows 11, so copy the win-x64 export over scp and run it there. The
      x86_64 slice runs here under Rosetta with arch -x86_64. Still Jason's: the release workflow, which runs on a
      push. See Needs Jason.
- [x] Resource tables to Lua (res.items/spells/abilities/buffs lazy via require('resources'); verified)
- [x] Auto-translate {token} encode/decode. Wire form is 0xFD + 4 key bytes LE + 0xFD; table of 28,347
      phrases generated from the server's autotranslate.cpp into data/autotranslate.json. Incoming chat
      decodes tokens to {Phrase} (was ASCII-mangling them to '?'), outgoing SendChat encodes them, and
      addons get res.auto_translates, windower.auto_translate_key and windower.chat.input.
      VELLICHOR_ATTEST=1 round-trips 27,219 phrases plus 8 edge cases; addontest covers the Lua side.
- [x] Packet hook API exposed to Lua (register_incoming/outgoing; rewrite=inject, false=block; addon self-test)
      VERIFIED IN GAME 2026-10-08 with Windower's convention (true blocks, a string rewrites): Battlemod
      blocked a live 0x029 and rewrote a live 0x028, and Ashita's singlerace rewrote live 0x00E spawns.
      History: UNCHECKED 2026-10-08: the hooks exist, but `false=block` is the opposite of Windower's convention,
      where returning `true` blocks. Real addons rely on it: Battlemod's incoming chunk handler
      (battlemod.lua) and GearSwap's outgoing text handler (triggers.lua) both `return true` to block.
      The self-test passed because it tested our convention, not Windower's. See the fix item below.
- [x] Serialise every entry into a LuaJIT state behind one reentrant gate, so network-thread packet hooks
      cannot overlap main-thread prerender ticks. Windower needs a hook's block/rewrite answer
      synchronously, so this serialises rather than deferring. VELLICHOR_LUARACE=1 races 4000 hook
      calls against 2000 ticks: passes with the gate (max wait 0.37ms), SIGSEGV without it.
- [x] Windower 4 API surface (DONE: register_event('incoming chunk'/'outgoing chunk') via Lua prelude, addon-verified.
      DONE: get_player/get_mob_by_target/get_mob_by_id/get_items, add_to_chat, register_event(prerender), packets.inject_in/out, set_equip. TODO: resources/res tables)
      2026-10-10: the resources/res tables are in (Addon/Windower/LuaLibs/resources.lua), and Battlemod, GearSwap and
      InfoReplacer load them (require 'resources'); Battlemod's condensed lines and GearSwap's set loads are verified in
      game in their own items.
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
      3. The native `pack` module reimplemented in Addon/Windower/LuaLibs/pack.lua (was addons/libs) over LuaJIT's bit library, bN
         bitfields included. 20/20 tests, including the real b9b7H FFXI packet header round-tripping.
      4. socket and mime stubs. GearSwap requires both and calls neither; the stubs raise rather than guess.
      5. The nineteen res tables it checks at startup, built from our data (jobs, elements, slots, bags,
         races, weather, moon phases, skills real; five present but empty).
      6. Addon/Windower/LuaLibs/resources.lua (was addons/libs), reproducing Windower's query API (res.bags:equippable(true):extract())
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
- [x] GearSwap actually swapping gear end to end. Loading, command dispatch and action decoding all work now.
      Correction 2026-10-08: a job file and a live session are NOT all that remains. GearSwap's swap for
      spells and abilities runs from its `outgoing text` handler (triggers.lua): it catches the typed
      `/ma "Cure" <t>`, builds the action packet itself, equips the precast set, and returns `true` so the
      client doesn't send the typed command. We never raise `outgoing text`, and our hooks don't treat
      `true` as block. Depends on the three hook items below.
      2026-10-10, live run with the real GearSwap (Windower/Lua, addons/GearSwap, git-excluded) and a
      test job file (data/Zzthenenfen_WAR.lua: Provoke's precast equips the Butterfly Axe). Gaps found, in
      order, each fixed below as it is cleared:
      (1) [x] windower.text / windower.prim did not exist; GearSwap wraps both at load. Now state-keeping
          stand-ins (nothing drawn yet; drawing them is item (6)). GearSwap then loads.
      (2) [x] windower.convert_auto_trans (AutoTranslate.Decode behind it).
      (3) [x] "lua invoke <addon> <function> [args]" (and "lua i"), plus send_command's ';' chains with
          '@' and "wait N" (GearSwap sends '@wait 1;lua i gearswap refresh_user_env').
      (4) [x] Resource rows to Windower's shape: res.jobs 0 and 23, res.elements 15, weather element and
          intensity, bags with api / command / access strings and Recycle (17), res.regions; Windower's
          own spells, job_abilities, items and buffs files (res/, git-excluded) fill the lazy tables so
          addons can iterate them by name and prefix, with jobs / races / slots as S{} Sets; item rows
          from the client carry en, english, english_log, category, level, jobs, races, slots.
          windower.ffxi.get_items() in Windower's shape (every bag by api name, indexed by slot, gil,
          equipment), get_player() with vitals, jobs, race_id, status, nation, buffs and named skills,
          get_mob_by_index, get_abilities, get_spells, get_mob_by_target('<t>') with brackets.
          THE BIG ONE: data:unpack returned lpack's next position before the values, so every addon
          reading a packet got that position instead (GearSwap took 145 as the player's name; Battlemod
          has been reading the same shifted values). It now returns the values only and takes Windower's
          bit offset; VELLICHOR_ADDONTEST checks it.
          New data: tools/item-equipment.sh exports the server's item_equipment (level, jobs, slot,
          su_level) to data/item-equipment.json, which replaces item-slots.json (GameData.ItemEquip and
          ItemSlotMask from one file; the old file had 651 items the server does not have and 209 slot
          masks that disagreed with it). No race column exists there, so every race is allowed.
      (5) [x] VERIFIED IN GAME 2026-10-10 (Zzthenenfen, East Sarutabaruta, VELLICHOR_ADDONS=1): GearSwap
          says "Loaded your Zzthenenfen_WAR.lua file!", "//gs equip provoke" put the Butterfly Axe on
          (char_equip main = inventory slot 3, the axe), and END TO END: after "/equip main" took it off,
          "/ja \"Provoke\" <t>" was caught by GearSwap's outgoing text handler (the client sent no
          action of its own), its precast equipped the axe, and its own 0x01A landed: "Zzthenenfen uses
          Provoke" (Battlemod's line), the axe on in the DB afterwards. The injected packet first failed
          ("Bad packet size 01A": GearSwap writes its header size byte by hand); EntityBridge.InjectRaw now
          writes the header from the id and the real length, padded to whole words.
          New test hooks: "@lua <addon> <expression>" prints an expression evaluated in that addon.
      (6) moved to its own item below.
- [x] **Draw windower.text objects on screen.** windower.text / windower.prim now keep each
      object's settings (location, text, visibility) but draw nothing; many addons (and Windower's texts
      library) show their output that way. Found 2026-10-10 bringing up GearSwap.
      DONE 2026-10-10, VERIFIED IN GAME: every text change goes to Addon/TextObjects (create, delete, text,
      location, visibility, font size, colour, background colour and visibility, bold) and TextLayer
      draws each visible object as a label at its screen position. Created from Lua in a live session
      ("@lua ping (function() windower.text.create('vtest') ... end)()"): "Hello from windower.text" at
      (700, 220), pale yellow on the dark background (/tmp/txt_c.png).
- [x] **Draw windower.prim objects** (rectangles and images). They keep their settings but draw nothing.
      DONE 2026-10-10, VERIFIED IN GAME: prims go through the same registry (as "prim:<name>"): position,
      size, colour (a, r, g, b), visibility and set_texture (an image file path; without one the prim is a
      filled rectangle). From Lua, a 240x60 blue box at alpha 180 drew at (700, 220) (/tmp/prim_c.png).
- [x] **An addon host once failed in the shared prelude.** One live run on 2026-10-10 logged "ashita
      'chatmon' failed: windower prelude failed: [string]:248: attempt to index a boolean value" (the
      line is res.jobs[id] = ..., right after res.jobs = {}); the next three runs loaded every addon.
      FIXED 2026-10-10: a race. AddonHost joined the shared packet and text chains before its preludes
      ran, and the preludes run outside the gate; the Windower prelude registers an incoming hook partway
      through, so the network thread could call into the state while the prelude still ran. The host now
      joins the chains last. ADDONTEST "race" builds 25 hosts while a thread fires packets: with the old
      order the process aborts (exit 134, "mutex lock failed"), with the fix it passes (45 PASS, DONE).
- [x] **DESIGN: one event pipeline and one chat path for both Windower and Ashita.** BUILT 2026-10-08.
      PacketHooks carries one PacketEvent and TextHooks one TextEvent (original, modified, mode,
      mode_modified, blocked, injected); each addon host adds one entry per chain in load order; the
      Windower and Ashita preludes are adapters onto it. Chat output: windower.add_to_chat and
      AddChatMessage both go to WorldState.AddChat. Commands: windower.chat.input, send_command and
      QueueCommand all reach RunMacroLine, which the chat box now submits to as well. In game, Ashita's
      timestamp, stfu and tokens ran in one chain and each saw the others' edits (stfu matched on
      timestamp's stamped line). Original design note follows. Decide this before
      fixing either framework's hooks, or we build two. The frameworks differ only in convention:
      Windower answers with return values (`true` blocks, a string rewrites, text events return
      `modified, color`); Ashita mutates an event object (`e.blocked = true`, `e.message_modified`,
      `e.mode_modified`, `e.data_modified`, with `e.message`, `e.mode`, `e.data` and `e.injected` left
      as the originals). Build one canonical event, Ashita-shaped because it carries more (original,
      modified, mode, mode_modified, blocked, injected), run every addon against it in a defined order,
      and adapt Windower's return values onto it. Event mapping:
      Windower `incoming text` = Ashita `text_in`; `outgoing text` = `text_out`;
      `incoming chunk` = `packet_in`; `outgoing chunk` = `packet_out`;
      `addon command` / `unhandled command` = Ashita `command`.
      Chat output too: `windower.add_to_chat(mode, text)` and Ashita's
      `IChatManager:AddChatMessage(mode, indent, msg)` / `Write(mode, indent, msg)` take the same retail
      mode numbers, and both frameworks' colour helpers emit the retail client's own in-band escape bytes
      `0x1E` and `0x1F` (Windower `libs/chat/colors.lua`; Ashita `libs/chat.lua`, where `\30` and `\31`
      are those bytes). So one chat renderer implementing those two codes serves both. Commands likewise:
      `windower.send_command` and `IChatManager:QueueCommand(mode, command)` should share one path.
- [x] **DECISION for Jason: can Windower and Ashita addons run in the same session?** Retail players run
      one framework or the other; our client hosts both. Recommendation: yes, in one shared chain in
      load order, so each sees the other's blocks and rewrites. The alternative is one framework per
      session, which is simpler but loses the ability to mix.
      DECIDED 2026-11-26 (Jason): Vellichor supports both, so the shared chain that runs today stays.
- [x] **Ashita: honour rewrites.** VERIFIED IN GAME 2026-10-08. Correction to the first fix: real Ashita v4
      addons never assign e.data_modified; they cast e.data_modified_raw with ffi and poke bytes
      (singlerace, sexchange, nokb, filters, chatfix, gateway, peekaboo). The event now carries real ffi
      buffers (data_modified_raw, data_raw), data_modified reads the buffer live, assigning a string still
      works, and ashita.bits.unpack_be/pack_be read the game's bit order. In game: Zenku crossed Woods to
      Walls with `/singlerace npc on`, and the client logged "[hooks] 0x00E rewritten by an addon": the
      NPC spawn bytes the parser read were singlerace's, not the server's. PacketHooks now logs the first
      block and first rewrite of each packet id, so any live run shows addon effects. The `packet_in` / `packet_out` adapter in `Addon/Ashita/AshitaApi.cs`
      returns `e.data`, but Ashita addons rewrite through `e.data_modified`, so every rewrite is dropped.
      Supply `data_modified` (and `data_raw`, `size`, `injected`) the way Ashita does.
- [x] **Ashita: one event object per event, shared along the chain.** Done for text and packets. Text is
      proven in game (see acceptance). The packet side is proven offline only; close with a live
      packet_in pair. Each registered handler currently
      gets a fresh `e`, so a later addon can't see an earlier one's `e.blocked`. Real addons check it:
      tokens returns early `if (e.blocked)`.
      PACKET SIDE VERIFIED IN GAME 2026-10-10 (Zzthenenfen, VELLICHOR_ADDONS=1): with "@lua", stfu (later
      in the chain) registered a packet_in handler counting 0x00E and whether e.blocked was set, then
      timestamp (earlier) registered one blocking 0x00E for one typed-line interval and unregistered it.
      stfu reported "62 seen, 25 blocked": the 25 that arrived while timestamp's handler was on carried
      its e.blocked across to the next addon's handler.
- [x] **Ashita: fire `text_in`, `text_out` and `command`.** VERIFIED IN GAME 2026-10-08 (Zenku, bot1):
      text_in stamped every log line including the server's own "Experience point bonus" line; command
      consumed `/ts help` and `/ts fmt` before they ran; text_out rewrote `%pname% on %pmjob%` to
      `Zenku on Monk`. Handler errors now print to the client log with event and alias. Original note: All three are recorded and never raised.
      timestamp rewrites both `e.message_modified` and `e.mode_modified`; stfu blocks and rewrites
      `text_in`; tokens rewrites `text_out`; chatmon and autorespond register `command`.
- [x] **Ashita acceptance, in game:** VERIFIED 2026-10-08, unmodified addons from Ashita-v4beta, live on
      Zenku: timestamp stamps every incoming line in its 0x1E colour; stfu hid a back-to-back repeated
      "Target out of range." (and correctly let a repeat through when a server line came between, which
      is stfu's real behaviour) and rewrote `<call3>` to `(call3)` through ashita.regex; tokens expanded
      `%pname%`, `%pmjoblvl%` and `%pmjob%`; `/ts fmt <%H:%M>` changed the stamp live and was saved to
      config/addons/timestamp/Zenku_38/settings.lua. Needed on the way: GetChatManager
      (ParseAutoTranslate, AddChatMessage, QueueCommand), GetParty, GetPlayerEntity, ashita.regex,
      print to the chat log, a lua-struct global (Addon/Ashita/LuaLibs/struct.lua), real ashita.fs with
      Windows paths mapped to this machine's, and the real loader using the probe's Ashita prelude
      (AshitaApi.AddonPrelude, one copy) so Ashita libs resolve. Original item: timestamp stamps incoming lines, stfu hides what it's configured to,
      tokens expands its `%tokens%` in outgoing chat, and each addon's own slash command responds.
- [x] **Windower's hook return convention.** CHUNK SIDE VERIFIED IN GAME 2026-10-08: Battlemod's `return
      true` blocked a live 0x029 and its string return rewrote a live 0x028 (the hook log names both).
      Fixed 2026-10-08 for chunk and text events (true blocks, a
      string rewrites, `modified, color` for incoming text). TEXT VERIFIED IN GAME 2026-10-08 with
      unmodified Windower addons on Zenku: Silence's `return true` kept "Equipment changed." out of the
      log, timestamp's `return modified, newmode` stamped every line, InfoReplacer's string return
      rewrote `%name ... %main_job_level` to `Zenku ... 1`. Left: a chunk-event block or rewrite in game
      (Battlemod is the test). For chunk events, `true` blocks and a string rewrites; for
      text events, `true` blocks and `modified, color` rewrites. Ours blocks only on `false`, in the
      `run()` chain in `Addon/Windower/WindowerApi.cs`. Fix it and add a self-test written against the
      real addons' convention rather than our own.
- [x] **Raise `outgoing text`** VERIFIED IN GAME 2026-10-08: Windower's InfoReplacer and Ashita's tokens
      both rewrote typed lines live, and Ashita's timestamp consumed its own commands. Wired 2026-10-08 at RunMacroLine, the one entry for typed, macro and
      addon lines; the chat box no longer parses channels itself. The chain runs in game (Ashita side
      proven); a Windower handler has only run offline. for every line the player sends (chat and slash commands), synchronously,
      before it is acted on, honouring block and rewrite. Without it GearSwap loads but never swaps for a
      spell or ability.
- [x] **Raise `incoming text`** VERIFIED IN GAME 2026-10-08: Windower's timestamp and Silence and Ashita's
      timestamp and stfu all acted on live lines, server lines included, in one chain (Windower's stamp
      then Ashita's on the same line). Wired 2026-10-08 at WorldState.AddChat, so every log line passes it,
      with a guard so a hook that prints does not recurse. Same status as outgoing: chain proven in game
      via Ashita, Windower handler offline only. for every line before it is shown, with Windower's arguments
      `(original, modified, mode, mode_modified, blocked)`, honouring block and rewrite. Battlemod
      depends on it.
- [x] **Events that can answer.** DONE 2026-10-08: text and chunk events run synchronously through
      TextHooks/PacketHooks and return the chain's result; RunMacroLine drops a blocked line and runs a
      rewritten one, AddChat drops a blocked line and stores the rewrite. Proven in game by the Ashita
      acceptance item. Original note: `RaiseEvent` is fire-and-forget (`AddonHost.RaiseEvent`,
      `AddonLoader.RaiseEvent`), so even a raised event's block or rewrite is lost. Text and chunk events
      need a synchronous raise that runs addons in load order and returns the chain's result. This is the
      core of the shared pipeline above, used by both frameworks.
- [x] **Inline chat colour codes.** 0x1E n renders since 2026-10-08 (GameHud.InlineColors, palette from
      the colour names in Ashita's chat.lua), seen in game on timestamp's stamp. Left: 0x1F n keeps the
      line colour, because our chat kinds are server channel numbers and there is no honest
      mode-to-colour lookup until the chat-mode model is unified. Original note: Windower text carries `\x1F n` (colour slot `n`, 1 to 255) and
      `\x1E n` (slot `n + 256`). Those slots are retail's Font Colors (say 1, shout 2, tell 4, party 5,
      linkshell 6, battle 0x32, system 0x79; full list in Windower's `libs/chat/colors.lua`). Render them;
      today they would appear as raw bytes. See the chat-mode item in "Retail parity" section 7.
      2026-10-10, state: 0x1F n now takes the colour of log mode n through the colour categories (the
      chat-mode model is unified; GameHud.InlineColors -> KindColor), and Shift-JIS pairs draw as one
      character (Battlemod's arrow). Windower's chat.lua says why the rest is hard: colour n up to 255 is
      0x1F n, 256 to 511 is 0x1E (n-256), the retail client's extended palette. We only have names for
      the indexes Ashita's chat.lua lists; Battlemod's party colours (501 = 0x1E 0xF5, 503 = 0xF7) and
      timestamp's 508 (0xFC) are not among them and keep the line's colour.
      DONE 2026-10-17, VERIFIED IN GAME (Zzthenenfen, zone 116, artifacts/live/chat-palette.png): retail's
      own tables, read out of FFXiMain.dll (unpacked with xi-on-anything's tools/unpack.py; notes in
      ~/Code/RE/ffxi-retail/chat-palette.md), now in UI/ChatPalette.cs. 0x1F n looks up message kind n
      (188 kinds) to a palette id; 0x1E n below 17 reads a fixed 17-entry table, from 17 up n is a palette
      id (51 ids; an absent id draws white, as the client does). Values are PS2 scale (say is 808080 and
      draws white), so channels are doubled; Ashita's chat.lua names agree (Coral, Lime, Salmon, Aqua).
      Seen live: Ashita timestamp's 0x1E 0x51 stamp in #A040FF, a kind-121 system line pale yellow, kind-123
      addon errors #FF5868, the /check mob name (0x1F 0x08) #FFC0FF. /chatcolor overrides still apply on top.
      Windower's 0x1E 0xFC (timestamp) and Battlemod's 0xF5/0xF7 are ids the palette lacks, so they draw
      white. Traced 2026-10-17: the DLL's lookup returns white for a missing id and chains nowhere, only a
      debug command and the Font Colors setter write the palette (existing ids only, ids 0x54-0x71), and no
      other path turns 0x1E into a colour. So in FFXiMain.dll they are white. Addon authors picking white
      defaults is odd, so Windower's Hook.dll (packed) may patch the lookup; reading the palette address
      from a running retail client under Windower would settle it. Not blocking: we match the DLL.
- [x] **APIs Battlemod uses that we lack:** `windower.ffxi.get_party`, `windower.send_command`,
      `windower.addon_path`, and the `packets` library (`require('packets')`). DONE 2026-10-08 and run in
      game: Battlemod loads unmodified, reads its settings, and prints its own condensed lines from live
      action packets ("[Zzthenenfen] 56 hit -> Savanna_Rarab"). Needed on the way, each found by a live
      error: get_party (over a party primitive now shared with Ashita's GetParty), coroutine.schedule /
      sleep / close on a real wall clock, res tables that fall back to table methods for non-id keys
      (table.it asked res.items for 'it'), Windower's job rows (en = 'Monk', ens = 'MNK') and job names
      on get_player, backslash paths for every addon (moved into the shared host), per-handler error
      reporting for chunk events, and Windower's generated res files (action_messages and four others)
      read from windower_path/res when present. Two real bugs: C# primitives answered on the main Lua
      stack when called from a coroutine (fixed in LuaState.RegisterGlobal for every primitive), and
      windower.packets.parse_action read 0x028 a byte early and MSB-first. The game parser was right; the
      fix is one decoder for both (XiHeadless.Game.ActionPacket) and VELLICHOR_ACTTEST now writes its
      packet in the server's bit order (17 fields, added effect included).
- [ ] **Battlemod running unmodified, end to end,** as the acceptance test for the items above: its
      condensed battle lines appear, the game's originals are suppressed, colours are right. In game.
      2026-10-08, in game: its condensed lines appear AND it suppresses our originals (a fight logged
      0 original lines and Battlemod's own in their place; before the mode work it was 1 and 1). Also
      seen live: it blocked a 0x029 and rewrote a 0x028 through the chunk chain. Left: colours. Its lines
      use 0x1E codes our palette does not name (0xF7, 0xFC) and its arrow is Shift-JIS 0x81 0xA8, which
      draws as two junk characters (see the colour-table and Shift-JIS items).
      2026-10-10: the arrow now draws as one character (Shift-JIS decode in the log), and Battlemod's
      packet reads are right for the first time: data:unpack returned the read position before the
      values, so every original:unpack it did (item ids, mob ids, chat info) was reading positions. Left:
      the extended-palette colours, blocked on the retail palette (see Inline chat colour codes).
      2026-10-17: the palette is in (Inline chat colour codes), but Battlemod's 0x1E 0xF5/0xF7 hit ids the
      static palette lacks and draw white; see the open question there. What follows is the earlier note.
      Stale 2026-11-26: the palette landed 2026-10-17, so this block is gone. Every other part of the acceptance
      test passes; what is left is the 0xF5/0xF7 question above.
- [~] **Melee hits run no scheduler: no hit spark, no swing or hit sound, no target reaction.** Found 2026-11-26 by
      the first retail side by side (retail.sh burst, Zzthenenfen vs a Crawler in East Sarutabaruta): retail draws a
      blue spark on each landed hit; Vellichor only plays the at0? clip (Main.PlayerCombatMotion, EntityRenderer
      AttackClip). What retail runs, read off the DATs: the battle DAT (Taru ROM/51/19) has one scheduler per swing,
      ati0..ati2 standing, atf0/atb0/atl0/atr0 by direction, bti0/bti1, cni0 and the cn?0 counters. Each plays the
      motion (op 0x05 at0?), names a sound with op 0x57 ("skaz", the swing whoosh, whose 0x3D chunk is in the
      weapon's or monster's own DAT, 2,430 DATs carry one) and calls "dada" in the common DAT (ROM/0/0). dada runs
      atpr (the hit effect: one of hit3, hit5, hit9, hi10 ... hi31, rifu), crtl (critical: hi14, hi29) and dam0 (the
      target's reaction: sb00..sb09, cnt0, damh, damg, sway, gurd, pary, gur1). The choice is conditional ops:
      0x69 if, 0x6B compare (operands 0x3001C, 0x1001C, 0x0C, 0x0F, 0x11), 0x64, 0x67 else, 0x6A end. Next: find
      what 0x6B's operands read (most likely the 0x028 result fields: reaction, animation, spike, knockback) in
      FFXiMain_u.dll's scheduler op table, run the conditionals, and run the swing scheduler on the attacker with
      dada on the target. Op 0x57 also joins the sound ops once its chunk is looked up across the actor's DATs.
      2026-11-26, BUILT AND SEEN IN GAME (log level; artifacts/live/melee-scheduler.png). The scheduler interpreter is
      decoded from FFXiMain_u.dll (~/Code/RE/ffxi-retail/scheduler-ops.md: dispatcher 0x10057dc0, table 0x1005da2c):
      0x6B a stack expression over the action result's fields (0x28 reaction, 0x2A animation, 0x2F added effect ...),
      0x64/0x65 fork the 0x69 block or the one after 0x67, 0x09 runs a scheduler on the target with roles swapped, 0x57
      one from the runner's DATs, and every op's delay is waited out after it. Vellichor.Dat/SchedulerVm.cs implements
      it and is now the one runner for effect timelines (EffectDecoder's main and Scheduled go through it). Each 0x028
      melee result carries its ActionResult (CombatFxEvent.Result); EntityRenderer.PlayMeleeRound runs ati<animation>
      over the attacker's DATs (EntityModelCache.ActorDats: battle DAT, skeleton, gear, or a monster's file, then
      ROM/0/0) against the target's. Live, Zzthenenfen vs Savanna Rarab and Carrion Crow: "[melee] 'ati0' ... 4 generator
      run(s), sounds se006048@0.50s (whoosh), se006049@0.68s (impact), se006009@0.68s (the crow's hit sound)", 29
      sounds played in 60 s. Ops 0x3D/0xAF are a random pick (handler 0x1005d5e9: one op up to the next 0x3E, 0x50 an
      empty slot), so "vdam" now voices at most one take. Frame strip (VELLICHOR_SHOT_EVERY=0.1, Crawler): the spark
      draws on the target, but as a large white-yellow burst with arcs, where retail's (retail.sh burst, same mob)
      is a compact blue flash. Found and fixed one cause: ROM/0/0 keeps each hit effect in its own directory and reuses
      generator names across them (two g010s, one drawing eis1, one hit3), and a timeline entry started every generator
      of its name. Schedulers now carry their directory (EffectDecoder.SchedulersOf), the interpreter names a start
      "syst/effe/hit1/g010", and EffectData.Starts matches by that key (bare name only when no generator has it).
      Second strip (Bumblebee, /tmp/vel-live-0001*.png): the spark lands on the target the frame after the damage
      number, still about three times retail's size and white. Left: (2) hit1's generators (eis1 x12 every 0.47 s,
      hit6 x20, the hit1 mesh) draw larger and uncoloured: check EffectSim's particle scale and the generators' colour
      keyframes against retail.sh burst frames of the same hit. (3) Monsters attacking us take the same path (actor any entity) but were not seen in this run's log.
      (4) Every effect timeline's start times changed with the DLL's delay model (Fire: g000 at frame 1, was 9; g003
      at 70, was 88); a spell needs a look again.
- [x] **Battle log from action packets.** DONE 2026-10-08, VERIFIED IN GAME (Zzthenenfen vs Savanna Rarab):
      0x028 results now queue combat-table lines like 0x029 and 0x02D already did, so melee, misses,
      criticals (two lines) and the monster's hits print with real names and numbers: "Zzthenenfen hits
      the Savanna Rarab for 56 points of damage.", "The Savanna Rarab hits Zzthenenfen for 1 point of
      damage." The d_msg decoder learned the combat table's codes (actor and target names, 0x12 numbers,
      spell/ability names, article, verb, plural, line break), read off real entries with
      VELLICHOR_DMSGDUMP; VELLICHOR_DMSGTEST pins four rendered lines. Added effects and spikes queue
      their own lines. Battle and system lines no longer get a speaker prefix ("Zenku: You cannot attack
      that target." printed the name twice).
- [x] Autoengage test hook picked unattackable entities (an outpost helper, then a Field Manual) because
      IsMob only checked allegiance. Fixed 2026-10-08: the 0x00E byte 0x25 bit 0x08 is set for living
      monsters, pets and trusts and never for NPCs (entity_update.cpp), so IsMob requires it; the hook also
      skips unnamed entities. Verified in game: it engaged a Savanna Rarab. The minimap's mob colour uses
      IsMob too and should now leave NPCs out. Seen in game 2026-10-08 (now through EntityRenderer.ColorFor):
      Windurst Woods radar all green, East Sarutabaruta monsters red.
- [x] Representative Ashita addons running unmodified. 2026-10-08: timestamp, stfu and tokens now run in
      game (see acceptance). Still to run live: chatmon, autorespond, logs, repeater, nokb, itemwatch.
      DONE 2026-10-10, VERIFIED IN GAME (Zzthenenfen; the six from Ashita-v4beta in plugins/, git-ignored):
      all ten Ashita addons load. logs writes every line to chatlogs/Zzthenenfen_2026.10.10.log, our own
      say included; repeater set "/echo rp tick", 3000 ms, started (the tick printed) and stopped;
      autorespond set its message, enabled, and answered a tell with it (a tell to herself, so it
      answered its own replies until turned off; left disabled); itemwatch saved its settings; chatmon's
      rules run on tells (its sound reports false) and /chatmon toggles its ImGui editor, which draws
      nothing here by design; nokb loads and registers packet_in (no knockback came to suppress).
      Fixed on the way: Ashita's 'load' event was never raised, so chatmon's settings were never loaded
      and Ashita's settings library crashed on the next 0x00A; GetMemoryManager():GetInventory() existed
      in no form (GetContainerCount 28, GetContainerItem(0, 1).Id 4636 live); ashita.misc.play_sound.
      Earlier status: they loaded and registered, but their text and command handlers never ran. `ashita.events.register` records `text_in`,
      `text_out` and `command` by name and nothing ever fires them, so timestamp, stfu, tokens, chatmon's
      text handlers, and every Ashita addon's own slash command are dead. Original note follows.
      Nine of ten real addons from the Ashita-v4beta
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
- [x] Incoming text hands addons the message without its sender, so timestamp lands after the name
      ("Zenku: [20:30:30] Experience point bonus..."), where retail stamps the start of the line. Addons
      should see the line as retail prints it, sender included, and the HUD should stop prefixing the
      sender itself. Seen in game 2026-10-08.
      RESOLVED (checked 2026-10-10): lines are stored as printed, sender included (ChatModes.Format), and
      WorldState.AddChat hands that line to the text chain; VELLICHOR_ADDONTEST passes "the printed line
      (sender included) passes the text chain", and live logs show timestamp's stamp at the start.
- [x] Battle lines carry retail modes. DONE 2026-10-08, VERIFIED IN GAME: each combat message's mode comes
      from data/battle-message-modes.json (generated by tools/windower-res.py from Windower's
      BSD-licensed action_messages.lua; source and licence recorded in the file), class letters resolved
      as Battlemod's color_filt does (damage 28 on you, 20 otherwise, and so on). Lines end with 0x7F
      0x31 like the game's own, which the chat window skips. A melee hit logged at mode 20.
      DECISION for Jason: this ships a table derived from Windower's data in data/. It is reversible; the
      alternative is no modes for battle lines unless the user's Windower res folder is present.
- [ ] Chat-mode model, step 1 DONE 2026-10-08, VERIFIED IN GAME (Zzthenenfen): the chat log now keeps
      retail log modes, not server channels (XiHeadless.Game.ChatModes, one mapping from the server's
      chat_message_type.h channels, "no speaker" variants included, to Windower's chat table). Our own
      say, tell and yell now print at all (the server never sends them back, so nothing showed) in the
      own-line modes 1, 4 and 3, a sent tell as ">>Name". NPC dialog is mode 150. Tabs and colours key on
      modes. Left: battle lines (mode by message and by who acted on whom, data we do not have natively),
      local system lines (bazaar, search, /echo) and channel 29 ("basic system messages") sit in mode 0;
      we echo a yell the server then refuses outside a city, which retail may not do; check the order.
      2026-10-10: battle lines carry their modes now (GameData.BattleMode; see the section 7 item, done),
      and the client's own notices moved to system 200. Left only: whether retail prints its own yell
      before the server refuses it outside a city.
      UNBLOCKED 2026-11-26: /yell outside a city in the retail client in the VM on a test account and screenshot the log.
      Everything else in this item is done.
- [x] Chat-mode model, findings 2026-10-08 (all acted on; the remainder lives in the item above): Windower's generated chat.lua maps server channel to retail log
      mode (say 0 -> 9, shout 1 -> 10, tell 3 -> 12, party 4 -> 13, linkshell 5 -> 14, system 6/7 -> 200,
      emote 8 -> 15, yell 26 -> 11, linkshell2 27 -> 214; own lines use the outgoing column 1-7). Combat
      lines take their mode from the message: Windower's action_messages gives a number for most (50
      starts casting, 122 out of range, 36 defeats, 131 experience) and D/M/H for damage, miss and
      healing, whose mode depends on who acted on whom. The combat DAT has no mode in its entries; each
      entry starts with 0x7F 0x31, the marker Battlemod expects at the end of a game line. Earlier note:
- [x] Addon modes are our chat kinds (server channel numbers), not retail log modes. timestamp's ignore
      list (190, 600, 702...) and its 150/151 NPC check compare against retail modes, so they cannot
      match. Same root cause as the chat-mode item in "Retail parity" section 7.
      2026-10-09: resolved by chat-mode step 1. WorldState.AddChat hands the text chain the line's kind,
      and the kind is now the retail log mode (ChatModes and GameData.BattleMode): tonight's logs show
      150 for NPC lines, 36 for "defeats", 122 for "out of range", 4 for a sent tell, 91 for a trust's
      call. What is left is the chat-mode item's own remainder (local system lines still in mode 0).
- [x] Addon load order is folder enumeration order. Ashita and Windower load in the order the user's
      script lists them, and that order decides who sees whose edits. Needs a load list.
      2026-10-09: AddonLoader reads the framework's own startup script beside the addons folder
      (scripts/init.txt "lua load|l <name>" for Windower, scripts/default.txt "/addon load <name>" for
      Ashita): listed addons load first in that order, the rest after in folder order. Verified offline
      (VELLICHOR_LOADERTEST): with "lua load timestamp / lua l ping" the log read timestamp, ping, then
      Silence, battlemod, InfoReplacer, eventprobe.
- [ ] Ashita's libs folder is expected at plugins/libs. They are GPL and not ours to ship (plugins/ is
      gitignored apart from its README), so find them in the user's Ashita install the way InstallLocator
      finds the DATs, instead of asking users to copy them.
      2026-10-09: built (Addon/AddonLibs.cs, shared with the Windower item below). The local libs folder
      still wins; without it the loader looks for <install>/addons/libs under Ashita, Ashita4, Ashita v4
      and Program Files on C:\ (Windows) or every mounted volume (macOS/Linux), through
      InstallLocator.OnWindowsDrive, which the game search now uses too. Addon and loader self-tests pass
      (43 + 2). NOT yet seen finding a real install.
      2026-10-17: the Windower half is verified in game (next item); the same search and ../libs/ mapping
      serve Ashita. No Ashita install exists on the VM's C: (searched the drive root, Program Files, Users
      and C:\Code), so the Ashita half can't be seen yet.
      UNBLOCKED 2026-11-26: copy ~/Downloads/Ashita-v4beta-main.zip to the VM over scp and extract it there.
- [x] A failed addon load crashed the client (SIGSEGV, 2026-10-08). VERIFIED IN GAME 2026-10-08: two
      Windower addons failed to load in a live session (before addons/libs held Windower's libs) and the
      client stayed up and logged out cleanly. Original note:: the host was disposed but its hooks
      stayed in the chains and the network thread called into the freed Lua state. Fixed: Dispose removes
      the host's entries and refuses late calls; offline check added. Close after a live run with an
      addon that fails to load.
- [x] Windower command routing. VERIFIED IN GAME 2026-10-08. Two bugs: a typed `//cmd` line never
      reached addons at all (RunMacroLine split `//ts` into a command named `/ts`; the earlier GearSwap
      check called the loader directly), and the loader sent every `//` command to every addon with the
      command word still in the arguments. Now the addon whose `_addon.commands` lists the word gets
      'addon command' with the rest, and an unclaimed word raises 'unhandled command'. In game:
      `//ts format (${hour}h)` reached only Windower's timestamp, which saved it and stamped `(21h)`;
      `//silence showone true` was unclaimed and Silence's unhandled-command handler took it.
      windower.send_command routes through the same path ('input ...' types the line). Offline:
      VELLICHOR_EVENTTEST=1 checks the routing.
- [x] windower.to_shift_jis / from_shift_jis (Windower's logger needs them; code page 932). Bytes that are
      not valid UTF-8 pass through, so colour codes survive; add_to_chat now keeps the addon's bytes
      instead of decoding UTF-8. VERIFIED IN GAME 2026-10-08: timestamp's logger line arrived with its
      0x1F 0xCF colour code intact (before the fix the colour byte became '?').
- [x] Shift-JIS in the chat window. DONE 2026-10-09, VERIFIED IN GAME: Battlemod's arrow (0x81 0xA8) shows
      as "→" ("[Zzthenenfen] 40 hit → Bumblebee"). The log still keeps wire bytes for addons; the chat
      renderer decodes Shift-JIS pairs and half-width kana for display through one helper
      (Vellichor.Net.ShiftJis), which windower.to_shift_jis now shares. Offline check in the addon test.
      Not covered: names drawn outside the chat window (nameplates, menus) still show a Japanese name's
      bytes as Latin-1; no case of that has come up on this server. Original note:
      The client decodes wire text one byte per character (Latin-1), but the game's text is Shift-JIS.
      ASCII is unaffected; Japanese names, item names and the full-width spaces addons insert (0x81 0x40)
      show as two junk characters. Decode Shift-JIS for display while addons keep the byte view.
- [x] Windower's colour helpers emit codes our palette does not name (timestamp's stamp is 0x1E 0xFC,
      from `:color(201)`), so they draw in the line colour. Get the full retail font-colour table rather
      than the subset Ashita's chat.lua names.
      2026-10-09: 0x1F n (colours 1-255) now render as our colour for log mode n, which is what Windower's
      chat lib means by them. 0x1E n is colour n + 256 from a fixed game palette; no file we have records
      its RGB (Ashita's chat.lua names 28 slots, Windower ships only a chart image).
      DONE 2026-10-17 with "Inline chat colour codes" (retail's tables from FFXiMain.dll, seen in game).
- [x] GearSwap throws on every status change: "addon error in status change: .../GearSwap/GearSwap.lua:328:
      attempt to index a nil value", seven times in a 60 s live run (2026-10-17, Zzthenenfen engaging in zone
      116). Found while verifying the chat palette.
      2026-10-27, a related bug found by reading (not fixed, not confirmed as the nil): Addon/Windower/
      WindowerApi.cs sets `res.statuses = res.buffs`. Windower's res.statuses is the player status table
      (0 Idle, 1 Engaged, 33 Resting ...), not buffs, so GearSwap.lua:328 gets buff names where it expects
      "Idle" and "Engaged". ResStatus always returns a row, so the nil on that line may come from elsewhere.
      FIXED 2026-11-26, VERIFIED IN GAME (Zzthenenfen, zone 116, addons on, five engages, so ten status changes:
      "addon error" 0 times, where the old build threw on each; artifacts/live/gearswap-status.png). Two bugs.
      Every Windower event reached Lua as strings, so res.statuses["1"] was nil; AddonHost.RaiseEvent now passes
      an int as a Lua number and anything else as a string (command words stay strings, as in Windower), and zone
      change now carries the old zone id as Windower's does. And res.statuses is Windower's own status table
      (res/statuses.lua, Idle, Engaged, Resting...) instead of the buff table.
- [x] Windower's generated resource tables (res/*.lua: items, spells, job_abilities, weapon_skills, key_items,
      zones, statuses and 33 more) are in the user's Windower install (C:\Xi WIndower\res in the VM). Our res
      builds a few from client data and leaves the rest of GearSwap's nineteen required tables empty
      (WindowerApi.cs). Load them from the install's res folder when there is one, the way AddonLibs finds libs,
      and keep the built ones as the fallback. Found 2026-11-26 while fixing res.statuses.
      DONE 2026-11-26, VERIFIED IN GAME (Zzthenenfen, addons on, artifacts/live/windower-res.png). The loader already
      read nine tables from <project>/res; it now reads from AddonLibs.ResolveRes (a res folder beside addons/, else
      the user's Windower install's res/), and any table we do not build loads on first use through the resources
      shim (__vellichor_res_load, one function for the aliases and bitmask Sets). The VM install's 40 files are in
      the local res/ (gitignored). Live @lua in GearSwap: res.zones[230].english "Southern San d'Oria",
      res.key_items[1] "Zeruhn report", res.weapon_skills[1] "Combo", res.statuses[1] "Engaged",
      res.zones:with('english','Port Jeuno').id 246.
- [x] Windower's own libs are expected at addons/libs (moved our shims out on 2026-10-08, now Addon/Windower/LuaLibs and Addon/Ashita/LuaLibs, so
      that matches a Windower install; logger loads ../libs/logger.xml relative to the addon). Like
      Ashita's, find them in the user's Windower install rather than asking for a copy.
      2026-10-09: built with the Ashita item above (Windower4, Windower, Program Files paths). Same caveat:
      not yet seen against a real Windower install.
      DONE 2026-10-17, VERIFIED IN GAME (Zzthenenfen, zone 116, addons/libs moved aside for the run): the
      install is "C:\Xi WIndower", a name no fixed list guesses, so AddonLibs also takes any folder under a
      drive root or Program Files holding Windower.exe (Ashita-cli.exe for Ashita). Three addons then failed
      in logger.lua because it loads "../libs/logger.xml" relative to the addon; AddonHost.UseLibs now sends
      an addon's ../libs/ paths to the libs in use, and the Lua path mapper calls the C# one instead of
      keeping its own copy. Live: all 17 addons loaded from the install's libs, Battlemod printed "Loaded
      WAR Battlemod filters", timestamp stamped lines, logout clean
      (artifacts/live/winlibs-from-install.png).
- [x] Self-test "settings API" failed under --headless because the window resolution is 0 there. FIXED
      2026-10-09: the resolution case is skipped when DisplayServer is headless; the addon test is clean.
- [x] The zone-line walk hook stalled in Windurst Woods at (-63.4, 1.0, -54.8). DIAGNOSED 2026-10-09 from
      live frames: the hook walks a straight line at the zone line and runs into a hillside; collision
      stops it, as it should. A limitation of the test hook (no pathing), not of movement. The Walls
      fixture route has a clear line of sight and stays the hook's test route.
- [x] Camera ended up inside terrain when the character was pressed against a hillside (Zenku on the Woods
      slope: the frame was all rock). FIXED 2026-10-09, SEEN IN GAME at the same spot: the camera now sits
      above the slope looking down at Zenku instead of inside the hill. A gentle slope above the feet no
      longer pulls the camera in (that collapsed it in Tahrongi), but the floor clamp now searches from
      just above that slope rather than from the camera, which was already inside it.
- [x] Two live sessions stopped at t=40s with no logout (2026-10-09). Cause: tools/live-run.sh's budget
      (session + 90s) ran out because login and zone load were slow, and it sent SIGTERM. Budget raised to
      session + 180s.
- [x] System messages lost their numbers ("Executing logout in seconds."). FIXED 2026-10-09, VERIFIED IN
      GAME ("Executing logout in 25 seconds."): the d_msg number code 0x12 <slot> is used by the system
      table too, not only the combat one, and 0x07 breaks the line in every table; the decoder applied both
      only to combat lines. VELLICHOR_DMSGDUMP=<file>:?<text> now finds entries by text; DMSGTEST pins the
      logout line, and DIALOGTEST still passes.
- [x] SIGTERM did not log out: the process ended at once and the server held the session. FIXED 2026-10-09,
      VERIFIED IN GAME: SIGTERM and SIGINT now go through RequestQuit (PosixSignalRegistration), the same
      graceful logout as the window close. A live Zenku session sent SIGTERM logged "signal SIGTERM ->
      graceful logout", the server answered "Executing logout", the process exited, and accounts_sessions
      no longer held Zenku.
- [x] NPC names over heads showed as hex ids ("#0028") in Windurst Woods. FIXED 2026-10-08, VERIFIED IN
      GAME (Zenku at the Woods home point: "Artisan Moogle", "Wetata", "Door: Manustery", "Boizo-Naizo"):
      the game names entities from per-zone lists in the DAT (file 6720 + zone below 256; 32-byte records,
      28-byte name and the u32 entity id; Vellichor.Dat.EntityNames). The parser fills Entity.Name from
      that list through one hook (PacketParsers.EntityNameLookup), so labels, the HUD, combat lines and
      addons all get the game's spelling ("Savanna Rarab", not the packet's "Savanna_Rarab"). Left: the
      lists for zones 256 and up live elsewhere.
- [x] Entity colours: three copies (nameplates, radar, map) keyed on allegiance, which is 0 for NPCs and
      monsters alike, so every town NPC was red. Merged into EntityRenderer.ColorFor (player, beastmen,
      IsMob monster, NPC). Verified in game: Windurst Woods NPCs green on labels and radar.
- [x] Terrain transparency from the data, not guessed. FIXED 2026-10-08 (terrain is the area cleared for
      offline verification; live confirmation still to come). Root cause of the East Sarutabaruta
      checkerboard and the black ground patches in Windurst Walls: ZoneLoader decided alpha-cutout per
      TEXTURE from its alpha statistics, so ground tiles drawn opaque with mostly-clear textures were cut
      out. Transparency belongs to the MESH: galkareeve's map viewer applies alpha only when the MMB id
      starts with '_' or the model's blending field (u16 at 0x12, after the vertex count) has 0x8000; the
      top nibble scales alpha before a 0.1 test, and bit 8 of it means a real blend. ZoneLoader now builds
      materials per (texture, alpha, multiplier). Results: East Sarutabaruta ground whole and its grass
      clumps cut out (they were dark boxes), Tahrongi's fronds and shrubs cut out, Windurst Walls ground
      whole. VELLICHOR_BLENDDIAG=1 lists each texture's blending values.
      The hole check itself was broken twice and is fixed: zone fog tinted the magenta background grey
      (FogSkyAffect now 0 in magenta mode), and "-crop 100%x50%+0+50%" read the offset as 50 pixels, so it
      measured the sky half. It also ignored holes under the water plane (now runs with NOWATER). Positive
      control: forcing alpha on every mesh reads 446,744 px (35% of the lower frame); the fixed build reads
      50 px (HUD text) in East Sarutabaruta, Tahrongi, West Ronfaure, Windurst Woods and Walls.
      Every earlier "no holes" result from this tool proved nothing.
      LIVE 2026-10-08: Zzthenenfen in East Sarutabaruta, ground whole and grass correct in a real session.
- [x] Monsters and many NPCs drew as capsules. FIXED 2026-10-08, VERIFIED IN GAME: Bumblebee, Crawler,
      Tiny Mandragora and Savanna Rarab render in East Sarutabaruta, Artisan Moogle as a moogle in
      Windurst Woods. Three bugs: (1) the parser read an NPC's look only under UPDATE_LOOK, but the
      server writes it at 0x30 in every 0x00E and spawns as UPDATE_ALL_MOB (0x0F, bit clear), so most
      NPCs never had a look; (2) standard model ids below 1500 are file 1300 + id (VELLICHOR_MODELPROBE;
      273 renders as a bee), now tried before the name table, which is keyed by monster family and gave
      a "Moogle" NPC the mount; (3) doors, elevators and ships (look types 2-4) got a random model through
      the model-0 fallback and now get none. [models] lines in the log name each id's file.
- [x] Standard model ids from 1500 up. DONE 2026-10-08: matched mob_pools model ids against model files of
      known identity (VELLICHOR_PATHIDS reverse-maps ROM paths to file ids): 1500-2999 is 50295 + id
      (Marid 1738, Provenance Watcher 2058, Degenhard 2177, Shinryu 2367, Colkhab 2500, Porxie 2928, all
      exact) and 3000 up, the trusts, is 96907 + id (Shantotto 3000 is file 99907, the rest in order).
      One function, EntityModelCache.ModelFileId; the env-tunable "creature band" guess (52795 + id, which
      is really the file for id 2500) is gone. In game, Mystic Retriever (2326) no longer draws a capsule
      and resolves to ROM/197/87; it is a 2-bone single-clip model, not visible from the test camera, so
      how it looks is unconfirmed.
- [x] The server's character stream (0x061, inventory, gil) took over 20 seconds after zone-in on several
      runs late on 2026-10-08, where earlier runs got it in seconds. Max HP shows the base value until it
      lands. Check whether that is server load or something we send.
      2026-10-09: it was what we send. The server answers one datagram per datagram we send, so its zone-in
      backlog drained at our 400 ms cadence (see the event-start item below). With the send loop answering
      full datagrams at once, 0x061 lands ~6 s after zone-in (zone-in at t=5.5 s, max HP 459 at t=11.5 s;
      the run before the fix had it after t=16 s). Remaining time is the server's own burst ordering.
- [x] HUD showed HP above max (459/423 for Zzthenenfen). FIXED 2026-10-08, VERIFIED IN GAME (459/459):
      0x01B carries health.maxhp (before gear and food) and 0x061 carries GetMaxHP(); both wrote MaxHp and
      the later one won. 0x061 now owns MaxHp/MaxMp; 0x01B's go to BaseMaxHp/BaseMaxMp. Same fix applied
      to XiHeadless's own copy of the parser (its bots read MaxHp for heal decisions).
- [x] (Fixed by the terrain transparency item above.) East Sarutabaruta ground is a checkerboard of large flat blue-grey patches (live screenshot
      2026-10-08, Zzthenenfen at -35,-5,-452, /tmp/vel-colors.png). Sky-coloured blotches on the ground:
      the terrain rule's failure case. Diagnose: holes showing sky, or a water surface drawn over land.
- [x] (Fixed by the terrain transparency item above; same spot re-rendered clean.) Large black patches on the ground in Windurst Walls near the Woods zone line (live screenshot,
      2026-10-08, Zenku at 100,-3,-154). Not sky-coloured, so not the hole check's target, but out of
      place. Diagnose against the terrain rule.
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
- [x] [live] Action packets accepted by the server. 2026-10-10: equip (0x050, 0x051), engage, melee rounds
      and the kill, job abilities (Call Beast), emotes (0x05D, now with the 0x05A sentences) are all seen
      working in game. Weapon skill: `/ws` looked names up among the job abilities and never found one; it
      now searches the weapon-skill table by the same name the Weapon Skills menu shows. The packet then
      reaches the server, which answers "cannot use that weapon ability" for Raging Axe because the
      character has axe skill 0 (player_controller.cpp checks hasWeaponSkill before TP). Left: one weapon
      skill actually landing, which needs a known skill and 1000 TP; low-level mobs die before TP builds.
      Cast: WAR has no spells, so it needs a mage job.
      2026-10-09: bare-handed, `/ws Combo <t>` is answered "Zzthenenfen does not have enough TP" (141 times
      over a run), so the server takes Combo as a known, valid weapon skill; only the TP is missing.
      East Sarutabaruta mobs die in two or three bare-handed hits and a level 21 Hill Lizard killed the
      character (it dies during the 40 s logout while engaged). Left: a mob that lives long enough to
      build 1000 TP without winning, or a character with a real weapon skill.
      2026-10-10, WEAPON SKILL LANDED IN GAME (Zzthenenfen, bare-handed, East Sarutabaruta): TP came from
      the server's own !tp command, with the test character given GM level 1 for the run and put back to
      0 straight after (taking hits from a provoked Mandragora built none: every hit did 0 damage). Then
      /attack and "/ws Combo <t>": "Zzthenenfen readies Combo." and "Zzthenenfen uses Combo. The
      Mandragora takes 134 points of damage.", the kill, and the swing clips (at00, at10, at21) on the
      model. The line first read "ability#1": battle categories 3 and 7 (weapon skill finish and start)
      looked names up among the job abilities, whose ids overlap; they now use
      GameData.WeaponSkillName (the same table /ws reads), and the rerun printed "readies Combo" and
      "uses Combo ... 99 points of damage".
      CAST IN GAME 2026-10-10 (Zutu, WHM1, testheal account): "/ma Cure <me>" printed "Zutu starts casting
      Cure on Zutu." then "Zutu casts Cure. Zutu recovers 0 HP." (she was at full HP). Every action verb
      on the list is now seen working against the live server.
- [x] **Stairs.** FIXED 2026-10-10, VERIFIED IN GAME (Zzthenenfen, Windurst Woods): the character could not
      climb a flight of stairs at all, manual walking included. The capsule's rounded bottom rides over a
      lip of a few tenths, but an FFXI riser is about half a yalm and stopped it at the first step (found
      when a walk to the Residential Area door, seven yalms up a staircase, stood still for two minutes).
      Each move now looks at the ground just ahead and, when it is higher than our feet by no more than
      0.6 yalm, lifts onto it before moving; a wall's top is far more than a step and is left alone. The
      same walk then climbed the flight and went through the door.
- [x] **Auto-walk follows the navmesh.** 2026-10-10: the server's own navmeshes (the .nav files LandSandBoat
      builds, which the XiHeadless bots already walk on; `~/Code/Lua/Personal/temp/server/navmeshes` or
      VELLICHOR_NAVMESH_DIR) now steer the auto-walk, through XiHeadless's NavMesh vendored into
      XiProtocol/vendor/Navigation with its DotRecast.Detour dependency. The path is recomputed when the
      goal moves more than 3 yalms or every two seconds; with no mesh or no path the walk goes straight as
      before. VELLICHOR_NAVLOG=1 prints each path. VERIFIED IN GAME 2026-10-10: from the Mhaura home point,
      where the straight walk had pressed into a building for a minute, it took a 10-point path (south,
      up the ramp, then north), shortening as it went, and crossed the line into Buburimu Peninsula.
- [x] VELLICHOR_AUTOENGAGE harness: kept attacking the corpse after a kill ("You cannot attack that
      target"). When the engaged mob leaves or reads 0% (once its type is known) it is now dropped for the
      session and the next one chosen. Verified live: East Sarutabaruta, three Savanna Rarabs and a
      Bumblebee in a row, "[autoengage] target down, choosing the next" after each.
- [x] Mobs taken for NPCs: Entity.Combatant read 0x25 bit 0x08, which the server stopped writing when it
      put the model's hitbox size there (entity_update.cpp: Flags2.g = hitbox x 10). A Savanna Rarab (1.1)
      kept the bit by luck; a Tiny Mandragora (0.6), Jubjub (2.0) and Hill Lizard (1.6) lost it, so they
      counted as NPCs (Enter would have tried to talk to them, the auto-engage skipped them). Now 0x20
      bit 0, retail's MonsterFlag: 1 on every mob, 0 on a field manual, footprint or door in the dumps.
      Verified live: the Hill Lizard in Meriphataud is engaged.
- [x] Tells were dropped by the server: 0x0B6 left byte 4 at 0, and the server's validator wants 3 (the
      tell kind) and logged "unknown00 not 3". Found by auditing the map server's log for packets it
      rejected from our characters over the day. Verified live: "/tell Zenku hello from Vellichor" reached
      the server's tell routing (ChatMessageTell) and came back "Your tell was not received. The recipient
      is either offline or changing areas." with Zenku offline. The same audit's other rejections (PBX,
      SWITCH_PROPOSAL kind 0, GET_LSMSG without a pearl) date from earlier builds; the current code sends
      valid values for each (DeliveryCommand defaults every unused field to -1, /nominate and /propose
      send 1 and 5, the linkshell menu asks only for a worn pearl's message).
- [x] Buburimu Peninsula crashed the client on zone-in: a stackalloc inside the per-triangle loop of the
      normal smoothing grew the stack until it overflowed on 534,078 collision triangles. The same code was
      copied in ZoneLoader; both now call one Vellichor.Dat.MeshNormals.Smooth. Verified live: the zone
      loads ("[collision] zone collision mesh: 534,078 triangles").
- [x] The auto-walk once stood still below a ledge in Meriphataud (-226.7, 1.6, -272.2) with a two-point
      navmesh path to a Hill Lizard 2.4 yalms higher. A later run from nearer walked straight in, so it is
      not reproduced. VELLICHOR_NAVLOG now prints the step taken each second and, when a move goes almost
      nowhere, the slope angle that blocked it (CharacterBody's 45° floor limit is the suspect).
      2026-10-10, NOT REPRODUCED from the exact spot, in game: Zenku placed at (-226.7, 1.6, -272.2) with
      VELLICHOR_AUTOENGAGE and ENGAGE_NAME=Lizard took a three-point path down to a Hill Lizard 16 yalms
      off, re-pathed as it moved and logged "ENGAGED 'Hill Lizard' ... at 2y". No blocked step in the nav
      log. Closed; VELLICHOR_NAVLOG stays for a recurrence.
- [x] Verify run-clip + facing (the ground settle fix gave the camera a framed PC; VELLICHOR_WALKTEST
      measures it objectively rather than by eye)

## Phase 9 (cont). Live verification findings (session 2)

- [x] Live network layer end-to-end: login + char + zone + parse + graceful logout, twice, clean
- [x] Live combat action path exercised (VELLICHOR_AUTOENGAGE target/check/engage; no mobs in town zone)
- [x] [live] **Restore Zenku at the end of this run.** Moved 2026-10-10 to Western Adoulin (zone 256, by
      Defliaa) to see the zone dialog fix. Put back: pos_zone 241, pos_prevzone 241, (-103.990, 2.096,
      -74.685), and remove the Federation Aketon given for the model-table check (char_inventory slot 30,
      item 14430, and its char_equip row equipslotid 5). Merit-mode check, also to undo: char_jobs.mnk and
      char_stats.mlvl back to 1 (raised to 99 with !changejob), key item 606 Limit Breaker removed
      (!delkeyitem 606 or the keyitems blob), chars.gmlevel 0 (char_exp.mode is already back to 0). Her
      hand-to-hand, evasion and guard skills rose a little while fighting at 99 (char_skills); harmless. All after the session clears. (moghouse and char_stats.mhflag, set for the Mog House checks, are already
      back to 0.)
      DONE 2026-10-10, checked in the DB after the session cleared: !delkeyitem 606 ("Lost key item: Limit
      Breaker.") and !changejob 2 1 ("You are now a MNK1/WAR1.") in her last GM session, then gmlevel 0,
      zone 241 at (-103.990, 2.096, -74.685), moghouse 0, mhflag 0, mjob 2 mlvl 1, char_jobs mnk 1 / war 10
      as before, char_exp.mode 0, no Aketon in char_equip or char_inventory.
- [x] [live] **Put Zenku back in Windurst Woods** (zone 241, prevzone 241, (-103.990, 2.096, -74.685)): moved
      2026-10-10 to East Sarutabaruta for a monster skill effect test, after her session clears. DONE.
- [x] [live] **Put Zzthenenfen's GM level back to 0** (set to 1 on 2026-10-10 for a weapon skill effect test
      using !tp), after her session clears. DONE after the weapon skill motion test: gmlevel 0.
- [x] [live] **Restore Zzthenenfen at the end of this run.** Changes made 2026-10-10 that are not hers:
      in Windurst Waters (-30.5, -5, 130) instead of East Sarutabaruta (-62.086, -4.085, -444.363,
      prevzone 115); Bamboo Fish. Rod (17389) in the ranged slot and Little Worms (17396) as ammo, plus a
      Rusty Bucket and a Rusty Subligar from fishing. Already put back: GM level 0, the chocobo mount
      effect, the Beastmen's Seals (char_points and items), her Butterfly Axe in the main hand, autorespond
      off. Done means: position, both items unequipped and removed, the two catches removed, checked in
      the DB after her session has cleared.
      DONE 2026-10-10: rod and worm equip rows and all four items deleted, zone 116 at (-62.086, -4.085,
      -444.363) prevzone 115, GM level 0. A login afterwards loaded East Sarutabaruta and saved the same
      position back.
- [x] [live] Test char state. Stale: Zzthenenfen is WAR32/MNK with a Butterfly Axe, Leather Vest and the
      rest, and fights fine (2026-10-10). Her skills: great axe 80, hand-to-hand 7, axe 0, which matters
      for weapon skills (see below).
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
- [x] Each framework's stand-in Lua modules beside its surface code: Addon/Windower/LuaLibs (pack, resources,
      socket, mime) and Addon/Ashita/LuaLibs (struct), each put on the path by its own surface; framework
      libs sit where each install keeps them (addons/libs, plugins/libs). addons/README.md spells out what
      invokes what. Done 2026-10-09; all 10 addons (Windower and Ashita) loaded in a live session after it,
      43 addon checks pass, GearSwap loads.
- [x] Addon loader: scans addons/+plugins/, one isolated AddonHost (LuaState) per addon, wires hooks; play-loop Tick; opt-in via the addons.enabled setting; sample addons/ping verified
- [x] Addons on/off is a client setting, not an env var. VELLICHOR_ADDONS is gone; addons.enabled (default off)
      is a "Load addons and plugins" checkbox on the login panel and an "addons" category in Settings, and
      turning it on in game loads them on the next frame. VERIFIED IN GAME 2026-10-17 (Zzthenenfen, zone 116):
      addons.enabled=1 logged "[addon] loader: 17 addon(s) active"; addons.enabled=0 logged no [addon] lines;
      both logged out cleanly. Login checkbox seen checked from the setting in artifacts/login-addons.png.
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
      SEEN IN GAME 2026-10-09 (Zenku, Windurst Woods, VELLICHOR_WALKMODE=1 to start walking): walk gait on
      screen and about 2.7 yalms per log tick against about 8 running over the same route.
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
      UNBLOCKED 2026-11-26: that table is in FFXiMain.dll. Decompile it from ~/Code/RE/ffxi-retail/FFXiMain_u.dll.
- [x] 2026-10-09 progress on the item below: targeting and attacking work live (autoengage picks a real
      monster, melee rounds land, battle log and damage numbers show, the kill logs "defeats"). Found with a
      close-up camera and a frame every 0.5s (VELLICHOR_CLOSEUP=1 VELLICHOR_SHOT_EVERY=0.5): a Tarutaru
      female (race 6) never swung or took a combat stance, because animation-paths.json has battle motions
      for race 5 only and race 6 shares race 5's skeleton. Fixed in ModelResolver.BattleAnimPaths.
- [x] [live] Live-verify targeting + attacking + animations on a staged test character. VERIFIED IN GAME
      2026-10-09 (Zzthenenfen, East Sarutabaruta, VELLICHOR_ENGAGE_NAME=Rarab): engaged a Savanna Rarab,
      our 0x028 rounds drove the swing motions at00, at10 and at21 in turn ([selfswing] log line, now always
      printed), close-up frames show the fighting stance changing between rounds, the battle log and damage
      numbers show each hit, and kills log "defeats". The hook also drops a target after four "cannot
      attack" refusals and can be pointed at a kind of monster. Original item: (no GM needed: stage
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
- [x] Nothing in the combat path has been proven against the live server end to end. Every verb is built to
      the server's own packet layouts and every menu is verified offline, but the six [live] items below are
      what would turn "built" into "proven playable". That is the single biggest caveat on any claim that
      this is a playable client.
      SETTLED 2026-10-10: targeting, engage, melee rounds with swing clips, the kill, job abilities,
      emotes, equip, a weapon skill (Combo) and a spell (Cure) have all been seen working in game; see
      "Action packets accepted by the server". The mid-session drop recovery is its own item.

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

## Graphics upgrade (features mined from xi-on-mac / VanaCore)

Source: `rubymatrix/xi-on-mac` ("XI on Anything"), MIT licensed, which CatsEyeXI's VanaCore client builds
on. We are NOT wrapping the client DLL. This list takes their feature set, their tuned defaults and the
FFXI-specific lessons behind them, and maps each onto our own Godot 4 renderer. Their settings and defaults
live in `runtime/portable/gfx_fx.c`; water detection in `d3d8.c`; sun cascades in `gfx_scene.h`. Under the
in-game rule in CLAUDE.md, none of these is done until it is seen working in a live session.

Foundations first. Every effect below layers on top of correct base lighting, so these come before any of
the effects.

- [~] **Keep FFXI's baked vertex lighting on zone meshes.** The MMB vertex format carries a per-vertex
      colour (`color u32 @0x18`, documented at `MmbDecoder.cs:24`), which is the game's baked lighting
      and shadowing. `MmbDecoder` never reads it, `MeshData` has no colour field and `ZoneRenderer`
      builds meshes from position, normal, UV and index only, so every zone is flat-lit by our own
      sun and fill lights instead. xi-on-mac's shadow design leans on this ("the zone's baked lighting
      has its shadows"). Decode it, carry it through `MeshData`, emit `Mesh.ArrayType.Color`, and
      multiply it into the material. Verify in game against retail screenshots of the same spot.
      2026-10-09: done. UNBLOCKED 2026-11-26: screenshot the same spot in the retail client in the VM to compare. MmbDecoder reads the D3DCOLOR (bytes
      B, G, R, A; at 0x18, or 0x24 in the 48-byte layout), MeshData carries it, ZoneLoader bakes it at
      twice its value (0x80 is neutral, as the game applies it) and ZoneRenderer emits it; textured zone
      materials multiply it in as sRGB. Vertex alpha is not used, so it cannot thin opaque tiles. Offline
      A/B at the Windurst Waters home point: with it the greens, bark and water are deeper and the
      shade under the trees reads; without it the scene is flat and washed out (/tmp/vc_after.png vs
      /tmp/vc_before.png). Live sessions render with it.
- [ ] **Real water from the game's water models, replacing the flat full-zone plane.** FFXI's water is
      map models from the zone DAT's effect directories `mizu`, `umi1`, `taki` (water, sea, waterfall).
      Identify those models by name at zone load and give them a water shader. Then delete the
      `zoneMin + 3` plane in `Main.cs`, whose own comment admits it floods zones. Their water shader
      settings and defaults: refraction 0.015, clarity depth 3.0, soft edge 0.15, foam 0.6 to depth 0.8,
      ripple tilt 0.25 at 0.6 per unit, sky reflection 0.6, sun specular 2.0.
      2026-10-09, partly done: river and canal water draws from the game's own water models. They are not
      in the MZB layout; each is placed by a 0x05 record in the zone's water directory (mizu, umi1, umi2,
      "umi ", taki). Vellichor.Dat.PlacementRecord decodes that record: a header whose u32 at 112 starts an
      opcode stream of [op][length in words][2 bytes][data]; op 0x01 names the model (ASCII at +12) and
      gives its position (+20), op 0x0F its scale (+4). Windurst Waters' WT01 places wt01 at (41.8, 0,
      -206.8) scale 10; Rabao's aww6 places abuk at (18.4, 9.7, 56.2). Placed per zone: Windurst Waters
      10, Rabao 7, Qufim Island 4. They take the stand-in's water material (ZoneLoader.WaterMaterial, now
      shared). A zone whose mizu water was placed gets no flat plane (Windurst Waters' canals render shaped
      to their banks, /tmp/water4.png); sea zones keep the plane, because their umi records place only
      surf and shore patches (Qufim's umw1/umn1 near (-270, -1.8, 10)) and the open sea is not found.
      Left: the open-sea surface; rotation in the record; the animated water texture (mztm, 0x19) and the
      water shader settings above; zone 129 (taki) placed none, so its records name models elsewhere.
      2026-10-10, water shader BUILT, SEEN OFFLINE (Windurst Waters, noon): ZoneLoader.WaterMaterial is now
      one shared shader for every water mesh and the sea plane, with xi-on-mac's settings as uniforms:
      refraction 0.015 (the scene behind, offset by the ripple), clarity depth 3.0 (fades to the deep
      colour by depth read from the depth buffer), soft edge 0.15 (alpha at the bank), foam 0.6 in the
      shallows to 0.8, ripple tilt 0.25 at 0.6 per unit (two moving sine fields), sky reflection 0.6 with
      Schlick fresnel from water's 0.02, sun specular 2.0 as a glint off the sun's direction. The sky
      colour and sun follow SkyDriver every frame. It is unshaded on purpose: Godot's own lighting added
      the environment reflection and washed the surface out pale cyan (traced by forcing a constant
      colour, which still showed the ripple pattern). Before/after: /tmp/wt_s.png. The sea plane takes the
      same shader: on Qufim Island's shore the open water ripples, turns toward the sky at the horizon and
      goes see-through in the shallows Zenku stands in (/tmp/sea_s.png).
      UNBLOCKED 2026-11-26: compare with Qufim Island's shore in the retail client in the VM.
      Still left: the open-sea surface, rotation in the record, the animated water texture.
      2026-10-10: rotation decoded. Op 0x09 holds three floats at +4, radians on the record's (x,
      vertical, z) axes, right after op 0x01; new `probe placedump <zone>` dumps every water record's op
      stream. 709 water records across zones 0-299 carry a non-zero rotation, nearly all a yaw (Jugner
      Forest's tk01 waterfall 3.142, Phomiuna Aqueducts' river pieces 1.571, -1.257, -2.967...).
      PlacementRecord reads it and the water instances pass it on like MZB instances. SEEN OFFLINE
      (Jugner Forest falls, VELLICHOR_CAM_YAW=180 from (262, -16, -560)): unrotated, the falls hangs in the
      gap with no pool under it; rotated, it drops into its pool between the rocks (/tmp/jugrot.png).
      Also found: records name a model by its four-character chunk name, which is not always the MMB's
      id (Jugner's chunk "suim" has id "suimen", "sui1" has "suimen2"; new `probe mmbids` lists both).
      ZoneLoader now registers each MMB under its chunk name too: Jugner Forest went from 8 to 10 water
      pieces placed, and its pool now draws below the falls at (262, -16, -560) (/tmp/jugw.png).
      And the record holds up to four opcode streams, not one: the u32s from 112 are their starts counted
      from the chunk's own start (16 bytes before the payload). WT01's table is 144, 160, so its model
      stream starts at payload 144, which is why reading from 144 worked there; Qufim's ubn7 has op 0x0A
      first and its model ("umw1" at (20.1, -1.8, 342.1), yaw 0.175, scale 35 x 21) in the second stream at
      payload 160, which reading from 144 alone missed. PlacementRecord walks every stream now. Water
      placed: Qufim Island 4 to 33, Rabao 7 to 26, Windurst Waters and Jugner unchanged at 10. Seen
      offline at Qufim's shore (-262, -1, 12): surf now runs along the beach line (/tmp/seacmp.png, old
      left). Left: whether these umi pieces cover the open sea well enough to drop the plane, and the
      animated texture. 2026-10-10, checked with VELLICHOR_NOWATER: Qufim's pieces cover its open sea to the
      horizon on their own (/tmp/sncmp.png), but Bibiki Bay (9 models and 46 generators drawing water
      meshes) still leaves a large bare patch in front of the pier (/tmp/bibcmp.png), so sea zones keep the
      plane under the pieces. The wave-splash generators now running at Qufim's shore look blocky.
      2026-10-10, two causes ruled out: the fog-on-additive bug (fixed with the synth crystal; the splashes
      still look the same, /tmp/qufim_splash.png) and alpha saturation (texscan: Qufim's splash textures are
      half-range, only its star02 uses the full 0..15). Their edges are dithered in the texture itself, so
      this may be what retail shows; UNBLOCKED 2026-11-26: a look at Qufim's shore in the retail client in the VM tells. Zone 129 (Ghoyu's Reverie) explained: its 149 taki records name tka1, tkb1, hi10 and
      smok, which are 0x1F effect chunks, not MMB models, so its falls are particle effects and wait on the
      0x05 generator format (see Per-pixel lighting and EffectDecoder).
      2026-10-11, the water models' own textures now draw (see the Windurst Woods stream entry): each water mesh
      blends its texture, scrolled, by its alpha over the shader. Windurst Waters' canal at (-30.5, -5, 130),
      same view as /tmp/water4.png: flat blue before, rippled texture now with a few hard dark strokes on the
      right where the texture is dark (/tmp/water5.png). UNBLOCKED 2026-11-26: the same canal view in the retail client in the VM shows whether the strokes are retail.
      The scroll is a fixed slow drift, not the mztm/0x19 animation, which is still not decoded.
- [x] **Indoor detection.** xi-on-mac marks a place indoors when "the sun has not been seen to move
      with the clock". We decode each zone's lighting table, so for us this is static: if the sun
      direction is the same across every key, the zone is indoors. Needed by sun shadows (scaled down
      indoors and in the Mog House) and probably by fog and god rays.
      DONE 2026-10-09, VERIFIED OFFLINE: the table carries no sun direction, but an interior's sky does not
      follow the clock either. ZoneLighting.IsIndoors is true when every key has the same horizon and
      zenith; SkyDriver.Indoors is now that or the Mog House (it already holds the hour at noon and drops
      weather indoors). `probe light 0..299` marks 99 zones indoors: Pso'Xja, the Promyvions, Palborough
      Mines, Monastic Cavern, Den of Rancor, Delkfutt, Inner Horutoto, Fei'Yin, Heavens Tower, Rala
      Waterways and the like; outdoor zones carry 6 to 9 skies. The client logs "[sky] zone 193 carries 1
      lighting keys, indoors" for Ordelle's Caves and no flag for Windurst Waters. Unchecked borderline:
      Tavnazian Safehold (26) reads indoors.

Sun shadows. Shadows are currently forced OFF in `Main.cs` because "hard self-shadowing was creating big
dark patches". xi-on-mac hit and solved exactly that.

- [~] **Sun shadows that don't self-shadow characters.** Their cause: "a character's clothes are shells
      a few centimetres over its body (collar, sleeves, hood), and at 0 they shaded it in blocks, cut
      along its polygons". Their fix ignores casters nearer the surface than 0.15 units (`sun_min`). In
      Godot that is the DirectionalLight3D normal bias and bias. Defaults to start from: strength 0.45,
      distance 100, direct 0.5.
      2026-10-09, BUILT, SEEN OFFLINE: graphics.sun_shadows (45%, behind graphics.modern, on the Graphics
      page) turns on the sun's shadows at that opacity with bias 0.15. Characters are unshaded materials,
      so they cast but never shade themselves. In the clay view at 08:00 (VELLICHOR_HOUR=8) the canopy
      dapples the trunks and the big trunk is in shade (/tmp/h8cmp.png); textured, the effect is faint
      because the textures carry their own light. AWAITING Jason's eye: a modern-mode taste call, in Needs Jason.
      See the ground item below.
- [~] **Flat ground takes no sun light,** so character shadows don't show on it. In the clay view at
      08:00 the open ground in Windurst Waters is the same grey with the sun's shadows on or off, while
      trunks and walls light and shade. Suspect the ground's normals (MeshNormals) point down or the
      ground faces are wound the other way. Found 2026-10-09 while building sun shadows.
      FIXED 2026-10-09, VERIFIED OFFLINE: the new normals debug view (graphics.debug_view=normals) showed
      the ground magenta (pointing down). MeshNormals took u x v, which points out of the back of a Godot
      triangle (Godot's front face is clockwise); it now takes v x u, for both callers (zone meshes and
      the collision fill). After: the ground is green in the normal buffer, and in clay at 08:00 the
      characters, the arch and the canopy cast onto it (/tmp/fcmp.png). It changes the default look: the
      ground now takes the sun, and the grass patch below the player went from mean (34,42,21) to
      (106,124,67), dark mud to daylit grass (/tmp/g.png, before left). UNBLOCKED 2026-11-26: screenshot the same spot at 08:00 in
      the retail client in the VM to judge the brightness; SkyDriver's exposure curve was tuned on the dark ground.
- [x] **Two shadow cascades.** A near map centred on the player (4096 texels, reach 10 past the player)
      and a far map reaching about 170 units. Godot PSSM splits cover this.
      DONE 2026-10-09, VERIFIED OFFLINE: the sun uses Godot's two-split PSSM, max distance 170, first split
      at 10/170, blended. The shadow debug view (graphics.debug_view=shadow, /tmp/sunatlas.png) shows
      the near map and the far map, each with the zone drawn in.
- [x] **Who casts.** Option: everything, characters only (the zone's baked lighting already has its
      shadows, once we keep it), or zone only (characters keep the game's blob shadows). Depends on the
      baked-lighting item above.
      DONE 2026-10-09, VERIFIED OFFLINE (clay view, 08:00): the zone now draws on render layer 2 (Main
      PutOnZoneLayer after the load) and characters and effects stay on layer 1, so the sun's
      ShadowCasterMask picks the casters: graphics.shadow_casters all (default), characters, or zone (on
      the Graphics page). characters: only the characters' shadows on the ground; zone: the trunk and
      canopy shadows and none from characters (/tmp/sccmp.png). In zone mode, auto blob shadows come back
      for the characters. The baked lighting this depended on is kept now (vertex colours).
- [x] **Long shadows at dawn and dusk,** fading only in the sun's last three degrees.
      DONE 2026-10-09, VERIFIED OFFLINE: shadow opacity is scaled by clamp(sun elevation / 3 degrees),
      from the new SkyDriver.SunElevationDeg. 06:00 (sun on the horizon) logged "sun shadows off"; 07:00
      (20.7 degrees) "on at 0.45"; 08:00 cast the long shadows in /tmp/h8cmp.png.
- [x] **Shadows indoors and in the Mog House** scaled by a setting, default none. Depends on indoor
      detection.
      DONE 2026-10-09, VERIFIED OFFLINE: graphics.indoor_shadows (percent of the outdoor strength, default
      0) applies whenever SkyDriver.Indoors. Ordelle's Caves logged "sun shadows off (indoors)" by
      default and "on at 0.23 (indoors)" with indoor_shadows=50.
- [x] **Casters behind the camera.** They pre-draw the zone up to 300 units around the camera so objects
      behind you still cast into view. Check whether Godot's shadow culling already handles this.
      DONE 2026-10-09, VERIFIED OFFLINE: Godot's directional shadow culling already takes casters outside
      the view. With the camera turned (new offline hook VELLICHOR_CAM_YAW, degrees) to 90 and 180 at
      08:00 in Windurst Waters, the wooden arch, out of frame, lays its cross-shaped shadow on the ground
      in view (/tmp/yawcmp.png). Nothing to add.
- [x] **The game's own blob shadows:** off while sun shadows are on, always, or never.
      DONE 2026-10-09, VERIFIED OFFLINE (Windurst Waters): Render/BlobShadow puts a soft round patch under
      every character and the player; graphics.blob_shadows is auto (default: only while the sun casts
      no shadows), always or never. At the player's feet the patch takes the ground from mean (94,103,73)
      to (67,73,52) (/tmp/blf.png, never left); the diff map shows one under each character. In auto
      with sun shadows on, the blobs go and the real shadows take over (/tmp/blobcmp.png). It is a flat
      plane 0.12 over the feet, not a decal: Godot puts no decals on transparent surfaces and the blended
      ground tiles are transparent, and lower than 0.12 it sank under the drawn ground. A black texture
      drew nothing; the shape is a white alpha mask tinted black by the material.

Screen effects. Godot 4 has most of these built in, so the leg up is mostly their choice of effects and
their tuned defaults.

- [~] **Ambient occlusion.** Godot SSAO. Their defaults: strength 0.8, radius 1.0, quality low/med/high
      (6/10/16 taps) with temporal accumulation 0.85.
      2026-10-09: built behind graphics.modern (MainGraphics.cs): Godot SSAO at intensity 2 x graphics.ao (80%), radius 1. Seen offline with VELLICHOR_SETTINGS=graphics.modern=1 at the Windurst Waters home point (/tmp/modern.png): contact shade under the trees and along the bank. Quality levels not offered yet.
      2026-10-09: quality levels added, graphics.ao_quality low / medium (default) / high, set through
      RenderingServer.EnvironmentSetSsaoQuality (Godot's SSAO quality is project-wide). Seen in the ao
      debug view (/tmp/aocmp.png): high resolves the characters and the sword that low smears. Godot has
      no temporal accumulation setting for SSAO, so xi-on-mac's 0.85 is not mapped. AWAITING Jason's eye
      on the overall look: a modern-mode taste call, in Needs Jason.
- [~] **Height fog with sun in-scattering.** Godot volumetric fog. Their defaults: density 0.004,
      height falloff 0.08, height 2.0, max 0.5, sun scattering 0.5, anisotropy 0.6. Should be driven by
      the zone lighting table's fog colour and distance, which `SkyDriver` already decodes.
      2026-10-09: built behind graphics.modern: Godot volumetric fog at graphics.fog_density (40 ten-
      thousandths, xi-on-mac's 0.004), anisotropy 0.6, albedo following SkyDriver's zone fog colour every
      frame, plus fog height 2.0 with height density 0.08. Seen offline (/tmp/modern2.png): a light haze
      in the distance. Max 0.5 and sun scattering 0.5 have no direct Godot setting and are not mapped.
      AWAITING Jason 2026-10-10: built behind graphics.modern and seen offline; whether it looks right is his call.
- [~] **God rays.** Their defaults: strength 0.6, decay 0.965, length 0.85 (screen-space radial from
      the sun). Godot's volumetric fog may give these for free from the sun; try that first.
      2026-10-09, BUILT, SEEN OFFLINE: volumetric fog with the sun's shadows gave only a warm haze at
      07:00 (fog_density 300), no shafts. So it is the screen-space pass after all: MainGraphics
      ApplyGodRays/RaysTick draw an additive full-screen quad that marches from each pixel 85% of the way
      to the sun's place on screen, counts sky (empty depth) with decay 0.965, and adds the sun colour at
      graphics.god_rays (60%, behind graphics.modern, on the Graphics page). Off indoors, below the
      horizon, or with the sun behind the camera; fades in over the first 3 degrees. Per-pixel jitter
      removed the step bands. At 08:00 in Windurst Waters the shafts come in from the upper left where
      the sun is (/tmp/raycmp.png, off above). AWAITING Jason's eye on strength, in Needs Jason. No rays-only debug view.
- [~] **Bloom.** Godot glow. Their defaults: intensity 0.3, threshold 0.75.
      2026-10-09: built behind graphics.modern: Godot glow at graphics.bloom (30%) over graphics.bloom_threshold (75%). Not yet seen in a scene bright enough to bloom.
      2026-10-09, MEASURED OFFLINE (Windurst Waters home point, mean of a sky patch): it did nothing at
      first, for two reasons, both fixed. Godot's default soft-light blend barely moves colours under 1
      (now Additive, which is what xi-on-mac's bloom does), and Godot compares the threshold with linear
      scene values while xi-on-mac's 0.75 is a screen brightness (now threshold^2.2). Results: bloom 0 and
      the defaults give the same sky (111.4,139.9,160.5; nothing there is above 0.75, as intended);
      threshold 30% lifts it a little (111.6,140.2,160.8); 500% over 0 lifts it to (121.9,151.3,172.3).
      AWAITING Jason's eye on how strong the default should look in a bright scene, in Needs Jason.
- [~] **Colour grading.** Their defaults: saturation 1.12, contrast 0.2. Godot environment adjustments
      or a LUT. Note `Adjustment*` is already touched somewhere in the code; reuse that path.
      2026-10-09: built behind graphics.modern: environment adjustments, saturation graphics.saturation (112%), contrast 1 + graphics.contrast (20%). Saturation goes through SkyDriver.SaturationScale, since SkyDriver sets saturation every frame; the first renders had only the contrast. Seen offline (/tmp/modern.png vs /tmp/water4.png).
      AWAITING Jason 2026-10-10: built behind graphics.modern and seen offline; whether it looks right is his call.
- [x] **Sharpening,** default 0.3. A post shader, or FSR sharpness if we use FSR.
      DONE 2026-10-09, VERIFIED OFFLINE (Windurst Waters): graphics.sharpen (30%, behind graphics.modern)
      drives an unsharp mask over the opaque frame from a screen-covering quad on the camera
      (MainGraphics.ApplySharpen). It runs first among the transparent passes, so particles, water and the
      interface draw on top unsharpened. At 100% the Laplacian edge energy of a 400 px crop around the
      player went from 157 to 340 and the grass and armour read crisper (/tmp/shcmp.png); the spell
      particles stayed soft.
- [x] **Anti-aliasing:** FXAA on (project.godot rendering/anti_aliasing/quality/screen_space_aa=1).
      VERIFIED 2026-10-10: the running client reports aa=Fxaa. TAA left for the Modern graphics page.
- [x] **Anisotropic filtering 16x.** project.godot textures/default_filters/anisotropic_filtering_level=4
      (16x); zone and character materials already ask for LinearWithMipmapsAnisotropic, which was
      getting the 2x default. VERIFIED 2026-10-10: the running client reports aniso=4.
- [ ] **Decode effect generators (0x05) and their keyframes (0x19).** Several items wait on this one format:
      spell and ability effects beyond the preview, zone 129's falls (0x1F effect chunks), the zone
      generators that may carry point lights, and cutscene staging. EffectDecoder reads only a base colour
      today. Route, 2026-10-10: decompile AltanaView (an effect viewer, so it implements generators) again;
      the voliathon/AltanaViewer repo is gone, the binary is mirrored at CAProjects/AltanaViewer. Work dir
      ~/Code/RE/altana (outside the repo; third-party binary, never committed): AltanaView_u.exe (upx -d),
      gs/DumpDecomp.java, altana_decomp.c. Start from the effect runtime FUN_0040d790 and the 0x05 reader.
      2026-10-10, first pass done, written up in docs/effect-format.md: the 0x90-byte header (emission
      interval at +0x76, particles per burst at +0x78, four stream starts at +0x80..+0x8C counted from the
      chunk start), the op word (op in bits 0-7, length in words in bits 8-12, a particle field index from
      bit 13), stream 1 init ops (set and randomise vec3 fields, spherical and ellipsoid spawn offsets, path
      points), stream 2 update ops (velocity into position, rotation and scale, acceleration, keyframe
      curves over life, damping) and stream 3 expiry ops (op 0x01 starts a chained generator by id). It
      also corrected PlacementRecord: an op's length is the low five bits of its second byte. Left: the
      remaining init ops, what selects the sprite or model and how it is drawn, the keyframe curve format
      (FUN_0040f820, the 0x19 chunks), then a player built on this in place of EffectPlayer's preview.
      2026-10-10, first player BUILT, SEEN OFFLINE: EffectDecoder now parses each generator (header timing,
      the four op streams, init op 0x01's drawable and lifetime), 0x21 sprites (frames of textured quads)
      and 0x19 curves; Vellichor.Dat.EffectSim runs the decoded ops (spawn bursts, set and random fields,
      shell offsets, rotation, scale and colour set-up, velocity and acceleration, damping, curve-driven
      fields over life); EffectPlayer draws every generator whose drawable is a decoded sprite as a
      billboarded MultiMesh of that sprite's quad, colour doubled as FFXI does, sprite-sheet frame by life.
      Fire (ROM/11/17): g000, g001, g002, g004 simulated ("life 0.57s, every 0.017s" and so on, read from
      the DAT), the other four still on the old preview: g003 and g005 draw 0x1F meshes, gs00 a 0x3D,
      g006 a sprite (hit6) from another DAT. The viewer shows a fire burst with a flare (/tmp/fire_new.png).
      Left: 0x1F meshes, sprites shared across DATs, generator chaining and start times, and wiring live
      spells to their DATs (AltanaView's List/Effect has spell -> DAT, Fire = ROM/11/17).
      2026-10-10, 0x1F meshes too (AltanaView's FUN_0040bb80 draw: a triangle list of 36-byte vertices,
      position, normal, BGRA colour, uv, grouped per texture, coloured by the particle and scrolled by
      particle floats 0x2D/0x2E): Fire's g003 now simulates (embers rising, /tmp/firecmp.png). A lifetime
      of 0 is one particle that stays. Views work in FFXI space under one flip node (EffectPlayer.Flipped),
      the zone's own convention, and ZoneLoader runs water-directory records whose drawable is not a zone
      model: Ghoyu's Reverie starts 117 of its 149 (sct8 is a falls sheet tkb2 scaled 6 x 10 x 5 with its
      texture scrolling, ny14 smoke). NOT seen by eye: offline renders near sct8 show cave rock and no
      sheet yet, so placement or visibility there is unconfirmed.
      Jugner Forest's five spray generators also run now: a mist hangs beside its falls, which still drop
      into their pool (/tmp/jug_fx_s.png). Other zones checked unchanged: Windurst Waters 10 water pieces,
      Qufim 33 (5 of 6 generators), Rabao 26 (8 of 8).
      2026-10-10, LIVE SPELLS PLAY THEIR OWN EFFECTS: tools/spell-effects.py writes data/spell-effects.json
      (650 spells to their effect DATs, from AltanaView's effect lists joined to Windower's spell names;
      Cure ROM/10/9, Fire ROM/11/17), a landed spell plays its DAT once through EffectPlayer.PlayOnce (emits
      for a second, frees itself when its particles are gone; decoded DATs cached in Main), on a target or
      on the player (EntityRenderer.PlayerPosition; self-targeted events were skipped before). Spells
      whose DAT draws nothing decoded keep the coloured burst. VELLICHOR_SPELLFX: "8 events drew 4
      burst(s) and 8 spell effect(s)". IN GAME (Zutu, /ma "Cure" <me>): "[spellfx] spell 1: ROM/10/9.DAT"
      and a translucent violet shell rose around her legs right after "Zutu casts Cure." (/tmp/curelive.png).
      UNBLOCKED 2026-11-26: cast Cure on a test character in the retail client in the VM and compare.
      Job abilities too: tools/spell-effects.py became tools/action-effects.py and also writes
      data/ability-effects.json (189 abilities; Windower's job ability ids are the server's, Berserk 31),
      and the renderer asks by 0x028 category (4 spell, 6 ability). IN GAME (Zzthenenfen, /ja "Berserk"
      <me>): "[spellfx] action 6/31: ROM/15/89.DAT" and red and yellow streaks swirled around her right after
      "Zzthenenfen uses Berserk." (/tmp/berslive.png). Weapon skills: their effects live in the per-race
      weapon skill DATs (AltanaView List/PC/<race>/Action.csv, Hume male Fast Blade = ROM/76/30, which holds
      9 generators and a timeline beside its motions), so playing them needs the actor's race and facing.
      WIRED 2026-10-10: tools/action-effects.py also writes data/weaponskill-effects.json (218 weapon skills,
      a DAT per race), and a weapon skill (0x028 category 3) plays its effect once at its user with their
      facing (the player through EntityRenderer.PlayerTransform), skipping the target's burst. New test hook
      VELLICHOR_ENGAGE_WS=<id> makes auto-engage use that weapon skill at 1000 TP in reach. IN GAME
      (Zzthenenfen, GM level 1 for !tp 3000, Iron Tempest on a Tiny Mandragora): "[spellfx] action 3/81 race
      6: ROM/84/74.DAT", "uses Iron Tempest ... takes 183 points of damage", and grey dust billowed around
      her (/tmp/wslive.png). It may be drawn too large.
      UNBLOCKED 2026-11-26: compare with Iron Tempest in the retail client in the VM.
      Weapon skill motions too: the timeline's op 0x05 names a clip family on the user ("d30?" for d300 and
      d301), CharacterModel.AddClips merges the DAT's 0x2B clips into the user's model, and the motions play
      on schedule (EntityRenderer for others, PlayerMotions for us; our generic swing is skipped for a
      weapon skill that has its own DAT). IN GAME (Iron Tempest again): "[wsmotion] 'd32' (clip 'd320')"
      then "'d30' (clip 'd300')". NOT judged by eye (the close-up frames show only her head), and the
      order is suspect: by my reading d32 starts at frame 5 and d30 at frame 35, which may mean op 0x05's
      first word is not a delay.
      UNBLOCKED 2026-11-26: compare the swing with Iron Tempest in the retail client in the VM.
      Monster skills (category 11) too: tools/action-effects.py writes data/monsterskill-effects.json (203
      skills, from AltanaView's "Family (Skill)" rows; names several ids share are paired in order only when
      the counts match, a guess recorded in the tool), played at the monster with its facing like a weapon
      skill. NOT seen: two live fights (Zzthenenfen, then Zenku) killed every Tiny Mandragora before it used
      a skill.
      The built-in ring (drawable "ring", type 0x24) draws too: init op 0x3A sets three radii, a colour at
      each (alpha 0, 0x80, 0 on Cure, a band soft at both edges) and the segment count (AltanaView
      FUN_0040d0f0, read with radare2; the strip draw FUN_0040d160), built as a coloured annulus
      (EffectRing.Mesh). Cure's two ring generators now sweep violet bands around its sparkle column
      (/tmp/curecmp.png, before left). Untextured meshes sample white instead of black.
      Start times too: the effect DAT's 0x07 "main" chunk is a timeline in the same op format (op 0x02
      starts a generator with a delay and an emission length in 60 Hz frames, ops 0x18 and 0x3E wait).
      EffectData.Timeline holds it and PlayOnce follows it: Fire reads "g000@0.15s+0.17s, g004@0.63s+1.67s,
      g003@1.47s+1.33s...", and VELLICHOR_EFFECT_ONCE=1 (the viewer playing the live path, replaying every
      4 s) shows a flare charge, the fire plume, flame shards, then embers fading (/tmp/fireonce.png).
      Not played yet: the timeline's motion ops (0x03 "mdam" on the target, 0x3C "shbk" on the caster),
      its colour op 0x2A, and its sound generator (0x3D).
      Abilities and spells with no number reached nothing: the 0x028 parser made a combat event only for a
      heal or a positive param, so Provoke (param 0) never played anything. A new event kind 3 (an action
      with no number) now carries spells and abilities that would make none; the renderer plays only the
      effect for it, and our own swing animation skips it. IN GAME (Zzthenenfen, /ja "Provoke" <t> on a
      Tiny Mandragora at night): "[spellfx] action 6/35: ROM/15/92.DAT" then "uses Provoke on the Tiny
      Mandragora."; the frames show only a small glint at that light (/tmp/provlive.png).
      2026-10-10, status: generators, sprites (0x21), meshes (0x1F), rings, curves, timelines and now morphing
      meshes (0x25, see its item) all decode and play; zones also run their ambient "effe" generators (lamps,
      flowers, birds, fish) and the "rive" river. Effect shaders are fog-free (a synth crystal drew a grey box).
      Left: 0x3D (sound emitters, done 2026-11-26, see the sound item), 0x39, 0x22 and 0x47 drawables (6, 6 and 4 in East
      Sarutabaruta), the timeline's motion and colour ops, and 0x20 typed references. 0x47 turned out to be point
      lights (done, modern mode); 0x22 draws "dist" (heat-haze distortion) and 0x39 "lf02"/"molf" (likely lens
      flares), both screen-space effects, not decoded.
      2026-10-10, state of "Left": the timeline's motion op (0x3C caster schedulers, 0x05 motions) and colour ops
      (0x29, 0x2A) are done (below), and 0x20 typed references are done in the message banks (Typed references
      item). Still left: the screen-space drawables 0x22 ("dist", heat
      haze) and 0x39 (lens flares). Found 2026-10-10: AltanaView never draws them (its runtime, FUN_0040d790,
      special-cases a "dist" generator of type 0x22 and skips it, and has no case for 0x39), so the only reference is
      the retail client's FFXiMain.dll. UNBLOCKED 2026-11-26: decompile it from
      ~/Code/RE/ffxi-retail/FFXiMain_u.dll.
      2026-10-10, the timeline's caster op and casting motions: op 0x3C names the scheduler a spell runs on its caster
      (Fire "shbk", Cure "shwh"; EffectData.CasterScheduler), and the cast start is named by the server outright:
      category 8's cmd_arg is the spell's FourCC ("cawh", "cabk", or "spbk" for an interrupt; magic_state.cpp,
      CSpell::getFourCC). Both are the caster's race DAT's schedulers whose steps live in the common scheduler DAT,
      file 0 (ROM/0/0: the casting flash eis3, the cast-stop stbk), so EffectDecoder.Scheduled now resolves across a
      list of DATs (EntityModelCache.CommonEffects) and runs for ourselves too (PlayerTransform, PlayerMotions).
      A finish or interrupt releases the caster to standing after its last motion; a start holds its pose. Every
      cast used to play the black-magic "mb" pose; a spell naming no finish still does. DIALOGTEST: Fire names
      shbk, cabk plays mb0, shbk plays mb1 then mb2 and 4 common-DAT generator runs (PASS). LIVE (Zutu, WHM 1,
      "/ma Cure <me>"): "[sched] 'cawh' on Zutu: 3 generator run(s), motions mw0@0s" at "starts casting", then
      "[sched] 'shwh' on Zutu: 5 generator run(s), motions mw1@1s,mw2@2s" with "Zutu casts Cure." (skill-up and
      MP put back). Our own motions now hold like everyone else's (PlayerAction takes the same hold): the
      frame capture of the rerun reads idl0, mw00+mw01 from 18.2 s (cast start) to 21.5 s, mw10, mw20, idl0 at
      24.4 s. NOT seen on screen. The target op 0x03 "mdam" is a single op 0x2B in the common DAT, the
      target's damage reaction, which the combat event already plays.
      2026-10-10, the colour ops: op 0x29 colours the character running a timeline and op 0x2A its target, easing
      to an RGBA (0x80 = 1.0) from a delay over a duration (EffectData.Tints; Fire: 0x2A to 0x800080FF at frame 1
      over 30, back to 0x80808080 70 frames later; the chest's "ntoe" fades its own alpha to 0). EntityRenderer
      runs them per character: colour as a multiply overlay, alpha as the instance's transparency. Spells,
      abilities and monster skills tint their targets and users; schedulers tint whoever runs them. SEEN
      OFFLINE (VELLICHOR_TINT=144 in Port Bastok, the demo Hume): under Fire the Hume glows orange against Cure's
      neutral (/tmp/vel-tint-crop2.png: Cure, a clamped first try that read yellow, the unclamped multiply that
      the HDR buffer lets double the red). One implementation, Render/TintTrack.cs, now runs for every entity and
      for our own model (Main, from EntityRenderer.PlayerTints when an effect lands on us or we use it); rerun after
      the move still orange (/tmp/vel-tint-crop3.png). Our own model's tint is not seen yet.
- [x] A spell or ability whose param is a status id, not a number, still makes a damage-kind combat event
      (Berserk's param is the Berserk effect id): on another target it would float that id as damage. Found
      2026-10-10 while adding event kind 3. The parser needs to tell damage messages from status ones.
      FIXED 2026-10-10, NOT seen live: combat events now carry their message id, and a positive param only
      floats as a number when the message's text prints one (the 0x12 0x01 code; ZoneDialog.
      BattleShowsAmount); otherwise the event plays only its effect. DMSGTEST pins messages 1 and 7 (hit,
      recovers HP) as showing a number and 100 and 230 ("uses", "gains the effect of") as not. Windower's
      class letters were tried first and dropped: "uses" carries a mode number, not a letter. Seeing it
      needs a buff landing on another character, which needs a second player or a party trust.
      VERIFIED IN GAME 2026-10-10 (Zutu, Konschtat; raised to WHM 10 with Protect for the run and put back
      to WHM 1 after, her MP left at 74 for the server to clamp): she called Shantotto, then '/ma "Protect"
      Shantotto' logged "Shantotto gains the effect of Protect.", the Protect effect (ROM/10/51) wrapped the
      trust, and no number floated over her (/tmp/prot_frames.png). The run found a parser bug on the way:
      a quoted spell followed by a plain name read as one spell name ('Protect" Shantotto'). ParseActionArg
      now ends a quoted name at its quote and takes what follows as the target, and a plain name resolves
      to the nearest entity by that name (NearestNamed, now shared with /target). DIALOGTEST "action lines
      split the name from a token or a plain-name target" PASS.
- [~] **Per-pixel lighting** for the game's point lights: off, sun only, or all lights. Needs the zone's
      light sources decoded first.
      2026-10-10, where the lights come from: xi-on-mac is now rubymatrix/xi-on-anything, a static
      recompile of FFXiMain.dll, and its per-pixel option lights from the D3D8 lights the retail engine
      sets at runtime, so it says nothing about where they live in the DATs. Windurst Waters (ROM/0/78)
      holds 394 0x05 generators (dai1, fan1, ho03-06...) whose payloads open with zeroed runtime fields;
      no light-typed record stands out, and generator payloads are still undecoded (EffectDecoder only
      reads a base colour). Route: find the engine's SetLight callers in the recompiled C and trace their
      source back to a chunk. Large; after the cheaper items.
      2026-10-10: both routes checked. AltanaView sets only D3D light 0, from one fixed global (FUN near
      0x0045d710 in altana_decomp.c), so it decodes no zone lights. xi-on-anything's repo carries only the
      D3D8 shim (runtime/portable/d3d8.c records SetLight's D3DLIGHT8 as the guest sends it); the
      recompiled C is generated from the user's own FFXiMain.dll and is not in the repo. Stale 2026-11-26:
      the lights were found in the DATs, next line, and FFXiMain.dll is on this machine anyway at
      ~/Code/RE/ffxi-retail/FFXiMain_u.dll for decompiling or for xi-on-anything's recompiler.
      FOUND 2026-10-10 in the DATs after all: Windurst Woods' effe/poin holds LT01..LT47, generators of drawable
      type 0x47 with no drawable. Each init carries the light: op 01 its position, op 0x16 its colour (RGBA bytes,
      0x80 full; LT01 is 148,118,78, warm), op 0x58 its inner and outer range (5 and 15 yalms on LT01). ZoneLoader
      now keeps model-less records from effe and turns each 0x47 one into an OmniLight3D (colour and energy from
      the bytes over 0x80, range the outer value, attenuation from the inner/outer ratio), in modern mode only,
      since the retail look draws surfaces with baked lighting alone. VERIFIED OFFLINE: Windurst Woods modern mode
      at 21:00, 47 point lights; the lamps by a door light the door and the ground around them, where without them
      the spot is near black (/tmp/pl_cmp.png: left off, right on). Left: the "off / sun only / all lights"
      setting itself, and what op 0x6C ('tilt', 'hmtm', likely a flicker curve) does.
      Setting DONE: "off" is the retail look (graphics.modern 0); in modern mode graphics.point_lights (percent,
      default 100, on the Graphics page as "Point lights") scales the zone's lights, 0 being sun only. Checked:
      0 gives no lights, 100 gives 47 in Windurst Woods. Left: op 0x6C.
      Op 0x6C DONE: it names a 0x19 curve over the day (time 0..1, value). Windurst Woods' "tilt" and "hmtm" are on
      until ~06:24, off from ~07:25 to ~17:37, on again from ~18:24, so lamps go out in daylight. Each light keeps
      its curve and full energy as meta; SkyDriver scales them by the curve at the current hour (SkyDriver.
      LightFactor, applied when lights register and each hour). SKYTEST "lamps follow their day curve (noon 0,
      dusk 0.48, night 1)" PASS; Windurst Woods modern mode: 43 of 47 lights at full and 2 ramping at 21:00, all
      off at noon (frame brightness at the door: 11.0 at night as with lights, /tmp/plh_cmp.png).
- [~] **Bounce light (GI),** off by default. Their defaults: radius 6, gather distance 48. Godot SSIL
      or SDFGI.
      2026-10-09, BUILT, MEASURED OFFLINE: graphics.gi (percent, default 0 = off, behind graphics.modern)
      turns on Godot SSIL at that intensity, radius 6. At 100% the gi debug view (/tmp/gidv.png) shows a
      nearly black buffer with faint shapes, and the frame's mean over the water barely moves (60.3 to
      60.1): the zone's light is baked into its vertex colours, so there is little direct light to
      bounce. Worth revisiting once per-pixel point lights exist. Gather distance 48 has no SSIL setting.

Display and performance.
      AWAITING Jason 2026-10-10: built behind graphics.modern and seen offline; whether it looks right is his call.

- [ ] **Draw distance and character draw distance** as separate settings, plus a level-of-detail
      override (near models at every distance, or as the game picks).
      2026-10-09: draw distance wired: graphics.draw_distance is a percentage (1-100) of the camera's 4,000
      far plane, re-applied live. Seen offline at 1% (40 yalms): the far trees and hills drop out to sky
      (/tmp/dd1.png). Left: a separate character draw distance and the level-of-detail override.
      2026-10-09: character draw distance DONE, VERIFIED OFFLINE: graphics.character_distance (yalms, 0 =
      no limit) hides the model of any character farther than that, in the same pass as the model cap
      (EntityRenderer.CapPlayerModels); the target always draws and nameplates stay. At 4 every demo
      character in Windurst Waters dropped to its nameplate (/tmp/cd4.png). It is on the Graphics page.
      Left: the level-of-detail override, which needs the game's LOD meshes decoded first.
      2026-10-10: the _h / _m suffixes on zone model ids are not detail levels. In Ghoyu's Reverie 422
      instances name an _h id and 2,137 an _m id, but no id has a twin under the other suffix, so they are
      different models. Where the game keeps its lower-detail meshes is still not found.
      2026-10-10, model DATs checked too: a creature carries one mesh chunk (the Savanna Rarab, ROM/4/109, a single
      0x2A "hh_u"; model 82 likewise), and the treasure chest's two ("hf_f", "hf_t") are its parts, so there are no
      per-model detail levels to switch between. Nothing found to override.
      UNBLOCKED 2026-11-26: whether retail has model LOD at all is a retail check. Look in the Config screens of
      the retail client in the VM and in FFXiMain_u.dll's model loader.
- [x] **Frame cap:** graphics.fps_limit (0 uncapped, any number caps) and graphics.vsync, wired
      2026-10-09 in ClientSettings.ApplyFrameRate; a live run with fps_limit=37 reported maxFps=37.
- [x] **Widescreen and ultrawide** where the 3D view widens with the window, with an interface-aspect
      option that keeps the UI 16:9 and centred.
      DONE 2026-10-09, VERIFIED OFFLINE (3440x1000 window, Windurst Waters): the 3D view already widened
      (no stretch mode, camera keeps height). New ui.interface_aspect = 1 hangs the whole HUD off one frame
      sized to a centred 16:9 box (GameHud.LayoutFrame, re-laid on resize or setting change), so party,
      chat, status and minimap sit where a 16:9 screen puts them while the scene spans 3440 px
      (/tmp/uw1.png against /tmp/uw0.png). A 16:9 window's HUD is unchanged pixel for pixel. Menus were
      already centred. The dirt-coloured triangle at the bottom right of the ultrawide shot is the bank
      beside the camera, in view only at that width.

Tuning tools. These make the rest of the list fast to iterate on.

- [x] **A "Modern" graphics settings page** with a slider per effect and a master on/off that restores
      the original look.
      2026-10-09: the master switch (graphics.modern, default off = retail) and one value per effect
      (graphics.ao, bloom, bloom_threshold, saturation, contrast, fog_density) exist, re-apply live on
      change (ClientSettings.Version), and are editable today through Config > All settings. Left: a
      dedicated page with sliders.
      DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen, transient settings): Config > Graphics... opens
      GraphicsMenu with the master switch, a bar per effect (AO, bloom, threshold, saturation, contrast,
      height fog, sharpening, bounce light, draw distance, brightness), AO quality, debug view and Reset to
      defaults. Left / Right step a row (new MenuEntry.Adjust; rows without one keep Left = back, Right =
      confirm), Enter steps up and wraps. Live: picking Bloom took it 30 -> 40 and the client re-applied
      bloom 0.4; two Lefts took it to 20; Modern off logged contrast 1 and sharpen 0. Test hook @adjust n.
- [x] **Live-reloaded settings file.** They re-read `fx.txt` twice a second while the game runs, so
      every value above can be tuned in game without restarting. A removed line reverts to its
      default rather than keeping the file's last value.
      DONE 2026-10-09, VERIFIED OFFLINE (Windurst Waters render): ClientSettings.ReloadIfChanged checks
      user://settings.cfg's modified time twice a second and swaps in the file's values when something
      else wrote it (the client's own saves are skipped; VELLICHOR_SETTINGS overrides stay on top), then
      bumps Version so every live re-apply runs. Appending draw_distance="1" mid-run logged "changed on
      disk" and far 4000 -> 40; restoring the file took it back to 4000. Reset and Reset All now bump
      Version too, so they re-apply live as well.
- [x] **Per-effect debug views:** ao, fog, bloom, rays, shadow, gi, and "clay" (untextured), to see one
      effect in isolation.
      DONE 2026-10-09, VERIFIED OFFLINE (Windurst Waters): graphics.debug_view (none, clay, ao, gi, shadow,
      unshaded, wireframe; bloom below) sets the viewport's debug draw, re-applied live like every graphics setting.
      clay rendered the untextured lit zone (/tmp/dvclay.png), ao the SSAO buffer (/tmp/dvao.png).
- [x] **Bloom debug view.** DONE 2026-10-09, VERIFIED OFFLINE: graphics.debug_view=bloom switches the
      glow blend to Replace, so the frame is the glow alone. At threshold 30% only the spell particles and
      the trust capsules glowed; zone, sky and characters went black (/tmp/dvbloom.png).
- [x] **Fog debug view.** DONE 2026-10-09, VERIFIED OFFLINE: graphics.debug_view=fog is the clay view
      with the volumetric fog left on, so the fog is the only thing that varies. At fog_density 400 the
      far trees and hills sink into the zone fog colour while the near ground stays flat clay
      (/tmp/dvfog.png against /tmp/dvclay.png). A rays view waits on god rays.

## Features mined from GordianXI (added 2026-11-28)

Source: `jimmy58663/GordianXI` on GitHub, MIT licensed, a .NET 10 / Veldrid FFXI client that also targets
LandSandBoat. Commit read: 29a26a8 (2026-11-27). About 190k lines of C#, roughly four times ours. Its
`docs/` folder is the valuable part: one spec per subsystem with DAT offsets and constants, and
`docs/reference/calibrations.md` marks each constant as measured against a Windower capture, estimated, or
guessed. Check that status before porting a number. MIT means we can port code with attribution in
`THIRD_PARTY_NOTICES`-style credit. Every item below was found by reading both codebases, nothing was run,
and under the in-game rule none of it counts until seen live. "G:" paths are in that repo.

Bugs in our code that Gordian's docs expose (confirmed by reading our source 2026-11-28):

- [~] **Collision index words lose their flag bits.** `MzbCollisionDecoder.cs:58-60` masks every index word
      with `0x3FFF`. G: `src/Gordian.Core/Resources/Graphics/ZoneCollisionDecoder.cs:109,124-128`: i0 and n
      mask `0x7FFF`; wall is `w2 & 0x4000`; terrain type (11 kinds) is
      `((w0>>15)&1)+((w1>>14)&2)+((w2>>13)&4)+((w3>>12)&8)`; camera-transparent is the mesh flag word at
      +0x0E with the wall bit. Footsteps, slope limits and camera pass-through all need these.
      2026-11-28 built: MzbCollisionDecoder masks v1/n with 0x7FFF and v2/v3 with 0x3FFF, drops out-of-range
      triangles, and emits one material byte per triangle (MeshData.TriangleMaterial: terrain low 4 bits,
      0x10 wall, 0x20 camera-transparent). ZoneLoader and Main.BuildColliders carry it onto each collider
      cell as meta, read back by face_index (Main.CollisionMaterialAt). Diagnosis (probe coll): South
      Gustaberg Stone 141,426, Object 131,657, Path 43,379, Wood 16,116, DeepWater 8,037, Grass 7,270, the
      mix Gordian reports. Live 2026-11-28: zones load and walk with it (West/East Sarutabaruta, Windurst
      Woods). Left: footsteps by terrain (audio item below) are the first consumer still to build.
- [~] **Point light op 0x58 misread.** `ZoneLoader.cs` `PointLight` reads 0x58 as (inner, outer). G
      (`docs/rendering/lighting.md:130-144`): range, theta (power), range multiplier, theta multiplier, the
      multipliers applied as 2^x (1+x between -1 and 0). Falloff `vc * max(N.L,0) * (bytes/128) * power /
      d^2` inside range. Placement +0x54 holds up to four 1-based light refs; +0x46 bit 0 means no point
      lights, bit 1 interior only. Clock op 0x49 drives theta from a curve (`pttm`).
      2026-11-28 built for the retail look: MzbDecoder reads the ZoneDef light table (header +0x18) and each
      placement's four references (+0x54) and flags (+0x46); ZoneLoader numbers the referenced lights, stores each
      vertex's four slots as CUSTOM1, and fills XiLighting's 256 x 2 light texture from the 0x47 generators found
      anywhere in the DAT outside weat/ (Windurst Woods effe/poin, Mhaura mode/pl, Castle Zvahl mode/ligh): colour
      bytes/128, 0x58 range x 2^mult and theta x 2^mult, theta replaced by the 0x6C clock curve by the hour. The
      terrain shader adds colour x power x max(N.L,0) / d^2 inside the range to the per-vertex sum. Placements with
      +0x46 bits 0 or 1 take none. graphics.point_lights scales the power (0 off). Offline A/B at Windurst Woods'
      Leviathan Gate (122,-5,-40) at 22:00: the gate walls lit warm by LT12-15, dark with the setting at 0; noon
      unlit (curve "tilt" 0 by day) (scratchpad light/gate_22.png, gate_22_off.png, gate_12.png). Live
      2026-11-28 Mhaura at the server's 18:00: 9 of 9 lights found, lamp glow on the doorway, clean logout
      (light/live3.png). Left: Castle Zvahl Baileys finds 26 of 63 referenced lights; the other 37 names (018,
      019, 043, 2xx...) appear in no chunk of the zone DAT, so they live in another file. Lights under weat/
      (weather-only) are skipped. Actors and lit effects take no point lights yet (G does them per pixel).
      Modern mode keeps its OmniLight3D lights, whose 0x58 read is still the old (inner, outer) one.
- [~] **Melee swing family wrong.** `EntityRenderer.cs:662` plays `ati{res.Animation}`. G: the result's
      animation field picks the FAMILY: 0 `ati*`, 1 `bti*` (off hand), 2 `cti*` (right kick), 3 `dti*`
      (left kick), random variant within it; moving swings use `atf0/atb0/atl0/atr0`
      (G: `EntityAnimationState.cs:1193-1198`). Off-hand hits and kicks never play today.
      2026-11-28 built: EntityRenderer.SwingScheduler picks the family from sub_kind and a random variant
      present in the caster's DATs, ati* fallback. Live 2026-11-28 (Zzthenenfen MNK1 vs Yagudo Initiate,
      East Sarutabaruta): swings ran ati0/ati1/ati2 in varying order. Left: a live hit with sub_kind 1-3 (the
      [melee] line now prints sub_kind); a level 1 MNK has no Kick Attacks, so a higher MNK or a dual wielder.
- [~] **Animation scale keys ignored.** `AnimationDriver.ApplyKey` sets rotation and position only. G keeps
      every 0x2B scale key including zero: 295 of 2,788 model DATs hide bows, second blades and fishing
      rods that way (G: `docs/world/entities-and-animation.md:163`).
      2026-11-28 built: AnimationDriver keys carry scale (non-finite becomes 1), applied per bone, reset to 1
      on each clip change. Offline: walking Hume renders whole (artifacts/gordian/walk_scale.png). Left: see
      in game a model that hides a part by scale (a bow or second blade during its sheathe).
- [~] **ATRAC3 music and sound never decode.** `SoundDecoder.cs` hard-codes codec 0 for BGMStream and
      rejects codec 3. 81 of 224 music files and 1,006 effects are ATRAC3. G has a clean-room decoder and
      full spec: `docs/audio/atrac3.md` (192 bytes per channel per 1024 samples, XOR key is the first
      block with `A0 02 4E 9F` XORed into each channel's first 4 bytes, music loop `loopStart`, effect loop
      `loopStart-1024`, `music069/071/900` keep their last 3 blocks unobfuscated).
      2026-11-28 built: GordianXI's clean-room decoder ported (Vellichor.Dat/Atrac3/, MIT, attributed in each
      file) with Atrac3Decoder doing FFXI's XOR unwrapping; SoundDecoder reads the format at 0x0C for music too,
      routes format 3 there (effect loop = loopStart - 1024), skips encrypted .spw, and makes an ADPCM filter of
      5+ a silent block. Diagnosis: 81 of 222 tracks are format 3; music040/069/071 decode to 99-174 s with
      zero-crossing rates 0.014-0.038 and L/R correlation 0.44-0.84 (an ADPCM track reads 0.054 / 0.28; noise
      would be about 0.5 / 0), WAVs in the scratchpad. Left, live: hear one. ATRAC3 day music is only in ToAU
      and [S] zones (Aht Urhgan Whitegate 178, Windurst Waters [S] 182), which XiHeadless's zone graph cannot
      route to overland (PupBrain notes the same); the effect banks using it (se007, se032, se041...) were not
      hit by any run yet.

Lighting and sky. Jason 2026-11-28: work these if they are not covered. Nothing from barjack was in the repo or
on either remote branch, and zones still drew unshaded, so they are being worked. The 0x2F block read is fixed
(ZoneLighting reads both blocks, the indoor flag and the 8 slices; seen live in Mhaura 2026-11-28).

- [~] **Light terrain per vertex from the 0x2F terrain block.** G rule (`TerrainShaders.cs:62-66,121-126`):
      `clamp(vc*amb + vc*max(N.L,0)*sun + vc*max(-N.L,0)*moon + pointlights, 0, 1)`, fragment `2*lit*texel`.
      2026-11-28 built for the retail look (graphics.modern off): Render/XiLighting.cs terrain shader, lights as
      global shader parameters SkyDriver sets each frame from ZoneLighting.Resolve (ambient byte/510 with the
      dark lift capped 0.5, sun/moon byte/255 x power with the lift, dungeon conversion for indoor keyframes
      with a sun). Vertex colour stored as is (ZoneLoader.VertexColorScale), the meshes' own normals carried
      through each placement instead of recomputed ones, texture sampled raw so the modulate-2x is in the
      game's colour space. Offline Valkurm Dunes at G's capture spot (60.989 -2.801 -151.001) at 00/06/12/18:
      noon sand clips white as G records retail doing, dusk leaves west-facing cliffs dark with warm sand,
      midnight is moonlit blue (scratchpad light/valk_*.png). Castle Zvahl Baileys at 19:00 in snow reads as
      dark stone in fog. Live 2026-11-28 Mhaura at the server's noon: renders lit, clean logout
      (light/live1.png). Live again at the server's 18:00: purple dusk sky, sun-facing cliff warm, the far side
      in shade (light/live3.png). Point lights now join the sum (item above). Left: a live night look, and a
      side-by-side against the retail client at a noted hour (G's Valkurm captures are the reference).
- [~] **Light actors from the model block.** G `ActorLighting.cs:30-39`: sun, moon, ambient x 2.0, capped
      0.9. 2026-11-28 built: XiLighting.ActorShader on every character surface in the retail look (neutral
      vertex colour, doubled model lights, cap 0.9, modulate-2x). Seen offline in Valkurm at all four hours and
      live in Mhaura at noon. Left: the per-piece multiplier at 0x8010 block +16 (Ifrit 1.4), actors taking
      the sub-environment of the floor they stand on, and a night check in game.
- [~] **Per-weather keyframes and cross-fade.** 2026-11-28 built: ZoneLighting.Decode files each 0x2F by its
      weat/<weather> directory (ev?? apart as sub-environments, dungeon indoor keyframes as the main table when
      a zone has no outdoor one); a weather the zone lacks takes its category (G's fallback order); SkyDriver
      cross-fades 5.0 s on a change. VELLICHOR_LIGHTTEST=116 passes 9/9 (mist closes the fog to 99 yalms
      against 451, rain borrows the cloudy keyframes); VELLICHOR_SKYTEST passes 6/6 (16 of 20 weather ids
      change the fog, 4 distinct levels: the zone authors 4 weathers). The hand-picked weather fog densities
      now apply only to a zone with no table. Left: a weather change seen fading in game.
- [~] **Retail fog curve.** 2026-11-28 built: linear depth fog from the authored start to 1.25 x the authored
      end outdoors, 3 x both in dungeons (ZoneLighting.Resolve), the sky dome left unfogged. Left: judged in game
      against retail at a distance.
- [~] **Sub-environments and indoor light direction.** 2026-11-28: the indoor flag from +0x00 now decides
      indoors (ZoneLightTable.IndoorOnly replaces the "same sky all day" heuristic), and an indoor keyframe's
      moon slot is read as the light direction (Ordelle's Caves resolves to (-0.01, 0.71, -0.71)). Left:
      linking placements to their ev?? keyframes via ZoneDef +0x4C, which needs per-placement lights in the
      terrain shader.
- [~] **Sky dome from the 8 slices** at their elevations (x pi/2). 2026-11-28 built: XiLighting.SkyShader, a
      Godot sky shader taking the keyframe's 8 colours and elevations, horizon colour below. Replaces the
      ProceduralSkyMaterial when the zone has a table, in both looks. Seen offline (Valkurm dusk gradient) and
      live (Mhaura noon). Left: the +-0.5/255 dither; spokes and the -0.15 skirt are not needed for a shader sky.
- [ ] **Sky layers from `weat/*` generators**: `star`/`sta1` stars, 12 moon phase cards on `moonshap` with
      `kasa` halo, `cld1` (alpha) / `cld2` (additive) / `ykum` (reverse-subtract) clouds with colour ops
      0x3C-0x3E and UV scroll 0x27/0x28, `sun1-3`, lens flares `lf01-03` gated by a raycast, drawn in DAT
      order (G `docs/rendering/sky-and-weather.md:16-41`). Sun direction (-sin a, -cos a, 0), a = hour x
      pi/12, moon opposite (G `VanaTime.cs:236-240`).
- [~] **Drop Filmic tone mapping and the night exposure/saturation hack.** 2026-11-28: the retail look uses
      Godot's linear tone mapper (a plain clamp, MainGraphics); modern keeps Filmic. The night exposure and
      saturation curve now runs only for a zone with no lighting table. Seen live in Mhaura at noon. Left: in game
      at night.
- [ ] **Retail-style shadows.** Projected body for the local player, dark circles for others: opacity 0.5,
      circle 0.45 at radius 0.22 x height, light elevation >= 0.6, ground plane fitted from collision 0.75
      yalm around the feet, slope cap 0.7, eased 0.2 s (G `EntityRenderer.Shadow.cs:56-77`).

Zone rendering:

- [ ] **Which 0x05 generators run, and when.** We only collect `effe` and water dirs and run all forever.
      G (`docs/rendering/particles.md:30-35`): also `mode/` (braziers, waterfalls, ducks), `weat/`, `door/`.
      A routine auto-starts if its third list (header +0x18) is exactly op 0x01 with 0x100 at +4, or its
      timeline has op 0x52 (24 bytes: window start, end, max interval, min interval, in Vana'diel ms,
      3,456,000 per day). Everything else waits for S2C 0x039 or event op 0x2D. Section-1 op 0x17 ties
      emission count to a time-of-day curve (birds). The [ ] "Decode effect generators" item covers the
      format, not this scheduling.
- [ ] **Generator blend and render state.** Init op 0x1E p0: if `(p0>>4)&0xD` bit 0, opaque; else low
      nibble 1/2 reverse-subtract, 4 alpha, 6 (ZERO, INV_SRC_ALPHA), else additive; `p0&0x20` alpha
      override p1x2. Setup op 0x01 flags +4: 0x1000 depth write, 0x0200 ZYX order, 0x0004 follow camera;
      +6: 0x0001 lit, 0x0200 no fog, 0x0400 camera-anchored, 0x1000 ignore texture alpha
      (G `ParticleGeneratorDecoder.cs:545-571,631-650`). We draw additive unless the MMB alpha flag is set.
- [ ] **Open sea and water animation answer.** No separate water system: any zone-anchored generator with
      max life 0 linking a 0x1F/0x2E mesh is a static layer (Bibiki's open sea is `umi1`). Animation is the
      generator's own ops 0x27/0x28 (float UV velocity at +4) and 0x2E (near +4, far +8 fade), not an mztm
      chunk (G `particles.md:7-11,97-109`). Answers the "Left:" list on the water item above.
- [ ] **Placements bound to a generator.** BlockID at +0x34 not starting `_` or `@` is drawn by its
      generator and the static copy dropped. We do the reverse and draw them opaque.
- [~] **Back-face culling and alpha rules.** Submesh +18 bit 0x2000 = double-sided, else cull back faces,
      winding flipped on negative determinant. Cutout tests 0.375 against `4*vertex.a*texel.a`. Blended
      (0x8000) depth-tests without writing (G `docs/rendering/viewport-and-terrain.md:169-178`). We disable
      culling everywhere and ignore vertex alpha in the cutout.
      2026-11-28 partly built: MeshData.DoubleSided (Blending 0x2000); single-sided zone submeshes cull Back
      (ZoneLoader.SingleSidedCull), materials keyed by it. Also fixed MmbDecoder's stride for kind 3 (the
      48-byte vertex goes by bit 1). Offline Windurst Woods both ways and live East Sarutabaruta render whole,
      no holes (artifacts/gordian/cull_back_*.png, artifacts/live/gordian_batch1d.png). Not built: the 0.375
      cutout test against 4 x vertex alpha x texel alpha.
- [~] **Wind sway.** 48-byte vertex (config bit 1 of u32 at +4) carries a wind offset at +0x0C that
      `MmbDecoder` drops. `pos + factor*offset`, period 5.15 s, amplitude 0.54, mean 0.5811, cos
      {-0.3292,-0.2476,0.0147,-0.0191}, sin {0.0804,-0.0490,0.0719,-0.0495}, per-placement phase from a
      position hash (G `ZoneWind.cs:38-56`). 69 zones. Also check our stride for vertex kind 3.
      2026-11-28 built: MmbDecoder reads the 48-byte vertex's wind offset (layout by bit 1 of the kind, which also
      fixes kind 3's stride); ZoneLoader batches swaying meshes apart, carries world offset + placement phase
      (Gordian's position hash) as CUSTOM0, and draws them with ZoneLoader.WindMaterial, a generated shader that
      matches SurfaceMaterial plus VERTEX += offset x zone_wind(phase) (Gordian's 5.15 s, four-harmonic, 0.54
      curve); SkyDriver tints it through "albedo_color". Dev hook VELLICHOR_WIND=<scale>, 0 off. Offline Valkurm
      Dunes (84,0,-69): 111,867 swaying verts, largest offset 0.53; at scale 12 the bushes change shape between
      frames (artifacts/gordian/wind12_40.png vs wind12_120.png); at scale 1 and 0 the scene draws the same.
      Why the palms stay still: probe windids shows only the _h (high detail) variants carry wind offsets
      (_kin_w01_h ...), and the MZB places the palms near (84,-69) as _kin_w01_m. Retail swaps to _h inside the
      record's +0x38 LOD distance (the draw distance / LOD item below), which our whole-zone batches cannot do per
      placement. So the palms sway once LOD selection exists. Left: that, and see sway live.
- [~] **Draw distance, LOD and culling tables, retail measured.** ZoneDef +0x38/+0x3C LOD thresholds;
      +0x40 own distance used only when +0x46 bit 0; +0x40 == 1.0 is a collision-only proxy never drawn (384
      in Southern San d'Oria, we draw them); +0x48 culling table, tables at header +0x14. `_h/_m/_l` ARE LOD
      variants (contradicts the "lower-detail meshes not found" note). Vanilla retail with Windower's
      DrawDistance off: global cut is 0x2F +0x58 x1 with floor 43, distance to placement origin (G
      `ZoneDefDecoder.cs:177-211`, `viewport-and-terrain.md:300-418`). This is the retail answer for the
      draw-distance decision under Needs Jason.
      2026-11-28 partly built: MzbInstance.DrawDistance (+0x40); placements at exactly 1.0 (collision-only proxies)
      are no longer drawn, counted in the zone report. Offline Southern San d'Oria: "384 collision proxies
      skipped" (Gordian's count), scene whole (artifacts/gordian/sando_proxies.png). Not built: LOD variant
      selection (which also keeps the swaying _h palms from showing, see Wind sway), own distances, the global
      cut and culling tables; those wait on the draw-distance decision under Needs Jason.
- [ ] **Building interiors.** Rooms from 0x36 `m` volumes (interior id +0x2C), plug at ZoneDef +0x50,
      interior DAT id + 0x64 (id + 0x14768 - 0x271 from 0x271). Draw within 6 yalms, hide the plug, merge
      its collision, light from its `ev10` (G `viewport-and-terrain.md:476-492`).
- [ ] **Ship routes.** S2C 0x00A byte 0x2A bits 3-4 pick `c000-c003`, byte 0x27 bit 0x04 reverses, +0x78
      start, +0x7C length in s; routes are 0x06 sections, constant speed, bow +Z. LSB sends zeros, so fall
      back to retail timetables (G `viewport-and-terrain.md:440-470`).
- [ ] Smaller: heat haze (linked type 0x22, init 0x32 second float 0.02), door routines
      `intc/into/open/clos`, op 0x0A stops emitting past the generator's own distance.

Entities and animation:

- [ ] **Weapons on their mount joints.** 0x29 skeleton has a joint-reference table after the bones: u16
      count, 2 pad, 26-byte records (u16 joint, 12 unknown, 3 f32 offset). Ref 127 right hand, 126 left,
      125 shield. Grip joint = ref at weapon Info (0x45) byte 6, else lowest joint its verts use; re-parent
      it onto the hand when drawn; `in 0`/`out0` clips key the weapon joints (G `SkeletonDecoder.cs:61-77`,
      `EntityModelLoader.cs:1025-1100`). Replaces the tuned `HandBones`/`SheathPoses` behind "Weapons are
      held wrong".
      2026-11-28 investigation (offline, diagnosis only): the Hume male skeleton (ROM/27/82) has 94 bones then a
      u16 128 and the reference records Gordian describes (refs 126 / 127 read joints 85 / 68 with the record
      layout assumed, against our tuned hand bones 66 / 80, so check the layout before trusting them). The sword
      (model 183, ROM/30/28) is one indirect 0x2A part whose bone table is [5]. Joint 5 is keyed only by the
      battle packs' upper clips (ROM/32/13, 14: wlk1, run1, amr1...), never by the race idle, so skinning the
      sword natively (dev hook VELLICHOR_WEAPON_NATIVE=1) drops it at the feet at rest
      (artifacts/gordian/wpn_native.png vs wpn_tuned.png). Next: where the sheathed position comes from (the
      reference offsets, or a clip in another pack), then the re-parent at draw. probe wjoints / animbone help.
- [~] **Battle pack per weapon from the DAT.** Main weapon Info byte 3, numbered per race (G
      `entities-and-animation.md:189-190`). Answers "Per-weapon battle motion, remaining half", which
      assumed a DLL table was needed.
      2026-11-28 built: ModelResolver.BattleAnimPaths takes the main weapon's Info byte 3 through GordianXI's
      per-race type-to-pack table (bare hands: the race's hand-to-hand type), the fingerprint kept as fallback;
      EntityModelCache masks the slot tag before testing for bare hands. Data check: Hume male sword 183 names
      type 1 (ROM/32/14), great sword 66 type 4. Found live: Zzthenenfen fights with main model 21, which no
      race's weapon table has, so it falls back; its off-hand hit (sub_kind 1) found no bti* in the 3-swing pack.
      Left: see a hand-to-hand pack live (bare hands or a known knuckle model) play bti* / kicks.
- [ ] **Effects attach to actors and joints.** Generator header u16 at +0x00: attach type low 4 bits,
      source joint ref bits 4-9, target joint ref bits 10-15; +0x02 bit 0 source-oriented; +0x10/+0x14 actor
      scale. Types 1 source, 2 target, 3 source to target, 4/5 facing, 6 target to source, 9 source weapon.
      Max 48 live, 20 s cap (G `ParticleGeneratorDecoder.cs:366-381`, `WeatherSkyDefinition.cs:14-29`).
- [ ] **Action presentation file formulas.** WS: per-race base + animation (Hume M 33227, Hume F 33995,
      Elvaan M 34763, Elvaan F 35531, Taru 36299, Mithra 37067, Galka 37835; 256-271 use 61451 range;
      waist companion +256). Mob TP: 3900 + anim (1-511), 50159 + anim - 512 (512-1791), covers blood
      pacts. JA: 4412 + anim. Spell: 2800 + anim (G `entities-and-animation.md:282-294`). Replaces our JSON
      lookup tables.
- [ ] **Monster flinch and guard flashes.** Hit distortion `scale & 3` (0, 0.25, 0.5, 1) blends additive
      toward `dfm` (front) / `dbm` (behind) relative to `dfi`/`dbi`, 24 ticks rising over the first quarter.
      Guard/block `gdi6`, parry `pyi6`, 16-tick pose flash, in 2 out 4. Answers the open
      "Monster hit reactions" item.
- [ ] **Op 0x05 timing fields and crossfade.** Speed f32 +0x10, blend-in u16 +0x18, blend-out +0x1C, loops
      +0x1E; default blend 0.18 s (estimated); character swings at 2x authored, up to 4x (measured).
      Our `SchedulerVm` keeps only the clip name; `AnimationDriver` has no crossfade.
- [ ] **Cast circle lifetime.** `cawh` starts `ner2` (gn20/gn21, 1800 frames); release `shwh` runs `stwh`,
      whose op 0x2D stops them; a chant ended without release stops every routine of 600+ frames. We cap at
      12 s and circles outlive casts.
- [ ] **Mounts from their own DATs.** File 0x019131 + id; chocobo `ROM/169/11` coloured from CustomProperties
      bits 9-11; rider plays race riding pack (`ROM/90/14` Hume M, +6 per race); rider scale = hips /
      1.7802; seat is rider ref 107 on mount refs r48-r55 (G calibrations.md:56-58). Ours: model 86 and a
      tuned 1.15 saddle height.
- [ ] **AoE guide and knockback values.** Guide radius 3.84 + 1.72 x index (provisional), index at spell
      record +0x46 / command +0x11, shape +0x47 / +0x12, colour (91,93,255) blend 0.76, 1.05 s pulse.
      Knockback from top 3 bits of each 0x028 target `scale`, slide through wall collision and report via
      0x015 (levels from LSB `knockback.h`).
- [ ] Smaller: gear occlusion (0x2A header byte 3 vs 0x8010 byte 13 displayType, fixes hair through
      helmets), blur aura from section 0x5E (shell radius x 0.00015, alpha/96), target flash (3 pulses of
      0.72 s, +0.5 light), footprints `fbib/fmrk` (180 frames, 0.30 x 0.38 yalm).
      2026-11-28 gear occlusion built (the rest of this line is not): ModelDecoder groups character pieces by
      texture and 0x8010 display type and tags each with its part's occlude type (MeshData.OccludeType /
      DisplayType); CharacterModel.DecodeAssembled drops pieces the worn set hides (MeshData.GearHides) and logs
      "[gear] occlusion hid N". Offline: Hume male head 22 + body 3 hides 4 piece groups (occludes 0x05, 0x12),
      no hair through the hood (artifacts/gordian/occl_helm.png); bare head keeps its hair (occl_bare.png).
      Live 2026-11-28 (Mhaura): 20 dressed characters built with occlusion, e.g. "[gear] occlusion hid 2 piece
      group(s); worn set occludes [0x00,0x01,0x12,0x22,0x31]", no exceptions, characters whole
      (artifacts/live/gordian_town2.png). Left: Jason's look at a helmeted character next to retail.

Collision and movement:

- [~] **Ground search window.** Highest walkable face within 0.5 above and 60 below the feet, faces to 84
      degrees count as ground, step 0.5, 0.9-yalm foot-sphere stair rounding (G
      `docs/world/collision-and-physics.md:8`). Our `GroundYAt` casts from feet+4 down, first hit wins, so a
      bridge within 4 yalms overhead can snap the player on top.
      2026-11-28 built: Main.FloorUnder (0.5 up, 60 down, faces to 84 degrees) and FollowGround replace the
      feet+4 cast while moving; GroundYAt stays as the fallback when nothing is in reach. Live: [ground]
      landing lines in East/West Sarutabaruta. Found live: against a wall the stair lift and the fall fought
      each other (0.55 yalm "falls" every frame at 295,70); the lift is now undone when the move gets nowhere.
      Left: see that fixed live, and walk under a bridge.
- [~] **Falling.** Drops over 0.5 fall at 66 yalms/s^2 to 30 yalms/s, horizontal motion carries.
      2026-11-28 built with the ground search (FallGravity 66, MaxFallSpeed 30, threshold 0.5), logging
      "[ground] landed after a N yalm fall". Live: falls of 0.5 to 0.8 yalm logged. Left: a real ledge drop.
- [~] **Walls and slopes.** Walls are |n.Y| < 0.5; body is 0.53-yalm spheres from 0.5 to 1.6; only front
      faces block; climb limit 27 degrees on Stone, 55 elsewhere, Stone planes >= 17 sq yalms count as
      ramps (G collision doc:44-46). Ours: 0.35 capsule, Godot's 45 degree default.
      2026-11-28 partly built: the player body's FloorMaxAngle is 55 degrees. Not built: the 27-degree Stone
      rule, the sphere column, front-face-only walls, short walls.
- [ ] **Closed doors block.** Each door's 0x36 box is solid while status != 8 (FlatDoorHeight 4.225); read
      every 0x36 table, 101 zones keep doors outside the first.
- [~] **Lift stop heights from the record.** 0x36 `@` record s16 floor 0/1 at +0x34/+0x36, height
      `s16/256 + position.Y`; ride speed 1.99 yalms/s captured. Answers "where the distance lives" in the
      elevator item; our `ZoneLineBoxes.cs` already parses these records up to +0x2C.
      2026-11-28 built: ZoneLineBoxes reads +0x34/+0x36 (Box.LiftStops); EntityRenderer.DriveLift uses them
      when the lift's '@' code has a record, measured from the authored placement (ZoneElements exactStops).
      Diagnosis (probe lifts): Metalworks @6l0/@6l1 1.962 / -9.9833, Gordian's capture match. Left: ride a
      Metalworks lift live.
- [~] **Camera collision.** Double-sided raycast, skip camera-transparent faces, pull in 0.3 before the
      hit, ease out at 10 yalms/s (needs the flag bits above).
      2026-11-28 partly built: the camera ray looks past faces marked camera-transparent. Not built: the 0.3
      pull-in and the 10 yalm/s ease out.

Events and cutscenes:

- [ ] **Event opcode coverage.** G runs 142 opcodes (11 partial), we run about 57. Most-used gaps: 0x1C
      frame wait, 0x1F walk, 0x6F, 0x5B, 0x32, 0x42, 0x20 control lock, 0x66, 0x37, 0x22, 0x45, 0x29 (G
      `docs/events/opcodes.md`, usage counts in `opcode-usage.md`).
- [ ] **Request stacks per entity.** Each actor block carrying the event id gets its own VM with 16 request
      stacks, priority 16 own, 255 free; 0x27/0x28/0x29 queue on the target entity; 0x2A waits on
      priority (G `docs/events/vm.md:25-27`). Likely explains the 43 stuck loops waiting on Work_Zone.
- [ ] **Cutscene camera.** Op 0x45 plays a scene DAT routine: file 30704+p (<300), 56641+p (300-599),
      70347+p above. Camera routes are Section 0x06: 32-byte header (key count +0x10, easing 0-4 +0x14),
      48-byte keys (eye, focal, look-at, roll, time), FOV `2*atan2(192, focal)`. Routine op 0x04 plays
      route `cNNN`, 0x0F fade, 0x72 flash, 0x0E blur; 0x55 waits, 0x52 stops (G `vm.md:67-69`,
      `schedulers-and-motions.md:28-36`). Answers the cutscene camera item that says these are undocumented.
- [ ] **Event gesture DATs.** Op 0x5B motion DATs at 32104+n (n<512), 49135+n, 56345+n (from 1024),
      59739+n (from 2048), 66339+n (from 3072); 0x66 packages 32360+2n or 32712+n; race tables 61171+n,
      87685+n, 102029+n (G `vm.md:89`). Answers "where theirs live is not found".
- [~] **Dialog control codes.** `08` player name, `09` speaker, `7F 34 n` auto-close, `7F 35/36` pauses,
      `7F 85` gender selector, `0B` choice start, `7F 94/99` padded numbers, `7F A0-AA` dates, `19 n`
      party names (G `docs/events/message-codes.md:15-110`). Check `DMsgDecoder.Readable` against these.
      2026-11-28 built in DMsgDecoder.Readable: 08 player and 09 speaker names (Names.Player / Speaker, set by
      MainEvents.EventNames); argument bytes of 02/03 and the one-byte codes, EF icons, unhandled 01 tags and
      every 7F code (by Gordian's length table) are skipped instead of printing stray characters ("Objective: )",
      the "4" of 7F 34); 7F 94 / 7F 99 print zero-padded numbers. Diagnosis: probe dmsg08 on Windurst Woods
      renders "Zzthenenfen is paralyzed and cannot operate the furnace."; VELLICHOR_DMSGTEST PASS all checks.
      Not built: 18 / 19 / 1C names, 7F A0-AA dates. Left: an NPC line naming the player, live.

Audio:

- [ ] **Footstep table.** Pointer `0<terrain hex><move><shake+1>` from the zone's `fses` (`fser` in rain);
      footwear from feet DAT's first 0x45 bytes 1-2; full volume within 4 yalms, silent at 30; silent under
      Sneak (G `docs/design/audio.md:142-176`). Needs the collision terrain bits.
- [ ] **Weather/time ambient loops** from `weat/<weather>/HHMM` pointers, 2 s crossfade; zone emitter
      ranges from init 0x4C (far/near), path sounds 0x6B, time-of-day volume 0x68/0x43; music slots 5
      dead, 6 Mog House, 7 fishing, S2C 0x060 volume, 1.5 s fade-out, event 0x5C of the playing track must
      not restart it (G `audio.md:60-92,194-222`).
- [ ] **Combat sounds** from motion ops 0x0A/0x0B naming 0x3D pointers (`atk0` links `vatk`, 0x50 the
      silent pick; hits via `chit`/`shit`, `dada` in ROM/0/0) (G `audio.md:247-280`).

UI and protocol:

- [~] **Recheck the status icon premise.** G reads all status icons from file id 87 (ROM/119/57): 640
      records of 0x1800 bytes in status-id order, icon at +0x280, record 40 is "protes_32" (G
      `StatusIconLibrary.cs:10-20`). Our `StatusIcons.cs` says no such sheet exists and borrows 36 spell
      icons. One DAT read settles it.
      2026-11-28: Gordian is right. StatusIcons.LoadSheet decodes file 87's 640 records (u32 size + IMG at
      +0x280) keyed by status id, with the spell-sheet map as fallback; GameHud.TryBuffIcon tries both.
      Offline VELLICHOR_BUFFTEST: 14/14 ids drew icons, names match (40 protes, 41 shell, 71 sneak, 69
      invisi, 602 shinpu). Left: see the buff bar in game with a buff up.
- [~] **Entity flag words in 0x00D/0x00E.** Flags1 at payload 28, Flags2 at 32, Flags3 at 36, full table in
      G `docs/reference/entity-flags.md:30-117` (anon, away, LFG, link dead, GM level, invisible, bazaar,
      linkshell RGB, no shadow, charmed, Trust, MotStop, new player, mentor, name/HP hidden). Ours reads
      three bits. Flags3 bit 29 (name_vis 0x20) likely answers "Invisible helper NPCs show nameplates", and
      the bits feed the name plate icons and the 0x077 visibility item.
      2026-11-28 partly built: PacketParsers reads Flags1/2/3 under the HP update. Entity.ServerHidden
      (HideFlag, SleepFlag, InvisFlag, 0x00E Flags2 bit 31) hides the entity outside events, its nameplate and
      HP bar, and drops it from Tab and click targeting; Entity.NameHidden (Flags3 bit 29) hides the name and
      HP bar. Why the "blank" helpers showed: 750 of LSB's 'blank' NPCs are status 6 (cutscene only), which
      LSB writes as the low byte of Flags1, setting HideFlag and SleepFlag; their namevis is 0. Left: look at
      Dangruf Wadi's geysers live; the name plate icons from the other bits.
- [ ] **Pet sync S2C 0x068 mode 4.** Pet index u16 +8 (0 = gone), HP% +10, MP% +11, TP +12, target +16,
      name +20; LSB puts owner at 2/4, reverse of XiPackets. Data for a pet row (BST/SMN/PUP/DRG).
- [ ] **S2C 0x067 modes 2/3** (Level Sync icon, Mog House owner, Trust owner and renames), **0x11C**
      lockstyle error, **0x078/0x079** /propose tallies and results.
- [ ] **Retail UI art from DATs (input to the Window themes decision).** G decodes Section 0x31 element
      groups and 0x30 menus from DAT 39542, base menu DAT 1 and window skins 14-21, all eight skins, 512x448
      layout space; the log font `moji` (16x16 cells, 64 per row, 1-bit mask); name plates from `fontshp`
      coloured by `ncol` with `ustatsHD` icons 110-145 (G `docs/ui/stock-ui.md`).
- [ ] **Retail USER file import.** `mcr*.dat` 7624 bytes per set (book x 10 + set), titles in `mcr.ttl` /
      `mcr_2.ttl`, current set in `mcr.sys`; `es<n>.dat` 24-byte header then twenty 80-byte equip sets;
      `cnf.dat` colours at 0x50 (23 x BGR0x80) plus 0x22C, 0x26C, 0x278, 0x2D8, 0x2DC, log routing
      0x290-0x29C (G `docs/ui/macros.md:26-37`, `retail-user-files.md:20-92`). Our `Macros.cs` 40x10 maps
      onto it directly.

## Retail parity (everything the retail client does that Vellichor doesn't, yet)

**How this list was built, so it isn't guesswork.** Every retail feature that touches the server has a
packet, and LandSandBoat's enums (`src/map/enums/packet_c2s.h`, `packet_s2c.h`) are the complete list.
`tools/retail-parity.py` diffs them against Vellichor's parsers and senders and writes
`docs/retail-parity.md`; rerun it after any protocol change and the numbers below move. Client-only
features (menus, config, chat, camera) come from the retail Main Menu tree on BG-Wiki
(bg-wiki.com/ffxi/Main_Menu), checked against our code.

Baseline (2026-10-08), counting only packets this server actually uses:

| Measure | Covered | Of |
|---|---|---|
| Server packets the client reads | 81 | 113 |
| Player actions it can send | 48 | 128 |
| 0x01A action sub-types | 13 | 23 |

Status tags: **missing** means no code for it; **partial** means code exists but a named piece (usually
a packet) is absent; **built, unverified** means it exists but has never been seen working in game.
Under the in-game rule, nothing below is checked.

### 1. Core loop blockers (fix these first; the game isn't playable without them)

- [x] **Walk through zone lines.** Verified in game 2026-10-08 on Zenku (bot1): walked from
      (-51.1, -4.0, 61.4) in Windurst Woods into the line to Windurst Walls; `0x05E` went out 5.7 yalms
      from the trigger; the server moved it to Walls; the body landed at the server's arrival point
      (99.8, -5.6, -154.3); it did not bounce back off the line it arrived on; and after logout the server
      stored Walls at (99.772, -2.787, -154.266). Built as `EntityBridge.RequestZoneLine` plus
      `Main.ZoneLineTick`, using the vendored trigger points in `ZoneGraph.generated.cs`.
      Three bugs found getting there, all fixed and verified in the same runs:
      1. The player collided with the VISUAL meshes (trees, fences, foliage), which retail walks through,
         and stuck 17.8 yalms short of the line. Physics is now built from the zone's collision mesh.
      2. The body was never moved to the server's arrival point, and the every-frame position publish then
         sent the old zone's coordinates as our position in the new one; the server saved them. The parser
         now records each arrival (`ArriveX/Y/Z`, `ArriveSeq`) and `ApplyServerArrival` teleports the body
         before anything publishes. This covers `0x065` server warps too.
      3. Trigger points are where you LAND arriving from the other side, so a line is disarmed when you
         arrive standing in it and arms once you walk 9 yalms clear.
- [x] **Zone lines fire on the real trigger box.** DONE 2026-10-10, VERIFIED IN GAME (Zzthenenfen). The
      zone DAT carries every trigger box in chunk 0x36: 64-byte records of centre, turn, size, a four-
      character code and a linked code (Vellichor.Dat.ZoneLineBoxes; `probe lines <zone>` lists them). A
      zone line's code IS the server's zoneline id ("z380" = 808989562), found by searching East
      Sarutabaruta's DAT for its seven ids from the server's zonelines table; each line is a thin 2 x 10 x
      10 box plus a small one a couple of yalms inside marking where you land coming the other way, and
      those landing boxes sit exactly on the server's arrival points. ZoneLineTick now fires when we step
      inside the box, with the old radius kept only for a line the DAT has no box for. Live: from inside
      Mhaura the walk test stepped into z6x0 and the server moved her to Buburimu Peninsula; every line in
      Windurst Woods, Mhaura and Buburimu has a box. Also fixed: the auto-walk stopped at melee reach,
      2 yalms short of a line only 2 yalms deep; a line walk now goes all the way in.
- [x] **Mog House entrances and exits.** DONE 2026-10-10, VERIFIED IN GAME (Zzthenenfen, Windurst Woods).
      The door is a zone line too: Windurst Woods' "zmrk" box sits at the painted Residential Area exit,
      and its zoneline row has destination zone 0, which the server answers by putting you in your own
      Mog House. ZoneLineTick now adds each town's door (ZoneGraph.MogHouseEntry) to its lines. Walking
      into it sent 0x05E zmrk and the Mog House loaded. Inside, the town's lines are switched off, and
      walking up to the room's door (the '_' plane in the room model's DAT) asks "Exit to Windurst Woods /
      Mog Garden / Stay", as retail does; Exit sends 0x05E with the server's exit rect "zmrq" and exit
      mode 0, and the server put her back outside the Residential Area door. The other exit modes (another
      area of the nation, gated on the Mog House quests, and the floor change) are not offered yet.
- [x] **Arrival height.** Crossing into Windurst Walls, the server put Zenku at height -5.6 and our
      ground settle moved it to -2.8. Check in game that -2.8 is the floor and not a ledge or roof.
      CHECKED 2026-10-10 (offline, the real arrival point): -5.6 is the line from Windurst Woods, which
      lands at (99.8, -5.6, -154.3) per zonelines. Rendered there, the settle again went to 2.8 and the
      character stands on the dirt path of the gatehouse passage between its walls, the demo crowd on
      the same level ahead (/tmp/arr_s.png). It is the floor.
- [x] **The live harness reports a stale zone.** FIXED 2026-10-10: "[live] observe done" now prints the
      zone from the live WorldState instead of the login status string, keeping "IN ZONE" for live.sh's
      pass check. Confirm on the next run that crosses a line.
      2026-10-10, the runs that crossed a line still ended "observe done: link lost, reconnecting in 12s" (one
      failed the pass check), and the cause was worse than a stale string. After a typed /logout the client
      holds the session 40 s, the server goes quiet when its logout timer runs out, and ReconnectWatch read the
      silence as a dropped link and started a reconnect, tearing the connection down to log in again. Runs that
      typed /logout early enough hit it. ReconnectWatch now stands down once a logout or quit has begun.
      VERIFIED IN GAME (Zzthenenfen, a GM re-zone then /logout, the run that reproduced it): "observe done: IN
      ZONE 116", "logged out cleanly", PROOF.
- [x] **Clean zone exit and arrival handshake.** 2026-10-09: 0x011 is sent once per zone-in (MapConnection.
      BuildZoneTransition, body 02 00: the server's validator logged "unknown00 not 2" for zeros, and no
      warning with 2). VERIFIED live: 0x011 rides with the first gameok, the server log is clean. 0x00D netend
      is deliberately not sent: after 0x00B the server's next expected datagram is the new zone's 0x00A on
      the new key, and its 0x00D handler does nothing.
- [x] **Trade items to NPCs.** 2026-10-09, VERIFIED IN GAME. With an NPC targeted, Trade now offers "Give
      items to <NPC>..." (UI/Menus NpcTradeMenu): Enter on a stack adds one more, up to eight stacks, then
      "Hand over" sends one 0x036 (EntityBridge.TradeNpc; layout from the server's struct). The player
      trade window (0x032/0x034/0x033) was being offered for NPCs too, which never reaches onTrade.
      Proof: Zzthenenfen took Paying Lip Service from Tapoh Lihzeh (event 477, "Agree to help? [Yes. |
      No.]", Yes), handed over three beehive chips, event 479 ran, and the database shows gil 5,020 to
      5,170 and the chips gone. Gil: a "Gil..." row asks for the amount in the chat box (CaptureNextLine)
      and sends it as inventory slot 0; built, NOT yet seen live (needs an NPC that takes gil).
- [x] Zone lines flagged "no speaker" had no text. The server adds 0x8000 to the message number when the
      line is about the player or sent without a name (0x02a_talknumwork.cpp, 0x036_talknum.cpp), so the
      quest reward's GIL_OBTAINED arrived as 39319 and printed nothing. The parser strips the bit and
      carries it as ZoneMessage.NoName. VELLICHOR_DIALOGTEST covers it (108 PASS).
- [x] Item names in NPC and event lines printed "%" and "$": the zone banks name items with 0x24 (log name
      with article) and 0x25 (plural), which TypedName did not map, and zone/event text got no names at
      all. Verified live: "some good beehive chips and Remi shells".
- [x] **Zone-in cutscenes left the character event-locked.** FIXED 2026-10-09, VERIFIED IN GAME
      (Zzthenenfen, Port Jeuno): when onZoneIn returns a cutscene, 0x00A carries its id at EventPara@100.
      The parser set EventActive but never bumped EventSerial or named the event's entity, so the client
      never ran or ended it, and the server, still waiting, silently dropped every NPC talk (no 0x032, not
      even a 0x052 release) for the whole session. Found when Shami and Shemo ignored three talks in a
      row after a DB move with pos_prevzone = 246 (read as leaving the Mog House: event 324). The parser
      now starts it like a 0x032 (the player as the event's entity, so the zone actor's script runs).
      After: "[event] running event 324 of 0x1E (zone 246, entry 11)" then "finished with 0" at zone-in,
      and talking to Shami started event 23 with his lines.
- [x] **Gender choices in dialog print both options.** Shami's line read "Hello there, [sir/madam]."
      for a female Tarutaru; the text should pick by the player's gender. Found 2026-10-09.
      FIXED 2026-10-09, VERIFIED IN GAME: the code is 7F 85 [a/b], the player's gender (7F 90 is the
      actor's). DMsgDecoder.Names gained PlayerFemale, set from the player's race for event, zone and
      combat lines (one Main.FemaleRace for all). Shami now says "Hello there, madam."; the dialog test
      checks both forms.
- [x] **Event lines and menus named the wrong things.** FIXED 2026-10-09, VERIFIED IN GAME (Shami): a
      line's numbers are Work_Zone[2..9] as the script leaves them when it prints, not the server's
      original arguments; Shami's script writes the seal item ids there right before its menu. The menu
      read "Exchange bronze beds. / item#0 / piles of chocobo bedding"; now every EventVm line and menu
      carries that snapshot (Line.Args, Menu.Args) and it reads "Exchange beastmen's seals. / Kindred's
      seals / Kindred's crests / High Kindred's crests / Sacred Kindred's crests", the four he holds none
      of greyed. Also new: 01 09 29 <count> <item>, the zone banks' noun after a printed count ("I have 3
      beastmen's seals of yours", "You obtain 2 beastmen's seals!"), in the dialog test.
- [x] **Events that ask for input.** 2026-10-09: built, NOT yet seen live. VM opcode 0x71 (103 events in
      35 zones): 0x00 asks for text and 0x01 sends it in 0x060 (EntityBridge.EventText), waiting on the
      server's acknowledgement with 0x02; 0x10 asks for a number and 0x11/0x13 keep it in the script's
      work value (no packet). MainEvents takes the answer from the chat box (CaptureNextLine). Live
      candidates: Shami's seal storage in Port Jeuno (number), the Castle Oztroja password (text). `0x05C eventendxzy` is sent
      since 2026-10-09: VM opcode 0x47 (855 events in 128 zones, mostly zone-actor cutscenes and battlefield
      entries 32001-32003) hands its position to MainEvents, which sends EntityBridge.EventUpdateAt.
      Built and offline-swept (six towns 0 faults), NOT yet seen live: needs a zone-actor event that
      moves the player (a battlefield entry is the nearest).
      NUMBER INPUT VERIFIED IN GAME 2026-10-09 (Zzthenenfen, Shami's seal storage in Port Jeuno, with 5
      Beastmen's Seals given on the test character): Retrieve beastmen's seals prompted "Type a number
      (0 to 99).", the typed 2 went in, Shami said "Just to double-check, that's 2. Here you go.", the
      event ended with 766 (the server's encoding of seal type and count) and two seals landed in the
      inventory; a second run with 1 ended with 510 and "Obtained: Beastmen's Seal." The prompt is 0x71
      0x12, which the VM did not handle (it fell through and the event cancelled); it is the number
      window sized by digits (operand 2 = 99 here). Text input (0x00/0x01) is still unseen live, and so is
      0x05C eventendxzy (filed as its own items below).
- [x] **Text input in events (0x71 0x00/0x01), live.** Candidate: the Castle Oztroja password.
      VERIFIED IN GAME 2026-10-10 (Zzthenenfen at Castle Oztroja's final Brass Statue, the one text-input
      event a probe sweep (new VELLICHOR_EVINPUTS=1 on evall) found that is reachable: the town ones are
      unspawned or unscripted). For the run she had GM level 1 and the server's !godmode, both undone
      after (God Mode disabled in game, gmlevel 0, back at her East Sarutabaruta spot; only her usual
      Dedication effect is left). Event 13: menu "Say the vow. [All right. | Not right now.]", picked
      All right, "Say the first word.", the prompt "Type your answer.", "Deggi" typed, the VM sent it in
      0x060, the event finished and the server judged it: "Incorrect."
- [x] **0x05C eventendxzy, live.** Needs a zone-actor event that moves the player (a battlefield entry).
      VERIFIED IN GAME 2026-10-10, after a fix the live test found: Port Windurst's zone event 10003 (the
      "no airship pass" scene, found with the new VELLICHOR_EVXYZ=1 on probe evall; its finish does
      nothing) was started with the server's !cs (Zzthenenfen given GM level 1 for the run, back to 0
      after, and her position re-applied once the session had cleared, because the save at close had
      overwritten the first restore). First try: the VM sent "update to the server: 0 at (229.23, 74.88,
      -2.52)" and the server dropped it, "Invalid GP_CLI_COMMAND_EVENTENDXZY packet: Mode not 1", which
      left the event open until logout (a PacketGuard substate warning followed). EntityBridge.
      EventUpdateAt never wrote Mode (byte 30, must be 1) nor EventNum (byte 24, the zone, as in 0x05B).
      After: the same update was accepted, the reply came, "event 10003 finished with 0", and the server
      log had no warning.
- [x] An event that sends an update now waits for the server's 0x052 mode 1, not for 0x05C. The server
      answers every 0x05B/0x05C with 0x052 mode 1 (0x05b_eventend.cpp) but sends 0x05C only when the
      script calls updateEvent, so an update without new numbers would have left the VM waiting forever;
      and any 0x05C comes before the acknowledgement, so its numbers are in place when the VM wakes.
      Verified live: Home Point #1 update, reply and Travel submenu as before; Tapoh event 478 ends clean.
- [x] **Server repositioning an entity.** 0x05B wpos has 0x065's exact layout (x@4, vertical@8, z@12,
      UniqueNo@16, ActIndex@20, Mode@22, dir@23) and now goes through the same WarpPos handler. The server
      sends it from setPos and from an event that ends by moving you (0x05C eventendxzy), where 0x065
      never arrives, so those moves were lost until the next ordinary update. VERIFIED 2026-10-10 by the
      axis test (VELLICHOR_AXISTEST): "0x05B moves us like 0x065 does". Not yet seen live.
- [x] **Entity resync.** missing. `0x016 charreq` / `0x017 charreq2` (ask the server about an entity
      we don't have valid data for) are never sent, so a missed spawn stays missing.
      2026-10-09: built (MainEntities.cs, EntityBridge.RequestEntity): an entity held for two seconds with no
      name or no model is asked for once per zone with 0x016 ActIndex, at most four a second; the server
      answers with a full spawn update (0x016_charreq.cpp). Seen live in East Sarutabaruta: every entity
      had its data, so nothing was asked (no stray requests). Left: catching a real missed spawn to see it
      fill in. 0x017 (charreq2) is not sent.
      VERIFIED IN GAME 2026-10-10 (Zzthenenfen, Windurst Waters): a new test hook "@forget <name>" wipes
      an entity's name and look the way a lost spawn would. Dabido-Sorobido was forgotten, asked for with
      0x016 two seconds later, and "filled in after the request: 'Dabido-Sorobido'" with its model back
      (the tick now logs each fill-in). Two findings: this server's 0x016 handler only answers for NPCs,
      players and ships, never monsters (GetEntity with TYPE_NPC | TYPE_PC | TYPE_SHIP), so a lost
      monster spawn stays lost until its next update; and an NPC's name was taken from the zone's name
      list only when the entity was first created, so it now fills from the list whenever it is missing.
- [ ] **Entity visibility.** `0x077 entity_vis` not parsed. 2026-10-10: it is the server's
      player:enableEntities({...}), Flags@4 = 1 then up to 32 entity ids, used by a few zone scripts
      (Hu'Xzoi, Western Altepa, the ancestry moogle) to reveal "special hidden entities" to one player.
      It only matters once the client hides those by default, which it does not: it draws every entity it
      is sent. Do both together (hide the flagged ones, then reveal the listed ones).
      2026-10-10, what marks them is still unknown. XiPackets says the list reveals entities "marked
      hidden", but Full Speed Ahead's Raptor's Food (Batallia Downs 17207987-) goes out with status normal
      (byte 0x20 = 0, so HideFlag and SleepFlag clear) and name_vis 112 at 0x2B, which is Flags3 bits
      3_4, 3_5 and 3_6: no collision, no name or HP bar, not on the compass. None of those hides the model.
      UNBLOCKED 2026-11-26: look at such an entity in the retail client in the VM, or decompile the 0x077 handler from
      ~/Code/RE/ffxi-retail/FFXiMain_u.dll.
- [~] UNBLOCKED 2026-11-26: the synthesis kneel on screen is a live run with the camera on the crafter.
      **Status change visuals on entities.** missing. `0x030 effect` ("an entity status change")
      not parsed. 2026-10-09: on this server it is only the synthesis animation (synthutils.cpp, sent to
      everyone in range when a synth starts): UniqueNo@4, ActIndex@8, EffectNum i16@10 (the crystal's
      element effect), Type i8@12 (the result: success, failure, critical), Status i8@13 (the crafter's
      animation), Timer u16@14. Needs the synth crystal effect and the crafting motion to show it.
      2026-10-10: parsed (WorldState.SynthEntity, SynthEffect, SynthSerial; DIALOGTEST "0x030 records the
      synth and a fire crystal" PASS), and Main bursts EffectFx in the crystal's element colour at the
      crafter, ours or anyone's (EffectFx.SynthElement maps 0x10 water to 0x17 dark). NOT seen: needs a
      synth in game. Left: the retail crystal effect itself and
      the crafting motion, both in DATs.
      2026-10-10: the crystal effect itself now plays: AltanaView's Item effect list has the eight crystals
      at ROM/16/56 to 16/63 in exactly the effect numbers' order (water 0x10 ... dark 0x17), so a synth
      plays ROM/16/(56 + n) once at the crafter through the same decode cache as spells, falling back to
      the burst. Seen offline: the fire crystal is a bright star-shaped glint (/tmp/fcry_c.png). NOT seen
      in game (needs a synth). Left: the crafting motion.
      2026-10-10, IN GAME (Zzthenenfen, East Sarutabaruta, Fire Crystal + 4 Beastcoin added for each run,
      Synthesis menu driven by @menu/@pick): the server's 0x030 played ROM/16/58 at her and the log read
      "You synthesized a bronze ingot." The first run showed a grey rectangle around her with the rays: the
      night fog was being added over the additive quads' transparent parts. Effect shaders now carry
      fog_disabled (and EffectFx's additive billboards DisableFog); the second run shows rays and a soft
      glow with no rectangle (/tmp/synth_frames2.png; first run /tmp/synth_frames.png). Two ingots made,
      slots 27 and 29 are now 649. Left: the crafting motion (she idles through status 44).
      2026-10-10, crafting motion: the server sends only status 44 (0x030 Status is the crafter's animation
      byte, synthutils.cpp), so the client picks the clip. ROM/3/60's sy00..sy20 belong to a 58-bone creature,
      not a player (hume is 94 bones). The race's base DAT (27/82 for hume) holds three-phase families; by
      eye "rx" is a crouch with the hands together low, the synthesis pose, and the rest are casting
      motions. Status 44 now plays rx1 (rx10 + rx11) for us and other players. IN GAME (third synth, ingots
      merged to slot 27 x2 to free room): "[clip] player 'rx10' status 44", and she crouches in the frame
      during the synth and stands before and after (/tmp/synth_crouch.png).
      REVERTED the same day: rx is the hit-reaction clip (Combat animations item), so this was the flinch
      held, not a synthesis motion. She idles through status 44 again; the real clip is still unknown.
      2026-10-10, the real clip: the crystal effect names it. ROM/16/58's "frst" scheduler (dumped with the
      scheduler work above) plays op 0x05 'ri0?' on the crafter before its "strt" and "loop" sparkles, and
      the race DATs carry ri00 + ri01, a 15-frame kneel with both hands raised round the crystal (offline
      /tmp/vel-ri0.png, Hume male). Status 44 now plays ri0 once and holds its last frame, for us (Main) and
      for other crafters (EntityRenderer). IN GAME (Zzthenenfen, Fire Crystal + 4 Beastcoin, ingot removed
      afterwards): "[clip] player 'ri00' status 44" and "You synthesized a bronze ingot."; the frame capture
      shows ri00+ri01 from 38.3 s to 54.8 s with the clock held at its end, then idl0.
- [x] **Emote sentences (yours and other players').** DONE 2026-10-10, VERIFIED IN GAME (Zzthenenfen in East
      Sarutabaruta): 0x05A motionmes is parsed and its sentence printed in the emote chat mode. The text
      lives in its own d_msg bank, file 7025, two entries per emote: 2n aimed at someone, 2n+1 alone
      (found with `probe dmsgfind waves`: 16 "waves to [the /].", 17 "waves.", Wave being emote 8). The
      log read "Zzthenenfen waves.", "Zzthenenfen waves to the Savanna Rarab." and "Zzthenenfen weeps in
      sorrow before the Savanna Rarab." Mode 2 (motion only) prints nothing, as retail. Not yet seen from
      another player, but it is the same packet with a different caster.
- [x] **Emote motions.** Nobody plays an emote animation, including us. WorldState.LastEmote has caster,
      target and emote for the renderer. Missing: which clip each emote is. The race skeletons carry
      about twenty two-letter clip families in three variants each (na, yu, gu, si, sh, sk, sf, ri, bb,
      bf, mn, ms, ma, gc, gh, mi, mw, mb, cm), which look like the emote set, but nothing names them; the
      AltanaViewer repo that might have is gone. 2026-10-10: played all nineteen families on the Mithra
      offline (VELLICHOR_HOLDCLIP). They are short, 8 to 31 frames, and the stills read as near-idle or
      battle poses; the names fit battle sets better than emotes (yu yumi = bow, na nage = throw, ma/mi/mw
      magic, si sit). So the emote motions most likely live in separate per-race DATs the skeleton does
      not include. Next: find those DATs (a motion DAT whose clip count is about 2 x 40 emotes per race).
      2026-10-09 leads, not yet a mapping: the race skeletons (ROM/27/82 for Hume male, 130 clips) carry
      locomotion, magic (mb, mi, mw), sitting and similar, but no set that looks like the emote list. A
      scan of every DAT's 0x2b clip names (/tmp/scan/clipscan.py, 16,526 files with clips) finds a
      base-36 family "pc0..pcz, pd0..pdz, pe*, pf0..pft", each id a 0/1 lower/upper pair, about a
      hundred ids in all (close to the emote count), in ROM/72-74, 189-190, 293-295 and 339-340. Each id
      is in 21 files, not 8, so the split is not simply per race (perhaps race x weapon class). Next:
      render one (pc80 + pc81 against a Hume male skeleton) to see whether it is Wave (emote 8).
      Tried: the offline PC viewer takes VELLICHOR_PC_CLIPDAT="ROM/189/63.DAT;..." to merge motion DATs.
      pc80/pc81 from ROM/189/63 tore a Hume male apart (wrong skeleton), from ROM/189/43 folded him over
      (unclear). Needs the file-to-race map for this family (the cosmosa file table item would give it)
      or a retail reference pose before going further.
      Also: cosmosa's working notes (kaimemo.html) say 0x2B motions are never played alone but called
      from 0x07 scheduler chunks, which also time sounds and effects. The files holding the pc family
      carry schedulers named at00, atp0/atp1, ec00/ec01, which reads as attack variants rather than
      emotes, and the Hume male skeleton's schedulers (sit0-2, cast, damg, dead, shbk...) have no emote
      names either. So the emote motion is probably reached through a scheduler in a file not yet found.
      FOUND AND DONE 2026-10-10, VERIFIED (offline close-up, and played live): galkareeve/ffxi's
      TDWCharacter.h lists per race "Motion2: Emotion Motion", 192 files from a base id (Hume male 10056,
      Hume female 13232, Elvaan 16408 / 19584, Tarutaru 22760 / 22984, Mithra 26160, Galka 29336), in three
      64-file variants. The first 16 hold the emote motions, each a 0/1 lower/upper pair with schedulers
      em00..em07: bow, poi, lau, wee (cry), sl1-3 (salute), kne, den (no), nod, wav, wel, gla, clp, che,
      pok, sta, sur, cmf, sig, why, blu, ang, ups, pan, thk, gut, fum, def, dig (the rider's chocobo dig),
      mow, tos, dc0-3 (dances), bel, plus job emotes (jb*) and chair poses (ce0-6). EntityModelCache now
      merges those 16 files into every PC model; GameData.EmoteClip maps 33 server emote ids to a family
      (the rest have no motion identified yet and print only their sentence); a new EmoteSerial on 0x05A
      makes others' emotes play through EntityRenderer.PlayAction and ours through PlayerAction, which now
      plays both halves of a pair (as does VELLICHOR_HOLDCLIP). In game: /wave, /bow and /cheer logged
      "playing 'wav' (clip 'wav0')", 'bow0', 'che0'. Offline close-up (Mithra): idle, wave with the hand
      raised, bow leaning in, cheer with both arms up (/tmp/hccmp.png). Left: ids not mapped (goodbye, joy,
      praise, smile, slap, amazed, muted, doze, sulk, psych, huh, shocked, hurray), the stance variants
      (offsets 64+), salute by nation, and job emotes. Our chocobo dig now plays the rider's dig motion.
      2026-10-10, job emotes: the emote load now covers the first 32 files, which hold jb1 jb2 jb4 jb6 jb8
      jba jbb jbd jbh (job id in base 36), mapped through GameData.EmoteClipFor from emote 74 and the job in
      the reply's Param (offset 18, now parsed), and retail's /jobemote <job> is a command. BUT the deployed
      server answers "/jobemote war" (74, param 0x1E, upstream's encoding) with emote 73 and param 0xFFFF:
      "Zzthenenfen rings her bell." and the bell motion. Upstream's 0x05D handler would echo 74; the
      running build evidently differs and its source is not readable from here (Jason's deployment).
- [x] Pronouns in game sentences. FIXED 2026-10-10, VERIFIED IN GAME: "Zzthenenfen shakes her head." and
      "Zzthenenfen can't help herself and staggers." The code is 7F 90 followed directly by the group (no
      slot byte, unlike the article and plural codes), and the decoder did not know it, so it printed the
      raw "[his/her]". It now picks by the actor's race: female for Hume, Elvaan and Tarutaru females
      (2, 4, 6) and Mithra (7). Any line using the code benefits, not only emotes.
- [~] UNBLOCKED 2026-11-26: the chest opening on screen is a live run with the camera on the chest.
      **Scripted animations in events and spells.** missing. `0x038 schedulor`, `0x039 mapschedulor`
      and `0x03A magicschedulor` not parsed; cutscenes and some spell effects depend on them.
      2026-10-09: 0x038 is parsed (caster@4, target@8, FourCC scheduler name@12): each entity's last
      scheduler is recorded (WorldState.EntityScheduler), and "kesu" hides the entity until "deru" shows
      it again (the server's STATUS_DISAPPEAR / STATUS_VISIBLE, its most used pair, for mobs and NPCs that
      appear and vanish). VELLICHOR_DIALOGTEST covers it (112 PASS). Left: playing the other schedulers
      (doors smin/kmin, crate open, attack and cast names) through the 0x07 scheduler chunks, and 0x039
      and 0x03A.
      2026-10-10: 0x039 and 0x03A are parsed. 0x039 has one sender in the server, SendEntityVisualPacket
      (the Dangruf Wadi geysers), and records its FourCC in EntityScheduler like 0x038; 0x03A (caster,
      target, fileNum, type) comes from scripts calling entity:independentAnimation(target, animId, mode)
      and is only logged until there is an effect player for its file numbers. DIALOGTEST
      116 PASS with a 0x039 check. Left: playing schedulers at all, which is one job for all three.
      2026-10-10: schedulers play. Every 0x038 and 0x039 run is queued (WorldState.SchedulerRuns), and
      EntityRenderer.RunSchedulers looks the name up as a 0x07 chunk in the entity's own DAT
      (EntityModelCache.Effects, EffectDecoder.Scheduled, op 0x03 sub-schedulers expanded), plays its
      generators once at the entity and its motions in order, each holding until the next. The server's
      most used name is a treasure chest's "open" (16 call sites): ROM/8/113 plays op0 (the lid lifting),
      op1 (the open pose, 5.4 s in) and the sparkles of "ef00" from frame 69. DIALOGTEST checks it (all
      PASS). LIVE (Zzthenenfen, Oldton Movalpolos chest 16822532 via a GM !exec entityAnimationPacket):
      "[sched] 'open' on Treasure Chest: 6 generator run(s), motions op0@0s,op1@5.42s", and the frame
      capture shows idl0, op00, op10 held. The first capture showed the lid snapping back to idl0 for 1.4 s
      between the two motions: a hold sized to the gap counts real ticks while the timers count smoothed
      frame deltas, so each motion now holds until the next replaces it. The open pose was checked in the
      model viewer (VELLICHOR_MODELANIM=2260 VELLICHOR_ANIM=op10). The sparkles were not seen on screen: the
      camera never framed the chest in the live shots. Names that live outside the entity's DAT (a PC's cast
      schedulers "cabk" and friends, which 0x028 already covers) still play nothing.
      2026-10-10: 0x03A plays. RunMagicSchedulers maps its type to the action tables (0 spell, 2 ability,
      6 weapon skill, 9 monster skill; type 0's file number is the spell id, as scripts pass
      xi.magic.spell.WARP) and plays the effect at the target through ActionEffect. DIALOGTEST checks the
      queue and Warp's DAT. LIVE (Zzthenenfen, East Sarutabaruta, GM !exec
      player:independentAnimation(player, 261, 0)): "[sched] magic type 0 file 261 on 0x1E" and Warp's
      purple glow at her feet on screen. Left: type 4, the event animations (hearts, 250 to 252), whose
      file numbers map to no table we have ("[sched] magic type 4 file 251: nothing to play").
      UNBLOCKED 2026-11-26: type 4's number-to-file table is the client's own; decompile it from
      ~/Code/RE/ffxi-retail/FFXiMain_u.dll. The server
      passes bare numbers (independentAnimation(player, 251, 4) in a few quest scripts) and no data file here
      maps them.

### 2. Main Menu, page 1 (retail order)

- [x] **Status > Profile** (nation, rank, race, Home Point, title, Mastery Rank, Monstrosity). DONE
      2026-10-09, VERIFIED IN GAME (Zzthenenfen): Windurst, rank 1 (rank points 0), Tarutaru (female), Home
      Point Mhaura, title Knight in Training, attack 135 and defense 103, matching chars (nation 2,
      home_zone 249), char_stats (title 69) and char_profile. It was not really built before: only the
      nation was parsed. 0x061 now also yields title, rank, rank points, attack, defense, stat bonuses,
      item level and mastery (job and master level). Title names: data/title-names.json, generated by
      tools/windower-res.py, which replaced the battle-modes generator (one tool for Windower resource
      columns). Not shown: Monstrosity (no packet read for it yet).
- [x] **Status > Job Levels.** VERIFIED IN GAME 2026-10-09 (Zzthenenfen): WAR 32, MNK to PLD 1, the rest
      "-", matching char_jobs.
- [~] AWAITING Jason. **Status > Master Levels.** 2026-10-09: Status > Master Levels lists every job. 0x01B's
      tail is parsed (mastery_rank@0x66, one master level per job id @0x6C), but this server fills only
      the rank (the A.M.A.N. mastery rank) and leaves the per-job table zero (0x01b_job_info.cpp), so the
      current job's level falls back to 0x061's mastery_info. Seen live: "A.M.A.N. mastery rank: 1 | WAR:
      - | MNK: - ..." on Zzthenenfen, who has no master levels. Left: a character with master levels.
      2026-10-11: tried with char_stats.master_level set to 5 on Zzthenenfen (back to 0 after): the page still read
      "WAR: -". BLOCKED on the server (Jason): its 0x061 builder never fills mastery_info (job_no@100, job_lv@101;
      LandSandBoat 0x061_clistatus.cpp ends at the unity fields) and 0x01B leaves the per-job table zero, so no
      packet carries a master level whatever the database holds.
- [x] **Status > Combat Skills.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen, WAR32): Hand-to-Hand 7,
      Great Axe 80, matching char_skills (75 and 800, tenths). Levels from 0x062, names from the one table
      XiHeadless.Game.Skills (which Windower's res.skills and the skill-up log now read too); a skill the
      job cannot use (level 0, cap bit) shows "-".
- [x] **Status > Magic Skills.** DONE 2026-10-09, seen in game on Zutu (WHM): Divine, Healing, Enhancing
      and Enfeebling at 0 and the rest "-", which is what char_skills holds (no magic rows). A non-zero
      magic level has not been seen; no test character has one.
- [x] **Status > Craft Skills.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen): Smithing 1, Amateur
      (char_skills 17, i.e. 1.7), others 0. Craft values are level << 5 | rank; the rank names run
      Amateur to Legend.
- [x] Menus drew stale or wrong rows. FIXED 2026-10-09: MenuPanel never cleared its label list, so a
      rebuilt menu showed the previous rows' text; and pages populated once, so a page opened before the
      server's data arrived stayed empty. Labels now go with their buttons, a same-shape refresh updates
      rows in place and keeps the cursor, and display-only pages opt in to a once-a-second refresh
      (LiveRefresh). Seen in game: the skills page filled in when 0x062 arrived.
- [x] **Status > Currencies.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen): opening the window now sends
      0x10F and 0x115 (bare headers, as retail does on open); the server answered with 0x113 (252B) and
      0x118 (160B), and the page, refreshing as they land, showed "Conquest Points Windurst 1,234" after
      windurst_cp was set to 1234 for the test.
- [x] **Status > Currencies 2.** 0x115 is sent with 0x10F and its 0x118 reply arrives and is parsed into the
      same page (see Currencies, verified in game 2026-10-09).
- [~] AWAITING Jason. **Status > Unity** (info, chat toggle, ranking, lists). 2026-10-09: Status > Unity shows our
      unity, its rank and our accolades (0x061 unity_info@88), a Unity chat toggle (0x118), and the
      standings of all eleven unities this week and last (0x116, answered with 0x063 type 7: members and
      points per leader from @20). VERIFIED IN GAME for the standings: "10. Yoran-Oran: 0 points, 1
      members | 11. Sylvie: 0 points, 1 members", which is the server's unity_system table exactly.
      Zzthenenfen is in no unity, so the info rows and the chat toggle are not yet seen with data; 0x117
      (unity quest) is still not sent.
- [x] **Status > Play Time** (`/playtime`). DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen): "Total play
      time: 5 days, 21 hours, 7 minutes." from 0x00A PlayTime@0xA0 (508,050s; chars.playtime held 508,030
      a few minutes earlier) plus the time since zone-in. The wording is ours: retail's line was not found
      in the system message table.
- [x] **Status > Merit Points** including the EXP / Limit Points mode switch. 2026-10-09, seen in game on
      Zzthenenfen (level 32): merit points 0/0, limit points 0/10000, mode experience, and no merit list,
      which is the server's real state (it sends merits from level 75). The empty-state text told the
      player to "open the merit screen in game"; fixed. Left: a level 75+ character to see real merits and
      to exercise the mode switch (the client restricts it below 75).
      2026-10-09: Zzthenenfen raised to WAR 99 in the database for one run (reverted after): the merit
      categories list (Attributes, Blm 1, ...). The mode switch was sent and stored (char_exp.mode 1) but
      read back as experience, because the server only reports the mode when the character can use it
      (level 75 and the Limit Breaker key item). The row is now greyed with that reason when bit 13
      (canUseMeritMode) is clear; verified live. Left: a character with Limit Breaker to see the switch
      flip. Job points read "locked on this character", which is the server's state (not unlocked).
      2026-10-10, mode switch VERIFIED IN GAME: Zenku raised to MNK 99 and given Limit Breaker (key item
      606) with the server's own !changejob and !addkeyitem (GM level 1 for the run; all of it on the
      restore list). The row came up enabled ("Mode: experience (Enter for limit points)"); picking it
      stored char_exp.mode 1, but the page kept the old text, because it redrew before the server's reply.
      MeritsMenu now refreshes live: the next login read "Mode: limit points (Enter for experience)", and
      picking it flipped the row to "Mode: experience" within the session (and put mode back to 0).
- [x] Em dashes in visible UI text (menus, HUD, the logout overlay, the zone report) replaced, 2026-10-09.
- [x] **Status > Job Points.** built, unverified.
      VERIFIED 2026-10-09: in game (Zzthenenfen, WAR32) Main menu > Job points requests the pools and the
      page reads "(job points are locked on this character)", the server's state below 99. Offline
      (VELLICHOR_MENU=jobpoints) the unlocked page lists each job's points and spent total (WAR 340 JP 1200
      spent, PLD 60 JP 100 spent; /tmp/jpo.png). A 99 with job points would show the live unlocked page.
- [ ] **Status > Alter Ego Points.** missing.
      2026-10-10: built. 0x08E (sent at login from 0x00C gameok) is parsed: Points u16@4, Upgrades
      u8[32]@8, Costs u16[32]@40, categories 8 HP to 18 magic skills (enums/alter_ego_points.h). Status >
      Alter Ego Points lists the points and each category's level and next cost. DIALOGTEST "0x08E reads
      Alter Ego Points 37 and STR level 20, next 3" PASS. Upgrading (0x0C1) is not offered: the server's
      handler is a stub that re-sends 0x08E with every level and cost zero.
      Live 2026-10-10 (Zenku, XI_DEBUG): the page opens and reads "(no Alter Ego Points data from the
      server yet)", because the deployed server never sends 0x08E (no [aep] line in the whole session;
      upstream gameok sends it, and our generated opcode table, taken from the same server, lacks it too).
      BLOCKED ON JASON: seeing real numbers needs the server updated past the commit that added 0x08E.
- [~] AWAITING Jason. **Equipment** (Ctrl+E), including PUP's Master and Automaton pages. 2026-10-09, VERIFIED IN GAME for
      the main page and equipping (Zzthenenfen): `/equip main "Butterfly Axe"`, head and body all landed
      (char_equip main = slot 3, head = 4, body = 6) and the page, opened before them, refreshed to show
      every slot exactly as the server holds it. Added retail's /equip <slot> "<item>" (slot words main to
      back, ear1/lear, ring2/rring...), searching inventory and wardrobes. Gear sets VERIFIED IN GAME too:
      set 1 saved with 6 pieces, the axe taken off, /equipset 1 put it back (char_equip main = slot 3).
      Two fixes on the way: saving before the server had sent the equipment wrote an empty set (it now
      refuses until items are in), and a test that ran /equipset 4s after an unequip saw stale state
      because the server's packets were lagging that night; with a longer gap it works. Left: PUP's Master
      and Automaton pages do not exist.
      2026-10-09: the Automaton page exists (Equipment > "Automaton..." when PUP is main or support job;
      the existing page is the Master page). 0x044 EXTENDED_JOB is parsed: PUP's head, frame, twelve
      attachments, name, HP/MP, skills and stats (items 0x2000 + head/frame id, 0x2100 + attachment id),
      and BLU's twenty set spells. VERIFIED IN GAME with Zzthenenfen made PUP 10 for one run (reverted):
      "Head: Harlequin Head | Frame: Harlequin Frame | Attachment 1..12: (none)". Changing parts: Enter on
      the head or frame lists the owned ones (0x044's unlock bits), on an empty attachment slot the owned
      attachments not yet attached, on an attachment removes it, all through 0x102
      (EntityBridge.SetAutomatonPart). VERIFIED IN GAME with Valoredge head/frame and three attachments
      unlocked for the run (reverted): head swapped to Valoredge Head, Strobe attached to slot 1, then
      removed, each read back from the server.
- [x] Items > Sort: the bridge drops a repeat sort of the same bag within two seconds, because the server
      force-logs-out a client that sorts one container twice in a second (0x03a_item_stack.cpp,
      "lightluggage"). A live sort (VELLICHOR_SORTBAG=0) went out and the session stayed up. The merge
      itself VERIFIED IN GAME 2026-10-09: Sort on the Mog Case turned 80 single Beastmen's Seals into one
      stack of 80 (char_inventory location 7: 80 rows to 1).
- [x] **Magic** (Ctrl+M): White, Black, Songs, Ninjutsu, Summoning, Blue, Geomancy, Trust. DONE
      2026-10-09, VERIFIED IN GAME (Zutu, WHM): the menu was one flat list; it now opens on retail's
      categories, each shown once a spell in it is known ("White Magic (3)", "Black Magic (1)"), and a
      category lists its spells (Banish, Cure, Dia). Groups come from data/spell-groups.json, generated by
      tools/spell-groups.py from the server's spell_list. Zutu had no spells, so four were added to
      char_spells for the test (Cure 1, Dia 23, Banish 28, Stone 159).
- [x] Typed and macro actions parse retail's form. `/ma "Cure" <me>` was searched as `Cure" <me` and did
      nothing; /ma, /ja, /ws and /item now split the quoted name from the target token, and <me> aims at
      yourself. VERIFIED IN GAME: Zutu cast Cure on herself ("Zutu casts Cure. Zutu recovers 0 HP.").
- [x] "Starts casting" lines named no spell. A begin action (categories 7, 8, 9) carries a begin code in
      cmd_arg and the spell, ability or item in the result's param. FIXED 2026-10-09, VERIFIED IN GAME:
      "Zutu starts casting Cure on Zutu."
- [~] AWAITING Jason. **Magic > Blue Magic > Set Spells.** 2026-10-09: the Magic page shows "Set Spells
      (n/20)" for a BLU main or support job, opening the twenty slots by name from 0x044 (spell id = 512 +
      slot value). VERIFIED IN GAME with Zzthenenfen made BLU 10 for one run (reverted): "Set Spells
      (2/20)", then "1. Pollen | 2. Foot Kick | 3. (empty) ...". The server clears set spells above the
      job level on login (Venom Shell and Maelstrom at BLU 10 came back empty). Setting and removing:
      Enter on an empty slot lists the known blue magic not yet set, Enter on a set spell removes it, both
      through 0x102 (EntityBridge.SetBluSpell). VERIFIED IN GAME: Foot Kick set in slot 2 ("1. Pollen | 2.
      Foot Kick"), then Pollen removed ("1. (empty) | 2. Foot Kick"), each read back from the server's
      0x044. Left: the spell-point totals.
      2026-10-11, point totals DONE, VERIFIED IN GAME: data/blue-spell-points.json (new tools/blue-spell-points.py,
      160 costs from the server's blue_spell_list.sql) and the server's pool formula (blueutils
      GetTotalBlueMagicPoints: 10 plus 5 every ten levels to 55, Assimilation merit from 75, the job-point bonus
      from 99). The page title reads "Set Spells (2/20, points 3/10)" on Zzthenenfen made BLU 10 for the run with
      Pollen (1) and Foot Kick (2) set (/tmp/blu.png), and the picker lists "Sprout Smack   2 pt", greyed when it
      would not fit. Restored after: WAR32/MNK1, blu 0, the three spells and the set removed, HP 459.
- [x] **Magic > Trust** list. DONE 2026-10-09, VERIFIED IN GAME (Zutu, Tahrongi Canyon): Trust is one of the
      Magic categories (group 8); with Shantotto (896) known it shows "Trust (1)", and `/ma "Shantotto"
      <me>` summoned her: drawn from model 3000 (ROM/309/20, the trust range found today) and listed in
      the party window as "Shantotto BLM1". Shantotto was added to Zutu's char_spells for the test.
- [~] AWAITING Jason. **Items > Sort Auto / Sort Manual.** "Sort / merge stacks" exists (0x03A, rate-limited); the
      auto/manual choice retail offers does not. 2026-10-09: VERIFIED IN GAME. The inventory page
      has "Sort: Auto / Manual" (the existing misc.auto_sort_inventory setting, now wired); with Auto on,
      three seconds after an item lands in an empty inventory slot (WorldState.ItemArrivals, counted
      after the initial listing) the inventory is sorted once. Proof: with VELLICHOR_SETTINGS turning it on
      for one run, buying Distilled Water from Wije Tiren (gil 5,178 to 5,164, the flask in slot 24) was
      followed by "[item] sort bag c0", and nothing sorted at login. Two fixes on the way: 0x01D only
      marks the inventory loaded when its State@4 is 1, and auto-sort ignores the first 15 s after a
      zone-in, because the server opens the burst with "all loaded" before listing anything and then
      lists the inventory several times over.
- [x] **Items > Recycle Bin** (`/recycle`, last 10 discards). DONE 2026-10-09, VERIFIED IN GAME
      (Zzthenenfen): the bin is container 17, one past the end of our container-name table, so it had no
      name and no way in. /recycle opens it. Dropping a Bronze Ingot put it in the bin (char_inventory
      location 17) and the page read "Recycle Bin (1/11)" with the ingot listed; "Move to another bag ->
      Inventory" took it back in the same session. The server empties the bin at login
      (charutils::EmptyRecycleBin), so anything left in it at logout is gone, which is retail behaviour.
- [x] **Synthesis > Crystal Synthesis.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen, Smithing 1), driven
      through the Synthesis menu itself: Fire Crystal, four Beastcoins from one stack, Combine. The server
      made a Bronze Ingot (recipe 10001; char_inventory slot 20 = 649, crystal and coins gone), the skill-up
      line read "Zzthenenfen's smithing skill rises 0.1 points.", and the chat log now prints "You
      synthesized Bronze Ingot." Three fixes on the way:
      - The material list marked a stack "(added)" after one use, so a recipe that takes four of one item
        from a single stack could not be entered. A stack stays available until all of it is in.
      - Retail prints the outcome itself from 0x06F, and we printed nothing. Success is system message
        160 + quality grade, with the item named by 01 05 04 <item slot> <count slot>.
      - Every d_msg entry was read four bytes short of its end. Entries that end in the 7F 31 00 07
        terminator hid it; the rest lost their last characters ("You buy ... from the guil", "... was
        los"). Text now reads to the true end and drops 7F 31; the DMSGTEST and DIALOGTEST checks pass.
      Materials were added to char_inventory for the three test runs (Fire Crystal 4096, Beastcoin 656 x4);
      the ingots they made are in slots 20, 22 and 24.
- [x] "Obtained key item: ." prints without the key item's name. Seen 2026-10-10 in game (Zenku in
      Meriphataud, !addkeyitem 606 Limit Breaker): the server's own reply named it, our zone-bank line left
      the reference empty. The key item reference in d_msg text is not resolving.
      FIXED 2026-10-10: the bank line is "Obtained key item: " 7F 80 01 01 05 33 82 ..., a typed reference
      of type 0x33, which TypedName did not map; it now names the key item from keyitem_names.json.
      DMSGTEST pins "Obtained key item: Limit Breaker." VERIFIED IN GAME: !delkeyitem 606 then !addkeyitem
      606 logged "Lost key item: Limit Breaker." and "Obtained key item: Limit Breaker."
- [~] Typed references the banks use that print nothing yet. Found 2026-10-10 with `probe dmsgtypes` over
      Meriphataud, Windurst Waters, the system and combat tables and Western Adoulin. Mapped now in
      TypedName: 0x35 and 0x36 (key item plural and article forms, printed as its name), 0x03 (the count in
      front of a 01 09 29 noun; DMSGTEST "You obtain 2 beastmen's seals!" from Meriphataud 6419), 0x12 (a
      title, "The title you need is ..."), 0x37 and 0x38 (zones: the linkshell concierge areas and a
      "Teleport where?" list). 0x12, 0x37 and 0x38 are read from context only, not checked against a
      line whose answer is known. Still unmapped: 0x17 and 0x18 (weather, "will be <x> with occasional
      <y>"; no weather name table yet), 0x20 and 0x30 (menu rows and "The <x> jumps in your hands").
      2026-10-10: 0x17 and 0x18 now print the server's weather enum names, lowercase ("rain", "thunder");
      DMSGTEST checks Meriphataud's forecast line names its weather. Retail's exact words there are not
      confirmed. 0x30 prints an item's log name (the fishing catch, the voucher menu rows), also read from
      context. Left: 0x20.
      2026-10-10, 0x20 DONE: it is the one typed reference that names its item inline instead of by slot.
      Its three bytes after the 0x82 are 7-bit groups, low first; in Windurst Waters' Deeds of Heroism menus
      (16962, 16982..16991; the same menu in Western Adoulin) they decode to 8711 Copper Voucher, 10193
      Cipher: Monberaux, 19246 Moggiebag, 28469 Endorsement Ring and 1553 Themis Orb, which are that
      menu's rewards. DMsgDecoder reads it; TypedName prints the display name. DMSGTEST "Receive a Cipher:
      Monberaux." PASS. Every typed reference seen is now mapped. AWAITING the menu seen in game.
- [x] "Zenku defeats the Hill Lizard.1": the defeat line ends in a stray "1". Seen 2026-10-10 in game
      (Zenku, Meriphataud). NOT A DISPLAY BUG: battle lines end with 0x7F 0x31 on purpose (the game's own
      end marker, skipped by the chat window), and only the [live] diagnostic readout prints it raw. The
      log on screen ended "...for 18 points of damage." with nothing after (/tmp/log2live.png); message
      7027 #6 itself ends at its full stop.
- [x] "Zutu cannot cast ." prints without the spell's name. Seen 2026-10-10 in game (Zutu casting Protect,
      spell 43, on her trust).
      FIXED 2026-10-10: message 47 is "cannot cast " then 0x10 0x00, the action named in slot 0, and the log
      chose that name's table by the line's 0x028 category, which a 0x029 line does not have. New
      tools/battle-message-refs.py reads LandSandBoat's xi.msg.basic comments ("<caster> cannot cast
      <spell>.") into data/battle-message-refs.json (108 messages: spell, item, ability or weapon skill),
      and CombatNames falls back on it. DMSGTEST pins 47 as a spell. VERIFIED IN GAME: "Zutu cannot cast
      Protect."
- [ ] Synthesis failure and the 01 09 code. A failed synth (0x06F result 1) should print the lost items
      (system message 164, "<item> was lost.") and retail's failure line, which has not been found in the
      system table yet. The 01 09 group that follows item names in these lines prints nothing in ours;
      what retail shows there is not known.
      2026-10-09: the lost items print. 0x06F's BreakNo u16[8]@10 each become system message 164, and a
      system or zone line that opens with an item's article is capitalised ("A bronze ingot was lost.");
      VELLICHOR_DIALOGTEST covers it (110 PASS). The 01 09 group is the item-with-count reference,
      handled since 2026-10-10. Left: a failure line. No "failed" text exists in any global bank
      (7020-7100), so retail may print only the lost items; needs a retail capture to settle.
      UNBLOCKED 2026-11-26: synth on a test account in the retail client in the VM until one fails and screenshot the log.
      2026-10-10, the visual half: 0x030's Type is the result (synthutils.cpp RESULT_SUCCESS 0, RESULT_FAIL 1,
      RESULT_HQ 2), and every crystal DAT (ROM/16/56..63) carries three ending schedulers, ednn, edmm and edxx,
      after its "strt" and "loop" ("main" names an 'ed x' slot, filled at run time). edmm alone starts a 'cri1'
      generator. Which ending is which result is not settled (x for a failed cross, m for HQ is a guess);
      one look at each result in retail settles it, then the synth effect can play strt, loop and the
      ending through EffectDecoder.Scheduled instead of every generator at once.
- [x] Item articles and plurals in system lines. FIXED 2026-10-10, VERIFIED against the real message bank
      (VELLICHOR_DMSGTEST): "You synthesized a bronze ingot." and "You synthesized 3 bronze ingots." Ours
      said "You synthesized Bronze Ingot." The visible item comes from the 01 09 group, a reference with
      two arguments (01 09 <type> 82 <item slot> .. .. 82 <count slot> .. ..); type 0x2A is an item with
      its count and reads from the item DATs' log names. The 01 05 04 reference in front of it, which we
      had been printing as the display name, prints nothing in English (all twenty uses in the system bank
      are followed by the 01 09 group), so it is now empty. Not yet seen in a live session.
- [x] **Synthesis > Recipes** (the guild recipe book). DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen,
      Smithing 1): 0x058 asks and 0x031 answers, neither of which the client used. The Recipes page lists
      the crafts you have any skill in, then the recipes at your rank, then one recipe's materials. In game
      Smithing showed exactly one recipe, Bronze Ingot, and opening it read "Makes: Bronze Ingot /
      Beastcoin x4". That is what the server's own query returns for a Smithing-1 character (synth_recipes
      row 10001). The first attempt was refused with "Bad packet size 058": the request is the header plus
      eight u16 fields, 20 bytes, and nothing else is accepted.
- [x] **Synthesis > History** (last 10) **and Favorites.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen):
      "History and favourites..." in the Synthesis menu. Every finished synthesis is recorded from the
      0x06F result, and a recipe can be saved from its page in the recipe book. After making a Bronze
      Ingot the page read "Bronze Ingot made", and it was still there after a relog; saving the recipe put
      "Bronze Ingot" under favourites, which reopens it. Both lists live in user://synthlog.cfg
      (Vellichor.Controls.SynthLog); the server keeps neither. A favourite stores the craft, rank and
      position the server identifies a recipe by, so one saved at a low rank will point elsewhere once the
      craft level moves it out of that rank's list.
- [x] A failed @pick in a live test only said "no row", which told me nothing when a page was still waiting
      on a packet. It now prints every row the menu is showing, disabled ones marked. That is how the
      Recipes page turned out to be fine and the skills packet simply late.
- [x] **Abilities > Job Traits** list. DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen, WAR32/MNK1): "Job
      Traits..." at the foot of the Abilities page lists what the 0x0AC trait bitmap holds, named from
      data/trait-names.json (tools/windower-res.py on Windower's job_traits): Attack Bonus, Defense Bonus,
      Double Attack, Martial Arts, Max HP Boost, Resist Virus. That is exactly the server's traits table for
      WAR up to 32 and MNK 1. The three copies of the Windower-table loader in GameData are one now.
- [x] **Abilities > Job Abilities** (Ctrl+J), **Weapon Skills** (Ctrl+W), **Ranged Attack**,
      **Mount.** 2026-10-09, VERIFIED IN GAME (Zzthenenfen, WAR32/MNK1 with a Butterfly Axe): Job
      Abilities lists Berserk, Defender, Mighty Strikes and Provoke; Weapon Skills lists Shield Break, Iron
      Tempest and Sturmwind (Great Axe at skill 80) with the TP gate; `/ja "Berserk" <me>` worked and logged
      "Zzthenenfen uses Berserk." Both pages now refresh as 0x0AC lands. Ranged Attack VERIFIED IN GAME
      2026-10-09 with the Boomerang Zzthenenfen has in the ranged slot: "Zzthenenfen's ranged attack scores
      a critical hit! The Savanna Rarab takes 113 points of damage." The first try drew "Unable to see": the
      server's ranged state needs the shooter facing the target (range_state.cpp), so /ra now turns you to
      it the way retail does. Added retail's /target (/ta) <name> for the nearest entity of that name.
      Mount VERIFIED IN GAME 2026-10-09: with the Chocobo Companion key item (3072) granted to Zzthenenfen
      for the test (chars.keyitems byte 768 = 0x01; clear it to undo), the Mounts page lists "Chocobo"
      from 0x0AE, `/mount chocobo` (new, the same verb as the page) put Mounted in the effects line and in
      char_effects (252), and `/dismount` took it off again (char_effects back to Dedication only). The
      Mounts page now refreshes as 0x0AE lands.
- [~] Death animation plays several times. Reported by Jason 2026-10-09. Cause: the renderer set the death
      clip with loop: true, so a corpse replayed its own death forever. It now plays once and holds the last
      frame, and a hit on something already at 0 HP no longer restarts the flinch. Checked in game the same
      day: after "Zzthenenfen defeats the Savanna Rarab", frames at t+2s and t+4s are pixel-identical with
      the body lying still, and by t+27s the server had despawned it. AWAITING JASON'S OWN LOOK. The second
      half of his report (the mob drawn alive again) did not reproduce here; it may have been the server
      respawning the Rarab, which is its normal behaviour.
- [ ] Herald portrait of charid 115 draws only a pair of legs: no body, head or arms. Seen 2026-12-15 in the full
      portrait sweep after the weapon fix; not investigated yet. Next: read its look from the server DB and render it
      with VELLICHOR_PC to see which parts resolve.
- [~] Weapons are held wrong. Reported by Jason 2026-10-09: Zzthenenfen's axe crossed the body like a staff.
      Cause: only Mithra had sheath mounts, so every other race bound the weapon rigidly to the palm bone
      with no orientation at all. Fixed for every race at once rather than by tuning eight skeletons:
      a forced part can now take its offset as a pose in the CHARACTER's model space instead of the anchor
      bone's local frame (ModelDecoder, threaded through CharacterModel and the resolver), so one table
      serves all of them. The axes were read off the baked geometry rather than guessed at from renders
      (VELLICHOR_PARTBOUNDS prints each part's extent): +X forward, +Y down, +Z the character's left, every
      weapon's origin at its grip with the blade along -Z. The table is one pose per weapon kind, scaled by
      each race's measured height (Taru 1.01 to Galka 2.31): one-handers hang blade-down at the left hip
      angled back, two-handers lie across the back with the head over the shoulder. Checked by render on
      Tarutaru, Elvaan, Galka, Hume and Mithra, and IN GAME on Zzthenenfen, whose Butterfly Axe now rides
      across her back. AWAITING JASON'S OWN LOOK.
      2026-12-15: drawn weapons were still wrong (Jason: katana "upside down and through the wrist", sword "off to
      the side"). The per-race HandBones table was picked by eye and named joints a few links up the arm, on the
      wrong side for most races (Mithra 58/73 against real sockets 78/63). The hand now comes from the skeleton's
      joint-reference table, ref 127 right and 126 left (ModelDecoder.Skeleton.JointRefs,
      ModelResolver.HandSockets). Offline renders: Mithra katanas in both fists, Taru sword upright in the right
      fist, Hume sword in the right fist with the guard at the hand. Left: Jason's look at a Herald portrait and in game.
      2026-12-15 (second pass, after Jason: katana still upside down, spears at the feet): checked against retail
      YouTube footage (a Mithra dragoon fighting Maat, a Hume ninja solo). Two causes. (1) A dual-wielder loaded the
      one-weapon stance; the dual-wield packs (GordianXI table, Mithra ROM/115/73.. main, 115/61.. off) now load when
      both hands hold dual-wieldable types, and the Mithra ninja stance changes to the retail ready pose. (2) Some
      stances hold the main weapon in the LEFT hand: the Mithra polearm stance carries the spear's mount (Info byte 6)
      onto her left fist. ModelResolver.DrawnMainHand poses the stance and picks the socket the mount sits on; the
      spear now lies level at the waist with the left hand leading, as in the footage, instead of point-down.
- [~] Melee reach. Reported by Jason 2026-10-09: he had to walk the character in by hand because the server
      kept answering "out of range". Cause: two copies of the stop distance. The auto-approach already knew
      the server's melee check is tighter than 3.5 yalms and used 2.2; /follow still stopped at 3.5, so
      following a monster never got you close enough to hit it. One constant (MeleeReach) now serves both.
      Checked in game: /ta on a Rarab 43 yalms away, /follow, /attack landed "106 points of damage" and
      killed it with no manual movement and no range complaint. AWAITING JASON'S OWN LOOK.
- [~] Draw the mount. Mounted, our character still stands on foot: the rider should sit on a chocobo (or
      whichever mount, by the Mounted effect's power / m_mountId). Needs the mount models located and the
      rider's seated motion.
      2026-10-09: with the Mounted effect (252) on, the player rides (MainMount.cs): the chocobo model the
      town chocobos use (standard model 86, file 1386, a saddled riding chocobo) goes under the player
      body and idles or runs with our movement, the rider sits 1.15 yalms up, and the rider plays the
      race skeleton's riding motion (cm0 still, cm1 moving, each a lower/upper pair; cm00 renders as
      arms forward on the reins). VERIFIED IN GAME: "/mount Chocobo" in East Sarutabaruta put Zzthenenfen
      in the saddle (/tmp/vel-live-0023.png), "/dismount" took the bird away. Left: every mount draws as a
      chocobo (the mount id is in the effect's power, which 0x063's icons do not carry); other players'
      mounts are not drawn; the moving pose and saddle height want a look while running.
      UNBLOCKED 2026-11-26: compare a running chocobo rider in the retail client in the VM; a bot on a chocobo beside
      Vellichor shows other players' mounts.
      Speed: movement now follows the server's speed for us (0x037 Flags1 low 12 bits, yalms a second =
      speed / 8; FreezeFlag bit 13 now stops movement; mount_id@0x5B is parsed). Seen live: 50 on foot
      (this server's BASE_SPEED, 6.25 yalms a second, down from the old fixed 8), 40 mounted, which is
      MOUNT_SPEED / 2 as the server sends it, so riding doubles it to 10 yalms a second. The speed / 8
      scale matches XiHeadless's 5 yalms a second at 40 but is not otherwise confirmed against retail.
- [x] **Items** (Ctrl+I). VERIFIED IN GAME 2026-10-09 (Zzthenenfen): the inventory in slot order matching
      char_inventory, "21/31". It opened empty before (populated once, before the listing arrived); now
      refreshes as the bag listing lands, as does the bags list.
- [x] Combat lines named no ability, status or item. The combat table has more name codes than spells: 16
      <slot> and 7F 8F <slot> name abilities and weapon skills, and 01 05 <type> <slot> names a status effect
      (13), a status effect as an adjective (14, "paralyzed", from data/status-log-names.json, generated by
      tools/windower-res.py from Windower's buffs) or an item (27). DONE 2026-10-09; "Zzthenenfen uses
      Berserk." VERIFIED IN GAME (it read "uses ." before).
- [x] /check lines and skill-up lines were missing a word ("The Savanna Rarab seems ."). The combat table
      code 05 <slot> is a word from the game's skill table (file 7021: skill names 1 to 63, /check ratings
      64 to 71), which the decoder dropped. FIXED 2026-10-09, VERIFIED IN GAME: "The Savanna Rarab seems too
      weak to be worthwhile. It seems to have low evasion and defense." The same code names the skill in
      "skill rises" and "skill reaches level"; that line has not come up in a session since.
- [x] **Abilities > Pet Command** (Ctrl+B). DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen as BST30 in
      East Sarutabaruta). Abilities now opens with a Pet Command row of its own, as retail keeps it, and
      the page lists only the pet controls the character actually knows. The ids come from the server's
      own abilities table for the four pet jobs. The server adds most of them to the known-ability bitmap
      only while a pet is out, which is why the page read just "Reward" with no pet and
      "Fight, Heel, Reward, Stay, Ready" after Call Beast put a Hare Familiar down. Ready is the jug-pet
      command and Sic the charmed-pet one, so both are listed and the server picks. Two things found on
      the way: pets cannot be called in a town ("That action cannot be used in this area"), and the jug
      must be in the ammo slot.
- [x] **Party > Seek Party, Autogroup** (and retail's /anon, /away, /autotarget, /displayhead). DONE
      2026-10-09, VERIFIED IN GAME (Zzthenenfen): the Party menu shows "Seek Party: on/off" and "Autogroup:
      on/off" from the server's 0x0B4 config flags, and picking one sends 0x0DC with that flag's bit and
      SetFlg 1 on / 2 off; the typed commands flip the same flags. Seek Party on plus /anon gave
      chars.settings 5 and "Your character information is now hidden."; turning both off gave 0 and "...now
      shown." The bit positions are the server's SAVE_CONF (XiHeadless.Game.PlayerConfig).
- [x] **Party > Languages.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen): the Party menu shows the
      languages from 0x0B4 (offset 20, after the 15-byte packed SAVE_CONF) and each row flips one via 0x0DB
      (Kind 1, mask in Param). English on gave chars.languages 2; a fresh session read 2 back and turning it
      off sent 0 (languages 0 again).
- [x] **Party > Find Member.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen): the Party menu's "Find
      Member" runs a search with Flags2 0x8000 (the search server's seek-party bit) and opens the Search
      menu on it. With Seek Party on it listed "Zzthenenfen WAR32/MNK1 East Sarutabaruta"; with it off, 0
      found. Three bugs fixed on the way: the Search menu never redrew when results landed (now
      LiveRefresh); the Party menu kept "Seek Party: off" after the pick until reopened (now LiveRefresh);
      and every search result's name could be overwritten by the entry's byte padding, which reads as a
      second name field running into the trailer ("U$%E"). A field that ends past its entry is now
      dropped; VELLICHOR_SEARCHTEST=1 checks the captured reply. VELLICHOR_SEARCHTRACE=1 now also logs
      the reply bytes.
- [ ] **Party > Request / View Request, Alarm Type.** missing.
      BLOCKED 2026-10-10 on the server, which only Jason can change: LandSandBoat's 0x11C party request
      handler is "Not implemented" (it logs UniqueNo, ActIndex and Kind and does nothing), so a request
      would go nowhere and nothing comes back to view. Alarm Type is the sound played for a request, so it
      also waits on sound files (see Ambient sound).
- [x] **Party: disband.** DONE 2026-10-09, VERIFIED IN GAME (Zutu with Shantotto): `/pcmd breakup` (and
      "Disband Party" in the Party menu, shown to the leader) sends 0x070; the map server logged "Zutu is
      disbanding the party", and Shantotto despawned and the party window emptied. Two client bugs found on
      the way, both fixed: an empty 0x0C8 group table (the server's "no group") left the old members in the
      party list, and the 0x00E/0x00D despawn bit (mask 0x20) was never read, so every despawned entity
      (released trusts, pets, departed players, mobs after death) stayed drawn and targetable.
- [ ] **Party: kick.** Built: `/pcmd kick <name>`, `/acmd kick <name>`, and "(kick)" on player rows in the
      Party menu send 0x071 (Kind@10, name@12). The server finds the victim by
      name among players only, not trusts.
      UNBLOCKED 2026-11-26: bot1 or testheal joins the party through an XiHeadless brain while Vellichor is on
      headlesstesting; the one-session rule is per account. First step: a concurrent-bot option in live.sh.
- [ ] **Party / alliance / linkshell settings** (looter, permissions). `0x077 group_change2`. 2026-10-09:
      EntityBridge.GroupChange plus retail's /pcmd leader|looter|lottery|levelsync [<name>|off] and /acmd
      leader. VERIFIED IN GAME for looter and lottery: with Kupipi summoned (spell given for the run,
      removed after), "/pcmd looter Zzthenenfen" and "/pcmd lottery" came back in the server log as
      "(Party) Altering permissions of Zzthenenfen to 4" and "to 5". Leader and level sync need a second
      player; linkshell ranks (pearl to sack and back) have no command or menu yet.
      2026-10-10: linkshell ranks built, NOT seen: /lsrank <name> sack|pearl [2] sends 0x077 with Kind 1
      (or 2 for the second shell) and ChangeKind 2 (pearl to sack) or 3 (back), the server's layout. Needs
      a second linkshell member to see it, which means a second client (one client at a time).
      UNBLOCKED 2026-11-26: leader, level sync and linkshell ranks need a second player, which bot1 or
      testheal is, through an XiHeadless brain beside Vellichor.
- [x] **Party member resync.** DONE 2026-10-09, VERIFIED IN GAME (Zutu with Shantotto): "Refresh member list"
      in the Party menu sends 0x076 (Kind 0); the group table, dropped on the request, came back from the
      server's 0x0C8 reply (0 entries, then 1), and the member list kept Shantotto. The server's reload
      re-sends players only and leaves trusts out of the table, so the member list is not cleared.
- [~] **Party member positions on the map.** Built 2026-10-09: opening the map sends 0x0D2 (our zone),
      0x0A0 replies fill WorldState.PartyMapPositions, and members other than ourselves draw as blue rings.
      VERIFIED IN GAME as far as one client allows (Zutu with Shantotto): the request went out and the server
      answered with Zutu's own position (1 entry). The server's alliance walk skips trusts, so seeing a ring
      needs a second player in the party.
      UNBLOCKED 2026-11-26: bot1 or testheal in the party through an XiHeadless brain.
- [x] Another player's spawn arrives late, and the client had no way to tell a player from an NPC.
      2026-10-09: an XiHeadless bot (Zenku) stood four yalms away and `/target Zenku` found nothing at 8
      seconds in but did at 20, so the server sends a standing PC's 0x00D well after the zone-in burst,
      and the client was fine. What was broken: Allegiance (1 = player) only ever arrives on 0x00E, which
      the server does not send for players, so every PC read as allegiance 0 and nothing could tell one
      from a mob. 0x00D now sets Entity.IsPc, and /check uses it. A `@ents` test hook dumps the whole
      entity table with id, index, allegiance and distance, which is what found this.
- [~] JASON 2026-10-09: other players are not rendered. FIXED, AWAITING JASON'S OWN LOOK. The client read
      Flags1.GraphSize (bits 9-10 of Flags1@0x20 in 0x00D) as the look's MODELTYPE. It is not: that field
      is char_look.size, the character's build, and it is 2 on an ordinary character. 2 is MODEL_DOOR, and
      doors are zone geometry, so EntityRenderer returned without drawing anything at all, leaving a
      nameplate and an HP bar floating over empty ground. A 0x00D is the packet the server sends for
      players and its GrapIDTbl is always race, face and eight gear ids, so the look type is now simply 1.
      Proof: "[models] 'Zenku' equipped race 4 -> 7 parts ok" in the live log where there was no line at
      all before, and the bot's body visible beside the player in /tmp/pcrender.png. The assembled path
      now logs one line per look, the equipped twin of the model-id line it already had.
- [~] JASON 2026-10-09: the target ring was half a circle standing up through the target. FIXED, AWAITING
      JASON'S OWN LOOK. Godot's TorusMesh already lies in the XZ plane with its hole facing up, which is a
      ring on the ground; the quarter turn about X that EntityRenderer applied stood it on edge, so half
      sank into the floor and half rose through the body. The rotation is gone.
- [~] JASON 2026-10-09: the map and minimap are not using the game's own map DATs. BIG MAP DONE 2026-10-10,
      VERIFIED OFFLINE (VELLICHOR_ZONE=241 render), AWAITING A LIVE LOOK; MINIMAP NOT YET.
      Where the art lives: one IMG chunk (type 0x20) per DAT, 512 by 512, paletted in the base game and
      DXT3 in the expansions. The 16-byte id is two fixed-width fields of eight, a bank ("menumap",
      "dl_data", "ex2_data"...) and the image name m_<zone>_<index>. `tools/map-images.py` indexes them
      into data/map-images.json (711 images, 247 zones from our partial corpus), cross-checked against
      Jason's FFXI Remapster pack (`~/Code/Dats/XICombinedMaps`), which replaces exactly those DATs.
      Placement: each map DAT's 0x31 chunk holds the image's four corners in map units (the id twice, an
      int16 256, then four int16 x,y pairs, then the pixel size). The transform is
      px = x / s - x0, py = -z / s - y0, with s the zone's scale. Proved by plotting the server's
      zone-line arrival points on the extracted maps: in Windurst Woods the East Sarutabaruta, Windurst
      Walls and Port Windurst arrivals each land on the exit painted on the map, and in East
      Sarutabaruta the Tahrongi Canyon and West Sarutabaruta ones do too.
      Scale: always 1.25, 2.5 or 5 yalms per pixel. `tools/map-scales.py` writes data/map-scales.json,
      112 images measured from the HorizonXI wiki's interactive map (its hand-calibrated bounds agree
      with the 0x31 offsets to within 10 yalms on all 49 zones compared) and the rest by the server's
      zone type: city 1.25, outdoors 5, other 2.5. The rule is wrong where it could be checked on 26
      maps, nearly all dungeon floors drawn at 1.25, so unmeasured dungeon floors are the weak spot.
      The map screen was also turned half way round: Godot's X is the world's x negated, so a plain
      top-down camera put east on the left and north at the bottom. It is now north up and east right
      like every painted map, and the offline render puts the player on the Port Windurst path at F-11,
      which is where (-78, -70) is. Paletted images were also coming out upside down; ImgDecoder now
      flips them (bottom-up storage, like the bitmap header they borrow), proved on both kinds of map.
      Fixed on the way: a pin dropped by middle-click was stored in Godot space and one dropped by
      /mappin in the server's, so the two landed mirrored across the zone.
- [~] Minimap: the radar now draws the same map art as a textured disc centred on the player, at the
      radar's 60-yalm range, by the same transform as the big map. VERIFIED OFFLINE (zone 241 render: the
      disc shows the Port Windurst path with the Weaver's Guild icon just south of the player, as the
      big map does). The radar's dots were also turned half way round, like the big map was: they now
      run north up and east right. AWAITING A LIVE LOOK.
      LIVE 2026-10-10 (Zzthenenfen, East Sarutabaruta at -126, -520): the big map puts her and the two
      mobs beside her on the painted strip of land at G-11, and the radar disc shows the same art.
- [ ] Unmeasured dungeon floors take the zone-type rule (2.5) and 26 checked ones are really 1.25. Find
      a better rule or measure them in game: stand on a landmark, read the map, adjust.
      2026-10-10, partly done. Two rules tried and dropped: the smallest scale that holds the zone's
      collision mesh (59 of 114 measured maps; meshes reach far past the painted area) and the smallest
      that holds its spawn points (field maps carry wide margins, so containment cannot tell scales apart).
      What works is the map art itself: dungeon maps are line art, and at the right scale the server's
      spawn points (mob_spawn_points) land on the wall strokes. tools/map-scale-fit.py scores each image
      at 1.25 and 2.5 by how much more often spawns hit a dilated stroke mask than chance, and decides only
      on a 1.5x margin with 20+ spawns, skipping the blank NO MAP parchment (corners 0..512). On the
      measured dungeon maps it decides 40, 39 correctly (the zone-type rule gets 31 of 56). Applied to the
      unmeasured ones: 4 changed to 1.25 (Shrine of Ru'Avitau 178 images 3-5, 204 image 14), 51 confirmed
      at 2.5, 363 left on the rule. Seen: Ru'Avitau image 3 with every spawn on its corridors at 1.25 and
      none at 2.5 (/tmp/fit178.png). Left: the 363 the fit abstains on (mostly no spawns on that floor).
      2026-10-10, NPC positions tried as extra points (npc_list widescan=1, 20,177 rows): no gain. Of the
      384 floors still on the rule only 53 lack points (28 with NPCs added); 331 have plenty, the two
      scales just score alike. The likely cause is that every floor of a multi-floor zone is scored against
      every spawn in the zone, so the other floors' spawns are noise. Fixing that needs the per-floor
      regions, which is the same missing data as the sub-map floor picker; no public table found (searched
      Ashita minimap, Windower map.ini, HorizonXI's map template). Left as is until floor regions exist.
      2026-10-10, NEGATIVE RESULT: height bands instead of floor regions. Splitting a zone's spawns into bands
      by height (gaps of 3, 5 or 8 yalms) and scoring each image against its strongest band does worse on the
      56 measured maps: 37 right with 7, 5 or 4 wrong (the current fit: 39 right, 1 wrong). The strongest
      band is often a chance alignment. Script kept out of the repo (/tmp/velscripts/bandfit.py).
      2026-10-11, on data: the 363 left need per-floor regions (which spawns belong to which floor image),
      found in no public source. Standing on landmarks in game would not add to it: the spawn points already
      give true positions, and floor membership is what is missing. The retail client's own floor table
      would settle it. UNBLOCKED 2026-11-26: decompile it from ~/Code/RE/ffxi-retail/FFXiMain_u.dll.
- [x] Seven map images are named m_000_xx and so carry no zone: ROM/18/105.DAT and six under ROM/284 and
      ROM/285. Their FTABLE file ids are known; the zone has to come from somewhere else.
      SETTLED 2026-10-09: exported with `probe mapimg 0` (which now adds the file id to repeated names),
      all seven are the game's blank "NO MAP" parchment (/tmp/m0/all.png), with placeholder corners 0 to
      512. They belong to no zone; nothing to place.
- [x] Mod packs come free: DatArchive already checks XIPivot-style overlay roots before the install, so
      pointing it at `~/Code/Dats/XICombinedMaps/2048x2048` would load the Remapster 2048 art instead of
      the stock 512. Worth exposing as a setting once the maps draw at all.
      DONE 2026-10-09, VERIFIED OFFLINE: install.mod_overlays ('|'-separated roots, ~ allowed, first wins)
      feeds both places the archive is opened (Main.OpenDat). With the 2048x2048 pack, Windurst Waters'
      map is the Remapster art (title cartouche, redrawn labels) and the player marker sits beside
      Ensasa's Catalyst Shop on both, so the pack's coordinates match (/tmp/mapcmp.png, stock left).
- [~] **Transparency in character models.** DONE 2026-10-10, VERIFIED OFFLINE (VELLICHOR_CLOSEUP render,
      before and after), AWAITING A LIVE LOOK. Character materials ignored texture alpha completely. A
      character texture's alpha is a cutout: 0 where the shape stops (hair strands, eyelashes, fringes)
      and 224 or 255 everywhere else, the high values being a specular level, not coverage (Mithra face
      hm_hed11: 336 texels at 0, the rest 224 or 255). CharacterModel now uses an alpha scissor at one
      half, which drops the zeros and leaves everything else as it was, with no depth sorting needed. In
      the close-up the hair ends in separate strands and the grey band that sat under the chin, which was
      cut-away texels drawn solid, is gone; armour is unchanged.
      On the Discord tip (0x0C60 opaque / 0x4460 blend per mesh): neither value appears in the in-game
      face DAT, so it most likely describes the character-creation DMB models, a different format. What
      the in-game 0x2a mesh does carry is a 46-byte 0x8010 material command per mesh, which we skip; on
      the face its seventh byte is 0x80 on the last three meshes and 0x00 on the rest, which may be its
      own blend switch. Worth decoding if anything still renders wrong.
- [x] **File-purpose tables for the DATs** (same source): http://cosmosa.jp/ffxitool/filetable.html maps
      FTABLE file ids to what they hold, and http://cosmosa.jp/ffxitool/kaimemo.html is the author's
      working notes. Last updated around 2013 and base-game only, so it will not cover the expansions,
      but it is a second opinion on every id we have guessed at (model ranges, map ids, the dialog
      tables). Worth pulling down and diffing against what we resolve.
      2026-10-09: pulled down (curl over plain HTTP; the HTTPS certificate does not match the host).
      filetable.html is only "file id ROM path", no purposes: 52,448 entries, of which 45,787 resolve to
      the same path through our install's VTABLE/FTABLE (/tmp/scan/ftcheck.py). The rest are files moved
      by later patches (115 was ROM/0/40, now ROM/240/106), so the table predates the install and our
      resolution stands. kaimemo.html lists what each chunk type is (0x07 scheduler, 0x2B motion called
      from a scheduler, 0x2E MMB, ...), consistent with what the decoders already assume.
- [ ] **Trade** with players. built, unverified.
      UNBLOCKED 2026-11-26: the rule is one session per account, so bot1 or testheal runs an XiHeadless brain
      beside Vellichor on headlesstesting. First step: a concurrent-bot option in live.sh.
- [x] Search replies failed their MD5 check about half the time. The server enciphers (length - 12) / 4
      words of a reply; we deciphered to the end of the buffer, one block too far whenever the length was
      not a multiple of 8, which scrambled the stored hash. Whether a search worked depended on how many
      names came back. FIXED 2026-10-09 (FfxiBlowfish.DecipherBuffer gained the extent overload that
      EncipherBuffer already had). Also fixed: /sea all searched for a player named "all" (retail: /sea is
      this area, /sea all every area), and the race filter sent male/female model races where the server
      filters by people (0 Hume to 4 Galka), while result rows read the 1-based race one off.
- [~] **Search** with every filter. VERIFIED IN GAME 2026-10-09 (Zzthenenfen, with Zzshekashi online):
      /sea (this area) found 1, /sea all 2; name "Zzsh" found Zzshekashi; race Tarutaru found 1
      (Zzthenenfen, race 6; Zzshekashi is an Elvaan); rank 1-3 found both; comment category Friends found
      Zzthenenfen (comment type 0x61) and Others found none. Job, level and nation were verified earlier.
      The Search menu now has Name (typed), Area (this zone), Rank and Comment, and Linkshell (cycles the
      worn linkshells; the id is the first u32 of the item's 0x020 extra data): searching linkshell 2 sent
      "Linkshell Entry found. Value: 0x00000002" and found Zzthenenfen, its one online member. Left: master
      level, request, Unity, friend, Ballista, Monstrosity.
      2026-10-11, Unity DONE, VERIFIED IN GAME: the server reads a unity from the flags entry (type 0x16, 32
      bits), matching flags >> 22 against the member's leader (LandSandBoat data_loader.cpp). Search > "Unity:"
      cycles Pieuje to Sylvie. With Zzthenenfen's unity_leader set to 4 on the test DB, Unity Apururu found
      "Zzthenenfen WAR32/MNK1" (1 result) and Unity Maat found 0; unity_leader back to 0 after.
      BLOCKED for the rest: the server has no search entry for master level, Ballista or Monstrosity
      (search_type.h stops at Language), Friend needs the friend list's character ids, which live in
      PlayOnline (see Friend List), and which flag retail's "request" filter sets is not in any source here.
      UNBLOCKED 2026-11-26: for the request filter only: set it in the retail client in the VM and read the outgoing search request in
      the server log. The missing search entries are a server change, in Needs Jason.
- [x] **Search > Edit Comment.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen): Search > Edit comment lists
      the server's comment types (seeking party, items, linkshell, friends...); picking one makes the next
      line typed in the chat box the comment (MenuContext.CaptureNextLine, a one-shot that any text prompt
      can use), sent as 0x0E0 (152 bytes, message@4, type@148). The server stored it:
      accounts_sessions seacom_type 97 (0x61), seacom_message "Looking for friends via Vellichor". "Clear
      comment" sends an empty one.
- [x] **Linkshell**, two equipped at once. VERIFIED IN GAME 2026-10-09 (Zzthenenfen): linkshell 1 and 2 worn
      together (char_equip LINK1 = slot 20, LINK2 = slot 26), each with its own unequip, linkpearl and
      message rows. Equipping had never worked: the colour's alpha nibble must be 15 and we sent 0, and
      unequip sent slot 0 instead of the worn item's slot. 0x0E0 is now kept per slot (LinkshellWorn) and a
      worn item is not offered again; offering it let the same linkshell go into both slots, which the
      server accepted and then lost track of on unequip.
- [x] **Linkshell message** (read and set). VERIFIED IN GAME 2026-10-09: "Set the linkshell 1 message" sends
      0x0E2 with the change-message flag (bit 6 of byte 4; without it the server ignores the text) and the
      server stored it (linkshells.message "Vellichor linkshell message test", poster Zzthenenfen); "Read"
      sends 0x0E1 and the 0x0CC reply shows at the top of the page as "[BldVX] Vellichor linkshell message
      test". The 0x0CC name is 6-bit encoded and is now decoded (XiHeadless.Game.LinkshellNames).
- [x] **Make a linkpearl.** VERIFIED IN GAME 2026-10-09: 0x0C3 from the worn linkshell put a Linkpearl (515)
      in inventory slot 25.
- [x] **Create a linkshell.** VERIFIED IN GAME 2026-10-09: a New Linkshell (512, put in the bag for the test)
      offers "Create a linkshell"; the next typed line names it, 6-bit encoded most significant bit first
      as the server's packBitsLE reads, and 0x0C4 makes it: linkshells row 3 "Vellichortest", the item now
      513. The first attempt packed least significant bit first and the server named it "BldVX" (row 2,
      kept as the second test linkshell).
- [x] **Region Info > Conquest** (`/rmap`). DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen): opening the page
      (or typing /rmap) sends 0x05A, and the page refreshes as 0x05E lands. Fixed on the way: the server
      writes each region's owner as nation + 1, and two copies of the owner table read it as the nation
      itself, so Ronfaure showed Bastok and Beastmen regions showed "unclaimed". One table now; in game
      Ronfaure reads San d'Oria and Zulkheim to Kolshushu read Beastmen, matching conquest_system
      region_control (0, then 3).
- [x] **Region Info > Colonization.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen): Conquest >
      Colonization reads the 0x071 mode 3 that the conquest request brings back: bayld (777 while
      char_points.bayld was set to 777 for the test, 0 after), the six coalition ranks, and each Adoulin
      zone's rate and bivouacs ("Yahse Hunting Grounds 0% bivouacs 0/3", "Foret de Hennetiel ... 0/4", the
      server's own table; its rates are placeholders of 0). The zone entries are bitfields (rate 7 bits,
      current 3, max 3); read as bytes they showed 12/0.
- [x] **Region Info > Besieged.** DONE 2026-10-10, VERIFIED IN GAME (Zzthenenfen). There is no separate Besieged
      packet: it rides 0x05E after the conquest table (besiegeddata_t@0xA0: the overview word with the Astral
      Candescence's holder and the Empire's orders, then Mamook, Halvung and Arrapago, each orders, forces,
      level, a destroyed-mirror bit, mirrors and prisoners, then imperial standing@0xB0). Parsed into
      WorldState (AstralCandescence, AlZahbiOrders, Strongholds) and shown on Conquest > Besieged
      (BesiegedMenu, names from besieged_system.h). In game the page read "Astral Candescence: Al Zahbi",
      "Orders: Defend Al Zahbi" and for each stronghold "Level 1, Defending, forces 95", "Mirrors 0,
      prisoners 0", exactly what the server's besieged_system.cpp returns (its values are fixed today).
- [ ] **Region Info > Campaign.** BLOCKED on the server: its 0x05A handler has the campaign packets commented out
      ("does not work reliably with multiple process"), so nothing arrives to show; changing that is Jason's.
- [x] **Map** (`/map`). VERIFIED IN GAME 2026-10-09 (Zzthenenfen, East Sarutabaruta): opens over the world
      with the zone name, the player arrow where the character stands, nearby NPCs (green) and monsters
      (red), wheel zoom, pan and flags; the flag coordinate round-trip check passes live.
- [x] Map art: covered by the JASON map item above (painted maps from the DATs on the big map and the
      radar, placed by the 0x31 corners and the per-zone scale). Sub-maps (floors) are the remaining part:
      index 0 is always the one drawn until there is a floor picker.
- [x] **Map > Markers: Home Point crystals.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen, Windurst Woods):
      opening the map (key or the new /map) sends 0x114, the server answers 0x063 type 6 with the
      home point mask, and each unlocked crystal in the zone draws as a blue diamond. One diamond showed,
      12 yalms from the player where Home Point #3 stands; #3 is the only Woods point in the character's
      char_unlocks.homepoints. Positions come from data/homepoints.json (tools/homepoints.py, 122 points
      from the server's homepoint table). For the test Zzthenenfen was moved from East Sarutabaruta
      (-51.4, -4.8, -466.3) to Windurst Woods (-82, -5, 55).
- [x] **Map > Markers: survival guides.** DONE 2026-10-09, VERIFIED IN GAME (Zutu, Tahrongi Canyon): the
      0x063 reply's second mask (survivalGuide u32[4] at 24) is read, and an unlocked guide draws as a green
      diamond beside the blue home point crystals. With the Tahrongi guide granted for the test, the diamond
      appeared next to the player arrow at the spot the server's table gives (-160, 647). Positions come
      from data/survival-guides.json (98 of them); the generator is the home point one generalised to both
      kinds, tools/teleports.py <server> homepoint|survival. The bit is (group - 1) * 32 + (index - 1),
      which is what survival_guide.lua passes to addTeleport. Zutu's position and empty unlock blob are
      back as they were.
- [~] **Map > Markers: waypoints.** Built 2026-10-09: the third mask (waypoint u32[4] at 40) is read, 51
      positions are generated into data/waypoints.json (tools/teleports.py gained a waypoint reader; the
      bit is the row's unlockTablePos), and an unlocked one draws as a violet diamond next to the other
      two kinds. NOT SEEN IN GAME: every waypoint is in Adoulin (zone 256 and up), and this install cannot
      load those zones at all. The file id rule 83891 + (zone - 256) lands on the placeholder DAT for 256
      and 257, which is the same gap as the Adoulin zone-dialog item.
      UNBLOCKED 2026-11-26: every waypoint is in Adoulin, whose zones this corpus cannot load, but the VM
      install is full: its ROM9 holds 731 files, 541 MB, checked over vm-exec. Copy the Adoulin DATs over scp.
- [x] **Map > Markers: the player's own saved pins.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen):
      middle click on the map drops a pin (or lifts the one already there), /mappin drops one where you
      stand and /mappin clear empties the zone. They are kept per zone in user://mappins.cfg, eight at a
      time, and draw as white crosses. A pin dropped in one session was still there in the next, drawn
      where it was left while the player arrow had moved off.
- [x] **Mog House interior.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen, chars.moghouse set, Windurst
      Woods): we drew the town around a character the server had put in its Mog House. The zone-in now
      reads LoginState@0x80 (1 = in a Mog House) and MyroomMapNumber@0xAA, and the client draws that model
      in place of the zone: file 100 + map number (0x123, Windurst own-nation, is file 391, named m_wi
      inside). In game the character stood on the rug under the lantern, walls and stairs around. Two
      more fixes it needed: no water plane in a Mog House, and spawn and settle now prefer the floor at the
      server's height (FloorNear) instead of the first surface under a cast from four units up, which had
      stood the character on a beam 3.6 above the floor. A town spawn was rechecked after. Diagnosis switch:
      VELLICHOR_ZONE=241 VELLICHOR_MOGHOUSE=0x123 VELLICHOR_PLAYER_AT=0,0,0. Zzthenenfen's position and flag
      are restored (East Sarutabaruta, moghouse 30).
- [x] Mog House state reported in the field. Zzthenenfen's stored moghouse flag makes the server report
      Mog House login state even in East Sarutabaruta (its model lookup logs "Default case reached" and
      falls back to Jeuno's), and the new Mog House drawing put Jeuno's room in the middle of the field.
      The flag is now honoured only in zones whose region has Mog Houses (the server's own list). VERIFIED
      IN GAME 2026-10-09: East Sarutabaruta draws as the zone again, and the Windurst Woods Mog House still
      loads.
- [x] Mog House lighting and name. The room took the town's outdoor light by the hour and was near black at
      night; it is now lit as at midday with no weather (SkyDriver.Indoors). The location reads "Mog House
      (Windurst Woods)". VERIFIED IN GAME 2026-10-09 at Vana'diel hour 22.
- [x] **Later Mog House models.** Map numbers past 0x0123 (Adoulin 0x0124, second floors 0x0267 to 0x026A)
      do not follow the 100 + n rule (they land on the empty placeholder file) and fall back to the town;
      their files are not located.
      2026-10-10, FOUND. 0x0124 does follow 100 + n: file 392 is ROM9/0/2.DAT (ROM9 is Adoulin), 2 MB with
      31 MMBs, not a placeholder. The later numbers sit at 83191 + n: 0x0267-0x026A are files 83806-83809
      and the server's Feretory number 729 is 83920, the Feretory zone's own file, which pins the base; 745
      (its Ronfaure-front Mog House) is 83936. ZoneCatalog.MogHouseFileId covers both ranges (new probe
      commands fpath and pathid did the lookups). VERIFIED IN GAME for Adoulin: Zenku logged in with
      chars.moghouse set and drew the m_ad room (30 MMB ids, 38 instances, the door found), rug, lantern,
      palms, Moogle and Symphonic Curator, "Mog House (Western Adoulin)" on the HUD (/tmp/mhlive.png).
      Second floors seen offline only (VELLICHOR_MOGHOUSE): 0x0267 a small square room, 0x026A a walled
      patio with grass (/tmp/mhcmp.png). Patio also VERIFIED IN GAME: Zenku with char_stats.mhflag 448
      (0x40 plus style 3) drew m2_0, a walled courtyard with grass and a flagstone path (/tmp/mh2f.png).
- [x] **Map > Wide Scan.** VERIFIED IN GAME 2026-10-09 (Zzthenenfen, East Sarutabaruta): opening it scans (it
      only scanned on "Rescan" before) and 35 results arrive and fill in live, nearest first, each named
      (Savanna Rarab, Bumblebee, Tiny Mandragora, Crawler), with level, distance and direction. The server
      leaves monster names empty; they now come from the zone's name list by index.
- [x] **Map > Wide Scan > Track** (compass marker). VERIFIED IN GAME 2026-10-09: picking a Wide Scan entry
      sends 0x0F5 with its index, the server streams its position (the existing 0x0F5 parser), and the HUD
      shows "Tracking <name>: <distance>y <direction>" under the location ("Tracking #722: 86y NW" for an
      unnamed entity). "Stop tracking" sends 0x0F6. A text readout, not yet an on-screen arrow.
- [~] **Map > sub-maps** (multi-floor zones). The floor itself round-trips, DONE 2026-10-09, VERIFIED IN
      GAME (Zzthenenfen): the zone-in carries SubMapNumber at 96 (right before the event fields this parser
      already read) and /submap <n> sends 0x0F2. Setting 3 put boundary 3 in chars, the next login read it
      back, and 0 cleared it. Left: nothing picks the floor on its own, because that needs the zone's own
      floor data, and there is no Change Map UI. 0x0EB is not worth sending: the server only answers it
      while you are locked in an event and always answers 0, with its own code calling that doubtful.
      2026-10-10, Change Map built: PageUp / PageDown in the map window step through the zone's maps (MapScreen.ShowMap,
      fed by MapArt's per-index art and placement), the title reads "map n/N", and the map opens on the floor the
      server reports (zone-in SubMapNumber) when the zone has that many. VERIFIED OFFLINE (Shrine of Ru'Avitau, 7 maps,
      VELLICHOR_MAPINDEX=0 and 3): "map 1/7" shows the game's own Dummy Map image, "map 4/7" a different parchment
      (/tmp/vel-submap-cmp.png). Picking the floor from where the player stands still needs floor regions, which no
      source checked has (see the dungeon floors item); that part waits on the same data. UNBLOCKED 2026-11-26: the floor table is in FFXiMain_u.dll.
- [x] **Mog House > Storage, Delivery Box, Change Jobs.** VERIFIED IN GAME 2026-10-09 inside the Windurst Mog
      House (Zzthenenfen). Change Jobs through the menu: MNK/WAR (max HP 459 to 37) and back to WAR/MNK
      (char_stats 1/2 again). Storage: a Bronze Ingot moved inventory to Mog Safe through Items > Move to
      another bag (char_inventory location 1 slot 2), and the Mog Safe page lists "Beastmen's Seal x11" and
      "Bronze Ingot", 2/51. Delivery Box: see the delivery item (receive and take work). Zzthenenfen is back in
      East Sarutabaruta with moghouse 30 as found.
- [x] **Mog House > Gardening, Layout, Remodel, Open/Close Mog.** DONE 2026-10-09, VERIFIED IN GAME
      (Zzthenenfen, Windurst Mog House). Main menu > Mog House now has Layout, Gardening, Remodel and the
      open/close pair. The six client packets are sent (`0x0CB myroom_is`, `0x0FA myroom_layout`,
      `0x0FB myroom_bankin`, `0x0FC`-`0x0FF` plant add / check / crop / stop) and `0x0FA myroom_operation`
      is parsed. 0x020's 24-byte Attr blob is now kept per slot (WorldState.ItemExtra), which is where a
      furnishing's placement and a pot's plant live; FurnitureAt and PotAt decode it.
      Proof: placing the Simple Bed set char_inventory extra byte 1 to 0x40 (installed) in Mog Safe slot 3;
      planting Herb Seeds in the Earthen Flowerpot wrote stage 1, plant 2 and a timestamp into slot 4's
      extra and took the seeds from 4 to 3; Examine answered "Seeds sown: 1"; Remodel to Bastokan style set
      char_stats.mhflag to 128 and the server replied "Your second floor has been successfully remodeled."
      Open and Close send cleanly; the server's handler for both is an empty case, so there is nothing to
      see. Harvest needs a mature plant (real days of growth) and was not exercised.
- [x] A system message with an item parameter dropped the item name: planting showed "Your moogle plants the
      in the flowerpot." FIXED 2026-10-10, VERIFIED against the real message bank (VELLICHOR_DMSGTEST): it
      now reads "Your moogle plants the bag of herb seeds in the flowerpot." and "You don't have any fire
      crystals." The message uses typed reference 0x26, which had no mapping. Item references come in four
      forms and the item DATs carry all of them: 0x23 display name, 0x26 log name ("bag of herb seeds"),
      0x27 article plus log name ("a bag of herb seeds", "an onion sword"), 0x28 plural ("bags of herb
      seeds"). `tools/item-log-names.py` decodes them from the item DATs (0xC00-byte records, bytes rotated
      right by five, a string table of name, article, singular, plural, description) into
      data/item-log-names.json, 34,751 items. `probe dmsg` and `probe dmsgtypes` show a message's raw codes
      and every typed reference in a bank, which is how 0x26 was found. Not yet seen in a live session.
- [x] **Mannequins and other sub-containers.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen). A
      mannequin row in Mog House > Layout opens its eight pieces instead of the placement editor; each
      piece lists the Storage items that fit it, because Storage is the only container the server dresses
      from. `0x03B subcontainer` is sent (equip, unequip, strip) and `0x026` is parsed into
      WorldState.MannequinLook. Proof: dressing an H male Mannequin with a Bronze Sword, Bronze Harness and
      Bronze Cap wrote storage slots 1, 2 and 3 into extra bytes 10, 14 and 13 of Mog Safe slot 11, which is
      the server's main / body / head piece order. Storage itself only exists once furniture is out: the
      four beds installed for this test are what gave the character the four Storage slots the gear sat in.

### 3. Main Menu, page 2 (retail order)

- [x] **Missions** (`/mission`): Nations, Zilart, Promathia, Aht Urhgan, Altana, Adoulin, add-ons. DONE
      2026-10-09, VERIFIED IN GAME (Zzthenenfen): 0x056 carries the current mission of each storyline on
      port 0xFFFF (the same 40 bytes as the quest bitmaps, told apart by the port) and the completed ones as
      bitmaps on ports 0xD0, 0xD8, 0x30 and 0x38; none of it was read. Missions (main menu, or /mission)
      now lists all thirteen storylines. In game it showed Chains of Promathia "Ancient Flames Beckon" and
      Rhapsodies of Vana'diel "Emissary from the Seas", which is exactly what chars.missions holds (area 6
      current 101, area 13 current 3). The server offsets two of the fields on the way out (SoA is
      current * 2 + 0x6E, RoV is current + 0x6C); both are undone. 527 names in data/mission-names.json.
- [x] The quest and mission name generators were nearly the same script, so there is one: tools/log-names.py
      <server> quest|mission. Writing it caught a real bug: missions.lua defines WINDURST twice (log id 2,
      then a nation id 1), and reading the whole file for area numbers filed every Windurst mission under
      Bastok. The area enum is now read from its own block only, and Windurst's 25 missions sit under
      Windurst.
- [x] **Missions: Assault.** DONE 2026-10-10, VERIFIED (offline names and parse, live page). Names: Assault has no
      block in missions.lua, but its 52 missions are the xi.assault.mission enum (scripts/enum/assault.lua);
      tools/log-names.py now reads them into data/mission-names.json area 7 the same way as the rest (title-cased
      constants; regenerating changed nothing else). State: found that the Aht Urhgan quest ports carry
      missions in their upper half (0x056_mission_other.cpp): port 0x80's Data[4..7] are the current Assault,
      ToAU, WoTG and Campaign missions and port 0xC0's Data[4..7] the completed Assault bitmap. We read both
      whole as Aht Urhgan quests 128 to 255 and never read those missions, so ToAU and WoTG showed "(not sent
      for this one)". The parser now files them as missions and clears them from the quest bits; the Missions
      page lists Assault with its done count. DIALOGTEST: a port 0x80 packet names "Leujaoam Cleansing" and
      ToAU mission 3, and its quest bits stop at 128 (PASS). In game (Zzthenenfen) the page reads "none in
      progress" for ToAU, WoTG, Assault and Campaign where it read "(not sent for this one)".
- [ ] **Missions: the Campaign detail.** BLOCKED on the server: its Campaign mission block is empty, so there are
      no names to show, and the campaign packets are commented out (Region Info > Campaign).
- [x] **Quests** (`/quest`): Current and Completed by region, Coalition included. DONE 2026-10-09, VERIFIED
      IN GAME (Zzthenenfen): the 0x056 bitmaps were parsed but nothing read them, and there was no menu.
      Quests (main menu, or /quest) lists the eleven log areas with their counts and opens each one. In game
      it showed San d'Oria 1 active 1 done, Other Areas 1 done, Abyssea 1 active, and the San d'Oria page
      read "A Squires Test done" and "A Squires Test II active". That matches chars.quests exactly (area 0
      ids 10 done and 19 active, area 4 id 10 done, area 8 id 160 active). The 1,112 names come from
      data/quest-names.json, generated by tools/quest-names.py from the server's own quest table; the
      enum has no apostrophes so "Squire's" reads "Squires".
- [x] **Records of Eminence: accept, remove, claim.** Take and drop DONE 2026-10-09, VERIFIED IN GAME
      (Zzthenenfen): "Take a record..." searches the record names for the typed text and takes the pick
      (0x10C); "Heal without magic" (4) then appeared in the active list from the server's 0x111. Picking a
      taken record offers "Drop this record" (0x10D), and after a fresh login the list was empty again.
      0x112 roe_log is parsed too (the completion bitmap): after Zzthenenfen took "Vanquish 1 Enemy" and killed
      a Savanna Rarab, the take list showed it as "(completed)". Left: claim (0x10E, the verb is in place
      as RoeCommand) needs a claimable record.
      CLAIM DONE 2026-10-11, VERIFIED IN GAME (Zzthenenfen): the server keeps a record at its goal, awaiting a claim,
      when it could not hand over the item reward (roe.lua onRecordTrigger / completeRecord). Staged by writing
      record 3 ("Undertake a FoV Training Regime", goal 1) into active slot 0 with progress 1 in chars.eminence
      (u16 active[31] at 0, u32 progress[31] at 64, completion bitmap at 188; mmo.h eminencelog_t). Picking the
      record now offers "Claim the reward" above "Drop this record" (0x10E); the server answered "You have
      completed the following Records of Eminence objective: Undertake a FoV Training Regime.", "As a first-time
      bonus, you receive 300 sparks of eminence for a total of 900!" and "Zzthenenfen gains 500 experience
      points." Blob, sparks (600) and WAR exp (4064) restored after. The claim is offered on every taken record:
      the goal is not in anything the server sends, and the server ignores a claim before the goal.
- [x] Message lines end in a raw "<7F>1": the RoE completion and spark lines (kind 127) and the exp line (131)
      printed "...Training Regime.<7F>1" (seen 2026-10-11 in the RoE claim run). NOT A BUG: Main adds 0x7F 0x31
      to every combat line on purpose (retail's game-line marker, which Battlemod filters by), GameHud drops
      "0x7F n" before drawing, and only the [chatlog] diagnostic prints the raw bytes.
- [x] Typed names in messages read the wrong slot. In 01 05 <type> 82 <s> the slot is the second byte after
      the type (s - 0x80); the decoder used the first, which is 0x82 in every entry, so it always read slot
      1. That happened to suit action-packet lines and named the wrong thing on every 0x029 status line
      ("gains the effect of", "effect wears off", whose effect is in slot 0). Shown by messages 205 (82 80)
      and 230 (82 81). FIXED 2026-10-09 and type 0x41 (a Record of Eminence) added. VERIFIED IN GAME: "You
      have completed the following Records of Eminence objective: Heal without magic." (it read
      "objective: ." before), and the synth line still names its item.
- [ ] **Records of Eminence > Vana'Bout** seasonal objectives. missing.
      2026-10-10: nothing to build against. Upstream LandSandBoat has no Vana'Bout code (a code search for
      vanabout / "Vana'Bout" finds nothing), so no server sends its objectives. BLOCKED ON JASON (server):
      revisit if the server gains it, or decide to drop it.
- [x] **Key Items** by category with the unread marker. DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen): the
      page opens on categories with held and new counts ("Magical Maps (133, 133 new)", "Mounts (1, 1 new)",
      "Permanent Key Items (6, 6 new)"), each opening its items with "(new)" on unexamined ones. Picking one
      sends 0x064 and the server marked it: the Chocobo Companion's seen bit in chars.keyitems went from 0
      to 1. Categories are Windower's key_items category column (data/keyitem-categories.json, 3231 rows,
      tools/windower-res.py).
- [x] **View House:** the other bags. VERIFIED IN GAME 2026-10-09 (Zzthenenfen): Items > Other bags listed
      "Mog Safe (2)" and "Mog Case (80)", matching char_inventory by location, and Mog Case opened on its 80
      Beastmen's Seals ("80/81"). Empty containers are left off the list.
- [x] **Bazaar > Set Prices.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen): Set prices shuts the bazaar
      (0x10B), lists the inventory with the prices the server holds (0x020's Price field; "Onion Sword
      1,000g" showed from login), takes each price from the next typed line (0x10A) and reopens (0x109).
      A Bronze Ingot priced at 1500 landed in char_inventory.bazaar, and pricing it 0 took it off again.
      Two old bugs: "Close my bazaar" sent 0x104, which is a customer leaving someone else's bazaar (now
      BazaarExit), and "Open my bazaar" sent 0x109 on its own, which the server refuses unless price
      setting came first.
- [x] **Bazaar > Edit Comment.** DONE 2026-10-09, VERIFIED IN GAME: the next typed line goes out as 0x0DE and
      the server stored it (char_stats.bazaar_message "Vellichor bazaar test", cleared after the test).
- [x] **Macros > Edit Macro:** 40 books x 10 sets x 2 bars. DONE 2026-10-09, VERIFIED IN GAME
      (Zzthenenfen): the store held one pair of bars; it now holds 40 books of 10 sets, each with a Ctrl
      and an Alt bar, and only the current set is bound to the keys, as in retail. The menu picks a book
      and set, and a slot can be run, renamed, given lines one at a time (typed in the chat box, the text
      entry this client has) or cleared. In game: switched to book 3 set 2, added "/echo macro book test"
      to Ctrl+1, and after a relog the slot was still there and running it printed "macro book test".
      A macros.cfg written before books existed still loads: book 1 set 1 keeps the old section names.
      Jason's own macros.cfg was restored after the test.
- [x] **Macros > Edit Equip. Set.** Equipping a set now goes out as one 0x051 EQUIPSET_SET, the packet
      retail uses, instead of one 0x050 per piece; pieces sent one at a time can land out of order when
      the server is busy, which is what made an earlier test see stale gear. VERIFIED IN GAME 2026-10-09
      (Zzthenenfen): taking the Leather Vest off and running /equipset 1 logged "1 pieces in one packet"
      and char_equip had the body back. Left: retail keeps 200 sets server-side (0x052 equipset_check and
      0x116 equipset_valid), where ours are ten kept client-side.
      DONE 2026-10-11. The server keeps no sets: its 0x052 handler only echoes the slot list back as 0x116
      (LandSandBoat 0x052_equipset_check.cpp, "it will check requirements when it goes to equip the items
      anyway"), so sets stay client-side as ours do. The count is now retail's 200 (GearSets.Count; the file
      is keyed by set number, so saved sets carry over). VERIFIED IN GAME (Zzthenenfen): Gear Sets > Set 200 >
      "Save current gear here" logged "saved set 200: 6 pieces", the reopened list read "Set 200   6 pieces",
      and /equipset 200 sent 0 pieces (all six already worn). gearsets.cfg restored after.
- [x] An item with a bazaar price cannot be equipped, and we gave no sign of it. The server's EquipItem
      skips an item whose subtype is LOCKED, which is what a price sets (0x10A), so /equip and the
      equipment menu both looked broken on Zzthenenfen's Onion Sword, priced at 1,000g. Found 2026-10-09
      while testing gear sets; the picker now greys such an item and says "(on sale)".
- [ ] **Config menu contents.** See section 7, which lists every retail Config option.
      An umbrella over section 7's items, which carry their own states; what is left there is blocked on the
      retail client's Config screens (see "Confirm the rest of Misc 1 to 4") or on sound.
      UNBLOCKED 2026-11-26: the Config screens are in the retail client in the VM and the sound files are on the VM install.
- [~] **Config sync with the server.** The player flags are synced (0x0DC sent, 0x0B4 parsed into
      WorldState.ConfigFlags; see Party > Seek Party, verified in game 2026-10-09). Left: the language and
      message-filter fields of the same packets, once the Config menu has those options.
      UNBLOCKED 2026-11-26: the language and filter options are on the Config screens in the retail client in the VM.
- [ ] **Import the player's retail settings** from `USER\<id>\cnf.dat` (a dword 5, then the values of
      185 per-character options in option order; option 58 is Shadows). missing; documented in
      xi-on-mac `discovery/notes/FFXiMain.2025-12-26.config-options.txt`.
      UNBLOCKED 2026-11-26: real cnf.dat files are on the VM install. Checked over vm-exec: USER holds folders 1, 9,
      27, c9f74c and d2d0a7, and cnf.dat is in each one listed. Copy one with scp win11:.
- [ ] **Help Desk** (Q&A, Primer, Mentor Search, GM call, mentor toggle). BLOCKED ON JASON (server
      decision): the server's 0x0D3 faq_gmcall, 0x0D4 faq_gmparam and 0x0D5 ack_gmmsg handlers only log "Not
      implemented" (c2s/0x0d3..0x0d5), so a client that sends them gets nothing back. Implementing them is
      server work on his LandSandBoat fork. The mentor toggle is a 0x0DC config flag and can be done
      client-side alone.
- [ ] **Unstuck** (Help Desk rescue). BLOCKED ON JASON (server decision): the server's 0x0F0 rescue handler
      logs "Not implemented" and does nothing (c2s/0x0f0_rescue.cpp).
- [x] **Current Time** (`/clock`). DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen): "Vana'diel:
      Lightningday, 1514/04/28 13:43, Last Quarter (45%)" and "Earth: 2026/10/09 05:40:09"; the hour matches
      the client's clock readout (hour=13). The moon is the server's own formula (vana_time.h, 84-day cycle,
      percent and waxing/waning). The wording is ours; retail's lines were not found in the tables.
- [x] **Current Time: on-screen clock toggle.** DONE 2026-10-09, VERIFIED IN GAME: /clock on puts the
      Vana'diel day and time under the location ("Darksday 10:16" while the clock read hour 10), /clock off
      hides it, and plain /clock still prints the full time.
- [ ] **Communication > Friend List** and Messages. missing. Retail runs this through PlayOnline;
      LandSandBoat has no friend packets, so this needs a server-side design before client work.
      BLOCKED 2026-10-10 on a server decision (Jason's): no friend or message packets exist to build on.
- [x] **Communication > Online Status** (`/online`, `/away`). DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen):
      /away set chars.settings to 2 and /online cleared it to 0, both through 0x0DC. (The old "built" note
      was wrong; nothing sent it before today.) /invisible is a GM command, not a player flag, and is left
      out.
- [x] **Communication > Emote List.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen): opening Emotes sends
      0x119 and refreshes as the 0x11A reply lands; the server reported job emotes 0x3F (WAR, MNK, WHM, BLM,
      RDM, THF), exactly the six job gesture key items in chars.keyitems (1738 to 1743), and the page greys
      the rest. No chairs unlocked (0x0), so chair emotes are not listed yet.
- [x] **Blacklist.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen): Blacklist (main menu, or /blacklist
      add|delete <name>) asks for the list on open (0x03C, reply 0x041), adds by typed name and removes by
      picking (0x03D, reply 0x042). Adding Zzshekashi wrote char_blacklist (30, 32); a fresh login listed
      the name from 0x041, and removing it emptied the table again.
- [x] Hide blacklisted players' chat. Built 2026-10-09: say, shout, tell, emote and yell lines from a name on
      the blacklist are not added to the chat log (ChatStd). BLOCKED for verification: it needs a second
      player to talk while one of ours watches, and only one client may run at a time.
      VERIFIED IN GAME 2026-10-10 with one client after all (Zzthenenfen): "/blacklist add Zzthenenfen"
      (the server's reply puts the name in WorldState.Blacklist), then a tell to herself printed only the
      outgoing ">>Zzthenenfen : hidden test"; the incoming copy was dropped. After "/blacklist delete" the
      same tell printed both lines, "Zzthenenfen>> shown test" included. Her blacklist is empty again.
- [x] **Shut Down and Log Out.** VERIFIED IN GAME 2026-10-09 (Zzthenenfen): typed /logout (and /shutdown, the
      same path) now runs the graceful logout the menu and window close use: a 90-second session ended at 56
      seconds, 0x0E7 went out, and accounts_sessions cleared once the server's 30-second timer ran out.
      Neither command existed before; only the menu, the HUD button and window close did. Instant logout in
      a Mog House is the server's call and was not exercised.

### 4. Player actions (the 0x01A action packet)

Already sent: Talk, Attack, Cast, Attack off, Weaponskill, Job ability, Home point menu, Assist, Raise
menu, Shoot, Dismount, Tractor menu, Mount. Never sent:

- [x] **Call for help** (`0x05`). /callforhelp sends it 2026-10-09; the server answered "You cannot call for
      help at this time", which is its reply when the monster you are fighting holds no enmity toward you.
      Left: see it accepted, which needs a mob that has actually engaged the character.
      VERIFIED IN GAME 2026-10-10 (Zutu, WHM 1, moved to East Sarutabaruta for it and put back): auto-engaged a Tiny
      Mandragora, traded blows, then /callforhelp: "Zutu calls for help!" (Zzthenenfen's level 32 one-shots every
      monster there, which is why her earlier try was refused).
- [x] **Fishing** (`0x0E`), plus the rest of the fishing exchange.
      DONE 2026-10-10, VERIFIED IN GAME (Zzthenenfen, Windurst Waters canal; Bamboo Fish. Rod and 12 Little
      Worms given with !additem under GM level 1 for one run, back to 0 after): /fish (and Gathering > Cast)
      casts, sends the hook check (0x110 mode 2) 4.5 s later, and when the server answers with 0x115 the
      fight runs in MainFishing.cs: an arrow (left/right) every arrow_delay TENTHS of a second, the
      matching arrow key takes arrow_damage from the fish, a miss or wrong key gives back arrow_regen, it
      regains regen each second, and the time limit ends it; the result goes back as mode 3 (para 0 with
      the fish's special when caught, 300 when time ran out, 200 for Esc). The fight is our own rendition
      of retail's mini-game over the server's numbers. VELLICHOR_FISHAUTO=1 presses the right arrows for
      tests. Live: "You didn't catch anything." when nothing bit; "Something caught the hook!", fight, "You
      lost your catch." when the arrows were read as whole seconds (unwinnable); after the fix, "Zzthenenfen
      caught a rusty bucket!" and "Zzthenenfen caught a rusty subligar!" (two catches went back first,
      "cannot carry any more items": a full bag). Found on the way: 0x027 TALKNUMWORK2 was read as 0x036
      and lost its numbers and name ("Caught item#0"); it has its own parser now (numbers at 16, names at 32
      and 64) and VELLICHOR_DIALOGTEST checks it. The old Gathering rows (check hook after a bite, give up
      as para 0) did not match the server's flow and were removed.
- [x] **Change target** (`0x0F`). DONE 2026-10-09: switching targets while engaged sends it, so the server
      swings at the new one. Without it the auto-attack stayed on the old target.
- [~] **Chocobo digging** (`0x11`), and `0x02F dig` (the dig animation) is not parsed. 2026-10-09: /dig
      sends it (EntityBridge.ChocoboDig). Seen live mounted: the server answered "You don't have any
      bunches of gysahl greens.", its own check before digging. Left: a dig with greens, and 0x02F.
      2026-10-10, VERIFIED IN GAME (Zzthenenfen on her chocobo; two greens given with the server's
      !additem under GM level 1 for one run, back to 0 after): the first digs right after mounting were
      refused ("You must wait longer", the server's dig delay); with 30 s between, both digs went through,
      "You dig and you dig, but find nothing.", and both greens were used. 0x02F is parsed now
      (WorldState.DigEntity / DigSerial) and reached the client each time. Left: the dig motion. The
      chocobo model's clips are idl0 res0 run0 sy00 sy10 sy20 wlk0, none named for digging; MountTick
      plays a "dig"/"dg" clip for two seconds when one exists, so the motion needs finding (perhaps the
      sy clips, or a separate motion file).
      2026-10-10: rendered the chocobo (ROM/3/60, VELLICHOR_MODELANIM): in sy10 its body drops right down, head
      low, against idl0 standing; sy00 bends into it and sy20 rises out, so sy is the dig. MountTick now plays
      sy1 for the dig's two seconds. Built, NOT seen in game (a dig needs greens, so GM level 1 for !additem).
      IN GAME the same day (Zzthenenfen: one bunch of greens via !additem at GM level 1, back to 0; the three
      bronze ingots from the synth tests removed to make room): after the dig delay ("You must wait longer"
      at 36 s), "You dig and you dig, but find nothing." and the capture shows the chocobo in sy10 for the dig
      (363 frames) between idl0. UNBLOCKED 2026-11-26: compare a chocobo dig in the retail client in the VM.
- [x] **Ready to resurrect** (`0x14 SendResRdy`). The server uses it to respawn the NPCs and mobs around a
      client that has lost them, which is worth having as a resync. 2026-10-09: sent once after every zone
      load finishes drawing, and on /resync (EntityBridge.ReadyForEntities). Seen live: accepted without a
      warning, followed by the conquest update that the server's info sync sends.
- [x] **Blockaid** (`0x18`). DONE 2026-10-09, VERIFIED IN GAME: /blockaid on|off|toggle, and the server
      answered "Blockaid activated." then "Blockaid canceled."
- [x] **Quarry** (`0x15`), **Sprint** (`0x16`), **Scout** (`0x17`). Nothing to do client-side: the server's
      0x01A handler falls through all three with an empty case, so sending them does nothing at all.
- [ ] **Monster skills** (`0x19`, Monstrosity).
      BLOCKED 2026-10-10 with Monstrosity (Extended job systems item): a Monipulator's skills need a working MON
      character, and the deployed server sends its look as 0; see there.

### 5. Text commands and smaller systems

- [x] **`/check` another player's equipment.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen checking an
      XiHeadless bot, Zenku, standing four yalms away in Windurst Woods). 0x0C9 arrives in two shapes told
      apart by OptionFlag@10: 0x01 the general page (jobs@34, their levels@36, master level@39, linkshell
      name@16) and 0x03 the gear (EquipCount@11 then that many 28-byte entries, ItemNo@+0 and the slot
      @+2). Both are parsed, and /check on a player opens a Check page that fills in as they land. It read
      "Job: MNK1 / WAR1" and "Head Ahriman Cap, Hands Dream Mittens, Feet Noble Poulaines", which is
      exactly what the bot was wearing. One fix on the way: Allegiance (1 = player) only ever arrives on
      0x00E, which the server does not send for players, so the client had no way to tell a PC from a mob.
      0x00D now sets Entity.IsPc.
- [x] **`/random`.** DONE 2026-10-09, VERIFIED IN GAME: 0x0A2 out, and the server's roll came back as "Dice
      roll! Zzthenenfen rolls 660!". That needed 0x009's arguments, which travel as text in Data@13 ("Para0
      5" numbers, "string2 Name" strings) and were ignored, so every 0x009 message with arguments printed
      without them; they are parsed now, and the d_msg code 1C <slot> reads a string argument.
- [x] Seated pose. We drew nothing for sitting: the server's animation in 0x037 (33 resting, 47 /sit, 63 to 83
      a chair) was read but no pose followed it. The player now holds the seated clip (si) while it says so.
      VERIFIED IN GAME 2026-10-09: /sit sat Zzthenenfen down and the second /sit stood back up.
- [~] **`/sitchair`.** 0x113 is sent (/sitchair [n], /sitchair off) and the server takes it; the character
      sits, but on the ground: the chair prop and the chair motions are in files not loaded yet.
      2026-10-10: the chair motions are merged now (ce0-6 in the race's emote files), and animations 63 to
      83 pick ce0 before si for the player (Main.cs) and others (EntityRenderer). SEEN LIVE 2026-10-10
      (Zenku, new @clip hook): before, "player 'idl0' status 0"; after /sitchair, "player 'ce00' status
      63", and the shot (/tmp/chair.png) shows a cross-legged chair pose, hands on the knee, seated on
      nothing. Still open: which ce clip goes with which chair id, and the chair prop model.
      UNBLOCKED 2026-11-26: the server's chairs are animations 63 to 83 (21) against seven pose clips (ce0 to
      ce6), and no source here names the chair props' model files. A few chairs in the retail client in the VM, or the
      chair table in FFXiMain_u.dll, pin both and the pose.
- [x] Other entities seated. Built 2026-10-09: the animation byte (0x1F of 0x00D/0x00E) is read into
      Entity.Animation and the renderer holds the seated clip for 33, 47 and 63 to 83; the live readout
      lists "seated:Name(47)". Not seen yet: the one seated NPC in the Windurst tables (Nokkhi Jinjahl, Port
      Windurst) was not spawned when Zenku stood there, and another player sitting needs a second client.
      VERIFIED IN GAME 2026-10-10 (Zzthenenfen moved beside Dabido-Sorobido, Windurst Waters, a spawned
      animation-47 NPC found through npc_list): the readout, which now names the clip, listed
      "seated:Dabido-Sorobido(47,si20)" in every frame after the first, so the sitting clip plays (FindClip
      would fall back to idle without one). The first frame showed run0 once, at spawn. Another player
      sitting still needs a second client.
- [x] **`/jump`.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen, close-up frames): 0x11D goes out with our
      id and index, the server's 0x11E echo names the jumper's ActIndex, and the jmp clip plays on that
      entity or on us; a frame half a second after showed the character in the air, the next back down.
- [x] Armour models 1 to 29 drew one model off, and model 1 drew nothing. Zzthenenfen's torso was missing:
      the Leather Vest is body model 1, and data/models/model-dat-paths.json sent model 1 to a 256-byte
      stub on the belief (2026-09-21) that 1 is a shared "none" model. Model ids from the server's
      item_equipment prove otherwise: 3 is the hooded Tunic, and the hooded robe is base + 3, not base + 2;
      gear that shares a mesh has identical file sizes, and those runs sit at base + id in every race (the
      cloaks at 10 and 11, the harnesses at 14 to 16, the scale mails at 26 to 28). FIXED 2026-10-09 for
      body, hands, legs and feet, ids 1 to 29 (30 and up unchanged, keeping the Mithra Savage set at 31
      right). VERIFIED IN GAME: Zzthenenfen now wears the Leather Vest. Offline renders by model id agree
      with the item names (hands 2 gauntlets, hands 3 mitts, legs 1 leather trousers, feet 2 plate
      leggings). data/models/README.md records the evidence.
- [x] Hume hands, legs and feet may carry the same one-low labels as the Hume body table did (found
      2026-10-10 while fixing body). Check with the RSE pieces, which are model 31 in every slot.
      2026-10-10: confirmed and fixed at 30 and 31 (Hume male and female): 31 drew the red Judge's
      pieces and 32 the Custom ones; Elvaan legs at 31 drew the white Magna, so only Hume is off. After the
      fix 30 renders a matching red Judge's suit and 31 a matching Custom suit (/tmp/fslot.png). Left:
      past 31 these tables are sparse and the shift is unproven (hands has an entry at 46, an id no item
      uses, right where 45 is expected). Needs per-id renders checked against item names, like body got.
      2026-10-10, DONE by cross-checking every table against AltanaViewer's per-race equipment lists
      (DatViewer/List/PC/<race>/<slot>.csv: file path and item name), joined to the server's model ids
      through Windower's item names (res/items.lua) and item_equipment. An id changes only when every Altana
      row for it names one file, and model id 0 is skipped. 2,364 entries changed or added across all races
      and slots. The big ones: body for Elvaan female, Tarutaru, Mithra and Galka was labelled one low from
      id 50 up (about 255 entries each), and head for every race skipped no file for the unused ids 3 and 8,
      so heads from 4 up were one or more off (26 to 28 entries each). Hume hands 45 had the same one-low
      label (Elvaan's purple Neit's Cuffs pair drew at Hume 46) and was fixed by hand first; Altana agrees.
      Seen offline: head 3, 4, 5 files are a metal headband, a mask band and a leather helm, matching
      Altana's hachigane, iron mask, lizard helm; body 111-113 on Elvaan female and Galka now draw the red,
      green and blue nation Aketons. VERIFIED IN GAME: Zenku (Elvaan female) given a Federation Aketon
      (body model 112) drew the green Windurst coat (/tmp/aketon.png).
      Weapons too (tools/model-table-altana.py now covers Main, Sub and Range): 947 more entries. The worst
      were sub and ranged, about 20 ids each pointing 18 to 20 files away: sub 25 (Kite Shield) drew the
      Darksteel Buckler's file and ranged 25 (Boomerang) drew a bow. Not checked by eye: an offline shield
      render shows the shield edge-on.
- [~] Armour model ids 30 and 31. A file drops out of each block between 29 and 31 (Savage at 31 is
      base + 30), so 30 (Judge's Cuirass) may draw the wrong mesh, and whether every race drops it in the
      same place is not checked. (Head was checked and already maps base + id: 1 bandana, 2 sallet.)
      2026-10-10, FIXED AND SEEN OFFLINE: the races differ. Rendering ids 31 and 32 per race, Elvaan,
      Tarutaru, Mithra and Galka show their RSE top at 31 (the drop is real for them), but Hume male and
      female show the Judge's Cuirass at 31 and the RSE top at 32: the Hume blocks have no drop, and every
      Hume body entry from 30 up was labelled one low (checked at 31-36, 44-52). Races 1 and 2 now take
      the entry of id + 1 from 30 up (details and the few removed entries in data/models/README.md).
      After: male 30 Judge's Cuirass, 45 Justaucorps, 51 Toci's Harness, 62 Crimson Scale Mail, 200
      Shadow Breastplate, female 31 Custom Vest (/tmp/vcmp.png). No test character wears Hume body gear
      from 30 up, so nothing to see live without changing someone's gear.
      UNBLOCKED 2026-11-26: equip Hume body gear from 30 up on a test character, and compare with Windower's
      DressUp addon, installed in the VM, on the retail client in the VM.
- [x] **`/translate`** and **`/itemsearch`.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen). `/translate
      <word>` sends 0x02B and `/itemsearch <name>` sends 0x02C. The server logs both verbatim, which is the
      whole proof available: it parses them and answers nothing. Its log read "GP_CLI_COMMAND_TRANSLATE:
      Not implemented. FromIndex: 1, ToIndex: 1, Name: hello" and "GP_CLI_COMMAND_ITEMSEARCH: Not
      implemented. Language: 1, Name: Bronze Sword", so both arrived with the right fields in the right
      places. Nothing more can be built client-side until the server answers.
- [x] **`/nominate`, `/propose`, `/vote`.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen). All three
      send; the server logs each and implements none. Kind in 0x0A0 is the channel the proposal is
      announced on, not the kind of proposal: 1 party, 2 linkshell, 3 linkshell 2, 5 say, 6 shout, and the
      server rejects anything else ("0 not a valid GP_CLI_COMMAND_SWITCH_PROPOSAL_KIND value" is what the
      first attempt earned). /nominate goes out on party, /propose on say. Its log read
      "SWITCH_PROPOSAL: Kind: 1, Str: Zzshekashi" and "SWITCH_VOTE: Index: 0, Name: Zzshekashi".
- [x] **`/partyrequestcmd`.** missing. `0x11C party_request`. 2026-10-09: closed, nothing to do client-side: LandSandBoat does not
      implement it (0x11c_party_request.cpp only logs "Not implemented"). Revisit if the server gains it.
- [x] **`/jobmasterdisp`.** DONE 2026-10-09, VERIFIED IN GAME: /jobmasterdisp off set chars.job_master to 0
      and /jobmasterdisp on back to 1 (0x11B).
- [~] **Assist channel** (mentor feature). `/assist thumbsup|warn|mute|unmute <name>` sends 0x0B7 and the
      server's validator accepts the kind, then refuses the packet because the feature is switched off:
      "Invalid GP_CLI_COMMAND_ASSIST_CHANNEL packet from Zzthenenfen: Assist Channel is not enabled".
      BLOCKED ON JASON (server setting): main.ASSIST_CHANNEL_ENABLED has to be true before the thumbs-up,
      warning and mute paths can do anything.
- [x] **Battlefield extra data** (BCNM and similar timers and info). missing. `0x112 battlefield_req`
      never sent, `0x075 battlefield` not parsed. 2026-10-09: closed, nothing to do client-side: LandSandBoat does not
      implement it (0x112_battlefield_req.cpp only logs "Not implemented"). Revisit if the server gains it.
- [ ] **Chocobo racing.** missing. `0x09B chocobo_race_req`.
      2026-10-10: upstream LandSandBoat now answers 0x09B (kind 1 toteboard -> 0x073 CHOCOBO_TOTEBOARD with
      grade, race number and odds; kind 2 entrant list -> 0x074 CHOCOBO_LIST in four modes: race weather,
      entrant stats, names, end), with the data coming from the zone's Lua board. The opcode table taken
      from our server knows 0x069 only, and the server runs Jason's own image (ghcr.io/jasonpulse/xiserver),
      the same build that never sends 0x08E. BLOCKED ON JASON: a server update past those commits before a
      client side can be checked against anything.
- [x] **Private instances / dungeon parameters.** missing. `0x0D8 dungeon_param`. 2026-10-09: closed, nothing to do client-side: LandSandBoat does not
      implement it (0x0d8_dungeon_param.cpp only logs "Not implemented"). Revisit if the server gains it.
- [ ] **Extended job systems** (job-specific extras such as Monipulator / job extension data).
      missing. `0x102 extended_job` never sent, `0x044 extended_job_mon` not parsed.
      2026-10-10, stale in part: 0x102 is sent for BLU set spells and the automaton's head, frame and
      attachments (verified in game 2026-10-09) and 0x044 is parsed (WorldState extended job data). Left:
      Monstrosity (Monipulator), which needs the server's Monstrosity flow and the Feretory.
      2026-10-10, Monstrosity tried live. Jason's server has it on (/server/settings/main.lua ENABLE_MONSTROSITY
      = 1) and the GM command !monstrosity (level 1) toggles a character into MON and back. Built for it: job 23
      reads MON (the HUD's own job table merged into GameData.Job, which gained MON), and a GrapIDTbl whose
      slot 8 is 0xFFFF is now read as a whole-body model id (GrapLook, one decoder for 0x00A, 0x051 and 0x00D;
      the same form carries costumes). BLOCKED on the server: in all three packets the deployed server sends
      the Monipulator's look as 0 (XI_DEBUG: "GrapIDTbl 00000010...FFFF"), though master's monstrosity.cpp
      sets the rabbit's 0x010C on load and zone-in, so the deployed build may differ; changing the server is
      Jason's call. CAUTION for tests: changing job to MON unequips every piece of gear and returning does not
      put it back; /tmp/velscripts/restore-zz.sh restores Zzthenenfen's gear, look, GM level and removes her
      char_monstrosity row (done after each of the three trips today).
- [x] **World passes.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen). `/worldpass [1-4]` sends 0x01B
      (1 begin, 2 confirm, 3 and 4 the same paid in gil) and 0x059 is parsed. The server minted pass
      '0836657533' with 1 left and 167 days on it, which the client read back out of WorldState.
- [x] **Guild purchase and sale confirmations.** The stock requests (`0x0AB`, `0x0AD`) were already being
      sent; that half of this line was stale. `0x082 guild_buy` and `0x084 guild_sell` are now parsed:
      ItemNo@4, the stock the guild has left@6, how many moved@7. The parse also writes the new stock back
      into the open list so the page updates. UNVERIFIED: needs a guild shop with stock and the gil to
      trade at it.
      2026-10-11, IN GAME (Zzthenenfen staged at Shih Tayuun, Windurst Woods bonecraft): talking to her sends 0x086
      (open state 0 at Vana'diel 21:00, 1 at 23:00) and Guild shop's request got a 0x083 with 3 rows (stat 128),
      but the menu showed "(nothing listed)": it built its rows once on open, before the reply. FIXED:
      GuildShopMenu refreshes live like the RoE menu. Left: buy one item while the guild is open (it reopens at
      08:00), then restore her position (116, -41.819, -5.057, -496.105) and gil (5164).
      PURCHASE VERIFIED IN GAME 2026-10-11 (Vana'diel 09:00, open state 0): the list read "Sheep Tooth 150g stock
      240/240 | Seashell 90g stock 240/240 | Bone Arrow 9g stock 160/240"; picking Sheep Tooth sent 0x0AA and the
      0x082 reply parsed as "bought 1 of 882, 239 left"; the DB showed gil 5164 to 5014 and item 882 in slot 27.
      Restored after (tooth deleted, gil 5164, position back in East Sarutabaruta). The page now stays open after
      a trade so the stock updates in place (it went back to the main menu).
      SALE VERIFIED IN GAME the same morning, after three bugs it found:
      (1) a list over thirty wares comes in several packets (Stat 0x40 first, then 1, 2..., 0x80 added on the
      last) and the parser cleared the list on each one, keeping 29 of the bonecraft guild's 59; it now clears
      only on the first (DIALOGTEST "a guild list in two packets keeps both (got 32)" PASS; live 30 then 59).
      (2) a sale sent slot 0, and this server checks the item in the named slot against the id, so it logged
      "attempting to sell an invalid item to guild vendor!" (map log); the sale now names the stack's real
      slot through WorldState.FindItem, the one item-location lookup now shared by gear sets, lockstyle and
      item use (three copies merged; item use rerun in game after: /item "Silent Oil" <me> printed "Zzthenenfen
      uses a pot of silent oil." and slot 13 went 12 to 11, put back).
      (3) a guild whose stock of the item is full takes nothing and answers nothing (a Seashell at 240/240).
      Then, with one Sheep Tooth given on the test DB (the guild at 239/240): "sell item 882 x1 slot 27",
      "sold 1 of 882, 240 left", the page still open reading "Sheep Tooth 50g stock 240/240", gil 5164 to
      5214. Restored after: gil 5164, the tooth gone, position back in East Sarutabaruta.
- [x] **Event work parameters.** `0x05C` (eight numbers) and `0x05D` (nine numbers and four 16-byte
      strings) are parsed into WorldState.EventParams and EventStrings. UNVERIFIED: only an event that
      asks for parameters sends them, which needs the event VM to drive.
      2026-10-10: verified since through the event VM: the home point's teleport menus take their numbers from 0x05C
      replies (event VM item (c), seen in game), so the parse is exercised end to end.
- [~] **Event registration with NPCs.** `0x0BF` is parsed (Result@6, ActIndex@12) into
      WorldState.RegistrationResult. UNVERIFIED: only an entrance NPC (a battlefield or instance door)
      sends it.
      BLOCKED 2026-10-10: only a battlefield or instance entrance sends 0x0BF, and entering one needs an orb or key item
      and a fight the test characters are not set up for; a GM grant of those is Jason's call.
- [x] **Previously-entered zones** list. DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen). 0x008 arrives
      in the zone-in burst and carries a 48-byte bitmap, one bit per zone id. Parsed into
      WorldState.ZonesVisited: 23 zones for this character, starting 0, 2, 100, 102, 103, 104, 105, 108,
      109, 110, 115, 116, which matches a character who has only been around Windurst.
- [x] **Server text fragments.** DONE 2026-10-09, VERIFIED IN GAME (Zzthenenfen). `/servmes` sends 0x04B
      (Command 1 first chunk, Kind 1 server message, Language 2 English) and 0x04D is parsed, appending
      each chunk at its own offset. It printed "21/21 chars: Welcome to LSB on K8s", which is this
      server's login notice. The fishing-ranking kind shares the header and is not read.
- [x] **Party group id.** `/groupid` sends 0x078 and 0x0E1 is parsed into WorldState.GroupId. Solo it
      reads 0, which is also what the server sends (its builder only fills GroupID when PParty is not
      null), so a solo run cannot tell a parsed zero from an unparsed one. Needs a second character in the
      party to prove.
      BLOCKED 2026-10-10: a second character in the party, which the one-client rule rules out without Jason.
      VERIFIED IN GAME 2026-10-11 without a second client: a trust gives the server a party too. Zutu solo:
      "/groupid" printed "[party] group id 0"; after casting Shantotto (group table 2 entries) it printed
      "[party] group id 47", Zutu's own character id, which is the party id the server keys on. The trust went with the logout.
- [x] **Equipment-system zero state.** missing. `0x00F clstat`. 2026-10-09: closed as not needed. The
      server's handler does nothing (0x00f_clstat.cpp: "no direct response"; LandSandBoat's note theorises
      it reports client lag in stat[0]), so sending it changes nothing on this server.
- [x] **GM commands** (for GM characters). missing. `0x01E gm`, `0x01F gmcommand`. 2026-10-09: 0x01E is
      retail's /vol (volunteer), not a GM tool: the text goes to the onPlayerVolunteer Lua hook, empty on
      this server. /vol <text> now sends it (EntityBridge.Volunteer); seen live, accepted without a
      warning. 0x01F is not implemented by LandSandBoat (it only logs it), so it is not sent; GM commands
      on this server are "!" chat lines, which already go out as chat.
- [ ] **Identify `0x01C`.** LandSandBoat's own enum labels this client packet "unknown". Find out whether
      the retail client sends it before deciding it doesn't matter.
      2026-10-09: LandSandBoat only logs it (0x01c_unknown.cpp): ActIndex of the local player@4 and a u32 that
      is always 1@8.
      UNBLOCKED 2026-11-26: run the retail client in the VM against the server and watch the server log for 0x01C.

### 6. Client systems with no packet

- [ ] **Chat:** every mode (say, shout, yell, party, linkshell, LS2, tell, emote, unity), auto-translate,
      two log windows, filters and colours per channel. partial; verify each mode in game.
      2026-10-10, IN GAME (Zzthenenfen, Windurst Waters): say, shout, yell and a tell to herself (both the
      ">>" and the incoming line) sent and printed in their modes. Fixed: /em had no command (retail's
      free-text emote, channel 8; now "Zzthenenfen waves a test" in emote mode), /unity had none (channel
      33, now sent; the server answered "You are not participating in Unity chat.", her state), and unity
      lines had no log mode (Windower's 211 own / 212 others, now mapped). Also new: retail's named emote
      commands (/wave, /bow, /dance2 ... the server's whole xi.emote list, one GameData.Emotes table that
      the Emotes menu now lists too): "Zzthenenfen waves.", "bows.", "performs an elegant waltz." Left:
      party, linkshell and LS2 echo locally even with no party or pearl worn (the server sends our own
      line back for none of them); retail behaviour there needs checking; and two log windows.
      UNBLOCKED 2026-11-26: /p and /l with no party or pearl in the retail client in the VM answers it.
      2026-10-10, two log windows BUILT: ui.log2 opens retail's second window (movable as "chat2", fades
      with the first) and chat.log2.<category> sends a category there; unset, the eight battle categories
      go to it. One renderer (GameHud.RenderLog) draws both windows. Seen offline with party and tell routed
      over: "(Lola) on my way to camp" and "Zeke>> you around later?" moved up, the rest stayed
      (/tmp/log2c.png). IN GAME (Zenku vs a Hill Lizard, ui.log2=1): hits, misses and the critical in the
      upper window, skill-ups and system lines in the lower (/tmp/log2live.png). Left: the party and
      linkshell echo question above.
- [x] **Macro execution** with the retail syntax. DONE 2026-10-09: /wait n inside a macro holds the rest of
      its lines for n seconds, and spell targets accept <me>, <p0> to <p5>, <t> and <bt> (one resolver,
      ResolveTargetToken; CastSpell now goes through CastSpellOn instead of repeating its targeting).
      VERIFIED IN GAME (Zutu with Shantotto): a macro of /ma "Cure" <p1>, /wait 3, /echo cast Cure on
      Shantotto and printed the echo three seconds later. /ja and /ws take the same tokens (UseAbility goes
      through the new UseAbilityOn): "/ja "Provoke" <t>" gave "Zzthenenfen uses Provoke on the Savanna
      Rarab." <st> and <stpc> on /ma open the sub-target picker (you and the party): "/ma "Cure" <st>" then
      picking Shantotto cast Cure on her. Left: <stnpc> (non-player sub-target) and <st> on /ja and /ws.
      2026-10-10: the rest was already wired (SubTargetMenu.ScopeFor maps <stnpc> to non-players; /ja and /ws open the
      picker too). VERIFIED IN GAME (Zzthenenfen): "/ja "Provoke" <stnpc>" listed "Savanna Rarab 9y | Tiny Mandragora
      15y | ...", picking the rarab gave "Zzthenenfen uses Provoke on the Savanna Rarab."
- [x] **Sub-target cursor** (`<st>`, `<stpc>`, `<stnpc>`) and target cycling. partial.
      DONE 2026-10-10: one SubTargetMenu for every action, scoped like retail's tokens: <stpc> you, the
      party and players within 30 yalms, <stnpc> NPCs and monsters within 30, <st> both, nearest first.
      /ma, /ja and /ws all take the three tokens (only spells took <st>/<stpc>, and only you and the
      party were offered; <stnpc> did nothing). VERIFIED IN GAME (Zzthenenfen, East Sarutabaruta): "/ja
      Provoke <stnpc>" offered Tiny Mandragora 6y, Ramblix 17y, Field Manual 19y, Savanna Rarab 22y, Taby
      Canatahey 25y, Signpost 28y; "<stpc>" offered only herself. Offline (VELLICHOR_MENU=subtarget, all):
      Zenku, the party with the away member greyed, then the others by distance (/tmp/st_c.png). Tab
      target cycling was already there.
- [~] **Keybinds** matching retail defaults, plus rebinding.
      2026-10-10: the defaults had Target and the hotbar palette both on plain Tab, and Match takes the
      first binding, so one of them never fired. The palette is now Ctrl+Tab, and KeyBindings.DefaultClashes
      lists any two defaults on one key; DIALOGTEST fails on a clash and passes now ("default key bindings
      do not clash (none)"). Still to see in game: Tab targets and Ctrl+Tab flips the palette.
      IN GAME 2026-10-10 (Zzthenenfen): Tab targeted the Signpost and Ctrl+Tab logged "[hotbar] palette 2". Two
      fixes on the way: an existing keybinds.cfg written with the old defaults still had the palette on plain
      Tab, and the loader's collision pass unbound it entirely; DedupeCollisions now gives the losing action its
      own default when that is free. And the @key test hook now carries modifiers held with @keydown. UNBLOCKED 2026-11-26:
      retail's own key list is on the Config screens in the retail client in the VM.
- [ ] **Gamepad** with retail-style controls. partial.
      BLOCKED 2026-10-10 for verification: needs a physical gamepad on this machine (Jason's hardware).
- [x] **Camera:** first and third person, lock-on, retail camera modes. unverified.
      2026-10-10: first person added. V (GameAction.FirstPerson, rebindable in Config) toggles it: the
      camera sits at the race's eye height (Tarutaru 0.85, Galka 1.9, others 1.55), looks where the orbit
      points (mouse and arrow keys turn it as before) and the player's own model is hidden. VERIFIED
      OFFLINE with the new VELLICHOR_FIRSTPERSON=1 hook: Zenku's view from her eyes past the tree to the
      demo crowd, no body in frame (/tmp/fp_s.png).
      2026-10-10: lock-on added: /lockon (retail's command) or L (GameAction.LockOn) holds the camera
      behind the player facing the target and turns the player to it while standing; it lets go when the
      target goes. IN GAME (Zzthenenfen, East Sarutabaruta, night): "/target Savanna Rarab" at 21.7 yalms
      then /lockon swung the view so the rarab and its ring sit dead ahead past her (/tmp/lock_s.png).
      Left: retail's other camera modes, if any are wanted beyond these.
- [ ] **Cutscene playback** through the event and schedulor packets. missing (see section 1).
      2026-10-10: the same work as the event VM's item (e) in section 1, which now plays entity and zone
      schedulers (0x2C, 0x2D, 0x038, 0x039) and turns NPCs (0x1E, 0x4A, 0x79); camera, the waits and effect
      opcodes are what is left there. Tracked there rather than twice.
      UNBLOCKED 2026-11-26: camera moves come from FFXiMain_u.dll, effect sounds from the VM install.
- [ ] **Sound effects and music**, with separate volumes. partial; `0x05F music` is parsed, playback and
      SFX unverified.
      2026-10-17: music plays in game with its own volume (see "Ambient sound, music, SFX"); effects are next.
      The old block note ("files only Jason has") was wrong: they are on the VM install.
- [ ] **Nameplates, AoE indicators, damage numbers, party and timer displays** as retail shows them.
      unverified.
      UNBLOCKED 2026-11-26: "as retail shows them" is a side by side with the retail client in the VM. Each of these exists and
      is verified against the server (see their own items).
- [x] **Screenshots.** DONE 2026-10-09, VERIFIED IN GAME: /screenshot saves the frame to
      user://screenshots/vellichor-<date>-<time>.png and says where in the chat log (a 2.5 MB PNG was
      written in a live session). Left for later: a key binding for it.
- [ ] **Graphics:** see "Graphics upgrade" above.

      2026-10-10: an index only; the Graphics upgrade items carry their own states (most AWAITING Jason's eye).
### 7. Look and feel (aesthetic)

These have no packet, so `tools/retail-parity.py` can't see them. They rank below sections 1 to 6.

**The bar is the capability, not retail's form.** We aim for retail parity unless we have a reason not to,
and much of our UI is already more flexible than retail's: every HUD panel can be moved, scaled and faded,
with a saved layout and an edit mode (`Controls/HudLayout.cs`), and keys are rebindable
(`Controls/KeyBindings.cs`). So each item below closes one of three ways, and the outcome is written on
the item itself:

- **match:** we offer what retail offers
- **covered by our design:** we meet the same need differently; say how
- **skipped on purpose:** we don't do it; say why

The point of the section is that no retail option goes missing by accident. Sources: BG-Wiki's Main Menu
and new-player guide (Config detail), the Square Enix forum's Term Filter thread, and Gamer Escape's
Config page (Font Colors, Effects). Where a source didn't give every choice, the item says to confirm it
in the retail client.

**Start here: 39 of our 44 settings do nothing.** `Controls/ClientSettings.cs` declares 44 keys and the
Settings menu shows them all, but only 5 are ever read: `ui.font_size`, `ui.scale`, `window.width`,
`window.height`, `window.mode`. The rest save to disk and change nothing (checked for literal keys, the
`Key*` constants, and dynamically built keys). Wire each one, or remove it as skipped on purpose; until
then the menu should say so instead of silently doing nothing.

#### Settings already in our menu that change nothing

- [~] **Graphics keys.** `fps_limit` and `vsync` are wired (ClientSettings.ApplyFrameRate, called from
      ApplyWindow). VERIFIED IN GAME 2026-10-09: a run with graphics.fps_limit=37 logged
      "maxFps=37 vsync=Enabled". Still doing nothing: `animation_framerate`, `aspect_ratio`,
      `bump_mapping`, `draw_distance`, `environment_animation`, `footstep_effects`, `gamma`, `mipmapping`,
      `shadows`, `status_icon_style`, `texture_compression`, `weather_effects`. Most of those are the
      graphics-upgrade work above, and each should be wired in the change that adds the feature.
      2026-10-10: environment_animation wired: 0 hides the zone's ambient effects node (ZoneLoader.AmbientEffectsName),
      1 and 2 show it; "[graphics] environment animation off" logged offline in Windurst Woods, but the frames barely
      differ (1.3% of pixels) and the difference is not identified by eye. bump_mapping and texture_compression have
      nothing to act on (no normal maps, textures are decoded raw). footstep_effects and status_icon_style are features
      of their own that do not exist yet; mipmapping needs the per-material filter pass. UNBLOCKED 2026-11-26: what each
      retail option looks like is on the Config screens in the retail client in the VM.
- [ ] **Bump maps exist; wire graphics.bump_mapping to them.** The note above ("no normal maps") was wrong.
      Lead from barjack (Discord, 2026-10-17), confirmed 2026-10-20 by a chunk scan: ROM/309/11.DAT holds 39
      chunks of type 0x5D, the only ones in ROM/309. Payload: "bp" magic, u16 width and height at +4/+6, the
      tag "bump" at +0x10, an 8-char texture name at +0x18, then width*height bytes from +0x20 (one byte per
      texel, values around 0xB2..0xF2, so a height map, not a normal map). Names match zone textures:
      mg_* (Mog House: mg_kabe, mg_bed, mg_frg ...), kei_iwa, kei_kusa, my_iwa02, my_kus06, yuka00, tex_01,
      lamp_k, mine_c01. Steps: scan every ROM folder for other 0x5D chunks, match each to the IMG chunk of
      the same name, derive normals from the height map, and apply only when bump_mapping is on. Verify in
      a Mog House, where most of them are.
      2026-10-22, step 1 done (offline scan, every corpus ROM folder, 0x5D chunks with "bp" magic): 6,666
      bump chunks in 285 DATs. ROM 2,268, ROM2 921, ROM3 1,115, ROM4 944, ROM5 743, ROM9 675, none in
      ROM6/7/8. That matches barjack's second dump (ROM3/4/5/9 CSVs, "ROM6,7,8 have no bump map"). Base ROM
      runs ROM/92/18..51 plus scattered DATs (254/10-15, 258/114-116, 332/103, 342/75-77, 351/60, 354/110,
      355/*). His CSVs pair each bump with a texture DAT by name only; the game's own lookup (which bump
      DAT a zone loads) is still unknown, so step 2 starts there, not with name matching.
      2026-10-23, step 2 lookup found: the bump DAT is file id 39831 + zone id, the same fixed-offset rule as
      the zone's own DAT (ZoneCatalog.FileIdFor, 100 + zone). A sweep of zones 0..255 through the base
      FTABLE gives 89 zones whose 39831+z file holds "bp" 0x5D chunks (100 West Ronfaure = ROM/92/18,
      103 Valkurm = ROM/92/21, 253/254 = ROM/258/115-116), and it agrees with all 85 base-ROM pairs in
      barjack's io_ffxi_zone-1.7 zones.csv. Not yet checked: zones past 255 (his csv hints 84435 + z for some)
      and expansion zones resolved through ROM2..9 (his csv: ROM2/21/67 onward for Cape Teriggan etc.).
- [ ] **Sound keys:** `master`, `bgm`, `se`, `ambient`, `system`, `play_in_background`.
      2026-10-17: master and bgm now drive the music (MainMusic); se, ambient, system and play_in_background
      wait on effects playback.
- [~] **Misc keys.** `camera_speed` (scales both the arrow-key turn and mouse look), `mouse_look_invert`
      and `walk_toggle` are wired; the Walk key now writes walk_toggle back so the choice survives a
      restart. VERIFIED IN GAME 2026-10-09: misc.walk_toggle=1 logged "walk=True" at login, and
      misc.camera_speed=80 came through. Still doing nothing: `auto_sort_inventory`, `auto_target`,
      `region_info`, `ignore_help`, `ignore_invites`, `ignore_trades`; the three ignore flags belong with
      the server's own config flags (0x0DC), not a local setting.
      2026-10-10: region_info, ignore_invites and ignore_trades now do something. Region Info asks for the conquest standings
      on zone load and, once 0x05E lands, prints "Region: <region>, held by <nation>." VERIFIED IN GAME (Zzthenenfen, East
      Sarutabaruta): "Region: Sarutabaruta, held by Beastmen.", which is the server's conquest_system row (region 5, control
      3, beastmen influence 4840). Ignore invites and Ignore trades decline a request before it shows, through the same
      code as the Y/N keys (AnswerInvite, AnswerTradeRequest); NOT seen, as it needs a second player.
      UNBLOCKED 2026-11-26: bot1 or testheal through an XiHeadless brain. auto_target is a server flag already (/autotarget, PlayerConfig.AutoTargetOff), so the local key duplicates
      it. ignore_help has no retail behaviour found to copy.
- [~] **UI keys.** Wired: `chat_opacity`, `log_lines`, `timestamps` (0 off, 1 HH:MM, 2 HH:MM:SS),
      `show_radar`, `show_party_list` in GameHud, and `name_display`, `hp_bar_display`, `target_cursor`
      in EntityRenderer (the player's own nameplate is drawn by Main, so it reads name_display too).
      VERIFIED IN GAME 2026-10-09 two ways: a run with ui.timestamps=2, ui.log_lines=12,
      ui.chat_opacity=40 and ui.show_radar=0 logged every one applied, and a screenshot with
      ui.name_display=0, ui.hp_bar_display=0 and ui.target_cursor=0 has no nameplate over the player, the
      pet or the NPC beside them, where the control shot has all three. Still doing nothing:
      `chat_window_count`, `split_chat_windows`.
      2026-10-10: chat_window_count and split_chat_windows are a second chat window, a feature not built; which modes
      retail splits off by default is a retail check. UNBLOCKED 2026-11-26: open the second log window in the retail client in the VM.
- [x] **Say so in the menu** for any key not yet wired. DONE 2026-10-09. ClientSettings.WiredKeys is the
      one list of keys the client reads, IsWired asks it, and both settings pages mark everything else
      "(not wired)" in the row with a red line in the detail pane saying the value is stored and handed to
      addons and changes nothing on screen. Wiring a key means adding it to that list in the same change.
      Also added VELLICHOR_SETTINGS="key=value|..." which seeds settings for one run without touching the
      player's config, which is how the wired ones above were proved.

#### Chat and message log (retail Config > Windows, Log, Chat Filters, Font Colors)

Ours is one window with five fixed tabs (All, Party, Tell, LS, Say) in `UI/GameHud.cs`. Retail's options,
as capabilities to cover in whatever form suits our UI:

- [x] **Every chat line carries its retail chat mode, and colour, filtering and routing are keyed by it.**
      This is the one design constraint here, and the reason is addon compatibility rather than copying
      retail. In retail one mode number (a colour slot, 1 to 511) decides a line's colour, its filter
      category and which log it goes to, and both addon frameworks speak in exactly those numbers:
      Windower's `windower.add_to_chat(mode, text)`, Ashita's `AddChatMessage(mode, indent, msg)`, and
      the inline `0x1E` / `0x1F` colour codes both of them emit. Battlemod prints with
      modes 121, 8, 4, 6, 122 and 123. If our lines carry the mode, addon output colours and routes
      correctly with no special handling, and our own panel UI can sit on top. Today two numbering
      systems share one byte: our tabs (`ChatLinePasses` in `UI/GameHud.cs`) filter on the server's chat
      types (party 4, tell 3, linkshell 5), while `add_to_chat` stores Windower's colour-slot mode in the
      same field (where tell is 4 and linkshell 6). So an addon's tell-coloured line is filed under
      Party, its linkshell-coloured line under Say, and modes like 121 appear only under All. See
      "Phase 7. Addon compatibility" for the hook work this pairs with.
      DONE 2026-10-10 (state checked in code and in the live logs of this run): every line now carries a
      retail log mode, not a server channel. Conversation through ChatModes (say 9 / own 1, tell 12 / 4,
      party 13 / 5, linkshell 14 / 6, emote 15 / 7, yell 11 / 3, LS2 214 / 213, unity 212 / 211, NPC 150,
      system 200), battle lines through GameData.BattleMode (the live logs show 20, 21, 28, 29, 36, 101,
      110, 122, 129, 131), and add_to_chat stores the addon's mode unchanged. The tabs (ChatLinePasses),
      the colour categories (KindCategory) and the filters (HiddenByFilter, chat.filter.*) all key on
      those numbers, so an addon's tell-coloured line (12) lands under Tell. The client's own notices
      (search results, /chatcolor, /lsrank) moved from 0 to system 200; /echo stays 0, as an unknown mode.

- [~] **Keep battle text apart from conversation.** Retail does it with a second log window plus routing
      of message types (Chat, For Self, For Others, System) per window. Ours could be panels or tabs.
      2026-10-09: a "Battle" tab on the chat window shows only combat and effect lines (retail log modes 20
      to 149 and 160 to 199); All still shows everything. VERIFIED IN GAME: fighting in East Sarutabaruta
      the tab read the hits, defeats, /check results and "You must wait longer", without the /say line.
      Left: retail's second window with per-window routing (Chat, For Self, For Others, System).
      2026-10-11: that line is stale. The second window was built and seen in game on 2026-10-10 (ui.log2,
      chat.log2.<category>, movable as "chat2"; Zenku vs a Hill Lizard, /tmp/log2live.png), recorded under the
      chat-modes entry in section 6.
      UNBLOCKED 2026-11-26: what is left is a side by side with the second log window in the retail client in the VM.
- [ ] **Hide individual message types,** including retail's "Hold", which pins a message at the top for a
      few seconds while the log scrolls fast.
      2026-10-09: the conversation and system filters are wired: chat.filter.say, shout, yell, tell, party,
      linkshell, linkshell2, emote and system hide other players' lines of that retail mode (9 to 15, 214,
      200) in every tab. Seen offline: with party and tell on, the demo log lost "(Lola) on my way to camp"
      and "Zeke>> you around later?" and kept the rest. Left: battle_self, battle_party, battle_other,
      item_drops, exp and sales (their modes are not mapped yet) and retail's "Hold".
      2026-10-10: battle_self / battle_party / battle_other wired, by who acted (the line's actor is you, a
      party member, or anyone else), dropped where the battle line is built since the log keeps only the
      mode; so unlike the conversation filters they do not come back when turned off. IN GAME
      (Zzthenenfen, Tiny Mandragoras): with battle_self on, four swings landed (four [selfswing] 0x028s)
      and none of her hit or defeat lines reached the log, where the run before printed six. Not seen: an
      "other" line kept (each mandragora died before swinging). Left: item_drops, exp, sales, Hold.
      2026-10-10, built, NOT yet seen: chat.filter.exp drops battle messages 8, 105, 253, 371, 372, 718 and
      735 (experience, limit and capacity points and their chains) and chat.filter.item_drops drops 793 and
      794 ("You find ..."), numbers read off probe dmsgfind on the battle table. Needs a fight that pays
      experience (nothing near Zzthenenfen's East Sarutabaruta spot does at 32). Left: sales and Hold.
      2026-10-10: Hold DONE, VERIFIED OFFLINE: chat.hold.<category> (the 15 colour categories, all off by
      default) pins the newest line of that category in a strip above the log for six seconds, in its
      colour, movable as "held" in the HUD editor. With chat.hold.tell=1 the demo's "Zeke>> you around
      later?" sat above the tab row (/tmp/hold_c.png). Left: the sales filter, and seeing item_drops.
      2026-10-10, exp filter VERIFIED IN GAME: with the server's !givexp 100 (GM level 1 for the two runs,
      back to 0 after; 200 exp given, still level 32), filter off printed "Zzthenenfen gains 100
      experience points." and filter on did not; the GM's own reply line stayed in both.
      2026-10-10, sales: the only sale lines we print are the bazaar replies (PacketParsers.BazaarEvent:
      0x108 someone browsing, 0x109 and 0x10A a sale), all mode 0. UNBLOCKED 2026-11-26: in the retail client in the VM, check
      which lines retail's sales filter hides, yours or other players' trade chatter, is not in any source
      we have; wiring it to a guess would hide lines the player wants.
- [x] **Colour per message category,** with a reset to default. Retail can't recolour effect wear-off
      messages; decide whether to copy that limit.
      DONE 2026-10-10: the log's colours are now 15 named categories (say, shout, tell, party, linkshell,
      hurt_self, hurt_other, heal, evade, buff, debuff, resist, battle, system, help) with our defaults,
      each overridable as chat.color.<category> = RRGGBB. /chatcolor <category> <RRGGBB|reset> sets one,
      /chatcolor reset clears all. VERIFIED OFFLINE: party FF0000 and tell 00FF00 turned "(Lola) on my way
      to camp" red and "Zeke>> you around later?" green (/tmp/cc_c.png). IN GAME: the three command forms
      answered "system: #00FFFF.", the usage line, and "Chat colours reset to their defaults." The
      wear-off limit is not copied: nothing here is greyed out.
- [x] **Timestamps:** off, HH:MM or HH:MM:SS, also cycled by `/timestamp` (`min`, `sec`, `off`); retail
      shows them on player communication only.
      2026-10-09, VERIFIED IN GAME: ui.timestamps (0 off, 1 HH:MM, 2 HH:MM:SS) now stamps each line with the
      local time it ARRIVED (it printed the time of drawing, so every line read "now"), only on player
      communication (say, shout, yell, tell, party, linkshell 1 and 2, ours and others'), and /timestamp
      min|sec|off (bare cycles) sets it. Live: "22:03:17 Zzthenenfen : first line", "22:03:25 Zzthenenfen :
      second line", the system lines unstamped.
- [x] **Log size and idle behaviour.** Retail grows and shrinks the log with activity and can hide it
      when idle. Likely covered by our design, since panels can be resized and faded; decide.
      DONE 2026-10-10, VERIFIED OFFLINE: the idle hide is now opt-in, ui.chat_idle_fade (seconds, default 0
      = never): the log fades out that long after its last new line and returns with the next one or when
      the chat box takes focus (GameHud.ChatFadeTick, which also applies ui.chat_opacity live now instead
      of only at start). With 1, a frame five seconds in shows no log, only the tab row (/tmp/fade_c.png).
      Size stays the HUD editor's resize, not activity-driven growth.
- [ ] **Window themes and open/close effects** (retail "Window Type", shared with menus). Likely covered
      by our design or skipped on purpose; decide.
      BLOCKED 2026-10-10: a product decision for Jason (themed window art and open/close effects, or the
      current single style on purpose). In Needs Jason.
- [x] **Term Filter:** hide messages containing words from `prohibited.txt`, with exceptions in
      `allowed.txt`; default off; new messages only.
      2026-10-09: built, NOT yet seen: chat.term_filter (default off) hides another player's line that holds
      a term from user://prohibited.txt unless it also holds one from user://allowed.txt (one term per
      line, case-insensitive). It filters as the log draws, so it also hides older lines, unlike retail's
      new-messages-only.
      VERIFIED OFFLINE 2026-10-10: with "healer" in prohibited.txt the demo log dropped "Vaughnn : {Seeking
      party} Tahrongi Canyon, need healer!"; with "tahrongi" in allowed.txt as well, it was back
      (/tmp/tfcmp.png). The test files were removed after. The older-lines difference stays, by choice.
- [x] **Language Filter:** replace common swear words with `????`. 2026-10-09: chat.language_filter (default
      off) masks a built-in list of common swear words in other players' lines as the log draws them
      (Controls/ChatFilter.cs). VELLICHOR_DIALOGTEST: "what the fuck was that" reads "what the ???? was
      that" with it on, unchanged with it off.
- [~] **Auto-translate phrases** shown distinctly, as retail brackets them. Confirm retail's styling.
      2026-10-09: in players' lines the decoded {Phrase} draws with a green opening brace and a red
      closing one, as I remember retail doing. Seen live: "/say {Hello!} testing {Thank you.}" showed
      both phrases bracketed that way.
      UNBLOCKED 2026-11-26: /say the same phrases in the retail client in the VM and compare.

#### On-screen display (retail Config > Misc, Misc 2, Misc 3)

- [x] **Damage Display:** Screen (flying numbers), Log, or Both.
      DONE 2026-10-09: ui.damage_display 0 both (default), 1 screen, 2 log. VERIFIED IN GAME (Zzthenenfen
      auto-engaging Tiny Mandragoras in East Sarutabaruta): with 0 the log had six "Zzthenenfen hits the
      Tiny Mandragora for 100 points of damage." lines; with 1, none, while "Zzthenenfen defeats the Tiny
      Mandragora." stayed. Screen drops battle lines whose result landed a number (melee, weapon skill,
      magic, ranged, monster skill). VERIFIED OFFLINE: with 2 the demo's floating 128 / 512 / +240 / miss
      are gone (/tmp/dd2.png).
- [x] **Status icons on the party list** and **status timers** (retail Misc 3 "Party Icon Display" and
      "Timer Display").
      2026-10-09: found already built, VERIFIED OFFLINE: party rows draw each member's 0x076 status icons
      (GameHud.PartyRow; three under Vaughnn in the demo), and the own buff bar counts down each effect
      from 0x063 type 9's expiry (VELLICHOR_BUFFTEST=40,43,33,116 drew 45, 12m, 24m and one untimed;
      /tmp/btcmp.png). 0x076 carries no durations, so party icons have no timers, as in retail.
- [x] **Character Models Displayed:** a cap on how many player models draw, for crowded areas.
      2026-10-09: built, NOT yet seen: graphics.character_models (0 = no limit) keeps the nearest that many
      players drawn as models, plus the current target; the rest keep their nameplates
      (EntityRenderer.CapPlayerModels). The offline demo figures are not players, so it needs a crowded
      live spot to see.
      VERIFIED OFFLINE 2026-10-09: the demo's four race figures are now players (IsPc from their look),
      which is what they stand for. With graphics.character_models=2 the nearest two (Elvaan ahead, Galka
      at 2.2) keep their models, Hume and Mithra (4.4 away) drop to nameplates, and the creature and the
      capsule are untouched (/tmp/cm2.png).
- [x] **Nameplates:** retail's name display modes. Our `ui.name_display` exists but is never read.
      2026-10-09: stale: EntityRenderer reads it (0 no nameplates, 1 as retail). Left: retail's finer
      modes (whose names show: everyone, party, none, and the like).
      DONE 2026-10-10, VERIFIED OFFLINE: ui.names.self / party / others / npcs / monsters (default on) under
      the master ui.name_display, one EntityRenderer.NameShown for ours and everyone else's; the current
      target always keeps its name. With others and self off, Zenku, Galka and Mithra lost their names
      while the party members Hume and Elvaan, the creature and the capsule kept theirs (/tmp/nm_c.png).
- [ ] **Sub-target cursor and AoE indicators** (Misc 3). Our `ui.target_cursor` is never read.
      2026-10-09: stale: EntityRenderer reads it (0 hides the ring under the target, 1 draws it). Left:
      AoE indicators.
      2026-10-10: the sub-target half is built (<st>, <stpc>, <stnpc> open SubTargetMenu from macros and
      commands). For the AoE half, what retail's AoE indicator draws (a ring on the ground, marks on
      the party list, or both) is not written down in any source checked; UNBLOCKED 2026-11-26: one look with the option on in
      the retail client in the VM decides what to build.
- [x] **Macro palette display** (Misc 2).
      DONE 2026-10-10: ui.macro_palette 1 always shown (the default, as before), 2 only while Ctrl or Alt is
      held (retail's behaviour), 0 hidden; the keys fire their macros either way (GameHud.PaletteTick).
      VERIFIED OFFLINE: with 2 and nothing held the palette is gone from the bottom of the screen
      (/tmp/mp_c.png); every earlier render shows mode 1. The held-key half is not exercised offline.
- [x] **On-screen clock** toggled from Current Time / `/clock`. 2026-10-09: found already built and
      unchecked here: /clock on|off shows Vana'diel day and time under the location (GameHud.ShowClock),
      bare /clock prints the Vana'diel date, time and moon phase and the Earth date and time.
- [ ] **Software keyboard** (Misc 4).
      BLOCKED 2026-10-10: a product decision for Jason (retail's on-screen keyboard serves gamepad-only
      play; whether Vellichor wants one), and it would need the gamepad above to verify.
- [ ] **Confirm the rest of Misc 1 to 4 in the retail client.** The sources list shadows, weather, models,
      icons, clipping plane, footsteps, frame rate, keyboard size, aspect ratio, macro palette, AoE
      indicators, sub-target cursors and party and timer displays, but not every choice for each.
      UNBLOCKED 2026-11-26: open the Config screens in the retail client in the VM and screenshot each page.

#### Visual settings (retail Config > Misc, Effects)

- [x] **Shadows:** retail offers Normal, Off and High (config option 58). Ties into the sun shadows in
      "Graphics upgrade".
      DONE 2026-10-09, VERIFIED OFFLINE (08:00, modern off): graphics.shadows 0 off (no sun shadows, no
      blobs), 1 normal (the game's blob shadows; sun shadows only with the modern effects), 2 high (sun
      shadows regardless). Logged: 0 "sun shadows off" and the spot under the player at (56,58,38); 1
      "off" with the blob there (39,40,27); 2 "on at 0.45" and the blob gone (56,58,38).
- [x] **Clipping Plane** (draw distance). Ties into `graphics.draw_distance`. 2026-10-09: wired, see "Draw distance and
      character draw distance".
- [x] **Background Aspect Ratio:** retail defaults to 4:3; players set 16:9 to match the monitor.
      2026-10-09: covered by "Widescreen and ultrawide": the 3D view always fills the window at its own
      aspect (the reason retail needs the option), and ui.interface_aspect keeps the HUD 16:9 if wanted.
      Retail's 4:3 stretch is deliberately not reproduced.
- [x] **Frame rate:** 30 or 60.
      2026-10-09: covered by the frame cap (graphics.fps_limit, any number, verified live at 37).
- [x] **Weather effects** on or off.
      DONE 2026-10-09, VERIFIED OFFLINE (rain, VELLICHOR_WEATHER=6): graphics.weather_effects 0 drops the
      rain, snow and sand particles and keeps the weather's haze, as retail does; it re-applies live.
      Rain streaks with 1, none with 0, same haze (/tmp/wxcmp.png).
- [x] **Footstep effects** on or off.
      DONE 2026-10-10, VERIFIED OFFLINE: there were none to switch, so they exist now: a small puff of
      earth-coloured dust (EffectFx.Dust, alpha-blended, six dots that rise and fade in 0.7 s) at the
      player's feet every 1.1 yalms moved, gated on graphics.footstep_effects (default on). Running with
      VELLICHOR_AUTOWALK, the puffs trail behind with 1 and none appear with 0 (/tmp/fscmp.png). Other
      characters do not throw them yet.
- [x] **Effects filter by target type:** hide animations of abilities cast by or on yourself, party,
      others and monsters. Retail's switches read inverted: "On" hides the effect.
      DONE 2026-10-09, VERIFIED OFFLINE: effects.hide_self / hide_party / hide_others / hide_monsters (1
      hides, like retail's "On") drop the impact effect of actions by that kind of actor
      (EntityRenderer.EffectHidden); numbers, flinches and swings stay. hide_monsters removed the demo
      crowd's bursts in Windurst Waters (/tmp/efm.png); hide_self removed the spell-test burst on the Fx
      Target in West Ronfaure while its "120" stayed (/tmp/efscmp.png). Keyed on the actor, not the target.
- [x] **Gamma.**

#### Controls (retail Config > Mouse/Camera, Misc 2)
 2026-10-09: graphics.gamma (100 = as is) wired as the environment's
      brightness, applied through SkyDriver on top of its time-of-day exposure (SkyDriver.BrightnessScale;
      writing the environment directly was overwritten every frame). Seen offline at 150: clearly brighter
      (/tmp/gamma2.png against /tmp/water4.png). Godot has no true gamma curve, so this is a brightness
      scale, which is how retail's slider reads.
- [ ] **Mouse and camera:** mouse, screen panning, camera mode, axis inversion.
      2026-10-10: misc.camera_speed and misc.mouse_look_invert (vertical) were already read. Added
      misc.camera_invert_x (left/right reversed for mouse drag and the arrow keys) and misc.mouse (0: the
      world ignores the mouse, so no orbit, zoom or click-targeting). SEEN LIVE (Zenku, new @cam hook,
      Left held 4 s): yaw 0 to 7.200 by default, 0 to -7.200 with camera_invert_x=1. misc.mouse also seen
      live with a new @wheel hook (one wheel-up event): distance 6.5 to 5.7 with mouse=1, unchanged at 6.5
      with mouse=0. Left: screen panning and camera mode, whose retail
      behaviour the option list alone does not pin down (see "Confirm the rest of Misc 1 to 4").
      UNBLOCKED 2026-11-26: screen panning and camera mode are on the Config screens in the retail client in the VM. Camera note 2026-10-10: the follow camera is now physics-interpolated with the player.
- [x] **Key Assignment** (rebinding). built, unverified (`Controls/KeyBindings.cs`); check every
      retail-bindable action is bindable.
      VERIFIED IN GAME 2026-10-10 (Zzthenenfen) with new test hooks @key, @keydown and @keyup, which press
      keys through Godot's input: Config > "Zone map", then P, and the row read "Zone map P" (was M);
      "Reset keys to defaults" put M back. Movement was not rebindable (WASD read directly); it is now,
      as Move forward / back / left / right (W, S, A, D by default) through KeyBindings.Held, and holding
      W through the binding walked her 40 yalms north. Still not bindable: the camera keys (arrows,
      PageUp/PageDown), chat Enter and the fixed party-invite Y/N and Escape.

## galkareeve/ffxi (Jason, from Discord, 2026-10-10)

- [x] Survey github.com/galkareeve/ffxi (2016 C++ DAT reverse engineering: datReader, DatLoader,
      mapViewer, Engine_Progressiveload) for formats Vellichor lacks or reads differently. Already taken
      from it: map transparency by MMB, the model mirror. Clone at ~/Code/RE/galkareeve-ffxi.
      2026-10-10: surveyed. It carries Rich Whitehouse's Noesis FF11 plugin (mapViewer/model_ff11.cpp),
      the most useful part. palette.txt is a debug dump of one image's indices, nothing. Effects and
      weapon categories: nothing new. Leads, each checked against the corpus below.
- [~] MZB records are 84, 92 or 100 bytes (count * size + 32 == offsetEndRecord100); MzbDecoder always
      steps 100. And zones can carry more than one MZB chunk; ZoneLoader reads the first. Either would
      drop or garble placed models. Check every zone.
      2026-10-10, new `probe mzbscan <root>`: 647 zone DATs. Record sizes 100 x638, 84 x25, 92 x4, and every
      84 or 92 is in ROM/0 files no file id points at (old test zones), so nothing live needs it; left.
      19 DATs carry a second MZB: the ferry and airship zones (Phanauet Channel's s_ju + ship, the Selbina
      and Mhaura ferries, the pirate ships, the airships), and the second chunk, "ship", is the vessel:
      82 placements of "fu_" parts about 20 x 15 units at the origin, plus markers (fu_motoid, fu_cam_id,
      turi_grid). ZoneLoader now places and collides every MZB chunk. VERIFIED OFFLINE (zone 1): the
      river had no barge (/tmp/ship_before.png); now Zenku stands on its plank deck with the rails behind
      her (/tmp/ship_deck2.png). AWAITING a live ride. Discovered: see the ship route item below.
- [ ] Ship zones: the scenery and the vessel do not move. In Phanauet Channel the barge sits on the bank at
      the origin, where the server keeps the players; retail carries the river past it. How (a route
      chunk, the fu_motoid marker, or the server's transport timing) is not known yet.
      2026-10-10: the server puts riders at about (0, -2, -1) (LandSandBoat Phanauet_Channel/Zone.lua), so
      the barge staying at the origin is right and the scenery is what moves. Nothing the server sends
      carries a route: its Transports wiki covers only the docked ships in port zones (0x00E with SubKind
      4, an animation id, TransportTimestamp at 0x38 and EndTime at 0x3C, the client animating between).
      So the river's motion is client-side, in the zone DAT or FFXiMain.dll. UNBLOCKED 2026-11-26: decompile it from
      ~/Code/RE/ffxi-retail/FFXiMain_u.dll, or ride the barge in the retail client in the VM and capture what moves. Discovered: the port-side ships, next item.
      2026-10-10, lead for the sea crossings (not the barge): ship zone 220's DAT (ROM/1/24) keeps its sea as
      effects under s_ba/effe/umi (generators sea1, awa1..awa3 foam, vstr, col1, with curves and the umi0/sea0
      textures and MMBs lowc/1low) and a keyframe curve s_ba/mode/ship/kfrm/k000, likely the hull's sway. The
      crossing's motion may be those effects scrolling past a still ship, which ZoneLoader's effe pass skips
      for a directory named "umi". Not tried yet.
      2026-10-11: not skipped after all. The directory is "umi " (four characters, padded), which is in the
      water list: zone 220 loads with 6 water models placed and 17 of 23 water and ambient generators running.
      Whether they scroll past the hull is not seen: two offline shots from the riders' spot (0, -2, -1) and
      from above it put the camera inside the deck and cabin geometry (/tmp/ship220.png, ship220b.png).
- [~] UNBLOCKED 2026-11-26: an airship arriving on screen is a live run with the camera on the sea.
      Port-zone transports (the Selbina and Mhaura ferries, the airships at Jeuno, Kazham, San d'Oria,
      Bastok, Windurst): the server's transport table drives a ship NPC with an empty name and look type 4
      (17784936 at Jeuno), sending its phase as an animation and two timestamps. EntityRenderer skips
      look types 2 to 4 entirely ("moving parts of the zone geometry"), so no ship arrives or leaves. Needs
      the link from the entity to its zone geometry and the arrive/depart motion.
      2026-10-10: the door work gives the link (the 0x00E name field at 0x34, kept as Entity.Element), but
      Port Jeuno's zone DAT has no ship in it: its named MZB parts are the 18 doors (_6u1.._6ui) and
      ent1..entc (not entities), and its only non-door scheduler directory is weather (t_ju/weat). The
      airship's model and its arrive/depart motion live in some other DAT, not found yet. Selbina has
      only its 4 doors; Phanauet Channel one part, su00, with no scheduler.
      2026-10-10, FOUND the ships. A port ship's 0x00E carries a number where doors carry an element (Port
      Jeuno's airship 17784936 has door_id 6 in the server's data), and the corpus holds a set of 15 ship
      DATs at ROM/62/113..127, files 31004..31018. File 31004 + 6 = 31010 is the only airship among them with
      four families of path chunks (0x3E pts0..2, ptt0..2, ptu0..2, ptv0..2), and Port Jeuno runs one airship
      across four berths. Each DAT: one MMB (the hull), 0x05 generators and 0x1F meshes for moving parts
      (propellers under ship/prop), and under ship/even schedulers "seq0", "seq1" (and more) whose op 0x27
      flies the ship along a named path for word 1's high u16 frames (31004: seq0 'path' 1800 frames, seq1
      'pat1' 2400) while starting the propeller and sound generators. The server's phases send animation
      24 (arriving, 45 s) and 25 (departing). Build steps, in order: (1) decode 0x3E paths, (2) build the
      ship from its MMB and generators, (3) map the animation to a seq scheduler and fly the path from the
      phase's timestamp. 31007/31008 and 31017/31018 ("hune", boat) are likely the Selbina and Mhaura ferries.
      2026-10-10, CONFIRMED the mapping: ship DAT = file 31004 + door_id for ids 0..14 (the server's 22 ships
      use 0..21; 15..21 are later ships in another range). Port Bastok (0) docks at (-36.458, 6.365,
      -77.322), exactly the last point of 31004's 'path'; Port Jeuno's (6) four path families end exactly on
      its four berths (pts San d'Oria -68/117, ptt Bastok -70/-117, ptu Windurst -6/-117, ptv Kazham -4/117);
      Mhaura 3 and Selbina 4 are the two "hune" ferries, ids 7..12 (the field zones' passing airships) the
      six small files with one 'ship' path, the pirate ships 13 and 14 the come/away/side boats. The
      scheduler is ship/even "seq" + (animation - 18): Jeuno's San d'Oria pair 18/19 is seq0/seq1, Kazham's
      24/25 seq6/seq7. A path (0x3E) is a u32 point count, padding to 0x10, then count x (x, y, z, 1) in zone
      coordinates. Op 0x27: word 1 (delay, duration) frames, word 2 the path, word 5 its direction (1
      forward, 2 reversed: Jeuno stores dock-to-sky and flies it backwards to arrive; 4 forward), word 6 a
      yaw (pi when the ship backs out of its berth). Bastok's 29 s arrival matches seq0's 1800 frames.
      CORRECTION the same day: word 5 is not the direction. Bastok's departure flies 'pat1' dock to sky with
      mode 2 and Jeuno's arrival flies 'pts0' sky to dock (stored dock to sky) with mode 2 too. It is kept
      raw as ShipLeg.Mode.
      2026-10-10, BUILT. Render/ShipDriver.cs builds the hull from the DAT's MMB (EffectPlayer.TexturesById,
      ZoneRenderer.BuildRawMesh, ZoneLoader.SurfaceMaterial) and flies a seq's legs (EffectDecoder.ShipLegs,
      0x3E paths in EffectData.Paths) on a Catmull-Rom curve, facing its travel plus the leg's yaw. Legs are
      oriented by where they meet: the server's pairs are always arrival then departure (even, odd), so an
      arrival's last leg ends at the path end nearest the entity (its berth), a departure's at the end
      farthest from it, and each earlier leg ends where the next starts. Offline logs: Bastok 18 'path'
      forward, 19 'pat1' forward; Jeuno 18 'pts0' reversed (sky to berth), 19 'pts1' then 'pts2' reversed
      (back out to staging, climb away), 25 the same on ptv1/ptv2. A departed ship is hidden once its legs
      end far from the entity (retail stops drawing it partway into the departure). EntityRenderer.DriveShip
      runs the scheduler from the phase's start (0x00E name field: ship number, then the start in Vana'diel
      seconds) whenever the animation or start changes, else places the hull at the entity.
      Offline: VELLICHOR_SHIP=0:18:29.5:-36.458,6.365,-77.322 in Port Bastok shows the textured airship
      alongside the pier at its berth (/tmp/vel-ship-y180.png). LIVE (Zzthenenfen, Port Bastok pier):
      "[ship] 0x10EC063 ship 0 -> ROM/62/113.DAT", a whole cycle logged ("animation 18: seq0 ... 0 s in"
      at t=151 s, "animation 19: seq1 ... 0 s in" at t=312 s), and after the orientation fix the hull is
      gone 223 s into a departure (/tmp/vel-shiplive2.png; before the fix it sat over the wall,
      /tmp/vel-live-0161.png). NOT seen: the flight itself on screen (the harness camera never faced the
      sea), the sounds, ships 15..21.
      2026-10-10: the moving parts run too: ShipDriver starts the generators of the DAT's "move" (ship/prop,
      propellers mov1..mov6) and "main" (ship/hiku, 13 more) on the hull through EffectPlayer.View; Port
      Bastok's airship logs "19 moving part generator(s)". NOT seen: the offline harness always stands its
      demo crowd in front of the camera, which hides the hull's details (/tmp/vel-ship-prop.png).
- [~] Doors, lifts and ships move. FOUND 2026-10-10: the MZB record's 4 bytes at 0x34 (read as a float by
      Noesis) are an element name: Port Jeuno's two "door_cho" instances both carry "_6ui" (`probe mzbfind
      <dat> <text>`). The zone DAT has a matching directory, t_ju/door/_6ui, holding schedulers "open" and
      "clos" (chunk 0x07) and their sounds 9021 and 9022 (chunk 0x3D). "open" plays op 0x0B (the sound) and
      op 0x0D: word 1 (delay, duration) in frames, then a rotation (0, -80 degrees, 0) over 70 frames;
      "clos" rotates back to 0. The door NPC has the same name. Build: keep named instances out of the
      merged batches as their own nodes, read the element's schedulers, and play them when the entity's
      animation says open or close.
      BUILT 2026-10-10, VERIFIED OFFLINE. Scheduler ops across every zone: 0x0C move (12,267) and 0x0D turn
      (5,574), each a target offset from rest with (delay, duration) frames; names open/clos (3,541 each)
      and into/intc (3,127 each). MzbInstance.Element reads 0x34; ZoneLoader builds those instances as their
      own nodes (Render/ZoneElements.cs, placed exactly as the merged scenery put them: a render with them
      merged back is pixel-identical); EffectDecoder.ElementMoves reads the steps through the timeline walker
      that ParseTimeline now shares (SPELLFX still 3 PASS). EntityRenderer hands a look type 2..4 entity's
      animation to ZoneElements.Drive: open_door 8 plays "open" (else "into"), close_door 9 "clos" (else
      "intc"), and the first report snaps to the end state. Port Jeuno: 49 parts, 36 schedulers. With the
      new VELLICHOR_DOOR=_6ui:open the double door swings open onto the room behind (/tmp/door_cmp.png, left
      shut, right open). Not done: lifts (elevator_up 10, elevator_down 11 have no scheduler mapping
      yet), the door sounds, and ships.
      2026-10-10, IN GAME (Zenku, Windurst Woods, staged at the Weavers' Guild door and put back after).
      The element arrives in the 0x00E name field at 0x34 ("_6p0"), which the parser dropped whenever the
      zone's list had a display name ("Door:Weavers' Guild"); it now keeps it as Entity.Element (DIALOGTEST
      "a door keeps its element and its display name (_6u1, Door:Arrivals Exit)" PASS). Log of the run:
      "[door] _6p0 animation 9: clos (snapped)" and _6p3 likewise on arrival, then "/target Door:Weavers'
      Guild", @talk, "[door] _6p0 animation 8: open", and "animation 9: clos" when the server shut it. The
      frames do not show the door itself (night, and it sat under its nameplate off to the side), so the
      motion is seen offline only. Stale 2026-11-26: the door was seen opening in game the same day, below.
      SEEN IN GAME 2026-10-10 (Zenku staged facing the door, put back after): frames one second apart show the
      Weavers' Guild door shut, swung open onto the dark doorway after @talk ("[door] _6p0 animation 8: open"),
      and shut again on "animation 9: clos" (/tmp/door_live3.png).
- [~] UNBLOCKED 2026-11-26: a lift riding on screen is a live run with the camera off the wall. Lifts. Found 2026-10-10: lift NPCs are look type 3 named with '@' ("@090" TOWER_A_Lift_0 in Pso'Xja,
      zone 9; 18 in the server), their MZB parts are "rift" instances with "@090" at 0x34, and their
      directory d_ga/lift/@090 holds schedulers mv00, mv01, mv10 and mv11. Those carry no target: op 0x1D
      with timing (480, 480) frames and zero vectors, op 0x02/0x1E starting and stopping sound s120. So the
      travel comes from elsewhere, probably the lift entity's own 0x00E position (the server's
      transports/elevator.cpp moves it between stops, animation 10 up, 11 down). Next: read elevator.cpp
      for what it sends, accept '@' elements in Entity.Element, and move the part with the entity.
      2026-10-10, read: elevator_handler.cpp only sets the platform's animation (10 or 11) and a
      TransportTimestamp local and pushes an entity update; it never moves the platform. So the client
      animates the travel itself, and op 0x1D's timing (480 frames, 8 s) fits a trip, but where the
      distance or the end height lives is not found (op 0x1D's vector is zero). Left open on that.
      2026-10-10, lifts ride. The heights are the lift's doors: in the server's data every lift (11 in
      Pso'Xja, Davoi, Fort Ghelsba, Palborough, Metalworks' two) has a lower and an upper door 2.8 to 8.4
      yalms from the platform, and its MZB placement rests about 2 yalms under one of them (Pso'Xja @090
      rest 32.15, doors 30 and -2; Metalworks @6l0 rests at its top, @6l1 at its bottom). Which way 10 and
      11 point differs by lift (the server's "reversed" flag), so the byte only marks a leg: the platform
      goes to the floor it is not at over the travel seconds, which the 0x00E name field carries at +8
      after the element and the leg's start. The parser cut the element from the zero-terminated name, so
      a lift's non-zero start lost it, and took only '_': it now reads the first 4 bytes for '_' and '@'.
      At rest an open door places the platform (the server opens a floor's door only with it there). A
      door right over the platform is a ceiling hatch (Metalworks _6lk, 0.1 yalms off, 2 over the top
      floor) and is skipped. ZoneElements.DriveLift, EntityRenderer.DriveLift; DIALOGTEST checks the field
      (PASS). LIVE (Zzthenenfen, Metalworks lower floor, three runs): "[lift] @6l0 placed at 12.1 (floors
      0 / -12.1, lower door open)", then legs every ~18 s alternating "from 12.1 to 0" and back, with
      @6l1 in opposite phase, doors closed for every leg; directions match the server's non-reversed
      10 = up. NOT seen on screen: the harness camera faced a wall. probe mzbfind now prints each record's
      position, rotation and scale.
- [x] MMB index count is a u16 then a u16 flag; MmbDecoder reads an i32 and stops above 0xFFFF, dropping the
      rest of the block when the flag is set. Count how many blocks that hits.
      CHECKED 2026-10-10, nothing to fix: new `probe mmbscan <root>` decodes all 71,356 MMBs in zone DATs.
      66,928 are clean; outside the unused ROM/0 files every failure (3,640) is pieces=0, and those are
      geometry-free markers (hitwall_, atari, col, wall_id, debug_id; al_01 is a 64-byte payload). The
      index-count bail ("ic=") happens 5 times, all in ROM/0.
- [~] MMB triangle list vs strip: Noesis picks per block from the u32 at block+0x1C (0: list, 48-byte
      vertices; else strip, 36-byte). MmbDecoder always strips. Check which blocks are lists.
      FIXED 2026-10-10: it goes by the vertex kind, not the block word. mmbscan's tally: kind 0 and kind 2
      (48-byte vertices, 966 models, the "_h" plants and palms such as Bibiki Bay's _pal_w07_h) have an
      index count divisible by 3 in every model checked (1,365 of 1,365); kind 1 in 31% (chance) with strip
      stitches in 97%. Kind 1 face 0 blocks (1,112) behave like the other kind 1, so the block word is not
      the switch. MmbDecoder now strips kind 1 (and 3) and reads 0 and 2 as lists, which is what its own
      header comment said. Offline, Bibiki Bay's palms barely change at a distance (/tmp/pa_cmp.png: top
      strip, bottom list); neighbouring list triangles share vertices, so most of the bogus strip
      triangles lay on the surface. AWAITING a close look at an _h plant in game.
- [x] Texture alpha: DXT5 is not decoded; DXT3 alpha is nibble * 32 here (15 * 32 = 480, past 255) where
      the nibble times 17 is exact; paletted alpha is x2 here, x4 in Noesis. Check against real textures.
      CHECKED 2026-10-10, no change. New `probe texscan <root>` over all 118,331 IMG chunks: DXT3 109,878,
      DXT1 375, the rest 32-bit or 16-bit palettes; no DXT5 anywhere, so nothing to add. A DXT3 texture's
      largest alpha nibble is 8 in 71,451 (the game's "0x80 is opaque") and 15 in 30,374, nearly all monster
      and NPC skins in the "tim" bank. The game draws alpha doubled either way, so x32 with a clamp is that
      doubling for both; x17 would make every half-range texture half transparent.
- [~] 0x2A draw command 0x4353: Noesis skips 12 + 2n bytes, we skip 12 + 20n. Find a model that has it.
      FIXED 2026-10-10. New `probe cmd4353 <root>`: 75 commands in six model DATs (the Hecteyes and Siren),
      and every one reaches the next command at 12 + 2n, none at 12 + 20n. With the old skip the walk ran
      off the commands and dropped the rest of the part: the Hecteye's whole body (ROM/5/45: 3 meshes,
      1,672 triangles, only its stalks and eye beads; now 4 meshes, 2,060). Siren's models decode the same
      either way. VERIFIED OFFLINE (VELLICHOR_MODEL=ROM/5/45.DAT, /tmp/hect_cmp.png: left before, right
      after). AWAITING a Hecteye seen in game.
- [ ] MZB instance fields: 0x34..0x43 four floats (0/10/100/1000, likely draw distances), 0x44 flags with
      0x01000000 "transparent". Not read.
      2026-10-10, measured with mzbscan over 1,114,508 instances. The first three floats are always 0, 10,
      100. The fourth varies per object: 1000 on 326k, then 40, 80, 60, 70, 50, 120, 100 (small props sit
      at 40 to 120), so it is most likely the object's own draw distance in yalms. Bit 0x01000000 at 0x44
      is set on 934,581 instances (84%, hit_ collision markers and rocks alike), so Noesis's
      "transparent" reading is wrong; other common bits: 16 (738k), 9 (476k), 17 (164k), 0 (82k), 8 (53k).
      Correction, same day: the "first float" is not always 0. On named instances it is a 4-character
      element name (see Doors, lifts and ships move); as a float it reads as a tiny number or 0.
      Using the distance needs per-object or per-region nodes: ZoneLoader merges every instance into one
      batch per texture across the whole zone, and Godot's visibility range works per node. Do it with
      the culling item below (both need the zone split into regions).
      2026-10-10, measured before building: Windurst Woods offline with graphics.vsync=0 and no fps cap runs
      at 8.5 ms per frame p50 (87 fps over the logged window, about the display's 120 Hz), so drawing the
      whole zone every frame is not what limits frame time on this machine. Splitting the batches into
      cells for culling would also put lighting seams at cell edges in modern mode (normals smooth per
      batch). Left until a frame capture shows draw cost mattering (a slower GPU, or Jason's machine).
      BLOCKED 2026-10-11 on a product decision (Jason): honouring the per-object distances makes props pop in at
      40 to 120 yalms as retail does, where today the whole zone draws; with no frame-time need measured, retail
      fidelity against fuller scenery is the question, not the work.
- [ ] Zone visibility data in the MZB: a loose octree (128-byte nodes: 8 corners, instance list offset and
      count, 6 children) and PVS sets. Would give per-frame culling for the draw distance item.
      2026-10-10: Left until a frame capture shows draw cost mattering, with the culling note on the MZB instance
      fields item (Windurst Woods drawn whole runs at the display's 120 Hz here).
      BLOCKED 2026-10-11 with the item above (same decision; culling only pays once distances are honoured).

## Jason, 2026-10-10 (back at the machine): "those animations are broken as fuck and laggy"

- [x] Animation verification is not real yet. Every animation item checked so far was judged from log lines
      and one frame per second, which cannot show stutter or a wrong motion. Build a capture that records a
      clip at full frame rate (frame times plus a strip of consecutive frames) and use it before marking any
      animation done. Headless only while Jason is at the machine; windowed captures when he is away.
      BUILT 2026-10-10: VELLICHOR_FRAMELOG=<csv> adds Render/FrameProbe, which logs every frame for every
      animated character (time, frame ms, who, clip pair, clip clock, playing, position; drivers now carry a
      Label and Clock), and tools/frame-report.py reports fps and frame-time percentiles, hitches with their
      time, and per character clip switches and flicker, one-shots that start mid-clip, gliding, running in
      place, stop-start stalls and jumps. Works offline and live (live.sh passes the variable through).
      2026-10-10: in use since: frame captures settled the chest lid gap, the cast holds (mw00 to mw10), the item use
      (mi00, mi20, mi30) and the synthesis kneel in this file, each read from VELLICHOR_FRAMELOG rows, not log lines.
- [x] Re-check every animation item marked verified with that capture: swings and weapon skills, hit
      reactions, run/walk, emotes, the chair pose, mount, doors.
      2026-10-10 summary: swings, weapon skills, monster swings, draw/sheathe, emotes, sit, run, walk, mount and
      doors all re-checked with captures or live frames (details in the items below). Hit reactions: the player
      side plays rx; monsters have no light-hit clip (see the monster item). The chair pose was seen in game
      earlier today (ce00 at status 63), and the deterministic FindClip still picks ce00 first.
      2026-10-10, swings and weapon skills re-checked with captures (/tmp/vel-frames-live6.csv; Iron Tempest
      at GM level 1 for !tp, put back to 0, /tmp/vel-frames-ws.csv): every swing and the weapon skill's
      clips start at frame 0 and advance (frozen 0). Iron Tempest runs at00 (cut by the skill), d320 for
      0.49 s of its 1.33 s, then d300 for its full 0.63 s (19 frames at 30 fps), then idle. d320 is cut
      because the effect's timeline starts d30 at that point; whether retail also cuts it is a
      retail check. UNBLOCKED 2026-11-26: Iron Tempest in the retail client in the VM.
      Emotes, sitting, walk and mount re-checked too (/tmp/vel-frames-emote2.csv, /tmp/vel-frames-mount2.csv):
      wave, bow, sit (si10+si11 after the fix), run, walk play as full-body pairs; riding, the rider holds cm00 and
      cm10 and the chocobo idl0 and run0, nothing frozen or flickering. The mount's driver now hangs off its own
      node ("Mount") with a label, so captures read it apart from the rider. Left: the chair pose and doors
      live (doors were confirmed by log only).
- [~] Found by the first live capture (2026-10-10, Zzthenenfen fighting in East Sarutabaruta, 69 s, 120 fps,
      /tmp/vel-frames-live.csv): the player's body moves on alternate frames only (860 stop-start stalls
      while running), so it judders at any refresh above the 60 Hz physics tick.
      FIXED, MEASURED IN GAME: physics interpolation is on for the project (project.godot), with only the
      player body and the follow camera opting in (Main is Off, since entities and effects move in _Process);
      warps call ResetPhysicsInterpolation. FrameProbe reads the interpolated, drawn position. Same session
      again (/tmp/vel-frames-live2.csv): stalls 0, moving-speed variation 0.02.
      UNBLOCKED 2026-11-26: review a full-rate windowed capture's frame strip, and compare a run in the retail client in the VM.
- [~] Same capture: every one-shot starts partway into its clip (at00, at10, at20 swings, ded0 deaths).
      PlayerAction and EntityRenderer.SetMotion call AnimationDriver.Setup without resetting the clock, so a
      swing begins wherever the idle loop was.
      FIXED, MEASURED IN GAME: one-shots reset the clock (PlayerAction always, SetMotion when not looping).
      Second capture: mid-start one-shots 0 for the player and every monster.
      UNBLOCKED 2026-11-26: review the frame strip of a full-rate windowed capture.
- [~] Same capture: monsters snap between server positions: 13 to 17 frames per rarab faster than 15
      yalms/s and moving speed varying about 100% frame to frame.
      FIXED, MEASURED IN GAME: the exponential chase (lerp 9 x dt toward the newest position) surged after
      each update and crawled before the next. EntityRenderer now covers each new gap at constant speed,
      the gap over the time the last update took (0.1 to 1 s). Third capture (/tmp/vel-frames-live3.csv):
      jumps 0 for every monster (was 13 to 18 per rarab), speed variation 0.03 to 0.46 (was 0.6 to 1.3).
      Left: 1 to 5 brief stops per monster, where it reaches the newest position before the next update.
      Fourth capture caught a regression of that change: 56 jumps and 79 idle-glide frames on one rarab,
      because the speed was the render gap over the update interval (two updates landing close together
      gave 18 yalms/s) and the clip went idle 0.45 s after an update while the body was still covering a
      longer gap. Now the speed is the server's own step over its interval, a body that has fallen behind
      catches up within a second, and an entity counts as walking while it is still covering ground. Fifth
      capture (/tmp/vel-frames-live5.csv, 55 s, 144 fps): jumps 0, running in place 0, stalls 0 or 1, speed
      variation 0.01 to 0.30, glide 0 to 16 frames (the first frames of a move).
      UNBLOCKED 2026-11-26: review a full-rate windowed capture, and compare monster movement in the retail client in the VM.
- [x] Every entity played "run" for 0.45 s when it spawned (its still-timer started at 0; the capture showed
      run0 then idl0 at each spawn time). EntNode.StillFor now starts at 1. To confirm with a capture.
      CONFIRMED IN GAME: fifth capture, "run in place 0" for every entity (was 1 or 2 each).
- [~] The player's animation froze after her first swing of a session: AnimationDriver.Setup never set
      Playing back to true after a one-shot finished, so every later clip (run, idle, the next swing) held a
      frozen pose while she slid around. Found in the third capture's per-frame data (clock pinned at 0,
      playing 0 from 17.3 s to the end); frame-report.py now counts it ("frozen": a looping clip not playing
      or with its clock standing still): 7,507 of 9,948 player frames. FIXED, MEASURED IN GAME: Setup sets
      Playing; sixth capture (/tmp/vel-frames-live6.csv, 69 s): frozen 0 for the player and every monster.
      Likely the largest part of what Jason saw as broken.
      UNBLOCKED 2026-11-26: he said 2026-10-10 that he had seen no specific broken clip, so the frame strip
      of a full-rate windowed capture is the check.
- [x] The autoengage test hook steps the player toward the mob about once a second without setting Moving,
      so she glides in the idle pose (16 frames at ~6 yalms/s in the third capture). A harness artifact, not
      a player path, but it pollutes the numbers: make the hook move through the normal movement path.
      NOT A HARNESS BUG: the hook does move through the nav path, which sets Moving; the glide frames were
      the frozen-driver bug above (the clip switched but the pose never moved). Sixth capture: glide 2.
- [x] Which animations Jason saw as broken and laggy: asked 2026-10-10. Answer: he was doing camera work
      at the time; the point stands as a goal. "We need to start capturing things like broken or laggy
      animations, as that was one of the core reasons we started this: the lagginess of the retail client."
      So the capture item above is now a standing check, in game included, not a one-off.
- [x] Monster skills print with no name: "The Tiny Mandragora readies weapon skill#289." and "The Tiny
      Mandragora uses ." (live 2026-10-10, Stone Throw 289 forced with !mobskill). Fix the name lookup.
      FIXED 2026-10-10: tools/action-effects.py also writes data/monsterskill-names.json (3,646 names from
      Windower res monster_abilities, whose ids match the server's: 289 Stone Throw, 300 Head Butt), sharing its
      res reader; CombatNames uses it for category 11 and for category 7 when the actor is not a player (a
      monster or trust readies a monster skill). DMSGTEST pins "Tiny Mandragora readies Stone Throw." (message
      43 reads slot 1) and "uses Stone Throw." (185, slot 0). VERIFIED IN GAME 2026-10-10 (Zzthenenfen, GM level 1
      for the run and back to 0): "The Savanna Rarab readies Stone Throw." then "The Savanna Rarab uses Stone
      Throw. Zzthenenfen takes 1 point of damage.", effect ROM/13/66 played.
- [x] The synthesis "crouch" (status 44 -> rx1) is wrong: rx is the hit-reaction clip already wired to
      damage events (Combat animations item). Revert it; the real synthesis motion is still unknown.
      REVERTED 2026-10-10 in Main.cs and EntityRenderer.cs; build clean. Nothing to see in game: the old idle.
- [ ] Jason 2026-10-10: "zenku is under the floor and stuck running" (during the Windurst Woods autowalk
      capture). In our client she stood on the grass bank against the stream wall at (-16.35, 2.57, -43.46),
      bodyY tracking our ground the whole run (/tmp/zenku_cmp.png). Asked which view showed it. Suspects: our
      collision ground below retail's floor at that bank (others see us sunk), and the autowalk hook logging
      out while W is still held (others may keep seeing her run).
      Lead found 2026-10-10: our 0x015 always sends MoveFlame (u16 at 18) as 0, and the server copies it into the
      MovTime field of the 0x00D it sends everyone else about us (char_update.cpp: Flags0.MovTime =
      loc.p.moving). A retail client seeing us may read that 0 wrongly (snap, or a held run). What retail sends
      there needs a retail capture before changing it.
      UNBLOCKED 2026-11-26: for the capture: walk in the retail client in the VM and log the 0x015 MoveFlame field on the server.
      Still Jason's: which view showed it. See Needs Jason.
- [~] Town frame hitches: Windurst Woods capture (/tmp/vel-frames-town2.csv) froze 108 to 144 ms in frames
      where several character models were built ("[models] ... 8 parts ok" just before each "[frames] hitch").
      Model building runs on the main thread inside the entity update. Move the decode off the frame.
      FIXED, MEASURED IN GAME: EntityModelCache splits resolving a look (main thread) from decoding it (file
      reads and DAT decode, now on a worker via TryGet); EntityRenderer keeps the capsule until the model
      lands, then builds the instance. FrameProbe also prints each hitch into the session log, so a freeze
      lines up with what happened in that frame. Same walk again (/tmp/vel-frames-town3.csv): 33 models
      loaded with no hitch during play (was 4 to 5 freezes of 108 to 147 ms); the only hitches left are at
      zone-in (5 to 7 s: 129 and 133 ms while the zone and the player's own model build).
      UNBLOCKED 2026-11-26: the frame log is the measure; review a full-rate windowed capture of the same walk.
- [~] Zone-in still freezes for two frames of about 130 ms (zone build and the player's own model, both on
      the main thread). Fast zoning is the project's headline; measure the parts and move what can go to a worker.
      2026-10-10: ZoneLoader's report now splits its time (read, decode, textures, placement, effects, meshes,
      rest). East Sarutabaruta headless: 391 ms = 1 + 19 + 64 + 105 + 47 + 87 + 68. The effects stage decoded
      every zone texture a second time (EffectDecoder.Decode now takes textures: false, and the zone's own
      decoded textures are reused): 47 ms to 3, Ghoyu's Reverie still runs its 117 generators. A live zone
      change now builds on a worker (LoadZoneById background: true, FinishZoneLoad on the main thread; a newer
      change supersedes an older build): the login zone built in 605 ms off the frame. Hitches left in that
      login capture: 130 ms at 5.3 s (before the zone, right after the zone-in packet), 146 ms at 6.5 s (just
      after the player's own model is built on the main thread) and 143 ms at 37.4 s (no event logged nearby).
      Next: the self-model through EntityModelCache.TryGet, and find the other two.
      2026-10-11: the self-model already goes through TryGet (UpdatePlayerModel). Same login measured again
      (/tmp/zin.csv): one hitch left, 137 ms at 7.17 s, the frame 16 render pipelines compiled right after the
      player model attached (the log line carries "pipelines +16 of 47"). Not pipelines after all: the hitch
      line now splits them by kind and all 15 are "specialization", which Godot compiles in the background
      (draw-time ones, the stalling kind, were 0); a warm-up drawing our model early changed nothing and is gone.
      The real cost was the zone collider: BuildColliders built the ConcavePolygonShape3D on a worker, but that
      only queues the work and the physics server ran the BVH build on the main thread when the body was made,
      529 ms for East Sarutabaruta's 427,794 triangles (timed offline and live; the frame log showed less because
      Godot smooths frame deltas). FIXED: the faces are split on a worker into 128-yalm grid cells by triangle
      centre (cells do not overlap, so broadphase culls as before) and Main.AttachColliderCells attaches up to
      4 ms of cells a frame, nearest the player first, re-snapping the player after the first batch. A zone
      change drops cells still queued for the old zone. MEASURED: offline 86 cells over 46 frames, worst frame
      11.4 ms; live login to East Sarutabaruta, 144 ms hitch now 62 + 51 ms (with a gen2 GC), player at y 5.1 on
      ground 5.0 all session, clean logout. WALKTEST PASS on all legs; ZONETEST PASS, its zone change landing
      mid-attach (Windurst Woods: 16 cells over 7 frames, settled at y 2.6). Next: the 62 and 51 ms frames.
      2026-10-11, then cut two 15 MB copies of the collision vertices (BuildColliders transforms ZoneLoader's
      array in place instead of copying it into a list and back). Same login (/tmp/zin8.csv): one hitch left,
      51 ms at 7.12 s (a gen2 GC with the player's first draw); the 62 ms frame is gone. Day's total for this
      zone-in: 529 ms collider stall plus 144 ms reported, down to one 51 ms frame. The Windurst Woods login
      showed a 138 ms frame at 5.35 s, before its zone built (canvas pipelines +4, vram +15 MB, no GC).
      Captured again on purpose (Zzthenenfen staged in Windurst Woods for one login, position restored,
      /tmp/zin9.csv): no 5.35 s frame this time; 54 and 73 ms at 6.5 s as the town first draws, carrying +30
      and +19 MB of video memory (its textures uploading on first draw) among 20 dressed NPC models.
      Later the same day, live zone changes through a zone line (VELLICHOR_WALKTOLINE): East Sarutabaruta to
      Windurst Woods and back. The new zone builds on the worker (216 to 530 ms there) while the old one stays
      drawn under the curtain. Found and fixed: the arrival's ground settle ran before the new zone existed and
      stood the player on the old zone's colliders at the new coordinates (y 7.7 to 4.1, corrected to 5.1 a
      moment later). A background build now frees the old zone's collider at once and holds the pending settle
      until FinishZoneLoad; the retest shows one settle after the zone lands (6.6 to 4.1). The swap frame itself
      costs ~75 to 130 ms (adding and uploading the built zone, 0 or 1 pipelines). The player's own model also
      builds off the frame now (EntityModelCache.TryGet in UpdatePlayerModel). Left: that swap frame.
      Timed: FinishZoneLoad itself takes 17 ms (adding the zone 1 ms; "[zone] swap: finish took N ms" is logged);
      the rest of the 75 to 130 ms frame is the deferred free of the old zone and the new one's first draw.
      Retail stalls for seconds at the same point; leaving it unless Jason wants it pushed further.
      AWAITING Jason 2026-10-10: the decision recorded above (retail stalls longer at the same point; push further only if
      he wants it).
- [~] Jason 2026-10-10: "things appear to be a little darker than they should be in game." The live
      Windurst Woods frames read dim (/tmp/fl_town2.png). Check the brightness chain (baked vertex colour x2,
      the zone's lighting table for the hour, tonemap and exposure) against the game's own values.
      FOUND AND FIXED 2026-10-10: zone surfaces were shaded per pixel by our sun, fill and ambient on top of
      the baked vertex lighting (SkyDriver's comment assumed unshaded; the code only went unshaded with
      VELLICHOR_UNLIT). At the Windurst Woods start, mean brightness of the scene band: noon 49 shaded vs 64
      baked only, night 6 vs 22; the cliff facing away from our sun went near black (/tmp/lit_cmp.png: lit
      noon, unlit noon, lit night, unlit night). The retail look (graphics.modern 0, the default) now draws
      zones with the baked lighting alone; modern mode keeps shading. Measured after: 64 and 22. Left for
      the check: whether night (post-process brightness 0.46, saturation 0.62) is still darker than retail.
      UNBLOCKED 2026-11-26: screenshot Windurst Woods at night in the retail client in the VM and compare.
      2026-11-26, first side by side (East Sarutabaruta, same spot, 20:50 retail and 21:00 ours; retail.sh shot then
      live.sh; artifacts/retail/esaru-night-side-by-side.png, retail on top): at night we are BRIGHTER than retail, not
      darker, and the wrong hue. Mean ground colour: retail RGB (86, 75, 98), blue strongest, a purple night cast over
      everything; ours (105, 92, 85), warm, ground and trees near their daylight greens. So night needs retail's cool
      cast and about 20% less light, not more brightness. Next: read the zone lighting table's night colours (the
      0x2F/ZoneLighting entries SkyDriver applies) against this, and repeat in Windurst Woods for the town case.
      Read the same day: the tint does reach the terrain (SkyDriver.ApplyTime sets the zone materials' albedo every
      frame), but it is the 2100 key's ambient over noon's, (105,109,129)/(177,179,184) = (0.59, 0.61, 0.70), a mild
      blue that leaves green trees green. Retail's purple cast over everything needs a stronger model (ambient and fog
      combined, or the 0000 key blended in earlier): read the client's lighting from FFXiMain_u.dll the way the
      scheduler ops were read (~/Code/RE/ffxi-retail/scheduler-ops.md) rather than tuning by eye.
- [x] Test runs wrote to Jason's real settings: the emote/walk capture toggled walk mode with the walk key and
      ClientSettings saved it, leaving his client starting in walk mode (settings.cfg walk_toggle="1").
      FIXED 2026-10-10: set back to 0 by hand, and any run with VELLICHOR_SHOT (render.sh and live.sh always
      set it) is now Transient, so a harness run never saves settings.
- [~] Sitting played si21, the stand-up's upper half alone: CharacterModel.FindClip returned the first match in
      dictionary order. It now returns the lowest matching name, seated motions ask for si1 (the hold, si10 +
      si11), and the player's base layer is always a motion's lower half. MEASURED IN GAME (emote capture,
      /tmp/vel-frames-emote2.csv): wave, bow, sit (si10+si11), run and walk all full-body pairs, playing,
      frozen 0. UNBLOCKED 2026-11-26: compare /sit in the retail client in the VM.
- [~] Monster hit reactions and swings, not yet captured live. The combat capture (/tmp/vel-frames-live6.csv)
      shows no "rx" on any monster: monster models have no rx clip. The mandragora's set (ROM/4/127) is at00
      at10 at20 atm1 btl0 cor0 dbi0 dbm1 ded0 dfi0 dfm1 gud0 idl0 ma00..ma20 run0 sp0 wlk0; rendered by eye,
      dfi0/dfm1 lie it on its back and dbi0 face down (knockdowns, "down front/back"), gud0 guards, at00 is a
      leaping attack (/tmp/mm.png). Whether retail monsters flinch on a normal hit is unknown, so nothing is
      mapped. Their swings (at00..at20 through AttackClip) need a capture of a fight where the mob lands
      hits: the live6 mobs died before swinging, Zzthenenfen's provoke target was 32 yalms out, and Zutu's
      Konschtat spot had no mobs.
      2026-10-10, swings: a provoked Savanna Rarab (/follow to close in, then Provoke) attacked four times and
      stood idle. Two bugs: (1) EntityRenderer played the attacker's swing below the target lookup, which
      skips the rest for the player (no node), so no monster ever swung at the player; (2) the 0x028 parser
      made no combat event for a melee or ranged round that missed, was dodged or did 0 damage, so those
      rounds had no swing (ours included) and no floating "miss". The swing now plays before the target
      lookup, and such rounds make an event (kind 2 for messages 15, 63, 32, 354; kind 0 for a 0-damage hit).
      MEASURED IN GAME (/tmp/vel-frames-prov4.csv): the rarab plays at00, at10 and at20 in turn, each from
      frame 0, frozen 0. Hit reactions on monsters: still none (see above).
      UNBLOCKED 2026-11-26: fight a rarab in the retail client in the VM to compare the swings and to see whether retail
      monsters flinch on a normal hit, and with which clip; their sets carry only knockdown poses (df/db), no light hit.
- [~] Jason 2026-10-10: "that's what's causing a lot of this, the sky is black; I don't think we have
      day/light cycles (though might be cool to add)." We do run one (SkyDriver follows the Vana'diel clock:
      the zone's per-hour sky table plus post-process brightness 0.46 at night), so sessions at Vana'diel night
      render night; but the night sky reads black where retail's is dark blue. Check the table's night colours
      against what is drawn, and whether our night darkening goes further than the game's.
      FIXED 2026-10-10: the zone's own table (probe light with VELLICHOR_LIGHTALL=1) gives East Sarutabaruta a
      midnight ambient of (98, 100, 136) against (177, 179, 184) at noon, and an already dark blue night sky
      (horizon 21, 23, 53). On top of that SkyDriver darkened the whole frame to 0.46 and desaturated to 0.62,
      sky included, which made it near black. With a table, SkyDriver now tints the zone's surface materials
      (ZoneLoader hands them over as root meta) by the hour's ambient over the brightest hour's, and leaves the
      frame alone; zones without a table keep the old curve. MEASURED OFFLINE at East Sarutabaruta: noon scene
      144 (unchanged look), midnight scene 82 and sky (45, 42, 59), a blue night (/tmp/tint_cmp.png). SKYTEST
      all PASS with a new check that night tints darker and bluer without going black.
      UNBLOCKED 2026-11-26: screenshot East Sarutabaruta at midnight in the retail client in the VM and compare.
- [~] Jason 2026-10-10: "enemy movement animations clip through the floor; they end up in the right place,
      just the moving from A to B is through the floor. Low hanging fruit." EntityRenderer moves a monster in a
      straight 3D line between server positions, which cuts through any rise between them. Follow the ground
      height while moving.
      FIXED, MEASURED IN GAME 2026-10-10: FrameProbe now logs the floor under each character (a ray, ignoring the
      character's own collider) and frame-report counts "under floor" frames (over 0.1 yalm below it). A/B with
      the fix switched off: bumblebees 98 and 178 frames under the floor. EntityRenderer now stands a travelling
      character on the floor under it (Main.FloorNear through a new GroundNear hook) when that floor is within 2
      of the line, and settles a standing one onto it when within 0.5 (a rarab at the server's y 5.000 stood in
      ground at 5.125); travel and walk checks use horizontal distance so that height change is not read as
      moving. After: under floor 0 for every character in two captures (/tmp/vel-frames-gnd3.csv), frozen,
      jumps, stalls and run-in-place still 0. AWAITING Jason's eye on the bug he reported, in Needs Jason.
- [x] Unexplained hitches after the zone-in fixes: ~130 ms at 5.3 s (no GC; just after the zone-in packet,
      before the zone) and one mid-session (28.3 s in one capture, 37.4 s in another; no GC, no new entity,
      no instance build over 10 ms). Likely GPU side (pipeline compiles or uploads); needs a GPU-side probe.
      2026-10-10, DIAGNOSED: FrameProbe now adds pipeline compilations (RenderingServer pipeline counters) and
      video-memory change to each hitch line. Both zone-in hitches compile pipelines: "+5" at 5.3 s and "+12" at
      6.7 s, with no GC. Godot's pipeline cache folder (user://vulkan) stays empty on this Metal build even with a
      tiny save threshold (tried and reverted), so every session compiles each material variant once on first
      draw. Also found: a blocking gen2 GC (~120 ms just after zone-in) is gone with GCSettings.LatencyMode =
      SustainedLowLatency (Main._Ready), and the collider build now takes ZoneLoader's ready face list instead
      of reading the mesh back. Left: prewarm the variants (zone opaque/scissor/blend, skinned character, the
      effect shaders) behind the login screen so their compiles do not land in play.
      Tried the same day and removed: a prewarm node drawing each variant from the game's own factories
      (ZoneLoader.SurfaceMaterial and CharacterModel.SurfaceMaterial, now shared statics) plus a real effect
      GeneratorView. It compiled 25 pipelines in the first second, yet zone-in still compiled +5 (of 30) and +12
      (of 69): the live pipelines differ by render state a synthetic scene does not reproduce. Each remaining
      zone-in compile freezes ~130 ms, once per session at login; later zone changes reuse them. Left open:
      needs the engine's pipeline keys (Godot verbose output) to prewarm the right ones.
      BLOCKED 2026-10-10: Godot's Metal backend keeps no pipeline cache (user://vulkan stays empty) and a synthetic prewarm
      compiled different pipelines; fixing it needs engine-side pipeline keys or a cache, which is Godot work, not this
      repo's.
      2026-10-11, CORRECTED: the pipeline lead was wrong. Split by kind, the zone-in compiles are all
      "specialization" ones (15 of 16), which Godot builds in the background; the stalling "draw" kind was 0. The
      6.7 s freeze was the zone collider's BVH build running on the main thread (529 ms measured), now spread over
      frames in grid cells (see the zone-in freeze entry). Latest live login (/tmp/zin6.csv): no hitch at 5.3 s,
      and 62 + 51 ms at 7.0 s where the player's first frame meets a gen2 GC and its texture upload.
      CLOSED 2026-10-11: the 6.7 s freeze is fixed and measured (collider cells), the 5.3 s one did not recur in
      two later logins, and what is left (one 51 ms frame) is tracked on the zone-in freeze entry.
- [~] Jason 2026-10-10: "I don't think there is supposed to be fog in this zone." (East Sarutabaruta / Windurst
      Woods session.) The zone table's fog colour and far distance drive our fog even in clear weather; check
      what the game does with them before drawing any.
      FIXED 2026-10-10: the table's far value (East Sarutabaruta 401 to 450) went in as exponential density
      1/far, which is 22% haze at 100 yalms and fogs the whole middle distance. It is a distance, as in D3D's
      linear fog, so clear weather now uses Godot's depth fog from 60% of far to far (the 60% is a choice; the
      table gives no near value), and weather keeps its exponential haze. VERIFIED OFFLINE: East Sarutabaruta at
      noon, the mid-distance cliffs and trees keep their colour where they were washed grey-blue
      (/tmp/fog_cmp.png: top before, bottom after); SKYTEST all PASS.
      UNBLOCKED 2026-11-26: screenshot East Sarutabaruta at noon in clear weather in the retail client in the VM.
- [~] Jason 2026-10-10: "weapons are just floating on the back and never get unsheathed for combat." The sheath
      placement exists (memory: weapons sheathe by category at rest, offsets tuned for Mithra); engaging never
      moves the weapon to the hand, and on other races it floats off the back.
      2026-10-10, unsheathing BUILT, IN GAME: the sheathed weapon was baked into the model (pinned to bone 1 with
      a body-space offset), so nothing could move it. ModelResolver.PcRecipe now adds a sheathable weapon twice,
      sheathed and in the hand bone, tagged by group; CharacterModel names those mesh instances (weapon_sheathed,
      weapon_drawn, the drawn set hidden) and SetWeaponsDrawn swaps them. The player draws while engaged (status
      1 or our own engage) and others while their animation byte is 1. Live (Zzthenenfen, autoengage): log
      "[weapons] drawn" at each engage and "sheathed" after each kill; frames show the great axe on her back at
      rest and in her hand engaged (/tmp/wpn_cmp.png). Left: the draw/sheath motions (in*/ot* clips) are not
      played, the drawn grip angle is unchecked, and the back position on races other than Tarutaru and Mithra
      needs Jason's eye ("floating on the back"). AWAITING Jason's eye.
      Same day, motions: the swap now plays the battle set's draw (in*) or sheathe (ot*) clip, the lowest letter
      it carries, for us and other players. And the engaged stance (btl) only played on our own engage flag,
      not the server's status 1 that the weapon draw keys on, so she stood in idle between draw and swing; both
      now use either measure, and other characters take btl while their animation byte is 1. MEASURED IN GAME
      (/tmp/vel-frames-draw2.csv): idle, inb0+inb1 1.26 s, btl0+btl1, at00+at01, otb0+otb1 1.26 s after the
      kill, run; frozen 0 and mid-start 0 for every character. Left: grip angle and the back position.
      Grip: offline (VELLICHOR_PC=6,1 with main=94, the Butterfly Axe) the drawn axe sits in the right hand at a
      natural diagonal in the bind pose (/tmp/grip.png); live it is held at her side in the stance. Back
      position on other races still needs Jason's eye.
      Back position FIXED 2026-10-10: side renders showed the Hume's great axe a hand's width off its back (the
      depth was scaled by race height, 1.77x for a Hume) and the Galka's about right. Tuned with
      VELLICHOR_WEAP_POS side views: the shaft meets the back at -0.10 on a Hume and -0.34 on a Galka.
      ModelResolver.BackDepth now sets the depth per race (slim races at the Hume value, Tarutaru keeps its
      tuned -0.14). VERIFIED OFFLINE on Hume M/F, Elvaan M/F, Mithra and Galka (/tmp/backdepth.png): the axe
      rests on the back. AWAITING Jason's eye in game on the bug he reported, in Needs Jason.
      Hip weapons had the same fault: the dagger hung clear of a Hume's hip (0.21 scaled to 0.37) and a Galka's
      (0.48). Front renders: it meets the hip at 0.20 on a Hume and 0.38 on a Galka. ModelResolver.HipWidth sets
      it per race. VERIFIED OFFLINE on seven races with the Bronze Knife (model 159; /tmp/hipwidth.png).
- [x] The server never knew our target: the 0x015 position packet left facetarget (u16 at 22, the server's
      m_TargID) and its TargetMode flag at 0, so "!mobskill 289" with a mob targeted answered "You must either
      provide a mobID or target a mob." (found 2026-10-10). BuildPos now writes the current target's index
      there and sets TargetMode while there is one (guarded against the entity table changing under the send
      thread). VERIFIED IN GAME: the same command found the targeted Savanna Rarab and it used Stone Throw.
      Anything else server-side that reads m_TargID now sees it too.
- [~] Windurst Woods' stream (near -16, 2.6, -43) draws as a flat dark-blue strip with white dashes along its
      edges. Not one of our water instances (giving water instances their own texture changed nothing there,
      tried and reverted 2026-10-10), so it is some other MMB or effect. Identify which model it is
      (VELLICHOR_INSTDIAG near that spot), then compare with retail's look.
      FOUND the same day: it was Main's whole-zone stand-in plane (VELLICHOR_NOWATER showed an empty dirt
      channel). The town's river lives in t_wi/effe/rive, a directory the water pass did not read. "rive" now
      counts as a river like mizu: 21 water models placed and the stand-in plane dropped. The look is unchanged
      because every water model is drawn with our water shader (dark deep colour); drawing the river with its
      own material came out flat white, so its texture is not among the zone's IMG chunks (likely the animated
      water texture from the effect side, see the real-water item). Left: that texture.
      2026-10-11, the texture was there all along: the river models (04wt, 07wt, 10wt: MMB ids "04wtmsr" and on) name
      "riv     riv01", an IMG chunk 'riv0' under t_wi/effe/rive that decodes fine (DXT3 128x256, average alpha 71; probe
      tex, and probe mmb now prints each mesh's texture). The water shader now takes the model's own texture, scrolled
      slowly and blended by its alpha over the shaded water (ZoneLoader.WaterMaterial(Texture2D), one material copy per
      water texture, sky and sun reaching every copy); the sea plane stays plain. SEEN OFFLINE, same spot and hour: the
      flat dark strip is now white rapids over dark water (/tmp/vel-riv-cmp.png, before above). The big white blobs
      along it remain (likely the "awan" foam models).
      UNBLOCKED 2026-11-26: screenshot the same spot and hour in the retail client in the VM.
      2026-10-11, FIXED A FREEZE it caused (Jason force-quit the stuck client): the zone-build worker held the
      water lock while copying the material, and copying asks the rendering server for the shader's uniforms,
      which waits for the main thread; the main thread's per-frame SetWaterSky waited on that lock. Godot calls
      now happen outside the lock on both sides (ZoneLoader.WaterMaterial, WaterCopies). VERIFIED LIVE: the same
      Zzthenenfen zone-in to East Sarutabaruta that froze at 6.4 s ran 45 s and logged out clean.
- [~] Zones' ambient effects never ran: Windurst Woods keeps lamps (t_wi/effe/ligh, 31), flowers (hana), lights
      and more under its "effe" directory, which nothing read. FOUND AND BUILT 2026-10-10: ZoneLoader now runs
      every effect-drawing generator under "effe" the way the water directories' run (records naming a zone
      model stay with the MZB layout). Running per zone: Windurst Woods 52 of 70, Southern San d'Oria 227 of
      233, Ghoyu's Reverie 131 of 190, East Sarutabaruta 8 of 160 (the rest draw types not decoded yet). VERIFIED
      OFFLINE: the lamps beside a Windurst Woods door glow at night where they were dark (/tmp/lamp_cmp.png),
      Southern San d'Oria's gate torches glow (/tmp/sandy.png), and it holds 116 fps, 99th percentile 11.8 ms
      with 227 generators. Unknown: whether retail gates some of these by hour.
      UNBLOCKED 2026-11-26: screenshot the same lamps at noon and at night in the retail client in the VM.
      2026-10-25, the "records naming a zone model stay with the MZB layout" rule is wrong almost everywhere.
      barjack (Discord) hand-placed an unplaced water mesh (izu1) and found its transform in a nearby 0x05
      record, the same op 0x01 position and op 0x0F scale PlacementRecord reads. A scan of zones 0..255
      (/tmp/fzscripts/gen05.py) counts 6,059 effe records whose drawable is a zone MMB: the MZB places the
      model for 340 and never for the other 5,719, so the loader draws none of them. Valkurm Dunes' whole
      f_ki/effe/umi3 shoreline (nmsa, nmka, umif, ukro... at x -800..-980, y -4) is among them, as are
      West Ronfaure's f_ro/mode/ligh light shafts (akar) and the kawa/kaw1/miz /riv /ike1 water directories
      the water list does not name. Not covered by this item: weat/* records (sun, moon, cloud domes at the
      origin, one set per weather) and mode/* records outside effe (mode/entr ke_c, mode/kamo seagulls).
- [~] **Run effe 0x05 records whose drawable is a zone model the MZB does not place.** See the
      2026-10-25 note on the ambient effects item above: 5,719 records in 98 zones.
      2026-10-25, static placement TRIED AND BACKED OUT. Placing them by their PlacementRecord transform, as
      the water directories' are, puts Valkurm's sea in at last (offline, VELLICHOR_ZONE=103 PLAYER_AT
      -760,-4,120 CAM_YAW 90: /tmp/valk_before.png bare grey flat, /tmp/valk_after.png sea to the horizon).
      It also freezes the surf meshes as a white sheet over the beach that hides everyone's feet, and adding
      umi3 to the water list made that worse (/tmp/valk_water.png). The records are animated generators,
      not placements. Valkurm's umi3 op streams (/tmp/fzscripts/ops.py corpus 103 umi3): the open-sea pieces
      umi0/umif/ukro run 0x60 0x61 0x62 in init and 0x28 0x3c 0x3d 0x3e per frame; the surf nmsa/nmka/nmia/
      nmic run 0x21 0x28 0x29 0x2d 0x63 in init and 0x3f 0x0f 0x16 0x17 0x1b 0x1c per frame, which is the
      wave sliding up the sand and fading. Route: let EffectPlayer draw a generator whose drawable is a zone
      MMB (it draws only 0x1F, 0x21 and 0x25 today), so these run through EffectSim with their own motion,
      then decode whichever of those ops it does not know yet. Then check Valkurm's shore and West Ronfaure's
      light shafts offline, then live.
      2026-10-25, BUILT, SEEN OFFLINE. The drawable type in these records is 0x0B, the same mesh type (0x1F)
      effect meshes use; the id just names a zone MMB instead of an effect chunk. EffectPlayer.View now falls
      back to the zone's models (zoneModels: ZoneLoader's meshesById) and ZoneLoader hands every effe record to
      it. Blend follows the MMB: alpha flag on (sea, surf, waterfalls) blends by texture alpha (ModelShader),
      off (untextured glows: North Gustaberg's ghu1 tunnel light, the effe/ligh lamp halos) adds, as effect
      meshes do. Those glows fade by vertex alpha (ghu1: 125 inside, 0 on its 80 rim vertices), which
      MmbDecoder dropped; MeshData.Alphas carries it now. A generator whose model the MZB already has at its
      origin (71 records, Gustaberg's li00..li05 next to light_m) is skipped. Running: Valkurm 65 of 108
      generators, North Gustaberg 98 of 144 (40 before). Offline, Valkurm (-760,-4,120) yaw 90: sea to the
      horizon and soft shallows, no sheet over the sand (/tmp/valk_va.png); North Gustaberg (660,-2,290):
      a rim-faded glow in the tunnel mouth (/tmp/gus_va.png, /tmp/gus_off.png without). North Gustaberg
      118.2 fps before, 118.1 after, p99 13.5/13.6 ms (VELLICHOR_FRAMELOG, 9 s).
      Left: (1) live look at both, and a side by side with the retail client in the VM on the glow's strength and the surf's
      motion, which is agent work; (2) DONE OFFLINE 2026-10-27, see below; (3) mode/* records (3,332) stay off: mode/entr shares names with the
      gate elements (t001..), mode/kamo sits relative to the seagulls at (0,-5,0), and West Ronfaure's
      f_ro/mode/ligh light shafts (akar) are there too, so they need the parent each one hangs off;
      (4) weat/* sky domes, a separate item.
      2026-10-27, point (2) DONE OFFLINE, with two bugs found on the way. Source: vekien/xi-model-viewer
      (GPL, read for the format, no code copied; ui/js/particle/ops/updaters.js and initializers.js, which
      follow xim). (a) EffectDecoder read every 0x19 curve from payload +8, dropping its first key, and
      kept the padding after the time 1 key: all 2,287 curves in zones 100..139 and effects 5000..5039
      start with a time 0 key at +0, and 943 pad 8 bytes after time 1. This hit spells too. (b) Curve
      names repeat across directories (Valkurm's ussy and tma1 are in umi1, umi2 and umi3 with different
      keys), and the name-keyed dictionary kept one. Curves are now also keyed "dir/name", and a generator
      (EffectGenerator.Dir) looks in its own directory first. EffectSim now: binds every keyframe op
      xim lists (it had 0x21..0x2F, 0x33..0x36, 0x59..0x5B; now also 0x60..0x66 and the rest); honours
      the cycle count (word 2 bits 5..15); starts rotation, scale and colour curves (0x12..0x1B) from the
      spawn value and takes the others as they stand; treats a position curve as an offset from the
      generator's origin (it was overwriting the origin); runs the clock ops against the Vana'diel day,
      0x3C..0x3E colour, 0x3F an alpha factor, 0x40..0x42 scale (EffectSim.DayFraction, set by SkyDriver).
      Traced offline (Valkurm nmsa): the surf now slides from x -861 toward the shore, swells in y from 0,
      fades in to alpha 0.33 and scrolls its texture, times 1.04 at noon. Before, it began at its second
      key, already 85 units in and at full size. North Gustaberg's tunnel glow and lamp halos follow their
      tkaa night curve: off at noon (/tmp/gus_curve.png), lit at VELLICHOR_HOUR=22 (/tmp/gus_night.png).
      Spell check, old vs new decode: effects 5001 and 5030 render the same shape, and 5030's magic circle
      has fewer smeared duplicate rings (/tmp/fx5030_o_s.png, /tmp/fx5030_n_s.png). Still open: (1), (3),
      (4), and the night glow reads as a hard yellow band at the tunnel's rim, which wants a side by side
      with the retail client in the VM.
- [~] Generator drawable type 0x25 (a morphing mesh), not decoded: East Sarutabaruta's ambient generators that do
      not run are 0x3D sound emitters (playing since 2026-11-26, see the sound item) and 39 of type 0x25 (mgyi, mgyj, mgym...). From
      AltanaView's loader FUN_0040c890 (altana_decomp.c:9634), offsets in the chunk: byte 0x12 the keyframe count
      (1 to 4), u16 0x14 and u16 0x16 the vertex count (must match), u16 0x1A the triangle count, 16-byte texture
      name at 0x20, then from 0x30 each keyframe's 4 x V words (likely 3V position floats and V colours), then
      3T words (indices), 6T words (corner UVs), then the rest. Next: read its draw function (vtable 0x00451e6c)
      for the blend between keyframes, then add it beside 0x1F and 0x21 in EffectDecoder and EffectPlayer.View.
      2026-10-10, read further: the draw is FUN_0040ca50 (vtable 0x00451e6c slot 2; the sprite's is 0x0040c4e0).
      It blends each keyframe's vertex positions (12-byte stride) by particle floats 0x2F onward, normalised to
      sum 1 (curve ops 0x0F..0x21 drive float op+0x11, so op 0x1E drives 0x2F); per triangle corner it emits a
      24-byte vertex: the blended position at a u16 index, a u32 colour times the particle colour (floats 0x29..),
      and a UV pair plus the particle's UV scroll (floats 0x2D, 0x2E). Real chunks in East Sarutabaruta are birds:
      "tobi" (tobi01, kites) and "kamo" (kamome01, seagulls), and "mgym" (3 keys, texture sakm). NOT RESOLVED: the
      two counts at 0x14 and 0x16 differ in every chunk (79/356, 28/87, 79/342) though the decompile compares
      them, and neither reading of the per-key size (4V or W+3V words) adds up to the chunk length (off by 180 to
      940 bytes). Needs the loader read again in Ghidra (data types) before decoding.
      RESOLVED AND BUILT the same day: the header u16s are offsets from the payload start, so the layout is payload
      byte 2 keys, u16 4 V (the vertex count: indices run to V-1 in all 7 chunks), u16 6 W, u16 8 index offset,
      u16 0x0A T, u16 0x0C colour offset, u16 0x0E UV offset, name at 0x10, keys from 0x20 each 3V floats then W
      words; every section's size then matches exactly. EffectDecoder.ParseMorph reads it into EffectMorph (Blend
      gives the mesh at given weights), and EffectPlayer draws it through the 0x1F mesh path, re-blending each
      frame from the first particle's weights. East Sarutabaruta now runs 43 of its 160 ambient generators (was
      8; the rest are 0x3D sound emitters), with no missing textures. Its 0x25 ones are named mgy* (likely fish,
      "gyo") and sit below the ground line, so pond or river fish; NOT SEEN yet, needs a camera over the water.
      2026-10-10, looked for them: the mgy* generators sit at heights around 5.7 (mgyk at -99.7, 5.7, -143.6; mgym at
      -228.7, 5.7, -138.6), scale 0.05 and dark (0x1E1E1E), and the ground at the first is a dry ravine floor about 2.3
      yalms lower, with no water in the render (/tmp/vel-fish-cmp.png), so "fish" is not confirmed. UNBLOCKED 2026-11-26: look at
      (-100, 6, -144) in East Sarutabaruta in the retail client in the VM.
      2026-10-23: barjack (Discord) says the fish in Valkurm Dunes' ocean are morph meshes, like the seagulls,
      so the 0x25 = fish reading is likely right. Look there instead of the dry ravine: Valkurm Dunes'
      shoreline, where there is real water to see them against. Valkurm's DAT (ROM/0/102) holds 0x25 chunks
      mgya, mgyb, mgyc and kamo, plus MMB models gya1-3, gyb1-3, gyc1-3 and kamome01/02 that share topology and
      differ only in vertex positions (barjack's find_morph_groups). The MZB places none of those MMBs, so
      they are the morph source meshes rather than scenery; nothing for the zone loader to add.

