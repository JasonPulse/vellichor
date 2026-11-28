-- Minimal stand-in for LuaSocket.
--
-- Windower ships LuaSocket as a native module and GearSwap requires it, but GearSwap never calls anything
-- on it: there is not one `socket.` reference anywhere in its own sources, so the require is vestigial.
-- Rather than build the native library, this provides the handful of entry points a caller could
-- reasonably reach for and a clear error on anything else, so a silent wrong answer is impossible.
--
-- If an addon ever does need real sockets, replace this with the genuine LuaSocket build; nothing here
-- depends on the stub.

local socket = {}

socket._VERSION = 'Vellichor socket stub'
socket._STUB = true

--- Wall-clock seconds as a float, the one function addons commonly use LuaSocket for.
function socket.gettime()
    return os.time() + (os.clock() % 1)
end

function socket.sleep(sec)
    local target = os.clock() + (sec or 0)
    while os.clock() < target do end
end

local function unsupported(name)
    return function()
        error(("socket.%s is not available: Vellichor ships a stub because no addon has needed real "
            .. "sockets yet. Swap in a real LuaSocket build if this is reached."):format(name), 2)
    end
end

for _, name in ipairs({ 'connect', 'bind', 'tcp', 'udp', 'select', 'newtry', 'protect', 'skip' }) do
    socket[name] = unsupported(name)
end

return socket
