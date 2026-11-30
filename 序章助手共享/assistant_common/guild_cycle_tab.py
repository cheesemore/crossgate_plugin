#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""中控加签退公会。一个账号最多 5 人：全部加入，每人签到 3 次，按勾选领进度奖励，再一起退出。"""
from __future__ import annotations

import threading
import time
import tkinter as tk
from tkinter import messagebox, ttk

from . import ipc
from .config import load_settings, save_settings


class GuildCycleTab:
    def __init__(self, parent: ttk.Frame, root: tk.Misc, watch_ids_fn) -> None:
        self.parent = parent
        self.root = root
        self.watch_ids_fn = watch_ids_fn
        self._labels: dict[str, str] = {}
        self._entries: list[dict] = []
        self._busy = False
        self._stop = False
        self._gen = 0
        self._inflight: tuple[str, str, dict] | None = None
        cfg = load_settings()

        ttk.Label(
            parent,
            text=(
                "按列表顺序，一个账号做完再下一个。"
                "每个账号最多 5 个角色：先全部加入公会，再每人签到 3 次。"
                "勾了「领进度奖励」就在签完后领 4 档，领不到也继续。然后一起退出。"
                "某一步失败就标红，这一号剩下的步骤不做，继续下一个。"
                "蓝=排队，黄=正在跑，白=完成，红=失败。"
            ),
            foreground="#666",
            wraplength=920,
        ).pack(anchor=tk.W, pady=(4, 8))

        frm = ttk.LabelFrame(parent, text="加签退公会", padding=10)
        frm.pack(fill=tk.BOTH, expand=False)
        opt = ttk.Frame(frm)
        opt.pack(fill=tk.X, pady=(0, 8))
        ttk.Label(opt, text="公会ID").pack(side=tk.LEFT)
        self.id_var = tk.StringVar(value=str(cfg.get("central_guild_id") or ""))
        ttk.Entry(opt, textvariable=self.id_var, width=16).pack(side=tk.LEFT, padx=(6, 16))
        _claim_raw = cfg.get("central_guild_claim_award", False)
        if isinstance(_claim_raw, str):
            _claim_on = _claim_raw.strip().lower() in ("1", "true", "yes")
        else:
            _claim_on = bool(_claim_raw)
        self.claim_var = tk.BooleanVar(value=_claim_on)
        ttk.Checkbutton(opt, text="领进度奖励", variable=self.claim_var).pack(side=tk.LEFT)

        mid = ttk.Frame(frm)
        mid.pack(fill=tk.BOTH, expand=True)
        left = ttk.Frame(mid)
        left.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        ttk.Label(left, text="账号（按顺序，一个做完再下一个）").pack(anchor=tk.W)
        wrap = ttk.Frame(left)
        wrap.pack(fill=tk.BOTH, expand=True, pady=(4, 0))
        self.listbox = tk.Listbox(
            wrap,
            height=8,
            exportselection=False,
            activestyle="dotbox",
            font=("Microsoft YaHei UI", 10),
            selectmode=tk.EXTENDED,
        )
        sb = ttk.Scrollbar(wrap, orient=tk.VERTICAL, command=self.listbox.yview)
        self.listbox.configure(yscrollcommand=sb.set)
        self.listbox.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        sb.pack(side=tk.RIGHT, fill=tk.Y)

        add_row = ttk.Frame(left)
        add_row.pack(fill=tk.X, pady=(6, 0))
        self.add_var = tk.StringVar()
        self.add_cb = ttk.Combobox(add_row, textvariable=self.add_var, width=42, state="readonly")
        self.add_cb.pack(side=tk.LEFT, fill=tk.X, expand=True)
        ttk.Button(add_row, text="加入", command=self._add_one, width=6).pack(side=tk.LEFT, padx=(6, 0))
        ttk.Button(add_row, text="一键加入监控", command=self._add_watched, width=12).pack(
            side=tk.LEFT, padx=(4, 0)
        )
        ttk.Button(add_row, text="移除", command=self._remove, width=6).pack(side=tk.LEFT, padx=(4, 0))

        right = ttk.Frame(mid, padding=(16, 0, 0, 0))
        right.pack(side=tk.LEFT, fill=tk.Y)
        ttk.Button(right, text="刷新窗口", command=self.refresh_windows, width=12).pack(anchor=tk.W)
        btn_row = ttk.Frame(right)
        btn_row.pack(anchor=tk.W, pady=(12, 0))
        ttk.Button(btn_row, text="开始", command=self.start, width=12).pack(side=tk.LEFT)
        ttk.Button(btn_row, text="停止", command=self.stop, width=8).pack(side=tk.LEFT, padx=(8, 0))

        self.log = tk.Text(parent, height=14, wrap=tk.WORD, font=("Microsoft YaHei UI", 9))
        self.log.pack(fill=tk.BOTH, expand=True, pady=(8, 0))
        self._say("尚未开始。")

    def set_active(self, active: bool) -> None:
        if active:
            self.refresh_windows()

    def refresh_windows(self) -> None:
        labels: list[str] = []
        mapping: dict[str, str] = {}
        try:
            snaps = ipc.list_instance_snapshots()
        except Exception:
            snaps = []
        for snap in snaps:
            iid = str(snap.get("instance_id") or "")
            if not iid or not snap.get("alive"):
                continue
            st = snap.get("state") or {}
            if not isinstance(st, dict):
                st = {}
            name = str(st.get("name") or "").strip() or iid
            floor = st.get("floor") or 0
            x = st.get("x") or 0
            y = st.get("y") or 0
            lab = f"{name}  [{iid}]  {floor}({x},{y})"
            labels.append(lab)
            mapping[lab] = iid
        self._labels = mapping
        self.add_cb["values"] = labels
        if self.add_var.get() not in mapping:
            self.add_var.set(labels[0] if labels else "")

    def _say(self, text: str) -> None:
        def paint() -> None:
            self.log.delete("1.0", tk.END)
            self.log.insert(tk.END, text or "")
            self.log.see(tk.END)

        self.root.after(0, paint)

    def _paint(self, index: int, status: str) -> None:
        colors = {
            "wait": "#5DADE2",
            "run": "#F4D03F",
            "done": "#FFFFFF",
            "fail": "#F5B7B1",
            "idle": "#FFFFFF",
        }
        bg = colors.get(status, "#FFFFFF")
        fg = "#0B3040" if status == "wait" else "#1A1A1A"

        def apply() -> None:
            try:
                self.listbox.itemconfigure(index, bg=bg, fg=fg)
            except tk.TclError:
                pass

        self.root.after(0, apply)

    def _add_one(self) -> None:
        lab = (self.add_var.get() or "").strip()
        iid = self._labels.get(lab, "")
        if not iid:
            messagebox.showwarning("加签退公会", "请先刷新并选择窗口。", parent=self.root)
            return
        if any(e["iid"] == iid for e in self._entries):
            messagebox.showinfo("加签退公会", "这个窗口已经在列表里。", parent=self.root)
            return
        self._entries.append({"iid": iid, "label": lab})
        self.listbox.insert(tk.END, lab)
        self._paint(self.listbox.size() - 1, "idle")

    def _add_watched(self) -> None:
        self.refresh_windows()
        watch = set(self.watch_ids_fn() or set())
        have = {e["iid"] for e in self._entries}
        added = 0
        for lab, iid in list(self._labels.items()):
            if iid not in watch or iid in have:
                continue
            self._entries.append({"iid": iid, "label": lab})
            self.listbox.insert(tk.END, lab)
            self._paint(self.listbox.size() - 1, "idle")
            have.add(iid)
            added += 1
        if added <= 0:
            messagebox.showinfo("加签退公会", "没有可加入的监控窗口。", parent=self.root)

    def _remove(self) -> None:
        if self._busy:
            messagebox.showinfo("加签退公会", "正在跑，先停止再改列表。", parent=self.root)
            return
        sel = list(self.listbox.curselection())
        if not sel:
            return
        for i in reversed(sel):
            if 0 <= i < len(self._entries):
                self._entries.pop(i)
            self.listbox.delete(i)

    def stop(self) -> None:
        self._stop = True
        flight = self._inflight
        if flight is not None:
            iid, cmd, params = flight
            self._halt(iid, cmd, params)
        self._say("已请求停止，当前这一步结束后停。")

    def start(self) -> None:
        if self._busy:
            messagebox.showinfo("加签退公会", "正在跑。再点一次请用停止。", parent=self.root)
            return
        gid = (self.id_var.get() or "").strip()
        self.id_var.set(gid)
        if not gid:
            messagebox.showwarning("加签退公会", "先填公会ID。", parent=self.root)
            return
        if not self._entries:
            messagebox.showwarning("加签退公会", "请先加入账号。", parent=self.root)
            return
        cfg = load_settings()
        cfg["central_guild_id"] = gid
        claim = bool(self.claim_var.get())
        cfg["central_guild_claim_award"] = claim
        try:
            save_settings(cfg)
        except OSError:
            pass
        self._busy = True
        self._stop = False
        self._gen += 1
        gen = self._gen
        entries = list(self._entries)
        for i in range(len(entries)):
            self._paint(i, "wait")
        threading.Thread(
            target=self._run,
            args=(gen, gid, claim, entries),
            daemon=True,
        ).start()

    def _run(
        self,
        gen: int,
        gid: str,
        claim: bool,
        entries: list[dict],
    ) -> None:
        lines = [
            "开始加签退。公会 " + gid + "。"
            + ("签完领进度奖励。" if claim else "不领进度奖励。")
            + "每人签到 3 次，然后一起退出。"
        ]
        self._say("\n".join(lines))
        try:
            for i, ent in enumerate(entries):
                if self._stop or gen != self._gen:
                    lines.append("已停止")
                    break
                self._paint(i, "run")
                name = ent["label"]
                lines.append("开始 " + name)
                self._say("\n".join(lines))
                ok, note = self._one_account(ent["iid"], gid, claim, lines)
                if self._stop or gen != self._gen:
                    lines.append("已停止 " + name + "：" + note)
                    self._say("\n".join(lines))
                    self._paint(i, "fail")
                    break
                lines.append(("完成 " if ok else "失败 ") + name + "：" + note)
                self._say("\n".join(lines))
                self._paint(i, "done" if ok else "fail")
        finally:
            self._inflight = None
            self._busy = False
            if gen == self._gen:
                lines.append("加签退结束")
                self._say("\n".join(lines))

    def _one_account(
        self,
        iid: str,
        gid: str,
        claim: bool,
        lines: list[str],
    ) -> tuple[bool, str]:
        ok, msg = self._once(iid, "guild_join", {"id": gid}, "全部加入", lines)
        if not ok:
            return False, "加入失败：" + msg
        if not self._gap():
            return False, "已停止"
        ok, msg = self._once(iid, "guild_sign", {"claim": claim}, "签到3次", lines)
        if not ok:
            return False, "签到失败：" + msg
        if not self._gap():
            return False, "已停止"
        ok, msg = self._once(iid, "guild_quit", {}, "一起退出", lines)
        if not ok:
            return False, "退出失败：" + msg
        if claim:
            return True, "已加入、签到 3 次、已尝试领奖励、一起退出"
        return True, "已加入、签到 3 次、一起退出"

    def _once(
        self,
        iid: str,
        cmd: str,
        params: dict,
        title: str,
        lines: list[str],
    ) -> tuple[bool, str]:
        if self._stop:
            return False, "已停止"
        lines.append(title)
        self._say("\n".join(lines))
        ok, msg = self._wait_script(iid, cmd, params)
        lines.append(title + "：" + msg)
        self._say("\n".join(lines))
        if self._stop and not ok:
            return False, "已停止"
        return ok, msg

    def _wait_script(self, iid: str, cmd: str, params: dict) -> tuple[bool, str]:
        before = ipc.read_state(iid) or {}
        before_unix = int(before.get("ctrl_unix") or 0)
        before_msg = str(before.get("ctrl_msg") or "")
        self._inflight = (iid, cmd, params)
        if not self._cmd(iid, cmd, params):
            self._inflight = None
            return False, "没有应答"
        timeout = 90.0 if cmd == "guild_sign" else 40.0
        deadline = time.time() + timeout
        while time.time() < deadline:
            if self._stop:
                self._halt(iid, cmd, params)
                self._inflight = None
                return False, "已停止"
            st = ipc.read_state(iid) or {}
            unix = int(st.get("ctrl_unix") or 0)
            msg = str(st.get("ctrl_msg") or "").strip()
            newer = unix > before_unix or (unix == before_unix and msg != before_msg)
            if newer and msg and not msg.startswith("进行中"):
                self._inflight = None
                return self._result_ok(cmd, st, msg), msg
            time.sleep(0.5)
        self._halt(iid, cmd, params)
        self._inflight = None
        return False, "超时"

    def _result_ok(self, cmd: str, st: dict, msg: str) -> bool:
        if not st.get("ctrl_ok"):
            return False
        if "已停止" in msg or "出错" in msg:
            return False
        if cmd == "guild_join":
            return "已申请" in msg
        if cmd == "guild_sign":
            return "已签到" in msg
        if cmd == "guild_quit":
            return "已发退出" in msg
        return False

    def _gap(self) -> bool:
        deadline = time.time() + 1.0
        while time.time() < deadline:
            if self._stop:
                return False
            time.sleep(0.2)
        return not self._stop

    def _halt(self, iid: str, cmd: str, params: dict) -> None:
        st = ipc.read_state(iid) or {}
        if str(st.get("ctrl_msg") or "").startswith("进行中"):
            self._cmd(iid, cmd, params)

    def _cmd(self, iid: str, cmd: str, params: dict | None = None) -> bool:
        req = ipc.send_command(iid, cmd, **(params or {}))
        ok, ack = ipc.wait_ack(iid, req, timeout=12)
        msg = str((ack or {}).get("msg") or "")
        return bool(ok and msg.startswith("已启动"))
