-- ping: a tiny, SAFE sample Windower-style addon that proves the loader + hooks work without mutating
-- any real packet (it only observes + counts). Copy this shape for real addons.
_G._ping_loaded = true
_G._ping_ticks = 0
_G._ping_pkts = 0
windower.register_event('prerender', function() _ping_ticks = _ping_ticks + 1 end)
windower.register_event('incoming chunk', function(id, data) _ping_pkts = _ping_pkts + 1 end) -- observe only (no return)
windower.add_to_chat(0, 'ping loaded')
