# -*- coding: utf-8 -*-
"""
Curates and imports official Stronghold Protocol Battle UI sprites and 9-slice metadata
from the unpacked warden directory into Assets/Art/UI/Stronghold/.
"""
import json
import os
import shutil

SRC_WARDEN = r"E:\_github\tv\out\warden"
DST_UI = r"e:\code\_Antigravity\ArkChess\Assets\Art\UI\Stronghold"


def copy_tree(src, dst):
    if not os.path.exists(src):
        return 0
    count = 0
    for root, _, files in os.walk(src):
        rel = os.path.relpath(root, src)
        out_dir = os.path.join(dst, rel) if rel != "." else dst
        os.makedirs(out_dir, exist_ok=True)
        for f in files:
            if f.lower().endswith(".png"):
                shutil.copy2(os.path.join(root, f), os.path.join(out_dir, f))
                count += 1
    return count


def main():
    os.makedirs(DST_UI, exist_ok=True)

    # 1. Theme ac_n_initial (HUD, shop, countdown, chessframe, battlewave, digits)
    c_theme = copy_tree(os.path.join(SRC_WARDEN, "theme", "ac_n_initial", "arts"),
                        os.path.join(DST_UI, "Theme_Initial"))
    c_font = copy_tree(os.path.join(SRC_WARDEN, "theme", "ac_n_initial", "font"),
                       os.path.join(DST_UI, "Theme_Initial", "font"))

    # 2. Structured icons (bond, garrison, rarity, chess level, shop level, buff, enemy type, shop items)
    icon_dirs = [
        "bondicon", "bondboardicon", "bondphaseicon", "bufficon",
        "charraritysprite", "chesslevelsprite", "enemytypeicon",
        "garrisontypeicon", "shopitemicon", "shoplevelsprite", "modeicon",
    ]
    c_icons = 0
    for d in icon_dirs:
        c_icons += copy_tree(os.path.join(SRC_WARDEN, "ui_by_path", "arts", d),
                             os.path.join(DST_UI, "Icons", d))

    # 3. Merge 9-slice border & pivot metadata from autochessbattle + autochesscommon sprites.json
    meta = {}
    for bundle in ("autochessbattle", "autochesscommon"):
        sp_path = os.path.join(SRC_WARDEN, "ui_meta", bundle, "sprites.json")
        if not os.path.exists(sp_path):
            continue
        entries = json.load(open(sp_path, encoding="utf-8"))
        for e in entries:
            name = e.get("name")
            if not name:
                continue
            b = e.get("border") or {}
            p = e.get("pivot") or {}
            meta[name] = {
                "border": [float(b.get("x", 0)), float(b.get("y", 0)), float(b.get("z", 0)), float(b.get("w", 0))],
                "pivot": [float(p.get("x", 0.5)), float(p.get("y", 0.5))],
                "ppu": float(e.get("ppu", 100.0)),
            }

    meta_path = os.path.join(DST_UI, "ui_sprites_meta.json")
    with open(meta_path, "w", encoding="utf-8") as f:
        json.dump(meta, f, indent=2, ensure_ascii=False)

    print(f"Imported UI sprites -> Theme_Initial: {c_theme} (+{c_font} digits), Icons: {c_icons}, SpriteMeta entries: {len(meta)}")


if __name__ == "__main__":
    main()
