#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""中控取卡：选一台窗口，队长读超银并按种族、普银金、套数出方案，再执行。"""
from __future__ import annotations

import threading
import time
import tkinter as tk
from tkinter import messagebox, ttk

from . import ipc
from .escort_tab import list_red_targets

_RACES = ("人形", "龙系", "不死", "飞行", "昆虫", "植物", "野兽", "特殊", "金属")
_TIERS = ("普卡", "银卡", "金卡")


class CardTakeTab:
    def __init__(self, parent: ttk.Frame, root: tk.Misc, monitor) -> None:
        self.root = root
        self.monitor = monitor
        self._windows: list[tuple[str, str]] = []
        self._busy = False
        self._plan_ok = False
        self._plan_key = ""
        self._plan_text = ""
        self._gen = 0
        self._alive_flag = True
        root.bind("<Destroy>", self._on_root_destroy, add="+")

        hint = ttk.Label(
            parent,
            text="选一台已监控的窗口。队长打开超银，按种族、普银金和套数出方案。四张字母和队长非绑定金币都够，才能执行。每次兑换间隔 0.5 秒。",
            foreground="#666",
            wraplength=860,
        )
        hint.pack(anchor=tk.W, pady=(0, 6))

        src = ttk.Frame(parent)
        src.pack(fill=tk.X, pady=(0, 6))
        ttk.Label(src, text="账号").pack(side=tk.LEFT)
        self.source = ttk.Combobox(src, state="readonly", width=36)
        self.source.pack(side=tk.LEFT, padx=(6, 8))
        self.source.bind("<<ComboboxSelected>>", lambda _e: self._invalidate())
        ttk.Button(src, text="刷新窗口", command=self.refresh_windows).pack(side=tk.LEFT)

        opt = ttk.Frame(parent)
        opt.pack(fill=tk.X, pady=(0, 6))
        ttk.Label(opt, text="种族").pack(side=tk.LEFT)
        self.race = ttk.Combobox(opt, state="readonly", width=8, values=_RACES)
        self.race.current(0)
        self.race.pack(side=tk.LEFT, padx=(6, 12))
        self.race.bind("<<ComboboxSelected>>", lambda _e: self._invalidate())
        ttk.Label(opt, text="等级").pack(side=tk.LEFT)
        self.tier = ttk.Combobox(opt, state="readonly", width=8, values=_TIERS)
        self.tier.current(0)
        self.tier.pack(side=tk.LEFT, padx=(6, 12))
        self.tier.bind("<<ComboboxSelected>>", lambda _e: self._invalidate())
        ttk.Label(opt, text="套数").pack(side=tk.LEFT)
        self.sets_var = tk.StringVar(value="1")
        self.sets_var.trace_add("write", lambda *_a: self._invalidate())
        ttk.Entry(opt, textvariable=self.sets_var, width=6).pack(side=tk.LEFT, padx=(6, 0))

        btns = ttk.Frame(parent)
        btns.pack(fill=tk.X, pady=(0, 6))
        self.plan_btn = ttk.Button(btns, text="取目标方案", command=self.fetch_plan)
        self.plan_btn.pack(side=tk.LEFT)
        self.run_btn = ttk.Button(btns, text="执行", command=self.run_plan)
        self.run_btn.pack(side=tk.LEFT, padx=(6, 0))

        ttk.Label(parent, text="方案").pack(anchor=tk.W)
        self.log = tk.Text(parent, height=16, wrap=tk.WORD, state=tk.DISABLED, font=("Microsoft YaHei UI", 10))
        self.log.pack(fill=tk.BOTH, expand=True, pady=(4, 0))
        self._set_log("选账号、种族、普银金和套数，再取目标方案。")
        self._sync_buttons()
        self.refresh_windows()

    def _on_root_destroy(self, event) -> None:
        if event.widget is self.root:
            self._alive_flag = False
            self._gen += 1

    def _alive(self) -> bool:
        return self._alive_flag

    def _choice(self, box: ttk.Combobox, options: tuple[str, ...]) -> int:
        try:
            index = int(box.current())
        except (tk.TclError, ValueError):
            index = 0
        if index < 0 or index >= len(options):
            return 0
        return index

    def _sets(self) -> int | None:
        try:
            count = int((self.sets_var.get() or "").strip())
        except ValueError:
            return None
        if count < 1 or count > 999:
            return None
        return count

    def _key(self) -> str:
        iid, _name = self._selected_window(False)
        sets = self._sets()
        return "|".join(
            (
                iid,
                str(self._choice(self.race, _RACES)),
                str(self._choice(self.tier, _TIERS)),
                "" if sets is None else str(sets),
            )
        )

    def _invalidate(self) -> None:
        if self._plan_key != self._key():
            self._plan_ok = False
        self._sync_buttons()

    def _set_log(self, text: str) -> None:
        if not self._alive():
            return

        def paint() -> None:
            if not self._alive():
                return
            self.log.configure(state=tk.NORMAL)
            self.log.delete("1.0", tk.END)
            self.log.insert("1.0", text)
            self.log.configure(state=tk.DISABLED)

        try:
            self.root.after(0, paint)
        except tk.TclError:
            pass

    def _sync_buttons(self) -> None:
        plan_state = tk.DISABLED if self._busy else tk.NORMAL
        run_state = tk.NORMAL if self._plan_ok and not self._busy else tk.DISABLED
        try:
            self.plan_btn.configure(state=plan_state)
            self.run_btn.configure(state=run_state)
        except tk.TclError:
            pass

    def refresh_windows(self) -> None:
        rows = list_red_targets(self.monitor)
        self._windows = [(iid, name) for iid, name, _pid in rows]
        labels = [name + "  " + iid[:8] for iid, name in self._windows]
        current = self.source.get()
        self.source.configure(values=labels)
        if labels:
            if current in labels:
                self.source.set(current)
            else:
                self.source.current(0)
        else:
            self.source.set("")
        self._invalidate()

    def _selected_window(self, refresh: bool = True) -> tuple[str, str]:
        if refresh:
            rows = list_red_targets(self.monitor)
            self._windows = [(iid, name) for iid, name, _pid in rows]
        try:
            index = int(self.source.current())
        except (tk.TclError, ValueError):
            index = -1
        if index < 0 or index >= len(self._windows):
            return "", ""
        return self._windows[index]

    def fetch_plan(self) -> None:
        iid, name = self._selected_window()
        if not iid:
            messagebox.showwarning("没有窗口", "先选一台已开启监控、且已进游戏的窗口。", parent=self.root)
            return
        sets = self._sets()
        if sets is None:
            messagebox.showwarning("套数", "套数请填 1 到 999。", parent=self.root)
            return
        if self._busy:
            return
        self._busy = True
        self._plan_ok = False
        self._sync_buttons()
        race = self._choice(self.race, _RACES)
        tier = self._choice(self.tier, _TIERS)
        expect_key = "|".join((iid, str(race), str(tier), str(sets)))
        title = _RACES[race] + _TIERS[tier] + " " + str(sets) + "套"
        self._set_log("正在打开 " + name + " 的超银，分析 " + title + " …")
        self._gen += 1
        gen = self._gen

        def work() -> None:
            req = ipc.send_command(
                iid,
                "card_take_plan",
                race=str(race),
                tier=str(tier),
                sets=str(sets),
            )
            ok, ack = ipc.wait_ack(iid, req, timeout=8)
            msg = str((ack or {}).get("msg") or "")
            if not ok or not msg.startswith("已请求"):
                self._finish(gen, False, "", "失败 " + name + "：" + (msg or "无应答"))
                return
            last = ""
            for _ in range(60):
                if gen != self._gen:
                    return
                time.sleep(0.4)
                read = ipc.send_command(iid, "card_take_read")
                ok, ack = ipc.wait_ack(iid, read, timeout=8)
                last = str((ack or {}).get("msg") or "")
                if last.startswith("已分析") or last.startswith("不够") or last.startswith("失败"):
                    break
                if last and not last.startswith("等待"):
                    break
            else:
                self._finish(gen, False, "", "失败 " + name + "：超银分析超时")
                return
            if last.startswith("已分析"):
                self._finish(gen, "可以执行" in last, last, last, expect_key)
                return
            self._finish(gen, False, last, last or ("失败 " + name), expect_key)

        threading.Thread(target=work, name="card-take-plan", daemon=True).start()

    def run_plan(self) -> None:
        if not self._plan_ok:
            messagebox.showwarning("没有方案", "先取目标方案。凑不齐时不能执行。", parent=self.root)
            return
        if self._plan_key != self._key():
            self._plan_ok = False
            self._sync_buttons()
            messagebox.showwarning("方案变了", "种族、等级、套数或账号变了，请重新取方案。", parent=self.root)
            return
        iid = self._plan_key.split("|", 1)[0]
        name = next((wname for wid, wname in self._windows if wid == iid), "")
        if not iid or not name:
            messagebox.showwarning("没有窗口", "先选一台已开启监控、且已进游戏的窗口。", parent=self.root)
            return
        if self._busy:
            return
        self._busy = True
        self._sync_buttons()
        self._gen += 1
        gen = self._gen
        self._set_log("正在执行 " + name + " …\n\n" + self._plan_text)

        def work() -> None:
            req = ipc.send_command(iid, "card_take_run")
            ok, ack = ipc.wait_ack(iid, req, timeout=8)
            msg = str((ack or {}).get("msg") or "")
            if not ok or not msg.startswith("已开始"):
                self._finish(gen, False, self._plan_text, "失败 " + name + "：" + (msg or "无应答"))
                return
            last = ""
            deadline = time.time() + 1200
            while time.time() < deadline:
                if gen != self._gen:
                    return
                time.sleep(0.4)
                read = ipc.send_command(iid, "card_take_read")
                ok, ack = ipc.wait_ack(iid, read, timeout=8)
                last = str((ack or {}).get("msg") or "")
                if last.startswith("已完成") or last.startswith("失败"):
                    self._finish(gen, False, "", last)
                    return
                if last.startswith("执行中"):
                    parts = last.split("\t")
                    done = parts[1] if len(parts) > 1 else "0"
                    total = parts[2] if len(parts) > 2 else "0"
                    note = parts[3] if len(parts) > 3 else ""
                    self._set_log("执行中 " + done + "/" + total + "  " + note + "\n\n" + self._plan_text)
                    continue
                if last.startswith("等待"):
                    self._set_log("正在核对超银…\n\n" + self._plan_text)
                    continue
                if last:
                    self._finish(gen, False, "", last)
                    return
            self._finish(gen, False, "", "失败 " + name + "：执行超时\n" + (last or ""))

        threading.Thread(target=work, name="card-take-run", daemon=True).start()

    def _finish(self, gen: int, plan_ok: bool, plan_text: str, show: str, expect_key: str = "") -> None:
        def paint() -> None:
            if gen != self._gen or not self._alive():
                return
            self._busy = False
            ok = bool(plan_ok)
            if ok and expect_key and self._key() != expect_key:
                ok = False
                show_text = show + "\n\n选项已变，请重新取方案。"
            else:
                show_text = show
            self._plan_text = plan_text or show_text
            self._plan_ok = ok
            self._plan_key = expect_key if ok else ""
            self._set_log(show_text)
            self._sync_buttons()

        try:
            self.root.after(0, paint)
        except tk.TclError:
            pass
