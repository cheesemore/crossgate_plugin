using System;
using System.Reflection;

/// <summary>
/// 自动匹配巅峰赛。不在 1154 时走大乱斗同一条路：回城点 6 → 1000(238,64) → 1154。
/// 到 (43,32) 后对话 (44,32) 巅峰之路见证者，等 1 秒再点开始匹配。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int PeakMapFloor = 1154;
    private const int PeakStandX = 43;
    private const int PeakStandY = 32;
    private const int PeakNpcX = 44;
    private const int PeakNpcY = 32;
    private const string PeakNpcName = "巅峰之路见证者";
    private const string PeakPanelName = "RankPVPBattlePanel";
    private const long PeakMatchTimeoutMs = 40000;
    private const long PeakNoResponseMs = 5000;
    private const int PeakMaxFails = 3;
    private const long PeakStepWaitMs = 1000;
    private const long PeakTalkGiveUpMs = 8000;

    private const int PeakIdle = 0;
    private const int PeakReturn = 1;
    private const int PeakWaitReturn = 2;
    private const int PeakNavWarp = 3;
    private const int PeakWaitWarp = 4;
    private const int PeakArrive = 5;
    private const int PeakNavStand = 6;
    private const int PeakTalk = 7;
    private const int PeakMatch = 8;
    private const int PeakWaitBattle = 9;
    private const int PeakCancelWait = 10;
    private const int PeakInBattle = 11;

    private static bool _peakMatchActive;
    private static int _peakPhase;
    private static int _peakFails;
    private static string _peakNote = "";
    private static long _peakUntilMs;
    private static long _peakClickMs;
    private static long _peakLastNavMs;
    private static long _peakLastLookMs;
    private static long _peakTalkSinceMs;
    private static long _peakReturnSinceMs;
    private static long _peakWarpSinceMs;
    private static int _peakReturnTries;
    private static bool _peakSawMatching;
    private static long _peakWeekWaitSinceMs;

    /// <summary>中控「自动匹配巅峰赛」。成功以「已启动」开头。</summary>
    public static string TryStartPeakMatchFromControl()
    {
        if (!EnablePrivatePeakMatch)
        {
            SetControlResult(false, "自动匹配巅峰赛未开放");
            return "自动匹配巅峰赛未开放";
        }

        if (_peakMatchActive)
        {
            SetControlResult(false, "自动匹配巅峰赛已在运行");
            return "自动匹配巅峰赛已在运行";
        }

        string why;
        if (!PeakWithinWindow(out why))
        {
            Tip("自动匹配巅峰赛：" + why);
            SetControlResult(false, why);
            return why;
        }

        var err = StartPeakMatch();
        if (string.IsNullOrEmpty(err))
        {
            SetControlResult(false, "进行中 自动匹配巅峰赛");
            return "已启动";
        }

        SetControlResult(false, err);
        return err;
    }

    /// <summary>脚本页按钮。点一下开，再点一下停。</summary>
    private static void TogglePeakMatch()
    {
        if (!EnablePrivatePeakMatch)
        {
            return;
        }

        if (_peakMatchActive)
        {
            StopPeakMatch("手动停止");
            return;
        }

        var err = StartPeakMatch();
        if (!string.IsNullOrEmpty(err))
        {
            Tip(err.StartsWith("自动匹配巅峰赛", StringComparison.Ordinal) ? err : ("自动匹配巅峰赛：" + err));
        }
    }

    /// <summary>成功返回 null。</summary>
    private static string StartPeakMatch()
    {
        string why;
        if (!PeakWithinWindow(out why))
        {
            Tip("自动匹配巅峰赛：" + why);
            return why;
        }

        if (_dojoRunActive || _dojoHellActive || _floraHealActive || _banshanTestActive
            || _warpWaitActive || _wildExActive || _fullScriptActive || _moneyFarmActive
            || _crystalChallengeActive || _saveGoldActive || _coinExActive || _potReceiveActive
            || _brownActive || _petSplitActive || _hangNavActive || _sellStoneActive
            || _brawlSignActive)
        {
            return "请先停其它脚本";
        }

        PreparePeakMatchCombat();
        _peakMatchActive = true;
        _peakFails = 0;
        _peakSawMatching = false;
        _peakUntilMs = 0;
        _peakClickMs = 0;
        _peakLastNavMs = 0;
        _peakLastLookMs = 0;
        _peakTalkSinceMs = 0;
        _peakReturnSinceMs = 0;
        _peakWarpSinceMs = 0;
        _peakReturnTries = 0;
        _peakWeekWaitSinceMs = 0;
        if (IsInBattleNow())
        {
            _peakPhase = PeakInBattle;
            _peakNote = "战斗中，结束后继续匹配";
        }
        else
        {
            PeakBeginTravel("自动匹配巅峰赛已开启");
        }

        Tip("自动匹配巅峰赛已开启");
        WriteLog("peak-match start " + _peakNote);
        RefreshScriptTabIfVisible();
        RefreshScriptRunStatus();
        return null;
    }

    /// <summary>切常规、开 AI 和 AIPK、打开 PVP 允许自动、关掉跳过动画。</summary>
    private static void PreparePeakMatchCombat()
    {
        try
        {
            if (!AllowPvpAutoBattle)
            {
                AllowPvpAutoBattle = true;
                Tip("PVP允许自动战斗：开");
            }

            _pvpAutoHold = true;
            WriteLog("peak-match AllowPvpAutoBattle=true hold=true");
        }
        catch (Exception ex)
        {
            WriteLog("peak-match pvp auto EX: " + RootMessage(ex));
        }

        try
        {
            if (_battleMode != ModeNormal)
            {
                SelectBattleMode(ModeNormal);
            }
        }
        catch (Exception ex)
        {
            WriteLog("peak-match mode EX: " + RootMessage(ex));
        }

        if (!_superAiActive)
        {
            StartSuperAi();
        }

        EnsureSuperAiPkOn();

        try
        {
            if (_skipBattleAnim)
            {
                _skipBattleAnim = false;
                _skipBattleAnimFlushLogged = false;
                _skipBattleAnimCmdSinceMs = 0;
                _skipBattleAnimManualDone = false;
                ReleaseHeldBattleChars("peak-match");
                WriteLog("peak-match skip anim off");
                Tip("已关闭跳过动画");
            }
        }
        catch (Exception ex)
        {
            WriteLog("peak-match skip EX: " + RootMessage(ex));
        }

        if (_tab == TabSettings)
        {
            try
            {
                ClearBody();
                BuildSettingsBody();
                RefreshTabButtonLabels();
            }
            catch (Exception ex)
            {
                WriteLog("peak-match settings refresh EX: " + RootMessage(ex));
            }
        }
        else if (_tab == TabBattle)
        {
            try
            {
                ClearBody();
                BuildBattleBody();
                RefreshTabButtonLabels();
            }
            catch (Exception ex)
            {
                WriteLog("peak-match battle refresh EX: " + RootMessage(ex));
            }
        }
    }

    private static void StopPeakMatch(string reason)
    {
        if (!_peakMatchActive && _peakPhase == PeakIdle)
        {
            return;
        }

        _peakMatchActive = false;
        _peakPhase = PeakIdle;
        PeakCancelMatch();
        _peakNote = reason ?? "";
        Tip("自动匹配巅峰赛已停止：" + _peakNote);
        WriteLog("peak-match stop " + _peakNote);
        RefreshScriptTabIfVisible();
        RefreshScriptRunStatus();
    }

    private static string FormatPeakMatchStatus()
    {
        return "自动匹配巅峰赛: " + PeakPhaseName(_peakPhase)
               + " 失败" + _peakFails + "/" + PeakMaxFails
               + "\n" + (_peakNote ?? "");
    }

    private static void TickPeakMatch()
    {
        if (!_peakMatchActive)
        {
            return;
        }

        if (!EnablePrivatePeakMatch)
        {
            StopPeakMatch("未开放");
            return;
        }

        var now = NowMs();
        if (IsInBattleNow())
        {
            if (_peakPhase != PeakInBattle)
            {
                _peakFails = 0;
                _peakSawMatching = false;
                _peakPhase = PeakInBattle;
                _peakNote = "已进入战斗";
                WriteLog("peak-match battle");
                RefreshScriptRunStatus();
            }

            return;
        }

        if (_peakPhase == PeakInBattle)
        {
            _peakPhase = PeakArrive;
            _peakUntilMs = now + PeakStepWaitMs;
            _peakLastNavMs = 0;
            _peakLastLookMs = 0;
            _peakTalkSinceMs = 0;
            _peakNote = "战斗结束，1秒后继续";
            RefreshScriptRunStatus();
            return;
        }

        int floor;
        string floorName;
        int mapResId;
        TryGetCurrentMapInfo(out floor, out floorName, out mapResId);
        int px;
        int py;
        TryGetPlayerXY(out px, out py);

        switch (_peakPhase)
        {
            case PeakReturn:
                DojoSendReturnCity();
                _peakReturnSinceMs = now;
                _peakReturnTries++;
                _peakPhase = PeakWaitReturn;
                _peakNote = "回城点6（第" + _peakReturnTries + "次）";
                break;

            case PeakWaitReturn:
                if (floor == DojoReturnFloor
                    && Math.Abs(px - DojoReturnX) + Math.Abs(py - DojoReturnY) <= 8)
                {
                    _peakPhase = PeakNavWarp;
                    _peakLastNavMs = 0;
                    _peakNote = "已回城，去传送点";
                    break;
                }

                if (now - _peakReturnSinceMs >= DojoReturnWaitMs)
                {
                    if (_peakReturnTries >= 3)
                    {
                        StopPeakMatch("回城点6多次未到位");
                        return;
                    }

                    _peakPhase = PeakReturn;
                    _peakNote = "回城未到位，再试";
                }

                break;

            case PeakNavWarp:
                if (floor != DojoReturnFloor)
                {
                    _peakReturnTries = 0;
                    _peakPhase = PeakReturn;
                    _peakNote = "离开回城点，重头回城";
                    break;
                }

                if (Math.Abs(px - DojoWarpStandX) + Math.Abs(py - DojoWarpStandY) <= 1)
                {
                    _peakWarpSinceMs = now;
                    _peakPhase = PeakWaitWarp;
                    _peakNote = "等切" + PeakMapFloor;
                    break;
                }

                if (_peakLastNavMs == 0 || now - _peakLastNavMs >= DojoNavRetryMs)
                {
                    string how;
                    _peakNote = TryNavigateTo(DojoReturnFloor, DojoWarpStandX, DojoWarpStandY, out how)
                        ? ("寻路传送点 " + how)
                        : ("寻路传送点失败 " + how);
                    _peakLastNavMs = now;
                }

                break;

            case PeakWaitWarp:
                if (floor == PeakMapFloor)
                {
                    _peakPhase = PeakArrive;
                    _peakUntilMs = now + PeakStepWaitMs;
                    _peakLastNavMs = 0;
                    _peakNote = "已进1154，等1秒";
                    break;
                }

                if (now - _peakWarpSinceMs >= DojoWarpTimeoutMs)
                {
                    _peakReturnTries = 0;
                    _peakPhase = PeakReturn;
                    _peakNote = "切1154超时，重新回城";
                    Tip("切图1154失败，重新回城");
                }

                break;

            case PeakArrive:
                if (floor <= 0)
                {
                    break;
                }

                if (floor != PeakMapFloor)
                {
                    _peakReturnTries = 0;
                    _peakPhase = PeakReturn;
                    _peakNote = "离开1154，重新回城";
                    break;
                }

                if (now >= _peakUntilMs)
                {
                    _peakPhase = PeakNavStand;
                    _peakLastNavMs = 0;
                    _peakNote = "去(" + PeakStandX + "," + PeakStandY + ")";
                }

                break;

            case PeakNavStand:
                if (floor <= 0)
                {
                    break;
                }

                if (floor != PeakMapFloor)
                {
                    _peakReturnTries = 0;
                    _peakPhase = PeakReturn;
                    _peakNote = "离开1154，重新回城";
                    break;
                }

                if (Math.Abs(px - PeakStandX) + Math.Abs(py - PeakStandY) <= 1)
                {
                    _peakPhase = PeakTalk;
                    _peakLastLookMs = 0;
                    _peakTalkSinceMs = 0;
                    _peakNote = "对话" + PeakNpcName;
                    break;
                }

                if (_peakLastNavMs == 0 || now - _peakLastNavMs >= DojoNavRetryMs)
                {
                    string how;
                    _peakNote = TryNavigateTo(PeakMapFloor, PeakStandX, PeakStandY, out how)
                        ? ("寻路(" + PeakStandX + "," + PeakStandY + ") " + how)
                        : ("寻路失败 " + how);
                    _peakLastNavMs = now;
                }

                break;

            case PeakTalk:
                if (floor <= 0)
                {
                    break;
                }

                if (floor != PeakMapFloor)
                {
                    _peakReturnTries = 0;
                    _peakPhase = PeakReturn;
                    _peakNote = "离开1154，重新回城";
                    break;
                }

                if (_peakLastLookMs > 0 && PeakPanelOpen())
                {
                    _peakPhase = PeakMatch;
                    _peakUntilMs = now + PeakStepWaitMs;
                    _peakNote = "面板已开，等1秒";
                    break;
                }

                if (_peakTalkSinceMs == 0)
                {
                    _peakTalkSinceMs = now;
                }

                if (now - _peakLastLookMs >= DojoLookRetryMs)
                {
                    var obj = FindNpcObjIndexByNameOrPos(PeakNpcName, "见证者", PeakNpcX, PeakNpcY);
                    if (obj >= 0)
                    {
                        FullScriptSendLookNpc(obj);
                        _peakNote = "对话" + PeakNpcName;
                    }
                    else
                    {
                        _peakNote = "找不到" + PeakNpcName;
                    }

                    _peakLastLookMs = now;
                }

                if (now - _peakTalkSinceMs >= PeakTalkGiveUpMs)
                {
                    _peakTalkSinceMs = now;
                    _peakLastLookMs = 0;
                    _peakNote = "面板没打开，再对话";
                }

                break;

            case PeakMatch:
                if (now < _peakUntilMs)
                {
                    break;
                }

                if (!PeakWithinWindow(out var late))
                {
                    StopPeakMatch(late);
                    return;
                }

                if (!PeakPanelOpen())
                {
                    _peakPhase = PeakTalk;
                    _peakLastLookMs = 0;
                    _peakTalkSinceMs = 0;
                    _peakWeekWaitSinceMs = 0;
                    _peakNote = "面板已关，重新对话";
                    break;
                }

                int weekUsed;
                int weekMax;
                if (!PeakReadWeek(out weekUsed, out weekMax))
                {
                    if (_peakWeekWaitSinceMs == 0)
                    {
                        _peakWeekWaitSinceMs = now;
                    }

                    if (now - _peakWeekWaitSinceMs >= PeakTalkGiveUpMs)
                    {
                        PeakFailAttempt("没读到本周场次");
                        return;
                    }

                    _peakNote = "等本周场次";
                    break;
                }

                _peakWeekWaitSinceMs = 0;
                var weekLine = "本周场次 " + weekUsed + "/" + weekMax;
                Tip(weekLine);
                WriteLog("peak-match " + weekLine);
                if (weekUsed >= weekMax)
                {
                    StopPeakMatch(weekLine + "，已打满");
                    return;
                }

                _peakSawMatching = false;
                _peakClickMs = now;
                if (!PeakClickStart())
                {
                    PeakFailAttempt("点击开始匹配没发出去");
                    return;
                }

                _peakPhase = PeakWaitBattle;
                _peakNote = "已点开始匹配";
                WriteLog("peak-match click fails=" + _peakFails);
                break;

            case PeakWaitBattle:
                if (PeakMatchingVisible())
                {
                    _peakSawMatching = true;
                }

                var waited = now - _peakClickMs;
                if (!_peakSawMatching && waited >= PeakNoResponseMs)
                {
                    PeakFailAttempt("点了没反应");
                    return;
                }

                if (waited >= PeakMatchTimeoutMs)
                {
                    PeakFailAttempt("匹配超时");
                    return;
                }

                _peakNote = _peakSawMatching
                    ? ("匹配中 " + ((PeakMatchTimeoutMs - waited) / 1000) + "秒")
                    : ("等匹配反应 " + (waited / 1000) + "秒");
                break;

            case PeakCancelWait:
                if (now < _peakUntilMs)
                {
                    break;
                }

                if (floor == PeakMapFloor
                    && Math.Abs(px - PeakStandX) + Math.Abs(py - PeakStandY) <= 1
                    && PeakPanelOpen())
                {
                    _peakPhase = PeakMatch;
                    _peakUntilMs = 0;
                    _peakNote = "重新开始匹配";
                    break;
                }

                PeakBeginTravel("重新去匹配点");
                break;
        }

        RefreshScriptRunStatus();
    }

    private static void PeakBeginTravel(string note)
    {
        int floor;
        string floorName;
        int mapResId;
        TryGetCurrentMapInfo(out floor, out floorName, out mapResId);
        _peakLastNavMs = 0;
        _peakLastLookMs = 0;
        _peakTalkSinceMs = 0;
        if (floor == PeakMapFloor)
        {
            _peakPhase = PeakNavStand;
            _peakNote = note;
            return;
        }

        _peakReturnTries = 0;
        _peakPhase = PeakReturn;
        _peakNote = "不在1154，回城点6";
    }

    private static void PeakFailAttempt(string why)
    {
        _peakFails++;
        WriteLog("peak-match fail " + _peakFails + " " + why);
        PeakCancelMatch();
        if (_peakFails >= PeakMaxFails)
        {
            StopPeakMatch("连续" + PeakMaxFails + "次没匹配成功（" + why + "）");
            return;
        }

        _peakPhase = PeakCancelWait;
        _peakUntilMs = NowMs() + PeakStepWaitMs;
        _peakNote = why + "，" + _peakFails + "/" + PeakMaxFails + "，1秒后重试";
        RefreshScriptRunStatus();
    }

    private static bool PeakWithinWindow(out string why)
    {
        var t = DateTime.Now;
        var minute = t.Hour * 60 + t.Minute;
        if (minute >= 20 * 60 + 1 && minute <= 21 * 60 + 55)
        {
            why = "";
            return true;
        }

        why = "不在20:01-21:55（现" + t.ToString("HH:mm") + "）";
        return false;
    }

    /// <summary>面板 m_Info.WeekCnt / WeekMax，界面上就是本周场次 X/Y。</summary>
    private static bool PeakReadWeek(out int used, out int max)
    {
        used = 0;
        max = 0;
        try
        {
            var panel = GetUiPanel(PeakPanelName);
            if (panel == null)
            {
                return false;
            }

            var info = GetMember(panel, "m_Info");
            if (info == null)
            {
                return false;
            }

            used = Math.Max(0, Convert.ToInt32(GetMember(info, "WeekCnt") ?? 0));
            max = Convert.ToInt32(GetMember(info, "WeekMax") ?? 0);
            return max > 0;
        }
        catch (Exception ex)
        {
            WriteLog("peak week EX " + RootMessage(ex));
            return false;
        }
    }

    private static bool PeakPanelOpen()
    {
        var panel = GetUiPanel(PeakPanelName);
        return panel != null && IsUnityObjectActive(panel);
    }

    private static bool PeakMatchingVisible()
    {
        var panel = GetUiPanel(PeakPanelName);
        if (panel == null)
        {
            return false;
        }

        var obj = GetMember(panel, "m_Obj_Matching");
        return obj != null && IsUnityObjectActive(obj);
    }

    private static bool PeakClickStart()
    {
        var panel = GetUiPanel(PeakPanelName);
        if (panel != null && IsUnityObjectActive(panel))
        {
            var btn = GetMember(panel, "m_Btn_Match");
            if (btn != null && InvokeButtonClick(btn))
            {
                return true;
            }
        }

        return PeakSendLadder("开始匹配");
    }

    private static void PeakCancelMatch()
    {
        PeakSendLadder("取消匹配");
        try
        {
            var panel = GetUiPanel(PeakPanelName);
            if (panel == null)
            {
                return;
            }

            var close = panel.GetType().GetMethod(
                "CloseMatching",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                Type.EmptyTypes,
                null);
            if (close != null)
            {
                close.Invoke(panel, null);
            }
        }
        catch (Exception ex)
        {
            WriteLog("peak close matching EX " + RootMessage(ex));
        }
    }

    private static bool PeakSendLadder(string type)
    {
        try
        {
            var mgr = GetManagerInstance("PVPActivityManager");
            if (mgr == null)
            {
                WriteLog("peak no PVPActivityManager");
                return false;
            }

            var uid = GetMainPlayerUidSafe() ?? "";
            var method = mgr.GetType().GetMethod(
                "SendRankLadderMsg",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(string), typeof(long), typeof(int) },
                null);
            if (method == null)
            {
                WriteLog("peak no SendRankLadderMsg");
                return false;
            }

            method.Invoke(mgr, new object[] { type, uid, 0L, 0 });
            WriteLog("peak send " + type);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("peak send EX " + RootMessage(ex));
            return false;
        }
    }

    private static string PeakPhaseName(int phase)
    {
        switch (phase)
        {
            case PeakReturn:
            case PeakWaitReturn:
                return "回城";
            case PeakNavWarp:
            case PeakWaitWarp:
                return "去1154";
            case PeakArrive:
                return "进图等待";
            case PeakNavStand:
                return "去匹配点";
            case PeakTalk:
                return "对话";
            case PeakMatch:
                return "等点击";
            case PeakWaitBattle:
                return "匹配中";
            case PeakCancelWait:
                return "重试前等待";
            case PeakInBattle:
                return "战斗中";
            default:
                return "空闲";
        }
    }
}
