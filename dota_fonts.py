# -*- coding: utf-8 -*-
"""
Движок Dota Font Tool (на fontTools, без FontForge).

  python dota_fonts.py info  <шрифт> <result.json>
  python dota_fonts.py build <config.json> <result.json>
"""
import json
import os
import sys
import time
import traceback

LANG = os.environ.get("DFT_LANG", "ru")


def tr(ru, en):
    return en if LANG == "en" else ru

from fontTools.ttLib import TTFont, newTable
from fontTools.pens.recordingPen import DecomposingRecordingPen
from fontTools.pens.transformPen import TransformPen
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.pens.t2CharStringPen import T2CharStringPen
from fontTools.pens.reverseContourPen import ReverseContourPen
from fontTools.pens.boundsPen import BoundsPen
from fontTools.pens.cu2quPen import Cu2QuPen
from fontTools.misc.roundTools import otRound

DEFAULT_TARGETS = [
    {"file": "Radiance-Light", "fontname": "Radiance-Light", "family": "Radiance",
     "fullname": "Radiance Light", "style": "Light", "weight": 300},
    {"file": "Reaver-Regular", "fontname": "Reaver-Regular", "family": "Reaver",
     "fullname": "Reaver Regular", "style": "Regular", "weight": 400},
]

# Family, SubFamily, UniqueID, Fullname, PostScript, Preferred Family/Style,
# Compatible Full, WWS Family/Subfamily
NAME_IDS_TO_REPLACE = {1, 2, 3, 4, 6, 16, 17, 18, 21, 22}
HINT_TABLES = ("fpgm", "prep", "cvt ", "hdmx", "LTSH", "VDMX", "cvar")
BITMAP_TABLES = ("EBDT", "EBLC", "EBSC", "CBDT", "CBLC", "sbix")
VERTICAL_TABLES = ("vhea", "vmtx", "VORG")


def log(msg):
    print(msg)
    sys.stdout.flush()


# ---------------------------------------------------------------- загрузка
def load_font(path):
    try:
        font = TTFont(path, lazy=False)
    except Exception as e:
        if "TTC" in str(e) or path.lower().endswith((".ttc", ".otc")):
            raise RuntimeError(tr("Коллекции шрифтов (.ttc) не поддерживаются — нужен одиночный .ttf/.otf",
                              "Font collections (.ttc) are not supported — you need a single .ttf/.otf"))
        raise
    if "fvar" in font:
        from fontTools.varLib import instancer
        log(tr("Вариативный шрифт — беру начертание по умолчанию", "Variable font — using the default instance"))
        font = instancer.instantiateVariableFont(font, {}, inplace=False)
    if "CFF2" in font:
        raise RuntimeError(tr("Шрифты с таблицей CFF2 не поддерживаются", "Fonts with a CFF2 table are not supported"))
    return font


def is_cff(font):
    return "CFF " in font


def debug_name(font, nid):
    n = font["name"].getDebugName(nid)
    return n or ""


def read_metrics(font):
    os2 = font["OS/2"]
    hhea = font["hhea"]
    return {
        "winAscent": os2.usWinAscent, "winDescent": os2.usWinDescent,
        "typoAscent": os2.sTypoAscender, "typoDescent": os2.sTypoDescender,
        "typoLineGap": os2.sTypoLineGap,
        "hheaAscent": hhea.ascent, "hheaDescent": hhea.descent,
        "hheaLineGap": hhea.lineGap,
    }


# Символы, по которым меряем «реальную» высоту строки: латиница, кириллица,
# цифры, частые диакритики и скобки.
STAT_CHARS = ("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789"
              "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдеёжзийклмнопрстуфхцчшщъыьэюя"
              "ÁÉÍÓÚÄÖÜÇÑáéíóúäöüçñ()")


def glyph_bounds(gs, cmap, ch):
    g = cmap.get(ord(ch))
    if g is None or g not in gs:
        return None
    bp = BoundsPen(gs)
    gs[g].draw(bp)
    return bp.bounds


def font_stats(font):
    gs = font.getGlyphSet()
    cmap = font.getBestCmap() or {}
    em = font["head"].unitsPerEm

    def top_of(chars, default):
        for ch in chars:
            b = glyph_bounds(gs, cmap, ch)
            if b:
                return int(round(b[3]))
        return default

    cap = top_of("HНIE", int(em * 0.7))
    xh = top_of("xхzv", int(cap * 0.7))
    top, bottom = cap, 0
    for ch in STAT_CHARS:
        b = glyph_bounds(gs, cmap, ch)
        if b:
            top = max(top, int(round(b[3])))
            bottom = min(bottom, int(round(b[1])))
    return {"capHeight": cap, "xHeight": xh, "top": top, "bottom": bottom,
            "hasCyrillic": ord("Ж") in cmap}


def cmd_info(path):
    font = load_font(path)
    return {
        "ok": True,
        "fontname": debug_name(font, 6), "family": debug_name(font, 16) or debug_name(font, 1),
        "fullname": debug_name(font, 4), "weight": font["OS/2"].usWeightClass,
        "em": font["head"].unitsPerEm, "glyphs": len(font.getGlyphOrder()),
        "format": "otf" if is_cff(font) else "ttf",
        "metrics": read_metrics(font),
        "stats": font_stats(font),
    }


# ---------------------------------------------------------------- контуры
def rebuild_outlines(font, target, scale, shift):
    """Перерисовывает все глифы (с масштабом/сдвигом) в формат target: ttf | otf."""
    src_cff = is_cff(font)
    order = font.getGlyphOrder()
    gs = font.getGlyphSet()
    hmtx = font["hmtx"].metrics
    matrix = (scale, 0, 0, scale, 0, shift)

    new_metrics = {}
    outlines = {}
    for name in order:
        rec = DecomposingRecordingPen(gs)
        gs[name].draw(rec)
        adv = otRound(hmtx[name][0] * scale)
        bp = BoundsPen(None)
        rec.replay(TransformPen(bp, matrix))
        lsb = otRound(bp.bounds[0]) if bp.bounds else 0
        new_metrics[name] = (adv, lsb)
        outlines[name] = rec

    if target == "ttf":
        glyphs = {}
        for name in order:
            pen = TTGlyphPen(None)
            inner = pen
            if src_cff:
                # CFF: кубические кривые и обратное направление контуров
                inner = Cu2QuPen(pen, max_err=1.0, reverse_direction=True)
            outlines[name].replay(TransformPen(inner, matrix))
            glyphs[name] = pen.glyph()
        for t in ("CFF ", "VORG") + HINT_TABLES:
            if t in font:
                del font[t]
        glyf = newTable("glyf")
        glyf.glyphOrder = order
        glyf.glyphs = glyphs
        font["glyf"] = glyf
        font["loca"] = newTable("loca")
        for name in order:
            g = glyphs[name]
            g.recalcBounds(glyf)
            new_metrics[name] = (new_metrics[name][0], getattr(g, "xMin", 0) if g.numberOfContours else 0)
        maxp = font["maxp"]
        if maxp.tableVersion != 0x00010000:
            maxp.tableVersion = 0x00010000
            maxp.maxZones = 1
            maxp.maxTwilightPoints = 0
            maxp.maxStorage = 0
            maxp.maxFunctionDefs = 0
            maxp.maxInstructionDefs = 0
            maxp.maxStackElements = 0
            maxp.maxSizeOfInstructions = 0
            maxp.maxComponentElements = 0
            maxp.maxComponentDepth = 0
        font["head"].glyphDataFormat = 0
        post = font["post"]
        if post.formatType != 2.0:
            post.formatType = 2.0
            post.extraNames = []
            post.mapping = {}
            post.glyphOrder = order
        font.sfntVersion = "\x00\x01\x00\x00"
    else:
        from fontTools.cffLib import (CFFFontSet, TopDictIndex, TopDict, CharStrings,
                                      GlobalSubrsIndex, PrivateDict)
        charstrings = {}
        for name in order:
            pen = T2CharStringPen(new_metrics[name][0], None)
            inner = pen if src_cff else ReverseContourPen(pen)
            outlines[name].replay(TransformPen(inner, matrix))
            charstrings[name] = pen.getCharString()
        for t in ("glyf", "loca", "CFF ") + HINT_TABLES:
            if t in font:
                del font[t]
        fs = CFFFontSet()
        fs.major, fs.minor = 1, 0
        fs.otFont = font
        fs.fontNames = ["Font"]
        fs.topDictIndex = TopDictIndex()
        gsubrs = GlobalSubrsIndex()
        fs.GlobalSubrs = gsubrs
        private = PrivateDict()
        top = TopDict()
        top.charset = order
        top.Private = private
        top.GlobalSubrs = gsubrs
        upm = font["head"].unitsPerEm
        top.FontMatrix = [1.0 / upm, 0, 0, 1.0 / upm, 0, 0]
        cs = CharStrings(None, order, gsubrs, private, None, None)
        for name, c in charstrings.items():
            c.private = private
            c.globalSubrs = gsubrs
            cs[name] = c
        top.CharStrings = cs
        fs.topDictIndex.append(top)
        font["CFF "] = newTable("CFF ")
        font["CFF "].cff = fs
        maxp = font["maxp"]
        maxp.tableVersion = 0x00005000
        post = font["post"]
        post.formatType = 3.0
        font.sfntVersion = "OTTO"

    font["hmtx"].metrics = new_metrics


def scale_positioning(font, scale, shift):
    """Масштабирует кернинг и якоря (GPOS, kern) вслед за глифами."""
    if "kern" in font:
        for st in getattr(font["kern"], "kernTables", []):
            if hasattr(st, "kernTable"):
                for k in list(st.kernTable):
                    st.kernTable[k] = otRound(st.kernTable[k] * scale)
    if "GPOS" not in font:
        return
    seen = set()

    def walk(obj):
        if obj is None or id(obj) in seen:
            return
        seen.add(id(obj))
        cls = type(obj).__name__
        if cls == "ValueRecord":
            for a in ("XPlacement", "YPlacement", "XAdvance", "YAdvance"):
                if hasattr(obj, a):
                    setattr(obj, a, otRound(getattr(obj, a) * scale))
            return
        if cls == "Anchor":
            obj.XCoordinate = otRound(obj.XCoordinate * scale)
            obj.YCoordinate = otRound(obj.YCoordinate * scale + shift)
            return
        if isinstance(obj, (list, tuple)):
            for x in obj:
                walk(x)
            return
        if isinstance(obj, dict):
            for x in obj.values():
                walk(x)
            return
        if hasattr(obj, "__dict__") and type(obj).__module__.startswith("fontTools"):
            for x in vars(obj).values():
                if not isinstance(x, (int, float, str, bytes)):
                    walk(x)

    walk(font["GPOS"].table)


# ---------------------------------------------------------------- имена
def apply_names(font, t, set_weight):
    name = font["name"]
    name.names = [n for n in name.names if n.nameID not in NAME_IDS_TO_REPLACE]
    values = {1: t["family"], 2: t["style"], 3: t["fullname"], 4: t["fullname"],
              6: t["fontname"], 16: t["family"], 17: t["style"]}
    for nid, val in values.items():
        name.setName(val, nid, 3, 1, 0x409)
        name.setName(val, nid, 1, 0, 0)
    if set_weight and t.get("weight"):
        font["OS/2"].usWeightClass = int(t["weight"])
    if is_cff(font):
        cff = font["CFF "].cff
        cff.fontNames = [t["fontname"]]
        top = cff.topDictIndex[0]
        top.FullName = t["fullname"]
        top.FamilyName = t["family"]
        top.Weight = t["style"]


def apply_metrics(font, m):
    os2 = font["OS/2"]
    hhea = font["hhea"]
    os2.usWinAscent = max(0, int(m["winAscent"]))
    os2.usWinDescent = max(0, int(m["winDescent"]))
    os2.sTypoAscender = int(m["typoAscent"])
    os2.sTypoDescender = int(m["typoDescent"])
    os2.sTypoLineGap = int(m["typoLineGap"])
    hhea.ascent = int(m["hheaAscent"])
    hhea.descent = int(m["hheaDescent"])
    hhea.lineGap = int(m["hheaLineGap"])
    # Просим программы брать именно Typo-метрики (бит USE_TYPO_METRICS)
    if os2.version < 4:
        os2.version = 4
        for attr, val in (("ulCodePageRange1", 1), ("ulCodePageRange2", 0), ("sxHeight", 0), ("sCapHeight", 0), ("usDefaultChar", 0),
                          ("usBreakChar", 32), ("usMaxContext", 0)):
            if not hasattr(os2, attr):
                setattr(os2, attr, val)
    os2.fsSelection |= 1 << 7


def apply_spacing(font, spacing):
    hm = font["hmtx"].metrics
    for g, (adv, lsb) in list(hm.items()):
        if adv > 0:
            hm[g] = (max(0, adv + spacing), lsb)


# ---------------------------------------------------------------- сборка
def make_font(src, fmt, t, cfg):
    font = load_font(src)
    scale = float(cfg.get("scale", 100)) / 100.0
    shift = int(round(float(cfg.get("shiftY", 0))))
    spacing = int(round(float(cfg.get("spacing", 0))))
    src_fmt = "otf" if is_cff(font) else "ttf"

    if abs(scale - 1.0) > 1e-6 or shift or fmt != src_fmt:
        rebuild_outlines(font, fmt, scale, shift)
        if abs(scale - 1.0) > 1e-6 or shift:
            scale_positioning(font, scale, shift)
            for tag in BITMAP_TABLES + VERTICAL_TABLES:
                if tag in font:
                    del font[tag]
    if spacing:
        apply_spacing(font, spacing)
    if cfg.get("metrics"):
        apply_metrics(font, cfg["metrics"])
    apply_names(font, t, bool(cfg.get("setWeight", False)))
    return font


def cmd_build(cfg):
    src = cfg["source"]
    if not os.path.isfile(src):
        raise RuntimeError(tr("Не найден исходный шрифт: ", "Source font not found: ") + src)
    outputs = [o for o in cfg.get("outputs", []) if o.get("folder")]
    if not outputs:
        raise RuntimeError(tr("Не указана папка для сохранения.", "No output folder given."))
    targets = cfg.get("targets") or DEFAULT_TARGETS
    src_ext = os.path.splitext(src)[1].lower().lstrip(".")

    written = []
    for t in targets:
        log("• " + t["file"] + " …")
        cache = {}
        for o in outputs:
            fmt = (o.get("format") or "auto").lower().lstrip(".")
            if fmt == "auto":
                fmt = src_ext if src_ext in ("ttf", "otf") else "ttf"
            if fmt not in cache:
                cache[fmt] = make_font(src, fmt, t, cfg)
            os.makedirs(o["folder"], exist_ok=True)
            final = os.path.join(o["folder"], t["file"] + "." + fmt)
            tmp = final + ".tmp"
            try:
                cache[fmt].save(tmp)
                place_file(tmp, final, cfg.get("asideDir"))
            except Exception:
                try:
                    os.remove(tmp)
                except OSError:
                    pass
                raise
            written.append(final)
            log("   ✓ " + final)
    return {"ok": True, "written": written}


def place_file(tmp, final, aside_dir=None):
    """Кладёт tmp на место final. Если старый файл занят Windows (его держит
    служба шрифтов после просмотра шрифта двойным кликом), заменить его нельзя,
    но переименовать можно — отодвигаем старый файл из папки и ставим новый."""
    try:
        os.replace(tmp, final)
        return
    except PermissionError:
        if not os.path.exists(final):
            raise
    stamp = time.strftime("%Y%m%d-%H%M%S")
    name = os.path.basename(final) + ".locked-" + stamp
    places = []
    if aside_dir:
        places.append(aside_dir)
    # запасной вариант на том же диске, вне папки fonts
    places.append(os.path.join(os.path.dirname(os.path.dirname(final)), "fonts_dotafonttool_old"))
    moved = None
    for d in places:
        try:
            os.makedirs(d, exist_ok=True)
            dst = os.path.join(d, name)
            os.rename(final, dst)
            moved = dst
            break
        except OSError:
            continue
    if moved is None:
        raise RuntimeError(
            tr("Файл " + os.path.basename(final) + " занят другой программой (часто это открытый просмотр шрифта "
               "или запущенная Дота). Закрой их и попробуй снова; если не поможет — перезагрузи компьютер.",
               "File " + os.path.basename(final) + " is in use by another program (often an open font preview "
               "or a running Dota). Close them and try again; if that doesn't help, restart your PC."))
    log(tr("   старый " + os.path.basename(final) + " был занят Windows — отодвинул его в ",
            "   old " + os.path.basename(final) + " was locked by Windows — moved it to ") + moved)
    os.replace(tmp, final)
    try:
        os.remove(moved)
    except OSError:
        pass


def main():
    if len(sys.argv) < 4:
        print("usage: dota_fonts.py info|build <arg> <result.json>")
        return 2
    mode, arg, result_path = sys.argv[1], sys.argv[2], sys.argv[3]
    try:
        if mode == "info":
            result = cmd_info(arg)
        elif mode == "build":
            with open(arg, "r", encoding="utf-8-sig") as fh:
                cfg = json.load(fh)
            result = cmd_build(cfg)
        else:
            raise RuntimeError(tr("неизвестный режим ", "unknown mode ") + mode)
        code = 0
    except Exception as e:
        traceback.print_exc()
        result = {"ok": False, "error": str(e)}
        code = 1
    with open(result_path, "w", encoding="utf-8") as fh:
        json.dump(result, fh, ensure_ascii=False)
    return code


if __name__ == "__main__":
    sys.exit(main())
