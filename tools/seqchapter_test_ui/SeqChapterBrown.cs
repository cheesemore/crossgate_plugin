using System;

/// <summary>
/// 大布朗：只从中控启动。挂机传送「布朗山」Id=6（30-40 级，传送附加项为 0，落点 52709）。
/// 另一条「布朗山(旧道)」是 70-80 级，不用。
/// 52709 (14,14) → 36003，走到 (7,4) 对话 (7,3) 矿工波卡，点确定直到对话关闭。
/// 对话关掉后人还在 (7,4)，要等传送落到 (10,2)，再停 0.5 秒，然后走 (12,2) → 52737，导航到 52750 (27,28)。
/// 对话没关掉、或刚关掉不到 0.5 秒时，不再往矿工走。对话框连续关掉 0.5 秒才算对话结束，然后等 (10,2)，再去 (12,2)。
/// 每步遇战就等，停满 5 秒按护航方式解卡楼梯。战败暂停，中控再发一次继续。
/// 开始时本窗口每个角色把等级最高的宠物设为出战，已经是最高级则不发包。
/// </summary>
public static partial class SeqChapterTestUi
{
    /// <summary>battle_tbautobattlenavigationconfig Id=6「布朗山」BelongLevel 30-40。</summary>
    private const int BrownTeleportId = 6;
    private const int BrownFloor = 52709;
    private const int BrownGateX = 14;
    private const int BrownGateY = 14;
    private const int BrownCaveFloor = 36003;
    private const int BrownNpcStandX = 7;
    private const int BrownNpcStandY = 4;
    private const int BrownNpcX = 7;
    private const int BrownNpcY = 3;
    private const string BrownNpcName = "矿工波卡";
    private const int BrownConfirmX = 10;
    private const int BrownConfirmY = 2;
    private const int BrownExitX = 12;
    private const int BrownExitY = 2;
    private const int BrownInnerFloor = 52737;
    private const int BrownDestFloor = 52750;
    private const int BrownDestX = 27;
    private const int BrownDestY = 28;
    private const long BrownTeleportTimeoutMs = 25000;
    private const long BrownConfirmWaitMs = 500;
    private const long BrownWarpWaitMs = 8000;
    private const long BrownNavRetryMs = 2000;
    private const long BrownLookIntervalMs = 1500;
    private const int BrownTeleportMaxTries = 3;
    private const int BrownTalkMaxTries = 3;

    private const int BrownPhaseTeleport = 1;
    private const int BrownPhaseGate = 2;
    private const int BrownPhaseToNpc = 3;
    private const int BrownPhaseTalk = 4;
    private const int BrownPhaseConfirm = 5;
    private const int BrownPhaseExit = 6;
    private const int BrownPhaseFinal = 7;

    private static bool _brownActive;
    private static bool _brownPaused;
    private static int _brownPhase;
    private static string _brownNote = "";
    private static bool _brownPrevInBattle;
    private static bool _brownSawForceQuit;
    private static int _brownTeleportTries;
    private static bool _brownTeleportPending;
    private static long _brownTeleportAtMs;
    private static long _brownLandAtMs;
    private static int _brownTalkTries;
    private static bool _brownSawDialog;
    private static long _brownDialogCloseAtMs;
    private static long _brownLookAtMs;
    private static long _brownConfirmAtMs;
    private static int _brownFloorSeen = int.MinValue;
    private static int _brownStuckX = int.MinValue;
    private static int _brownStuckY = int.MinValue;
    private static long _brownStuckMs;
    private static int _brownStuckTries;
    private static int _brownStuckMode;
    private static long _brownStuckUntilMs;
    private static long _brownNavAtMs;

    /// <summary>中控「大布朗」。成功以「已启动」开头。队员只开自动战斗并立刻结束。</summary>
    public static string TryStartBrownFromControl()
    {
        if (!IsLocalCaptain())
        {
            TryEnsureHighestBattlePet("大布朗");
            EnsureOfficialAutoBattleOn("大布朗队员", "大布朗：已打开自动战斗");
            SetControlResult(true, "队员跟随");
            return "已启动 队员跟随";
        }

        if (_brownActive && !_brownPaused)
        {
            return "大布朗已在运行";
        }

        if (_brownActive && _brownPaused)
        {
            _brownPaused = false;
            _brownSawForceQuit = false;
            _brownPrevInBattle = IsInBattleNow();
            EnsureOfficialAutoBattleOn("大布朗继续", "大布朗：已打开自动战斗");
            var resumeNote = BrownPhaseNote(_brownPhase);
            _brownNote = "";
            SetBrownNote(resumeNote);
            Tip("大布朗：继续");
            WriteLog("brown resume phase=" + _brownPhase);
            RefreshScriptRunStatus();
            return "已启动 继续";
        }

        if (BrownOtherScriptBusy())
        {
            SetControlResult(false, "请先停其它脚本");
            return "请先停其它脚本";
        }

        if (IsInBattleNow())
        {
            SetControlResult(false, "战斗中不能开始");
            return "战斗中不能开始";
        }

        TryEnsureHighestBattlePet("大布朗");

        _brownActive = true;
        _brownPaused = false;
        _brownPrevInBattle = false;
        _brownSawForceQuit = false;
        _brownTeleportTries = 0;
        _brownTeleportPending = false;
        _brownTeleportAtMs = 0;
        _brownLandAtMs = 0;
        _brownTalkTries = 0;
        _brownSawDialog = false;
        _brownDialogCloseAtMs = 0;
        _brownLookAtMs = 0;
        _brownConfirmAtMs = 0;
        _brownFloorSeen = int.MinValue;
        _brownNote = "";
        BrownResetStuck();
        TrySendLocalAutoBattle("停止挂机");
        EnsureOfficialAutoBattleOn("大布朗", "大布朗：已打开自动战斗");

        int floor;
        string floorName;
        int mapRes;
        TryGetCurrentMapInfo(out floor, out floorName, out mapRes);
        int x;
        int y;
        TryGetPlayerXY(out x, out y);
        if (floor == BrownDestFloor && x == BrownDestX && y == BrownDestY)
        {
            _brownActive = false;
            SetControlResult(true, "已到大布朗山");
            Tip("大布朗：已在终点");
            RefreshScriptRunStatus();
            return "已启动";
        }

        if (floor == BrownInnerFloor)
        {
            BrownEnter(BrownPhaseFinal, "导航52750");
        }
        else if (floor == BrownCaveFloor && x == BrownConfirmX && y == BrownConfirmY)
        {
            BrownEnter(BrownPhaseExit, "前往12,2");
        }
        else if (floor == BrownCaveFloor)
        {
            BrownEnter(BrownPhaseToNpc, "前往矿工波卡");
        }
        else
        {
            BrownEnter(BrownPhaseTeleport, floor == BrownFloor ? "确认52709" : "传送布朗山");
        }

        Tip("大布朗已开启");
        WriteLog("brown start floor=" + floor + " " + floorName + " xy=" + x + "," + y + " phase=" + _brownPhase);
        RefreshScriptTabIfVisible();
        RefreshScriptRunStatus();
        return "已启动";
    }

    private static string BrownPhaseNote(int phase)
    {
        switch (phase)
        {
            case BrownPhaseGate:
                return "前往14,14";
            case BrownPhaseToNpc:
            case BrownPhaseTalk:
                return "前往矿工波卡";
            case BrownPhaseConfirm:
                return "确认10,2";
            case BrownPhaseExit:
                return "前往12,2";
            case BrownPhaseFinal:
                return "导航52750";
            default:
                return "传送布朗山";
        }
    }

    private static bool BrownOtherScriptBusy()
    {
        return _moneyFarmActive || _crystalChallengeActive || _dojoRunActive || _dojoHellActive
               || _brawlSignActive || _saveGoldActive || _coinExActive || _floraHealActive || _fullScriptActive
               || _warpWaitActive || _banshanTestActive || _wildExActive || _escortActive
               || _chongyangActive || _relicActive || _junkDropActive || _openBookActive
               || _potReceiveActive || _enchantStoneActive || _gem6Active || _itemDistActive || _playerTradeActive
               || _petSplitActive || _hangNavActive || _sellStoneActive                || _bagExpandActive
               || _jobUpgradeActive || _guildOpActive || _stowDrvActive || _stow2Active || _karaActive
               || _ninjaJobActive || _crystalElemActive;
    }

    private static void BrownEnter(int phase, string note)
    {
        _brownPhase = phase;
        BrownResetStuck();
        _brownNavAtMs = 0;
        _brownLandAtMs = 0;
        AbortEscortTaskPathFully("brown-phase-" + phase);
        SetBrownNote(note);
        WriteLog("brown phase " + phase + " " + note);
    }

    private static void SetBrownNote(string note)
    {
        note = note ?? "";
        if (note == _brownNote)
        {
            return;
        }

        _brownNote = note;
        if (_brownActive && !_brownPaused)
        {
            SetControlResult(false, "进行中 " + note);
        }

        RefreshScriptRunStatus();
    }

    private static void BrownResetStuck()
    {
        _brownStuckX = int.MinValue;
        _brownStuckY = int.MinValue;
        _brownStuckMs = 0;
        _brownStuckTries = 0;
        _brownStuckMode = 0;
        _brownStuckUntilMs = 0;
    }

    private static void PauseBrown(string reason)
    {
        if (!_brownActive || _brownPaused)
        {
            return;
        }

        _brownPaused = true;
        _brownTeleportPending = false;
        _brownStuckMode = 0;
        AbortEscortTaskPathFully("brown-pause");
        _brownNote = reason ?? "已暂停";
        SetControlResult(false, _brownNote);
        Tip("大布朗：" + _brownNote + "，处理后再次启动继续");
        WriteLog("brown pause " + _brownNote + " phase=" + _brownPhase);
        RefreshScriptRunStatus();
    }

    private static void FinishBrown()
    {
        _brownActive = false;
        _brownPaused = false;
        _brownPhase = 0;
        _brownTeleportPending = false;
        AbortEscortTaskPathFully("brown-done");
        _brownNote = "已到大布朗山";
        SetControlResult(true, "已到大布朗山");
        Tip("大布朗：已到大布朗山");
        WriteLog("brown done");
        RefreshScriptTabIfVisible();
        RefreshScriptRunStatus();
    }

    private static void TickBrown()
    {
        if (!_brownActive)
        {
            _brownPrevInBattle = false;
            return;
        }

        var now = NowMs();
        var inBattle = IsInBattleNow();
        if (inBattle && !_brownPrevInBattle)
        {
            _brownSawForceQuit = false;
        }

        if (inBattle && IsForceQuitBattleNow())
        {
            _brownSawForceQuit = true;
        }

        var exiting = _brownPrevInBattle && !inBattle;
        _brownPrevInBattle = inBattle;
        if (_brownPaused)
        {
            return;
        }

        if (exiting && _brownSawForceQuit)
        {
            _brownSawForceQuit = false;
            PauseBrown("战败已暂停");
            return;
        }

        if (inBattle || IsMapLoading())
        {
            _brownStuckMs = now;
            _brownStuckMode = 0;
            return;
        }

        int floor;
        string floorName;
        int mapRes;
        TryGetCurrentMapInfo(out floor, out floorName, out mapRes);
        int x;
        int y;
        TryGetPlayerXY(out x, out y);

        if (floor == BrownDestFloor && x == BrownDestX && y == BrownDestY)
        {
            FinishBrown();
            return;
        }

        if (floor > 0 && floor != _brownFloorSeen)
        {
            WriteLog("brown floor " + _brownFloorSeen + "->" + floor + " xy=" + x + "," + y);
            _brownFloorSeen = floor;
            BrownResetStuck();
            _brownNavAtMs = 0;
            if (_brownPhase == BrownPhaseFinal)
            {
                SetBrownNote("导航52750 现" + floor);
            }
        }

        if (IsDialoguePanelOpen() && _brownPhase != BrownPhaseTalk && _brownPhase != BrownPhaseConfirm)
        {
            if (_brownPhase == BrownPhaseToNpc)
            {
                InvokeWalkStopMove(true);
                _brownNavAtMs = 0;
                _brownPhase = BrownPhaseTalk;
                _brownSawDialog = true;
                _brownDialogCloseAtMs = 0;
                SetBrownNote("对话矿工波卡");
            }

            TryAutoPickDialogue();
            _brownStuckMs = now;
            return;
        }

        if (!BrownFloorOk(floor))
        {
            PauseBrown("地图不对（当前" + floor + "）");
            return;
        }

        switch (_brownPhase)
        {
            case BrownPhaseTeleport:
                TickBrownTeleport(now, floor);
                break;
            case BrownPhaseGate:
                if (floor == BrownCaveFloor)
                {
                    BrownEnter(BrownPhaseToNpc, "前往矿工波卡");
                    return;
                }

                TickBrownWalk(now, floor, x, y, BrownFloor, BrownGateX, BrownGateY, "前往14,14");
                break;
            case BrownPhaseToNpc:
                if (_brownSawDialog)
                {
                    _brownPhase = BrownPhaseTalk;
                    return;
                }

                if (floor == BrownFloor)
                {
                    BrownEnter(BrownPhaseGate, "前往14,14");
                    return;
                }

                if (floor == BrownCaveFloor && x == BrownNpcStandX && y == BrownNpcStandY)
                {
                    BrownEnter(BrownPhaseTalk, "对话矿工波卡");
                    return;
                }

                TickBrownWalk(now, floor, x, y, BrownCaveFloor, BrownNpcStandX, BrownNpcStandY, "前往矿工波卡");
                break;
            case BrownPhaseTalk:
                TickBrownTalk(now, floor, x, y);
                break;
            case BrownPhaseConfirm:
                TickBrownConfirm(now, floor, x, y);
                break;
            case BrownPhaseExit:
                if (floor == BrownInnerFloor)
                {
                    BrownEnter(BrownPhaseFinal, "导航52750");
                    return;
                }

                if (floor == BrownFloor)
                {
                    BrownEnter(BrownPhaseGate, "前往14,14");
                    return;
                }

                TickBrownWalk(now, floor, x, y, BrownCaveFloor, BrownExitX, BrownExitY, "前往12,2");
                break;
            case BrownPhaseFinal:
                TickBrownWalk(now, floor, x, y, BrownDestFloor, BrownDestX, BrownDestY, "导航52750");
                break;
            default:
                BrownEnter(BrownPhaseTeleport, "传送布朗山");
                break;
        }
    }

    private static bool BrownFloorOk(int floor)
    {
        if (floor <= 0)
        {
            return true;
        }

        switch (_brownPhase)
        {
            case BrownPhaseTeleport:
            case BrownPhaseFinal:
                return true;
            case BrownPhaseGate:
                return floor == BrownFloor || floor == BrownCaveFloor;
            case BrownPhaseToNpc:
            case BrownPhaseTalk:
            case BrownPhaseConfirm:
                return floor == BrownCaveFloor || floor == BrownFloor;
            case BrownPhaseExit:
                return floor == BrownCaveFloor || floor == BrownFloor || floor == BrownInnerFloor;
            default:
                return true;
        }
    }

    private static void TickBrownTeleport(long now, int floor)
    {
        if (floor == BrownFloor)
        {
            _brownTeleportPending = false;
            if (_brownLandAtMs <= 0)
            {
                _brownLandAtMs = now;
            }

            AbortEscortTaskPathFully("brown-landed");
            if (now - _brownLandAtMs < BrownConfirmWaitMs)
            {
                SetBrownNote("确认52709");
                return;
            }

            BrownEnter(BrownPhaseGate, "前往14,14");
            return;
        }

        if (_brownTeleportPending && now - _brownTeleportAtMs < BrownTeleportTimeoutMs)
        {
            AbortEscortTaskPathFully("brown-wait-teleport");
            SetBrownNote("传送布朗山");
            return;
        }

        if (_brownTeleportTries >= BrownTeleportMaxTries)
        {
            PauseBrown("传送未落到布朗山");
            return;
        }

        _brownTeleportTries++;
        _brownLandAtMs = 0;
        if (!TrySendHangupTeleport(BrownTeleportId))
        {
            WriteLog("brown teleport send fail try=" + _brownTeleportTries);
            _brownTeleportPending = false;
            if (_brownTeleportTries >= BrownTeleportMaxTries)
            {
                PauseBrown("挂机传送未能发出");
            }

            return;
        }

        _brownTeleportPending = true;
        _brownTeleportAtMs = now;
        SetBrownNote("传送布朗山");
        if (_brownTeleportTries == 1)
        {
            Tip("大布朗：已传送布朗山");
        }

        WriteLog("brown teleport id=" + BrownTeleportId + " try=" + _brownTeleportTries);
    }

    private static void TickBrownTalk(long now, int floor, int x, int y)
    {
        if (floor == BrownFloor)
        {
            BrownEnter(BrownPhaseGate, "前往14,14");
            return;
        }

        if (IsDialoguePanelOpen())
        {
            _brownSawDialog = true;
            _brownDialogCloseAtMs = 0;
            _brownStuckMs = now;
            InvokeWalkStopMove(true);
            _brownNavAtMs = 0;
            TryAutoPickDialogue();
            SetBrownNote("对话矿工波卡");
            return;
        }

        if (_brownSawDialog)
        {
            if (_brownDialogCloseAtMs <= 0)
            {
                _brownDialogCloseAtMs = now;
            }

            InvokeWalkStopMove(true);
            _brownNavAtMs = 0;
            if (now - _brownDialogCloseAtMs < BrownConfirmWaitMs)
            {
                SetBrownNote("对话矿工波卡");
                return;
            }

            _brownSawDialog = false;
            _brownConfirmAtMs = now;
            Tip("大布朗：对话结束 " + x + "," + y);
            WriteLog("brown dialog-end xy=" + x + "," + y);
            BrownEnter(BrownPhaseConfirm, "确认10,2");
            _brownConfirmAtMs = now;
            return;
        }

        if (x != BrownNpcStandX || y != BrownNpcStandY)
        {
            BrownEnter(BrownPhaseToNpc, "前往矿工波卡");
            return;
        }

        if (BrownConsumeStuck(now, BrownCaveFloor, BrownNpcStandX, BrownNpcStandY, "对话矿工波卡"))
        {
            return;
        }

        if (now - _brownLookAtMs < BrownLookIntervalMs)
        {
            return;
        }

        _brownLookAtMs = now;
        var obj = FindNpcObjIndexByNameOrPos(BrownNpcName, "波卡", BrownNpcX, BrownNpcY);
        if (obj >= 0 && FullScriptSendLookNpc(obj))
        {
            SetBrownNote("对话矿工波卡");
            WriteLog("brown look " + BrownNpcName + " obj=" + obj);
            return;
        }

        WriteLog("brown look miss xy=" + x + "," + y);
    }

    private static void TickBrownConfirm(long now, int floor, int x, int y)
    {
        if (floor == BrownFloor)
        {
            BrownEnter(BrownPhaseGate, "前往14,14");
            return;
        }

        if (floor != BrownCaveFloor)
        {
            return;
        }

        if (IsDialoguePanelOpen())
        {
            _brownPhase = BrownPhaseTalk;
            _brownSawDialog = true;
            TryAutoPickDialogue();
            SetBrownNote("对话矿工波卡");
            return;
        }

        if (x == BrownConfirmX && y == BrownConfirmY)
        {
            InvokeWalkStopMove(true);
            if (_brownLandAtMs <= 0)
            {
                _brownLandAtMs = now;
            }

            if (now - _brownLandAtMs < BrownConfirmWaitMs)
            {
                SetBrownNote("确认10,2");
                return;
            }

            _brownTalkTries = 0;
            Tip("大布朗：前往12,2 现在" + x + "," + y);
            WriteLog("brown go-12 xy=" + x + "," + y);
            BrownEnter(BrownPhaseExit, "前往12,2");
            return;
        }

        if (_brownLandAtMs > 0)
        {
            InvokeWalkStopMove(true);
            _brownTalkTries = 0;
            Tip("大布朗：前往12,2 现在" + x + "," + y);
            WriteLog("brown go-12 xy=" + x + "," + y);
            BrownEnter(BrownPhaseExit, "前往12,2");
            return;
        }

        if (now - _brownConfirmAtMs < BrownWarpWaitMs)
        {
            SetBrownNote("等待送到10,2");
            return;
        }

        _brownTalkTries++;
        WriteLog("brown confirm miss xy=" + x + "," + y + " try=" + _brownTalkTries);
        if (_brownTalkTries >= BrownTalkMaxTries)
        {
            PauseBrown("对话后不在10,2");
            return;
        }

        _brownSawDialog = false;
        _brownLookAtMs = 0;
        BrownEnter(BrownPhaseTalk, "对话矿工波卡");
    }

    /// <summary>
    /// 同图或跨图走向目标。人在走就别打断；停满 5 秒，第 1 次清路径等 0.5 秒再走，之后挪一格再走。
    /// </summary>
    private static void TickBrownWalk(long now, int floor, int x, int y, int walkFloor, int tx, int ty, string label)
    {
        if (floor == walkFloor && x == tx && y == ty)
        {
            if (_brownNavAtMs <= 0)
            {
                _brownNavAtMs = now;
                _brownStuckMs = now;
                _brownStuckX = x;
                _brownStuckY = y;
            }

            BrownConsumeStuck(now, floor, tx, ty, label);
            return;
        }

        if (floor != walkFloor && _brownPhase != BrownPhaseFinal)
        {
            return;
        }

        if (BrownConsumeStuck(now, _brownPhase == BrownPhaseFinal ? BrownDestFloor : walkFloor, tx, ty, label))
        {
            return;
        }

        var moved = false;
        if (x != _brownStuckX || y != _brownStuckY)
        {
            moved = _brownStuckX != int.MinValue;
            _brownStuckX = x;
            _brownStuckY = y;
            _brownStuckMs = now;
            if (_brownStuckMode == 0)
            {
                _brownStuckTries = 0;
            }
        }
        else if (_brownStuckMs <= 0)
        {
            _brownStuckMs = now;
        }

        if (moved && _brownNavAtMs > 0)
        {
            return;
        }

        if (IsWalkSystemPathBusy() && _brownNavAtMs > 0)
        {
            return;
        }

        if (_brownNavAtMs > 0 && now - _brownNavAtMs < BrownNavRetryMs)
        {
            return;
        }

        BrownIssueMove(_brownPhase == BrownPhaseFinal ? BrownDestFloor : walkFloor, tx, ty, label);
    }

    /// <returns>本拍已处理（在等、已挪格或已暂停）。</returns>
    private static bool BrownConsumeStuck(long now, int floor, int tx, int ty, string label)
    {
        if (_brownStuckMode != 0)
        {
            if (now < _brownStuckUntilMs)
            {
                return true;
            }

            _brownStuckMode = 0;
            _brownStuckMs = now;
            if (TryGetPlayerXY(out var sx, out var sy))
            {
                _brownStuckX = sx;
                _brownStuckY = sy;
            }

            BrownIssueMove(floor, tx, ty, label + " 续");
            return true;
        }

        if (_brownStuckMs <= 0 || now - _brownStuckMs < StuckIdleMs)
        {
            return false;
        }

        if (_brownNavAtMs <= 0)
        {
            _brownStuckMs = now;
            return false;
        }

        _brownStuckTries++;
        WriteLog("brown stuck " + label + " tries=" + _brownStuckTries
                 + " xy=" + _brownStuckX + "," + _brownStuckY);
        if (_brownStuckTries >= EscortMaxRecoverFails)
        {
            PauseBrown("卡楼梯多次未解开，已暂停");
            return true;
        }

        if (_brownStuckTries == 1)
        {
            AbortEscortTaskPathFully("brown-stuck");
            _brownStuckMode = 1;
            _brownStuckUntilMs = now + EscortStuckFirstAbortWaitMs;
            SetBrownNote("卡位，清路径后继续");
            return true;
        }

        if (TryRandomStepOne())
        {
            _brownStuckMode = 2;
            _brownStuckUntilMs = now + StuckResumeDelayMs;
            SetBrownNote("卡楼梯，挪一格后继续");
            Tip("大布朗：卡楼梯，挪一格后继续");
            WriteLog("brown random step " + label);
            return true;
        }

        _brownStuckMs = now;
        return false;
    }

    private static void BrownIssueMove(int floor, int x, int y, string label)
    {
        _brownNavAtMs = NowMs();
        string how;
        var ok = TryChongyangLocalWalk(floor, x, y, out how);
        WriteLog("brown move " + label + " " + floor + " " + x + "," + y + " ok=" + ok + " " + how);
    }
}
