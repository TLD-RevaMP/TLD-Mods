#!/usr/bin/env python3
"""Biomes' art file: the trees the forest uses, packed into one compressed file (Biomes.art) instead of loose files.

    python3 -I packart.py <TreePacks folder> <out Biomes.art> [--max 1024]

Why one file (2026-12-08): the packs' models are CC0, but many of their textures are stock photos (Textures.com,
texturelib) whose terms allow them inside a game but not handed out as textures on their own. Packed, they ship only
as part of the mod; CREDITS.md carries the credit lines those sites ask for.

What goes in: exactly what PackTrees.Catalog loads for the "elb" source (Trees psx, Vegetation, Arboles, the low-poly
pack's trees): the tree lists are read from PackTrees.cs itself, then each OBJ, its MTL and the textures the MTL names
(or that the loader's name rules find). Textures above --max pixels are scaled down (the game's own are 1K).

Format (read by Biomes.Art): b"BIOMESART" + uint32 version 1, then a raw-deflate stream of: uint32 count, and per
file: uint32 name length, UTF-8 name (the path under TreePacks, '/' separated), uint32 data length, data.
"""
import argparse, io, os, re, struct, sys, zlib
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
SOURCE = os.path.join(HERE, "..", "PackTrees.cs")
PACKS = ("psx", "veg", "arb", "obj1")   # the "elb" mix


def catalog():
    """per pack: (objDir, texDirs, every tree name in its cases) from PackTrees.Catalog"""
    src = open(SOURCE, encoding="utf-8").read()
    out = {}
    for pack in PACKS:
        m = re.search(r'case "%s":(.*?)break;' % pack, src, re.S)
        if not m: sys.exit(f"no case for {pack} in PackTrees.cs")
        block = m.group(1)
        obj_dir = re.search(r'objDir = "([^"]+)"', block).group(1)
        tex_dirs = re.findall(r'"([^"]+)"', re.search(r'texDirs = new\[\] \{([^}]*)\}', block).group(1))
        names_part = block[block.index("names ="):]
        names = set(re.findall(r'"([^"]+)"', names_part))
        out[pack] = (obj_dir, tex_dirs, sorted(names))
    return out


def mtl_textures(obj_path):
    """material -> texture file named in the OBJ's MTL; and the MTL paths"""
    d, mtls = {}, []
    base = os.path.dirname(obj_path)
    for line in open(obj_path, encoding="utf-8", errors="ignore"):
        if not line.startswith("mtllib"): continue
        p = os.path.join(base, line[6:].strip())
        if not os.path.isfile(p): continue
        mtls.append(p); cur = None
        for l in open(p, encoding="utf-8", errors="ignore"):
            l = l.strip()
            if l.startswith("newmtl"): cur = l[6:].strip()
            elif l.startswith("map_Kd") and cur: d[cur] = l[6:].strip()
    return d, mtls


def used_materials(obj_path):
    return {l.split(None, 1)[1].strip() for l in open(obj_path, encoding="utf-8", errors="ignore") if l.startswith("usemtl ") and len(l.split(None, 1)) > 1}


def find_texture(file, mat, dirs):
    """the loader's rules (PackTrees.FindTexture): the MTL's file name, else names made from the material"""
    names = [os.path.basename(file.replace("\\", "/"))] if file else []
    for ext in (".png", ".jpg"): names += [mat + ext, mat + "_Green" + ext, "Tree_" + mat + ext]
    for d in dirs:
        for n in names:
            p = os.path.join(d, n)
            if os.path.isfile(p): return p
    return None


def shrink(path, limit):
    data = open(path, "rb").read()
    im = Image.open(io.BytesIO(data))
    if max(im.size) <= limit: return data
    im.thumbnail((limit, limit), Image.LANCZOS)
    buf = io.BytesIO()
    if path.lower().endswith(".png"): im.save(buf, "PNG", optimize=True)
    else: im.convert("RGB").save(buf, "JPEG", quality=90)
    return buf.getvalue()


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("root"); ap.add_argument("out"); ap.add_argument("--max", type=int, default=1024)
    a = ap.parse_args()
    files, missing = {}, []
    for pack, (obj_dir, tex_dirs, names) in catalog().items():
        dirs = [os.path.join(a.root, t) for t in tex_dirs]
        for n in names:
            obj = os.path.join(a.root, obj_dir, n + ".obj")
            if not os.path.isfile(obj): missing.append(obj); continue
            files[os.path.relpath(obj, a.root)] = obj
            mats, mtls = mtl_textures(obj)
            for m in mtls: files[os.path.relpath(m, a.root)] = m
            for mat in used_materials(obj):
                t = find_texture(mats.get(mat), mat, dirs)
                if t: files[os.path.relpath(t, a.root)] = t
                else: missing.append(f"{obj}: texture for {mat}")
    raw = io.BytesIO(); raw.write(struct.pack("<I", len(files)))
    size_in = 0
    for rel, path in sorted(files.items()):
        data = shrink(path, a.max) if path.lower().endswith((".png", ".jpg", ".jpeg")) else open(path, "rb").read()
        size_in += os.path.getsize(path)
        name = rel.replace(os.sep, "/").encode("utf-8")
        raw.write(struct.pack("<I", len(name))); raw.write(name); raw.write(struct.pack("<I", len(data))); raw.write(data)
    co = zlib.compressobj(9, zlib.DEFLATED, -15)
    body = co.compress(raw.getvalue()) + co.flush()
    with open(a.out, "wb") as f: f.write(b"BIOMESART" + struct.pack("<I", 1) + body)
    print(f"{len(files)} files ({size_in / 1e6:.1f} MB as found) -> {a.out} {os.path.getsize(a.out) / 1e6:.1f} MB")
    for m in missing: print("  missing:", m)


if __name__ == "__main__":
    main()
