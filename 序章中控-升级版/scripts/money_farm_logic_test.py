# -*- coding: utf-8 -*-
"""打钱状态与进度的离线检查。"""
from __future__ import annotations

import sys
from pathlib import Path

SHARED = Path(__file__).resolve().parents[2] / "序章助手共享"
sys.path.insert(0, str(SHARED))
sys.path.insert(0, str(Path(__file__).resolve().parent))

from money_farm_progress import parse_team_moshi, team_moshi_stones
from money_farm_state import (
    OUTCOME_FARM_DONE,
    OUTCOME_LAUNCH_FAIL,
    OUTCOME_PARTIAL,
    PULL_FAIL_LIMIT,
    STATUS_ABNORMAL,
    STATUS_FARM_DONE,
    STATUS_LAUNCH_FAIL,
    STATUS_NONE,
    STATUS_PARTIAL,
    MoneyRecord,
    apply_outcome,
    display_status,
    is_eligible,
    pick_accounts,
    reset_idle,
    restamp_to_new_day,
)


class Acc:
    def __init__(self, acc_id: str) -> None:
        self.id = acc_id
        self.label = acc_id
        self.phone = acc_id


def test_progress_five_full() -> None:
    text = "\n".join(
        [
            "【队员每日魔石】",
            "甲  20000/20000",
            "乙  20000/20000",
            "丙  20000/20000",
            "丁  20000/20000",
            "戊  20000/20000",
        ]
    )
    pct, full = parse_team_moshi(text)
    assert full and pct == 100.0


def test_progress_partial_and_short_team() -> None:
    text = "\n".join(
        [
            "【队员每日魔石】",
            "甲  20000/20000",
            "乙  10000/20000",
            "丙  20000/20000",
            "丁  20000/20000",
            "戊  20000/20000",
        ]
    )
    pct, full = parse_team_moshi(text)
    assert not full
    assert pct == 90.0
    assert team_moshi_stones(text) == 90000
    short = "\n".join(["【队员每日魔石】", "甲  20000/20000", "乙  20000/20000"])
    pct2, full2 = parse_team_moshi(short)
    assert not full2
    assert pct2 == 99.9


def test_pick_prefers_fewer_runs() -> None:
    accounts = [Acc(str(i)) for i in range(1, 6)]
    records = {
        "1": MoneyRecord(money=True, day="2026-10-09", status=STATUS_FARM_DONE, fail=0),
        "2": MoneyRecord(money=True, day="2026-10-09", status=STATUS_PARTIAL, fail=1, progress=91),
        "3": MoneyRecord(money=True, day="2026-10-09", status=STATUS_ABNORMAL, fail=6),
        "4": MoneyRecord(money=False, day="2026-10-09", status=STATUS_NONE),
        "5": MoneyRecord(money=True, day="2026-10-09", status=STATUS_NONE),
    }
    chosen = pick_accounts(accounts, records, "2026-10-09", 20)
    assert [a.id for a in chosen] == ["5", "2"]
    assert [a.id for a in pick_accounts(accounts, records, "2026-10-09", 20, {"5"})] == ["2"]
    shown = display_status(records["2"], "2026-10-09")
    assert shown == "未打满（1/6）"


def test_six_failures_become_abnormal() -> None:
    rec = MoneyRecord(money=True, day="2026-10-09", status=STATUS_PARTIAL, fail=1, progress=91)
    for _ in range(PULL_FAIL_LIMIT - 2):
        rec = apply_outcome(rec, OUTCOME_PARTIAL, 91.0, "2026-10-09")
        assert rec.status == STATUS_PARTIAL
        assert is_eligible(rec, "2026-10-09")
    updated = apply_outcome(rec, OUTCOME_PARTIAL, 91.0, "2026-10-09")
    assert updated.status == STATUS_ABNORMAL
    assert updated.fail == PULL_FAIL_LIMIT
    assert display_status(updated, "2026-10-09") == "异常（6/6）"
    assert not is_eligible(updated, "2026-10-09")
    done = apply_outcome(
        MoneyRecord(money=True, day="2026-10-09", status=STATUS_PARTIAL, fail=1),
        OUTCOME_FARM_DONE,
        100,
        "2026-10-09",
    )
    assert done.status == STATUS_FARM_DONE
    assert done.fail == 0
    assert not is_eligible(done, "2026-10-09")


def test_restamp_and_midnight() -> None:
    abnormal = apply_outcome(
        MoneyRecord(money=True, day="2026-10-08", status=STATUS_PARTIAL, fail=5, outcome=OUTCOME_PARTIAL),
        OUTCOME_PARTIAL,
        91.0,
        "2026-10-08",
    )
    assert abnormal.status == STATUS_ABNORMAL
    stamped = restamp_to_new_day(abnormal, "2026-10-09")
    assert stamped.status == STATUS_PARTIAL
    assert stamped.fail == 1
    assert stamped.day == "2026-10-09"
    launch = MoneyRecord(
        money=True,
        day="2026-10-08",
        status=STATUS_LAUNCH_FAIL,
        fail=1,
        outcome=OUTCOME_LAUNCH_FAIL,
    )
    stamped_launch = restamp_to_new_day(launch, "2026-10-09")
    assert stamped_launch.status == STATUS_LAUNCH_FAIL
    assert stamped_launch.fail == 1
    records = {
        "busy": MoneyRecord(money=True, day="2026-10-08", status=STATUS_PARTIAL, fail=1, progress=50),
        "idle": MoneyRecord(money=True, day="2026-10-08", status=STATUS_FARM_DONE, fail=0),
    }
    assert reset_idle(records, "2026-10-09", {"busy"})
    assert records["busy"].status == STATUS_PARTIAL
    assert records["idle"].status == STATUS_NONE
    assert records["idle"].day == "2026-10-09"
    same_day = {
        "done": MoneyRecord(money=True, day="2026-10-09", status=STATUS_FARM_DONE, fail=0, progress=100),
    }
    assert not reset_idle(same_day, "2026-10-09", set())
    assert same_day["done"].status == STATUS_FARM_DONE


def main() -> None:
    test_progress_five_full()
    test_progress_partial_and_short_team()
    test_pick_prefers_fewer_runs()
    test_six_failures_become_abnormal()
    test_restamp_and_midnight()
    print("ok")


if __name__ == "__main__":
    main()
