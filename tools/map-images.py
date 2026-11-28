#!/usr/bin/env python3
"""Build data/map-images.json: the game's own painted map art, by zone.

The in-game map is an IMG texture (chunk type 0x20) living one-per-DAT. Its 16-byte id string is
two fixed-width fields of eight: a bank name and the image name. The image name is always
m_<zone>_<index>, zero padded, where zone is the zone id and index counts the floors or sections
of that zone. The bank differs by era and means nothing to us: the base game uses "menumap",
downloadable expansions "dl_data", and the expansion packs "ex2_data" and friends, which fill all
eight bytes and so leave no space between the two fields. Splitting on whitespace missed every one
of those: 333 of the 583 map DATs.

Each of those DATs also carries a 0x31 chunk, and after its two 17-byte name fields come the
image's four corners as little-endian int16 pairs. Every map comes out 512 by 512 in those units,
so the rectangle is in map units and the per-zone scale that turns a world position into map units
is NOT here. The corners are recorded anyway: they are the offset half of the transform, and they
differ per zone (Windurst Woods starts at -256,-288 where East Sarutabaruta starts at -256,-256).

Run against a real install or the corpus:

    python3 -I tools/map-images.py corpus data/map-images.json

Cross-check: the FFXI Remapster map pack (github.com/.../XICombinedMaps) replaces exactly the DATs
that hold map art, so its file list is an independent list of what this scan should find. Pass it
as a third argument and the script reports the difference instead of guessing.
"""

import json
import os
import re
import struct
import sys

IMG_CHUNK = 0x20
PLACEMENT_CHUNK = 0x31
# "menumap m_241_00" / "dl_data m_015_00": the bank is free-form, the image name is not.
IMAGE_NAME = re.compile(r"^m_(\d{3})_(\d{2})$")


def walk_chunks(data, max_chunks=8000):
    """Yield (type, offset, length) for a DAT that is a linear chunk stream."""
    pos = 0
    seen = 0
    while pos + 16 <= len(data) and seen < max_chunks:
        packed = struct.unpack_from("<I", data, pos + 4)[0]
        kind = packed & 0x7F
        length = ((packed >> 7) & 0x7FFFF) * 16
        if length <= 0 or pos + length > len(data):
            return
        yield kind, pos, length
        pos += length
        seen += 1


def image_id(data, payload):
    """The IMG chunk's 16-byte id string, or None if this is not an IMG header."""
    if payload + 0x15 > len(data):
        return None
    if struct.unpack_from("<I", data, payload + 0x11)[0] != 40:  # BITMAPINFOHEADER size
        return None
    return data[payload + 1 : payload + 0x11].split(b"\x00")[0].decode("latin1")


def placement(data, payload, length):
    """Where a 0x31 chunk puts its image, in map units.

    Payload layout, the same in every map DAT checked (base game, dl_data and ex2_data alike):
      0   16 bytes  image id, lower case
      16  1 byte    0x01
      17  16 bytes  image id again, upper case for the base game
      33  1 byte    0x01
      34  int16     always 256
      36  int16[8]  four corners (x, y): top left, top right, bottom left, bottom right
      52  int16[2]  the image size in pixels, always 512 by 512

    The rectangle is always 512 by 512, so one map unit is one pixel. Its position differs per
    zone (Windurst Woods -256,-288; East Sarutabaruta -256,-256; Port San d'Oria -312,-248),
    which makes these the offset half of a world-to-image transform whose scale is elsewhere.
    """
    if payload + 56 > len(data):
        return None
    xs = struct.unpack_from("<8h", data, payload + 36)
    return [[xs[i], xs[i + 1]] for i in range(0, 8, 2)]


def rom_sets(root):
    """(set index, folder, vtable, ftable) for every ROM set present under root."""
    out = []
    for i in range(1, 20):
        suffix = "" if i == 1 else str(i)
        folder = os.path.join(root, "ROM" + suffix)
        table_dir = root if i == 1 else folder  # the base set keeps its tables at the root
        vpath = os.path.join(table_dir, f"VTABLE{suffix}.DAT")
        fpath = os.path.join(table_dir, f"FTABLE{suffix}.DAT")
        if not (os.path.exists(vpath) and os.path.exists(fpath) and os.path.isdir(folder)):
            continue
        with open(vpath, "rb") as f:
            vtable = f.read()
        with open(fpath, "rb") as f:
            ftable = f.read()
        out.append((i, folder, vtable, ftable))
    return out


def file_ids(root):
    """Reverse of the client's index: relative DAT path -> numeric file id."""
    rev = {}
    for index, folder, vtable, ftable in rom_sets(root):
        for fid in range(min(len(vtable), len(ftable) // 2)):
            if vtable[fid] != index:
                continue
            value = struct.unpack_from("<H", ftable, fid * 2)[0]
            path = os.path.join(folder, str(value >> 7), f"{value & 0x7F}.DAT")
            rev[os.path.relpath(path, root)] = fid
    return rev


def scan(root):
    """Every map image under root, as a list of records."""
    found = []
    for dirpath, _, names in os.walk(root):
        for name in names:
            if not name.upper().endswith(".DAT"):
                continue
            path = os.path.join(dirpath, name)
            try:
                with open(path, "rb") as f:
                    data = f.read(4 * 1024 * 1024)
            except OSError:
                continue
            if len(data) < 64:
                continue
            ident = corners = None
            width = height = 0
            for kind, offset, length in walk_chunks(data):
                if kind == IMG_CHUNK and ident is None:
                    got = image_id(data, offset + 16)
                    if got is None:
                        continue
                    if len(got) < 16 or not IMAGE_NAME.match(got[8:16].strip()):
                        continue
                    ident = got
                    width = struct.unpack_from("<i", data, offset + 16 + 0x15)[0]
                    height = struct.unpack_from("<i", data, offset + 16 + 0x19)[0]
                elif kind == PLACEMENT_CHUNK and corners is None:
                    corners = placement(data, offset + 16, length)
            if ident is None:
                continue
            bank, image = ident[:8].strip(), ident[8:16].strip()
            zone, index = IMAGE_NAME.match(image).groups()
            found.append(
                {
                    "zone": int(zone),
                    "index": int(index),
                    "bank": bank,
                    "image": image,
                    "dat": os.path.relpath(path, root).replace(os.sep, "/"),
                    "width": abs(width),
                    "height": abs(height),
                    "corners": corners,
                }
            )
    return found


def main():
    if len(sys.argv) < 3:
        print(__doc__)
        return 2
    root, out_path = sys.argv[1], sys.argv[2]
    records = scan(root)
    ids = file_ids(root)
    for r in records:
        r["fileId"] = ids.get(r["dat"].replace("/", os.sep))
    records.sort(key=lambda r: (r["zone"], r["index"]))

    by_zone = {}
    for r in records:
        by_zone.setdefault(str(r["zone"]), []).append(
            {k: r[k] for k in ("index", "image", "bank", "dat", "fileId", "width", "height", "corners")}
        )
    with open(out_path, "w") as f:
        json.dump(by_zone, f, indent=1, sort_keys=False)

    zones = len(by_zone)
    unmapped = sum(1 for r in records if r["fileId"] is None)
    print(f"{len(records)} map images across {zones} zones -> {out_path}")
    if unmapped:
        print(f"  {unmapped} had no FTABLE id (file present but not indexed)")
    zone0 = [r["dat"] for r in records if r["zone"] == 0]
    if zone0:
        print(f"  {len(zone0)} images named m_000_xx, zone unknown: {', '.join(zone0[:6])}")

    if len(sys.argv) > 3:
        pack = sys.argv[3]
        want = set()
        for dirpath, _, names in os.walk(pack):
            for name in names:
                if name.upper().endswith(".DAT"):
                    want.add(os.path.relpath(os.path.join(dirpath, name), pack).replace(os.sep, "/"))
        got = {r["dat"] for r in records}
        print(f"  map pack lists {len(want)} DATs; scan found {len(got)}")
        missing = sorted(want - got)
        if missing:
            print(f"  in the pack but not found by the scan ({len(missing)}): {', '.join(missing[:8])}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
