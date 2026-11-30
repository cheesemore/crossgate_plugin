# -*- coding: utf-8 -*-
"""洗礼查看：游戏只回原始属性。保留条件留在中控。

洗礼的项链（道具 880121）配表里和筛选有关的词条只有这五条：
生命 50-100，攻击 30-50，闪避 5-15，必杀 5-10，命中 5-15。
其余词条不参与筛选，也不显示。
一条条件是若干词条相加，大于等于填写的数就保留。多条之间是或者。
"""
from __future__ import annotations

import re

KEEP_STATS = ("生命", "攻击", "闪避", "必杀", "命中")
# 身上装备占 1–7。背包第一格的绝对下标是 8，面板显示成格子 1。发给游戏的仍是绝对下标。
BAG_SLOT_OFFSET = 7
_SLOT_RE = re.compile(r"(格子?)(\d+(?:,\d+)*)")
STAT_RANGE = {
    "生命": (50, 100),
    "攻击": (30, 50),
    "闪避": (5, 15),
    "必杀": (5, 10),
    "命中": (5, 15),
}
DEFAULT_RULES = [
    {"stats": ["闪避"], "min": ""},
    {"stats": ["必杀", "命中"], "min": ""},
]


def range_hint() -> str:
    parts = []
    for name in KEEP_STATS:
        lo, hi = STAT_RANGE[name]
        parts.append(name + str(lo) + "-" + str(hi))
    return "、".join(parts)


def load_saved_rules(cfg: dict | None) -> list[dict]:
    raw = (cfg or {}).get("central_baptism_keep")
    rules = _clean_saved(raw)
    return rules or [dict(stats=list(row["stats"]), min=row["min"]) for row in DEFAULT_RULES]


def active_rules(rules: list[dict] | None) -> list[dict]:
    out = []
    for rule in rules or []:
        stats = [name for name in KEEP_STATS if name in (rule.get("stats") or [])]
        try:
            minimum = int(str(rule.get("min", "")).strip())
        except (TypeError, ValueError):
            continue
        if stats and minimum >= 0:
            out.append({"stats": stats, "min": minimum})
    return out


def rule_text(rule: dict) -> str:
    return "+".join(rule["stats"]) + "≥" + str(rule["min"])


def bag_slot(index: int) -> int:
    n = int(index)
    return n - BAG_SLOT_OFFSET if n >= 8 else n


def show_bag_slots(text: str) -> str:
    """面板文案里的格子号改成背包格。不改发给游戏的下标。"""

    def repl(match: re.Match) -> str:
        parts = []
        for piece in match.group(2).split(","):
            try:
                parts.append(str(bag_slot(int(piece))))
            except ValueError:
                parts.append(piece)
        return match.group(1) + ",".join(parts)

    return _SLOT_RE.sub(repl, text or "")


def failing_grids(msg: str, rules: list[dict] | None) -> list[int]:
    parsed = parse_baptview(msg)
    live = active_rules(rules)
    if parsed is None or not live:
        return []
    grids = []
    for item in parsed[1]:
        if item["unknown"]:
            continue
        if not _kept(item, live):
            grids.append(int(item["grid"]))
    return grids


def format_baptism_view(msg: str, rules: list[dict] | None) -> str:
    parsed = parse_baptview(msg)
    if parsed is None:
        return (msg or "").strip()
    captain, items = parsed
    live = active_rules(rules)
    header = "队长"
    if captain:
        header += " " + captain
    header += "  背包项链 " + str(len(items)) + " 条"
    out = [header, "只看 " + range_hint()]
    if not live:
        out.append("还没有填好的保留条件。勾上词条并填写大于等于的数，再点预筛选。")
    else:
        out.append("保留条件：" + " 或 ".join(rule_text(rule) for rule in live))
    if not items:
        out.append("背包里没有洗礼的项链。")
        return "\n".join(out)
    keep_n = 0
    sell_n = 0
    body = []
    for item in items:
        body.append("")
        title = item["name"] or "洗礼的项链"
        title += "  格子" + str(bag_slot(item["grid"]))
        if item["bound"]:
            title += "  绑定"
        if item["unknown"]:
            title += "  未鉴定"
            body.append(title)
            body.append("  未鉴定，不参与筛选")
            continue
        kept, why = _keep_detail(item, live)
        if not live:
            title += "  未筛选"
        elif kept:
            keep_n += 1
            title += "  保留（" + why + "）"
        else:
            sell_n += 1
            title += "  卖出"
        body.append(title)
        shown = _five(item)
        if not shown:
            body.append("  这五条都没有读到")
        for attr in shown:
            line = "  " + attr["name"] + " " + str(attr["value"])
            if attr["max"] or attr["min"]:
                line += "（" + str(attr["min"]) + "-" + str(attr["max"]) + "）"
            body.append(line)
        if live:
            for rule in live:
                total = _sum(item, rule["stats"])
                mark = "  达到" if total >= rule["min"] else ""
                body.append("  " + "+".join(rule["stats"]) + "=" + str(total) + mark)
    if live:
        out.append("预筛选：保留 " + str(keep_n) + " 条，卖出 " + str(sell_n) + " 条")
    out.extend(body)
    return "\n".join(out)


def parse_baptview(msg: str):
    text = (msg or "").strip()
    if not text.startswith("已查看"):
        return None
    body = text.split("\n", 1)[1] if "\n" in text else ""
    lines = [ln.rstrip("\r") for ln in body.splitlines() if ln.strip()]
    if not lines or lines[0] != "baptview1":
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
                "bound": _num(cols, 2) == 1,
                "unknown": _num(cols, 3) == 1,
                "name": cols[4] if len(cols) > 4 else "",
                "attrs": [],
            }
            items.append(cur)
            continue
        if cur is None or kind != "attr" or len(cols) < 4:
            continue
        name = cols[1]
        if name not in KEEP_STATS:
            continue
        cur["attrs"].append({
            "name": name,
            "value": _num(cols, 2),
            "min": _num(cols, 3),
            "max": _num(cols, 4) if len(cols) > 4 else 0,
        })
    return captain, items


class KeepRuleEditor:
    """多条保留条件。每条勾选词条，相加后大于等于填写的数就保留。"""

    def __init__(self, parent, rules: list[dict] | None) -> None:
        import tkinter as tk
        from tkinter import ttk

        self._tk = tk
        self._ttk = ttk
        bar = ttk.Frame(parent)
        bar.pack(fill=tk.X, pady=(8, 0))
        ttk.Label(
            bar,
            text="保留条件：勾上的词条相加，大于等于右边的数就保留。多条是或者关系。",
        ).pack(side=tk.LEFT)
        ttk.Button(bar, text="添加条件", command=self.add_blank, width=10).pack(side=tk.RIGHT)
        self.body = ttk.Frame(parent)
        self.body.pack(fill=tk.X, pady=(4, 0))
        self.rows: list[dict] = []
        for rule in rules or DEFAULT_RULES:
            self._add(rule)

    def add_blank(self) -> None:
        self._add({"stats": [], "min": ""})

    def dump(self) -> list[dict]:
        out = []
        for row in self.rows:
            if not row["frame"].winfo_exists():
                continue
            stats = [name for name in KEEP_STATS if row["vars"][name].get()]
            out.append({"stats": stats, "min": row["min"].get().strip()})
        return out

    def _add(self, rule: dict) -> None:
        tk = self._tk
        ttk = self._ttk
        frame = ttk.Frame(self.body)
        frame.pack(fill=tk.X, pady=1)
        chosen = set(rule.get("stats") or [])
        variables = {}
        for name in KEEP_STATS:
            var = tk.BooleanVar(value=name in chosen)
            ttk.Checkbutton(frame, text=name, variable=var).pack(side=tk.LEFT, padx=(0, 4))
            variables[name] = var
        ttk.Label(frame, text="≥").pack(side=tk.LEFT)
        entry = ttk.Entry(frame, width=8)
        entry.insert(0, str(rule.get("min") or ""))
        entry.pack(side=tk.LEFT, padx=(4, 8))
        row = {"frame": frame, "vars": variables, "min": entry}
        ttk.Button(frame, text="删除", width=6, command=lambda item=row: self._remove(item)).pack(
            side=tk.LEFT
        )
        self.rows.append(row)

    def _remove(self, row: dict) -> None:
        if len([item for item in self.rows if item["frame"].winfo_exists()]) <= 1:
            return
        row["frame"].destroy()
        self.rows = [item for item in self.rows if item is not row]


def _clean_saved(raw) -> list[dict]:
    if not isinstance(raw, list):
        return []
    rules = []
    for item in raw:
        if not isinstance(item, dict):
            continue
        stats = [name for name in KEEP_STATS if name in (item.get("stats") or [])]
        rules.append({"stats": stats, "min": str(item.get("min") or "").strip()})
    return rules


def _five(item: dict) -> list[dict]:
    have = {attr["name"]: attr for attr in item["attrs"]}
    out = []
    for name in KEEP_STATS:
        attr = have.get(name)
        if attr is None:
            lo, hi = STAT_RANGE[name]
            attr = {"name": name, "value": 0, "min": lo, "max": hi}
        out.append(attr)
    return out


def _sum(item: dict, stats: list[str]) -> int:
    have = {attr["name"]: attr["value"] for attr in item["attrs"]}
    return sum(int(have.get(name) or 0) for name in stats)


def _kept(item: dict, rules: list[dict]) -> bool:
    return any(_sum(item, rule["stats"]) >= rule["min"] for rule in rules)


def _keep_detail(item: dict, rules: list[dict]) -> tuple[bool, str]:
    hit = [rule_text(rule) for rule in rules if _sum(item, rule["stats"]) >= rule["min"]]
    if hit:
        return True, hit[0]
    return False, ""


def _num(cols: list[str], index: int) -> int:
    if index >= len(cols):
        return 0
    try:
        return int(cols[index])
    except ValueError:
        return 0
