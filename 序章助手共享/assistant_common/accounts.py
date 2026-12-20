#!/usr/bin/env python3
# -*- coding: utf-8 -*-
from __future__ import annotations

import json
import uuid
from dataclasses import asdict, dataclass
from typing import Any

from .config import ACCOUNTS_PATH, DATA_DIR


# 传递挑战：默认只打百人和噩梦百人。水晶、声望、宝石、魔域默认不挑战。
RELAY_DOJO_LAYER_DEFAULT = 31
RELAY_HELL_LAYER_DEFAULT = 2
RELAY_CRYSTAL_DIFF_DEFAULT = 6
RELAY_FAME_DIFF_DEFAULT = 6
RELAY_GEM_DIFF_DEFAULT = 7
RELAY_ILLUSION_DIFF_DEFAULT = 3
RELAY_DOJO_LAYER_MAX = 200
RELAY_HELL_LAYER_MAX = 30
RELAY_CRYSTAL_DIFF_MAX = 7
RELAY_FAME_DIFF_MAX = 7
RELAY_GEM_DIFF_MAX = 7
RELAY_ILLUSION_DIFF_MAX = 3


@dataclass
class AccountProfile:
    id: str
    label: str
    phone: str
    password: str
    note: str = ""
    # 游戏二级安全锁（6 位数字）；空=未配置；仅当游戏内需要验证时交易才因空码失败
    secondary_code: str = ""
    # 传递挑战。旧账号文件没有这些字段时用默认：只打百人 31 层、噩梦 2 层。
    relay_dojo: bool = True
    relay_dojo_layer: int = RELAY_DOJO_LAYER_DEFAULT
    relay_hell: bool = True
    relay_hell_layer: int = RELAY_HELL_LAYER_DEFAULT
    relay_crystal: bool = False
    relay_crystal_diff: int = RELAY_CRYSTAL_DIFF_DEFAULT
    relay_fame: bool = False
    relay_fame_diff: int = RELAY_FAME_DIFF_DEFAULT
    relay_gem: bool = False
    relay_gem_diff: int = RELAY_GEM_DIFF_DEFAULT
    relay_illusion: bool = False
    relay_illusion_diff: int = RELAY_ILLUSION_DIFF_DEFAULT

    def relay_summary(self) -> str:
        parts: list[str] = []
        if self.relay_dojo:
            parts.append(f"百人{self.relay_dojo_layer}")
        if self.relay_hell:
            parts.append(f"噩梦{self.relay_hell_layer}")
        if self.relay_crystal:
            parts.append(f"水晶{self.relay_crystal_diff}")
        if self.relay_fame:
            parts.append(f"声望{self.relay_fame_diff}")
        if self.relay_gem:
            parts.append(f"宝石{self.relay_gem_diff}")
        if self.relay_illusion:
            parts.append(f"魔域{self.relay_illusion_diff}")
        return " ".join(parts) if parts else "不挑战"

    @staticmethod
    def create(
        label: str,
        phone: str,
        password: str,
        note: str = "",
        secondary_code: str = "",
    ) -> AccountProfile:
        code, err = normalize_secondary_code(secondary_code)
        if err:
            raise ValueError(err)
        return AccountProfile(
            id=uuid.uuid4().hex[:12],
            label=label.strip() or phone,
            phone=phone.strip(),
            password=password,
            note=note.strip(),
            secondary_code=code,
        )


def normalize_secondary_code(raw: Any) -> tuple[str, str]:
    """返回 (规范化后的二级码, 错误信息)。空串合法；非空须恰好 6 位数字。"""
    if raw is None:
        return "", ""
    s = str(raw).strip()
    if isinstance(raw, float) and raw == int(raw):
        s = str(int(raw))
    if not s:
        return "", ""
    if len(s) == 6 and s.isdigit():
        return s, ""
    return "", "二级码须为空或 6 位数字"


def _relay_bool(item: dict[str, Any], key: str, default: bool) -> bool:
    if key not in item:
        return default
    raw = item.get(key)
    if isinstance(raw, str):
        return raw.strip().lower() in ("1", "true", "yes", "on")
    return bool(raw)


def _relay_int(item: dict[str, Any], key: str, default: int, lo: int, hi: int) -> int:
    if key not in item or item.get(key) in (None, ""):
        return default
    try:
        n = int(item.get(key))
    except (TypeError, ValueError):
        return default
    if n < lo:
        return lo
    if n > hi:
        return hi
    return n


def _from_dict(item: dict[str, Any]) -> AccountProfile:
    code, _ = normalize_secondary_code(item.get("secondary_code", ""))
    return AccountProfile(
        id=str(item.get("id") or uuid.uuid4().hex[:12]),
        label=str(item.get("label") or item.get("phone") or ""),
        phone=str(item.get("phone") or "").strip(),
        password=str(item.get("password") or ""),
        note=str(item.get("note") or "").strip(),
        secondary_code=code,
        relay_dojo=_relay_bool(item, "relay_dojo", True),
        relay_dojo_layer=_relay_int(
            item, "relay_dojo_layer", RELAY_DOJO_LAYER_DEFAULT, 1, RELAY_DOJO_LAYER_MAX
        ),
        relay_hell=_relay_bool(item, "relay_hell", True),
        relay_hell_layer=_relay_int(
            item, "relay_hell_layer", RELAY_HELL_LAYER_DEFAULT, 1, RELAY_HELL_LAYER_MAX
        ),
        relay_crystal=_relay_bool(item, "relay_crystal", False),
        relay_crystal_diff=_relay_int(
            item, "relay_crystal_diff", RELAY_CRYSTAL_DIFF_DEFAULT, 1, RELAY_CRYSTAL_DIFF_MAX
        ),
        relay_fame=_relay_bool(item, "relay_fame", False),
        relay_fame_diff=_relay_int(
            item, "relay_fame_diff", RELAY_FAME_DIFF_DEFAULT, 1, RELAY_FAME_DIFF_MAX
        ),
        relay_gem=_relay_bool(item, "relay_gem", False),
        relay_gem_diff=_relay_int(
            item, "relay_gem_diff", RELAY_GEM_DIFF_DEFAULT, 1, RELAY_GEM_DIFF_MAX
        ),
        relay_illusion=_relay_bool(item, "relay_illusion", False),
        relay_illusion_diff=_relay_int(
            item, "relay_illusion_diff", RELAY_ILLUSION_DIFF_DEFAULT, 1, RELAY_ILLUSION_DIFF_MAX
        ),
    )


def load_accounts() -> list[AccountProfile]:
    if not ACCOUNTS_PATH.is_file():
        return []
    raw = json.loads(ACCOUNTS_PATH.read_text(encoding="utf-8"))
    return [_from_dict(item) for item in raw.get("accounts", [])]


def save_accounts(accounts: list[AccountProfile]) -> None:
    DATA_DIR.mkdir(parents=True, exist_ok=True)
    payload = {"accounts": [asdict(a) for a in accounts]}
    ACCOUNTS_PATH.write_text(
        json.dumps(payload, ensure_ascii=False, indent=2), encoding="utf-8"
    )


def upsert_account(profile: AccountProfile) -> None:
    code, err = normalize_secondary_code(profile.secondary_code)
    if err:
        raise ValueError(err)
    profile.secondary_code = code
    accounts = load_accounts()
    for i, a in enumerate(accounts):
        if a.id == profile.id:
            accounts[i] = profile
            save_accounts(accounts)
            return
    accounts.append(profile)
    save_accounts(accounts)


def delete_account(account_id: str) -> None:
    save_accounts([a for a in load_accounts() if a.id != account_id])


def find_account_by_phone(phone: str) -> AccountProfile | None:
    key = (phone or "").strip()
    if not key:
        return None
    for a in load_accounts():
        if (a.phone or "").strip() == key:
            return a
    return None
