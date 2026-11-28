-- Minimal stand-in for LuaSocket's mime module, required by GearSwap but never called by it. See the note
-- in socket.lua: this exists so the require chain completes, and raises rather than guessing if used.

local mime = {}

mime._VERSION = 'Vellichor mime stub'
mime._STUB = true

local function unsupported(name)
    return function()
        error(("mime.%s is not available: Vellichor ships a stub because no addon has needed it yet."):format(name), 2)
    end
end

for _, name in ipairs({ 'b64', 'unb64', 'qp', 'unqp', 'eol', 'dot', 'wrp', 'normalize', 'encode', 'decode', 'wrap' }) do
    mime[name] = unsupported(name)
end

return mime
