#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""序章中控升级版 — 多开 + 监视 + 指令 + 交易/分发 + 打钱。

原版「序章中控」保持不动，这是单独的一份。

指令：打钱 / 日常 / 一键丢弃道具 / 一键合成宠装 / 百人 / 噩梦 / 挑战 / 治疗回城 / 一键加点 / 大乱斗报名 / 自动匹配巅峰赛（私有） / 道具传递 / 道具分发 / 6级宝石传递 / 开始遇敌 / 停止遇敌 / 一键打卡 / 存钱 / 跳过动画。
交易：多给出方排队→单接收方；回城点2→1000(65,73)；可选超银取/存；全部交易。
分发：单给出方→多接收方（反向）；背包堆叠 + 单次交易数量（格）；可选超银取/存。
宠装交易：多个账号把身上的宠装交易给一个账号，每收到一轮就合成，直到其它号空了或接收方满了。

傻瓜补丁的「启动中控」打的就是本程序。
"""
from __future__ import annotations

import argparse
import random
import subprocess
import sys
import threading
import time
import tkinter as tk
from datetime import datetime, timedelta
from pathlib import Path
from tkinter import filedialog, messagebox, simpledialog, ttk

SHARED = Path(__file__).resolve().parents[2] / "序章助手共享"
sys.path.insert(0, str(SHARED))

from assistant_common import ipc  # noqa: E402
from assistant_common.baptism_view import (  # noqa: E402
    KeepRuleEditor,
    active_rules,
    bag_slot,
    failing_grids,
    format_baptism_view,
    load_saved_rules,
    show_bag_slots,
)
from assistant_common.pet_equip_view import paint_pet_equip_view  # noqa: E402
from assistant_common.accounts import (  # noqa: E402
    RELAY_CRYSTAL_DIFF_DEFAULT,
    RELAY_CRYSTAL_DIFF_MAX,
    RELAY_FAME_DIFF_DEFAULT,
    RELAY_FAME_DIFF_MAX,
    RELAY_DOJO_LAYER_DEFAULT,
    RELAY_DOJO_LAYER_MAX,
    RELAY_GEM_DIFF_DEFAULT,
    RELAY_GEM_DIFF_MAX,
    RELAY_HELL_LAYER_DEFAULT,
    RELAY_HELL_LAYER_MAX,
    RELAY_ILLUSION_DIFF_DEFAULT,
    RELAY_ILLUSION_DIFF_MAX,
    AccountProfile,
    find_account_by_phone,
    load_accounts,
    normalize_secondary_code,
    save_accounts,
    upsert_account,
)
from assistant_common.config import get_game_root, load_settings, save_settings, set_game_root  # noqa: E402
from assistant_common.escort_tab import EscortTab, list_red_targets  # noqa: E402
from assistant_common.shop_tab import ShopTab  # noqa: E402
from assistant_common.card_take_tab import CardTakeTab  # noqa: E402
from assistant_common.craft_tab import CraftTab  # noqa: E402
from assistant_common.nav_tab import NavTab  # noqa: E402
from assistant_common.skill_tab import SkillTab  # noqa: E402
from assistant_common.guild_cycle_tab import GuildCycleTab  # noqa: E402
from assistant_common.stowaway_tab import StowawayTab  # noqa: E402
from assistant_common.stowaway2_tab import Stowaway2Tab  # noqa: E402
from assistant_common.game import GameInstance, find_game_processes, launch_game  # noqa: E402
from assistant_common.patch_bridge import is_mini_bridge_ready  # noqa: E402
from assistant_common.single_instance import (  # noqa: E402
    CENTRAL_CONTROL_LOCK_KEY,
    ensure_single_instance,
)

from monitor_tab import MonitorTab  # noqa: E402
from money_farm_host import AppMoneyHost  # noqa: E402
from money_farm_runner import MoneyRun  # noqa: E402
from money_farm_state import MoneyRecord, MoneyStore, display_status, today_text  # noqa: E402

APP_TITLE = "序章中控-升级版"
UPGRADE_LOCK_KEY = "seqchapter_central_control_upgrade"

# 官方交易窗口一次最多 20 格。双方背包再空，单笔也不超过这个数。
TRADE_ONCE_MAX = 20

# 私有脚本：本机中控显示「名称(私有)」并标深红色。傻瓜包打包时把这行改成 False，这些指令不进包。
INCLUDE_PRIVATE_SCRIPTS = True

# 一键召唤切页：高阶版和自用版保留。融合版打包时改成 False。
INCLUDE_SUMMON_TAB = True

# 挂机面板可前往/传送的点。Id, 名字, 等级下限, 等级上限, WayId, 落点 floor, x, y。
HANG_NAV_POINTS = (
    (1, "哈巴鲁洞穴", 1, 10, 1001, 11003, 29, 26),
    (2, "奇怪的洞窟怪", 10, 20, 1002, 52140, 27, 46),
    (3, "灵堂", 10, 20, 1003, 52018, 18, 16),
    (4, "索奇亚海底洞窟", 20, 30, 1004, 15005, 13, 15),
    (5, "深绿的山道", 20, 30, 1005, 52830, 17, 15),
    (6, "布朗山", 30, 40, 1006, 52709, 16, 17),
    (7, "内心", 30, 40, 1007, 30192, 7, 8),
    (8, "雪山", 40, 45, 1008, 52418, 12, 25),
    (9, "坎村门口", 40, 45, 1009, 33000, 603, 292),
    (10, "炎之洞窟", 45, 50, 1010, 52223, 39, 12),
    (11, "史莱姆临时住所", 50, 60, 1011, 32046, 61, 247),
    (12, "水之洞窟", 60, 70, 1012, 52057, 25, 23),
    (13, "动物园实验室", 60, 70, 1013, 52764, 64, 45),
    (14, "布朗山(旧道)", 70, 80, 1014, 52737, 21, 26),
    (15, "麦尼洞窟", 70, 80, 1015, 43980, 27, 20),
    (16, "半山腰", 70, 80, 40105, 60238, 37, 21),
    (17, "遗迹1楼", 80, 90, 1016, 33600, 10, 25),
    (18, "螺旋之塔", 90, 110, 1017, 60346, 23, 4),
    (19, "柯村", 110, 120, 1018, 32087, 330, 255),
    (20, "弗利德岛", 80, 90, 1019, 32201, 168, 91),
    (21, "弗利德岛", 90, 110, 1020, 32201, 135, 271),
)


def _hang_nav_label(row: tuple) -> str:
    return f"{row[2]}-{row[3]} {row[1]}"


# 挂机切页村庄传送。Id, 岛屿, 名字。协议 SendMisc("村庄传送", Id)。
VILLAGE_WARP_POINTS = (
    (1, "芙蕾雅岛", "法兰城"),
    (2, "芙蕾雅岛", "伊尔村"),
    (3, "芙蕾雅岛", "圣拉鲁卡村"),
    (4, "芙蕾雅岛", "亚留特村"),
    (5, "芙蕾雅岛", "维诺亚村"),
    (6, "索奇亚岛", "奇利村"),
    (7, "索奇亚岛", "加纳村"),
    (8, "莎莲娜岛", "杰诺瓦镇"),
    (9, "莎莲娜岛", "蒂娜村"),
    (10, "莎莲娜岛", "阿巴尼斯村"),
    (11, "米尔阁斯岛", "阿凯鲁法村"),
    (12, "库鲁克斯岛", "哥拉尔镇"),
    (13, "杰诺姆岛", "蕾娜村"),
    (14, "德威特岛", "克瑞村"),
    (15, "德威特岛", "尼维尔海村"),
    (16, "德威特岛", "摩顿村"),
)


def _village_warp_label(row: tuple) -> str:
    return f"{row[1]} {row[2]}"

# 自动分窗：每列最多 10 个，阶梯 80px；第 11 个起右移 600px。一次最多 30 个。
TILE_STEP_PX = 80
TILE_COL_OFFSET_PX = 600
TILE_PER_COL = 10
TILE_MAX_WINDOWS = 30
TILE_WAIT_HWND_SEC = 45


def _tile_xy(index: int) -> tuple[int, int]:
    """index 从 0 起：第 1 个 (0,0)，第 2 个 (80,80)…；第 11 个 (600,0)。"""
    col = index // TILE_PER_COL
    row = index % TILE_PER_COL
    return col * TILE_COL_OFFSET_PX + row * TILE_STEP_PX, row * TILE_STEP_PX


def _find_hwnd_for_pid(pid: int) -> int | None:
    if sys.platform != "win32" or pid <= 0:
        return None
    import ctypes
    from ctypes import wintypes

    user32 = ctypes.windll.user32
    best_hwnd = 0
    best_score = -1

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def callback(hwnd, _lparam):
        nonlocal best_hwnd, best_score
        proc_id = wintypes.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(proc_id))
        if int(proc_id.value) != pid:
            return True
        visible = bool(user32.IsWindowVisible(hwnd))
        length = user32.GetWindowTextLengthW(hwnd)
        title = ""
        if length > 0:
            buf = ctypes.create_unicode_buffer(length + 1)
            user32.GetWindowTextW(hwnd, buf, length + 1)
            title = (buf.value or "").strip()
        cls_buf = ctypes.create_unicode_buffer(256)
        user32.GetClassNameW(hwnd, cls_buf, 256)
        cls = (cls_buf.value or "").strip()
        score = 0
        if visible:
            score += 100
        if title:
            score += min(len(title), 80)
        if "Unity" in cls:
            score += 20
        if score > best_score:
            best_score = score
            best_hwnd = int(hwnd)
        return True

    user32.EnumWindows(callback, 0)
    return best_hwnd or None


def _wait_hwnd_for_pid(pid: int, timeout: float = TILE_WAIT_HWND_SEC) -> int | None:
    deadline = time.time() + timeout
    while time.time() < deadline:
        hwnd = _find_hwnd_for_pid(pid)
        if hwnd:
            return hwnd
        time.sleep(0.4)
    return None


def _move_window(hwnd: int, x: int, y: int) -> bool:
    if sys.platform != "win32" or not hwnd:
        return False
    import ctypes
    from ctypes import wintypes

    user32 = ctypes.WinDLL("user32", use_last_error=True)
    user32.ShowWindow.argtypes = [wintypes.HWND, ctypes.c_int]
    user32.ShowWindow.restype = wintypes.BOOL
    user32.SetWindowPos.argtypes = [
        wintypes.HWND,
        wintypes.HWND,
        ctypes.c_int,
        ctypes.c_int,
        ctypes.c_int,
        ctypes.c_int,
        wintypes.UINT,
    ]
    user32.SetWindowPos.restype = wintypes.BOOL
    sw_restore = 9
    swp_nosize = 0x0001
    swp_nozorder = 0x0004
    user32.ShowWindow(hwnd, sw_restore)
    return bool(user32.SetWindowPos(hwnd, 0, x, y, 0, 0, swp_nosize | swp_nozorder))


def _snapshot_caption(row: dict) -> str:
    st = row.get("state") or {}
    overview = str(st.get("overview") or "")
    lines = overview.splitlines()
    for i, line in enumerate(lines):
        if line.strip() == "【队长】" and i + 1 < len(lines) and lines[i + 1].startswith("名称:"):
            name = lines[i + 1].split(":", 1)[-1].strip()
            if name:
                return name
    return str(row.get("instance_id") or "")


def _kill_game_pid(pid: int) -> tuple[bool, str]:
    """关掉指定游戏窗口。进程已经不在也算关掉了。"""
    if pid <= 0:
        return False, "没有进程号"
    try:
        proc = subprocess.run(
            ["taskkill", "/PID", str(pid), "/F"],
            capture_output=True,
            text=True,
            encoding="mbcs",
            errors="replace",
        )
    except OSError as exc:
        return False, "关闭失败 " + str(exc)
    text = ((proc.stdout or "") + (proc.stderr or "")).strip()
    if proc.returncode == 0:
        return True, "已关闭"
    if "没有找到" in text or "not found" in text.lower():
        return True, "窗口已不在"
    return False, "关闭失败 " + (text or str(proc.returncode))


class CentralControlApp:
    def __init__(self) -> None:
        self.root = tk.Tk()
        self.root.title(APP_TITLE)
        self.root.geometry("980x860")
        self.root.minsize(860, 720)

        self.instances: list[GameInstance] = []
        self.money_store = MoneyStore()
        self.money_run = MoneyRun(self.money_store)
        self._money_tomorrow_at: datetime | None = None
        self._money_tomorrow_after: str | None = None
        initial_root = get_game_root()
        # 若 settings 尚未持久化有效目录，把探测到的目录存下来，
        # 与傻瓜补丁 GUI 的默认目录保持一致，避免检测错目录。
        raw = load_settings().get("game_root", "").strip()
        if not raw or not (Path(raw) / "cg37_Data").is_dir():
            try:
                set_game_root(initial_root)
            except OSError:
                pass
        self.game_root_var = tk.StringVar(value=str(initial_root))

        outer = ttk.Frame(self.root, padding=14)
        outer.pack(fill=tk.BOTH, expand=True)

        ttk.Label(outer, text=APP_TITLE, font=("Microsoft YaHei UI", 14, "bold")).pack(anchor=tk.W)
        ttk.Label(
            outer,
            text="独立中控。多开与原多开器相同；监视读桥接心跳。指令页可给在线窗口下发脚本。",
            foreground="#555",
            wraplength=920,
        ).pack(anchor=tk.W, pady=(0, 10))

        notebook = ttk.Notebook(outer)
        notebook.pack(fill=tk.BOTH, expand=True)
        tab_multi = ttk.Frame(notebook, padding=8)
        tab_watch = ttk.Frame(notebook, padding=8)
        tab_cmd = ttk.Frame(notebook, padding=8)
        tab_trade = ttk.Frame(notebook, padding=8)
        tab_dist = ttk.Frame(notebook, padding=8)
        tab_pet_trade = ttk.Frame(notebook, padding=8)
        tab_pet_view = ttk.Frame(notebook, padding=8)
        tab_money = ttk.Frame(notebook, padding=8)
        tab_escort = ttk.Frame(notebook, padding=8)
        tab_nav = ttk.Frame(notebook, padding=8)
        tab_skill = ttk.Frame(notebook, padding=8)
        tab_guild = ttk.Frame(notebook, padding=8)
        notebook.add(tab_multi, text="多开")
        notebook.add(tab_watch, text="监视")
        notebook.add(tab_cmd, text="指令")
        notebook.add(tab_trade, text="交易")
        notebook.add(tab_dist, text="分发")
        notebook.add(tab_pet_trade, text="宠装交易")
        tab_gold_pet = ttk.Frame(notebook, padding=8)
        notebook.add(tab_pet_view, text="宠装查看")
        tab_baptism = ttk.Frame(notebook, padding=8)
        notebook.add(tab_baptism, text="洗礼查看")
        notebook.add(tab_gold_pet, text="金银卡宠")
        notebook.add(tab_money, text="打钱")
        notebook.add(tab_escort, text="护航")
        tab_shop = ttk.Frame(notebook, padding=8)
        notebook.add(tab_shop, text="商店")
        tab_card = ttk.Frame(notebook, padding=8)
        notebook.add(tab_card, text="取卡")
        tab_craft = ttk.Frame(notebook, padding=8)
        notebook.add(tab_craft, text="制造")
        self._summon_tab = None
        if INCLUDE_SUMMON_TAB:
            tab_summon = ttk.Frame(notebook, padding=8)
            notebook.add(tab_summon, text="一键召唤")
            self._summon_tab = tab_summon
        notebook.add(tab_nav, text="一键导航")
        notebook.add(tab_skill, text="技能管理")
        notebook.add(tab_guild, text="加签退公会")
        self.guild_cycle_panel = None
        self._guild_cycle_tab_index = notebook.index(tab_guild)
        tab_stow = ttk.Frame(notebook, padding=4)
        notebook.add(tab_stow, text="偷渡")
        tab_relay = ttk.Frame(notebook, padding=8)
        notebook.add(tab_relay, text="传递挑战")
        self._stow_book = ttk.Notebook(tab_stow)
        self._stow_book.pack(fill=tk.BOTH, expand=True)
        self._tab_stow_ke = ttk.Frame(self._stow_book, padding=8)
        self._tab_stow_hill = ttk.Frame(self._stow_book, padding=8)
        self._stow_book.add(self._tab_stow_ke, text="偷渡柯村")
        self._stow_book.add(self._tab_stow_hill, text="偷渡半山8")
        self._stow_tab_index = notebook.index(tab_stow)
        self.stowaway_panel = None
        self.stowaway2_panel = None
        self._notebook = notebook

        ttk.Label(
            tab_cmd,
            text="左侧选一条指令后点启动。只发给监视页已开启监控、且已进游戏的窗口。日志为执行中、成功或失败。",
            foreground="#666",
            wraplength=860,
        ).pack(anchor=tk.W, pady=(4, 8))

        _cfg0 = load_settings()
        self.cmd_delay_base_var = tk.StringVar(value=str(_cfg0.get("central_cmd_delay_base", 3)))
        self.cmd_delay_float_var = tk.StringVar(value=str(_cfg0.get("central_cmd_delay_float", 5)))
        delay_frm = ttk.LabelFrame(tab_cmd, text="下发间隔（秒）", padding=6)
        delay_frm.pack(fill=tk.X, pady=(0, 8))
        delay_row = ttk.Frame(delay_frm)
        delay_row.pack(fill=tk.X)
        ttk.Label(delay_row, text="基础").pack(side=tk.LEFT)
        ttk.Entry(delay_row, textvariable=self.cmd_delay_base_var, width=6).pack(
            side=tk.LEFT, padx=(4, 12)
        )
        ttk.Label(delay_row, text="浮动").pack(side=tk.LEFT)
        ttk.Entry(delay_row, textvariable=self.cmd_delay_float_var, width=6).pack(
            side=tk.LEFT, padx=(4, 12)
        )
        ttk.Label(
            delay_row,
            text="每个号依次间隔 = 基础～基础+浮动（默认 3～8）",
            foreground="#888",
        ).pack(side=tk.LEFT)
        self.cmd_delay_base_var.trace_add("write", lambda *_a: self._save_cmd_delay())
        self.cmd_delay_float_var.trace_add("write", lambda *_a: self._save_cmd_delay())

        cmd_split = ttk.Panedwindow(tab_cmd, orient=tk.HORIZONTAL)
        cmd_split.pack(fill=tk.BOTH, expand=True)
        cmd_left = ttk.Frame(cmd_split, padding=(0, 0, 8, 0))
        cmd_right = ttk.Frame(cmd_split, padding=(8, 0, 0, 0))
        cmd_split.add(cmd_left, weight=1)
        cmd_split.add(cmd_right, weight=2)

        ttk.Label(cmd_left, text="指令").pack(anchor=tk.W)
        ttk.Button(cmd_left, text="启动", command=self._start_selected_cmd).pack(
            side=tk.BOTTOM, fill=tk.X, pady=(8, 0)
        )
        self.cmd_book = ttk.Notebook(cmd_left)
        self.cmd_book.pack(fill=tk.BOTH, expand=True, pady=(4, 0))
        cmd_page_normal = ttk.Frame(self.cmd_book)
        cmd_page_risk = ttk.Frame(self.cmd_book)
        self.cmd_book.add(cmd_page_normal, text="普通")
        self.cmd_book.add(cmd_page_risk, text="慎用")
        self.cmd_list_normal = self._make_cmd_list(cmd_page_normal)
        self.cmd_list_risk = self._make_cmd_list(cmd_page_risk)
        self.cmd_book.bind("<<NotebookTabChanged>>", self._on_cmd_book_tab)
        # 第三项 True = 私有脚本：本机显示「名称(私有)」，不进傻瓜包。
        cmd_rows = [
            ("money", "自动打钱", False),
            ("daily", "做日常", False),
            ("battle_pass", "一键领取战令", False),
            ("level_gift", "领取等级礼包", False),
            ("gift_code", "领礼包码", False),
            ("junk_drop", "一键丢弃道具", False),
            ("pet_equip_compose", "一键合成宠装", False),
            ("ore_bar", "交换矿条", False),
            ("area_extract_once", "一键采集提取", False),
            ("area_delete_once", "一键采集删除", False),
            ("gather_wood", "木", False),
            ("gather_hunt", "猎", False),
            ("gather_mine", "矿", False),
            ("dojo", "百人", False),
            ("hell", "噩梦百人", False),
            ("crystal", "自动打挑战（慎用）", False),
            ("brown", "大布朗", False),
            ("pet_split", "分宠（慎用）", False),
            ("gold_pet_recycle", "队长回收金卡宠（慎用）", False),
            ("silver_pet_recycle", "队长回收银卡宠（慎用）", False),
            ("hang_nav", "挂机与传送（慎用）", False),
            ("village_warp", "村庄传送", True),
            ("baptism_prep", "洗礼预备（慎用）", False),
            ("sell_stone", "无月卡卖石头（慎用）", False),
            ("switch_captain", "切换队长（慎用）", False),
            ("hp_pool", "打开血魔池（慎用）", False),
            ("login_gate", "回登入点（慎用）", False),
            ("overlap_all", "一键重叠（慎用）", False),
            ("bag_expand", "一键开背包（慎用）", False),
            ("job_upgrade", "一键进阶（慎用）", False),
            ("guild_join", "加入公会（慎用）", False),
            ("guild_quit", "退出公会（慎用）", False),
            ("guild_sign", "公会签到（慎用）", False),
            ("flora", "治疗回城", False),
            ("auto_point", "一键加点", False),
            ("brawl", "自动报名大乱斗", False),
            ("peak_match", "自动匹配巅峰赛", True),
            ("item_transfer", "道具传递", False),
            ("item_distribute", "道具分发", False),
            ("gem6_transfer", "6级宝石传递", True),
            ("gem7_transfer", "7级宝石传递", True),
            ("karamay", "去克拉玛依", True),
            ("ninja_job", "转职忍者", True),
            ("crystal_elem", "改水晶元素", True),
            ("ninja_point", "一键忍者加点（慎用）", False),
            ("free_reset", "免费重置（慎用）", False),
            ("named_drop", "丢弃指定道具（慎用）", False),
            ("named_use", "使用指定道具（慎用）", False),
            ("month_card", "一键设置月卡（慎用）", False),
            ("pet_equip_pipe", "宠装传递合成", False),
            ("escort_battle", "一键护航战斗", False),
            ("start_enc", "开始遇敌", False),
            ("stop_enc", "停止遇敌", False),
            ("fast_punch", "一键打卡", False),
            ("switch_line", "一键换线", False),
            ("store_item", "存物品", False),
            ("save", "存钱", False),
            ("split_gold", "分钱", False),
            ("coin_box", "魔币换箱（慎用）", False),
            ("skip", "打开跳过动画", False),
            ("close", "一键关闭", False),
        ]
        self._cmd_catalog_normal = []
        self._cmd_catalog_risk = []
        for key, title, private in cmd_rows:
            if private and not INCLUDE_PRIVATE_SCRIPTS:
                continue
            shown = title + "(私有)" if private else title
            high = private or "（慎用）" in title
            catalog = self._cmd_catalog_risk if high else self._cmd_catalog_normal
            box = self.cmd_list_risk if high else self.cmd_list_normal
            catalog.append((key, shown))
            box.insert(tk.END, shown)
            if high:
                box.itemconfig(tk.END, foreground="#8B0000")
        for box in (self.cmd_list_normal, self.cmd_list_risk):
            if box.size() > 0:
                box.selection_set(0)
            box.bind("<<ListboxSelect>>", lambda _e: self._on_cmd_select())
            box.bind("<Double-Button-1>", lambda _e: self._start_selected_cmd())

        self.dojo_layer_var = tk.StringVar(value="31")
        self.switch_line_var = tk.StringVar(value="1")
        self.switch_captain_var = tk.StringVar(
            value=str(_cfg0.get("central_switch_captain") or "2")
        )
        self.bag_expand_var = tk.StringVar(
            value=str(_cfg0.get("central_bag_expand") or "40")
        )
        self.guild_id_var = tk.StringVar(
            value=str(_cfg0.get("central_guild_id") or "")
        )
        self.hell_layer_var = tk.StringVar(value="2")
        self.crystal_diff_var = tk.StringVar(value="2")
        self.item_transfer_keyword_var = tk.StringVar(
            value=str(_cfg0.get("central_item_transfer_keyword") or "五仁")
        )
        self.item_distribute_keyword_var = tk.StringVar(
            value=str(_cfg0.get("central_item_distribute_keyword") or "")
        )
        _dist_use_raw = _cfg0.get("central_item_distribute_use", False)
        if isinstance(_dist_use_raw, str):
            _dist_use_on = _dist_use_raw.strip().lower() in ("1", "true", "yes")
        else:
            _dist_use_on = bool(_dist_use_raw)
        self.item_distribute_use_var = tk.BooleanVar(value=_dist_use_on)
        self.named_item_keyword_var = tk.StringVar(
            value=str(_cfg0.get("central_named_item_keyword") or "")
        )
        self.store_item_keyword_var = tk.StringVar(
            value=str(_cfg0.get("central_store_item_keyword") or "")
        )
        self.gift_code_var = tk.StringVar(
            value=str(_cfg0.get("central_gift_code") or "")
        )
        self.trade_keyword_var = tk.StringVar(
            value=str(_cfg0.get("central_trade_keyword") or _cfg0.get("central_item_trade_keyword") or "五仁")
        )
        self.trade_stack_var = tk.StringVar(
            value=str(_cfg0.get("central_trade_stack", 20))
        )
        self.trade_from_bank_var = tk.BooleanVar(
            value=bool(_cfg0.get("central_trade_from_bank", False))
        )
        self.trade_to_bank_var = tk.BooleanVar(
            value=bool(_cfg0.get("central_trade_to_bank", False))
        )
        self.trade_lock_pos_var = tk.BooleanVar(
            value=bool(_cfg0.get("central_trade_lock_pos", False))
        )
        self.trade_add_sender_var = tk.StringVar(value="")
        self.trade_receiver_var = tk.StringVar(value="")
        self._trade_label_to_iid: dict[str, str] = {}
        # 交易对象队列：[{iid, label, name}]，与 Listbox 行一一对应
        self._trade_sender_entries: list[dict] = []
        # 分发：单给出方 → 多接收方
        self.dist_keyword_var = tk.StringVar(
            value=str(_cfg0.get("central_dist_keyword") or self.trade_keyword_var.get() or "五仁")
        )
        self.dist_stack_var = tk.StringVar(
            value=str(_cfg0.get("central_dist_stack", _cfg0.get("central_trade_stack", 20)))
        )
        self.dist_qty_var = tk.StringVar(
            value=str(_cfg0.get("central_dist_qty", 10))
        )
        self.dist_from_bank_var = tk.BooleanVar(
            value=bool(_cfg0.get("central_dist_from_bank", False))
        )
        self.dist_to_bank_var = tk.BooleanVar(
            value=bool(_cfg0.get("central_dist_to_bank", False))
        )
        self.dist_lock_pos_var = tk.BooleanVar(
            value=bool(_cfg0.get("central_dist_lock_pos", False))
        )
        self.dist_add_recv_var = tk.StringVar(value="")
        self.dist_sender_var = tk.StringVar(value="")
        self._dist_recv_entries: list[dict] = []
        self.pet_trade_lock_pos_var = tk.BooleanVar(
            value=bool(_cfg0.get("central_pet_trade_lock_pos", False))
        )
        self.pet_trade_add_sender_var = tk.StringVar(value="")
        self.pet_trade_receiver_var = tk.StringVar(value="")
        self._pet_trade_sender_entries: list[dict] = []
        self.cmd_param = ttk.Frame(cmd_left)
        self.cmd_param_label = ttk.Label(self.cmd_param, text="层数")
        self.cmd_param_label.pack(side=tk.LEFT)
        self.cmd_layer_entry = ttk.Entry(self.cmd_param, width=16)
        self.cmd_layer_entry.pack(side=tk.LEFT, padx=(6, 0))
        _store_raw = _cfg0.get("central_pet_pipe_store_high", False)
        if isinstance(_store_raw, str):
            _store_high = _store_raw.strip().lower() in ("1", "true", "yes")
        else:
            _store_high = bool(_store_raw)
        self.pet_pipe_store_var = tk.BooleanVar(value=_store_high)
        self.pet_pipe_store_check = ttk.Checkbutton(
            self.cmd_param,
            text="将3级以上宠装存入仓库",
            variable=self.pet_pipe_store_var,
            command=self._save_pet_pipe_store,
        )
        _compose_raw = _cfg0.get("central_escort_compose", False)
        if isinstance(_compose_raw, str):
            _compose_on = _compose_raw.strip().lower() in ("1", "true", "yes")
        else:
            _compose_on = bool(_compose_raw)
        self.escort_compose_var = tk.BooleanVar(value=_compose_on)
        self.escort_compose_check = ttk.Checkbutton(
            self.cmd_param,
            text="宠装自动合成",
            variable=self.escort_compose_var,
            command=self._save_escort_compose,
        )
        _repair_raw = _cfg0.get("central_month_card_repair", False)
        if isinstance(_repair_raw, str):
            _repair_on = _repair_raw.strip().lower() in ("1", "true", "yes")
        else:
            _repair_on = bool(_repair_raw)
        self.month_card_repair_var = tk.BooleanVar(value=_repair_on)
        self.month_card_repair_check = ttk.Checkbutton(
            self.cmd_param,
            text="打开自动维修",
            variable=self.month_card_repair_var,
            command=self._save_month_card_repair,
        )
        _cap_raw = _cfg0.get("central_named_use_captain", False)
        if isinstance(_cap_raw, str):
            _cap_on = _cap_raw.strip().lower() in ("1", "true", "yes")
        else:
            _cap_on = bool(_cap_raw)
        self.named_use_captain_var = tk.BooleanVar(value=_cap_on)
        self.named_use_captain_check = ttk.Checkbutton(
            self.cmd_param,
            text="队长",
            variable=self.named_use_captain_var,
            command=self._save_named_use_captain,
        )
        _store_cap_raw = _cfg0.get("central_store_item_captain", False)
        if isinstance(_store_cap_raw, str):
            _store_cap_on = _store_cap_raw.strip().lower() in ("1", "true", "yes")
        else:
            _store_cap_on = bool(_store_cap_raw)
        self.store_item_captain_var = tk.BooleanVar(value=_store_cap_on)
        self.store_item_captain_check = ttk.Checkbutton(
            self.cmd_param,
            text="队长",
            variable=self.store_item_captain_var,
            command=self._save_store_item_captain,
        )
        _claim_raw = _cfg0.get("central_guild_claim_award", False)
        if isinstance(_claim_raw, str):
            _claim_on = _claim_raw.strip().lower() in ("1", "true", "yes")
        else:
            _claim_on = bool(_claim_raw)
        self.guild_claim_var = tk.BooleanVar(value=_claim_on)
        self.guild_claim_check = ttk.Checkbutton(
            self.cmd_param,
            text="领进度奖励",
            variable=self.guild_claim_var,
            command=self._save_guild_claim,
        )
        _hammer_raw = _cfg0.get("central_bag_expand_hammer", False)
        if isinstance(_hammer_raw, str):
            _hammer_on = _hammer_raw.strip().lower() in ("1", "true", "yes")
        else:
            _hammer_on = bool(_hammer_raw)
        self.bag_expand_hammer_var = tk.BooleanVar(value=_hammer_on)
        self.bag_expand_hammer_check = ttk.Checkbutton(
            self.cmd_param,
            text="只使用锤子",
            variable=self.bag_expand_hammer_var,
            command=self._save_bag_expand_hammer,
        )
        _take_raw = _cfg0.get("central_save_gold_captain_take", False)
        if isinstance(_take_raw, str):
            _take_on = _take_raw.strip().lower() in ("1", "true", "yes")
        else:
            _take_on = bool(_take_raw)
        self.save_gold_captain_take_var = tk.BooleanVar(value=_take_on)
        self.save_gold_captain_take_check = ttk.Checkbutton(
            self.cmd_param,
            text="队长取钱",
            variable=self.save_gold_captain_take_var,
            command=self._save_save_gold_captain_take,
        )
        self.split_gold_var = tk.StringVar(
            value=str(_cfg0.get("central_split_gold") or "")
        )
        self.crystal_earth_var = tk.StringVar(value=str(_cfg0.get("central_crystal_earth") or ""))
        self.crystal_water_var = tk.StringVar(value=str(_cfg0.get("central_crystal_water") or ""))
        self.crystal_fire_var = tk.StringVar(value=str(_cfg0.get("central_crystal_fire") or ""))
        self.crystal_wind_var = tk.StringVar(value=str(_cfg0.get("central_crystal_wind") or ""))
        self.crystal_elem_frame = ttk.Frame(self.cmd_param)
        for _lab, _var in (
            ("地", self.crystal_earth_var),
            ("水", self.crystal_water_var),
            ("火", self.crystal_fire_var),
            ("风", self.crystal_wind_var),
        ):
            ttk.Label(self.crystal_elem_frame, text=_lab).pack(side=tk.LEFT, padx=(6, 0))
            ttk.Entry(self.crystal_elem_frame, width=4, textvariable=_var).pack(side=tk.LEFT)
        _box10_raw = _cfg0.get("central_coin_box_allow10", False)
        if isinstance(_box10_raw, str):
            _box10_on = _box10_raw.strip().lower() in ("1", "true", "yes")
        else:
            _box10_on = bool(_box10_raw)
        self.coin_box_allow10_var = tk.BooleanVar(value=_box10_on)
        self.coin_box_allow10_check = ttk.Checkbutton(
            self.cmd_param,
            text="换10W",
            variable=self.coin_box_allow10_var,
            command=self._save_coin_box_allow10,
        )
        self.item_distribute_use_check = ttk.Checkbutton(
            self.cmd_param,
            text="收到后使用",
            variable=self.item_distribute_use_var,
            command=self._save_item_distribute_use,
        )
        _flora_raw = _cfg0.get("central_flora_town_only", False)
        if isinstance(_flora_raw, str):
            _flora_town = _flora_raw.strip().lower() in ("1", "true", "yes")
        else:
            _flora_town = bool(_flora_raw)
        self.flora_town_only_var = tk.BooleanVar(value=_flora_town)
        self.flora_town_only_check = ttk.Checkbutton(
            self.cmd_param,
            text="仅回城",
            variable=self.flora_town_only_var,
            command=self._save_flora_town_only,
        )
        _hang_raw = _cfg0.get("central_hang_transmit", False)
        if isinstance(_hang_raw, str):
            _hang_on = _hang_raw.strip().lower() in ("1", "true", "yes")
        else:
            _hang_on = bool(_hang_raw)
        self.hang_nav_transmit_var = tk.BooleanVar(value=_hang_on)
        self.hang_nav_transmit_check = ttk.Checkbutton(
            self.cmd_param,
            text="传送",
            variable=self.hang_nav_transmit_var,
        )
        try:
            _hang_saved = int(_cfg0.get("central_hang_nav_id") or 1)
        except (TypeError, ValueError):
            _hang_saved = 1
        _hang_labels = [_hang_nav_label(row) for row in HANG_NAV_POINTS]
        _hang_index = 0
        for _i, _row in enumerate(HANG_NAV_POINTS):
            if _row[0] == _hang_saved:
                _hang_index = _i
                break
        self.hang_nav_combo = ttk.Combobox(
            self.cmd_param,
            width=18,
            state="readonly",
            values=_hang_labels,
        )
        self.hang_nav_combo.current(_hang_index)
        try:
            _village_saved = int(_cfg0.get("central_village_warp_id") or 1)
        except (TypeError, ValueError):
            _village_saved = 1
        _village_labels = [_village_warp_label(row) for row in VILLAGE_WARP_POINTS]
        _village_index = 0
        for _i, _row in enumerate(VILLAGE_WARP_POINTS):
            if _row[0] == _village_saved:
                _village_index = _i
                break
        self.village_warp_combo = ttk.Combobox(
            self.cmd_param,
            width=22,
            state="readonly",
            values=_village_labels,
        )
        self.village_warp_combo.current(_village_index)
        self.hp_pool_modes = ("全队开", "全队关", "队长开队员关")
        try:
            _hp_mode = int(_cfg0.get("central_hp_pool") or 1)
        except (TypeError, ValueError):
            _hp_mode = 1
        if _hp_mode < 1 or _hp_mode > 3:
            _hp_mode = 1
        self.hp_pool_combo = ttk.Combobox(
            self.cmd_param,
            width=16,
            state="readonly",
            values=self.hp_pool_modes,
        )
        self.hp_pool_combo.current(_hp_mode - 1)

        ttk.Label(cmd_right, text="日志").pack(anchor=tk.W)
        self.cmd_result = tk.Text(cmd_right, wrap=tk.WORD, state=tk.DISABLED)
        self.cmd_result.pack(fill=tk.BOTH, expand=True, pady=(4, 0))
        self._set_cmd_result("尚未下发。")
        self._on_cmd_select()
        self._build_trade_tab(tab_trade)
        self._build_dist_tab(tab_dist)
        self._build_pet_trade_tab(tab_pet_trade)
        self._build_relay_tab(tab_relay)
        self._build_pet_view_tab(tab_pet_view)
        self._build_baptism_view_tab(tab_baptism)
        self._build_gold_pet_tab(tab_gold_pet)
        self._build_money_tab(tab_money)
        self.monitor = MonitorTab(tab_watch, self.root)
        self.escort_panel = EscortTab(
            tab_escort,
            self.root,
            self.monitor,
            self.cmd_delay_base_var,
            self.cmd_delay_float_var,
            self._cmd_gap_seconds,
        )
        self.shop_panel = ShopTab(
            tab_shop,
            self.root,
            self.monitor,
            self._cmd_gap_seconds,
        )
        self.card_take_panel = CardTakeTab(tab_card, self.root, self.monitor)
        self.craft_panel = CraftTab(tab_craft, self.root, self.monitor)
        if self._summon_tab is not None:
            self._build_summon_tab(self._summon_tab)
        self.nav_panel = NavTab(
            tab_nav,
            self.root,
            self._cmd_targets,
            self._cmd_gap_seconds,
            self.cmd_delay_base_var,
            self.cmd_delay_float_var,
        )
        self.skill_panel = SkillTab(
            tab_skill,
            self.root,
            self._cmd_targets,
            self._cmd_gap_seconds,
            self._skill_red_targets,
        )
        watch_ids = lambda: set(getattr(self.monitor, "_watch", set()) or set())
        self.guild_cycle_panel = GuildCycleTab(tab_guild, self.root, watch_ids)
        self.stowaway_panel = StowawayTab(self._tab_stow_ke, self.root, watch_ids)
        self.stowaway2_panel = Stowaway2Tab(self._tab_stow_hill, self.root, watch_ids)
        self._stow_book.bind("<<NotebookTabChanged>>", self._on_notebook_tab)
        notebook.bind("<<NotebookTabChanged>>", self._on_notebook_tab)

        path_frm = ttk.LabelFrame(tab_multi, text="游戏目录", padding=8)
        path_frm.pack(fill=tk.X, pady=(0, 10))
        row = ttk.Frame(path_frm)
        row.pack(fill=tk.X)
        ttk.Entry(row, textvariable=self.game_root_var).pack(side=tk.LEFT, fill=tk.X, expand=True)
        ttk.Button(row, text="选择目录", command=self.pick_game_dir, width=10).pack(side=tk.LEFT, padx=(6, 0))

        batch_frm = ttk.LabelFrame(tab_multi, text="批量一键（协议驱动，需先注入精简桥接）", padding=8)
        # 升级版隐藏。登录、拉多控、召唤仍由下方「一键启动选中」和打钱页负责。
        batch_row = ttk.Frame(batch_frm)
        batch_row.pack(fill=tk.X)
        self.batch_login_btn = ttk.Button(
            batch_row,
            text="一键登录并拉取多控",
            command=self.batch_login_fetch,
            width=22,
        )
        self.batch_login_btn.pack(side=tk.LEFT, padx=(0, 8))
        self.batch_summon_btn = ttk.Button(
            batch_row,
            text="一键召唤",
            command=self.batch_summon,
            width=14,
        )
        self.batch_summon_btn.pack(side=tk.LEFT)
        self.batch_status_var = tk.StringVar(value="批量状态：就绪")
        ttk.Label(
            batch_frm,
            textvariable=self.batch_status_var,
            font=("Microsoft YaHei UI", 8),
            foreground="#888",
        ).pack(anchor=tk.W, pady=(6, 0))
        ttk.Label(
            batch_frm,
            text="「一键启动」会自动连接精简桥接并完成登录→进游戏→拉起离线多控→一键召唤（含 Tip 飘字）；"
            "下方批量按钮可按需单独触发登录/召唤，按 team≥5 协议判定聚齐（不依赖坐标）。",
            font=("Microsoft YaHei UI", 8),
            foreground="#888",
            wraplength=860,
        ).pack(anchor=tk.W, pady=(2, 0))

        acc_frm = ttk.LabelFrame(tab_multi, text="账号库", padding=8)
        acc_frm.pack(fill=tk.BOTH, expand=True)

        cols = ("label", "phone", "sec", "money", "today", "relay")
        tree_frm = ttk.Frame(acc_frm)
        tree_frm.pack(fill=tk.BOTH, expand=True)
        self.acc_tree = ttk.Treeview(tree_frm, columns=cols, show="headings", selectmode="extended")
        self.acc_tree.heading("label", text="备注")
        self.acc_tree.heading("phone", text="手机号")
        self.acc_tree.heading("sec", text="二级码")
        self.acc_tree.heading("money", text="打钱号")
        self.acc_tree.heading("today", text="今日")
        self.acc_tree.heading("relay", text="传递挑战")
        self.acc_tree.column("label", width=140, anchor=tk.W)
        self.acc_tree.column("phone", width=140, anchor=tk.W)
        self.acc_tree.column("sec", width=80, anchor=tk.CENTER)
        self.acc_tree.column("money", width=70, anchor=tk.CENTER)
        self.acc_tree.column("today", width=140, anchor=tk.W)
        self.acc_tree.column("relay", width=220, anchor=tk.W)
        acc_scroll = ttk.Scrollbar(tree_frm, orient=tk.VERTICAL, command=self.acc_tree.yview)
        self.acc_tree.configure(yscrollcommand=acc_scroll.set)
        self.acc_tree.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        acc_scroll.pack(side=tk.RIGHT, fill=tk.Y)

        # 加大行高，列表更易读
        style = ttk.Style()
        try:
            style.configure("Acc.Treeview", rowheight=32, font=("Microsoft YaHei UI", 12))
            style.configure("Acc.Treeview.Heading", font=("Microsoft YaHei UI", 12, "bold"))
            self.acc_tree.configure(style="Acc.Treeview")
        except tk.TclError:
            pass

        btn_frm = ttk.Frame(acc_frm)
        btn_frm.pack(fill=tk.X, pady=(10, 0))
        self.launch_sel_btn = ttk.Button(
            btn_frm,
            text="一键启动选中",
            command=self.launch_selected_account,
            width=16,
        )
        self.launch_sel_btn.pack(side=tk.LEFT)
        self.launch_all_btn = ttk.Button(
            btn_frm,
            text="一键启动所有",
            command=self.launch_all_accounts,
            width=16,
        )
        self.launch_all_btn.pack(side=tk.LEFT, padx=(8, 0))
        ttk.Button(btn_frm, text="批量录入", command=self.import_accounts_excel, width=12).pack(side=tk.RIGHT)
        ttk.Button(btn_frm, text="批量导出", command=self.export_accounts_excel, width=12).pack(
            side=tk.RIGHT, padx=(0, 8)
        )
        ttk.Button(
            btn_frm, text="批量改二级码", command=self.batch_edit_secondary_code, width=12
        ).pack(side=tk.RIGHT, padx=(0, 8))
        ttk.Button(btn_frm, text="录入账号", command=self.add_account, width=12).pack(side=tk.RIGHT, padx=(0, 8))
        ttk.Button(btn_frm, text="修改账号", command=self.edit_account, width=12).pack(side=tk.RIGHT, padx=(0, 8))
        ttk.Button(
            btn_frm, text="传递挑战配置", command=self.edit_relay_config, width=14
        ).pack(side=tk.RIGHT, padx=(0, 8))
        ttk.Button(btn_frm, text="删除账号", command=self.remove_account, width=12).pack(side=tk.RIGHT, padx=(0, 8))
        ttk.Button(btn_frm, text="设置打钱号", command=self.mark_money_accounts, width=12).pack(
            side=tk.LEFT, padx=(8, 0)
        )
        ttk.Button(btn_frm, text="取消打钱号", command=self.clear_money_accounts, width=12).pack(
            side=tk.LEFT, padx=(8, 0)
        )

        tile_frm = ttk.Frame(acc_frm)
        tile_frm.pack(fill=tk.X, pady=(8, 0))
        self.auto_tile_var = tk.BooleanVar(
            value=bool(load_settings().get("auto_tile_windows", False))
        )
        ttk.Checkbutton(
            tile_frm,
            text="自动分窗（批量启动后阶梯摆窗：第1个左上角，之后每次 +80,+80；第11个起右移600px；最多一次30个）",
            variable=self.auto_tile_var,
            command=self._persist_auto_tile,
        ).pack(anchor=tk.W)
        self.auto_open_helper_var = tk.BooleanVar(
            value=bool(load_settings().get("auto_open_helper", False))
        )
        ttk.Checkbutton(
            tile_frm,
            text="序章助手自动打开（一进游戏就开，再拉多控/召唤；约3秒后缩到右上角；已手动打开则跳过）",
            variable=self.auto_open_helper_var,
            command=self._persist_auto_open_helper,
        ).pack(anchor=tk.W, pady=(4, 0))

        status_bar = ttk.Frame(tab_multi)
        status_bar.pack(fill=tk.X, pady=(8, 0))
        self.status_var = tk.StringVar(value="就绪")
        self.reload_accounts()
        self.root.after(30000, self._money_midnight_tick)

    def _on_notebook_tab(self, _event=None) -> None:
        try:
            idx = self._notebook.index(self._notebook.select())
        except tk.TclError:
            return
        # 0 多开 · 1 监视 · 2 指令 · 3 交易 · 4 分发 · 5 宠装交易 · 6 宠装查看 · 7 打钱 · 8 护航 · 9 一键导航 · 10 技能管理 · 11 加签退公会 · 偷渡在后面
        self.monitor.set_active(idx == 1)
        tab_text = ""
        try:
            tab_text = self._notebook.tab(idx, "text")
        except tk.TclError:
            tab_text = ""
        if idx == 6 or tab_text in ("宠装查看", "洗礼查看"):
            self._refresh_trade_windows()
        if tab_text == "一键召唤":
            self._summon_tab_refresh()
        if tab_text == "传递挑战":
            self._refresh_trade_windows()
        if idx == 7:
            self._refresh_money_count()
        self.escort_panel.set_active(idx == 9)
        self.nav_panel.set_active(idx == 10)
        self.skill_panel.set_active(idx == 11)
        if self.guild_cycle_panel is not None:
            self.guild_cycle_panel.set_active(idx == self._guild_cycle_tab_index)
        self._sync_stow_panels(idx)

    def _set_status(self, text: str) -> None:
        self.root.after(0, lambda: self.status_var.set(text))

    def _persist_auto_tile(self) -> None:
        cfg = load_settings()
        cfg["auto_tile_windows"] = bool(self.auto_tile_var.get())
        try:
            save_settings(cfg)
        except OSError:
            pass

    def _persist_auto_open_helper(self) -> None:
        cfg = load_settings()
        cfg["auto_open_helper"] = bool(self.auto_open_helper_var.get())
        try:
            save_settings(cfg)
        except OSError:
            pass

    def _want_auto_open_helper(self) -> bool:
        try:
            return bool(self.auto_open_helper_var.get())
        except tk.TclError:
            return bool(load_settings().get("auto_open_helper", False))

    def _maybe_open_helper(self, instance_id: str, label: str) -> None:
        if not self._want_auto_open_helper():
            return
        try:
            ipc.open_helper_minimized(instance_id)
            self._set_status(f"[{label}] 已请求打开序章助手（约3秒后缩到右上角）")
        except Exception as exc:
            self._set_status(f"[{label}] 打开序章助手失败: {exc}")

    def pick_game_dir(self) -> None:
        chosen = filedialog.askdirectory(title="选择游戏根目录（含 cg37_Data）")
        if not chosen:
            return
        path = Path(chosen)
        if not (path / "cg37_Data").is_dir():
            messagebox.showerror("无效", "所选目录下没有 cg37_Data")
            return
        set_game_root(path)
        self.game_root_var.set(str(path))
        self._set_status(f"游戏目录已设为: {path}")

    def _game_root(self) -> Path:
        return Path(self.game_root_var.get().strip())

    def _bridge_is_ready(self) -> bool:
        root = self._game_root()
        if not root.is_dir():
            return False
        return is_mini_bridge_ready(root)

    def _warn_if_bridge_missing(self) -> bool:
        if self._bridge_is_ready():
            return True
        return messagebox.askyesno(
            "精简桥接未注入",
            "当前未检测到精简桥接，多开器启动后无法自动登录/召唤。\n\n"
            "请先在「序章补丁」中勾选「注入精简桥接」并应用。\n\n仍要启动游戏吗？",
        )

    def reload_accounts(self) -> None:
        for item in self.acc_tree.get_children():
            self.acc_tree.delete(item)
        today = today_text()
        for acc in load_accounts():
            sec = (acc.secondary_code or "").strip()
            rec = self.money_store.records.get(acc.id) or MoneyRecord()
            self.acc_tree.insert(
                "",
                tk.END,
                iid=acc.id,
                values=(
                    acc.label,
                    acc.phone,
                    sec if sec else "（空）",
                    "是" if rec.money else "",
                    display_status(rec, today),
                    acc.relay_summary(),
                ),
            )
        self._refresh_money_count()
        self._set_status(f"账号库共 {len(load_accounts())} 个账号")

    def _ask_secondary_code(self, *, initial: str = "", title: str = "二级码") -> str | None:
        """弹窗问二级码。返回 None=取消；空串=清空；6 位数字=有效码。"""
        raw = simpledialog.askstring(
            title,
            "二级码（6 位数字，可留空）:",
            initialvalue=initial or "",
            parent=self.root,
        )
        if raw is None:
            return None
        code, err = normalize_secondary_code(raw)
        if err:
            messagebox.showerror("二级码无效", err, parent=self.root)
            return None
        return code

    def add_account(self) -> None:
        label = simpledialog.askstring("备注", "账号备注（可选）:", parent=self.root) or ""
        phone = simpledialog.askstring("手机号", "手机号:", parent=self.root)
        if not phone:
            return
        password = simpledialog.askstring("密码", "密码:", show="*", parent=self.root)
        if password is None:
            return
        sec = self._ask_secondary_code(title="二级码")
        if sec is None:
            return
        try:
            upsert_account(
                AccountProfile.create(label, phone, password, secondary_code=sec)
            )
        except ValueError as exc:
            messagebox.showerror("录入失败", str(exc), parent=self.root)
            return
        self.reload_accounts()

    def export_accounts_excel(self) -> None:
        """批量导出当前账号。表格式与批量录入相同，导出的文件可直接再录入。"""
        try:
            from openpyxl import Workbook
            from openpyxl.styles import Alignment, Font, PatternFill
        except ImportError:
            messagebox.showerror(
                "缺少依赖",
                "需要 openpyxl 才能批量导出。\n请先执行：pip install openpyxl",
                parent=self.root,
            )
            return

        path = filedialog.asksaveasfilename(
            title="批量导出账号",
            defaultextension=".xlsx",
            filetypes=[("Excel 工作簿", "*.xlsx")],
            initialfile="中控账号批量导出.xlsx",
            parent=self.root,
        )
        if not path:
            return

        seen: set[str] = set()
        rows: list[tuple[str, str, str, str]] = []
        for acc in load_accounts():
            phone = (acc.phone or "").strip()
            if not phone or phone in seen:
                continue
            seen.add(phone)
            rows.append(
                (
                    (acc.label or phone).strip(),
                    phone,
                    acc.password or "",
                    acc.secondary_code or "",
                )
            )

        wb = Workbook()
        ws = wb.active
        ws.title = "账号"
        headers = ("备注", "手机号", "密码", "二级码")
        ws.append(list(headers))
        header_font = Font(name="微软雅黑", bold=True, color="FFFFFF")
        header_fill = PatternFill("solid", fgColor="1F4E79")
        for col, _ in enumerate(headers, start=1):
            cell = ws.cell(row=1, column=col)
            cell.font = header_font
            cell.fill = header_fill
            cell.alignment = Alignment(horizontal="center", vertical="center")
        for label, phone, password, sec in rows:
            ws.append([label, phone, password, sec])
            row_i = ws.max_row
            for col in (1, 2, 3, 4):
                cell = ws.cell(row=row_i, column=col)
                cell.number_format = "@"
                cell.alignment = Alignment(vertical="center")
        ws.column_dimensions["A"].width = 18
        ws.column_dimensions["B"].width = 18
        ws.column_dimensions["C"].width = 18
        ws.column_dimensions["D"].width = 12

        tip = wb.create_sheet("说明", 0)
        tip.column_dimensions["A"].width = 78
        tip["A1"] = "中控账号批量导出"
        tip["A1"].font = Font(name="微软雅黑", bold=True, size=14)
        tips = [
            "本文件由「批量导出」生成，可直接用多开器或中控的「批量录入」导入。",
            "1. 「账号」表列：备注、手机号、密码、二级码。表头不要改名。",
            "2. 二级码可空；填写则必须是 6 位数字。",
            "3. 手机号相同视为同一账号：已有则更新，没有则新增。",
            "4. 备注/密码/二级码与库里不一致时，以本表录入的内容为准。",
            "5. 同一文件里手机号重复时，靠后的那一行生效。",
            "6. 空行、手机号或密码为空的行会跳过。",
        ]
        for i, line in enumerate(tips, start=3):
            tip[f"A{i}"] = line

        try:
            wb.save(path)
        except OSError as exc:
            messagebox.showerror("保存失败", str(exc), parent=self.root)
            return

        self._set_status(f"已批量导出 {len(rows)} 个账号：{path}")
        messagebox.showinfo(
            "完成",
            f"已导出 {len(rows)} 个账号：\n{path}\n\n该文件可直接用于「批量录入」。",
            parent=self.root,
        )

    def import_accounts_excel(self) -> None:
        """从 Excel 批量录入账号（同手机号则更新）。"""
        try:
            from openpyxl import load_workbook
        except ImportError:
            messagebox.showerror(
                "缺少依赖",
                "需要 openpyxl 才能批量录入。\n请先执行：pip install openpyxl",
                parent=self.root,
            )
            return

        path = filedialog.askopenfilename(
            title="选择账号 Excel",
            filetypes=[("Excel 工作簿", "*.xlsx"), ("所有文件", "*.*")],
            parent=self.root,
        )
        if not path:
            return

        try:
            added, updated, skipped, errors = self._import_accounts_from_xlsx(path)
        except Exception as exc:
            messagebox.showerror("录入失败", str(exc), parent=self.root)
            return

        self.reload_accounts()
        msg = f"新增 {added}，更新 {updated}，跳过 {skipped}"
        if errors:
            detail = "\n".join(errors[:12])
            if len(errors) > 12:
                detail += f"\n…另有 {len(errors) - 12} 条"
            messagebox.showwarning("批量录入完成（有跳过）", f"{msg}\n\n{detail}", parent=self.root)
        else:
            messagebox.showinfo("批量录入完成", msg, parent=self.root)
        self._set_status(f"批量录入：{msg}")

    @staticmethod
    def _import_accounts_from_xlsx(path: str) -> tuple[int, int, int, list[str]]:
        from openpyxl import load_workbook

        wb = load_workbook(path, read_only=True, data_only=True)
        ws = None
        for name in ("账号", "accounts", "Accounts"):
            if name in wb.sheetnames:
                ws = wb[name]
                break
        if ws is None:
            ws = wb[wb.sheetnames[0]]

        rows = ws.iter_rows(values_only=True)
        try:
            header = next(rows)
        except StopIteration:
            wb.close()
            raise ValueError("Excel 为空")

        def norm(cell: object) -> str:
            if cell is None:
                return ""
            if isinstance(cell, float) and cell.is_integer():
                return str(int(cell))
            if isinstance(cell, int):
                return str(cell)
            return str(cell).strip()

        col_map: dict[str, int] = {}
        aliases = {
            "label": ("备注", "账号备注", "名称", "label", "name"),
            "phone": ("手机号", "手机", "账号", "帐号", "phone", "user", "username"),
            "password": ("密码", "password", "pwd", "pass"),
            "secondary_code": ("二级码", "二级密码", "安全锁", "secondary_code", "sec", "code"),
        }
        for idx, raw in enumerate(header or ()):
            key = norm(raw).lower()
            for field, names in aliases.items():
                if key in {n.lower() for n in names} and field not in col_map:
                    col_map[field] = idx
        if "phone" not in col_map or "password" not in col_map:
            wb.close()
            raise ValueError("表头需包含「手机号」「密码」列（备注/二级码可选）")

        existing_by_phone: dict[str, AccountProfile] = {}
        for acc in load_accounts():
            phone_key = (acc.phone or "").strip()
            if phone_key and phone_key not in existing_by_phone:
                existing_by_phone[phone_key] = acc
        pending: dict[str, tuple[str, str, str, bool]] = {}
        added = updated = skipped = 0
        errors: list[str] = []
        for row_i, row in enumerate(rows, start=2):
            if row is None:
                continue
            cells = list(row)
            phone = norm(cells[col_map["phone"]]) if col_map["phone"] < len(cells) else ""
            password = norm(cells[col_map["password"]]) if col_map["password"] < len(cells) else ""
            label = ""
            if "label" in col_map and col_map["label"] < len(cells):
                label = norm(cells[col_map["label"]])
            sec_raw = ""
            has_sec_col = "secondary_code" in col_map
            if has_sec_col and col_map["secondary_code"] < len(cells):
                sec_raw = norm(cells[col_map["secondary_code"]])
            if not phone and not password and not label and not sec_raw:
                continue
            if not phone or not password:
                skipped += 1
                errors.append(f"第{row_i}行：手机号或密码为空，已跳过")
                continue
            sec = ""
            if has_sec_col:
                sec, err = normalize_secondary_code(sec_raw)
                if err:
                    skipped += 1
                    errors.append(f"第{row_i}行：{err}，已跳过")
                    continue
            pending[phone] = (label, password, sec, has_sec_col)

        for phone, (label, password, sec, has_sec_col) in pending.items():
            label_use = label or phone
            if phone in existing_by_phone:
                acc = existing_by_phone[phone]
                same = (
                    acc.label == label_use
                    and acc.password == password
                    and (not has_sec_col or acc.secondary_code == sec)
                )
                if same:
                    continue
                acc.label = label_use
                acc.password = password
                if has_sec_col:
                    acc.secondary_code = sec
                upsert_account(acc)
                updated += 1
            else:
                acc = AccountProfile.create(
                    label, phone, password, secondary_code=sec if has_sec_col else ""
                )
                upsert_account(acc)
                existing_by_phone[phone] = acc
                added += 1

        wb.close()
        return added, updated, skipped, errors

    def edit_account(self) -> None:
        sel = self.acc_tree.selection()
        if not sel:
            messagebox.showwarning("未选择", "请先选择要修改的账号")
            return
        acc = next((a for a in load_accounts() if a.id == sel[0]), None)
        if acc is None:
            return
        label = simpledialog.askstring("备注", "账号备注（可选）:", initialvalue=acc.label, parent=self.root)
        if label is None:
            return
        phone = simpledialog.askstring("手机号", "手机号:", initialvalue=acc.phone, parent=self.root)
        if not phone:
            return
        password = simpledialog.askstring("密码", "密码:", initialvalue=acc.password, show="*", parent=self.root)
        if password is None:
            return
        sec = self._ask_secondary_code(
            initial=acc.secondary_code or "", title="二级码"
        )
        if sec is None:
            return
        acc.label = label.strip() or phone
        acc.phone = phone.strip()
        acc.password = password
        acc.secondary_code = sec
        try:
            upsert_account(acc)
        except ValueError as exc:
            messagebox.showerror("修改失败", str(exc), parent=self.root)
            return
        self.reload_accounts()

    def edit_relay_config(self) -> None:
        """多开页：给选中账号写传递挑战。多选时同一套配置写入全部选中。"""
        sel = list(self.acc_tree.selection())
        if not sel:
            messagebox.showwarning("未选择", "请先选择要配置的账号", parent=self.root)
            return
        accounts = [a for a in load_accounts() if a.id in set(sel)]
        if not accounts:
            return
        src = accounts[0]
        win = tk.Toplevel(self.root)
        win.title("传递挑战配置")
        win.transient(self.root)
        win.grab_set()
        body = ttk.Frame(win, padding=12)
        body.pack(fill=tk.BOTH, expand=True)
        if len(accounts) == 1:
            head = f"{src.label}  {src.phone}"
        else:
            head = f"同一套配置写入选中的 {len(accounts)} 个账号，初始值取第一个"
        ttk.Label(body, text=head, wraplength=480).grid(
            row=0, column=0, columnspan=3, sticky=tk.W
        )
        ttk.Label(
            body,
            text=(
                "默认只打百人和噩梦百人。"
                "水晶之地难度 1–7，默认 6。"
                "声望之城难度 1–7，默认 6。"
                "宝石圣域难度 1–7，默认 7。"
                "魔域幻境难度 1–3，默认 3。这四项默认不挑战。"
            ),
            foreground="#666",
            wraplength=480,
        ).grid(row=1, column=0, columnspan=3, sticky=tk.W, pady=(4, 10))

        dojo_on = tk.BooleanVar(value=bool(src.relay_dojo))
        dojo_layer = tk.StringVar(value=str(src.relay_dojo_layer))
        hell_on = tk.BooleanVar(value=bool(src.relay_hell))
        hell_layer = tk.StringVar(value=str(src.relay_hell_layer))
        crystal_on = tk.BooleanVar(value=bool(src.relay_crystal))
        crystal_diff = tk.StringVar(value=str(src.relay_crystal_diff))
        fame_on = tk.BooleanVar(value=bool(src.relay_fame))
        fame_diff = tk.StringVar(value=str(src.relay_fame_diff))
        gem_on = tk.BooleanVar(value=bool(src.relay_gem))
        gem_diff = tk.StringVar(value=str(src.relay_gem_diff))
        illusion_on = tk.BooleanVar(value=bool(src.relay_illusion))
        illusion_diff = tk.StringVar(value=str(src.relay_illusion_diff))
        rows = (
            (2, "百人", dojo_on, "层数", dojo_layer),
            (3, "噩梦百人", hell_on, "层数", hell_layer),
            (4, "挑战-水晶之地", crystal_on, "难度", crystal_diff),
            (5, "挑战-声望之城", fame_on, "难度", fame_diff),
            (6, "挑战-宝石圣域", gem_on, "难度", gem_diff),
            (7, "挑战-魔域幻境", illusion_on, "难度", illusion_diff),
        )
        for row, name, flag, kind, value in rows:
            ttk.Checkbutton(body, text=name, variable=flag).grid(
                row=row, column=0, sticky=tk.W, pady=3
            )
            ttk.Label(body, text=kind).grid(row=row, column=1, sticky=tk.E, padx=(16, 4))
            ttk.Entry(body, textvariable=value, width=8).grid(row=row, column=2, sticky=tk.W)

        def apply_defaults() -> None:
            dojo_on.set(True)
            dojo_layer.set(str(RELAY_DOJO_LAYER_DEFAULT))
            hell_on.set(True)
            hell_layer.set(str(RELAY_HELL_LAYER_DEFAULT))
            crystal_on.set(False)
            crystal_diff.set(str(RELAY_CRYSTAL_DIFF_DEFAULT))
            fame_on.set(False)
            fame_diff.set(str(RELAY_FAME_DIFF_DEFAULT))
            gem_on.set(False)
            gem_diff.set(str(RELAY_GEM_DIFF_DEFAULT))
            illusion_on.set(False)
            illusion_diff.set(str(RELAY_ILLUSION_DIFF_DEFAULT))

        def save() -> None:
            specs = (
                ("百人层数", dojo_layer, 1, RELAY_DOJO_LAYER_MAX),
                ("噩梦百人层数", hell_layer, 1, RELAY_HELL_LAYER_MAX),
                ("水晶之地难度", crystal_diff, 1, RELAY_CRYSTAL_DIFF_MAX),
                ("声望之城难度", fame_diff, 1, RELAY_FAME_DIFF_MAX),
                ("宝石圣域难度", gem_diff, 1, RELAY_GEM_DIFF_MAX),
                ("魔域幻境难度", illusion_diff, 1, RELAY_ILLUSION_DIFF_MAX),
            )
            parsed: list[int] = []
            for title, var, lo, hi in specs:
                raw = (var.get() or "").strip()
                if not raw.isdigit():
                    messagebox.showerror(
                        "配置无效", f"{title}须为 {lo}–{hi} 的整数", parent=win
                    )
                    return
                n = int(raw)
                if n < lo or n > hi:
                    messagebox.showerror(
                        "配置无效", f"{title}须为 {lo}–{hi} 的整数", parent=win
                    )
                    return
                parsed.append(n)
            for acc in accounts:
                acc.relay_dojo = bool(dojo_on.get())
                acc.relay_dojo_layer = parsed[0]
                acc.relay_hell = bool(hell_on.get())
                acc.relay_hell_layer = parsed[1]
                acc.relay_crystal = bool(crystal_on.get())
                acc.relay_crystal_diff = parsed[2]
                acc.relay_fame = bool(fame_on.get())
                acc.relay_fame_diff = parsed[3]
                acc.relay_gem = bool(gem_on.get())
                acc.relay_gem_diff = parsed[4]
                acc.relay_illusion = bool(illusion_on.get())
                acc.relay_illusion_diff = parsed[5]
                try:
                    upsert_account(acc)
                except ValueError as exc:
                    messagebox.showerror("保存失败", str(exc), parent=win)
                    return
            self.reload_accounts()
            for acc in accounts:
                if self.acc_tree.exists(acc.id):
                    self.acc_tree.selection_add(acc.id)
            self._relay_paint_status()
            win.destroy()

        btns = ttk.Frame(body)
        btns.grid(row=7, column=0, columnspan=3, sticky=tk.E, pady=(12, 0))
        ttk.Button(btns, text="恢复默认", command=apply_defaults, width=10).pack(side=tk.LEFT)
        ttk.Button(btns, text="保存", command=save, width=8).pack(side=tk.LEFT, padx=(8, 0))
        ttk.Button(btns, text="取消", command=win.destroy, width=8).pack(side=tk.LEFT, padx=(8, 0))
        win.resizable(False, False)

    def batch_edit_secondary_code(self) -> None:
        """批量改二级码：有选中则改选中，否则改全部。"""
        sel = list(self.acc_tree.selection())
        accounts = load_accounts()
        if sel:
            targets = [a for a in accounts if a.id in sel]
            scope = f"选中的 {len(targets)} 个账号"
        else:
            targets = list(accounts)
            scope = f"全部 {len(targets)} 个账号"
        if not targets:
            messagebox.showwarning("无账号", "账号库为空。", parent=self.root)
            return
        sec = self._ask_secondary_code(title="批量改二级码")
        if sec is None:
            return
        tip = "将写入二级码「" + (sec if sec else "（空）") + "」到" + scope + "？"
        if not messagebox.askyesno("确认批量改二级码", tip, parent=self.root):
            return
        n = 0
        for acc in targets:
            acc.secondary_code = sec
            upsert_account(acc)
            n += 1
        self.reload_accounts()
        self._set_status(f"已批量改二级码 {n} 个账号")
        messagebox.showinfo("完成", f"已更新 {n} 个账号的二级码。", parent=self.root)

    def remove_account(self) -> None:
        sel = list(self.acc_tree.selection())
        if not sel:
            messagebox.showwarning("未选择", "请先选择要删除的账号")
            return
        accounts = load_accounts()
        by_id = {a.id: a for a in accounts}
        chosen = [by_id[i] for i in sel if i in by_id]
        if not chosen:
            return
        if len(chosen) == 1:
            tip = "删除账号「" + (chosen[0].label or chosen[0].phone or chosen[0].id) + "」？"
        else:
            names = "\n".join((a.label or a.phone or a.id) for a in chosen[:12])
            extra = "" if len(chosen) <= 12 else ("\n…等共 " + str(len(chosen)) + " 个")
            tip = "删除选中的 " + str(len(chosen)) + " 个账号？\n" + names + extra
        if not messagebox.askyesno("确认", tip, parent=self.root):
            return
        drop = {a.id for a in chosen}
        save_accounts([a for a in accounts if a.id not in drop])
        self.money_store.drop(drop)
        self.reload_accounts()
        self._set_status("已删除 " + str(len(chosen)) + " 个账号")

    def launch_selected_account(self) -> None:
        sel = self.acc_tree.selection()
        if not sel:
            messagebox.showwarning("未选择", "请先选择账号")
            return
        if not self._warn_if_bridge_missing():
            return
        accounts = load_accounts()
        by_id = {a.id: a for a in accounts}
        chosen = [by_id[i] for i in sel if i in by_id]
        if not chosen:
            return
        self._launch_staggered(chosen, "启动选中")

    def launch_all_accounts(self) -> None:
        accounts = load_accounts()
        if not accounts:
            messagebox.showwarning("无账号", "账号库为空，请先录入账号。")
            return
        if not self._warn_if_bridge_missing():
            return
        self._launch_staggered(accounts, "一键启动所有")

    # --- 逐个启动（间隔 10 秒，避免同时初始化黑屏） ---

    LAUNCH_GAP_SEC = 10

    def _launch_staggered(self, accounts: list[AccountProfile], label: str) -> None:
        """按账号库顺序逐个启动，每个间隔 LAUNCH_GAP_SEC 秒，避免多开同时初始化黑屏。"""
        tile = bool(self.auto_tile_var.get())
        chosen = list(accounts)
        if tile and len(chosen) > TILE_MAX_WINDOWS:
            extra = len(chosen) - TILE_MAX_WINDOWS
            if not messagebox.askyesno(
                "自动分窗",
                f"自动分窗一次最多开 {TILE_MAX_WINDOWS} 个窗口。\n"
                f"当前选了 {len(chosen)} 个，将只启动前 {TILE_MAX_WINDOWS} 个（跳过 {extra} 个）。\n\n继续？",
            ):
                return
            chosen = chosen[:TILE_MAX_WINDOWS]
        threading.Thread(
            target=self._launch_staggered_worker,
            args=(chosen, label, tile),
            daemon=True,
        ).start()

    def _place_tiled_window(self, pid: int, slot: int, name: str) -> None:
        x, y = _tile_xy(slot)
        hwnd = _wait_hwnd_for_pid(pid)
        if not hwnd:
            self._set_status(f"[{name}] 窗口未出现，跳过分窗 ({x},{y})")
            return
        moved = _move_window(hwnd, x, y)
        # Unity 启动画面关掉后会换主窗口，再摆几次以免弹回默认位置
        for _ in range(4):
            time.sleep(1.2)
            again = _find_hwnd_for_pid(pid)
            if again:
                hwnd = again
                moved = _move_window(hwnd, x, y) or moved
        if moved:
            self._set_status(f"[{name}] 已分窗到 ({x},{y})")
        else:
            self._set_status(f"[{name}] 分窗失败 ({x},{y})")

    def _launch_staggered_worker(
        self, accounts: list[AccountProfile], label: str, tile: bool
    ) -> None:
        ok = 0
        errors: list[str] = []
        total = len(accounts)
        for idx, acc in enumerate(accounts, start=1):
            name = acc.label or acc.phone
            try:
                inst = launch_game(self._game_root())
                self.instances.append(inst)
                threading.Thread(
                    target=self._auto_workflow,
                    args=(inst.instance_id, acc.phone, acc.password, name),
                    daemon=True,
                ).start()
                ok += 1
                self._set_status(f"{label}进行中：{name}（{idx}/{total}）已启动")
                if tile:
                    self._place_tiled_window(inst.pid, idx - 1, name)
            except Exception as exc:
                errors.append(f"{name}: {exc}")

            if idx < total:
                self._set_status(f"{label}进行中：{idx}/{total} 已启动，{self.LAUNCH_GAP_SEC}秒后启动下一个…")
                time.sleep(self.LAUNCH_GAP_SEC)

        tile_part = "，已自动分窗" if tile else ""
        summary = f"{label}完成：成功 {ok}/{total}（已自动进入登录→拉多控→召唤流程，逐个间隔{self.LAUNCH_GAP_SEC}秒{tile_part}）"
        if errors:
            summary += "\n" + "\n".join(errors[:10])
        self._set_status(summary)
        if errors or label == "一键启动所有":
            self.root.after(0, lambda: messagebox.showwarning(label, summary, parent=self.root))

    def _auto_workflow(self, instance_id: str, phone: str, password: str, label: str) -> None:
        """启动后后台自动走精简桥接 workflow_step1：等桥接→登录→进游戏→拉多控→一键召唤。"""
        try:
            self._set_status(f"[{label}] 等待精简桥接连接…")
            if not ipc.wait_for_bridge(instance_id, timeout=240):
                self._set_status(f"[{label}] 桥接连接超时（未注入精简桥接？）")
                return
            self._set_status(f"[{label}] 桥接已连接，自动登录/开助手/拉多控/召唤…")
            ipc.workflow_step1_five_chars(
                instance_id,
                phone,
                password,
                open_helper=self._want_auto_open_helper(),
            )
            ok, msg = ipc.wait_workflow_done(instance_id, timeout=600)
            if ok:
                self._set_status(f"[{label}] 流程完成")
                self.root.after(0, lambda iid=instance_id: self.monitor.watch_once(iid))
            else:
                self._set_status(f"[{label}] 流程失败: {msg}")
        except Exception as exc:
            self._set_status(f"[{label}] 异常: {type(exc).__name__}: {exc}")

    # --- 批量一键（协议驱动，靠 bridge 命令与 team/multi_ready 判定） ---

    def _live_bridge_instances(self) -> list[str]:
        """返回当前有桥接心跳的实例 ID（按 PID 稳定排序）。"""
        rows = ipc.list_instance_snapshots()
        live = [r for r in rows if r.get("alive")]
        live.sort(key=lambda r: r.get("pid_txt") or 0)
        return [r["instance_id"] for r in live]

    def _set_cmd_result(self, text: str) -> None:
        box = getattr(self, "cmd_result", None)
        if box is None:
            return
        box.config(state=tk.NORMAL)
        box.delete("1.0", tk.END)
        box.insert(tk.END, text)
        box.config(state=tk.DISABLED)

    def _cmd_targets(self) -> list[tuple[str, str]]:
        """已开启监控、在线且已进游戏的窗口：(instance_id, 角色名)。"""
        watch = set(getattr(self.monitor, "_watch", set()) or set())
        rows = [r for r in ipc.list_instance_snapshots() if r.get("alive")]
        targets = []
        for row in rows:
            if row["instance_id"] not in watch:
                continue
            if self._money_window_blocked(row["instance_id"]):
                continue
            st = row.get("state") or {}
            if st.get("phase") != "in_game":
                continue
            overview = str(st.get("overview") or "")
            name = ""
            lines = overview.splitlines()
            for i, line in enumerate(lines):
                if line.strip() == "【队长】" and i + 1 < len(lines) and lines[i + 1].startswith("名称:"):
                    name = lines[i + 1].split(":", 1)[-1].strip()
                    break
            targets.append((row["instance_id"], name or row["instance_id"]))
        return targets

    def _skill_red_targets(self) -> list[tuple[str, str]]:
        """VIP 只写监视页里的红色窗口，黄窗不写。"""
        return [(iid, name or iid) for iid, name, _pid in list_red_targets(self.monitor)]

    def close_watched(self) -> None:
        """正在运行的监控窗口先一键断线，5 秒后关掉这些游戏窗口。"""
        watch = set(getattr(self.monitor, "_watch", set()) or set())
        running = {pid for pid, _exe in find_game_processes()}
        seen: set[int] = set()
        rows = []
        for row in ipc.list_instance_snapshots():
            if row.get("instance_id") not in watch:
                continue
            if self._money_window_blocked(str(row.get("instance_id") or "")):
                continue
            pid = int(row.get("pid_txt") or 0)
            if pid <= 0 or pid not in running or pid in seen:
                continue
            seen.add(pid)
            rows.append(row)
        if not rows:
            messagebox.showwarning("没有窗口", "没有正在运行的监控窗口。", parent=self.root)
            return
        if not messagebox.askyesno(
            "一键关闭",
            f"给 {len(rows)} 个正在运行的监控窗口发一键断线，5 秒后关闭这些窗口。继续？",
            parent=self.root,
        ):
            return

        self._cmd_gen = getattr(self, "_cmd_gen", 0) + 1
        self._set_cmd_result("正在给 " + str(len(rows)) + " 个监控窗口发一键断线…")

        def work() -> None:
            lines_out = []
            targets = []
            for row in rows:
                iid = row["instance_id"]
                pid = int(row.get("pid_txt") or 0)
                name = _snapshot_caption(row)
                targets.append((iid, pid, name))
                if not row.get("alive"):
                    lines_out.append("失败 " + name + "：桥接不在线，仍会在 5 秒后关闭窗口")
                    continue
                req = ipc.send_command(iid, "disconnect")
                ok, ack = ipc.wait_ack(iid, req, timeout=8)
                msg = str((ack or {}).get("msg") or "")
                if not msg:
                    msg = "无应答" if not ok else "已断线"
                mark = "成功 " if ok and msg.startswith("已断线") else "失败 "
                lines_out.append(mark + name + "：" + msg)

            def paint_wait() -> None:
                self._set_cmd_result("\n".join(lines_out) + "\n\n5 秒后关闭窗口…")

            self.root.after(0, paint_wait)
            time.sleep(5)
            closed_ids = []
            close_lines = []
            for iid, pid, name in targets:
                gone, detail = _kill_game_pid(pid)
                close_lines.append(name + "：" + detail)
                if gone:
                    closed_ids.append(iid)

            def paint_done() -> None:
                if closed_ids:
                    self.monitor.unwatch(closed_ids)
                self._set_cmd_result("\n".join(lines_out + [""] + close_lines))

            self.root.after(0, paint_done)

        threading.Thread(target=work, name="close-watched", daemon=True).start()

    def _parse_layer(self, var: tk.StringVar, label: str) -> int | None:
        raw = str(var.get() or "").strip()
        try:
            layer = int(raw)
        except ValueError:
            layer = 0
        if layer < 1:
            messagebox.showwarning("层数无效", label + "必须是大于 0 的整数。", parent=self.root)
            return None
        return layer

    def _parse_cmd_delay(self) -> tuple[float, float]:
        """返回 (基础秒, 浮动秒)，非法输入回落默认 3 / 5。"""
        try:
            base = float(str(self.cmd_delay_base_var.get() or "").strip())
        except ValueError:
            base = 3.0
        try:
            span = float(str(self.cmd_delay_float_var.get() or "").strip())
        except ValueError:
            span = 5.0
        if base < 0:
            base = 0.0
        if span < 0:
            span = 0.0
        return base, span

    def _save_cmd_delay(self) -> None:
        base, span = self._parse_cmd_delay()
        cfg = load_settings()
        cfg["central_cmd_delay_base"] = base
        cfg["central_cmd_delay_float"] = span
        try:
            save_settings(cfg)
        except OSError:
            pass

    def _cmd_gap_seconds(self) -> float:
        base, span = self._parse_cmd_delay()
        if span <= 0:
            return base
        return random.uniform(base, base + span)

    def _broadcast_script(
        self,
        title: str,
        cmd: str,
        params: dict | None = None,
        instant: bool = False,
        params_for=None,
    ) -> None:
        """下发指令。已启动记执行中，再等脚本最终结果。instant 为当场成功或失败，不再等待。"""
        targets = self._cmd_targets()
        if not targets:
            messagebox.showwarning("没有窗口", "没有已开启监控、且已进游戏的窗口。", parent=self.root)
            return

        self._save_cmd_delay()
        base, span = self._parse_cmd_delay()
        self._cmd_gen = getattr(self, "_cmd_gen", 0) + 1
        gen = self._cmd_gen
        gap_hint = f"{base:g}～{base + span:g}" if span > 0 else f"{base:g}"
        self._set_cmd_result(
            "正在下发" + title + "，共 " + str(len(targets))
            + " 个窗口，间隔 " + gap_hint + " 秒…"
        )

        def work() -> None:
            lines_out = []
            waiting = []

            def paint_partial() -> None:
                if gen != self._cmd_gen:
                    return
                self._set_cmd_result("\n".join(lines_out) if lines_out else "…")

            def paint() -> None:
                if gen != self._cmd_gen:
                    return
                self._set_cmd_result("\n".join(lines_out))

            for i, (iid, name) in enumerate(targets):
                if i > 0:
                    gap = self._cmd_gap_seconds()
                    lines_out.append("间隔 " + f"{gap:.1f}" + " 秒后再发 " + name + "…")
                    self.root.after(0, paint_partial)
                    time.sleep(gap)
                    if lines_out and lines_out[-1].startswith("间隔 "):
                        lines_out.pop()
                before = ipc.read_state(iid) or {}
                before_unix = int(before.get("ctrl_unix") or 0)
                before_msg = str(before.get("ctrl_msg") or "").strip()
                use = params
                if params_for is not None:
                    use, err = params_for(iid)
                    if use is None:
                        lines_out.append("失败 " + name + "：" + (err or "参数无效"))
                        self.root.after(0, paint_partial)
                        continue
                req = ipc.send_command(iid, cmd, **(use or {}))
                ok, ack = ipc.wait_ack(iid, req, timeout=8)
                msg = str((ack or {}).get("msg") or "")
                if not msg:
                    msg = "无应答" if not ok else "已启动"
                if instant:
                    # 桥接以「已…」开头表示当场成功（已打开/已忽略/已加点/已打卡/已开始遇敌 等）
                    good = ok and msg.startswith("已")
                    lines_out.append(("成功 " if good else "失败 ") + name + "：" + msg)
                    self.root.after(0, paint_partial)
                    continue
                started = ok and msg.startswith("已启动")
                if started:
                    lines_out.append("执行中 " + name + "：" + msg)
                    waiting.append({
                        "iid": iid,
                        "name": name,
                        "before": before_unix,
                        "before_msg": before_msg,
                        "idx": len(lines_out) - 1,
                        "miss": 0,
                    })
                else:
                    lines_out.append("失败 " + name + "：" + msg)
                self.root.after(0, paint_partial)

            self.root.after(0, paint)
            while waiting:
                if gen != self._cmd_gen:
                    return
                time.sleep(1.0)
                still = []
                changed = False
                for item in waiting:
                    iid = item["iid"]
                    if not ipc.bridge_alive(iid):
                        item["miss"] = int(item["miss"]) + 1
                        if item["miss"] >= 20:
                            lines_out[item["idx"]] = "失败 " + item["name"] + "：窗口离线"
                            changed = True
                            continue
                        still.append(item)
                        continue
                    item["miss"] = 0
                    st = ipc.read_state(iid) or {}
                    unix = int(st.get("ctrl_unix") or 0)
                    cmsg = str(st.get("ctrl_msg") or "").strip()
                    newer = unix > item["before"] or (
                        unix == item["before"] and cmsg != item["before_msg"]
                    )
                    if newer and cmsg and not cmsg.startswith("进行中"):
                        mark = "成功 " if st.get("ctrl_ok") else "失败 "
                        lines_out[item["idx"]] = mark + item["name"] + "：" + cmsg
                        changed = True
                    else:
                        still.append(item)
                waiting = still
                if changed:
                    self.root.after(0, paint)

        threading.Thread(target=work, name="cmd-" + cmd, daemon=True).start()

    def _make_cmd_list(self, parent: ttk.Frame) -> tk.Listbox:
        wrap = ttk.Frame(parent)
        wrap.pack(fill=tk.BOTH, expand=True)
        box = tk.Listbox(
            wrap,
            exportselection=False,
            activestyle="dotbox",
            font=("Microsoft YaHei UI", 11),
        )
        scroll = ttk.Scrollbar(wrap, orient=tk.VERTICAL, command=box.yview)
        box.configure(yscrollcommand=scroll.set)
        box.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        scroll.pack(side=tk.RIGHT, fill=tk.Y)
        return box

    def _on_cmd_book_tab(self, _event=None) -> None:
        if not hasattr(self, "cmd_param"):
            return
        self._on_cmd_select()

    def _current_cmd_page(self) -> tuple[tk.Listbox, list]:
        try:
            current = int(self.cmd_book.index(self.cmd_book.select()))
        except tk.TclError:
            current = 0
        if current == 1:
            return self.cmd_list_risk, self._cmd_catalog_risk
        return self.cmd_list_normal, self._cmd_catalog_normal

    def _selected_cmd_key(self) -> str:
        box, catalog = self._current_cmd_page()
        sel = box.curselection()
        if not sel:
            return ""
        idx = int(sel[0])
        if idx < 0 or idx >= len(catalog):
            return ""
        return catalog[idx][0]

    def _restore_cmd_entry_widgets(self) -> None:
        self.crystal_elem_frame.pack_forget()
        self.pet_pipe_store_check.pack_forget()
        self.escort_compose_check.pack_forget()
        self.month_card_repair_check.pack_forget()
        self.named_use_captain_check.pack_forget()
        self.store_item_captain_check.pack_forget()
        self.guild_claim_check.pack_forget()
        self.bag_expand_hammer_check.pack_forget()
        self.save_gold_captain_take_check.pack_forget()
        self.coin_box_allow10_check.pack_forget()
        self.item_distribute_use_check.pack_forget()
        self.flora_town_only_check.pack_forget()
        self.hang_nav_combo.pack_forget()
        self.hang_nav_transmit_check.pack_forget()
        self.village_warp_combo.pack_forget()
        self.hp_pool_combo.pack_forget()
        if not self.cmd_param_label.winfo_ismapped():
            self.cmd_param_label.pack(side=tk.LEFT)
        if not self.cmd_layer_entry.winfo_ismapped():
            self.cmd_layer_entry.pack(side=tk.LEFT, padx=(6, 0))

    def _save_pet_pipe_store(self) -> None:
        cfg = load_settings()
        cfg["central_pet_pipe_store_high"] = bool(self.pet_pipe_store_var.get())
        try:
            save_settings(cfg)
        except OSError:
            pass

    def _save_escort_compose(self) -> None:
        cfg = load_settings()
        cfg["central_escort_compose"] = bool(self.escort_compose_var.get())
        try:
            save_settings(cfg)
        except OSError:
            pass

    def _save_month_card_repair(self) -> None:
        cfg = load_settings()
        cfg["central_month_card_repair"] = bool(self.month_card_repair_var.get())
        try:
            save_settings(cfg)
        except OSError:
            pass

    def _save_named_use_captain(self) -> None:
        cfg = load_settings()
        cfg["central_named_use_captain"] = bool(self.named_use_captain_var.get())
        try:
            save_settings(cfg)
        except OSError:
            pass

    def _save_store_item_captain(self) -> None:
        cfg = load_settings()
        cfg["central_store_item_captain"] = bool(self.store_item_captain_var.get())
        try:
            save_settings(cfg)
        except OSError:
            pass

    def _save_save_gold_captain_take(self) -> None:
        cfg = load_settings()
        cfg["central_save_gold_captain_take"] = bool(self.save_gold_captain_take_var.get())
        try:
            save_settings(cfg)
        except OSError:
            pass

    def _save_coin_box_allow10(self) -> None:
        cfg = load_settings()
        cfg["central_coin_box_allow10"] = bool(self.coin_box_allow10_var.get())
        try:
            save_settings(cfg)
        except OSError:
            pass

    def _save_flora_town_only(self) -> None:
        cfg = load_settings()
        cfg["central_flora_town_only"] = bool(self.flora_town_only_var.get())
        try:
            save_settings(cfg)
        except OSError:
            pass

    def _save_item_distribute_use(self) -> None:
        cfg = load_settings()
        cfg["central_item_distribute_use"] = bool(self.item_distribute_use_var.get())
        try:
            save_settings(cfg)
        except OSError:
            pass

    def _on_cmd_select(self) -> None:
        self._restore_cmd_entry_widgets()
        key = self._selected_cmd_key()
        if key == "dojo":
            self.cmd_param_label.configure(text="百人层数")
            self.cmd_layer_entry.configure(textvariable=self.dojo_layer_var)
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "hell":
            self.cmd_param_label.configure(text="噩梦层数")
            self.cmd_layer_entry.configure(textvariable=self.hell_layer_var)
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "crystal":
            self.cmd_param_label.configure(text="难度(1-6)")
            self.cmd_layer_entry.configure(textvariable=self.crystal_diff_var)
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "item_transfer":
            self.cmd_param_label.configure(text="道具名(含)")
            self.cmd_layer_entry.configure(textvariable=self.item_transfer_keyword_var)
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "item_distribute":
            self.cmd_param_label.configure(text="道具名(含)")
            self.cmd_layer_entry.configure(textvariable=self.item_distribute_keyword_var)
            if not self.item_distribute_use_check.winfo_ismapped():
                self.item_distribute_use_check.pack(side=tk.LEFT, padx=(8, 0))
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "gift_code":
            self.cmd_param_label.configure(text="礼包码（空=默认）")
            self.cmd_layer_entry.configure(textvariable=self.gift_code_var)
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "named_drop":
            self.cmd_param_label.configure(text="道具名(含)")
            self.cmd_layer_entry.configure(textvariable=self.named_item_keyword_var)
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "named_use":
            self.cmd_param_label.configure(text="道具名(含)")
            self.cmd_layer_entry.configure(textvariable=self.named_item_keyword_var)
            if not self.named_use_captain_check.winfo_ismapped():
                self.named_use_captain_check.pack(side=tk.LEFT, padx=(8, 0))
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "store_item":
            self.cmd_param_label.configure(text="道具名(含)")
            self.cmd_layer_entry.configure(textvariable=self.store_item_keyword_var)
            if not self.store_item_captain_check.winfo_ismapped():
                self.store_item_captain_check.pack(side=tk.LEFT, padx=(8, 0))
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "pet_equip_pipe":
            self.cmd_param_label.pack_forget()
            self.cmd_layer_entry.pack_forget()
            if not self.pet_pipe_store_check.winfo_ismapped():
                self.pet_pipe_store_check.pack(side=tk.LEFT)
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "escort_battle":
            self.cmd_param_label.pack_forget()
            self.cmd_layer_entry.pack_forget()
            if not self.escort_compose_check.winfo_ismapped():
                self.escort_compose_check.pack(side=tk.LEFT)
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "month_card":
            self.cmd_param_label.pack_forget()
            self.cmd_layer_entry.pack_forget()
            if not self.month_card_repair_check.winfo_ismapped():
                self.month_card_repair_check.pack(side=tk.LEFT)
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "hang_nav":
            self.cmd_param_label.configure(text="点位")
            self.cmd_layer_entry.pack_forget()
            if not self.hang_nav_combo.winfo_ismapped():
                self.hang_nav_combo.pack(side=tk.LEFT, padx=(6, 8))
            if not self.hang_nav_transmit_check.winfo_ismapped():
                self.hang_nav_transmit_check.pack(side=tk.LEFT)
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "village_warp":
            self.cmd_param_label.configure(text="村庄")
            self.cmd_layer_entry.pack_forget()
            if not self.village_warp_combo.winfo_ismapped():
                self.village_warp_combo.pack(side=tk.LEFT, padx=(6, 0))
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "switch_captain":
            self.cmd_param_label.configure(text="第几人")
            self.cmd_layer_entry.configure(textvariable=self.switch_captain_var)
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "bag_expand":
            self.cmd_param_label.configure(text="开到几格")
            self.cmd_layer_entry.configure(textvariable=self.bag_expand_var)
            if not self.bag_expand_hammer_check.winfo_ismapped():
                self.bag_expand_hammer_check.pack(side=tk.LEFT, padx=(8, 0))
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "guild_join":
            self.cmd_param_label.configure(text="公会ID")
            self.cmd_layer_entry.configure(textvariable=self.guild_id_var)
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "guild_sign":
            self.cmd_param_label.pack_forget()
            self.cmd_layer_entry.pack_forget()
            if not self.guild_claim_check.winfo_ismapped():
                self.guild_claim_check.pack(side=tk.LEFT)
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "hp_pool":
            self.cmd_param_label.configure(text="选项")
            self.cmd_layer_entry.pack_forget()
            if not self.hp_pool_combo.winfo_ismapped():
                self.hp_pool_combo.pack(side=tk.LEFT, padx=(6, 0))
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "switch_line":
            self.cmd_param_label.configure(text="线路")
            self.cmd_layer_entry.configure(textvariable=self.switch_line_var)
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "save":
            self.cmd_param_label.pack_forget()
            self.cmd_layer_entry.pack_forget()
            if not self.save_gold_captain_take_check.winfo_ismapped():
                self.save_gold_captain_take_check.pack(side=tk.LEFT)
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "split_gold":
            self.cmd_param_label.configure(text="每人魔币")
            self.cmd_layer_entry.configure(textvariable=self.split_gold_var)
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "crystal_elem":
            self.cmd_param_label.configure(text="地水火风")
            self.cmd_layer_entry.pack_forget()
            if not self.crystal_elem_frame.winfo_ismapped():
                self.crystal_elem_frame.pack(side=tk.LEFT, padx=(4, 0))
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "flora":
            self.cmd_param_label.pack_forget()
            self.cmd_layer_entry.pack_forget()
            if not self.flora_town_only_check.winfo_ismapped():
                self.flora_town_only_check.pack(side=tk.LEFT)
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if key == "coin_box":
            self.cmd_param_label.pack_forget()
            self.cmd_layer_entry.pack_forget()
            if not self.coin_box_allow10_check.winfo_ismapped():
                self.coin_box_allow10_check.pack(side=tk.LEFT)
            if not self.cmd_param.winfo_ismapped():
                self.cmd_param.pack(side=tk.BOTTOM, fill=tk.X, pady=(8, 0))
            return
        if self.cmd_param.winfo_ismapped():
            self.cmd_param.pack_forget()

    def _start_selected_cmd(self) -> None:
        key = self._selected_cmd_key()
        if key == "money":
            self.broadcast_money_farm()
        elif key == "daily":
            self.broadcast_daily()
        elif key == "battle_pass":
            self.broadcast_battle_pass()
        elif key == "level_gift":
            self.broadcast_level_gift()
        elif key == "gift_code":
            self.broadcast_gift_code()
        elif key == "junk_drop":
            self.broadcast_junk_drop()
        elif key == "pet_equip_compose":
            self.broadcast_pet_equip_compose()
        elif key == "ore_bar":
            self.broadcast_ore_bar()
        elif key == "area_extract_once":
            self.broadcast_area_extract_once()
        elif key == "area_delete_once":
            self.broadcast_area_delete_once()
        elif key == "gather_wood":
            self.start_area_gather(0)
        elif key == "gather_hunt":
            self.start_area_gather(1)
        elif key == "gather_mine":
            self.start_area_gather(2)
        elif key == "dojo":
            self.broadcast_dojo()
        elif key == "hell":
            self.broadcast_dojo_hell()
        elif key == "crystal":
            self.broadcast_crystal_challenge()
        elif key == "brown":
            self.broadcast_brown()
        elif key == "pet_split":
            self.broadcast_pet_split()
        elif key == "gold_pet_recycle":
            self.broadcast_gold_pet_recycle()
        elif key == "silver_pet_recycle":
            self.broadcast_silver_pet_recycle()
        elif key == "hang_nav":
            self.broadcast_hang_nav()
        elif key == "village_warp":
            self.broadcast_village_warp()
        elif key == "baptism_prep":
            self.broadcast_baptism_prep()
        elif key == "sell_stone":
            self.broadcast_sell_stone()
        elif key == "flora":
            self.broadcast_flora_heal()
        elif key == "auto_point":
            self.broadcast_auto_point()
        elif key == "brawl":
            self.broadcast_brawl_sign()
        elif key == "peak_match":
            self.broadcast_peak_match()
        elif key == "item_transfer":
            self.broadcast_item_transfer()
        elif key == "item_distribute":
            self.broadcast_item_distribute()
        elif key == "gem6_transfer":
            self.broadcast_gem6_transfer()
        elif key == "gem7_transfer":
            self.broadcast_gem7_transfer()
        elif key == "karamay":
            self.broadcast_karamay()
        elif key == "ninja_job":
            self.broadcast_ninja_job()
        elif key == "crystal_elem":
            self.broadcast_crystal_elem()
        elif key == "ninja_point":
            self.broadcast_ninja_point()
        elif key == "free_reset":
            self.broadcast_free_reset()
        elif key == "named_drop":
            self.broadcast_named_drop()
        elif key == "named_use":
            self.broadcast_named_use()
        elif key == "store_item":
            self.broadcast_store_item()
        elif key == "month_card":
            self.broadcast_month_card()
        elif key == "pet_equip_pipe":
            self.broadcast_pet_equip_pipe()
        elif key == "escort_battle":
            self.broadcast_escort_battle()
        elif key == "start_enc":
            self.broadcast_start_encounter()
        elif key == "stop_enc":
            self.broadcast_stop_encounter()
        elif key == "fast_punch":
            self.broadcast_fast_punch()
        elif key == "switch_captain":
            self.broadcast_switch_captain()
        elif key == "hp_pool":
            self.broadcast_hp_pool()
        elif key == "login_gate":
            self.broadcast_login_gate()
        elif key == "overlap_all":
            self.broadcast_overlap_all()
        elif key == "bag_expand":
            self.broadcast_bag_expand()
        elif key == "job_upgrade":
            self.broadcast_job_upgrade()
        elif key == "guild_join":
            self.broadcast_guild_join()
        elif key == "guild_quit":
            self.broadcast_guild_quit()
        elif key == "guild_sign":
            self.broadcast_guild_sign()
        elif key == "switch_line":
            self.broadcast_switch_line()
        elif key == "save":
            self.broadcast_save_gold()
        elif key == "split_gold":
            self.broadcast_split_gold()
        elif key == "coin_box":
            self.broadcast_coin_box()
        elif key == "skip":
            self.broadcast_skip_anim()
        elif key == "close":
            self.close_watched()
        else:
            messagebox.showwarning("未选择", "请先在左侧选择一条指令。", parent=self.root)

    def broadcast_money_farm(self) -> None:
        self._broadcast_script("自动打钱", "money_farm")

    def broadcast_daily(self) -> None:
        self._broadcast_script("做日常", "daily")

    def broadcast_battle_pass(self) -> None:
        self._broadcast_script("一键领取战令", "battle_pass")

    def broadcast_level_gift(self) -> None:
        self._broadcast_script("领取等级礼包", "level_gift")

    def broadcast_gift_code(self) -> None:
        code = (self.gift_code_var.get() or "").strip()
        self.gift_code_var.set(code)
        cfg = load_settings()
        cfg["central_gift_code"] = code
        try:
            save_settings(cfg)
        except OSError:
            pass
        title = "领礼包码" if code else "领默认礼包码"
        self._broadcast_script(title, "gift_code", {"code": code})

    def broadcast_junk_drop(self) -> None:
        self._broadcast_script("一键丢弃道具", "junk_drop")

    def broadcast_pet_equip_compose(self) -> None:
        self._broadcast_script("一键合成宠装", "pet_equip_compose")

    def broadcast_ore_bar(self) -> None:
        self._broadcast_script("交换矿条", "ore_bar")

    def broadcast_area_extract_once(self) -> None:
        self._broadcast_script("一键采集提取", "area_extract_once")

    def broadcast_area_delete_once(self) -> None:
        self._broadcast_script("一键采集删除", "area_delete_once")

    def broadcast_dojo(self) -> None:
        layer = self._parse_layer(self.dojo_layer_var, "百人层数")
        if layer is None:
            return
        self._broadcast_script("百人", "dojo_run", {"layer": layer})

    def broadcast_dojo_hell(self) -> None:
        layer = self._parse_layer(self.hell_layer_var, "噩梦层数")
        if layer is None:
            return
        self._broadcast_script("噩梦百人", "dojo_hell", {"layer": layer})

    def broadcast_crystal_challenge(self) -> None:
        raw = str(self.crystal_diff_var.get() or "").strip()
        try:
            difficulty = int(raw)
        except ValueError:
            difficulty = 0
        if difficulty < 1 or difficulty > 6:
            messagebox.showwarning(
                "难度无效",
                "难度必须是 1 到 6 的整数（2 = 60级）。",
                parent=self.root,
            )
            return
        self._broadcast_script(
            "自动打挑战",
            "crystal_challenge",
            {"difficulty": difficulty},
        )

    def broadcast_brown(self) -> None:
        self._broadcast_script("大布朗", "brown")

    def broadcast_pet_split(self) -> None:
        self._broadcast_script("分宠", "pet_split")

    def _confirm_card_pet_danger(self) -> bool:
        return bool(
            messagebox.askokcancel(
                "金银卡宠",
                "高危脚本，运行前请将自己的宠物存入自己的个人银行或者手动交易给其它号，避免误分解！！",
                parent=self.root,
                icon="warning",
            )
        )

    def broadcast_gold_pet_recycle(self) -> None:
        if not self._confirm_card_pet_danger():
            return
        self._broadcast_script("队长回收金卡宠", "gold_pet_recycle", {"all": True, "silver": False})

    def broadcast_silver_pet_recycle(self) -> None:
        if not self._confirm_card_pet_danger():
            return
        self._broadcast_script("队长回收银卡宠", "gold_pet_recycle", {"all": True, "silver": True})

    def broadcast_sell_stone(self) -> None:
        self._broadcast_script("无月卡卖石头", "sell_stone")

    def _hang_nav_choice(self) -> tuple:
        label = (self.hang_nav_combo.get() or "").strip()
        for row in HANG_NAV_POINTS:
            if _hang_nav_label(row) == label:
                return row
        return HANG_NAV_POINTS[0]

    def broadcast_hang_nav(self) -> None:
        row = self._hang_nav_choice()
        transmit = bool(self.hang_nav_transmit_var.get())
        cfg = load_settings()
        cfg["central_hang_nav_id"] = int(row[0])
        cfg["central_hang_transmit"] = transmit
        try:
            save_settings(cfg)
        except OSError:
            pass
        self._broadcast_script(
            "挂机与传送",
            "hang_nav",
            {
                "nav_id": int(row[0]),
                "transmit": transmit,
                "way_id": int(row[4]),
                "floor": int(row[5]),
                "x": int(row[6]),
                "y": int(row[7]),
                "name": row[1],
            },
        )

    def _village_warp_choice(self) -> tuple:
        label = (self.village_warp_combo.get() or "").strip()
        for row in VILLAGE_WARP_POINTS:
            if _village_warp_label(row) == label:
                return row
        return VILLAGE_WARP_POINTS[0]

    def broadcast_village_warp(self) -> None:
        row = self._village_warp_choice()
        cfg = load_settings()
        cfg["central_village_warp_id"] = int(row[0])
        try:
            save_settings(cfg)
        except OSError:
            pass
        self._broadcast_script(
            "村庄传送",
            "village_warp",
            {"id": int(row[0]), "island": row[1], "name": row[2]},
            instant=True,
        )

    def broadcast_baptism_prep(self) -> None:
        self._broadcast_script("洗礼预备", "baptism_prep")

    def broadcast_flora_heal(self) -> None:
        town_only = bool(self.flora_town_only_var.get())
        self._save_flora_town_only()
        title = "仅回城" if town_only else "治疗回城"
        self._broadcast_script(title, "flora_heal", {"town_only": town_only})

    def broadcast_auto_point(self) -> None:
        self._broadcast_script("一键加点", "auto_point", instant=True)

    def broadcast_brawl_sign(self) -> None:
        self._broadcast_script("自动报名大乱斗", "brawl_sign")

    def broadcast_peak_match(self) -> None:
        self._broadcast_script("自动匹配巅峰赛", "peak_match")

    def broadcast_item_transfer(self) -> None:
        keyword = (self.item_transfer_keyword_var.get() or "").strip() or "五仁"
        self.item_transfer_keyword_var.set(keyword)
        cfg = load_settings()
        cfg["central_item_transfer_keyword"] = keyword
        try:
            save_settings(cfg)
        except OSError:
            pass
        self._broadcast_script(
            "道具传递", "item_transfer", {"keyword": keyword}
        )

    def broadcast_item_distribute(self) -> None:
        keyword = (self.item_distribute_keyword_var.get() or "").strip()
        if not keyword:
            messagebox.showwarning("没有道具名", "请先填写道具名（含）。", parent=self.root)
            return
        self.item_distribute_keyword_var.set(keyword)
        use = bool(self.item_distribute_use_var.get())
        cfg = load_settings()
        cfg["central_item_distribute_keyword"] = keyword
        cfg["central_item_distribute_use"] = use
        try:
            save_settings(cfg)
        except OSError:
            pass
        self._broadcast_script(
            "道具分发", "item_distribute", {"keyword": keyword, "use": use}
        )

    def broadcast_gem6_transfer(self) -> None:
        self._broadcast_script("6级宝石传递", "gem6_transfer")

    def broadcast_gem7_transfer(self) -> None:
        self._broadcast_script("7级宝石传递", "gem7_transfer")

    def broadcast_karamay(self) -> None:
        self._broadcast_script("去克拉玛依", "karamay")

    def broadcast_ninja_job(self) -> None:
        self._broadcast_script("转职忍者", "ninja_job")

    def broadcast_ninja_point(self) -> None:
        self._broadcast_script("一键忍者加点", "ninja_point", instant=True)

    def broadcast_free_reset(self) -> None:
        self._broadcast_script("免费重置", "free_reset")

    def _named_item_keyword(self) -> str:
        keyword = (self.named_item_keyword_var.get() or "").strip()
        self.named_item_keyword_var.set(keyword)
        cfg = load_settings()
        cfg["central_named_item_keyword"] = keyword
        try:
            save_settings(cfg)
        except OSError:
            pass
        return keyword

    def broadcast_named_drop(self) -> None:
        keyword = self._named_item_keyword()
        if not keyword:
            messagebox.showwarning("没有道具名", "请先填写道具名（含）。", parent=self.root)
            return
        self._broadcast_script("丢弃指定道具（慎用）", "named_drop", {"keyword": keyword})

    def broadcast_store_item(self) -> None:
        keyword = (self.store_item_keyword_var.get() or "").strip()
        if not keyword:
            messagebox.showwarning("没有道具名", "请先填写道具名（含）。", parent=self.root)
            return
        self.store_item_keyword_var.set(keyword)
        self._save_store_item_captain()
        cfg = load_settings()
        cfg["central_store_item_keyword"] = keyword
        try:
            save_settings(cfg)
        except OSError:
            pass
        captain = bool(self.store_item_captain_var.get())
        self._broadcast_script("存物品", "store_item", {"keyword": keyword, "captain": captain})

    def broadcast_named_use(self) -> None:
        keyword = self._named_item_keyword()
        if not keyword:
            messagebox.showwarning("没有道具名", "请先填写道具名（含）。", parent=self.root)
            return
        self._save_named_use_captain()
        captain = bool(self.named_use_captain_var.get())
        self._broadcast_script(
            "使用指定道具（慎用）", "named_use", {"keyword": keyword, "captain": captain}
        )

    def broadcast_month_card(self) -> None:
        self._save_month_card_repair()
        repair = bool(self.month_card_repair_var.get())
        self._broadcast_script(
            "一键设置月卡（慎用）", "month_card", {"repair": repair}
        )

    def broadcast_pet_equip_pipe(self) -> None:
        self._save_pet_pipe_store()
        store = 1 if self.pet_pipe_store_var.get() else 0
        self._broadcast_script(
            "宠装传递合成", "pet_equip_pipe", {"store_high": store}
        )

    def _sync_stow_panels(self, idx: int) -> None:
        on = idx == self._stow_tab_index
        inner = 0
        if on:
            try:
                inner = self._stow_book.index(self._stow_book.select())
            except tk.TclError:
                inner = 0
        if self.stowaway_panel is not None:
            self.stowaway_panel.set_active(on and inner == 0)
        if self.stowaway2_panel is not None:
            self.stowaway2_panel.set_active(on and inner == 1)

    def start_area_gather(self, page: int) -> None:
        if page < 0 or page > 2:
            page = 0
        names = ("木", "猎", "矿")
        self._broadcast_script(names[page], "area_gather", {"page": page}, instant=True)

    def _build_trade_tab(self, tab: ttk.Frame) -> None:
        ttk.Label(
            tab,
            text=(
                "交易：未勾选锁定坐标时，交易对象回城点2→1000(65,73)；被交易对象（「一」）已在该点则不再回城。"
                "勾选锁定坐标后，以被交易对象坐标为准：被交易留原地，各交易对象走过去（已重合则直接开始）。"
                "交易对象可多个排队；被交易对象仅一个。"
                "每轮实际交格=min(给出方可交, 接收空格, 20)，空了/满了都会正常结束，不会卡死。"
                "全部交易：按列表顺序一个个搬完（含超银）或直到接收方满包。"
                "排队蓝底，完成白底。"
            ),
            foreground="#666",
            wraplength=900,
        ).pack(anchor=tk.W, pady=(4, 8))

        frm = ttk.LabelFrame(tab, text="交易", padding=10)
        frm.pack(fill=tk.BOTH, expand=False, pady=(0, 8))

        row1 = ttk.Frame(frm)
        row1.pack(fill=tk.X, pady=2)
        ttk.Label(row1, text="道具名称(含)", width=14).pack(side=tk.LEFT)
        ttk.Entry(row1, textvariable=self.trade_keyword_var, width=24).pack(
            side=tk.LEFT, padx=(0, 16)
        )
        ttk.Label(row1, text="背包堆叠", width=10).pack(side=tk.LEFT)
        ttk.Entry(row1, textvariable=self.trade_stack_var, width=6).pack(side=tk.LEFT)
        ttk.Label(
            row1, text="(背包每格堆叠量，默认20)", foreground="#888"
        ).pack(side=tk.LEFT, padx=(6, 0))

        mid = ttk.Frame(frm)
        mid.pack(fill=tk.BOTH, expand=True, pady=(8, 0))

        left = ttk.Frame(mid)
        left.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        ttk.Label(left, text="交易对象（可多个，排队顺序）").pack(anchor=tk.W)
        list_wrap = ttk.Frame(left)
        list_wrap.pack(fill=tk.BOTH, expand=True, pady=(4, 0))
        self.trade_sender_list = tk.Listbox(
            list_wrap,
            height=8,
            exportselection=False,
            activestyle="dotbox",
            font=("Microsoft YaHei UI", 10),
            selectmode=tk.EXTENDED,
        )
        sb = ttk.Scrollbar(list_wrap, orient=tk.VERTICAL, command=self.trade_sender_list.yview)
        self.trade_sender_list.configure(yscrollcommand=sb.set)
        self.trade_sender_list.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        sb.pack(side=tk.RIGHT, fill=tk.Y)

        add_row = ttk.Frame(left)
        add_row.pack(fill=tk.X, pady=(6, 0))
        self.trade_add_sender_cb = ttk.Combobox(
            add_row, textvariable=self.trade_add_sender_var, width=40, state="readonly"
        )
        self.trade_add_sender_cb.pack(side=tk.LEFT, fill=tk.X, expand=True)
        ttk.Button(add_row, text="加入", command=self._trade_add_sender, width=6).pack(
            side=tk.LEFT, padx=(6, 0)
        )
        ttk.Button(
            add_row, text="一键加入", command=self._trade_add_all_watched_senders, width=8
        ).pack(side=tk.LEFT, padx=(4, 0))
        ttk.Button(add_row, text="移除", command=self._trade_remove_senders, width=6).pack(
            side=tk.LEFT, padx=(4, 0)
        )

        opt_row = ttk.Frame(left)
        opt_row.pack(fill=tk.X, pady=(6, 0))
        ttk.Checkbutton(
            opt_row, text="交易对象从超银取", variable=self.trade_from_bank_var
        ).pack(side=tk.LEFT)

        right = ttk.Frame(mid, padding=(16, 0, 0, 0))
        right.pack(side=tk.LEFT, fill=tk.Y)
        ttk.Label(right, text="被交易对象（单个）").pack(anchor=tk.W)
        self.trade_receiver_cb = ttk.Combobox(
            right, textvariable=self.trade_receiver_var, width=36, state="readonly"
        )
        self.trade_receiver_cb.pack(anchor=tk.W, pady=(4, 0))
        ttk.Checkbutton(
            right, text="存入超银", variable=self.trade_to_bank_var
        ).pack(anchor=tk.W, pady=(8, 0))
        ttk.Checkbutton(
            right,
            text="锁定坐标",
            variable=self.trade_lock_pos_var,
        ).pack(anchor=tk.W, pady=(4, 0))
        ttk.Label(
            right,
            text="勾选后以被交易对象（「一」）坐标为准：交易对象走过去。",
            foreground="#888",
            wraplength=260,
            justify=tk.LEFT,
        ).pack(anchor=tk.W, pady=(2, 0))
        ttk.Label(
            right,
            text="蓝=排队等待\n白=已跑完\n黄=正在交易",
            foreground="#888",
            justify=tk.LEFT,
        ).pack(anchor=tk.W, pady=(12, 0))

        btn_row = ttk.Frame(frm)
        btn_row.pack(fill=tk.X, pady=(10, 0))
        ttk.Button(
            btn_row, text="刷新窗口列表", command=self._refresh_trade_windows, width=12
        ).pack(side=tk.LEFT)
        ttk.Button(
            btn_row, text="开始单次交易", command=self.start_single_trade, width=12
        ).pack(side=tk.LEFT, padx=(8, 0))
        ttk.Button(
            btn_row, text="全部交易", command=self.start_all_trades, width=10
        ).pack(side=tk.LEFT, padx=(8, 0))
        ttk.Button(
            btn_row, text="一键停止", command=self.stop_single_trade, width=10
        ).pack(side=tk.LEFT, padx=(8, 0))
        ttk.Label(
            btn_row, text="回城点2→1000(65,73)", foreground="#888"
        ).pack(side=tk.LEFT, padx=(16, 0))

        ttk.Label(tab, text="日志").pack(anchor=tk.W, pady=(8, 0))
        self.trade_result = tk.Text(tab, wrap=tk.WORD, state=tk.DISABLED, height=14)
        self.trade_result.pack(fill=tk.BOTH, expand=True, pady=(4, 0))
        self._set_trade_result(
            "尚未开始。刷新后把窗口加入交易对象列表，选好被交易对象，再单次或全部交易。"
        )
        self._refresh_trade_windows()

    def _scroll_log_to_end(self, w) -> None:
        """文字排完再滚。同步 see 时高度还没算出来，会停在顶上。"""
        def go() -> None:
            try:
                w.see(tk.END)
                w.yview_moveto(1.0)
            except tk.TclError:
                pass

        try:
            w.after_idle(go)
        except tk.TclError:
            pass

    def _set_trade_result(self, text: str) -> None:
        w = getattr(self, "trade_result", None)
        if w is None:
            return
        w.configure(state=tk.NORMAL)
        w.delete("1.0", tk.END)
        w.insert(tk.END, text or "")
        w.configure(state=tk.DISABLED)
        self._scroll_log_to_end(w)

    def _trade_paint_sender_row(self, index: int, status: str) -> None:
        """status: wait|run|done|idle"""
        lb = getattr(self, "trade_sender_list", None)
        if lb is None or index < 0 or index >= lb.size():
            return
        colors = {
            "wait": "#5DADE2",
            "run": "#F4D03F",
            "done": "#FFFFFF",
            "idle": "#FFFFFF",
            "fail": "#F5B7B1",
        }
        bg = colors.get(status, "#FFFFFF")
        fg = "#1A1A1A" if status != "wait" else "#0B3040"

        def apply() -> None:
            try:
                lb.itemconfigure(index, bg=bg, fg=fg)
            except tk.TclError:
                pass

        self.root.after(0, apply)

    def _trade_reset_sender_colors(self, mode: str = "wait") -> None:
        for i in range(len(self._trade_sender_entries)):
            self._trade_paint_sender_row(i, mode)

    def _refresh_trade_windows(self) -> None:
        labels: list[str] = []
        mapping: dict[str, str] = {}
        try:
            snaps = ipc.list_instance_snapshots()
        except Exception:
            snaps = []
        for s in snaps:
            iid = str(s.get("instance_id") or "")
            if not iid or not s.get("alive"):
                continue
            if self._money_window_blocked(iid):
                continue
            st = s.get("state") or {}
            if not isinstance(st, dict):
                st = {}
            name = str(st.get("name") or "").strip() or iid
            floor = st.get("floor") or 0
            x = st.get("x") or 0
            y = st.get("y") or 0
            label = f"{name}  [{iid}]  {floor}({x},{y})"
            labels.append(label)
            mapping[label] = iid
        self._trade_label_to_iid = mapping
        self.trade_add_sender_cb["values"] = labels
        self.trade_receiver_cb["values"] = labels
        if self.trade_add_sender_var.get() not in mapping:
            self.trade_add_sender_var.set(labels[0] if labels else "")
        if self.trade_receiver_var.get() not in mapping:
            # 默认不选已在交易对象列表里的
            used = {e["iid"] for e in self._trade_sender_entries}
            pick = ""
            for lab in labels:
                iid = mapping.get(lab, "")
                if iid and iid not in used:
                    pick = lab
                    break
            self.trade_receiver_var.set(pick or (labels[0] if labels else ""))
        # 刷新已加入列表的显示名（坐标可能变）
        self._trade_rebuild_sender_listbox(keep_colors=True)

        if getattr(self, "pet_trade_add_sender_cb", None) is not None:
            self.pet_trade_add_sender_cb["values"] = labels
            self.pet_trade_receiver_cb["values"] = labels
            if self.pet_trade_add_sender_var.get() not in mapping:
                self.pet_trade_add_sender_var.set(labels[0] if labels else "")
            if self.pet_trade_receiver_var.get() not in mapping:
                used_p = {e["iid"] for e in self._pet_trade_sender_entries}
                pick_p = ""
                for lab in labels:
                    iid = mapping.get(lab, "")
                    if iid and iid not in used_p:
                        pick_p = lab
                        break
                self.pet_trade_receiver_var.set(pick_p or (labels[0] if labels else ""))
            self._pet_trade_rebuild_sender_listbox(keep_colors=True)

        if getattr(self, "gold_pet_add_cb", None) is not None:
            self.gold_pet_add_cb["values"] = labels
            self.gold_pet_target_cb["values"] = labels
            if self.gold_pet_add_var.get() not in mapping:
                self.gold_pet_add_var.set(labels[0] if labels else "")
            if self.gold_pet_target_var.get() not in mapping:
                used_g = {e["iid"] for e in self._gold_pet_entries}
                pick_g = ""
                for lab in labels:
                    iid = mapping.get(lab, "")
                    if iid and iid not in used_g:
                        pick_g = lab
                        break
                self.gold_pet_target_var.set(pick_g or (labels[0] if labels else ""))

        if getattr(self, "pet_view_cb", None) is not None:
            self.pet_view_cb["values"] = labels
            if self.pet_view_var.get() not in mapping:
                self.pet_view_var.set(labels[0] if labels else "")

        if getattr(self, "baptism_view_cb", None) is not None:
            self.baptism_view_cb["values"] = labels
            if self.baptism_view_var.get() not in mapping:
                self.baptism_view_var.set(labels[0] if labels else "")

        # 分发页共用同一窗口列表
        if getattr(self, "dist_add_recv_cb", None) is not None:
            self.dist_add_recv_cb["values"] = labels
            self.dist_sender_cb["values"] = labels
            if self.dist_add_recv_var.get() not in mapping:
                self.dist_add_recv_var.set(labels[0] if labels else "")
            if self.dist_sender_var.get() not in mapping:
                used_r = {e["iid"] for e in self._dist_recv_entries}
                pick_s = ""
                for lab in labels:
                    iid = mapping.get(lab, "")
                    if iid and iid not in used_r:
                        pick_s = lab
                        break
                self.dist_sender_var.set(pick_s or (labels[0] if labels else ""))
            self._dist_rebuild_recv_listbox(keep_colors=True)

        if getattr(self, "relay_add_cb", None) is not None:
            self.relay_add_cb["values"] = labels
            self.relay_main_cb["values"] = labels
            if self.relay_add_var.get() not in mapping:
                self.relay_add_var.set(labels[0] if labels else "")
            main_label = ""
            for lab, iid in mapping.items():
                if iid == self._relay_main_iid:
                    main_label = lab
                    self._relay_main_name = lab.split("  [", 1)[0].strip() or self._relay_main_name
                    break
            if main_label:
                self.relay_main_var.set(main_label)
            elif self.relay_main_var.get() not in mapping:
                used = {e["iid"] for e in self._relay_order_entries}
                pick = ""
                for lab in labels:
                    iid = mapping.get(lab, "")
                    if iid and iid not in used:
                        pick = lab
                        break
                if not self._relay_main_iid:
                    self.relay_main_var.set(pick or (labels[0] if labels else ""))
            for entry in self._relay_order_entries:
                for lab, iid in mapping.items():
                    if iid == entry["iid"]:
                        entry["label"] = lab
                        entry["name"] = lab.split("  [", 1)[0].strip() or entry.get("name") or iid
                        break
            self._relay_rebuild_order_list()
            self._relay_paint_status()

    def _trade_rebuild_sender_listbox(self, keep_colors: bool = False) -> None:
        lb = self.trade_sender_list
        old_colors = []
        if keep_colors:
            for i in range(lb.size()):
                try:
                    old_colors.append(lb.itemcget(i, "bg"))
                except tk.TclError:
                    old_colors.append("#FFFFFF")
        lb.delete(0, tk.END)
        for e in self._trade_sender_entries:
            iid = e["iid"]
            st = ipc.read_state(iid) or {}
            name = str(st.get("name") or e.get("name") or iid)
            e["name"] = name
            floor = st.get("floor") or 0
            x = st.get("x") or 0
            y = st.get("y") or 0
            label = f"{name}  [{iid}]  {floor}({x},{y})"
            e["label"] = label
            lb.insert(tk.END, label)
        for i, bg in enumerate(old_colors):
            if i < lb.size():
                try:
                    lb.itemconfigure(i, bg=bg or "#FFFFFF")
                except tk.TclError:
                    pass

    def _trade_add_sender(self) -> None:
        lab = (self.trade_add_sender_var.get() or "").strip()
        iid = self._trade_label_to_iid.get(lab, "")
        if not iid:
            messagebox.showwarning("交易", "请先刷新并选择要加入的窗口。", parent=self.root)
            return
        recv_lab = (self.trade_receiver_var.get() or "").strip()
        recv_iid = self._trade_label_to_iid.get(recv_lab, "")
        if recv_iid and iid == recv_iid:
            messagebox.showwarning(
                "交易", "不能把被交易对象加入交易对象列表。", parent=self.root
            )
            return
        if any(e["iid"] == iid for e in self._trade_sender_entries):
            messagebox.showinfo("交易", "该窗口已在交易对象列表中。", parent=self.root)
            return
        st = ipc.read_state(iid) or {}
        name = str(st.get("name") or iid)
        self._trade_sender_entries.append({"iid": iid, "label": lab, "name": name})
        self.trade_sender_list.insert(tk.END, lab)
        idx = self.trade_sender_list.size() - 1
        self._trade_paint_sender_row(idx, "idle")

    def _trade_add_all_watched_senders(self) -> None:
        """一键加入：所有已开启监控的在线窗口，排除被交易对象和已在列表中的。"""
        self._refresh_trade_windows()
        watch = set(getattr(self.monitor, "_watch", set()) or set())
        recv_lab = (self.trade_receiver_var.get() or "").strip()
        recv_iid = self._trade_label_to_iid.get(recv_lab, "")
        have = {e["iid"] for e in self._trade_sender_entries}
        added = 0
        for lab, iid in list(self._trade_label_to_iid.items()):
            if not iid or iid not in watch:
                continue
            if recv_iid and iid == recv_iid:
                continue
            if iid in have:
                continue
            st = ipc.read_state(iid) or {}
            name = str(st.get("name") or iid)
            self._trade_sender_entries.append({"iid": iid, "label": lab, "name": name})
            self.trade_sender_list.insert(tk.END, lab)
            self._trade_paint_sender_row(self.trade_sender_list.size() - 1, "idle")
            have.add(iid)
            added += 1
        if added <= 0:
            messagebox.showinfo(
                "交易",
                "没有可加入的监控窗口（已排除被交易对象和列表中已有的）。",
                parent=self.root,
            )

    def _trade_remove_senders(self) -> None:
        sel = list(self.trade_sender_list.curselection())
        if not sel:
            messagebox.showinfo("交易", "请先在列表中选中要移除的交易对象。", parent=self.root)
            return
        for i in reversed(sel):
            if 0 <= i < len(self._trade_sender_entries):
                self._trade_sender_entries.pop(i)
            self.trade_sender_list.delete(i)

    def _save_trade_settings(self) -> None:
        cfg = load_settings()
        cfg["central_trade_keyword"] = (self.trade_keyword_var.get() or "").strip() or "五仁"
        try:
            cfg["central_trade_stack"] = max(
                1, int(str(self.trade_stack_var.get() or "20").strip())
            )
        except ValueError:
            cfg["central_trade_stack"] = 20
        cfg["central_trade_from_bank"] = bool(self.trade_from_bank_var.get())
        cfg["central_trade_to_bank"] = bool(self.trade_to_bank_var.get())
        cfg["central_trade_lock_pos"] = bool(self.trade_lock_pos_var.get())
        try:
            save_settings(cfg)
        except OSError:
            pass

    def _trade_resolve_receiver(self) -> tuple[str, str] | None:
        lab_b = (self.trade_receiver_var.get() or "").strip()
        b_iid = self._trade_label_to_iid.get(lab_b, "")
        if not b_iid:
            messagebox.showwarning("交易", "请先选择被交易对象。", parent=self.root)
            return None
        st_b = ipc.read_state(b_iid) or {}
        name_b = str(st_b.get("name") or b_iid)
        return b_iid, name_b

    def _trade_params(self) -> tuple[str, int, bool, bool] | None:
        keyword = (self.trade_keyword_var.get() or "").strip() or "五仁"
        self.trade_keyword_var.set(keyword)
        try:
            stack = max(1, int(str(self.trade_stack_var.get() or "20").strip()))
        except ValueError:
            stack = 20
            self.trade_stack_var.set("20")
        from_bank = bool(self.trade_from_bank_var.get())
        to_bank = bool(self.trade_to_bank_var.get())
        self._save_trade_settings()
        return keyword, stack, from_bank, to_bank

    def _wait_ctrl_pair(
        self,
        waiting: list[dict],
        lines: list[str],
        paint,
        gen: int,
        gen_attr: str,
        timeout: float = 120.0,
    ) -> list[dict]:
        """等待 ctrl 结果。返回已结束项（含 ok/msg）；超时项 ok=False。取消返回空列表。"""
        done: list[dict] = []
        deadline = time.time() + timeout
        while waiting and time.time() < deadline:
            if gen != getattr(self, gen_attr, 0):
                return []
            time.sleep(1.0)
            still = []
            changed = False
            for item in waiting:
                iid = item["iid"]
                if not ipc.bridge_alive(iid):
                    item["miss"] = int(item["miss"]) + 1
                    if item["miss"] >= 20:
                        lines[item["idx"]] = "失败 " + item["name"] + "：窗口离线"
                        item["ok"] = False
                        item["msg"] = "窗口离线"
                        done.append(item)
                        changed = True
                        continue
                    still.append(item)
                    continue
                item["miss"] = 0
                st = ipc.read_state(iid) or {}
                unix = int(st.get("ctrl_unix") or 0)
                cmsg = str(st.get("ctrl_msg") or "").strip()
                if unix <= int(item["before"]) or not cmsg:
                    still.append(item)
                    continue
                if cmsg.startswith("进行中"):
                    still.append(item)
                    continue
                cok = bool(st.get("ctrl_ok"))
                lines[item["idx"]] = (
                    ("成功 " if cok else "失败 ") + item["name"] + "：" + cmsg
                )
                item["ok"] = cok
                item["msg"] = cmsg
                done.append(item)
                changed = True
            waiting[:] = still
            if changed:
                self.root.after(0, paint)
        for item in waiting:
            lines[item["idx"]] = "失败 " + item["name"] + "：等待结果超时"
            item["ok"] = False
            item["msg"] = "等待结果超时"
            done.append(item)
        waiting.clear()
        self.root.after(0, paint)
        return done

    def _trade_uid_from_state(self, st: dict | None) -> str:
        """交易用本窗角色 uid：优先 main_uid（勿用队伍队长，否则接收匹配失败）。"""
        if not isinstance(st, dict):
            return ""
        return str(st.get("main_uid") or st.get("captain_uid") or "").strip()

    def _resolve_trade_secondary_code(self, iid: str) -> tuple[str | None, str]:
        """从实例 state.phone 查账号库二级码。可空；非空须 6 位。失败 (None, 原因)。"""
        st = ipc.read_state(iid) or {}
        phone = str(st.get("phone") or "").strip()
        if not phone:
            return None, "无法读取登录手机号（请确认助手/监视已上报 phone）"
        acc = find_account_by_phone(phone)
        if acc is None:
            return None, "账号库无此手机号 " + phone
        code = (acc.secondary_code or "").strip()
        if not code:
            # 空码交给游戏侧：仅当 CurrSecurityCodeFlag 需要验证时才失败
            return "", ""
        code2, err = normalize_secondary_code(code)
        if err:
            return None, err
        return code2, ""

    def _start_and_wait(
        self,
        iid: str,
        who: str,
        cmd: str,
        lines: list[str],
        paint,
        gen: int,
        *,
        timeout: float = 120.0,
        gen_attr: str = "_trade_gen",
        **params,
    ) -> tuple[bool, str]:
        before = ipc.read_state(iid) or {}
        before_unix = int(before.get("ctrl_unix") or 0)
        req = ipc.send_command(iid, cmd, **params)
        ok, ack = ipc.wait_ack(iid, req, timeout=8)
        msg = str((ack or {}).get("msg") or "")
        # 「已启动」=异步脚本；其它「已…」(已换到/已在/已探测/已存/已整理/已验证…)当场成功
        if not ok or not msg.startswith("已"):
            lines.append("失败 " + who + " " + cmd + "：" + (msg or "无应答"))
            self.root.after(0, paint)
            return False, msg
        if not msg.startswith("已启动"):
            lines.append(who + "：" + msg)
            self.root.after(0, paint)
            return True, msg
        lines.append("执行中 " + who + "：" + msg)
        idx = len(lines) - 1
        self.root.after(0, paint)
        waiting = [
            {
                "iid": iid,
                "name": who,
                "before": before_unix,
                "idx": idx,
                "miss": 0,
                "ok": False,
                "msg": "",
            }
        ]
        done = self._wait_ctrl_pair(
            waiting, lines, paint, gen, gen_attr, timeout=timeout
        )
        if not done:
            return False, "已取消"
        item = done[0]
        return bool(item.get("ok")), str(item.get("msg") or "")

    def _trade_gather_lock(
        self,
        a_iid: str,
        name_a: str,
        b_iid: str,
        name_b: str,
        lines: list[str],
        paint,
        gen: int,
        *,
        gen_attr: str = "_trade_gen",
    ) -> str:
        """stay(b) 留在原地，mover(a) 走到其当前坐标。已重合则跳过寻路。
        约定：b 永远是「一」那侧（多对一=被交易；一对多=分发者）。"""
        st_b = ipc.read_state(b_iid) or {}
        try:
            fl = int(st_b.get("floor") or 0)
            xx = int(st_b.get("x") or 0)
            yy = int(st_b.get("y") or 0)
        except (TypeError, ValueError):
            fl = xx = yy = 0
        if fl <= 0:
            lines.append("失败：读不到「一」侧坐标（" + name_b + "）")
            self.root.after(0, paint)
            return "fail"

        # 已重合：跳过寻路，避免空等
        st_a0 = ipc.read_state(a_iid) or {}
        try:
            afl = int(st_a0.get("floor") or 0)
            ax = int(st_a0.get("x") or 0)
            ay = int(st_a0.get("y") or 0)
        except (TypeError, ValueError):
            afl = ax = ay = 0
        if afl == fl and abs(ax - xx) <= 2 and abs(ay - yy) <= 2:
            lines.append(
                "锁定坐标：已重合 " + name_a + " ≈ " + name_b
                + f" {fl}({xx},{yy})，跳过寻路"
            )
            self.root.after(0, paint)
            return ""

        lines.append(
            "锁定坐标：" + name_b + f"（一）留在 {fl}({xx},{yy})，"
            + name_a + " 走过去"
        )
        self.root.after(0, paint)
        if gen != getattr(self, gen_attr, 0):
            return "cancel"

        before = ipc.read_state(a_iid) or {}
        before_unix = int(before.get("ctrl_unix") or 0)
        req = ipc.send_command(
            a_iid, "trade_goto_lock", floor=fl, x=xx, y=yy
        )
        ok, ack = ipc.wait_ack(a_iid, req, timeout=8)
        msg = str((ack or {}).get("msg") or "")
        if not ok or not msg.startswith("已启动"):
            lines.append("失败 " + name_a + " 锁定坐标：" + (msg or "无应答"))
            self.root.after(0, paint)
            return "fail"
        lines.append("执行中 " + name_a + "：" + msg)
        self.root.after(0, paint)
        waiting = [
            {
                "iid": a_iid,
                "name": name_a,
                "before": before_unix,
                "idx": len(lines) - 1,
                "miss": 0,
                "ok": False,
                "msg": "",
            }
        ]
        # 游戏侧非战斗行走 60 秒失败；战斗中不计时，墙钟放宽
        done = self._wait_ctrl_pair(
            waiting, lines, paint, gen, gen_attr, timeout=180
        )
        if not done:
            return "cancel"
        if not bool(done[0].get("ok")):
            lines.append("失败：" + name_a + " 未能到达锁定坐标")
            self.root.after(0, paint)
            return "fail"

        st = ipc.read_state(a_iid) or {}
        try:
            sfl = int(st.get("floor") or 0)
            sx = int(st.get("x") or 0)
            sy = int(st.get("y") or 0)
        except (TypeError, ValueError):
            sfl = sx = sy = 0
        if sfl != fl or abs(sx - xx) > 2 or abs(sy - yy) > 2:
            lines.append(
                "失败：" + name_a + f" 坐标不符 {sfl}({sx},{sy}) 期望{fl}({xx},{yy})"
            )
            self.root.after(0, paint)
            return "fail"
        lines.append(name_a + " 已到锁定坐标，开始交易")
        self.root.after(0, paint)
        return ""

    def _trade_at_fixed_spot(self, iid: str) -> bool:
        """非锁定集合点 1000(65,73)，两格内算已到位。"""
        st = ipc.read_state(iid) or {}
        try:
            fl = int(st.get("floor") or 0)
            xx = int(st.get("x") or 0)
            yy = int(st.get("y") or 0)
        except (TypeError, ValueError):
            return False
        return fl == 1000 and abs(xx - 65) <= 2 and abs(yy - 73) <= 2

    def _run_one_sender_trade(
        self,
        a_iid: str,
        name_a: str,
        b_iid: str,
        name_b: str,
        uid_a: str,
        uid_b: str,
        keyword: str,
        stack: int,
        from_bank: bool,
        to_bank: bool,
        lines: list[str],
        paint,
        gen: int,
        *,
        pet_equip: bool = False,
        lock_pos: bool | None = None,
        gen_attr: str = "_trade_gen",
    ) -> str:
        """跑完一个交易对象。返回 empty|full|fail|cancel。
        pet_equip：只交易身上的宠装（堆叠 1），每轮成交后接收方合成一次。"""

        def start_wait(iid, name, cmd, timeout=120.0, **params):
            return self._start_and_wait(
                iid, name, cmd, lines, paint, gen,
                timeout=timeout, gen_attr=gen_attr, **params
            )

        def gen_alive() -> bool:
            return gen == getattr(self, gen_attr, 0)

        use_lock = bool(self.trade_lock_pos_var.get()) if lock_pos is None else bool(lock_pos)

        # 首步：参与双方二级安全锁（游戏内需验证且账号库空码才失败）
        lines.append("二级验证：" + name_a + " + " + name_b)
        self.root.after(0, paint)
        for iid, name in ((a_iid, name_a), (b_iid, name_b)):
            if not gen_alive():
                return "cancel"
            code, err = self._resolve_trade_secondary_code(iid)
            if code is None:
                lines.append("失败 " + name + " 二级码：" + err)
                self.root.after(0, paint)
                return "fail"
            ok, _msg = start_wait(
                iid,
                name,
                "trade_security_verify",
                timeout=40,
                code=code or "",
            )
            if not ok:
                return "fail" if _msg != "已取消" else "cancel"

        if use_lock:
            gathered = self._trade_gather_lock(
                a_iid, name_a, b_iid, name_b, lines, paint, gen, gen_attr=gen_attr
            )
            if gathered:
                return gathered
        else:
            lines.append("集合：" + name_a + " + " + name_b + " 回城点2→1000(65,73)")
            self.root.after(0, paint)
            waiting = []
            for iid, name in ((a_iid, name_a), (b_iid, name_b)):
                if iid == b_iid and self._trade_at_fixed_spot(iid):
                    lines.append(name + " 已在交易点，跳过回城")
                    self.root.after(0, paint)
                    continue
                before = ipc.read_state(iid) or {}
                before_unix = int(before.get("ctrl_unix") or 0)
                req = ipc.send_command(iid, "trade_goto_spot")
                ok, ack = ipc.wait_ack(iid, req, timeout=8)
                msg = str((ack or {}).get("msg") or "")
                if not ok or not msg.startswith("已启动"):
                    lines.append("失败 " + name + " 集合：" + (msg or "无应答"))
                    self.root.after(0, paint)
                    return "fail"
                lines.append("执行中 " + name + "：" + msg)
                waiting.append(
                    {
                        "iid": iid,
                        "name": name,
                        "before": before_unix,
                        "idx": len(lines) - 1,
                        "miss": 0,
                        "ok": False,
                        "msg": "",
                    }
                )
            self.root.after(0, paint)
            if waiting:
                done = self._wait_ctrl_pair(
                    waiting, lines, paint, gen, gen_attr, timeout=130
                )
                if not done:
                    return "cancel"
                if not all(bool(x.get("ok")) for x in done):
                    lines.append("失败：集合未双方成功")
                    self.root.after(0, paint)
                    return "fail"
            for iid, name in ((a_iid, name_a), (b_iid, name_b)):
                st = ipc.read_state(iid) or {}
                try:
                    fl = int(st.get("floor") or 0)
                    xx = int(st.get("x") or 0)
                    yy = int(st.get("y") or 0)
                except (TypeError, ValueError):
                    fl = xx = yy = 0
                if fl != 1000 or abs(xx - 65) > 2 or abs(yy - 73) > 2:
                    lines.append(
                        "失败：" + name + f" 坐标不符 {fl}({xx},{yy}) 期望1000(65,73)"
                    )
                    self.root.after(0, paint)
                    return "fail"
            lines.append("双方已到交易点")
            self.root.after(0, paint)

        # 就位后双方切到 1 线（交易 / 分发 / 宠装交易共用本函数）
        lines.append("就位后切到1线：" + name_a + " + " + name_b)
        self.root.after(0, paint)
        for iid, name in ((a_iid, name_a), (b_iid, name_b)):
            if not gen_alive():
                return "cancel"
            ok, msg = start_wait(iid, name, "switch_line", timeout=30, line=1)
            if not ok:
                lines.append("失败 " + name + " 切1线：" + (msg or ""))
                self.root.after(0, paint)
                return "fail" if msg != "已取消" else "cancel"
            lines.append(name + " " + (msg or "已切1线"))
            self.root.after(0, paint)
        time.sleep(1.0)

        round_n = 0
        stagnant = 0
        last_sig = None
        # 上轮双方成交。超银取/存会把格数补回原样，不能据此判卡死。
        last_round_ok = False
        while True:
            if not gen_alive():
                return "cancel"
            round_n += 1
            lines.append("—— " + name_a + " 第" + str(round_n) + "轮 ——")
            self.root.after(0, paint)

            if from_bank and not pet_equip:
                ok, _msg = start_wait(
                    a_iid,
                    name_a,
                    "trade_bank_take",
                    timeout=100,
                    keyword=keyword,
                    stack=stack,
                )
                if not ok:
                    # 空仓/无货不应卡死整轮；继续探测背包里是否还有可交
                    soft = (
                        "超银空" in _msg
                        or "超银无货" in _msg
                        or "超银无回包" in _msg
                        or "超银无数据" in _msg
                        or "taken=0" in _msg
                    )
                    if soft:
                        lines.append(
                            "警告 " + name_a + " 超银取：" + (_msg or "") + "（按空仓继续）"
                        )
                        self.root.after(0, paint)
                    else:
                        return "fail" if _msg != "已取消" else "cancel"

            if pet_equip:
                req = ipc.send_command(a_iid, "pet_trade_probe")
            else:
                req = ipc.send_command(a_iid, "trade_probe", keyword=keyword)
            ok, ack = ipc.wait_ack(a_iid, req, timeout=8)
            msg = str((ack or {}).get("msg") or "")
            if not ok or not msg.startswith("已探测"):
                lines.append("失败 " + name_a + " 探测：" + (msg or "无应答"))
                self.root.after(0, paint)
                return "fail"
            n_a = 0
            try:
                part = msg.split("n=", 1)[-1].strip()
                n_a = int(part.split()[0])
            except (ValueError, IndexError):
                n_a = 0
            lines.append("探测 " + name_a + "：" + msg)

            req = ipc.send_command(b_iid, "trade_probe_empty")
            ok, ack = ipc.wait_ack(b_iid, req, timeout=8)
            msg = str((ack or {}).get("msg") or "")
            if not ok or not msg.startswith("已探测"):
                lines.append("失败 " + name_b + " 空格：" + (msg or "无应答"))
                self.root.after(0, paint)
                return "fail"
            empty_b = 0
            try:
                part = msg.split("empty=", 1)[-1].strip()
                empty_b = int(part.split()[0])
            except (ValueError, IndexError):
                empty_b = 0
            lines.append("空格 " + name_b + "：" + msg)
            self.root.after(0, paint)

            if n_a <= 0:
                lines.append(
                    "完成：" + name_a + (" 已无宠装" if pet_equip else " 已无目标道具")
                )
                self.root.after(0, paint)
                return "empty"

            if empty_b <= 0 and pet_equip:
                lines.append(name_b + " 背包已满，先合成腾空位")
                self.root.after(0, paint)
                ok, _msg = start_wait(
                    b_iid, name_b, "pet_trade_compose", timeout=300
                )
                if not ok:
                    return "fail" if _msg != "已取消" else "cancel"
                req = ipc.send_command(b_iid, "trade_probe_empty")
                ok, ack = ipc.wait_ack(b_iid, req, timeout=8)
                msg = str((ack or {}).get("msg") or "")
                try:
                    empty_b = int(msg.split("empty=", 1)[-1].strip().split()[0])
                except (ValueError, IndexError):
                    empty_b = 0
                lines.append("合成后空格 " + name_b + "：empty=" + str(empty_b))
                self.root.after(0, paint)

            if empty_b <= 0:
                if to_bank and not pet_equip:
                    ok, _msg = start_wait(
                        b_iid,
                        name_b,
                        "trade_bank_store",
                        timeout=60,
                        keyword=keyword,
                    )
                    if not ok:
                        lines.append(
                            "警告 " + name_b + " 预存超银失败：" + (_msg or "")
                            + "（按满包处理）"
                        )
                        self.root.after(0, paint)
                    else:
                        req = ipc.send_command(b_iid, "trade_probe_empty")
                        ok, ack = ipc.wait_ack(b_iid, req, timeout=8)
                        msg = str((ack or {}).get("msg") or "")
                        try:
                            empty_b = int(
                                msg.split("empty=", 1)[-1].strip().split()[0]
                            )
                        except (ValueError, IndexError):
                            empty_b = 0
                        lines.append("存后空格 " + name_b + "：empty=" + str(empty_b))
                        self.root.after(0, paint)
                if empty_b <= 0:
                    lines.append("完成：被交易对象背包已满")
                    self.root.after(0, paint)
                    return "full"

            # 给出5/空格10→交5；给出5/空格3→交3；双方再空也不超过官方 20 格
            n = min(n_a, empty_b, TRADE_ONCE_MAX)
            lines.append(
                "本轮交" + str(n) + "格 = min(给出" + str(n_a)
                + ", 空格" + str(empty_b) + ", 上限" + str(TRADE_ONCE_MAX) + ")"
            )
            self.root.after(0, paint)
            if n <= 0:
                lines.append("完成：无可交格数")
                self.root.after(0, paint)
                return "empty"

            sig = (n_a, empty_b)
            # 堆叠 999、总量超过单次约 2 万时要多轮。超银把背包补满后格数每轮都一样。
            bank_cycle = last_round_ok and (from_bank or to_bank)
            if sig == last_sig and not bank_cycle:
                stagnant += 1
                if stagnant >= 2:
                    lines.append(
                        "停止：连续两轮给出/空格无变化("
                        + str(n_a) + "/" + str(empty_b) + ")，避免卡死"
                    )
                    self.root.after(0, paint)
                    return "fail"
            else:
                if sig == last_sig and bank_cycle:
                    lines.append(
                        "格数仍是 "
                        + str(n_a) + "/" + str(empty_b)
                        + "，上轮已成交（超银周转），继续"
                    )
                    self.root.after(0, paint)
                stagnant = 0
            last_sig = sig
            last_round_ok = False

            before_b = ipc.read_state(b_iid) or {}
            before_unix_b = int(before_b.get("ctrl_unix") or 0)
            req = ipc.send_command(
                b_iid, "trade_prepare", expect_uid=uid_a, need_slots=n
            )
            ok, ack = ipc.wait_ack(b_iid, req, timeout=8)
            msg = str((ack or {}).get("msg") or "")
            if not ok or not msg.startswith("已启动"):
                lines.append("失败 " + name_b + " 准备：" + (msg or "无应答"))
                self.root.after(0, paint)
                return "fail"
            lines.append("执行中 " + name_b + "：" + msg)
            idx_b = len(lines) - 1
            self.root.after(0, paint)
            time.sleep(0.4)

            before_a = ipc.read_state(a_iid) or {}
            before_unix_a = int(before_a.get("ctrl_unix") or 0)
            if pet_equip:
                req = ipc.send_command(
                    a_iid,
                    "pet_trade_send",
                    partner_uid=uid_b,
                    max_slots=n,
                )
            else:
                req = ipc.send_command(
                    a_iid,
                    "trade_send",
                    partner_uid=uid_b,
                    keyword=keyword,
                    max_slots=n,
                )
            ok, ack = ipc.wait_ack(a_iid, req, timeout=8)
            msg = str((ack or {}).get("msg") or "")
            if not ok or not msg.startswith("已启动"):
                lines.append("失败 " + name_a + " 发起：" + (msg or "无应答"))
                self.root.after(0, paint)
                return "fail"
            lines.append("执行中 " + name_a + "：" + msg)
            idx_a = len(lines) - 1
            self.root.after(0, paint)

            waiting = [
                {
                    "iid": a_iid,
                    "name": name_a,
                    "before": before_unix_a,
                    "idx": idx_a,
                    "miss": 0,
                    "ok": False,
                    "msg": "",
                },
                {
                    "iid": b_iid,
                    "name": name_b,
                    "before": before_unix_b,
                    "idx": idx_b,
                    "miss": 0,
                    "ok": False,
                    "msg": "",
                },
            ]
            done = self._wait_ctrl_pair(
                waiting, lines, paint, gen, gen_attr, timeout=100
            )
            if not done:
                return "cancel"
            if not all(bool(x.get("ok")) for x in done):
                lines.append("失败：本轮交易未双方成功")
                self.root.after(0, paint)
                return "fail"

            # 整理：失败只警告，不中断整轮（uid 必须本窗 MainPlayerUid）
            time.sleep(0.5)
            req = ipc.send_command(b_iid, "trade_bag_sort")
            ok, ack = ipc.wait_ack(b_iid, req, timeout=8)
            msg = str((ack or {}).get("msg") or "")
            if not ok or not msg.startswith("已整理"):
                lines.append("警告 " + name_b + " 整理：" + (msg or "无应答") + "（继续）")
                self.root.after(0, paint)
            else:
                lines.append(name_b + "：已整理背包")
                self.root.after(0, paint)
            time.sleep(0.3)

            if pet_equip:
                lines.append(name_b + " 合成刚收到的宠装")
                self.root.after(0, paint)
                ok, _msg = start_wait(
                    b_iid, name_b, "pet_trade_compose", timeout=300
                )
                if not ok:
                    return "fail" if _msg != "已取消" else "cancel"

            if to_bank:
                ok, _msg = start_wait(
                    b_iid,
                    name_b,
                    "trade_bank_store",
                    timeout=60,
                    keyword=keyword,
                )
                if not ok:
                    lines.append(
                        "警告 " + name_b + " 存超银失败：" + (_msg or "")
                        + "（继续；下轮若满包则结束）"
                    )
                    self.root.after(0, paint)

            last_round_ok = True
            lines.append(
                name_a + " 第" + str(round_n) + "轮完成 交易" + str(n) + "格"
            )
            self.root.after(0, paint)

    def stop_single_trade(self) -> None:
        """中止中控交易编排，并向相关窗口下发 trade_stop。"""
        self._trade_gen = getattr(self, "_trade_gen", 0) + 1
        iids = [x for x in (getattr(self, "_trade_active_iids", None) or []) if x]
        if not iids:
            for e in self._trade_sender_entries:
                iids.append(e["iid"])
            recv = self._trade_resolve_receiver()
            if recv:
                iids.append(recv[0])
        seen = set()
        uniq = []
        for iid in iids:
            if iid in seen:
                continue
            seen.add(iid)
            uniq.append(iid)
        iids = uniq

        def work() -> None:
            lines: list[str] = ["已请求停止交易…"]
            self.root.after(0, lambda: self._set_trade_result("\n".join(lines)))
            if not iids:
                lines.append("无目标窗口")
                self.root.after(0, lambda: self._set_trade_result("\n".join(lines)))
                return
            for iid in iids:
                st = ipc.read_state(iid) or {}
                name = str(st.get("name") or iid)
                if not ipc.bridge_alive(iid):
                    lines.append("跳过 " + name + "：窗口离线")
                    self.root.after(
                        0, lambda L=list(lines): self._set_trade_result("\n".join(L))
                    )
                    continue
                req = ipc.send_command(iid, "trade_stop")
                ok, ack = ipc.wait_ack(iid, req, timeout=8)
                msg = str((ack or {}).get("msg") or "")
                lines.append(("成功 " if ok else "失败 ") + name + "：" + (msg or "无应答"))
                self.root.after(
                    0, lambda L=list(lines): self._set_trade_result("\n".join(L))
                )
            lines.append("中控编排已中止")
            self.root.after(0, lambda: self._set_trade_result("\n".join(lines)))

        threading.Thread(target=work, daemon=True).start()

    def start_single_trade(self) -> None:
        """对列表中当前选中的一个交易对象执行（未选则用第一个）。"""
        if not self._trade_sender_entries:
            messagebox.showwarning("交易", "请先把窗口加入交易对象列表。", parent=self.root)
            return
        recv = self._trade_resolve_receiver()
        if recv is None:
            return
        b_iid, name_b = recv
        sel = list(self.trade_sender_list.curselection())
        idx = int(sel[0]) if sel else 0
        if idx < 0 or idx >= len(self._trade_sender_entries):
            messagebox.showwarning("交易", "交易对象无效。", parent=self.root)
            return
        entry = self._trade_sender_entries[idx]
        a_iid = entry["iid"]
        if a_iid == b_iid:
            messagebox.showwarning(
                "交易", "交易对象与被交易对象不能是同一窗口。", parent=self.root
            )
            return
        if self._reject_money_windows([a_iid, b_iid], "交易"):
            return
        params = self._trade_params()
        if params is None:
            return
        keyword, stack, from_bank, to_bank = params
        st_a0 = ipc.read_state(a_iid) or {}
        st_b0 = ipc.read_state(b_iid) or {}
        uid_a = self._trade_uid_from_state(st_a0)
        uid_b = self._trade_uid_from_state(st_b0)
        name_a = str(st_a0.get("name") or entry.get("name") or a_iid)
        if not uid_a or not uid_b:
            messagebox.showerror(
                "交易",
                "读不到双方队长 uid。\nA=" + name_a + " B=" + name_b,
                parent=self.root,
            )
            return

        self._trade_gen = getattr(self, "_trade_gen", 0) + 1
        gen = self._trade_gen
        self._trade_active_iids = [a_iid, b_iid]
        self._trade_reset_sender_colors("idle")
        self._trade_paint_sender_row(idx, "run")
        self._set_trade_result(
            "单次交易：" + name_a + " → " + name_b
            + " 「" + keyword + "」…"
        )

        def work() -> None:
            lines: list[str] = []

            def paint() -> None:
                if gen != self._trade_gen:
                    return
                self._set_trade_result("\n".join(lines) if lines else "…")

            result = self._run_one_sender_trade(
                a_iid,
                name_a,
                b_iid,
                name_b,
                uid_a,
                uid_b,
                keyword,
                stack,
                from_bank,
                to_bank,
                lines,
                paint,
                gen,
            )
            if gen != self._trade_gen:
                return
            if result == "empty":
                self._trade_paint_sender_row(idx, "done")
                lines.append("单次交易结束：给出方已空")
            elif result == "full":
                self._trade_paint_sender_row(idx, "done")
                lines.append("单次交易结束：接收方已满")
            elif result == "cancel":
                lines.append("单次交易已取消")
            else:
                self._trade_paint_sender_row(idx, "fail")
                lines.append("单次交易失败")
            self.root.after(0, paint)

        threading.Thread(target=work, daemon=True).start()

    def start_all_trades(self) -> None:
        """按列表顺序逐个交易对象跑完，直到全部空或接收方满。"""
        if not self._trade_sender_entries:
            messagebox.showwarning("交易", "请先把窗口加入交易对象列表。", parent=self.root)
            return
        recv = self._trade_resolve_receiver()
        if recv is None:
            return
        b_iid, name_b = recv
        for e in self._trade_sender_entries:
            if e["iid"] == b_iid:
                messagebox.showwarning(
                    "交易",
                    "被交易对象不能出现在交易对象列表中：" + (e.get("name") or e["iid"]),
                    parent=self.root,
                )
                return
        if self._reject_money_windows(
            [e["iid"] for e in self._trade_sender_entries] + [b_iid], "交易"
        ):
            return
        params = self._trade_params()
        if params is None:
            return
        keyword, stack, from_bank, to_bank = params

        st_b0 = ipc.read_state(b_iid) or {}
        uid_b = self._trade_uid_from_state(st_b0)
        if not uid_b:
            messagebox.showerror("交易", "读不到被交易对象队长 uid。", parent=self.root)
            return

        senders = list(self._trade_sender_entries)
        self._trade_gen = getattr(self, "_trade_gen", 0) + 1
        gen = self._trade_gen
        self._trade_active_iids = [e["iid"] for e in senders] + [b_iid]
        self._trade_reset_sender_colors("wait")
        self._set_trade_result(
            "全部交易：" + str(len(senders)) + " 个给出方 → " + name_b
            + " 「" + keyword + "」…"
        )

        def work() -> None:
            lines: list[str] = []

            def paint() -> None:
                if gen != self._trade_gen:
                    return
                self._set_trade_result("\n".join(lines) if lines else "…")

            for i, entry in enumerate(senders):
                if gen != self._trade_gen:
                    return
                a_iid = entry["iid"]
                st_a = ipc.read_state(a_iid) or {}
                name_a = str(st_a.get("name") or entry.get("name") or a_iid)
                uid_a = self._trade_uid_from_state(st_a)
                lines.append("======== 交易对象 " + str(i + 1) + "/" + str(len(senders))
                             + " " + name_a + " ========")
                self.root.after(0, paint)
                if not uid_a:
                    lines.append("失败：" + name_a + " 无队长 uid，跳过")
                    self._trade_paint_sender_row(i, "fail")
                    self.root.after(0, paint)
                    continue
                self._trade_paint_sender_row(i, "run")
                result = self._run_one_sender_trade(
                    a_iid,
                    name_a,
                    b_iid,
                    name_b,
                    uid_a,
                    uid_b,
                    keyword,
                    stack,
                    from_bank,
                    to_bank,
                    lines,
                    paint,
                    gen,
                )
                if gen != self._trade_gen:
                    return
                if result == "empty":
                    self._trade_paint_sender_row(i, "done")
                    lines.append(name_a + " 已搬完，下一个…")
                    self.root.after(0, paint)
                    continue
                if result == "full":
                    self._trade_paint_sender_row(i, "done")
                    # 剩余排队保持蓝色
                    lines.append("全部交易结束：被交易对象已满（后续未跑）")
                    self.root.after(0, paint)
                    return
                if result == "cancel":
                    lines.append("全部交易已取消")
                    self.root.after(0, paint)
                    return
                self._trade_paint_sender_row(i, "fail")
                lines.append(name_a + " 失败，停止全部交易")
                self.root.after(0, paint)
                return

            lines.append("全部交易完成：所有交易对象已空")
            self.root.after(0, paint)

        threading.Thread(target=work, daemon=True).start()

    # ===== 分发（一对多：单给出方 → 多接收方）=====
    #
    # 与「交易」相反：右边选一个分发者，左边排队多个被分发对象。
    # 参数：背包堆叠（背包每格堆叠量）+ 单次交易数量（每个接收方目标交几格）。
    # 例：堆叠20、数量10、对方空格5 → 交 2 轮，每轮 5×20；未勾选存超银则第2轮空格不足，软失败并继续下一人。

    def _build_relay_tab(self, tab: ttk.Frame) -> None:
        self._relay_main_iid = ""
        self._relay_main_name = ""
        self._relay_order_entries: list[dict] = []
        self._relay_status: dict[str, str] = {}

        self._relay_gen = 0
        self._relay_running = False
        self._relay_iids: list[str] = []

        frm = ttk.LabelFrame(tab, text="角色", padding=10)
        frm.pack(fill=tk.X, pady=(0, 8))
        mid = ttk.Frame(frm)
        mid.pack(fill=tk.BOTH, expand=True)

        left = ttk.Frame(mid)
        left.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        ttk.Label(left, text="顺序执行角色").pack(anchor=tk.W)
        list_wrap = ttk.Frame(left)
        list_wrap.pack(fill=tk.BOTH, expand=True, pady=(4, 0))
        self.relay_order_list = tk.Listbox(
            list_wrap,
            height=8,
            exportselection=False,
            activestyle="dotbox",
            font=("Microsoft YaHei UI", 10),
            selectmode=tk.EXTENDED,
        )
        sb = ttk.Scrollbar(list_wrap, orient=tk.VERTICAL, command=self.relay_order_list.yview)
        self.relay_order_list.configure(yscrollcommand=sb.set)
        self.relay_order_list.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        sb.pack(side=tk.RIGHT, fill=tk.Y)

        add_row = ttk.Frame(left)
        add_row.pack(fill=tk.X, pady=(6, 0))
        self.relay_add_var = tk.StringVar()
        self.relay_add_cb = ttk.Combobox(
            add_row, textvariable=self.relay_add_var, width=42, state="readonly"
        )
        self.relay_add_cb.pack(side=tk.LEFT, fill=tk.X, expand=True)
        ttk.Button(add_row, text="加入", command=self._relay_add_order, width=6).pack(
            side=tk.LEFT, padx=(6, 0)
        )
        ttk.Button(add_row, text="一键加入", command=self._relay_add_all, width=8).pack(
            side=tk.LEFT, padx=(4, 0)
        )
        ttk.Button(add_row, text="移除", command=self._relay_remove_order, width=6).pack(
            side=tk.LEFT, padx=(4, 0)
        )
        ttk.Button(
            add_row, text="上移", command=lambda: self._relay_move_order(-1), width=6
        ).pack(side=tk.LEFT, padx=(4, 0))
        ttk.Button(
            add_row, text="下移", command=lambda: self._relay_move_order(1), width=6
        ).pack(side=tk.LEFT, padx=(4, 0))

        right = ttk.Frame(mid, padding=(16, 0, 0, 0))
        right.pack(side=tk.LEFT, fill=tk.Y)
        ttk.Label(right, text="起始角色").pack(anchor=tk.W)
        self.relay_main_var = tk.StringVar()
        self.relay_main_cb = ttk.Combobox(
            right, textvariable=self.relay_main_var, width=36, state="readonly"
        )
        self.relay_main_cb.pack(anchor=tk.W, pady=(4, 0))
        self.relay_main_cb.bind("<<ComboboxSelected>>", lambda _e: self._relay_set_main())
        ttk.Button(
            right, text="我独自挑战", command=self.start_relay_solo, width=14
        ).pack(anchor=tk.W, pady=(8, 0))
        ttk.Button(
            right, text="传递一次", command=self.start_relay_once, width=14
        ).pack(anchor=tk.W, pady=(4, 0))
        ttk.Label(
            right,
            text="起始角色不进入左侧顺序。顺序就是之后每个角色的执行次序。",
            foreground="#888",
            wraplength=260,
            justify=tk.LEFT,
        ).pack(anchor=tk.W, pady=(8, 0))

        status_frm = ttk.LabelFrame(tab, text="脚本执行情况", padding=8)
        status_frm.pack(fill=tk.X, pady=(0, 0))
        cols = ("role", "account", "config", "status")
        tree_wrap = ttk.Frame(status_frm)
        tree_wrap.pack(fill=tk.BOTH, expand=True)
        self.relay_status_tree = ttk.Treeview(
            tree_wrap, columns=cols, show="headings", height=8
        )
        self.relay_status_tree.heading("role", text="次序")
        self.relay_status_tree.heading("account", text="角色")
        self.relay_status_tree.heading("config", text="挑战")
        self.relay_status_tree.heading("status", text="执行情况")
        self.relay_status_tree.column("role", width=70, anchor=tk.CENTER)
        self.relay_status_tree.column("account", width=220, anchor=tk.W)
        self.relay_status_tree.column("config", width=260, anchor=tk.W)
        self.relay_status_tree.column("status", width=360, anchor=tk.W)
        st_sb = ttk.Scrollbar(
            tree_wrap, orient=tk.VERTICAL, command=self.relay_status_tree.yview
        )
        self.relay_status_tree.configure(yscrollcommand=st_sb.set)
        self.relay_status_tree.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        st_sb.pack(side=tk.RIGHT, fill=tk.Y)
        btn_row = ttk.Frame(tab)
        btn_row.pack(fill=tk.X, pady=(0, 8))
        ttk.Button(btn_row, text="刷新窗口列表", command=self._refresh_trade_windows, width=12).pack(
            side=tk.LEFT
        )
        ttk.Button(btn_row, text="开始传递", command=self.start_relay, width=12).pack(
            side=tk.LEFT, padx=(8, 0)
        )
        ttk.Button(btn_row, text="停止", command=self.stop_relay, width=8).pack(
            side=tk.LEFT, padx=(8, 0)
        )
        self.relay_log = tk.Text(tab, height=16, wrap=tk.WORD, state=tk.DISABLED)
        self.relay_log.pack(fill=tk.BOTH, expand=True, pady=(8, 0))
        self._refresh_trade_windows()

    def _relay_name_from_label(self, label: str, iid: str) -> str:
        name = (label or "").split("  [", 1)[0].strip()
        return name or iid

    def _relay_rebuild_order_list(self) -> None:
        self.relay_order_list.delete(0, tk.END)
        for entry in self._relay_order_entries:
            self.relay_order_list.insert(tk.END, entry.get("label") or entry.get("name") or entry["iid"])

    def _relay_config_for_window(self, iid: str) -> str:
        try:
            st = ipc.read_state(iid) or {}
        except Exception:
            st = {}
        phone = self._relay_digits(st.get("phone") if isinstance(st, dict) else "")
        if not phone:
            return "未对上账号"
        for acc in load_accounts():
            if self._relay_digits(acc.phone) == phone:
                return acc.relay_summary()
        return "未对上账号"

    def _relay_set_main(self) -> None:
        lab = (self.relay_main_var.get() or "").strip()
        iid = self._trade_label_to_iid.get(lab, "")
        if not iid:
            return
        self._relay_main_iid = iid
        self._relay_main_name = self._relay_name_from_label(lab, iid)
        self._relay_order_entries = [e for e in self._relay_order_entries if e["iid"] != iid]
        self._relay_rebuild_order_list()
        self._relay_paint_status()

    def _relay_add_order(self) -> None:
        lab = (self.relay_add_var.get() or "").strip()
        iid = self._trade_label_to_iid.get(lab, "")
        if not iid or iid == self._relay_main_iid:
            return
        if any(e["iid"] == iid for e in self._relay_order_entries):
            return
        self._relay_order_entries.append(
            {"iid": iid, "name": self._relay_name_from_label(lab, iid), "label": lab}
        )
        self._relay_status.setdefault(iid, "未开始")
        self._relay_rebuild_order_list()
        self._relay_paint_status()

    def _relay_add_all(self) -> None:
        for lab, iid in self._trade_label_to_iid.items():
            if not iid or iid == self._relay_main_iid:
                continue
            if any(e["iid"] == iid for e in self._relay_order_entries):
                continue
            self._relay_order_entries.append(
                {"iid": iid, "name": self._relay_name_from_label(lab, iid), "label": lab}
            )
            self._relay_status.setdefault(iid, "未开始")
        self._relay_rebuild_order_list()
        self._relay_paint_status()

    def _relay_remove_order(self) -> None:
        sel = list(self.relay_order_list.curselection())
        if not sel:
            return
        drop = {
            self._relay_order_entries[i]["iid"]
            for i in sel
            if 0 <= i < len(self._relay_order_entries)
        }
        self._relay_order_entries = [e for e in self._relay_order_entries if e["iid"] not in drop]
        self._relay_rebuild_order_list()
        self._relay_paint_status()

    def _relay_move_order(self, delta: int) -> None:
        sel = list(self.relay_order_list.curselection())
        if len(sel) != 1:
            return
        i = sel[0]
        j = i + delta
        if j < 0 or j >= len(self._relay_order_entries):
            return
        entries = self._relay_order_entries
        entries[i], entries[j] = entries[j], entries[i]
        self._relay_rebuild_order_list()
        self._relay_paint_status()
        self.relay_order_list.selection_clear(0, tk.END)
        self.relay_order_list.selection_set(j)
        self.relay_order_list.see(j)

    def _relay_paint_status(self) -> None:
        if not hasattr(self, "relay_status_tree"):
            return
        tree = self.relay_status_tree
        for item in tree.get_children():
            tree.delete(item)
        rows: list[tuple[str, str, str]] = []
        if self._relay_main_iid:
            rows.append(("起始", self._relay_main_iid, self._relay_main_name or self._relay_main_iid))
        for n, entry in enumerate(self._relay_order_entries, start=1):
            rows.append((str(n), entry["iid"], entry.get("name") or entry["iid"]))
        alive = {iid for _role, iid, _name in rows}
        self._relay_status = {
            iid: self._relay_status.get(iid, "未开始") for iid in alive
        }
        for role, iid, name in rows:
            tree.insert(
                "",
                tk.END,
                iid=f"{role}:{iid}",
                values=(
                    role,
                    name,
                    self._relay_config_for_window(iid),
                    self._relay_status.get(iid, "未开始"),
                ),
            )

    def _relay_set_status(self, iid: str, text: str) -> None:
        self._relay_status[str(iid)] = text

        def paint() -> None:
            self._relay_paint_status()

        self.root.after(0, paint)

    def start_relay(self) -> None:
        if self._relay_running:
            messagebox.showinfo("传递挑战", "已经在跑。", parent=self.root)
            return
        if not self._relay_main_iid:
            lab = (self.relay_main_var.get() or "").strip()
            iid = self._trade_label_to_iid.get(lab, "")
            if iid:
                self._relay_main_iid = iid
                self._relay_main_name = self._relay_name_from_label(lab, iid)
                self._relay_order_entries = [
                    e for e in self._relay_order_entries if e["iid"] != iid
                ]
        if not self._relay_main_iid or not self._relay_order_entries:
            self._relay_log("先选起始角色，并按顺序加入要执行的角色")
            messagebox.showwarning(
                "传递挑战", "先选起始角色，并按顺序加入要执行的角色。", parent=self.root
            )
            return
        self._relay_gen += 1
        gen = self._relay_gen
        self._relay_running = True
        self._relay_log_clear()
        self._relay_log("开始传递")
        threading.Thread(target=self._relay_work, args=(gen,), daemon=True).start()

    def start_relay_solo(self) -> None:
        if self._relay_running:
            messagebox.showinfo("传递挑战", "已经在跑。", parent=self.root)
            return
        if not self._relay_main_iid:
            lab = (self.relay_main_var.get() or "").strip()
            iid = self._trade_label_to_iid.get(lab, "")
            if iid:
                self._relay_main_iid = iid
                self._relay_main_name = self._relay_name_from_label(lab, iid)
        if not self._relay_main_iid:
            self._relay_log("先选起始角色")
            messagebox.showwarning("传递挑战", "先选起始角色。", parent=self.root)
            return
        self._relay_gen += 1
        gen = self._relay_gen
        self._relay_running = True
        self._relay_log_clear()
        self._relay_log("开始独自挑战")
        threading.Thread(target=self._relay_solo_work, args=(gen,), daemon=True).start()

    def start_relay_once(self) -> None:
        if self._relay_running:
            messagebox.showinfo("传递挑战", "已经在跑。", parent=self.root)
            return
        if not self._relay_main_iid:
            lab = (self.relay_main_var.get() or "").strip()
            iid = self._trade_label_to_iid.get(lab, "")
            if iid:
                self._relay_main_iid = iid
                self._relay_main_name = self._relay_name_from_label(lab, iid)
                self._relay_order_entries = [
                    e for e in self._relay_order_entries if e["iid"] != iid
                ]
        if not self._relay_main_iid or not self._relay_order_entries:
            self._relay_log("先选起始角色，并加入下一个角色")
            messagebox.showwarning(
                "传递挑战", "先选起始角色，并在左侧加入下一个角色。", parent=self.root
            )
            return
        self._relay_gen += 1
        gen = self._relay_gen
        self._relay_running = True
        self._relay_log_clear()
        self._relay_log("开始传递一次")
        threading.Thread(target=self._relay_once_work, args=(gen,), daemon=True).start()

    def stop_relay(self) -> None:
        self._relay_gen += 1
        self._relay_running = False
        for iid in list(self._relay_iids):
            try:
                ipc.send_command(iid, "relay_stop")
                ipc.send_command(iid, "trade_stop")
            except Exception:
                pass
        self._relay_log("已停止")

    def _relay_work(self, gen: int) -> None:
        try:
            self._relay_run(gen)
        except Exception as exc:
            self._relay_log("传递中断：" + str(exc))
        finally:
            if gen == getattr(self, "_relay_gen", 0):
                self._relay_running = False

    def _relay_solo_work(self, gen: int) -> None:
        try:
            self._relay_run_solo(gen)
        except Exception as exc:
            self._relay_log("独自挑战中断：" + str(exc))
        finally:
            if gen == getattr(self, "_relay_gen", 0):
                self._relay_running = False

    def _relay_once_work(self, gen: int) -> None:
        try:
            self._relay_run_once(gen)
        except Exception as exc:
            self._relay_log("传递一次中断：" + str(exc))
        finally:
            if gen == getattr(self, "_relay_gen", 0):
                self._relay_running = False

    def _relay_alive(self, gen: int) -> bool:
        return gen == getattr(self, "_relay_gen", 0)

    def _relay_log_clear(self) -> None:
        def paint() -> None:
            if not hasattr(self, "relay_log"):
                return
            self.relay_log.configure(state=tk.NORMAL)
            self.relay_log.delete("1.0", tk.END)
            self.relay_log.configure(state=tk.DISABLED)

        self.root.after(0, paint)

    def _relay_log(self, text: str) -> None:
        def paint() -> None:
            if not hasattr(self, "relay_log"):
                return
            self.relay_log.configure(state=tk.NORMAL)
            self.relay_log.insert(tk.END, text + "\n")
            self.relay_log.see(tk.END)
            self.relay_log.configure(state=tk.DISABLED)

        self.root.after(0, paint)

    def _relay_digits(self, raw: object) -> str:
        return "".join(ch for ch in str(raw or "") if ch.isdigit())

    def _relay_parse_probe(self, msg: str) -> dict | None:
        raw = str(msg or "")
        pos = raw.find("已探测")
        if pos < 0:
            return None
        body = raw[pos:]
        head, _, rest = body.partition("#")
        bank = -1
        for part in head.replace("已探测", " ").split():
            if part.startswith("bank="):
                try:
                    bank = int(part.split("=", 1)[1])
                except ValueError:
                    bank = -1
        chars: list[dict] = []
        for rec in rest.split("#"):
            fields = rec.split("^")
            if len(fields) < 8:
                continue
            try:
                ident = fields[6].strip()
                chars.append(
                    {
                        "pos": int(fields[0]),
                        "lv": int(fields[1]),
                        "empty": int(fields[2]),
                        "battle": int(fields[3]) == 1,
                        "name": fields[4],
                        "plv": int(fields[5]),
                        "id": "" if ident in ("", "-") else ident,
                        "idx": int(fields[7]),
                    }
                )
            except ValueError:
                continue
        if len(chars) != 5:
            return None
        return {"bank": bank, "chars": chars}

    def _relay_parse_taken(self, msg: str) -> dict | None:
        raw = str(msg or "")
        pos = raw.find("已取出")
        if pos < 0:
            return None
        fields = raw[pos + len("已取出") :].strip().split("^")
        if len(fields) < 4:
            return None
        try:
            ident = fields[2].strip()
            return {
                "name": fields[0].strip(),
                "lv": int(fields[1]),
                "id": "" if ident in ("", "-") else ident,
                "idx": int(fields[3]),
            }
        except ValueError:
            return None

    def _relay_parse_taken_batch(self, msg: str) -> list[dict] | None:
        raw = str(msg or "")
        pos = raw.find("已取出多")
        if pos < 0:
            return None
        pets: list[dict] = []
        for rec in raw[pos + len("已取出多") :].split("#"):
            rec = rec.strip()
            if not rec:
                continue
            fields = rec.split("^")
            if len(fields) < 5:
                return None
            try:
                ident = fields[3].strip()
                pets.append(
                    {
                        "slot": int(fields[0]),
                        "name": fields[1].strip(),
                        "lv": int(fields[2]),
                        "id": "" if ident in ("", "-") else ident,
                        "idx": int(fields[4]),
                    }
                )
            except ValueError:
                return None
        if not pets:
            return None
        return pets

    def _relay_pos_empty(self, chars, pos: int) -> int:
        for who in chars or []:
            try:
                if int(who.get("pos") or 0) == pos:
                    return int(who.get("empty") or 0)
            except (TypeError, ValueError):
                continue
        return 0

    def _relay_check_pair(self, giver: dict, receiver: dict) -> str:
        gchars = giver.get("chars") or []
        rchars = receiver.get("chars") or []
        if len(gchars) != 5 or len(rchars) != 5:
            return "人数不是5"
        if int(giver.get("bank") or -1) < 3:
            return "给出方超银不足3个空"
        if int(receiver.get("bank") or -1) < 3:
            return "接收方超银不足3个空"
        if self._relay_pos_empty(gchars, 1) < 2:
            return "给出方队长宠物空位不足2"
        if self._relay_pos_empty(rchars, 1) < 3:
            return "接收方队长宠物空位不足3"
        for pos in range(2, 6):
            if self._relay_pos_empty(rchars, pos) < 1:
                return "接收方" + str(pos) + "号宠物空位不足1"
        for i in range(5):
            pet = gchars[i]
            who = rchars[i]
            if not pet.get("battle"):
                return "给出方" + str(i + 1) + "号没有出战宠"
            need_lv = int(pet.get("plv") or 0) - 5
            if int(who.get("lv") or 0) < need_lv:
                return (
                    "接收方"
                    + str(i + 1)
                    + "号等级"
                    + str(who.get("lv"))
                    + " < 宠物"
                    + str(pet.get("plv"))
                    + "-5"
                )
        return ""

    def _relay_account_for_window(self, iid: str):
        try:
            st = ipc.read_state(iid) or {}
        except Exception:
            st = {}
        phone = self._relay_digits(st.get("phone") if isinstance(st, dict) else "")
        if not phone:
            return None
        for acc in load_accounts():
            if self._relay_digits(acc.phone) == phone:
                return acc
        return None

    def _relay_challenge_steps(self, acc) -> list[tuple]:
        """(kind, enabled, layer, 要打的提示, 不打的提示)。dojo / hell / crystal / fame / gem 会进本。"""
        return [
            (
                "dojo",
                acc.relay_dojo,
                acc.relay_dojo_layer,
                "测试开始普通百人" + str(acc.relay_dojo_layer) + "层",
                "不打百人" + str(acc.relay_dojo_layer) + "层",
            ),
            (
                "hell",
                acc.relay_hell,
                acc.relay_hell_layer,
                "测试开始噩梦百人" + str(acc.relay_hell_layer) + "层",
                "不打噩梦百人" + str(acc.relay_hell_layer) + "层",
            ),
            (
                "crystal",
                acc.relay_crystal,
                acc.relay_crystal_diff,
                "测试开始挑战水晶之地难度" + str(acc.relay_crystal_diff),
                "不打水晶之地难度" + str(acc.relay_crystal_diff),
            ),
            (
                "fame",
                acc.relay_fame,
                acc.relay_fame_diff,
                "测试开始挑战声望之城难度" + str(acc.relay_fame_diff),
                "不打声望之城难度" + str(acc.relay_fame_diff),
            ),
            (
                "gem",
                acc.relay_gem,
                acc.relay_gem_diff,
                "测试开始挑战宝石圣域难度" + str(acc.relay_gem_diff),
                "不打宝石圣域难度" + str(acc.relay_gem_diff),
            ),
            (
                "tip",
                acc.relay_illusion,
                acc.relay_illusion_diff,
                "测试开始挑战魔域幻境难度" + str(acc.relay_illusion_diff),
                "不打魔域幻境难度" + str(acc.relay_illusion_diff),
            ),
        ]

    def _relay_needs_mp_check(self, acc) -> bool:
        """没勾噩梦百人，或噩梦层数低于 3，不查魔池。3 层及以上才查。"""
        if not bool(getattr(acc, "relay_hell", False)):
            return False
        try:
            layer = int(getattr(acc, "relay_hell_layer", 0) or 0)
        except (TypeError, ValueError):
            layer = 0
        return layer >= 3

    def _relay_block_reason(self, msg: str) -> str:
        text = str(msg or "")
        if "料理" in text:
            return "料理不够"
        if "治疗" in text:
            return "治疗失败"
        if "补魔" in text or "魔池" in text:
            return "补魔失败"
        text = text.strip()
        if not text:
            return ""
        return text if len(text) <= 18 else text[:18]

    def _relay_step_outcome(self, ok: bool, msg: str) -> str:
        """full=打完或没次数，partial=战败过多，none=没真正开打。"""
        text = str(msg or "")
        if "读不到" not in text and (
            "没次数" in text
            or "没有次数" in text
            or "次数用完" in text
            or "次数为0" in text
            or "剩余次数为0" in text
        ):
            return "full"
        if ok:
            return "full"
        if "战败" in text:
            return "partial"
        return "none"

    def _relay_exec_label(self, finished: list[str], unfinished: list[str], blocked: str, fought: bool) -> str:
        if not unfinished:
            return "完全执行"
        if finished or fought:
            return "部分执行（" + "、".join(unfinished) + "未执行）"
        if blocked:
            return "未执行（" + blocked + "）"
        return "未执行"

    def _relay_run_script(self, person, iid: str, name: str, call, lines: list[str], paint, gen: int):
        """噩梦百人勾选且层数不低于 3 时先补魔池。百人和噩梦先法兰治疗再打。
        战败重试（传递挑战层）：普通百人额外 2 次、噩梦额外 1 次，每次重试前都先治疗。
        没次数算完全执行并继续下一项。战败过多算部分执行。料理不够等没开打的算未执行。
        取消返回 None，否则返回执行情况文字。"""
        acc = self._relay_account_for_window(iid)
        if acc is None:
            lines.append(name + " 未对上账号")
            paint()
            label = "未执行（未对上账号）"
            self._relay_set_status(person.id, label)
            return label
        steps = list(self._relay_challenge_steps(acc))
        finished: list[str] = []
        unfinished: list[str] = []
        blocked = ""
        fought = False

        def rest_titles(start: int) -> list[str]:
            names = []
            for later in steps[start:]:
                later_kind, later_on = later[0], later[1]
                if not later_on or later_kind not in ("dojo", "hell", "crystal", "fame", "gem"):
                    continue
                title = {
                    "dojo": "普通百人",
                    "hell": "噩梦百人",
                    "crystal": "水晶之地",
                    "fame": "声望之城",
                    "gem": "宝石圣域",
                }[later_kind]
                names.append(title)
            return names

        def finish(blocked_reason: str):
            label = self._relay_exec_label(finished, unfinished, blocked_reason, fought)
            self._relay_set_status(person.id, label)
            lines.append(name + " " + label)
            paint()
            return label

        if self._relay_needs_mp_check(acc):
            self._relay_set_status(person.id, "检查魔池")
            lines.append(name + " 检查魔池")
            paint()
            ok, msg = call(iid, name, "relay_mp", timeout=180)
            if not self._relay_alive(gen):
                return None
            if not ok:
                lines.append(name + " 补魔失败")
                paint()
                unfinished.extend(rest_titles(0))
                return finish(self._relay_block_reason(msg) or "补魔失败")
        else:
            if not bool(getattr(acc, "relay_hell", False)):
                skip = "未设置噩梦百人，不查魔池"
            else:
                skip = "噩梦" + str(acc.relay_hell_layer) + "层，不查魔池"
            self._relay_set_status(person.id, skip)
            lines.append(name + " " + skip)
            paint()
        for index, (kind, enabled, layer, start_text, skip_text) in enumerate(steps):
            if not self._relay_alive(gen):
                return None
            text = start_text if enabled else skip_text
            self._relay_set_status(person.id, text)
            ok, _tip = call(iid, name, "relay_tip", timeout=20, text=text)
            lines.append(name + " " + text)
            paint()
            if not self._relay_alive(gen):
                return None
            if not ok:
                lines.append(name + " 提示失败")
                paint()
            run = {
                "dojo": ("普通百人", "dojo_run", "layer", True, {}, "普通百人未打完", "普通百人打完", 2),
                "hell": ("噩梦百人", "dojo_hell", "layer", True, {}, "噩梦百人未打完", "噩梦百人打完", 1),
                "crystal": (
                    "水晶之地",
                    "crystal_challenge",
                    "difficulty",
                    False,
                    {"max_wins": 3},
                    "水晶之地未打完",
                    "水晶之地打完",
                    0,
                ),
                "fame": (
                    "声望之城",
                    "fame_challenge",
                    "difficulty",
                    False,
                    {"max_wins": 3},
                    "声望之城未打完",
                    "声望之城打完",
                    0,
                ),
                "gem": (
                    "宝石圣域",
                    "gem_challenge",
                    "difficulty",
                    False,
                    {"max_wins": 3},
                    "宝石圣域未打完",
                    "宝石圣域打完",
                    0,
                ),
            }.get(kind if enabled else "")
            if run is None:
                continue
            title, cmd, param, heal_first, extra, fail_text, done_text, defeat_extra = run
            params = {param: int(layer)}
            params.update(extra)
            attempt = 0
            max_attempts = 1 + int(defeat_extra or 0)
            step_done = False
            while attempt < max_attempts:
                attempt += 1
                if heal_first:
                    heal_note = "法兰治疗"
                    if attempt > 1:
                        heal_note = "战败后再治疗（第" + str(attempt - 1) + "次额外尝试前）"
                    self._relay_set_status(person.id, heal_note)
                    lines.append(name + " " + heal_note)
                    paint()
                    ok, heal_msg = call(iid, name, "flora_heal", timeout=300, town_only=False)
                    if not self._relay_alive(gen):
                        return None
                    if not ok:
                        lines.append(name + " 法兰治疗失败" + ("：" + str(heal_msg) if heal_msg else ""))
                        paint()
                        if attempt > 1:
                            fought = True
                        unfinished.append(title)
                        unfinished.extend(rest_titles(index + 1))
                        reason = self._relay_block_reason(heal_msg) or "治疗失败"
                        if not blocked:
                            blocked = reason
                        return finish(blocked)
                run_note = title + " 目标" + str(layer)
                if attempt > 1:
                    run_note = (
                        title
                        + " 战败重试 "
                        + str(attempt - 1)
                        + "/"
                        + str(defeat_extra)
                        + " 目标"
                        + str(layer)
                    )
                self._relay_set_status(person.id, run_note)
                lines.append(name + " " + run_note)
                paint()
                ok, run_msg = call(iid, name, cmd, timeout=28800, **params)
                if not self._relay_alive(gen):
                    return None
                outcome = self._relay_step_outcome(ok, run_msg)
                if outcome == "full":
                    lines.append(name + " " + done_text + ("：" + str(run_msg) if run_msg else ""))
                    paint()
                    finished.append(title)
                    step_done = True
                    break
                defeat = outcome == "partial"
                if defeat and attempt < max_attempts:
                    lines.append(
                        name
                        + " "
                        + title
                        + " 战败，准备额外尝试 "
                        + str(attempt)
                        + "/"
                        + str(defeat_extra)
                        + "："
                        + str(run_msg or "")
                    )
                    paint()
                    continue
                lines.append(name + " " + fail_text + ("：" + str(run_msg) if run_msg else ""))
                paint()
                if defeat:
                    fought = True
                unfinished.append(title)
                unfinished.extend(rest_titles(index + 1))
                if not defeat and not blocked:
                    blocked = self._relay_block_reason(run_msg) or fail_text
                return finish(blocked)
            if not step_done and title not in unfinished:
                unfinished.append(title)
                unfinished.extend(rest_titles(index + 1))
                return finish(blocked)
        return finish(blocked)

    def _relay_run(self, gen: int) -> None:
        class Who:
            def __init__(self, iid: str, name: str) -> None:
                self.id = iid
                self.iid = iid
                self.label = name

        main_iid = self._relay_main_iid
        order_entries = [dict(e) for e in self._relay_order_entries if e.get("iid") != main_iid]
        if not main_iid or not order_entries:
            self._relay_log("先选起始角色，并按顺序加入要执行的角色")
            return
        main = Who(main_iid, self._relay_main_name or main_iid)
        order = [Who(e["iid"], e.get("name") or e["iid"]) for e in order_entries]
        people = [main] + order
        windows: dict[str, tuple[str, str]] = {}
        iids: list[str] = []
        for who in people:
            if not ipc.bridge_alive(who.iid):
                self._relay_set_status(who.id, "不在线")
                self._relay_log(who.label + " 不在线")
                return
            windows[who.id] = (who.iid, who.label)
            iids.append(who.iid)
        self._relay_iids = iids
        lines: list[str] = []

        def paint() -> None:
            if not self._relay_alive(gen):
                return
            text = "\n".join(lines)

            def ui() -> None:
                if not hasattr(self, "relay_log"):
                    return
                self.relay_log.configure(state=tk.NORMAL)
                self.relay_log.delete("1.0", tk.END)
                self.relay_log.insert(tk.END, text)
                self.relay_log.see(tk.END)
                self.relay_log.configure(state=tk.DISABLED)

            self.root.after(0, ui)

        def call(iid: str, who: str, cmd: str, timeout: float = 90.0, **params):
            if not self._relay_alive(gen):
                return False, "已停止"
            return self._start_and_wait(
                iid,
                who,
                cmd,
                lines,
                paint,
                gen,
                timeout=timeout,
                gen_attr="_relay_gen",
                **params,
            )

        def stop_at(acc: AccountProfile, why: str) -> None:
            self._relay_set_status(acc.id, why)
            lines.append(acc.label + " " + why)
            paint()

        main_iid, main_name = windows[main.id]
        self._relay_set_status(main.id, "检查出战宠")
        lines.append("检查主号出战宠")
        paint()
        ok, msg = call(main_iid, main_name, "relay_pet_scan", timeout=20)
        if not self._relay_alive(gen):
            return
        info = self._relay_parse_probe(msg)
        if not ok or info is None:
            stop_at(main, "读不出出战宠")
            return
        for pet in info["chars"]:
            if not pet.get("battle"):
                stop_at(main, str(pet["pos"]) + "号没有出战宠")
                return
            lines.append(
                str(pet["pos"])
                + "号 角色"
                + str(pet["lv"])
                + " 出战 "
                + str(pet["name"])
                + str(pet["plv"])
            )
        paint()

        lines.append("全体回城点1，切2线")
        paint()
        for acc in people:
            if not self._relay_alive(gen):
                return
            iid, name = windows[acc.id]
            self._relay_set_status(acc.id, "回城切线")
            ok, _msg = call(iid, name, "relay_home", timeout=70)
            if not ok:
                stop_at(acc, "回城切线失败")
                return

        self._relay_set_status(main.id, "脚本执行中")
        paint()
        script_status = self._relay_run_script(main, main_iid, main_name, call, lines, paint, gen)
        if script_status is None or not self._relay_alive(gen):
            return
        paint()

        giver = main
        for receiver in order + [main]:
            if not self._relay_alive(gen):
                return
            hopped = self._relay_transfer_hop(
                giver, receiver, windows, call, lines, paint, gen, stop_at
            )
            if hopped is None or not self._relay_alive(gen):
                return
            if not hopped:
                return
            if receiver.id == main.id:
                lines.append("已传回主号，结束")
                paint()
                return
            self._relay_set_status(receiver.id, "脚本执行中")
            paint()
            r_iid, r_name = windows[receiver.id]
            script_status = self._relay_run_script(
                receiver, r_iid, r_name, call, lines, paint, gen
            )
            if script_status is None or not self._relay_alive(gen):
                return
            paint()
            giver = receiver

    def _relay_transfer_hop(
        self, giver, receiver, windows, call, lines, paint, gen, stop_at
    ):
        """一跳：回城切线、条件、两轮交易、给出方设置最高出战。取消 None，失败 False。"""
        if not self._relay_alive(gen):
            return None
        g_iid, g_name = windows[giver.id]
        r_iid, r_name = windows[receiver.id]
        self._relay_set_status(giver.id, "回城切线")
        self._relay_set_status(receiver.id, "回城切线")
        lines.append(giver.label + " → " + receiver.label + " 回城切线")
        paint()
        ok, _msg = call(g_iid, g_name, "relay_home", timeout=70)
        if not self._relay_alive(gen):
            return None
        if not ok:
            stop_at(giver, "回城切线失败")
            return False
        ok, _msg = call(r_iid, r_name, "relay_home", timeout=70)
        if not self._relay_alive(gen):
            return None
        if not ok:
            stop_at(receiver, "回城切线失败")
            return False
        self._relay_set_status(giver.id, "检查条件")
        self._relay_set_status(receiver.id, "检查条件")
        ok, gmsg = call(g_iid, g_name, "relay_pet_probe", timeout=40)
        if not self._relay_alive(gen):
            return None
        if not ok:
            stop_at(giver, "读超银失败")
            return False
        ok, rmsg = call(r_iid, r_name, "relay_pet_probe", timeout=40)
        if not self._relay_alive(gen):
            return None
        if not ok:
            stop_at(receiver, "读超银失败")
            return False
        ginfo = self._relay_parse_probe(gmsg)
        rinfo = self._relay_parse_probe(rmsg)
        if ginfo is None or rinfo is None:
            stop_at(giver, "宠物资料不完整")
            return False
        why = self._relay_check_pair(ginfo, rinfo)
        if why:
            stop_at(giver, why)
            stop_at(receiver, why)
            return False
        for acc, iid, name in (
            (giver, g_iid, g_name),
            (receiver, r_iid, r_name),
        ):
            code, err = self._resolve_trade_secondary_code(iid)
            if code is None:
                stop_at(acc, "二级码：" + err)
                return False
            ok, _msg = call(iid, name, "trade_security_verify", timeout=40, code=code or "")
            if not self._relay_alive(gen):
                return None
            if not ok:
                stop_at(acc, "二级验证失败")
                return False
        rounds = ((1, 2, 3), (4, 5))
        for round_no, slots in enumerate(rounds, start=1):
            if not self._relay_alive(gen):
                return None
            slot_text = "、".join(str(s) for s in slots)
            self._relay_set_status(giver.id, "第" + str(round_no) + "轮取出")
            self._relay_set_status(receiver.id, "第" + str(round_no) + "轮接收")
            lines.append(
                giver.label + " 第" + str(round_no) + "轮 " + slot_text + "号 → " + receiver.label
            )
            paint()
            ok, taken_msg = call(
                g_iid,
                g_name,
                "relay_pet_lift_batch",
                timeout=240,
                slots=",".join(str(s) for s in slots),
            )
            if not self._relay_alive(gen):
                return None
            taken = self._relay_parse_taken_batch(taken_msg)
            if not ok or taken is None or len(taken) != len(slots):
                stop_at(giver, "第" + str(round_no) + "轮取出失败")
                return False
            indexes = ",".join(str(int(pet["idx"])) for pet in taken)
            ok, trade_msg = self._relay_trade_pet(
                g_iid,
                g_name,
                r_iid,
                r_name,
                indexes,
                len(taken),
                lines,
                paint,
                gen,
            )
            if not self._relay_alive(gen):
                return None
            if not ok:
                stop_at(giver, "第" + str(round_no) + "轮交易失败")
                lines.append(trade_msg)
                paint()
                return False
            pets = "#".join(
                str(pet["name"])
                + "^"
                + str(int(pet["lv"]))
                + "^"
                + (str(pet["id"]) if pet.get("id") else "-")
                for pet in taken
            )
            ok, _msg = call(
                r_iid,
                r_name,
                "relay_pet_place_batch",
                timeout=240,
                slots=",".join(str(int(pet["slot"])) for pet in taken),
                pets=pets,
            )
            if not self._relay_alive(gen):
                return None
            if not ok:
                stop_at(receiver, "第" + str(round_no) + "轮分发失败")
                return False
        self._relay_set_status(giver.id, "设置最高出战")
        lines.append(giver.label + " 每个角色把最高等级宠物设出战")
        paint()
        ok, _msg = call(g_iid, g_name, "relay_pet_top", timeout=40)
        if not self._relay_alive(gen):
            return None
        if not ok:
            stop_at(giver, "设置最高出战失败")
            return False
        return True

    def _relay_run_once(self, gen: int) -> None:
        """起始角色传给左侧第一个。不跑挑战。"""

        class Who:
            def __init__(self, iid: str, name: str) -> None:
                self.id = iid
                self.iid = iid
                self.label = name

        main_iid = self._relay_main_iid
        order_entries = [dict(e) for e in self._relay_order_entries if e.get("iid") != main_iid]
        if not main_iid or not order_entries:
            self._relay_log("先选起始角色，并加入下一个角色")
            return
        main = Who(main_iid, self._relay_main_name or main_iid)
        nxt = Who(order_entries[0]["iid"], order_entries[0].get("name") or order_entries[0]["iid"])
        windows: dict[str, tuple[str, str]] = {}
        iids: list[str] = []
        for who in (main, nxt):
            if not ipc.bridge_alive(who.iid):
                self._relay_set_status(who.id, "不在线")
                self._relay_log(who.label + " 不在线")
                return
            windows[who.id] = (who.iid, who.label)
            iids.append(who.iid)
        self._relay_iids = iids
        lines: list[str] = []

        def paint() -> None:
            if not self._relay_alive(gen):
                return
            text = "\n".join(lines)

            def ui() -> None:
                if not hasattr(self, "relay_log"):
                    return
                self.relay_log.configure(state=tk.NORMAL)
                self.relay_log.delete("1.0", tk.END)
                self.relay_log.insert(tk.END, text)
                self.relay_log.see(tk.END)
                self.relay_log.configure(state=tk.DISABLED)

            self.root.after(0, ui)

        def call(iid: str, who: str, cmd: str, timeout: float = 90.0, **params):
            if not self._relay_alive(gen):
                return False, "已停止"
            return self._start_and_wait(
                iid,
                who,
                cmd,
                lines,
                paint,
                gen,
                timeout=timeout,
                gen_attr="_relay_gen",
                **params,
            )

        def stop_at(acc, why: str) -> None:
            self._relay_set_status(acc.id, why)
            lines.append(acc.label + " " + why)
            paint()

        lines.append(main.label + " 只传递给 " + nxt.label)
        paint()
        hopped = self._relay_transfer_hop(
            main, nxt, windows, call, lines, paint, gen, stop_at
        )
        if hopped is None or not self._relay_alive(gen):
            return
        if not hopped:
            return
        self._relay_set_status(main.id, "已交出")
        self._relay_set_status(nxt.id, "已接过")
        lines.append("传递一次完成")
        paint()

    def _relay_run_solo(self, gen: int) -> None:
        """起始角色自己打一轮。不查出战宠，不回城切线，不传宠。"""

        class Who:
            def __init__(self, iid: str, name: str) -> None:
                self.id = iid
                self.iid = iid
                self.label = name

        main_iid = self._relay_main_iid
        if not main_iid:
            self._relay_log("先选起始角色")
            return
        main = Who(main_iid, self._relay_main_name or main_iid)
        if not ipc.bridge_alive(main.iid):
            self._relay_set_status(main.id, "不在线")
            self._relay_log(main.label + " 不在线")
            return
        self._relay_iids = [main.iid]
        lines: list[str] = []

        def paint() -> None:
            if not self._relay_alive(gen):
                return
            text = "\n".join(lines)

            def ui() -> None:
                if not hasattr(self, "relay_log"):
                    return
                self.relay_log.configure(state=tk.NORMAL)
                self.relay_log.delete("1.0", tk.END)
                self.relay_log.insert(tk.END, text)
                self.relay_log.see(tk.END)
                self.relay_log.configure(state=tk.DISABLED)

            self.root.after(0, ui)

        def call(iid: str, who: str, cmd: str, timeout: float = 90.0, **params):
            if not self._relay_alive(gen):
                return False, "已停止"
            return self._start_and_wait(
                iid,
                who,
                cmd,
                lines,
                paint,
                gen,
                timeout=timeout,
                gen_attr="_relay_gen",
                **params,
            )

        self._relay_set_status(main.id, "脚本执行中")
        lines.append(main.label + " 独自挑战")
        paint()
        script_status = self._relay_run_script(main, main.iid, main.label, call, lines, paint, gen)
        if script_status is None or not self._relay_alive(gen):
            return
        paint()

    def _relay_trade_pet(
        self,
        giver_iid: str,
        giver_name: str,
        recv_iid: str,
        recv_name: str,
        pet_indexes: str,
        count: int,
        lines: list[str],
        paint,
        gen: int,
    ) -> tuple[bool, str]:
        uid_a = self._trade_uid_from_state(ipc.read_state(giver_iid))
        uid_b = self._trade_uid_from_state(ipc.read_state(recv_iid))
        if not uid_a or not uid_b:
            return False, "读不到角色"
        before_b = int((ipc.read_state(recv_iid) or {}).get("ctrl_unix") or 0)
        req = ipc.send_command(
            recv_iid, "relay_pet_recv", expect_uid=uid_a, count=int(count)
        )
        ok, ack = ipc.wait_ack(recv_iid, req, timeout=8)
        msg = str((ack or {}).get("msg") or "")
        if not ok or not msg.startswith("已启动"):
            return False, "接收未启动 " + msg
        lines.append("执行中 " + recv_name + "：" + msg)
        idx_b = len(lines) - 1
        paint()
        time.sleep(0.4)
        if not self._relay_alive(gen):
            return False, "已停止"
        before_a = int((ipc.read_state(giver_iid) or {}).get("ctrl_unix") or 0)
        req = ipc.send_command(
            giver_iid, "relay_pet_send", partner_uid=uid_b, pet_indexes=pet_indexes
        )
        ok, ack = ipc.wait_ack(giver_iid, req, timeout=8)
        msg = str((ack or {}).get("msg") or "")
        if not ok or not msg.startswith("已启动"):
            return False, "发起未启动 " + msg
        lines.append("执行中 " + giver_name + "：" + msg)
        idx_a = len(lines) - 1
        paint()
        done = self._wait_ctrl_pair(
            [
                {
                    "iid": recv_iid,
                    "name": recv_name,
                    "before": before_b,
                    "idx": idx_b,
                    "miss": 0,
                    "ok": False,
                    "msg": "",
                },
                {
                    "iid": giver_iid,
                    "name": giver_name,
                    "before": before_a,
                    "idx": idx_a,
                    "miss": 0,
                    "ok": False,
                    "msg": "",
                },
            ],
            lines,
            paint,
            gen,
            "_relay_gen",
            timeout=100,
        )
        if not done:
            return False, "已停止"
        detail = " / ".join(
            (item.get("name") or "") + "：" + (item.get("msg") or "") for item in done
        )
        if not all(bool(item.get("ok")) for item in done):
            return False, "交易没有成功 " + detail
        self._relay_log("交易完成，等 1 秒再出战。 " + detail)
        time.sleep(1)
        if not self._relay_alive(gen):
            return False, "已停止"
        return True, "已交易"

    def _build_pet_trade_tab(self, tab: ttk.Frame) -> None:
        ttk.Label(
            tab,
            text=(
                "宠装交易：多个账号把身上未绑定的宠装交易给一个账号。"
                "不走超银，一格一件。每成交一轮，接收方把能凑齐的宠装合成掉（3 件同部位同级 → 1 件）。"
                "给出方没有宠装，或接收方满包且合成腾不出空位，就结束。"
                "未勾选锁定坐标时回城点2→1000(65,73)；勾选后以被交易对象坐标为准。"
                "蓝=排队，黄=正在交易，白=已跑完。"
            ),
            foreground="#666",
            wraplength=900,
        ).pack(anchor=tk.W, pady=(4, 8))

        frm = ttk.LabelFrame(tab, text="宠装交易", padding=10)
        frm.pack(fill=tk.BOTH, expand=False, pady=(0, 8))
        mid = ttk.Frame(frm)
        mid.pack(fill=tk.BOTH, expand=True)

        left = ttk.Frame(mid)
        left.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        ttk.Label(left, text="交易对象（可多个，排队顺序）").pack(anchor=tk.W)
        list_wrap = ttk.Frame(left)
        list_wrap.pack(fill=tk.BOTH, expand=True, pady=(4, 0))
        self.pet_trade_sender_list = tk.Listbox(
            list_wrap,
            height=8,
            exportselection=False,
            activestyle="dotbox",
            font=("Microsoft YaHei UI", 10),
            selectmode=tk.EXTENDED,
        )
        sb = ttk.Scrollbar(
            list_wrap, orient=tk.VERTICAL, command=self.pet_trade_sender_list.yview
        )
        self.pet_trade_sender_list.configure(yscrollcommand=sb.set)
        self.pet_trade_sender_list.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        sb.pack(side=tk.RIGHT, fill=tk.Y)

        add_row = ttk.Frame(left)
        add_row.pack(fill=tk.X, pady=(6, 0))
        self.pet_trade_add_sender_cb = ttk.Combobox(
            add_row,
            textvariable=self.pet_trade_add_sender_var,
            width=40,
            state="readonly",
        )
        self.pet_trade_add_sender_cb.pack(side=tk.LEFT, fill=tk.X, expand=True)
        ttk.Button(add_row, text="加入", command=self._pet_trade_add_sender, width=6).pack(
            side=tk.LEFT, padx=(6, 0)
        )
        ttk.Button(
            add_row, text="一键加入", command=self._pet_trade_add_all_watched, width=8
        ).pack(side=tk.LEFT, padx=(4, 0))
        ttk.Button(
            add_row, text="移除", command=self._pet_trade_remove_senders, width=6
        ).pack(side=tk.LEFT, padx=(4, 0))

        right = ttk.Frame(mid, padding=(16, 0, 0, 0))
        right.pack(side=tk.LEFT, fill=tk.Y)
        ttk.Label(right, text="被交易对象（单个）").pack(anchor=tk.W)
        self.pet_trade_receiver_cb = ttk.Combobox(
            right,
            textvariable=self.pet_trade_receiver_var,
            width=36,
            state="readonly",
        )
        self.pet_trade_receiver_cb.pack(anchor=tk.W, pady=(4, 0))
        ttk.Checkbutton(
            right,
            text="锁定坐标",
            variable=self.pet_trade_lock_pos_var,
            command=self._save_pet_trade_settings,
        ).pack(anchor=tk.W, pady=(8, 0))
        ttk.Label(
            right,
            text="勾选后以被交易对象坐标为准：交易对象走过去。这个选项会记住。",
            foreground="#888",
            wraplength=260,
            justify=tk.LEFT,
        ).pack(anchor=tk.W, pady=(2, 0))

        btn_row = ttk.Frame(frm)
        btn_row.pack(fill=tk.X, pady=(10, 0))
        ttk.Button(
            btn_row, text="刷新窗口列表", command=self._refresh_trade_windows, width=12
        ).pack(side=tk.LEFT)
        ttk.Button(
            btn_row, text="开始单次交易", command=self.start_single_pet_trade, width=12
        ).pack(side=tk.LEFT, padx=(8, 0))
        ttk.Button(
            btn_row, text="全部交易", command=self.start_all_pet_trades, width=10
        ).pack(side=tk.LEFT, padx=(8, 0))
        ttk.Button(
            btn_row, text="一键停止", command=self.stop_pet_trade, width=10
        ).pack(side=tk.LEFT, padx=(8, 0))

        ttk.Label(tab, text="日志").pack(anchor=tk.W, pady=(8, 0))
        self.pet_trade_result = tk.Text(tab, wrap=tk.WORD, state=tk.DISABLED, height=14)
        self.pet_trade_result.pack(fill=tk.BOTH, expand=True, pady=(4, 0))
        self._set_pet_trade_result(
            "尚未开始。刷新后把窗口加入交易对象，选好被交易对象，再单次或全部交易。"
        )
        self._refresh_trade_windows()

    def _build_gold_pet_tab(self, tab: ttk.Frame) -> None:
        self._gold_pet_entries: list[dict] = []
        self._gold_pet_gen = 0
        self._gold_pet_running = False
        self.gold_pet_add_var = tk.StringVar(value="")
        self.gold_pet_target_var = tk.StringVar(value="")
        self.card_pet_kind = tk.StringVar(value="")
        choose = ttk.LabelFrame(tab, text="先选择", padding=8)
        choose.pack(fill=tk.X, pady=(0, 8))
        ttk.Label(
            choose,
            text="点进来后先选金卡或银卡。两边都是交易并分解 1 级宠，逻辑相同。",
            foreground="#666",
        ).pack(anchor=tk.W)
        pick = ttk.Frame(choose)
        pick.pack(anchor=tk.W, pady=(6, 0))
        ttk.Radiobutton(
            pick,
            text="金卡",
            value="gold",
            variable=self.card_pet_kind,
            command=self._card_pet_show_body,
        ).pack(side=tk.LEFT)
        ttk.Radiobutton(
            pick,
            text="银卡",
            value="silver",
            variable=self.card_pet_kind,
            command=self._card_pet_show_body,
        ).pack(side=tk.LEFT, padx=(16, 0))
        self._card_pet_body = ttk.Frame(tab)
        self.gold_pet_desc = ttk.Label(
            self._card_pet_body,
            text="",
            foreground="#666",
            wraplength=900,
            justify=tk.LEFT,
        )
        self.gold_pet_desc.pack(anchor=tk.W, pady=(0, 8))
        body = ttk.Frame(self._card_pet_body)
        body.pack(fill=tk.BOTH, expand=True)
        left = ttk.LabelFrame(body, text="给出账号", padding=8)
        left.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        self.gold_pet_list = tk.Listbox(left, height=8, exportselection=False)
        self.gold_pet_list.pack(fill=tk.BOTH, expand=True)
        add_row = ttk.Frame(left)
        add_row.pack(fill=tk.X, pady=(6, 0))
        self.gold_pet_add_cb = ttk.Combobox(
            add_row, textvariable=self.gold_pet_add_var, state="readonly"
        )
        self.gold_pet_add_cb.pack(side=tk.LEFT, fill=tk.X, expand=True)
        ttk.Button(add_row, text="加入", command=self._gold_pet_add, width=6).pack(
            side=tk.LEFT, padx=(6, 0)
        )
        ttk.Button(add_row, text="一键加入", command=self._gold_pet_add_all, width=8).pack(
            side=tk.LEFT, padx=(6, 0)
        )
        ttk.Button(add_row, text="移除", command=self._gold_pet_remove, width=6).pack(
            side=tk.LEFT, padx=(6, 0)
        )
        right = ttk.LabelFrame(body, text="目标账号", padding=8)
        right.pack(side=tk.LEFT, fill=tk.Y, padx=(8, 0))
        self.gold_pet_target_cb = ttk.Combobox(
            right, textvariable=self.gold_pet_target_var, width=36, state="readonly"
        )
        self.gold_pet_target_cb.pack(anchor=tk.W)
        btn_row = ttk.Frame(self._card_pet_body)
        btn_row.pack(fill=tk.X, pady=(10, 0))
        ttk.Button(btn_row, text="刷新窗口列表", command=self._refresh_trade_windows, width=12).pack(
            side=tk.LEFT
        )
        ttk.Button(btn_row, text="开始汇总", command=self.start_gold_pet, width=10).pack(
            side=tk.LEFT, padx=(8, 0)
        )
        ttk.Button(btn_row, text="一键停止", command=self.stop_gold_pet, width=10).pack(
            side=tk.LEFT, padx=(8, 0)
        )
        ttk.Label(self._card_pet_body, text="日志").pack(anchor=tk.W, pady=(8, 0))
        self.gold_pet_result = tk.Text(self._card_pet_body, wrap=tk.WORD, state=tk.DISABLED, height=12)
        self.gold_pet_result.pack(fill=tk.BOTH, expand=True, pady=(4, 0))
        self._set_gold_pet_result("尚未开始。")
        self._refresh_trade_windows()

    def _card_pet_show_body(self) -> None:
        kind = self.card_pet_kind.get()
        if kind not in ("gold", "silver"):
            return
        if self._gold_pet_running and kind != getattr(self, "_card_pet_running_kind", kind):
            self.card_pet_kind.set(getattr(self, "_card_pet_running_kind", "gold"))
            messagebox.showinfo("金银卡宠", "汇总进行中，不能换档。", parent=self.root)
            return
        name = "银卡" if kind == "silver" else "金卡"
        self.gold_pet_desc.configure(
            text=(
                "多个账号把 1 级" + name + "宠汇总给一个账号。"
                "每个窗口先把队员的 1 级" + name + "宠一只只交给队长，队长宠物栏满了就先传给目标。"
                "目标宠物栏满了会先弹出回收确认并回收 1 级" + name + "宠，再继续交易。"
                "开始后会做二级验证，并走到交易点 1000(65,73)。"
                "锁定、穿了灵装的不交。队长自己回收用指令页「队长回收" + name + "宠」。"
            )
        )
        if not self._card_pet_body.winfo_ismapped():
            self._card_pet_body.pack(fill=tk.BOTH, expand=True)

    def _set_gold_pet_result(self, text: str) -> None:
        w = getattr(self, "gold_pet_result", None)
        if w is None:
            return
        w.configure(state=tk.NORMAL)
        w.delete("1.0", tk.END)
        w.insert(tk.END, text or "")
        w.configure(state=tk.DISABLED)
        self._scroll_log_to_end(w)

    def _gold_pet_add(self) -> None:
        lab = (self.gold_pet_add_var.get() or "").strip()
        iid = self._trade_label_to_iid.get(lab, "")
        if not iid:
            messagebox.showwarning("金卡宠", "请先刷新并选择窗口。", parent=self.root)
            return
        target = self._trade_label_to_iid.get((self.gold_pet_target_var.get() or "").strip(), "")
        if target and iid == target:
            messagebox.showwarning("金卡宠", "目标账号不能同时是给出账号。", parent=self.root)
            return
        if any(e["iid"] == iid for e in self._gold_pet_entries):
            return
        st = ipc.read_state(iid) or {}
        self._gold_pet_entries.append({"iid": iid, "label": lab, "name": str(st.get("name") or iid)})
        self.gold_pet_list.insert(tk.END, lab)

    def _gold_pet_add_all(self) -> None:
        self._refresh_trade_windows()
        watch = set(getattr(self.monitor, "_watch", set()) or set())
        target = self._trade_label_to_iid.get((self.gold_pet_target_var.get() or "").strip(), "")
        have = {e["iid"] for e in self._gold_pet_entries}
        for lab, iid in list(self._trade_label_to_iid.items()):
            if not iid or iid not in watch or iid in have or iid == target:
                continue
            st = ipc.read_state(iid) or {}
            self._gold_pet_entries.append({"iid": iid, "label": lab, "name": str(st.get("name") or iid)})
            self.gold_pet_list.insert(tk.END, lab)
            have.add(iid)

    def _gold_pet_remove(self) -> None:
        for i in reversed(list(self.gold_pet_list.curselection())):
            if 0 <= i < len(self._gold_pet_entries):
                self._gold_pet_entries.pop(i)
            self.gold_pet_list.delete(i)

    def _gold_pet_parse(self, msg: str) -> dict:
        out = {"member": 0, "cap": 0, "free": 0}
        for part in str(msg or "").split():
            if "=" not in part:
                continue
            key, val = part.split("=", 1)
            if key in out:
                try:
                    out[key] = int(val)
                except ValueError:
                    pass
        return out

    def start_gold_pet(self) -> None:
        if self.card_pet_kind.get() not in ("gold", "silver"):
            messagebox.showwarning("金银卡宠", "请先选择金卡或银卡。", parent=self.root)
            return
        if self._gold_pet_running:
            messagebox.showinfo("金银卡宠", "已经在汇总。", parent=self.root)
            return
        if not self._gold_pet_entries:
            messagebox.showwarning("金卡宠", "请先加入给出账号。", parent=self.root)
            return
        lab = (self.gold_pet_target_var.get() or "").strip()
        target = self._trade_label_to_iid.get(lab, "")
        if not target:
            messagebox.showwarning("金卡宠", "请先选择目标账号。", parent=self.root)
            return
        if any(e["iid"] == target for e in self._gold_pet_entries):
            messagebox.showwarning("金银卡宠", "目标账号不要放在给出列表里。", parent=self.root)
            return
        if not self._confirm_card_pet_danger():
            return
        self._card_pet_running_kind = self.card_pet_kind.get()
        st = ipc.read_state(target) or {}
        name = str(st.get("name") or target)
        senders = [dict(e) for e in self._gold_pet_entries]
        self._gold_pet_gen += 1
        gen = self._gold_pet_gen
        self._gold_pet_running = True
        threading.Thread(
            target=self._gold_pet_work,
            args=(gen, target, name, senders),
            daemon=True,
        ).start()

    def stop_gold_pet(self) -> None:
        self._gold_pet_gen += 1
        self._gold_pet_running = False
        iids = [e["iid"] for e in getattr(self, "_gold_pet_entries", [])]
        target = self._trade_label_to_iid.get((self.gold_pet_target_var.get() or "").strip(), "")
        if target:
            iids.append(target)
        seen = []
        for iid in iids:
            if iid and iid not in seen:
                seen.append(iid)

        def work() -> None:
            lines = ["已请求停止"]
            self.root.after(0, lambda: self._set_gold_pet_result("\n".join(lines)))
            for iid in seen:
                ipc.send_command(iid, "trade_stop")
            lines.append("已发送停止")
            self.root.after(0, lambda: self._set_gold_pet_result("\n".join(lines)))

        threading.Thread(target=work, daemon=True).start()

    def _gold_pet_work(self, gen: int, target: str, target_name: str, senders: list[dict]) -> None:
        silver = self.card_pet_kind.get() == "silver"
        card = "银卡" if silver else "金卡"
        lines: list[str] = []

        def paint() -> None:
            if gen != self._gold_pet_gen:
                return
            self._set_gold_pet_result("\n".join(lines))

        def alive() -> bool:
            return gen == self._gold_pet_gen

        def start_wait(iid, name, cmd, timeout=120.0, **params):
            return self._start_and_wait(
                iid, name, cmd, lines, paint, gen,
                timeout=timeout, gen_attr="_gold_pet_gen", **params,
            )

        try:
            people = [(e["iid"], e.get("name") or e["iid"]) for e in senders]
            people.append((target, target_name))
            lines.append("二级验证")
            self.root.after(0, paint)
            for iid, name in people:
                if not alive():
                    return
                code, err = self._resolve_trade_secondary_code(iid)
                if code is None:
                    lines.append("失败 " + name + " 二级码：" + err)
                    self.root.after(0, paint)
                    return
                ok, _msg = start_wait(iid, name, "trade_security_verify", timeout=40, code=code or "")
                if not ok:
                    return
            lines.append("集合到交易点")
            self.root.after(0, paint)
            for iid, name in people:
                if not alive():
                    return
                if self._trade_at_fixed_spot(iid):
                    lines.append(name + " 已在交易点")
                    self.root.after(0, paint)
                    continue
                ok, _msg = start_wait(iid, name, "trade_goto_spot", timeout=130)
                if not ok:
                    return
            rounds = 0
            same = 0
            last_sig = None
            while alive() and rounds < 300:
                rounds += 1
                acted = False
                sig_parts = []
                for entry in senders:
                    if not alive():
                        return
                    iid = entry["iid"]
                    name = entry.get("name") or iid
                    ok, msg = start_wait(iid, name, "gold_pet_probe", timeout=20, silver=silver)
                    if not ok:
                        return
                    info = self._gold_pet_parse(msg)
                    sig_parts.append((info["member"], info["cap"], info["free"]))
                    lines.append(
                        name + " 队员" + str(info["member"])
                        + " 队长" + str(info["cap"]) + " 空位" + str(info["free"])
                    )
                    self.root.after(0, paint)
                    if info["member"] > 0 and info["free"] > 0:
                        ok, msg = start_wait(iid, name, "gold_pet_to_captain", timeout=40, silver=silver)
                        if not ok:
                            return
                        lines.append(name + " " + msg)
                        self.root.after(0, paint)
                        if "已交给队长" in msg:
                            acted = True
                            break
                        if "队长已满" not in msg and "没有可交" not in msg:
                            acted = True
                            break
                    if info["cap"] <= 0:
                        if info["member"] > 0 and info["free"] <= 0:
                            lines.append("失败：" + name + " 队长宠物栏已满，没有可传的1级" + card + "宠")
                            self.root.after(0, paint)
                            return
                        continue
                    ok, msg = start_wait(target, target_name, "gold_pet_probe", timeout=20, silver=silver)
                    if not ok:
                        return
                    dest = self._gold_pet_parse(msg)
                    if dest["free"] <= 0:
                        lines.append(target_name + " 宠物栏已满，回收1级" + card + "宠")
                        self.root.after(0, paint)
                        ok, msg = start_wait(
                            target, target_name, "gold_pet_recycle", timeout=40, all=False, silver=silver
                        )
                        if not ok or "已回收" not in msg:
                            lines.append("失败：目标满了，且没有可回收的1级" + card + "宠。" + (msg or ""))
                            self.root.after(0, paint)
                            return
                        lines.append(target_name + " " + msg)
                        self.root.after(0, paint)
                        acted = True
                        break
                    uid_a = self._trade_uid_from_state(ipc.read_state(iid))
                    uid_b = self._trade_uid_from_state(ipc.read_state(target))
                    if not uid_a or not uid_b:
                        lines.append("失败：读不到角色")
                        self.root.after(0, paint)
                        return
                    lines.append(name + " → " + target_name + " 交易1只")
                    self.root.after(0, paint)
                    before_b = int((ipc.read_state(target) or {}).get("ctrl_unix") or 0)
                    req = ipc.send_command(target, "gold_pet_recv", expect_uid=uid_a, silver=silver)
                    ok, ack = ipc.wait_ack(target, req, timeout=8)
                    msg = str((ack or {}).get("msg") or "")
                    if not ok or not msg.startswith("已启动"):
                        lines.append("失败 " + target_name + " 接收：" + (msg or "无应答"))
                        self.root.after(0, paint)
                        return
                    lines.append("执行中 " + target_name + "：" + msg)
                    idx_b = len(lines) - 1
                    self.root.after(0, paint)
                    time.sleep(0.4)
                    before_a = int((ipc.read_state(iid) or {}).get("ctrl_unix") or 0)
                    req = ipc.send_command(iid, "gold_pet_send", partner_uid=uid_b, silver=silver)
                    ok, ack = ipc.wait_ack(iid, req, timeout=8)
                    msg = str((ack or {}).get("msg") or "")
                    if not ok or not msg.startswith("已启动"):
                        lines.append("失败 " + name + " 发起：" + (msg or "无应答"))
                        self.root.after(0, paint)
                        return
                    lines.append("执行中 " + name + "：" + msg)
                    idx_a = len(lines) - 1
                    self.root.after(0, paint)
                    done = self._wait_ctrl_pair(
                        [
                            {
                                "iid": target,
                                "name": target_name,
                                "before": before_b,
                                "idx": idx_b,
                                "miss": 0,
                                "ok": False,
                                "msg": "",
                            },
                            {
                                "iid": iid,
                                "name": name,
                                "before": before_a,
                                "idx": idx_a,
                                "miss": 0,
                                "ok": False,
                                "msg": "",
                            },
                        ],
                        lines,
                        paint,
                        gen,
                        "_gold_pet_gen",
                        timeout=100,
                    )
                    if not done:
                        return
                    if not all(bool(x.get("ok")) for x in done):
                        lines.append("失败：这一只没有交易成功")
                        self.root.after(0, paint)
                        return
                    acted = True
                    break
                sig = tuple(sig_parts)
                if sig == last_sig and not acted:
                    same += 1
                else:
                    same = 0
                last_sig = sig
                if not acted:
                    lines.append("完成：给出账号没有待传的1级" + card + "宠")
                    self.root.after(0, paint)
                    return
                if same >= 3:
                    lines.append("停止：连续没有变化")
                    self.root.after(0, paint)
                    return
            if alive():
                lines.append("停止：轮次过多")
                self.root.after(0, paint)
        finally:
            if gen == self._gold_pet_gen:
                self._gold_pet_running = False

    def _set_pet_trade_result(self, text: str) -> None:
        w = getattr(self, "pet_trade_result", None)
        if w is None:
            return
        w.configure(state=tk.NORMAL)
        w.delete("1.0", tk.END)
        w.insert(tk.END, text or "")
        w.configure(state=tk.DISABLED)
        self._scroll_log_to_end(w)

    def _build_pet_view_tab(self, tab: ttk.Frame) -> None:
        self.pet_view_var = tk.StringVar(value="")
        ttk.Label(
            tab,
            text=(
                "选一个窗口，查看它队长背包里的宠装。"
                "每件显示图标和名字，词条写成当前值/上限，顶满的后面标满。"
                "物理和法术评价都加上装备本身的分数，用较高的那个排序。"
                "不看身上装备、仓库和超银。"
            ),
            foreground="#666",
            wraplength=900,
        ).pack(anchor=tk.W, pady=(4, 8))
        row = ttk.Frame(tab)
        row.pack(fill=tk.X)
        ttk.Label(row, text="窗口").pack(side=tk.LEFT)
        self.pet_view_cb = ttk.Combobox(
            row,
            textvariable=self.pet_view_var,
            width=48,
            state="readonly",
        )
        self.pet_view_cb.pack(side=tk.LEFT, padx=(8, 0), fill=tk.X, expand=True)
        ttk.Button(row, text="刷新", command=self._refresh_trade_windows, width=8).pack(
            side=tk.LEFT, padx=(8, 0)
        )
        ttk.Button(row, text="查看", command=self._pet_view_run, width=8).pack(
            side=tk.LEFT, padx=(8, 0)
        )
        self.pet_view_result = tk.Text(
            tab,
            wrap=tk.WORD,
            state=tk.DISABLED,
            font=("Microsoft YaHei UI", 10),
        )
        self.pet_view_result.pack(fill=tk.BOTH, expand=True, pady=(8, 0))
        self._set_pet_view_result("选好窗口后点查看。")
        self._refresh_trade_windows()

    def _set_pet_view_result(self, text: str) -> None:
        w = getattr(self, "pet_view_result", None)
        if w is None:
            return
        paint_pet_equip_view(w, text or "")
        self._scroll_log_to_end(w)

    def _pet_view_run(self) -> None:
        lab = self.pet_view_var.get().strip()
        iid = self._trade_label_to_iid.get(lab, "")
        if not iid:
            messagebox.showwarning("宠装查看", "请先刷新并选择一个窗口。", parent=self.root)
            return
        self._set_pet_view_result("正在读取 " + lab + " …")

        def work() -> None:
            req = ipc.send_command(iid, "pet_equip_view")
            ok, ack = ipc.wait_ack(iid, req, timeout=12)
            msg = str((ack or {}).get("msg") or "").strip()
            if not msg:
                msg = "无应答" if not ok else "没有内容"

            def paint() -> None:
                self._set_pet_view_result(msg)

            self.root.after(0, paint)

        threading.Thread(target=work, daemon=True).start()

    def _build_baptism_view_tab(self, tab: ttk.Frame) -> None:
        self.baptism_view_var = tk.StringVar(value="")
        self._baptism_view_raw = ""
        self._baptism_busy = False
        ttk.Label(
            tab,
            text=(
                "选一个窗口，查看它队长背包里的洗礼项链。"
                "只看生命、攻击、闪避、必杀、命中。勾上的词条相加，大于等于填写的数就保留，多条是或者。"
                "先点预筛选看哪些会卖，再点一键卖出。卖出的格子由这里算好后发给游戏。"
                "一键鉴定会把背包里未鉴定的道具都鉴定完，不只项链。"
                "不看身上装备、仓库和超银。"
            ),
            foreground="#666",
            wraplength=900,
        ).pack(anchor=tk.W, pady=(4, 8))
        row = ttk.Frame(tab)
        row.pack(fill=tk.X)
        ttk.Label(row, text="窗口").pack(side=tk.LEFT)
        self.baptism_view_cb = ttk.Combobox(
            row,
            textvariable=self.baptism_view_var,
            width=42,
            state="readonly",
        )
        self.baptism_view_cb.pack(side=tk.LEFT, padx=(8, 0), fill=tk.X, expand=True)
        ttk.Button(row, text="刷新", command=self._refresh_trade_windows, width=8).pack(
            side=tk.LEFT, padx=(8, 0)
        )
        ttk.Button(row, text="查看", command=self._baptism_view_run, width=8).pack(
            side=tk.LEFT, padx=(8, 0)
        )
        ttk.Button(row, text="一键鉴定", command=self._baptism_appraise_run, width=10).pack(
            side=tk.LEFT, padx=(8, 0)
        )
        ttk.Button(row, text="预筛选", command=self._baptism_preview, width=8).pack(
            side=tk.LEFT, padx=(8, 0)
        )
        ttk.Button(row, text="一键卖出不达标", command=self._baptism_sell_run, width=14).pack(
            side=tk.LEFT, padx=(8, 0)
        )
        result_wrap = ttk.Frame(tab)
        result_wrap.pack(fill=tk.BOTH, expand=True, pady=(8, 0))
        self.baptism_view_result = tk.Text(
            result_wrap,
            wrap=tk.WORD,
            state=tk.DISABLED,
            height=16,
            font=("Microsoft YaHei UI", 10),
        )
        result_scroll = ttk.Scrollbar(
            result_wrap, orient=tk.VERTICAL, command=self.baptism_view_result.yview
        )
        self.baptism_view_result.configure(yscrollcommand=result_scroll.set)
        self.baptism_view_result.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        result_scroll.pack(side=tk.RIGHT, fill=tk.Y)
        self.baptism_rules_editor = KeepRuleEditor(tab, load_saved_rules(load_settings()))
        save_row = ttk.Frame(tab)
        save_row.pack(fill=tk.X, pady=(4, 0))
        ttk.Button(save_row, text="保存条件", command=self._save_baptism_rules, width=12).pack(
            side=tk.RIGHT
        )
        self._set_baptism_view_result("选好窗口后点查看，再点预筛选。")
        self._refresh_trade_windows()

    def _baptism_rules(self) -> list:
        editor = getattr(self, "baptism_rules_editor", None)
        return editor.dump() if editor is not None else []

    def _save_baptism_rules(self, paint: bool = True) -> bool:
        editor = getattr(self, "baptism_rules_editor", None)
        if editor is None:
            return False
        cfg = load_settings()
        cfg["central_baptism_keep"] = editor.dump()
        try:
            save_settings(cfg)
        except OSError as ex:
            messagebox.showerror("洗礼查看", "保存条件失败：" + str(ex), parent=self.root)
            return False
        if paint:
            self._paint_baptism_view()
        return True

    def _baptism_preview(self) -> None:
        if not (self._baptism_view_raw or "").startswith("已查看"):
            messagebox.showinfo("洗礼查看", "请先点查看，读到队长背包后再预筛选。", parent=self.root)
            return
        self._save_baptism_rules(paint=True)

    def _set_baptism_view_result(self, text: str) -> None:
        w = getattr(self, "baptism_view_result", None)
        if w is None:
            return
        w.configure(state=tk.NORMAL)
        w.delete("1.0", tk.END)
        w.insert(tk.END, text or "")
        w.configure(state=tk.DISABLED)
        w.see("1.0")

    def _paint_baptism_view(self) -> None:
        self._set_baptism_view_result(
            format_baptism_view(self._baptism_view_raw, self._baptism_rules())
        )

    def _baptism_window(self):
        lab = self.baptism_view_var.get().strip()
        iid = self._trade_label_to_iid.get(lab, "")
        return lab, iid

    def _baptism_view_run(self) -> None:
        lab, iid = self._baptism_window()
        if not iid:
            messagebox.showwarning("洗礼查看", "请先刷新并选择一个窗口。", parent=self.root)
            return
        if self._baptism_busy:
            return
        self._save_baptism_rules(paint=False)
        self._baptism_busy = True
        self._set_baptism_view_result("正在读取 " + lab + " …")

        def work() -> None:
            req = ipc.send_command(iid, "baptism_view")
            ok, ack = ipc.wait_ack(iid, req, timeout=12)
            msg = str((ack or {}).get("msg") or "").strip()
            if not msg:
                msg = "无应答" if not ok else "没有内容"

            def paint() -> None:
                self._baptism_busy = False
                self._baptism_view_raw = msg
                self._paint_baptism_view()

            self.root.after(0, paint)

        threading.Thread(target=work, daemon=True).start()

    def _baptism_sell_run(self) -> None:
        lab, iid = self._baptism_window()
        if not iid:
            messagebox.showwarning("洗礼查看", "请先刷新并选择一个窗口。", parent=self.root)
            return
        rules = self._baptism_rules()
        if not active_rules(rules):
            messagebox.showwarning("洗礼查看", "请先勾选词条并填写大于等于的数。", parent=self.root)
            return
        if not (self._baptism_view_raw or "").startswith("已查看"):
            messagebox.showinfo("洗礼查看", "请先点查看。", parent=self.root)
            return
        grids = failing_grids(self._baptism_view_raw, rules)
        if not grids:
            messagebox.showinfo("洗礼查看", "预筛选后没有要卖的项链。", parent=self.root)
            return
        self._save_baptism_rules(paint=False)
        indexes = ",".join(str(n) for n in grids)
        shown = ",".join(str(bag_slot(n)) for n in grids)
        self._baptism_run_job(iid, "baptism_sell", {"indexes": indexes}, "正在卖出格子 " + shown)

    def _baptism_appraise_run(self) -> None:
        lab, iid = self._baptism_window()
        if not iid:
            messagebox.showwarning("洗礼查看", "请先刷新并选择一个窗口。", parent=self.root)
            return
        self._baptism_run_job(iid, "baptism_appraise", {}, "正在鉴定 " + lab + " …")

    def _baptism_run_job(self, iid: str, cmd: str, args: dict, waiting: str) -> None:
        if self._baptism_busy:
            return
        self._baptism_busy = True
        self._set_baptism_view_result(waiting)
        before = ipc.read_state(iid) or {}
        before_unix = int(before.get("ctrl_unix") or 0)
        before_msg = str(before.get("ctrl_msg") or "")

        def work() -> None:
            msg = ""
            try:
                req = ipc.send_command(iid, cmd, **(args or {}))
                ok, ack = ipc.wait_ack(iid, req, timeout=12)
                msg = str((ack or {}).get("msg") or "").strip()
                if msg.startswith("已启动"):
                    deadline = time.time() + 180
                    while time.time() < deadline:
                        time.sleep(0.6)
                        st = ipc.read_state(iid) or {}
                        unix = int(st.get("ctrl_unix") or 0)
                        cmsg = str(st.get("ctrl_msg") or "").strip()
                        newer = unix > before_unix or (unix == before_unix and cmsg != before_msg)
                        if newer and cmsg and not cmsg.startswith("进行中"):
                            msg = cmsg
                            break
                    else:
                        msg = "鉴定或卖出还没结束"
                elif not msg:
                    msg = "无应答" if not ok else "没有内容"
            except Exception as ex:
                msg = "发送失败：" + str(ex)

            def paint() -> None:
                self._baptism_busy = False
                self._set_baptism_view_result(show_bag_slots(msg))
                if cmd == "baptism_sell" or msg.startswith("已鉴定"):
                    self._baptism_view_run()

            self.root.after(0, paint)

        threading.Thread(target=work, daemon=True).start()

    def _save_pet_trade_settings(self) -> None:
        cfg = load_settings()
        cfg["central_pet_trade_lock_pos"] = bool(self.pet_trade_lock_pos_var.get())
        try:
            save_settings(cfg)
        except OSError:
            pass

    def _pet_trade_paint_row(self, index: int, status: str) -> None:
        lb = getattr(self, "pet_trade_sender_list", None)
        if lb is None or index < 0 or index >= lb.size():
            return
        colors = {
            "wait": "#5DADE2",
            "run": "#F4D03F",
            "done": "#FFFFFF",
            "idle": "#FFFFFF",
            "fail": "#F5B7B1",
        }
        bg = colors.get(status, "#FFFFFF")
        fg = "#1A1A1A" if status != "wait" else "#0B3040"

        def apply() -> None:
            try:
                lb.itemconfigure(index, bg=bg, fg=fg)
            except tk.TclError:
                pass

        self.root.after(0, apply)

    def _pet_trade_reset_colors(self, mode: str = "wait") -> None:
        for i in range(len(self._pet_trade_sender_entries)):
            self._pet_trade_paint_row(i, mode)

    def _pet_trade_rebuild_sender_listbox(self, keep_colors: bool = False) -> None:
        lb = getattr(self, "pet_trade_sender_list", None)
        if lb is None:
            return
        old_colors = []
        if keep_colors:
            for i in range(lb.size()):
                try:
                    old_colors.append(lb.itemcget(i, "bg"))
                except tk.TclError:
                    old_colors.append("#FFFFFF")
        lb.delete(0, tk.END)
        for e in self._pet_trade_sender_entries:
            iid = e["iid"]
            st = ipc.read_state(iid) or {}
            name = str(st.get("name") or e.get("name") or iid)
            e["name"] = name
            floor = st.get("floor") or 0
            x = st.get("x") or 0
            y = st.get("y") or 0
            label = f"{name}  [{iid}]  {floor}({x},{y})"
            e["label"] = label
            lb.insert(tk.END, label)
        for i, bg in enumerate(old_colors):
            if i < lb.size():
                try:
                    lb.itemconfigure(i, bg=bg or "#FFFFFF")
                except tk.TclError:
                    pass

    def _pet_trade_add_sender(self) -> None:
        lab = (self.pet_trade_add_sender_var.get() or "").strip()
        iid = self._trade_label_to_iid.get(lab, "")
        if not iid:
            messagebox.showwarning("宠装交易", "请先刷新并选择要加入的窗口。", parent=self.root)
            return
        recv_lab = (self.pet_trade_receiver_var.get() or "").strip()
        recv_iid = self._trade_label_to_iid.get(recv_lab, "")
        if recv_iid and iid == recv_iid:
            messagebox.showwarning(
                "宠装交易", "不能把被交易对象加入交易对象列表。", parent=self.root
            )
            return
        if any(e["iid"] == iid for e in self._pet_trade_sender_entries):
            messagebox.showinfo("宠装交易", "该窗口已在交易对象列表中。", parent=self.root)
            return
        st = ipc.read_state(iid) or {}
        name = str(st.get("name") or iid)
        self._pet_trade_sender_entries.append({"iid": iid, "label": lab, "name": name})
        self.pet_trade_sender_list.insert(tk.END, lab)
        self._pet_trade_paint_row(self.pet_trade_sender_list.size() - 1, "idle")

    def _pet_trade_add_all_watched(self) -> None:
        self._refresh_trade_windows()
        watch = set(getattr(self.monitor, "_watch", set()) or set())
        recv_lab = (self.pet_trade_receiver_var.get() or "").strip()
        recv_iid = self._trade_label_to_iid.get(recv_lab, "")
        have = {e["iid"] for e in self._pet_trade_sender_entries}
        added = 0
        for lab, iid in list(self._trade_label_to_iid.items()):
            if not iid or iid not in watch:
                continue
            if recv_iid and iid == recv_iid:
                continue
            if iid in have:
                continue
            st = ipc.read_state(iid) or {}
            name = str(st.get("name") or iid)
            self._pet_trade_sender_entries.append({"iid": iid, "label": lab, "name": name})
            self.pet_trade_sender_list.insert(tk.END, lab)
            self._pet_trade_paint_row(self.pet_trade_sender_list.size() - 1, "idle")
            have.add(iid)
            added += 1
        if added <= 0:
            messagebox.showinfo(
                "宠装交易",
                "没有可加入的监控窗口（已排除被交易对象和列表中已有的）。",
                parent=self.root,
            )

    def _pet_trade_remove_senders(self) -> None:
        sel = list(self.pet_trade_sender_list.curselection())
        if not sel:
            messagebox.showinfo("宠装交易", "请先在列表中选中要移除的交易对象。", parent=self.root)
            return
        for i in reversed(sel):
            if 0 <= i < len(self._pet_trade_sender_entries):
                self._pet_trade_sender_entries.pop(i)
            self.pet_trade_sender_list.delete(i)

    def _pet_trade_resolve_receiver(self) -> tuple[str, str] | None:
        lab_b = (self.pet_trade_receiver_var.get() or "").strip()
        b_iid = self._trade_label_to_iid.get(lab_b, "")
        if not b_iid:
            messagebox.showwarning("宠装交易", "请先选择被交易对象。", parent=self.root)
            return None
        st_b = ipc.read_state(b_iid) or {}
        name_b = str(st_b.get("name") or b_iid)
        return b_iid, name_b

    def stop_pet_trade(self) -> None:
        self._pet_trade_gen = getattr(self, "_pet_trade_gen", 0) + 1
        iids = [x for x in (getattr(self, "_pet_trade_active_iids", None) or []) if x]
        if not iids:
            for e in self._pet_trade_sender_entries:
                iids.append(e["iid"])
            recv_lab = (self.pet_trade_receiver_var.get() or "").strip()
            recv_iid = self._trade_label_to_iid.get(recv_lab, "")
            if recv_iid:
                iids.append(recv_iid)
        seen = set()
        uniq = []
        for iid in iids:
            if iid in seen:
                continue
            seen.add(iid)
            uniq.append(iid)

        def work() -> None:
            lines: list[str] = ["已请求停止宠装交易…"]
            self.root.after(0, lambda: self._set_pet_trade_result("\n".join(lines)))
            if not uniq:
                lines.append("无目标窗口")
                self.root.after(0, lambda: self._set_pet_trade_result("\n".join(lines)))
                return
            for iid in uniq:
                st = ipc.read_state(iid) or {}
                name = str(st.get("name") or iid)
                if not ipc.bridge_alive(iid):
                    lines.append("跳过 " + name + "：窗口离线")
                    self.root.after(
                        0, lambda L=list(lines): self._set_pet_trade_result("\n".join(L))
                    )
                    continue
                req = ipc.send_command(iid, "trade_stop")
                ok, ack = ipc.wait_ack(iid, req, timeout=8)
                msg = str((ack or {}).get("msg") or "")
                lines.append(("成功 " if ok else "失败 ") + name + "：" + (msg or "无应答"))
                self.root.after(
                    0, lambda L=list(lines): self._set_pet_trade_result("\n".join(L))
                )
            lines.append("中控编排已中止")
            self.root.after(0, lambda: self._set_pet_trade_result("\n".join(lines)))

        threading.Thread(target=work, daemon=True).start()

    def start_single_pet_trade(self) -> None:
        if not self._pet_trade_sender_entries:
            messagebox.showwarning("宠装交易", "请先把窗口加入交易对象列表。", parent=self.root)
            return
        recv = self._pet_trade_resolve_receiver()
        if recv is None:
            return
        b_iid, name_b = recv
        sel = list(self.pet_trade_sender_list.curselection())
        idx = int(sel[0]) if sel else 0
        if idx < 0 or idx >= len(self._pet_trade_sender_entries):
            messagebox.showwarning("宠装交易", "交易对象无效。", parent=self.root)
            return
        entry = self._pet_trade_sender_entries[idx]
        a_iid = entry["iid"]
        if a_iid == b_iid:
            messagebox.showwarning(
                "宠装交易", "交易对象与被交易对象不能是同一窗口。", parent=self.root
            )
            return
        self._save_pet_trade_settings()
        st_a0 = ipc.read_state(a_iid) or {}
        st_b0 = ipc.read_state(b_iid) or {}
        uid_a = self._trade_uid_from_state(st_a0)
        uid_b = self._trade_uid_from_state(st_b0)
        name_a = str(st_a0.get("name") or entry.get("name") or a_iid)
        if not uid_a or not uid_b:
            messagebox.showerror(
                "宠装交易",
                "读不到双方 uid。\nA=" + name_a + " B=" + name_b,
                parent=self.root,
            )
            return
        lock_pos = bool(self.pet_trade_lock_pos_var.get())
        self._pet_trade_gen = getattr(self, "_pet_trade_gen", 0) + 1
        gen = self._pet_trade_gen
        self._pet_trade_active_iids = [a_iid, b_iid]
        self._pet_trade_reset_colors("idle")
        self._pet_trade_paint_row(idx, "run")
        self._set_pet_trade_result("单次宠装交易：" + name_a + " → " + name_b + "…")

        def work() -> None:
            lines: list[str] = []

            def paint() -> None:
                if gen != getattr(self, "_pet_trade_gen", 0):
                    return
                self._set_pet_trade_result("\n".join(lines) if lines else "…")

            result = self._run_one_sender_trade(
                a_iid,
                name_a,
                b_iid,
                name_b,
                uid_a,
                uid_b,
                "",
                1,
                False,
                False,
                lines,
                paint,
                gen,
                pet_equip=True,
                lock_pos=lock_pos,
                gen_attr="_pet_trade_gen",
            )
            if gen != getattr(self, "_pet_trade_gen", 0):
                return
            if result == "empty":
                self._pet_trade_paint_row(idx, "done")
                lines.append("单次结束：给出方已无宠装")
            elif result == "full":
                self._pet_trade_paint_row(idx, "done")
                lines.append("单次结束：接收方背包已满，合成没有腾出空位")
            elif result == "cancel":
                lines.append("单次已取消")
            else:
                self._pet_trade_paint_row(idx, "fail")
                lines.append("单次失败")
            self.root.after(0, paint)

        threading.Thread(target=work, daemon=True).start()

    def start_all_pet_trades(self) -> None:
        if not self._pet_trade_sender_entries:
            messagebox.showwarning("宠装交易", "请先把窗口加入交易对象列表。", parent=self.root)
            return
        recv = self._pet_trade_resolve_receiver()
        if recv is None:
            return
        b_iid, name_b = recv
        for e in self._pet_trade_sender_entries:
            if e["iid"] == b_iid:
                messagebox.showwarning(
                    "宠装交易",
                    "被交易对象不能出现在交易对象列表中：" + (e.get("name") or e["iid"]),
                    parent=self.root,
                )
                return
        self._save_pet_trade_settings()
        st_b0 = ipc.read_state(b_iid) or {}
        uid_b = self._trade_uid_from_state(st_b0)
        if not uid_b:
            messagebox.showerror("宠装交易", "读不到被交易对象 uid。", parent=self.root)
            return
        lock_pos = bool(self.pet_trade_lock_pos_var.get())
        senders = list(self._pet_trade_sender_entries)
        self._pet_trade_gen = getattr(self, "_pet_trade_gen", 0) + 1
        gen = self._pet_trade_gen
        self._pet_trade_active_iids = [e["iid"] for e in senders] + [b_iid]
        self._pet_trade_reset_colors("wait")
        self._set_pet_trade_result(
            "全部宠装交易：" + str(len(senders)) + " 个给出方 → " + name_b + "…"
        )

        def work() -> None:
            lines: list[str] = []

            def paint() -> None:
                if gen != getattr(self, "_pet_trade_gen", 0):
                    return
                self._set_pet_trade_result("\n".join(lines) if lines else "…")

            for i, entry in enumerate(senders):
                if gen != getattr(self, "_pet_trade_gen", 0):
                    return
                a_iid = entry["iid"]
                st_a = ipc.read_state(a_iid) or {}
                name_a = str(st_a.get("name") or entry.get("name") or a_iid)
                uid_a = self._trade_uid_from_state(st_a)
                lines.append(
                    "======== 交易对象 " + str(i + 1) + "/" + str(len(senders))
                    + " " + name_a + " ========"
                )
                self.root.after(0, paint)
                if not uid_a:
                    lines.append("失败：" + name_a + " 无 uid，跳过")
                    self._pet_trade_paint_row(i, "fail")
                    self.root.after(0, paint)
                    continue
                self._pet_trade_paint_row(i, "run")
                result = self._run_one_sender_trade(
                    a_iid,
                    name_a,
                    b_iid,
                    name_b,
                    uid_a,
                    uid_b,
                    "",
                    1,
                    False,
                    False,
                    lines,
                    paint,
                    gen,
                    pet_equip=True,
                    lock_pos=lock_pos,
                    gen_attr="_pet_trade_gen",
                )
                if gen != getattr(self, "_pet_trade_gen", 0):
                    return
                if result == "empty":
                    self._pet_trade_paint_row(i, "done")
                    lines.append(name_a + " 已无宠装，下一个…")
                    self.root.after(0, paint)
                    continue
                if result == "full":
                    self._pet_trade_paint_row(i, "done")
                    lines.append("全部结束：接收方背包已满，合成没有腾出空位")
                    self.root.after(0, paint)
                    return
                if result == "cancel":
                    lines.append("全部已取消")
                    self.root.after(0, paint)
                    return
                self._pet_trade_paint_row(i, "fail")
                lines.append(name_a + " 失败，停止全部交易")
                self.root.after(0, paint)
                return

            lines.append("全部完成：所有交易对象已无宠装")
            self.root.after(0, paint)

        threading.Thread(target=work, daemon=True).start()

    def _build_dist_tab(self, tab: ttk.Frame) -> None:
        ttk.Label(
            tab,
            text=(
                "分发：一个分发者（「一」）把道具交给多人。"
                "未勾选锁定坐标时双方回城点2→1000(65,73)；分发者已在该点则不再回城。"
                "勾选锁定坐标后，以分发者坐标为准：分发者留原地，各被分发对象走过去。"
                "单次交易数量=每个接收方目标交几格；单轮=min(剩余数量, 给出可交, 对方空格, 20)。"
                "例：数量10、给出5、空格10→先交5，给出空则整批停止；数量10、空格3未存超银→交3后软失败并继续下一人。"
            ),
            foreground="#666",
            wraplength=900,
        ).pack(anchor=tk.W, pady=(4, 8))

        frm = ttk.LabelFrame(tab, text="分发", padding=10)
        frm.pack(fill=tk.BOTH, expand=False, pady=(0, 8))

        row1 = ttk.Frame(frm)
        row1.pack(fill=tk.X, pady=2)
        ttk.Label(row1, text="道具名称(含)", width=14).pack(side=tk.LEFT)
        ttk.Entry(row1, textvariable=self.dist_keyword_var, width=20).pack(
            side=tk.LEFT, padx=(0, 12)
        )
        ttk.Label(row1, text="背包堆叠", width=8).pack(side=tk.LEFT)
        ttk.Entry(row1, textvariable=self.dist_stack_var, width=5).pack(side=tk.LEFT)
        ttk.Label(row1, text="单次交易数量", width=12).pack(side=tk.LEFT, padx=(12, 0))
        ttk.Entry(row1, textvariable=self.dist_qty_var, width=5).pack(side=tk.LEFT)
        ttk.Label(
            row1, text="(每接收方目标格数)", foreground="#888"
        ).pack(side=tk.LEFT, padx=(6, 0))

        mid = ttk.Frame(frm)
        mid.pack(fill=tk.BOTH, expand=True, pady=(8, 0))

        left = ttk.Frame(mid)
        left.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        ttk.Label(left, text="被分发对象（可多个，排队顺序）").pack(anchor=tk.W)
        list_wrap = ttk.Frame(left)
        list_wrap.pack(fill=tk.BOTH, expand=True, pady=(4, 0))
        self.dist_recv_list = tk.Listbox(
            list_wrap,
            height=8,
            exportselection=False,
            activestyle="dotbox",
            font=("Microsoft YaHei UI", 10),
            selectmode=tk.EXTENDED,
        )
        sb = ttk.Scrollbar(list_wrap, orient=tk.VERTICAL, command=self.dist_recv_list.yview)
        self.dist_recv_list.configure(yscrollcommand=sb.set)
        self.dist_recv_list.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        sb.pack(side=tk.RIGHT, fill=tk.Y)

        add_row = ttk.Frame(left)
        add_row.pack(fill=tk.X, pady=(6, 0))
        self.dist_add_recv_cb = ttk.Combobox(
            add_row, textvariable=self.dist_add_recv_var, width=40, state="readonly"
        )
        self.dist_add_recv_cb.pack(side=tk.LEFT, fill=tk.X, expand=True)
        ttk.Button(add_row, text="加入", command=self._dist_add_recv, width=6).pack(
            side=tk.LEFT, padx=(6, 0)
        )
        ttk.Button(
            add_row, text="一键加入", command=self._dist_add_all_watched_recvs, width=8
        ).pack(side=tk.LEFT, padx=(4, 0))
        ttk.Button(add_row, text="移除", command=self._dist_remove_recvs, width=6).pack(
            side=tk.LEFT, padx=(4, 0)
        )

        opt_row = ttk.Frame(left)
        opt_row.pack(fill=tk.X, pady=(6, 0))
        ttk.Checkbutton(
            opt_row, text="被分发对象存入超银", variable=self.dist_to_bank_var
        ).pack(side=tk.LEFT)

        right = ttk.Frame(mid, padding=(16, 0, 0, 0))
        right.pack(side=tk.LEFT, fill=tk.Y)
        ttk.Label(right, text="分发者（单个）").pack(anchor=tk.W)
        self.dist_sender_cb = ttk.Combobox(
            right, textvariable=self.dist_sender_var, width=36, state="readonly"
        )
        self.dist_sender_cb.pack(anchor=tk.W, pady=(4, 0))
        ttk.Checkbutton(
            right, text="分发者从超银取", variable=self.dist_from_bank_var
        ).pack(anchor=tk.W, pady=(8, 0))
        ttk.Checkbutton(
            right,
            text="锁定坐标",
            variable=self.dist_lock_pos_var,
        ).pack(anchor=tk.W, pady=(4, 0))
        ttk.Label(
            right,
            text="勾选后以分发者坐标为准：被分发对象走过去。",
            foreground="#888",
            wraplength=260,
            justify=tk.LEFT,
        ).pack(anchor=tk.W, pady=(2, 0))
        ttk.Label(
            right,
            text="蓝=排队等待\n白=已跑完\n黄=正在分发",
            foreground="#888",
            justify=tk.LEFT,
        ).pack(anchor=tk.W, pady=(12, 0))

        btn_row = ttk.Frame(frm)
        btn_row.pack(fill=tk.X, pady=(10, 0))
        ttk.Button(
            btn_row, text="刷新窗口列表", command=self._refresh_trade_windows, width=12
        ).pack(side=tk.LEFT)
        ttk.Button(
            btn_row, text="开始单次分发", command=self.start_single_dist, width=12
        ).pack(side=tk.LEFT, padx=(8, 0))
        ttk.Button(
            btn_row, text="全部分发", command=self.start_all_dists, width=10
        ).pack(side=tk.LEFT, padx=(8, 0))
        ttk.Button(
            btn_row, text="一键停止", command=self.stop_dist, width=10
        ).pack(side=tk.LEFT, padx=(8, 0))

        ttk.Label(tab, text="日志").pack(anchor=tk.W, pady=(8, 0))
        self.dist_result = tk.Text(tab, wrap=tk.WORD, state=tk.DISABLED, height=14)
        self.dist_result.pack(fill=tk.BOTH, expand=True, pady=(4, 0))
        self._set_dist_result(
            "尚未开始。刷新后选好分发者，把窗口加入被分发列表，再单次或全部分发。"
        )
        self._refresh_trade_windows()

    def _set_dist_result(self, text: str) -> None:
        w = getattr(self, "dist_result", None)
        if w is None:
            return
        w.configure(state=tk.NORMAL)
        w.delete("1.0", tk.END)
        w.insert(tk.END, text or "")
        w.configure(state=tk.DISABLED)
        self._scroll_log_to_end(w)

    def _dist_paint_recv_row(self, index: int, status: str) -> None:
        lb = getattr(self, "dist_recv_list", None)
        if lb is None or index < 0 or index >= lb.size():
            return
        colors = {
            "wait": "#5DADE2",
            "run": "#F4D03F",
            "done": "#FFFFFF",
            "idle": "#FFFFFF",
            "fail": "#F5B7B1",
        }
        bg = colors.get(status, "#FFFFFF")
        fg = "#1A1A1A" if status != "wait" else "#0B3040"

        def apply() -> None:
            try:
                lb.itemconfigure(index, bg=bg, fg=fg)
            except tk.TclError:
                pass

        self.root.after(0, apply)

    def _dist_reset_recv_colors(self, mode: str = "wait") -> None:
        for i in range(len(self._dist_recv_entries)):
            self._dist_paint_recv_row(i, mode)

    def _dist_rebuild_recv_listbox(self, keep_colors: bool = False) -> None:
        lb = getattr(self, "dist_recv_list", None)
        if lb is None:
            return
        old_colors = []
        if keep_colors:
            for i in range(lb.size()):
                try:
                    old_colors.append(lb.itemcget(i, "bg"))
                except tk.TclError:
                    old_colors.append("#FFFFFF")
        lb.delete(0, tk.END)
        for e in self._dist_recv_entries:
            iid = e["iid"]
            st = ipc.read_state(iid) or {}
            name = str(st.get("name") or e.get("name") or iid)
            e["name"] = name
            floor = st.get("floor") or 0
            x = st.get("x") or 0
            y = st.get("y") or 0
            label = f"{name}  [{iid}]  {floor}({x},{y})"
            e["label"] = label
            lb.insert(tk.END, label)
        for i, bg in enumerate(old_colors):
            if i < lb.size():
                try:
                    lb.itemconfigure(i, bg=bg or "#FFFFFF")
                except tk.TclError:
                    pass

    def _dist_add_recv(self) -> None:
        lab = (self.dist_add_recv_var.get() or "").strip()
        iid = self._trade_label_to_iid.get(lab, "")
        if not iid:
            messagebox.showwarning("分发", "请先刷新并选择要加入的窗口。", parent=self.root)
            return
        send_lab = (self.dist_sender_var.get() or "").strip()
        send_iid = self._trade_label_to_iid.get(send_lab, "")
        if send_iid and iid == send_iid:
            messagebox.showwarning(
                "分发", "不能把分发者加入被分发对象列表。", parent=self.root
            )
            return
        if any(e["iid"] == iid for e in self._dist_recv_entries):
            messagebox.showinfo("分发", "该窗口已在被分发列表中。", parent=self.root)
            return
        st = ipc.read_state(iid) or {}
        name = str(st.get("name") or iid)
        self._dist_recv_entries.append({"iid": iid, "label": lab, "name": name})
        self.dist_recv_list.insert(tk.END, lab)
        self._dist_paint_recv_row(self.dist_recv_list.size() - 1, "idle")

    def _dist_add_all_watched_recvs(self) -> None:
        self._refresh_trade_windows()
        send_lab = (self.dist_sender_var.get() or "").strip()
        send_iid = self._trade_label_to_iid.get(send_lab, "")
        have = {e["iid"] for e in self._dist_recv_entries}
        n = 0
        for lab, iid in list(self._trade_label_to_iid.items()):
            if not iid or iid == send_iid or iid in have:
                continue
            st = ipc.read_state(iid) or {}
            name = str(st.get("name") or iid)
            self._dist_recv_entries.append({"iid": iid, "label": lab, "name": name})
            self.dist_recv_list.insert(tk.END, lab)
            self._dist_paint_recv_row(self.dist_recv_list.size() - 1, "idle")
            have.add(iid)
            n += 1
        if n <= 0:
            messagebox.showinfo(
                "分发",
                "没有可加入的窗口（已排除分发者和列表中已有的）。",
                parent=self.root,
            )

    def _dist_remove_recvs(self) -> None:
        sel = list(self.dist_recv_list.curselection())
        if not sel:
            messagebox.showinfo("分发", "请先选中要移除的被分发对象。", parent=self.root)
            return
        for i in reversed(sel):
            if 0 <= i < len(self._dist_recv_entries):
                self._dist_recv_entries.pop(i)
            self.dist_recv_list.delete(i)

    def _save_dist_settings(self) -> None:
        cfg = load_settings()
        cfg["central_dist_keyword"] = (self.dist_keyword_var.get() or "").strip() or "五仁"
        try:
            cfg["central_dist_stack"] = max(
                1, int(str(self.dist_stack_var.get() or "20").strip())
            )
        except ValueError:
            cfg["central_dist_stack"] = 20
        try:
            cfg["central_dist_qty"] = max(
                1, int(str(self.dist_qty_var.get() or "10").strip())
            )
        except ValueError:
            cfg["central_dist_qty"] = 10
        cfg["central_dist_from_bank"] = bool(self.dist_from_bank_var.get())
        cfg["central_dist_to_bank"] = bool(self.dist_to_bank_var.get())
        cfg["central_dist_lock_pos"] = bool(self.dist_lock_pos_var.get())
        try:
            save_settings(cfg)
        except OSError:
            pass

    def _dist_resolve_sender(self) -> tuple[str, str] | None:
        lab = (self.dist_sender_var.get() or "").strip()
        iid = self._trade_label_to_iid.get(lab, "")
        if not iid:
            messagebox.showwarning("分发", "请先选择分发者。", parent=self.root)
            return None
        st = ipc.read_state(iid) or {}
        name = str(st.get("name") or iid)
        return iid, name

    def _dist_params(self) -> tuple[str, int, int, bool, bool] | None:
        keyword = (self.dist_keyword_var.get() or "").strip() or "五仁"
        self.dist_keyword_var.set(keyword)
        try:
            stack = max(1, int(str(self.dist_stack_var.get() or "20").strip()))
        except ValueError:
            stack = 20
            self.dist_stack_var.set("20")
        try:
            qty = max(1, int(str(self.dist_qty_var.get() or "10").strip()))
        except ValueError:
            qty = 10
            self.dist_qty_var.set("10")
        from_bank = bool(self.dist_from_bank_var.get())
        to_bank = bool(self.dist_to_bank_var.get())
        self._save_dist_settings()
        return keyword, stack, qty, from_bank, to_bank

    def _run_one_dist_to_receiver(
        self,
        a_iid: str,
        name_a: str,
        b_iid: str,
        name_b: str,
        uid_a: str,
        uid_b: str,
        keyword: str,
        stack: int,
        qty: int,
        from_bank: bool,
        to_bank: bool,
        lines: list[str],
        paint,
        gen: int,
    ) -> str:
        """分发给一个接收方。返回 done|partial|empty|fail|cancel。
        done=数量交满；partial=中途空格不足（软失败，可继续下一人）；
        empty=分发者无货。"""

        def start_wait(iid, name, cmd, timeout=120.0, **params):
            return self._start_and_wait(
                iid,
                name,
                cmd,
                lines,
                paint,
                gen,
                timeout=timeout,
                gen_attr="_dist_gen",
                **params,
            )

        lines.append("二级验证：" + name_a + " + " + name_b)
        self.root.after(0, paint)
        for iid, name in ((a_iid, name_a), (b_iid, name_b)):
            if gen != self._dist_gen:
                return "cancel"
            code, err = self._resolve_trade_secondary_code(iid)
            if code is None:
                lines.append("失败 " + name + " 二级码：" + err)
                self.root.after(0, paint)
                return "fail"
            ok, _msg = start_wait(
                iid,
                name,
                "trade_security_verify",
                timeout=40,
                code=code or "",
            )
            if not ok:
                return "fail" if _msg != "已取消" else "cancel"

        if bool(self.dist_lock_pos_var.get()):
            # 「一」=分发者 a 留原地；被分发 b 走过去
            gathered = self._trade_gather_lock(
                b_iid,
                name_b,
                a_iid,
                name_a,
                lines,
                paint,
                gen,
                gen_attr="_dist_gen",
            )
            if gathered:
                return gathered
        else:
            lines.append("集合：" + name_a + " + " + name_b + " 回城点2→1000(65,73)")
            self.root.after(0, paint)
            waiting = []
            for iid, name in ((a_iid, name_a), (b_iid, name_b)):
                # 「一」=分发者：已在交易点则跳过回城
                if iid == a_iid and self._trade_at_fixed_spot(iid):
                    lines.append(name + "（分发者）已在交易点，跳过回城")
                    self.root.after(0, paint)
                    continue
                before = ipc.read_state(iid) or {}
                before_unix = int(before.get("ctrl_unix") or 0)
                req = ipc.send_command(iid, "trade_goto_spot")
                ok, ack = ipc.wait_ack(iid, req, timeout=8)
                msg = str((ack or {}).get("msg") or "")
                if not ok or not msg.startswith("已启动"):
                    lines.append("失败 " + name + " 集合：" + (msg or "无应答"))
                    self.root.after(0, paint)
                    return "fail"
                lines.append("执行中 " + name + "：" + msg)
                waiting.append(
                    {
                        "iid": iid,
                        "name": name,
                        "before": before_unix,
                        "idx": len(lines) - 1,
                        "miss": 0,
                        "ok": False,
                        "msg": "",
                    }
                )
            self.root.after(0, paint)
            if waiting:
                done = self._wait_ctrl_pair(
                    waiting, lines, paint, gen, "_dist_gen", timeout=130
                )
                if not done:
                    return "cancel"
                if not all(bool(x.get("ok")) for x in done):
                    lines.append("失败：集合未双方成功")
                    self.root.after(0, paint)
                    return "fail"
            for iid, name in ((a_iid, name_a), (b_iid, name_b)):
                st = ipc.read_state(iid) or {}
                try:
                    fl = int(st.get("floor") or 0)
                    xx = int(st.get("x") or 0)
                    yy = int(st.get("y") or 0)
                except (TypeError, ValueError):
                    fl = xx = yy = 0
                if fl != 1000 or abs(xx - 65) > 2 or abs(yy - 73) > 2:
                    lines.append(
                        "失败：" + name + f" 坐标不符 {fl}({xx},{yy}) 期望1000(65,73)"
                    )
                    self.root.after(0, paint)
                    return "fail"
            lines.append("双方已到交易点")
            self.root.after(0, paint)

        # 就位后双方切到 1 线
        lines.append("就位后切到1线：" + name_a + " + " + name_b)
        self.root.after(0, paint)
        for iid, name in ((a_iid, name_a), (b_iid, name_b)):
            if gen != self._dist_gen:
                return "cancel"
            ok, msg = start_wait(iid, name, "switch_line", timeout=30, line=1)
            if not ok:
                lines.append("失败 " + name + " 切1线：" + (msg or ""))
                self.root.after(0, paint)
                return "fail" if msg != "已取消" else "cancel"
            lines.append(name + " " + (msg or "已切1线"))
            self.root.after(0, paint)
        time.sleep(1.0)

        remaining = max(1, int(qty))
        delivered = 0
        round_n = 0
        stagnant = 0
        last_sig = None
        lines.append(
            "目标：" + name_b + " 交" + str(remaining) + "格（堆叠" + str(stack) + "）"
        )
        self.root.after(0, paint)

        while remaining > 0:
            if gen != self._dist_gen:
                return "cancel"
            round_n += 1
            lines.append(
                "—— 分发→" + name_b + " 第" + str(round_n) + "轮 剩余"
                + str(remaining) + "格 ——"
            )
            self.root.after(0, paint)

            if from_bank:
                ok, _msg = start_wait(
                    a_iid,
                    name_a,
                    "trade_bank_take",
                    timeout=100,
                    keyword=keyword,
                    stack=stack,
                )
                if not ok:
                    soft = (
                        "超银空" in _msg
                        or "超银无货" in _msg
                        or "超银无回包" in _msg
                        or "超银无数据" in _msg
                        or "taken=0" in _msg
                    )
                    if soft:
                        lines.append(
                            "警告 " + name_a + " 超银取：" + (_msg or "") + "（按空仓继续）"
                        )
                        self.root.after(0, paint)
                    else:
                        return "fail" if _msg != "已取消" else "cancel"

            req = ipc.send_command(a_iid, "trade_probe", keyword=keyword)
            ok, ack = ipc.wait_ack(a_iid, req, timeout=8)
            msg = str((ack or {}).get("msg") or "")
            if not ok or not msg.startswith("已探测"):
                lines.append("失败 " + name_a + " 探测：" + (msg or "无应答"))
                self.root.after(0, paint)
                return "fail"
            n_a = 0
            try:
                n_a = int(msg.split("n=", 1)[-1].strip().split()[0])
            except (ValueError, IndexError):
                n_a = 0
            lines.append("探测 " + name_a + "：" + msg)

            req = ipc.send_command(b_iid, "trade_probe_empty")
            ok, ack = ipc.wait_ack(b_iid, req, timeout=8)
            msg = str((ack or {}).get("msg") or "")
            if not ok or not msg.startswith("已探测"):
                lines.append("失败 " + name_b + " 空格：" + (msg or "无应答"))
                self.root.after(0, paint)
                return "fail"
            empty_b = 0
            try:
                empty_b = int(msg.split("empty=", 1)[-1].strip().split()[0])
            except (ValueError, IndexError):
                empty_b = 0
            lines.append("空格 " + name_b + "：" + msg)
            self.root.after(0, paint)

            if n_a <= 0:
                lines.append(
                    "分发者已无目标道具（已交" + str(delivered) + "/" + str(qty) + "格）"
                )
                self.root.after(0, paint)
                # 给出方空了：整批应停（empty），即使本接收方未满额
                return "empty"

            if empty_b <= 0:
                if to_bank:
                    ok, _msg = start_wait(
                        b_iid,
                        name_b,
                        "trade_bank_store",
                        timeout=60,
                        keyword=keyword,
                    )
                    if not ok:
                        lines.append(
                            "警告 " + name_b + " 预存超银失败：" + (_msg or "")
                            + "（按满包处理）"
                        )
                        self.root.after(0, paint)
                    else:
                        req = ipc.send_command(b_iid, "trade_probe_empty")
                        ok, ack = ipc.wait_ack(b_iid, req, timeout=8)
                        msg = str((ack or {}).get("msg") or "")
                        try:
                            empty_b = int(
                                msg.split("empty=", 1)[-1].strip().split()[0]
                            )
                        except (ValueError, IndexError):
                            empty_b = 0
                        lines.append("存后空格 " + name_b + "：empty=" + str(empty_b))
                        self.root.after(0, paint)
                if empty_b <= 0:
                    lines.append(
                        "软失败：" + name_b + " 背包已满（已交" + str(delivered)
                        + "/" + str(qty) + "格），继续下一人"
                    )
                    self.root.after(0, paint)
                    return "partial"

            # 给出5/空格10 → 交5；给出5/空格3 → 交3；双方再空也不超过官方 20 格
            n = min(remaining, n_a, empty_b, TRADE_ONCE_MAX)
            lines.append(
                "本轮交" + str(n) + "格 = min(剩余" + str(remaining)
                + ", 给出" + str(n_a) + ", 空格" + str(empty_b)
                + ", 上限" + str(TRADE_ONCE_MAX) + ")"
            )
            self.root.after(0, paint)
            if n <= 0:
                lines.append(
                    "软失败：无可交格数（已交" + str(delivered) + "格），继续下一人"
                )
                self.root.after(0, paint)
                return "partial"

            sig = (n_a, empty_b, remaining)
            if sig == last_sig:
                stagnant += 1
                if stagnant >= 2:
                    lines.append(
                        "软失败：连续两轮状态无变化，避免卡死（已交"
                        + str(delivered) + "格）"
                    )
                    self.root.after(0, paint)
                    return "partial"
            else:
                stagnant = 0
            last_sig = sig

            before_b = ipc.read_state(b_iid) or {}
            before_unix_b = int(before_b.get("ctrl_unix") or 0)
            req = ipc.send_command(
                b_iid, "trade_prepare", expect_uid=uid_a, need_slots=n
            )
            ok, ack = ipc.wait_ack(b_iid, req, timeout=8)
            msg = str((ack or {}).get("msg") or "")
            if not ok or not msg.startswith("已启动"):
                lines.append("失败 " + name_b + " 准备：" + (msg or "无应答"))
                self.root.after(0, paint)
                return "fail"
            lines.append("执行中 " + name_b + "：" + msg)
            idx_b = len(lines) - 1
            self.root.after(0, paint)
            time.sleep(0.4)

            before_a = ipc.read_state(a_iid) or {}
            before_unix_a = int(before_a.get("ctrl_unix") or 0)
            req = ipc.send_command(
                a_iid,
                "trade_send",
                partner_uid=uid_b,
                keyword=keyword,
                max_slots=n,
            )
            ok, ack = ipc.wait_ack(a_iid, req, timeout=8)
            msg = str((ack or {}).get("msg") or "")
            if not ok or not msg.startswith("已启动"):
                lines.append("失败 " + name_a + " 发起：" + (msg or "无应答"))
                self.root.after(0, paint)
                return "fail"
            lines.append("执行中 " + name_a + "：" + msg)
            idx_a = len(lines) - 1
            self.root.after(0, paint)

            waiting = [
                {
                    "iid": a_iid,
                    "name": name_a,
                    "before": before_unix_a,
                    "idx": idx_a,
                    "miss": 0,
                    "ok": False,
                    "msg": "",
                },
                {
                    "iid": b_iid,
                    "name": name_b,
                    "before": before_unix_b,
                    "idx": idx_b,
                    "miss": 0,
                    "ok": False,
                    "msg": "",
                },
            ]
            done = self._wait_ctrl_pair(
                waiting, lines, paint, gen, "_dist_gen", timeout=100
            )
            if not done:
                return "cancel"
            both_ok = all(bool(x.get("ok")) for x in done)
            # 脚本回报失败但手动完成时：用接收方空格是否变少判断是否实际到账
            arrived = both_ok
            if not both_ok:
                time.sleep(0.4)
                req = ipc.send_command(b_iid, "trade_probe_empty")
                ok, ack = ipc.wait_ack(b_iid, req, timeout=8)
                msg = str((ack or {}).get("msg") or "")
                empty_after = -1
                try:
                    empty_after = int(msg.split("empty=", 1)[-1].strip().split()[0])
                except (ValueError, IndexError):
                    empty_after = -1
                if empty_after >= 0 and empty_after < empty_b:
                    arrived = True
                    lines.append(
                        "警告：脚本未双方成功，但 "
                        + name_b
                        + " 空格 "
                        + str(empty_b)
                        + "→"
                        + str(empty_after)
                        + "，按已到账继续存超银"
                    )
                    self.root.after(0, paint)
                else:
                    lines.append(
                        "软失败：本轮交易未双方成功（已交" + str(delivered)
                        + "格），继续下一人"
                    )
                    self.root.after(0, paint)
                    return "partial" if delivered > 0 else "fail"

            time.sleep(0.5)
            req = ipc.send_command(b_iid, "trade_bag_sort")
            ok, ack = ipc.wait_ack(b_iid, req, timeout=8)
            msg = str((ack or {}).get("msg") or "")
            if not ok or not msg.startswith("已整理"):
                lines.append("警告 " + name_b + " 整理：" + (msg or "无应答") + "（继续）")
                self.root.after(0, paint)
            else:
                lines.append(name_b + "：已整理背包")
                self.root.after(0, paint)
            time.sleep(0.3)

            if to_bank:
                ok, _msg = start_wait(
                    b_iid,
                    name_b,
                    "trade_bank_store",
                    timeout=60,
                    keyword=keyword,
                )
                if not ok:
                    lines.append(
                        "警告 " + name_b + " 存超银失败：" + (_msg or "") + "（继续）"
                    )
                    self.root.after(0, paint)

            remaining -= n
            delivered += n
            lines.append(
                name_b + " 第" + str(round_n) + "轮完成 交" + str(n)
                + "格 累计" + str(delivered) + "/" + str(qty)
                + ("" if both_ok else "（空格兜底）")
            )
            self.root.after(0, paint)

        lines.append("完成：" + name_b + " 已交满 " + str(delivered) + "格")
        self.root.after(0, paint)
        return "done"

    def stop_dist(self) -> None:
        self._dist_gen = getattr(self, "_dist_gen", 0) + 1
        iids = [x for x in (getattr(self, "_dist_active_iids", None) or []) if x]
        if not iids:
            for e in self._dist_recv_entries:
                iids.append(e["iid"])
            snd = self._dist_resolve_sender()
            if snd:
                iids.append(snd[0])
        seen: set[str] = set()
        uniq: list[str] = []
        for iid in iids:
            if iid in seen:
                continue
            seen.add(iid)
            uniq.append(iid)

        def work() -> None:
            lines: list[str] = ["已请求停止分发…"]
            self.root.after(0, lambda: self._set_dist_result("\n".join(lines)))
            for iid in uniq:
                st = ipc.read_state(iid) or {}
                name = str(st.get("name") or iid)
                if not ipc.bridge_alive(iid):
                    lines.append("跳过 " + name + "：窗口离线")
                    self.root.after(
                        0, lambda L=list(lines): self._set_dist_result("\n".join(L))
                    )
                    continue
                req = ipc.send_command(iid, "trade_stop")
                ok, ack = ipc.wait_ack(iid, req, timeout=8)
                msg = str((ack or {}).get("msg") or "")
                lines.append(("成功 " if ok else "失败 ") + name + "：" + (msg or "无应答"))
                self.root.after(
                    0, lambda L=list(lines): self._set_dist_result("\n".join(L))
                )
            lines.append("中控分发编排已中止")
            self.root.after(0, lambda: self._set_dist_result("\n".join(lines)))

        threading.Thread(target=work, daemon=True).start()

    def start_single_dist(self) -> None:
        if not self._dist_recv_entries:
            messagebox.showwarning("分发", "请先把窗口加入被分发对象列表。", parent=self.root)
            return
        snd = self._dist_resolve_sender()
        if snd is None:
            return
        a_iid, name_a = snd
        sel = list(self.dist_recv_list.curselection())
        idx = int(sel[0]) if sel else 0
        if idx < 0 or idx >= len(self._dist_recv_entries):
            messagebox.showwarning("分发", "被分发对象无效。", parent=self.root)
            return
        entry = self._dist_recv_entries[idx]
        b_iid = entry["iid"]
        if a_iid == b_iid:
            messagebox.showwarning(
                "分发", "分发者与被分发对象不能是同一窗口。", parent=self.root
            )
            return
        if self._reject_money_windows([a_iid, b_iid], "分发"):
            return
        params = self._dist_params()
        if params is None:
            return
        keyword, stack, qty, from_bank, to_bank = params
        st_a0 = ipc.read_state(a_iid) or {}
        st_b0 = ipc.read_state(b_iid) or {}
        uid_a = self._trade_uid_from_state(st_a0)
        uid_b = self._trade_uid_from_state(st_b0)
        name_b = str(st_b0.get("name") or entry.get("name") or b_iid)
        if not uid_a or not uid_b:
            messagebox.showerror(
                "分发",
                "读不到双方队长 uid。\n分发者=" + name_a + " 接收=" + name_b,
                parent=self.root,
            )
            return

        self._dist_gen = getattr(self, "_dist_gen", 0) + 1
        gen = self._dist_gen
        self._dist_active_iids = [a_iid, b_iid]
        self._dist_reset_recv_colors("idle")
        self._dist_paint_recv_row(idx, "run")
        self._set_dist_result(
            "单次分发：" + name_a + " → " + name_b
            + " 「" + keyword + "」×" + str(qty) + "格…"
        )

        def work() -> None:
            lines: list[str] = []

            def paint() -> None:
                if gen != self._dist_gen:
                    return
                self._set_dist_result("\n".join(lines) if lines else "…")

            result = self._run_one_dist_to_receiver(
                a_iid,
                name_a,
                b_iid,
                name_b,
                uid_a,
                uid_b,
                keyword,
                stack,
                qty,
                from_bank,
                to_bank,
                lines,
                paint,
                gen,
            )
            if gen != self._dist_gen:
                return
            if result == "done":
                self._dist_paint_recv_row(idx, "done")
                lines.append("单次分发结束：已交满")
            elif result == "partial":
                self._dist_paint_recv_row(idx, "done")
                lines.append("单次分发结束：部分完成（空格不足等）")
            elif result == "empty":
                self._dist_paint_recv_row(idx, "done")
                lines.append("单次分发结束：分发者已空")
            elif result == "cancel":
                lines.append("单次分发已取消")
            else:
                self._dist_paint_recv_row(idx, "fail")
                lines.append("单次分发失败")
            self.root.after(0, paint)

        threading.Thread(target=work, daemon=True).start()

    def start_all_dists(self) -> None:
        if not self._dist_recv_entries:
            messagebox.showwarning("分发", "请先把窗口加入被分发对象列表。", parent=self.root)
            return
        snd = self._dist_resolve_sender()
        if snd is None:
            return
        a_iid, name_a = snd
        for e in self._dist_recv_entries:
            if e["iid"] == a_iid:
                messagebox.showwarning(
                    "分发",
                    "分发者不能出现在被分发列表中：" + (e.get("name") or e["iid"]),
                    parent=self.root,
                )
                return
        if self._reject_money_windows(
            [a_iid] + [e["iid"] for e in self._dist_recv_entries], "分发"
        ):
            return
        params = self._dist_params()
        if params is None:
            return
        keyword, stack, qty, from_bank, to_bank = params

        st_a0 = ipc.read_state(a_iid) or {}
        uid_a = self._trade_uid_from_state(st_a0)
        if not uid_a:
            messagebox.showerror("分发", "读不到分发者队长 uid。", parent=self.root)
            return

        recvs = list(self._dist_recv_entries)
        self._dist_gen = getattr(self, "_dist_gen", 0) + 1
        gen = self._dist_gen
        self._dist_active_iids = [a_iid] + [e["iid"] for e in recvs]
        self._dist_reset_recv_colors("wait")
        self._set_dist_result(
            "全部分发：" + name_a + " → " + str(len(recvs)) + " 人"
            + " 「" + keyword + "」各" + str(qty) + "格…"
        )

        def work() -> None:
            lines: list[str] = []

            def paint() -> None:
                if gen != self._dist_gen:
                    return
                self._set_dist_result("\n".join(lines) if lines else "…")

            for i, entry in enumerate(recvs):
                if gen != self._dist_gen:
                    return
                b_iid = entry["iid"]
                st_b = ipc.read_state(b_iid) or {}
                name_b = str(st_b.get("name") or entry.get("name") or b_iid)
                uid_b = self._trade_uid_from_state(st_b)
                lines.append(
                    "======== 被分发 " + str(i + 1) + "/" + str(len(recvs))
                    + " " + name_b + " ========"
                )
                self.root.after(0, paint)
                if not uid_b:
                    lines.append("失败：" + name_b + " 无队长 uid，跳过")
                    self._dist_paint_recv_row(i, "fail")
                    self.root.after(0, paint)
                    continue
                self._dist_paint_recv_row(i, "run")
                result = self._run_one_dist_to_receiver(
                    a_iid,
                    name_a,
                    b_iid,
                    name_b,
                    uid_a,
                    uid_b,
                    keyword,
                    stack,
                    qty,
                    from_bank,
                    to_bank,
                    lines,
                    paint,
                    gen,
                )
                if gen != self._dist_gen:
                    return
                if result == "done":
                    self._dist_paint_recv_row(i, "done")
                    lines.append(name_b + " 已交满，下一个…")
                    self.root.after(0, paint)
                    continue
                if result == "partial":
                    self._dist_paint_recv_row(i, "done")
                    lines.append(name_b + " 部分完成，继续下一人…")
                    self.root.after(0, paint)
                    continue
                if result == "empty":
                    self._dist_paint_recv_row(i, "done")
                    lines.append("全部分发结束：分发者已空（后续未跑）")
                    self.root.after(0, paint)
                    return
                if result == "cancel":
                    lines.append("全部分发已取消")
                    self.root.after(0, paint)
                    return
                # 硬失败：记红继续下一人（与「第二轮失败也继续」一致）
                self._dist_paint_recv_row(i, "fail")
                lines.append(name_b + " 失败，继续下一人…")
                self.root.after(0, paint)

            lines.append("全部分发完成")
            self.root.after(0, paint)

        threading.Thread(target=work, daemon=True).start()

    def broadcast_escort_battle(self) -> None:
        self._save_escort_compose()
        compose = 1 if self.escort_compose_var.get() else 0
        self._broadcast_script(
            "一键护航战斗", "escort_battle", {"compose": compose}, instant=True
        )

    def broadcast_start_encounter(self) -> None:
        self._broadcast_script("开始遇敌", "start_encounter", instant=True)

    def broadcast_stop_encounter(self) -> None:
        self._broadcast_script("停止遇敌", "stop_encounter")

    def broadcast_fast_punch(self) -> None:
        self._broadcast_script("一键打卡", "fast_punch", instant=True)

    def broadcast_login_gate(self) -> None:
        self._broadcast_script("回登入点", "login_gate", instant=True)

    def broadcast_overlap_all(self) -> None:
        self._broadcast_script("一键重叠", "overlap_main", instant=True)

    def _build_summon_tab(self, parent) -> None:
        ttk.Label(
            parent,
            text="在这一页选已进游戏的窗口。获取信息读第一个选中的地图号和坐标，执行发给这一页选中的窗口。",
            foreground="#666",
            wraplength=860,
        ).pack(anchor=tk.W, pady=(4, 8))
        head = ttk.Frame(parent)
        head.pack(fill=tk.X)
        ttk.Label(head, text="窗口").pack(side=tk.LEFT)
        ttk.Button(head, text="刷新", command=self._summon_tab_refresh, width=8).pack(side=tk.RIGHT)
        self.summon_people = tk.Listbox(
            parent,
            selectmode=tk.EXTENDED,
            exportselection=False,
            height=8,
        )
        self.summon_people.pack(fill=tk.X, pady=(4, 8))
        self._summon_people_iids = []
        self.summon_map_var = tk.StringVar()
        self.summon_x_var = tk.StringVar()
        self.summon_y_var = tk.StringVar()
        self.summon_lock_1000_var = tk.BooleanVar(value=False)
        self.summon_map_var.trace_add("write", self._summon_keep_locked_map)
        row = ttk.Frame(parent)
        row.pack(fill=tk.X, pady=(0, 8))
        for label, var in (
            ("地图号", self.summon_map_var),
            ("X", self.summon_x_var),
            ("Y", self.summon_y_var),
        ):
            ttk.Label(row, text=label).pack(side=tk.LEFT)
            ttk.Entry(row, textvariable=var, width=8).pack(side=tk.LEFT, padx=(4, 12))
        ttk.Checkbutton(
            row,
            text="锁定1000",
            variable=self.summon_lock_1000_var,
            command=self._summon_lock_1000,
        ).pack(side=tk.LEFT)
        btn_row = ttk.Frame(parent)
        btn_row.pack(fill=tk.X, pady=(0, 8))
        ttk.Button(btn_row, text="获取信息", command=self.summon_tab_fetch, width=12).pack(
            side=tk.LEFT, padx=(0, 8)
        )
        ttk.Button(btn_row, text="执行一键召唤", command=self.summon_tab_run, width=16).pack(side=tk.LEFT)
        self.summon_tab_result = tk.Text(parent, wrap=tk.WORD, state=tk.DISABLED, height=12)
        self.summon_tab_result.pack(fill=tk.BOTH, expand=True)
        self._summon_tab_refresh()

    def _summon_tab_write(self, text: str) -> None:
        box = self.summon_tab_result
        box.configure(state=tk.NORMAL)
        box.delete("1.0", tk.END)
        box.insert("1.0", text)
        box.configure(state=tk.DISABLED)

    def _summon_tab_refresh(self) -> None:
        box = getattr(self, "summon_people", None)
        if box is None:
            return
        kept = set()
        iids = getattr(self, "_summon_people_iids", [])
        for index in box.curselection():
            if 0 <= index < len(iids):
                kept.add(iids[index])
        rows = []
        try:
            snaps = ipc.list_instance_snapshots()
        except Exception:
            snaps = []
        for snap in snaps:
            iid = str(snap.get("instance_id") or "")
            if not iid or not snap.get("alive"):
                continue
            st = snap.get("state") or {}
            if not isinstance(st, dict) or st.get("phase") != "in_game":
                continue
            name = str(st.get("name") or "").strip() or iid
            floor = st.get("floor") or 0
            x = st.get("x") or 0
            y = st.get("y") or 0
            rows.append((iid, name + "  " + str(floor) + "(" + str(x) + "," + str(y) + ")"))
        box.delete(0, tk.END)
        self._summon_people_iids = []
        for iid, label in rows:
            box.insert(tk.END, label)
            self._summon_people_iids.append(iid)
            if iid in kept:
                box.selection_set(tk.END)
        self._summon_keep_locked_map()

    def _summon_lock_1000(self) -> None:
        if self.summon_lock_1000_var.get():
            self.summon_map_var.set("1000")

    def _summon_keep_locked_map(self, *_args) -> None:
        if not getattr(self, "summon_lock_1000_var", None) or not self.summon_lock_1000_var.get():
            return
        if self.summon_map_var.get() != "1000":
            self.summon_map_var.set("1000")

    def _summon_tab_targets(self):
        box = getattr(self, "summon_people", None)
        iids = getattr(self, "_summon_people_iids", [])
        if box is None:
            return None
        picked = []
        for index in box.curselection():
            if 0 <= index < len(iids):
                picked.append(iids[index])
        if not picked:
            messagebox.showwarning("没有选中窗口", "请在这一页选中窗口。", parent=self.root)
            return None
        snaps = {}
        try:
            for row in ipc.list_instance_snapshots():
                snaps[str(row.get("instance_id") or "")] = row
        except Exception:
            snaps = {}
        targets = []
        missing = []
        for iid in picked:
            row = snaps.get(iid) or {}
            st = row.get("state") or {}
            if not isinstance(st, dict):
                st = {}
            name = str(st.get("name") or "").strip() or iid
            if not row.get("alive") or st.get("phase") != "in_game":
                missing.append(name)
                continue
            targets.append((iid, name))
        if not targets:
            messagebox.showwarning("没有选中窗口", "选中的窗口还没进游戏。", parent=self.root)
            return None
        return targets, missing

    def summon_tab_fetch(self) -> None:
        picked = self._summon_tab_targets()
        if not picked:
            return
        targets, missing = picked
        iid, name = targets[0]
        self._summon_tab_write("正在读取 " + name + "…")

        def work() -> None:
            req = ipc.send_command(iid, "summon_place")
            ok, ack = ipc.wait_ack(iid, req, timeout=8)
            msg = str((ack or {}).get("msg") or "")
            parts = msg.split()
            if not (ok and len(parts) == 4 and parts[0] == "已读"):
                text = "读取失败 " + name + "：" + (msg or "没有应答")
                self.root.after(0, lambda text=text: self._summon_tab_write(text))
                return
            self.root.after(0, lambda: self._summon_tab_apply(name, parts, missing, targets))

        threading.Thread(target=work, name="summon-place", daemon=True).start()

    def _summon_tab_apply(self, name, parts, missing, targets) -> None:
        locked = bool(self.summon_lock_1000_var.get())
        self.summon_map_var.set("1000" if locked else parts[1])
        self.summon_x_var.set(parts[2])
        self.summon_y_var.set(parts[3])
        shown_map = "1000" if locked else parts[1]
        lines = [name + " 地图号 " + shown_map + " 坐标 " + parts[2] + "," + parts[3]]
        if locked:
            lines.append("地图号已锁定为 1000。")
        if len(targets) > 1:
            lines.append("选中了多个窗口，这次只读了第一个。")
        if missing:
            lines.append("跳过：" + "、".join(missing))
        self._summon_tab_write("\n".join(lines))

    def summon_tab_run(self) -> None:
        picked = self._summon_tab_targets()
        if not picked:
            return
        targets, missing = picked
        try:
            map_id = int(str(self.summon_map_var.get() or "").strip())
            x = int(str(self.summon_x_var.get() or "").strip())
            y = int(str(self.summon_y_var.get() or "").strip())
        except ValueError:
            messagebox.showwarning("坐标不对", "地图号、X、Y 都要填整数。", parent=self.root)
            return
        if map_id <= 0:
            messagebox.showwarning("坐标不对", "地图号要大于 0。先点获取信息。", parent=self.root)
            return
        self._cmd_gen = getattr(self, "_cmd_gen", 0) + 1
        gen = self._cmd_gen
        self._summon_tab_write("正在一键召唤…")

        def work() -> None:
            lines = []
            if missing:
                lines.append("跳过：" + "、".join(missing))
            for iid, name in targets:
                if gen != self._cmd_gen:
                    return
                req = ipc.send_command(
                    iid, "summon_at", map=map_id, x=x, y=y
                )
                ok, ack = ipc.wait_ack(iid, req, timeout=8)
                msg = str((ack or {}).get("msg") or "")
                if not (ok and msg.startswith("已")):
                    lines.append("失败 " + name + "：" + (msg or "没有应答"))
                else:
                    lines.append("已召唤 " + name + " 地图号 " + str(map_id) + " " + str(x) + "," + str(y))
                self.root.after(0, lambda text="\n".join(lines): self._summon_tab_write(text))

        threading.Thread(target=work, name="summon-at", daemon=True).start()

    def _save_bag_expand_hammer(self) -> None:
        cfg = load_settings()
        cfg["central_bag_expand_hammer"] = bool(self.bag_expand_hammer_var.get())
        try:
            save_settings(cfg)
        except OSError:
            pass

    def broadcast_bag_expand(self) -> None:
        self._save_bag_expand_hammer()
        hammer = bool(self.bag_expand_hammer_var.get())
        raw = str(self.bag_expand_var.get() or "").strip()
        try:
            size = int(raw)
        except ValueError:
            size = 0
        if not hammer and (size < 1 or size > 60):
            messagebox.showwarning("格数无效", "背包要开到 1 到 60 格。已经达到的角色不会再开。", parent=self.root)
            return
        cfg = load_settings()
        cfg["central_bag_expand"] = str(size)
        cfg["central_bag_expand_hammer"] = hammer
        try:
            save_settings(cfg)
        except OSError:
            pass
        title = "一键开背包锤子" if hammer else "一键开背包"
        self._broadcast_script(title, "bag_expand", {"size": size, "hammer": hammer})

    def broadcast_job_upgrade(self) -> None:
        self._broadcast_script("一键进阶", "job_upgrade")

    def broadcast_guild_join(self) -> None:
        gid = (self.guild_id_var.get() or "").strip()
        self.guild_id_var.set(gid)
        if not gid:
            messagebox.showwarning("没有公会ID", "先填公会ID。", parent=self.root)
            return
        cfg = load_settings()
        cfg["central_guild_id"] = gid
        try:
            save_settings(cfg)
        except OSError:
            pass
        self._broadcast_script("加入公会", "guild_join", {"id": gid})

    def broadcast_guild_quit(self) -> None:
        self._broadcast_script("退出公会", "guild_quit")

    def broadcast_guild_sign(self) -> None:
        claim = bool(self.guild_claim_var.get())
        self._save_guild_claim()
        self._broadcast_script("公会签到", "guild_sign", {"claim": claim})

    def _save_guild_claim(self) -> None:
        cfg = load_settings()
        cfg["central_guild_claim_award"] = bool(self.guild_claim_var.get())
        try:
            save_settings(cfg)
        except OSError:
            pass

    def broadcast_hp_pool(self) -> None:
        label = (self.hp_pool_combo.get() or "").strip()
        modes = {"全队开": 1, "全队关": 2, "队长开队员关": 3}
        mode = modes.get(label, 0)
        if mode == 0:
            messagebox.showwarning("选项无效", "请选择全队开、全队关，或队长开队员关。", parent=self.root)
            return
        cfg = load_settings()
        cfg["central_hp_pool"] = mode
        try:
            save_settings(cfg)
        except OSError:
            pass
        self._broadcast_script("打开血魔池", "hp_pool", {"mode": mode})

    def broadcast_switch_captain(self) -> None:
        raw = str(self.switch_captain_var.get() or "").strip()
        try:
            index = int(raw)
        except ValueError:
            index = 0
        if index < 1 or index > 5:
            messagebox.showwarning(
                "第几人无效",
                "第几人要填 1 到 5。1 号是现在的队长。会点这个人的多控头像，控制和队长一起切过去。",
                parent=self.root,
            )
            return
        cfg = load_settings()
        cfg["central_switch_captain"] = str(index)
        try:
            save_settings(cfg)
        except OSError:
            pass
        self._broadcast_script(
            "切换队长", "switch_captain", {"index": index}, instant=True
        )

    def broadcast_switch_line(self) -> None:
        raw = str(self.switch_line_var.get() or "").strip()
        try:
            line = int(raw)
        except ValueError:
            line = 0
        if line < 1:
            messagebox.showwarning("线路无效", "线路必须是大于 0 的整数。", parent=self.root)
            return
        self._broadcast_script("一键换线", "switch_line", {"line": line}, instant=True)

    def broadcast_save_gold(self) -> None:
        take = bool(self.save_gold_captain_take_var.get())
        self._save_save_gold_captain_take()
        self._broadcast_script("存钱", "save_gold", {"captain_take": take})

    def broadcast_split_gold(self) -> None:
        raw = (self.split_gold_var.get() or "").strip()
        try:
            each = int(raw)
        except ValueError:
            each = 0
        if each <= 0:
            messagebox.showwarning("金额无效", "请填写大于 0 的金额。不填不能运行。", parent=self.root)
            return
        self.split_gold_var.set(str(each))
        cfg = load_settings()
        cfg["central_split_gold"] = str(each)
        try:
            save_settings(cfg)
        except OSError:
            pass
        self._broadcast_script("分钱", "split_gold", {"each": each})

    def broadcast_crystal_elem(self) -> None:
        nums = self._read_crystal_elem()
        reason = self._crystal_elem_reason(nums)
        if reason:
            messagebox.showwarning(
                "元素无效",
                reason + "。例如 9 0 0 1 可以，9 0 1 0 不行。",
                parent=self.root,
            )
            return
        self.crystal_earth_var.set(str(nums[0]))
        self.crystal_water_var.set(str(nums[1]))
        self.crystal_fire_var.set(str(nums[2]))
        self.crystal_wind_var.set(str(nums[3]))
        cfg = load_settings()
        cfg["central_crystal_earth"] = str(nums[0])
        cfg["central_crystal_water"] = str(nums[1])
        cfg["central_crystal_fire"] = str(nums[2])
        cfg["central_crystal_wind"] = str(nums[3])
        try:
            save_settings(cfg)
        except OSError:
            pass
        self._broadcast_script(
            "改水晶元素",
            "crystal_elem",
            {"earth": nums[0], "water": nums[1], "fire": nums[2], "wind": nums[3]},
        )

    def _read_crystal_elem(self):
        nums = []
        for var in (
            self.crystal_earth_var,
            self.crystal_water_var,
            self.crystal_fire_var,
            self.crystal_wind_var,
        ):
            raw = (var.get() or "").strip()
            if raw == "":
                return None
            try:
                nums.append(int(raw))
            except ValueError:
                return None
        return nums

    def _crystal_elem_reason(self, nums) -> str:
        if not nums or len(nums) != 4:
            return "地水火风四个都要填整数"
        if any(n < 0 for n in nums):
            return "元素不能是负数"
        if sum(nums) != 10:
            return "地水火风加起来要等于10"
        used = [i for i, n in enumerate(nums) if n > 0]
        if len(used) < 1 or len(used) > 2:
            return "只能有1种或2种属性"
        if len(used) == 2 and not (used[1] - used[0] == 1 or (used[0] == 0 and used[1] == 3)):
            return "两种属性必须相邻，地火和水风不行"
        return ""

    def broadcast_coin_box(self) -> None:
        def params_for(iid: str):
            code, err = self._resolve_trade_secondary_code(iid)
            if code is None:
                return None, err
            return {"code": code or "", "allow10": allow10}, ""

        allow10 = bool(self.coin_box_allow10_var.get())
        self._save_coin_box_allow10()
        self._broadcast_script("魔币换箱", "coin_box", params_for=params_for)

    def broadcast_skip_anim(self) -> None:
        self._broadcast_script("打开跳过动画", "skip_anim", instant=True)

    def _require_accounts(self) -> list[AccountProfile] | None:
        accounts = load_accounts()
        if not accounts:
            messagebox.showwarning("无账号", "账号库为空，请先录入账号。")
            return None
        return accounts

    def batch_login_fetch(self) -> None:
        """批量：按账号库顺序对每个已注入桥接的实例 登录→进游戏→拉起离线多控。"""
        if not self._warn_if_bridge_missing():
            return
        accounts = self._require_accounts()
        if accounts is None:
            return
        iids = self._live_bridge_instances()
        if not iids:
            messagebox.showwarning(
                "无实例",
                "没有检测到已注入精简桥接的实例。\n请先启动游戏并确保已注入精简桥接。",
            )
            return
        if len(iids) > len(accounts):
            messagebox.showwarning(
                "账号不足",
                f"当前 {len(iids)} 个实例，但账号库只有 {len(accounts)} 个账号。\n"
                "多余实例将跳过登录。",
            )
        pairs = list(zip(iids, accounts))
        self._set_batch_busy(True, f"正在批量登录拉取 {len(pairs)} 个实例…")
        threading.Thread(target=self._batch_login_worker, args=(pairs,), daemon=True).start()

    def _batch_login_worker(self, pairs: list[tuple[str, AccountProfile]]) -> None:
        ok_count = 0
        lines: list[str] = []
        for iid, acc in pairs:
            label = acc.label or acc.phone
            st = ipc.read_state(iid) or {}
            phase = st.get("phase", "")
            try:
                if int(st.get("team_num") or 0) >= 2:
                    ok_count += 1
                    lines.append(f"[OK] {label}: 已在队伍中，跳过拉取")
                    self._set_batch_status(f"[{label}] 已组队，视为成功")
                    self._maybe_open_helper(iid, label)
                    continue
                if phase == "in_game":
                    self._set_batch_status(f"[{label}] 已进游戏，先开助手再拉多控…")
                    self._maybe_open_helper(iid, label)
                    ipc.multi_login_offline_all(iid)
                    multi_ok = ipc.wait_multi_ready(iid, timeout=120)
                else:
                    self._set_batch_status(f"[{label}] 登录→进游戏(开助手)→拉起多控…")
                    ipc.workflow_login_enter(
                        iid,
                        acc.phone,
                        acc.password,
                        open_helper=self._want_auto_open_helper(),
                    )
                    entered = ipc.wait_for_in_game(iid, timeout=300)
                    if not entered:
                        ok, msg = ipc.wait_workflow_done(iid, timeout=60)
                        if not ok:
                            lines.append(f"[FAIL] {label}: 登录/进游戏失败 {msg}")
                            self._set_batch_status(f"[{label}] 失败")
                            continue
                    after = ipc.read_state(iid) or {}
                    if int(after.get("team_num") or 0) >= 2:
                        ok_count += 1
                        lines.append(f"[OK] {label}: 已在队伍中，跳过拉取")
                        self._set_batch_status(f"[{label}] 已组队，视为成功")
                        continue
                    ipc.multi_login_offline_all(iid)
                    multi_ok = ipc.wait_multi_ready(iid, timeout=120)
                if multi_ok:
                    ok_count += 1
                    team_n = int((ipc.read_state(iid) or {}).get("team_num") or 0)
                    if team_n >= 2:
                        lines.append(f"[OK] {label}: 已在队伍中")
                    else:
                        lines.append(f"[OK] {label}: 已进游戏并拉起多控")
                    self._set_batch_status(f"[{label}] 完成")
                else:
                    lines.append(f"[WARN] {label}: 已进游戏但多控未全部上线（可稍后一键召唤）")
                    self._set_batch_status(f"[{label}] 多控未全上线")
            except Exception as exc:
                lines.append(f"[FAIL] {label}: {type(exc).__name__}: {exc}")
                self._set_batch_status(f"[{label}] 异常")
        summary = f"批量登录拉取完成：成功 {ok_count}/{len(pairs)}"
        if lines:
            summary += "\n" + "\n".join(lines)
        self._set_batch_done(summary)

    def batch_summon(self) -> None:
        """批量：对所有实例发一键召唤（协议），按 team≥5 判定聚齐。"""
        iids = self._live_bridge_instances()
        if not iids:
            messagebox.showwarning("无实例", "没有检测到已注入桥接的实例。")
            return
        self._set_batch_busy(True, f"正在一键召唤 {len(iids)} 个实例…")
        threading.Thread(target=self._batch_summon_worker, args=(iids,), daemon=True).start()

    def _batch_summon_worker(self, iids: list[str]) -> None:
        ok_count = 0
        lines: list[str] = []
        for iid in iids:
            st = ipc.read_state(iid) or {}
            if int(st.get("team_num") or 0) >= 2:
                ok_count += 1
                lines.append(f"[OK] {iid}: 已在队伍中，跳过召唤")
                self._maybe_open_helper(iid, iid)
                continue
            self._set_batch_status(f"[{iid}] 一键召唤…")
            self._maybe_open_helper(iid, iid)
            ipc.one_key_summon(iid)
            ok = ipc.wait_for_team(iid, timeout=90)
            if ok:
                ok_count += 1
                lines.append(f"[OK] {iid}: 队伍聚齐 (team≥5)")
            else:
                # 补一发队伍召集再试
                ipc.team_gather(iid)
                ok2 = ipc.wait_for_team(iid, timeout=60)
                if ok2:
                    ok_count += 1
                    lines.append(f"[OK] {iid}: 队伍召集后聚齐")
                else:
                    lines.append(f"[FAIL] {iid}: 召唤/召集未聚齐")
        summary = f"一键召唤完成：成功 {ok_count}/{len(iids)}"
        if lines:
            summary += "\n" + "\n".join(lines)
        self._set_batch_done(summary)

    def _set_batch_busy(self, busy: bool, status: str) -> None:
        state = ("disabled" if busy else "normal")
        for btn in (self.batch_login_btn, self.batch_summon_btn):
            btn.config(state=state)
        self.batch_status_var.set(status)

    def _set_batch_status(self, text: str) -> None:
        self.root.after(0, lambda: self.batch_status_var.set(text))

    def _set_batch_done(self, text: str) -> None:
        def _finish() -> None:
            self._set_batch_busy(False, "批量状态：就绪")
            self.batch_status_var.set(text)
        self.root.after(0, _finish)


    def _money_window_blocked(self, iid: str) -> bool:
        return bool(iid) and iid in self.money_run.yellow_iids

    def _reject_money_windows(self, iids: list[str], title: str) -> bool:
        blocked = [iid for iid in iids if self._money_window_blocked(iid)]
        if not blocked:
            return False
        messagebox.showwarning(
            title,
            "这些窗口正在打钱，" + title + "不会动它们。\n" + "\n".join(blocked),
            parent=self.root,
        )
        return True

    def _build_money_tab(self, tab: ttk.Frame) -> None:
        ttk.Label(
            tab,
            text="同时最多 30 个窗口。打满的做日常、丢弃，然后记账关窗；10 分钟没增加，或自动打钱没开始，马上记账并关闭。空位优先补给还没跑或跑得少的号，每个号最多 6 次。监视页里这些窗口是黄色，指令、交易、分发不会动它们。",
            foreground="#666",
            wraplength=900,
        ).pack(anchor=tk.W)
        self.money_count_var = tk.StringVar(value="打钱号 0 个")
        ttk.Label(tab, textvariable=self.money_count_var, font=("Microsoft YaHei UI", 11, "bold")).pack(
            anchor=tk.W, pady=(8, 0)
        )
        row = ttk.Frame(tab)
        row.pack(fill=tk.X, pady=(8, 0))
        ttk.Label(row, text="同时窗口").pack(side=tk.LEFT)
        saved = load_settings().get("central_money_batch", 20)
        self.money_batch_var = tk.StringVar(value=str(saved))
        ttk.Entry(row, textvariable=self.money_batch_var, width=6).pack(side=tk.LEFT, padx=(6, 12))
        self.money_start_btn = ttk.Button(row, text="一键启动", command=self.money_start, width=12)
        self.money_start_btn.pack(side=tk.LEFT)
        self.money_tomorrow_btn = ttk.Button(row, text="明日启动", command=self.money_toggle_tomorrow, width=16)
        self.money_tomorrow_btn.pack(side=tk.LEFT, padx=(8, 0))
        self.money_stop_btn = ttk.Button(row, text="停止", command=self.money_stop, width=10)
        self.money_stop_btn.pack(side=tk.LEFT, padx=(8, 0))
        delay_frm = ttk.LabelFrame(tab, text="账号间隔（秒）", padding=6)
        delay_frm.pack(fill=tk.X, pady=(8, 0))
        delay_row = ttk.Frame(delay_frm)
        delay_row.pack(fill=tk.X)
        cfg_delay = load_settings()
        self.money_delay_base_var = tk.StringVar(
            value=str(cfg_delay.get("central_money_delay_base", 10))
        )
        self.money_delay_float_var = tk.StringVar(
            value=str(cfg_delay.get("central_money_delay_float", 10))
        )
        ttk.Label(delay_row, text="固定").pack(side=tk.LEFT)
        ttk.Entry(delay_row, textvariable=self.money_delay_base_var, width=6).pack(
            side=tk.LEFT, padx=(4, 12)
        )
        ttk.Label(delay_row, text="随机").pack(side=tk.LEFT)
        ttk.Entry(delay_row, textvariable=self.money_delay_float_var, width=6).pack(
            side=tk.LEFT, padx=(4, 12)
        )
        ttk.Label(
            delay_row,
            text="每个账号间隔 = 固定～固定+随机（默认 10～20），与指令页分开保存",
            foreground="#888",
        ).pack(side=tk.LEFT)
        self.money_delay_base_var.trace_add("write", lambda *_a: self._save_money_delay())
        self.money_delay_float_var.trace_add("write", lambda *_a: self._save_money_delay())
        ttk.Label(tab, text="日志").pack(anchor=tk.W, pady=(10, 0))
        self.money_log_box = tk.Text(tab, height=16, wrap=tk.WORD, state=tk.DISABLED)
        self.money_log_box.pack(fill=tk.BOTH, expand=True, pady=(4, 0))
        self.money_log("打钱页就绪。切到本页会重读打钱号数量。")

    def _refresh_money_count(self) -> None:
        var = getattr(self, "money_count_var", None)
        if var is None:
            return
        var.set("打钱号 " + str(self.money_store.money_count()) + " 个")

    def money_log(self, line: str) -> None:
        stamp = datetime.now().strftime("%H:%M:%S")
        text = stamp + "  " + line

        def paint() -> None:
            box = getattr(self, "money_log_box", None)
            if box is None:
                return
            box.configure(state=tk.NORMAL)
            box.insert(tk.END, text + "\n")
            box.configure(state=tk.DISABLED)
            self._scroll_log_to_end(box)

        self.root.after(0, paint)

    def money_accounts(self):
        return load_accounts()

    def money_set_yellow(self, iids: set[str]) -> None:
        def paint() -> None:
            self.monitor.set_money_ids(iids)

        self.root.after(0, paint)

    def money_on_idle(self) -> None:
        btn = getattr(self, "money_start_btn", None)
        if btn is not None:
            btn.configure(state="normal")
        self.money_set_yellow(set())

    def _parse_money_delay(self) -> tuple[float, float]:
        try:
            base = float(str(self.money_delay_base_var.get() or "").strip())
        except (ValueError, tk.TclError):
            base = 10.0
        try:
            span = float(str(self.money_delay_float_var.get() or "").strip())
        except (ValueError, tk.TclError):
            span = 10.0
        if base < 0:
            base = 0.0
        if span < 0:
            span = 0.0
        return base, span

    def _save_money_delay(self) -> None:
        base, span = self._parse_money_delay()
        cfg = load_settings()
        cfg["central_money_delay_base"] = base
        cfg["central_money_delay_float"] = span
        try:
            save_settings(cfg)
        except OSError:
            pass

    def _money_gap_seconds(self) -> float:
        base, span = self._parse_money_delay()
        if span <= 0:
            return base
        return random.uniform(base, base + span)

    def _money_batch_size(self) -> int | None:
        raw = str(self.money_batch_var.get() or "").strip()
        try:
            size = int(raw)
        except ValueError:
            size = 0
        if size < 1 or size > 30:
            messagebox.showwarning("同时窗口", "同时窗口要在 1 到 30 之间。", parent=self.root)
            return None
        cfg = load_settings()
        cfg["central_money_batch"] = size
        try:
            save_settings(cfg)
        except OSError:
            pass
        return size

    def money_start(self) -> None:
        if self.money_run.busy():
            self.money_log("打钱已在跑，不另开一批")
            return
        size = self._money_batch_size()
        if size is None:
            return
        if not self._warn_if_bridge_missing():
            return
        self.money_store.roll_day(today_text(), set())
        self.reload_accounts()
        self.money_start_btn.configure(state="disabled")
        if not self.money_run.start(AppMoneyHost(self), size):
            self.money_start_btn.configure(state="normal")
            self.money_log("打钱已在跑，不另开一批")

    def money_stop(self) -> None:
        if not self.money_run.busy():
            self.money_log("当前没有在跑的打钱")
            return
        self.money_run.request_stop()
        self.money_log("正在停止，本批窗口不自动关，账号保持上一次记录")

    def money_toggle_tomorrow(self) -> None:
        if self._money_tomorrow_at is not None:
            self._cancel_money_tomorrow()
            self.money_log("已取消明日启动")
            return
        now = datetime.now()
        target = now.replace(hour=0, minute=3, second=0, microsecond=0)
        if now >= target:
            target = target + timedelta(days=1)
        self._money_tomorrow_at = target
        self.money_log("明日启动倒计时到 " + target.strftime("%Y-%m-%d %H:%M"))
        self._tick_money_tomorrow()

    def _cancel_money_tomorrow(self) -> None:
        self._money_tomorrow_at = None
        if self._money_tomorrow_after:
            try:
                self.root.after_cancel(self._money_tomorrow_after)
            except tk.TclError:
                pass
            self._money_tomorrow_after = None
        btn = getattr(self, "money_tomorrow_btn", None)
        if btn is not None:
            btn.configure(text="明日启动")

    def _tick_money_tomorrow(self) -> None:
        target = self._money_tomorrow_at
        btn = getattr(self, "money_tomorrow_btn", None)
        if target is None or btn is None:
            return
        left = int((target - datetime.now()).total_seconds())
        if left <= 0:
            self._money_tomorrow_at = None
            btn.configure(text="明日启动")
            if self.money_run.busy():
                self.money_log("到了 0:03，打钱已在跑，不另开一批")
            else:
                self.money_log("到了 0:03，开始一键启动")
                self.money_start()
            return
        hours, rem = divmod(left, 3600)
        minutes, seconds = divmod(rem, 60)
        btn.configure(text=f"倒计时 {hours:02d}:{minutes:02d}:{seconds:02d}")
        self._money_tomorrow_after = self.root.after(1000, self._tick_money_tomorrow)

    def _money_midnight_tick(self) -> None:
        try:
            if self.money_store.roll_day(today_text(), set(self.money_run.busy_ids)):
                self.money_log("账本日期不是今天，不在本批里的打钱号重置为未打钱")
                self.reload_accounts()
        except Exception:
            pass
        self.root.after(30000, self._money_midnight_tick)

    def _selected_account_ids(self) -> list[str]:
        sel = list(self.acc_tree.selection())
        if not sel:
            messagebox.showwarning("未选择", "请先在账号库里选中账号", parent=self.root)
            return []
        return [str(i) for i in sel]

    def mark_money_accounts(self) -> None:
        ids = self._selected_account_ids()
        if not ids:
            return
        self.money_store.set_money_flag(ids, True, today_text())
        self.reload_accounts()
        self._set_status("已设置 " + str(len(ids)) + " 个打钱号")

    def clear_money_accounts(self) -> None:
        ids = self._selected_account_ids()
        if not ids:
            return
        self.money_store.set_money_flag(ids, False, today_text())
        self.reload_accounts()
        self._set_status("已取消 " + str(len(ids)) + " 个打钱号")

    def money_launch_account(self, acc, index: int):
        name = acc.label or acc.phone or acc.id
        inst = launch_game(self._game_root())
        self.instances.append(inst)
        if bool(self.auto_tile_var.get()):
            self._place_tiled_window(inst.pid, index, name)
        if not ipc.wait_for_bridge(inst.instance_id, timeout=240):
            return False, inst.instance_id, inst.pid, "桥接连接超时"
        ipc.workflow_step1_five_chars(
            inst.instance_id,
            acc.phone,
            acc.password,
            open_helper=self._want_auto_open_helper(),
        )
        ok, msg = ipc.wait_workflow_done(inst.instance_id, timeout=600)
        if ok:
            self.root.after(0, lambda iid=inst.instance_id: self.monitor.watch_once(iid))
            return True, inst.instance_id, inst.pid, msg or "流程完成"
        return False, inst.instance_id, inst.pid, msg or "启动流程失败"


def find_account_by_query(query: str) -> AccountProfile:
    q = (query or "").strip()
    if not q:
        raise ValueError("账号名为空")
    accounts = load_accounts()
    hits = [a for a in accounts if a.label == q or a.phone == q]
    if not hits:
        hits = [a for a in accounts if q in (a.label or "")]
    if not hits:
        names = "、".join((a.label or a.phone) for a in accounts) or "(空)"
        raise ValueError(f"账号库没有「{q}」。现有：{names}")
    if len(hits) > 1:
        names = "、".join(a.label or a.phone for a in hits)
        raise ValueError(f"「{q}」匹配到多个账号：{names}")
    return hits[0]


def cli_launch_and_login(label: str, *, login_only: bool = False) -> int:
    """不打开 GUI：启动一个号并一键登录。默认登录后拉离线多控并一键召唤。"""
    acc = find_account_by_query(label)
    root = get_game_root()
    name = acc.label or acc.phone
    phone_mask = (acc.phone[:3] + "***") if acc.phone else ""
    print(f"[INFO] 游戏目录 {root}", flush=True)
    print(f"[INFO] 账号 {name} {phone_mask}", flush=True)
    if not is_mini_bridge_ready(root):
        print("[FAIL] 当前游戏目录未注入精简桥接，无法自动登录", flush=True)
        return 1

    inst = launch_game(root)
    print(f"[OK] 已启动 pid={inst.pid} instance_id={inst.instance_id}", flush=True)
    print(f"PID={inst.pid}", flush=True)

    print(f"[INFO] [{name}] 等待精简桥接…", flush=True)
    if not ipc.wait_for_bridge(inst.instance_id, timeout=240):
        print(f"[FAIL] [{name}] 桥接连接超时 pid={inst.pid}", flush=True)
        return 2

    if login_only:
        print(f"[INFO] [{name}] 一键登录…", flush=True)
        want_helper = bool(load_settings().get("auto_open_helper"))
        ipc.workflow_login_enter(
            inst.instance_id,
            acc.phone,
            acc.password,
            open_helper=want_helper,
        )
        ok, msg, _st = ipc.wait_for_in_game(inst.instance_id, timeout=300)
        if ok:
            uid = str(msg or "")
            tail = uid[-4:] if len(uid) > 4 else uid
            print(f"[OK] [{name}] 已进游戏 pid={inst.pid} uid尾={tail}", flush=True)
            return 0
        print(f"[FAIL] [{name}] 登录失败 {msg} pid={inst.pid}", flush=True)
        return 3

    print(f"[INFO] [{name}] 登录→开助手→拉多控→召唤…", flush=True)
    want_helper = bool(load_settings().get("auto_open_helper"))
    ipc.workflow_step1_five_chars(
        inst.instance_id,
        acc.phone,
        acc.password,
        open_helper=want_helper,
    )
    ok, msg = ipc.wait_workflow_done(inst.instance_id, timeout=600)
    if ok:
        print(f"[OK] [{name}] 流程完成 pid={inst.pid}", flush=True)
        return 0
    print(f"[FAIL] [{name}] {msg} pid={inst.pid}", flush=True)
    return 3


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=APP_TITLE)
    parser.add_argument(
        "--launch",
        metavar="账号备注",
        help="启动指定账号：一键登录并拉多控+召唤（不打开 GUI）",
    )
    parser.add_argument(
        "--login-only",
        action="store_true",
        help="只登录进游戏，不拉离线多控、不召唤",
    )
    args = parser.parse_args(argv)
    try:
        ipc.cleanup_dead_instances()
    except Exception:
        pass
    if args.launch:
        try:
            return cli_launch_and_login(args.launch, login_only=args.login_only)
        except Exception as exc:
            print(f"[FAIL] {type(exc).__name__}: {exc}", flush=True)
            return 1
    if not ensure_single_instance(
        APP_TITLE,
        lock_key=UPGRADE_LOCK_KEY,
        message=(
            f"{APP_TITLE} 已在运行，不能重复打开。\n\n"
            "本程序仅允许运行一个窗口。"
        ),
    ):
        return 1
    app = CentralControlApp()
    app.root.mainloop()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
