# Vellichor project rules

Vellichor is a Godot 4 C# client for FFXI that talks to Jason's LandSandBoat server. Global rules in
`~/.claude/CLAUDE.md` apply. These are the project-specific ones, and they exist because each was
violated in a real run.

## In game or it did not happen

Nothing is verified, and no TODO line may be checked off, until it has been seen working IN GAME: a
real login to Jason's server, on a character with real stats and real gear, reading real server data.

Offline harnesses are for DIAGNOSIS ONLY. Run them to find out why something is broken, never to
decide that something works. They are allowed to be the reason you form a hypothesis; they are never
allowed to be the evidence you report.

This rule exists because a run once reported 258 passing assertions across 25 offline harnesses while
the live client was rendering no terrain and running through walls. Every one of those assertions was
true and none of them were about the game. An offline pass means the code does what the harness asks,
which is not the same claim as the game working.

So: no "verified" without a live session. No checked box without a live session. If a thing cannot be
reached in game yet, it stays unchecked and says so.

## Retail parity, with reasons

Aim for parity with the retail client's capabilities, not a copy of its UI. Deviating is fine, and often
better, but only on purpose: when we don't represent something the way retail does, record why on the
TODO item (covered by our design, and how; or skipped, and why). What must never happen is a retail
option going missing by accident. The checklist is the "Retail parity" section of `TODO.md`.

## Tracked work

`TODO.md` is the source of truth. Work it top to bottom by value. Add discovered work to it before
starting that work. Check an item off only when it is verified against the real artifact, in the same
change. Finishing an item is the cue to take the next one, not to report.

Updating `TODO.md` is part of finishing a task, not a follow-up. Before you move to the next item, end
a turn, or report anything as done, the item you worked on must say where it stands:

- Verified in game: flip it to `[x]` in the same change.
- Built but not yet verified in game, or waiting on Jason's look: mark it `[~]` and add a dated note
  saying what was built, the proof so far (log line, PNG path), and exactly what is left.
- Blocked: add a dated `BLOCKED` note naming what is missing, and list it under `## Needs Jason`.

When Jason says something works, flip that item to `[x]` right away and note "confirmed by Jason" with
the date. Work that is finished but invisible in `TODO.md` counts as not done.

## Verification has two tiers, and the tier is not your choice

- **Offline** (renders, menus, decoders, addon self-tests): `.claude/skills/verify-vellichor/bin/render.sh`
  and the `VELLICHOR_*TEST` harnesses. Proof is the PNG plus the status line.
- **Live** (anything that sends or parses a server packet, login, zoning, combat, actions, equip,
  trade, AH, search, chat): `.claude/skills/verify-vellichor/bin/live.sh`. Proof is the `IN ZONE` log,
  the `[live-state]` and `[autoengage]` lines, the PNG, and a clean logout.

A seeded offline screenshot never verifies a live item. An item in the live tier stays unchecked
until `live.sh` has run the scenario. Read `.claude/skills/verify-vellichor/features/live-session.md`
before the first live run of a session.

## Live testing is never blocked on a character

- Test accounts and passwords live in `/Users/jasonclift/Code/C#/Personal/XiHeadless/ACCOUNTS.md`,
  "Local test accounts" section. `live.sh` reads them from there; never type a password by hand and
  never copy one into memory, the repo, or a log. A login with an unknown name auto-creates a junk
  account on this server.
- No GM or geared character is needed. XiHeadless (`/Users/jasonclift/Code/C#/Personal/XiHeadless`)
  has bot brains that move a headless test character anywhere and put it in combat. Use
  `live.sh ... --stage <Brain> <seconds>` to position the character first, then Vellichor logs in
  where the bot left it. `--stage War 240` walks to a level-appropriate camp and fights;
  `JobChange`, `GoZone`, `HomePoint`, `Equip` exist for other setups. Read the brain's source before
  relying on what it does.
- Before writing "blocked on credentials" or "needs a geared character" anywhere, quote the row of
  ACCOUNTS.md that is missing and the XiHeadless brain that cannot do the job. If you cannot, it is
  not blocked.
- Logout and cooldown rules are encoded in `live.sh`. Do not launch Godot or the bot by hand for a
  live session.

## How runs end

You run inside T3 Code. When a turn ends, the process is stopped and every ScheduleWakeup or cron
timer dies with it. In an unattended run a turn that ends is the run ending. Do not yield expecting
a wakeup. Do not end a turn with a summary or a question. When the current item is done, take the
next open TODO item in the same turn.

## Other standing rules

- Branch `feat/playable-client`; default branch is `master`. Agents may commit and push this branch freely.
- No DATs in the repo. Keep repo metadata franchise-neutral.
- Never gate core client behavior behind an env var; env vars are additive dev hooks only.
- Never test position writes on Jason's main character. Throwaway test accounts only.
- Do not claim a bug he reported is fixed until he has verified it, unless the run is unattended,
  in which case say "fixed offline, live check pending" and run the live check yourself.
