# -*- coding: utf-8 -*-
"""打钱一键启动。同时最多 X 个窗口，哪个结束就补哪个。"""
from __future__ import annotations

import threading
import time
from dataclasses import dataclass, field

from money_farm_progress import parse_team_moshi_detail
from money_farm_state import (
    OUTCOME_ALL_DONE,
    OUTCOME_FARM_DONE,
    OUTCOME_LAUNCH_FAIL,
    OUTCOME_PARTIAL,
    MoneyStore,
    apply_outcome,
    display_status,
    pick_next_account,
    restamp_to_new_day,
    today_text,
)

CLOSE_WAIT_SECONDS = 60
SCRIPT_WAIT_SECONDS = 20 * 60
FARM_START_WAIT_SECONDS = 3 * 60
POLL_SECONDS = 15
STALL_SECONDS = 10 * 60
OFFLINE_MISSES = 20
# 空位不逐秒查。开下一个至少隔一个账号间隔；没人可拉时 60 秒后再看。
IDLE_FILL_SECONDS = 60


@dataclass
class WindowSlot:
    account_id: str
    name: str
    start_day: str
    iid: str = ""
    pid: int = 0
    launched: bool = False
    phase: str = "prep"
    full: bool = False
    progress: float | None = None
    daily_ok: bool = False
    junk_ok: bool = False
    stones: int | None = None
    stones_at: float = 0.0
    deadline: float = 0.0
    before_unix: int = 0
    before_msg: str = ""
    miss: int = 0
    next_poll: float = 0.0
    close_at: float = 0.0
    recorded: bool = False
    finished: bool = False


@dataclass
class MoneyRun:
    store: MoneyStore
    stop: threading.Event = field(default_factory=threading.Event)
    running: bool = False
    busy_ids: set[str] = field(default_factory=set)
    yellow_iids: set[str] = field(default_factory=set)
    _thread: threading.Thread | None = None

    def busy(self) -> bool:
        return self.running

    def start(self, host, batch_size: int) -> bool:
        if self.running:
            return False
        self.stop.clear()
        self.running = True
        self._thread = threading.Thread(
            target=self._session,
            args=(host, batch_size),
            name="money-farm",
            daemon=True,
        )
        self._thread.start()
        return True

    def request_stop(self) -> None:
        self.stop.set()

    def _session(self, host, limit: int) -> None:
        slots: list[WindowSlot] = []
        launch = {"thread": None, "acc": None, "result": None}
        # 只在开局、某个窗口结束、或一次启动落地后看要不要补窗口。
        fill_due = 0.0
        try:
            host.log("一键启动开始，同时最多 " + str(limit) + " 个窗口")
            while not self.stop.is_set():
                self._roll_midnight(host)
                now = time.time()
                alive = len(slots)
                self._tick_slots(host, slots, now)
                slots = [slot for slot in slots if not slot.finished]
                if len(slots) < alive:
                    fill_due = time.time() + max(0.0, float(host.money_gap()))
                self._publish_busy(host, slots, launch)
                if self._take_launch(host, slots, launch):
                    fill_due = time.time() + max(0.0, float(host.money_gap()))
                if launch["thread"] is not None:
                    if not host.sleep(1.0, self.stop):
                        break
                    continue
                if fill_due >= 0 and now >= fill_due and len(slots) < limit:
                    fill_due = -1.0
                    acc = pick_next_account(
                        host.accounts(),
                        self.store.records,
                        today_text(),
                        self.busy_ids,
                    )
                    if acc is None:
                        if not slots:
                            host.log("没有待拉的打钱号，一键启动结束")
                            break
                        fill_due = now + IDLE_FILL_SECONDS
                    else:
                        self._begin_launch(host, acc, len(slots), launch)
                if not host.sleep(1.0, self.stop):
                    break
            if self.stop.is_set():
                host.log("已停止。账号保持上一次记录，已开窗口不自动关")
        except Exception as exc:
            host.log("打钱中断：" + type(exc).__name__ + ": " + str(exc))
        finally:
            self.busy_ids.clear()
            self.yellow_iids.clear()
            host.set_yellow(set())
            self.running = False
            host.on_idle()

    def _roll_midnight(self, host) -> None:
        today = today_text()
        if self.store.roll_day(today, set(self.busy_ids)):
            host.log("账本日期不是今天，不在跑的打钱号重置为未打钱")
            host.refresh_accounts()

    def _publish_busy(self, host, slots: list[WindowSlot], launch: dict) -> None:
        ids = {slot.account_id for slot in slots}
        acc = launch.get("acc")
        if acc is not None:
            ids.add(acc.id)
        yellow = {slot.iid for slot in slots if slot.launched and slot.iid}
        self.busy_ids = ids
        if yellow != self.yellow_iids:
            self.yellow_iids = yellow
            host.set_yellow(set(yellow))

    def _begin_launch(self, host, acc, index: int, launch: dict) -> None:
        name = acc.label or acc.phone or acc.id
        host.log("启动 " + name)
        holder = launch

        def work() -> None:
            try:
                ok, iid, pid, msg = host.launch(acc, index)
            except Exception as exc:
                ok, iid, pid, msg = False, "", 0, type(exc).__name__ + ": " + str(exc)
            holder["result"] = (ok, iid or "", int(pid or 0), msg or "")

        thread = threading.Thread(target=work, name="money-launch", daemon=True)
        launch["thread"] = thread
        launch["acc"] = acc
        launch["result"] = None
        thread.start()

    def _take_launch(self, host, slots: list[WindowSlot], launch: dict) -> bool:
        thread = launch.get("thread")
        if thread is None or thread.is_alive():
            return False
        acc = launch["acc"]
        ok, iid, pid, msg = launch["result"]
        launch["thread"] = None
        launch["acc"] = None
        launch["result"] = None
        if self.stop.is_set():
            return False
        name = acc.label or acc.phone or acc.id
        if not ok or not iid:
            slot = WindowSlot(account_id=acc.id, name=name, start_day=today_text(), iid=iid, pid=pid)
            self._record(host, slot, OUTCOME_LAUNCH_FAIL)
            host.log(name + " 启动失败：" + (msg or "未知"))
            if pid:
                host.try_close(iid, pid)
                host.log(name + " 已尝试关闭窗口")
            return True
        slot = WindowSlot(
            account_id=acc.id,
            name=name,
            start_day=today_text(),
            iid=iid,
            pid=pid,
            launched=True,
            phase="prep",
        )
        slots.append(slot)
        host.log(name + " 启动成功")
        host.refresh_accounts()
        return True

    def _tick_slots(self, host, slots: list[WindowSlot], now: float) -> None:
        sent = False
        parts = []
        for slot in slots:
            if slot.finished or self.stop.is_set():
                continue
            if slot.phase == "farming":
                self._tick_farm(host, slot, now)
                if slot.phase == "farming":
                    parts.append(slot.name + " " + _pct(slot.progress))
            elif slot.phase in ("farm_wait", "daily_wait", "junk_wait"):
                self._tick_wait(host, slot, now)
            elif slot.phase == "closing":
                self._tick_close(host, slot, now)
            elif slot.phase in ("prep", "daily_send", "junk_send") and not sent:
                self._tick_send(host, slot)
                sent = True
        if parts and now >= getattr(self, "_next_progress_log", 0.0):
            host.log("进度 " + "，".join(parts))
            self._next_progress_log = now + 60

    def _tick_send(self, host, slot: WindowSlot) -> None:
        if slot.phase == "prep":
            _skip_ok, skip_msg = host.send_ack(slot.iid, "skip_anim")
            host.log(slot.name + " 打开跳过动画：" + (skip_msg or "无应答"))
            started, msg, before_unix, before_msg = host.begin_script(slot.iid, "money_farm")
            if "魔石已满" in (msg or ""):
                slot.full = True
                slot.progress = 100.0
                host.log(slot.name + " 魔石已满，去做日常")
                slot.phase = "daily_send"
                return
            if not started:
                host.log(slot.name + " 自动打钱没开始：" + (msg or "失败"))
                self._record(host, slot, OUTCOME_PARTIAL)
                self._begin_close(host, slot)
                return
            host.log(slot.name + " 自动打钱已启动")
            slot.before_unix = before_unix
            slot.before_msg = before_msg
            slot.deadline = time.time() + FARM_START_WAIT_SECONDS
            slot.miss = 0
            slot.phase = "farm_wait"
            return
        cmd, title, flag = ("daily", "做日常", "daily") if slot.phase == "daily_send" else (
            "junk_drop", "一键丢弃道具", "junk"
        )
        started, msg, before_unix, before_msg = host.begin_script(slot.iid, cmd)
        if not started:
            host.log(slot.name + " " + title + "：" + (msg or "失败"))
            self._mark_script(slot, flag, False)
            slot.phase = "junk_send" if flag == "daily" else "account"
            if slot.phase == "account":
                self._finish_scripts(host, slot)
            return
        host.log(slot.name + " " + title + "：已启动")
        slot.before_unix = before_unix
        slot.before_msg = before_msg
        slot.deadline = time.time() + SCRIPT_WAIT_SECONDS
        slot.miss = 0
        slot.phase = "daily_wait" if flag == "daily" else "junk_wait"

    def _tick_wait(self, host, slot: WindowSlot, now: float) -> None:
        title = "自动打钱" if slot.phase == "farm_wait" else (
            "做日常" if slot.phase == "daily_wait" else "一键丢弃道具"
        )
        if not host.bridge_alive(slot.iid):
            slot.miss += 1
            if slot.miss < OFFLINE_MISSES and now < slot.deadline:
                return
            host.log(slot.name + " " + title + "：窗口离线")
            self._wait_failed(host, slot)
            return
        slot.miss = 0
        result = host.poll_script(slot.iid, slot.before_unix, slot.before_msg)
        if result is None:
            if now >= slot.deadline:
                host.log(slot.name + " " + title + "：等待超时")
                self._wait_failed(host, slot)
            return
        ok, msg = result
        host.log(slot.name + " " + title + "：" + (msg or ("成功" if ok else "失败")))
        if slot.phase == "farm_wait":
            if ok:
                slot.phase = "farming"
                slot.stones = None
                slot.stones_at = now
                slot.next_poll = now
                return
            self._record(host, slot, OUTCOME_PARTIAL)
            self._begin_close(host, slot)
            return
        self._mark_script(slot, "daily" if slot.phase == "daily_wait" else "junk", bool(ok))
        if slot.phase == "daily_wait":
            slot.phase = "junk_send"
            return
        self._finish_scripts(host, slot)

    def _wait_failed(self, host, slot: WindowSlot) -> None:
        if slot.phase == "farm_wait":
            self._record(host, slot, OUTCOME_PARTIAL)
            self._begin_close(host, slot)
            return
        self._mark_script(slot, "daily" if slot.phase == "daily_wait" else "junk", False)
        if slot.phase == "daily_wait":
            slot.phase = "junk_send"
            return
        self._finish_scripts(host, slot)

    def _tick_farm(self, host, slot: WindowSlot, now: float) -> None:
        if now < slot.next_poll:
            return
        slot.next_poll = now + POLL_SECONDS
        overview = host.read_overview(slot.iid)
        pct, full, stones = parse_team_moshi_detail(overview)
        if pct is not None:
            slot.progress = pct
        if full:
            slot.full = True
            slot.progress = 100.0
            host.log(slot.name + " 打满，去做日常")
            slot.phase = "daily_send"
            return
        if stones is not None and (slot.stones is None or stones > slot.stones):
            slot.stones = stones
            slot.stones_at = now
            return
        if now - slot.stones_at >= STALL_SECONDS:
            host.log(slot.name + " 10 分钟魔石没有增加，记为意外并关闭")
            self._record(host, slot, OUTCOME_PARTIAL)
            self._begin_close(host, slot)

    def _finish_scripts(self, host, slot: WindowSlot) -> None:
        if slot.full and slot.daily_ok and slot.junk_ok:
            outcome = OUTCOME_ALL_DONE
        elif slot.full:
            outcome = OUTCOME_FARM_DONE
        else:
            outcome = OUTCOME_PARTIAL
        self._record(host, slot, outcome)
        self._begin_close(host, slot)

    def _mark_script(self, slot: WindowSlot, cmd: str, ok: bool) -> None:
        if cmd == "daily":
            slot.daily_ok = ok
        else:
            slot.junk_ok = ok

    def _record(self, host, slot: WindowSlot, outcome: str) -> None:
        if slot.recorded:
            return
        today = today_text()
        prev = self.store.get(slot.account_id)
        prev.money = True
        updated = apply_outcome(prev, outcome, slot.progress, slot.start_day)
        if today != slot.start_day:
            updated = restamp_to_new_day(updated, today)
            host.log(slot.name + " 跨过 0 点，结果改记到 " + today)
        self.store.records[slot.account_id] = updated
        self.store.save()
        slot.recorded = True
        host.log(slot.name + " 记为" + (display_status(updated, today) or updated.status))
        host.refresh_accounts()

    def _begin_close(self, host, slot: WindowSlot) -> None:
        if slot.finished or slot.phase == "closing":
            return
        slot.phase = "closing"
        if slot.pid <= 0:
            slot.finished = True
            return
        unresponsive = (not slot.launched) or host.is_hung(slot.pid) or not host.bridge_alive(slot.iid)
        if unresponsive:
            host.log(slot.name + " 窗口无响应，尝试关闭")
            host.try_close(slot.iid, slot.pid)
            slot.finished = True
            return
        host.disconnect(slot.iid)
        host.log(slot.name + " 已发一键关闭，1 分钟后检查窗口")
        slot.close_at = time.time() + CLOSE_WAIT_SECONDS

    def _tick_close(self, host, slot: WindowSlot, now: float) -> None:
        if slot.close_at <= 0 or now < slot.close_at:
            return
        if slot.pid > 0 and host.pid_alive(slot.pid):
            host.log(slot.name + " 窗口仍在，强制关闭")
            host.force_kill(slot.pid)
        slot.finished = True


def _pct(progress: float | None) -> str:
    if progress is None:
        return "无进度"
    if progress >= 100:
        return "100%"
    return f"{progress:.1f}%"
