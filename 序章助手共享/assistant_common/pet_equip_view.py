# -*- coding: utf-8 -*-
"""把游戏回报的宠装原始数值，套上事先读好的配置上限。"""
from __future__ import annotations

import re
from pathlib import Path

from assistant_common.pet_equip_config import ATTR, PART_NAMES

_ICON_DIR = Path(__file__).resolve().parent / "pet_equip_icons"
_ITEM_NAMES = {
    (1, 1): "皮质项圈", (1, 2): "铁制项圈", (1, 3): "银质项圈", (1, 4): "秘银项圈", (1, 5): "龙魂项圈",
    (2, 1): "轻皮护甲", (2, 2): "铁制护甲", (2, 3): "精钢护甲", (2, 4): "秘银护甲", (2, 5): "龙鳞护甲",
    (3, 1): "骨制护符", (3, 2): "铁制护符", (3, 3): "银质护符", (3, 4): "秘银护符", (3, 5): "龙晶护符",
    (4, 1): "小铜铃", (4, 2): "铁铃", (4, 3): "银铃", (4, 4): "秘银铃", (4, 5): "龙魂铃",
}

# 旧窗口按这个 12 名表用类型编号取名字，编号本身就是配置类型。
_OLD_NAME_TYPE = {
    "生命": 1,
    "魔法": 2,
    "攻击": 3,
    "防御": 4,
    "敏捷": 5,
    "精神": 6,
    "必杀": 7,
    "命中": 8,
    "闪躲": 9,
    "反击": 10,
    "回复": 11,
    "魔攻": 12,
}
_OLD_ATTR_RE = re.compile(r"^(\s*)(基础|词条)\s+(\S+)\s+(\d+)\s+配置没有这条上限\s*$")
_ITEM_LEVEL_RE = re.compile(r"^\s*\d+\.\s+(\d+)级")

# 1点属性值换多少评价分。没列出的词条是 0。
_PHYS_POINT = {1: 1, 3: 2, 4: 1, 5: 2, 7: 2, 8: 10, 9: 15, 17: 15, 18: 15}
_MAGIC_POINT = {1: 1, 4: 1, 5: 2, 6: 6, 7: 2, 8: 10, 15: 15, 16: 15}


def format_pet_equip_view(msg: str) -> str:
    """游戏只回背包数值。上限用中控里的预读表。旧窗口的错名在这里改掉。"""
    parsed = _parse_petview((msg or "").strip())
    if parsed is None:
        text = (msg or "").strip()
        if text.startswith("已查看"):
            return _fix_old_attr_names(text)
        return text
    header, items = parsed
    out = ["已查看", header]
    if not items:
        out.append("背包里没有宠装。")
        return "\n".join(out)
    for i, item in enumerate(items, 1):
        out.append("")
        out.append(str(i) + ". " + _title(item))
        out.extend(_affix_lines(item))
    return "\n".join(out)


def paint_pet_equip_view(widget, msg: str) -> None:
    """往文本框里画图标和词条。图片引用留在控件上，避免被回收。"""
    import tkinter as tk

    widget.configure(state=tk.NORMAL)
    widget.delete("1.0", tk.END)
    photos = []
    text = (msg or "").strip()
    parsed = _parse_petview(text)
    if parsed is None:
        widget.insert(tk.END, format_pet_equip_view(text))
    else:
        header, items = parsed
        if header:
            widget.insert(tk.END, header + "\n")
        if not items:
            widget.insert(tk.END, "背包里没有宠装。")
        for index, item in enumerate(items):
            if index:
                widget.insert(tk.END, "\n")
            photo = _icon_photo(widget, item["part"], item["level"])
            if photo is not None:
                photos.append(photo)
                widget.image_create(tk.END, image=photo)
                widget.insert(tk.END, " ")
            widget.insert(tk.END, _title(item) + "\n")
            for line in _affix_lines(item):
                widget.insert(tk.END, line + "\n")
    widget._pet_view_images = photos
    widget.configure(state=tk.DISABLED)


def _fix_old_attr_names(text: str) -> str:
    """旧窗口没读到配置，名字用了过时的 12 名表。按类型编号换成配置名并补上限。"""
    if "配置没有这条上限" not in text:
        return text
    level = 1
    index = 0
    out = []
    for ln in text.splitlines():
        level_match = _ITEM_LEVEL_RE.match(ln)
        if level_match:
            level = int(level_match.group(1))
            index = 0
        attr_match = _OLD_ATTR_RE.match(ln)
        if not attr_match:
            out.append(ln)
            continue
        attr_type = _old_attr_type(attr_match.group(3))
        if attr_type is None:
            out.append(ln)
            continue
        index += 1
        out.append(attr_match.group(1) + _affix_text(index, attr_type, int(attr_match.group(4)), level))
    return "\n".join(out)


def _old_attr_type(name: str) -> int | None:
    if name in _OLD_NAME_TYPE:
        return _OLD_NAME_TYPE[name]
    if name.startswith("属性") and name[2:].isdigit():
        return int(name[2:])
    return None


def _parse_petview(text: str):
    if not text.startswith("已查看"):
        return None
    body = text.split("\n", 1)[1] if "\n" in text else ""
    lines = [ln.rstrip("\r") for ln in body.splitlines() if ln.strip()]
    if not lines or lines[0] != "petview1":
        return None
    captain = ""
    items: list[dict] = []
    cur: dict | None = None
    for ln in lines[1:]:
        cols = ln.split("\t")
        kind = cols[0]
        if kind == "captain":
            captain = cols[1] if len(cols) > 1 else ""
            continue
        if kind == "item":
            cur = {
                "grid": _num(cols, 1),
                "level": _num(cols, 2),
                "part": _num(cols, 3),
                "score": _num(cols, 4),
                "bound": _num(cols, 5) == 1,
                "bag": cols[6] if len(cols) > 6 else "",
                "item_name": cols[7] if len(cols) > 7 else "",
                "base": None,
                "lines": [],
            }
            items.append(cur)
            continue
        if cur is None:
            continue
        if kind == "base" and len(cols) >= 3:
            cur["base"] = (_num(cols, 1), _num(cols, 2))
        elif kind == "rand" and len(cols) >= 3:
            cur["lines"].append((_num(cols, 1), _num(cols, 2)))
    for item in items:
        _rate_item(item)
    items.sort(key=_rank_key)
    header = "队长"
    if captain:
        header += " " + captain
    header += "  背包宠装 " + str(len(items)) + " 件，物理和法术都含装备本身分数，按较高的那个排"
    return header, items


def _title(item: dict) -> str:
    level = int(item["level"] or 0)
    part = int(item["part"] or 0)
    name = _ITEM_NAMES.get((part, level)) or _readable_name(item) or PART_NAMES.get(part, "宠装")
    title = (str(level) + "级 " + name) if level > 0 else name
    title += "  物理" + str(item.get("phys", 0)) + "/法术" + str(item.get("magic", 0))
    title += "  格子" + str(item["grid"])
    if item.get("bound"):
        title += "  绑定"
    return title


def _rate_item(item: dict) -> None:
    phys = 0
    magic = 0
    rows = []
    if item.get("base") is not None:
        rows.append(item["base"])
    rows.extend(item.get("lines") or [])
    for attr_type, value in rows:
        phys += _PHYS_POINT.get(int(attr_type), 0) * int(value)
        magic += _MAGIC_POINT.get(int(attr_type), 0) * int(value)
    own = int(item.get("score") or 0)
    item["phys"] = phys + own
    item["magic"] = magic + own


def _rank_key(item: dict):
    phys = int(item.get("phys") or 0)
    magic = int(item.get("magic") or 0)
    main = phys if phys >= magic else magic
    other = magic if phys >= magic else phys
    return (-main, -other, -int(item.get("level") or 0), int(item.get("grid") or 0))


def _readable_name(item: dict) -> str:
    for key in ("item_name", "bag"):
        text = str(item.get(key) or "").strip()
        if text and "？" not in text and "?" not in text:
            return text
    return ""


def _affix_lines(item: dict) -> list[str]:
    rows = []
    if item.get("base") is not None:
        rows.append(item["base"])
    rows.extend(item.get("lines") or [])
    if not rows:
        return ["没有属性数据"]
    return [
        _affix_text(index, attr_type, value, int(item["level"] or 0))
        for index, (attr_type, value) in enumerate(rows, 1)
    ]


def _affix_text(index: int, attr_type: int, value: int, level: int) -> str:
    row = ATTR.get(str(attr_type) + "|" + str(level))
    if not row:
        row = ATTR.get(str(attr_type) + "|1")
    name = (row or {}).get("name") or ("属性" + str(attr_type))
    if not row or int(row.get("max") or 0) <= 0:
        return "词条" + str(index) + " " + name + str(value)
    cap = int(row["max"])
    text = "词条" + str(index) + " " + name + str(value) + "/" + str(cap)
    if value >= cap:
        text += "（满）"
    return text


def _icon_file(part: int, level: int) -> Path | None:
    if part < 1 or level < 1:
        return None
    path = _ICON_DIR / (str(24013 + (level - 1) * 4 + (part - 1)) + ".png")
    if path.is_file():
        return path
    return None


def _icon_photo(widget, part: int, level: int):
    path = _icon_file(part, level)
    if path is None:
        return None
    import tkinter as tk

    photo = tk.PhotoImage(master=widget, file=str(path))
    side = max(photo.width(), photo.height())
    factor = max(1, side // 36)
    if factor > 1:
        photo = photo.subsample(factor, factor)
    return photo


def _num(cols: list[str], index: int) -> int:
    if index >= len(cols):
        return 0
    try:
        return int(cols[index])
    except ValueError:
        return 0
