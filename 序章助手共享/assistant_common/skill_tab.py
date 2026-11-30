#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""中控技能管理：批量远程学技能，以及按一个账号抄 VIP 技能和开关。"""
from __future__ import annotations

import threading
import time
import tkinter as tk
from tkinter import messagebox, ttk

from . import ipc


class SkillTab:
    def __init__(self, parent: ttk.Frame, root: tk.Misc, targets_fn, gap_fn, vip_targets_fn=None) -> None:
        self.parent = parent
        self.root = root
        self.targets_fn = targets_fn
        self.vip_targets_fn = vip_targets_fn or targets_fn
        self.gap_fn = gap_fn
        self._busy = False
        self._gen = 0
        self._skills: list[dict] = []
        self._vars: list[tk.BooleanVar] = []

        ttk.Label(
            parent,
            text=(
                "读取这个窗口多控里每个角色、各自职业能学的技能。名字跟角色技能页一样。"
                "已会人数按这几个角色统计。给所有人学：每个已监控窗口里的在线角色都试一次，已经会的跳过，某个角色失败不影响别人。"
                "给队长学：只有队长那个角色学。"
                "学的时候会弹出费用窗口。脚本选金币并点确定，技能栏里出现才算学会。"
            ),
            foreground="#666",
            wraplength=920,
        ).pack(anchor=tk.W, pady=(0, 8))

        body = ttk.Panedwindow(parent, orient=tk.HORIZONTAL)
        body.pack(fill=tk.BOTH, expand=True)
        left = ttk.Frame(body, padding=(0, 0, 8, 0))
        right = ttk.Frame(body, padding=(8, 0, 0, 0))
        body.add(left, weight=3)
        body.add(right, weight=2)

        src = ttk.Frame(left)
        src.pack(fill=tk.X)
        ttk.Label(src, text="读取窗口").pack(side=tk.LEFT)
        self.src_combo = ttk.Combobox(src, state="readonly", width=28)
        self.src_combo.pack(side=tk.LEFT, padx=(6, 8))
        self.read_btn = ttk.Button(src, text="读取技能", command=self.read_skills, width=10)
        self.read_btn.pack(side=tk.LEFT)

        pick = ttk.Frame(left)
        pick.pack(fill=tk.X, pady=(6, 4))
        ttk.Button(pick, text="全选", command=lambda: self._set_all(True), width=8).pack(side=tk.LEFT)
        ttk.Button(pick, text="全不选", command=lambda: self._set_all(False), width=8).pack(
            side=tk.LEFT, padx=(6, 0)
        )
        ttk.Button(pick, text="只选未学会", command=self._select_unlearned, width=12).pack(
            side=tk.LEFT, padx=(6, 0)
        )

        wrap = ttk.Frame(left)
        wrap.pack(fill=tk.BOTH, expand=True)
        self.canvas = tk.Canvas(wrap, highlightthickness=0, height=420)
        self.skill_scroll = ttk.Scrollbar(wrap, orient=tk.VERTICAL, command=self.canvas.yview)
        self.skill_box = ttk.Frame(self.canvas)
        self._skill_win = self.canvas.create_window((0, 0), window=self.skill_box, anchor=tk.NW)
        self.skill_box.bind("<Configure>", self._sync_skill_scroll)
        self.canvas.bind("<Configure>", self._fit_skill_width)
        self.canvas.configure(yscrollcommand=self.skill_scroll.set)
        self.canvas.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        self.skill_scroll.pack(side=tk.RIGHT, fill=tk.Y)
        self._bind_skill_wheel(self.canvas)
        self._bind_skill_wheel(self.skill_box)

        actions = ttk.Frame(left)
        actions.pack(fill=tk.X, pady=(8, 0))
        self.all_btn = ttk.Button(actions, text="给所有人学", command=lambda: self.learn("all"), width=14)
        self.all_btn.pack(side=tk.LEFT)
        self.cap_btn = ttk.Button(actions, text="给队长学", command=lambda: self.learn("captain"), width=12)
        self.cap_btn.pack(side=tk.LEFT, padx=(8, 0))

        vip = ttk.LabelFrame(right, text="VIP自动战斗", padding=8)
        vip.pack(fill=tk.X, pady=(0, 8))
        ttk.Label(
            vip,
            text=(
                "选一个模板号。按多控列表顺序读出每个角色的人物 VIP，再写到其它红色监视窗口的同一顺序。"
                "第 1 个角色对第 1 个，依此类推。黄窗和不在监控里的窗口不写。"
                "人物开关和人物技能按对应角色写。宠物技能保持原样，宠物 VIP 关掉。这里不学技能。"
            ),
            foreground="#666",
            wraplength=360,
        ).pack(anchor=tk.W)
        vip_row = ttk.Frame(vip)
        vip_row.pack(fill=tk.X, pady=(6, 0))
        self.vip_combo = ttk.Combobox(vip_row, state="readonly", width=22)
        self.vip_combo.pack(side=tk.LEFT)
        self.vip_btn = ttk.Button(vip_row, text="设置其余账号", command=self.copy_vip, width=14)
        self.vip_btn.pack(side=tk.LEFT, padx=(8, 0))

        ttk.Label(right, text="日志").pack(anchor=tk.W)
        self.log = tk.Text(right, wrap=tk.WORD, state=tk.DISABLED, height=16)
        self.log.pack(fill=tk.BOTH, expand=True, pady=(4, 0))
        self._set_log("还没操作。")

    def _sync_skill_scroll(self, _event=None) -> None:
        self.canvas.update_idletasks()
        box = self.canvas.bbox("all")
        if box is None:
            return
        self.canvas.configure(scrollregion=box)

    def _fit_skill_width(self, event) -> None:
        width = max(int(event.width), 1)
        self.canvas.itemconfigure(self._skill_win, width=width)

    def _bind_skill_wheel(self, widget) -> None:
        widget.bind("<MouseWheel>", self._on_skill_wheel)
        widget.bind("<Button-4>", lambda _e: self.canvas.yview_scroll(-3, "units"))
        widget.bind("<Button-5>", lambda _e: self.canvas.yview_scroll(3, "units"))

    def _on_skill_wheel(self, event):
        step = -1 if event.delta > 0 else 1
        self.canvas.yview_scroll(step * 3, "units")
        return "break"

    def set_active(self, active: bool) -> None:
        if active:
            self.refresh_windows()

    def refresh_windows(self) -> None:
        targets = list(self.targets_fn() or [])
        labels = [name + "  " + iid for iid, name in targets]
        self._targets = targets
        current_src = self.src_combo.get()
        current_vip = self.vip_combo.get()
        self.src_combo["values"] = labels
        self.vip_combo["values"] = labels
        if current_src in labels:
            self.src_combo.set(current_src)
        elif labels:
            self.src_combo.current(0)
        else:
            self.src_combo.set("")
        if current_vip in labels:
            self.vip_combo.set(current_vip)
        elif labels:
            self.vip_combo.current(0)
        else:
            self.vip_combo.set("")

    def read_skills(self) -> None:
        if self._busy:
            return
        target = self._selected(self.src_combo)
        if target is None:
            messagebox.showwarning("没有窗口", "请先选一个已监控、已进游戏的窗口。", parent=self.root)
            return
        self._busy = True
        iid, name = target

        def work() -> None:
            lines = ["正在读取 " + name + " 的技能…"]
            self._set_log("\n".join(lines))
            try:
                req = ipc.send_command(iid, "skill_list")
                ok, ack = ipc.wait_ack(iid, req, timeout=8)
                msg = str((ack or {}).get("msg") or "")
                skills = _parse_skills(msg) if ok and msg.startswith("已列出") else []
                if not skills:
                    lines.append("失败 " + name + "：" + (msg or "无应答"))
                    self._set_log("\n".join(lines))
                    self.root.after(0, lambda: self._fill_skills([]))
                    return
                lines.append("读到 " + str(len(skills)) + " 个技能")
                self._set_log("\n".join(lines))
                self.root.after(0, lambda rows=skills: self._fill_skills(rows))
            finally:
                self.root.after(0, self._clear_busy)

        threading.Thread(target=work, name="skill-read", daemon=True).start()

    def learn(self, who: str) -> None:
        if self._busy:
            return
        ids = self._checked_ids()
        if not ids:
            messagebox.showwarning("没有技能", "请先读取并勾选要学的技能。", parent=self.root)
            return
        targets = list(self.targets_fn() or [])
        if not targets:
            messagebox.showwarning("没有窗口", "没有已开启监控、且已进游戏的窗口。", parent=self.root)
            return
        title = "给所有人学" if who == "all" else "给队长学"
        if not messagebox.askyesno(
            title,
            title + "：已勾选 " + str(len(ids)) + " 个技能，发给 " + str(len(targets)) + " 个窗口？",
            parent=self.root,
        ):
            return
        self._learn_batch(title, targets, {"skills": ",".join(str(i) for i in ids), "who": who})

    def copy_vip(self) -> None:
        if self._busy:
            return
        source = self._selected(self.vip_combo)
        if source is None:
            messagebox.showwarning("没有窗口", "请先选模板账号。", parent=self.root)
            return
        targets = [row for row in list(self.vip_targets_fn() or []) if row[0] != source[0]]
        if not targets:
            messagebox.showwarning(
                "没有红色窗口",
                "除了模板号，没有其它红色监视窗口。黄窗不会写。",
                parent=self.root,
            )
            return
        if not messagebox.askyesno(
            "设置VIP自动战斗",
            "用「" + source[1] + "」多控里每个角色的人物开关和人物技能，"
            "按同样顺序写到其余 " + str(len(targets)) + " 个红色监视窗口？"
            "宠物技能保持原样，宠物VIP关掉。",
            parent=self.root,
        ):
            return
        self._busy = True
        self._gen += 1
        gen = self._gen
        src_iid, src_name = source

        def work() -> None:
            lines = ["正在读取模板 " + src_name + " …"]
            self._set_log("\n".join(lines))
            try:
                payload = self._read_vip_payload(src_iid, lines)
                if gen != self._gen:
                    return
                if not payload:
                    self._set_log("\n".join(lines))
                    return
                plan = list(getattr(self, "_vip_plan", []) or [])
                lines.append("模板方案：")
                lines.extend(plan)
                lines.append("开始写 " + str(len(targets)) + " 个红色监视窗口")
                self._set_log("\n".join(lines))
                for i, (iid, name) in enumerate(targets):
                    if gen != self._gen:
                        return
                    if i > 0:
                        time.sleep(float(self.gap_fn()))
                    req = ipc.send_command(iid, "vip_skill_apply", payload=payload)
                    ok, ack = ipc.wait_ack(iid, req, timeout=12)
                    msg = str((ack or {}).get("msg") or "") or ("无应答" if not ok else "")
                    head = msg.split("\n", 1)[0]
                    good = ok and head.startswith("已设置") and "失败0" in head
                    lines.append(("成功 " if good else "失败 ") + name + "：" + msg)
                    self._set_log("\n".join(lines))
            finally:
                self.root.after(0, self._clear_busy_if(gen))

        threading.Thread(target=work, name="vip-copy", daemon=True).start()

    def _read_vip_payload(self, iid: str, lines: list[str]) -> str:
        for attempt in range(2):
            req = ipc.send_command(iid, "vip_skill_read")
            ok, ack = ipc.wait_ack(iid, req, timeout=8)
            msg = str((ack or {}).get("msg") or "")
            if ok and msg.startswith("已读取"):
                payload, plan = _split_vip_read(msg)
                if not _vip_payload_ok(payload):
                    lines.append("失败：VIP内容为空")
                    self._vip_plan = []
                    return ""
                self._vip_plan = plan
                return payload
            if ok and msg.startswith("已请求") and attempt == 0:
                lines.append("模板还没缓存，等 1 秒再读")
                self._set_log("\n".join(lines))
                time.sleep(1.2)
                continue
            lines.append("失败：" + (msg or "无应答"))
            return ""
        lines.append("失败：还是没读到 VIP")
        return ""

    def _learn_batch(self, title: str, targets: list[tuple[str, str]], params: dict) -> None:
        self._busy = True
        self._gen += 1
        gen = self._gen
        lines = ["正在" + title + "，" + str(len(targets)) + " 个窗口"]
        self._set_log("\n".join(lines))

        def work() -> None:
            try:
                jobs = []
                for i, (iid, name) in enumerate(targets):
                    if gen != self._gen:
                        return
                    if i > 0:
                        time.sleep(float(self.gap_fn()))
                    before = ipc.read_state(iid) or {}
                    try:
                        before_unix = int(before.get("ctrl_unix") or 0)
                    except (TypeError, ValueError):
                        before_unix = 0
                    before_msg = str(before.get("ctrl_msg") or "").strip()
                    req = ipc.send_command(iid, "skill_learn", **params)
                    jobs.append(
                        {
                            "iid": iid,
                            "name": name,
                            "req": req,
                            "before_unix": before_unix,
                            "before_msg": before_msg,
                            "line": -1,
                        }
                    )
                pending = []
                for job in jobs:
                    if gen != self._gen:
                        return
                    ok, ack = ipc.wait_ack(job["iid"], job["req"], timeout=8)
                    msg = str((ack or {}).get("msg") or "")
                    if not msg:
                        msg = "无应答" if not ok else ""
                    if msg.startswith("已启动"):
                        lines.append("执行中 " + job["name"] + "：" + msg)
                        job["line"] = len(lines) - 1
                        pending.append(job)
                    else:
                        good = msg.startswith("已学")
                        lines.append(("成功 " if good else "失败 ") + job["name"] + "：" + (msg or "无应答"))
                    self._set_log("\n".join(lines))
                self._wait_learn(pending, gen, lines)
            finally:
                self.root.after(0, self._clear_busy_if(gen))

        threading.Thread(target=work, name="skill-batch", daemon=True).start()

    def _wait_learn(self, pending: list[dict], gen: int, lines: list[str]) -> None:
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
                    unix == job["before_unix"] and cmsg and cmsg != job["before_msg"]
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
                lines[idx] = "失败 " + job["name"] + "：学技能超时"
                timed_out = True
        if timed_out:
            self._set_log("\n".join(lines))

    def _selected(self, combo: ttk.Combobox):
        label = combo.get()
        targets = getattr(self, "_targets", None) or list(self.targets_fn() or [])
        labels = [name + "  " + iid for iid, name in targets]
        if label not in labels:
            return None
        return targets[labels.index(label)]

    def _checked_ids(self) -> list[int]:
        ids = []
        for skill, var in zip(self._skills, self._vars):
            if var.get():
                ids.append(int(skill["id"]))
        return ids

    def _set_all(self, value: bool) -> None:
        for var in self._vars:
            var.set(value)

    def _select_unlearned(self) -> None:
        for skill, var in zip(self._skills, self._vars):
            var.set(not skill.get("learned"))

    def _fill_skills(self, rows: list[dict]) -> None:
        for child in self.skill_box.winfo_children():
            child.destroy()
        self._skills = rows
        self._vars = []
        ordered = sorted(rows, key=lambda skill: (0 if skill.get("learned") else 1, skill.get("name") or ""))
        self._skills = ordered
        if not rows:
            ttk.Label(self.skill_box, text="这个职业没有读到技能。", foreground="#888").pack(anchor=tk.W)
            self._sync_skill_scroll()
            self.canvas.yview_moveto(0)
            return
        for skill in self._skills:
            var = tk.BooleanVar(value=False)
            self._vars.append(var)
            mark = skill.get("mark") or ("已学会" if skill.get("learned") else "未学会")
            row = ttk.Checkbutton(
                self.skill_box,
                text=skill["name"] + "  " + mark,
                variable=var,
            )
            row.pack(anchor=tk.W, fill=tk.X)
            self._bind_skill_wheel(row)
        self._sync_skill_scroll()
        self.canvas.yview_moveto(0)

    def _clear_busy(self) -> None:
        self._busy = False

    def _clear_busy_if(self, gen: int):
        def done() -> None:
            if gen == self._gen:
                self._busy = False

        return done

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


def _parse_skills(msg: str) -> list[dict]:
    rows = []
    for line in msg.splitlines()[1:]:
        bits = line.split("\t")
        if len(bits) < 3:
            continue
        try:
            skill_id = int(bits[0])
        except ValueError:
            continue
        if skill_id <= 0:
            continue
        known = 0
        total = 1
        try:
            known = int(bits[2])
        except ValueError:
            known = 1 if bits[2].strip() == "1" else 0
        if len(bits) > 3:
            try:
                total = int(bits[3])
            except ValueError:
                total = 1
        learned = total > 0 and known >= total
        if len(bits) <= 3:
            mark = "已学会" if learned else "未学会"
        elif known <= 0:
            mark = "未会"
        elif known >= total:
            mark = "已会"
        else:
            mark = str(known) + "/" + str(total) + "已会"
        rows.append({
            "id": skill_id,
            "name": bits[1] or ("技能" + bits[0]),
            "learned": learned,
            "mark": mark,
        })
    return rows


def _vip_payload_ok(payload: str) -> bool:
    for line in (payload or "").splitlines():
        text = line.strip()
        if text.startswith("pflg="):
            return True
        bits = text.split("\t")
        if len(bits) >= 4 and bits[0].isdigit():
            return True
    return False


def _split_vip_read(msg: str) -> tuple[str, list[str]]:
    data: list[str] = []
    plan: list[str] = []
    section = ""
    for line in msg.splitlines()[1:]:
        text = line.rstrip()
        if text == "DATA":
            section = "data"
            continue
        if text == "PLAN":
            section = "plan"
            continue
        if not text.strip():
            continue
        if section == "plan":
            plan.append(text)
            continue
        if section == "data" or text.startswith("pflg=") or "\t" in text:
            data.append(text.strip())
    payload = "\n".join(data)
    return payload, plan
