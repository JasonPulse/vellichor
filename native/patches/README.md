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

macOS is universal (arm64 + x86_64), from the same patched tree: `make MACOSX_DEPLOYMENT_TARGET=11.0` for
arm64, then after `make clean` an x86_64 build with
`make HOST_CC="cc -arch arm64" STATIC_CC="cc -arch x86_64" DYNAMIC_CC="cc -arch x86_64 -fPIC"
TARGET_LD="cc -arch x86_64" TARGET_SYS=Darwin MACOSX_DEPLOYMENT_TARGET=11.0`, and
`lipo -create <arm64 libluajit.so> <x86_64 libluajit.so> -output native/osx/libluajit.dylib`.

Windows (x64), cross-built on the Mac with Homebrew's `mingw-w64`, from the same patched v2.1 tree:
`make HOST_CC=cc CROSS=x86_64-w64-mingw32- TARGET_SYS=Windows`, then copy `src/lua51.dll` to
`native/win-x64/lua51.dll`. It needs only KERNEL32 and the Universal CRT, both part of Windows 10 and later.

An exported build cannot load a library out of its .pck, so the release workflow copies the file beside the
executable (Vellichor.exe, or Vellichor.app/Contents/MacOS), and `LuaState` looks there before `native/`.

### Verification

A 12-case regression sweep over the forms the patch must not disturb passes 12/12, covering `('x'):upper()`,
`f'hi'`, `f"hi"`, table constructors, concatenation, string indexing, `#'abc'`, and the two forms that must
still be rejected (`'x'.upper` and `'x'()`). The extensions themselves are checked with a metatable on
strings, booleans and numbers.

Note `__unp`, Windower's unary-plus metamethod, is only ever assigned as a table key in these libraries and
never used as an operator, so stock Lua ignores it and no patch is needed.
