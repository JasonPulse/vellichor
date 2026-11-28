# plugins/

Drop **Ashita v4 addons** here (one folder per addon, e.g. `plugins/timestamp/timestamp.lua`). They run
unmodified in the embedded LuaJIT runtime against the `ashita.*` and `AshitaCore` API. Native Ashita
plugins (DLLs) are out of scope.

Ashita's own Lua libs (common, settings, chat and the rest) go in `plugins/libs/`, the same place an
Ashita install keeps them under `addons/libs`. Copy them from your Ashita install; they are GPL and not
shipped in this repo. Windower addons go in `../addons/`.
