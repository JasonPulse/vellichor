# d_msg string container

Recovered by inspecting the shipped tables in this install, not from a spec. Implemented in
`Vellichor.Dat/DMsgDecoder.cs`, verified by `VELLICHOR_DMSGTEST=1` against two real files.

## Container

The whole file is XOR 0x80. After undoing that:

- `u32` at 0 is a header. Its purpose is not established; it is not needed to read the table.
- `u32` at 4 is the first entry's offset, and doubles as the offset table's own length, so
  `count = (offsets[0] - 4) / 4`.
- `u32` at `4 + i*4` for `i < count` is entry `i`'s offset.
- Entry `i` spans `[offsets[i], offsets[i+1])`; the last runs to end of file.
- Each entry starts with a 4-byte entry header, then the payload.

## Payload

Text with FFXI's inline control codes mixed in, then `0x00` padding to the entry boundary. `0x1F` followed
by one byte is a colour code; `0x07` introduces a sequence too. The decoder keeps printable ASCII and drops
the control bytes, which yields the readable line.

Verified counts: file id 7039 has 550 entries with text in 483 of them, file id 6500 has 15,869 entries
with text in 15,419.

## Census of tables in this install

948 files are d_msg-shaped. Classified by content:

- English: 188 files, clustered at ids 6500-6666, 68511-68543 and 85615-85634.
- French: 478 files, largest run 56335-56473.
- German: 279 files, largest run 55915-56053.

Those are global tables (item and ability names, system messages, event dialog banks). Note that the
"file id = base + zone id" hypothesis fits ids 55821 and 56241 for 116 of 119 zones, but decoding those
shows they are the German and French global tables at roughly 1 MB each, so the fit is coincidence rather
than a per-zone mapping.

## Remaining work

1. Per-zone NPC dialog lookup. A `0x036` TALKNUM carries a MesNum that indexes a zone's dialog table; which
   file id holds a given zone's table is not yet established, and it is not one of the runs above.
2. Control-code interpretation: colour, and the parameter placeholders that make a line like
   "[West Ronfaure/East Ronfaure/...]" a selectable list rather than literal text.

## Inline control codes

Recovered by lining real entries up against the server's own `scripts/zones/<Zone>/IDs.lua`, which lists
the index and the intended text of each line it sends. Every code below was read off an entry whose
meaning was already known from that comment, so none of it is inferred from shape alone.

Byte values are given after the whole-file XOR 0x80 has been undone.

- `0x07` ends a line. It is the line break, not `0x0A`.
- `0x0A <slot>` inserts a number. The slot indexes the packet's number array, so GIL_OBTAINED reads
  `Obtained <0A 00> gil.` and a two-number line uses `<0A 00>` and `<0A 01>`. This is the one code the
  decoder substitutes.
- `0x1F <colour>` sets the text colour for what follows. The argument byte MUST be consumed: it is often a
  printable character (`0x7B` is `{`, `0x79` is `y`), so skipping only the marker leaks a stray letter onto
  the front of the line. Nearly every entry in the system table starts with `1F 7B`.
- `0x11` inserts a name supplied by the packet.
- `0x01 0x05 <type> ...` is a typed reference: type `0x23` is an item, `0x33` a key item. The id comes
  from the packet, and rendering it needs the item tables.
- `0x0C <slot>[a/b/c]` picks the option the parameter's value indexes, counting from zero. This is how the
  Dynamis area list, the craft-guild list and the month list are stored, and the leading empty option in
  `[/January/February/...]` is simply index 0.
- `0x7F 0x92 <slot>[a/b]` is the plural form of the same idea: option 0 when the value is 1 and option 1
  otherwise, as in `another <0A 00> <7F 92 00>[day/days]` and `login point<7F 92 01>[/s]`.

  Both were mistaken for one code at first, and one rule genuinely cannot serve both: `[day/days]` needs
  option 0 for the value 1, while the month list needs index 12 for December. Finding the two distinct
  markers is what separated them.

## The three message banks

The server numbers into three different tables and they are NOT interchangeable: the same number means a
different line in each. All three were found by content, by matching the server's own enums against the
decoded text rather than by guessing at file ids.

- Zone dialog, `6420 + zoneId`. What NPCs say. Reached by 0x036, 0x027, 0x043 and 0x02A.
- System messages, file `7031`, 325 entries. The server's `MsgStd` enum. Reached by 0x009 and 0x053.
  Verified on "You must wait longer to perform that action" at 38, "examines you" at 89, "Event skipped"
  at 117, "You are not the party leader" at 21 and "There are no party members" at 36.
- Combat messages, file `7027`, 1,023 entries. The server's `MsgBasic` enum. Reached by 0x029 and 0x02D.
  Verified on "skill rises" at 38, "no effect on" at 75 and "gains the effect of" at 186.

The 0x029 header declares its field's type as `MsgStd`, which is wrong: every call site passes a `MsgBasic`
value. Trusting the declared type would have rendered the wrong line for every combat message.

One limit worth stating: combat lines carry article and verb-agreement groups (`[The /]`, `[gains/gain]`)
driven by the NAME parameters rather than by a number, and those are left visible. A visible group reads
oddly but is never wrong, which is the trade this decoder makes everywhere.
