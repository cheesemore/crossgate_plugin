using System;
using System.Collections;
using System.Reflection;

/// <summary>
/// 中控「魔币换箱（慎用）」。只有队长操作。
/// 打开商店，切到名字含「魔币」的页，每次运行重新对上魔币箱的序号和价格。
/// 不换 100 万箱。默认只换 50 万；勾了「换10W」时 50 万能换就换 50 万，不够再换 10 万。
/// 每次 1 个。弹出二级验证时按交易模块填码并点确定。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const string CoinExTabKeyword = "魔币";
    private const int CoinExCoins = 6;
    private const int CoinExWaitMs = 8000;
    private const int CoinExSecWaitMs = 2000;
    private const int CoinExMaxBuys = 800;

    private const int CoinPhaseTabs = 1;
    private const int CoinPhaseItems = 2;
    private const int CoinPhaseBuy = 3;
    private const int CoinPhaseWait = 4;
    private const int CoinPhaseSec = 5;

    private static readonly string[] CoinExNames =
    {
        "魔币箱(100万)",
        "魔币箱(50万)",
        "魔币箱(10万)",
    };

    private static bool _coinExActive;
    private static int _coinExPhase;
    private static long _coinExDeadline;
    private static string _coinExNote = "";
    private static string _coinExUid = "";
    private static string _coinExCode = "";
    private static int _coinExTab = -1;
    private static bool _coinExListSent;
    private static bool _coinExLocated;
    private static long _coinExGoldBefore;
    private static int _coinExPick = -1;
    private static int _coinExResend;
    private static bool _coinExSecHandled;
    private static bool _coinExAllow10;
    private static int _coinExBuys;
    private static readonly int[] _coinExIndex = { -1, -1, -1 };
    private static readonly int[] _coinExPrice = { 0, 0, 0 };
    private static readonly int[] _coinExBought = { 0, 0, 0 };

    /// <summary>中控「魔币换箱」。成功以「已启动」开头。code 可空，弹出二级框时才校验 6 位。allow10 勾了才在 50 万不够时换 10 万。</summary>
    public static string TryStartCoinExchangeFromControl(string code, bool allow10)
    {
        if (_coinExActive)
        {
            SetControlResult(false, "换钱已在运行");
            return "换钱已在运行";
        }

        var err = StartCoinExchange(code, allow10);
        if (!string.IsNullOrEmpty(err))
        {
            SetControlResult(false, err);
            return err;
        }

        SetControlResult(false, "进行中 换钱");
        return "已启动";
    }

    private static string StartCoinExchange(string code, bool allow10)
    {
        if (_dojoRunActive || _dojoHellActive || _floraHealActive || _banshanTestActive
            || _warpWaitActive || _wildExActive || _fullScriptActive || _brawlSignActive
            || _crystalChallengeActive || _moneyFarmActive || _brownActive || _petSplitActive
            || _hangNavActive || _sellStoneActive || _saveGoldActive
            || _escortActive || _relicActive || _chongyangActive)
        {
            return "请先停其它脚本";
        }

        if (!IsLocalCaptain())
        {
            return "请在队长客户端运行";
        }

        var uid = GetCaptainUid();
        if (string.IsNullOrEmpty(uid))
        {
            uid = GetMainPlayerUidSafe();
        }

        if (string.IsNullOrEmpty(uid) || GetPlayer(uid) == null)
        {
            return "读不到队长角色";
        }

        for (var i = 0; i < 3; i++)
        {
            _coinExIndex[i] = -1;
            _coinExPrice[i] = 0;
            _coinExBought[i] = 0;
        }

        _coinExActive = true;
        _coinExPhase = CoinPhaseTabs;
        _coinExDeadline = NowMs() + CoinExWaitMs;
        _coinExUid = uid;
        _coinExCode = (code ?? "").Trim();
        _coinExTab = -1;
        _coinExListSent = false;
        _coinExLocated = false;
        _coinExGoldBefore = 0;
        _coinExPick = -1;
        _coinExResend = 0;
        _coinExSecHandled = false;
        _coinExAllow10 = allow10;
        _coinExBuys = 0;
        _coinExNote = "正在打开商店";
        if (!CoinExSendOpen(uid))
        {
            _coinExActive = false;
            _coinExPhase = 0;
            return "打开商店失败";
        }

        Tip(allow10 ? "换钱：50万优先，不够换10万" : "换钱：只换50万");
        WriteLog("coin-ex start uid尾" + TailUid(uid) + " codeLen=" + _coinExCode.Length
                 + " allow10=" + allow10);
        RefreshScriptTabIfVisible();
        RefreshScriptRunStatus();
        return null;
    }

    private static void TickCoinExchange()
    {
        if (!_coinExActive)
        {
            return;
        }

        try
        {
            TickCoinExchangeCore();
        }
        catch (Exception ex)
        {
            CoinExStop("换钱异常：" + RootMessage(ex), false);
        }
    }

    private static void TickCoinExchangeCore()
    {
        var now = NowMs();
        var uid = _coinExUid;
        if (string.IsNullOrEmpty(uid) || GetPlayer(uid) == null)
        {
            CoinExStop("读不到队长角色", false);
            return;
        }

        if (_coinExPhase == CoinPhaseTabs)
        {
            var tabErr = CoinExTryOpenCoinTab(uid);
            if (!string.IsNullOrEmpty(tabErr))
            {
                CoinExStop(tabErr, false);
                return;
            }

            if (_coinExListSent)
            {
                _coinExPhase = CoinPhaseItems;
                _coinExDeadline = now + CoinExWaitMs;
                _coinExNote = "已切魔币页，等商品";
                RefreshScriptRunStatus();
                return;
            }

            if (now >= _coinExDeadline)
            {
                CoinExStop(string.IsNullOrEmpty(tabErr) ? "没打开魔币页" : tabErr, false);
            }

            return;
        }

        if (_coinExPhase == CoinPhaseItems)
        {
            var readyErr = CoinExTryLocate(true);
            if (readyErr == null && _coinExLocated)
            {
                WriteLog("coin-ex boxes "
                         + CoinExNames[1] + " 序号" + _coinExIndex[1] + " 价" + _coinExPrice[1]
                         + (_coinExAllow10
                             ? " " + CoinExNames[2] + " 序号" + _coinExIndex[2] + " 价" + _coinExPrice[2]
                             : " 不换10万"));
                _coinExPhase = CoinPhaseBuy;
                _coinExNote = "开始兑换";
                RefreshScriptRunStatus();
                return;
            }

            if (!string.IsNullOrEmpty(readyErr))
            {
                CoinExStop(readyErr, false);
                return;
            }

            if (now >= _coinExDeadline)
            {
                CoinExStop("魔币页没有商品", false);
            }

            return;
        }

        if (_coinExPhase == CoinPhaseBuy)
        {
            CoinExTryLocate(false);
            var pick = CoinExPickAffordable();
            if (pick < 0)
            {
                CoinExStop(CoinExDoneText(), true);
                return;
            }

            if (_coinExBuys >= CoinExMaxBuys)
            {
                CoinExStop("已买" + _coinExBuys + "次仍未买完，请再跑一次", false);
                return;
            }

            var gold = GetPlayerUnbindGold(uid);
            if (!CoinExSendBuy(uid, _coinExTab, _coinExIndex[pick], 1))
            {
                CoinExStop("购买发包失败：" + CoinExNames[pick], false);
                return;
            }

            _coinExPick = pick;
            _coinExGoldBefore = gold;
            _coinExResend = 0;
            _coinExSecHandled = false;
            _coinExPhase = CoinPhaseWait;
            _coinExDeadline = now + CoinExWaitMs;
            _coinExNote = "购买 " + CoinExNames[pick];
            WriteLog("coin-ex buy " + CoinExNames[pick]
                     + " 序号" + _coinExIndex[pick]
                     + " 价" + _coinExPrice[pick]
                     + " 购前" + gold);
            RefreshScriptRunStatus();
            return;
        }

        if (_coinExPhase == CoinPhaseWait)
        {
            if (IsUiPanelLikelyOpen("SecurityCodePanel") && !_coinExSecHandled)
            {
                if (_coinExCode.Length != 6)
                {
                    CoinExStop("弹出二级验证，账号库没有可用的6位二级码", false);
                    return;
                }

                if (!TryEndSecurityCodeInput(_coinExCode) || !TryClickSecurityCodeSubmit())
                {
                    CoinExStop("二级验证输入失败", false);
                    return;
                }

                _coinExSecHandled = true;
                _coinExPhase = CoinPhaseSec;
                _coinExDeadline = now + CoinExSecWaitMs;
                _coinExNote = "已提交二级验证";
                RefreshScriptRunStatus();
                return;
            }

            var gold = GetPlayerUnbindGold(uid);
            if (gold < _coinExGoldBefore)
            {
                var pick = _coinExPick;
                if (pick >= 0 && pick < 3)
                {
                    _coinExBought[pick]++;
                }

                _coinExBuys++;
                _coinExPhase = CoinPhaseBuy;
                _coinExNote = CoinExProgressText();
                WriteLog("coin-ex bought 购后" + gold + " " + _coinExNote);
                RefreshScriptRunStatus();
                return;
            }

            if (now >= _coinExDeadline)
            {
                if (_coinExResend < 1 && !_coinExSecHandled && _coinExPick >= 0)
                {
                    _coinExResend++;
                    if (!CoinExSendBuy(uid, _coinExTab, _coinExIndex[_coinExPick], 1))
                    {
                        CoinExStop("购买重发失败", false);
                        return;
                    }

                    _coinExDeadline = now + CoinExWaitMs;
                    _coinExNote = "重发 " + CoinExNames[_coinExPick];
                    WriteLog("coin-ex resend " + CoinExNames[_coinExPick]);
                    RefreshScriptRunStatus();
                    return;
                }

                CoinExStop(_coinExSecHandled ? "二级验证后魔币没减少" : "购买后魔币没减少", false);
            }

            return;
        }

        if (_coinExPhase == CoinPhaseSec)
        {
            if (now < _coinExDeadline)
            {
                return;
            }

            if (IsUiPanelLikelyOpen("SecurityCodePanel"))
            {
                CoinExStop("二级验证未通过", false);
                return;
            }

            _coinExPhase = CoinPhaseWait;
            _coinExDeadline = now + CoinExWaitMs;
            _coinExNote = "等魔币到账";
            RefreshScriptRunStatus();
        }
    }

    private static string FormatCoinExchangeStatus()
    {
        if (!_coinExActive)
        {
            return "";
        }

        return "换钱: " + (_coinExNote ?? "");
    }

    private static void CoinExStop(string reason, bool success)
    {
        if (!_coinExActive && _coinExPhase == 0)
        {
            return;
        }

        _coinExActive = false;
        _coinExPhase = 0;
        _coinExNote = reason ?? "";
        try
        {
            TryCloseExistingUiPanel("StoreMainPanel");
        }
        catch (Exception ex)
        {
            WriteLog("coin-ex close EX " + RootMessage(ex));
        }

        var text = string.IsNullOrEmpty(reason) ? (success ? "换钱已完成" : "换钱已停止") : reason;
        Tip(text);
        SetControlResult(success, text);
        WriteLog("coin-ex stop " + (success ? "ok " : "fail ") + text);
        RefreshScriptTabIfVisible();
        RefreshScriptRunStatus();
    }

    private static string CoinExProgressText()
    {
        var text = "已买 50万×" + _coinExBought[1];
        if (_coinExAllow10)
        {
            text += " 10万×" + _coinExBought[2];
        }

        return text;
    }

    private static string CoinExDoneText()
    {
        var left = GetPlayerUnbindGold(_coinExUid);
        var floor = _coinExAllow10 ? CoinExNames[2] : CoinExNames[1];
        if (_coinExBuys <= 0)
        {
            return "非绑魔币不够" + floor + "，未购买，剩" + left;
        }

        return "已换完 50万×" + _coinExBought[1]
               + (_coinExAllow10 ? " 10万×" + _coinExBought[2] : "")
               + " 剩" + left;
    }

    private static bool CoinExTierRequired(int slot)
    {
        if (slot == 1)
        {
            return true;
        }

        return slot == 2 && _coinExAllow10;
    }

    private static int CoinExPickAffordable()
    {
        var gold = GetPlayerUnbindGold(_coinExUid);
        if (_coinExIndex[1] >= 0 && _coinExPrice[1] > 0 && gold >= _coinExPrice[1])
        {
            return 1;
        }

        if (_coinExAllow10 && _coinExIndex[2] >= 0 && _coinExPrice[2] > 0 && gold >= _coinExPrice[2])
        {
            return 2;
        }

        return -1;
    }

    private static bool CoinExSendOpen(string uid)
    {
        try
        {
            var shop = GetManagerInstance("ShopManager");
            if (shop == null)
            {
                return false;
            }

            var list = GetMember(shop, "shopType") as IList;
            list?.Clear();
            var open = shop.GetType().GetMethod(
                "Open",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (open == null)
            {
                return false;
            }

            open.Invoke(shop, new object[] { uid, 1, -1 });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("coin-ex open EX " + RootMessage(ex));
            return false;
        }
    }

    /// <summary>页签未到或窗口未开时返回说明；已发出商品列表后 _coinExListSent 为 true，返回 null。</summary>
    private static string CoinExTryOpenCoinTab(string uid)
    {
        var shop = GetManagerInstance("ShopManager");
        var tabs = GetMember(shop, "shopType") as IList;
        if (tabs == null || tabs.Count == 0)
        {
            _coinExNote = "等商城页签";
            return null;
        }

        object coinTab = null;
        for (var i = 0; i < tabs.Count; i++)
        {
            var name = Convert.ToString(GetMember(tabs[i], "Name") ?? "") ?? "";
            if (name.IndexOf(CoinExTabKeyword, StringComparison.Ordinal) >= 0)
            {
                coinTab = tabs[i];
                break;
            }
        }

        if (coinTab == null)
        {
            return "页签里没有魔币";
        }

        _coinExTab = Convert.ToInt32(GetMember(coinTab, "Index") ?? -1);
        var panel = FindExistingUiByType("StoreMainPanel", "FindUIPanelByType");
        if (panel == null || !IsUnityObjectActive(panel))
        {
            _coinExNote = "等商店窗口";
            return null;
        }

        if (!_coinExListSent)
        {
            CoinExClickCoinToggle(panel);
            _coinExListSent = CoinExSendItemList(uid, _coinExTab);
            WriteLog("coin-ex tab index=" + _coinExTab + " sent=" + _coinExListSent);
        }

        return _coinExListSent ? null : "请求魔币商品失败";
    }

    private static void CoinExClickCoinToggle(object panel)
    {
        var pages = GetMember(panel, "storePage") as Array;
        if (pages == null)
        {
            return;
        }

        for (var i = 0; i < pages.Length; i++)
        {
            var tog = pages.GetValue(i);
            if (tog == null || !IsUnityObjectActive(tog))
            {
                continue;
            }

            var txt = GetMember(tog, "Txt_Name");
            var title = (Convert.ToString(GetProp(txt, "text") ?? GetMember(txt, "text") ?? "") ?? "").Trim();
            if (title.IndexOf(CoinExTabKeyword, StringComparison.Ordinal) < 0)
            {
                continue;
            }

            try
            {
                var prop = tog.GetType().GetProperty(
                    "IsOn",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                prop?.SetValue(tog, true, null);
            }
            catch (Exception ex)
            {
                WriteLog("coin-ex tab click EX " + RootMessage(ex));
            }

            return;
        }
    }

    private static bool CoinExSendItemList(string uid, int tabIndex)
    {
        try
        {
            var shop = GetManagerInstance("ShopManager");
            var send = shop?.GetType().GetMethod(
                "SendGetStoreList",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (shop == null || send == null)
            {
                return false;
            }

            send.Invoke(shop, new object[] { "商品列表", uid, tabIndex });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("coin-ex item list EX " + RootMessage(ex));
            return false;
        }
    }

    /// <summary>strict 时列表已到但缺必需档就返回错误。100 万不买。10 万只在勾了换10W 时必需。</summary>
    private static string CoinExTryLocate(bool strict)
    {
        var panel = FindExistingUiByType("StoreMainPanel", "FindUIPanelByType");
        var info = GetMember(panel, "m_Info");
        if (info == null)
        {
            return null;
        }

        var tab = Convert.ToInt32(GetMember(info, "TabIndex") ?? -1);
        if (_coinExTab >= 0 && tab != _coinExTab)
        {
            _coinExNote = "等魔币商品，当前页 " + tab;
            return null;
        }

        var items = GetMember(info, "Items") as IList;
        if (items == null || items.Count == 0)
        {
            return null;
        }

        var foundIndex = new[] { -1, -1, -1 };
        var foundPrice = new[] { 0, 0, 0 };
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var name = CoinExItemName(item);
            var slot = CoinExNameSlot(name);
            if (slot < 0 || foundIndex[slot] >= 0)
            {
                continue;
            }

            foundIndex[slot] = Convert.ToInt32(GetMember(item, "Index") ?? -1);
            foundPrice[slot] = Convert.ToInt32(GetMember(item, "Price") ?? 0);
        }

        var missing = "";
        for (var i = 0; i < 3; i++)
        {
            if (!CoinExTierRequired(i) || foundIndex[i] >= 0)
            {
                continue;
            }

            missing += (missing.Length > 0 ? "、" : "") + CoinExNames[i];
        }

        if (missing.Length > 0)
        {
            return strict ? "魔币页没有" + missing : null;
        }

        for (var i = 0; i < 3; i++)
        {
            if (!CoinExTierRequired(i))
            {
                continue;
            }

            if (foundPrice[i] <= 0)
            {
                return CoinExNames[i] + "价格无效";
            }

            _coinExIndex[i] = foundIndex[i];
            _coinExPrice[i] = foundPrice[i];
        }

        _coinExLocated = true;
        return null;
    }

    private static int CoinExNameSlot(string name)
    {
        var n = CoinExNormalizeName(name);
        for (var i = 0; i < CoinExNames.Length; i++)
        {
            if (n == CoinExNormalizeName(CoinExNames[i]))
            {
                return i;
            }
        }

        return -1;
    }

    private static string CoinExNormalizeName(string name)
    {
        return (name ?? "").Trim().Replace('（', '(').Replace('）', ')');
    }

    private static string CoinExItemName(object item)
    {
        if (item == null)
        {
            return "";
        }

        var award = CoinExFirst(GetMember(item, "Item"));
        var name = "";
        if (award != null)
        {
            var data = GetMember(award, "Item");
            name = Convert.ToString(GetMember(data, "Name") ?? "") ?? "";
        }

        if (string.IsNullOrEmpty(name))
        {
            name = Convert.ToString(GetMember(item, "Desc") ?? "") ?? "";
        }

        return name.Trim();
    }

    private static object CoinExFirst(object obj)
    {
        if (obj is IList list)
        {
            return list.Count > 0 ? list[0] : null;
        }

        if (obj is Array arr)
        {
            return arr.Length > 0 ? arr.GetValue(0) : null;
        }

        return obj;
    }

    private static bool CoinExSendBuy(string uid, int tabIndex, int itemIndex, int count)
    {
        try
        {
            var shop = GetManagerInstance("ShopManager");
            if (shop == null)
            {
                return false;
            }

            MethodInfo send = null;
            var methods = shop.GetType().GetMethods(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            for (var i = 0; i < methods.Length; i++)
            {
                if (methods[i].Name != "SendBuy" || methods[i].GetParameters().Length != 6)
                {
                    continue;
                }

                send = methods[i];
                break;
            }

            if (send == null)
            {
                return false;
            }

            var currType = send.GetParameters()[5].ParameterType;
            object curr = CoinExCoins;
            if (currType.IsEnum)
            {
                curr = Enum.ToObject(currType, CoinExCoins);
            }

            send.Invoke(shop, new object[] { "购买商品", tabIndex, itemIndex, count, uid, curr });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("coin-ex buy EX " + RootMessage(ex));
            return false;
        }
    }
}
