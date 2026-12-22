#!/usr/bin/env python3
"""Extract WARNO's original CMD and RECO 1/2/3 role icons from public retail EDAT archives.

The four source textures are PC/Texture/Assets/2D/Interface/Common/TFS/{cmd,recon1,recon2,recon3}.tgv.
The script scans every public Data/PC archive, takes the highest revision that contains each
entry (the textures last changed in rev 197351 and remain the live assets in rev 217301), and
decodes the TGV to its native-resolution RGBA PNG without redrawing or recoloring it.
"""
import argparse
import glob
import os
import re
import struct
import sys
from compression import zstd
import zlib

SOURCES = {
    "cmd.png": "PC/Texture/Assets/2D/Interface/Common/TFS/cmd.tgv",
    "reco1.png": "PC/Texture/Assets/2D/Interface/Common/TFS/recon1.tgv",
    "reco2.png": "PC/Texture/Assets/2D/Interface/Common/TFS/recon2.tgv",
    "reco3.png": "PC/Texture/Assets/2D/Interface/Common/TFS/recon3.tgv",
}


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


def decode_tgv(raw):
    ver, comp, w, h, iw, ih = struct.unpack_from("<6I", raw, 0)
    if ver != 3 or comp != 2:
        raise ValueError(f"Unsupported TGV encoding ver={ver} comp={comp}")
    mip_cnt, fmt_len = struct.unpack_from("<HH", raw, 24)
    fmt = raw[28 : 28 + fmt_len].decode("ascii")
    if fmt != "A8B8G8R8_LIN":
        raise ValueError(f"Unexpected TGV pixel format: {fmt}")
    zpos = raw.find(b"\x28\xb5\x2f\xfd", 28 + fmt_len)
    if zpos < 0:
        raise ValueError("Zstd frame magic not found in TGV")
    pixels = zstd.ZstdDecompressor().decompress(raw[zpos:])
    if len(pixels) < w * h * 4:
        raise ValueError(f"Decompressed pixel buffer too small: {len(pixels)} < {w*h*4}")
    return w, h, pixels


def encode_png(w, h, rgba_bytes):
    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    ihdr = struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0)
    stride = w * 4
    rows = bytearray((stride + 1) * h)
    mv_src = memoryview(rgba_bytes)
    for y in range(h):
        dst = y * (stride + 1)
        rows[dst] = 0
        rows[dst + 1 : dst + 1 + stride] = mv_src[y * stride : (y + 1) * stride]
    comp = zlib.compress(rows, 9)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", comp) + chunk(b"IEND", b"")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--pc-root", default=r"D:\SteamLibrary\steamapps\common\WARNO\Data\PC")
    ap.add_argument("--out-dir", required=True)
    args = ap.parse_args()
    want_rev = "217301"
    archives = []
    for p in glob.glob(os.path.join(args.pc_root, "**", "*.dat"), recursive=True):
        bn = os.path.basename(p).lower()
        if not (bn.startswith("zz_") or bn in ("game.dat", "data.dat", "datacommon.dat")):
            continue
        rel = os.path.relpath(p, args.pc_root).replace("\\", "/")
        nums = [int(x) for x in rel.split("/") if x.isdigit()]
        if nums and max(nums) > int(want_rev):
            raise SystemExit(f"Retail directory contains revision newer than requested {want_rev}: {rel}")
        archives.append((max(nums) if nums else 0, rel, p))
    archives.sort()
    hits = {v: [] for v in SOURCES.values()}
    for rev, rel, p in archives:
        for name, off, sz in iter_edat_files(p):
            if name in hits:
                hits[name].append((rev, sz, rel, p, off))
    os.makedirs(args.out_dir, exist_ok=True)
    for out_name, src in SOURCES.items():
        if not hits[src]:
            raise SystemExit(f"Source entry missing from public retail archives: {src}")
        rev, sz, rel, p, off = hits[src][-1]
        with open(p, "rb") as f:
            f.seek(off)
            raw = f.read(sz)
        w, h, pix = decode_tgv(raw)
        # Verify alpha actually carries a visible shape; do not synthesize or retouch pixels.
        alphas = pix[3::4]
        nonzero = sum(1 for a in alphas if a)
        if nonzero == 0 or nonzero == len(alphas):
            raise SystemExit(f"Unexpected alpha channel in {src}: {nonzero}/{len(alphas)} non-zero")
        out_path = os.path.join(args.out_dir, out_name)
        with open(out_path, "wb") as f:
            f.write(encode_png(w, h, pix))
        print(f"{out_name} <- {src} @ {rel} (entry rev {rev}, {sz} bytes) {w}x{h} alpha_nonzero={nonzero}/{len(alphas)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
