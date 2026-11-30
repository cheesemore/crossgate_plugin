using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// 中控「分宠」。慎用页。先找超银并重叠站位，再点 (13,13) 的超级银行，等 0.5 秒。
/// 队长把宠物栏 2、3、4、5 号存进超银，同一窗口的其它在线角色按顺序各取一只并设为战斗。
/// 队长再把 1 号宠物设为战斗。出战或骑乘的先改成休息再存。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int PetSplitBattle = 2;
    private const int PetSplitMaxTries = 3;
    private const long PetSplitStepMs = 700;
    private const long PetSplitWaitMs = 8000;

    private const int PetSplitFind = 1;
    private const int PetSplitOpen = 2;
    private const int PetSplitWaitList = 3;
    private const int PetSplitRest = 4;
    private const int PetSplitStore = 5;
    private const int PetSplitWaitGone = 6;
    private const int PetSplitWaitIndex = 7;
    private const int PetSplitTake = 8;
    private const int PetSplitWaitTake = 9;
    private const int PetSplitCaptain = 10;
    private const int PetSplitTalk = 11;
    private const int PetSplitAfterTalk = 12;
    private const int PetSplitBankNpcX = 13;
    private const int PetSplitBankNpcY = 13;
    private const long PetSplitTalkWaitMs = 500;

    private static bool _petSplitActive;
    private static int _petSplitPhase;
    private static string _petSplitNote = "";
    private static long _petSplitSinceMs;
    private static long _petSplitDelayUntilMs;
    private static int _petSplitTries;
    private static string _petSplitCaptain = "";
    private static List<int> _petSplitSlots;
    private static int _petSplitSlotPos;
    private static List<int> _petSplitBankBefore;
    private static List<int> _petSplitStored;
    private static List<string> _petSplitOthers;
    private static int _petSplitOtherPos;
    private static List<int> _petSplitTakerBefore;
    private static int _petSplitTaken;

    /// <summary>中控「分宠」。成功以「已启动」开头。非队长立刻结束。</summary>
    public static string TryStartPetSplitFromControl()
    {
        if (!EnablePrivatePetSplit)
        {
            SetControlResult(false, "未开放");
            return "未开放";
        }

        if (_petSplitActive)
        {
            return "分宠已在运行";
        }

        if (!IsLocalCaptain())
        {
            SetControlResult(true, "队员跟随");
            return "已启动 队员跟随";
        }

        if (_floraHealActive || _dojoRunActive || _dojoHellActive || _fullScriptActive
            || _brawlSignActive || _moneyFarmActive || _crystalChallengeActive
            || _saveGoldActive || _coinExActive || _brownActive || _escortActive || _relicActive || _chongyangActive
            || _hangNavActive || _sellStoneActive || _baptismReadyActive)
        {
            SetControlResult(false, "请先停其它脚本");
            return "请先停其它脚本";
        }

        if (GetEncounterStatus() != 0)
        {
            TrySendLocalAutoBattle("停止挂机");
        }

        _petSplitActive = true;
        _petSplitCaptain = GetMainPlayerUidSafe();
        _petSplitSlots = new List<int>();
        _petSplitStored = new List<int>();
        _petSplitOthers = new List<string>();
        _petSplitSlotPos = 0;
        _petSplitOtherPos = 0;
        _petSplitTaken = 0;
        _petSplitTries = 0;
        _petSplitDelayUntilMs = 0;
        BeginFindSuperBank();
        PetSplitEnter(PetSplitFind, "找超银");
        SetControlResult(false, "进行中 分宠");
        Tip("分宠：找超银");
        WriteLog("pet-split start");
        return "已启动";
    }

    private static void PetSplitEnter(int phase, string note)
    {
        _petSplitPhase = phase;
        _petSplitNote = note ?? "";
        _petSplitSinceMs = NowMs();
        _petSplitTries = 0;
        RefreshScriptRunStatus();
    }

    private static void StopPetSplit(string reason, bool success)
    {
        CancelFindSuperBank();
        try
        {
            TryDismissBankUiAfterStore();
        }
        catch
        {
            // ignore
        }

        _petSplitActive = false;
        _petSplitPhase = 0;
        _petSplitNote = reason ?? "";
        SetControlResult(success, "分宠 " + _petSplitNote);
        Tip((success ? "分宠成功：" : "分宠失败：") + _petSplitNote);
        WriteLog("pet-split stop ok=" + success + " " + _petSplitNote);
        RefreshScriptRunStatus();
    }

    private static void TickPetSplit()
    {
        if (!_petSplitActive)
        {
            return;
        }

        var now = NowMs();
        if (_petSplitDelayUntilMs > 0 && now < _petSplitDelayUntilMs)
        {
            return;
        }

        _petSplitDelayUntilMs = 0;
        if (IsInBattleNow() && _petSplitPhase != PetSplitFind)
        {
            _petSplitNote = "战斗中，等出战";
            RefreshScriptRunStatus();
            return;
        }

        switch (_petSplitPhase)
        {
            case PetSplitFind:
                TickFindSuperBank();
                _petSplitNote = "找超银 " + FindSuperBankNote();
                if (FindSuperBankRunning())
                {
                    break;
                }

                if (!FindSuperBankOk())
                {
                    StopPetSplit(string.IsNullOrEmpty(FindSuperBankFail()) ? "找超银失败" : FindSuperBankFail(), false);
                    return;
                }

                PetSplitEnter(PetSplitTalk, "对话超级银行");
                break;

            case PetSplitTalk:
                if (!TryLookNpcByNameNear(SaveGoldNpcName, PetSplitBankNpcX, PetSplitBankNpcY))
                {
                    _petSplitTries++;
                    if (_petSplitTries >= PetSplitMaxTries)
                    {
                        StopPetSplit("没找到超级银行", false);
                        return;
                    }

                    _petSplitNote = "再点超级银行 " + _petSplitTries + "/" + PetSplitMaxTries;
                    _petSplitDelayUntilMs = now + PetSplitTalkWaitMs;
                    break;
                }

                _petSplitDelayUntilMs = now + PetSplitTalkWaitMs;
                PetSplitEnter(PetSplitAfterTalk, "已点超级银行，等0.5秒");
                break;

            case PetSplitAfterTalk:
                if (!PetSplitPrepareQueues())
                {
                    return;
                }

                PetSplitEnter(PetSplitOpen, "开超银");
                PetSplitOpenBank();
                break;

            case PetSplitOpen:
                PetSplitOpenBank();
                PetSplitEnter(PetSplitWaitList, "等超银列表");
                break;

            case PetSplitWaitList:
                TrySwitchPetStorageToAccountTab();
                if (!PetStorageAccountListLooksReady())
                {
                    if (now - _petSplitSinceMs < PetSplitWaitMs)
                    {
                        _petSplitNote = "等超银列表";
                        break;
                    }

                    _petSplitTries++;
                    if (_petSplitTries >= PetSplitMaxTries)
                    {
                        StopPetSplit("超银列表没打开", false);
                        return;
                    }

                    PetSplitOpenBank();
                    _petSplitSinceMs = now;
                    _petSplitNote = "重开超银 " + _petSplitTries + "/" + PetSplitMaxTries;
                    break;
                }

                PetSplitEnter(PetSplitRest, "准备存第" + PetSplitSlotLabel() + "只");
                break;

            case PetSplitRest:
                PetSplitRestCurrent(now);
                break;

            case PetSplitStore:
                PetSplitSendStore();
                break;

            case PetSplitWaitGone:
                PetSplitPollGone(now);
                break;

            case PetSplitWaitIndex:
                PetSplitPollIndex(now);
                break;

            case PetSplitTake:
                PetSplitSendTake();
                break;

            case PetSplitWaitTake:
                PetSplitPollTake(now);
                break;

            case PetSplitCaptain:
                PetSplitSetCaptainBattle();
                break;
        }

        RefreshScriptRunStatus();
    }

    private static bool PetSplitPrepareQueues()
    {
        _petSplitCaptain = GetMainPlayerUidSafe();
        if (string.IsNullOrEmpty(_petSplitCaptain))
        {
            StopPetSplit("没有队长", false);
            return false;
        }

        int status;
        if (!PetSplitSlotAlive(_petSplitCaptain, 0, out status))
        {
            StopPetSplit("队长没有1号宠物", false);
            return false;
        }

        _petSplitSlots = new List<int>();
        for (var slot = 1; slot <= 4; slot++)
        {
            if (PetSplitSlotAlive(_petSplitCaptain, slot, out status))
            {
                _petSplitSlots.Add(slot);
            }
        }

        if (_petSplitSlots.Count == 0)
        {
            StopPetSplit("队长2到5号没有宠物", false);
            return false;
        }

        _petSplitOthers = new List<string>();
        var uids = CollectTeamOrMultiUids();
        for (var i = 0; i < uids.Count; i++)
        {
            if (!string.IsNullOrEmpty(uids[i]) && uids[i] != _petSplitCaptain)
            {
                _petSplitOthers.Add(uids[i]);
            }
        }

        if (_petSplitOthers.Count == 0)
        {
            StopPetSplit("没有其它在线角色", false);
            return false;
        }

        if (_petSplitOthers.Count < _petSplitSlots.Count)
        {
            _petSplitSlots.RemoveRange(_petSplitOthers.Count, _petSplitSlots.Count - _petSplitOthers.Count);
        }

        _petSplitSlotPos = 0;
        _petSplitOtherPos = 0;
        _petSplitStored = new List<int>();
        _petSplitTaken = 0;
        WriteLog("pet-split queue slots=" + _petSplitSlots.Count + " others=" + _petSplitOthers.Count);
        return true;
    }

    private static string PetSplitSlotLabel()
    {
        if (_petSplitSlots == null || _petSplitSlotPos < 0 || _petSplitSlotPos >= _petSplitSlots.Count)
        {
            return "?";
        }

        return (_petSplitSlots[_petSplitSlotPos] + 1).ToString();
    }

    private static void PetSplitOpenBank()
    {
        TryDismissBankUiAfterStore();
        TryOpenRemoteAccountPetBank(_petSplitCaptain);
        _lastPetStorageAccountTabMs = 0;
    }

    private static void PetSplitRestCurrent(long now)
    {
        if (_petSplitSlotPos >= _petSplitSlots.Count)
        {
            PetSplitEnter(PetSplitTake, "开始取出");
            return;
        }

        var slot = _petSplitSlots[_petSplitSlotPos];
        int status;
        if (!PetSplitSlotAlive(_petSplitCaptain, slot, out status))
        {
            _petSplitSlotPos++;
            return;
        }

        if (status != PetStatusRest)
        {
            if (_petSplitTries >= PetSplitMaxTries)
            {
                StopPetSplit("第" + (slot + 1) + "只还不能存", false);
                return;
            }

            if (!PetSplitSetStatus(_petSplitCaptain, slot, PetStatusRest))
            {
                StopPetSplit("第" + (slot + 1) + "只改休息失败", false);
                return;
            }

            _petSplitNote = "第" + (slot + 1) + "只改休息";
            _petSplitDelayUntilMs = now + PetSplitStepMs;
            _petSplitTries++;
            return;
        }

        _petSplitTries = 0;
        PetSplitEnter(PetSplitStore, "存第" + (slot + 1) + "只");
    }

    private static void PetSplitSendStore()
    {
        var slot = _petSplitSlots[_petSplitSlotPos];
        List<int> before;
        if (!TryListAccountPetIndexes(out before))
        {
            StopPetSplit("存之前没读到超银列表", false);
            return;
        }

        _petSplitBankBefore = before;
        var sendIndex = PetSplitSendIndex(_petSplitCaptain, slot);
        if (sendIndex < 0 || !TrySendBankPet(true, _petSplitCaptain, "存宠物", sendIndex))
        {
            StopPetSplit("存第" + (slot + 1) + "只发包失败", false);
            return;
        }

        PetSplitEnter(PetSplitWaitGone, "等第" + (slot + 1) + "只离开身上");
        WriteLog("pet-split store slot=" + slot + " index=" + sendIndex);
    }

    private static void PetSplitPollGone(long now)
    {
        var slot = _petSplitSlots[_petSplitSlotPos];
        int status;
        if (!PetSplitSlotAlive(_petSplitCaptain, slot, out status))
        {
            PetSplitOpenBank();
            PetSplitEnter(PetSplitWaitIndex, "等超银出现第" + (slot + 1) + "只");
            return;
        }

        if (now - _petSplitSinceMs < PetSplitWaitMs)
        {
            _petSplitNote = "等第" + (slot + 1) + "只存入";
            return;
        }

        _petSplitTries++;
        if (_petSplitTries >= PetSplitMaxTries)
        {
            StopPetSplit("第" + (slot + 1) + "只没有存进去", false);
            return;
        }

        _petSplitPhase = PetSplitStore;
        _petSplitSinceMs = now;
        _petSplitNote = "重存第" + (slot + 1) + "只";
    }

    private static void PetSplitPollIndex(long now)
    {
        TrySwitchPetStorageToAccountTab();
        List<int> nowIndexes;
        if (PetStorageAccountListLooksReady() && TryListAccountPetIndexes(out nowIndexes))
        {
            var fresh = -1;
            for (var i = 0; i < nowIndexes.Count; i++)
            {
                if (_petSplitBankBefore == null || !_petSplitBankBefore.Contains(nowIndexes[i]))
                {
                    fresh = nowIndexes[i];
                    break;
                }
            }

            if (fresh >= 0)
            {
                _petSplitStored.Add(fresh);
                _petSplitSlotPos++;
                _petSplitNote = "已存" + _petSplitStored.Count + "/" + _petSplitSlots.Count;
                PetSplitEnter(PetSplitRest, _petSplitNote);
                return;
            }
        }

        if (now - _petSplitSinceMs < PetSplitWaitMs)
        {
            _petSplitNote = "等超银列表刷新";
            return;
        }

        _petSplitTries++;
        if (_petSplitTries >= PetSplitMaxTries)
        {
            StopPetSplit("存入后没在超银看到新宠物", false);
            return;
        }

        PetSplitOpenBank();
        _petSplitSinceMs = now;
    }

    private static void PetSplitSendTake()
    {
        if (_petSplitOtherPos >= _petSplitStored.Count || _petSplitOtherPos >= _petSplitOthers.Count)
        {
            PetSplitEnter(PetSplitCaptain, "队长1号设为战斗");
            return;
        }

        var uid = _petSplitOthers[_petSplitOtherPos];
        var bankIndex = _petSplitStored[_petSplitOtherPos];
        _petSplitTakerBefore = PetSplitOccupiedSlots(uid);
        if (!TrySendBankPet(true, uid, "取宠物", bankIndex))
        {
            StopPetSplit("第" + (_petSplitOtherPos + 2) + "个号取宠发包失败", false);
            return;
        }

        PetSplitEnter(PetSplitWaitTake, "等第" + (_petSplitOtherPos + 2) + "个号取到");
        WriteLog("pet-split take uid尾" + TailUid(uid) + " bank=" + bankIndex);
    }

    private static void PetSplitPollTake(long now)
    {
        var uid = _petSplitOthers[_petSplitOtherPos];
        var arrived = PetSplitNewSlot(uid, _petSplitTakerBefore);
        if (arrived >= 0)
        {
            if (!PetSplitSetStatus(uid, arrived, PetSplitBattle))
            {
                StopPetSplit("取出后设战斗失败", false);
                return;
            }

            _petSplitTaken++;
            _petSplitOtherPos++;
            _petSplitNote = "已取出并出战 " + _petSplitTaken + "/" + _petSplitStored.Count;
            _petSplitDelayUntilMs = now + PetSplitStepMs;
            PetSplitEnter(PetSplitTake, _petSplitNote);
            return;
        }

        if (now - _petSplitSinceMs < PetSplitWaitMs)
        {
            _petSplitNote = "等取宠入包 " + (_petSplitOtherPos + 1) + "/" + _petSplitStored.Count;
            return;
        }

        _petSplitTries++;
        if (_petSplitTries >= PetSplitMaxTries)
        {
            StopPetSplit("第" + (_petSplitOtherPos + 2) + "个号没有取到宠物", false);
            return;
        }

        _petSplitPhase = PetSplitTake;
        _petSplitSinceMs = now;
        _petSplitNote = "重取";
    }

    private static void PetSplitSetCaptainBattle()
    {
        int status;
        if (!PetSplitSlotAlive(_petSplitCaptain, 0, out status))
        {
            StopPetSplit("队长1号宠物不在了", false);
            return;
        }

        if (status != PetSplitBattle && !PetSplitSetStatus(_petSplitCaptain, 0, PetSplitBattle))
        {
            StopPetSplit("队长1号设战斗失败", false);
            return;
        }

        StopPetSplit("已分" + _petSplitTaken + "只，队长1号已出战", true);
    }

    private static bool PetSplitSlotAlive(string uid, int slot, out int status)
    {
        status = -1;
        var pets = GetPetListByUid(uid);
        if (pets == null || slot < 0 || slot >= pets.Count)
        {
            return false;
        }

        var pet = pets[slot];
        if (pet == null || Convert.ToInt32(GetMember(pet, "useFlag") ?? 0) != 1)
        {
            return false;
        }

        var data = GetMember(pet, "data");
        if (data != null)
        {
            status = Convert.ToInt32(GetMember(data, "DepartureBattleStatus") ?? -1);
        }

        return true;
    }

    private static int PetSplitSendIndex(string uid, int slot)
    {
        var pets = GetPetListByUid(uid);
        if (pets == null || slot < 0 || slot >= pets.Count || pets[slot] == null)
        {
            return -1;
        }

        var data = GetMember(pets[slot], "data");
        if (data == null)
        {
            return slot;
        }

        return Convert.ToInt32(GetMember(data, "Index") ?? slot);
    }

    private static List<int> PetSplitOccupiedSlots(string uid)
    {
        var list = new List<int>();
        for (var i = 0; i < 5; i++)
        {
            int status;
            if (PetSplitSlotAlive(uid, i, out status))
            {
                list.Add(i);
            }
        }

        return list;
    }

    private static int PetSplitNewSlot(string uid, List<int> before)
    {
        for (var i = 0; i < 5; i++)
        {
            int status;
            if (!PetSplitSlotAlive(uid, i, out status))
            {
                continue;
            }

            if (before == null || !before.Contains(i))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool PetSplitSetStatus(string uid, int slot, int type)
    {
        try
        {
            var petMgr = GetManagerInstance("PetManager");
            var change = petMgr?.GetType().GetMethod(
                "ChangePetStatus",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(int), typeof(int) },
                null);
            if (petMgr == null || change == null)
            {
                return false;
            }

            change.Invoke(petMgr, new object[] { uid, slot, type });
            WriteLog("pet-split status uid尾" + TailUid(uid) + " slot=" + slot + " type=" + type);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("pet-split status EX " + RootMessage(ex));
            return false;
        }
    }

    private static bool TryListAccountPetIndexes(out List<int> indexes)
    {
        indexes = new List<int>();
        var raw = GetOpenBankRawList(true);
        if (raw == null)
        {
            return false;
        }

        for (var i = 0; i < raw.Count; i++)
        {
            var entry = raw[i];
            if (entry == null)
            {
                continue;
            }

            var idx = Convert.ToInt32(GetMember(entry, "Index") ?? -1);
            if (idx >= 0)
            {
                indexes.Add(idx);
            }
        }

        return true;
    }
}
