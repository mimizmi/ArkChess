# -*- coding: utf-8 -*-
"""
Extract official Arknights Stronghold Protocol (act3autochess) 3D scenes & textures
directly from the local Arknights PC installation into Unity-ready assets:
  - Assets/Art/OfficialScenes/<stageId>/meshes/<group>_<material>.obj
  - Assets/Art/OfficialScenes/<stageId>/scene_manifest.json
  - Assets/Art/OfficialScenes/Textures/<texName>.png

Coordinates are aligned to ArkChess BoardCoordConverter (21x19, CellSize=1.0, center=(0,0,0)):
  +X = col - 10.0, +Y = row - 9.0, -Z = elevation (exact Arknights & SpineDots convention).
OBJ files pre-negate X and reverse triangle winding so Unity's Wavefront OBJ importer
restores exact left-handed Unity coordinates and outward normals.
"""
import argparse
import json
import math
import os
import re
import struct
import sys
from collections import defaultdict
from pathlib import Path

import lz4.block
import numpy as np
import UnityPy
from UnityPy.export.MeshExporter import MeshHandler

DEFAULT_GAME_ROOT = r"E:\game\mingri\Hypergryph Launcher\games\Arknights\Arknights_Data"
DEFAULT_OUT_ROOT = r"e:\code\_Antigravity\ArkChess\Assets\Art\OfficialScenes"

STAGE_DEPS = {
    "act3autochess_m01": ("arts/maps/map_autochesssand/res.ab", "arts/maps/effect.ab"),
    "act3autochess_m02": ("arts/maps/map_autochesssand/res.ab", "arts/maps/effect.ab"),
    "act3autochess_m03": ("arts/maps/map_autochesssand/res.ab", "arts/maps/effect.ab"),
    "act3autochess_m04": ("arts/maps/map_autochesssand/res.ab", "arts/maps/effect.ab"),
    "act3autochess_m05": ("arts/maps/map_syracuse_metro/res.ab", "arts/maps/common/meshes/s_background_common.ab", "arts/maps/effect.ab"),
    "act3autochess_m06": ("arts/maps/map_autochesssand/res.ab", "arts/maps/effect.ab"),
    "act3autochess_m09": ("arts/maps/map_icewild/res.ab", "arts/maps/map_icewild/background_mesh/s_background_icewild.ab", "arts/maps/effect.ab"),
    "act3autochess_m10": ("arts/maps/map_ltny2/res.ab", "arts/maps/map_ltny2/background_mesh/bg_church_tower.ab", "arts/maps/effect.ab"),
    "act3autochess_m11": ("arts/maps/map_icewild/res.ab", "arts/maps/map_icewild/background_mesh/s_background_icewild.ab", "arts/maps/effect.ab"),
    "act3autochess_m12": ("arts/maps/map_ltny2/res.ab", "arts/maps/map_ltny2/background_mesh/bg_church_tower.ab", "arts/maps/effect.ab"),
}

PIECE_SHIFT = {
    1: {0: 7, 1: 7},
    2: {1: 8, 2: 8, 3: 8, 4: 8, 5: 8},
    3: {0: 0, 1: 0, 2: 0, 3: 0, 4: 0, 5: 0, 6: 0, 7: 7, 8: 7, 9: 7, 10: 7, 11: 7},
}
PIECE_ROWS = {1: 7, 2: 6, 3: 13}
PIECE_COLS = {1: 20, 2: 21, 3: 21}
BOARD_ROWS = 19
BOARD_COLS = 21
BOARD_CENTER_X = 10.0  # col 0..20 -> center at 10.0
BOARD_CENTER_Y = 9.0   # row 0..18 -> center at 9.0
MARGIN = 1.25
TILE_SPAN = 1.15
DROP_SPAN = 24.0
FLOOR_Z = 0.05
GROUP_LEFT = "HIDDEN_1"
GROUP_RIGHT = "HIDDEN_2"
GROUP_BOSS = "HIDDEN_3"
WATER_NAME = re.compile(r"_water\d*$", re.I)

PAD = 1 << 16


# ── Arknights UnityFS Unpacker ────────────────────────────────────────────────

def lz4_ark(src: bytes, usize: int) -> bytes:
    out = bytearray(PAD)
    ip, n = 0, len(src)
    end = PAD + usize
    while ip < n:
        token = src[ip]; ip += 1
        ll = token & 0x0F
        ml = token >> 4
        if ll == 15:
            while True:
                b = src[ip]; ip += 1; ll += b
                if b != 255:
                    break
        if ll:
            out += src[ip:ip + ll]; ip += ll
        if len(out) >= end or ip + 2 > n:
            break
        offset = (src[ip] << 8) | src[ip + 1]; ip += 2
        if ml == 15:
            while True:
                b = src[ip]; ip += 1; ml += b
                if b != 255:
                    break
        ml += 4
        start = len(out) - offset
        for k in range(ml):
            idx = start + k
            out.append(out[idx] if 0 <= idx < len(out) else 0)
    return bytes(out[PAD:end])


def _cstr(b: bytes, q: int):
    e = b.index(b"\0", q)
    return b[q:e].decode("utf8", "replace"), e + 1


def load_ark_bundle(path: str):
    d = open(path, "rb").read()
    pos = 8
    ver = struct.unpack(">I", d[pos:pos + 4])[0]; pos += 4
    uv, pos = _cstr(d, pos)
    ur, pos = _cstr(d, pos)
    pos += 8
    cs = struct.unpack(">I", d[pos:pos + 4])[0]; pos += 4
    us = struct.unpack(">I", d[pos:pos + 4])[0]; pos += 4
    fl = struct.unpack(">I", d[pos:pos + 4])[0]; pos += 4
    comp = fl & 0x3F
    pos = (pos + 15) & ~15
    if fl & 0x200:
        pos = (pos + 15) & ~15

    blob = d[pos:pos + cs]
    pos += cs
    if comp in (2, 3):
        bi = lz4.block.decompress(blob, uncompressed_size=us)
    else:
        bi = blob

    q = 16
    nb = struct.unpack(">I", bi[q:q + 4])[0]; q += 4
    blocks = []
    for _ in range(nb):
        u, c, f = struct.unpack(">IIH", bi[q:q + 10]); q += 10
        blocks.append((u, c, f))
    nn = struct.unpack(">I", bi[q:q + 4])[0]; q += 4
    nodes = []
    for _ in range(nn):
        off, sz, nf = struct.unpack(">qqI", bi[q:q + 20]); q += 20
        pth, q = _cstr(bi, q)
        nodes.append((off, sz, nf, pth))

    if fl & 0x200:
        pos = (pos + 15) & ~15

    payload = bytearray()
    for (u, c, f) in blocks:
        raw = d[pos:pos + c]; pos += c
        bcomp = f & 0x3F
        if bcomp == 0:
            payload += raw[:u]
        elif bcomp in (2, 3):
            payload += lz4.block.decompress(raw, uncompressed_size=u)
        else:
            payload += lz4_ark(raw, u)

    bi_out = bytearray(16)
    bi_out += struct.pack(">I", 1) + struct.pack(">IIH", len(payload), len(payload), 0)
    bi_out += struct.pack(">I", len(nodes))
    for off, sz, nf, pth in nodes:
        bi_out += struct.pack(">qqI", off, sz, nf) + pth.encode() + b"\0"
    head = bytearray(b"UnityFS\0") + struct.pack(">I", 8) + uv.encode() + b"\0" + ur.encode() + b"\0"
    size_off = len(head)
    head += struct.pack(">qIII", 0, len(bi_out), len(bi_out), 0x40)
    head += b"\0" * (((len(head) + 15) & ~15) - len(head))
    body = bytes(head) + bytes(bi_out) + bytes(payload)
    body = body[:size_off] + struct.pack(">q", len(body)) + body[size_off + 8:]
    return UnityPy.load(body)


def resolve_bundle_path(game_root: str, rel_path: str) -> str:
    for sub in ("PersistentData/Bundles", "StreamingAssets/AB/Windows"):
        cand = os.path.join(game_root, sub, rel_path)
        if os.path.exists(cand):
            return cand
    return ""


# ── Regulation Board Piece Placement (from Stronghold-Protocol) ───────────────

def cell_index(v: float) -> int:
    return math.floor(v + 0.5)


def owner_of(board_row: int, board_col: int):
    if board_col < 0 or board_col >= BOARD_COLS or board_row < 0 or board_row >= BOARD_ROWS:
        return None
    if board_row <= 6 or board_row >= 14:
        return 3
    if board_row in (7, 8):
        return 1 if board_col < PIECE_COLS[1] else None
    if 9 <= board_row <= 13:
        return 2
    return None


def _outer_row(piece: int, y: float):
    shifts = PIECE_SHIFT[piece]
    lo, hi = min(shifts), max(shifts)
    if y < lo - 0.5 and (lo - 0.5 - y) <= MARGIN:
        return lo
    if y > hi + 0.5 and (y - (hi + 0.5)) <= MARGIN:
        return hi
    return None


def _accept(piece: int, x: float, y: float, delta: int):
    owner = owner_of(cell_index(y + delta), cell_index(x))
    return delta if (owner is None or owner == piece) else None


def regulation_delta(piece: int, x: float, y: float):
    row, col = cell_index(y), cell_index(x)
    shifts = PIECE_SHIFT[piece]
    inside_row = 0 <= row < PIECE_ROWS[piece]
    if row in shifts:
        return _accept(piece, x, y, shifts[row])
    if inside_row:
        return None
    edge = _outer_row(piece, y)
    return _accept(piece, x, y, shifts[edge]) if edge is not None else None


def group_of(x: float, y: float) -> str:
    if y < 5.5:
        return GROUP_BOSS
    if 8.5 <= y < 13.5:
        return GROUP_LEFT if x < 10.5 else GROUP_RIGHT
    return "BASE"


def _group_for(xs, ys) -> str:
    cx, cy = sum(xs) / 3.0, sum(ys) / 3.0
    g = group_of(cx, cy)
    if g == GROUP_BOSS and min(ys) >= -1.0 and max(ys) <= 6.5:
        return g
    if g == GROUP_LEFT and min(xs) >= -1.5 and max(xs) <= 11.2 and min(ys) >= 8.0 and max(ys) <= 14.2:
        return g
    if g == GROUP_RIGHT and min(xs) >= 10.0 and max(xs) <= 22.0 and min(ys) >= 8.0 and max(ys) <= 14.2:
        return g
    return "BASE"


def _overlaps_foreign(piece: int, xs, ys) -> bool:
    x0, x1 = min(xs), max(xs)
    y0, y1 = min(ys), max(ys)
    spanx, spany = x1 - x0, y1 - y0
    if spanx <= TILE_SPAN and spany <= TILE_SPAN:
        return False
    if spanx > DROP_SPAN or spany > DROP_SPAN:
        return True
    inset = 0.4
    xa, xb = (x0 + inset, x1 - inset) if spanx > 0.8 else ((x0 + x1) * 0.5, (x0 + x1) * 0.5)
    ya, yb = (y0 + inset, y1 - inset) if spany > 0.8 else ((y0 + y1) * 0.5, (y0 + y1) * 0.5)
    if xa > xb:
        xa = xb = (x0 + x1) * 0.5
    if ya > yb:
        ya = yb = (y0 + y1) * 0.5
    for row in range(cell_index(ya), cell_index(yb) + 1):
        for col in range(cell_index(xa), cell_index(xb) + 1):
            owner = owner_of(row, col)
            if owner is not None and owner != piece:
                return True
    return False


def place_triangle(piece: int, xs, ys):
    delta = regulation_delta(piece, sum(xs) / 3.0, sum(ys) / 3.0)
    if delta is None:
        return None
    bys = [y + delta for y in ys]
    if _overlaps_foreign(piece, xs, bys):
        return None
    return delta, _group_for(xs, bys)


def _sheet_delta(piece: int, y: float):
    row = cell_index(y)
    shifts = PIECE_SHIFT[piece]
    if 0 <= row < PIECE_ROWS[piece]:
        return shifts.get(row)
    nearest = min(shifts, key=lambda src: (abs(y - src), src))
    return shifts[nearest]


def floor_piece(y: float):
    if y < 0:
        row = 0
    elif y >= BOARD_ROWS:
        row = BOARD_ROWS - 1
    else:
        row = max(0, min(BOARD_ROWS - 1, cell_index(y)))
    return owner_of(row, 0)


def place_floor_triangle(piece: int, xs, ys, board_zs):
    placed = place_triangle(piece, xs, ys)
    if placed is not None:
        return placed
    if max(board_zs) >= FLOOR_Z:
        return None
    cy = sum(ys) / 3.0
    delta = _sheet_delta(piece, cy)
    if delta is None:
        return None
    if floor_piece(cy + delta) != piece:
        return None
    return delta, "BASE"


# ── Math Helpers ──────────────────────────────────────────────────────────────

def trs_matrix(pos, rot, scl) -> np.ndarray:
    x, y, z, w = rot.x, rot.y, rot.z, rot.w
    xx, yy, zz = x * x, y * y, z * z
    xy, xz, yz = x * y, x * z, y * z
    wx, wy, wz = w * x, w * y, w * z

    r = np.array([
        [1 - 2 * (yy + zz), 2 * (xy - wz),     2 * (xz + wy),     0.0],
        [2 * (xy + wz),     1 - 2 * (xx + zz), 2 * (yz - wx),     0.0],
        [2 * (xz - wy),     2 * (yz + wx),     1 - 2 * (xx + yy), 0.0],
        [0.0,               0.0,               0.0,               1.0],
    ], dtype=np.float64)
    s = np.diag([scl.x, scl.y, scl.z, 1.0])
    m = r @ s
    m[0, 3] = pos.x
    m[1, 3] = pos.y
    m[2, 3] = pos.z
    return m


# ── Material & Texture Resolution ─────────────────────────────────────────────

def load_dep_materials(game_root: str, dep_rel_paths, tex_out_dir: str):
    """Returns dict[(cab_lower, path_id)] -> material_dict, and exports all referenced Texture2D PNGs."""
    os.makedirs(tex_out_dir, exist_ok=True)
    mats = {}
    tex_by_cab_pid = {}
    envs = []

    for rel in dep_rel_paths:
        full = resolve_bundle_path(game_root, rel)
        if not full:
            print(f"  [warn] missing dep bundle: {rel}")
            continue
        env = load_ark_bundle(full)
        envs.append((rel, env))
        for fname, bf in env.files.items():
            for sname, sf in getattr(bf, "files", {}).items():
                if not hasattr(sf, "objects"):
                    continue
                cab = sname.lower()
                for pid, obj in sf.objects.items():
                    if obj.type.name == "Texture2D":
                        tex_by_cab_pid[(cab, pid)] = obj

    exported_tex = set(os.listdir(tex_out_dir))

    for rel, env in envs:
        for fname, bf in env.files.items():
            for sname, sf in getattr(bf, "files", {}).items():
                if not hasattr(sf, "objects"):
                    continue
                cab = sname.lower()
                externals = [e.path.split("/")[-1].lower() for e in getattr(sf, "externals", [])]
                for pid, obj in sf.objects.items():
                    if obj.type.name != "Material":
                        continue
                    tree = obj.read_typetree()
                    mname = tree.get("m_Name") or f"mat_{pid}"
                    keywords = tree.get("m_ShaderKeywords", "")
                    if isinstance(keywords, list):
                        keywords = " ".join(keywords)
                    saved = tree.get("m_SavedProperties") or {}

                    floats = {}
                    for entry in saved.get("m_Floats", []):
                        if isinstance(entry, (list, tuple)) and len(entry) == 2:
                            floats[entry[0]] = entry[1]
                        elif isinstance(entry, dict):
                            floats[entry.get("first", "")] = entry.get("second", 0.0)

                    colors = {}
                    for entry in saved.get("m_Colors", []):
                        k, v = (entry[0], entry[1]) if isinstance(entry, (list, tuple)) else (entry.get("first", ""), entry.get("second", {}))
                        if isinstance(v, dict):
                            colors[k] = [float(v.get("r", 1)), float(v.get("g", 1)), float(v.get("b", 1)), float(v.get("a", 1))]

                    tex_slots = {}
                    for entry in saved.get("m_TexEnvs", []):
                        k, v = (entry[0], entry[1]) if isinstance(entry, (list, tuple)) else (entry.get("first", ""), entry.get("second", {}))
                        tex_ptr = v.get("m_Texture") if isinstance(v, dict) else None
                        if not tex_ptr:
                            continue
                        t_fid = tex_ptr.get("m_FileID", 0)
                        t_pid = tex_ptr.get("m_PathID", 0)
                        if t_pid == 0:
                            continue
                        target_cab = cab if t_fid == 0 else (externals[t_fid - 1] if 0 < t_fid <= len(externals) else "")
                        tobj = tex_by_cab_pid.get((target_cab, t_pid))
                        if tobj is None:
                            continue
                        tdata = tobj.read()
                        tname = re.sub(r"[^\w\-]", "_", tdata.m_Name or f"tex_{t_pid}")
                        png_name = f"{tname}.png"
                        if png_name not in exported_tex:
                            try:
                                tdata.image.save(os.path.join(tex_out_dir, png_name))
                                exported_tex.add(png_name)
                            except Exception as e:
                                print(f"  [warn] failed saving tex {png_name}: {e}")
                                continue
                        scale = v.get("m_Scale", {"x": 1, "y": 1})
                        offset = v.get("m_Offset", {"x": 0, "y": 0})
                        tex_slots[k] = {
                            "file": png_name,
                            "scale": [float(scale.get("x", 1)), float(scale.get("y", 1))],
                            "offset": [float(offset.get("x", 0)), float(offset.get("y", 0))],
                        }

                    is_water = bool(WATER_NAME.search(mname)) or "_CausticsTex" in tex_slots or "_WaterNoiseTex" in tex_slots
                    mode = floats.get("_Mode", 0.0)
                    mats[(cab, pid)] = {
                        "name": mname,
                        "isWater": is_water,
                        "mode": float(mode),
                        "cutoff": float(floats.get("_Cutoff", 0.5)),
                        "metallic": float(floats.get("_Metallic", 0.0)),
                        "smoothness": float(floats.get("_Glossiness", 0.0)),
                        "bumpScale": float(floats.get("_BumpScale", 1.0)),
                        "emissionEnabled": "_EMISSION" in keywords or floats.get("_EMISSION", 0.0) > 0.5,
                        "color": colors.get("_Color", [1.0, 1.0, 1.0, 1.0]),
                        "emissionColor": colors.get("_EmissionColor", [0.0, 0.0, 0.0, 1.0]),
                        "textures": tex_slots,
                    }
    return mats


# ── Stage Extraction ──────────────────────────────────────────────────────────

def sanitize_filename(name: str) -> str:
    return re.sub(r"[^\w\-]", "_", name)


def write_obj(path: str, verts, norms, uvs, tris):
    with open(path, "w", encoding="utf-8") as f:
        for v in verts:
            # Negate X so Unity's OBJ importer flips X back to exact left-handed Unity coords
            f.write(f"v {-v[0]:.6f} {v[1]:.6f} {v[2]:.6f}\n")
        for uv in uvs:
            f.write(f"vt {uv[0]:.6f} {uv[1]:.6f}\n")
        for n in norms:
            f.write(f"vn {-n[0]:.6f} {n[1]:.6f} {n[2]:.6f}\n")
        for a, b, c in tris:
            # Reverse winding (a, c, b) to compensate for X-mirror in Unity OBJ importer
            ia, ib, ic = a + 1, c + 1, b + 1
            f.write(f"f {ia}/{ia}/{ia} {ib}/{ib}/{ib} {ic}/{ic}/{ic}\n")


def extract_stage(game_root: str, out_root: str, stage_id: str):
    print(f"\n=== Extracting {stage_id} ===")
    deps = STAGE_DEPS.get(stage_id, ())
    tex_out_dir = os.path.join(out_root, "Textures")
    dep_mats = load_dep_materials(game_root, deps, tex_out_dir)
    print(f"  Loaded {len(dep_mats)} dependency materials")

    stage_dir = os.path.join(out_root, stage_id)
    meshes_dir = os.path.join(stage_dir, "meshes")
    os.makedirs(meshes_dir, exist_ok=True)

    # Buckets: (group_name, mat_name) -> {verts, norms, uvs, tris}
    buckets = defaultdict(lambda: {"verts": [], "norms": [], "uvs": [], "tris": []})
    used_materials = {}
    light_info = None

    for piece_idx in (1, 2, 3):
        sub_name = f"level_{stage_id}_sub_0{piece_idx}"
        rel_ab = f"battle/prefabs/levelprefabs/activities/act3autochess/level_{stage_id}/{sub_name}/{sub_name}.ab"
        ab_path = resolve_bundle_path(game_root, rel_ab)
        if not ab_path:
            print(f"  [warn] missing piece bundle: {rel_ab}")
            continue

        env = load_ark_bundle(ab_path)

        # Build external cab list & object tables
        sf_externals = {}
        transforms = {}
        gameobjects = {}
        mesh_filters = {}
        meshes_cache = {}
        renderers = []

        for fname, bf in env.files.items():
            for sname, sf in getattr(bf, "files", {}).items():
                if not hasattr(sf, "objects"):
                    continue
                sf_externals[sf] = [e.path.split("/")[-1].lower() for e in getattr(sf, "externals", [])]
                for pid, obj in sf.objects.items():
                    t = obj.type.name
                    if t == "Transform":
                        transforms[pid] = obj.read()
                    elif t == "GameObject":
                        gameobjects[pid] = obj.read()
                    elif t == "MeshFilter":
                        mesh_filters[pid] = obj.read()
                    elif t == "Mesh":
                        meshes_cache[pid] = obj.read()
                    elif t == "MeshRenderer":
                        renderers.append((sf, obj.read()))
                    elif t == "Light" and light_info is None:
                        l = obj.read()
                        tr = transforms.get(l.m_GameObject.read().m_Transform.path_id) if l.m_GameObject.path_id else None
                        light_info = {
                            "intensity": float(l.m_Intensity),
                            "color": [float(l.m_Color.r), float(l.m_Color.g), float(l.m_Color.b)],
                        }

        # Precompute world matrices & active flags
        world_mats = {}

        def get_world_mat(tr_pid: int) -> np.ndarray:
            if tr_pid in world_mats:
                return world_mats[tr_pid]
            tr = transforms.get(tr_pid)
            if tr is None:
                return np.eye(4)
            local = trs_matrix(tr.m_LocalPosition, tr.m_LocalRotation, tr.m_LocalScale)
            father_pid = tr.m_Father.path_id
            m = get_world_mat(father_pid) @ local if father_pid else local
            world_mats[tr_pid] = m
            return m

        def is_hierarchy_active(tr_pid: int) -> bool:
            cur = tr_pid
            while cur:
                tr = transforms.get(cur)
                if tr is None:
                    break
                go = gameobjects.get(tr.m_GameObject.path_id)
                if go is not None and not getattr(go, "m_IsActive", True):
                    return False
                cur = tr.m_Father.path_id
            return True

        kept_tris = 0
        for sf, mr in renderers:
            if not getattr(mr, "m_Enabled", True):
                continue
            go = gameobjects.get(mr.m_GameObject.path_id)
            if go is None:
                continue
            go_name = go.m_Name or ""
            if "fog" in go_name.lower():
                continue

            # Find Transform & MeshFilter on this GameObject
            tr_pid = 0
            mf = None
            for comp_ref in go.m_Components:
                cpid = comp_ref.path_id if hasattr(comp_ref, "path_id") else comp_ref.component.path_id
                if cpid in transforms:
                    tr_pid = cpid
                elif cpid in mesh_filters:
                    mf = mesh_filters[cpid]
            if tr_pid == 0 or mf is None or not is_hierarchy_active(tr_pid):
                continue

            mesh_obj = meshes_cache.get(mf.m_Mesh.path_id)
            if mesh_obj is None:
                continue

            try:
                mh = MeshHandler(mesh_obj)
                mh.process()
            except Exception as e:
                continue

            submeshes = mh.get_triangles()
            if not mh.m_Vertices or not submeshes:
                continue

            M = get_world_mat(tr_pid)
            N_mat = np.linalg.inv(M[:3, :3]).T if abs(np.linalg.det(M[:3, :3])) > 1e-12 else np.eye(3)

            verts_arr = np.array(mh.m_Vertices, dtype=np.float64)
            # Unity MeshHandler vertices are 3D (x,y,z)
            if verts_arr.ndim != 2 or verts_arr.shape[1] < 3:
                continue
            ones = np.ones((len(verts_arr), 1), dtype=np.float64)
            w_pos = (M @ np.hstack([verts_arr[:, :3], ones]).T).T[:, :3]

            if mh.m_Normals and len(mh.m_Normals) == len(verts_arr):
                nrm_arr = np.array(mh.m_Normals, dtype=np.float64)[:, :3]
                w_nrm = (N_mat @ nrm_arr.T).T
                lens = np.linalg.norm(w_nrm, axis=1, keepdims=True)
                w_nrm = np.divide(w_nrm, np.where(lens > 1e-8, lens, 1.0))
            else:
                w_nrm = np.tile(np.array([0.0, 0.0, -1.0]), (len(verts_arr), 1))

            if mh.m_UV0 and len(mh.m_UV0) == len(verts_arr):
                uvs_arr = np.array(mh.m_UV0, dtype=np.float64)[:, :2]
            else:
                uvs_arr = np.zeros((len(verts_arr), 2), dtype=np.float64)

            is_bg_floor = "background" in go_name.lower() or "ground_out" in go_name.lower() or "outworld_out" in go_name.lower()
            is_water_go = "water" in go_name.lower()
            exts = sf_externals.get(sf, [])

            for sm_idx, sub_tris in enumerate(submeshes):
                if not sub_tris:
                    continue
                mat_info = None
                if sm_idx < len(mr.m_Materials):
                    mp = mr.m_Materials[sm_idx]
                    m_fid, m_pid = mp.file_id, mp.path_id
                    if m_fid > 0 and m_fid <= len(exts):
                        mat_info = dep_mats.get((exts[m_fid - 1], m_pid))
                if mat_info is None:
                    mat_name = f"Unresolved_{go_name[:20]}"
                    mat_info = {
                        "name": mat_name, "isWater": is_water_go, "mode": 0.0,
                        "cutoff": 0.5, "metallic": 0.0, "smoothness": 0.1,
                        "bumpScale": 1.0, "emissionEnabled": False,
                        "color": [0.7, 0.7, 0.7, 1.0], "emissionColor": [0, 0, 0, 1], "textures": {}
                    }
                else:
                    mat_name = mat_info["name"]

                used_materials[mat_name] = mat_info
                is_water_mat = mat_info["isWater"] or is_water_go

                for tri in sub_tris:
                    if len(tri) != 3:
                        continue
                    i0, i1, i2 = int(tri[0]), int(tri[1]), int(tri[2])
                    p0, p1, p2 = w_pos[i0], w_pos[i1], w_pos[i2]
                    xs = (p0[0], p1[0], p2[0])
                    ys = (p0[1], p1[1], p2[1])
                    # board_z = -unity_z (higher is more positive)
                    bzs = (-p0[2], -p1[2], -p2[2])

                    if is_bg_floor or is_water_mat:
                        placed = place_floor_triangle(piece_idx, xs, ys, bzs)
                    else:
                        placed = place_triangle(piece_idx, xs, ys)
                    if placed is None:
                        continue

                    delta, grp = placed
                    bkt = buckets[(grp, mat_name)]
                    base_v = len(bkt["verts"])
                    for idx in (i0, i1, i2):
                        p = w_pos[idx]
                        bkt["verts"].append((p[0] - BOARD_CENTER_X, p[1] + delta - BOARD_CENTER_Y, p[2]))
                        bkt["norms"].append(tuple(w_nrm[idx]))
                        bkt["uvs"].append(tuple(uvs_arr[idx]))
                    bkt["tris"].append((base_v, base_v + 1, base_v + 2))
                    kept_tris += 1

        print(f"  piece sub_0{piece_idx}: kept {kept_tris} tris")

    chunks = []
    for (grp, mat_name), bkt in sorted(buckets.items()):
        if not bkt["tris"]:
            continue
        safe_mat = sanitize_filename(mat_name)
        obj_name = f"{grp}__{safe_mat}.obj"
        write_obj(os.path.join(meshes_dir, obj_name), bkt["verts"], bkt["norms"], bkt["uvs"], bkt["tris"])
        chunks.append({
            "group": grp,
            "material": mat_name,
            "meshFile": obj_name,
            "verts": len(bkt["verts"]),
            "tris": len(bkt["tris"]),
        })

    manifest = {
        "stageId": stage_id,
        "boardCols": BOARD_COLS,
        "boardRows": BOARD_ROWS,
        "light": light_info or {"intensity": 1.1, "color": [1.0, 0.93, 0.87]},
        "materials": used_materials,
        "chunks": chunks,
    }
    with open(os.path.join(stage_dir, "scene_manifest.json"), "w", encoding="utf-8") as f:
        json.dump(manifest, f, indent=2, ensure_ascii=False)
    print(f"  => Exported {len(chunks)} mesh chunks, {len(used_materials)} materials to {stage_dir}")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--game-root", default=DEFAULT_GAME_ROOT)
    parser.add_argument("--out-root", default=DEFAULT_OUT_ROOT)
    parser.add_argument("--stages", nargs="+", default=["act3autochess_m01", "act3autochess_m05", "act3autochess_m09", "act3autochess_m10"])
    args = parser.parse_args()

    for stage in args.stages:
        extract_stage(args.game_root, args.out_root, stage)


if __name__ == "__main__":
    main()
