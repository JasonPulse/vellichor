-- Ashita's `struct` global (Roberto Ierusalimschy's lua-struct), reimplemented in Lua over LuaJIT's ffi.
--
-- Ashita ships this as a native module and its settings library reads the zone-in packet with it, so an
-- Ashita addon that loads settings fails on the first 0x00A without it. The format language is
-- lua-struct's, which differs from Windower's `pack` (here L is 4 bytes and c16 is a fixed string), so
-- it is a separate module rather than a mode of pack.lua.
--
-- Codes, sized as on Ashita's 32-bit Windows build (sizeof(long) == 4):
--   b/B  signed/unsigned char      h/H  signed/unsigned short    l/L  signed/unsigned long (4)
--   i/I  signed/unsigned int, optional byte count (i2, I8; default 4)
--   f    float    d  double    s  zero-terminated string    cN  N-byte string (c0: length from the
--   previous value)    x  one pad byte    <  little endian (default)    >  big endian    !  ignored
-- Positions are 1-based; unpack returns the values followed by the position after the last one read.

local ffi = require('ffi')
local struct = {}

local function size_of(code, n)
    if code == 'b' or code == 'B' or code == 'x' then return 1 end
    if code == 'h' or code == 'H' then return 2 end
    if code == 'l' or code == 'L' or code == 'f' then return 4 end
    if code == 'd' then return 8 end
    if code == 'i' or code == 'I' then return n or 4 end
    error("struct: unsupported format code '" .. code .. "'")
end

-- Bytes in memory order for this endianness. ffi works in the host's order, which is little endian on
-- every machine this client targets, so big endian is a reverse.
local function ordered(s, big) return big and s:reverse() or s end

local function read_int(s, signed)
    local v = 0
    for k = #s, 1, -1 do v = v * 256 + s:byte(k) end
    if signed and #s > 0 and s:byte(#s) >= 128 then v = v - 2 ^ (8 * #s) end
    return v
end

local function write_int(v, size)
    v = math.floor(tonumber(v) or 0)
    if v < 0 then v = v + 2 ^ (8 * size) end
    local t = {}
    for k = 1, size do t[k] = string.char(v % 256); v = math.floor(v / 256) end
    return table.concat(t)
end

local function read_float(s, ctype)
    local buf = ffi.new(ctype .. '[1]')
    ffi.copy(buf, s, #s)
    return tonumber(buf[0])
end

local function write_float(v, ctype, size)
    local buf = ffi.new(ctype .. '[1]', tonumber(v) or 0)
    return ffi.string(buf, size)
end

-- Walk a format string, calling fn(code, count) for each item.
local function each(fmt, fn)
    local i = 1
    while i <= #fmt do
        local code = fmt:sub(i, i)
        local digits = fmt:match('^%d+', i + 1)
        i = i + 1 + (digits and #digits or 0)
        fn(code, digits and tonumber(digits) or nil)
    end
end

function struct.unpack(fmt, data, pos)
    pos = pos or 1
    local out, big = {}, false
    each(fmt, function(code, n)
        if code == '<' then big = false return end
        if code == '>' then big = true return end
        if code == '!' or code == ' ' then return end
        if code == 's' then
            local z = data:find('\0', pos, true) or (#data + 1)
            out[#out + 1] = data:sub(pos, z - 1)
            pos = z + 1
            return
        end
        if code == 'c' then
            local len = n
            if len == nil then len = 1 end
            if len == 0 then len = tonumber(out[#out]) or 0; out[#out] = nil end
            out[#out + 1] = data:sub(pos, pos + len - 1)
            pos = pos + len
            return
        end
        local size = size_of(code, n)
        if code ~= 'x' then
            local raw = ordered(data:sub(pos, pos + size - 1), big)
            if code == 'f' then out[#out + 1] = read_float(raw, 'float')
            elseif code == 'd' then out[#out + 1] = read_float(raw, 'double')
            else out[#out + 1] = read_int(raw, code == 'b' or code == 'h' or code == 'l' or code == 'i') end
        end
        pos = pos + size
    end)
    out[#out + 1] = pos
    return unpack(out)
end

function struct.pack(fmt, ...)
    local args, a, parts, big = { ... }, 1, {}, false
    each(fmt, function(code, n)
        if code == '<' then big = false return end
        if code == '>' then big = true return end
        if code == '!' or code == ' ' then return end
        if code == 'x' then parts[#parts + 1] = '\0' return end
        local v = args[a]; a = a + 1
        if code == 's' then parts[#parts + 1] = tostring(v) .. '\0' return end
        if code == 'c' then
            local s = tostring(v)
            local len = n or #s
            if len == 0 then len = #s end
            parts[#parts + 1] = (s .. string.rep('\0', len)):sub(1, len)
            return
        end
        local size = size_of(code, n)
        local raw
        if code == 'f' then raw = write_float(v, 'float', 4)
        elseif code == 'd' then raw = write_float(v, 'double', 8)
        else raw = write_int(v, size) end
        parts[#parts + 1] = ordered(raw, big)
    end)
    return table.concat(parts)
end

function struct.size(fmt)
    local total = 0
    each(fmt, function(code, n)
        if code == '<' or code == '>' or code == '!' or code == ' ' then return end
        if code == 'c' then total = total + (n or 1) return end
        if code == 's' then error('struct.size: variable-length format') end
        total = total + size_of(code, n)
    end)
    return total
end

return struct
