#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""中控一键导航：读游戏里记下的点位，按间隔发给所有已监控窗口。"""
from __future__ import annotations

import json
import threading
import time
import tkinter as tk
import uuid
from pathlib import Path
from tkinter import messagebox, ttk

from . import ipc


def waypoints_path() -> Path:
    return Path.home() / ".seqchapter_helper" / "waypoints.json"


def load_waypoints() -> list[dict]:
    path = waypoints_path()
    if not path.is_file():
        return []
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, UnicodeError, json.JSONDecodeError):
        return []
    items = data.get("items") if isinstance(data, dict) else None
    if not isinstance(items, list):
        return []
    rows: list[dict] = []
    for item in items:
        if not isinstance(item, dict):
            continue
        try:
            floor = int(item.get("floor") or 0)
            x = int(item.get("x") or 0)
            y = int(item.get("y") or 0)
        except (TypeError, ValueError):
            continue
        if floor <= 0:
            continue
        rows.append(
            {
                "id": str(item.get("id") or "").strip(),
                "name": str(item.get("name") or "").strip(),
                "floor": floor,
                "map_id": int(item.get("map_id") or 0),
                "x": x,
                "y": y,
            }
        )
    return rows


def save_waypoints(rows: list[dict]) -> None:
    path = waypoints_path()
    path.parent.mkdir(parents=True, exist_ok=True)
    items = []
    for row in rows:
        items.append(
            {
                "id": row.get("id") or uuid.uuid4().hex[:10],
                "name": str(row.get("name") or ""),
                "floor": int(row["floor"]),
                "map_id": int(row.get("map_id") or 0),
                "x": int(row["x"]),
                "y": int(row["y"]),
            }
        )
    path.write_text(
        json.dumps({"items": items}, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )


def _label(row: dict) -> str:
    name = row.get("name") or "未命名"
    return f"{name}  {row['floor']} ({row['x']},{row['y']})"


class NavTab:
    def __init__(self, parent: ttk.Frame, root: tk.Misc, targets_fn, gap_fn, delay_base_var=None, delay_float_var=None) -> None:
        self.parent = parent
        self.root = root
        self.targets_fn = targets_fn
        self.gap_fn = gap_fn
        self._points: list[dict] = []
        self._busy = False
        self._gen = 0

        ttk.Label(
            parent,
            text=(
                "点位来自本机游戏导航页记下的清单。选一个发给所有已监控、已进游戏的窗口"
                "（打钱窗除外），每个窗口自己走过去。也可以在下面自己加，加完游戏里也能看到。"
            ),
            foreground="#666",
            wraplength=920,
        ).pack(anchor=tk.W, pady=(0, 8))

        if delay_base_var is not None and delay_float_var is not None:
            delay_frm = ttk.LabelFrame(parent, text="下发间隔（秒）", padding=6)
            delay_frm.pack(fill=tk.X, pady=(0, 8))
            delay_row = ttk.Frame(delay_frm)
            delay_row.pack(fill=tk.X)
            ttk.Label(delay_row, text="基础").pack(side=tk.LEFT)
            ttk.Entry(delay_row, textvariable=delay_base_var, width=6).pack(side=tk.LEFT, padx=(4, 12))
            ttk.Label(delay_row, text="浮动").pack(side=tk.LEFT)
            ttk.Entry(delay_row, textvariable=delay_float_var, width=6).pack(side=tk.LEFT, padx=(4, 12))
            ttk.Label(
                delay_row,
                text="与指令页同一套间隔，每个窗口依次等待",
                foreground="#888",
            ).pack(side=tk.LEFT)

        body = ttk.Panedwindow(parent, orient=tk.HORIZONTAL)
        body.pack(fill=tk.BOTH, expand=True)
        left = ttk.Frame(body, padding=(0, 0, 8, 0))
        right = ttk.Frame(body, padding=(8, 0, 0, 0))
        body.add(left, weight=1)
        body.add(right, weight=1)

        ttk.Label(left, text="已记录点位").pack(anchor=tk.W)
        self.listbox = tk.Listbox(left, exportselection=False)
        self.listbox.pack(fill=tk.BOTH, expand=True, pady=(4, 8))
        self.listbox.bind("<Double-Button-1>", lambda _e: self.send_selected())

        btns = ttk.Frame(left)
        btns.pack(fill=tk.X)
        self.refresh_btn = ttk.Button(btns, text="刷新", command=self.reload, width=8)
        self.refresh_btn.pack(side=tk.LEFT)
        self.send_btn = ttk.Button(btns, text="发给所有窗口", command=self.send_selected, width=14)
        self.send_btn.pack(side=tk.LEFT, padx=(8, 0))
        self.delete_btn = ttk.Button(btns, text="删除选中", command=self.delete_selected, width=10)
        self.delete_btn.pack(side=tk.LEFT, padx=(8, 0))

        add = ttk.LabelFrame(right, text="自己增加", padding=8)
        add.pack(fill=tk.X)
        self.name_var = tk.StringVar()
        self.floor_var = tk.StringVar()
        self.x_var = tk.StringVar()
        self.y_var = tk.StringVar()
        grid = (
            ("名称", self.name_var),
            ("地图号", self.floor_var),
            ("X", self.x_var),
            ("Y", self.y_var),
        )
        for i, (title, var) in enumerate(grid):
            ttk.Label(add, text=title, width=8).grid(row=i, column=0, sticky=tk.W, pady=2)
            ttk.Entry(add, textvariable=var, width=18).grid(row=i, column=1, sticky=tk.W, pady=2)
        self.add_btn = ttk.Button(add, text="增加", command=self.add_point, width=10)
        self.add_btn.grid(row=len(grid), column=1, sticky=tk.W, pady=(6, 0))

        ttk.Label(right, text="日志").pack(anchor=tk.W, pady=(10, 0))
        self.log = tk.Text(right, wrap=tk.WORD, state=tk.DISABLED, height=12)
        self.log.pack(fill=tk.BOTH, expand=True, pady=(4, 0))
        self.reload()

    def set_active(self, active: bool) -> None:
        if active:
            self.reload()

    def reload(self) -> None:
        self._points = load_waypoints()
        self.listbox.delete(0, tk.END)
        for row in self._points:
            self.listbox.insert(tk.END, _label(row))
        if self._points:
            self.listbox.selection_set(0)

    def _selected(self) -> dict | None:
        sel = self.listbox.curselection()
        if not sel:
            return None
        idx = int(sel[0])
        if idx < 0 or idx >= len(self._points):
            return None
        return self._points[idx]

    def add_point(self) -> None:
        name = (self.name_var.get() or "").strip().replace("{", "").replace("}", "")
        try:
            floor = int((self.floor_var.get() or "").strip())
            x = int((self.x_var.get() or "").strip())
            y = int((self.y_var.get() or "").strip())
        except ValueError:
            messagebox.showwarning("坐标无效", "地图号、X、Y 都要是整数。", parent=self.root)
            return
        if floor <= 0:
            messagebox.showwarning("坐标无效", "地图号要大于 0。", parent=self.root)
            return
        if not name:
            name = f"点{floor}"
        rows = load_waypoints()
        rows.append(
            {
                "id": uuid.uuid4().hex[:10],
                "name": name,
                "floor": floor,
                "map_id": 0,
                "x": x,
                "y": y,
            }
        )
        try:
            save_waypoints(rows)
        except OSError as exc:
            messagebox.showerror("保存失败", str(exc), parent=self.root)
            return
        self.name_var.set("")
        self.reload()
        self.listbox.selection_clear(0, tk.END)
        self.listbox.selection_set(tk.END)
        self.listbox.see(tk.END)

    def delete_selected(self) -> None:
        row = self._selected()
        if row is None:
            messagebox.showwarning("没有选中", "请先选一个点位。", parent=self.root)
            return
        if not messagebox.askyesno(
            "删除点位",
            "删除「" + _label(row) + "」？游戏导航页里也会一起消失。",
            parent=self.root,
        ):
            return
        rows = [one for one in load_waypoints() if one.get("id") != row.get("id")]
        if len(rows) == len(load_waypoints()) and row.get("id"):
            rows = [
                one
                for one in load_waypoints()
                if not (
                    one["floor"] == row["floor"]
                    and one["x"] == row["x"]
                    and one["y"] == row["y"]
                    and one.get("name") == row.get("name")
                )
            ]
        try:
            save_waypoints(rows)
        except OSError as exc:
            messagebox.showerror("保存失败", str(exc), parent=self.root)
            return
        self.reload()

    def send_selected(self) -> None:
        if self._busy:
            return
        row = self._selected()
        if row is None:
            messagebox.showwarning("没有选中", "请先选一个点位。", parent=self.root)
            return
        targets = list(self.targets_fn() or [])
        if not targets:
            messagebox.showwarning(
                "没有窗口",
                "没有已开启监控、且已进游戏的窗口。",
                parent=self.root,
            )
            return
        self._busy = True
        self._gen += 1
        gen = self._gen
        title = _label(row)
        lines = ["正在发给 " + str(len(targets)) + " 个窗口：" + title]
        self._set_log("\n".join(lines))
        params = {
            "floor": int(row["floor"]),
            "x": int(row["x"]),
            "y": int(row["y"]),
            "name": str(row.get("name") or ""),
        }

        def work() -> None:
            try:
                pending = []
                for index, (iid, name) in enumerate(targets):
                    if gen != self._gen:
                        return
                    if index > 0:
                        gap = float(self.gap_fn())
                        lines.append("间隔 " + f"{gap:.1f}" + " 秒后再发 " + name + "…")
                        self._set_log("\n".join(lines))
                        time.sleep(gap)
                        if gen != self._gen:
                            return
                        if lines and lines[-1].startswith("间隔 "):
                            lines.pop()
                    before = ipc.read_state(iid) or {}
                    try:
                        before_unix = int(before.get("ctrl_unix") or 0)
                    except (TypeError, ValueError):
                        before_unix = 0
                    before_msg = str(before.get("ctrl_msg") or "").strip()
                    req = ipc.send_command(iid, "nav_go", **params)
                    ok, ack = ipc.wait_ack(iid, req, timeout=8)
                    msg = str((ack or {}).get("msg") or "")
                    if not msg:
                        msg = "无应答" if not ok else ""
                    job = {
                        "iid": iid,
                        "name": name,
                        "before_unix": before_unix,
                        "before_msg": before_msg,
                        "line": -1,
                    }
                    if ok and msg.startswith("已启动"):
                        lines.append("执行中 " + name + "：" + msg)
                        job["line"] = len(lines) - 1
                        pending.append(job)
                    else:
                        good = ok and (msg.startswith("已到达") or msg.startswith("已导航"))
                        lines.append(("成功 " if good else "失败 ") + name + "：" + (msg or "无应答"))
                    self._set_log("\n".join(lines))
                self._wait_all(pending, gen, lines)
            finally:

                def done() -> None:
                    if gen == self._gen:
                        self._busy = False

                self.root.after(0, done)

        threading.Thread(target=work, name="nav-go", daemon=True).start()

    def _wait_all(self, pending: list[dict], gen: int, lines: list[str]) -> None:
        """各窗口已经自己在走。这里只一起看结果，不再等前一个走完才发下一个。"""
        if not pending:
            return
        deadline = time.time() + 20 * 60
        last = {job["iid"]: "" for job in pending}
        while pending and time.time() < deadline:
            if gen != self._gen:
                return
            still = []
            changed = False
            for job in pending:
                st = ipc.read_state(job["iid"]) or {}
                try:
                    unix = int(st.get("ctrl_unix") or 0)
                except (TypeError, ValueError):
                    unix = 0
                cmsg = str(st.get("ctrl_msg") or "").strip()
                newer = unix > job["before_unix"] or (
                    unix == job["before_unix"] and cmsg != job["before_msg"]
                )
                idx = job["line"]
                if newer and cmsg.startswith("进行中") and cmsg != last.get(job["iid"]):
                    last[job["iid"]] = cmsg
                    if 0 <= idx < len(lines):
                        lines[idx] = "执行中 " + job["name"] + "：" + cmsg
                        changed = True
                    still.append(job)
                elif newer and cmsg and not cmsg.startswith("进行中"):
                    if 0 <= idx < len(lines):
                        lines[idx] = ("成功 " if st.get("ctrl_ok") else "失败 ") + job["name"] + "：" + cmsg
                        changed = True
                else:
                    still.append(job)
            pending = still
            if changed:
                self._set_log("\n".join(lines))
            if pending:
                time.sleep(1.0)
        if gen != self._gen:
            return
        timed_out = False
        for job in pending:
            idx = job["line"]
            if 0 <= idx < len(lines):
                lines[idx] = "失败 " + job["name"] + "：导航超时"
                timed_out = True
        if timed_out:
            self._set_log("\n".join(lines))

    def _set_log(self, text: str) -> None:
        def paint() -> None:
            try:
                if not self.log.winfo_exists():
                    return
            except tk.TclError:
                return
            self.log.config(state=tk.NORMAL)
            self.log.delete("1.0", tk.END)
            self.log.insert(tk.END, text)
            self.log.config(state=tk.DISABLED)
            self.log.see(tk.END)

        self.root.after(0, paint)
