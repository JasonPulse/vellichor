# addons/

Drop **Windower 4 Lua addons** here (one folder per addon, e.g. `addons/gearswap/gearswap.lua`).
They run unmodified in the embedded LuaJIT runtime against the `windower.*` API.

Windower's own Lua libs (chat, config, strings, tables and the rest) go in `addons/libs/`, the same
place a Windower install keeps them. Addons find files relative to that folder, so it has to be there.
Copy it from your Windower install; it is not shipped in this repo.

Loaded at runtime by the addon loader. This folder is for Lua addons only. Ashita addons go in
`../plugins/`, with Ashita's libs in `../plugins/libs/`. Our own stand-in modules for Windower (pack,
resources, socket, mime) live in `Addon/Windower/LuaLibs/` and come first on every Windower addon's
require path; Ashita's (struct) are in `Addon/Ashita/LuaLibs/`.

What invokes what:

- `addons/<name>/<name>.lua` is a Windower addon. It calls `windower.*`, implemented in
  `Addon/Windower/WindowerApi.cs`.
- `plugins/<name>/<name>.lua` is an Ashita addon. It calls `ashita.*` and `AshitaCore`, implemented in
  `Addon/Ashita/AshitaApi.cs`.
- Both run in `Addon/AddonHost.cs` (one Lua state per addon), loaded by `Addon/AddonLoader.cs`, and share one
  packet chain and one text chain (`XiProtocol/vendor/Net/PacketHooks.cs`, `TextHooks.cs`).
