using System;
using System.Collections;
using System.Reflection;
using System.Text;

/// <summary>
/// 中控「商店」。选一台窗口的队长打开对应商店并读商品，再给每个监控窗口的每个在线角色买一次。
/// 普通商店只读名字含「魔币」的页。大乱斗是商店页 8，巅峰赛是商店页 13，公会是商店页 7。百人走百人商店协议。
/// 数量由中控传入，默认 1。每个角色每个商品只发一次，不看结果。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int ShopKindCoin = 1;
    private const int ShopKindBrawl = 2;
    private const int ShopKindPeak = 3;
    private const int ShopKindHundred = 4;
    private const int ShopKindGuild = 5;
    private const int ShopBrawlTab = 8;
    private const int ShopPeakTab = 13;
    private const int ShopGuildTab = 7;
    private const int ShopWaitMs = 12000;

    private const int ShopPhaseOpen = 1;
    private const int ShopPhaseTabs = 2;
    private const int ShopPhaseItems = 3;

    private static bool _shopActive;
    private static int _shopPhase;
    private static int _shopKind;
    private static long _shopDeadline;
    private static string _shopUid = "";
    private static int _shopTab = -1;
    private static int _shopCurrency;
    private static bool _shopOpened;
    private static bool _shopItemSent;
    private static int _shopStatus;
    private static string _shopResult = "";

    /// <summary>开始读商品。立刻返回「已请求」，列表用 TryReadShopListFromControl 轮询。</summary>
    public static string TryShopListFromControl(string kind)
    {
        var which = ShopKindOf(kind);
        if (which == 0)
        {
            return "不认识的商店";
        }

        if (_shopActive)
        {
            return "正在获取";
        }

        var uid = GetCaptainUid();
        if (string.IsNullOrEmpty(uid))
        {
            uid = GetMainPlayerUidSafe();
        }

        if (string.IsNullOrEmpty(uid))
        {
            return "读不到队长";
        }

        _shopActive = true;
        _shopPhase = ShopPhaseOpen;
        _shopKind = which;
        _shopDeadline = NowMs() + ShopWaitMs;
        _shopUid = uid;
        _shopTab = which == ShopKindBrawl ? ShopBrawlTab
            : (which == ShopKindPeak ? ShopPeakTab : (which == ShopKindGuild ? ShopGuildTab : -1));
        _shopCurrency = 0;
        _shopOpened = false;
        _shopItemSent = false;
        _shopStatus = 0;
        _shopResult = "";
        return "已请求";
    }

    /// <summary>轮询。进行中是「等待中」，成功以「已列出」开头。</summary>
    public static string TryReadShopListFromControl()
    {
        if (_shopActive)
        {
            return "等待中";
        }

        return string.IsNullOrEmpty(_shopResult) ? "还没有获取" : _shopResult;
    }

    /// <summary>给本窗口每个在线角色买一次。成功以「已购买」开头。不检查商店是否成交。</summary>
    public static string TryShopBuyFromControl(string kind, string ids, int count, int tab, int currency)
    {
        var which = ShopKindOf(kind);
        if (which == 0)
        {
            return "不认识的商店";
        }

        if (count < 1)
        {
            count = 1;
        }

        if (count > 99)
        {
            count = 99;
        }

        if (which == ShopKindCoin && currency <= 0)
        {
            currency = CoinExCoins;
        }

        var wanted = ShopParseIds(ids);
        if (wanted.Count == 0)
        {
            return "没有商品";
        }

        var uids = SellStoneCollectUids();
        if (uids.Count == 0)
        {
            Tip("商店购买：没有角色");
            return "没有角色";
        }

        var sent = 0;
        for (var u = 0; u < uids.Count; u++)
        {
            for (var i = 0; i < wanted.Count; i++)
            {
                var ok = which == ShopKindHundred
                    ? ShopSendHundredBuy(uids[u], wanted[i], count)
                    : ShopSendBuy(uids[u], tab, wanted[i], count, currency);
                if (ok)
                {
                    sent++;
                }
            }
        }

        var note = "已购买 " + uids.Count + "人 " + wanted.Count + "件";
        Tip("商店购买：" + note);
        SetControlResult(true, note);
        WriteLog("shop-buy kind=" + which + " tab=" + tab + " sent=" + sent + " " + note);
        return note;
    }

    private static void TickShopBuy()
    {
        if (!_shopActive)
        {
            return;
        }

        try
        {
            if (NowMs() > _shopDeadline)
            {
                ShopFinish(false, "没有读到商品");
                return;
            }

            if (_shopKind == ShopKindHundred)
            {
                ShopTickHundred();
                return;
            }

            if (_shopKind == ShopKindCoin)
            {
                ShopTickCoin();
                return;
            }

            if (_shopKind == ShopKindGuild)
            {
                ShopTickGuild();
                return;
            }

            ShopTickOnline();
        }
        catch (Exception ex)
        {
            ShopFinish(false, "读商店失败 " + RootMessage(ex));
        }
    }

    private static void ShopTickCoin()
    {
        if (_shopPhase == ShopPhaseOpen)
        {
            if (!ShopSendStoreList(_shopUid, 1))
            {
                ShopFinish(false, "打不开商店");
                return;
            }

            _shopPhase = ShopPhaseTabs;
            return;
        }

        if (_shopPhase == ShopPhaseTabs)
        {
            if (!ShopFindCoinTab(out _shopTab, out _shopCurrency))
            {
                return;
            }

            ShopClearStoreInfo();
            _shopItemSent = CoinExSendItemList(_shopUid, _shopTab);
            if (!_shopItemSent)
            {
                ShopFinish(false, "请求魔币商品失败");
                return;
            }

            _shopPhase = ShopPhaseItems;
            return;
        }

        var info = ShopStoreInfo();
        if (info == null)
        {
            return;
        }

        var tab = Convert.ToInt32(GetMember(info, "TabIndex") ?? -1);
        if (tab != _shopTab)
        {
            return;
        }

        var items = GetMember(info, "Items") as IList;
        if (items == null || items.Count == 0)
        {
            return;
        }

        var text = ShopFormatOnline(items, _shopTab, _shopCurrency);
        ShopCloseQuiet("StoreMainPanel");
        ShopFinish(true, text);
    }

    private static void ShopTickOnline()
    {
        var panelName = _shopKind == ShopKindBrawl ? "FlurryPKPanel" : "RankPVPBattlePanel";
        if (_shopPhase == ShopPhaseOpen)
        {
            if (!ShopPanelShown(panelName))
            {
                if (!_shopOpened)
                {
                    _shopOpened = true;
                    if (!ShopOpenPanel(panelName))
                    {
                        ShopFinish(false, "打不开商店");
                        return;
                    }
                }

                return;
            }

            ShopBindUid(panelName);
            ShopClearCommodity();
            if (!ShopOpenShop(_shopUid, _shopTab))
            {
                ShopFinish(false, "请求商品失败");
                return;
            }

            _shopCurrency = ShopTabCurrency(_shopTab);
            _shopPhase = ShopPhaseItems;
            return;
        }

        var items = ShopCommodity();
        if (items == null || items.Count == 0)
        {
            return;
        }

        var storeId = Convert.ToInt32(ShopChildMember("mStoreId") ?? -1);
        if (storeId != _shopTab)
        {
            return;
        }

        if (_shopCurrency == 0)
        {
            _shopCurrency = ShopTabCurrency(_shopTab);
        }

        var text = ShopFormatOnline(items, _shopTab, _shopCurrency);
        if (_shopOpened)
        {
            ShopCloseQuiet(panelName);
        }

        ShopFinish(true, text);
    }

    private static void ShopTickGuild()
    {
        if (_shopPhase == ShopPhaseOpen)
        {
            if (!ShopPanelShown("FamilyShopMainPanel"))
            {
                if (!_shopOpened)
                {
                    _shopOpened = true;
                    if (!ShopOpenGuild(_shopUid))
                    {
                        ShopFinish(false, "打不开公会商店");
                        return;
                    }
                }

                return;
            }

            ShopClearGuildInfo();
            if (!ShopSendStoreList(_shopUid, ShopGuildTab))
            {
                ShopFinish(false, "请求公会商品失败");
                return;
            }

            _shopPhase = ShopPhaseItems;
            return;
        }

        var info = ShopGuildInfo();
        if (info == null)
        {
            return;
        }

        var tab = Convert.ToInt32(GetMember(info, "TabIndex") ?? -1);
        if (tab != ShopGuildTab)
        {
            return;
        }

        var items = GetMember(info, "Items") as IList;
        if (items == null || items.Count == 0)
        {
            return;
        }

        _shopCurrency = ShopTabCurrency(ShopGuildTab);
        if (_shopCurrency == 0)
        {
            _shopCurrency = ShopFirstTabCurrency();
        }

        var text = ShopFormatOnline(items, ShopGuildTab, _shopCurrency);
        if (_shopOpened)
        {
            ShopCloseQuiet("FamilyShopMainPanel");
        }

        ShopFinish(true, text);
    }

    private static bool ShopOpenGuild(string uid)
    {
        try
        {
            var panel = GetUiPanel("FamilyShopMainPanel");
            if (panel == null)
            {
                return false;
            }

            MethodInfo open = null;
            var methods = panel.GetType().GetMethods(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            for (var i = 0; i < methods.Length; i++)
            {
                var ps = methods[i].GetParameters();
                if (methods[i].Name == "Open" && ps.Length == 1 && ps[0].ParameterType == typeof(string))
                {
                    open = methods[i];
                    break;
                }
            }

            if (open == null)
            {
                return false;
            }

            open.Invoke(panel, new object[] { uid });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("shop guild open EX " + RootMessage(ex));
            return false;
        }
    }

    private static object ShopGuildInfo()
    {
        var child = FindExistingUiByType("FamilyStoreChildPanel", "FindChildPanelByType");
        if (child == null)
        {
            child = GetMember(GetUiPanel("FamilyShopMainPanel"), "m_storePanel");
        }

        return GetMember(child, "m_Info");
    }

    private static void ShopClearGuildInfo()
    {
        var child = FindExistingUiByType("FamilyStoreChildPanel", "FindChildPanelByType");
        if (child == null)
        {
            child = GetMember(GetUiPanel("FamilyShopMainPanel"), "m_storePanel");
        }

        if (child != null)
        {
            SetMember(child, "m_Info", null);
        }
    }

    private static int ShopFirstTabCurrency()
    {
        var tabs = GetMember(GetManagerInstance("ShopManager"), "shopType") as IList;
        if (tabs == null || tabs.Count == 0)
        {
            return 0;
        }

        return Convert.ToInt32(GetMember(tabs[0], "CurrencyType") ?? 0);
    }

    private static void ShopTickHundred()
    {
        if (_shopPhase == ShopPhaseOpen)
        {
            var panel = GetUiPanel("DoJoSecEditonPanel");
            if (panel != null)
            {
                SetMember(panel, "m_ShopInfo", null);
            }

            if (!ShopSendHundred("商店信息", _shopUid, -1, -1))
            {
                ShopFinish(false, "打不开百人商店");
                return;
            }

            _shopOpened = true;
            _shopPhase = ShopPhaseItems;
            return;
        }

        var info = GetMember(GetUiPanel("DoJoSecEditonPanel"), "m_ShopInfo");
        var shops = GetMember(info, "Shops") as IList;
        if (shops == null || shops.Count == 0)
        {
            return;
        }

        var text = ShopFormatHundred(shops);
        if (_shopOpened)
        {
            ShopCloseQuiet("DoJoSecEditonPanel");
        }

        ShopFinish(true, text);
    }

    private static void ShopBindUid(string panelName)
    {
        var panel = GetUiPanel(panelName);
        if (panel != null && !string.IsNullOrEmpty(_shopUid))
        {
            SetMember(panel, "m_Uid", _shopUid);
        }
    }

    private static void ShopCloseQuiet(string panelName)
    {
        try
        {
            TryCloseExistingUiPanel(panelName);
        }
        catch (Exception ex)
        {
            WriteLog("shop close EX " + RootMessage(ex));
        }
    }

    private static void ShopFinish(bool ok, string text)
    {
        _shopActive = false;
        _shopStatus = ok ? 1 : 2;
        _shopResult = text ?? "";
        var note = ok ? ("已列出 " + ShopCountLines(text) + " 件") : _shopResult;
        SetControlResult(ok, note);
        Tip("商店：" + note);
        WriteLog("shop-list kind=" + _shopKind + " " + note);
    }

    private static int ShopKindOf(string kind)
    {
        switch ((kind ?? "").Trim())
        {
            case "coin":
                return ShopKindCoin;
            case "brawl":
                return ShopKindBrawl;
            case "peak":
                return ShopKindPeak;
            case "hundred":
                return ShopKindHundred;
            case "guild":
                return ShopKindGuild;
            default:
                return 0;
        }
    }

    private static bool ShopFindCoinTab(out int tab, out int currency)
    {
        tab = -1;
        currency = 0;
        var tabs = GetMember(GetManagerInstance("ShopManager"), "shopType") as IList;
        if (tabs == null)
        {
            return false;
        }

        for (var i = 0; i < tabs.Count; i++)
        {
            var name = Convert.ToString(GetMember(tabs[i], "Name") ?? "") ?? "";
            if (name.IndexOf("魔币", StringComparison.Ordinal) < 0)
            {
                continue;
            }

            tab = Convert.ToInt32(GetMember(tabs[i], "Index") ?? -1);
            currency = Convert.ToInt32(GetMember(tabs[i], "CurrencyType") ?? 0);
            return tab >= 0;
        }

        return false;
    }

    private static int ShopTabCurrency(int tab)
    {
        var tabs = GetMember(GetManagerInstance("ShopManager"), "shopType") as IList;
        if (tabs == null)
        {
            return 0;
        }

        for (var i = 0; i < tabs.Count; i++)
        {
            var index = Convert.ToInt32(GetMember(tabs[i], "Index") ?? -1);
            if (index == tab)
            {
                return Convert.ToInt32(GetMember(tabs[i], "CurrencyType") ?? 0);
            }
        }

        return 0;
    }

    private static bool ShopSendStoreList(string uid, int tab)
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

            send.Invoke(shop, new object[] { "商店列表", uid, tab });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("shop store list EX " + RootMessage(ex));
            return false;
        }
    }

    private static bool ShopOpenShop(string uid, int tab)
    {
        try
        {
            var shop = GetManagerInstance("ShopManager");
            MethodInfo open = null;
            var methods = shop?.GetType().GetMethods(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (methods != null)
            {
                for (var i = 0; i < methods.Length; i++)
                {
                    if (methods[i].Name == "OpenShop" && methods[i].GetParameters().Length == 3)
                    {
                        open = methods[i];
                        break;
                    }
                }
            }

            if (shop == null || open == null)
            {
                return false;
            }

            open.Invoke(shop, new object[] { uid, tab, -1 });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("shop open EX " + RootMessage(ex));
            return false;
        }
    }

    private static bool ShopOpenPanel(string panelName)
    {
        try
        {
            var panel = GetUiPanel(panelName);
            if (panel == null)
            {
                return false;
            }

            MethodInfo open = null;
            var methods = panel.GetType().GetMethods(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            for (var i = 0; i < methods.Length; i++)
            {
                if (methods[i].Name == "Open" && methods[i].GetParameters().Length == 1)
                {
                    open = methods[i];
                    break;
                }
            }

            if (open == null)
            {
                return false;
            }

            var proto = Activator.CreateInstance(open.GetParameters()[0].ParameterType);
            open.Invoke(panel, new[] { proto });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("shop panel EX " + RootMessage(ex));
            return false;
        }
    }

    private static bool ShopPanelShown(string panelName)
    {
        var panel = GetUiPanel(panelName);
        if (panel == null)
        {
            return false;
        }

        var state = GetProp(panel, "eUIState") ?? GetMember(panel, "eUIState");
        return Convert.ToInt32(state ?? 0) == 3;
    }

    private static object ShopStoreInfo()
    {
        var panel = FindExistingUiByType("StoreMainPanel", "FindUIPanelByType");
        return GetMember(panel, "m_Info");
    }

    private static void ShopClearStoreInfo()
    {
        var panel = FindExistingUiByType("StoreMainPanel", "FindUIPanelByType");
        if (panel != null)
        {
            SetMember(panel, "m_Info", null);
        }
    }

    private static object ShopChild()
    {
        return FindExistingUiByType("StoreChildTempletePanel", "FindChildPanelByType");
    }

    private static object ShopChildMember(string name)
    {
        return GetMember(ShopChild(), name);
    }

    private static IList ShopCommodity()
    {
        return ShopChildMember("mCommodityList") as IList;
    }

    private static void ShopClearCommodity()
    {
        var child = ShopChild();
        if (child != null)
        {
            SetMember(child, "mCommodityList", null);
        }
    }

    private static string ShopFormatOnline(IList items, int tab, int currency)
    {
        var sb = new StringBuilder();
        sb.Append("已列出\t").Append(tab).Append('\t').Append(currency);
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var index = Convert.ToInt32(GetMember(item, "Index") ?? -1);
            if (index < 0)
            {
                continue;
            }

            var name = ShopGoodsName(item);
            var price = ShopGoodsPrice(item);
            sb.Append('\n').Append(index).Append('\t').Append(ShopClean(name)).Append('\t').Append(price);
        }

        return sb.ToString();
    }

    private static string ShopFormatHundred(IList shops)
    {
        var sb = new StringBuilder();
        sb.Append("已列出\t0\t0");
        for (var i = 0; i < shops.Count; i++)
        {
            var item = shops[i];
            var id = Convert.ToInt32(GetMember(item, "Id") ?? -1);
            if (id < 0)
            {
                continue;
            }

            var name = ShopGoodsName(item);
            var price = ShopGoodsPrice(item);
            sb.Append('\n').Append(id).Append('\t').Append(ShopClean(name)).Append('\t').Append(price);
        }

        return sb.ToString();
    }

    private static string ShopGoodsName(object item)
    {
        var name = CoinExItemName(item);
        if (!string.IsNullOrEmpty(name))
        {
            return name;
        }

        var award = CoinExFirst(GetMember(item, "Items"));
        if (award != null)
        {
            var data = GetMember(award, "Item");
            name = Convert.ToString(GetMember(data, "Name") ?? "") ?? "";
        }

        if (string.IsNullOrEmpty(name))
        {
            name = Convert.ToString(GetMember(item, "Name") ?? "") ?? "";
        }

        return name.Trim();
    }

    private static int ShopGoodsPrice(object item)
    {
        var special = Convert.ToInt32(GetMember(item, "Special") ?? 0);
        if (special > 0)
        {
            return special;
        }

        var price = GetMember(item, "Price");
        if (price is IList list)
        {
            var first = list.Count > 0 ? list[0] : null;
            return Convert.ToInt32(GetMember(first, "Count") ?? 0);
        }

        try
        {
            return Convert.ToInt32(price ?? 0);
        }
        catch
        {
            return 0;
        }
    }

    private static bool ShopSendBuy(string uid, int tab, int index, int count, int currency)
    {
        try
        {
            var shop = GetManagerInstance("ShopManager");
            MethodInfo send = null;
            var methods = shop?.GetType().GetMethods(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (methods != null)
            {
                for (var i = 0; i < methods.Length; i++)
                {
                    if (methods[i].Name == "SendBuy" && methods[i].GetParameters().Length == 6)
                    {
                        send = methods[i];
                        break;
                    }
                }
            }

            if (shop == null || send == null)
            {
                return false;
            }

            var currType = send.GetParameters()[5].ParameterType;
            object curr = currency;
            if (currType.IsEnum)
            {
                curr = Enum.ToObject(currType, currency);
            }

            send.Invoke(shop, new object[] { "购买商品", tab, index, count, uid, curr });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("shop buy EX " + RootMessage(ex));
            return false;
        }
    }

    private static bool ShopSendHundredBuy(string uid, int shopId, int count)
    {
        return ShopSendHundred("购买商品", uid, shopId, count);
    }

    private static bool ShopSendHundred(string type, string uid, int shopId, int count)
    {
        try
        {
            var mgr = GetManagerInstance("BountyOfferedManager");
            MethodInfo send = null;
            var methods = mgr?.GetType().GetMethods(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (methods != null)
            {
                for (var i = 0; i < methods.Length; i++)
                {
                    if (methods[i].Name == "SendHunderdDoJoSecEditonMsg"
                        && methods[i].GetParameters().Length == 7)
                    {
                        send = methods[i];
                        break;
                    }
                }
            }

            if (mgr == null || send == null)
            {
                return false;
            }

            send.Invoke(mgr, new object[] { type, uid, -1, shopId, count, -1, -1 });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("shop hundred EX " + RootMessage(ex));
            return false;
        }
    }

    private static System.Collections.Generic.List<int> ShopParseIds(string ids)
    {
        var list = new System.Collections.Generic.List<int>();
        var parts = (ids ?? "").Split(new[] { ',', ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out var id) || id < 0 || list.Contains(id))
            {
                continue;
            }

            list.Add(id);
        }

        return list;
    }

    private static string ShopClean(string text)
    {
        var name = (text ?? "").Trim();
        if (name.Length == 0)
        {
            return "商品";
        }

        return name.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }

    private static int ShopCountLines(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var n = 0;
        var lines = text.Split('\n');
        for (var i = 1; i < lines.Length; i++)
        {
            if (lines[i].Length > 0)
            {
                n++;
            }
        }

        return n;
    }
}
