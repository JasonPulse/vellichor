# LuaJIT patches

## luajit-windower-syntax.patch

Windower 4 does not ship stock Lua. It ships a patched parser, and its own libraries use the extensions, so
GearSwap cannot load its dependencies on an unmodified LuaJIT. Since the goal is running addons unmodified,
the parser is patched rather than the addons.

Applies to `src/lj_parse.c` on LuaJIT v2.1. Three extensions, all gated so stock syntax is untouched:

1. Method call on a literal. `'fmt':format(x)` and `true:fn()` instead of `('fmt'):format(x)`. Gated on a
   `:` lookahead, so `f"str"` and every other literal-argument form parses exactly as before. Windower's own
   libraries use this in 32 places across 7 files.
2. The same for number, nil, true and false literals, which `libs/functions.lua` relies on.
3. Calling a function literal directly: `function() ... end()` without wrapping parentheses. With no call
   suffix the result is identical to the stock path.

Rebuild with `make MACOSX_DEPLOYMENT_TARGET=11.0` and copy `src/libluajit.so` to
`native/osx-arm64/libluajit.dylib`.

### Verification

A 12-case regression sweep over the forms the patch must not disturb passes 12/12, covering `('x'):upper()`,
`f'hi'`, `f"hi"`, table constructors, concatenation, string indexing, `#'abc'`, and the two forms that must
still be rejected (`'x'.upper` and `'x'()`). The extensions themselves are checked with a metatable on
strings, booleans and numbers.

Note `__unp`, Windower's unary-plus metamethod, is only ever assigned as a table key in these libraries and
never used as an operator, so stock Lua ignores it and no patch is needed.
