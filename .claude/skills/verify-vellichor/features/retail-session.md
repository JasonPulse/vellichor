# Retail session (the real client in the VM, for side by side checks)

Any TODO item that says "compare with retail", "a retail look", "the retail Config screens" or "a
retail capture" is answered here. Vellichor's own behaviour is still proven with `live.sh`.

## Recipe

```
bin/retail.sh login headlesstesting 8        # launch, accept the rules, pick character 8 (Zzthenenfen), zone in
bin/retail.sh shot artifacts/retail/<what>.png   # the game's 1280x720 client area
bin/retail.sh chat "/echo hello"             # one chat line or command, then Enter
bin/retail.sh keys esc 'down*3' enter wait:2000 text:abc
bin/retail.sh logout headlesstesting         # /logout, then Back on the title menu; the game exits itself
```

`retail.sh windows`, `retail.sh status` and `retail.sh run 'PowerShell'` are for diagnosis.

## How it works

- The game runs in the Parallels "Windows 11" VM, reached over SSH (`win11`). Windows and input only
  exist in the desktop session, so every action runs as an elevated scheduled task there (`vretail`).
- Launch is Ashita v4 at `C:\Ashita` with `bootloader\xiloader.exe` (LandSandBoat's loader; Ashita's own
  2017 bootloader cannot log in to the current server). The boot config `vellichor-retail.ini` is
  written per launch with the credentials and deleted once the game window is up. Its `[ffxi.registry]`
  section sets 1280x720 windowed for that launch, because the registry holds Jason's own 2560x1600
  settings, which the VM's 1280x960 desktop cannot open. The registry itself is never touched.
- Keys go in as DirectInput scan codes (`retail/lib.ps1`). Every key checks that the game window is the
  foreground window first and stops otherwise: the VM is also Jason's work desktop, and a stray key
  would land in whatever he has open there (VTPro, SIMPL).

## Rules

- Test accounts from `XiHeadless/ACCOUNTS.md` "Local test accounts" only. Never Jason's accounts, and
  never open Windower's `settings.xml` or any launcher profile that may hold his logins.
- One session per account: do not run `live.sh` and `retail.sh` on the same account at once. Retail
  on `headlesstesting` beside Vellichor or a bot on `bot1`/`testheal` is fine.
- Never close the game window or kill the game. Exit is `retail.sh logout`.
- Character list on `headlesstesting`: 1 Botzulu, 2 Botaa, 3 Botbb, 8 Zzthenenfen (Tarutaru WAR32).
