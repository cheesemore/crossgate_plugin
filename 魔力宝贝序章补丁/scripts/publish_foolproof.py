#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""构建「傻瓜补丁」独立包 → <游戏目录上级>/发布plugin/*.zip。

默认打两版：融合版、高阶版。说明不提龙族。
圣骑士魔剑士：融合版、高阶版没有按钮。自用版显示按钮，默认关闭，需要手动打开。

发布目录：相对游戏根的上一级 ``发布plugin``（本机常见为 ``../发布plugin``，
勿写死盘符；也可用环境变量 SEQCHAPTER_RELEASE_DIR 覆盖）。

入口：
  python tools/workflow.py publish-foolproof
  或 魔力宝贝序章补丁\\发布傻瓜补丁两版.bat
"""
from __future__ import annotations

import base64
import json
import os
import re
import shutil
import subprocess
import sys
import zipfile
from datetime import datetime
from pathlib import Path

SCRIPTS_DIR = Path(__file__).resolve().parent
TOOLKIT_ROOT = SCRIPTS_DIR.parent
GAME_ROOT = TOOLKIT_ROOT.parent
CROSS_ROOT = GAME_ROOT.parent
_DEFAULT_RELEASE = CROSS_ROOT / "发布plugin"
RELEASE_DIR = Path(os.environ["SEQCHAPTER_RELEASE_DIR"]).resolve() if os.environ.get("SEQCHAPTER_RELEASE_DIR") else _DEFAULT_RELEASE
STAGING_DIR = RELEASE_DIR / "_foolproof_build"
DIST_DIR = RELEASE_DIR / "dist_foolproof"
PATCHER_CSPROJ = GAME_ROOT / "tools" / "hotfix_patcher" / "HotfixPatcher.csproj"
PATCHER_STAGING = TOOLKIT_ROOT / "patcher" / "_release_staging"
REF_STUBS_BIN = GAME_ROOT / "tools" / "hotfix_patcher" / "ref_stubs" / "bin"
REF_STUBS_BUILD = GAME_ROOT / "tools" / "hotfix_patcher" / "build_ref_stubs.py"
AUTO_SEAL_SRC = GAME_ROOT / "tools" / "seqchapter_auto_seal"
AUTO_CATCH_SRC = GAME_ROOT / "tools" / "seqchapter_auto_catch"
AUTO_CATCH_SELL_SRC = GAME_ROOT / "tools" / "seqchapter_auto_catch_sell"
AUTO_CATCH_WILD_SRC = GAME_ROOT / "tools" / "seqchapter_auto_catch_wild"
DAILY_CLAIM_SRC = GAME_ROOT / "tools" / "seqchapter_daily_claim"
BOSS_KEY_FPS_SRC = GAME_ROOT / "tools" / "seqchapter_boss_key_fps"
WIKI_FPS_SRC = GAME_ROOT / "tools" / "seqchapter_wiki_fps"
TEST_UI_SRC = GAME_ROOT / "tools" / "seqchapter_test_ui"
LV1_AUTO_SRC = GAME_ROOT / "tools" / "seqchapter_lv1_auto"
BATTLE_APPEAR_SRC = GAME_ROOT / "tools" / "seqchapter_battle_appear"
COUNT_FARM_SRC = GAME_ROOT / "tools" / "seqchapter_count_farm"
AREA_EXTRACT_SRC = GAME_ROOT / "tools" / "seqchapter_area_extract"
AUTO_POINT_SRC = GAME_ROOT / "tools" / "seqchapter_auto_point"
AUTO_STALL_SRC = GAME_ROOT / "tools" / "seqchapter_auto_stall"
BEAR_SLAYER_SRC = GAME_ROOT / "tools" / "seqchapter_bear_slayer"
HELPER_BRIDGE_SRC = GAME_ROOT / "tools" / "seqchapter_helper_bridge"
MINI_BRIDGE_SRC = GAME_ROOT / "tools" / "seqchapter_mini_bridge"
BATTLE_APPEAR_JSON = GAME_ROOT / "tools" / "battle_appear.json"
PET_RANK_BIN = GAME_ROOT / "tools" / "pet_rank.bin"
TOOLS_SRC = GAME_ROOT / "tools"

# 动画播放器（选皮肤）随包发布
ANIMATOR_PY = [
    "pet_appear_gui.py",
    "battle_appear_codec.py",
    "game_profile.py",
    "pet_anim_manager.py",
    "pet_preview.py",
    "preview_rgba.py",
    "pet_bundle_animdata.py",
    "skill_effect_tint.py",
    "parse_pet_table_v2.py",
    "pet_head_manager.py",
    "swap_pet_head.py",
]
ANIMATOR_DATA = [
    "pet_appear.json",
    "pet_appear.bin",
    "ride_skin.json",
    "role_halo.json",
    "pet_max_crest.json",
    "battle_appear.json",
]

# 默认打融合版 + 高阶版。九动版已停发，忽略任何 --nine-pack 类参数。
APP_NAME = "傻瓜补丁_融合版"
ADVANCED_APP_NAME = "傻瓜补丁_高阶版"
SELF_USE_APP_NAME = "傻瓜补丁_自用版"
# 「带龙族」版：与「原版」唯一区别是护航面板显示龙族循环 A/B 按钮（包内含 带龙族.flag）。
DRAGON_APP_NAME = "傻瓜补丁_带龙族"
PANEL_MODES = "常规 / 抓宠（无宠二动）/ 抓宠 / 抓宠卖银币 / 烧卡 / 计数挂机 / 采集自动提取"
PANEL_SCRIPT_BTNS = "做日常 / 礼包码 / 立刻提取采集物"

SERIES_CLEANUP_PREFIXES = [APP_NAME, ADVANCED_APP_NAME, DRAGON_APP_NAME]
# 清理旧系列命名，避免发布目录堆积
SERIES_CLEANUP_PREFIXES.extend(
    [
        "傻瓜补丁_烧卡抓宠",
        "傻瓜补丁_烧封印",
        "傻瓜补丁_自动抓宠",
        "傻瓜补丁_捉宠版",
        "傻瓜补丁_自动烧卡",
        "傻瓜补丁_无九动",
        "傻瓜补丁_九动版",  # 停发后一并清理历史九动版产物
        "傻瓜补丁",  # 旧默认九动单包
    ]
)

ENTRY = SCRIPTS_DIR / "foolproof_gui.py"
BAT_NAME = "一键打补丁.bat"

# 中控（随包发布）：源码在「序章中控-升级版」。升级版已覆盖普通中控，并带打钱、护航。
# 依赖「序章助手共享/assistant_common」、同目录 monitor_tab.py 与 money_farm_*.py。
# PyInstaller 打成独立 exe，包内目录仍叫「中控」。
LAUNCHER_ENTRY = GAME_ROOT / "序章中控-升级版" / "scripts" / "central_control_gui.py"
LAUNCHER_SHARED = GAME_ROOT / "序章助手共享"
LAUNCHER_NAME = "中控"

# 窗口监视：随包发布（包根 窗口监视.exe + 窗口监视\窗口监视.exe）
WINDOW_MONITOR_ENTRY = SCRIPTS_DIR / "window_monitor_gui.py"
WINDOW_MONITOR_NAME = "窗口监视"
WINDOW_MONITOR_BAT = "启动窗口监视.bat"

def _bat_content(app_name: str) -> str:
    return rf"""@echo off
chcp 65001 >nul
cd /d "%~dp0"
if not exist "%~dp0{app_name}.exe" (
  echo [错误] 找不到 {app_name}.exe
  echo 请勿只拷贝本 bat，需解压整个「{app_name}」文件夹。
  pause
  exit /b 1
)
echo 正在打开傻瓜补丁…
"%~dp0{app_name}.exe"
exit /b %ERRORLEVEL%
"""


def _window_monitor_bat() -> str:
    return r"""@echo off
chcp 65001 >nul
cd /d "%~dp0"
if exist "%~dp0窗口监视.exe" (
  start "" "%~dp0窗口监视.exe"
  exit /b 0
)
if exist "%~dp0窗口监视\窗口监视.exe" (
  start "" "%~dp0窗口监视\窗口监视.exe"
  exit /b 0
)
echo 找不到窗口监视.exe
pause
"""


def _readme_content(app_name: str, *, advanced: bool = False, self_use: bool = False) -> str:
    if self_use:
        return f"""魔力宝贝：序章 — {app_name}

【本包做什么】
· 自用全功能：私有脚本保留，百人怪物组记录 / AI学习保留
· 侧栏「百科」→ 助手面板，战斗模式：{PANEL_MODES}
· 跳过动画默认开（大乱斗 / PVP 会强制关）
· 战斗页「圣骑士魔剑士」：显示，默认关闭，需要手动打开（大乱斗 / PVP 会强制关）
· 移动加速默认不勾（地图原速）
· 战斗加速、加速2 仍默认不勾
· 中控带私有指令（慎用页，含 6 级、7 级宝石传递）
· 分享改日常、默认礼包码带上
· 随包附「中控」和「窗口监视.exe」

【用法】
1. 关掉游戏，解压到游戏目录（与 cg37.exe 同级或子文件夹）
2. 双击「一键打补丁.bat」
3. 点「一键打补丁」
"""

    return f"""魔力宝贝：序章 — {app_name}

【本包做什么】
· 侧栏「百科」→ 助手面板，战斗模式：{PANEL_MODES}
· 战斗模式默认：抓宠（无宠二动）/ 抓宠 / 抓宠卖银币 / 烧卡 / 计数挂机（面板内互斥切换）
· 采集自动提取：战斗页独立开关，与战斗模式共存；对账号所有在线角色（五开/队伍）已采集5格单格满999，逐格节奏式提取到账号银行（0.4s 状态机节奏，不瞬间刷屏）；脚本页「立刻提取采集物」可手动触发一轮
· 面板「脚本」页：做日常 / 礼包码 / 立刻提取采集物
· 助手战斗页「跳过动画」：默认关闭（PVE 可在面板内手动开；大乱斗/PVP 会强制关）
· 外层「移动加速」：可选地图 Sprint 8 倍（默认不勾）
· 护航面板含七夕 #119 循环（阿凯版/哥拉尔版；存兑换券后计一轮，丢队长绿/红头盔后再法兰治疗，然后下一轮；临时活动）
· 界面外层选项：「战斗加速」（默认关：开启→战斗倍速+心跳回传1.5x，会连带掐断倍速检测上报；关→原速+心跳回传1.0x）、「跳帧（切后台/老板键限帧 30FPS）」与「中控适配功能」（默认不打：勾选=注入精简桥接，供包内「中控」登录/拉多控/一键召唤/下发指令；占 hotfixdata 容量）
· 默认含：分享改日常、礼包码
· 随包附「中控」（升级版，中控\\中控.exe，界面「启动中控」按钮）：含登录/拉多控/一键召唤/下发指令/护航/打钱；需要打「中控适配功能」才能连接游戏
· 随包附「窗口监视.exe」（包根，也可「启动窗口监视.bat」或界面按钮）：右下角置顶，刷新 cg37 标题；可填 Bark；左侧选中窗口「开启/关闭监控」决定哪些进护航战斗监控（金色）；仅已监控窗口在停战/180秒无战斗结束/卡死时 Bark（10 分钟最多 1 次）
· 勾选「移动加速」可在打补丁时一并开启
【用法】
1. 关掉游戏，解压到游戏目录（与 cg37.exe 同级或子文件夹）
2. 双击「一键打补丁.bat」
3. 勾选/取消「战斗加速」「跳帧」「中控适配功能」后点「一键打补丁」
4. 进游戏用百科面板切换战斗模式
5. 换皮预览：界面「启动动画预览」（依赖上方填写的游戏目录资源）
6. 中控：界面「启动中控」→ 勾选「中控适配功能」打补丁后，中控可登录/拉多控/一键召唤/下发指令/护航/打钱
7. 窗口监视：解压后双击「窗口监视.exe」或「启动窗口监视.bat」，也可在界面点「启动窗口监视」

多开：中控/序章助手需要勾选「注入桥接」后连接（桥接含多开、账号登录、一键召唤等）。

客户端不干净时：界面「从干净目录恢复…」选手选干净客户端后再打。
"""

_STAMP_RE = re.compile(r"^\d{8}_\d{6}$")


def _is_series_zip(stem: str, prefix: str) -> bool:
    if stem == prefix:
        return True
    head = prefix + "_"
    if not stem.startswith(head):
        return False
    return _STAMP_RE.fullmatch(stem[len(head) :]) is not None


def cleanup_series_old_releases(
    release_dir: Path,
    prefixes: list[str],
    *,
    keep: Path | None = None,
) -> list[Path]:
    removed: list[Path] = []
    if not release_dir.is_dir():
        return removed

    keep_resolved = keep.resolve() if keep is not None else None
    for zip_path in sorted(release_dir.glob("*.zip")):
        if keep_resolved is not None and zip_path.resolve() == keep_resolved:
            continue
        stem = zip_path.stem
        if any(_is_series_zip(stem, p) for p in prefixes):
            try:
                zip_path.unlink()
                removed.append(zip_path)
                print(f"[CLEAN] 删除旧包 {zip_path.name}")
            except OSError as exc:
                print(f"[WARN] 无法删除 {zip_path.name}: {exc}")

    for prefix in prefixes:
        for dist_root in (release_dir / "dist_foolproof", release_dir / "dist"):
            folder = dist_root / prefix
            if folder.is_dir():
                try:
                    shutil.rmtree(folder, ignore_errors=False)
                    removed.append(folder)
                    print(f"[CLEAN] 删除旧目录 {folder}")
                except OSError as exc:
                    print(f"[WARN] 无法删除目录 {folder}: {exc}")

    return removed


def _run(cmd: list[str], *, cwd: Path | None = None) -> None:
    print("[CMD]", " ".join(cmd))
    proc = subprocess.run(cmd, cwd=cwd, text=True, encoding="utf-8", errors="replace")
    if proc.returncode != 0:
        raise RuntimeError(f"命令失败 ({proc.returncode}): {' '.join(cmd)}")


def ensure_ref_stubs() -> Path:
    core = REF_STUBS_BIN / "UnityEngine.CoreModule.dll"
    if not core.is_file():
        if not REF_STUBS_BUILD.is_file():
            raise FileNotFoundError(f"找不到 ref_stubs 构建脚本: {REF_STUBS_BUILD}")
        print("[BUILD] ref_stubs…")
        _run([sys.executable, str(REF_STUBS_BUILD)])
    if not core.is_file():
        raise FileNotFoundError(f"ref_stubs 缺失: {core}")
    return REF_STUBS_BIN


def _copy_ref_stubs(dst: Path) -> None:
    src = ensure_ref_stubs()
    if dst.is_dir():
        shutil.rmtree(dst, ignore_errors=True)
    dst.mkdir(parents=True, exist_ok=True)
    for item in src.iterdir():
        if item.is_file() and item.suffix.lower() == ".dll":
            shutil.copy2(item, dst / item.name)
    print(f"[OK] ref_stubs -> {dst} ({len(list(dst.glob('*.dll')))} dll)")


def publish_patcher() -> Path:
    PATCHER_STAGING.mkdir(parents=True, exist_ok=True)
    if not PATCHER_CSPROJ.is_file():
        raise FileNotFoundError(f"找不到引擎工程: {PATCHER_CSPROJ}")
    _run(
        [
            "dotnet",
            "publish",
            str(PATCHER_CSPROJ),
            "-c",
            "Release",
            "-r",
            "win-x64",
            "--self-contained",
            "true",
            "-p:PublishSingleFile=true",
            "-p:InvariantGlobalization=true",
            "-o",
            str(PATCHER_STAGING),
        ]
    )
    exe = PATCHER_STAGING / "HotfixPatcher.exe"
    if not exe.is_file():
        raise RuntimeError("HotfixPatcher.exe 编译失败")
    _copy_ref_stubs(PATCHER_STAGING / "ref_stubs")
    target = TOOLKIT_ROOT / "patcher" / "HotfixPatcher.exe"
    target.parent.mkdir(parents=True, exist_ok=True)
    try:
        shutil.copy2(exe, target)
        _copy_ref_stubs(TOOLKIT_ROOT / "patcher" / "ref_stubs")
    except OSError:
        print(f"[WARN] 无法覆盖 {target}，发布使用 staging")
    return exe


def build_exe(
    app_name: str = APP_NAME,
    dragon_loop_ui: bool = False,
    advanced: bool = False,
    self_use: bool = False,
) -> Path:
    try:
        import PyInstaller  # noqa: F401
    except ImportError:
        _run([sys.executable, "-m", "pip", "install", "pyinstaller"])

    # 只清本包输出，避免打九动版时删掉融合版目录（或反之）
    app_out = DIST_DIR / app_name
    if app_out.is_dir():
        shutil.rmtree(app_out, ignore_errors=True)
    if STAGING_DIR.is_dir():
        shutil.rmtree(STAGING_DIR, ignore_errors=True)
    DIST_DIR.mkdir(parents=True, exist_ok=True)
    STAGING_DIR.mkdir(parents=True, exist_ok=True)

    # 动画器依赖 UnityPy/PIL；勿 --collect-all（会拖进 torch/pandas 把包打到数百 MB）
    pyi_cmd = [
        sys.executable,
        "-m",
        "PyInstaller",
        "--noconfirm",
        "--clean",
        "--onedir",
        "--windowed",
        "--name",
        app_name,
        "--paths",
        str(SCRIPTS_DIR),
        "--paths",
        str(TOOLS_SRC),
        "--distpath",
        str(DIST_DIR),
        "--workpath",
        str(STAGING_DIR / "work"),
        "--specpath",
        str(STAGING_DIR / "spec"),
        "--collect-submodules",
        "UnityPy",
        "--collect-data",
        "UnityPy",
        "--hidden-import",
        "PIL",
        "--hidden-import",
        "PIL.Image",
        "--hidden-import",
        "PIL.ImageTk",
        "--hidden-import",
        "UnityPy",
        # 排除分析时偶发牵连的重型库
        "--exclude-module",
        "torch",
        "--exclude-module",
        "torchvision",
        "--exclude-module",
        "torchaudio",
        "--exclude-module",
        "pandas",
        "--exclude-module",
        "scipy",
        "--exclude-module",
        "matplotlib",
        "--exclude-module",
        "numba",
        "--exclude-module",
        "llvmlite",
        "--exclude-module",
        "sklearn",
        "--exclude-module",
        "cv2",
    ]
    for mod in (
        "pet_appear_gui",
        "battle_appear_codec",
        "game_profile",
        "pet_anim_manager",
        "pet_preview",
        "preview_rgba",
        "pet_bundle_animdata",
        "skill_effect_tint",
        "parse_pet_table_v2",
        "pet_head_manager",
        "swap_pet_head",
    ):
        pyi_cmd.extend(["--hidden-import", mod])
    for name in ANIMATOR_PY + ANIMATOR_DATA:
        src = TOOLS_SRC / name
        if src.is_file():
            # onedir: 解到 MEIPASS/animator/
            pyi_cmd.extend(["--add-data", f"{src};animator"])
    pyi_cmd.append(str(ENTRY))
    _run(pyi_cmd)
    out_dir = DIST_DIR / app_name
    exe = out_dir / f"{app_name}.exe"
    if not exe.is_file():
        raise RuntimeError(f"未生成 {exe}")

    _build_launcher_exe(
        out_dir,
        keep_private=self_use,
        hide_baptism=not self_use and not advanced,
        hide_summon=not self_use and not advanced,
    )
    _build_window_monitor_exe(out_dir)

    patcher_dst = out_dir / "patcher"
    patcher_dst.mkdir(parents=True, exist_ok=True)
    shutil.copy2(PATCHER_STAGING / "HotfixPatcher.exe", patcher_dst / "HotfixPatcher.exe")
    _copy_ref_stubs(patcher_dst / "ref_stubs")

    # 融合版带烧卡+抓宠+日常+助手面板+进战形象源+桥接源（九动已停发，不再打包九动 DLL 源）
    bundle_srcs: list[tuple[Path, str]] = [
        (AUTO_SEAL_SRC, "seqchapter_auto_seal"),
        (AUTO_CATCH_SRC, "seqchapter_auto_catch"),
        (AUTO_CATCH_SELL_SRC, "seqchapter_auto_catch_sell"),
        (AUTO_CATCH_WILD_SRC, "seqchapter_auto_catch_wild"),
        (DAILY_CLAIM_SRC, "seqchapter_daily_claim"),
        (BOSS_KEY_FPS_SRC, "seqchapter_boss_key_fps"),
        (WIKI_FPS_SRC, "seqchapter_wiki_fps"),
        (TEST_UI_SRC, "seqchapter_test_ui"),
        (LV1_AUTO_SRC, "seqchapter_lv1_auto"),
        (BATTLE_APPEAR_SRC, "seqchapter_battle_appear"),
        (COUNT_FARM_SRC, "seqchapter_count_farm"),
        (AREA_EXTRACT_SRC, "seqchapter_area_extract"),
        (AUTO_POINT_SRC, "seqchapter_auto_point"),
        (AUTO_STALL_SRC, "seqchapter_auto_stall"),
        (BEAR_SLAYER_SRC, "seqchapter_bear_slayer"),
        (HELPER_BRIDGE_SRC, "seqchapter_helper_bridge"),
        (MINI_BRIDGE_SRC, "seqchapter_mini_bridge"),
    ]

    for src, name in bundle_srcs:
        if not src.is_dir():
            raise FileNotFoundError(f"找不到源码目录: {src}")
        seal_dst = patcher_dst / name
        if seal_dst.is_dir():
            shutil.rmtree(seal_dst, ignore_errors=True)
        shutil.copytree(src, seal_dst)
        tools_dst = out_dir / "tools" / name
        tools_dst.parent.mkdir(parents=True, exist_ok=True)
        if tools_dst.is_dir():
            shutil.rmtree(tools_dst, ignore_errors=True)
        shutil.copytree(src, tools_dst)
        if name == "seqchapter_test_ui" and not self_use:
            _disable_dojo_roster_for_foolproof(seal_dst)
            _disable_dojo_roster_for_foolproof(tools_dst)
            _bundle_dojo_roster_for_foolproof(seal_dst)
            _bundle_dojo_roster_for_foolproof(tools_dst)
            _disable_halloween_drain_for_foolproof(seal_dst)
            _disable_halloween_drain_for_foolproof(tools_dst)
            _disable_private_scripts_for_foolproof(seal_dst)
            _disable_private_scripts_for_foolproof(tools_dst)
        if name == "seqchapter_test_ui" and not self_use:
            _ensure_single_to_aoe_off(seal_dst)
            _ensure_single_to_aoe_off(tools_dst)
            _ensure_dojo_combo_ex_off(seal_dst)
            _ensure_dojo_combo_ex_off(tools_dst)
        if name == "seqchapter_test_ui" and not self_use and not advanced:
            _hide_baptism_for_fusion(seal_dst)
            _hide_baptism_for_fusion(tools_dst)
            _hide_relic_new_for_fusion(seal_dst)
            _hide_relic_new_for_fusion(tools_dst)
        if name == "seqchapter_test_ui" and (self_use or advanced):
            _hide_relic_old_for_pack(seal_dst)
            _hide_relic_old_for_pack(tools_dst)

    # 超级AI 档位表 + 进战形象默认配置（运行时从游戏根/tools 或开发路径加载）
    tools_root = out_dir / "tools"
    tools_root.mkdir(parents=True, exist_ok=True)
    if PET_RANK_BIN.is_file():
        shutil.copy2(PET_RANK_BIN, tools_root / "pet_rank.bin")
        print(f"[OK] pet_rank.bin -> {tools_root}")
    else:
        print(f"[WARN] 缺少 {PET_RANK_BIN}，超级AI估属性可能不可用")
    if BATTLE_APPEAR_JSON.is_file():
        shutil.copy2(BATTLE_APPEAR_JSON, tools_root / "battle_appear.json")
        print(f"[OK] battle_appear.json -> {tools_root}")
    else:
        print(f"[WARN] 缺少 {BATTLE_APPEAR_JSON}")

    # 动画播放器（选皮肤）：旁路 animator/ + tools/ 各一份，便于启动与写配置
    anim_dst = out_dir / "animator"
    if anim_dst.is_dir():
        shutil.rmtree(anim_dst, ignore_errors=True)
    anim_dst.mkdir(parents=True, exist_ok=True)
    copied_anim = 0
    for name in ANIMATOR_PY + ANIMATOR_DATA:
        src = TOOLS_SRC / name
        if not src.is_file():
            print(f"[WARN] 动画器缺少 {src}")
            continue
        shutil.copy2(src, anim_dst / name)
        # 同步一份到 tools/，与开发布局一致
        shutil.copy2(src, tools_root / name)
        copied_anim += 1
    print(f"[OK] animator -> {anim_dst} ({copied_anim} files)")

    (out_dir / BAT_NAME).write_text(_bat_content(app_name), encoding="utf-8")
    (out_dir / WINDOW_MONITOR_BAT).write_text(_window_monitor_bat(), encoding="utf-8")
    (out_dir / "使用说明.txt").write_text(
        _readme_content(app_name, advanced=advanced, self_use=self_use), encoding="utf-8"
    )
    if self_use:
        (out_dir / "自用.flag").write_text("1\n", encoding="utf-8")
    elif advanced:
        (out_dir / "高阶版.flag").write_text("1\n", encoding="utf-8")
    else:
        (out_dir / "融合版.flag").write_text("1\n", encoding="utf-8")
    if dragon_loop_ui:
        # 「带龙族」版标记：GUI 检测到后打补丁时把龙族循环 A/B 按钮标记一并写入 hotfixdata。
        (out_dir / "带龙族.flag").write_text("1\n", encoding="utf-8")
    print(f"[OK] {out_dir}")
    return out_dir


_CRAFT_RECIPE_FILES = (
    "other_tbrecipeinfodescconfig.bytes",
    "other_tbrecipetypelistconfig.bytes",
    "item_tbitemconfig.bytes",
)


def _copy_craft_recipes(launcher_dir: Path) -> None:
    """中控制造页读本地配方表。打进 exe 旁边，打包后才能列出装备。"""
    src_dir = GAME_ROOT / "tools" / "_config_extract" / "excelgeneral"
    dst = launcher_dir / "tools" / "_config_extract" / "excelgeneral"
    dst.mkdir(parents=True, exist_ok=True)
    for name in _CRAFT_RECIPE_FILES:
        src = src_dir / name
        if not src.is_file():
            raise FileNotFoundError(f"缺少制造配方表: {src}")
        shutil.copy2(src, dst / name)
    print(f"[OK] 制造配方表 -> {dst}")


def _build_launcher_exe(
    out_dir: Path,
    *,
    keep_private: bool = False,
    hide_baptism: bool = False,
    hide_summon: bool = False,
) -> None:
    """用 PyInstaller 把序章中控-升级版打成独立 exe，放入傻瓜补丁包目录。

    依赖「序章助手共享/assistant_common」、同目录 monitor_tab.py 与 money_farm_*.py，通过 --paths 带上；
    打出的目录仍为「中控\\中控.exe」，供傻瓜补丁 GUI「启动中控」按钮调用。
    """
    if not LAUNCHER_ENTRY.is_file():
        raise FileNotFoundError(f"找不到中控入口: {LAUNCHER_ENTRY}")
    if not LAUNCHER_SHARED.is_dir():
        raise FileNotFoundError(f"找不到中控共享库: {LAUNCHER_SHARED}")
    launcher_entry = (
        LAUNCHER_ENTRY
        if keep_private
        else _launcher_entry_without_private_scripts(
            hide_baptism=hide_baptism,
            hide_summon=hide_summon,
        )
    )

    launcher_dist = DIST_DIR / "_launcher_dist"
    if launcher_dist.is_dir():
        shutil.rmtree(launcher_dist, ignore_errors=True)
    launcher_dist.mkdir(parents=True, exist_ok=True)

    cmd = [
        sys.executable,
        "-m",
        "PyInstaller",
        "--noconfirm",
        "--clean",
        "--onedir",
        "--windowed",
        "--name",
        LAUNCHER_NAME,
        "--paths",
        str(LAUNCHER_ENTRY.parent),
        "--paths",
        str(LAUNCHER_SHARED),
        "--distpath",
        str(launcher_dist),
        "--workpath",
        str(STAGING_DIR / "launcher_work"),
        "--specpath",
        str(STAGING_DIR / "launcher_spec"),
        "--hidden-import",
        "assistant_common",
        "--hidden-import",
        "assistant_common.ipc",
        "--hidden-import",
        "assistant_common.accounts",
        "--hidden-import",
        "assistant_common.config",
        "--hidden-import",
        "assistant_common.game",
        "--hidden-import",
        "assistant_common.patch_bridge",
        "--hidden-import",
        "assistant_common.patch_kit",
        "--hidden-import",
        "assistant_common.single_instance",
        "--hidden-import",
        "assistant_common.subprocess_win",
        "--hidden-import",
        "monitor_tab",
        "--hidden-import",
        "assistant_common.escort_tab",
        "--hidden-import",
        "assistant_common.guild_cycle_tab",
        "--hidden-import",
        "money_farm_host",
        "--hidden-import",
        "money_farm_runner",
        "--hidden-import",
        "money_farm_state",
        "--hidden-import",
        "money_farm_progress",
        "--hidden-import",
        "openpyxl",
        "--hidden-import",
        "openpyxl.styles",
        "--hidden-import",
        "openpyxl.cell",
        "--hidden-import",
        "openpyxl.workbook",
        "--hidden-import",
        "openpyxl.worksheet",
        "--hidden-import",
        "et_xmlfile",
        # openpyxl 分析会误扫本机 site-packages，必须显式排除重型库
        "--exclude-module",
        "torch",
        "--exclude-module",
        "torchvision",
        "--exclude-module",
        "torchaudio",
        "--exclude-module",
        "pandas",
        "--exclude-module",
        "scipy",
        "--exclude-module",
        "matplotlib",
        "--exclude-module",
        "numba",
        "--exclude-module",
        "llvmlite",
        "--exclude-module",
        "sklearn",
        "--exclude-module",
        "cv2",
        "--exclude-module",
        "onnxruntime",
        "--exclude-module",
        "PIL",
        "--exclude-module",
        "numpy",
        str(launcher_entry),
    ]
    _run(cmd)
    built_dir = launcher_dist / LAUNCHER_NAME
    built = built_dir / f"{LAUNCHER_NAME}.exe"
    if not built.is_file():
        raise RuntimeError(f"未生成中控 exe: {built}")
    dst = out_dir / LAUNCHER_NAME
    if dst.is_dir():
        shutil.rmtree(dst, ignore_errors=True)
    shutil.copytree(built_dir, dst)
    _copy_craft_recipes(dst)
    print(f"[OK] 中控目录 -> {dst}")


def _build_window_monitor_exe(out_dir: Path) -> None:
    """用 PyInstaller 把窗口监视打成单文件 exe，放到包根，并复制一份到 窗口监视\\。"""
    if not WINDOW_MONITOR_ENTRY.is_file():
        raise FileNotFoundError(f"找不到窗口监视入口: {WINDOW_MONITOR_ENTRY}")

    monitor_dist = DIST_DIR / "_window_monitor_dist"
    if monitor_dist.is_dir():
        shutil.rmtree(monitor_dist, ignore_errors=True)
    monitor_dist.mkdir(parents=True, exist_ok=True)

    cmd = [
        sys.executable,
        "-m",
        "PyInstaller",
        "--noconfirm",
        "--clean",
        "--onefile",
        "--windowed",
        "--name",
        WINDOW_MONITOR_NAME,
        "--paths",
        str(WINDOW_MONITOR_ENTRY.parent),
        "--distpath",
        str(monitor_dist),
        "--workpath",
        str(STAGING_DIR / "window_monitor_work"),
        "--specpath",
        str(STAGING_DIR / "window_monitor_spec"),
        str(WINDOW_MONITOR_ENTRY),
    ]
    _run(cmd)
    built = monitor_dist / f"{WINDOW_MONITOR_NAME}.exe"
    if not built.is_file():
        raise RuntimeError(f"未生成窗口监视 exe: {built}")
    root_exe = out_dir / f"{WINDOW_MONITOR_NAME}.exe"
    shutil.copy2(built, root_exe)
    nested = out_dir / WINDOW_MONITOR_NAME
    nested.mkdir(parents=True, exist_ok=True)
    shutil.copy2(built, nested / f"{WINDOW_MONITOR_NAME}.exe")
    print(f"[OK] 窗口监视.exe -> {root_exe}")


_SINGLE_TO_AOE_ON = "private const bool EnableSingleToAoeFeature = true;"
_SINGLE_TO_AOE_OFF = "private const bool EnableSingleToAoeFeature = false;"
_DOJO_COMBO_EX_ON = "private const bool EnableDojoComboExPetFeature = true;"
_DOJO_COMBO_EX_OFF = "private const bool EnableDojoComboExPetFeature = false;"


def _ensure_single_to_aoe_off(folder: Path) -> None:
    """各版都不带圣骑士魔剑士。源码已是 false；若副本仍是 true，改成 false。"""
    cs = folder / "SeqChapterTestUi.cs"
    if not cs.is_file():
        raise FileNotFoundError(f"缺少 {cs}")
    text = cs.read_text(encoding="utf-8")
    if text.count(_SINGLE_TO_AOE_ON) > 1:
        raise RuntimeError("EnableSingleToAoeFeature = true 出现多次，拒绝打包")
    if _SINGLE_TO_AOE_ON in text:
        text = text.replace(_SINGLE_TO_AOE_ON, _SINGLE_TO_AOE_OFF, 1)
        cs.write_text(text, encoding="utf-8")
    if text.count(_SINGLE_TO_AOE_OFF) != 1 or _SINGLE_TO_AOE_ON in text:
        raise RuntimeError(f"包内副本没有关掉圣骑士魔剑士: {cs}")
    halloween = folder / "SeqChapterHalloween.cs"
    if not halloween.is_file() or "EnableSingleToAoeFeature" not in halloween.read_text(encoding="utf-8"):
        raise RuntimeError(f"万圣脚本没有接到 EnableSingleToAoeFeature: {halloween}")


def _ensure_dojo_combo_ex_off(folder: Path) -> None:
    """融合版、高阶版关掉百人连击·EX宠技；自用版不调用本函数。"""
    cs = folder / "SeqChapterTestUi.cs"
    if not cs.is_file():
        raise FileNotFoundError(f"缺少 {cs}")
    text = cs.read_text(encoding="utf-8")
    if text.count(_DOJO_COMBO_EX_ON) > 1:
        raise RuntimeError("EnableDojoComboExPetFeature = true 出现多次，拒绝打包")
    if _DOJO_COMBO_EX_ON not in text and _DOJO_COMBO_EX_OFF not in text:
        raise RuntimeError(f"缺少 EnableDojoComboExPetFeature: {cs}")
    if _DOJO_COMBO_EX_ON in text:
        text = text.replace(_DOJO_COMBO_EX_ON, _DOJO_COMBO_EX_OFF, 1)
        cs.write_text(text, encoding="utf-8")
    if text.count(_DOJO_COMBO_EX_OFF) != 1 or _DOJO_COMBO_EX_ON in text:
        raise RuntimeError(f"包内副本没有关掉百人连击·EX宠技: {cs}")


def _assert_single_to_aoe_pack(folder: Path, app_name: str) -> None:
    """融合版、高阶版必须关掉且说明不写。自用版必须留着，说明写默认关闭。"""
    self_use = app_name == SELF_USE_APP_NAME
    copies = [
        folder / "patcher" / "seqchapter_test_ui" / "SeqChapterTestUi.cs",
        folder / "tools" / "seqchapter_test_ui" / "SeqChapterTestUi.cs",
    ]
    for cs in copies:
        if not cs.is_file():
            raise RuntimeError(f"发布目录缺少 {cs}")
        text = cs.read_text(encoding="utf-8")
        has_on = _SINGLE_TO_AOE_ON in text
        has_off = _SINGLE_TO_AOE_OFF in text
        if self_use:
            if has_off or not has_on:
                raise RuntimeError(f"{app_name} 没有留下圣骑士魔剑士: {cs}")
        elif has_on or not has_off:
            raise RuntimeError(f"{app_name} 仍提供圣骑士魔剑士: {cs}")
        halloween = cs.parent / "SeqChapterHalloween.cs"
        if "EnableSingleToAoeFeature" not in halloween.read_text(encoding="utf-8"):
            raise RuntimeError(f"万圣活动没有接到开关: {halloween}")
    readme = (folder / "使用说明.txt").read_text(encoding="utf-8")
    mentions = "圣骑士魔剑士" in readme
    if self_use:
        if not mentions or "默认关闭" not in readme:
            raise RuntimeError(f"{app_name} 使用说明要写明圣骑士魔剑士默认关闭")
    elif mentions:
        raise RuntimeError(f"{app_name} 使用说明仍写了圣骑士魔剑士")
    print(f"[VERIFY] {app_name} 圣骑士魔剑士={'显示且默认关闭' if self_use else '关闭'}")


def _assert_baptism_pack(folder: Path, app_name: str) -> None:
    """融合版不带循环洗礼项链和洗礼预备。高阶版、自用版必须留着。"""
    fusion = app_name == APP_NAME
    copies = [
        folder / "patcher" / "seqchapter_test_ui" / "SeqChapterTestUi.cs",
        folder / "tools" / "seqchapter_test_ui" / "SeqChapterTestUi.cs",
    ]
    for cs in copies:
        if not cs.is_file():
            raise RuntimeError(f"发布目录缺少 {cs}")
        text = cs.read_text(encoding="utf-8")
        neck_off = "private const bool EnableBaptismNecklace = false;" in text
        ready_off = "private const bool EnablePrivateBaptismReady = false;" in text
        if fusion:
            if not neck_off or not ready_off:
                raise RuntimeError(f"{app_name} 仍带洗礼循环或洗礼预备: {cs}")
        elif neck_off or ready_off:
            raise RuntimeError(f"{app_name} 不应隐藏洗礼循环或洗礼预备: {cs}")
        thanks_off = "private const bool EnableThanksLoop = false;" in text
        if thanks_off:
            raise RuntimeError(f"{app_name} 不应隐藏感恩循环: {cs}")
    print(f"[VERIFY] {app_name} 洗礼循环和洗礼预备={'隐藏' if fusion else '保留'}")
    print(f"[VERIFY] {app_name} 感恩循环=保留")


def _assert_relic_new_pack(folder: Path, app_name: str) -> None:
    """融合版只留原版魔物遗迹。高阶版、自用版只留魔物遗迹新。"""
    fusion = app_name == APP_NAME
    copies = [
        folder / "patcher" / "seqchapter_test_ui" / "SeqChapterTestUi.cs",
        folder / "tools" / "seqchapter_test_ui" / "SeqChapterTestUi.cs",
    ]
    for cs in copies:
        if not cs.is_file():
            raise RuntimeError(f"发布目录缺少 {cs}")
        text = cs.read_text(encoding="utf-8")
        new_hidden = "private const bool EnableRelicNew = false;" in text
        old_hidden = "private const bool EnableRelicOld = false;" in text
        if fusion:
            if not new_hidden or old_hidden:
                raise RuntimeError(f"{app_name} 遗迹开关不对: {cs}")
        elif new_hidden or not old_hidden:
            raise RuntimeError(f"{app_name} 遗迹开关不对: {cs}")
    if fusion:
        print(f"[VERIFY] {app_name} 魔物遗迹=原版 魔物遗迹新=隐藏")
    else:
        print(f"[VERIFY] {app_name} 魔物遗迹=隐藏 魔物遗迹新=保留")


def _disable_dojo_roster_for_foolproof(folder: Path) -> None:
    """傻瓜包不带百人怪物记录。只改包内副本，不动仓库源码。"""
    cs = folder / "DojoRosterRecord.cs"
    if not cs.is_file():
        raise FileNotFoundError(f"傻瓜包缺少 {cs}")
    text = cs.read_text(encoding="utf-8")
    old = "private const bool EnableDojoRosterRecord = true;"
    new = "private const bool EnableDojoRosterRecord = false;"
    if old not in text:
        raise RuntimeError("DojoRosterRecord.cs 缺少 EnableDojoRosterRecord = true，无法从傻瓜包剔除")
    cs.write_text(text.replace(old, new, 1), encoding="utf-8")
    print(f"[OK] 傻瓜包已关闭百人记录 {cs}")


def _developer_dojo_roster_path() -> Path:
    return Path.home() / ".seqchapter_helper" / "dojo_roster.jsonl"


def _load_developer_dojo_roster_b64() -> tuple[str, int]:
    """发布机本机名册。缺层直接失败，避免傻瓜包带着空表出去。"""
    path = _developer_dojo_roster_path()
    if not path.is_file():
        raise FileNotFoundError(f"发布机没有百人名册: {path}")
    raw = path.read_bytes()
    if raw.startswith(b"\xef\xbb\xbf"):
        raw = raw[3:]
    text = raw.decode("utf-8")
    layers: set[int] = set()
    units = 0
    for line in text.splitlines():
        line = line.strip()
        if not line:
            continue
        row = json.loads(line)
        if row.get("k") != "unit":
            continue
        units += 1
        layer = int(row.get("layer") or 0)
        if layer > 0:
            layers.add(layer)
    missing = [n for n in range(1, 101) if n not in layers]
    if missing:
        raise RuntimeError(f"百人名册缺层 {missing}，不发布: {path}")
    if units < 100:
        raise RuntimeError(f"百人名册单位过少 ({units})，不发布: {path}")
    return base64.b64encode(raw).decode("ascii"), len(layers)


def _bundle_dojo_roster_for_foolproof(folder: Path) -> None:
    """把发布机名册写进包内源码。玩家打补丁后对层只用这份，不读自己的 dojo_roster.jsonl。"""
    cs = folder / "DojoRosterRecord.cs"
    if not cs.is_file():
        raise FileNotFoundError(f"傻瓜包缺少 {cs}")
    text = cs.read_text(encoding="utf-8")
    old = 'private const string BundledDojoRosterBase64 = "";'
    if old not in text:
        raise RuntimeError("DojoRosterRecord.cs 缺少空的 BundledDojoRosterBase64，无法写入名册")
    payload, layer_count = _load_developer_dojo_roster_b64()
    cs.write_text(text.replace(old, f'private const string BundledDojoRosterBase64 = "{payload}";', 1), encoding="utf-8")
    print(f"[OK] 傻瓜包已写入随包名册 {layer_count} 层 {cs}")


def _disable_halloween_drain_for_foolproof(folder: Path) -> None:
    """融合版、高阶版默认关闭万圣战栗抽蓝。只改包内副本，不动仓库源码。自用版不调用。"""
    cs = folder / "SeqChapterHalloween.cs"
    if not cs.is_file():
        raise FileNotFoundError(f"傻瓜包缺少 {cs}")
    text = cs.read_text(encoding="utf-8")
    old = "private const bool EnableHalloweenDrainDefault = true;"
    new = "private const bool EnableHalloweenDrainDefault = false;"
    if old not in text:
        raise RuntimeError("SeqChapterHalloween.cs 缺少 EnableHalloweenDrainDefault = true，无法改融合/高阶默认")
    cs.write_text(text.replace(old, new, 1), encoding="utf-8")
    print(f"[OK] 傻瓜包万圣战栗抽蓝默认关 {cs}")


def _disable_private_scripts_for_foolproof(folder: Path) -> None:
    """私有脚本不进傻瓜包。只改包内副本，不动仓库源码。"""
    cs = folder / "SeqChapterTestUi.cs"
    if not cs.is_file():
        raise FileNotFoundError(f"傻瓜包缺少 {cs}")
    text = cs.read_text(encoding="utf-8")
    replacements = [
        (
            "private const bool EnablePrivateGem6Transfer = true;",
            "private const bool EnablePrivateGem6Transfer = false;",
        ),
        (
            "private const bool EnablePrivateGem7Transfer = true;",
            "private const bool EnablePrivateGem7Transfer = false;",
        ),
        (
            "private const bool EnablePrivateVillageWarp = true;",
            "private const bool EnablePrivateVillageWarp = false;",
        ),
        (
            "private const bool EnablePrivateKaramay = true;",
            "private const bool EnablePrivateKaramay = false;",
        ),
        (
            "private const bool EnablePrivateNinjaJob = true;",
            "private const bool EnablePrivateNinjaJob = false;",
        ),
        (
            "private const bool EnablePrivateCrystalElement = true;",
            "private const bool EnablePrivateCrystalElement = false;",
        ),
        (
            "private const bool EnablePrivatePeakMatch = true;",
            "private const bool EnablePrivatePeakMatch = false;",
        ),
    ]
    for old, new in replacements:
        if old not in text:
            raise RuntimeError(f"SeqChapterTestUi.cs 缺少 {old}，无法从傻瓜包剔除私有脚本")
        text = text.replace(old, new, 1)
    cs.write_text(text, encoding="utf-8")
    print(f"[OK] 傻瓜包已关闭私有脚本 {cs}")


def _hide_relic_old_for_pack(folder: Path) -> None:
    """高阶版、自用版不带原版魔物遗迹。融合版不调用。"""
    cs = folder / "SeqChapterTestUi.cs"
    if not cs.is_file():
        raise FileNotFoundError(f"缺少 {cs}")
    text = cs.read_text(encoding="utf-8")
    old = "private const bool EnableRelicOld = true;"
    new = "private const bool EnableRelicOld = false;"
    if old not in text:
        raise RuntimeError(f"SeqChapterTestUi.cs 缺少 {old}，无法隐藏原版魔物遗迹")
    cs.write_text(text.replace(old, new, 1), encoding="utf-8")
    print(f"[OK] 已隐藏原版魔物遗迹 {cs}")


def _hide_relic_new_for_fusion(folder: Path) -> None:
    """融合版不带魔物遗迹新，护航页保持原布局。高阶版、自用版不调用。"""
    cs = folder / "SeqChapterTestUi.cs"
    if not cs.is_file():
        raise FileNotFoundError(f"融合版缺少 {cs}")
    text = cs.read_text(encoding="utf-8")
    old = "private const bool EnableRelicNew = true;"
    new = "private const bool EnableRelicNew = false;"
    if old not in text:
        raise RuntimeError(f"SeqChapterTestUi.cs 缺少 {old}，无法从融合版隐藏魔物遗迹新")
    cs.write_text(text.replace(old, new, 1), encoding="utf-8")
    print(f"[OK] 融合版已隐藏魔物遗迹新 {cs}")


def _hide_baptism_for_fusion(folder: Path) -> None:
    """融合版不带循环洗礼项链和洗礼预备。高阶版、自用版不调用。"""
    cs = folder / "SeqChapterTestUi.cs"
    if not cs.is_file():
        raise FileNotFoundError(f"融合版缺少 {cs}")
    text = cs.read_text(encoding="utf-8")
    replacements = [
        (
            "private const bool EnableBaptismNecklace = true;",
            "private const bool EnableBaptismNecklace = false;",
        ),
        (
            "private const bool EnablePrivateBaptismReady = true;",
            "private const bool EnablePrivateBaptismReady = false;",
        ),
    ]
    for old, new in replacements:
        if old not in text:
            raise RuntimeError(f"SeqChapterTestUi.cs 缺少 {old}，无法从融合版隐藏洗礼")
        text = text.replace(old, new, 1)
    cs.write_text(text, encoding="utf-8")
    print(f"[OK] 融合版已隐藏洗礼循环和洗礼预备 {cs}")


def _launcher_entry_without_private_scripts(
    *,
    hide_baptism: bool = False,
    hide_summon: bool = False,
) -> Path:
    """打包用的中控副本：INCLUDE_PRIVATE_SCRIPTS 改为 False，私有指令不进 exe。"""
    src = LAUNCHER_ENTRY.read_text(encoding="utf-8")
    old = "INCLUDE_PRIVATE_SCRIPTS = True"
    new = "INCLUDE_PRIVATE_SCRIPTS = False"
    if old not in src:
        raise RuntimeError("中控缺少 INCLUDE_PRIVATE_SCRIPTS = True，无法剔除私有脚本")
    src = src.replace(old, new, 1)
    if hide_baptism:
        row = '            ("baptism_prep", "洗礼预备（慎用）", False),\n'
        if row not in src:
            raise RuntimeError("中控缺少洗礼预备指令，无法从融合版隐藏")
        src = src.replace(row, "", 1)
    if hide_summon:
        old_summon = "INCLUDE_SUMMON_TAB = True"
        new_summon = "INCLUDE_SUMMON_TAB = False"
        if old_summon not in src:
            raise RuntimeError("中控缺少 INCLUDE_SUMMON_TAB = True，无法从融合版隐藏一键召唤")
        src = src.replace(old_summon, new_summon, 1)
    staged = STAGING_DIR / "central_control_gui.py"
    staged.parent.mkdir(parents=True, exist_ok=True)
    staged.write_text(src, encoding="utf-8")
    print(f"[OK] 傻瓜包中控已去掉私有脚本 {staged}")
    return staged


def zip_folder(folder: Path, zip_path: Path) -> None:
    if zip_path.is_file():
        zip_path.unlink()
    with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        for item in folder.rglob("*"):
            if item.is_file():
                zf.write(item, item.relative_to(folder.parent).as_posix())
    print(f"[OK] ZIP {zip_path} ({zip_path.stat().st_size:,} 字节)")


def _python_dll_name(folder: Path) -> str | None:
    """PyInstaller onedir 的运行时 DLL 名随 Python 版本变化（python39/310/312…）。

    优先匹配完整运行时 python<major><minor>.dll（如 python310.dll），
    避免误匹配 python3.dll 这类 64KB 的 ABI 转发 stub。
    """
    internal = folder / "_internal"
    if not internal.is_dir():
        return None
    named = sorted(internal.glob("python[0-9][0-9].dll"))
    if named:
        return named[0].name
    any_dll = sorted(internal.glob("python*.dll"))
    return any_dll[0].name if any_dll else None


def _assert_bundled_dojo_roster(folder: Path, app_name: str) -> None:
    """融合版、高阶版必须带上发布机名册。自用版保持空串，继续读本机文件。"""
    copies = [
        folder / "patcher" / "seqchapter_test_ui" / "DojoRosterRecord.cs",
        folder / "tools" / "seqchapter_test_ui" / "DojoRosterRecord.cs",
    ]
    self_use = app_name == SELF_USE_APP_NAME
    empty = 'private const string BundledDojoRosterBase64 = "";'
    for cs in copies:
        if not cs.is_file():
            raise RuntimeError(f"发布目录缺少 {cs}")
        text = cs.read_text(encoding="utf-8")
        if self_use:
            if empty not in text or "EnableDojoRosterRecord = false" in text:
                raise RuntimeError(f"{app_name} 不应改名册: {cs}")
            continue
        if empty in text or "EnableDojoRosterRecord = false" not in text:
            raise RuntimeError(f"{app_name} 未写入随包名册: {cs}")
        matched = re.search(r'BundledDojoRosterBase64 = "([A-Za-z0-9+/=]{1000,})"', text)
        if not matched:
            raise RuntimeError(f"{app_name} 随包名册内容不对: {cs}")
    if self_use:
        print(f"[VERIFY] {app_name} 名册=本机")
    else:
        print(f"[VERIFY] {app_name} 名册=随包")


def verify_pack(folder: Path, zip_path: Path, app_name: str = APP_NAME) -> None:
    """打包后硬校验：缺运行时/引擎/源码任一关键文件则失败，避免发出残包。"""
    py_dll = _python_dll_name(folder)
    if py_dll is None:
        raise RuntimeError("发布目录缺少 _internal/python*.dll 运行时")
    file_required = [
        folder / f"{app_name}.exe",
        folder / "_internal" / py_dll,
        folder / "_internal" / "base_library.zip",
        folder / "patcher" / "HotfixPatcher.exe",
        folder / BAT_NAME,
        folder / WINDOW_MONITOR_BAT,
        folder / LAUNCHER_NAME / f"{LAUNCHER_NAME}.exe",
        folder / f"{WINDOW_MONITOR_NAME}.exe",
        folder / WINDOW_MONITOR_NAME / f"{WINDOW_MONITOR_NAME}.exe",
    ]
    # 外置 DLL 源码（引擎编译外部 DLL 必需，随包旁路）
    dir_required = [
        folder / "patcher" / "ref_stubs",
        folder / "patcher" / "seqchapter_auto_seal",
        folder / "patcher" / "seqchapter_auto_catch",
        folder / "patcher" / "seqchapter_auto_catch_sell",
        folder / "patcher" / "seqchapter_auto_catch_wild",
        folder / "patcher" / "seqchapter_daily_claim",
        folder / "patcher" / "seqchapter_battle_appear",
        folder / "patcher" / "seqchapter_test_ui",
        folder / "patcher" / "seqchapter_helper_bridge",
        folder / "patcher" / "seqchapter_mini_bridge",
        folder / "tools" / "seqchapter_auto_catch_wild",
        folder / LAUNCHER_NAME,
        folder / WINDOW_MONITOR_NAME,
    ]
    missing = [str(p.relative_to(folder)) for p in file_required if not p.is_file()]
    missing += [
        str(p.relative_to(folder)) for p in dir_required if not p.is_dir()
    ]
    if missing:
        raise RuntimeError("发布目录缺关键文件:\n  - " + "\n  - ".join(missing))

    with zipfile.ZipFile(zip_path, "r") as zf:
        names = set(zf.namelist())
    zip_required = [
        f"{app_name}/{app_name}.exe",
        f"{app_name}/_internal/{py_dll}",
        f"{app_name}/_internal/base_library.zip",
        f"{app_name}/patcher/HotfixPatcher.exe",
        f"{app_name}/{BAT_NAME}",
        f"{app_name}/{WINDOW_MONITOR_BAT}",
        f"{app_name}/{LAUNCHER_NAME}/{LAUNCHER_NAME}.exe",
        f"{app_name}/{WINDOW_MONITOR_NAME}.exe",
        f"{app_name}/{WINDOW_MONITOR_NAME}/{WINDOW_MONITOR_NAME}.exe",
    ]
    zip_dir_prefixes = [
        f"{app_name}/patcher/ref_stubs/",
        f"{app_name}/patcher/seqchapter_auto_seal/",
        f"{app_name}/patcher/seqchapter_auto_catch/",
        f"{app_name}/patcher/seqchapter_auto_catch_sell/",
        f"{app_name}/patcher/seqchapter_auto_catch_wild/",
        f"{app_name}/patcher/seqchapter_battle_appear/",
        f"{app_name}/patcher/seqchapter_helper_bridge/",
        f"{app_name}/patcher/seqchapter_mini_bridge/",
        f"{app_name}/tools/seqchapter_auto_catch_wild/",
        f"{app_name}/{LAUNCHER_NAME}/_internal/",
    ]
    zip_missing = [n for n in zip_required if n not in names]
    zip_missing += [p for p in zip_dir_prefixes if not any(n.startswith(p) for n in names)]
    if zip_missing:
        raise RuntimeError("ZIP 缺关键文件:\n  - " + "\n  - ".join(zip_missing))

    py_size = (folder / "_internal" / py_dll).stat().st_size
    _assert_single_to_aoe_pack(folder, app_name)
    _assert_baptism_pack(folder, app_name)
    _assert_relic_new_pack(folder, app_name)
    _assert_bundled_dojo_roster(folder, app_name)
    print(
        f"[VERIFY] 目录与 ZIP 均含 {py_dll}（{py_size:,} 字节）"
        "、引擎、ref_stubs 与外置 DLL 源码，可独立打补丁"
    )


def main() -> int:
    self_use_only = "--self-use" in sys.argv
    advanced_only = "--advanced" in sys.argv
    if self_use_only and advanced_only:
        print("不能同时指定 --self-use 和 --advanced")
        return 2
    stamp = datetime.now().strftime("%Y%m%d_%H%M%S")
    print(f"=== 傻瓜补丁构建 {stamp} ===\n")
    RELEASE_DIR.mkdir(parents=True, exist_ok=True)

    print("[CLEAN] 清理同系列旧发布物…")
    if self_use_only:
        cleanup_prefixes = [SELF_USE_APP_NAME]
    elif advanced_only:
        cleanup_prefixes = [ADVANCED_APP_NAME]
    else:
        cleanup_prefixes = SERIES_CLEANUP_PREFIXES
    cleanup_series_old_releases(RELEASE_DIR, cleanup_prefixes)

    publish_patcher()
    # 融合版 + 高阶版。带龙族.zip 不再构建；清理前缀仍含旧「带龙族」以便发布目录不堆积。
    # --self-use 只打自用版：私有脚本、百人记录都留着，不删融合版/高阶版。
    # --advanced 只打高阶版，不删融合版。
    if self_use_only:
        variants = [(SELF_USE_APP_NAME, False, True, True)]
    elif advanced_only:
        variants = [(ADVANCED_APP_NAME, False, True, False)]
    else:
        variants = [(APP_NAME, False, False, False), (ADVANCED_APP_NAME, False, True, False)]
    zipped: list[Path] = []
    for app_name, dragon_loop_ui, advanced, self_use in variants:
        print(f"\n--- 构建 {app_name} ---")
        out_dir = build_exe(
            app_name,
            dragon_loop_ui=dragon_loop_ui,
            advanced=advanced,
            self_use=self_use,
        )
        zip_path = RELEASE_DIR / f"{app_name}_{stamp}.zip"
        zip_folder(out_dir, zip_path)
        verify_pack(out_dir, zip_path, app_name)
        zipped.append(zip_path)

    print("\n=== 完成 ===")
    for zip_path in zipped:
        print(f"  {zip_path}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
