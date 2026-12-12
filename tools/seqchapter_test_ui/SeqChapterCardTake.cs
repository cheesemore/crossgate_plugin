using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

/// <summary>
/// 中控「取卡」。队长打开超银，按种族 + 普银金 + 套数出方案，再按方案取出并兑换。
/// 只升同种族同字母：普→银 3 张 + 500 非绑定金币，银→金 4 张 + 800。不降级，不超过目标等级。
/// 四张字母都够、队长非绑定金币也够，才允许执行。同一种兑换一次发包，Count 填张数（官方商店 itemNum）。不同兑换包间隔 0.5 秒。不打开兑换商店。
/// </summary>
public static partial class SeqChapterTestUi
{
    private static readonly string[] CardTakeRaces =
    {
        "人形", "龙系", "不死", "飞行", "昆虫", "植物", "野兽", "特殊", "金属",
    };

    private static readonly string[] CardTakeLetters = { "A", "B", "C", "D" };
    private static readonly string[] CardTakeTiers = { "普卡", "银卡", "金卡" };

    private const int CardTakePhaseWaitUi = 1;
    private const int CardTakePhaseWaitList = 2;
    private const int CardTakePhaseSteps = 3;
    private const int CardTakePhaseClose = 4;

    private const int CardTakeModePlan = 1;
    private const int CardTakeModeRun = 2;
    private const int CardTakeOpTake = 1;
    private const int CardTakeOpExch = 2;
    private const int CardTakeOpSnap = 3;
    private const int CardTakeOpWait = 4;
    private const int CardTakeEmptyNeed = 13;
    private const int CardTakeOpenWaitMs = 15000;
    private const int CardTakeBagWaitMs = 12000;
    private const int CardTakeExchGapMs = 500;
    private const int CardTakePanelHoldMs = 1000;

    private static bool _cardTakeActive;
    private static bool _cardTakeCanRun;
    private static bool _cardTakeFailed;
    private static bool _cardTakeOpened;
    private static bool _cardTakeDismissed;
    private static bool _cardTakeAwait;
    private static int _cardTakeMode;
    private static int _cardTakePhase;
    private static int _cardTakeRace;
    private static int _cardTakeTier;
    private static int _cardTakeSets;
    private static int _cardTakeStep;
    private static int _cardTakeBagBase;
    private static int _cardTakeBagItem;
    private static int _cardTakeBagNeed;
    private static int _cardTakeSnap;
    private static int _cardTakeTakeStage;
    private static int _cardTakeLeft;
    private static int _cardTakeChunk;
    private static int _cardTakeBankBefore;
    private static long _cardTakeShownAt;
    private static long _cardTakeOpenedAt;
    private static long _cardTakeLastOpenMs;
    private static long _cardTakeDeadline;
    private static long _cardTakeListSince;
    private static long _cardTakeStepAt;
    private static long _cardTakeDismissAt;
    private static string _cardTakeUid = "";
    private static string _cardTakeTitle = "";
    private static string _cardTakeNote = "";
    private static string _cardTakeResult = "";
    private static string _cardTakeSummary = "";
    private static string _cardTakeSig = "";
    private static List<CardTakeOp> _cardTakeSteps;

    private sealed class CardTakeOp
    {
        public int Kind;
        public int ItemId;
        public int Count;
        public int Dungeon;
        public int ExchangeId;
        public int BankIndex;
        public string Note;
    }

    private sealed class CardTakeLetter
    {
        public int HavePu;
        public int HaveAg;
        public int HaveAu;
        public int TakePu;
        public int TakeAg;
        public int TakeAu;
        public int CraftAg;
        public int CraftAu;
        public long Gold;
        public bool Ok;
        public int Achievable;
    }

    /// <summary>开始读超银并出方案。立刻返回「已请求」，方案用 TryReadCardTakeFromControl 轮询。</summary>
    public static string TryCardTakePlanFromControl(int race, int tier, int sets)
    {
        if (_cardTakeActive)
        {
            return "正在进行";
        }

        if (race < 0 || race >= CardTakeRaces.Length)
        {
            return "种族不对";
        }

        if (tier < 0 || tier >= CardTakeTiers.Length)
        {
            return "等级不对";
        }

        if (sets < 1 || sets > 999)
        {
            return "套数请填1到999";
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

        _cardTakeCanRun = false;
        _cardTakeFailed = false;
        _cardTakeOpened = false;
        _cardTakeDismissed = false;
        _cardTakeAwait = false;
        _cardTakeMode = CardTakeModePlan;
        _cardTakePhase = 0;
        _cardTakeRace = race;
        _cardTakeTier = tier;
        _cardTakeSets = sets;
        _cardTakeUid = uid;
        _cardTakeTitle = CardTakeRaces[race] + CardTakeTiers[tier] + " " + sets + "套";
        _cardTakeNote = "打开超银";
        _cardTakeResult = "";
        _cardTakeSummary = "";
        _cardTakeSig = "";
        _cardTakeSteps = null;
        _cardTakeActive = true;
        WriteLog("card-take plan " + _cardTakeTitle + " uid尾" + TailUid(uid));
        return "已请求";
    }

    /// <summary>轮询。进行中是「等待中」或「执行中」，方案以「已分析」或「不够」开头。</summary>
    public static string TryReadCardTakeFromControl()
    {
        if (_cardTakeActive)
        {
            if (_cardTakeMode == CardTakeModeRun)
            {
                var total = _cardTakeSteps == null ? 0 : _cardTakeSteps.Count;
                return "执行中\t" + _cardTakeStep + "\t" + total + "\t" + (_cardTakeNote ?? "");
            }

            return "等待中";
        }

        return string.IsNullOrEmpty(_cardTakeResult) ? "还没有方案" : _cardTakeResult;
    }

    /// <summary>按刚出的方案执行。成功开始时返回「已开始」。</summary>
    public static string TryCardTakeRunFromControl()
    {
        if (_cardTakeActive)
        {
            return "正在进行";
        }

        if (!_cardTakeCanRun || _cardTakeSteps == null)
        {
            return "请先取方案";
        }

        if (string.IsNullOrEmpty(_cardTakeUid))
        {
            return "读不到队长";
        }

        _cardTakeCanRun = false;
        _cardTakeFailed = false;
        _cardTakeOpened = false;
        _cardTakeDismissed = false;
        _cardTakeAwait = false;
        _cardTakeMode = CardTakeModeRun;
        _cardTakePhase = 0;
        _cardTakeStep = 0;
        _cardTakeNote = "打开超银";
        _cardTakeResult = "";
        _cardTakeActive = true;
        WriteLog("card-take run " + _cardTakeTitle + " steps=" + _cardTakeSteps.Count);
        return "已开始";
    }

    private static void TickCardTake()
    {
        if (!_cardTakeActive)
        {
            return;
        }

        try
        {
            var now = NowMs();
            if (_cardTakePhase == 0)
            {
                CardTakeBeginOpen();
                return;
            }

            if (_cardTakePhase == CardTakePhaseWaitUi)
            {
                TickCardTakeWaitUi(now);
                return;
            }

            if (_cardTakePhase == CardTakePhaseWaitList)
            {
                TickCardTakeWaitList(now);
                return;
            }

            if (_cardTakePhase == CardTakePhaseSteps)
            {
                TickCardTakeSteps(now);
                return;
            }

            if (_cardTakePhase == CardTakePhaseClose)
            {
                TickCardTakeClose(now);
            }
        }
        catch (Exception ex)
        {
            WriteLog("card-take EX " + RootMessage(ex));
            CardTakeFail("取卡出错");
        }
    }

    private static void CardTakeBeginOpen()
    {
        _cardTakeDismissed = false;
        _cardTakeOpened = true;
        _cardTakeOpenedAt = NowMs();
        _cardTakeShownAt = 0;
        _cardTakeLastOpenMs = _cardTakeOpenedAt;
        _cardTakeDeadline = _cardTakeOpenedAt + CardTakeOpenWaitMs;
        ClearAccountBankItemCache();
        TryOpenAccountItemWarehouseUi(_cardTakeUid, false);
        _cardTakePhase = CardTakePhaseWaitUi;
        _cardTakeNote = "打开超银";
    }

    private static void TickCardTakeWaitUi(long now)
    {
        if (now > _cardTakeDeadline)
        {
            CardTakeFail("超银没有回包");
            return;
        }

        var child = FindExistingUiByType("ChildWareHousePanel", "FindChildPanelByType");
        if (child == null)
        {
            if (now - _cardTakeOpenedAt > 400 && now - _cardTakeLastOpenMs >= 1000)
            {
                _cardTakeLastOpenMs = now;
                TryOpenAccountItemWarehouseUi(_cardTakeUid, false);
                _cardTakeNote = "再开超银";
            }

            return;
        }

        if (_cardTakeShownAt <= 0)
        {
            _cardTakeShownAt = now;
        }

        if (now - _cardTakeShownAt < CardTakePanelHoldMs)
        {
            _cardTakeNote = "超银停留";
            return;
        }

        if (_lastItemWhAccountTabMs > 0 && now - _lastItemWhAccountTabMs < 700)
        {
            return;
        }

        ClearAccountBankItemCache();
        if (!TrySwitchChildWareHouseToAccountTab(_cardTakeUid))
        {
            return;
        }

        _cardTakePhase = CardTakePhaseWaitList;
        _cardTakeListSince = now;
        _cardTakeNote = "等超银列表";
    }

    private static void TickCardTakeWaitList(long now)
    {
        if (now > _cardTakeDeadline)
        {
            CardTakeFail("超银没有回包");
            return;
        }

        IList update;
        if (!TryGetAccountBankUpdateItems(out update))
        {
            if (now - _cardTakeListSince >= 2000)
            {
                _cardTakePhase = CardTakePhaseWaitUi;
                _cardTakeNote = "再要超银列表";
            }

            return;
        }

        if (_cardTakeMode == CardTakeModePlan)
        {
            CardTakeCompute(update);
            return;
        }

        CardTakeBeginSteps(update);
    }

    private static void CardTakeCompute(IList update)
    {
        var goldHave = GetPlayerUnbindGold(_cardTakeUid);
        var letters = new CardTakeLetter[4];
        var steps = new List<CardTakeOp>();
        long goldNeed = 0;
        var exchCount = 0;
        var cardsOk = true;
        var maxSets = int.MaxValue;
        var sb = new StringBuilder();
        for (var letter = 0; letter < 4; letter++)
        {
            var puId = CardTakeItemId(_cardTakeRace, letter, 0);
            var pu = CardTakeBankPile(update, puId);
            var ag = CardTakeBankPile(update, puId + 36);
            var au = CardTakeBankPile(update, puId + 72);
            var row = CardTakePlanLetter(pu, ag, au, _cardTakeTier, _cardTakeSets);
            letters[letter] = row;
            goldNeed += row.Gold;
            exchCount += row.CraftAg + row.CraftAu;
            if (!row.Ok)
            {
                cardsOk = false;
            }

            if (row.Achievable < maxSets)
            {
                maxSets = row.Achievable;
            }
        }

        if (maxSets == int.MaxValue)
        {
            maxSets = 0;
        }

        var empty = CountBagEmptySlots(_cardTakeUid);
        var emptyOk = empty >= CardTakeEmptyNeed;
        var goldOk = goldHave >= goldNeed;
        var canRun = cardsOk && goldOk && emptyOk;
        if (canRun)
        {
            var takes = new List<CardTakeOp>();
            var later = new List<CardTakeOp>();
            for (var letter = 0; letter < 4; letter++)
            {
                CardTakeAppendLetterSteps(takes, later, letter, letters[letter]);
            }

            steps.AddRange(takes);
            steps.AddRange(later);
        }

        sb.Append(canRun ? "已分析" : "不够");
        sb.Append('\n').Append(_cardTakeTitle);
        if (canRun)
        {
            sb.Append("\n可以执行");
        }
        else
        {
            sb.Append("\n卡最多 ").Append(maxSets).Append(" 套");
        }

        sb.Append("\n只算超银，结果放进队长背包");
        sb.Append("\n队长非绑定金币 ").Append(goldHave).Append("，本次消耗 ").Append(goldNeed);
        if (!goldOk)
        {
            sb.Append("，差 ").Append(goldNeed - goldHave);
        }

        sb.Append("\n背包空格 ").Append(empty).Append("，需要 ").Append(CardTakeEmptyNeed);
        if (!emptyOk)
        {
            sb.Append("，差 ").Append(CardTakeEmptyNeed - empty);
        }

        if (exchCount > 0)
        {
            sb.Append("\n兑换 ").Append(exchCount).Append(" 张，同种一次发包，包间隔 0.5 秒");
        }
        else
        {
            sb.Append("\n不用兑换，只从超银取出");
        }

        for (var letter = 0; letter < 4; letter++)
        {
            sb.Append('\n').Append(CardTakeLetterLine(letter, letters[letter]));
        }

        _cardTakeSteps = canRun ? steps : null;
        _cardTakeSummary = sb.ToString();
        _cardTakeSig = CardTakeSignature(update);
        _cardTakeResult = _cardTakeSummary;
        _cardTakeCanRun = canRun;
        _cardTakeFailed = false;
        _cardTakePhase = CardTakePhaseClose;
        _cardTakeNote = canRun ? "方案可以执行" : "凑不齐";
        Tip(canRun ? "取卡方案可以执行" : "取卡凑不齐");
        WriteLog("card-take plan done canRun=" + canRun + " gold=" + goldNeed + "/" + goldHave
                 + " exch=" + exchCount + " max=" + maxSets);
    }

    private static void CardTakeBeginSteps(IList update)
    {
        var sig = CardTakeSignature(update);
        if (sig != _cardTakeSig)
        {
            CardTakeFail("超银或金币变了，请重新取方案");
            return;
        }

        var empty = CountBagEmptySlots(_cardTakeUid);
        if (empty < CardTakeEmptyNeed)
        {
            CardTakeFail("背包空格不够，现有" + empty + "，需要" + CardTakeEmptyNeed);
            return;
        }

        if (!CardTakeBankCovers(update, _cardTakeSteps))
        {
            CardTakeFail("超银格子对不上，请重新取方案");
            return;
        }

        _cardTakeStep = 0;
        _cardTakeAwait = false;
        _cardTakeTakeStage = 0;
        _cardTakeLeft = 0;
        _cardTakePhase = CardTakePhaseSteps;
        _cardTakeNote = "开始执行";
        Tip("开始取" + _cardTakeTitle);
        WriteLog("card-take run sig ok steps=" + _cardTakeSteps.Count);
    }

    private static bool CardTakeBankCovers(IList update, List<CardTakeOp> steps)
    {
        if (steps == null)
        {
            return false;
        }

        for (var i = 0; i < steps.Count; i++)
        {
            var op = steps[i];
            if (op.Kind != CardTakeOpTake || op.Count < 1)
            {
                continue;
            }

            if (CardTakeBankPile(update, op.ItemId) < op.Count)
            {
                WriteLog("card-take cover short item=" + op.ItemId + " need=" + op.Count);
                return false;
            }
        }

        return true;
    }

    private static void TickCardTakeSteps(long now)
    {
        if (_cardTakeSteps == null || _cardTakeStep >= _cardTakeSteps.Count)
        {
            _cardTakePhase = CardTakePhaseClose;
            _cardTakeNote = "准备关闭超银";
            return;
        }

        var op = _cardTakeSteps[_cardTakeStep];
        if (op.Kind == CardTakeOpTake)
        {
            TickCardTakeWithdraw(now, op);
            return;
        }

        if (op.Kind == CardTakeOpSnap)
        {
            _cardTakeSnap = CountBagItemById(_cardTakeUid, op.ItemId);
            _cardTakeStep++;
            _cardTakeNote = op.Note ?? "核对背包";
            return;
        }

        if (op.Kind == CardTakeOpWait)
        {
            TickCardTakeWaitBag(now, op);
            return;
        }

        TickCardTakeExchange(now, op);
    }

    /// <summary>等兑换产物进包。目标是这一串兑换开始前的数量再加上应到的张数。</summary>
    private static void TickCardTakeWaitBag(long now, CardTakeOp op)
    {
        if (!_cardTakeAwait)
        {
            _cardTakeAwait = true;
            _cardTakeStepAt = now;
            _cardTakeBagItem = op.ItemId;
            _cardTakeBagNeed = _cardTakeSnap + op.Count;
            _cardTakeNote = op.Note ?? "等卡片入包";
            return;
        }

        if (CountBagItemById(_cardTakeUid, _cardTakeBagItem) >= _cardTakeBagNeed)
        {
            _cardTakeAwait = false;
            _cardTakeStep++;
            return;
        }

        if (now - _cardTakeStepAt >= CardTakeBagWaitMs)
        {
            CardTakeFail("兑换后背包数量不够");
        }
    }

    private static void TickCardTakeWithdraw(long now, CardTakeOp op)
    {
        if (_cardTakeTakeStage == 0)
        {
            IList update;
            if (!TryGetAccountBankUpdateItems(out update))
            {
                CardTakeFail("超银没有回包");
                return;
            }

            if (_cardTakeLeft < 1)
            {
                _cardTakeLeft = op.Count;
            }

            int bankIndex;
            int slotPile;
            if (!CardTakeFirstSlot(update, op.ItemId, out bankIndex, out slotPile))
            {
                CardTakeFail("超银格子对不上，请重新取方案");
                return;
            }

            var chunk = slotPile < _cardTakeLeft ? slotPile : _cardTakeLeft;
            _cardTakeChunk = chunk;
            _cardTakeBankBefore = CardTakeBankPile(update, op.ItemId);
            _cardTakeBagItem = op.ItemId;
            _cardTakeBagBase = CountBagItemById(_cardTakeUid, op.ItemId);
            WriteLog("card-take take idx=" + bankIndex + " item=" + op.ItemId + " num=" + chunk);
            if (!TrySendAccountBankTakeNum(_cardTakeUid, bankIndex, chunk))
            {
                CardTakeFail("取卡没有发出去");
                return;
            }

            _cardTakeTakeStage = 1;
            _cardTakeStepAt = now;
            _cardTakeNote = op.Note ?? "取出";
            return;
        }

        if (_cardTakeTakeStage == 1)
        {
            if (now - _cardTakeStepAt < CardTakeExchGapMs)
            {
                _cardTakeNote = "等0.5秒再读超银";
                return;
            }

            ClearAccountBankItemCache();
            TrySendActivity(MoonRabbitAccountBankActivity, _cardTakeUid, 0, 19);
            _cardTakeTakeStage = 2;
            _cardTakeListSince = now;
            _cardTakeNote = "重读超银";
            return;
        }

        IList fresh;
        if (TryGetAccountBankUpdateItems(out fresh))
        {
            var pile = CardTakeBankPile(fresh, _cardTakeBagItem);
            var bag = CountBagItemById(_cardTakeUid, _cardTakeBagItem);
            if (pile <= _cardTakeBankBefore - _cardTakeChunk || bag >= _cardTakeBagBase + _cardTakeChunk)
            {
                _cardTakeLeft -= _cardTakeChunk;
                _cardTakeTakeStage = 0;
                if (_cardTakeLeft > 0)
                {
                    _cardTakeNote = "继续取";
                    return;
                }

                _cardTakeLeft = 0;
                _cardTakeStep++;
                _cardTakeNote = "已取出";
                return;
            }
        }

        if (now - _cardTakeListSince >= CardTakeExchGapMs)
        {
            ClearAccountBankItemCache();
            TrySendActivity(MoonRabbitAccountBankActivity, _cardTakeUid, 0, 19);
            _cardTakeListSince = now;
            _cardTakeNote = "再读超银";
        }

        if (now - _cardTakeStepAt >= CardTakeBagWaitMs)
        {
            WriteLog("card-take bag short item=" + _cardTakeBagItem
                     + " bankBefore=" + _cardTakeBankBefore
                     + " chunk=" + _cardTakeChunk);
            CardTakeFail("取出后背包数量不够");
        }
    }

    private static bool CardTakeFirstSlot(IList update, int itemId, out int bankIndex, out int pile)
    {
        bankIndex = -1;
        pile = 0;
        if (update == null || itemId <= 0)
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

            try
            {
                var id = Convert.ToInt32(GetMember(row, "Itemid") ?? GetProp(row, "Itemid") ?? 0);
                if (id != itemId)
                {
                    continue;
                }

                var have = Convert.ToInt32(GetMember(row, "Pile") ?? GetProp(row, "Pile") ?? 0);
                if (have < 1)
                {
                    have = 1;
                }

                bankIndex = Convert.ToInt32(GetMember(row, "Index") ?? GetProp(row, "Index") ?? -1);
                pile = have;
                return bankIndex >= 0;
            }
            catch
            {
                // 跳过坏行
            }
        }

        return false;
    }

    private static void TickCardTakeExchange(long now, CardTakeOp op)
    {
        if (!_cardTakeAwait)
        {
            var count = op.Count < 1 ? 1 : op.Count;
            if (!TrySendCardTakeExchange(_cardTakeUid, op.Dungeon, op.ExchangeId, count))
            {
                CardTakeFail("兑换没有发出去");
                return;
            }

            _cardTakeAwait = true;
            _cardTakeStepAt = now;
            _cardTakeNote = op.Note ?? "兑换";
            return;
        }

        if (now - _cardTakeStepAt < CardTakeExchGapMs)
        {
            return;
        }

        _cardTakeAwait = false;
        _cardTakeStep++;
    }

    private static void TickCardTakeClose(long now)
    {
        if (_cardTakeOpened && now - _cardTakeOpenedAt < CardTakePanelHoldMs)
        {
            _cardTakeNote = "等面板打开满1秒";
            return;
        }

        if (_cardTakeOpened && !_cardTakeDismissed)
        {
            _cardTakeDismissed = true;
            _cardTakeDismissAt = now;
            _cardTakeNote = "关闭超银";
            TryDismissItemBankAfterStore(_cardTakeUid);
            return;
        }

        if (_cardTakeDismissed && now - _cardTakeDismissAt < CardTakePanelHoldMs)
        {
            return;
        }

        if (!_cardTakeFailed && _cardTakeMode == CardTakeModeRun)
        {
            _cardTakeResult = "已完成\n" + (_cardTakeSummary ?? "");
            Tip("取卡完成");
            WriteLog("card-take run done " + _cardTakeTitle);
        }

        _cardTakeActive = false;
        _cardTakeOpened = false;
        _cardTakeNote = "";
    }

    private static void CardTakeFail(string why)
    {
        if (_cardTakeFailed)
        {
            return;
        }

        _cardTakeFailed = true;
        _cardTakeCanRun = false;
        _cardTakeResult = "失败\n" + why;
        _cardTakeNote = why;
        WriteLog("card-take fail " + why);
        Tip("取卡失败");
        if (_cardTakeOpened && !_cardTakeDismissed)
        {
            _cardTakePhase = CardTakePhaseClose;
            return;
        }

        _cardTakeActive = false;
    }

    private static CardTakeLetter CardTakePlanLetter(int pu, int ag, int au, int tier, int need)
    {
        var row = new CardTakeLetter
        {
            HavePu = pu,
            HaveAg = ag,
            HaveAu = au,
        };
        if (tier == 0)
        {
            row.Achievable = pu;
            row.TakePu = need;
            row.Ok = pu >= need;
            return row;
        }

        if (tier == 1)
        {
            row.Achievable = ag + (pu / 3);
            var takeAg = ag < need ? ag : need;
            var more = need - takeAg;
            row.TakeAg = takeAg;
            row.CraftAg = more;
            row.TakePu = more * 3;
            row.Gold = more * 500L;
            row.Ok = pu / 3 >= more;
            return row;
        }

        row.Achievable = au + ((ag + (pu / 3)) / 4);
        var takeAu = au < need ? au : need;
        var moreAu = need - takeAu;
        var needSilver = moreAu * 4;
        var useAg = ag < needSilver ? ag : needSilver;
        var craftAg = needSilver - useAg;
        row.TakeAu = takeAu;
        row.TakeAg = useAg;
        row.CraftAg = craftAg;
        row.TakePu = craftAg * 3;
        row.CraftAu = moreAu;
        row.Gold = craftAg * 500L + moreAu * 800L;
        row.Ok = pu >= row.TakePu;
        return row;
    }

    private static void CardTakeAppendLetterSteps(
        List<CardTakeOp> takes,
        List<CardTakeOp> later,
        int letter,
        CardTakeLetter row)
    {
        var race = CardTakeRaces[_cardTakeRace];
        var mark = CardTakeLetters[letter];
        var puId = CardTakeItemId(_cardTakeRace, letter, 0);
        var agId = puId + 36;
        var auId = puId + 72;
        CardTakeAddTake(takes, puId, row.TakePu, "取" + race + mark + "普卡" + row.TakePu);
        if (row.CraftAg > 0)
        {
            later.Add(new CardTakeOp { Kind = CardTakeOpSnap, ItemId = agId, Note = "核对银卡" });
            CardTakeAddExch(later, 201, CardTakeExchangeId(_cardTakeRace, letter, false), row.CraftAg,
                "普换银 " + race + mark);
            later.Add(new CardTakeOp
            {
                Kind = CardTakeOpWait,
                ItemId = agId,
                Count = row.CraftAg,
                Note = "等" + race + mark + "银卡入包",
            });
        }

        CardTakeAddTake(takes, agId, row.TakeAg, "取" + race + mark + "银卡" + row.TakeAg);
        if (row.CraftAu > 0)
        {
            later.Add(new CardTakeOp { Kind = CardTakeOpSnap, ItemId = auId, Note = "核对金卡" });
            CardTakeAddExch(later, 202, CardTakeExchangeId(_cardTakeRace, letter, true), row.CraftAu,
                "银换金 " + race + mark);
            later.Add(new CardTakeOp
            {
                Kind = CardTakeOpWait,
                ItemId = auId,
                Count = row.CraftAu,
                Note = "等" + race + mark + "金卡入包",
            });
        }

        CardTakeAddTake(takes, auId, row.TakeAu, "取" + race + mark + "金卡" + row.TakeAu);
    }

    private static void CardTakeAddTake(List<CardTakeOp> steps, int itemId, int count, string note)
    {
        if (count < 1 || itemId <= 0)
        {
            return;
        }

        steps.Add(new CardTakeOp
        {
            Kind = CardTakeOpTake,
            ItemId = itemId,
            Count = count,
            Note = note,
        });
    }

    private static void CardTakeAddExch(List<CardTakeOp> steps, int dungeon, int exchangeId, int times, string note)
    {
        if (times < 1)
        {
            return;
        }

        steps.Add(new CardTakeOp
        {
            Kind = CardTakeOpExch,
            Dungeon = dungeon,
            ExchangeId = exchangeId,
            Count = times,
            Note = note + "×" + times,
        });
    }

    private static string CardTakeLetterLine(int letter, CardTakeLetter row)
    {
        var sb = new StringBuilder();
        sb.Append(CardTakeRaces[_cardTakeRace]).Append(CardTakeLetters[letter]);
        sb.Append("  普").Append(row.HavePu);
        sb.Append(" 银").Append(row.HaveAg);
        sb.Append(" 金").Append(row.HaveAu);
        sb.Append("  →  ");
        var action = CardTakeActionText(row);
        if (string.IsNullOrEmpty(action))
        {
            sb.Append("不用动");
        }
        else if (!row.Ok)
        {
            sb.Append("需要").Append(action);
        }
        else
        {
            sb.Append(action);
        }
        if (!row.Ok)
        {
            var lack = _cardTakeSets - row.Achievable;
            if (lack < 1)
            {
                lack = 1;
            }

            sb.Append("，差").Append(CardTakeTiers[_cardTakeTier]).Append(lack);
        }

        return sb.ToString();
    }

    private static string CardTakeActionText(CardTakeLetter row)
    {
        var bits = new List<string>();
        if (row.TakePu > 0)
        {
            bits.Add("取普卡" + row.TakePu);
        }

        if (row.CraftAg > 0)
        {
            bits.Add("普换银" + row.CraftAg + "次");
        }

        if (row.TakeAg > 0)
        {
            bits.Add("取银卡" + row.TakeAg);
        }

        if (row.CraftAu > 0)
        {
            bits.Add("银换金" + row.CraftAu + "次");
        }

        if (row.TakeAu > 0)
        {
            bits.Add("取金卡" + row.TakeAu);
        }

        if (row.Gold > 0)
        {
            bits.Add("金币" + row.Gold);
        }

        return string.Join("，", bits.ToArray());
    }

    private static string CardTakeSignature(IList update)
    {
        var sb = new StringBuilder();
        sb.Append(_cardTakeRace).Append(',').Append(_cardTakeTier).Append(',').Append(_cardTakeSets).Append(',');
        sb.Append(GetPlayerUnbindGold(_cardTakeUid));
        for (var letter = 0; letter < 4; letter++)
        {
            var puId = CardTakeItemId(_cardTakeRace, letter, 0);
            sb.Append(',').Append(CardTakeBankPile(update, puId));
            sb.Append(',').Append(CardTakeBankPile(update, puId + 36));
            sb.Append(',').Append(CardTakeBankPile(update, puId + 72));
        }

        return sb.ToString();
    }

    private static int CardTakeItemId(int race, int letter, int tier)
    {
        return 1005753 + (race * 4) + letter + (tier * 36);
    }

    private static int CardTakeExchangeId(int race, int letter, bool gold)
    {
        return (gold ? 20000 : 10000) + ((race + 1) * 10) + (letter + 1);
    }

    private static int CardTakeBankPile(IList update, int itemId)
    {
        var n = 0;
        if (update == null || itemId <= 0)
        {
            return 0;
        }

        for (var i = 0; i < update.Count; i++)
        {
            var row = update[i];
            if (row == null)
            {
                continue;
            }

            try
            {
                var id = Convert.ToInt32(GetMember(row, "Itemid") ?? GetProp(row, "Itemid") ?? 0);
                if (id != itemId)
                {
                    continue;
                }

                var pile = Convert.ToInt32(GetMember(row, "Pile") ?? GetProp(row, "Pile") ?? 0);
                n += pile > 0 ? pile : 1;
            }
            catch
            {
                // 跳过坏行
            }
        }

        return n;
    }

    private static bool TrySendCardTakeExchange(string uid, int dungeon, int exchangeId, int count)
    {
        try
        {
            var mgr = GetManagerInstance("BountyOfferedManager");
            if (mgr == null || string.IsNullOrEmpty(uid) || exchangeId <= 0 || count < 1)
            {
                return false;
            }

            var send = mgr.GetType().GetMethod(
                "SendBossLandExchangeDoMsg",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(int), typeof(int), typeof(int), typeof(string), typeof(int) },
                null);
            if (send == null)
            {
                WriteLog("card-take SendBossLandExchangeDoMsg missing");
                return false;
            }

            send.Invoke(mgr, new object[] { dungeon, exchangeId, count, uid, 0 });
            WriteLog("card-take exch dungeon=" + dungeon + " id=" + exchangeId + " count=" + count);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("card-take exch EX " + RootMessage(ex));
            return false;
        }
    }
}
