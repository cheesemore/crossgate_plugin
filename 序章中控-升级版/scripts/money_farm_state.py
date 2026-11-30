# -*- coding: utf-8 -*-
"""打钱号标记和当日状态。写在独立文件里，原版中控不会读、也不会覆盖。"""
from __future__ import annotations

import json
import threading
from dataclasses import dataclass
from datetime import date, datetime

from assistant_common.config import DATA_DIR

STATE_PATH = DATA_DIR / "money_farm_state.json"

STATUS_NONE = "未打钱"
STATUS_LAUNCH_FAIL = "启动失败"
STATUS_PARTIAL = "打钱未完成"
STATUS_FARM_DONE = "打钱完成"
STATUS_ALL_DONE = "所有脚本完成"
STATUS_ABNORMAL = "异常"

OUTCOME_LAUNCH_FAIL = "launch_fail"
OUTCOME_PARTIAL = "farm_partial"
OUTCOME_FARM_DONE = "farm_done"
OUTCOME_ALL_DONE = "all_done"

SKIP_STATUSES = (STATUS_FARM_DONE, STATUS_ALL_DONE, STATUS_ABNORMAL)
# 当天没打完满这次数才记异常，不再拉。
PULL_FAIL_LIMIT = 6


@dataclass
class MoneyRecord:
    money: bool = False
    day: str = ""
    status: str = STATUS_NONE
    fail: int = 0
    progress: float | None = None
    outcome: str = ""

    def to_json(self) -> dict:
        return {
            "money": bool(self.money),
            "day": self.day,
            "status": self.status,
            "fail": int(self.fail),
            "progress": self.progress,
            "outcome": self.outcome,
        }

    @staticmethod
    def from_json(raw: dict | None) -> MoneyRecord:
        raw = raw or {}
        progress = raw.get("progress")
        try:
            progress = None if progress is None else float(progress)
        except (TypeError, ValueError):
            progress = None
        return MoneyRecord(
            money=bool(raw.get("money")),
            day=str(raw.get("day") or ""),
            status=str(raw.get("status") or STATUS_NONE),
            fail=int(raw.get("fail") or 0),
            progress=progress,
            outcome=str(raw.get("outcome") or ""),
        )


def today_text(now: datetime | None = None) -> str:
    return (now or datetime.now()).date().isoformat()


def format_progress(progress: float | None) -> str:
    if progress is None:
        return ""
    if progress >= 100:
        return "100%"
    return f"{progress:.1f}%"


def display_status(rec: MoneyRecord, today: str) -> str:
    if not rec.money:
        return ""
    if rec.day != today:
        return STATUS_NONE
    tries = f"{int(rec.fail)}/{PULL_FAIL_LIMIT}"
    if rec.status == STATUS_PARTIAL:
        return f"未打满（{tries}）"
    if rec.status == STATUS_LAUNCH_FAIL:
        return f"启动失败（{tries}）"
    if rec.status == STATUS_ABNORMAL:
        return f"异常（{tries}）"
    return rec.status or STATUS_NONE


def is_eligible(rec: MoneyRecord, today: str) -> bool:
    if not rec.money:
        return False
    if rec.day != today:
        return True
    if rec.status in SKIP_STATUSES or rec.fail >= PULL_FAIL_LIMIT:
        return False
    return True


def _run_count(rec: MoneyRecord, today: str) -> int:
    if rec.day != today:
        return 0
    return int(rec.fail or 0)


def pick_accounts(
    accounts: list,
    records: dict[str, MoneyRecord],
    today: str,
    limit: int,
    busy_ids: set[str] | None = None,
) -> list:
    """先拉没跑过的，再拉当天次数少的。同一次数按账号库顺序。"""
    busy = busy_ids or set()
    ranked = []
    for index, acc in enumerate(accounts):
        if acc.id in busy:
            continue
        rec = records.get(acc.id) or MoneyRecord()
        if not is_eligible(rec, today):
            continue
        ranked.append((_run_count(rec, today), index, acc))
    ranked.sort(key=lambda item: (item[0], item[1]))
    return [acc for _runs, _index, acc in ranked[:limit]]


def pick_next_account(
    accounts: list,
    records: dict[str, MoneyRecord],
    today: str,
    busy_ids: set[str] | None = None,
):
    chosen = pick_accounts(accounts, records, today, 1, busy_ids)
    return chosen[0] if chosen else None


def apply_outcome(
    prev: MoneyRecord,
    outcome: str,
    progress: float | None,
    batch_day: str,
) -> MoneyRecord:
    """一次拉取只记一个结果。次数按批次开始那天累计。"""
    base = prev.fail if prev.day == batch_day else 0
    rec = MoneyRecord(
        money=True,
        day=batch_day,
        progress=progress,
        outcome=outcome,
    )
    if outcome == OUTCOME_ALL_DONE:
        rec.status = STATUS_ALL_DONE
        rec.fail = 0
        rec.progress = 100.0
        return rec
    if outcome == OUTCOME_FARM_DONE:
        rec.status = STATUS_FARM_DONE
        rec.fail = 0
        rec.progress = 100.0
        return rec
    fails = base + 1
    rec.fail = fails
    if fails >= PULL_FAIL_LIMIT:
        rec.status = STATUS_ABNORMAL
        return rec
    if outcome == OUTCOME_LAUNCH_FAIL:
        rec.status = STATUS_LAUNCH_FAIL
        rec.progress = None
        return rec
    rec.status = STATUS_PARTIAL
    return rec


def restamp_to_new_day(rec: MoneyRecord, new_day: str) -> MoneyRecord:
    """跨过 0 点才落账的结果，算新一天的第 1 次，不把昨天的次数叠成异常。"""
    out = MoneyRecord(
        money=rec.money,
        day=new_day,
        status=rec.status,
        fail=rec.fail,
        progress=rec.progress,
        outcome=rec.outcome,
    )
    if rec.outcome in (OUTCOME_FARM_DONE, OUTCOME_ALL_DONE) or rec.status in (
        STATUS_FARM_DONE,
        STATUS_ALL_DONE,
    ):
        out.fail = 0
        out.progress = 100.0
        if rec.outcome == OUTCOME_ALL_DONE or rec.status == STATUS_ALL_DONE:
            out.status = STATUS_ALL_DONE
            out.outcome = OUTCOME_ALL_DONE
        else:
            out.status = STATUS_FARM_DONE
            out.outcome = OUTCOME_FARM_DONE
        return out
    out.fail = 1
    if rec.outcome == OUTCOME_LAUNCH_FAIL or (
        rec.status in (STATUS_LAUNCH_FAIL, STATUS_ABNORMAL) and rec.outcome != OUTCOME_PARTIAL
        and rec.progress is None
    ):
        out.status = STATUS_LAUNCH_FAIL
        out.outcome = OUTCOME_LAUNCH_FAIL
        out.progress = None
        return out
    out.status = STATUS_PARTIAL
    out.outcome = OUTCOME_PARTIAL
    return out


def reset_idle(records: dict[str, MoneyRecord], today: str, busy_ids: set[str]) -> bool:
    """只在账本日期不是今天时，把不在本批里的号重置为未打钱。同一天的结果保留。"""
    changed = False
    for acc_id, rec in records.items():
        if acc_id in busy_ids or rec.day == today:
            continue
        rec.day = today
        rec.status = STATUS_NONE
        rec.fail = 0
        rec.progress = None
        rec.outcome = ""
        changed = True
    return changed


class MoneyStore:
    def __init__(self, path=STATE_PATH) -> None:
        self.path = path
        self.records: dict[str, MoneyRecord] = {}
        self._lock = threading.Lock()
        self.load()

    def load(self) -> None:
        self.records = {}
        if not self.path.is_file():
            return
        try:
            raw = json.loads(self.path.read_text(encoding="utf-8"))
        except (OSError, json.JSONDecodeError):
            return
        for acc_id, item in (raw.get("by_id") or {}).items():
            self.records[str(acc_id)] = MoneyRecord.from_json(item)

    def save(self) -> None:
        with self._lock:
            self.path.parent.mkdir(parents=True, exist_ok=True)
            payload = {"by_id": {k: v.to_json() for k, v in self.records.items()}}
            text = json.dumps(payload, ensure_ascii=False, indent=2)
            tmp = self.path.with_suffix(".json.tmp")
            tmp.write_text(text, encoding="utf-8")
            tmp.replace(self.path)

    def roll_day(self, today: str, busy_ids: set[str]) -> bool:
        with self._lock:
            changed = reset_idle(self.records, today, busy_ids)
        if changed:
            self.save()
        return changed

    def get(self, acc_id: str) -> MoneyRecord:
        rec = self.records.get(acc_id)
        if rec is None:
            rec = MoneyRecord()
            self.records[acc_id] = rec
        return rec

    def set_money_flag(self, acc_ids: list[str], enabled: bool, today: str) -> None:
        for acc_id in acc_ids:
            rec = self.get(acc_id)
            rec.money = enabled
            if enabled and rec.day != today:
                rec.day = today
                rec.status = STATUS_NONE
                rec.fail = 0
                rec.progress = None
                rec.outcome = ""
        self.save()

    def money_count(self) -> int:
        return sum(1 for rec in self.records.values() if rec.money)

    def drop(self, acc_ids: set[str]) -> None:
        for acc_id in acc_ids:
            self.records.pop(acc_id, None)
        self.save()


def parse_day(text: str) -> date | None:
    try:
        return date.fromisoformat(text)
    except ValueError:
        return None
