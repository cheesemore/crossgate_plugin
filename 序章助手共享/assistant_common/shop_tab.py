#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""中控商店：从一台红色监控窗口的队长读商品，再按间隔给所有红色窗口的每个人买一次。"""
from __future__ import annotations

import threading
import time
import tkinter as tk
from tkinter import messagebox, ttk

from . import ipc
from .escort_tab import list_red_targets

_SHOPS = (
    ("coin", "普通商店·魔币"),
    ("brawl", "大乱斗商店"),
    ("peak", "巅峰赛商店"),
    ("hundred", "百人商店"),
    ("guild", "公会商店"),
)


def _parse_goods(msg: str) -> tuple[int, int, list[dict]] | None:
    lines = (msg or "").splitlines()
    if not lines or not lines[0].startswith("已列出"):
        return None
    head = lines[0].split("\t")
    try:
        tab = int(head[1]) if len(head) > 1 else 0
    except ValueError:
        tab = 0
    try:
        currency = int(head[2]) if len(head) > 2 else 0
    except ValueError:
        currency = 0
    goods: list[dict] = []
    for line in lines[1:]:
        parts = line.split("\t")
        if len(parts) < 2:
            continue
        try:
            goods_id = int(parts[0])
        except ValueError:
            continue
        if goods_id < 0:
            continue
        name = parts[1].strip() or "商品"
        price = parts[2].strip() if len(parts) > 2 else ""
        goods.append({"id": goods_id, "name": name, "price": price})
    return tab, currency, goods


class ShopTab:
    def __init__(self, parent: ttk.Frame, root: tk.Misc, monitor, gap_fn) -> None:
        self.root = root
        self.monitor = monitor
        self.gap_fn = gap_fn
        self._windows: list[tuple[str, str]] = []
        self._goods: list[dict] = []
        self._tab = 0
        self._currency = 0
        self._busy = False
        self._gen = 0
        self._alive_flag = True
        root.bind("<Destroy>", self._on_root_destroy, add="+")

        bar = ttk.Frame(parent)
        bar.pack(fill=tk.X, pady=(0, 6))
        ttk.Label(bar, text="商店").pack(side=tk.LEFT)
        self.kind = ttk.Combobox(
            bar,
            state="readonly",
            width=16,
            values=[title for _key, title in _SHOPS],
        )
        self.kind.current(0)
        self.kind.pack(side=tk.LEFT, padx=(6, 12))
        ttk.Label(bar, text="数量").pack(side=tk.LEFT)
        self.count_var = tk.StringVar(value="1")
        ttk.Entry(bar, textvariable=self.count_var, width=6).pack(side=tk.LEFT, padx=(6, 0))
        ttk.Label(bar, text="每人每件只买一次，失败不管", foreground="#888").pack(side=tk.LEFT, padx=(8, 0))

        src = ttk.Frame(parent)
        src.pack(fill=tk.X, pady=(0, 6))
        ttk.Label(src, text="主窗口").pack(side=tk.LEFT)
        self.source = ttk.Combobox(src, state="readonly", width=36)
        self.source.pack(side=tk.LEFT, padx=(6, 8))
        ttk.Button(src, text="刷新窗口", command=self.refresh_windows).pack(side=tk.LEFT)
        ttk.Button(src, text="获取商品", command=self.fetch_goods).pack(side=tk.LEFT, padx=(6, 0))

        body = ttk.Frame(parent)
        body.pack(fill=tk.BOTH, expand=True)
        ttk.Label(body, text="商品（可多选）").pack(anchor=tk.W)
        wrap = ttk.Frame(body)
        wrap.pack(fill=tk.BOTH, expand=True, pady=(4, 0))
        self.goods_list = tk.Listbox(
            wrap,
            selectmode=tk.EXTENDED,
            exportselection=False,
            activestyle="dotbox",
            font=("Microsoft YaHei UI", 10),
        )
        scroll = ttk.Scrollbar(wrap, orient=tk.VERTICAL, command=self.goods_list.yview)
        self.goods_list.configure(yscrollcommand=scroll.set)
        self.goods_list.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        scroll.pack(side=tk.RIGHT, fill=tk.Y)

        btns = ttk.Frame(parent)
        btns.pack(fill=tk.X, pady=(6, 0))
        ttk.Button(btns, text="全选", command=self._select_all).pack(side=tk.LEFT)
        self.buy_btn = ttk.Button(btns, text="一键购买", command=self.buy_all)
        self.buy_btn.pack(side=tk.LEFT, padx=(6, 0))

        ttk.Label(parent, text="下发日志").pack(anchor=tk.W, pady=(8, 0))
        self.log = tk.Text(parent, height=6, wrap=tk.WORD, state=tk.DISABLED)
        self.log.pack(fill=tk.X, pady=(4, 0))
        self._set_log("选商店和主窗口，获取队长的商品后再购买。")
        self.refresh_windows()

    def _on_root_destroy(self, event) -> None:
        if event.widget is self.root:
            self._alive_flag = False
            self._gen += 1

    def _alive(self) -> bool:
        return self._alive_flag

    def _kind_key(self) -> str:
        try:
            index = int(self.kind.current())
        except (tk.TclError, ValueError):
            index = 0
        if index < 0 or index >= len(_SHOPS):
            index = 0
        return _SHOPS[index][0]

    def _count(self) -> int:
        try:
            count = int((self.count_var.get() or "").strip())
        except ValueError:
            count = 1
        if count < 1:
            return 1
        if count > 99:
            return 99
        return count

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

    def _set_buttons(self) -> None:
        state = tk.DISABLED if self._busy else tk.NORMAL
        try:
            self.buy_btn.configure(state=state)
        except tk.TclError:
            pass

    def refresh_windows(self) -> None:
        rows = list_red_targets(self.monitor)
        self._windows = [(iid, name) for iid, name, _pid in rows]
        labels = []
        for iid, name in self._windows:
            labels.append(name + "  " + iid[:8])
        current = self.source.get()
        self.source.configure(values=labels)
        if labels:
            if current in labels:
                self.source.set(current)
            else:
                self.source.current(0)
        else:
            self.source.set("")

    def _selected_window(self) -> tuple[str, str]:
        self.refresh_windows()
        try:
            index = int(self.source.current())
        except (tk.TclError, ValueError):
            index = -1
        if index < 0 or index >= len(self._windows):
            return "", ""
        return self._windows[index]

    def _select_all(self) -> None:
        self.goods_list.selection_set(0, tk.END)

    def _selected_ids(self) -> list[int]:
        ids = []
        for index in self.goods_list.curselection():
            if 0 <= index < len(self._goods):
                ids.append(int(self._goods[index]["id"]))
        return ids

    def fetch_goods(self) -> None:
        iid, name = self._selected_window()
        if not iid:
            messagebox.showwarning("没有窗口", "先选一台已开启监控、且已进游戏的窗口。", parent=self.root)
            return
        if self._busy:
            return
        self._busy = True
        self._set_buttons()
        kind = self._kind_key()
        self._set_log("正在打开 " + name + " 的商店…")
        self._gen += 1
        gen = self._gen

        def work() -> None:
            req = ipc.send_command(iid, "shop_list", kind=kind)
            ok, ack = ipc.wait_ack(iid, req, timeout=8)
            msg = str((ack or {}).get("msg") or "")
            if not ok or not msg.startswith("已请求"):
                self._finish_fetch(gen, None, "失败 " + name + "：" + (msg or "无应答"))
                return
            parsed = None
            last = ""
            for _ in range(30):
                if gen != self._gen:
                    return
                time.sleep(0.4)
                read = ipc.send_command(iid, "shop_read")
                ok, ack = ipc.wait_ack(iid, read, timeout=8)
                last = str((ack or {}).get("msg") or "")
                if last.startswith("已列出"):
                    parsed = _parse_goods(last)
                    break
                if last and not last.startswith("等待"):
                    break
            if parsed is None:
                self._finish_fetch(gen, None, "失败 " + name + "：" + (last or "没有读到商品"))
                return
            self._finish_fetch(gen, parsed, "")

        threading.Thread(target=work, name="shop-list", daemon=True).start()

    def _finish_fetch(self, gen: int, parsed, fail: str) -> None:
        def paint() -> None:
            if gen != self._gen or not self._alive():
                return
            self._busy = False
            self._set_buttons()
            if parsed is None:
                self._set_log(fail)
                return
            tab, currency, goods = parsed
            self._tab = tab
            self._currency = currency
            self._goods = goods
            self.goods_list.delete(0, tk.END)
            for item in goods:
                price = ("  " + item["price"]) if item["price"] and item["price"] != "0" else ""
                self.goods_list.insert(tk.END, item["name"] + price)
            self._set_log("读到 " + str(len(goods)) + " 件。勾选后点一键购买。")

        try:
            self.root.after(0, paint)
        except tk.TclError:
            pass

    def buy_all(self) -> None:
        ids = self._selected_ids()
        if not ids:
            messagebox.showwarning("没有商品", "先获取商品，再选要买的。", parent=self.root)
            return
        targets = list_red_targets(self.monitor)
        if not targets:
            messagebox.showwarning("没有窗口", "没有已开启监控、且已进游戏的窗口。打钱窗口不参与。", parent=self.root)
            return
        if self._busy:
            return
        self._busy = True
        self._set_buttons()
        self._gen += 1
        gen = self._gen
        params = {
            "kind": self._kind_key(),
            "ids": ",".join(str(n) for n in ids),
            "count": str(self._count()),
            "tab": str(self._tab),
            "currency": str(self._currency),
        }
        lines = ["正在购买，共 " + str(len(targets)) + " 个窗口…"]
        self._set_log("\n".join(lines))

        def work() -> None:
            for i, (iid, name, _pid) in enumerate(targets):
                if gen != self._gen:
                    return
                if i > 0:
                    gap = float(self.gap_fn())
                    time.sleep(gap)
                req = ipc.send_command(iid, "shop_buy", **params)
                ok, ack = ipc.wait_ack(iid, req, timeout=8)
                msg = str((ack or {}).get("msg") or "")
                good = ok and msg.startswith("已购买")
                lines.append(("成功 " if good else "失败 ") + name + "：" + (msg or "无应答"))
                self._set_log("\n".join(lines))

            def done() -> None:
                if gen != self._gen or not self._alive():
                    return
                self._busy = False
                self._set_buttons()

            try:
                self.root.after(0, done)
            except tk.TclError:
                pass

        threading.Thread(target=work, name="shop-buy", daemon=True).start()
