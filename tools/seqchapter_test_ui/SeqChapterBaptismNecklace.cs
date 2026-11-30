using System;
using System.Collections;
using System.Reflection;

/// <summary>
/// 脚本页「循环洗礼项链」。原来的「存入试炼通过证明」按钮改成这个。
/// 魔币交易：增加商品，Proto_TradeList.Type=3，Index 里放数量。钻石是 Type=4。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const string BaptismNeckTitle = "循环洗礼项链";
    private const string BaptismNeckNpc = "魔法大学校长";
    private const int BaptismNeckFloor = 4401;
    private const int BaptismNeckX = 21;
    private const int BaptismNeckY = 12;
    private const int BaptismNeckNpcX = 22;
    private const int BaptismNeckNpcY = 12;
    private const long BaptismNeckGoldLo = 100000;
    private const long BaptismNeckGoldHi = 100099;
    private const long BaptismNeckMemberLo = 1000;
    private const long BaptismNeckMemberHi = 100000;
    private const int BaptismNeckPay = 100;
    private const long BaptismNeckDelayMs = 1000;

    private const int NeckTalk = 1;
    private const int NeckStore = 2;
    private const int NeckShopOpen = 3;
    private const int NeckShopTab = 4;
    private const int NeckShopBuy = 5;
    private const int NeckShopWait = 6;
    private const int NeckConfirm = 7;
    private const int NeckTradeAsk = 8;
    private const int NeckTradeAccept = 9;
    private const int NeckTradePut = 10;
    private const int NeckTradeLock = 11;
    private const int NeckTradeSure = 12;
    private const int NeckTradeWait = 13;
    private const int NeckTake = 14;
    private const int NeckTakeWait = 15;

    private static bool _baptismNeckActive;
    private static int _baptismNeckPhase;
    private static int _baptismNeckRound;
    private static int _baptismNeckTries;
    private static int _baptismNeckTab = -1;
    private static int _baptismNeckSealIndex = -1;
    private static bool _baptismNeckListSent;
    private static bool _baptismNeckInTrade;
    private static long _baptismNeckSinceMs;
    private static long _baptismNeckDelayUntilMs;
    private static long _baptismNeckGoldBefore;
    private static long _baptismNeckMemberBefore;
    private static string _baptismNeckCaptain = "";
    private static string _baptismNeckMember = "";
    private static string _baptismNeckNote = "";

    private static void ToggleBaptismNecklace()
    {
        if (_baptismNeckActive)
        {
            BaptismNeckStop("已手动停止", false);
            RefreshScriptTabIfVisible();
            return;
        }

        var err = BaptismNeckBegin();
        if (!string.IsNullOrEmpty(err))
        {
            Tip(BaptismNeckTitle + "：" + err);
        }

        RefreshScriptTabIfVisible();
    }

    private static string BaptismNeckBegin()
    {
        if (_dojoRunActive || _dojoHellActive || _floraHealActive || _banshanTestActive
            || _fullScriptActive || _brawlSignActive || _crystalChallengeActive
            || _moneyFarmActive || _brownActive || _petSplitActive || _hangNavActive
            || _sellStoneActive || _coinExActive || _saveGoldActive || _baptismReadyActive
            || _baptismSellActive || _baptismAppraiseActive
            || FindSuperBankRunning() || _playerTradeActive)
        {
            return "请先停其它脚本";
        }

        if (!IsLocalCaptain())
        {
            return "请在队长客户端运行";
        }

        if (IsInBattleNow())
        {
            return "战斗中不能开始";
        }

        var captain = GetCaptainUid() ?? "";
        if (string.IsNullOrEmpty(captain))
        {
            return "没有队长";
        }

        var why = BaptismNeckCheck(captain, true);
        if (!string.IsNullOrEmpty(why))
        {
            return why;
        }

        if (GetEncounterStatus() != 0)
        {
            TrySendLocalAutoBattle("停止挂机");
        }

        _baptismNeckActive = true;
        _baptismNeckCaptain = captain;
        _baptismNeckMember = "";
        _baptismNeckRound = 1;
        _baptismNeckInTrade = false;
        _baptismNeckListSent = false;
        _baptismNeckTab = -1;
        _baptismNeckSealIndex = -1;
        BaptismNeckEnter(NeckTalk, "第1轮 点" + BaptismNeckNpc);
        Tip(BaptismNeckTitle + "：第1轮");
        WriteLog("baptism-neck start");
        RefreshScriptRunStatus();
        return null;
    }

    private static void TickBaptismNecklace()
    {
        if (!_baptismNeckActive)
        {
            return;
        }

        try
        {
            var now = NowMs();
            if (_baptismNeckDelayUntilMs > 0 && now < _baptismNeckDelayUntilMs)
            {
                return;
            }

            _baptismNeckDelayUntilMs = 0;
            if (IsInBattleNow())
            {
                _baptismNeckNote = "战斗中，等出战";
                RefreshScriptRunStatus();
                return;
            }

            switch (_baptismNeckPhase)
            {
                case NeckTalk: BaptismNeckTickTalk(); break;
                case NeckStore: BaptismNeckTickStore(); break;
                case NeckShopOpen: BaptismNeckTickShopOpen(); break;
                case NeckShopTab: BaptismNeckTickShopTab(now); break;
                case NeckShopBuy: BaptismNeckTickShopBuy(); break;
                case NeckShopWait: BaptismNeckTickShopWait(now); break;
                case NeckConfirm: BaptismNeckTickConfirm(); break;
                case NeckTradeAsk: BaptismNeckTickTradeAsk(); break;
                case NeckTradeAccept: BaptismNeckTickTradeAccept(); break;
                case NeckTradePut: BaptismNeckTickTradePut(); break;
                case NeckTradeLock: BaptismNeckTickTradeLock(); break;
                case NeckTradeSure: BaptismNeckTickTradeSure(); break;
                case NeckTradeWait: BaptismNeckTickTradeWait(now); break;
                case NeckTake: BaptismNeckTickTake(now); break;
                case NeckTakeWait: BaptismNeckTickTakeWait(); break;
            }
        }
        catch (Exception ex)
        {
            WriteLog("baptism-neck EX " + RootMessage(ex));
            BaptismNeckStop("异常", false);
        }
    }

    private static void BaptismNeckTickTalk()
    {
        if (IsDialoguePanelOpen())
        {
            BaptismNeckEnter(NeckStore, "对话已开，存证明");
            return;
        }

        _baptismNeckTries++;
        if (_baptismNeckTries > 8)
        {
            BaptismNeckStop("没点到" + BaptismNeckNpc, false);
            return;
        }

        if (!TryLookNpcByNameNear(BaptismNeckNpc, BaptismNeckNpcX, BaptismNeckNpcY)
            && !TryLookNpcAt(BaptismNeckNpcX, BaptismNeckNpcY))
        {
            _baptismNeckNote = "找" + BaptismNeckNpc;
        }
        else
        {
            _baptismNeckNote = "已点" + BaptismNeckNpc + "，先不点确定";
        }

        _baptismNeckDelayUntilMs = NowMs() + 800;
        RefreshScriptRunStatus();
    }

    private static void BaptismNeckTickStore()
    {
        if (!IsDialoguePanelOpen())
        {
            if (_baptismNeckTries > 0)
            {
                BaptismNeckStop("存证明时对话关了", false);
                return;
            }

            BaptismNeckEnter(NeckTalk, "对话关了，再点");
            return;
        }

        if (BaptismReadyBagState(_baptismNeckCaptain, TrialPassProofKeyword) != 1)
        {
            BaptismNeckEnter(NeckShopOpen, "证明已不在背包");
            WriteLog("baptism-neck proof left bag");
            return;
        }

        if (_baptismNeckTries == 0)
        {
            if (!StoreBagItemsToPersonalBank(_baptismNeckCaptain, TrialPassProofKeyword))
            {
                BaptismNeckStop("存入" + TrialPassProofKeyword + "失败", false);
                return;
            }

            _baptismNeckTries = 1;
            _baptismNeckNote = "已存证明，等背包";
            _baptismNeckDelayUntilMs = NowMs() + 800;
            RefreshScriptRunStatus();
            WriteLog("baptism-neck stored proof");
            return;
        }

        if (NowMs() - _baptismNeckSinceMs > 4000)
        {
            BaptismNeckStop("证明还在背包", false);
        }
    }

    private static void BaptismNeckTickShopOpen()
    {
        _baptismNeckListSent = false;
        _baptismNeckTab = -1;
        _baptismNeckSealIndex = -1;
        if (!CoinExSendOpen(_baptismNeckCaptain))
        {
            BaptismNeckStop("打开商店失败", false);
            return;
        }

        BaptismNeckEnter(NeckShopTab, "等商城页签");
        _baptismNeckDelayUntilMs = NowMs() + BaptismNeckDelayMs;
    }

    private static void BaptismNeckTickShopTab(long now)
    {
        var err = BaptismNeckSendCoinList();
        if (!string.IsNullOrEmpty(err))
        {
            BaptismNeckStop(err, false);
            return;
        }

        if (_baptismNeckListSent)
        {
            BaptismNeckEnter(NeckShopBuy, "等封印卡");
            _baptismNeckDelayUntilMs = now + BaptismNeckDelayMs;
            return;
        }

        if (now - _baptismNeckSinceMs > 8000)
        {
            BaptismNeckStop("没打开魔币页", false);
        }
    }

    private static void BaptismNeckTickShopBuy()
    {
        string why;
        int index;
        int price;
        if (!BaptismNeckFindSeal(out index, out price, out why))
        {
            if (NowMs() - _baptismNeckSinceMs > 8000)
            {
                BaptismNeckStop(string.IsNullOrEmpty(why) ? "魔币页没有封印卡lv1" : why, false);
            }

            return;
        }

        _baptismNeckSealIndex = index;
        _baptismNeckGoldBefore = GetPlayerUnbindGold(_baptismNeckCaptain);
        if (!CoinExSendBuy(_baptismNeckCaptain, _baptismNeckTab, index, 1))
        {
            BaptismNeckStop("购买封印卡失败", false);
            return;
        }

        BaptismNeckEnter(NeckShopWait, "已买封印卡 价" + price);
        WriteLog("baptism-neck buy seal index=" + index + " price=" + price
                 + " gold=" + _baptismNeckGoldBefore);
    }

    private static void BaptismNeckTickShopWait(long now)
    {
        var gold = GetPlayerUnbindGold(_baptismNeckCaptain);
        if (gold < _baptismNeckGoldBefore && gold < BaptismNeckGoldLo)
        {
            try
            {
                TryCloseExistingUiPanel("StoreMainPanel");
            }
            catch
            {
                // ignore
            }

            BaptismNeckEnter(NeckConfirm, "非绑" + gold + "，点确定");
            WriteLog("baptism-neck gold after buy " + gold);
            return;
        }

        if (now - _baptismNeckSinceMs < 8000)
        {
            _baptismNeckNote = "等非绑下降 现" + gold;
            RefreshScriptRunStatus();
            return;
        }

        _baptismNeckTries++;
        if (_baptismNeckTries < 2 && _baptismNeckSealIndex >= 0
            && CoinExSendBuy(_baptismNeckCaptain, _baptismNeckTab, _baptismNeckSealIndex, 1))
        {
            _baptismNeckSinceMs = now;
            _baptismNeckNote = "重买封印卡";
            RefreshScriptRunStatus();
            return;
        }

        BaptismNeckStop("购买后非绑仍有" + gold, false);
    }

    private static void BaptismNeckTickConfirm()
    {
        try
        {
            TryCloseExistingUiPanel("StoreMainPanel");
        }
        catch
        {
            // ignore
        }

        if (!IsDialoguePanelOpen())
        {
            if (_baptismNeckTries > 0)
            {
                BaptismNeckEnter(NeckTradeAsk, "对话结束，找队员");
                return;
            }

            BaptismNeckStop("对话已经关了", false);
            return;
        }

        _baptismNeckTries++;
        if (_baptismNeckTries > 20)
        {
            BaptismNeckStop("对话点不完", false);
            return;
        }

        TryAutoPickDialogue();
        _baptismNeckNote = "点确定 " + _baptismNeckTries;
        _baptismNeckDelayUntilMs = NowMs() + 600;
        RefreshScriptRunStatus();
    }

    private static void BaptismNeckTickTradeAsk()
    {
        var member = BaptismNeckRichestMember();
        if (string.IsNullOrEmpty(member))
        {
            BaptismNeckStop("没有可交易的队员", false);
            return;
        }

        _baptismNeckMember = member;
        _baptismNeckMemberBefore = GetPlayerUnbindGold(member);
        _baptismNeckGoldBefore = GetPlayerUnbindGold(_baptismNeckCaptain);
        if (!TryTradeSendRaw("请求交易", _baptismNeckCaptain, member, null))
        {
            BaptismNeckStop("请求交易失败", false);
            return;
        }

        _baptismNeckInTrade = true;
        BaptismNeckEnter(NeckTradeAccept, "队员请求交易");
        _baptismNeckDelayUntilMs = NowMs() + 800;
        WriteLog("baptism-neck trade ask member尾" + TailUid(member)
                 + " gold=" + _baptismNeckMemberBefore);
    }

    private static void BaptismNeckTickTradeAccept()
    {
        if (!TryTradeSendRaw("开始交易", _baptismNeckMember, _baptismNeckCaptain, null))
        {
            BaptismNeckStop("接受交易失败", false);
            return;
        }

        BaptismNeckEnter(NeckTradePut, "摆100魔币");
        _baptismNeckDelayUntilMs = NowMs() + 800;
    }

    private static void BaptismNeckTickTradePut()
    {
        if (!BaptismNeckPutGold(_baptismNeckMember, BaptismNeckPay))
        {
            BaptismNeckStop("摆魔币失败", false);
            return;
        }

        BaptismNeckEnter(NeckTradeLock, "已摆100魔币");
        _baptismNeckDelayUntilMs = NowMs() + 600;
    }

    private static void BaptismNeckTickTradeLock()
    {
        if (!TryTradeSendRaw("锁定交易", null, _baptismNeckMember, null)
            || !TryTradeSendRaw("锁定交易", null, _baptismNeckCaptain, null))
        {
            BaptismNeckStop("锁定交易失败", false);
            return;
        }

        BaptismNeckEnter(NeckTradeSure, "双方锁定");
        _baptismNeckDelayUntilMs = NowMs() + 600;
    }

    private static void BaptismNeckTickTradeSure()
    {
        if (ReadCurrSecurityCodeFlag() != 0)
        {
            BaptismNeckStop("交易需要安全锁", false);
            return;
        }

        if (!TryTradeSendRaw("确认交易", null, _baptismNeckMember, null)
            || !TryTradeSendRaw("确认交易", null, _baptismNeckCaptain, null))
        {
            BaptismNeckStop("确认交易失败", false);
            return;
        }

        BaptismNeckEnter(NeckTradeWait, "等魔币到账");
    }

    private static void BaptismNeckTickTradeWait(long now)
    {
        var captain = GetPlayerUnbindGold(_baptismNeckCaptain);
        var member = GetPlayerUnbindGold(_baptismNeckMember);
        if (captain >= _baptismNeckGoldBefore + BaptismNeckPay
            && member <= _baptismNeckMemberBefore - BaptismNeckPay)
        {
            _baptismNeckInTrade = false;
            TryTradeSendRaw("关闭交易", null, _baptismNeckCaptain, null);
            TryTradeSendRaw("关闭交易", null, _baptismNeckMember, null);
            BaptismNeckEnter(NeckTake, "取回证明");
            ClearPersonalBankItemCache(_baptismNeckCaptain);
            TryOpenRemotePersonalItemBank(_baptismNeckCaptain);
            WriteLog("baptism-neck traded cap=" + captain + " member=" + member);
            return;
        }

        if (now - _baptismNeckSinceMs > 8000)
        {
            BaptismNeckStop("100魔币没交易到 队长" + captain + " 队员" + member, false);
        }
    }

    private static void BaptismNeckTickTake(long now)
    {
        var uid = _baptismNeckCaptain;
        var bank = CountPersonalBankItemByKeyword(uid, TrialPassProofKeyword);
        if (bank < 0)
        {
            _baptismNeckTries++;
            if (_baptismNeckTries > 25)
            {
                TryDismissItemBankAfterStore(uid);
                BaptismNeckStop("个人仓库没有打开", false);
                return;
            }

            if (_baptismNeckTries % 5 == 0)
            {
                TryOpenRemotePersonalItemBank(uid);
            }

            _baptismNeckNote = "等个人仓库";
            _baptismNeckDelayUntilMs = now + 300;
            RefreshScriptRunStatus();
            return;
        }

        if (bank <= 0)
        {
            TryDismissItemBankAfterStore(uid);
            BaptismNeckStop("个人仓库没有" + TrialPassProofKeyword, false);
            return;
        }

        int bankIdx;
        if (!TryFindPersonalBankIndexByKeyword(uid, TrialPassProofKeyword, out bankIdx)
            || !TrySendPersonalBankTakeNum(uid, bankIdx, 1))
        {
            TryDismissItemBankAfterStore(uid);
            BaptismNeckStop("取出证明失败", false);
            return;
        }

        TryDismissItemBankAfterStore(uid);
        BaptismNeckEnter(NeckTakeWait, "等证明进背包");
        _baptismNeckDelayUntilMs = now + 800;
    }

    private static void BaptismNeckTickTakeWait()
    {
        if (BaptismReadyBagState(_baptismNeckCaptain, TrialPassProofKeyword) != 1)
        {
            BaptismNeckStop("取出后背包仍无证明", false);
            return;
        }

        _baptismNeckRound++;
        var why = BaptismNeckCheck(_baptismNeckCaptain, false);
        if (!string.IsNullOrEmpty(why))
        {
            BaptismNeckStop("第" + (_baptismNeckRound - 1) + "轮完成，下轮" + why, true);
            return;
        }

        Tip(BaptismNeckTitle + "：第" + (_baptismNeckRound - 1) + "轮完成");
        BaptismNeckEnter(NeckTalk, "第" + _baptismNeckRound + "轮 点" + BaptismNeckNpc);
        WriteLog("baptism-neck next round " + _baptismNeckRound);
    }

    private static string BaptismNeckCheck(string captain, bool requireProof)
    {
        int floor;
        string floorName;
        int mapRes;
        TryGetCurrentMapInfo(out floor, out floorName, out mapRes);
        TryGetPlayerXY(out var x, out var y);
        if (floor != BaptismNeckFloor || x != BaptismNeckX || y != BaptismNeckY)
        {
            return "不在" + BaptismNeckFloor + "(" + BaptismNeckX + "," + BaptismNeckY
                   + ") 现" + floor + " " + x + "," + y;
        }

        var people = BaptismReadyPeople();
        if (people.Count == 0)
        {
            return "没有在线角色";
        }

        var members = 0;
        for (var i = 0; i < people.Count; i++)
        {
            var uid = people[i];
            var label = uid == captain ? "队长" : "队员";
            if (CountBagEmptySlots(uid) <= 0)
            {
                return label + "没有空格";
            }

            var gold = GetPlayerUnbindGold(uid);
            if (uid == captain)
            {
                if (requireProof && BaptismReadyBagState(uid, TrialPassProofKeyword) != 1)
                {
                    return "队长没有" + TrialPassProofKeyword;
                }

                if (gold < BaptismNeckGoldLo || gold > BaptismNeckGoldHi)
                {
                    return "队长非绑" + gold + " 不在" + BaptismNeckGoldLo + "到" + BaptismNeckGoldHi;
                }

                continue;
            }

            members++;
            if (gold <= BaptismNeckMemberLo || gold >= BaptismNeckMemberHi)
            {
                return "队员非绑" + gold + " 须大于" + BaptismNeckMemberLo + "且小于" + BaptismNeckMemberHi;
            }
        }

        if (members <= 0)
        {
            return "没有队员";
        }

        return null;
    }

    private static string BaptismNeckRichestMember()
    {
        var people = BaptismReadyPeople();
        string best = "";
        long bestGold = long.MinValue;
        for (var i = 0; i < people.Count; i++)
        {
            var uid = people[i];
            if (string.IsNullOrEmpty(uid) || uid == _baptismNeckCaptain)
            {
                continue;
            }

            var gold = GetPlayerUnbindGold(uid);
            if (gold > bestGold)
            {
                bestGold = gold;
                best = uid;
            }
        }

        return best;
    }

    private static string BaptismNeckSendCoinList()
    {
        var shop = GetManagerInstance("ShopManager");
        var tabs = GetMember(shop, "shopType") as IList;
        if (tabs == null || tabs.Count == 0)
        {
            _baptismNeckNote = "等商城页签";
            RefreshScriptRunStatus();
            return null;
        }

        object coinTab = null;
        for (var i = 0; i < tabs.Count; i++)
        {
            var name = Convert.ToString(GetMember(tabs[i], "Name") ?? "") ?? "";
            if (name.IndexOf("魔币", StringComparison.Ordinal) >= 0)
            {
                coinTab = tabs[i];
                break;
            }
        }

        if (coinTab == null)
        {
            return "页签里没有魔币";
        }

        _baptismNeckTab = Convert.ToInt32(GetMember(coinTab, "Index") ?? -1);
        var panel = FindExistingUiByType("StoreMainPanel", "FindUIPanelByType");
        if (panel == null || !IsUnityObjectActive(panel))
        {
            _baptismNeckNote = "等商店窗口";
            RefreshScriptRunStatus();
            return null;
        }

        if (!_baptismNeckListSent)
        {
            CoinExClickCoinToggle(panel);
            _baptismNeckListSent = CoinExSendItemList(_baptismNeckCaptain, _baptismNeckTab);
            WriteLog("baptism-neck tab=" + _baptismNeckTab + " sent=" + _baptismNeckListSent);
        }

        return _baptismNeckListSent ? null : "请求魔币商品失败";
    }

    private static bool BaptismNeckFindSeal(out int index, out int price, out string why)
    {
        index = -1;
        price = 0;
        why = "";
        var panel = FindExistingUiByType("StoreMainPanel", "FindUIPanelByType");
        var info = GetMember(panel, "m_Info");
        if (info == null)
        {
            return false;
        }

        var tab = Convert.ToInt32(GetMember(info, "TabIndex") ?? -1);
        if (_baptismNeckTab >= 0 && tab != _baptismNeckTab)
        {
            return false;
        }

        var items = GetMember(info, "Items") as IList;
        if (items == null || items.Count == 0)
        {
            return false;
        }

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var name = (CoinExItemName(item) ?? "").Trim().ToLowerInvariant();
            name = name.Replace(" ", "").Replace(".", "");
            if (name.IndexOf("封印卡", StringComparison.Ordinal) < 0
                || name.IndexOf("lv1", StringComparison.Ordinal) < 0)
            {
                continue;
            }

            var itemPrice = Convert.ToInt32(GetMember(item, "Price") ?? 0);
            if (itemPrice != BaptismNeckPay)
            {
                continue;
            }

            index = Convert.ToInt32(GetMember(item, "Index") ?? -1);
            price = itemPrice;
            if (index >= 0)
            {
                return true;
            }
        }

        why = "魔币页没有100魔币的封印卡lv1";
        return false;
    }

    private static bool BaptismNeckPutGold(string uid, int amount)
    {
        try
        {
            var listType = FindType("Proto_TradeList") ?? FindTypeBySimpleName("Proto_TradeList");
            if (listType == null)
            {
                return false;
            }

            var tradeList = Activator.CreateInstance(listType);
            SetMember(tradeList, "Type", 3);
            var indexProp = listType.GetProperty("Index", BindingFlags.Public | BindingFlags.Instance);
            var indexObj = indexProp?.GetValue(tradeList, null);
            var add = indexObj?.GetType().GetMethod("Add", new[] { typeof(int) });
            if (add == null)
            {
                return false;
            }

            add.Invoke(indexObj, new object[] { amount });
            return TryTradeSendRaw("增加商品", null, uid, tradeList);
        }
        catch (Exception ex)
        {
            WriteLog("baptism-neck put gold EX " + RootMessage(ex));
            return false;
        }
    }

    private static void BaptismNeckEnter(int phase, string note)
    {
        _baptismNeckPhase = phase;
        _baptismNeckNote = note ?? "";
        _baptismNeckSinceMs = NowMs();
        _baptismNeckTries = 0;
        RefreshScriptRunStatus();
    }

    private static void BaptismNeckStop(string reason, bool success)
    {
        _baptismNeckActive = false;
        _baptismNeckPhase = 0;
        _baptismNeckDelayUntilMs = 0;
        _baptismNeckNote = reason ?? "";
        try
        {
            TryCloseExistingUiPanel("StoreMainPanel");
        }
        catch
        {
            // ignore
        }

        if (_baptismNeckInTrade)
        {
            TryTradeSendRaw("关闭交易", null, _baptismNeckCaptain, null);
            if (!string.IsNullOrEmpty(_baptismNeckMember))
            {
                TryTradeSendRaw("关闭交易", null, _baptismNeckMember, null);
            }

            _baptismNeckInTrade = false;
        }

        var note = reason ?? "";
        Tip((success ? BaptismNeckTitle + "：" : BaptismNeckTitle + "失败：") + note);
        WriteLog("baptism-neck stop ok=" + success + " " + note);
        RefreshScriptTabIfVisible();
        RefreshScriptRunStatus();
    }
}
