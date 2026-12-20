using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// 中控「传递挑战」的宠物交接。不跑挑战本身。
/// 回城点1（法兰 1000,141,148）后切二线。
/// 出战宠经账号宠物仓交给本窗 1 号，再由玩家交易交给对方队长；
/// 对方队长存进超银，对应号位取出并设出战。
/// 认宠：宠物数据上有稳定唯一号就用它，否则用名字+等级。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int RelayPetBattle = 2;
    private const int RelayHomeFloor = 1000;
    private const int RelayHomeX = 141;
    private const int RelayHomeY = 148;
    private const int RelayHomeTol = 4;
    private const int RelayKindHome = 1;
    private const int RelayKindProbe = 2;
    private const int RelayKindLift = 3;
    private const int RelayKindPlace = 4;
    private const int RelayKindTop = 5;
    private const int RelayKindLiftBatch = 6;
    private const int RelayKindPlaceBatch = 7;
    private const int RelayKindMp = 8;
    private const int RelayMpLow = 50000;
    private const int RelayMaxTries = 3;
    /// <summary>存进超银后列表常慢半拍，多刷几次再认。</summary>
    private const int RelayBankFindTries = 6;
    private const long RelayStepMs = 8000;
    private const long RelayPanelMs = 1000;
    private const long RelayBankRefreshMs = 1500;

    private static bool _relayActive;
    private static bool _relayOwnsTrade;
    private static bool _relayMpOwned;
    private static int _relayKind;
    private static int _relayPhase;
    private static int _relayTries;
    private static int _relaySlot;
    private static int _relayWantLevel;
    private static int _relayBankIndex = -1;
    private static int _relayPetIndex = -1;
    private static int _relayTakenSlot = -1;
    private static long _relaySinceMs;
    private static long _relayDelayUntilMs;
    private static long _relayOpenedMs;
    private static bool _relayDismissed;
    private static string _relayWantName = "";
    private static string _relayWantId = "";
    private static string _relayOkMsg = "";
    private static string _relayNote = "";
    private static List<string> _relayUids;
    private static List<int> _relayBankBefore;
    private static string _relayIdMember;
    private static bool _relayIdLooked;
    private static int _relayBatchAt;
    private static readonly List<RelayBatchPet> _relayBatch = new List<RelayBatchPet>();

    private sealed class RelayBatchPet
    {
        public int Slot;
        public string Name = "";
        public int Level;
        public string StableId = "";
        public int Index = -1;
    }

    private sealed class RelayPetSnap
    {
        public string Uid;
        public int Slot;
        public int Index;
        public int Level;
        public int Status;
        public string Name;
        public string StableId;
    }

    public static string TryStopRelayPetFromControl()
    {
        _relayActive = false;
        _relayKind = 0;
        _relayMpOwned = false;
        if (_dojoRunRelayOwned && _dojoRunActive)
        {
            StopDojoRun("传递挑战已停止");
        }

        if (_dojoHellRelayOwned && _dojoHellActive)
        {
            StopDojoHell("传递挑战已停止");
        }

        if (_crystalChallengeRelayOwned && _crystalChallengeActive)
        {
            StopCrystalChallenge("传递挑战已停止");
        }

        if (_floraHealFromControl && _floraHealActive)
        {
            StopFloraHeal("传递挑战已停止", false);
        }

        if (_relayOwnsTrade && _playerTradeActive)
        {
            StopPlayerTrade("传递停止", false);
        }

        _relayOwnsTrade = false;
        TryDismissBankUiAfterStore();
        SetControlResult(true, "已停止传递");
        return "已停止";
    }

    /// <summary>当场读 5 个角色的等级和出战宠。不打开仓库。成功以「已探测」开头，bank=-1。</summary>
    public static string TryRelayPetScanFromControl()
    {
        string text;
        string err;
        if (!RelayBuildReport(false, out text, out err))
        {
            SetControlResult(false, err);
            Tip("传递挑战：" + err);
            return err;
        }

        SetControlResult(true, text);
        return text;
    }

    public static string TryStartRelayPetProbeFromControl()
    {
        string err;
        if (!RelayArm(RelayKindProbe, 0, "", 0, "", out err))
        {
            SetControlResult(false, err);
            return err;
        }

        RelayEnter(1, "开超银");
        SetControlResult(false, "进行中 读超银");
        Tip("传递挑战：读超银宠物位");
        return "已启动";
    }

    public static string TryStartRelayHomeFromControl()
    {
        string err;
        if (!RelayArm(RelayKindHome, 0, "", 0, "", out err))
        {
            SetControlResult(false, err);
            return err;
        }

        RelayEnter(1, "回城点1");
        SetControlResult(false, "进行中 回城点1");
        Tip("传递挑战：回城点1");
        return "已启动";
    }

    public static string TryStartRelayMpFromControl()
    {
        if (_relayActive)
        {
            SetControlResult(false, "传递已在运行");
            return "传递已在运行";
        }

        if (IsInBattleNow())
        {
            SetControlResult(false, "战斗中不能补魔");
            return "战斗中不能补魔";
        }

        var uid = GetMainPlayerUidSafe();
        var mp = string.IsNullOrEmpty(uid) ? -1 : ReadMpPond(uid);
        if (mp < 0)
        {
            SetControlResult(false, "读不到魔池");
            return "读不到魔池";
        }

        if (mp >= RelayMpLow)
        {
            Tip("传递挑战：魔池" + mp + "，不用补");
            WriteLog("relay mp skip " + mp);
            SetControlResult(true, "已探测 魔池够" + mp);
            return "已探测 魔池够" + mp;
        }

        if (_relicActive || _relicNewActive || _illusionActive || _thanksActive
            || _halloweenActive || _chongyangActive || _floraHealActive)
        {
            SetControlResult(false, "请先停掉其它脚本");
            return "请先停掉其它脚本";
        }

        string err;
        if (!RelayArm(RelayKindMp, 0, "", 0, "", out err))
        {
            SetControlResult(false, err);
            return err;
        }

        _relayMpOwned = true;
        _relicMpDone = false;
        _relicMpStep = 0;
        _relicMpPickId = 0;
        _relicMpWhTabDone = false;
        _relicMpWhOpenMs = 0;
        _relicMpWaitMs = NowMs();
        _relicMpStep = 1;
        Tip("传递挑战：魔池" + mp + "，补魔");
        WriteLog("relay mp refill " + mp);
        SetControlResult(false, "进行中 补魔");
        return "已启动";
    }

    public static string TryRelayTipFromControl(string text)
    {
        var raw = text ?? "";
        var lines = raw.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
        {
            SetControlResult(true, "已探测");
            return "已探测";
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0)
            {
                continue;
            }

            Tip(line);
            WriteLog("relay tip " + line);
        }

        SetControlResult(true, "已探测");
        return "已探测";
    }

    public static string TryStartRelayPetLiftFromControl(int slot)
    {
        string err;
        if (!RelayArm(RelayKindLift, slot, "", 0, "", out err))
        {
            SetControlResult(false, err);
            return err;
        }

        RelayEnter(1, "开超银");
        SetControlResult(false, "进行中 取出" + slot + "号");
        Tip("传递挑战：取出" + slot + "号出战宠");
        return "已启动";
    }

    public static string TryStartRelayPetPlaceFromControl(int slot, string name, int level, string id)
    {
        string err;
        if (!RelayArm(RelayKindPlace, slot, name, level, id, out err))
        {
            SetControlResult(false, err);
            return err;
        }

        RelayEnter(1, "开超银");
        SetControlResult(false, "进行中 出战" + slot + "号");
        Tip("传递挑战：" + slot + "号设出战");
        return "已启动";
    }

    /// <summary>每个角色若还有宠物，把等级最高的设为出战。没有宠物就跳过。</summary>
    public static string TryStartRelayPetTopFromControl()
    {
        string err;
        if (!RelayArm(RelayKindTop, 0, "", 0, "", out err))
        {
            SetControlResult(false, err);
            return err;
        }

        _relaySlot = 0;
        RelayEnter(1, "设最高出战");
        SetControlResult(false, "进行中 设最高出战");
        Tip("传递挑战：设置最高出战");
        return "已启动";
    }

    public static string TryStartRelayPetTradeAsSender(string partnerUid, string petIndexes)
    {
        if (_playerTradeActive)
        {
            SetControlResult(false, "交易已在运行");
            return "交易已在运行";
        }

        if (string.IsNullOrWhiteSpace(partnerUid))
        {
            SetControlResult(false, "无对方uid");
            return "无对方uid";
        }

        var indexes = RelayParseIndexList(petIndexes);
        if (indexes.Count == 0)
        {
            SetControlResult(false, "没有宠物");
            return "没有宠物";
        }

        var uid = TradeSelfUid();
        if (string.IsNullOrEmpty(uid))
        {
            SetControlResult(false, "无本机uid");
            return "无本机uid";
        }

        for (var i = 0; i < indexes.Count; i++)
        {
            RelayPetSnap pet;
            if (!RelayReadSlot(uid, indexes[i], out pet))
            {
                SetControlResult(false, "队长身上没有这只宠");
                return "队长身上没有这只宠";
            }
        }

        var beforeKeys = RelayCaptainPetKeys(uid);
        var goneKeys = new List<string>();
        for (var i = 0; i < indexes.Count; i++)
        {
            RelayPetSnap pet;
            if (!RelayReadSlot(uid, indexes[i], out pet))
            {
                SetControlResult(false, "队长身上没有这只宠");
                return "队长身上没有这只宠";
            }

            goneKeys.Add(RelayPetKey(pet));
        }

        if (!EnsurePlayerTradeNetHook())
        {
            SetControlResult(false, "交易协议钩子失败");
            return "交易协议钩子失败";
        }

        if (!TryTradeManagerOpen(partnerUid.Trim()))
        {
            SetControlResult(false, "请求交易发包失败");
            return "请求交易发包失败";
        }

        ResetPlayerTradeFlags();
        _relayOwnsTrade = true;
        _playerTradeActive = true;
        _playerTradeFromControl = true;
        _playerTradeRole = PlayerTradeRoleSender;
        _playerTradePhase = PtPhaseWaitOpen;
        _playerTradePartnerUid = partnerUid.Trim();
        _playerTradeExpectSenderUid = uid;
        _playerTradeKeyword = "";
        _playerTradeBagIndexes = null;
        _playerTradePetMode = true;
        _playerTradePetIndexes = indexes;
        _playerTradePetExpect = indexes.Count;
        _playerTradePetIndex = indexes[0];
        _playerTradePetBefore = beforeKeys;
        _playerTradePetGone = goneKeys;
        _playerTradePetCountBefore = GoldPetOccupied(uid);
        _playerTradeStartMs = NowMs();
        _playerTradeSinceMs = _playerTradeStartMs;
        _playerTradeNote = "已请求 等开窗";
        Tip("传递挑战：已向对方发起交易");
        WriteLog("relay trade send partner=" + partnerUid + " indexes=" + petIndexes);
        RefreshScriptRunStatus();
        SetControlResult(false, "进行中 传递宠物给出");
        return "已启动";
    }

    public static string TryStartRelayPetTradeAsReceiver(string expectSenderUid, int expectCount)
    {
        if (_playerTradeActive)
        {
            SetControlResult(false, "交易已在运行");
            return "交易已在运行";
        }

        if (string.IsNullOrWhiteSpace(expectSenderUid))
        {
            SetControlResult(false, "无发起方uid");
            return "无发起方uid";
        }

        if (expectCount < 1)
        {
            expectCount = 1;
        }

        var uid = TradeSelfUid();
        if (string.IsNullOrEmpty(uid))
        {
            SetControlResult(false, "无本机uid");
            return "无本机uid";
        }

        if (GoldPetFree(uid) < expectCount)
        {
            SetControlResult(false, "队长宠物空位不足" + expectCount);
            return "队长宠物空位不足" + expectCount;
        }

        if (!EnsurePlayerTradeNetHook())
        {
            SetControlResult(false, "交易协议钩子失败");
            return "交易协议钩子失败";
        }

        ResetPlayerTradeFlags();
        _relayOwnsTrade = true;
        _playerTradeActive = true;
        _playerTradeFromControl = true;
        _playerTradeRole = PlayerTradeRoleReceiver;
        _playerTradePhase = PtPhaseWaitRequest;
        _playerTradeExpectSenderUid = expectSenderUid.Trim();
        _playerTradePartnerUid = expectSenderUid.Trim();
        _playerTradeKeyword = "";
        _playerTradeBagIndexes = null;
        _playerTradePetMode = true;
        _playerTradePetIndex = -1;
        _playerTradePetExpect = expectCount;
        _playerTradePetCountBefore = GoldPetOccupied(uid);
        _playerTradeStartMs = NowMs();
        _playerTradeSinceMs = _playerTradeStartMs;
        _playerTradeNote = "等待 " + TailUid(expectSenderUid) + " 发起";
        Tip("传递挑战：接收已就绪");
        WriteLog("relay trade recv expect=" + expectSenderUid + " n=" + expectCount);
        RefreshScriptRunStatus();
        SetControlResult(false, "进行中 传递宠物接收");
        return "已启动";
    }

    private static void TickRelayPet()
    {
        if (!_relayActive)
        {
            return;
        }

        try
        {
            var now = NowMs();
            if (_relayDelayUntilMs > 0 && now < _relayDelayUntilMs)
            {
                return;
            }

            _relayDelayUntilMs = 0;
            if (IsInBattleNow())
            {
                _relayNote = "战斗中";
                return;
            }

            if (_relayKind == RelayKindHome)
            {
                TickRelayHome(now);
            }
            else if (_relayKind == RelayKindProbe)
            {
                TickRelayProbe(now);
            }
            else if (_relayKind == RelayKindLift)
            {
                TickRelayLift(now);
            }
            else if (_relayKind == RelayKindPlace)
            {
                TickRelayPlace(now);
            }
            else if (_relayKind == RelayKindTop)
            {
                TickRelayTop(now);
            }
            else if (_relayKind == RelayKindLiftBatch)
            {
                TickRelayLiftBatch(now);
            }
            else if (_relayKind == RelayKindPlaceBatch)
            {
                TickRelayPlaceBatch(now);
            }
            else if (_relayKind == RelayKindMp)
            {
                TickRelicMp(now);
            }
        }
        catch (Exception ex)
        {
            RelayFail("异常 " + RootMessage(ex));
        }
    }

    private static bool RelayArm(int kind, int slot, string name, int level, string id, out string err)
    {
        err = "";
        if (_relayActive)
        {
            err = "传递已在运行";
            return false;
        }

        if (_playerTradeActive || _goldPetActive || _petSplitActive)
        {
            err = "请先停掉正在跑的交易或分宠";
            return false;
        }

        if (IsInBattleNow())
        {
            err = "战斗中不能传递";
            return false;
        }

        List<string> uids;
        if (!RelayMultiUids(out uids, out err))
        {
            return false;
        }

        if ((kind == RelayKindLift || kind == RelayKindPlace) && (slot < 1 || slot > 5))
        {
            err = "栏位无效";
            return false;
        }

        _relayActive = true;
        _relayKind = kind;
        _relayUids = uids;
        _relaySlot = slot;
        _relayWantName = (name ?? "").Trim();
        _relayWantLevel = level;
        _relayWantId = (id ?? "").Trim();
        if (_relayWantId == "-")
        {
            _relayWantId = "";
        }

        _relayTries = 0;
        _relayBankIndex = -1;
        _relayPetIndex = -1;
        _relayTakenSlot = -1;
        _relayBankBefore = null;
        _relayDismissed = false;
        _relayOpenedMs = 0;
        _relayOkMsg = "";
        _relayOwnsTrade = false;
        return true;
    }

    private static void RelayEnter(int phase, string note)
    {
        _relayPhase = phase;
        _relaySinceMs = NowMs();
        _relayNote = note ?? "";
        _relayDelayUntilMs = 0;
    }

    private static void RelayFail(string why)
    {
        _relayActive = false;
        _relayKind = 0;
        _relayMpOwned = false;
        TryDismissBankUiAfterStore();
        SetControlResult(false, why ?? "失败");
        Tip("传递挑战：" + (why ?? "失败"));
        WriteLog("relay fail " + why);
    }

    private static void RelayOk(string msg)
    {
        _relayActive = false;
        _relayKind = 0;
        _relayMpOwned = false;
        SetControlResult(true, msg ?? "已完成");
        WriteLog("relay ok " + msg);
    }

    private static bool RelayTimedOut(long now)
    {
        return now - _relaySinceMs > RelayStepMs;
    }

    private static void RelayRetryOrFail(long now, int retryPhase, string fail)
    {
        if (!RelayTimedOut(now))
        {
            return;
        }

        _relayTries++;
        if (_relayTries >= RelayMaxTries)
        {
            RelayFail(fail);
            return;
        }

        RelayEnter(retryPhase, "重试 " + _relayTries);
    }

    /// <summary>存完/取出时超银列表没刷出来：重开超银再认；耗尽则尽量把宠取回原角色。</summary>
    private static void RelayRetryFindBank(
        long now, int retryPhase, string recoverUid, string name, int level, string id, string fail)
    {
        if (!RelayTimedOut(now))
        {
            TrySwitchPetStorageToAccountTab();
            return;
        }

        _relayTries++;
        if (_relayTries >= RelayBankFindTries)
        {
            RelayRecoverPetFromBank(recoverUid, name, level, id);
            RelayFail(fail);
            return;
        }

        WriteLog("relay bank refresh try=" + _relayTries + " phase=" + retryPhase);
        RelayRefreshAccountBank();
        RelayEnter(retryPhase, "重刷超银 " + _relayTries);
        _relayDelayUntilMs = now + RelayBankRefreshMs;
    }

    private static void RelayRefreshAccountBank()
    {
        RelayOpenBank();
        TrySwitchPetStorageToAccountTab();
    }

    private static bool RelayTryFindStoredBank(string name, int level, string id, out int bankIndex)
    {
        if (!RelayBankReady())
        {
            TrySwitchPetStorageToAccountTab();
            bankIndex = -1;
            return false;
        }

        if (RelayFindNewBank(name, level, id, out bankIndex))
        {
            return true;
        }

        // 列表慢半拍时 before 快照可能不准，再按身份扫一遍。
        return RelayFindBankByIdentity(name, level, id, out bankIndex);
    }

    private static void RelayRecoverPetFromBank(string uid, string name, int level, string id)
    {
        if (string.IsNullOrEmpty(uid))
        {
            return;
        }

        try
        {
            RelayRefreshAccountBank();
            int bankIndex;
            if (!RelayFindBankByIdentity(name, level, id, out bankIndex)
                && !RelayFindNewBank(name, level, id, out bankIndex))
            {
                WriteLog("relay recover miss name=" + name + " id=" + id);
                return;
            }

            if (TrySendBankPet(true, uid, "取宠物", bankIndex))
            {
                WriteLog("relay recover take idx=" + bankIndex + " uid尾" + TailUid(uid));
            }
        }
        catch (Exception ex)
        {
            WriteLog("relay recover EX " + RootMessage(ex));
        }
    }

    private static void TickRelayHome(long now)
    {
        int floor;
        int x;
        int y;
        RelayReadPos(out floor, out x, out y);
        var atHome = floor == RelayHomeFloor
                     && Math.Abs(x - RelayHomeX) <= RelayHomeTol
                     && Math.Abs(y - RelayHomeY) <= RelayHomeTol;
        if (_relayPhase == 1)
        {
            if (!RelaySendHome())
            {
                RelayFail("回城点1发包失败");
                return;
            }

            RelayEnter(2, "等回城点1");
            _relayDelayUntilMs = now + RelayPanelMs;
            return;
        }

        if (_relayPhase == 2)
        {
            if (atHome)
            {
                RelayEnter(3, "切二线");
                return;
            }

            _relayNote = "等回城点1 现" + floor + " " + x + "," + y;
            RelayRetryOrFail(now, 1, "回城点1未到达");
            return;
        }

        if (_relayPhase == 3)
        {
            string lineErr;
            var sent = RelaySendLine2(out lineErr);
            if (sent == 0)
            {
                RelayFail(string.IsNullOrEmpty(lineErr) ? "切线失败" : lineErr);
                return;
            }

            if (sent == 2)
            {
                Tip("传递挑战：已在2线");
                RelayOk("已到回城点1二线");
                return;
            }

            Tip("传递挑战：切到2线");
            RelayEnter(4, "等2线");
            return;
        }

        if (_relayPhase == 4)
        {
            int cur;
            int target;
            if (RelayLinePair(out cur, out target) && cur == target)
            {
                RelayOk("已到回城点1二线");
                return;
            }

            _relayNote = "等2线";
            RelayRetryOrFail(now, 3, "没切到2线");
        }
    }

    private static void TickRelayProbe(long now)
    {
        if (_relayPhase == 1)
        {
            RelayOpenBank();
            RelayEnter(2, "等超银");
            return;
        }

        if (_relayPhase == 2)
        {
            if (RelayBankReady())
            {
                if (_relayOpenedMs <= 0)
                {
                    _relayOpenedMs = now;
                }

                string text;
                string err;
                if (!RelayBuildReport(true, out text, out err))
                {
                    RelayFail(err);
                    return;
                }

                _relayOkMsg = text;
                RelayEnter(3, "关闭仓库");
                return;
            }

            TrySwitchPetStorageToAccountTab();
            if (RelayTimedOut(now))
            {
                _relayTries++;
                if (_relayTries >= RelayMaxTries)
                {
                    RelayFail("没读到超银");
                    return;
                }

                RelayOpenBank();
                RelayEnter(2, "重开超银");
            }

            return;
        }

        RelayFinishPanel(now);
    }

    public static string TryStartRelayPetLiftBatchFromControl(string slots)
    {
        List<int> parsed;
        string err;
        if (!RelayParseSlots(slots, out parsed, out err))
        {
            SetControlResult(false, err);
            return err;
        }

        if (!RelayArm(RelayKindLiftBatch, 0, "", 0, "", out err))
        {
            SetControlResult(false, err);
            WriteLog("relay arm fail " + err);
            return err;
        }

        _relayBatch.Clear();
        for (var i = 0; i < parsed.Count; i++)
        {
            _relayBatch.Add(new RelayBatchPet { Slot = parsed[i] });
        }

        _relayBatchAt = 0;
        RelayEnter(1, "开超银");
        SetControlResult(false, "进行中 取出" + slots);
        Tip("传递挑战：取出" + slots + "号");
        WriteLog("relay lift batch " + slots);
        return "已启动";
    }

    public static string TryStartRelayPetPlaceBatchFromControl(string slots, string pets)
    {
        List<int> parsed;
        string err;
        if (!RelayParseSlots(slots, out parsed, out err))
        {
            SetControlResult(false, err);
            return err;
        }

        var rows = (pets ?? "").Split('#');
        if (rows.Length != parsed.Count)
        {
            SetControlResult(false, "宠物数量对不上");
            return "宠物数量对不上";
        }

        var batch = new List<RelayBatchPet>();
        for (var i = 0; i < parsed.Count; i++)
        {
            var fields = rows[i].Split('^');
            if (fields.Length < 3)
            {
                SetControlResult(false, "宠物资料不完整");
                return "宠物资料不完整";
            }

            int level;
            if (!int.TryParse(fields[1], out level))
            {
                level = 0;
            }

            var ident = fields[2].Trim();
            batch.Add(new RelayBatchPet
            {
                Slot = parsed[i],
                Name = fields[0].Trim(),
                Level = level,
                StableId = ident == "-" ? "" : ident,
            });
        }

        if (!RelayArm(RelayKindPlaceBatch, 0, "", 0, "", out err))
        {
            SetControlResult(false, err);
            WriteLog("relay arm fail " + err);
            return err;
        }

        _relayBatch.Clear();
        _relayBatch.AddRange(batch);
        _relayBatchAt = 0;
        RelayEnter(1, "开超银");
        SetControlResult(false, "进行中 分发出战" + slots);
        Tip("传递挑战：分发" + slots + "号");
        WriteLog("relay place batch " + slots);
        return "已启动";
    }

    private static bool RelayParseSlots(string slots, out List<int> parsed, out string err)
    {
        parsed = new List<int>();
        err = "";
        var parts = (slots ?? "").Split(',');
        for (var i = 0; i < parts.Length; i++)
        {
            int slot;
            if (!int.TryParse(parts[i].Trim(), out slot) || slot < 1 || slot > 5)
            {
                continue;
            }

            if (!parsed.Contains(slot))
            {
                parsed.Add(slot);
            }
        }

        if (parsed.Count < 1 || parsed.Count > 3)
        {
            err = "栏位数量无效";
            return false;
        }

        return true;
    }

    private static List<int> RelayParseIndexList(string raw)
    {
        var list = new List<int>();
        var parts = (raw ?? "").Split(',');
        for (var i = 0; i < parts.Length; i++)
        {
            int index;
            if (int.TryParse(parts[i].Trim(), out index) && index >= 0 && !list.Contains(index))
            {
                list.Add(index);
            }
        }

        return list;
    }

    private static void TickRelayLiftBatch(long now)
    {
        var captain = _relayUids[0];
        if (_relayPhase == 1)
        {
            // 队长自己的出战宠会先存进超银，再把这一轮取到队长身上。
            var need = _relayBatch.Count;
            for (var i = 0; i < _relayBatch.Count; i++)
            {
                if (_relayBatch[i].Slot == 1)
                {
                    need--;
                    break;
                }
            }

            if (need < 0)
            {
                need = 0;
            }

            if (GoldPetFree(captain) < need)
            {
                RelayFail("队长宠物空位不足" + need);
                return;
            }

            RelayOpenBank();
            RelayEnter(2, "等超银");
            return;
        }

        if (_relayPhase == 2)
        {
            if (!RelayBankReady())
            {
                TrySwitchPetStorageToAccountTab();
                RelayRetryOrFail(now, 1, "没打开超银");
                return;
            }

            if (_relayOpenedMs <= 0)
            {
                _relayOpenedMs = now;
            }

            _relayBatchAt = 0;
            _relayTries = 0;
            RelayEnter(3, "准备存");
            return;
        }

        if (_relayPhase == 3)
        {
            if (_relayBatchAt >= _relayBatch.Count)
            {
                _relayBatchAt = 0;
                _relayTries = 0;
                RelayEnter(7, "取出给队长");
                return;
            }

            var item = _relayBatch[_relayBatchAt];
            var owner = _relayUids[item.Slot - 1];
            RelayPetSnap pet;
            if (!RelayFindBattle(owner, out pet))
            {
                RelayFail(item.Slot + "号没有出战宠");
                return;
            }

            item.Name = pet.Name;
            item.Level = pet.Level;
            item.StableId = pet.StableId;
            item.Index = pet.Index;
            if (pet.Status != PetStatusRest)
            {
                PetSplitSetStatus(owner, pet.Slot, PetStatusRest);
                RelayEnter(6, "改休息");
                return;
            }

            RelayBeginStore();
            return;
        }

        if (_relayPhase == 6)
        {
            var item = _relayBatch[_relayBatchAt];
            var owner = _relayUids[item.Slot - 1];
            RelayPetSnap pet;
            if (!RelayFindByIndex(owner, item.Index, out pet))
            {
                RelayRetryOrFail(now, 3, "出战宠不见了");
                return;
            }

            if (pet.Status == PetStatusRest)
            {
                RelayBeginStore();
                return;
            }

            RelayRetryOrFail(now, 3, "出战宠没改成休息");
            return;
        }

        if (_relayPhase == 4)
        {
            var item = _relayBatch[_relayBatchAt];
            var owner = _relayUids[item.Slot - 1];
            if (!RelaySnapshotBank(now, out _relayBankBefore))
            {
                RelayRetryOrFail(now, 4, "存之前没读到超银");
                return;
            }

            if (!TrySendBankPet(true, owner, "存宠物", item.Index))
            {
                RelayFail(item.Slot + "号存出战宠失败");
                return;
            }

            RelayEnter(5, "等存入");
            return;
        }

        if (_relayPhase == 5)
        {
            var item = _relayBatch[_relayBatchAt];
            var owner = _relayUids[item.Slot - 1];
            if (RelayPetIndexOn(owner, item.Index))
            {
                RelayRetryOrFail(now, 4, "出战宠没有存进去");
                return;
            }

            int bankIndex;
            if (RelayTryFindStoredBank(item.Name, item.Level, item.StableId, out bankIndex))
            {
                _relayBatchAt++;
                _relayTries = 0;
                RelayEnter(3, "下一只");
                return;
            }

            RelayRetryFindBank(now, 5, owner, item.Name, item.Level, item.StableId, "超银里没找到这只宠");
            return;
        }

        if (_relayPhase == 7)
        {
            if (_relayBatchAt >= _relayBatch.Count)
            {
                _relayOkMsg = RelayBatchTakenText();
                RelayEnter(10, "关闭仓库");
                return;
            }

            if (!RelayBankReady())
            {
                TrySwitchPetStorageToAccountTab();
                RelayRetryOrFail(now, 7, "没打开超银");
                return;
            }

            var item = _relayBatch[_relayBatchAt];
            int bankIndex;
            if (!RelayFindBankByIdentity(item.Name, item.Level, item.StableId, out bankIndex))
            {
                RelayRetryFindBank(now, 7, captain, item.Name, item.Level, item.StableId, "超银里没找到这只宠");
                return;
            }

            if (!TrySendBankPet(true, captain, "取宠物", bankIndex))
            {
                RelayFail("队长取出失败");
                return;
            }

            RelayEnter(8, "等队长取出");
            return;
        }

        if (_relayPhase == 8)
        {
            var item = _relayBatch[_relayBatchAt];
            RelayPetSnap pet;
            if (!RelayFindMatch(captain, item.Name, item.Level, item.StableId, out pet))
            {
                RelayRetryOrFail(now, 7, "队长没有取出这只宠");
                return;
            }

            item.Index = pet.Slot;
            if (pet.Status != PetStatusRest)
            {
                PetSplitSetStatus(captain, pet.Slot, PetStatusRest);
                _relayDelayUntilMs = now + 500;
                return;
            }

            _relayBatchAt++;
            _relayTries = 0;
            RelayEnter(7, "下一只取出");
            return;
        }

        if (_relayPhase == 10)
        {
            RelayFinishPanel(now);
        }
    }

    private static void TickRelayPlaceBatch(long now)
    {
        var captain = _relayUids[0];
        if (_relayPhase == 1)
        {
            RelayOpenBank();
            RelayEnter(2, "等超银");
            return;
        }

        if (_relayPhase == 2)
        {
            if (!RelayBankReady())
            {
                TrySwitchPetStorageToAccountTab();
                RelayRetryOrFail(now, 1, "没打开超银");
                return;
            }

            if (_relayOpenedMs <= 0)
            {
                _relayOpenedMs = now;
            }

            _relayBatchAt = 0;
            _relayTries = 0;
            RelayEnter(3, "准备存");
            return;
        }

        if (_relayPhase == 3)
        {
            if (_relayBatchAt >= _relayBatch.Count)
            {
                _relayBatchAt = 0;
                _relayTries = 0;
                RelayEnter(7, "分发");
                return;
            }

            var item = _relayBatch[_relayBatchAt];
            RelayPetSnap pet;
            if (!RelayFindMatch(captain, item.Name, item.Level, item.StableId, out pet))
            {
                RelayFail("队长身上没有" + item.Slot + "号的宠");
                return;
            }

            item.Index = pet.Index;
            if (pet.Status != PetStatusRest)
            {
                PetSplitSetStatus(captain, pet.Slot, PetStatusRest);
                RelayEnter(6, "改休息");
                return;
            }

            RelayBeginStore();
            return;
        }

        if (_relayPhase == 6)
        {
            var item = _relayBatch[_relayBatchAt];
            RelayPetSnap pet;
            if (!RelayFindByIndex(captain, item.Index, out pet))
            {
                RelayRetryOrFail(now, 3, "队长的宠不见了");
                return;
            }

            if (pet.Status == PetStatusRest)
            {
                RelayBeginStore();
                return;
            }

            RelayRetryOrFail(now, 3, "这只宠没改成休息");
            return;
        }

        if (_relayPhase == 4)
        {
            var item = _relayBatch[_relayBatchAt];
            if (!RelaySnapshotBank(now, out _relayBankBefore))
            {
                RelayRetryOrFail(now, 4, "存之前没读到超银");
                return;
            }

            if (!TrySendBankPet(true, captain, "存宠物", item.Index))
            {
                RelayFail("队长存宠失败");
                return;
            }

            RelayEnter(5, "等存入");
            return;
        }

        if (_relayPhase == 5)
        {
            var item = _relayBatch[_relayBatchAt];
            if (RelayPetIndexOn(captain, item.Index))
            {
                RelayRetryOrFail(now, 4, "队长的宠没有存进去");
                return;
            }

            int bankIndex;
            if (RelayTryFindStoredBank(item.Name, item.Level, item.StableId, out bankIndex))
            {
                _relayBatchAt++;
                _relayTries = 0;
                RelayEnter(3, "下一只");
                return;
            }

            RelayRetryFindBank(now, 5, captain, item.Name, item.Level, item.StableId, "超银里没找到这只宠");
            return;
        }

        if (_relayPhase == 7)
        {
            if (_relayBatchAt >= _relayBatch.Count)
            {
                _relayOkMsg = "已出战" + _relayBatch.Count;
                RelayEnter(10, "关闭仓库");
                return;
            }

            if (!RelayBankReady())
            {
                TrySwitchPetStorageToAccountTab();
                RelayRetryOrFail(now, 7, "没打开超银");
                return;
            }

            var item = _relayBatch[_relayBatchAt];
            var owner = _relayUids[item.Slot - 1];
            if (GoldPetFree(owner) <= 0 && owner != captain)
            {
                RelayFail(item.Slot + "号宠物栏没有空位");
                return;
            }

            int bankIndex;
            if (!RelayFindBankByIdentity(item.Name, item.Level, item.StableId, out bankIndex))
            {
                RelayRetryFindBank(now, 7, captain, item.Name, item.Level, item.StableId, "超银里没找到这只宠");
                return;
            }

            if (!TrySendBankPet(true, owner, "取宠物", bankIndex))
            {
                RelayFail(item.Slot + "号取出失败");
                return;
            }

            RelayEnter(8, "等取出");
            return;
        }

        if (_relayPhase == 8)
        {
            var item = _relayBatch[_relayBatchAt];
            var owner = _relayUids[item.Slot - 1];
            RelayPetSnap pet;
            if (!RelayFindMatch(owner, item.Name, item.Level, item.StableId, out pet))
            {
                RelayRetryOrFail(now, 7, item.Slot + "号没有取出这只宠");
                return;
            }

            if (!RelaySetBattleAndRestOthers(owner, pet.Slot))
            {
                _relayTries++;
                if (_relayTries >= 12)
                {
                    RelayFail(item.Slot + "号没有设成出战");
                    return;
                }

                _relayDelayUntilMs = now + 500;
                return;
            }

            _relayBatchAt++;
            _relayTries = 0;
            RelayEnter(7, "下一只分发");
            return;
        }

        if (_relayPhase == 10)
        {
            RelayFinishPanel(now);
        }
    }

    private static string RelayBatchTakenText()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("已取出多");
        for (var i = 0; i < _relayBatch.Count; i++)
        {
            var pet = _relayBatch[i];
            sb.Append('#');
            sb.Append(pet.Slot).Append('^');
            sb.Append(RelaySafe(pet.Name)).Append('^');
            sb.Append(pet.Level).Append('^');
            sb.Append(RelaySafe(string.IsNullOrEmpty(pet.StableId) ? "-" : pet.StableId)).Append('^');
            sb.Append(pet.Index);
        }

        return sb.ToString();
    }

    private static void TickRelayLift(long now)
    {
        var owner = _relayUids[_relaySlot - 1];
        var captain = _relayUids[0];
        if (_relayPhase == 1)
        {
            RelayOpenBank();
            RelayEnter(2, "等超银");
            return;
        }

        if (_relayPhase == 2)
        {
            if (!RelayBankReady())
            {
                TrySwitchPetStorageToAccountTab();
                RelayRetryOrFail(now, 1, "没打开超银");
                return;
            }

            if (_relayOpenedMs <= 0)
            {
                _relayOpenedMs = now;
            }

            RelayPetSnap pet;
            if (!RelayFindBattle(owner, out pet))
            {
                RelayFail(_relaySlot + "号没有出战宠");
                return;
            }

            _relayWantName = pet.Name;
            _relayWantLevel = pet.Level;
            _relayWantId = pet.StableId;
            _relayPetIndex = pet.Index;
            _relayTakenSlot = pet.Slot;
            if (owner != captain && GoldPetFree(captain) <= 0)
            {
                RelayFail("队长宠物栏没有空位");
                return;
            }

            if (pet.Status != PetStatusRest)
            {
                PetSplitSetStatus(owner, pet.Slot, PetStatusRest);
                RelayEnter(3, "改休息");
                return;
            }

            RelayBeginStore();
            return;
        }

        if (_relayPhase == 3)
        {
            RelayPetSnap pet;
            if (!RelayFindByIndex(owner, _relayPetIndex, out pet))
            {
                RelayRetryOrFail(now, 2, "出战宠不见了");
                return;
            }

            if (pet.Status == PetStatusRest)
            {
                RelayBeginStore();
                return;
            }

            RelayRetryOrFail(now, 2, "出战宠没改成休息");
            return;
        }

        if (_relayPhase == 4)
        {
            if (!RelaySnapshotBank(now, out _relayBankBefore))
            {
                RelayRetryOrFail(now, 4, "存之前没读到超银");
                return;
            }

            if (!TrySendBankPet(true, owner, "存宠物", _relayPetIndex))
            {
                RelayFail("存出战宠失败");
                return;
            }

            RelayEnter(5, "等存入");
            return;
        }

        if (_relayPhase == 5)
        {
            if (!RelayPetIndexOn(owner, _relayPetIndex))
            {
                RelayOpenBank();
                RelayEnter(6, "等超银出现");
                return;
            }

            RelayRetryOrFail(now, 4, "出战宠没有存进去");
            return;
        }

        if (_relayPhase == 6)
        {
            int bankIndex;
            if (RelayTryFindStoredBank(_relayWantName, _relayWantLevel, _relayWantId, out bankIndex))
            {
                _relayBankIndex = bankIndex;
                if (!TrySendBankPet(true, captain, "取宠物", bankIndex))
                {
                    RelayFail("队长取出失败");
                    return;
                }

                RelayEnter(7, "等队长取出");
                return;
            }

            RelayRetryFindBank(
                now, 6, captain, _relayWantName, _relayWantLevel, _relayWantId, "超银里没找到这只宠");
            return;
        }

        if (_relayPhase == 7)
        {
            RelayPetSnap pet;
            if (RelayFindMatch(captain, _relayWantName, _relayWantLevel, _relayWantId, out pet))
            {
                _relayPetIndex = pet.Index;
                _relayTakenSlot = pet.Slot;
                if (pet.Status != PetStatusRest)
                {
                    PetSplitSetStatus(captain, pet.Slot, PetStatusRest);
                    RelayEnter(8, "队长改休息");
                    return;
                }

                _relayOkMsg = RelayTakenText(pet);
                RelayEnter(9, "关闭仓库");
                return;
            }

            RelayRetryOrFail(now, 6, "队长没有取出这只宠");
            return;
        }

        if (_relayPhase == 8)
        {
            RelayPetSnap pet;
            if (RelayFindByIndex(captain, _relayPetIndex, out pet) && pet.Status == PetStatusRest)
            {
                _relayOkMsg = RelayTakenText(pet);
                RelayEnter(9, "关闭仓库");
                return;
            }

            RelayRetryOrFail(now, 7, "队长的宠没改成休息");
            return;
        }

        RelayFinishPanel(now);
    }

    private static void TickRelayTop(long now)
    {
        while (_relaySlot < 5)
        {
            var uid = _relayUids[_relaySlot];
            RelayPetSnap pet;
            if (!RelayFindHighest(uid, out pet))
            {
                _relaySlot++;
                _relayTries = 0;
                _relayPhase = 1;
                continue;
            }

            if (RelaySetBattleAndRestOthers(uid, pet.Slot))
            {
                _relaySlot++;
                _relayTries = 0;
                _relayPhase = 1;
                continue;
            }

            _relayTries++;
            if (_relayTries >= 12)
            {
                RelayFail((_relaySlot + 1) + "号没有设成出战");
                return;
            }

            _relayDelayUntilMs = now + 500;
            return;
        }

        Tip("传递挑战：已设最高出战");
        RelayOk("已设出战");
    }

    private static bool RelayFindHighest(string uid, out RelayPetSnap pet)
    {
        pet = null;
        var pets = GetPetListByUid(uid);
        if (pets == null)
        {
            return false;
        }

        var cap = pets.Count < 5 ? pets.Count : 5;
        for (var i = 0; i < cap; i++)
        {
            RelayPetSnap one;
            if (!RelayReadSlot(uid, i, out one))
            {
                continue;
            }

            if (pet == null || one.Level > pet.Level
                || (one.Level == pet.Level && one.Status == RelayPetBattle && pet.Status != RelayPetBattle))
            {
                pet = one;
            }
        }

        return pet != null;
    }

    private static void TickRelayPlace(long now)
    {
        var captain = _relayUids[0];
        var owner = _relayUids[_relaySlot - 1];
        if (_relayPhase == 1)
        {
            RelayOpenBank();
            RelayEnter(2, "等超银");
            return;
        }

        if (_relayPhase == 2)
        {
            if (!RelayBankReady())
            {
                TrySwitchPetStorageToAccountTab();
                RelayRetryOrFail(now, 1, "没打开超银");
                return;
            }

            if (_relayOpenedMs <= 0)
            {
                _relayOpenedMs = now;
            }

            RelayPetSnap pet;
            if (!RelayFindMatch(captain, _relayWantName, _relayWantLevel, _relayWantId, out pet))
            {
                RelayFail("队长身上没有要出战的宠");
                return;
            }

            if (GoldPetFree(owner) <= 0 && owner != captain)
            {
                RelayFail(_relaySlot + "号宠物栏没有空位");
                return;
            }

            _relayPetIndex = pet.Index;
            _relayTakenSlot = pet.Slot;
            _relayWantName = pet.Name;
            _relayWantLevel = pet.Level;
            if (string.IsNullOrEmpty(_relayWantId))
            {
                _relayWantId = pet.StableId;
            }

            if (pet.Status != PetStatusRest)
            {
                PetSplitSetStatus(captain, pet.Slot, PetStatusRest);
                RelayEnter(3, "改休息");
                return;
            }

            RelayBeginStore();
            return;
        }

        if (_relayPhase == 3)
        {
            RelayPetSnap pet;
            if (RelayFindByIndex(captain, _relayPetIndex, out pet) && pet.Status == PetStatusRest)
            {
                RelayBeginStore();
                return;
            }

            RelayRetryOrFail(now, 2, "这只宠没改成休息");
            return;
        }

        if (_relayPhase == 4)
        {
            if (!RelaySnapshotBank(now, out _relayBankBefore))
            {
                RelayRetryOrFail(now, 4, "存之前没读到超银");
                return;
            }

            if (!TrySendBankPet(true, captain, "存宠物", _relayPetIndex))
            {
                RelayFail("队长存宠失败");
                return;
            }

            RelayEnter(5, "等存入");
            return;
        }

        if (_relayPhase == 5)
        {
            if (!RelayPetIndexOn(captain, _relayPetIndex))
            {
                RelayOpenBank();
                RelayEnter(6, "等超银出现");
                return;
            }

            RelayRetryOrFail(now, 4, "队长的宠没有存进去");
            return;
        }

        if (_relayPhase == 6)
        {
            if (!RelayBankReady())
            {
                TrySwitchPetStorageToAccountTab();
                RelayRetryOrFail(now, 5, "存完没读到超银");
                return;
            }

            int bankIndex;
            if (!RelayFindNewBank(_relayWantName, _relayWantLevel, _relayWantId, out bankIndex))
            {
                RelayRetryOrFail(now, 5, "超银里没找到这只宠");
                return;
            }

            if (!TrySendBankPet(true, owner, "取宠物", bankIndex))
            {
                RelayFail(_relaySlot + "号取出失败");
                return;
            }

            RelayEnter(7, "等取出");
            return;
        }

        if (_relayPhase == 7)
        {
            RelayPetSnap pet;
            if (RelayFindMatch(owner, _relayWantName, _relayWantLevel, _relayWantId, out pet))
            {
                _relayTakenSlot = pet.Slot;
                if (!RelaySetBattleAndRestOthers(owner, pet.Slot))
                {
                    _relayTries++;
                    if (_relayTries >= 12)
                    {
                        RelayFail(_relaySlot + "号没有设成出战");
                        return;
                    }

                    _relayDelayUntilMs = now + 500;
                    return;
                }

                _relayOkMsg = "已出战";
                Tip("传递挑战：" + _relaySlot + "号已出战");
                RelayEnter(9, "关闭仓库");
                return;
            }

            RelayRetryOrFail(now, 6, _relaySlot + "号没有取出这只宠");
            return;
        }

        if (_relayPhase == 8)
        {
            RelayPetSnap pet;
            if (RelayFindMatch(owner, _relayWantName, _relayWantLevel, _relayWantId, out pet))
            {
                _relayTakenSlot = pet.Slot;
                if (!RelaySetBattleAndRestOthers(owner, pet.Slot))
                {
                    _relayTries++;
                    if (_relayTries >= 12)
                    {
                        RelayFail(_relaySlot + "号没有设成出战");
                        return;
                    }

                    _relayDelayUntilMs = now + 500;
                    return;
                }

                _relayOkMsg = "已出战";
                Tip("传递挑战：" + _relaySlot + "号已出战");
                RelayEnter(9, "关闭仓库");
                return;
            }

            RelayRetryOrFail(now, 7, _relaySlot + "号没有设成出战");
            return;
        }

        RelayFinishPanel(now);
    }

    private static void RelayBeginStore()
    {
        RelayEnter(4, "存超银");
        _relayDelayUntilMs = NowMs() + RelayPanelMs;
    }

    private static bool RelaySnapshotBank(long now, out List<int> indexes)
    {
        if (TryListAccountPetIndexes(out indexes))
        {
            return true;
        }

        var panel = FindExistingUiByType("PetStoragePanel", "FindUIPanelByType");
        if (panel == null)
        {
            if (_relayOpenedMs <= 0 || now - _relayOpenedMs > 1500)
            {
                RelayOpenBank();
            }
        }
        else
        {
            TrySwitchPetStorageToAccountTab();
        }

        return false;
    }

    private static void RelayFinishPanel(long now)
    {
        if (_relayOpenedMs > 0 && now - _relayOpenedMs < RelayPanelMs)
        {
            return;
        }

        if (!_relayDismissed)
        {
            TryDismissBankUiAfterStore();
            _relayDismissed = true;
            _relayDelayUntilMs = now + RelayPanelMs;
            return;
        }

        RelayOk(string.IsNullOrEmpty(_relayOkMsg) ? "已完成" : _relayOkMsg);
    }

    private static void RelayOpenBank()
    {
        var uid = _relayUids != null && _relayUids.Count > 0 ? _relayUids[0] : GetMainPlayerUidSafe();
        TryDismissBankUiAfterStore();
        TryOpenRemoteAccountPetBank(uid);
        _lastPetStorageAccountTabMs = 0;
        _relayOpenedMs = NowMs();
    }

    private static bool RelayBankReady()
    {
        return PetStorageAccountListLooksReady();
    }

    private static string RelayTakenText(RelayPetSnap pet)
    {
        return "已取出 "
               + RelaySafe(pet.Name) + "^"
               + pet.Level + "^"
               + RelaySafe(string.IsNullOrEmpty(pet.StableId) ? "-" : pet.StableId) + "^"
               + pet.Index;
    }

    private static bool RelayBuildReport(bool withBank, out string text, out string err)
    {
        text = "";
        err = "";
        List<string> uids;
        if (!RelayMultiUids(out uids, out err))
        {
            return false;
        }

        var bank = -1;
        if (withBank)
        {
            List<int> indexes;
            if (!TryListAccountPetIndexes(out indexes))
            {
                err = "没读到超银";
                return false;
            }

            var cap = ZhongyuanAccountSlots;
            var max = TryReadOpenBankMax();
            if (max > 0 && max < ZhongyuanQuota)
            {
                cap = max;
            }

            bank = cap - indexes.Count;
            if (bank < 0)
            {
                bank = 0;
            }
        }

        var sb = new System.Text.StringBuilder();
        sb.Append("已探测 bank=").Append(bank);
        for (var i = 0; i < uids.Count; i++)
        {
            var player = GetPlayer(uids[i]);
            var level = player == null
                ? 0
                : Convert.ToInt32(GetMember(player, "level") ?? GetMember(player, "Level") ?? 0);
            var empty = GoldPetFree(uids[i]);
            RelayPetSnap pet;
            var battle = RelayFindBattle(uids[i], out pet);
            sb.Append('#');
            sb.Append(i + 1).Append('^');
            sb.Append(level).Append('^');
            sb.Append(empty).Append('^');
            sb.Append(battle ? 1 : 0).Append('^');
            sb.Append(RelaySafe(battle ? pet.Name : "")).Append('^');
            sb.Append(battle ? pet.Level : 0).Append('^');
            sb.Append(RelaySafe(battle && !string.IsNullOrEmpty(pet.StableId) ? pet.StableId : "-")).Append('^');
            sb.Append(battle ? pet.Index : -1);
        }

        text = sb.ToString();
        return true;
    }

    private static string RelaySafe(string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return "";
        }

        return raw.Replace("#", " ").Replace("^", " ").Replace("\r", " ").Replace("\n", " ").Trim();
    }

    private static bool RelayMultiUids(out List<string> uids, out string err)
    {
        uids = new List<string>();
        err = "";
        try
        {
            var teamMgr = GetManagerInstance("TeamManager");
            var multi = GetMember(teamMgr, "MultiInfo");
            var players = GetMember(multi, "Players") as IList;
            if (players != null)
            {
                foreach (var p in players)
                {
                    if (p == null)
                    {
                        continue;
                    }

                    var uid = Convert.ToString(GetMember(p, "Uid") ?? "");
                    var online = Convert.ToInt32(GetMember(p, "Online") ?? 0);
                    if (!string.IsNullOrEmpty(uid) && online >= 1 && !uids.Contains(uid))
                    {
                        uids.Add(uid);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            WriteLog("relay multi EX " + RootMessage(ex));
        }

        var main = GetMainPlayerUidSafe();
        if (!string.IsNullOrEmpty(main) && uids.Contains(main))
        {
            uids.Remove(main);
            uids.Insert(0, main);
        }

        if (uids.Count != 5)
        {
            err = "多控不是5人（现" + uids.Count + "）";
            uids = null;
            return false;
        }

        return true;
    }

    /// <summary>
    /// 先把同号其它宠改成休息，再把 keepSlot 设成出战。
    /// 这一拍发出一包就返回 false，调用方等下一拍再看。
    /// </summary>
    private static bool RelaySetBattleAndRestOthers(string uid, int keepSlot)
    {
        var pets = GetPetListByUid(uid);
        if (pets == null)
        {
            return false;
        }

        var cap = pets.Count < 5 ? pets.Count : 5;
        for (var i = 0; i < cap; i++)
        {
            if (i == keepSlot)
            {
                continue;
            }

            RelayPetSnap other;
            if (!RelayReadSlot(uid, i, out other) || other.Status == PetStatusRest)
            {
                continue;
            }

            PetSplitSetStatus(uid, other.Slot, PetStatusRest);
            WriteLog("relay rest other uid=" + TailUid(uid) + " slot=" + other.Slot
                     + " keep=" + keepSlot);
            return false;
        }

        RelayPetSnap pet;
        if (!RelayReadSlot(uid, keepSlot, out pet))
        {
            return false;
        }

        if (pet.Status == RelayPetBattle)
        {
            return true;
        }

        if (!PetSplitSetStatus(uid, pet.Slot, RelayPetBattle))
        {
            return false;
        }

        WriteLog("relay battle uid=" + TailUid(uid) + " slot=" + pet.Slot);
        return false;
    }

    private static bool RelayFindBattle(string uid, out RelayPetSnap pet)
    {
        pet = null;
        var pets = GetPetListByUid(uid);
        if (pets == null)
        {
            return false;
        }

        var cap = pets.Count < 5 ? pets.Count : 5;
        for (var i = 0; i < cap; i++)
        {
            RelayPetSnap one;
            if (!RelayReadSlot(uid, i, out one))
            {
                continue;
            }

            if (one.Status == RelayPetBattle)
            {
                pet = one;
                return true;
            }
        }

        return false;
    }

    private static bool RelayFindMatch(string uid, string name, int level, string id, out RelayPetSnap pet)
    {
        pet = null;
        var pets = GetPetListByUid(uid);
        if (pets == null)
        {
            return false;
        }

        var cap = pets.Count < 5 ? pets.Count : 5;
        for (var i = 0; i < cap; i++)
        {
            RelayPetSnap one;
            if (!RelayReadSlot(uid, i, out one))
            {
                continue;
            }

            if (RelaySamePet(one, name, level, id))
            {
                pet = one;
                return true;
            }
        }

        return false;
    }

    private static bool RelayFindByIndex(string uid, int index, out RelayPetSnap pet)
    {
        pet = null;
        if (index < 0)
        {
            return false;
        }

        var pets = GetPetListByUid(uid);
        if (pets == null)
        {
            return false;
        }

        var cap = pets.Count < 5 ? pets.Count : 5;
        for (var i = 0; i < cap; i++)
        {
            RelayPetSnap one;
            if (!RelayReadSlot(uid, i, out one))
            {
                continue;
            }

            if (one.Index == index)
            {
                pet = one;
                return true;
            }
        }

        return false;
    }

    private static bool RelayEnsureTradePetsRest(long now)
    {
        var uid = TradeSelfUid();
        var indexes = _playerTradePetIndexes;
        if (indexes == null || indexes.Count == 0)
        {
            return GoldPetEnsureRest(uid, _playerTradePetIndex, now);
        }

        for (var i = 0; i < indexes.Count; i++)
        {
            RelayPetSnap pet;
            if (!RelayReadSlot(uid, indexes[i], out pet))
            {
                continue;
            }

            if (pet.Status == PetStatusRest)
            {
                continue;
            }

            PetSplitSetStatus(uid, pet.Slot, PetStatusRest);
            return false;
        }

        return true;
    }

    private static bool TryRelayTradePetSettled(out string why)
    {
        why = "";
        var uid = TradeSelfUid();
        if (string.IsNullOrEmpty(uid))
        {
            return false;
        }

        if (_playerTradeRole == PlayerTradeRoleSender)
        {
            if (RelayTradePetsLeft())
            {
                why = "宠物已交出";
                return true;
            }

            return false;
        }

        if (_playerTradeRole == PlayerTradeRoleReceiver)
        {
            var need = _playerTradePetExpect < 1 ? 1 : _playerTradePetExpect;
            if (GoldPetOccupied(uid) >= _playerTradePetCountBefore + need)
            {
                why = "宠物已收到";
                return true;
            }
        }

        return false;
    }

    private static string RelayPetKey(RelayPetSnap pet)
    {
        if (pet == null)
        {
            return "";
        }

        if (!string.IsNullOrEmpty(pet.StableId))
        {
            return "id:" + pet.StableId;
        }

        return "nl:" + pet.Level + ":" + (pet.Name ?? "");
    }

    private static List<string> RelayCaptainPetKeys(string uid)
    {
        var keys = new List<string>();
        for (var slot = 0; slot < 5; slot++)
        {
            RelayPetSnap pet;
            if (!RelayReadSlot(uid, slot, out pet))
            {
                continue;
            }

            keys.Add(RelayPetKey(pet));
        }

        return keys;
    }

    private static int RelayKeyCount(List<string> keys, string key)
    {
        var n = 0;
        if (keys == null)
        {
            return 0;
        }

        for (var i = 0; i < keys.Count; i++)
        {
            if (keys[i] == key)
            {
                n++;
            }
        }

        return n;
    }

    private static bool RelayTradePetsLeft()
    {
        var gone = _playerTradePetGone;
        var before = _playerTradePetBefore;
        if (gone == null || gone.Count == 0 || before == null)
        {
            return _playerTradePetIndex < 0 || !RelayPetIndexOn(TradeSelfUid(), _playerTradePetIndex);
        }

        var now = RelayCaptainPetKeys(TradeSelfUid());
        var seen = new List<string>();
        for (var i = 0; i < gone.Count; i++)
        {
            var key = gone[i];
            if (seen.Contains(key))
            {
                continue;
            }

            seen.Add(key);
            var left = RelayKeyCount(now, key);
            var expectLeft = RelayKeyCount(before, key) - RelayKeyCount(gone, key);
            if (left > expectLeft)
            {
                return false;
            }
        }

        return true;
    }

    private static bool RelayPetIndexOn(string uid, int index)
    {
        RelayPetSnap pet;
        return RelayFindByIndex(uid, index, out pet);
    }

    private static bool RelaySamePet(RelayPetSnap pet, string name, int level, string id)
    {
        if (pet == null)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(pet.StableId))
        {
            return string.Equals(pet.StableId, id, StringComparison.Ordinal);
        }

        if (pet.Level != level)
        {
            return false;
        }

        var want = (name ?? "").Trim();
        var have = (pet.Name ?? "").Trim();
        if (want.Length == 0 || have.Length == 0)
        {
            return false;
        }

        return string.Equals(have, want, StringComparison.Ordinal);
    }

    private static bool RelaySamePetData(object data, string name, int level, string id)
    {
        if (data == null)
        {
            return false;
        }

        var snap = new RelayPetSnap();
        snap.Name = RelayPetName(data);
        snap.Level = Convert.ToInt32(GetMember(data, "Level") ?? GetProp(data, "Level") ?? 0);
        snap.StableId = RelayStableId(data);
        if (RelaySamePet(snap, name, level, id))
        {
            return true;
        }

        // Name/FreeName 任一对上都算。
        if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(snap.StableId))
        {
            return false;
        }

        if (snap.Level != level)
        {
            return false;
        }

        return PetNameMatches(data, name);
    }

    private static bool RelayReadSlot(string uid, int slot, out RelayPetSnap pet)
    {
        pet = null;
        var pets = GetPetListByUid(uid);
        if (pets == null || slot < 0 || slot >= pets.Count)
        {
            return false;
        }

        var row = pets[slot];
        if (row == null || Convert.ToInt32(GetMember(row, "useFlag") ?? 0) != 1)
        {
            return false;
        }

        var data = GetMember(row, "data");
        if (data == null)
        {
            return false;
        }

        pet = new RelayPetSnap();
        pet.Uid = uid;
        pet.Slot = slot;
        pet.Index = Convert.ToInt32(GetMember(data, "Index") ?? slot);
        pet.Level = Convert.ToInt32(GetMember(data, "Level") ?? GetProp(data, "Level") ?? 0);
        pet.Status = Convert.ToInt32(GetMember(data, "DepartureBattleStatus") ?? -1);
        pet.Name = RelayPetName(data);
        pet.StableId = RelayStableId(data);
        return true;
    }

    private static string RelayPetName(object data)
    {
        if (data == null)
        {
            return "";
        }

        var free = (Convert.ToString(GetMember(data, "FreeName") ?? GetProp(data, "FreeName") ?? "") ?? "").Trim();
        if (free.Length > 0)
        {
            return free;
        }

        return (Convert.ToString(GetMember(data, "Name") ?? GetProp(data, "Name") ?? "") ?? "").Trim();
    }

    private static string RelayStableId(object data)
    {
        if (data == null)
        {
            return "";
        }

        if (!_relayIdLooked)
        {
            _relayIdLooked = true;
            var names = new[] { "Uuid", "UUID", "PetUuid", "UniqueId", "UniId", "PetUID" };
            for (var i = 0; i < names.Length; i++)
            {
                if (GetMember(data, names[i]) != null || GetProp(data, names[i]) != null)
                {
                    _relayIdMember = names[i];
                    break;
                }
            }

            if (string.IsNullOrEmpty(_relayIdMember))
            {
                try
                {
                    foreach (var prop in data.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
                    {
                        if (prop.Name.IndexOf("uuid", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            _relayIdMember = prop.Name;
                            break;
                        }
                    }
                }
                catch
                {
                    // ignore
                }
            }

            WriteLog("relay pet id field=" + (_relayIdMember ?? ""));
        }

        if (string.IsNullOrEmpty(_relayIdMember))
        {
            return "";
        }

        var raw = Convert.ToString(GetMember(data, _relayIdMember) ?? GetProp(data, _relayIdMember) ?? "");
        raw = (raw ?? "").Trim();
        if (raw.Length == 0 || raw == "0")
        {
            return "";
        }

        return raw;
    }

    private static bool RelayFindNewBank(string name, int level, string id, out int bankIndex)
    {
        bankIndex = -1;
        var raw = GetOpenBankRawList(true);
        if (raw == null)
        {
            return false;
        }

        var before = _relayBankBefore ?? new List<int>();
        var fallback = -1;
        var fallbackCount = 0;
        for (var i = 0; i < raw.Count; i++)
        {
            var entry = raw[i];
            if (entry == null)
            {
                continue;
            }

            var idx = Convert.ToInt32(GetMember(entry, "Index") ?? -1);
            if (idx < 0 || before.Contains(idx))
            {
                continue;
            }

            var pet = DecodeBankUpdatePet(entry);
            if (pet == null)
            {
                fallback = idx;
                fallbackCount++;
                continue;
            }

            if (RelaySamePetData(pet, name, level, id))
            {
                bankIndex = idx;
                return true;
            }
        }

        if (fallbackCount == 1)
        {
            bankIndex = fallback;
            return true;
        }

        return false;
    }

    private static bool RelayFindBankByIdentity(string name, int level, string id, out int bankIndex)
    {
        bankIndex = -1;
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
            if (idx < 0)
            {
                continue;
            }

            var pet = DecodeBankUpdatePet(entry);
            if (pet == null)
            {
                continue;
            }

            if (RelaySamePetData(pet, name, level, id))
            {
                bankIndex = idx;
                return true;
            }
        }

        return false;
    }

    private static bool RelaySendHome()
    {
        var role = GetManagerInstance("RoleManager");
        if (role == null)
        {
            return false;
        }

        try
        {
            StopTaskNavigation(false);
        }
        catch
        {
            // ignore
        }

        try
        {
            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var send = role.GetType().GetMethod(
                "SendMenu", flags, null, new[] { typeof(int), typeof(string) }, null);
            if (send != null)
            {
                send.Invoke(role, new object[] { 3, "1" });
                WriteLog("relay SendMenu(3,1)");
                return true;
            }

            send = role.GetType().GetMethod(
                "SendMenu", flags, null,
                new[] { typeof(int), typeof(string), typeof(string), typeof(string) }, null);
            if (send == null)
            {
                return false;
            }

            send.Invoke(role, new object[] { 3, "1", "", "" });
            WriteLog("relay SendMenu(3,1) 4arg");
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("relay home EX " + RootMessage(ex));
            return false;
        }
    }

    /// <summary>0 失败，1 已发，2 本来就在 2 线。</summary>
    private static int RelaySendLine2(out string err)
    {
        err = "";
        int cur;
        int target;
        if (!RelayLinePair(out cur, out target))
        {
            err = "读不到线路";
            return 0;
        }

        if (cur == target)
        {
            return 2;
        }

        try
        {
            var role = GetManagerInstance("RoleManager");
            var uid = GetMainPlayerUidSafe();
            if (string.IsNullOrEmpty(uid))
            {
                uid = GetCaptainUid();
            }

            if (role == null || string.IsNullOrEmpty(uid))
            {
                err = "没有角色";
                return 0;
            }

            var send = role.GetType().GetMethod(
                "SendSwitchServer",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(int) },
                null);
            if (send == null)
            {
                err = "切线方法缺失";
                return 0;
            }

            send.Invoke(role, new object[] { uid, target });
            WriteLog("relay switch-line id=" + target + " from=" + cur);
            return 1;
        }
        catch (Exception ex)
        {
            err = "换线失败";
            WriteLog("relay line EX " + RootMessage(ex));
            return 0;
        }
    }

    private static bool RelayLinePair(out int cur, out int target)
    {
        cur = -1;
        target = -1;
        try
        {
            var role = GetManagerInstance("RoleManager");
            var info = role == null ? null : (GetProp(role, "OnLineInfo") ?? GetMember(role, "OnLineInfo"));
            if (info == null)
            {
                return false;
            }

            cur = Convert.ToInt32(GetProp(info, "LineId") ?? GetMember(info, "LineId") ?? -1);
            var linesObj = GetProp(info, "LineInfos") ?? GetMember(info, "LineInfos");
            var list = linesObj as IList;
            if (list == null)
            {
                return false;
            }

            var ids = new List<int>();
            foreach (var line in list)
            {
                if (line == null)
                {
                    continue;
                }

                var id = Convert.ToInt32(GetProp(line, "LineId") ?? GetMember(line, "LineId") ?? -1);
                if (id > 0)
                {
                    ids.Add(id);
                }
            }

            ids.Sort();
            if (ids.Count < 2)
            {
                return false;
            }

            target = ids[1];
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void RelayReadPos(out int floor, out int x, out int y)
    {
        floor = 0;
        x = 0;
        y = 0;
        try
        {
            string floorName;
            int mapResId;
            TryGetCurrentMapInfo(out floor, out floorName, out mapResId);
            var loc = GetStaticMember("PlayerDataHolder", "location");
            x = Convert.ToInt32(GetMember(loc, "x") ?? GetMember(loc, "X") ?? 0);
            y = Convert.ToInt32(GetMember(loc, "y") ?? GetMember(loc, "Y") ?? 0);
        }
        catch
        {
            floor = 0;
        }
    }
}
