-- Observe-only addon that records which Windower lifecycle events actually reach an addon. Exists so the
-- event plumbing is verified against a real addon going through the real loader, not just a probe harness.

_addon = _addon or {}
_addon.name = 'eventprobe'
_addon.commands = { 'ep' }

_ep = { command = 0, login = 0, zone = 0, status = 0, last = '', args = '', unhandled = '' }

windower.register_event('addon command', function(...)
    _ep.command = _ep.command + 1
    _ep.last = table.concat({ ... }, ' ')
    _ep.args = _ep.last
end)

windower.register_event('unhandled command', function(...)
    _ep.unhandled = table.concat({ ... }, ' ')
end)

windower.register_event('login', function(name)
    _ep.login = _ep.login + 1
    _ep.last = tostring(name)
end)

windower.register_event('zone change', function(zone)
    _ep.zone = _ep.zone + 1
    _ep.last = tostring(zone)
end)

windower.register_event('status change', function(new, old)
    _ep.status = _ep.status + 1
    _ep.last = tostring(old) .. '->' .. tostring(new)
end)
