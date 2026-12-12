using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

/// <summary>
/// 魔物遗迹新。从魔物遗迹整段复制，旧按钮和旧流程保留。
/// 关卡、挑战货币跟原来的选关和设置。路线、NPC 记录用自己的文件。
/// </summary>
public static partial class SeqChapterTestUi
{
    // ----- 魔物遗迹新循环。先开 AI战斗+AI魔物。启动时跳过战斗首回合 0、每回合 0。每轮：5人且队长非绑定金币≥10万 → 法兰治疗 → 回登入点 → 43100(147,151) → 43186(15,5) → 挑战。二层三层按记录点从近到远导航，走通记下起点终点，都走不通则暂停。进二层若刚换到 5 线，先停 1 秒再寻路。第三场打完换到 5 线，再停 1 秒，然后等出口。存完改造图后再停 1 秒开下一轮。战败停止。 -----
    private static bool _relicNewActive;
    private static int _relicNewPhase;
    private static long _relicNewPhaseAtMs;
    private static long _relicNewLastActionMs;
    private static bool _relicNewPrevInBattle;
    private static bool _relicNewInfoWasReady;
    private static string _relicNewNote = "";
    private const int RelicNewDungeonId = 201;
    /// <summary>货币窗第一项是钻石、第二项是金币：选项序号 +1 写入 PriceType。</summary>
    private const int RelicNewPriceTypeDiamond = 1;
    private const int RelicNewPriceTypeGold = 2;
    /// <summary>全队激活：BuyIndex=2，费用按 5 人计，只扣队长。</summary>
    private const int RelicNewBuyIndexTeam = 2;
    /// <summary>开局必须正好 5 人。金币查队长 unBindGold≥10 万；钻石查队长 crystal≥750。</summary>
    private const int RelicNewRequiredTeam = 5;
    private const long RelicNewCaptainUnbindGold = 100000;
    private const long RelicNewCaptainDiamond = 750;
    private const int RelicNewMap2 = 26015;
    private const int RelicNewMap3 = 26016;
    /// <summary>本段已解析的站位 / NPC。二层、三层各解析一次。</summary>
    private static int _relicNewStandX = -1;
    private static int _relicNewStandY = -1;
    private static int _relicNewNpcX = -1;
    private static int _relicNewNpcY = -1;
    /// <summary>当前区域内服务器刷出的 NPC，按离人远近排队，走不到就换下一个。</summary>
    private static readonly List<int> _relicNewCandX = new List<int>();
    private static readonly List<int> _relicNewCandY = new List<int>();
    private static readonly List<string> _relicNewCandName = new List<string>();
    private static int _relicNewCandAt;
    private static long _relicNewCandSinceMs;
    private static int _relicNewCandSeenX = int.MinValue;
    private static int _relicNewCandSeenY = int.MinValue;
    private static long _relicNewCandPauseUntilMs;
    /// <summary>设置里勾选后，26015 / 26016 上刷出的 NPC 记到游戏目录 SeqChapterRelicNewNpc.txt。坐标两层共用。</summary>
    private static bool _relicNewNpcRecordOn;
    private static bool _relicNewNpcRecordLoaded;
    private static object _relicNewNpcRecordLabel;
    private static long _relicNewNpcRecordScanMs;
    private static readonly List<int> _relicNewRecX = new List<int>();
    private static readonly List<int> _relicNewRecY = new List<int>();
    private static readonly List<string> _relicNewRecName = new List<string>();
    private static readonly List<string> _relicNewRecFloors = new List<string>();
    /// <summary>
    /// 26015 与 26016 地面分成 9 块互不相连的区域，坐标两层通用。
    /// 每项：x1,y1,x2,y2，后两格保留不用。NPC 不写死，进图后在人所在区域内找服务器刷出的点。
    /// </summary>
    private static readonly int[] RelicNewAreas =
    {
        14, 192, 113, 327, -1, -1,
        387, 8, 468, 125, -1, -1,
        300, 195, 390, 292, -1, -1,
        175, 9, 229, 89, -1, -1,
        168, 201, 228, 278, -1, -1,
        454, 197, 499, 279, -1, -1,
        276, 11, 331, 54, -1, -1,
        73, 2, 102, 57, -1, -1,
        7, 3, 22, 50, -1, -1
    };
    /// <summary>
    /// 已走通并确认有 NPC 的区域。每项：RelicNewAreas 下标、NPC x、NPC y。
    /// 落在这些区域里只走这一只，不再混试别的记录点。
    /// </summary>
    private static readonly int[] RelicNewFixedRoutes =
    {
        0, 70, 227,
        6, 423, 45,
        12, 351, 216,
        18, 207, 27,
        24, 205, 213,
        30, 461, 204,
        36, 308, 21,
        42, 87, 12,
        48, 15, 7
    };
    private static readonly string[] RelicNewFixedRouteNames =
    {
        "森林之主",
        "暗杀刺客",
        "暗影魔魂",
        "死灵王者",
        "断角牛魔",
        "不灭骑士",
        "暗奇美拉",
        "暗影巨龙",
        "人族领袖"
    };
    private const long RelicNewInfoWaitMs = 8000;
    private const long RelicNewBattleWaitMs = 25000;
    private const long RelicNewMapWaitMs = 20000;
    private const long RelicNewWalkWaitMs = 45000;
    private const long RelicNewTalkWaitMs = 20000;
    private const long RelicNewTalkSettleMs = 1000;
    /// <summary>到站等 1 秒后点一次；窗口没开再等 1 秒点第二次，仍没有就停。</summary>
    private const int RelicNewTalkMaxAttempts = 2;
    private static int _relicNewTalkAttempts;
    private const long RelicNewNavRetryMs = 2500;
    private const long RelicNewLookRetryMs = 1200;
    /// <summary>对着一个 NPC 的南边一格，人一直不动就换下一个。</summary>
    private const long RelicNewCandGiveUpMs = 8000;
    private const string RelicNewNpcRecordFileName = "SeqChapterRelicNewNpc.txt";
    private const int RelicNewPhaseFetch = 1;
    private const int RelicNewPhaseWaitInfo = 2;
    private const int RelicNewPhaseWaitBattle1 = 3;
    private const int RelicNewPhaseBattle1 = 4;
    private const int RelicNewPhaseWaitMap2 = 5;
    private const int RelicNewPhaseWalk2 = 6;
    private const int RelicNewPhaseTalk2 = 7;
    private const int RelicNewPhaseWaitBattle2 = 8;
    private const int RelicNewPhaseBattle2 = 9;
    private const int RelicNewPhaseWaitMap3 = 10;
    private const int RelicNewPhaseWalk3 = 11;
    private const int RelicNewPhaseTalk3 = 12;
    private const int RelicNewPhaseWaitBattle3 = 13;
    private const int RelicNewPhaseBattle3 = 14;
    /// <summary>第三场胜利后仍在三层，传送到出口附近再对话。</summary>
    private const int RelicNewPhaseWaitExit = 15;
    private const int RelicNewPhaseWalkExit = 16;
    private const int RelicNewPhaseTalkExit = 17;
    /// <summary>出口选第二项后，再点领奖弹窗的确定。</summary>
    private const int RelicNewPhaseExitOk = 28;
    private const long RelicNewExitOkWaitMs = 5000;
    private const long RelicNewExitWarpWaitMs = 12000;
    private const long RelicNewExitLandMs = 2000;
    /// <summary>出口选第二项并点确定后，全员背包里名字含「改造图」的道具存进账号银行。</summary>
    private const int RelicNewPhaseBank = 18;
    private const string RelicNewBlueprintKeyword = "改造图";
    private const long RelicNewBankGapMs = 1000;
    private const long RelicNewBankAppearWaitMs = 8000;
    private const int RelicNewBankMaxFails = 5;
    /// <summary>回登入点后的城，以及门口切过去的挑战图。</summary>
    private const int RelicNewLoginFloor = 43100;
    private const int RelicNewLoginX = 147;
    private const int RelicNewLoginY = 151;
    private const int RelicNewDoorFloor = 43186;
    private const int RelicNewDoorX = 15;
    private const int RelicNewDoorY = 5;
    private const long RelicNewSettleMs = 1000;
    private const int RelicNewPhasePrep = 19;
    private const int RelicNewPhaseHeal = 20;
    /// <summary>治疗完成后魔池低于 10000：先用饭团 15210×100，不够再用锅子 15211×100。失败则停脚本。</summary>
    private const int RelicNewPhaseMp = 25;
    private const int RelicNewMpLow = 10000;
    private const int RelicNewMpUseNum = 100;
    private const int RelicNewPhaseWaitLogin = 21;
    private const int RelicNewPhaseWalkGate = 22;
    private const int RelicNewPhaseWaitWarp = 23;
    private const int RelicNewPhaseWalkDoor = 24;
    /// <summary>第三场（Boss）打完：换到排序后的第 5 线，再停 1 秒。</summary>
    private const int RelicNewPhaseAfterBoss = 26;
    private const int RelicNewAfterBossLineNo = 5;
    private const int RelicNewAfterBossStayMinMs = 1000;
    private const int RelicNewAfterBossStaySpanMs = 1;
    private const long RelicNewAfterBossLineWaitMs = 1000;
    private static long _relicNewAfterBossUntilMs;
    private static bool _relicNewAfterBossLineSent;
    /// <summary>二层换到 5 线后先停 1 秒，再进入寻路。</summary>
    private static bool _relicNewFloor2LineHeld;
    private static long _relicNewFloor2LineUntilMs;
    /// <summary>一轮存完改造图后、下一轮开始前的停留。</summary>
    private const int RelicNewPhaseLoopGap = 27;
    private static long _relicNewLoopGapUntilMs;
    private static int _relicNewRound;
    private static bool _relicNewMpDone;
    private static bool _relicNewLoginLineSent;
    private static int _relicNewMpStep;
    private static int _relicNewMpPickId;
    private static long _relicNewMpWaitMs;
    /// <summary>魔物遗迹新补魔上一包发出的时刻。</summary>
    private static long _relicNewMpLastSendMs;
    private static long _relicNewMpWhOpenMs;
    private static bool _relicNewMpWhTabDone;
    private const string RelicNewRouteFileName = "SeqChapterRelicNewRoute.txt";
    /// <summary>落点和已记下的起点相距在这个范围内，就沿用那条终点。</summary>
    private const int RelicNewRouteMatch = 12;
    private static bool _relicNewNavPaused;
    private static int _relicNewRouteStartX = -1;
    private static int _relicNewRouteStartY = -1;
    private static bool _relicNewRouteLoaded;
    private static readonly List<int> _relicNewRouteSx = new List<int>();
    private static readonly List<int> _relicNewRouteSy = new List<int>();
    private static readonly List<int> _relicNewRouteEx = new List<int>();
    private static readonly List<int> _relicNewRouteEy = new List<int>();
    private static readonly List<string> _relicNewBankUids = new List<string>();
    private static int _relicNewBankIndex;
    private static int _relicNewBankFail;
    private static bool _relicNewBankAwait;
    private static bool _relicNewBankAny;
    private static long _relicNewBankAtMs;
    private const int RelicNewExitX = 592;
    private const int RelicNewExitY = 22;
    private const int RelicNewExitSlack = 1;
    private const int RelicNewExitStandX = 592;
    private const int RelicNewExitStandY = 8;
    private const int RelicNewExitNpcX = 592;
    private const int RelicNewExitNpcY = 7;
    /// <summary>先走到 NPC 南边两格，再往北踏进站位，把朝向拉正。整段最多 3 次。</summary>
    private const int RelicNewExitViaY = 9;
    private const int RelicNewExitApproachMax = 3;
    private static int _relicNewExitApproachStep;
    private static int _relicNewExitApproachTries;
    private static bool _relicNewExitReturning;
    private static bool _relicNewExitConfirmed;
    private static long _relicNewExitConfirmAtMs;
    private static long _relicNewExitWarpAtMs;
    /// <summary>启动时记下。下标 0 是 1 号队长，1–4 是 2–5 号队员。</summary>
    private static readonly string[] _relicNewRoster = new string[5];
    private const int RelicNewPhaseClaim = 29;
    private const int RelicNewSummonFloor = 1000;
    private const long RelicNewClaimSwitchMs = 8000;
    private const long RelicNewClaimSummonMs = 30000;
    private const long RelicNewClaimKickMs = 8000;
    private const long RelicNewClaimOverlapMs = 1000;
    private const long RelicNewClaimAfterTalkMs = 2000;
    private const long RelicNewClaimArriveMs = 1000;
    private const long RelicNewClaimGapMs = 300;
    private const long RelicNewClaimSwitchGapMs = 2000;
    private const int RelicNewClaimSubSwitch = 0;
    private const int RelicNewClaimSubWaitSwitch = 1;
    private const int RelicNewClaimSubOpen = 2;
    private const int RelicNewClaimSubWaitOpen = 3;
    private const int RelicNewClaimSubOverlap = 4;
    private const int RelicNewClaimSubWaitOverlap = 5;
    private const int RelicNewClaimSubKick = 6;
    private const int RelicNewClaimSubWaitKick = 7;
    private const int RelicNewClaimSubTalk = 8;
    private const int RelicNewClaimSubConfirm = 9;
    private const int RelicNewClaimSubWaitHalf = 10;
    private const int RelicNewClaimSubDisband = 11;
    private const int RelicNewClaimSubWaitDisband = 12;
    private const int RelicNewClaimSubWaitArrive = 13;
    private const int RelicNewClaimSubWaitSwitchGap = 14;
    private const int RelicNewClaimSubWaitKickGap = 15;
    private const int RelicNewClaimSubArriveOverlap = 16;
    private const int RelicNewClaimSubArriveOverlapWait = 17;
    private static int _relicNewClaimAfter;
    private static int _relicNewClaimTurn;
    private static int _relicNewClaimSub;
    private static int _relicNewClaimKickAt;
    private static long _relicNewClaimDeadline;
    /// <summary>0 空闲，1 已挪开等走回，2 正在走回原点。</summary>
    private static int _relicNewLookNudge;
    private static long _relicNewLookNudgeUntil;
    private static int _relicNewLookHomeX = -1;
    private static int _relicNewLookHomeY = -1;
    private static int _relicNewLookNudgeTries;
    /// <summary>南、北、东、西各一次，再重复一轮。</summary>
    private const int RelicNewLookNudgeMax = 8;

    private static string RelicNewPhaseText()
    {
        switch (_relicNewPhase)
        {
            case RelicNewPhaseFetch: return "打开魔物遗迹新";
            case RelicNewPhaseWaitInfo: return "等回包";
            case RelicNewPhaseWaitBattle1: return "等第一场";
            case RelicNewPhaseBattle1: return "第一场战斗";
            case RelicNewPhaseWaitMap2: return "等二层";
            case RelicNewPhaseWalk2: return "走向二层 NPC";
            case RelicNewPhaseTalk2: return "二层对话";
            case RelicNewPhaseWaitBattle2: return "等第二场";
            case RelicNewPhaseBattle2: return "第二场战斗";
            case RelicNewPhaseWaitMap3: return "等三层";
            case RelicNewPhaseWalk3: return "走向三层 NPC";
            case RelicNewPhaseTalk3: return "三层对话";
            case RelicNewPhaseWaitBattle3: return "等第三场";
            case RelicNewPhaseBattle3: return "第三场战斗";
            case RelicNewPhaseAfterBoss: return "Boss后换5线停留";
            case RelicNewPhaseWaitExit: return "等三层出口";
            case RelicNewPhaseWalkExit: return "走向出口 NPC";
            case RelicNewPhaseTalkExit: return "出口选第二项";
            case RelicNewPhaseExitOk: return "领奖确定后等传送";
            case RelicNewPhaseBank: return "存改造图";
            case RelicNewPhaseLoopGap: return "下一轮前停留";
            case RelicNewPhasePrep: return "检查队伍货币";
            case RelicNewPhaseHeal: return "法兰治疗";
            case RelicNewPhaseMp: return "吃锅子补魔";
            case RelicNewPhaseWaitLogin: return "回登入点";
            case RelicNewPhaseWalkGate: return "走向43100门口";
            case RelicNewPhaseWaitWarp: return "等切到43186";
            case RelicNewPhaseWalkDoor: return "走向挑战点";
            case RelicNewPhaseClaim: return "分人领奖";
            default: return "运行中";
        }
    }

    private static void ToggleRelicNewLoop()
    {
        if (_relicNewNavPaused)
        {
            ResumeRelicNewNav();
            return;
        }

        if (_relicNewActive)
        {
            StopRelicNewLoop("已手动停止");
            return;
        }

        StartRelicNewLoop();
    }

    private static void RelicNewEnter(int phase, string note)
    {
        _relicNewPhase = phase;
        _relicNewPhaseAtMs = NowMs();
        _relicNewLastActionMs = 0;
        _relicNewNote = note ?? "";
        if (phase == RelicNewPhaseWaitMap2)
        {
            _relicNewFloor2LineHeld = false;
            _relicNewFloor2LineUntilMs = 0;
        }

        if (phase == RelicNewPhaseWalk2 || phase == RelicNewPhaseWalk3
            || phase == RelicNewPhaseWaitMap2 || phase == RelicNewPhaseWaitMap3)
        {
            _relicNewStandX = -1;
            _relicNewStandY = -1;
            _relicNewNpcX = -1;
            _relicNewNpcY = -1;
            _relicNewCandX.Clear();
            _relicNewCandY.Clear();
            _relicNewCandName.Clear();
            _relicNewCandAt = 0;
            _relicNewCandPauseUntilMs = 0;
            _relicNewRouteStartX = -1;
            _relicNewRouteStartY = -1;
            _relicNewNavPaused = false;
        }

        if (phase == RelicNewPhaseFetch || phase == RelicNewPhaseWalk2 || phase == RelicNewPhaseWalk3)
        {
            TryEnsureRelicNewHighestBattlePet();
        }

        if (phase == RelicNewPhaseTalk2 || phase == RelicNewPhaseTalk3 || phase == RelicNewPhaseTalkExit)
        {
            _relicNewTalkAttempts = 0;
        }

        if (phase == RelicNewPhaseExitOk)
        {
            _relicNewExitConfirmed = false;
            _relicNewExitConfirmAtMs = 0;
            _relicNewExitWarpAtMs = 0;
        }

        if (phase == RelicNewPhaseWaitLogin)
        {
            _relicNewLoginLineSent = false;
        }

        WriteLog("relicnew phase=" + phase + " " + _relicNewNote);
    }

    /// <summary>队伍里每个角色把等级最高的宠物设为出战。已经是最高级则不发包。</summary>
    private static void TryEnsureRelicNewHighestBattlePet()
    {
        TryEnsureHighestBattlePet("魔物遗迹新");
    }

    private static void StopRelicNewLoop(string reason)
    {
        if (!_relicNewActive)
        {
            Tip("魔物遗迹新：未在运行");
            return;
        }

        var text = string.IsNullOrEmpty(reason) ? "已停止" : reason;
        if (text.IndexOf("已手动停止", StringComparison.Ordinal) < 0)
        {
            if (_relicNewNavPaused)
            {
                return;
            }

            _relicNewNavPaused = true;
            _relicNewNote = text;
            try
            {
                StopTaskNavigation(false);
            }
            catch
            {
                // ignore
            }

            WriteLog("relicnew pause " + text + " stage=" + RelicStageLabel());
            Tip("魔物遗迹新已暂停：" + text + "。点继续");
            TryRebuildEscortTab();
            return;
        }

        var phase = _relicNewPhase;
        _relicNewActive = false;
        _relicNewNavPaused = false;
        _relicNewPhase = 0;
        _relicNewPrevInBattle = false;
        _relicNewNote = reason ?? "";
        try
        {
            StopTaskNavigation(false);
        }
        catch
        {
            // ignore
        }

        TryCloseExistingUiPanel("BOSSChallengePanel");
        if (phase == RelicNewPhaseMp || phase == RelicNewPhaseBank)
        {
            CloseRelicNewAccountBankUi();
        }

        if (_floraHealActive && (phase == RelicNewPhaseHeal || phase == RelicNewPhasePrep))
        {
            StopFloraHeal("魔物遗迹新已停止", false);
        }

        var defeat = text.IndexOf("战败", StringComparison.Ordinal) >= 0;
        WriteLog("relicnew stop " + text + " stage=" + RelicStageLabel());
        Tip(defeat ? "魔物遗迹新战败：" + text : "魔物遗迹新：" + text);
        TryRebuildEscortTab();
    }

    private static void StartRelicNewLoop()
    {
        if (_relicActive)
        {
            StopRelicLoop("已切换到魔物遗迹新");
        }

        if (_illusionActive)
        {
            StopIllusionLoop("已切换到魔物遗迹新");
        }

        if (_chongyangActive)
        {
            StopChongyang("已切换到魔物遗迹新");
        }

        if (IsInBattleNow())
        {
            Tip("魔物遗迹新：战斗中不能启动");
            return;
        }

        if (_dragonLoopActive || _midAutumnLoopActive || _escortActive || _escortPicking || _baptismPrepActive)
        {
            CancelEscort(true, "已切换到魔物遗迹新");
        }

        var uid = GetCaptainUid();
        if (string.IsNullOrEmpty(uid))
        {
            Tip("魔物遗迹新：没有队长");
            return;
        }

        if (!IsLocalCaptain())
        {
            Tip("魔物遗迹新：只有队长可以发起");
            return;
        }

        string rosterWhy;
        if (!TryCaptureRelicNewRoster(out rosterWhy))
        {
            Tip("魔物遗迹新：" + rosterWhy);
            return;
        }

        if (_floraHealActive || _dojoRunActive || _dojoHellActive || _fullScriptActive || _brownActive || _petSplitActive || _hangNavActive || _sellStoneActive)
        {
            Tip("魔物遗迹新：请先停掉治疗、百人或全套脚本");
            return;
        }

        if (!IsSuperAiModeAllowed(_battleMode))
        {
            Tip("魔物遗迹新：请先到战斗页选常规，才能开AI战斗");
            return;
        }

        if (!_superAiActive)
        {
            StartSuperAi();
        }

        if (!_superAiActive)
        {
            return;
        }

        var relicClosed = SuppressSuperAiModesForRelic();
        if (!_superAiRelicMode)
        {
            _superAiRelicMode = true;
            _superAiRelicBossBattle = -1;
            _superAiRelicBossIdx = -1;
            Tip("AI魔物已开启" + relicClosed);
            WriteLog("relicnew enable AI魔物");
        }

        if (_tab == TabSuperAi)
        {
            ClearBody();
            BuildSuperAiBody();
            RefreshTabButtonLabels();
        }

        ApplyRelicNewSkipAnimDelays();
        _relicNewActive = true;
        _relicNewPrevInBattle = false;
        _relicNewInfoWasReady = false;
        _relicNewRound = 0;
        _relicNewAfterBossUntilMs = 0;
        _relicNewAfterBossLineSent = false;
        BeginRelicNewRound();
        WriteLog("relicnew start stage=" + RelicStageLabel() + " id=" + RelicStageId());
        Tip("魔物遗迹新已开启：" + RelicStageLabel() + "，跳过战斗首回合0、每回合0");
        TryRebuildEscortTab();
    }

    private static void BeginRelicNewRound()
    {
        _relicNewRound++;
        _relicNewMpDone = false;
        _relicNewMpStep = 0;
        _relicNewMpPickId = 0;
        RelicNewEnter(RelicNewPhasePrep, "第" + _relicNewRound + "轮");
    }

    private static void TickRelicNewLoopGap(long now)
    {
        if (IsInBattleNow())
        {
            _relicNewNote = "战斗中，停留结束后再开下一轮";
            return;
        }

        if (now < _relicNewLoopGapUntilMs)
        {
            var left = (int)(_relicNewLoopGapUntilMs - now);
            _relicNewNote = "下一轮前停留 剩" + FormatLoopGap(left);
            return;
        }

        BeginRelicNewRound();
    }

    private static bool TryRelicNewTeamGold(out string why)
    {
        why = "";
        var uid = GetCaptainUid();
        var teamNum = GetEscortTeamNum();
        EnsureRelicPayLoaded();
        var parts = new List<string>();
        if (teamNum != RelicNewRequiredTeam)
        {
            parts.Add("队伍需5人（现" + teamNum + "）");
        }

        if (_relicPayDiamond)
        {
            var diamond = GetPlayerCrystal(uid);
            if (diamond < RelicNewCaptainDiamond)
            {
                parts.Add("队长钻石" + diamond + "（需" + RelicNewCaptainDiamond + "）");
            }
        }
        else
        {
            var unbindGold = GetPlayerUnbindGold(uid);
            if (unbindGold < RelicNewCaptainUnbindGold)
            {
                parts.Add("队长非绑定金币" + unbindGold + "（需" + RelicNewCaptainUnbindGold + "）");
            }
        }

        if (parts.Count == 0)
        {
            return true;
        }

        why = string.Join("，", parts.ToArray());
        return false;
    }

    private static bool TryOpenRelicNewChallengeTab(string uid)
    {
        try
        {
            if (!string.IsNullOrEmpty(uid))
            {
                SetStaticMember("PlayerDataHolder", "SelectPlayerUid", uid);
            }
        }
        catch
        {
            // ignore
        }

        if (!IsUiPanelLikelyOpen("BOSSChallengePanel"))
        {
            if (!TryOpenUiPanelBare("BOSSChallengePanel"))
            {
                return false;
            }
        }

        var panel = GetUiPanel("BOSSChallengePanel");
        if (panel == null)
        {
            return false;
        }

        try
        {
            SetMember(panel, "m_Uid", uid);
        }
        catch
        {
            // ignore
        }

        var tab = panel.GetType().GetMethod(
            "OnValueChangeTab5",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            new[] { typeof(bool) },
            null);
        if (tab != null)
        {
            tab.Invoke(panel, new object[] { true });
            WriteLog("relicnew open tab5 uid=" + uid);
            return true;
        }

        return TrySendCrystalAndSwMsg("获取数据", RelicNewDungeonId, 0, uid);
    }

    private static int RelicNewPriceType()
    {
        return RelicPayIsDiamond() ? RelicNewPriceTypeDiamond : RelicNewPriceTypeGold;
    }

    private static bool TrySendRelicNewChallenge(string uid)
    {
        try
        {
            var mgr = GetManagerInstance("BountyOfferedManager");
            if (mgr == null || string.IsNullOrEmpty(uid))
            {
                return false;
            }

            var send = mgr.GetType().GetMethod(
                "SendRemouldChallenge",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(int), typeof(int), typeof(int), typeof(string) },
                null);
            if (send == null)
            {
                WriteLog("relicnew SendRemouldChallenge missing");
                return false;
            }

            var priceType = RelicNewPriceType();
            send.Invoke(mgr, new object[] { RelicStageId(), priceType, RelicNewBuyIndexTeam, uid });
            WriteLog("relicnew challenge id=" + RelicStageId()
                     + " price=" + priceType + " buy=" + RelicNewBuyIndexTeam);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("relicnew challenge EX " + RootMessage(ex));
            return false;
        }
    }

    private static void TickRelicNewLoop()
    {
        if (!_relicNewActive)
        {
            return;
        }

        var now = NowMs();
        var inBattle = IsInBattleNow();
        if (inBattle && IsForceQuitBattleNow())
        {
            StopRelicNewLoop("战败，已停止");
            return;
        }

        if (_relicNewPrevInBattle && !inBattle)
        {
            _relicNewPrevInBattle = false;
            if (IsForceQuitBattleNow())
            {
                StopRelicNewLoop("战败，已停止");
                return;
            }

            if (_relicNewPhase == RelicNewPhaseBattle1 || _relicNewPhase == RelicNewPhaseWaitBattle1)
            {
                RelicNewEnter(RelicNewPhaseWaitMap2, "第一场结束，等魔物遗迹新二层");
            }
            else if (_relicNewPhase == RelicNewPhaseBattle2 || _relicNewPhase == RelicNewPhaseWaitBattle2)
            {
                RelicNewEnter(RelicNewPhaseWaitMap3, "第二场结束，等魔物遗迹新三层");
            }
            else if (_relicNewPhase == RelicNewPhaseBattle3 || _relicNewPhase == RelicNewPhaseWaitBattle3)
            {
                _relicNewAfterBossUntilMs = 0;
                _relicNewAfterBossLineSent = false;
                RelicNewEnter(RelicNewPhaseWaitExit, "打完第三场，等出口");
            }

            return;
        }

        _relicNewPrevInBattle = inBattle;
        if (inBattle)
        {
            if (_relicNewPhase == RelicNewPhaseWaitBattle1)
            {
                TryCloseExistingUiPanel("BOSSChallengePanel");
                RelicNewEnter(RelicNewPhaseBattle1, "第一场战斗中");
            }
            else if (_relicNewPhase == RelicNewPhaseWaitBattle2)
            {
                RelicNewEnter(RelicNewPhaseBattle2, "第二场战斗中");
            }
            else if (_relicNewPhase == RelicNewPhaseWaitBattle3)
            {
                RelicNewEnter(RelicNewPhaseBattle3, "第三场战斗中");
            }
            else if (_relicNewNavPaused && _relicNewPhase == RelicNewPhaseWalk2)
            {
                _relicNewNavPaused = false;
                RelicNewEnter(RelicNewPhaseBattle2, "手动进了第二场");
            }
            else if (_relicNewNavPaused && _relicNewPhase == RelicNewPhaseWalk3)
            {
                _relicNewNavPaused = false;
                RelicNewEnter(RelicNewPhaseBattle3, "手动进了第三场");
            }

            return;
        }

        if (_relicNewNavPaused)
        {
            return;
        }

        switch (_relicNewPhase)
        {
            case RelicNewPhaseFetch:
                TickRelicNewFetch(now);
                break;
            case RelicNewPhaseWaitInfo:
                TickRelicNewWaitInfo(now);
                break;
            case RelicNewPhaseWaitBattle1:
            case RelicNewPhaseWaitBattle2:
            case RelicNewPhaseWaitBattle3:
                TickRelicNewWaitBattle(now);
                break;
            case RelicNewPhaseWaitMap2:
                TickRelicNewWaitMap(now, RelicNewMap2, RelicNewPhaseWalk2, "已到魔物遗迹新二层");
                break;
            case RelicNewPhaseWaitMap3:
                TickRelicNewWaitMap(now, RelicNewMap3, RelicNewPhaseWalk3, "已到魔物遗迹新三层");
                break;
            case RelicNewPhaseWalk2:
                TickRelicNewWalk(now, RelicNewMap2, RelicNewPhaseTalk2, "二层已到站");
                break;
            case RelicNewPhaseWalk3:
                TickRelicNewWalk(now, RelicNewMap3, RelicNewPhaseTalk3, "三层已到站");
                break;
            case RelicNewPhaseTalk2:
                TickRelicNewTalk(now, RelicNewPhaseWaitBattle2, "二层已选第一项，等进战");
                break;
            case RelicNewPhaseTalk3:
                TickRelicNewTalk(now, RelicNewPhaseWaitBattle3, "三层已选第一项，等进战");
                break;
            case RelicNewPhaseAfterBoss:
                TickRelicNewAfterBoss(now);
                break;
            case RelicNewPhaseWaitExit:
                TickRelicNewWaitExit(now);
                break;
            case RelicNewPhaseWalkExit:
                TickRelicNewExitApproach(now);
                break;
            case RelicNewPhaseClaim:
                TickRelicNewClaim(now);
                break;
            case RelicNewPhaseTalkExit:
                TickRelicNewTalkExit(now);
                break;
            case RelicNewPhaseExitOk:
                TickRelicNewExitOk(now);
                break;
            case RelicNewPhaseBank:
                TickRelicNewBank(now);
                break;
            case RelicNewPhaseLoopGap:
                TickRelicNewLoopGap(now);
                break;
            case RelicNewPhasePrep:
                TickRelicNewPrep(now);
                break;
            case RelicNewPhaseHeal:
                TickRelicNewHeal(now);
                break;
            case RelicNewPhaseMp:
                TickRelicNewMp(now);
                break;
            case RelicNewPhaseWaitLogin:
                TickRelicNewWaitLogin(now);
                break;
            case RelicNewPhaseWalkGate:
                TickRelicNewPointWalk(now, RelicNewLoginFloor, RelicNewLoginX, RelicNewLoginY, RelicNewPhaseWaitWarp, "已到门口");
                break;
            case RelicNewPhaseWaitWarp:
                TickRelicNewWaitWarp(now);
                break;
            case RelicNewPhaseWalkDoor:
                TickRelicNewPointWalk(now, RelicNewDoorFloor, RelicNewDoorX, RelicNewDoorY, RelicNewPhaseFetch, "已到挑战点");
                break;
        }
    }

    private static void TickRelicNewPrep(long now)
    {
        string why;
        if (!TryRelicNewTeamGold(out why))
        {
            StopRelicNewLoop(why);
            return;
        }

        if (_floraHealActive)
        {
            _relicNewNote = "等治疗结束";
            return;
        }

        StartFloraHeal(false);
        if (!_floraHealActive)
        {
            StopRelicNewLoop("法兰治疗未能启动");
            return;
        }

        RelicNewEnter(RelicNewPhaseHeal, "第" + _relicNewRound + "轮 法兰治疗");
    }

    private static void TickRelicNewHeal(long now)
    {
        if (_floraHealActive)
        {
            _relicNewNote = "法兰治疗 " + (_floraHealNote ?? "");
            return;
        }

        if (!_floraHealLastOk)
        {
            StopRelicNewLoop("法兰治疗失败");
            return;
        }

        if (_relicNewLastActionMs == 0)
        {
            _relicNewPhaseAtMs = now;
        }

        if (!_relicNewMpDone)
        {
            var uid = GetMainPlayerUidSafe();
            var mp = string.IsNullOrEmpty(uid) ? -1 : ReadMpPond(uid);
            if (mp < 0)
            {
                if (_relicNewLastActionMs == 0)
                {
                    _relicNewLastActionMs = now;
                }

                if (now - _relicNewPhaseAtMs >= 3000)
                {
                    StopRelicNewLoop("读不到魔池");
                }
                else
                {
                    _relicNewNote = "等魔池读数";
                }

                return;
            }

            WriteLog("relicnew mp after heal " + mp);
            if (mp < RelicNewMpLow)
            {
                _relicNewMpStep = 1;
                _relicNewMpWaitMs = now;
                _relicNewMpWhTabDone = false;
                _relicNewMpWhOpenMs = 0;
                RelicNewEnter(RelicNewPhaseMp, "魔池" + mp + "，吃锅子");
                Tip("魔物遗迹新：魔池" + mp + "，准备吃锅子");
                return;
            }

            _relicNewMpDone = true;
        }

        if (_relicNewLastActionMs != 0 && now - _relicNewLastActionMs < RelicNewNavRetryMs)
        {
            _relicNewNote = "准备回登入点";
            return;
        }

        if (TrySendRelicNewLoginGate())
        {
            RelicNewEnter(RelicNewPhaseWaitLogin, "已回登入点");
            return;
        }

        _relicNewLastActionMs = now;
        if (now - _relicNewPhaseAtMs >= RelicNewMapWaitMs)
        {
            StopRelicNewLoop("回登入点失败");
            return;
        }

        _relicNewNote = "回登入点未发出";
    }

    private static string RelicNewMpOwnerName()
    {
        if (_halloweenActive)
        {
            return "万圣活动";
        }

        if (_thanksActive)
        {
            return "感恩循环";
        }

        return _chongyangActive ? "重阳活动" : "魔物遗迹新";
    }

    private static void FailRelicNewMp(string reason)
    {
        try
        {
            TryDismissItemBankAfterStore(GetMainPlayerUidSafe());
            TryDismissHpMpAddPanel();
        }
        catch
        {
            // ignore
        }

        WriteLog("relicnew mp fail " + reason);
        if (_halloweenActive)
        {
            StopHalloween("补魔失败：" + reason);
            return;
        }

        if (_thanksActive)
        {
            StopThanks("补魔失败：" + reason);
            return;
        }

        if (_chongyangActive)
        {
            StopChongyang("补魔失败：" + reason);
            return;
        }

        StopRelicNewLoop("补魔失败：" + reason);
    }

    /// <summary>治疗之后补魔。与护航战斗吃锅子相同：先 15210，不够再 15211。</summary>
    private static void TickRelicNewMp(long now)
    {
        var uid = GetMainPlayerUidSafe();
        if (string.IsNullOrEmpty(uid))
        {
            if (now - _relicNewPhaseAtMs > 2000)
            {
                FailRelicNewMp("没有角色");
            }

            return;
        }

        if (IsInBattleNow())
        {
            _relicNewNote = "战斗中，等出战再补魔";
            return;
        }

        var itemId = _relicNewMpPickId > 0 ? _relicNewMpPickId : EscortBattleMpRiceId;
        var name = EscortBattleItemNameFor(itemId);
        if (_relicNewMpStep == 1)
        {
            if (now - _relicNewMpWaitMs < 400)
            {
                return;
            }

            if (_relicNewMpPickId <= 0)
            {
                var riceBag = CountBagItemById(uid, EscortBattleMpRiceId);
                if (riceBag >= RelicNewMpUseNum)
                {
                    _relicNewMpPickId = EscortBattleMpRiceId;
                    WriteLog("relicnew mp use 15210 bag=" + riceBag);
                }
            }

            itemId = _relicNewMpPickId > 0 ? _relicNewMpPickId : EscortBattleMpRiceId;
            name = EscortBattleItemNameFor(itemId);
            var bag = CountBagItemById(uid, itemId);
            if (bag >= RelicNewMpUseNum)
            {
                _relicNewMpStep = 5;
                _relicNewMpWaitMs = now;
                _relicNewNote = "背包已有" + bag + "，准备使用" + name;
                return;
            }

            if (!MpRefillCanSend(now, _relicNewMpLastSendMs))
            {
                _relicNewNote = "等0.3秒再开超银";
                return;
            }

            ClearAccountBankItemCache();
            TryOpenAccountItemWarehouseUi(uid, false);
            _relicNewMpLastSendMs = now;
            _relicNewMpStep = 2;
            _relicNewMpWaitMs = now;
            _relicNewNote = "背包" + bag + "＜" + RelicNewMpUseNum + "，开超银取" + name;
            return;
        }

        if (_relicNewMpStep == 2)
        {
            var waited = now - _relicNewMpWaitMs;
            if (waited > 8000)
            {
                FailRelicNewMp("超银回包超时");
                return;
            }

            if (waited > 400)
            {
                var child = FindExistingUiByType("ChildWareHousePanel", "FindChildPanelByType");
                if (child == null)
                {
                    if (now - _relicNewMpWhOpenMs >= 1000 && MpRefillCanSend(now, _relicNewMpLastSendMs))
                    {
                        _relicNewMpWhOpenMs = now;
                        _relicNewMpLastSendMs = now;
                        TryOpenAccountItemWarehouseUi(uid, false);
                    }
                }
                else if (!_relicNewMpWhTabDone)
                {
                    if (!MpRefillCanSend(now, _relicNewMpLastSendMs))
                    {
                        _relicNewNote = "等0.3秒再切账号仓";
                        return;
                    }

                    if (TrySwitchChildWareHouseToAccountTab(uid))
                    {
                        _relicNewMpWhTabDone = true;
                        _relicNewMpLastSendMs = now;
                        return;
                    }
                }
            }

            IList update;
            if (!TryGetAccountBankUpdateItems(out update) || update.Count == 0)
            {
                _relicNewNote = "等超银回包… " + (waited / 1000) + "s";
                return;
            }

            if (_relicNewMpPickId <= 0)
            {
                int potIndex;
                int potPile;
                int riceIndex;
                int ricePile;
                FindEscortBankPile(update, EscortBattleMpPotId, out potIndex, out potPile);
                FindEscortBankPile(update, EscortBattleMpRiceId, out riceIndex, out ricePile);
                var potBag = CountBagItemById(uid, EscortBattleMpPotId);
                var riceBag = CountBagItemById(uid, EscortBattleMpRiceId);
                var potNeed = RelicNewMpUseNum - potBag;
                var riceNeed = RelicNewMpUseNum - riceBag;
                if (riceNeed < 1 || (riceIndex >= 0 && ricePile >= riceNeed))
                {
                    _relicNewMpPickId = EscortBattleMpRiceId;
                    WriteLog("relicnew mp use 15210 bag=" + riceBag + " bank=" + ricePile);
                }
                else if (potNeed < 1 || (potIndex >= 0 && potPile >= potNeed))
                {
                    _relicNewMpPickId = EscortBattleMpPotId;
                    WriteLog("relicnew mp 15210 short bag=" + riceBag + " bank=" + ricePile
                             + ", use 15211 bag=" + potBag + " bank=" + potPile);
                }
                else
                {
                    FailRelicNewMp("超银饭团(" + EscortBattleMpRiceId + ")不足，仓" + ricePile
                                + " 包" + riceBag + "；锅子(" + EscortBattleMpPotId + ")仓"
                                + potPile + " 包" + potBag + " 需" + RelicNewMpUseNum);
                    return;
                }
            }

            itemId = _relicNewMpPickId;
            name = EscortBattleItemNameFor(itemId);
            var bankIndex = -1;
            var pile = 0;
            FindEscortBankPile(update, itemId, out bankIndex, out pile);

            var bagNow = CountBagItemById(uid, itemId);
            var need = RelicNewMpUseNum - bagNow;
            if (!MpRefillCanSend(now, _relicNewMpLastSendMs))
            {
                _relicNewNote = "等0.3秒再取或关仓";
                return;
            }

            if (need < 1)
            {
                TryDismissItemBankAfterStore(uid);
                _relicNewMpLastSendMs = now;
                _relicNewMpStep = 5;
                _relicNewMpWaitMs = now;
                return;
            }

            if (bankIndex < 0 || pile < need)
            {
                FailRelicNewMp("超银" + name + "(" + itemId + ")不足，仓" + pile + " 包" + bagNow + " 需" + RelicNewMpUseNum);
                return;
            }

            if (!_relicNewMpWhTabDone)
            {
                _relicNewNote = "等切到账号仓";
                return;
            }

            if (!TrySendAccountBankTakeNum(uid, bankIndex, need))
            {
                FailRelicNewMp("超银取道具发包失败");
                return;
            }

            _relicNewMpLastSendMs = now;

            _relicNewMpStep = 3;
            _relicNewMpWaitMs = now;
            _relicNewNote = "已请求从超银取" + need + "，等入包";
            Tip("魔物遗迹新：从超银取" + name + "×" + need);
            return;
        }

        if (_relicNewMpStep == 3)
        {
            var bagNow = CountBagItemById(uid, itemId);
            if (bagNow >= RelicNewMpUseNum)
            {
                if (!MpRefillCanSend(now, _relicNewMpLastSendMs))
                {
                    _relicNewNote = "等0.3秒再关仓";
                    return;
                }

                TryDismissItemBankAfterStore(uid);
                _relicNewMpLastSendMs = now;
                _relicNewMpStep = 5;
                _relicNewMpWaitMs = now;
                _relicNewNote = "入包成功 " + bagNow + "，准备使用" + name;
                return;
            }

            if (now - _relicNewMpWaitMs > 8000)
            {
                FailRelicNewMp("超银取出后背包仍不足，现" + bagNow);
                return;
            }

            _relicNewNote = "等取出入包… 现" + bagNow + "/" + RelicNewMpUseNum;
            return;
        }

        if (_relicNewMpStep == 5)
        {
            if (now - _relicNewMpWaitMs < MpRefillSendGapMs || !MpRefillCanSend(now, _relicNewMpLastSendMs))
            {
                return;
            }

            var bagNow = CountBagItemById(uid, itemId);
            if (bagNow < RelicNewMpUseNum)
            {
                FailRelicNewMp("使用前背包不足 " + bagNow + "/" + RelicNewMpUseNum);
                return;
            }

            if (!TrySendUsePoolItem(uid, "使用魔池道具", itemId, RelicNewMpUseNum))
            {
                FailRelicNewMp("使用魔池道具发包失败");
                return;
            }

            _relicNewMpStep = 6;
            _relicNewMpWaitMs = now;
            _relicNewMpLastSendMs = now;
            _hpMpPanelCloseAtMs = 0;
            _relicNewNote = "已使用 " + name + "×" + RelicNewMpUseNum;
            Tip(RelicNewMpOwnerName() + "：补魔 " + name + "×" + RelicNewMpUseNum);
            return;
        }

        if (_relicNewMpStep == 6)
        {
            if (now - _relicNewMpWaitMs < 800)
            {
                return;
            }

            if (_hpMpPanelCloseAtMs == 0)
            {
                TryDismissHpMpAddPanel();
                _hpMpPanelCloseAtMs = now;
                _relicNewNote = "补完，关储备";
                if (_halloweenActive)
                {
                    _halloweenNote = "补完，关储备";
                }

                if (_chongyangActive)
                {
                    _chongyangNote = "补完，关储备";
                }

                return;
            }

            if (now - _hpMpPanelCloseAtMs < 800)
            {
                return;
            }

            TryDismissItemBankAfterStore(uid);
            TryDismissHpMpAddPanel();
            var mp = ReadMpPond(uid);
            WriteLog("relicnew mp ok pond=" + mp);
            Tip(RelicNewMpOwnerName() + "：补魔成功");
            _relicNewMpDone = true;
            _relicNewMpStep = 0;
            _relicNewMpPickId = 0;
            if (_halloweenActive)
            {
                _halloweenPhase = HalloweenPhasePet;
                _halloweenPetChecked = false;
                _halloweenNote = "补魔完成，检查宠物";
                _halloweenWaitMs = 0;
                return;
            }

            if (_thanksActive)
            {
                _thanksPhase = ThanksPhasePet;
                _thanksPetChecked = false;
                _thanksNote = "补魔完成，检查宠物";
                _thanksWaitMs = 0;
                return;
            }

            if (_chongyangActive)
            {
                _chongyangPhase = ChongyangPhasePet;
                _chongyangPetChecked = false;
                _chongyangNote = "补魔完成，检查宠物";
                _chongyangWaitMs = 0;
                return;
            }

            RelicNewEnter(RelicNewPhaseHeal, "补魔完成，回登入点");
        }
    }

    private static bool TrySendRelicNewLoginGate()
    {
        try
        {
            if (!IsLocalCaptain() || IsInBattleNow())
            {
                return false;
            }

            var login = GetManagerInstance("LoginManager");
            var send = login?.GetType().GetMethod(
                "SendLoginGate",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                Type.EmptyTypes,
                null);
            if (send == null)
            {
                WriteLog("relicnew SendLoginGate missing");
                return false;
            }

            StopTaskNavigation(false);
            send.Invoke(login, null);
            WriteLog("relicnew SendLoginGate ok");
            Tip("魔物遗迹新：回登入点");
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("relicnew SendLoginGate EX " + RootMessage(ex));
            return false;
        }
    }

    private static void TickRelicNewWaitLogin(long now)
    {
        var waited = now - _relicNewPhaseAtMs;
        int floor;
        string floorName;
        int mapRes;
        TryGetCurrentMapInfo(out floor, out floorName, out mapRes);
        if (!_relicNewLoginLineSent)
        {
            if (waited < RelicNewSettleMs)
            {
                _relicNewNote = "回登入点后等 1 秒 现" + floor;
                return;
            }

            TryRelicNewSwitchToSecondLine();
            _relicNewLoginLineSent = true;
            _relicNewLastActionMs = now;
            _relicNewNote = "切到二线";
            return;
        }

        if (now - _relicNewLastActionMs < RelicNewSettleMs)
        {
            _relicNewNote = "切二线后等 1 秒 现" + floor;
            return;
        }

        if (floor == RelicNewLoginFloor)
        {
            RelicNewEnter(RelicNewPhaseWalkGate, "已到" + RelicNewLoginFloor);
            return;
        }

        if (waited >= RelicNewMapWaitMs)
        {
            StopRelicNewLoop("回登入点后不是" + RelicNewLoginFloor + "（现" + floor + " " + floorName + "）");
            return;
        }

        _relicNewNote = "等地图" + RelicNewLoginFloor + " 现" + floor + " " + floorName;
    }

    private static void TickRelicNewWaitWarp(long now)
    {
        var waited = now - _relicNewPhaseAtMs;
        int floor;
        string floorName;
        int mapRes;
        TryGetCurrentMapInfo(out floor, out floorName, out mapRes);
        if (waited < RelicNewSettleMs)
        {
            _relicNewNote = "门口等 1 秒 现" + floor;
            return;
        }

        if (floor == RelicNewDoorFloor)
        {
            RelicNewEnter(RelicNewPhaseWalkDoor, "已到" + RelicNewDoorFloor);
            return;
        }

        if (waited >= RelicNewMapWaitMs)
        {
            StopRelicNewLoop("门口没有切到" + RelicNewDoorFloor + "（现" + floor + " " + floorName + "）");
            return;
        }

        _relicNewNote = "等切图" + RelicNewDoorFloor + " 现" + floor;
    }

    private static void TickRelicNewPointWalk(long now, int floor, int x, int y, int nextPhase, string note)
    {
        int cur;
        string floorName;
        int mapRes;
        TryGetCurrentMapInfo(out cur, out floorName, out mapRes);
        if (floor == RelicNewLoginFloor && cur == RelicNewDoorFloor)
        {
            RelicNewEnter(RelicNewPhaseWaitWarp, "已切到" + cur);
            return;
        }

        int px;
        int py;
        if (!TryGetPlayerXY(out px, out py))
        {
            _relicNewNote = "读不到坐标";
            return;
        }

        if (cur == floor && px == x && py == y)
        {
            try
            {
                StopTaskNavigation(false);
            }
            catch
            {
                // ignore
            }

            RelicNewEnter(nextPhase, note + " " + px + "," + py);
            return;
        }

        if (now - _relicNewPhaseAtMs >= RelicNewWalkWaitMs)
        {
            StopRelicNewLoop("没走到 " + x + "," + y + "（现" + cur + " " + px + "," + py + "）");
            return;
        }

        if (cur != floor)
        {
            _relicNewNote = "等地图" + floor + " 现" + cur + " " + floorName;
            return;
        }

        if (_relicNewLastActionMs == 0 || now - _relicNewLastActionMs >= RelicNewNavRetryMs)
        {
            string how;
            if (TryNavigateTo(floor, x, y, out how))
            {
                _relicNewNote = "走向 " + x + "," + y + " " + how + " 现" + px + "," + py;
            }
            else
            {
                _relicNewNote = "寻路失败 " + how + " 现" + px + "," + py;
            }

            _relicNewLastActionMs = now;
        }
    }

    private static void TickRelicNewFetch(long now)
    {
        var uid = GetCaptainUid();
        int dung;
        int remain;
        object info;
        _relicNewInfoWasReady = TryReadCrystalChallengeInfo(out info, out dung, out remain) && dung == RelicNewDungeonId;
        if (TryOpenRelicNewChallengeTab(uid))
        {
            RelicNewEnter(RelicNewPhaseWaitInfo, "已切魔物遗迹新，等 1.5 秒");
            return;
        }

        if (_relicNewPhaseAtMs > 0 && now - _relicNewPhaseAtMs >= 5000)
        {
            StopRelicNewLoop("打开挑战失败");
            return;
        }

        _relicNewNote = "正在打开挑战";
    }

    private static void TickRelicNewWaitInfo(long now)
    {
        object info;
        int dung;
        int remain;
        var ready = TryReadCrystalChallengeInfo(out info, out dung, out remain) && dung == RelicNewDungeonId;
        var waited = now - _relicNewPhaseAtMs;
        if (ready && waited >= 1500)
        {
            var uid = GetCaptainUid();
            if (!TrySendRelicNewChallenge(uid))
            {
                StopRelicNewLoop("挑战发包失败");
                return;
            }

            RelicNewEnter(RelicNewPhaseWaitBattle1, "已发全队" + RelicPayName() + "：" + RelicStageLabel());
            return;
        }

        if (waited >= RelicNewInfoWaitMs)
        {
            StopRelicNewLoop("没等到魔物遗迹新数据");
            return;
        }

        _relicNewNote = ready ? "数据已到，稍等" : "等魔物遗迹新回包 " + (waited / 1000) + "s";
    }

    private static void TickRelicNewWaitBattle(long now)
    {
        if (now - _relicNewPhaseAtMs >= RelicNewBattleWaitMs)
        {
            StopRelicNewLoop("超时未进入战斗");
            return;
        }

        _relicNewNote = "等进战 " + ((now - _relicNewPhaseAtMs) / 1000) + "s";
    }

    private static void TickRelicNewWaitMap(long now, int expectFloor, int nextPhase, string note)
    {
        int floor;
        string floorName;
        int mapRes;
        TryGetCurrentMapInfo(out floor, out floorName, out mapRes);
        if (floor == expectFloor)
        {
            try
            {
                StopTaskNavigation(false);
            }
            catch
            {
                // ignore
            }

            RelicNewEnter(nextPhase, note + " " + floorName);
            return;
        }

        if (now - _relicNewPhaseAtMs >= RelicNewMapWaitMs)
        {
            StopRelicNewLoop("未到达地图" + expectFloor + "（现" + floor + " " + floorName + "）");
            return;
        }

        _relicNewNote = "等地图" + expectFloor + " 现" + floor + " " + floorName;
    }

    /// <summary>线路列表按 LineId 排序后第 2 条是「二线」。失败、已在该线、名单不够都不打断脚本。</summary>
    private static void TryRelicNewSwitchToSecondLine()
    {
        try
        {
            var role = GetManagerInstance("RoleManager");
            var info = role == null ? null : (GetProp(role, "OnLineInfo") ?? GetMember(role, "OnLineInfo"));
            if (info == null)
            {
                return;
            }

            var cur = Convert.ToInt32(GetProp(info, "LineId") ?? GetMember(info, "LineId") ?? -1);
            var linesObj = GetProp(info, "LineInfos") ?? GetMember(info, "LineInfos");
            var list = linesObj as System.Collections.IList;
            if (list == null || list.Count < 2)
            {
                return;
            }

            var line = list[1];
            if (line == null)
            {
                return;
            }

            var id = Convert.ToInt32(GetProp(line, "LineId") ?? GetMember(line, "LineId") ?? -1);
            if (id <= 0 || id == cur)
            {
                return;
            }

            var uid = Convert.ToString(GetStaticMember("PlayerDataHolder", "MainPlayerUid") ?? "");
            if (string.IsNullOrEmpty(uid))
            {
                uid = GetCaptainUid();
            }

            if (string.IsNullOrEmpty(uid))
            {
                return;
            }

            var send = role.GetType().GetMethod(
                "SendSwitchServer",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(int) },
                null);
            if (send == null)
            {
                return;
            }

            send.Invoke(role, new object[] { uid, id });
            WriteLog("relicnew line2 id=" + id + " from=" + cur);
            Tip("魔物遗迹新：切到二线");
        }
        catch (Exception ex)
        {
            WriteLog("relicnew line2 skip " + RootMessage(ex));
        }
    }

    /// <summary>线路按 LineId 排序后第 5 条。已在该线返回 true。失败、名单不够返回 false，不打断脚本。</summary>
    private static bool TryRelicNewSwitchToFifthLine()
    {
        bool sent;
        return TryRelicNewSwitchToFifthLine(out sent);
    }

    /// <summary>sent 为真表示这次发出了换线。已经在 5 线上时 sent 为假。</summary>
    private static bool TryRelicNewSwitchToFifthLine(out bool sent)
    {
        return TrySwitchFifthLine("魔物遗迹新：换到5线", "relicnew line5", out sent);
    }

    private static bool IsRelicNewOnFifthLine()
    {
        int target;
        int current;
        return TryRelicNewFifthLineId(out target, out current) && target == current;
    }

    private static bool TryRelicNewFifthLineId(out int target, out int current)
    {
        target = -1;
        current = -1;
        try
        {
            var role = GetManagerInstance("RoleManager");
            var info = role == null ? null : (GetProp(role, "OnLineInfo") ?? GetMember(role, "OnLineInfo"));
            if (info == null)
            {
                return false;
            }

            current = Convert.ToInt32(GetProp(info, "LineId") ?? GetMember(info, "LineId") ?? -1);
            var linesObj = GetProp(info, "LineInfos") ?? GetMember(info, "LineInfos");
            var list = linesObj as System.Collections.IList;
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
            if (ids.Count < RelicNewAfterBossLineNo)
            {
                return false;
            }

            target = ids[RelicNewAfterBossLineNo - 1];
            return target > 0;
        }
        catch (Exception ex)
        {
            WriteLog("relicnew line5 read EX " + RootMessage(ex));
            return false;
        }
    }

    private static void TickRelicNewWalk(long now, int floor, int nextPhase, string note)
    {
        int px;
        int py;
        if (!TryGetPlayerXY(out px, out py))
        {
            _relicNewNote = "读不到坐标";
            return;
        }

        if (_relicNewRouteStartX < 0)
        {
            _relicNewRouteStartX = px;
            _relicNewRouteStartY = py;
        }

        if (_relicNewStandX < 0)
        {
            string why;
            if (!RefreshRelicNewCandidates(px, py, out why))
            {
                if (now - _relicNewPhaseAtMs >= RelicNewCandGiveUpMs)
                {
                    PauseRelicNewNav(why + "（现" + px + "," + py + "）");
                    return;
                }

                _relicNewNote = why + " 现" + px + "," + py;
                return;
            }

            ApplyRelicNewCandidate(0, px, py);
        }

        if (px == _relicNewStandX && py == _relicNewStandY)
        {
            try
            {
                StopTaskNavigation(false);
            }
            catch
            {
                // ignore
            }

            var lockRoute = nextPhase == RelicNewPhaseTalk2 || nextPhase == RelicNewPhaseTalk3;
            var liveName = "";
            if (lockRoute && !TryConfirmRelicNewNpcAt(_relicNewNpcX, _relicNewNpcY, out liveName))
            {
                AdvanceRelicNewCandidate(px, py, "到位但没有NPC", false);
                return;
            }

            if (lockRoute)
            {
                if (!string.IsNullOrEmpty(liveName))
                {
                    note = note + " " + liveName;
                }

                RememberRelicNewRoute(_relicNewRouteStartX, _relicNewRouteStartY, _relicNewNpcX, _relicNewNpcY);
                BeginRelicNewClaim(nextPhase, note);
                return;
            }

            RelicNewEnter(nextPhase, note);
            return;
        }

        if (now - _relicNewPhaseAtMs >= RelicNewWalkWaitMs)
        {
            PauseRelicNewNav("记录点都走不到（现" + px + "," + py + "）");
            return;
        }

        if (now < _relicNewCandPauseUntilMs)
        {
            _relicNewNote = "这批 NPC 暂时走不到，稍后再试 现" + px + "," + py;
            return;
        }

        var moved = px != _relicNewCandSeenX || py != _relicNewCandSeenY;
        if (moved)
        {
            _relicNewCandSeenX = px;
            _relicNewCandSeenY = py;
            _relicNewCandSinceMs = now;
        }
        else if (_relicNewCandSinceMs > 0 && now - _relicNewCandSinceMs >= RelicNewCandGiveUpMs)
        {
            AdvanceRelicNewCandidate(px, py, "没走近", false);
            return;
        }

        var retryNav = _relicNewLastActionMs == 0 || now - _relicNewLastActionMs >= RelicNewNavRetryMs;

        if (retryNav)
        {
            string how;
            var npcName = _relicNewCandAt >= 0 && _relicNewCandAt < _relicNewCandName.Count
                ? _relicNewCandName[_relicNewCandAt]
                : "";
            if (TryNavigateTo(floor, _relicNewStandX, _relicNewStandY, out how))
            {
                _relicNewNote = "走向 " + npcName + " 南边 " + _relicNewStandX + "," + _relicNewStandY
                    + " " + how + " 现" + px + "," + py;
            }
            else
            {
                _relicNewLastActionMs = now;
                AdvanceRelicNewCandidate(px, py, "寻路失败 " + how, true);
                return;
            }

            _relicNewLastActionMs = now;
        }
    }

    /// <summary>出口先到 592,9，再往北走到 592,8。走过 NPC 就回到 592,9，最多 3 次。</summary>
    private static void TickRelicNewExitApproach(long now)
    {
        int px;
        int py;
        if (!TryGetPlayerXY(out px, out py))
        {
            _relicNewNote = "读不到坐标";
            return;
        }

        if (py < RelicNewExitStandY)
        {
            var stillNorth = py < _relicNewCandSeenY;
            if (!_relicNewExitReturning || stillNorth)
            {
                try
                {
                    StopTaskNavigation(false);
                }
                catch
                {
                    // ignore
                }
            }

            if (!_relicNewExitReturning)
            {
                _relicNewExitReturning = true;
                _relicNewExitApproachTries++;
                WriteLog("relicnew exit overshoot " + px + "," + py
                         + " try=" + _relicNewExitApproachTries + "/" + RelicNewExitApproachMax);
                if (_relicNewExitApproachTries >= RelicNewExitApproachMax)
                {
                    StopRelicNewLoop("没点到出口 NPC " + RelicNewExitNpcX + "," + RelicNewExitNpcY);
                    return;
                }

                Tip("魔物遗迹新：出口朝向重试 " + _relicNewExitApproachTries + "/3");
                _relicNewLastActionMs = 0;
            }
            else if (stillNorth)
            {
                _relicNewLastActionMs = 0;
            }

            _relicNewExitApproachStep = 0;
        }

        var ty = _relicNewExitApproachStep == 0 ? RelicNewExitViaY : RelicNewExitStandY;
        if (px == RelicNewExitStandX && py == ty)
        {
            try
            {
                StopTaskNavigation(false);
            }
            catch
            {
                // ignore
            }

            if (_relicNewExitApproachStep == 0)
            {
                _relicNewExitReturning = false;
                _relicNewExitApproachStep = 1;
                _relicNewLastActionMs = 0;
                _relicNewCandSeenX = px;
                _relicNewCandSeenY = py;
                _relicNewCandSinceMs = now;
                _relicNewNote = "已到 592,9，再往北走到 592,8";
                return;
            }

            BeginRelicNewClaim(RelicNewPhaseTalkExit, "出口已到站");
            return;
        }

        if (_relicNewExitApproachStep == 0
            && py < RelicNewExitViaY
            && py >= RelicNewExitStandY
            && _relicNewLastActionMs != 0
            && now - _relicNewLastActionMs >= 400
            && px == _relicNewCandSeenX
            && py == _relicNewCandSeenY)
        {
            _relicNewLastActionMs = 0;
            _relicNewNote = "先回 592,9 现" + px + "," + py;
        }

        if (now - _relicNewPhaseAtMs >= RelicNewWalkWaitMs)
        {
            RetryRelicNewExitApproach("没走到出口站位");
            return;
        }

        var moved = px != _relicNewCandSeenX || py != _relicNewCandSeenY;
        if (moved)
        {
            _relicNewCandSeenX = px;
            _relicNewCandSeenY = py;
            _relicNewCandSinceMs = now;
        }

        var needNav = _relicNewLastActionMs == 0 || (!moved && now - _relicNewLastActionMs >= RelicNewNavRetryMs);
        if (!needNav)
        {
            return;
        }

        string how;
        if (TryNavigateTo(RelicNewMap3, RelicNewExitStandX, ty, out how))
        {
            _relicNewNote = (ty == RelicNewExitViaY ? "走向 592,9 " : "走向 592,8 ")
                         + how + " 现" + px + "," + py
                         + " 第" + (_relicNewExitApproachTries + 1) + "/3";
        }
        else
        {
            _relicNewNote = "出口寻路失败 " + how + " 现" + px + "," + py;
        }

        _relicNewLastActionMs = now;
    }

    private static void RetryRelicNewExitApproach(string reason)
    {
        _relicNewExitApproachTries++;
        WriteLog("relicnew exit retry " + _relicNewExitApproachTries + "/" + RelicNewExitApproachMax + " " + reason);
        if (_relicNewExitApproachTries >= RelicNewExitApproachMax)
        {
            StopRelicNewLoop("没点到出口 NPC " + RelicNewExitNpcX + "," + RelicNewExitNpcY);
            return;
        }

        _relicNewExitApproachStep = 0;
        _relicNewExitReturning = false;
        _relicNewTalkAttempts = 0;
        Tip("魔物遗迹新：出口朝向重试 " + _relicNewExitApproachTries + "/3");
        RelicNewEnter(RelicNewPhaseWalkExit, "回 592,9 再朝北走 " + _relicNewExitApproachTries + "/3");
    }

    private static void ApplyRelicNewCandidate(int index, int px, int py)
    {
        if (index < 0 || index >= _relicNewCandX.Count)
        {
            _relicNewStandX = -1;
            return;
        }

        _relicNewCandAt = index;
        _relicNewNpcX = _relicNewCandX[index];
        _relicNewNpcY = _relicNewCandY[index];
        _relicNewStandX = _relicNewNpcX;
        _relicNewStandY = _relicNewNpcY + 1;
        _relicNewCandSeenX = px;
        _relicNewCandSeenY = py;
        _relicNewCandSinceMs = NowMs();
        _relicNewLastActionMs = 0;
        WriteLog("relicnew try npc " + _relicNewCandName[index] + " @" + _relicNewNpcX + "," + _relicNewNpcY
            + " stand=" + _relicNewStandX + "," + _relicNewStandY
            + " (" + (index + 1) + "/" + _relicNewCandX.Count + ")");
    }

    private static void AdvanceRelicNewCandidate(int px, int py, string reason, bool fromNavFail)
    {
        var next = _relicNewCandAt + 1;
        if (next >= _relicNewCandX.Count)
        {
            PauseRelicNewNav("记录点都走不到：" + reason);
            return;
        }

        WriteLog("relicnew npc skip " + reason + (fromNavFail ? " 寻路" : ""));
        ApplyRelicNewCandidate(next, px, py);
    }

    private static void PauseRelicNewNav(string reason)
    {
        if (_relicNewNavPaused)
        {
            return;
        }

        _relicNewNavPaused = true;
        _relicNewNote = reason ?? "已暂停";
        try
        {
            StopTaskNavigation(false);
        }
        catch
        {
            // ignore
        }

        WriteLog("relicnew pause " + _relicNewNote);
        Tip("魔物遗迹新已暂停：" + _relicNewNote + "。手动走到 NPC 南边后点继续");
        TryRebuildEscortTab();
    }

    private static void ResumeRelicNewNav()
    {
        _relicNewNavPaused = false;
        _relicNewPhaseAtMs = NowMs();
        _relicNewLastActionMs = 0;
        if (_relicNewPhase == RelicNewPhaseClaim)
        {
            if (_relicNewClaimSub == RelicNewClaimSubWaitSwitch)
            {
                _relicNewClaimSub = RelicNewClaimSubSwitch;
            }
            else if (_relicNewClaimSub == RelicNewClaimSubWaitOpen)
            {
                _relicNewClaimSub = RelicNewClaimSubOpen;
            }
            else if (_relicNewClaimSub == RelicNewClaimSubWaitKick)
            {
                _relicNewClaimSub = RelicNewClaimSubKick;
            }
            else if (_relicNewClaimSub == RelicNewClaimSubWaitDisband)
            {
                _relicNewClaimSub = RelicNewClaimSubDisband;
            }

            if (_relicNewClaimSub == RelicNewClaimSubWaitArrive
                || _relicNewClaimSub == RelicNewClaimSubWaitSwitchGap
                || _relicNewClaimSub == RelicNewClaimSubWaitKickGap
                || _relicNewClaimSub == RelicNewClaimSubWaitHalf
                || _relicNewClaimSub == RelicNewClaimSubWaitOverlap
                || _relicNewClaimSub == RelicNewClaimSubArriveOverlapWait)
            {
                _relicNewClaimDeadline = NowMs();
            }
        }

        if (_relicNewPhase == RelicNewPhaseClaim
            || _relicNewPhase == RelicNewPhaseTalk2
            || _relicNewPhase == RelicNewPhaseTalk3
            || _relicNewPhase == RelicNewPhaseTalkExit)
        {
            _relicNewLookNudge = 0;
            _relicNewLookNudgeUntil = 0;
            _relicNewLookNudgeTries = 0;
            _relicNewTalkAttempts = 0;
            _relicNewNote = "继续点 NPC";
            Tip("魔物遗迹新：继续点 NPC");
            WriteLog("relicnew resume look phase=" + _relicNewPhase);
            TryRebuildEscortTab();
            return;
        }

        if (_relicNewPhase != RelicNewPhaseWalk2 && _relicNewPhase != RelicNewPhaseWalk3)
        {
            _relicNewNote = "继续";
            Tip("魔物遗迹新：继续");
            WriteLog("relicnew resume phase=" + _relicNewPhase);
            TryRebuildEscortTab();
            return;
        }
        int px;
        int py;
        int npcX;
        int npcY;
        string name;
        if (TryGetPlayerXY(out px, out py)
            && TryConfirmRelicNewNpcAt(px, py - 1, out name))
        {
            npcX = px;
            npcY = py - 1;
            _relicNewNpcX = npcX;
            _relicNewNpcY = npcY;
            _relicNewStandX = npcX;
            _relicNewStandY = npcY + 1;
            var sx = _relicNewRouteStartX >= 0 ? _relicNewRouteStartX : px;
            var sy = _relicNewRouteStartY >= 0 ? _relicNewRouteStartY : py;
            RememberRelicNewRoute(sx, sy, npcX, npcY);
            var talk = _relicNewPhase == RelicNewPhaseWalk3 ? RelicNewPhaseTalk3 : RelicNewPhaseTalk2;
            RelicNewEnter(talk, "手动到达 " + name);
            Tip("魔物遗迹新：已记下这条路并继续");
            TryRebuildEscortTab();
            return;
        }

        _relicNewStandX = -1;
        _relicNewCandX.Clear();
        _relicNewCandY.Clear();
        _relicNewCandName.Clear();
        _relicNewCandAt = 0;
        Tip("魔物遗迹新：继续尝试记录点");
        WriteLog("relicnew resume retry");
        TryRebuildEscortTab();
    }

    private static string RelicNewRoutePath()
    {
        EnsureLogPath();
        var dir = Path.GetDirectoryName(GetLogPath());
        if (string.IsNullOrEmpty(dir))
        {
            dir = Environment.CurrentDirectory ?? Path.GetTempPath();
        }

        return Path.Combine(dir, RelicNewRouteFileName);
    }

    private static void EnsureRelicNewRoutesLoaded()
    {
        if (_relicNewRouteLoaded)
        {
            return;
        }

        _relicNewRouteLoaded = true;
        try
        {
            var path = RelicNewRoutePath();
            if (!File.Exists(path))
            {
                return;
            }

            var lines = File.ReadAllLines(path, Encoding.UTF8);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = (lines[i] ?? "").Trim();
                if (line.Length == 0 || line.StartsWith("#"))
                {
                    continue;
                }

                var parts = line.Split('\t');
                if (parts.Length < 4)
                {
                    continue;
                }

                int sx;
                int sy;
                int ex;
                int ey;
                if (!int.TryParse(parts[0], out sx) || !int.TryParse(parts[1], out sy)
                    || !int.TryParse(parts[2], out ex) || !int.TryParse(parts[3], out ey))
                {
                    continue;
                }

                _relicNewRouteSx.Add(sx);
                _relicNewRouteSy.Add(sy);
                _relicNewRouteEx.Add(ex);
                _relicNewRouteEy.Add(ey);
            }
        }
        catch (Exception ex)
        {
            WriteLog("relicnew route load EX: " + RootMessage(ex));
        }
    }

    private static bool TryFindLearnedRelicNewEnd(int sx, int sy, out int ex, out int ey)
    {
        ex = -1;
        ey = -1;
        EnsureRelicNewRoutesLoaded();
        var best = int.MaxValue;
        for (var i = 0; i < _relicNewRouteSx.Count; i++)
        {
            var dist = Math.Abs(_relicNewRouteSx[i] - sx) + Math.Abs(_relicNewRouteSy[i] - sy);
            if (dist <= RelicNewRouteMatch && dist < best)
            {
                best = dist;
                ex = _relicNewRouteEx[i];
                ey = _relicNewRouteEy[i];
            }
        }

        return ex >= 0;
    }

    private static void RememberRelicNewRoute(int sx, int sy, int ex, int ey)
    {
        if (sx < 0 || sy < 0 || ex < 0 || ey < 0)
        {
            return;
        }

        EnsureRelicNewRoutesLoaded();
        for (var i = 0; i < _relicNewRouteSx.Count; i++)
        {
            var dist = Math.Abs(_relicNewRouteSx[i] - sx) + Math.Abs(_relicNewRouteSy[i] - sy);
            if (dist > 6)
            {
                continue;
            }

            if (_relicNewRouteEx[i] == ex && _relicNewRouteEy[i] == ey)
            {
                return;
            }

            _relicNewRouteEx[i] = ex;
            _relicNewRouteEy[i] = ey;
            WriteLog("relicnew route update " + _relicNewRouteSx[i] + "," + _relicNewRouteSy[i] + " -> " + ex + "," + ey);
            SaveRelicNewRoutes();
            return;
        }

        _relicNewRouteSx.Add(sx);
        _relicNewRouteSy.Add(sy);
        _relicNewRouteEx.Add(ex);
        _relicNewRouteEy.Add(ey);
        WriteLog("relicnew route add " + sx + "," + sy + " -> " + ex + "," + ey);
        SaveRelicNewRoutes();
    }

    private static void SaveRelicNewRoutes()
    {
        try
        {
            var sb = new StringBuilder();
            for (var i = 0; i < _relicNewRouteSx.Count; i++)
            {
                sb.Append(_relicNewRouteSx[i]).Append('\t')
                    .Append(_relicNewRouteSy[i]).Append('\t')
                    .Append(_relicNewRouteEx[i]).Append('\t')
                    .Append(_relicNewRouteEy[i]).Append('\n');
            }

            File.WriteAllText(RelicNewRoutePath(), sb.ToString(), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            WriteLog("relicnew route save EX: " + RootMessage(ex));
        }
    }

    /// <summary>26015 与 26016 的记录点混在一起，离落点近的先试。走到后要确认有 NPC 才固定路线。</summary>
    private static bool RefreshRelicNewCandidates(int px, int py, out string why)
    {
        _relicNewCandX.Clear();
        _relicNewCandY.Clear();
        _relicNewCandName.Clear();
        _relicNewCandAt = 0;
        why = "还没有记录点";
        EnsureRelicNewNpcRecordLoaded();
        var sx = _relicNewRouteStartX >= 0 ? _relicNewRouteStartX : px;
        var sy = _relicNewRouteStartY >= 0 ? _relicNewRouteStartY : py;
        var area = FindRelicNewAreaIndex(sx, sy, 0);
        for (var f = 0; f + 2 < RelicNewFixedRoutes.Length; f += 3)
        {
            if (RelicNewFixedRoutes[f] != area)
            {
                continue;
            }

            var nameAt = f / 3;
            var fixedName = nameAt < RelicNewFixedRouteNames.Length ? RelicNewFixedRouteNames[nameAt] : "固定路线";
            _relicNewCandX.Add(RelicNewFixedRoutes[f + 1]);
            _relicNewCandY.Add(RelicNewFixedRoutes[f + 2]);
            _relicNewCandName.Add(fixedName);
            why = "固定路线 " + fixedName;
            WriteLog("relicnew fixed " + fixedName + " @" + RelicNewFixedRoutes[f + 1] + "," + RelicNewFixedRoutes[f + 2]
                     + " from " + sx + "," + sy);
            return true;
        }

        for (var i = 0; i < _relicNewRecX.Count; i++)
        {
            var rx = _relicNewRecX[i];
            var ry = _relicNewRecY[i];
            var dup = false;
            for (var k = 0; k < _relicNewCandX.Count; k++)
            {
                if (_relicNewCandX[k] == rx && _relicNewCandY[k] == ry)
                {
                    dup = true;
                    break;
                }
            }

            if (dup)
            {
                continue;
            }

            _relicNewCandX.Add(rx);
            _relicNewCandY.Add(ry);
            var nm = i < _relicNewRecName.Count ? (_relicNewRecName[i] ?? "") : "";
            _relicNewCandName.Add(string.IsNullOrEmpty(nm) ? (rx + "," + ry) : nm);
        }

        if (_relicNewCandX.Count <= 0)
        {
            why = "26015/26016 还没有记录点";
            return false;
        }

        for (var i = 0; i < _relicNewCandX.Count; i++)
        {
            for (var j = i + 1; j < _relicNewCandX.Count; j++)
            {
                var di = Math.Abs(_relicNewCandX[i] - sx) + Math.Abs(_relicNewCandY[i] - sy);
                var dj = Math.Abs(_relicNewCandX[j] - sx) + Math.Abs(_relicNewCandY[j] - sy);
                if (dj < di)
                {
                    var tx = _relicNewCandX[i];
                    var ty = _relicNewCandY[i];
                    var tn = _relicNewCandName[i];
                    _relicNewCandX[i] = _relicNewCandX[j];
                    _relicNewCandY[i] = _relicNewCandY[j];
                    _relicNewCandName[i] = _relicNewCandName[j];
                    _relicNewCandX[j] = tx;
                    _relicNewCandY[j] = ty;
                    _relicNewCandName[j] = tn;
                }
            }
        }

        int learnedX;
        int learnedY;
        if (TryFindLearnedRelicNewEnd(sx, sy, out learnedX, out learnedY))
        {
            var at = -1;
            for (var i = 0; i < _relicNewCandX.Count; i++)
            {
                if (_relicNewCandX[i] == learnedX && _relicNewCandY[i] == learnedY)
                {
                    at = i;
                    break;
                }
            }

            if (at > 0)
            {
                var tx = _relicNewCandX[at];
                var ty = _relicNewCandY[at];
                var tn = _relicNewCandName[at];
                _relicNewCandX.RemoveAt(at);
                _relicNewCandY.RemoveAt(at);
                _relicNewCandName.RemoveAt(at);
                _relicNewCandX.Insert(0, tx);
                _relicNewCandY.Insert(0, ty);
                _relicNewCandName.Insert(0, tn);
            }
        }

        why = "两层记录点 " + _relicNewCandX.Count + " 个，先试最近";
        WriteLog("relicnew route cands=" + _relicNewCandX.Count + " from " + sx + "," + sy + " mix 26015/26016");
        return true;
    }

    private static bool TryConfirmRelicNewNpcAt(int x, int y, out string name)
    {
        name = "";
        var xs = new List<int>();
        var ys = new List<int>();
        var names = new List<string>();
        string why;
        if (!CollectMapNpcs(false, 0, 0, 0, 0, xs, ys, names, out why))
        {
            return false;
        }

        for (var i = 0; i < xs.Count; i++)
        {
            if (xs[i] == x && ys[i] == y)
            {
                name = names[i] ?? "";
                return true;
            }
        }

        return false;
    }

    /// <summary>遗迹 NPC 的 npcindex 经常是 -1，按可对话类型和坐标取 objindex。</summary>
    private static int FindRelicNewNpcObjIndex(int nx, int ny)
    {
        try
        {
            var holder = FindType("EntityDataHolder");
            object dictObj = holder?.GetProperty(
                "characterDatas",
                BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic)
                ?.GetValue(null, null);
            if (dictObj == null)
            {
                dictObj = GetStaticMember("EntityDataHolder", "characterDatas");
            }

            var dict = dictObj as System.Collections.IDictionary;
            if (dict == null)
            {
                return -1;
            }

            foreach (System.Collections.DictionaryEntry e in dict)
            {
                var cd = e.Value;
                if (cd == null || !IsMapTalkNpc(cd))
                {
                    continue;
                }

                var ox = Convert.ToInt32(GetMember(cd, "x") ?? GetProp(cd, "x") ?? -999);
                var oy = Convert.ToInt32(GetMember(cd, "y") ?? GetProp(cd, "y") ?? -999);
                if (ox != nx || oy != ny)
                {
                    continue;
                }

                var objindex = Convert.ToInt32(GetMember(cd, "objindex") ?? GetProp(cd, "objindex") ?? -1);
                if (objindex >= 0)
                {
                    return objindex;
                }
            }
        }
        catch (Exception ex)
        {
            WriteLog("FindRelicNewNpcObjIndex EX: " + RootMessage(ex));
        }

        return -1;
    }

    private static int FindRelicNewAreaIndex(int x, int y, int pad)
    {
        var best = -1;
        var bestDist = int.MaxValue;
        for (var i = 0; i + 5 < RelicNewAreas.Length; i += 6)
        {
            var x1 = RelicNewAreas[i] - pad;
            var y1 = RelicNewAreas[i + 1] - pad;
            var x2 = RelicNewAreas[i + 2] + pad;
            var y2 = RelicNewAreas[i + 3] + pad;
            if (x < x1 || x > x2 || y < y1 || y > y2)
            {
                continue;
            }

            var cx = (RelicNewAreas[i] + RelicNewAreas[i + 2]) / 2;
            var cy = (RelicNewAreas[i + 1] + RelicNewAreas[i + 3]) / 2;
            var dist = Math.Abs(x - cx) + Math.Abs(y - cy);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = i;
            }
        }

        return best;
    }

    private static void TickRelicNewNpcRecord()
    {
        EnsureRelicNewNpcRecordLoaded();
        if (!_relicNewNpcRecordOn)
        {
            return;
        }

        var now = NowMs();
        if (_relicNewNpcRecordScanMs != 0 && now - _relicNewNpcRecordScanMs < 1000)
        {
            return;
        }

        _relicNewNpcRecordScanMs = now;
        int floor;
        string floorName;
        int mapResId;
        if (!TryGetCurrentMapInfo(out floor, out floorName, out mapResId))
        {
            return;
        }

        if (floor != RelicNewMap2 && floor != RelicNewMap3)
        {
            return;
        }

        var xs = new List<int>();
        var ys = new List<int>();
        var names = new List<string>();
        string why;
        if (!CollectMapNpcs(false, 0, 0, 0, 0, xs, ys, names, out why))
        {
            return;
        }

        var changed = false;
        var floorText = floor.ToString();
        for (var i = 0; i < xs.Count; i++)
        {
            var found = -1;
            for (var j = 0; j < _relicNewRecX.Count; j++)
            {
                if (_relicNewRecX[j] == xs[i] && _relicNewRecY[j] == ys[i])
                {
                    found = j;
                    break;
                }
            }

            if (found < 0)
            {
                _relicNewRecX.Add(xs[i]);
                _relicNewRecY.Add(ys[i]);
                _relicNewRecName.Add(names[i]);
                _relicNewRecFloors.Add(floorText);
                changed = true;
                WriteLog("relicnew record +" + names[i] + " @" + xs[i] + "," + ys[i] + " floor=" + floor);
                continue;
            }

            if (!string.IsNullOrEmpty(names[i]) && _relicNewRecName[found] != names[i])
            {
                _relicNewRecName[found] = names[i];
                changed = true;
            }

            if ((_relicNewRecFloors[found] ?? "").IndexOf(floorText, StringComparison.Ordinal) < 0)
            {
                var prev = _relicNewRecFloors[found] ?? "";
                _relicNewRecFloors[found] = prev.Length == 0 ? floorText : prev + "," + floorText;
                changed = true;
            }
        }

        if (changed)
        {
            SaveRelicNewNpcRecord();
            RefreshRelicNewNpcRecordLabel();
        }
    }

    private static string RelicNewNpcRecordPath()
    {
        EnsureLogPath();
        var dir = Path.GetDirectoryName(GetLogPath());
        if (string.IsNullOrEmpty(dir))
        {
            dir = Environment.CurrentDirectory ?? Path.GetTempPath();
        }

        return Path.Combine(dir, RelicNewNpcRecordFileName);
    }

    private static void EnsureRelicNewNpcRecordLoaded()
    {
        if (_relicNewNpcRecordLoaded)
        {
            return;
        }

        _relicNewNpcRecordLoaded = true;
        try
        {
            var path = RelicNewNpcRecordPath();
            if (!File.Exists(path))
            {
                return;
            }

            var lines = File.ReadAllLines(path, Encoding.UTF8);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = (lines[i] ?? "").Trim();
                if (line.Length == 0 || line.StartsWith("#"))
                {
                    continue;
                }

                if (line.StartsWith("on="))
                {
                    _relicNewNpcRecordOn = line.EndsWith("1");
                    continue;
                }

                var parts = line.Split('\t');
                if (parts.Length < 2)
                {
                    continue;
                }

                int x;
                int y;
                if (!int.TryParse(parts[0], out x) || !int.TryParse(parts[1], out y))
                {
                    continue;
                }

                _relicNewRecX.Add(x);
                _relicNewRecY.Add(y);
                _relicNewRecName.Add(parts.Length > 2 ? parts[2] : "");
                _relicNewRecFloors.Add(parts.Length > 3 ? parts[3] : "");
            }
        }
        catch (Exception ex)
        {
            WriteLog("relicnew record load EX: " + RootMessage(ex));
        }
    }

    private static void SaveRelicNewNpcRecord()
    {
        try
        {
            var sb = new StringBuilder();
            sb.Append("on=").Append(_relicNewNpcRecordOn ? "1" : "0").Append('\n');
            for (var i = 0; i < _relicNewRecX.Count; i++)
            {
                var name = (_relicNewRecName[i] ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ");
                sb.Append(_relicNewRecX[i]).Append('\t')
                    .Append(_relicNewRecY[i]).Append('\t')
                    .Append(name).Append('\t')
                    .Append(_relicNewRecFloors[i] ?? "")
                    .Append('\n');
            }

            File.WriteAllText(RelicNewNpcRecordPath(), sb.ToString(), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            WriteLog("relicnew record save EX: " + RootMessage(ex));
        }
    }

    private static void RefreshRelicNewNpcRecordLabel()
    {
        if (_relicNewNpcRecordLabel == null)
        {
            return;
        }

        try
        {
            SetText(
                _relicNewNpcRecordLabel,
                (_relicNewNpcRecordOn ? "● " : "○ ") + "魔物遗迹新NPC记录（" + _relicNewRecX.Count + "）",
                14);
        }
        catch
        {
            _relicNewNpcRecordLabel = null;
        }
    }

    /// <summary>到站等 1 秒再点。窗口没开就再等 1 秒点第二次。选中选项则返回 true。</summary>
    /// <summary>没点开时按南、北、东、西走一格再走回原点，然后返回 true 让调用方再点一次。两轮 8 次后暂停。</summary>
    private static bool TickRelicNewLookNudge(long now, int npcX, int npcY, string failReason)
    {
        if (_relicNewLookNudge == 0)
        {
            if (_relicNewLookNudgeTries >= RelicNewLookNudgeMax)
            {
                PauseRelicNewNav(failReason + "，已暂停");
                return false;
            }

            int hx;
            int hy;
            if (!TryGetPlayerXY(out hx, out hy))
            {
                PauseRelicNewNav(failReason + "，已暂停");
                return false;
            }

            var dir = _relicNewLookNudgeTries % 4;
            var dirName = RelicNewNudgeDirName(dir);
            int tx;
            int ty;
            RelicNewNudgeStep(hx, hy, dir, out tx, out ty);
            _relicNewLookHomeX = hx;
            _relicNewLookHomeY = hy;
            var moved = TryWalkTo(tx, ty);
            _relicNewLookNudgeTries++;
            _relicNewLookNudge = 1;
            _relicNewLookNudgeUntil = now + StuckResumeDelayMs;
            _relicNewNote = "往" + dirName + " " + _relicNewLookNudgeTries + "/" + RelicNewLookNudgeMax;
            WriteLog("relicnew look nudge " + dirName + " " + _relicNewLookNudgeTries + "/" + RelicNewLookNudgeMax
                     + " moved=" + moved + " " + hx + "," + hy + " -> " + tx + "," + ty
                     + " @" + npcX + "," + npcY);
            Tip("魔物遗迹新：没点开，往" + dirName + "挪一格后走回再点（"
                + _relicNewLookNudgeTries + "/" + RelicNewLookNudgeMax + "）");
            return false;
        }

        if (_relicNewLookNudge == 1)
        {
            if (now < _relicNewLookNudgeUntil)
            {
                _relicNewNote = "挪开 " + _relicNewLookNudgeTries + "/" + RelicNewLookNudgeMax;
                return false;
            }

            TryWalkTo(_relicNewLookHomeX, _relicNewLookHomeY);
            _relicNewLookNudge = 2;
            _relicNewLookNudgeUntil = now + 8000;
            _relicNewLastActionMs = now;
            _relicNewNote = "走回 " + _relicNewLookHomeX + "," + _relicNewLookHomeY;
            return false;
        }

        int x;
        int y;
        var back = TryGetPlayerXY(out x, out y) && x == _relicNewLookHomeX && y == _relicNewLookHomeY;
        if (!back && now < _relicNewLookNudgeUntil)
        {
            if (now - _relicNewLastActionMs >= 1500)
            {
                TryWalkTo(_relicNewLookHomeX, _relicNewLookHomeY);
                _relicNewLastActionMs = now;
            }

            _relicNewNote = "走回 " + _relicNewLookHomeX + "," + _relicNewLookHomeY;
            return false;
        }

        _relicNewLookNudge = 0;
        _relicNewTalkAttempts = RelicNewTalkMaxAttempts - 1;
        _relicNewLastActionMs = 0;
        return true;
    }

    private static string RelicNewNudgeDirName(int dir)
    {
        switch (dir)
        {
            case 0: return "南";
            case 1: return "北";
            case 2: return "东";
            default: return "西";
        }
    }

    private static void RelicNewNudgeStep(int x, int y, int dir, out int tx, out int ty)
    {
        tx = x;
        ty = y;
        switch (dir)
        {
            case 0: ty = y + 1; return;
            case 1: ty = y - 1; return;
            case 2: tx = x + 1; return;
            default: tx = x - 1; return;
        }
    }

    private static bool TickRelicNewNpcDialogue(
        long now, int npcX, int npcY, int optionIndex, string openNote, string failReason)
    {
        if (IsDialoguePanelOpen())
        {
            if (TryPickFirstDialogueOption(optionIndex, false))
            {
                _relicNewLookNudge = 0;
                _relicNewLookNudgeUntil = 0;
                _relicNewLookNudgeTries = 0;
                return true;
            }

            _relicNewNote = openNote;
            return false;
        }

        if (_relicNewTalkAttempts <= 0)
        {
            if (now - _relicNewPhaseAtMs < RelicNewTalkSettleMs)
            {
                _relicNewNote = "到站等待 @" + npcX + "," + npcY;
                return false;
            }
        }
        else if (_relicNewLastActionMs != 0 && now - _relicNewLastActionMs < RelicNewTalkSettleMs)
        {
            _relicNewNote = "等对话 @" + npcX + "," + npcY;
            return false;
        }
        else if (_relicNewTalkAttempts >= RelicNewTalkMaxAttempts)
        {
            if (!TickRelicNewLookNudge(now, npcX, npcY, failReason))
            {
                return false;
            }
        }

        _relicNewTalkAttempts++;
        _relicNewLastActionMs = now;
        var obj = FindRelicNewNpcObjIndex(npcX, npcY);
        if (obj >= 0 && FullScriptSendLookNpc(obj))
        {
            _relicNewNote = "已点 NPC @" + npcX + "," + npcY + " 第" + _relicNewTalkAttempts + "次";
            WriteLog("relicnew look try=" + _relicNewTalkAttempts + " obj=" + obj + " @" + npcX + "," + npcY);
        }
        else
        {
            _relicNewNote = "未找到 NPC @" + npcX + "," + npcY + " 第" + _relicNewTalkAttempts + "次";
            WriteLog("relicnew look miss try=" + _relicNewTalkAttempts + " @" + npcX + "," + npcY);
        }

        return false;
    }

    private static void TickRelicNewTalk(long now, int nextPhase, string note)
    {
        var npcX = _relicNewNpcX;
        var npcY = _relicNewNpcY;
        if (npcX < 0 || npcY < 0)
        {
            StopRelicNewLoop("还没定下 NPC");
            return;
        }

        if (TickRelicNewNpcDialogue(now, npcX, npcY, 0, "对话已开，选第一项", "没点到 NPC " + npcX + "," + npcY))
        {
            Tip("魔物遗迹新：已选第一项");
            RelicNewEnter(nextPhase, note);
        }
    }

    /// <summary>启动时写入跳过战斗的首回合 0、每回合 0。没开跳过动画时一并打开。</summary>
    private static void ApplyRelicNewSkipAnimDelays()
    {
        _skipAnimFirstDelayStr = "0";
        _skipAnimEveryDelayStr = "0";
        _skipAnimFirstRoundExtraSec = 0f;
        _skipAnimEveryRoundExtraSec = 0f;
        TrySetSkipAnimDelayInput(_skipAnimFirstDelayInput, "0");
        TrySetSkipAnimDelayInput(_skipAnimEveryDelayInput, "0");
        if (!_skipBattleAnim)
        {
            _skipBattleAnim = true;
            _skipBattleAnimFlushLogged = false;
            _skipBattleAnimCmdSinceMs = 0;
            _skipBattleAnimManualDone = false;
            Tip("跳过动画已开启");
            WriteLog("relicnew skip-anim on");
        }

        WriteLog("relicnew skip-anim delay first=0 every=0");
    }

    /// <summary>第三场结束后换 5 线，确认到线或等满 1 秒后，再停 1 秒。</summary>
    private static void TickRelicNewAfterBoss(long now)
    {
        if (_relicNewAfterBossUntilMs <= 0)
        {
            if (IsRelicNewOnFifthLine())
            {
                ArmRelicNewAfterBossStay(now);
            }
            else if (now - _relicNewPhaseAtMs >= RelicNewAfterBossLineWaitMs)
            {
                WriteLog("relicnew line5 not confirmed");
                Tip("魔物遗迹新：没确认到5线，仍停留后再走");
                ArmRelicNewAfterBossStay(now);
            }
            else if (!_relicNewAfterBossLineSent
                     && (_relicNewLastActionMs <= 0 || now - _relicNewLastActionMs >= 1000))
            {
                if (TryRelicNewSwitchToFifthLine())
                {
                    _relicNewAfterBossLineSent = true;
                }

                _relicNewLastActionMs = now;
                _relicNewNote = "打完Boss，换5线";
            }

            return;
        }

        if (now < _relicNewAfterBossUntilMs)
        {
            var left = (_relicNewAfterBossUntilMs - now + 999) / 1000;
            _relicNewNote = "5线停留 剩" + left + "秒";
            return;
        }

        RelicNewEnter(RelicNewPhaseWaitExit, "停留结束，等传到三层出口");
    }

    private static void ArmRelicNewAfterBossStay(long now)
    {
        var stay = RelicNewAfterBossStayMinMs + _rng.Next(RelicNewAfterBossStaySpanMs);
        _relicNewAfterBossUntilMs = now + stay;
        var sec = stay / 1000;
        _relicNewNote = "5线停留" + sec + "秒";
        WriteLog("relicnew after-boss stay sec=" + sec);
        Tip("魔物遗迹新：5线停留" + sec + "秒");
    }

    /// <summary>第三场胜利后同图传送。落到 592,22 正负 1 格再走向出口 NPC。</summary>
    private static void TickRelicNewWaitExit(long now)
    {
        int floor;
        string floorName;
        int mapRes;
        TryGetCurrentMapInfo(out floor, out floorName, out mapRes);
        int px;
        int py;
        var hasXy = TryGetPlayerXY(out px, out py);
        var near = hasXy
                   && floor == RelicNewMap3
                   && Math.Abs(px - RelicNewExitX) <= RelicNewExitSlack
                   && Math.Abs(py - RelicNewExitY) <= RelicNewExitSlack;
        if (near)
        {
            try
            {
                StopTaskNavigation(false);
            }
            catch
            {
                // ignore
            }

            _relicNewStandX = RelicNewExitStandX;
            _relicNewStandY = RelicNewExitStandY;
            _relicNewNpcX = RelicNewExitNpcX;
            _relicNewNpcY = RelicNewExitNpcY;
            _relicNewExitApproachStep = 0;
            _relicNewExitApproachTries = 0;
            _relicNewExitReturning = false;
            RelicNewEnter(RelicNewPhaseWalkExit, "已到三层出口 " + px + "," + py);
            return;
        }

        if (now - _relicNewPhaseAtMs >= RelicNewMapWaitMs)
        {
            var where = hasXy ? (px + "," + py) : "无坐标";
            StopRelicNewLoop("没传到出口 " + RelicNewExitX + "," + RelicNewExitY + "（现" + floor + " " + where + "）");
            return;
        }

        _relicNewNote = "等出口 " + RelicNewExitX + "," + RelicNewExitY
                     + " 现" + floor + (hasXy ? (" " + px + "," + py) : "");
    }

    private static void TickRelicNewTalkExit(long now)
    {
        int px;
        int py;
        if (TryGetPlayerXY(out px, out py)
            && (px != RelicNewExitStandX || py != RelicNewExitStandY))
        {
            try
            {
                StopTaskNavigation(false);
            }
            catch
            {
                // ignore
            }

            if (py < RelicNewExitStandY)
            {
                _relicNewExitReturning = false;
                _relicNewExitApproachStep = 1;
            }
            else
            {
                _relicNewExitApproachStep = 0;
            }

            RelicNewEnter(RelicNewPhaseWalkExit, "出口站位偏了 " + px + "," + py);
            return;
        }

        if (IsDialoguePanelOpen() && TryPickFirstDialogueOption(1, false))
        {
            RelicNewEnter(RelicNewPhaseExitOk, "等领奖确定");
            return;
        }

        if (_relicNewTalkAttempts <= 0)
        {
            if (now - _relicNewPhaseAtMs < RelicNewTalkSettleMs)
            {
                _relicNewNote = "到站等朝向";
                return;
            }

            _relicNewTalkAttempts = 1;
            _relicNewLastActionMs = now;
            var obj = FindRelicNewNpcObjIndex(RelicNewExitNpcX, RelicNewExitNpcY);
            if (obj >= 0 && FullScriptSendLookNpc(obj))
            {
                WriteLog("relicnew look try=" + (_relicNewExitApproachTries + 1) + "/" + RelicNewExitApproachMax
                         + " obj=" + obj + " @" + RelicNewExitNpcX + "," + RelicNewExitNpcY);
                _relicNewNote = "已点出口 第" + (_relicNewExitApproachTries + 1) + "/3";
            }
            else
            {
                WriteLog("relicnew look miss @" + RelicNewExitNpcX + "," + RelicNewExitNpcY);
                _relicNewNote = "未找到出口 NPC";
            }

            return;
        }

        if (now - _relicNewLastActionMs < RelicNewTalkSettleMs)
        {
            _relicNewNote = "等出口对话";
            return;
        }

        RetryRelicNewExitApproach("对话没开");
    }

    private static void TickRelicNewExitOk(long now)
    {
        if (!_relicNewExitConfirmed)
        {
            if (now - _relicNewPhaseAtMs < 300)
            {
                _relicNewNote = "等领奖小窗";
                return;
            }

            if (TryConfirmMessageBoxPanel() || TryClickWindowsMessageOkOnly())
            {
                _relicNewExitConfirmed = true;
                _relicNewExitConfirmAtMs = now;
                _relicNewExitWarpAtMs = 0;
                AbortEscortTaskPathFully("relicnew-exit-confirm");
                WriteLog("relicnew exit confirm");
                Tip("魔物遗迹新：已点领奖确定，等传送");
                _relicNewNote = "已点确定，等传送出三层";
                return;
            }

            if (now - _relicNewPhaseAtMs < RelicNewExitOkWaitMs)
            {
                _relicNewNote = "等领奖小窗";
                return;
            }

            StopRelicNewLoop("领奖确定没点到");
            return;
        }

        AbortEscortTaskPathFully("relicnew-exit-warp");
        int floor;
        string floorName;
        int mapResId;
        var onFloor3 = !TryGetCurrentMapInfo(out floor, out floorName, out mapResId)
                       || floor <= 0
                       || floor == RelicNewMap3;
        if (onFloor3)
        {
            if (now - _relicNewExitConfirmAtMs < RelicNewExitWarpWaitMs)
            {
                _relicNewNote = "已点确定，等传送出三层";
                return;
            }

            StopRelicNewLoop("领奖后没有传送出来");
            return;
        }

        if (_relicNewExitWarpAtMs <= 0)
        {
            _relicNewExitWarpAtMs = now;
            WriteLog("relicnew exit warped floor=" + floor + " " + floorName);
            _relicNewNote = "已传出三层，等落地";
            return;
        }

        if (now - _relicNewExitWarpAtMs < RelicNewExitLandMs)
        {
            _relicNewNote = "已传出三层，等落地";
            return;
        }

        BeginRelicNewBlueprintBank();
    }

    private static void BeginRelicNewBlueprintBank()
    {
        _relicNewBankUids.Clear();
        var uids = CollectTeamOrMultiUids();
        for (var i = 0; i < uids.Count; i++)
        {
            var uid = uids[i];
            if (!string.IsNullOrEmpty(uid) && !_relicNewBankUids.Contains(uid))
            {
                _relicNewBankUids.Add(uid);
            }
        }

        if (_relicNewBankUids.Count == 0)
        {
            var cap = GetCaptainUid();
            if (!string.IsNullOrEmpty(cap))
            {
                _relicNewBankUids.Add(cap);
            }
        }

        _relicNewBankIndex = 0;
        _relicNewBankFail = 0;
        _relicNewBankAwait = false;
        _relicNewBankAny = false;
        _relicNewBankAtMs = 0;
        WriteLog("relicnew bank start n=" + _relicNewBankUids.Count);
        RelicNewEnter(RelicNewPhaseBank, "等改造图入包");
    }

    private static bool AnyRelicNewUidHasBlueprint()
    {
        for (var i = 0; i < _relicNewBankUids.Count; i++)
        {
            if (CountBagItemByKeyword(_relicNewBankUids[i], RelicNewBlueprintKeyword) > 0)
            {
                return true;
            }
        }

        return false;
    }

    private static void TickRelicNewBank(long now)
    {
        if (_relicNewBankUids.Count == 0)
        {
            if (now - _relicNewPhaseAtMs >= RelicNewBankAppearWaitMs)
            {
                StopRelicNewLoop("没有可存改造图的角色");
            }
            else
            {
                _relicNewNote = "等队伍名单";
            }

            return;
        }

        if (_relicNewBankIndex >= _relicNewBankUids.Count)
        {
            if (AnyRelicNewUidHasBlueprint())
            {
                for (var i = 0; i < _relicNewBankUids.Count; i++)
                {
                    if (CountBagItemByKeyword(_relicNewBankUids[i], RelicNewBlueprintKeyword) > 0)
                    {
                        _relicNewBankIndex = i;
                        _relicNewBankAwait = false;
                        break;
                    }
                }

                return;
            }

            if (now - _relicNewPhaseAtMs < RelicNewBankAppearWaitMs)
            {
                _relicNewBankIndex = 0;
                _relicNewNote = "等改造图入包";
                return;
            }

            if (!_relicNewBankAny)
            {
                StopRelicNewLoop("没找到改造图");
                return;
            }

            CloseRelicNewAccountBankUi();
            Tip("魔物遗迹新：第" + _relicNewRound + "轮改造图已存入账号银行");
            WriteLog("relicnew round done " + _relicNewRound);
            var gap = RollLoopGapMs();
            _relicNewLoopGapUntilMs = now + gap;
            AbortEscortTaskPathFully("relicnew-loop-gap");
            var gapText = FormatLoopGap(gap);
            RelicNewEnter(RelicNewPhaseLoopGap, "第" + _relicNewRound + "轮结束，停留" + gapText);
            Tip("魔物遗迹新：下一轮前停留" + gapText);
            WriteLog("relicnew loop gap ms=" + gap);
            return;
        }

        var uid = _relicNewBankUids[_relicNewBankIndex];
        var left = CountBagItemByKeyword(uid, RelicNewBlueprintKeyword);
        _relicNewNote = "存改造图 " + (_relicNewBankIndex + 1) + "/" + _relicNewBankUids.Count + " 余" + left;

        if (_relicNewBankAwait)
        {
            if (now - _relicNewBankAtMs < RelicNewBankGapMs)
            {
                return;
            }

            if (left <= 0)
            {
                _relicNewBankFail = 0;
                _relicNewBankAwait = false;
                _relicNewBankIndex++;
                _relicNewBankAtMs = now;
                WriteLog("relicnew bank empty idx=" + _relicNewBankIndex + "/" + _relicNewBankUids.Count);
                return;
            }

            _relicNewBankFail++;
            WriteLog("relicnew bank still-have left=" + left + " fail=" + _relicNewBankFail);
            if (_relicNewBankFail >= RelicNewBankMaxFails)
            {
                StopRelicNewLoop("存改造图连续失败，已停止");
                return;
            }

            _relicNewBankAwait = false;
        }

        if (_relicNewBankAtMs > 0 && now - _relicNewBankAtMs < RelicNewBankGapMs)
        {
            return;
        }

        if (left <= 0)
        {
            _relicNewBankIndex++;
            return;
        }

        var sent = StoreBagItemsToAccountBank(uid, RelicNewBlueprintKeyword);
        _relicNewBankAtMs = now;
        if (!sent)
        {
            _relicNewBankFail++;
            WriteLog("relicnew bank send-fail fail=" + _relicNewBankFail);
            if (_relicNewBankFail >= RelicNewBankMaxFails)
            {
                StopRelicNewLoop("存改造图连续失败，已停止");
            }

            return;
        }

        _relicNewBankAny = true;
        _relicNewBankAwait = true;
        WriteLog("relicnew bank sent idx=" + (_relicNewBankIndex + 1) + "/" + _relicNewBankUids.Count + " left=" + left);
    }

    /// <summary>存完或停止时关掉账号道具仓。发包当下关太早，界面会在回包后才弹出来。</summary>
    private static void CloseRelicNewAccountBankUi()
    {
        try
        {
            for (var i = 0; i < _relicNewBankUids.Count; i++)
            {
                TryDismissItemBankAfterStore(_relicNewBankUids[i]);
            }

            if (_relicNewBankUids.Count == 0)
            {
                TryDismissItemBankAfterStore(GetMainPlayerUidSafe());
            }

            TryCloseExistingUiPanel("BackPackPanel");
            TryCloseExistingUiChild("ChildWareHousePanel");
            TryCloseExistingUiPanel("BankPanel");
        }
        catch (Exception ex)
        {
            WriteLog("relicnew bank close EX " + RootMessage(ex));
        }
    }

    private static bool TryCaptureRelicNewRoster(out string why)
    {
        why = "";
        for (var i = 0; i < _relicNewRoster.Length; i++)
        {
            _relicNewRoster[i] = "";
        }

        var captain = GetCaptainUid();
        if (string.IsNullOrEmpty(captain))
        {
            why = "没有队长";
            return false;
        }

        var members = new List<string>();
        for (var slot = 0; slot < 8; slot++)
        {
            string uid;
            string name;
            string job;
            if (!TryReadTeamSlot(slot, out uid, out name, out job))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(job) && job.IndexOf("佣兵", StringComparison.Ordinal) >= 0)
            {
                continue;
            }

            if (string.Equals(uid, captain, StringComparison.Ordinal))
            {
                _relicNewRoster[0] = uid;
            }
            else if (!members.Contains(uid))
            {
                members.Add(uid);
            }
        }

        if (string.IsNullOrEmpty(_relicNewRoster[0]))
        {
            why = "没有队长";
            return false;
        }

        if (members.Count != 4)
        {
            why = "队员需4人（现" + members.Count + "）";
            return false;
        }

        for (var i = 0; i < 4; i++)
        {
            _relicNewRoster[i + 1] = members[i];
        }

        WriteLog("relicnew roster 1=" + _relicNewRoster[0]
                 + " 2=" + _relicNewRoster[1]
                 + " 3=" + _relicNewRoster[2]
                 + " 4=" + _relicNewRoster[3]
                 + " 5=" + _relicNewRoster[4]);
        return true;
    }

    private static bool RelicNewTeamHas(string uid)
    {
        if (string.IsNullOrEmpty(uid))
        {
            return false;
        }

        for (var slot = 0; slot < 8; slot++)
        {
            string cur;
            string name;
            string job;
            if (TryReadTeamSlot(slot, out cur, out name, out job)
                && string.Equals(cur, uid, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool RelicNewSendMulti(string op, string uid, int floorOverride, bool refreshPos)
    {
        try
        {
            var teamMgr = GetManagerInstance("TeamManager");
            var pd = GetStaticMember("PlayerDataHolder", "playerData");
            var location = GetStaticMember("PlayerDataHolder", "location");
            if (teamMgr == null || pd == null || location == null || string.IsNullOrEmpty(uid))
            {
                return false;
            }

            var mapId = Convert.ToInt32(GetMember(pd, "mapId") ?? 0);
            var floor = floorOverride >= 0
                ? floorOverride
                : Convert.ToInt32(GetMember(pd, "floor") ?? 0);
            var send = teamMgr.GetType().GetMethod(
                "SendMulti",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(int), typeof(int), location.GetType(), typeof(string) },
                null);
            if (send == null)
            {
                return false;
            }

            send.Invoke(teamMgr, new object[] { op, mapId, floor, location, uid });
            if (refreshPos)
            {
                SetMember(teamMgr, "IsRefreshPos", true);
            }

            WriteLog("relicnew multi " + op + " floor=" + floor + " " + uid);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("relicnew multi EX " + RootMessage(ex));
            return false;
        }
    }

    private static int RelicNewClaimWho()
    {
        switch (_relicNewClaimTurn)
        {
            case 0: return 2;
            case 1: return 3;
            case 2: return 4;
            case 3: return 5;
            default: return 1;
        }
    }

    private static int RelicNewClaimKickCount(int who)
    {
        if (who == 3)
        {
            return 3;
        }

        if (who == 4)
        {
            return 2;
        }

        if (who == 5)
        {
            return 1;
        }

        return 0;
    }

    /// <summary>3 号踢 1、4、5；4 号踢 1、5；5 号踢 1。</summary>
    private static int RelicNewClaimKickNo(int who, int index)
    {
        if (who == 3)
        {
            return index == 0 ? 1 : (index == 1 ? 4 : 5);
        }

        if (who == 4)
        {
            return index == 0 ? 1 : 5;
        }

        return 1;
    }

    private static void BeginRelicNewClaim(int afterPhase, string note)
    {
        _relicNewClaimAfter = afterPhase;
        _relicNewClaimTurn = 0;
        _relicNewClaimKickAt = 0;
        _relicNewClaimDeadline = 0;
        _relicNewClaimSub = RelicNewClaimSubWaitArrive;
        RelicNewEnter(RelicNewPhaseClaim, (note ?? "") + "，先分人领奖");
    }

    private static void RelicNewFinishClaim()
    {
        var next = _relicNewClaimAfter;
        var note = next == RelicNewPhaseTalkExit ? "1号已召集，正常领奖" : "1号已召集，选第一项进战";
        RelicNewEnter(next, note);
    }

    private static void RelicNewClaimNextTurn()
    {
        _relicNewClaimTurn++;
        _relicNewClaimSub = RelicNewClaimSubSwitch;
        _relicNewClaimKickAt = 0;
        _relicNewClaimDeadline = 0;
        if (_relicNewClaimTurn >= 5)
        {
            RelicNewFinishClaim();
        }
    }

    private static void RelicNewClaimBeginTalk(long now)
    {
        _relicNewTalkAttempts = 0;
        _relicNewLastActionMs = 0;
        _relicNewLookNudge = 0;
        _relicNewLookNudgeUntil = 0;
        _relicNewLookNudgeTries = 0;
        _relicNewPhaseAtMs = now;
        _relicNewClaimSub = RelicNewClaimSubTalk;
    }

    private static void TickRelicNewClaim(long now)
    {
        if (_relicNewClaimTurn >= 5)
        {
            RelicNewFinishClaim();
            return;
        }

        var who = RelicNewClaimWho();
        var uid = who >= 1 && who <= 5 ? _relicNewRoster[who - 1] : "";
        if (string.IsNullOrEmpty(uid))
        {
            StopRelicNewLoop("没有" + who + "号");
            return;
        }

        switch (_relicNewClaimSub)
        {
            case RelicNewClaimSubWaitArrive:
                if (now - _relicNewPhaseAtMs < RelicNewClaimArriveMs)
                {
                    _relicNewNote = "到站等1秒";
                    return;
                }

                _relicNewClaimSub = RelicNewClaimSubArriveOverlap;
                return;
            case RelicNewClaimSubArriveOverlap:
            {
                var arriveCaptain = GetCaptainUid();
                if (string.IsNullOrEmpty(arriveCaptain))
                {
                    arriveCaptain = _relicNewRoster[0];
                }

                if (string.IsNullOrEmpty(arriveCaptain) || !TrySendTeamOperation("重叠站位", arriveCaptain))
                {
                    StopRelicNewLoop("到站重叠失败");
                    return;
                }

                _relicNewClaimDeadline = now + RelicNewClaimOverlapMs;
                _relicNewClaimSub = RelicNewClaimSubArriveOverlapWait;
                _relicNewNote = "到站重叠";
                Tip("魔物遗迹新：到站重叠");
                return;
            }
            case RelicNewClaimSubArriveOverlapWait:
                if (now < _relicNewClaimDeadline)
                {
                    _relicNewNote = "到站重叠";
                    return;
                }

                _relicNewClaimSub = RelicNewClaimSubSwitch;
                return;
            case RelicNewClaimSubSwitch:
                if (string.Equals(GetMainPlayerUidSafe(), uid, StringComparison.Ordinal))
                {
                    RelicNewClaimArmGap(now, RelicNewClaimSubWaitSwitchGap, "切换后等2秒", RelicNewClaimSwitchGapMs);
                    return;
                }

                if (!RelicNewSendMulti("头像切换角色", uid, -1, true))
                {
                    StopRelicNewLoop("切到" + who + "号失败");
                    return;
                }

                _relicNewClaimDeadline = now + RelicNewClaimSwitchMs;
                _relicNewClaimSub = RelicNewClaimSubWaitSwitch;
                _relicNewNote = "切到" + who + "号";
                return;
            case RelicNewClaimSubWaitSwitch:
                if (string.Equals(GetMainPlayerUidSafe(), uid, StringComparison.Ordinal))
                {
                    RelicNewClaimArmGap(now, RelicNewClaimSubWaitSwitchGap, "切换后等2秒", RelicNewClaimSwitchGapMs);
                    return;
                }

                if (now >= _relicNewClaimDeadline)
                {
                    StopRelicNewLoop("切到" + who + "号超时");
                    return;
                }

                _relicNewNote = "等切到" + who + "号";
                return;
            case RelicNewClaimSubWaitSwitchGap:
                if (now < _relicNewClaimDeadline)
                {
                    _relicNewNote = "切换后等2秒";
                    return;
                }

                _relicNewClaimSub = RelicNewClaimSubOpen;
                return;
            case RelicNewClaimSubOpen:
                if (who == 2)
                {
                    if (GetEscortTeamNum() <= 1)
                    {
                        RelicNewClaimBeginTalk(now);
                        return;
                    }

                    if (!TrySendTeamOperation("解散队伍", uid))
                    {
                        StopRelicNewLoop("2号解散失败");
                        return;
                    }

                    _relicNewClaimDeadline = now + RelicNewClaimSwitchMs;
                    _relicNewClaimSub = RelicNewClaimSubWaitOpen;
                    _relicNewNote = "2号解散队伍";
                    return;
                }

                if (!RelicNewSendMulti("一键召唤", uid, RelicNewSummonFloor, false))
                {
                    StopRelicNewLoop(who + "号召唤失败");
                    return;
                }

                _relicNewClaimDeadline = now + RelicNewClaimSummonMs;
                _relicNewClaimSub = RelicNewClaimSubWaitOpen;
                _relicNewNote = who + "号召唤";
                Tip("魔物遗迹新：" + who + "号召唤");
                return;
            case RelicNewClaimSubWaitOpen:
                if (who == 2)
                {
                    if (GetEscortTeamNum() <= 1)
                    {
                        RelicNewClaimBeginTalk(now);
                        return;
                    }

                    if (now >= _relicNewClaimDeadline)
                    {
                        StopRelicNewLoop("2号解散超时");
                        return;
                    }

                    _relicNewNote = "等2号解散";
                    return;
                }

                var teamNum = GetEscortTeamNum();
                if (teamNum >= 5)
                {
                    _relicNewClaimSub = RelicNewClaimSubOverlap;
                    return;
                }

                if (now >= _relicNewClaimDeadline)
                {
                    StopRelicNewLoop(who + "号召唤不满5人（现" + teamNum + "）");
                    return;
                }

                _relicNewNote = who + "号等满员 " + teamNum + "/5";
                return;
            case RelicNewClaimSubOverlap:
                if (!TrySendTeamOperation("重叠站位", uid))
                {
                    StopRelicNewLoop(who + "号重叠失败");
                    return;
                }

                _relicNewClaimDeadline = now + RelicNewClaimOverlapMs;
                _relicNewClaimSub = RelicNewClaimSubWaitOverlap;
                _relicNewNote = who + "号重叠";
                return;
            case RelicNewClaimSubWaitOverlap:
                if (now < _relicNewClaimDeadline)
                {
                    _relicNewNote = who + "号重叠";
                    return;
                }

                if (who == 1)
                {
                    RelicNewFinishClaim();
                    return;
                }

                _relicNewClaimKickAt = 0;
                _relicNewClaimSub = RelicNewClaimSubKick;
                return;
            case RelicNewClaimSubKick:
                RelicNewClaimSendKick(who);
                return;
            case RelicNewClaimSubWaitKick:
                RelicNewClaimWaitKick(now, who);
                return;
            case RelicNewClaimSubWaitKickGap:
                if (now < _relicNewClaimDeadline)
                {
                    _relicNewNote = "踢人后等0.3秒";
                    return;
                }

                _relicNewClaimKickAt++;
                if (_relicNewClaimKickAt >= RelicNewClaimKickCount(who))
                {
                    RelicNewClaimBeginTalk(now);
                    return;
                }

                _relicNewClaimSub = RelicNewClaimSubKick;
                return;
            case RelicNewClaimSubTalk:
            {
                var claimThird = _relicNewClaimAfter == RelicNewPhaseTalk3;
                var claimOption = claimThird ? 2 : 1;
                var claimLabel = claimThird ? "选第三项" : "选第二项";
                if (TickRelicNewNpcDialogue(
                    now, _relicNewNpcX, _relicNewNpcY, claimOption,
                    who + "号对话已开，" + claimLabel, who + "号没点到 NPC"))
                {
                    _relicNewPhaseAtMs = now;
                    _relicNewClaimSub = RelicNewClaimSubConfirm;
                    _relicNewNote = who + "号等领奖小窗";
                }

                return;
            }
            case RelicNewClaimSubConfirm:
                if (now - _relicNewPhaseAtMs < 300)
                {
                    _relicNewNote = who + "号等领奖小窗";
                    return;
                }

                if (TryConfirmMessageBoxPanel() || TryClickWindowsMessageOkOnly())
                {
                    _relicNewClaimDeadline = now + RelicNewClaimAfterTalkMs;
                    _relicNewClaimSub = RelicNewClaimSubWaitHalf;
                    _relicNewNote = who + "号已领奖，等2秒";
                    Tip("魔物遗迹新：" + who + "号已领奖");
                    WriteLog("relicnew claim confirm " + who);
                    return;
                }

                if (now - _relicNewPhaseAtMs >= RelicNewExitOkWaitMs)
                {
                    StopRelicNewLoop(who + "号领奖小窗没点到");
                    return;
                }

                _relicNewNote = who + "号等领奖小窗";
                return;
            case RelicNewClaimSubWaitHalf:
                if (now < _relicNewClaimDeadline)
                {
                    _relicNewNote = who + "号已领奖，等2秒";
                    return;
                }

                if (who == 3 || who == 4 || who == 5)
                {
                    _relicNewClaimSub = RelicNewClaimSubDisband;
                    return;
                }

                RelicNewClaimNextTurn();
                return;
            case RelicNewClaimSubDisband:
                if (GetEscortTeamNum() <= 1)
                {
                    RelicNewClaimNextTurn();
                    return;
                }

                if (!TrySendTeamOperation("解散队伍", uid))
                {
                    StopRelicNewLoop(who + "号解散失败");
                    return;
                }

                _relicNewClaimDeadline = now + RelicNewClaimSwitchMs;
                _relicNewClaimSub = RelicNewClaimSubWaitDisband;
                _relicNewNote = who + "号解散队伍";
                Tip("魔物遗迹新：" + who + "号解散");
                return;
            case RelicNewClaimSubWaitDisband:
                if (GetEscortTeamNum() <= 1)
                {
                    RelicNewClaimNextTurn();
                    return;
                }

                if (now >= _relicNewClaimDeadline)
                {
                    StopRelicNewLoop(who + "号解散超时");
                    return;
                }

                _relicNewNote = "等" + who + "号解散";
                return;
            default:
                StopRelicNewLoop("领奖步骤不对");
                return;
        }
    }

    private static void RelicNewClaimSendKick(int who)
    {
        var count = RelicNewClaimKickCount(who);
        if (_relicNewClaimKickAt >= count)
        {
            RelicNewClaimBeginTalk(NowMs());
            return;
        }

        var kickNo = RelicNewClaimKickNo(who, _relicNewClaimKickAt);
        var kickUid = _relicNewRoster[kickNo - 1];
        if (string.IsNullOrEmpty(kickUid))
        {
            StopRelicNewLoop("没有" + kickNo + "号");
            return;
        }

        if (!RelicNewTeamHas(kickUid))
        {
            RelicNewClaimArmGap(NowMs(), RelicNewClaimSubWaitKickGap, "踢人后等0.3秒", RelicNewClaimGapMs);
            return;
        }

        if (!TrySendTeamOperation("踢出队伍", kickUid))
        {
            StopRelicNewLoop("踢出" + kickNo + "号失败");
            return;
        }

        _relicNewClaimDeadline = NowMs() + RelicNewClaimKickMs;
        _relicNewClaimSub = RelicNewClaimSubWaitKick;
        _relicNewNote = who + "号踢出" + kickNo + "号";
    }

    private static void RelicNewClaimWaitKick(long now, int who)
    {
        var kickNo = RelicNewClaimKickNo(who, _relicNewClaimKickAt);
        var kickUid = kickNo >= 1 && kickNo <= 5 ? _relicNewRoster[kickNo - 1] : "";
        if (!RelicNewTeamHas(kickUid))
        {
            RelicNewClaimArmGap(now, RelicNewClaimSubWaitKickGap, "踢人后等0.3秒", RelicNewClaimGapMs);
            return;
        }

        if (now >= _relicNewClaimDeadline)
        {
            StopRelicNewLoop("踢出" + kickNo + "号超时");
            return;
        }

        _relicNewNote = "等踢出" + kickNo + "号";
    }

    private static void RelicNewClaimArmGap(long now, int nextSub, string note, long ms)
    {
        _relicNewClaimDeadline = now + ms;
        _relicNewClaimSub = nextSub;
        _relicNewNote = note ?? "";
    }
}
