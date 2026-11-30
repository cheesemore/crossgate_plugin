using System;
using System.Collections;
using System.Reflection;

/// <summary>
/// 脚本页「买糖」。当前地图找修葛，对话后点第一项，打开 NPC 商店。
/// 买第一个商品，数量是 999 乘背包空格。买到的砂糖存进超银。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const string SugarNpcName = "修葛";
    private const string SugarItemName = "砂糖";
    private const int SugarPile = 999;
    /// <summary>PROTO_CURRENCY_COINS。面板上是魔币，对应非绑金币。绑定魔币是 0。</summary>
    private const int SugarUnbindGold = 6;
    private const int SugarWalkMs = 20000;
    private const int SugarTalkMs = 500;
    private const int SugarOpenMs = 4000;
    private const int SugarBagMs = 8000;
    private const int SugarBankMs = 8000;

    private const int SugarPhaseWalk = 1;
    private const int SugarPhaseTalk = 2;
    private const int SugarPhaseMenu = 3;
    private const int SugarPhaseShop = 4;
    private const int SugarPhaseBag = 5;
    private const int SugarPhaseBank = 6;
    private const int SugarPhaseStore = 7;

    private static bool _sugarActive;
    private static int _sugarPhase;
    private static int _sugarObj;
    private static int _sugarX;
    private static int _sugarY;
    private static int _sugarBefore;
    private static int _sugarQty;
    private static long _sugarDeadline;
    private static long _sugarTalkAt;
    private static long _sugarWalkAt;
    private static bool _sugarPicked;
    private static string _sugarUid = "";
    private static string _sugarNote = "";

    private static void ToggleBuySugar()
    {
        if (_sugarActive)
        {
            SugarStop("已停止");
            return;
        }

        if (IsInBattleNow())
        {
            Tip("买糖：战斗中不能开始");
            return;
        }

        var uid = GetMainPlayerUidSafe();
        if (string.IsNullOrEmpty(uid))
        {
            Tip("买糖：没有当前角色");
            return;
        }

        if (!TryFindOreBarNpc(SugarNpcName, out var obj, out var x, out var y, out _))
        {
            Tip("买糖：找不到" + SugarNpcName);
            return;
        }

        var slots = CountBagEmptySlots(uid);
        if (slots < 1)
        {
            Tip("买糖：背包没有空格");
            return;
        }

        _sugarUid = uid;
        _sugarObj = obj;
        _sugarX = x;
        _sugarY = y;
        _sugarQty = SugarPile * slots;
        _sugarBefore = SugarCount(uid);
        _sugarPicked = false;
        _sugarTalkAt = 0;
        _sugarWalkAt = 0;
        _sugarActive = true;
        _sugarPhase = SugarNear() ? SugarPhaseTalk : SugarPhaseWalk;
        _sugarDeadline = NowMs() + (_sugarPhase == SugarPhaseWalk ? SugarWalkMs : SugarTalkMs);
        _sugarNote = "去找" + SugarNpcName;
        Tip("买糖：购买" + SugarItemName + "×" + _sugarQty + "（空" + slots + "格）");
        WriteLog("sugar start obj=" + obj + " @" + x + "," + y + " qty=" + _sugarQty + " slots=" + slots);
        BuildScriptBody();
    }

    private static void TickBuySugar()
    {
        if (!_sugarActive)
        {
            return;
        }

        var now = NowMs();
        if (_sugarPhase == SugarPhaseWalk)
        {
            if (SugarNear())
            {
                _sugarPhase = SugarPhaseTalk;
                _sugarTalkAt = now;
                _sugarDeadline = now + SugarTalkMs;
                _sugarNote = "走到" + SugarNpcName;
                return;
            }

            if (now >= _sugarDeadline)
            {
                SugarStop("走不到" + SugarNpcName);
                return;
            }

            if (!IsWalkSystemPathBusy() && now - _sugarWalkAt >= 1500)
            {
                _sugarWalkAt = now;
                _sugarNote = "走向" + SugarNpcName;
                if (!TryWalkTo(_sugarX, _sugarY))
                {
                    WriteLog("sugar walk fail @" + _sugarX + "," + _sugarY);
                }
            }

            return;
        }

        if (_sugarPhase == SugarPhaseTalk)
        {
            if (now < _sugarDeadline)
            {
                return;
            }

            if (!FullScriptSendLookNpc(_sugarObj))
            {
                SugarStop("对话" + SugarNpcName + "失败");
                return;
            }

            _sugarPhase = SugarPhaseMenu;
            _sugarDeadline = now + SugarOpenMs;
            _sugarNote = "对话" + SugarNpcName;
            WriteLog("sugar look obj=" + _sugarObj);
            return;
        }

        if (_sugarPhase == SugarPhaseMenu)
        {
            if (SugarShopReady(out _))
            {
                SugarBuy();
                return;
            }

            if (!_sugarPicked && TryPickFirstDialogueOption(0, false))
            {
                _sugarPicked = true;
                _sugarPhase = SugarPhaseShop;
                _sugarDeadline = now + SugarOpenMs;
                _sugarNote = "已点第一项";
                Tip("买糖：已点第一项");
                return;
            }

            if (now >= _sugarDeadline)
            {
                SugarStop("没有打开对话");
            }

            return;
        }

        if (_sugarPhase == SugarPhaseShop)
        {
            if (SugarShopReady(out _))
            {
                SugarBuy();
                return;
            }

            if (now >= _sugarDeadline)
            {
                SugarStop("没有打开商店");
            }

            return;
        }

        if (_sugarPhase == SugarPhaseBag)
        {
            if (SugarCount(_sugarUid) > _sugarBefore)
            {
                SugarBeginStore();
                return;
            }

            if (now >= _sugarDeadline)
            {
                SugarStop("没有买到" + SugarItemName);
            }

            return;
        }

        if (_sugarPhase == SugarPhaseBank)
        {
            if (now < _sugarDeadline && !TryGetAccountBankUpdateItems(out _))
            {
                return;
            }

            SugarSendStore();
            return;
        }

        if (_sugarPhase == SugarPhaseStore)
        {
            if (SugarCount(_sugarUid) > 0 && now < _sugarDeadline)
            {
                return;
            }

            TryDismissItemBankAfterStore(_sugarUid);
            if (SugarCount(_sugarUid) > 0)
            {
                SugarStop("砂糖还在身上");
                return;
            }

            _sugarActive = false;
            _sugarPhase = 0;
            _sugarNote = "";
            TryCloseExistingUiPanel("NPCStorePanel");
            Tip("买糖完成：砂糖已存超银");
            WriteLog("sugar done");
            BuildScriptBody();
        }
    }

    private static void SugarBuy()
    {
        string itemName;
        if (!SugarShopReady(out itemName))
        {
            SugarStop("读不到商店");
            return;
        }

        if (itemName.IndexOf(SugarItemName, StringComparison.Ordinal) < 0)
        {
            SugarStop("第一项不是" + SugarItemName + "：" + itemName);
            return;
        }

        if (!SugarSendBuy("0|" + _sugarQty, SugarUnbindGold))
        {
            SugarStop("购买发包失败");
            return;
        }

        _sugarPhase = SugarPhaseBag;
        _sugarDeadline = NowMs() + SugarBagMs;
        _sugarNote = "购买" + SugarItemName + "×" + _sugarQty;
        Tip("买糖：已买" + SugarItemName + "×" + _sugarQty);
        WriteLog("sugar buy " + itemName + " qty=" + _sugarQty + " currency=" + SugarUnbindGold);
    }

    private static void SugarBeginStore()
    {
        TryCloseExistingUiPanel("NPCStorePanel");
        TryDismissItemBankAfterStore(_sugarUid);
        ClearAccountBankItemCache();
        TryOpenRemoteAccountItemBank(_sugarUid);
        _sugarPhase = SugarPhaseBank;
        _sugarDeadline = NowMs() + 400;
        _sugarNote = "存" + SugarItemName;
        WriteLog("sugar bank open before=" + _sugarBefore + " now=" + SugarCount(_sugarUid));
    }

    private static void SugarSendStore()
    {
        var indexes = new System.Collections.Generic.List<int>();
        OreCollectBagIndexes(_sugarUid, SugarItemName, indexes);
        if (indexes.Count == 0)
        {
            SugarStop("背包里没有" + SugarItemName);
            return;
        }

        if (!TrySendAccountBankPutItems(_sugarUid, indexes))
        {
            SugarStop("存超银失败");
            return;
        }

        _sugarPhase = SugarPhaseStore;
        _sugarDeadline = NowMs() + SugarBankMs;
        _sugarNote = "砂糖存入超银";
        Tip("买糖：砂糖存入超银");
        WriteLog("sugar store n=" + indexes.Count);
    }

    private static void SugarStop(string reason)
    {
        _sugarActive = false;
        _sugarPhase = 0;
        _sugarNote = "";
        TryCloseExistingUiPanel("NPCStorePanel");
        Tip("买糖：" + reason);
        WriteLog("sugar stop " + reason);
        BuildScriptBody();
    }

    private static bool SugarNear()
    {
        if (!TryGetPlayerXY(out var x, out var y))
        {
            return false;
        }

        var dx = x - _sugarX;
        if (dx < 0)
        {
            dx = -dx;
        }

        var dy = y - _sugarY;
        if (dy < 0)
        {
            dy = -dy;
        }

        return dx <= 1 && dy <= 1;
    }

    private static int SugarCount(string uid)
    {
        return OreCountNamed(uid, SugarItemName);
    }

    private static bool SugarShopReady(out string itemName)
    {
        itemName = "";
        if (!OreStoreShown())
        {
            return false;
        }

        var shop = OreReadShop();
        var list = shop == null ? null : (GetProp(shop, "Buys") ?? GetMember(shop, "Buys"));
        var rows = list as IList;
        if (rows == null || rows.Count == 0 || rows[0] == null)
        {
            return false;
        }

        itemName = (Convert.ToString(GetProp(rows[0], "Name") ?? GetMember(rows[0], "Name") ?? "") ?? "").Trim();
        return true;
    }

    private static bool SugarSendBuy(string data, int currency)
    {
        try
        {
            var npcMgr = GetManagerInstance("NpcManager");
            var wmdb = npcMgr == null ? null : GetMember(npcMgr, "wmdb");
            if (npcMgr == null || wmdb == null)
            {
                return false;
            }

            var loc = GetStaticMember("PlayerDataHolder", "location");
            var x = Convert.ToInt32(GetMember(loc, "x") ?? GetMember(loc, "X") ?? 0);
            var y = Convert.ToInt32(GetMember(loc, "y") ?? GetMember(loc, "Y") ?? 0);
            var seqno = Convert.ToInt32(GetMember(wmdb, "seqno") ?? 0);
            var objindex = Convert.ToInt32(GetMember(wmdb, "objindex") ?? 0);
            var windowType = Convert.ToInt32(GetMember(wmdb, "windowType") ?? 0);
            var uid = Convert.ToString(GetMember(wmdb, "m_Uid") ?? "") ?? "";
            if (string.IsNullOrEmpty(uid))
            {
                uid = _sugarUid;
            }

            MethodInfo send = null;
            foreach (var m in npcMgr.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name == "SendWindows" && m.GetParameters().Length >= 8)
                {
                    send = m;
                    break;
                }
            }

            if (send == null)
            {
                return false;
            }

            var ps = send.GetParameters();
            var args = new object[ps.Length];
            args[0] = x;
            args[1] = y;
            args[2] = seqno;
            args[3] = objindex;
            args[4] = 0;
            args[5] = data;
            args[6] = windowType;
            args[7] = uid;
            for (var i = 8; i < ps.Length; i++)
            {
                if (i == 8 && ps[i].ParameterType.IsEnum)
                {
                    args[i] = Enum.ToObject(ps[i].ParameterType, currency);
                }
                else
                {
                    args[i] = ps[i].ParameterType.IsValueType
                        ? Activator.CreateInstance(ps[i].ParameterType)
                        : null;
                }
            }

            send.Invoke(npcMgr, args);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("sugar buy EX " + RootMessage(ex));
            return false;
        }
    }
}
