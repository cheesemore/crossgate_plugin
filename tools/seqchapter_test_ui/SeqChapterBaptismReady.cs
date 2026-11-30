using System;
using System.Collections;
using System.Collections.Generic;

/// <summary>
/// 中控慎用「洗礼预备」。不加回护航页。融合版不带，高阶版和自用版保留。
/// 查名字、个人仓取证明、账号银行存取魔币、挂机传送雪山、再按点走路。都用现成接口。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const string BaptismReadyTitle = "洗礼预备";
    private const string BaptismReadyNecklace = "洗礼的项链";
    private const string BaptismReadyProof = "试炼通过证明";
    private const long BaptismReadyCaptainGold = 101200;
    private const long BaptismReadyMemberGold = 100000;
    private const int BaptismReadySnowId = 8;
    private const int BaptismReadySnowFloor = 52418;
    private const long BaptismReadyStepWaitMs = 1000;
    private const long BaptismReadyNavRetryMs = 8000;
    private const int BaptismReadyNavMax = 6;

    private const int BaptismReadyTake = 1;
    private const int BaptismReadyTakeWait = 2;
    private const int BaptismReadyBank = 3;
    private const int BaptismReadyLook = 4;
    private const int BaptismReadyCoin = 5;
    private const int BaptismReadyDeposit = 6;
    private const int BaptismReadyDepositWait = 7;
    private const int BaptismReadyWithdraw = 8;
    private const int BaptismReadyWithdrawWait = 9;
    private const int BaptismReadySnow = 10;
    private const int BaptismReadyWalk = 11;
    private const int BaptismReadyPause = 12;

    private static readonly int[] BaptismReadyWalkFloor = { 402, 4400, 4401 };
    private static readonly int[] BaptismReadyWalkX = { 119, 133, 21 };
    private static readonly int[] BaptismReadyWalkY = { 100, 49, 12 };
    private static readonly int[] BaptismReadyWalkArrive = { 4400, 4401, 4401 };

    private static bool _baptismReadyActive;
    private static int _baptismReadyPhase;
    private static int _baptismReadyTries;
    private static int _baptismReadyIndex;
    private static int _baptismReadyLeg;
    private static int _baptismReadySnowTries;
    private static long _baptismReadySinceMs;
    private static long _baptismReadyDelayUntilMs;
    private static long _baptismReadyNavMs;
    private static long _baptismReadyGoldBefore;
    private static bool _baptismReadyBankBegan;
    private static string _baptismReadyCaptain = "";
    private static string _baptismReadyNote = "";
    private static List<string> _baptismReadyUids;
    private static List<long> _baptismReadyAmounts;

    /// <summary>中控「洗礼预备」。成功以「已启动」开头。队员窗口不跑。</summary>
    public static string TryStartBaptismReadyFromControl()
    {
        if (!EnablePrivateBaptismReady)
        {
            SetControlResult(false, "洗礼预备未开放");
            return "洗礼预备未开放";
        }

        if (_baptismReadyActive)
        {
            SetControlResult(false, "洗礼预备已在运行");
            return "洗礼预备已在运行";
        }

        if (!IsLocalCaptain())
        {
            SetControlResult(true, "队员跟随");
            return "已启动 队员跟随";
        }

        if (_dojoRunActive || _dojoHellActive || _floraHealActive || _banshanTestActive
            || _warpWaitActive || _wildExActive || _fullScriptActive || _brawlSignActive
            || _crystalChallengeActive || _moneyFarmActive || _brownActive || _petSplitActive
            || _hangNavActive || _sellStoneActive || _coinExActive || _saveGoldActive
            || _baptismNeckActive || _baptismSellActive || _baptismAppraiseActive
            || FindSuperBankRunning())
        {
            SetControlResult(false, "请先停其它脚本");
            return "请先停其它脚本";
        }

        if (IsInBattleNow())
        {
            SetControlResult(false, "战斗中不能开始");
            return "战斗中不能开始";
        }

        var captain = GetCaptainUid() ?? "";
        if (string.IsNullOrEmpty(captain))
        {
            SetControlResult(false, "没有队长");
            return "没有队长";
        }

        var uids = BaptismReadyPeople();
        if (uids.Count == 0)
        {
            SetControlResult(false, "没有在线角色");
            return "没有在线角色";
        }

        string who;
        string why;
        if (!BaptismReadyCheckItems(uids, captain, out who, out why))
        {
            var msg = who + why;
            SetControlResult(false, msg);
            Tip(BaptismReadyTitle + "：" + msg);
            return msg;
        }

        if (GetEncounterStatus() != 0)
        {
            TrySendLocalAutoBattle("停止挂机");
        }

        _baptismReadyActive = true;
        _baptismReadyCaptain = captain;
        _baptismReadyUids = uids;
        _baptismReadyAmounts = null;
        _baptismReadyIndex = 0;
        _baptismReadyTries = 0;
        _baptismReadyLeg = 0;
        _baptismReadySnowTries = 0;
        _baptismReadyBankBegan = false;
        _baptismReadyDelayUntilMs = 0;
        _baptismReadyNavMs = 0;
        _baptismReadySinceMs = NowMs();
        if (BaptismReadyBagState(captain, BaptismReadyProof) == 1)
        {
            BaptismReadyEnter(BaptismReadyBank, "去账号银行");
        }
        else
        {
            BaptismReadyEnter(BaptismReadyTake, "个人仓取" + BaptismReadyProof);
            ClearPersonalBankItemCache(captain);
            TryOpenRemotePersonalItemBank(captain);
        }

        SetControlResult(false, "进行中 " + BaptismReadyTitle);
        Tip(BaptismReadyTitle + "：" + _baptismReadyNote);
        WriteLog("baptism-ready start cap尾" + TailUid(captain) + " n=" + uids.Count);
        RefreshScriptRunStatus();
        return "已启动";
    }

    private static void TickBaptismReady()
    {
        if (!_baptismReadyActive)
        {
            return;
        }

        try
        {
            var now = NowMs();
            if (_baptismReadyDelayUntilMs > 0 && now < _baptismReadyDelayUntilMs)
            {
                return;
            }

            _baptismReadyDelayUntilMs = 0;
            if (IsInBattleNow())
            {
                _baptismReadyNote = "战斗中，等出战";
                RefreshScriptRunStatus();
                return;
            }

            switch (_baptismReadyPhase)
            {
                case BaptismReadyTake:
                    BaptismReadyTickTake(now);
                    break;
                case BaptismReadyTakeWait:
                    BaptismReadyTickTakeWait();
                    break;
                case BaptismReadyBank:
                    BaptismReadyTickBank();
                    break;
                case BaptismReadyLook:
                    BaptismReadyTickLook();
                    break;
                case BaptismReadyCoin:
                    BaptismReadyTickCoin();
                    break;
                case BaptismReadyDeposit:
                    BaptismReadyTickDeposit();
                    break;
                case BaptismReadyDepositWait:
                    BaptismReadyTickDepositWait(now);
                    break;
                case BaptismReadyWithdraw:
                    BaptismReadyTickWithdraw(now);
                    break;
                case BaptismReadyWithdrawWait:
                    BaptismReadyTickWithdrawWait(now);
                    break;
                case BaptismReadySnow:
                    BaptismReadyTickSnow(now);
                    break;
                case BaptismReadyWalk:
                    BaptismReadyTickWalk(now);
                    break;
                case BaptismReadyPause:
                    BaptismReadyFinishOverlap();
                    break;
            }
        }
        catch (Exception ex)
        {
            WriteLog("baptism-ready EX " + RootMessage(ex));
            BaptismReadyStop("异常", false);
        }
    }

    private static void BaptismReadyTickTake(long now)
    {
        var uid = _baptismReadyCaptain;
        var bank = CountPersonalBankItemByKeyword(uid, BaptismReadyProof);
        if (bank < 0)
        {
            _baptismReadyTries++;
            if (_baptismReadyTries > 25)
            {
                TryDismissItemBankAfterStore(uid);
                BaptismReadyStop("个人仓库没有打开", false);
                return;
            }

            if (_baptismReadyTries % 5 == 0)
            {
                TryOpenRemotePersonalItemBank(uid);
            }

            _baptismReadyNote = "等个人仓库";
            _baptismReadyDelayUntilMs = now + 300;
            RefreshScriptRunStatus();
            return;
        }

        if (bank <= 0)
        {
            TryDismissItemBankAfterStore(uid);
            BaptismReadyStop("个人仓库没有" + BaptismReadyProof, false);
            return;
        }

        int bankIdx;
        if (!TryFindPersonalBankIndexByKeyword(uid, BaptismReadyProof, out bankIdx)
            || !TrySendPersonalBankTakeNum(uid, bankIdx, 1))
        {
            TryDismissItemBankAfterStore(uid);
            BaptismReadyStop("取出" + BaptismReadyProof + "失败", false);
            return;
        }

        TryDismissItemBankAfterStore(uid);
        BaptismReadyEnter(BaptismReadyTakeWait, "等证明进背包");
        _baptismReadyDelayUntilMs = now + 800;
        WriteLog("baptism-ready personal take idx=" + bankIdx);
    }

    private static void BaptismReadyTickTakeWait()
    {
        if (BaptismReadyBagState(_baptismReadyCaptain, BaptismReadyProof) != 1)
        {
            BaptismReadyStop("取出后背包仍无" + BaptismReadyProof, false);
            return;
        }

        BaptismReadyEnter(BaptismReadyBank, "去账号银行");
    }

    private static void BaptismReadyTickBank()
    {
        if (!_baptismReadyBankBegan)
        {
            _baptismReadyBankBegan = true;
            BeginFindSuperBank();
        }

        if (FindSuperBankRunning())
        {
            TickFindSuperBank();
            _baptismReadyNote = "找银行 " + FindSuperBankNote();
            RefreshScriptRunStatus();
        }

        if (FindSuperBankOk())
        {
            BaptismReadyEnter(BaptismReadyLook, "点超级银行");
            return;
        }

        if (!FindSuperBankRunning())
        {
            var fail = FindSuperBankFail();
            BaptismReadyStop(string.IsNullOrEmpty(fail) ? "没到账号银行" : fail, false);
        }
    }

    private static void BaptismReadyTickLook()
    {
        if (FindOpenBankPanel() != null)
        {
            BaptismReadyEnter(BaptismReadyCoin, "切魔币页");
            return;
        }

        if (IsDialoguePanelOpen() && SaveGoldPickAccountBank())
        {
            _baptismReadyNote = "已选账号银行";
            _baptismReadyDelayUntilMs = NowMs() + 800;
            RefreshScriptRunStatus();
            return;
        }

        _baptismReadyTries++;
        if (_baptismReadyTries > 6)
        {
            BaptismReadyStop("账号银行没有打开", false);
            return;
        }

        TryLookNpcByNameNear(SaveGoldNpcName, FindBankStandX, FindBankStandY);
        _baptismReadyNote = "点" + SaveGoldNpcName;
        _baptismReadyDelayUntilMs = NowMs() + 800;
        RefreshScriptRunStatus();
    }

    private static void BaptismReadyTickCoin()
    {
        if (!BaptismReadyClickCoinTab())
        {
            return;
        }

        _baptismReadyIndex = 0;
        _baptismReadyTries = 0;
        BaptismReadyEnter(BaptismReadyDeposit, "存魔币");
    }

    private static void BaptismReadyTickDeposit()
    {
        if (_baptismReadyUids == null || _baptismReadyIndex >= _baptismReadyUids.Count)
        {
            BaptismReadyBuildWithdraw();
            BaptismReadyEnter(BaptismReadyWithdraw, "取魔币");
            _baptismReadyDelayUntilMs = NowMs() + BaptismReadyStepWaitMs;
            return;
        }

        var bank = FindOpenBankPanel();
        if (bank == null)
        {
            BaptismReadyStop("存钱时银行关了", false);
            return;
        }

        var uid = _baptismReadyUids[_baptismReadyIndex];
        var gold = GetPlayerUnbindGold(uid);
        if (gold <= 0)
        {
            _baptismReadyIndex++;
            _baptismReadyNote = "跳过无魔币 " + _baptismReadyIndex + "/" + _baptismReadyUids.Count;
            _baptismReadyDelayUntilMs = NowMs() + 300;
            RefreshScriptRunStatus();
            return;
        }

        SaveGoldSwitchUid(bank, uid);
        if (!SaveGoldSendCoin(bank, uid, "存魔币", gold))
        {
            BaptismReadyStop("存魔币发包失败", false);
            return;
        }

        _baptismReadyGoldBefore = gold;
        _baptismReadySinceMs = NowMs();
        _baptismReadyPhase = BaptismReadyDepositWait;
        _baptismReadyNote = "存入 " + gold;
        WriteLog("baptism-ready deposit " + gold + " uid尾" + TailUid(uid));
        RefreshScriptRunStatus();
    }

    private static void BaptismReadyTickDepositWait(long now)
    {
        if (_baptismReadyUids == null || _baptismReadyIndex >= _baptismReadyUids.Count)
        {
            BaptismReadyBuildWithdraw();
            BaptismReadyEnter(BaptismReadyWithdraw, "取魔币");
            return;
        }

        var uid = _baptismReadyUids[_baptismReadyIndex];
        var gold = GetPlayerUnbindGold(uid);
        if (gold < _baptismReadyGoldBefore)
        {
            _baptismReadyIndex++;
            _baptismReadyTries = 0;
            _baptismReadyPhase = BaptismReadyDeposit;
            _baptismReadyDelayUntilMs = now + 600;
            return;
        }

        if (now - _baptismReadySinceMs < 4000)
        {
            return;
        }

        _baptismReadyTries++;
        if (_baptismReadyTries >= 2)
        {
            BaptismReadyStop("魔币没存进去 仍有" + gold, false);
            return;
        }

        _baptismReadyPhase = BaptismReadyDeposit;
        _baptismReadyNote = "重试存魔币";
    }

    private static void BaptismReadyTickWithdraw(long now)
    {
        if (_baptismReadyUids == null || _baptismReadyIndex >= _baptismReadyUids.Count)
        {
            BaptismReadyLeaveForSnow();
            return;
        }

        var bank = FindOpenBankPanel();
        if (bank == null)
        {
            BaptismReadyStop("取钱时银行关了", false);
            return;
        }

        var uid = _baptismReadyUids[_baptismReadyIndex];
        var need = _baptismReadyAmounts[_baptismReadyIndex];
        long bankGold;
        if (!SaveGoldTryReadBankCoins(out bankGold))
        {
            if (now - _baptismReadySinceMs >= 8000)
            {
                BaptismReadyStop("读不到银行魔币", false);
                return;
            }

            _baptismReadyNote = "等银行魔币";
            _baptismReadyDelayUntilMs = now + 800;
            RefreshScriptRunStatus();
            return;
        }

        if (bankGold < need)
        {
            if (now - _baptismReadySinceMs < 5000)
            {
                _baptismReadyNote = "等银行刷新 现有" + bankGold;
                _baptismReadyDelayUntilMs = now + 1000;
                return;
            }

            BaptismReadyStop("银行魔币不够 现有" + bankGold + " 需要" + need, false);
            return;
        }

        SaveGoldSwitchUid(bank, uid);
        if (!SaveGoldSendCoin(bank, uid, "取魔币", need))
        {
            BaptismReadyStop("取魔币发包失败", false);
            return;
        }

        _baptismReadyGoldBefore = GetPlayerUnbindGold(uid);
        _baptismReadySinceMs = now;
        _baptismReadyPhase = BaptismReadyWithdrawWait;
        _baptismReadyNote = (uid == _baptismReadyCaptain ? "队长取 " : "队员取 ") + need;
        WriteLog("baptism-ready withdraw " + need + " uid尾" + TailUid(uid));
        RefreshScriptRunStatus();
    }

    private static void BaptismReadyTickWithdrawWait(long now)
    {
        if (_baptismReadyUids == null || _baptismReadyIndex >= _baptismReadyUids.Count)
        {
            BaptismReadyLeaveForSnow();
            return;
        }

        var uid = _baptismReadyUids[_baptismReadyIndex];
        var need = _baptismReadyAmounts[_baptismReadyIndex];
        var body = GetPlayerUnbindGold(uid);
        if (body >= _baptismReadyGoldBefore + need)
        {
            _baptismReadyIndex++;
            _baptismReadyTries = 0;
            _baptismReadySinceMs = now;
            if (_baptismReadyIndex >= _baptismReadyUids.Count)
            {
                BaptismReadyLeaveForSnow();
                return;
            }

            _baptismReadyPhase = BaptismReadyWithdraw;
            _baptismReadyDelayUntilMs = now + BaptismReadyStepWaitMs;
            return;
        }

        if (now - _baptismReadySinceMs < 4000)
        {
            return;
        }

        _baptismReadyTries++;
        if (_baptismReadyTries >= 2)
        {
            BaptismReadyStop("魔币没取出来", false);
            return;
        }

        _baptismReadyPhase = BaptismReadyWithdraw;
    }

    private static void BaptismReadyLeaveForSnow()
    {
        SaveGoldCloseBank();
        if (!TrySendHangupTeleport(BaptismReadySnowId))
        {
            BaptismReadyStop("雪山传送没发出", false);
            return;
        }

        _baptismReadySnowTries = 1;
        BaptismReadyEnter(BaptismReadySnow, "挂机传送雪山");
        WriteLog("baptism-ready teleport snow id=" + BaptismReadySnowId);
    }

    private static void BaptismReadyTickSnow(long now)
    {
        int floor;
        string floorName;
        int mapRes;
        TryGetCurrentMapInfo(out floor, out floorName, out mapRes);
        if (floor == BaptismReadySnowFloor)
        {
            _baptismReadyLeg = 0;
            _baptismReadyTries = 0;
            _baptismReadyNavMs = 0;
            BaptismReadyEnter(BaptismReadyWalk, "去402");
            _baptismReadyDelayUntilMs = now + BaptismReadyStepWaitMs;
            return;
        }

        if (now - _baptismReadySinceMs < 20000)
        {
            _baptismReadyNote = "等雪山 现" + floor;
            RefreshScriptRunStatus();
            return;
        }

        if (_baptismReadySnowTries < 2 && TrySendHangupTeleport(BaptismReadySnowId))
        {
            _baptismReadySnowTries++;
            _baptismReadySinceMs = now;
            _baptismReadyNote = "再传雪山";
            RefreshScriptRunStatus();
            return;
        }

        BaptismReadyStop("没传到雪山", false);
    }

    private static void BaptismReadyTickWalk(long now)
    {
        if (_baptismReadyLeg < 0 || _baptismReadyLeg >= BaptismReadyWalkFloor.Length)
        {
            BaptismReadyStop("走路步骤错了", false);
            return;
        }

        int floor;
        string floorName;
        int mapRes;
        TryGetCurrentMapInfo(out floor, out floorName, out mapRes);
        TryGetPlayerXY(out var x, out var y);
        var leg = _baptismReadyLeg;
        var onTile = floor == BaptismReadyWalkFloor[leg]
            && Math.Abs(x - BaptismReadyWalkX[leg]) + Math.Abs(y - BaptismReadyWalkY[leg]) <= 2;
        var arrived = leg < 2
            ? floor == BaptismReadyWalkArrive[leg]
            : floor == BaptismReadyWalkArrive[leg] && onTile;
        if (leg < 2 && onTile && !arrived)
        {
            if (_baptismReadyNote == null || _baptismReadyNote.IndexOf("等切到", StringComparison.Ordinal) < 0)
            {
                _baptismReadySinceMs = now;
            }

            if (now - _baptismReadySinceMs > 15000)
            {
                BaptismReadyStop("到了" + floor + "但没切到" + BaptismReadyWalkArrive[leg], false);
                return;
            }

            _baptismReadyNote = "等切到" + BaptismReadyWalkArrive[leg];
            RefreshScriptRunStatus();
            return;
        }

        if (arrived)
        {
            if (leg >= 2)
            {
                BaptismReadyEnter(BaptismReadyPause, "停1秒");
                _baptismReadyDelayUntilMs = now + BaptismReadyStepWaitMs;
                return;
            }

            _baptismReadyLeg++;
            _baptismReadyTries = 0;
            _baptismReadyNavMs = 0;
            _baptismReadyNote = "已到" + floor + "，继续";
            _baptismReadyDelayUntilMs = now + BaptismReadyStepWaitMs;
            RefreshScriptRunStatus();
            WriteLog("baptism-ready arrived floor=" + floor);
            return;
        }

        if (IsWalkSystemPathBusy())
        {
            _baptismReadyNote = "走向 " + BaptismReadyWalkFloor[leg]
                + " " + BaptismReadyWalkX[leg] + "," + BaptismReadyWalkY[leg]
                + " 现" + floor + " " + x + "," + y;
            RefreshScriptRunStatus();
            return;
        }

        if (_baptismReadyNavMs > 0 && now - _baptismReadyNavMs < BaptismReadyNavRetryMs)
        {
            return;
        }

        _baptismReadyTries++;
        if (_baptismReadyTries > BaptismReadyNavMax)
        {
            BaptismReadyStop(
                "没走到 " + BaptismReadyWalkFloor[leg] + " "
                + BaptismReadyWalkX[leg] + "," + BaptismReadyWalkY[leg],
                false);
            return;
        }

        string how;
        TryNavGoMove(
            BaptismReadyWalkFloor[leg],
            BaptismReadyWalkX[leg],
            BaptismReadyWalkY[leg],
            out how);
        _baptismReadyNavMs = now;
        _baptismReadyNote = "导航 " + how;
        WriteLog("baptism-ready nav " + how + " try=" + _baptismReadyTries);
        RefreshScriptRunStatus();
    }

    private static void BaptismReadyFinishOverlap()
    {
        try
        {
            StopTaskNavigation(false);
        }
        catch
        {
            // ignore
        }

        if (!TrySendTeamOperation("重叠站位", GetMainPlayerUidSafe()))
        {
            BaptismReadyStop("重叠站位发包失败", false);
            return;
        }

        BaptismReadyStop("已到4401(21,12)并重叠", true);
    }

    private static void BaptismReadyBuildWithdraw()
    {
        _baptismReadyUids = new List<string>();
        _baptismReadyAmounts = new List<long>();
        _baptismReadyUids.Add(_baptismReadyCaptain);
        _baptismReadyAmounts.Add(BaptismReadyCaptainGold);
        var people = BaptismReadyPeople();
        for (var i = 0; i < people.Count; i++)
        {
            var uid = people[i];
            if (string.IsNullOrEmpty(uid) || uid == _baptismReadyCaptain)
            {
                continue;
            }

            _baptismReadyUids.Add(uid);
            _baptismReadyAmounts.Add(BaptismReadyMemberGold);
        }

        _baptismReadyIndex = 0;
        _baptismReadyTries = 0;
        _baptismReadySinceMs = NowMs();
    }

    private static bool BaptismReadyClickCoinTab()
    {
        var bank = FindOpenBankPanel();
        if (bank == null)
        {
            BaptismReadyStop("银行关了", false);
            return false;
        }

        var typeName = Convert.ToString(GetMember(bank, "bankType") ?? "") ?? "";
        if (typeName.IndexOf("ACCOUNT", StringComparison.OrdinalIgnoreCase) < 0)
        {
            BaptismReadyStop("打开的不是账号银行", false);
            return false;
        }

        ForceUnityToggle(GetMember(bank, "m_Tog_Tab_1"), false);
        ForceUnityToggle(GetMember(bank, "m_Tog_Tab_2"), false);
        ForceUnityToggle(GetMember(bank, "m_Tog_Tab_3"), true);
        return true;
    }

    private static bool BaptismReadyCheckItems(List<string> uids, string captain, out string who, out string why)
    {
        who = "";
        why = "";
        var necks = new List<string>();
        for (var i = 0; i < uids.Count; i++)
        {
            var uid = uids[i];
            var label = BaptismReadyPersonName(uid, captain);
            var neck = BaptismReadyBackpackState(uid, BaptismReadyNecklace);
            if (neck < 0)
            {
                who = label;
                why = "读不到背包";
                return false;
            }

            if (neck > 0)
            {
                necks.Add(label);
            }
        }

        if (necks.Count > 0)
        {
            who = string.Join("、", necks.ToArray());
            why = "背包有" + BaptismReadyNecklace;
            return false;
        }

        for (var i = 0; i < uids.Count; i++)
        {
            var uid = uids[i];
            var label = BaptismReadyPersonName(uid, captain);
            if (uid == captain)
            {
                continue;
            }

            var proof = BaptismReadyBagState(uid, BaptismReadyProof);
            if (proof < 0)
            {
                who = label;
                why = "读不到背包";
                return false;
            }

            if (proof > 0)
            {
                who = label;
                why = "身上有" + BaptismReadyProof;
                return false;
            }
        }

        return true;
    }

    private static string BaptismReadyPersonName(string uid, string captain)
    {
        var player = GetPlayer(uid);
        var name = Convert.ToString(GetMember(player, "Name") ?? GetMember(player, "name") ?? "") ?? "";
        name = name.Trim();
        if (!string.IsNullOrEmpty(name))
        {
            return name;
        }

        return (uid == captain ? "队长" : "队员") + TailUid(uid);
    }

    /// <summary>1 背包有，0 没有，-1 读不到。只扫背包格子，不看装备栏，也不看银行。</summary>
    private static int BaptismReadyBackpackState(string uid, string name)
    {
        var items = GetItemDatasFromUid(uid);
        if (items == null)
        {
            return -1;
        }

        var end = TryReadItemGridNum(uid);
        if (end <= FloraHealBagStart)
        {
            end = items.Count;
        }

        if (end > items.Count)
        {
            end = items.Count;
        }

        for (var i = FloraHealBagStart; i < end; i++)
        {
            var item = items[i];
            if (item == null || Convert.ToInt32(GetMember(item, "useFlag") ?? 0) != 1)
            {
                continue;
            }

            var data = GetMember(item, "data");
            if (BaptismReadyNameEquals(data, name))
            {
                return 1;
            }
        }

        return 0;
    }

    /// <summary>1 有这个名字，0 没有，-1 读不到背包。名字等于 Name 或 Secretname。</summary>
    private static int BaptismReadyBagState(string uid, string name)
    {
        var items = GetItemDatasFromUid(uid);
        if (items == null)
        {
            return -1;
        }

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item == null || Convert.ToInt32(GetMember(item, "useFlag") ?? 0) != 1)
            {
                continue;
            }

            var data = GetMember(item, "data");
            if (BaptismReadyNameEquals(data, name))
            {
                return 1;
            }
        }

        return 0;
    }

    private static bool BaptismReadyNameEquals(object data, string name)
    {
        if (data == null || string.IsNullOrEmpty(name))
        {
            return false;
        }

        var shown = Convert.ToString(GetProp(data, "Name") ?? GetMember(data, "Name") ?? "") ?? "";
        var secret = Convert.ToString(
            GetProp(data, "Secretname") ?? GetMember(data, "Secretname") ?? "") ?? "";
        if (shown == name || secret == name)
        {
            return true;
        }

        var itemId = Convert.ToInt32(
            GetMember(data, "Id") ?? GetProp(data, "Id")
            ?? GetMember(data, "Itemid") ?? GetProp(data, "Itemid") ?? 0);
        if (itemId <= 0)
        {
            return false;
        }

        var cfg = TryGetItemConfigById(itemId);
        if (cfg == null)
        {
            return false;
        }

        shown = Convert.ToString(GetProp(cfg, "Name") ?? GetMember(cfg, "Name") ?? "") ?? "";
        secret = Convert.ToString(GetProp(cfg, "Secretname") ?? GetMember(cfg, "Secretname") ?? "") ?? "";
        return shown == name || secret == name;
    }

    private static List<string> BaptismReadyPeople()
    {
        var list = new List<string>();
        var all = CollectTeamOrMultiUids();
        if (all == null)
        {
            return list;
        }

        for (var i = 0; i < all.Count; i++)
        {
            var uid = all[i];
            if (string.IsNullOrEmpty(uid) || list.Contains(uid))
            {
                continue;
            }

            var player = GetPlayer(uid);
            var job = Convert.ToString(GetMember(player, "JobName") ?? "") ?? "";
            if (job.IndexOf("佣兵", StringComparison.Ordinal) >= 0)
            {
                continue;
            }

            list.Add(uid);
        }

        return list;
    }

    private static void BaptismReadyEnter(int phase, string note)
    {
        _baptismReadyPhase = phase;
        _baptismReadyNote = note ?? "";
        _baptismReadySinceMs = NowMs();
        _baptismReadyTries = 0;
        RefreshScriptRunStatus();
    }

    private static void BaptismReadyStop(string reason, bool success)
    {
        _baptismReadyActive = false;
        _baptismReadyPhase = 0;
        _baptismReadyDelayUntilMs = 0;
        _baptismReadyNote = reason ?? "";
        if (FindSuperBankRunning())
        {
            CancelFindSuperBank();
        }

        try
        {
            StopTaskNavigation(false);
        }
        catch
        {
            // ignore
        }

        var note = reason ?? "";
        SetControlResult(success, BaptismReadyTitle + " " + note);
        Tip((success ? BaptismReadyTitle + "成功：" : BaptismReadyTitle + "失败：") + note);
        WriteLog("baptism-ready stop ok=" + success + " " + note);
        RefreshScriptRunStatus();
    }
}
