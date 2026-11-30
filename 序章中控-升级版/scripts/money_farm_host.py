# -*- coding: utf-8 -*-
"""打钱流程要用到的游戏操作，从升级版中控接进来。"""
from __future__ import annotations

import subprocess
import time

from assistant_common import ipc
from assistant_common.game import find_game_processes

from monitor_tab import hung_pids


class AppMoneyHost:
    def __init__(self, app) -> None:
        self.app = app

    def log(self, line: str) -> None:
        self.app.money_log(line)

    def accounts(self):
        return self.app.money_accounts()

    def refresh_accounts(self) -> None:
        self.app.root.after(0, self.app.reload_accounts)

    def on_idle(self) -> None:
        self.app.root.after(0, self.app.money_on_idle)

    def set_yellow(self, iids: set[str]) -> None:
        self.app.money_set_yellow(iids)

    def cmd_gap(self) -> float:
        return self.app._cmd_gap_seconds()

    def money_gap(self) -> float:
        return self.app._money_gap_seconds()

    def sleep(self, seconds: float, stop) -> bool:
        return not stop.wait(max(0.0, seconds))

    def launch(self, acc, index: int):
        return self.app.money_launch_account(acc, index)

    def read_overview(self, iid: str) -> str:
        st = ipc.read_state(iid) or {}
        return str(st.get("overview") or "")

    def bridge_alive(self, iid: str) -> bool:
        if not iid:
            return False
        return bool(ipc.bridge_alive(iid))

    def is_hung(self, pid: int) -> bool:
        if pid <= 0:
            return False
        try:
            return pid in hung_pids({pid})
        except Exception:
            return False

    def pid_alive(self, pid: int) -> bool:
        if pid <= 0:
            return False
        running = {p for p, _exe in find_game_processes()}
        return pid in running

    def disconnect(self, iid: str) -> None:
        if not iid:
            return
        try:
            req = ipc.send_command(iid, "disconnect")
            ipc.wait_ack(iid, req, timeout=8)
        except Exception:
            pass

    def try_close(self, iid: str, pid: int) -> None:
        self.force_kill(pid)

    def force_kill(self, pid: int) -> None:
        if pid <= 0:
            return
        try:
            subprocess.run(
                ["taskkill", "/PID", str(pid), "/F"],
                capture_output=True,
                text=True,
                encoding="mbcs",
                errors="replace",
            )
        except OSError:
            pass

    def begin_script(self, iid: str, cmd: str, **params) -> tuple[bool, str, int, str]:
        before = ipc.read_state(iid) or {}
        before_unix = int(before.get("ctrl_unix") or 0)
        before_msg = str(before.get("ctrl_msg") or "").strip()
        try:
            req = ipc.send_command(iid, cmd, **params)
        except Exception as exc:
            return False, str(exc), before_unix, before_msg
        ok, ack = ipc.wait_ack(iid, req, timeout=8)
        msg = str((ack or {}).get("msg") or "")
        if not ok or not msg.startswith("已启动"):
            return False, msg or "无应答", before_unix, before_msg
        return True, msg, before_unix, before_msg

    def poll_script(self, iid: str, before_unix: int, before_msg: str) -> tuple[bool, str] | None:
        """None 表示还在跑。桥接掉线由调用方计次。"""
        if not ipc.bridge_alive(iid):
            return None
        st = ipc.read_state(iid) or {}
        unix = int(st.get("ctrl_unix") or 0)
        cmsg = str(st.get("ctrl_msg") or "").strip()
        newer = unix > before_unix or (unix == before_unix and cmsg != before_msg)
        if newer and cmsg and not cmsg.startswith("进行中"):
            return bool(st.get("ctrl_ok")), cmsg
        return None

    def send_ack(self, iid: str, cmd: str) -> tuple[bool, str]:
        """只等当场应答，不判断脚本是否跑完。"""
        try:
            req = ipc.send_command(iid, cmd)
        except Exception as exc:
            return False, str(exc)
        ok, ack = ipc.wait_ack(iid, req, timeout=8)
        msg = str((ack or {}).get("msg") or "")
        return bool(ok), msg or "无应答"

    def send_wait(self, iid: str, cmd: str, timeout: float, stop) -> tuple[bool, str]:
        before = ipc.read_state(iid) or {}
        before_unix = int(before.get("ctrl_unix") or 0)
        before_msg = str(before.get("ctrl_msg") or "").strip()
        try:
            req = ipc.send_command(iid, cmd)
        except Exception as exc:
            return False, str(exc)
        ok, ack = ipc.wait_ack(iid, req, timeout=8)
        msg = str((ack or {}).get("msg") or "")
        if not ok or not msg.startswith("已启动"):
            return False, msg or "无应答"
        if "魔石已满" in msg:
            return True, msg
        deadline = time.time() + timeout
        miss = 0
        while time.time() < deadline:
            if stop.is_set():
                return False, "已停止"
            if not ipc.bridge_alive(iid):
                miss += 1
                if miss >= 20:
                    return False, "窗口离线"
            else:
                miss = 0
                st = ipc.read_state(iid) or {}
                unix = int(st.get("ctrl_unix") or 0)
                cmsg = str(st.get("ctrl_msg") or "").strip()
                newer = unix > before_unix or (unix == before_unix and cmsg != before_msg)
                if newer and cmsg and not cmsg.startswith("进行中"):
                    return bool(st.get("ctrl_ok")), cmsg
            if stop.wait(1.0):
                return False, "已停止"
        return False, "等待超时"
