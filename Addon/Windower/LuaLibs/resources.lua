-- Windower's `resources` library, rebuilt over the data this client already has.
--
-- Windower ships the resource tables as generated data files that are not in its Lua repository, so its own
-- resources.lua cannot load here: its loaders read files that do not exist. What matters to an addon is not
-- how the tables are produced but the query API on top of them, which GearSwap uses immediately
-- (res.bags:equippable(true):extract(), res.bags:with('command','temporary')).
--
-- That API is simple once you read Windower's resource_mt: indexing a resource table with the name of a
-- COLUMN returns a filter over the rows, and anything else falls through to Windower's extended table
-- library. This reproduces both, over tables the host fills in via the `res` global.
--
-- Rows carry an `id` plus whatever columns we have real values for. A column we do not have is simply
-- absent, so a filter on it yields nothing rather than a confident wrong answer.

require('tables')

local resources = {}

-- Build the filter a column name resolves to: res.bags:equippable(true) keeps rows whose equippable is true.
local function column_filter(tbl, column)
    return function(_, value, ...)
        -- Windower allows both t:col(v) and t.col(t, v); the first argument here is the table when called
        -- with ':' syntax, which is why it is discarded.
        local wanted = value
        if wanted == nil and select('#', ...) > 0 then wanted = (...) end
        local out = {}
        for id, row in pairs(tbl) do
            if type(row) == 'table' and row[column] == wanted then out[id] = row end
        end
        return resources.wrap(out, resources.columns_of(tbl))
    end
end

local column_registry = setmetatable({}, { __mode = 'k' })

function resources.columns_of(tbl)
    return column_registry[tbl] or {}
end

--- Wrap a plain id->row table so it behaves like a Windower resource table.
function resources.wrap(tbl, columns)
    column_registry[tbl] = columns or {}
    return setmetatable(tbl, {
        __class = 'Resource',
        __index = function(t, k)
            local cols = column_registry[t] or {}
            for _, c in ipairs(cols) do
                if c == k then return column_filter(t, k) end
            end
            return table[k]
        end,
    })
end

--- Derive the column set from the rows themselves, so a table gains filters for exactly the fields it has.
function resources.autowrap(tbl)
    local seen, cols = {}, {}
    for _, row in pairs(tbl) do
        if type(row) == 'table' then
            for k in pairs(row) do
                if not seen[k] then seen[k] = true; cols[#cols + 1] = k end
            end
        end
    end
    return resources.wrap(tbl, cols)
end

-- The host installs the raw tables on the `res` global before an addon requires this. Wrap every one of
-- them, so `res.bags:equippable(true)` and friends work regardless of which table an addon reaches for.
if type(res) == 'table' then
    for name, tbl in pairs(res) do
        if type(tbl) == 'table' and getmetatable(tbl) == nil then
            resources.autowrap(tbl)
        end
        resources[name] = tbl
    end
end

return setmetatable(resources, {
    __index = function(_, k)
        -- A table the host does not build loads from the user's Windower res folder when it has that file
        -- (res.key_items, res.zones, ...). Otherwise an empty wrapped table rather than nil, so a chained query
        -- degrades to no results instead of erroring on a nil index.
        local rows = type(k) == 'string' and __vellichor_res_load and __vellichor_res_load(k)
        local tbl = rows and resources.autowrap(rows) or resources.wrap({}, {})
        rawset(resources, k, tbl)
        if rows and type(res) == 'table' then rawset(res, k, tbl) end
        return tbl
    end,
})
