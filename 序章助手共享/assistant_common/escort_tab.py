#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""中控护航切页：从一台红色监控窗口的主号读任务，再按间隔发给所有红色窗口。"""
from __future__ import annotations

import json
import threading
import time
import tkinter as tk
from tkinter import messagebox, ttk

from . import ipc

_HEARTBEAT_MAX_AGE = 12.0


def _read_state(iid: str) -> dict | None:
    """只读已有 state.json，不创建实例目录。"""
    path = ipc.DATA_DIR / "instances" / iid / "state.json"
    if not path.is_file():
        return None
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
    except (json.JSONDecodeError, OSError, UnicodeError):
        return None
    return data if isinstance(data, dict) else None


def _read_pid(iid: str) -> int:
    path = ipc.DATA_DIR / "instances" / iid / "pid.txt"
    if not path.is_file():
        return 0
    try:
        return int(path.read_text(encoding="utf-8").strip())
    except (ValueError, OSError, UnicodeError):
        return 0


def _captain_name(st: dict) -> str:
    name = str(st.get("name") or "").strip()
    if name:
        return name
    lines = str(st.get("overview") or "").splitlines()
    for i, line in enumerate(lines):
        if line.strip() == "【队长】" and i + 1 < len(lines) and lines[i + 1].startswith("名称:"):
            return lines[i + 1].split(":", 1)[-1].strip()
    return ""


def _collect_red_rows(monitor) -> list[tuple[str, str, int, dict]]:
    """只读红色监控里的窗口，不扫描历史实例目录。"""
    watch = sorted(getattr(monitor, "_watch", set()) or set())
    money = set(getattr(monitor, "_money_ids", set()) or set())
    now = time.time()
    rows: list[tuple[str, str, int, dict]] = []
    for iid in watch:
        if not iid or iid in money:
            continue
        st = _read_state(iid)
        if not st or st.get("phase") != "in_game":
            continue
        try:
            ts = float(st.get("heartbeat_ts") or 0)
        except (TypeError, ValueError):
            ts = 0
        if ts <= 0 or now - ts > _HEARTBEAT_MAX_AGE:
            continue
        rows.append((iid, _captain_name(st) or iid, _read_pid(iid), st))
    return rows


def list_red_targets(monitor) -> list[tuple[str, str, int]]:
    """红色监控、已进游戏、不是打钱黄窗：(instance_id, 主号名, pid)。"""
    return [(iid, name, pid) for iid, name, pid, _st in _collect_red_rows(monitor)]


def _parse_tasks(msg: str) -> list[dict] | None:
    lines = (msg or "").splitlines()
    if not lines or not lines[0].startswith("已列出"):
        return None
    tasks: list[dict] = []
    for line in lines[1:]:
        parts = line.split("\t")
        if len(parts) < 3:
            continue
        try:
            task_id = int(parts[0])
        except ValueError:
            continue
        if task_id <= 0:
            continue
        tasks.append({"id": task_id, "status": parts[1], "title": parts[2]})
    return tasks


def _live_status(st: dict) -> tuple[str, str, str]:
    on = bool(st.get("escort_on"))
    hold = bool(st.get("escort_hold"))
    title = str(st.get("escort_task_title") or "").strip()
    try:
        task_id = int(st.get("escort_task_id") or -1)
    except (TypeError, ValueError):
        task_id = -1
    try:
        index = int(st.get("escort_q_index") or -1)
    except (TypeError, ValueError):
        index = -1
    try:
        count = int(st.get("escort_q_count") or 0)
    except (TypeError, ValueError):
        count = 0
    reason = str(st.get("escort_reason") or "").strip()
    task = f"#{task_id} {title}".strip() if task_id > 0 else ""
    progress = f"{index + 1}/{count}" if count > 0 and index >= 0 else ""
    if not on:
        return "未护航", "", ""
    if hold:
        if reason:
            progress = (progress + " " + reason).strip()
        return "暂停", task, progress
    return "护航中", task, progress


class EscortTab:
    def __init__(
        self,
        parent: ttk.Frame,
        root: tk.Misc,
        monitor,
        delay_base_var: tk.StringVar,
        delay_float_var: tk.StringVar,
        gap_fn,
    ) -> None:
        self.parent = parent
        self.root = root
        self.monitor = monitor
        self.gap_fn = gap_fn
        self._windows: list[tuple[str, str, int]] = []
        self._tasks: list[dict] = []
        self._last_result: dict[str, str] = {}
        self._busy = False
        self._active = False
        self._reading = False
        self._after_id: str | None = None
        self._gen = 0

        ttk.Label(
            parent,
            text="先选一台红色监控窗口，读取它主号的任务。开始和停止都按下面的间隔，逐个发给红色监控窗口。打钱黄窗不参与。某个窗口做不了，只记在它自己那一行。",
            foreground="#666",
            wraplength=920,
        ).pack(anchor=tk.W, pady=(0, 8))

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

        src = ttk.Frame(parent)
        src.pack(fill=tk.X, pady=(0, 6))
        ttk.Label(src, text="主窗口").pack(side=tk.LEFT)
        self.source = ttk.Combobox(src, state="readonly", width=36)
        self.source.pack(side=tk.LEFT, padx=(6, 8))
        ttk.Button(src, text="刷新窗口", command=self.refresh_windows).pack(side=tk.LEFT)
        ttk.Button(src, text="获取任务列表", command=self.fetch_tasks).pack(side=tk.LEFT, padx=(6, 0))

        body = ttk.Panedwindow(parent, orient=tk.HORIZONTAL)
        body.pack(fill=tk.BOTH, expand=True)
        left = ttk.Frame(body, padding=(0, 0, 8, 0))
        right = ttk.Frame(body, padding=(8, 0, 0, 0))
        body.add(left, weight=1)
        body.add(right, weight=2)

        ttk.Label(left, text="任务（可多选）").pack(anchor=tk.W)
        list_wrap = ttk.Frame(left)
        list_wrap.pack(fill=tk.BOTH, expand=True, pady=(4, 0))
        self.task_list = tk.Listbox(
            list_wrap,
            selectmode=tk.EXTENDED,
            exportselection=False,
            activestyle="dotbox",
            font=("Microsoft YaHei UI", 10),
        )
        task_scroll = ttk.Scrollbar(list_wrap, orient=tk.VERTICAL, command=self.task_list.yview)
        self.task_list.configure(yscrollcommand=task_scroll.set)
        self.task_list.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        task_scroll.pack(side=tk.RIGHT, fill=tk.Y)

        task_btns = ttk.Frame(left)
        task_btns.pack(fill=tk.X, pady=(6, 0))
        ttk.Button(task_btns, text="全选", command=self._select_all_tasks).pack(side=tk.LEFT)
        self.start_btn = ttk.Button(task_btns, text="开始护航", command=self.start_all)
        self.start_btn.pack(side=tk.LEFT, padx=(6, 0))
        self.stop_btn = ttk.Button(task_btns, text="一键停止", command=self.stop_all)
        self.stop_btn.pack(side=tk.LEFT, padx=(6, 0))

        ttk.Label(right, text="各窗口").pack(anchor=tk.W)
        cols = ("name", "state", "task", "progress", "result")
        self.tree = ttk.Treeview(right, columns=cols, show="headings", height=8)
        self.tree.heading("name", text="窗口")
        self.tree.heading("state", text="状态")
        self.tree.heading("task", text="当前任务")
        self.tree.heading("progress", text="进度")
        self.tree.heading("result", text="最近结果")
        self.tree.column("name", width=120, anchor=tk.W)
        self.tree.column("state", width=70, anchor=tk.W)
        self.tree.column("task", width=180, anchor=tk.W)
        self.tree.column("progress", width=120, anchor=tk.W)
        self.tree.column("result", width=220, anchor=tk.W)
        tree_scroll = ttk.Scrollbar(right, orient=tk.VERTICAL, command=self.tree.yview)
        self.tree.configure(yscrollcommand=tree_scroll.set)
        self.tree.pack(side=tk.LEFT, fill=tk.BOTH, expand=True, pady=(4, 0))
        tree_scroll.pack(side=tk.RIGHT, fill=tk.Y, pady=(4, 0))

        ttk.Label(parent, text="下发日志").pack(anchor=tk.W, pady=(8, 0))
        self.log = tk.Text(parent, height=5, wrap=tk.WORD, state=tk.DISABLED)
        self.log.pack(fill=tk.X, pady=(4, 0))
        self._set_log("尚未下发。")

    def set_active(self, active: bool) -> None:
        self._active = bool(active)
        self._cancel_poll()
        if self._active and self._alive():
            # 先让切页画完，再在后台读监控窗口。
            self._after_id = self.root.after(16, self._poll)

    def refresh_windows(self) -> None:
        if self._reading:
            return
        self._cancel_poll()
        self._poll()

    def fetch_tasks(self) -> None:
        iid, name = self._selected_window()
        if not iid:
            messagebox.showwarning("没有窗口", "先选一台已开启监控、且已进游戏的窗口。", parent=self.root)
            return
        if self._busy:
            return
        self._busy = True
        self._set_buttons()
        self._set_log("正在读取 " + name + " 的任务…")

        def work() -> None:
            req = ipc.send_command(iid, "escort_list")
            ok, ack = ipc.wait_ack(iid, req, timeout=8)
            msg = str((ack or {}).get("msg") or "")
            tasks = _parse_tasks(msg) if ok else None

            def paint() -> None:
                self._busy = False
                self._set_buttons()
                if not self._alive():
                    return
                if tasks is None:
                    self._set_log("失败 " + name + "：" + (msg or "无应答"))
                    return
                self._tasks = tasks
                self.task_list.delete(0, tk.END)
                for task in tasks:
                    self.task_list.insert(
                        tk.END,
                        "#" + str(task["id"]) + "  " + task["status"] + "  " + task["title"],
                    )
                self._set_log(name + " 主号任务 " + str(len(tasks)) + " 条。勾选后点开始护航。")

            self.root.after(0, paint)

        threading.Thread(target=work, name="escort-list", daemon=True).start()

    def start_all(self) -> None:
        ids = self._selected_task_ids()
        if not ids:
            messagebox.showwarning("没有任务", "先获取任务列表，再选要护航的任务。", parent=self.root)
            return
        targets = list_red_targets(self.monitor)
        if not targets:
            messagebox.showwarning("没有窗口", "没有已开启监控、且已进游戏的窗口。打钱窗口不参与。", parent=self.root)
            return
        id_text = ",".join(str(n) for n in ids)
        self._dispatch("开始护航", "escort_start", {"ids": id_text}, "已启动", targets)

    def stop_all(self) -> None:
        targets = list_red_targets(self.monitor)
        if not targets:
            messagebox.showwarning("没有窗口", "没有已开启监控、且已进游戏的窗口。打钱窗口不参与。", parent=self.root)
            return
        if not messagebox.askyesno(
            "一键停止",
            "按间隔停止 " + str(len(targets)) + " 个红色监控窗口的护航。继续？",
            parent=self.root,
        ):
            return
        self._dispatch("一键停止", "escort_stop", {}, "已停止", targets)

    def _dispatch(
        self,
        title: str,
        cmd: str,
        params: dict,
        ok_prefix: str,
        targets: list[tuple[str, str, int]],
    ) -> None:
        if self._busy:
            return
        self._busy = True
        self._set_buttons()
        self._gen += 1
        gen = self._gen
        lines = ["正在" + title + "，共 " + str(len(targets)) + " 个窗口…"]
        self._set_log("\n".join(lines))

        def work() -> None:
            for i, (iid, name, _pid) in enumerate(targets):
                if gen != self._gen:
                    return
                if i > 0:
                    gap = float(self.gap_fn())
                    lines.append("间隔 " + f"{gap:.1f}" + " 秒后再发 " + name + "…")
                    self._set_log("\n".join(lines))
                    time.sleep(gap)
                    if lines and lines[-1].startswith("间隔 "):
                        lines.pop()
                req = ipc.send_command(iid, cmd, **params)
                ok, ack = ipc.wait_ack(iid, req, timeout=8)
                msg = str((ack or {}).get("msg") or "")
                if not msg:
                    msg = "无应答" if not ok else ok_prefix
                good = ok and msg.startswith(ok_prefix)
                mark = "成功 " if good else "失败 "
                lines.append(mark + name + "：" + msg)
                self._last_result[iid] = msg
                self._set_log("\n".join(lines))
                self.root.after(0, self._request_status)

            def done() -> None:
                if gen != self._gen:
                    return
                self._busy = False
                self._set_buttons()
                self._request_status()

            self.root.after(0, done)

        threading.Thread(target=work, name="escort-" + cmd, daemon=True).start()

    def _request_status(self) -> None:
        if self._reading or not self._alive():
            return
        self._cancel_poll()
        self._poll()

    def _poll(self) -> None:
        self._after_id = None
        if not self._alive() or self._reading:
            return
        self._reading = True

        def work() -> None:
            try:
                rows = _collect_red_rows(self.monitor)
            except Exception:
                rows = []

            def paint() -> None:
                self._reading = False
                if not self._alive():
                    return
                self._apply_rows(rows)
                if self._active:
                    self._after_id = self.root.after(2000, self._poll)

            try:
                self.root.after(0, paint)
            except tk.TclError:
                self._reading = False

        threading.Thread(target=work, name="escort-poll", daemon=True).start()

    def _apply_rows(self, rows: list[tuple[str, str, int, dict]]) -> None:
        self._apply_windows([(iid, name, pid) for iid, name, pid, _st in rows])
        want = [iid for iid, _name, _pid, _st in rows]
        have = list(self.tree.get_children())
        if have != want:
            try:
                prev = set(self.tree.selection())
            except tk.TclError:
                prev = set()
            if have:
                self.tree.delete(*have)
            for iid, name, pid, st in rows:
                self.tree.insert("", tk.END, iid=iid, values=self._row_values(iid, name, pid, st))
            still = [iid for iid in prev if self.tree.exists(iid)]
            if still:
                self.tree.selection_set(still)
            return
        for iid, name, pid, st in rows:
            values = self._row_values(iid, name, pid, st)
            old = self.tree.item(iid, "values")
            if tuple(str(item) for item in old) != values:
                self.tree.item(iid, values=values)

    def _row_values(self, iid: str, name: str, pid: int, st: dict) -> tuple[str, str, str, str, str]:
        state, task, progress = _live_status(st)
        return (self._label(iid, name, pid), state, task, progress, self._last_result.get(iid, ""))

    def _apply_windows(self, windows: list[tuple[str, str, int]]) -> None:
        if windows == self._windows:
            return
        labels = [self._label(iid, name, pid) for iid, name, pid in windows]
        prev = self._selected_iid()
        self._windows = windows
        self.source.configure(values=labels)
        keep = -1
        for i, (iid, _name, _pid) in enumerate(windows):
            if iid == prev:
                keep = i
                break
        if keep >= 0:
            self.source.current(keep)
        elif labels:
            self.source.current(0)
        else:
            self.source.set("")

    def _select_all_tasks(self) -> None:
        self.task_list.selection_set(0, tk.END)

    def _selected_task_ids(self) -> list[int]:
        ids: list[int] = []
        for index in self.task_list.curselection():
            if 0 <= int(index) < len(self._tasks):
                ids.append(int(self._tasks[int(index)]["id"]))
        return ids

    def _selected_iid(self) -> str:
        try:
            index = int(self.source.current())
        except (TypeError, ValueError, tk.TclError):
            return ""
        if index < 0 or index >= len(self._windows):
            return ""
        return self._windows[index][0]

    def _selected_window(self) -> tuple[str, str]:
        try:
            index = int(self.source.current())
        except (TypeError, ValueError, tk.TclError):
            return "", ""
        if index < 0 or index >= len(self._windows):
            return "", ""
        iid, name, _pid = self._windows[index]
        return iid, name

    @staticmethod
    def _label(iid: str, name: str, pid: int) -> str:
        shown = name or iid
        if pid > 0:
            return shown + "（" + str(pid) + "）"
        return shown

    def _set_buttons(self) -> None:
        state = tk.DISABLED if self._busy else tk.NORMAL

        def paint() -> None:
            if not self._alive():
                return
            self.start_btn.configure(state=state)
            self.stop_btn.configure(state=state)

        self.root.after(0, paint)

    def _set_log(self, text: str) -> None:
        def paint() -> None:
            if not self._alive():
                return
            self.log.config(state=tk.NORMAL)
            self.log.delete("1.0", tk.END)
            self.log.insert(tk.END, text)
            self.log.config(state=tk.DISABLED)
            self.log.see(tk.END)

        self.root.after(0, paint)

    def _cancel_poll(self) -> None:
        if self._after_id:
            try:
                self.root.after_cancel(self._after_id)
            except tk.TclError:
                pass
            self._after_id = None

    def _alive(self) -> bool:
        try:
            return bool(self.parent.winfo_exists())
        except tk.TclError:
            return False
