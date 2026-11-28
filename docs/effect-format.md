# Effect generators (chunk 0x05)

What is known of FFXI's particle generators, the chunks named g000, gs00, ho06 and so on that sit in
effect DATs and in zone DATs' effect directories (mizu, umi1, taki...). Read from AltanaView's decompiled
effect runtime (2026-10-10; AltanaView is an effect viewer, so it implements them). Function names below
are Ghidra's for `AltanaView_u.exe` (CAProjects/AltanaViewer mirror, `upx -d`).

Offsets are from the chunk's own start, which is 16 bytes before the payload `ChunkReader` hands out.

## Header (0x90 bytes)

`FUN_0040d5a0` builds a generator from a chunk:

| Offset  | Size | Use |
|---------|------|-----|
| 0x10    | u32  | flags, copied to the generator (`+0x48`); bits 4..9 or 10..15 pick a bone, 3 keeps the parent transform |
| 0x76    | u16  | emission interval: `(value + 1) * const` seconds between bursts |
| 0x78    | u8   | particles per burst, minus one |
| 0x79    | u8   | `== 0x10` sets a flag at `+0x5C` |
| 0x80    | u32  | start of stream 0 (generator ops) |
| 0x84    | u32  | start of stream 1 (particle init ops) |
| 0x88    | u32  | start of stream 2 (particle update ops) |
| 0x8C    | u32  | start of stream 3 (particle expiry ops) |

Everything from 0x90 to the end of the chunk is copied as the op data. A stream that is empty is a single
op 0x00.

## Ops

Every op starts with a u32 header word:

- bits 0..7: the op
- bits 8..12: the op's length in u32 words, header included (the walk is `ptr += (ptr[1] & 0x1F) * 4`)
- bits 13..31: a field index; the op works on particle float `0x42 + index`

A stream ends at op 0x00. The bits above the length in byte 1 are flags, not length.

### Stream 0, the generator (`FUN_0040e0b0`)

- `0x11` with a non-zero second word calls `FUN_0040e580`.

### Stream 1, particle init (`FUN_0040e650`)

Runs once per new particle, then runs the update once.

- `0x02`, `0x0B`, `0x12`: set the field's vec3 to the three floats that follow.
- `0x03`, `0x0C`, `0x13`: add a random vec3 to the field, each axis uniform in `[-a, +a]` for the following floats.
- `0x06`: add a random offset to the position: radius `rand * w1 + w2`, random yaw and pitch.
- `0x07`: as `0x06` but scaled per axis (words 3..5) and rotated (words 6, 7).
- `0x4F`: add a point from a table (a path), cycling with the particle count.
- `0x01` (read by `FUN_0040d790` while building the generator): what to draw and for how long. Word 1
  (+0x04) render flags (to generator `+0x1A8`); word 3 (+0x0C) the drawable's four-character id; words
  5..7 (+0x14) a position; byte +0x20 extra bytes per particle (stride `+0x108`); byte +0x21 the
  drawable's chunk type: `0x1F`, `0x21` or `0x25` (written `0x0B`, `0x0E` or `0x1D` mean the same three),
  `0x3D`; the id "ring" with type `0x24` is a built-in ring; u16 +0x22 the particle lifetime
  (`value * const`, to `+0x1C8`).
- `0x1E`: word 1 to generator `+0x1CC`.
- `0x21`..`0x2F`, `0x33`..`0x36`, `0x59`..`0x5B`: word 2 names a 0x19 keyframe chunk, resolved to its
  data when the generator is built.
- `0x4F` resolves word 2 to a 0x3E chunk (the path table); `0x55` resolves +0x10 to a 0x20 texture.
- `0x08`: add `w1` times a direction (from `FUN_0042d4fd`) to the field; `0x41` the same times `rand * w1`.
- `0x09`: set rotation (floats 0x23..0x25) to the three floats; `0x0A` add a random `[-a, +a]` to each.
- `0x0F`: set scale (0x26..0x28); `0x10` add `rand * a` per axis; `0x11` add one `rand * w1` to all three.
- `0x16`: set colour RGBA (0x29..0x2C) from the four bytes of word 1, each `byte / 255`; `0x17` adds a
  random amount per channel, `0x18` the same random amount to R, G and B.
- `0x67`: set the position from the field so that it arrives back at the origin over the lifetime.
- also handled, not yet read: `0x1F`, `0x31`, `0x3B`, `0x3C`, `0x44`, `0x45`, `0x47`, `0x53`, `0x55`, `0x6A`.

### Stream 2, particle update (`FUN_0040f4b0`)

Runs every frame with `dt` (scaled by a constant).

- `0x02`, `0x05`, `0x08`: add `dt * field` to the particle's position (floats 0x20..0x22), rotation
  (0x23..0x25) or scale (0x26..0x28). The field is a velocity.
- `0x03`, `0x06`, `0x09`: add `dt * (the three floats)` to the field: acceleration on that velocity.
- `0x0F` to `0x21`: drive particle float `op + 0x11` from a keyframe curve over the particle's life
  (`FUN_0040f820`); `0x12` to `0x14` scale the curve by pi (angles).
- `0x35` to `0x37`: the same for particle floats `op + 2`.
- `0x27`, `0x28`: add `dt * w1` to particle float `op + 6`.
- `0x2C`: multiply the field's vec3 by `w1 ^ dt` (damping).
- `0x25`: copy the particle to the object the field points at.
- `0x33`, `0x46`: hand the field's object to `FUN_0040f8b0`.

### Stream 3, expiry (`FUN_0040d790`)

- `0x01`: start another generator, found by the four-character id in word 2 among the DAT's 0x05 chunks.
  Generators chain this way.
- `0x05`: sets a flag at `+0x5E`.

## Keyframe curves (chunk 0x19)

`FUN_0040f820` evaluates one: the data is (time, value) float pairs from payload +8, time running over the
particle's normalised life (0 to 1). It walks forward to the pair whose time passes the particle's, then
interpolates linearly between it and the one before; angle channels multiply the value by pi.

## Units

Constants in AltanaView's `.rdata`: `0x452C40` is 1/60 (intervals and lifetimes count 60 Hz frames:
interval `(u16 + 1) / 60` s, lifetime `u16 / 60` s), `0x452C50` is 60 (the update's `dt` in seconds times
60, so velocities are per frame), `0x452C38` is 2^-32 (a random u32 to `[0, 1)`), `0x452C04` 1/255.

## Sprites (chunk 0x21)

`FUN_0040c360` loads one: u16 payload +2 the frame count, byte +4 picks a frame header of 4 bytes (0) or
20 (non-zero), payload +8 a 16-byte texture name (a 0x20 chunk), frames from payload +0x18. Each frame
is its header, whose byte +2 is the quad count, then that many 0x90-byte quads. A quad is four vertices of
six floats (x, y, z, then a sign and the u, v texture coordinates), followed by colours (0x80808080 seen).
Fire's fai0 is 16 frames of one 3.9-unit quad stepping across a 4 x 4 texture sheet.

## The ring (drawable "ring", type 0x24)

Built in, no chunk. Init op `0x3A` hands its words to the ring's setter (`FUN_0040d0f0`): words 0..2 three
radii, words 4..6 a colour for each (RGBA bytes; the setter swaps them into D3D's ARGB), the byte at word 8
the segment count. `FUN_0040d160` draws an untextured strip in the ring's xy plane through the three radii,
each vertex coloured by its radius's colour times the particle's colour. Cure's rings: radii 1, 3.8, 6.4,
alpha 0, 0x80, 0.

## Drawables (chunk 0x1F)

`FUN_0040b9d0` loads one: payload +4 is a texture count, u16 +6 a second count, then that many u16s, then
(when textures are named) 16-byte texture names each resolved to a 0x20 chunk in the DAT, then the
geometry: a triangle list of 36-byte vertices (x, y, z, normal, BGRA colour, u, v), drawn by `FUN_0040bb80`
with each vertex colour times the particle's colour and the uv shifted by particle floats 0x2D/0x2E.
Zone 129's waterfalls (tka1, tkb1) are drawables of this type. Types 0x21 and 0x25 load through `FUN_0040c360` and `FUN_0040c890`, not yet read.

## The particle

Floats, as far as read: 0x00..0x0F a matrix copied from the generator, 0x20..0x22 position, 0x23..0x25
rotation, 0x26..0x28 scale, 0x3B age in seconds, 0x3C age over lifetime (lifetime at generator `+0x1C8`),
0x3D..0x3F the last frame's movement, 0x40 the generator, 0x42 onward the op fields.

## The timeline (chunk 0x07 "main")

Same op words. Payload +0x10..+0x1C hold four stream starts (chunk-relative); stream 1 (+0x14) is the
schedule, run in order:

- `0x02`: start the generator named in word 2. Word 1: low u16 the delay from now, high u16 how long it
  emits, both in 60 Hz frames (0 is one burst).
- `0x18`, `0x3E`: wait word 1's frames.
- `0x03`: a motion by name ("mdam" on the target, "proc" at the end); `0x3C` the caster's motion ("shbk");
  `0x2A` a colour (`ff800080`, `80808080` on Fire). Not played yet.

Fire: g006 and gs00 (its sound) at once, g000 at frame 9 for 10, g005 for 60, g001 for 20, wait 26 + 12,
g004 for 100, "mdam", g002 for 80, g003 at +50 for 80, "proc".

## Zone placement records

The water records in zone DATs (Vellichor.Dat.PlacementRecord) are the same chunk type: stream 1's op
0x01 names the model and its position, 0x09 its rotation, 0x0F its scale.
