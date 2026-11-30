# -*- coding: utf-8 -*-
"""打钱进度。算法与计数挂机一致：这个窗口上 5 个号，每人魔石上限按 buff，汇总百分比。

5 个号都达到各自上限才算 100%。不足 5 个读数，或有人没到上限，最高只显示 99.9%。
"""
from __future__ import annotations

import re

_TAG = re.compile(r"<[^>]*>")
_FRAC = re.compile(r"(\d+)\s*/\s*(\d+)")


def _fraction(text: str) -> tuple[int, int] | None:
    plain = _TAG.sub("", text or "")
    found = _FRAC.search(plain)
    if not found:
        return None
    cur = int(found.group(1))
    limit = int(found.group(2))
    if limit <= 0:
        return None
    return cur, limit


def parse_team_moshi(overview: str) -> tuple[float | None, bool]:
    """返回 (百分比, 是否 5 人全满)。读不到返回 (None, False)。"""
    pct, full, _stones = parse_team_moshi_detail(overview)
    return pct, full


def team_moshi_stones(overview: str) -> int | None:
    """队员当前魔石合计。用来判断 10 分钟里有没有打到石头。"""
    _pct, _full, stones = parse_team_moshi_detail(overview)
    return stones


def parse_team_moshi_detail(overview: str) -> tuple[float | None, bool, int | None]:
    """返回 (百分比, 是否 5 人全满, 当前魔石合计)。读不到时合计为 None。"""
    lines = (overview or "").splitlines()
    start = None
    for i, line in enumerate(lines):
        if line.strip() == "【队员每日魔石】":
            start = i + 1
            break
    if start is None:
        return None, False, None

    parsed: list[tuple[int, int]] = []
    for line in lines[start:]:
        stripped = line.strip()
        if not stripped:
            continue
        if stripped.startswith("【") or stripped.startswith("状态:"):
            break
        frac = _fraction(stripped)
        if frac is None:
            continue
        parsed.append(frac)

    if not parsed:
        return None, False, None

    shown = 0
    raw = 0
    total_limit = 0
    all_full = len(parsed) >= 5
    for cur, limit in parsed:
        raw += cur
        shown += cur if cur < limit else limit
        total_limit += limit
        if cur < limit:
            all_full = False
    if len(parsed) < 5:
        all_full = False
    if total_limit <= 0:
        return None, False, raw
    if all_full:
        return 100.0, True, raw
    per_mille = int(shown * 1000 / total_limit)
    if per_mille > 999:
        per_mille = 999
    return per_mille / 10.0, False, raw
