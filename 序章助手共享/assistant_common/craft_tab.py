# -*- coding: utf-8 -*-
"""中控制造页：选一个窗口，刷新它的制造技能，按配方和数量制造，再卖掉同一种装备。"""
from __future__ import annotations

import sys
import threading
import time
import tkinter as tk
from pathlib import Path
from tkinter import ttk

from assistant_common import ipc
from assistant_common.escort_tab import list_red_targets

def _excel_dir() -> Path:
    # 打包后的中控 exe 旁边带这三张表。源码运行仍读仓库 tools/_config_extract。
    if getattr(sys, "frozen", False):
        return Path(sys.executable).resolve().parent / "tools" / "_config_extract" / "excelgeneral"
    return Path(__file__).resolve().parents[2] / "tools" / "_config_extract" / "excelgeneral"


_EXCEL = _excel_dir()
_SKILL_FALLBACK = {
    200: "造剑",
    201: "造斧",
    202: "造枪",
    203: "造弓",
    204: "造杖",
    205: "造回力",
    206: "造回力",
    207: "制盔",
    208: "制帽",
    209: "制铠",
    210: "制衣",
    211: "制袍",
    212: "制靴",
    213: "制鞋",
    214: "造盾",
}


class _Buf:
    def __init__(self, data: bytes):
        self.d = data
        self.i = 0

    def u(self) -> int:
        d, i = self.d, self.i
        n = d[i]
        if n < 128:
            self.i = i + 1
            return n
        if n < 192:
            self.i = i + 2
            return ((n & 0x3F) << 8) | d[i + 1]
        if n < 224:
            self.i = i + 3
            return ((n & 0x1F) << 16) | (d[i + 1] << 8) | d[i + 2]
        if n < 240:
            self.i = i + 4
            return ((n & 0xF) << 24) | (d[i + 1] << 16) | (d[i + 2] << 8) | d[i + 3]
        self.i = i + 5
        return ((d[i + 1] << 24) | (d[i + 2] << 16) | (d[i + 3] << 8) | d[i + 4]) & 0xFFFFFFFF

    def i32(self) -> int:
        u = self.u()
        return u - 0x100000000 if u >= 0x80000000 else u

    def s(self) -> str:
        n = self.u()
        if n <= 0:
            return ""
        end = self.i + n
        text = self.d[self.i:end].decode("utf-8")
        self.i = end
        return text

    def bo(self) -> bool:
        v = self.d[self.i]
        self.i += 1
        return v != 0


def _load_catalog() -> tuple[list[dict], dict[int, str], str]:
    recipe_path = _EXCEL / "other_tbrecipeinfodescconfig.bytes"
    type_path = _EXCEL / "other_tbrecipetypelistconfig.bytes"
    item_path = _EXCEL / "item_tbitemconfig.bytes"
    if not recipe_path.is_file():
        return [], dict(_SKILL_FALLBACK), "读不到配方表"
    names = dict(_SKILL_FALLBACK)
    try:
        buf = _Buf(type_path.read_bytes())
        for _ in range(buf.u()):
            sid = buf.i32()
            name = buf.s()
            buf.s()
            if name:
                names[sid] = name
    except Exception:
        names = dict(_SKILL_FALLBACK)

    items: dict[int, str] = {}
    try:
        buf = _Buf(item_path.read_bytes())
        for _ in range(buf.u()):
            name = buf.s()
            secret = buf.s()
            buf.s()
            buf.s()
            buf.s()
            ints = [buf.i32() for _n in range(77)]
            buf.bo()
            buf.bo()
            buf.bo()
            buf.i32()
            buf.i32()
            buf.bo()
            for _n in range(7):
                buf.i32()
            nres = buf.u()
            for _n in range(nres):
                buf.i32()
            buf.bo()
            items[ints[1]] = secret or name
    except Exception:
        items = {}

    buf = _Buf(recipe_path.read_bytes())
    rows = []
    for _ in range(buf.u()):
        rid = buf.i32()
        name = buf.s()
        make_id = buf.i32()
        skill = buf.i32()
        buf.i32()
        mats = []
        for _n in range(buf.u()):
            kind, iid, cnt = buf.i32(), buf.i32(), buf.i32()
            if kind == 1 and cnt > 0:
                mats.append((items.get(iid) or str(iid)) + "x" + str(cnt))
        grade = buf.i32()
        buf.i32()
        buf.i32()
        if skill < 200 or skill > 214:
            continue
        rows.append(
            {
                "id": rid,
                "name": name,
                "make_id": make_id,
                "skill": skill,
                "grade": grade,
                "mats": "+".join(mats),
            }
        )
    rows.sort(key=lambda r: (r["skill"], r["grade"], r["id"]))
    return rows, names, ""


class CraftTab:
    def __init__(self, parent: ttk.Frame, root: tk.Misc, monitor) -> None:
        self.parent = parent
        self.root = root
        self.monitor = monitor
        self._targets: list[tuple[str, str]] = []
        self._rows: list[dict] = []
        self._shown: list[dict] = []
        self._skill_names: dict[int, str] = dict(_SKILL_FALLBACK)
        self._levels: dict[int, int] | None = None
        self._gen = 0
        self._busy = False
        self._running_iid = ""
        self._load_error = ""
        try:
            self._rows, self._skill_names, self._load_error = _load_catalog()
        except Exception as ex:
            self._load_error = "配方表打不开：" + str(ex)

        top = ttk.Frame(parent)
        top.pack(fill=tk.X)
        ttk.Label(top, text="窗口").pack(side=tk.LEFT)
        self.window_var = tk.StringVar()
        self.window_combo = ttk.Combobox(top, textvariable=self.window_var, width=28, state="readonly")
        self.window_combo.pack(side=tk.LEFT, padx=(4, 8))
        ttk.Button(top, text="刷新窗口", command=self.refresh_windows).pack(side=tk.LEFT)
        self.refresh_btn = ttk.Button(top, text="刷新数据", command=self.refresh_data)
        self.refresh_btn.pack(side=tk.LEFT, padx=(8, 0))

        skill_row = ttk.Frame(parent)
        skill_row.pack(fill=tk.X, pady=(8, 0))
        ttk.Label(skill_row, text="技能").pack(side=tk.LEFT)
        self.skill_var = tk.StringVar()
        self.skill_combo = ttk.Combobox(skill_row, textvariable=self.skill_var, width=24, state="readonly")
        self.skill_combo.pack(side=tk.LEFT, padx=(4, 0))
        self.skill_combo.bind("<<ComboboxSelected>>", lambda _e: self._fill_items())

        body = ttk.Frame(parent)
        body.pack(fill=tk.BOTH, expand=True, pady=(8, 0))
        self.item_list = tk.Listbox(body, height=12, exportselection=False)
        self.item_list.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        self.item_list.bind("<<ListboxSelect>>", lambda _e: self._show_detail())
        scroll = ttk.Scrollbar(body, command=self.item_list.yview)
        scroll.pack(side=tk.LEFT, fill=tk.Y)
        self.item_list.configure(yscrollcommand=scroll.set)

        self.detail_var = tk.StringVar(value="选一件装备。材料从背包扣，成品进背包。")
        ttk.Label(parent, textvariable=self.detail_var, wraplength=640).pack(anchor=tk.W, pady=(6, 0))

        act = ttk.Frame(parent)
        act.pack(fill=tk.X, pady=(8, 0))
        ttk.Label(act, text="数量").pack(side=tk.LEFT)
        self.count_var = tk.StringVar(value="1")
        ttk.Entry(act, textvariable=self.count_var, width=6).pack(side=tk.LEFT, padx=(4, 8))
        self.make_btn = ttk.Button(act, text="制造", command=self.make_once)
        self.make_btn.pack(side=tk.LEFT)
        self.warehouse_var = tk.BooleanVar(value=False)
        ttk.Checkbutton(act, text="账号仓库材料", variable=self.warehouse_var).pack(side=tk.LEFT, padx=(8, 0))
        self.sell_btn = ttk.Button(act, text="卖出", command=self.sell_once)
        self.sell_btn.pack(side=tk.LEFT, padx=(8, 0))

        loop = ttk.Frame(parent)
        loop.pack(fill=tk.X, pady=(8, 0))
        self.loop_btn = ttk.Button(loop, text="循环制造卖出", command=self.loop_make)
        self.loop_btn.pack(side=tk.LEFT)
        self.loop_dismantle_btn = ttk.Button(
            loop, text="循环制造拆解", command=self.loop_dismantle
        )
        self.loop_dismantle_btn.pack(side=tk.LEFT, padx=(8, 0))
        ttk.Label(loop, text="循环次数").pack(side=tk.LEFT, padx=(8, 0))
        self.loop_var = tk.StringVar(value="1")
        ttk.Entry(loop, textvariable=self.loop_var, width=6).pack(side=tk.LEFT, padx=(4, 8))
        self.stop_btn = ttk.Button(loop, text="停止", command=self.stop, state=tk.DISABLED)
        self.stop_btn.pack(side=tk.LEFT)

        ttk.Label(
            parent,
            text="卖出要站在地图1000的150,123，并对话150,122的平民武器贩售处。"
            "拆解只要回到地图1000，且仅支持7级及以上装备；造不了、卖不掉或拆不了，循环会停。",
        ).pack(anchor=tk.W, pady=(8, 0))
        ttk.Label(parent, text="日志").pack(anchor=tk.W, pady=(6, 0))
        self.log = tk.Text(parent, height=8, wrap=tk.WORD, state=tk.DISABLED)
        self.log.pack(fill=tk.BOTH, expand=True)

        self._fill_skills()
        self._fill_items()
        if self._load_error:
            self._set_log(self._load_error + "。配方 " + str(len(self._rows)) + " 条")
        else:
            self._set_log("配方 " + str(len(self._rows)) + " 条。先选窗口，再点刷新数据。")
        self.refresh_windows()

    def _alive(self) -> bool:
        try:
            return bool(self.parent.winfo_exists())
        except tk.TclError:
            return False

    def _set_log(self, text: str) -> None:
        self.log.configure(state=tk.NORMAL)
        self.log.delete("1.0", tk.END)
        self.log.insert(tk.END, text or "")
        self.log.configure(state=tk.DISABLED)

    def _set_busy(self, busy: bool) -> None:
        self._busy = busy
        state = tk.DISABLED if busy else tk.NORMAL
        for btn in (
            self.refresh_btn,
            self.make_btn,
            self.sell_btn,
            self.loop_btn,
            self.loop_dismantle_btn,
        ):
            btn.configure(state=state)
        self.stop_btn.configure(state=tk.NORMAL if busy else tk.DISABLED)

    def refresh_windows(self) -> None:
        rows = list_red_targets(self.monitor)
        self._targets = [(iid, name) for iid, name, _pid in rows]
        labels = [name + "  " + iid[:8] for iid, name in self._targets]
        current = self.window_var.get()
        self.window_combo.configure(values=labels)
        if not labels:
            self.window_var.set("")
        elif current in labels:
            self.window_combo.current(labels.index(current))
        else:
            self.window_combo.current(0)

    def _selected_target(self) -> tuple[str, str]:
        self.refresh_windows()
        try:
            index = int(self.window_combo.current())
        except (tk.TclError, ValueError):
            index = -1
        if index < 0 or index >= len(self._targets):
            return "", ""
        return self._targets[index]

    def _fill_skills(self) -> None:
        keep = self._skill_id()
        labels = []
        for sid in range(200, 215):
            name = self._skill_names.get(sid) or str(sid)
            if self._levels is None:
                tail = "未刷新"
            else:
                level = int(self._levels.get(sid) or 0)
                tail = "未学" if level <= 0 else ("Lv" + str(level))
            labels.append(name + " " + tail)
        self.skill_combo.configure(values=labels)
        if labels:
            self.skill_combo.current(max(0, min(keep - 200, len(labels) - 1)))

    def _skill_id(self) -> int:
        label = self.skill_var.get()
        for sid in range(200, 215):
            name = self._skill_names.get(sid) or str(sid)
            if label.startswith(name + " "):
                return sid
        return 200

    def _fill_items(self) -> None:
        sid = self._skill_id()
        self._shown = [row for row in self._rows if row["skill"] == sid]
        self.item_list.delete(0, tk.END)
        for row in self._shown:
            self.item_list.insert(tk.END, str(row["grade"]) + "档 " + row["name"])
        if self._shown:
            self.item_list.selection_set(0)
        self._show_detail()

    def _selected_row(self) -> dict | None:
        sel = self.item_list.curselection()
        if not sel:
            return None
        idx = int(sel[0])
        if idx < 0 or idx >= len(self._shown):
            return None
        return self._shown[idx]

    def _show_detail(self) -> None:
        row = self._selected_row()
        if row is None:
            self.detail_var.set("这个技能下没有配方。")
            return
        mats = row["mats"] or "没有材料"
        self.detail_var.set(row["name"] + "  配方" + str(row["id"]) + "  需要 " + mats)

    def _positive(self, raw: str, title: str, limit: int) -> int | None:
        try:
            n = int(str(raw).strip())
        except ValueError:
            self._set_log(title + "要填数字")
            return None
        if n < 1:
            self._set_log(title + "至少 1")
            return None
        if n > limit:
            self._set_log(title + "最多 " + str(limit))
            return None
        return n

    def refresh_data(self) -> None:
        iid, name = self._selected_target()
        if not iid:
            self._set_log("没有红色窗口。先点刷新窗口。")
            return
        self._run(iid, name, "刷新", "craft_skills", {}, self._apply_skills, 40)

    def make_once(self) -> None:
        row = self._selected_row()
        count = self._positive(self.count_var.get(), "数量", 20)
        if row is None or count is None:
            if row is None:
                self._set_log("先选一件装备")
            return
        iid, name = self._selected_target()
        self._run(
            iid,
            name,
            "制造",
            "craft_make",
            {"recipe": row["id"], "count": count, "make_id": row["make_id"], "warehouse": bool(self.warehouse_var.get())},
            None,
            70,
        )

    def sell_once(self) -> None:
        row = self._selected_row()
        if row is None:
            self._set_log("先选一件装备")
            return
        iid, name = self._selected_target()
        self._run(
            iid,
            name,
            "卖出",
            "craft_sell",
            {"make_id": row["make_id"]},
            None,
            100,
        )

    def loop_make(self) -> None:
        row = self._selected_row()
        count = self._positive(self.count_var.get(), "数量", 20)
        loops = self._positive(self.loop_var.get(), "循环次数", 999)
        if row is None or count is None or loops is None:
            if row is None:
                self._set_log("先选一件装备")
            return
        iid, name = self._selected_target()
        rounds = max(400, loops * 180 + 200)
        self._run(
            iid,
            name,
            "循环",
            "craft_loop",
            {
                "recipe": row["id"],
                "count": count,
                "make_id": row["make_id"],
                "loops": loops,
                "warehouse": bool(self.warehouse_var.get()),
            },
            None,
            rounds,
        )

    def loop_dismantle(self) -> None:
        row = self._selected_row()
        count = self._positive(self.count_var.get(), "数量", 20)
        loops = self._positive(self.loop_var.get(), "循环次数", 999)
        if row is None or count is None or loops is None:
            if row is None:
                self._set_log("先选一件装备")
            return
        if int(row.get("grade") or 0) < 7:
            self._set_log("拆解只支持7级及以上装备")
            return
        iid, name = self._selected_target()
        rounds = max(400, loops * 180 + 200)
        self._run(
            iid,
            name,
            "循环拆解",
            "craft_loop_dismantle",
            {
                "recipe": row["id"],
                "count": count,
                "make_id": row["make_id"],
                "loops": loops,
                "warehouse": bool(self.warehouse_var.get()),
            },
            None,
            rounds,
        )

    def stop(self) -> None:
        iid = self._running_iid or self._selected_target()[0]
        self._gen += 1
        if not iid:
            self._set_busy(False)
            return

        def work() -> None:
            req = ipc.send_command(iid, "craft_stop")
            ok, ack = ipc.wait_ack(iid, req, timeout=8)
            msg = str((ack or {}).get("msg") or "")
            self.root.after(0, lambda: self._after_stop(msg or ("已停止" if ok else "没有停下")))

        threading.Thread(target=work, name="craft-stop", daemon=True).start()

    def _after_stop(self, msg: str) -> None:
        if not self._alive():
            return
        self._set_busy(False)
        self._set_log(msg)

    def _apply_skills(self, msg: str) -> None:
        levels: dict[int, int] = {}
        for line in (msg or "").splitlines()[1:]:
            parts = line.split()
            if len(parts) >= 2 and parts[0].isdigit():
                levels[int(parts[0])] = int(parts[1])
        self._levels = levels
        self._fill_skills()
        self._fill_items()

    def _run(self, iid: str, name: str, title: str, command: str, args: dict, on_ok, polls: int) -> None:
        if self._busy:
            self._set_log("正在进行")
            return
        if not iid:
            self._set_log("没有红色窗口。先点刷新窗口。")
            return
        self._gen += 1
        gen = self._gen
        self._running_iid = iid
        self._set_busy(True)
        self._set_log(name + " " + title + "…")

        def work() -> None:
            req = ipc.send_command(iid, command, **args)
            ok, ack = ipc.wait_ack(iid, req, timeout=8)
            msg = str((ack or {}).get("msg") or "")
            if gen != self._gen:
                return
            if not msg.startswith("已请求"):
                fail = msg or "没有应答"
                self.root.after(0, lambda text=fail: self._finish(gen, text, None))
                return
            last = ""
            misses = 0
            for _ in range(polls):
                if gen != self._gen:
                    return
                time.sleep(0.4)
                read = ipc.send_command(iid, "craft_read")
                _ok, ack = ipc.wait_ack(iid, read, timeout=8)
                if not ack:
                    misses += 1
                    if misses < 3:
                        continue
                    last = last or "没有应答"
                    break
                misses = 0
                last = str(ack.get("msg") or "")
                if last.startswith("等待"):
                    show = last
                    self.root.after(0, lambda text=show: self._set_log(name + " " + text) if gen == self._gen else None)
                    continue
                break
            done = last or "没有结果"
            hook = on_ok if done.startswith("已列出") else None
            self.root.after(0, lambda text=done, callback=hook: self._finish(gen, text, callback))

        threading.Thread(target=work, name="craft-" + command, daemon=True).start()

    def _finish(self, gen: int, msg: str, on_ok) -> None:
        if gen != self._gen or not self._alive():
            return
        self._set_busy(False)
        if on_ok is not None and msg.startswith("已列出"):
            on_ok(msg)
        self._set_log(msg)
