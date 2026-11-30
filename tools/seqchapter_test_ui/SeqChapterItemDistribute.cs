using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// 中控「道具分发」：和道具传递相反。队长把背包里名含关键字的道具经超银交给队员。
/// 一次正好 4 件，按格子分，每件占 1 格。队长不足 4 件，或队员不足 4 人，一开始就失败。
/// 勾选使用时，队员领到后 SendUseItem 一次；宝箱要点确定。装备换装后格子不一定变少。
/// 使用失败不打断，继续下一名队员。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int ItemDistCount = 4;
    private const long ItemDistWaitMs = 1200;
    private const long ItemDistBankWaitMs = 8000;
    private const int ItemDistMaxTries = 3;
    private const long ItemDistUseWaitMs = 3500;
    private const long ItemDistUseCapMs = 5000;
    private const long ItemDistConfirmGapMs = 800;
    private const long ItemDistConfirmHoldMs = 1000;

    private const int ItemDistPhaseOpen = 1;
    private const int ItemDistPhaseWaitBank = 2;
    private const int ItemDistPhaseWaitStore = 3;
    private const int ItemDistPhaseWaitTake = 4;
    private const int ItemDistPhaseWaitUse = 5;

    private static bool _itemDistActive;
    private static bool _itemDistUse;
    private static string _itemDistKeyword = "";
    private static int _itemDistPhase;
    private static long _itemDistSinceMs;
    private static string _itemDistNote = "";
    private static List<string> _itemDistMembers;
    private static List<int> _itemDistSlots;
    private static int _itemDistMember;
    private static int _itemDistBagIndex = -1;
    private static int _itemDistBankIndex = -1;
    private static int _itemDistExpectPile;
    private static int _itemDistStoreTries;
    private static int _itemDistTakeTries;
    private static HashSet<int> _itemDistBankBefore;
    private static HashSet<int> _itemDistMemberBefore;
    private static long _itemDistUseSentMs;
    private static long _itemDistConfirmAtMs;
    private static int _itemDistUseTries;
    private static bool _itemDistUseSent;

    public static string TryStartItemDistributeFromControl(string keyword, bool useAfter)
    {
        keyword = (keyword ?? "").Trim();
        if (string.IsNullOrEmpty(keyword))
        {
            SetControlResult(false, "道具分发 请填写道具名");
            return "请填写道具名";
        }

        if (_itemDistActive)
        {
            SetControlResult(false, "道具分发已在运行");
            return "道具分发已在运行";
        }

        if (_dojoRunActive || _dojoHellActive || _floraHealActive || _banshanTestActive
            || _warpWaitActive || _wildExActive || _fullScriptActive || _brawlSignActive
            || _crystalChallengeActive || _moneyFarmActive || _saveGoldActive || _coinExActive
            || _junkDropActive || _openBookActive || _enchantStoneActive
            || _gem6Active || _petPipeActive || _namedItemActive)
        {
            SetControlResult(false, "道具分发 请先停其它脚本");
            return "请先停其它脚本";
        }

        if (!IsLocalCaptain())
        {
            SetControlResult(false, "道具分发 请在队长客户端运行");
            return "请在队长客户端运行";
        }

        if (IsInBattleNow())
        {
            SetControlResult(false, "道具分发 战斗中不能分发");
            return "战斗中不能分发";
        }

        if (GetEncounterStatus() != 0)
        {
            SetControlResult(false, "道具分发 遇敌中不能分发");
            return "遇敌中不能分发";
        }

        var cap = GetCaptainUid();
        if (string.IsNullOrEmpty(cap))
        {
            SetControlResult(false, "道具分发 无队长");
            return "无队长";
        }

        var slots = CollectBagIndexesByKeyword(cap, keyword);
        if (slots == null || slots.Count < ItemDistCount)
        {
            var n = slots != null ? slots.Count : 0;
            var err = "队长「" + keyword + "」不足4件，现有" + n + "件";
            SetControlResult(false, "道具分发 " + err);
            return err;
        }

        var members = ItemDistPickMembers(cap);
        if (members.Count < ItemDistCount)
        {
            var err = "队员不足4人，现有" + members.Count + "人";
            SetControlResult(false, "道具分发 " + err);
            return err;
        }

        for (var i = 0; i < ItemDistCount; i++)
        {
            if (IsOpenBookBagFull(members[i]))
            {
                var err = "队员背包已满（尾" + TailUid(members[i]) + "）";
                SetControlResult(false, "道具分发 " + err);
                return err;
            }
        }

        StopTaskNavigation(false);
        _itemDistActive = true;
        _itemDistUse = useAfter;
        _itemDistKeyword = keyword;
        _itemDistPhase = ItemDistPhaseOpen;
        _itemDistSinceMs = NowMs();
        _itemDistNote = "开超银";
        _itemDistMembers = members;
        _itemDistSlots = slots.GetRange(0, ItemDistCount);
        _itemDistMember = 0;
        _itemDistBagIndex = -1;
        _itemDistBankIndex = -1;
        _itemDistExpectPile = 0;
        _itemDistStoreTries = 0;
        _itemDistTakeTries = 0;
        _itemDistBankBefore = new HashSet<int>();
        _itemDistMemberBefore = new HashSet<int>();
        _itemDistUseSentMs = 0;
        _itemDistConfirmAtMs = 0;
        _itemDistUseTries = 0;
        _itemDistUseSent = false;
        ClearAccountBankItemCache();
        Tip("道具分发开始：" + keyword + (useAfter ? "，收到后使用" : ""));
        WriteLog("item-dist start kw=" + keyword + " use=" + useAfter
                 + " slots=" + string.Join(",", _itemDistSlots.ToArray())
                 + " members=" + string.Join(",", members.ToArray()));
        SetControlResult(false, "进行中 道具分发");
        RefreshScriptTabIfVisible();
        RefreshScriptRunStatus();
        return "已启动";
    }

    private static void TickItemDistribute()
    {
        if (!_itemDistActive)
        {
            return;
        }

        try
        {
            var now = NowMs();
            if (IsInBattleNow())
            {
                StopItemDistribute("战斗中", false);
                return;
            }

            if (GetEncounterStatus() != 0)
            {
                StopItemDistribute("遇敌中", false);
                return;
            }

            var cap = GetCaptainUid();
            if (string.IsNullOrEmpty(cap))
            {
                StopItemDistribute("无队长", false);
                return;
            }

            switch (_itemDistPhase)
            {
                case ItemDistPhaseOpen:
                    TickItemDistOpen(cap, now);
                    break;
                case ItemDistPhaseWaitBank:
                    TickItemDistWaitBank(cap, now);
                    break;
                case ItemDistPhaseWaitStore:
                    TickItemDistWaitStore(cap, now);
                    break;
                case ItemDistPhaseWaitTake:
                    TickItemDistWaitTake(now);
                    break;
                case ItemDistPhaseWaitUse:
                    TickItemDistWaitUse(cap, now);
                    break;
                default:
                    StopItemDistribute("未知阶段", false);
                    break;
            }
        }
        catch (Exception ex)
        {
            WriteLog("TickItemDistribute EX " + RootMessage(ex));
            StopItemDistribute("异常: " + RootMessage(ex), false);
        }
    }

    private static void StopItemDistribute(string reason, bool success)
    {
        if (!_itemDistActive && _itemDistPhase == 0)
        {
            return;
        }

        var cap = GetCaptainUid();
        if (!string.IsNullOrEmpty(cap))
        {
            try
            {
                TryDismissItemBankAfterStore(cap);
            }
            catch
            {
                // ignore
            }

            ItemDistSelect(cap);
        }

        _itemDistActive = false;
        _itemDistPhase = 0;
        _itemDistNote = reason ?? "";
        var note = reason ?? "";
        if (_itemDistUse)
        {
            note = note + " 使用尝试" + _itemDistUseTries + "次";
        }

        var title = "道具分发";
        SetControlResult(success, title + " " + note);
        Tip((success ? title + "成功：" : title + "失败：") + note);
        WriteLog("item-dist stop ok=" + success + " " + note
                 + " member=" + _itemDistMember + " useTries=" + _itemDistUseTries);
        RefreshScriptTabIfVisible();
        RefreshScriptRunStatus();
    }

    private static void TickItemDistOpen(string cap, long now)
    {
        ClearAccountBankItemCache();
        TryOpenRemoteAccountItemBank(cap);
        _itemDistPhase = ItemDistPhaseWaitBank;
        _itemDistSinceMs = now;
        _itemDistNote = "等超银回包";
        RefreshScriptRunStatus();
    }

    private static void TickItemDistWaitBank(string cap, long now)
    {
        IList update;
        if (TryGetAccountBankUpdateItems(out update))
        {
            if (!AccountBankHasEmptySlot(update))
            {
                StopItemDistribute("超银没有空位", false);
                return;
            }

            ItemDistBeginStore(cap, update);
            return;
        }

        if (now - _itemDistSinceMs > ItemDistBankWaitMs)
        {
            StopItemDistribute("超银回包超时", false);
            return;
        }

        if ((now - _itemDistSinceMs) >= 1500
            && ((now - _itemDistSinceMs) / 1500) != ((now - _itemDistSinceMs - 50) / 1500))
        {
            TryOpenRemoteAccountItemBank(cap);
        }

        _itemDistNote = "等超银回包 " + ((now - _itemDistSinceMs) / 1000) + "s";
        RefreshScriptRunStatus();
    }

    private static void ItemDistBeginStore(string cap, IList update)
    {
        if (_itemDistMember >= ItemDistCount)
        {
            StopItemDistribute("完成 4件", true);
            return;
        }

        if (_itemDistSlots == null || _itemDistMember >= _itemDistSlots.Count
            || _itemDistMembers == null || _itemDistMember >= _itemDistMembers.Count)
        {
            StopItemDistribute("分发名单丢了", false);
            return;
        }

        var bagIndex = _itemDistSlots[_itemDistMember];
        if (!ItemDistBagIndexStill(cap, bagIndex))
        {
            StopItemDistribute("队长第" + (_itemDistMember + 1) + "件不在了 格" + bagIndex, false);
            return;
        }

        _itemDistBankBefore = ItemDistMatchingBankIndexes(update);
        _itemDistBagIndex = bagIndex;
        _itemDistBankIndex = -1;
        _itemDistStoreTries = 0;
        _itemDistTakeTries = 0;
        _itemDistUseSent = false;
        ItemDistSendStore(cap, bagIndex, 1);
    }

    private static void ItemDistSendStore(string cap, int bagIndex, int tryNo)
    {
        if (tryNo < 1)
        {
            tryNo = 1;
        }

        TryOpenRemoteAccountItemBank(cap);
        if (!TrySendAccountBankPutItems(cap, new List<int> { bagIndex }))
        {
            StopItemDistribute("存入发包失败", false);
            return;
        }

        _itemDistStoreTries = tryNo;
        _itemDistPhase = ItemDistPhaseWaitStore;
        _itemDistSinceMs = NowMs();
        _itemDistNote = "队长存 格" + bagIndex
                        + " 给队员" + (_itemDistMember + 1) + "/4"
                        + " 第" + tryNo + "/" + ItemDistMaxTries + "次";
        WriteLog("item-dist store idx=" + bagIndex + " try=" + tryNo
                 + " member=" + (_itemDistMember + 1));
        RefreshScriptRunStatus();
    }

    private static void TickItemDistWaitStore(string cap, long now)
    {
        if (!ItemDistBagIndexStill(cap, _itemDistBagIndex))
        {
            ClearAccountBankItemCache();
            TryOpenRemoteAccountItemBank(cap);
            _itemDistBankIndex = -1;
            _itemDistPhase = ItemDistPhaseWaitTake;
            _itemDistSinceMs = now;
            _itemDistNote = "已存，队员" + (_itemDistMember + 1) + "领取";
            RefreshScriptRunStatus();
            return;
        }

        if (now - _itemDistSinceMs < ItemDistWaitMs)
        {
            return;
        }

        if (_itemDistStoreTries >= ItemDistMaxTries)
        {
            StopItemDistribute("存入失败超过" + ItemDistMaxTries + "次 格" + _itemDistBagIndex, false);
            return;
        }

        ItemDistSendStore(cap, _itemDistBagIndex, _itemDistStoreTries + 1);
    }

    private static void TickItemDistWaitTake(long now)
    {
        if (_itemDistMembers == null || _itemDistMember >= _itemDistMembers.Count)
        {
            StopItemDistribute("分发名单丢了", false);
            return;
        }

        var member = _itemDistMembers[_itemDistMember];
        var cap = GetCaptainUid();
        IList update;
        if (!TryGetAccountBankUpdateItems(out update))
        {
            if (now - _itemDistSinceMs > ItemDistBankWaitMs)
            {
                StopItemDistribute("取出时超银无回包", false);
                return;
            }

            if (ItemDistRetryEdge(now))
            {
                if (!string.IsNullOrEmpty(cap))
                {
                    TryOpenRemoteAccountItemBank(cap);
                }
            }

            return;
        }

        if (_itemDistBankIndex < 0)
        {
            int bankIndex;
            int pile;
            if (!ItemDistFindFreshBank(update, _itemDistBankBefore, out bankIndex, out pile))
            {
                if (now - _itemDistSinceMs > ItemDistBankWaitMs)
                {
                    StopItemDistribute("存入后超银没有新的「" + _itemDistKeyword + "」", false);
                    return;
                }

                if (ItemDistRetryEdge(now))
                {
                    ClearAccountBankItemCache();
                    if (!string.IsNullOrEmpty(cap))
                    {
                        TryOpenRemoteAccountItemBank(cap);
                    }
                }

                return;
            }

            if (IsOpenBookBagFull(member))
            {
                StopItemDistribute("队员背包已满（尾" + TailUid(member) + "）", false);
                return;
            }

            ItemDistSendTake(member, bankIndex, pile, 1);
            return;
        }

        if (!ItemDistBankHas(update, _itemDistBankIndex))
        {
            ItemDistAfterTake(member, now);
            return;
        }

        if (now - _itemDistSinceMs < ItemDistWaitMs)
        {
            return;
        }

        if (IsOpenBookBagFull(member))
        {
            StopItemDistribute("队员背包已满（尾" + TailUid(member) + "）", false);
            return;
        }

        if (_itemDistTakeTries >= ItemDistMaxTries)
        {
            StopItemDistribute(
                "取出失败超过" + ItemDistMaxTries + "次 仓格" + _itemDistBankIndex, false);
            return;
        }

        ItemDistSendTake(member, _itemDistBankIndex, _itemDistExpectPile, _itemDistTakeTries + 1);
    }

    private static void ItemDistSendTake(string member, int bankIndex, int pile, int tryNo)
    {
        if (pile < 1)
        {
            pile = 1;
        }

        if (tryNo < 1)
        {
            tryNo = 1;
        }

        if (tryNo == 1)
        {
            _itemDistMemberBefore = ItemDistBagIndexSet(member);
        }

        TryOpenRemoteAccountItemBank(member);
        if (!TrySendAccountBankTakeNum(member, bankIndex, pile))
        {
            StopItemDistribute("取出发包失败", false);
            return;
        }

        _itemDistBankIndex = bankIndex;
        _itemDistExpectPile = pile;
        _itemDistTakeTries = tryNo;
        _itemDistPhase = ItemDistPhaseWaitTake;
        _itemDistSinceMs = NowMs();
        _itemDistNote = "队员" + (_itemDistMember + 1) + "取 仓格" + bankIndex
                        + " 第" + tryNo + "/" + ItemDistMaxTries + "次";
        WriteLog("item-dist take uid尾" + TailUid(member) + " idx=" + bankIndex
                 + " pile=" + pile + " try=" + tryNo);
        RefreshScriptRunStatus();
    }

    private static void ItemDistAfterTake(string member, long now)
    {
        _itemDistBankIndex = -1;
        _itemDistExpectPile = 0;
        _itemDistTakeTries = 0;
        if (!_itemDistUse)
        {
            ItemDistNextMember(now);
            return;
        }

        if (_itemDistUseSent)
        {
            ItemDistNextMember(now);
            return;
        }

        int fresh;
        if (!ItemDistFindFreshBag(member, _itemDistMemberBefore, out fresh))
        {
            WriteLog("item-dist use skip 未找到刚领到的道具 uid尾" + TailUid(member));
            ItemDistNextMember(now);
            return;
        }

        if (!ItemDistSendUse(member, fresh))
        {
            WriteLog("item-dist use send fail uid尾" + TailUid(member) + " idx=" + fresh);
            ItemDistNextMember(now);
            return;
        }

        _itemDistUseSent = true;
        _itemDistUseTries++;
        _itemDistUseSentMs = now;
        _itemDistConfirmAtMs = 0;
        _itemDistPhase = ItemDistPhaseWaitUse;
        _itemDistNote = "队员" + (_itemDistMember + 1) + "使用 格" + fresh;
        WriteLog("item-dist use uid尾" + TailUid(member) + " idx=" + fresh);
        RefreshScriptRunStatus();
    }

    private static void TickItemDistWaitUse(string cap, long now)
    {
        if (NamedItemConfirmOpen() && now - _itemDistConfirmAtMs >= ItemDistConfirmGapMs)
        {
            if (NamedItemTryConfirm())
            {
                _itemDistConfirmAtMs = now;
                _itemDistNote = "队员" + (_itemDistMember + 1) + "已点确定";
                RefreshScriptRunStatus();
            }
        }

        var waited = now - _itemDistUseSentMs;
        if (waited < ItemDistUseWaitMs)
        {
            return;
        }

        if (_itemDistConfirmAtMs > 0
            && now - _itemDistConfirmAtMs < ItemDistConfirmHoldMs
            && waited < ItemDistUseCapMs)
        {
            return;
        }

        ItemDistSelect(cap);
        ItemDistNextMember(now);
    }

    private static void ItemDistNextMember(long now)
    {
        _itemDistMember++;
        _itemDistUseSent = false;
        _itemDistBankIndex = -1;
        if (_itemDistMember >= ItemDistCount)
        {
            StopItemDistribute("完成 4件", true);
            return;
        }

        var cap = GetCaptainUid();
        if (string.IsNullOrEmpty(cap))
        {
            StopItemDistribute("无队长", false);
            return;
        }

        ItemDistSelect(cap);
        ClearAccountBankItemCache();
        TryOpenRemoteAccountItemBank(cap);
        _itemDistPhase = ItemDistPhaseWaitBank;
        _itemDistSinceMs = now;
        _itemDistNote = "下一件 队员" + (_itemDistMember + 1) + "/4";
        RefreshScriptRunStatus();
    }

    private static bool ItemDistSendUse(string uid, int index)
    {
        ItemDistSelect(uid);
        var itemMgr = GetManagerInstance("ItemManager");
        if (itemMgr == null)
        {
            return false;
        }

        MethodInfo use = null;
        foreach (var m in itemMgr.GetType().GetMethods(
                     BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (m.Name != "SendUseItem")
            {
                continue;
            }

            var ps = m.GetParameters();
            if (ps.Length >= 4
                && ps[0].ParameterType == typeof(int)
                && ps[3].ParameterType == typeof(string))
            {
                use = m;
                break;
            }
        }

        if (use == null)
        {
            return false;
        }

        var x = 0;
        var y = 0;
        TryGetPlayerXY(out x, out y);
        var psUse = use.GetParameters();
        if (psUse.Length >= 7)
        {
            use.Invoke(itemMgr, new object[] { x, y, index, uid, 0, -1, 1 });
        }
        else
        {
            use.Invoke(itemMgr, new object[] { x, y, index, uid });
        }

        return true;
    }

    private static bool ItemDistRetryEdge(long now)
    {
        var elapsed = now - _itemDistSinceMs;
        return elapsed >= 1500 && (elapsed / 1500) != ((elapsed - 50) / 1500);
    }

    private static void ItemDistSelect(string uid)
    {
        if (string.IsNullOrEmpty(uid))
        {
            return;
        }

        try
        {
            SetStaticMember("PlayerDataHolder", "SelectPlayerUid", uid);
        }
        catch
        {
            // ignore
        }
    }

    private static List<string> ItemDistPickMembers(string cap)
    {
        var members = new List<string>();
        var uids = CollectTeamOrMultiUids();
        if (uids == null)
        {
            return members;
        }

        for (var i = 0; i < uids.Count; i++)
        {
            var u = uids[i];
            if (string.IsNullOrEmpty(u) || string.Equals(u, cap, StringComparison.Ordinal))
            {
                continue;
            }

            if (members.Contains(u))
            {
                continue;
            }

            members.Add(u);
            if (members.Count >= ItemDistCount)
            {
                break;
            }
        }

        return members;
    }

    private static bool ItemDistBagIndexStill(string uid, int index)
    {
        if (index < 0 || string.IsNullOrEmpty(uid))
        {
            return false;
        }

        var list = CollectBagIndexesByKeyword(uid, _itemDistKeyword);
        return list != null && list.Contains(index);
    }

    private static HashSet<int> ItemDistBagIndexSet(string uid)
    {
        var set = new HashSet<int>();
        var list = CollectBagIndexesByKeyword(uid, _itemDistKeyword);
        if (list == null)
        {
            return set;
        }

        for (var i = 0; i < list.Count; i++)
        {
            set.Add(list[i]);
        }

        return set;
    }

    private static bool ItemDistFindFreshBag(string uid, HashSet<int> before, out int index)
    {
        index = -1;
        var list = CollectBagIndexesByKeyword(uid, _itemDistKeyword);
        if (list == null)
        {
            return false;
        }

        for (var i = 0; i < list.Count; i++)
        {
            if (before != null && before.Contains(list[i]))
            {
                continue;
            }

            index = list[i];
            return true;
        }

        return false;
    }

    private static bool ItemDistBankRowMatch(object row)
    {
        if (row == null || string.IsNullOrEmpty(_itemDistKeyword))
        {
            return false;
        }

        var itemId = Convert.ToInt32(GetMember(row, "Itemid") ?? GetProp(row, "Itemid") ?? 0);
        if (itemId <= 0)
        {
            return false;
        }

        return ItemDataMatchesKeyword(TryGetItemConfigById(itemId), _itemDistKeyword);
    }

    private static HashSet<int> ItemDistMatchingBankIndexes(IList update)
    {
        var set = new HashSet<int>();
        if (update == null)
        {
            return set;
        }

        for (var i = 0; i < update.Count; i++)
        {
            var row = update[i];
            if (!ItemDistBankRowMatch(row))
            {
                continue;
            }

            var idx = Convert.ToInt32(GetMember(row, "Index") ?? GetProp(row, "Index") ?? -1);
            if (idx >= 0)
            {
                set.Add(idx);
            }
        }

        return set;
    }

    private static bool ItemDistFindFreshBank(IList update, HashSet<int> before, out int bankIndex, out int pile)
    {
        bankIndex = -1;
        pile = 0;
        if (update == null)
        {
            return false;
        }

        for (var i = 0; i < update.Count; i++)
        {
            var row = update[i];
            if (!ItemDistBankRowMatch(row))
            {
                continue;
            }

            var idx = Convert.ToInt32(GetMember(row, "Index") ?? GetProp(row, "Index") ?? -1);
            if (idx < 0 || (before != null && before.Contains(idx)))
            {
                continue;
            }

            pile = Convert.ToInt32(GetMember(row, "Pile") ?? GetProp(row, "Pile") ?? 1);
            if (pile < 1)
            {
                pile = 1;
            }

            bankIndex = idx;
            return true;
        }

        return false;
    }

    private static bool ItemDistBankHas(IList update, int bankIndex)
    {
        if (update == null || bankIndex < 0)
        {
            return false;
        }

        for (var i = 0; i < update.Count; i++)
        {
            var row = update[i];
            if (row == null)
            {
                continue;
            }

            var idx = Convert.ToInt32(GetMember(row, "Index") ?? GetProp(row, "Index") ?? -1);
            if (idx != bankIndex)
            {
                continue;
            }

            return ItemDistBankRowMatch(row);
        }

        return false;
    }
}
