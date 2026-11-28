# Live session (login, zoning, actions, combat) against the real server

Anything that sends or parses a server packet is proven here, not with a seeded offline render.

## Recipe

```
bin/live.sh artifacts/live/<scenario>.png <account> [--stage <Brain> <secs>] [--secs N] [VELLICHOR_*=...]
```

- `<account>` is a row from `XiHeadless/ACCOUNTS.md`, "Local test accounts" only. The script reads the
  password; deployed or unknown names are refused (unknown logins auto-create junk accounts).
- `--stage War 240` runs the XiHeadless WAR brain on that account first so the character walks to a
  camp and fights, logs out cleanly, and Vellichor then logs in at that spot. `--stage Observe 15` just
  proves the bot path. Other brains: `JobChange`, `GoZone`, `HomePoint`, `Equip`, `ClearBag`. Read the
  brain source in `XiHeadless/Brains/` before assuming what it does in N seconds.
- `--secs` is Vellichor's observe window before its graceful logout (default 30).
- Useful selectors: `VELLICHOR_AUTOENGAGE=1` (target, /check, engage the nearest mob after zone-in),
  `VELLICHOR_LIVEPLAY=1` (build the HUD and run the play loop), `VELLICHOR_AUTOWALK=1`.

## Proof

- `IN ZONE <id> as '<name>'; entities=N` in the log. Without it the run is a failure whatever the PNG shows.
- `[live-state]` lines: job, level, gil, inventory, equipment as the server reports them.
- `[autoengage] engage '<mob>'` and the following action/hit-reaction lines for combat scenarios.
- The PNG, read with the Read tool.
- `[live] logged out cleanly.` and a `PROOF:` line. A FAIL line means the item stays unchecked.

## Timing the script enforces

One session per account (lock file in `/tmp/vellichor-live/`). SIGTERM only. 70 s after a clean
Vellichor logout, 120 s after a staging bot logout, 300 s after anything unclean. Do not shorten these.
A staged run therefore takes stage seconds + 40 + 120 + secs + 40. Plan for it; do not skip it.

## Known state of the accounts (2026-09-07)

`headlesstesting` is Zzthenenfen, currently BST lv1 / WAR32 sub, empty bags, in zone 241. Restoring a
usable fighter is a staging job (JobChange brain, then War or Pld brain), not a reason to stop.
