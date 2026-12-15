#!/usr/bin/env python3
"""Offline extractor for WARNO native 2D unit card icons (UnitIcons-NATO / UnitIcons-PACT).

Reads unencrypted Eugen EDAT v2/v3 archives under WARNO/Data/PC/ using Python 3.14+ stdlib
only (compression.zstd + zlib + struct), crops each unit card from the 4096x4096 RGBA8
atlases into standalone PNG files, and builds _aliases.json from ButtonTexturesUnites.ndf.
"""
import argparse
import concurrent.futures
import glob
import json
import os
import re
import struct
import sys
import time
import zlib
from compression import zstd


def iter_edat_files(path):
    with open(path, "rb") as f:
        h = f.read(64)
        if len(h) < 40 or h[:4] != b"edat":
            return []
        ver = struct.unpack_from("<I", h, 4)[0]
        if ver == 2:
            dir_off, dir_len, data_off = struct.unpack_from("<3I", h, 25)
        elif ver == 3:
            dir_off, dir_len = struct.unpack_from("<2I", h, 8)
            data_off = struct.unpack_from("<Q", h, 16)[0]
        else:
            return []
        if dir_len == 0:
            return []
        f.seek(dir_off)
        buf = f.read(dir_len)

    out = []

    def walk(start, end, prefix):
        q = start
        while q < end:
            if q + 8 > end:
                break
            g_len, e_len = struct.unpack_from("<II", buf, q)
            if g_len == 0:
                if q + 41 > end:
                    break
                off, sz = struct.unpack_from("<QQ", buf, q + 8)
                nul = buf.find(b"\x00", q + 40, end)
                if nul < 0:
                    break
                name = prefix + buf[q + 40 : nul].decode("utf-8", "replace")
                if name:
                    out.append((name, data_off + off, sz))
                if e_len == 0:
                    break
                q += e_len
            else:
                nul = buf.find(b"\x00", q + 8, q + g_len)
                name = buf[q + 8 : nul].decode("utf-8", "replace") if nul >= 0 else ""
                sub_s = q + g_len
                sub_e = (q + e_len) if e_len else end
                if sub_s < sub_e:
                    walk(sub_s, sub_e, prefix + name)
                if e_len == 0:
                    break
                q += e_len

    walk(0, len(buf), "")
    return out


def parse_atlas(raw):
    zpos = raw.find(b"\x28\xb5\x2f\xfd")
    if zpos < 0:
        raise ValueError("Zstd frame not found in atlas")
    dec = zstd.ZstdDecompressor().decompress(raw[zpos:])
    toc_pos = dec.rfind(b"TOC0")
    if toc_pos < 0:
        raise ValueError("TOC0 not found in decompressed atlas")
    count = struct.unpack_from("<I", dec, toc_pos + 4)[0]
    secs = {}
    p = toc_pos + 8
    for _ in range(count):
        tag = dec[p : p + 4].decode("ascii")
        sec_off, sec_len = struct.unpack_from("<QQ", dec, p + 8)
        secs[tag] = (sec_off - 40, sec_len)
        p += 24

    strg = []
    p, end = secs["STRG"][0], secs["STRG"][0] + secs["STRG"][1]
    while p < end:
        slen = struct.unpack_from("<I", dec, p)[0]
        p += 4
        strg.append(dec[p : p + slen].decode("utf-8", "replace"))
        p += slen

    containers = []
    sprites = []
    p, end = secs["OBJE"][0], secs["OBJE"][0] + secs["OBJE"][1]
    while p < end:
        end_m = dec.find(b"\xab\xab\xab\xab", p, end)
        if end_m < 0:
            break
        cls = struct.unpack_from("<I", dec, p)[0]
        q = p + 4
        if cls == 0:
            fname, cw, ch = "", 0, 0
            while q < end_m:
                pid, ptype = struct.unpack_from("<II", dec, q)
                q += 8
                if ptype == 0x1C:
                    fname = strg[struct.unpack_from("<I", dec, q)[0]]
                    q += 4
                elif ptype == 0x1F:
                    cw, ch = struct.unpack_from("<II", dec, q)
                    q += 8
                else:
                    raise ValueError(f"Unsupported container prop type {hex(ptype)}")
            containers.append((fname, cw, ch))
        elif cls == 1:
            part = ""
            u0 = v0 = u1 = v1 = pw = ph = 0.0
            cid = 0
            while q < end_m:
                pid, ptype = struct.unpack_from("<II", dec, q)
                q += 8
                if ptype == 0x1C:
                    part = strg[struct.unpack_from("<I", dec, q)[0]]
                    q += 4
                elif ptype == 0x21:
                    f1, f2 = struct.unpack_from("<ff", dec, q)
                    q += 8
                    if pid == 3:
                        u1, v1 = f1, f2
                    elif pid == 4:
                        pw, ph = f1, f2
                    elif pid == 6:
                        u0, v0 = f1, f2
                elif ptype == 0x09:
                    _, cid, _ = struct.unpack_from("<III", dec, q)
                    q += 12
                else:
                    raise ValueError(f"Unsupported sprite prop type {hex(ptype)}")
            sprites.append((part, cid, u0, v0, u1, v1, pw, ph))
        p = end_m + 4
    return containers, sprites


def decode_tgv(raw):
    ver, comp, w, h, iw, ih = struct.unpack_from("<6I", raw, 0)
    mip_cnt, fmt_len = struct.unpack_from("<HH", raw, 24)
    fmt = raw[28 : 28 + fmt_len].decode("ascii")
    if fmt != "A8B8G8R8_LIN":
        raise ValueError(f"Unexpected TGV pixel format: {fmt}")
    zpos = raw.find(b"ZSTD", 28 + fmt_len)
    if zpos < 0:
        raise ValueError("ZSTD block not found in TGV")
    fpos = raw.find(b"\x28\xb5\x2f\xfd", zpos)
    if fpos < 0:
        raise ValueError("Zstd frame magic not found in TGV")
    pixels = zstd.ZstdDecompressor().decompress(raw[fpos:])
    if len(pixels) < w * h * 4:
        raise ValueError(f"Decompressed pixel buffer too small: {len(pixels)} < {w*h*4}")
    return w, h, pixels


def encode_png(w, h, rgba_bytes):
    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    ihdr = struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0)
    stride = w * 4
    # Use PNG Sub filter (type 1) or None (0); None is fast and zlib level 6 compresses nicely
    rows = bytearray((stride + 1) * h)
    mv_src = memoryview(rgba_bytes)
    for y in range(h):
        dst = y * (stride + 1)
        rows[dst] = 0
        rows[dst + 1 : dst + 1 + stride] = mv_src[y * stride : (y + 1) * stride]
    comp = zlib.compress(rows, 6)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", comp) + chunk(b"IEND", b"")


def write_sprite_task(args):
    out_path, sw, sh, crop = args
    data = encode_png(sw, sh, crop)
    with open(out_path, "wb") as f:
        f.write(data)
    return len(data)


def parse_button_textures_ndf(text):
    # Matches ("Texture_Button_Unit_<ID>", ... FileName = ".../<File>.png")
    pat = re.compile(
        r'\("Texture_Button_Unit_([^"]+)"[^\n]*?FileName\s*=\s*"([^"]+)"',
        re.IGNORECASE,
    )
    mapping = {}
    for m in pat.finditer(text):
        uid = m.group(1).strip()
        fn = os.path.basename(m.group(2).strip().replace("\\", "/"))
        if uid and fn:
            mapping[uid] = fn
    return mapping


def main():
    script_dir = os.path.dirname(os.path.abspath(__file__))
    warnerd_dir = os.path.abspath(os.path.join(script_dir, "..", ".."))
    default_warno = os.path.abspath(os.path.join(warnerd_dir, "..", ".."))
    default_out = os.path.join(warnerd_dir, "unit-icons")

    ap = argparse.ArgumentParser(description="Extract WARNO 2D unit card icons into an external directory.")
    ap.add_argument("--warno-dir", default=default_warno, help="Path to WARNO install folder")
    ap.add_argument("--out-dir", default=default_out, help="Destination directory for extracted PNGs")
    ap.add_argument("--workers", type=int, default=min(12, max(4, (os.cpu_count() or 4))), help="PNG encoder threads")
    args = ap.parse_args()

    t0 = time.time()
    pc_root = os.path.join(args.warno_dir, "Data", "PC")
    if not os.path.isdir(pc_root):
        print(f"ERROR: WARNO Data\\PC directory not found: {pc_root}", file=sys.stderr)
        return 1

    # Gather all ZZ_*.dat and Game.dat sorted by highest revision segment ascending
    zz_dats = []
    game_dats = []
    for p in glob.glob(os.path.join(pc_root, "**", "*.dat"), recursive=True):
        bn = os.path.basename(p).lower()
        if os.path.getsize(p) < 4096:
            continue
        nums = [int(x) for x in os.path.relpath(p, pc_root).replace("/", "\\").split("\\") if x.isdigit()]
        rev = max(nums) if nums else 0
        if bn.startswith("zz_"):
            zz_dats.append((rev, p))
        elif bn == "game.dat":
            game_dats.append((rev, p))
    zz_dats.sort()
    game_dats.sort()

    max_rev = max([r for r, _ in zz_dats] + [r for r, _ in game_dats] + [0])
    print(f"Scanning {len(zz_dats)} ZZ_*.dat archives (latest rev {max_rev})...")

    index = {}
    for rev, p in zz_dats:
        for name, off, sz in iter_edat_files(p):
            low = name.lower()
            if "uniticons-nato/" in low or "uniticons-pact/" in low:
                index[low] = (name, p, off, sz, rev)

    # Extract latest ButtonTexturesUnites.ndf from Game.dat (or Mods fallback)
    ndf_text = None
    ndf_source = None
    for rev, p in reversed(game_dats):
        for name, off, sz in iter_edat_files(p):
            if name.lower().endswith("generated/userinterface/textures/buttontexturesunites.ndf"):
                with open(p, "rb") as f:
                    f.seek(off)
                    ndf_text = f.read(sz).decode("utf-8", "replace")
                ndf_source = f"{os.path.relpath(p, pc_root)}:{name}"
                break
        if ndf_text:
            break

    os.makedirs(args.out_dir, exist_ok=True)
    extracted_files = {}  # lower_name -> actual_name
    total_bytes = 0
    total_sprites = 0
    skipped_missing_page = 0

    for faction in ("uniticons-nato", "uniticons-pact"):
        akey = f"pc/atlas/{faction}/texturesmall.atlas"
        if akey not in index:
            print(f"WARN: atlas missing: {akey}")
            continue
        _, apath, aoff, asz, arev = index[akey]
        with open(apath, "rb") as f:
            f.seek(aoff)
            araw = f.read(asz)
        containers, sprites = parse_atlas(araw)
        print(f"[{faction}] rev={arev} containers={len(containers)} sprites={len(sprites)}")

        # Group sprites by container page so we only decode each 4096x4096 page once and keep RAM low
        by_cid = {}
        for sp in sprites:
            by_cid.setdefault(sp[1], []).append(sp)

        for cid, group in sorted(by_cid.items()):
            cname, cw, ch = containers[cid]
            tkey = cname.replace("ZZ:/", "").replace(".png", ".tgv").lower()
            if tkey not in index:
                skipped_missing_page += len(group)
                print(f"  WARN: missing atlas page {tkey} ({len(group)} sprites)")
                continue
            _, tp, toff, tsz, trev = index[tkey]
            with open(tp, "rb") as f:
                f.seek(toff)
                traw = f.read(tsz)
            tw, th, pix = decode_tgv(traw)

            tasks = []
            for part, _, u0, v0, u1, v1, pw, ph in group:
                bn = os.path.basename(part)
                if not bn.lower().endswith(".png"):
                    continue
                if bn.lower() == "default.png":
                    continue
                x0 = max(0, int(round(u0 * tw)))
                y0 = max(0, int(round(v0 * th)))
                sw = max(1, min(tw - x0, int(round(pw))))
                sh = max(1, min(th - y0, int(round(ph))))
                crop = bytearray(sw * sh * 4)
                for row in range(sh):
                    src_off = ((y0 + row) * tw + x0) * 4
                    dst_off = row * sw * 4
                    crop[dst_off : dst_off + sw * 4] = pix[src_off : src_off + sw * 4]
                out_path = os.path.join(args.out_dir, bn)
                extracted_files[bn.lower()] = bn
                tasks.append((out_path, sw, sh, crop))

            with concurrent.futures.ThreadPoolExecutor(max_workers=args.workers) as pool:
                for nbytes in pool.map(write_sprite_task, tasks):
                    total_bytes += nbytes
                    total_sprites += 1

            print(f"  page {cid+1}/{len(containers)} ({os.path.basename(tkey)}, rev={trev}, {tw}x{th}): {len(tasks)} PNGs")

    aliases = {}
    ndf_total = 0
    if ndf_text:
        ndf_map = parse_button_textures_ndf(ndf_text)
        ndf_total = len(ndf_map)
        for uid, target_fn in ndf_map.items():
            actual = extracted_files.get(target_fn.lower())
            if not actual:
                continue
            if actual.lower() != (uid + ".png").lower():
                aliases[uid] = actual
        print(f"Parsed {ndf_source}: {ndf_total} entries, {len(aliases)} non-trivial aliases")
    else:
        print("WARN: ButtonTexturesUnites.ndf not found in Game.dat; _aliases.json will be empty")

    with open(os.path.join(args.out_dir, "_aliases.json"), "w", encoding="utf-8") as f:
        json.dump(aliases, f, ensure_ascii=False, indent=2, sort_keys=True)

    manifest = {
        "extractedUtc": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
        "warnoRevision": max_rev,
        "ndfSource": ndf_source,
        "ndfEntries": ndf_total,
        "pngCount": len(extracted_files),
        "aliasCount": len(aliases),
        "skippedMissingPage": skipped_missing_page,
        "totalMB": round(total_bytes / 1048576.0, 2),
    }
    with open(os.path.join(args.out_dir, "_manifest.json"), "w", encoding="utf-8") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)

    dt = time.time() - t0
    print(f"DONE: {len(extracted_files)} PNGs ({total_bytes/1048576.0:.1f} MB), {len(aliases)} aliases, elapsed {dt:.1f}s")
    return 0


if __name__ == "__main__":
    sys.exit(main())
