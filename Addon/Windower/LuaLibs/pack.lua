-- Windower's `pack` module, reimplemented in Lua.
--
-- Windower ships this as a native library (lpack plus its own extensions) and its packet library requires
-- it before anything else, so an addon runtime without it cannot load GearSwap. Rather than build a native
-- module, this provides the same surface on top of LuaJIT's bit library: `('H'):unpack(data, pos)` and
-- `('H'):pack(value)` via the string metatable, which is how every caller uses it.
--
-- Format codes, taken from the pack_ids table in Windower's own libs/packets.lua rather than guessed:
--   b<n>  n-bit unsigned bitfield        (Windower exclusive)
--   q<n>  n-bit boolean field            (Windower exclusive)
--   B     bool, one byte                 (Windower exclusive)
--   C     unsigned char (u8)
--   c     signed char (i8)
--   H/h   unsigned / signed short (16)
--   I/i   unsigned / signed int (32)
--   L/l   unsigned / signed long (32, as FFXI uses it)
--   f     float (32)      d  double (64)
--   S<n>  fixed-width char array         (Windower exclusive)
--   A<n>  raw data run
--   z     zero-terminated string
--   < >   little / big endian (little is the default and the only one FFXI uses)
--
-- Bitfields pack least-significant-bit first within a byte and carry across byte boundaries, which is the
-- convention FFXI packets use (see the 'b9b7H' header format in Windower's packets.lua).

local bit = require('bit')
local band, bor, lshift, rshift = bit.band, bit.bor, bit.lshift, bit.rshift

local pack = {}

-- Split a format into {code, count} pairs. A count is the digits following a code, defaulting to 1 except
-- for A and S where it is the byte width.
local function parse(fmt)
    local ops, i, big = {}, 1, false
    while i <= #fmt do
        local c = fmt:sub(i, i)
        i = i + 1
        if c == '<' then big = false
        elseif c == '>' then big = true
        elseif c == '=' or c == '!' or c == ' ' then -- alignment/native markers: ignored, FFXI is packed LE
        else
            local digits = fmt:match('^(%d+)', i) or ''
            i = i + #digits
            ops[#ops + 1] = { code = c, n = tonumber(digits), big = big }
        end
    end
    return ops
end

local widths = { C = 1, c = 1, B = 1, H = 2, h = 2, I = 4, i = 4, L = 4, l = 4, f = 4, d = 8 }

local function rd(s, pos, w, big)
    local v = 0
    if big then
        for k = 0, w - 1 do v = v * 256 + s:byte(pos + k) end
    else
        for k = w - 1, 0, -1 do v = v * 256 + s:byte(pos + k) end
    end
    return v
end

local function wr(v, w, big)
    local out = {}
    v = math.floor(v) % (2 ^ (w * 8))
    for k = 1, w do
        out[k] = string.char(v % 256)
        v = math.floor(v / 256)
    end
    if big then
        local rev = {}
        for k = w, 1, -1 do rev[#rev + 1] = out[k] end
        return table.concat(rev)
    end
    return table.concat(out)
end

local function signed(v, w)
    local half = 2 ^ (w * 8 - 1)
    return v >= half and v - 2 * half or v
end

-- Read `bits` bits starting at absolute bit offset `bitpos`, least significant bit first.
local function rdbits(s, bitpos, bits)
    local v, got = 0, 0
    while got < bits do
        local byte = s:byte(math.floor(bitpos / 8) + 1)
        if not byte then break end
        local off = bitpos % 8
        local take = math.min(8 - off, bits - got)
        local chunk = band(rshift(byte, off), lshift(1, take) - 1)
        v = v + chunk * 2 ^ got
        got = got + take
        bitpos = bitpos + take
    end
    return v
end

--- Unpack values from `s` starting at 1-based byte `pos` (default 1) and 1-based `bit` within it. Returns
--- the next read position followed by the values (lpack's convention, for pack.unpack called directly; the
--- string method below returns the values only, as Windower's does).
function pack.unpack(s, fmt, pos, bit)
    local bitpos = ((pos or 1) - 1) * 8 + ((bit or 1) - 1)
    local out = {}
    for _, op in ipairs(parse(fmt)) do
        local c, n = op.code, op.n
        if c == 'b' or c == 'q' then
            local bits = n or 1
            local v = rdbits(s, bitpos, bits)
            bitpos = bitpos + bits
            out[#out + 1] = (c == 'q') and (v ~= 0) or v
        elseif c == 'z' then
            local start = math.floor(bitpos / 8) + 1
            local stop = s:find('\0', start, true) or (#s + 1)
            out[#out + 1] = s:sub(start, stop - 1)
            bitpos = stop * 8
        elseif c == 'S' or c == 'A' then
            local start = math.floor(bitpos / 8) + 1
            local w = n or 1
            local raw = s:sub(start, start + w - 1)
            -- A Lua pattern cannot hold an embedded NUL, so trim with a plain find instead of a class.
            if c == 'S' then
                local nul = raw:find('\0', 1, true)
                out[#out + 1] = nul and raw:sub(1, nul - 1) or raw
            else
                out[#out + 1] = raw
            end
            bitpos = bitpos + w * 8
        else
            local w = widths[c]
            if not w then error(("pack: unknown format code '%s'"):format(c), 2) end
            for _ = 1, (n or 1) do
                local start = math.floor(bitpos / 8) + 1
                if start + w - 1 > #s then break end
                local v
                if c == 'f' or c == 'd' then
                    -- Reinterpret the raw bytes through the FFI, which is exact where a hand-rolled
                    -- mantissa decode is not.
                    local ffi = require('ffi')
                    local buf = ffi.new(c == 'f' and 'float[1]' or 'double[1]')
                    ffi.copy(buf, s:sub(start, start + w - 1), w)
                    v = tonumber(buf[0])
                else
                    v = rd(s, start, w, op.big)
                    if c == 'c' or c == 'h' or c == 'i' or c == 'l' then v = signed(v, w) end
                    if c == 'B' then v = v ~= 0 end
                end
                out[#out + 1] = v
                bitpos = bitpos + w * 8
            end
        end
    end
    return math.floor(bitpos / 8) + 1, unpack(out)
end

--- Pack values into a string. Bitfields accumulate across byte boundaries the same way unpack reads them.
function pack.pack(fmt, ...)
    local args, ai = { ... }, 1
    local bytes, acc, accbits = {}, 0, 0
    local function flush()
        while accbits >= 8 do
            bytes[#bytes + 1] = string.char(acc % 256)
            acc = math.floor(acc / 256)
            accbits = accbits - 8
        end
    end
    local function align()
        if accbits > 0 then
            bytes[#bytes + 1] = string.char(acc % 256)
            acc, accbits = 0, 0
        end
    end
    for _, op in ipairs(parse(fmt)) do
        local c, n = op.code, op.n
        if c == 'b' or c == 'q' then
            local bits = n or 1
            local v = args[ai]; ai = ai + 1
            if c == 'q' then v = (v and v ~= 0) and 1 or 0 end
            acc = acc + (math.floor(v or 0) % 2 ^ bits) * 2 ^ accbits
            accbits = accbits + bits
            flush()
        elseif c == 'z' then
            align()
            bytes[#bytes + 1] = tostring(args[ai] or '') .. '\0'; ai = ai + 1
        elseif c == 'S' or c == 'A' then
            align()
            local w = n or 1
            local v = tostring(args[ai] or ''); ai = ai + 1
            bytes[#bytes + 1] = (v .. string.rep('\0', w)):sub(1, w)
        else
            local w = widths[c]
            if not w then error(("pack: unknown format code '%s'"):format(c), 2) end
            align()
            for _ = 1, (n or 1) do
                local v = args[ai]; ai = ai + 1
                if c == 'f' or c == 'd' then
                    local ffi = require('ffi')
                    local buf = ffi.new(c == 'f' and 'float[1]' or 'double[1]', v or 0)
                    bytes[#bytes + 1] = ffi.string(buf, w)
                elseif c == 'B' then
                    bytes[#bytes + 1] = string.char((v and v ~= 0) and 1 or 0)
                else
                    bytes[#bytes + 1] = wr(v or 0, w, op.big)
                end
            end
        end
    end
    align()
    return table.concat(bytes)
end

-- Windower exposes these on the string metatable, which is how every call site uses them.
local meta = getmetatable('') or {}
local index = meta.__index
if type(index) == 'table' then
    index.pack = function(fmt, ...) return pack.pack(fmt, ...) end
    -- Windower's form: data:unpack(fmt, byte, bit) returns the VALUES only (byte 1-based, bit 1-based within
    -- it). Every addon reads packets this way (GearSwap's data:unpack('z', 0x85) is the player's name,
    -- battlemod's original:unpack('H', 0x0D) an item id); returning lpack's next position first handed
    -- them that position instead (GearSwap took 145 for the name).
    index.unpack = function(s, fmt, pos, bit)
        return select(2, pack.unpack(s, fmt, pos, bit))
    end
end
string.pack = function(fmt, ...) return pack.pack(fmt, ...) end
string.unpack = function(s, fmt, pos, bit) return select(2, pack.unpack(s, fmt, pos, bit)) end

return pack
