using System;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// 中控慎用「一键开背包」。只扩人物背包。
/// 背包确认发 ItemManager.SendAddBagCellMessage(uid, itemGridNum + 1, cost)。1 是金币，2 是背包扩容器。
/// 仓库是 RoleManager.SendBankMessage(..., "道具仓库扩展")，超银不走这条，这里都不发。
/// 界面格子数 = PlayerData.itemGridNum - 8（前 8 格是装备）。金币模式已达到指定格数的角色不开。
/// 只使用锤子时不看目标格数，这个角色一直用扩容器开，连续 2 次没加上就换下一个。
/// 每次只开 1 格，等格子数加 1 再开下一格。再点一次也停。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int BagExpandEquipSlots = 8;
    private const int BagExpandMaxSlots = 60;
    private const int BagExpandMaxFails = 2;
    private const long BagExpandWaitMs = 2500;
    private const long BagExpandGapMs = 400;

    private const int BagExpandCostGold = 1;
    private const int BagExpandCostHammer = 2;

    private static bool _bagExpandActive;
    private static bool _bagExpandHammer;
    private static int _bagExpandTarget;
    private static List<string> _bagExpandUids;
    private static int _bagExpandIndex;
    private static bool _bagExpandWaiting;
    private static int _bagExpandBefore;
    private static long _bagExpandUntilMs;
    private static long _bagExpandNextMs;
    private static int _bagExpandFails;
    private static int _bagExpandOpened;
    private static int _bagExpandSkipped;
    private static string _bagExpandNote = "";

    /// <summary>中控一键开背包。target 是要开到的背包格数。hammer 为真时只用背包扩容器，不看格数。成功以「已启动」开头。再点一次停止。</summary>
    public static string TryStartBagExpandFromControl(int target, bool hammer)
    {
        if (!EnablePrivateBagExpand)
        {
            SetControlResult(false, "未开放");
            return "未开放";
        }

        if (_bagExpandActive)
        {
            FinishBagExpand(true, "已停止");
            Tip("一键开背包已停止");
            return "已启动";
        }

        if (!hammer && (target < 1 || target > BagExpandMaxSlots))
        {
            SetControlResult(false, "格数要填1到" + BagExpandMaxSlots);
            return "格数要填1到" + BagExpandMaxSlots;
        }

        if (IsInBattleNow())
        {
            SetControlResult(false, "战斗中不能开背包");
            return "战斗中不能开背包";
        }

        var uids = CollectMultiPanelUids();
        if (uids == null || uids.Count == 0)
        {
            SetControlResult(false, "没有角色");
            return "没有角色";
        }

        _bagExpandActive = true;
        _bagExpandHammer = hammer;
        _bagExpandTarget = target;
        _bagExpandUids = uids;
        _bagExpandIndex = 0;
        _bagExpandWaiting = false;
        _bagExpandBefore = 0;
        _bagExpandUntilMs = 0;
        _bagExpandNextMs = 0;
        _bagExpandFails = 0;
        _bagExpandOpened = 0;
        _bagExpandSkipped = 0;
        _bagExpandNote = hammer ? "只用锤子" : ("开到" + target + "格");
        SetControlResult(false, "进行中 " + _bagExpandNote);
        Tip(hammer ? "一键开背包：只用锤子" : ("一键开背包：开到" + target + "格"));
        WriteLog("bag-expand start target=" + target + " hammer=" + (hammer ? 1 : 0) + " n=" + uids.Count);
        RefreshScriptRunStatus();
        return "已启动";
    }

    private static void TickBagExpand()
    {
        if (!_bagExpandActive)
        {
            return;
        }

        var now = NowMs();
        if (IsInBattleNow())
        {
            if (_bagExpandWaiting)
            {
                _bagExpandUntilMs = now + BagExpandWaitMs;
            }

            return;
        }

        if (_bagExpandNextMs > 0 && now < _bagExpandNextMs)
        {
            return;
        }

        if (_bagExpandWaiting)
        {
            TickBagExpandWait(now);
            return;
        }

        TickBagExpandSend(now);
    }

    private static void TickBagExpandWait(long now)
    {
        var uid = BagExpandUid();
        var size = ReadBagSlotCount(uid);
        if (size > _bagExpandBefore)
        {
            _bagExpandFails = 0;
            _bagExpandOpened++;
            _bagExpandWaiting = false;
            _bagExpandNextMs = now + BagExpandGapMs;
            SetBagExpandNote(BagExpandProgress(uid, size));
            WriteLog("bag-expand ok " + TailUid(uid) + " " + _bagExpandBefore + "->" + size);
            return;
        }

        if (now < _bagExpandUntilMs)
        {
            return;
        }

        _bagExpandWaiting = false;
        _bagExpandFails++;
        WriteLog("bag-expand miss " + TailUid(uid) + " size=" + size + " fails=" + _bagExpandFails);
        if (_bagExpandFails >= BagExpandMaxFails)
        {
            if (_bagExpandHammer)
            {
                BagExpandHammerNext(now, uid, size);
                return;
            }

            FinishBagExpand(false, "连续" + BagExpandMaxFails + "次没开成 " + BagExpandWho(uid) + " 现" + (size < 0 ? "?" : size.ToString()) + "/" + _bagExpandTarget);
            Tip("一键开背包：" + _bagExpandNote);
            return;
        }

        SendBagExpand(uid, size < 0 ? _bagExpandBefore : size, now);
    }

    private static void TickBagExpandSend(long now)
    {
        while (_bagExpandUids != null && _bagExpandIndex < _bagExpandUids.Count)
        {
            var uid = _bagExpandUids[_bagExpandIndex];
            var size = ReadBagSlotCount(uid);
            if (size < 0)
            {
                _bagExpandFails++;
                WriteLog("bag-expand read miss " + TailUid(uid) + " fails=" + _bagExpandFails);
                if (_bagExpandFails >= BagExpandMaxFails)
                {
                    FinishBagExpand(false, "连续" + BagExpandMaxFails + "次没读到背包 " + BagExpandWho(uid));
                    Tip("一键开背包：" + _bagExpandNote);
                    return;
                }

                _bagExpandNextMs = now + BagExpandGapMs;
                return;
            }

            if (!_bagExpandHammer && size >= _bagExpandTarget)
            {
                _bagExpandSkipped++;
                _bagExpandIndex++;
                _bagExpandFails = 0;
                WriteLog("bag-expand skip " + TailUid(uid) + " size=" + size);
                continue;
            }

            SetBagExpandNote(BagExpandProgress(uid, size));
            SendBagExpand(uid, size, now);
            return;
        }

        var note = _bagExpandHammer
            ? ("锤子用完 新开" + _bagExpandOpened + "格")
            : ("已开到" + _bagExpandTarget + "格 新开" + _bagExpandOpened + "格");
        if (_bagExpandSkipped > 0)
        {
            note += " 已够" + _bagExpandSkipped + "人";
        }

        FinishBagExpand(!_bagExpandHammer || _bagExpandOpened > 0, note);
        Tip("一键开背包：" + note);
    }

    private static void SendBagExpand(string uid, int size, long now)
    {
        var cost = _bagExpandHammer ? BagExpandCostHammer : BagExpandCostGold;
        if (!TrySendAddBagCell(uid, size, cost))
        {
            _bagExpandFails++;
            WriteLog("bag-expand send fail " + TailUid(uid) + " size=" + size + " fails=" + _bagExpandFails);
            if (_bagExpandFails >= BagExpandMaxFails)
            {
                if (_bagExpandHammer)
                {
                    BagExpandHammerNext(now, uid, size);
                    return;
                }

                FinishBagExpand(false, "连续" + BagExpandMaxFails + "次没发出 " + BagExpandWho(uid));
                Tip("一键开背包：" + _bagExpandNote);
            }
            else
            {
                _bagExpandNextMs = now + BagExpandGapMs;
            }

            return;
        }

        _bagExpandBefore = size;
        _bagExpandWaiting = true;
        _bagExpandUntilMs = now + BagExpandWaitMs;
        _bagExpandNextMs = 0;
        WriteLog("bag-expand send " + TailUid(uid) + " size=" + size + " cost=" + cost + " index=" + (size + BagExpandEquipSlots + 1));
    }

    private static void BagExpandHammerNext(long now, string uid, int size)
    {
        WriteLog("bag-expand hammer end " + TailUid(uid) + " size=" + size);
        _bagExpandIndex++;
        _bagExpandFails = 0;
        _bagExpandWaiting = false;
        _bagExpandNextMs = now + BagExpandGapMs;
    }

    private static string BagExpandProgress(string uid, int size)
    {
        if (_bagExpandHammer)
        {
            return BagExpandWho(uid) + " 锤子 " + size + "格";
        }

        return BagExpandWho(uid) + " " + size + "/" + _bagExpandTarget;
    }

    private static string BagExpandUid()
    {
        if (_bagExpandUids == null || _bagExpandIndex < 0 || _bagExpandIndex >= _bagExpandUids.Count)
        {
            return "";
        }

        return _bagExpandUids[_bagExpandIndex];
    }

    private static string BagExpandWho(string uid)
    {
        if (string.IsNullOrEmpty(uid))
        {
            return "角色";
        }

        return PlayerLabel(uid);
    }

    private static void SetBagExpandNote(string note)
    {
        note = note ?? "";
        if (note == _bagExpandNote)
        {
            return;
        }

        _bagExpandNote = note;
        if (_bagExpandActive)
        {
            SetControlResult(false, "进行中 " + note);
        }

        RefreshScriptRunStatus();
    }

    private static void FinishBagExpand(bool ok, string note)
    {
        _bagExpandActive = false;
        _bagExpandWaiting = false;
        _bagExpandNote = note ?? "";
        SetControlResult(ok, _bagExpandNote);
        WriteLog("bag-expand stop ok=" + ok + " " + _bagExpandNote);
        RefreshScriptRunStatus();
    }

    /// <summary>人物背包已开格数。装备占前 8 格，不计入。</summary>
    private static int ReadBagSlotCount(string uid)
    {
        var player = GetPlayer(uid);
        if (player == null)
        {
            return -1;
        }

        var grid = Convert.ToInt32(GetMember(player, "itemGridNum") ?? GetMember(player, "ItemGridNum") ?? -1);
        if (grid < BagExpandEquipSlots)
        {
            return -1;
        }

        return grid - BagExpandEquipSlots;
    }

    /// <summary>跟背包开格确认一样。index 是开完后的 itemGridNum。cost 1 是金币，2 是背包扩容器。</summary>
    private static bool TrySendAddBagCell(string uid, int visibleSize, int cost)
    {
        if (string.IsNullOrEmpty(uid))
        {
            WriteLog("bag-expand send2 miss uid");
            return false;
        }

        var nextGrid = visibleSize + BagExpandEquipSlots + 1;
        try
        {
            var itemMgr = GetManagerInstance("ItemManager");
            var send = FindAddBagCellMessage(itemMgr);
            if (itemMgr != null && send != null)
            {
                send.Invoke(itemMgr, new object[] { uid, nextGrid, cost });
                WriteLog("bag-expand send2 method index=" + nextGrid + " cost=" + cost);
                return true;
            }

            WriteLog("bag-expand send2 method miss mgr=" + (itemMgr == null));
            return TrySendAddBagCellProto(uid, nextGrid, cost);
        }
        catch (Exception ex)
        {
            WriteLog("bag-expand send2 EX " + RootMessage(ex));
            return TrySendAddBagCellProto(uid, nextGrid, cost);
        }
    }

    private static MethodInfo FindAddBagCellMessage(object itemMgr)
    {
        if (itemMgr == null)
        {
            return null;
        }

        foreach (var m in itemMgr.GetType().GetMethods(
                     BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (m.Name != "SendAddBagCellMessage" || m.GetParameters().Length != 3)
            {
                continue;
            }

            return m;
        }

        return null;
    }

    /// <summary>Type=增加道具栏，Index=开完后的 itemGridNum，Num=1 金币，2 背包扩容器。</summary>
    private static bool TrySendAddBagCellProto(string uid, int nextGrid, int cost)
    {
        try
        {
            var protoType = FindType("Proto_CS_Backpack");
            if (protoType == null)
            {
                WriteLog("bag-expand send2 no proto");
                return false;
            }

            var proto = Activator.CreateInstance(protoType);
            SetMember(proto, "Type", "增加道具栏");
            SetMember(proto, "KUid", uid);
            SetMember(proto, "Index", nextGrid);
            SetMember(proto, "Num", cost);

            var lss = FindType("LSSPROTO");
            var opcodeField = lss?.GetField(
                "LSSPROTO_BACKPACK_FUNC",
                BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
            var net = GetManagerInstance("NetManager");
            var send = FindNetSendMessage(net);
            if (opcodeField == null || net == null || send == null)
            {
                WriteLog("bag-expand send2 no net opcode=" + (opcodeField == null) + " net=" + (net == null));
                return false;
            }

            send.Invoke(net, new object[] { opcodeField.GetValue(null), proto });
            WriteLog("bag-expand send2 proto index=" + nextGrid + " cost=" + cost);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("bag-expand send2 proto EX " + RootMessage(ex));
            return false;
        }
    }
}
