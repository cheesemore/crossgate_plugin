#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""中控偷渡。车头在 32081 备好港湾对话，两轮进队后各跑一趟传送。"""
from __future__ import annotations

import threading
import time
import tkinter as tk
from tkinter import messagebox, ttk

from . import ipc


class StowawayTab:
    def __init__(self, parent: ttk.Frame, root: tk.Misc, watch_ids_fn) -> None:
        self.parent = parent
        self.root = root
        self.watch_ids_fn = watch_ids_fn
        self._labels: dict[str, str] = {}
        self._entries: list[dict] = []
        self._busy = False
        self._stop = False
        self._gen = 0
        self._switch_at = 0.0

        ttk.Label(
            parent,
            text=(
                "车头选一个窗口，必须是当前主控，并且已经在 32081。身上有队伍也会先解散。"
                "偷渡者是其它账号，一键加入会选中所有正在监控的窗口，按列表顺序一个一个跑。"
                "每个偷渡者要先是 5 人队伍。对话只由车头打开，偷渡号不跟 NPC 说话。"
                "每一轮进人之前，车头先跟 (22,14) 的港湾官员把对话打开，不点确定。"
                "然后偷渡号才走到车头坐标，重叠队员，解散自己的队伍。"
                "第 1 到 4 人依次切成主控（每次等 1 秒）后加入。"
                "车头只点这个已开的确定，送到 32085，解散，再跟 (11,19) 的港湾管理官确定，回到 32081 开组。"
                "第 5 人加入前，还是车头再开一次对话。偷渡号只进队。"
                "第 5 人送回去之后先不打开对话，下一个账号开始时才再开。"
                "两轮都送完，5 个人都过去，这个账号就算偷渡完成，不再召唤。"
                "蓝=排队，黄=正在跑，白=完成，红=失败。"
            ),
            foreground="#666",
            wraplength=920,
        ).pack(anchor=tk.W, pady=(4, 8))

        frm = ttk.LabelFrame(parent, text="偷渡", padding=10)
        frm.pack(fill=tk.BOTH, expand=False)
        mid = ttk.Frame(frm)
        mid.pack(fill=tk.BOTH, expand=True)

        left = ttk.Frame(mid)
        left.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        ttk.Label(left, text="偷渡者（按顺序，一个账号跑完再下一个）").pack(anchor=tk.W)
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
        ttk.Button(add_row, text="一键加入", command=self._add_watched, width=8).pack(side=tk.LEFT, padx=(4, 0))
        ttk.Button(add_row, text="移除", command=self._remove, width=6).pack(side=tk.LEFT, padx=(4, 0))

        right = ttk.Frame(mid, padding=(16, 0, 0, 0))
        right.pack(side=tk.LEFT, fill=tk.Y)
        ttk.Label(right, text="车头（单个，当前主控，要在32081）").pack(anchor=tk.W)
        self.driver_var = tk.StringVar()
        self.driver_cb = ttk.Combobox(
            right, textvariable=self.driver_var, width=36, state="readonly"
        )
        self.driver_cb.pack(anchor=tk.W, pady=(4, 8))
        ttk.Button(right, text="刷新窗口", command=self.refresh_windows, width=12).pack(anchor=tk.W)
        btn_row = ttk.Frame(right)
        btn_row.pack(anchor=tk.W, pady=(12, 0))
        ttk.Button(btn_row, text="开始偷渡", command=self.start, width=12).pack(side=tk.LEFT)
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
        self.driver_cb["values"] = labels
        if self.add_var.get() not in mapping:
            self.add_var.set(labels[0] if labels else "")
        if self.driver_var.get() not in mapping:
            self.driver_var.set(labels[0] if labels else "")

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
            messagebox.showwarning("偷渡", "请先刷新并选择窗口。", parent=self.root)
            return
        if iid == self._labels.get((self.driver_var.get() or "").strip(), ""):
            messagebox.showwarning("偷渡", "车头不能放进偷渡者列表。", parent=self.root)
            return
        if any(e["iid"] == iid for e in self._entries):
            messagebox.showinfo("偷渡", "这个窗口已经在列表里。", parent=self.root)
            return
        self._entries.append({"iid": iid, "label": lab})
        self.listbox.insert(tk.END, lab)
        self._paint(self.listbox.size() - 1, "idle")

    def _add_watched(self) -> None:
        self.refresh_windows()
        watch = set(self.watch_ids_fn() or set())
        driver = self._labels.get((self.driver_var.get() or "").strip(), "")
        have = {e["iid"] for e in self._entries}
        added = 0
        for lab, iid in list(self._labels.items()):
            if iid not in watch or iid == driver or iid in have:
                continue
            self._entries.append({"iid": iid, "label": lab})
            self.listbox.insert(tk.END, lab)
            self._paint(self.listbox.size() - 1, "idle")
            have.add(iid)
            added += 1
        if added <= 0:
            messagebox.showinfo("偷渡", "没有可加入的监控窗口。", parent=self.root)

    def _remove(self) -> None:
        sel = list(self.listbox.curselection())
        if not sel:
            return
        for i in reversed(sel):
            if 0 <= i < len(self._entries):
                self._entries.pop(i)
            self.listbox.delete(i)

    def stop(self) -> None:
        self._stop = True
        self._say("已请求停止，当前这一步结束后停。")

    def start(self) -> None:
        if self._busy:
            messagebox.showinfo("偷渡", "正在跑。再点一次请用停止。", parent=self.root)
            return
        driver = self._labels.get((self.driver_var.get() or "").strip(), "")
        if not driver:
            messagebox.showwarning("偷渡", "请先选择车头。", parent=self.root)
            return
        if not self._entries:
            messagebox.showwarning("偷渡", "请先加入偷渡者。", parent=self.root)
            return
        if any(e["iid"] == driver for e in self._entries):
            messagebox.showwarning("偷渡", "车头不能同时是偷渡者。", parent=self.root)
            return
        self._busy = True
        self._stop = False
        self._gen += 1
        gen = self._gen
        entries = list(self._entries)
        for i in range(len(entries)):
            self._paint(i, "wait")
        threading.Thread(
            target=self._run, args=(gen, driver, entries), daemon=True
        ).start()

    def _run(self, gen: int, driver: str, entries: list[dict]) -> None:
        lines = ["开始偷渡。车头先到 32081 (20,14) 开好队伍。对话要等每一轮进人前再开。"]
        self._say("\n".join(lines))
        try:
            why = self._driver_ready(driver)
            if why:
                lines.append("失败：车头 " + why)
                self._say("\n".join(lines))
                return
            if not self._driver_job(driver, "prep", lines):
                lines.append("失败：车头没准备好")
                self._say("\n".join(lines))
                return
            for i, ent in enumerate(entries):
                if self._stop or gen != self._gen:
                    lines.append("已停止")
                    break
                self._paint(i, "run")
                name = ent["label"]
                lines.append("开始 " + name)
                self._say("\n".join(lines))
                ok, note = self._one_account(driver, ent["iid"], lines)
                lines.append(("完成 " if ok else "失败 ") + name + "：" + note)
                self._say("\n".join(lines))
                self._paint(i, "done" if ok else "fail")
        finally:
            self._busy = False
            if gen == self._gen:
                lines.append("偷渡结束")
                self._say("\n".join(lines))

    def _one_account(self, driver: str, rider: str, lines: list[str]) -> tuple[bool, str]:
        st = ipc.read_state(rider) or {}
        if int(st.get("team_num") or 0) < 5:
            return False, "不是 5 人队伍"
        if st.get("in_battle"):
            return False, "战斗中"
        drv = ipc.read_state(driver) or {}
        driver_uid = str(drv.get("main_uid") or "")
        if not driver_uid:
            return False, "读不到车头主控"
        if not self._arm(driver, lines, "第一轮"):
            return False, "第一轮对话没打开"
        lines.append("走向车头 32081(20,14)")
        self._say("\n".join(lines))
        if not self._nav(rider, 32081, 20, 14):
            return False, "没走到车头坐标"
        if not self._op(rider, "重叠站位", str(st.get("main_uid") or "")):
            return False, "重叠站位没发出"
        time.sleep(1.0)
        if not self._op(rider, "解散队伍", str((ipc.read_state(rider) or {}).get("main_uid") or "")):
            return False, "解散自己的队伍没发出"
        if not self._wait_team(rider, lambda n: n == 0, 12):
            return False, "自己的队伍没解散"
        if not self._wave(driver, driver_uid, rider, (0, 1, 2, 3), 4, lines, "第一轮"):
            return False, "第一轮没进齐"
        if not self._after_wave(driver, lines, "第一轮"):
            return False, "第一轮车头没送回来"
        if not self._arm(driver, lines, "第二轮"):
            return False, "第二轮对话没打开"
        if not self._wave(driver, driver_uid, rider, (4,), 1, lines, "第二轮"):
            return False, "第 5 人没进队"
        if not self._after_wave(driver, lines, "第二轮"):
            return False, "第二轮车头没送回来"
        return True, "5人都已过去"

    def _wave(
        self,
        driver: str,
        driver_uid: str,
        rider: str,
        slots: tuple[int, ...],
        need_join: int,
        lines: list[str],
        title: str,
    ) -> bool:
        if self._stop:
            return False
        lines.append(title + "：加入已开好的车头队伍")
        self._say("\n".join(lines))
        if not self._wait_team(driver, lambda n: n >= 1, 12):
            return False
        base = int((ipc.read_state(driver) or {}).get("team_num") or 1)
        for slot in slots:
            if self._stop:
                return False
            lines.append(title + "：切到第 " + str(slot + 1) + " 人")
            self._say("\n".join(lines))
            if not self._cmd(rider, "switch_char", {"index": slot}):
                return False
            self._switch_at = time.time()
            time.sleep(1.0)
            if not self._op(rider, "加入队伍", driver_uid):
                return False
            want = base + 1
            if not self._wait_team(driver, lambda n, want=want: n >= want, 12):
                return False
            base = want
        return base >= 1 + need_join

    def _arm(self, driver: str, lines: list[str], title: str) -> bool:
        lines.append(title + "：车头打开港湾官员对话")
        self._say("\n".join(lines))
        return self._driver_job(driver, "arm", lines)

    def _after_wave(self, driver: str, lines: list[str], title: str) -> bool:
        lines.append(title + "：点已开的确定并往返港湾")
        self._say("\n".join(lines))
        return self._driver_job(driver, "cycle", lines)

    def _driver_job(self, driver: str, mode: str, lines: list[str]) -> bool:
        before = ipc.read_state(driver) or {}
        before_unix = int(before.get("ctrl_unix") or 0)
        before_msg = str(before.get("ctrl_msg") or "")
        if not self._cmd(driver, "stow_driver", {"mode": mode}):
            return False
        deadline = time.time() + 180
        while time.time() < deadline:
            if self._stop:
                self._cmd(driver, "stow_driver", {"mode": "stop"})
                return False
            st = ipc.read_state(driver) or {}
            unix = int(st.get("ctrl_unix") or 0)
            msg = str(st.get("ctrl_msg") or "").strip()
            newer = unix > before_unix or (unix == before_unix and msg != before_msg)
            if newer and msg and not msg.startswith("进行中"):
                lines.append("车头：" + msg)
                self._say("\n".join(lines))
                return bool(st.get("ctrl_ok")) and ("已准备" in msg)
            time.sleep(0.5)
        return False

    def _driver_ready(self, driver: str) -> str:
        st = ipc.read_state(driver) or {}
        main = str(st.get("main_uid") or "")
        select = str(st.get("select_uid") or "")
        if not main:
            return "读不到主控"
        if select and select != main:
            return "当前控制的不是主控"
        if int(st.get("floor") or 0) != 32081:
            return "不在32081"
        if st.get("in_battle"):
            return "战斗中"
        return ""

    def _nav(self, iid: str, floor: int, x: int, y: int) -> bool:
        before = ipc.read_state(iid) or {}
        before_unix = int(before.get("ctrl_unix") or 0)
        if not self._cmd(iid, "nav_go", {"floor": floor, "x": x, "y": y, "name": "偷渡"}):
            return False
        deadline = time.time() + 180
        while time.time() < deadline:
            if self._stop:
                return False
            st = ipc.read_state(iid) or {}
            if int(st.get("floor") or 0) == floor and int(st.get("x") or 0) == x and int(st.get("y") or 0) == y:
                return True
            unix = int(st.get("ctrl_unix") or 0)
            msg = str(st.get("ctrl_msg") or "")
            if unix > before_unix and msg and not msg.startswith("进行中"):
                if "已到达" in msg:
                    return True
                if st.get("ctrl_ok") is False and "已启动" not in msg:
                    return False
            time.sleep(1.0)
        return False

    def _op(self, iid: str, op: str, uid: str) -> bool:
        return self._cmd(iid, "team_op", {"op": op, "id": uid})

    def _cmd(self, iid: str, cmd: str, params: dict | None = None) -> bool:
        req = ipc.send_command(iid, cmd, **(params or {}))
        ok, ack = ipc.wait_ack(iid, req, timeout=12)
        return bool(ok and (ack or {}).get("ok"))

    def _wait_team(self, iid: str, pred, timeout: float) -> bool:
        deadline = time.time() + timeout
        while time.time() < deadline:
            if self._stop:
                return False
            st = ipc.read_state(iid) or {}
            if pred(int(st.get("team_num") or 0)):
                return True
            time.sleep(0.5)
        return False
