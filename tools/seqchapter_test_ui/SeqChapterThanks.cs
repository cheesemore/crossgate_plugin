using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

/// <summary>
/// 进击的火鸡（任务 124）。护航页「感恩循环」。
/// 开跑前同万圣：法兰治疗。简单模式不查魔池、不补魔，只查每个号非绑定金币不低于 3000。困难和噩梦仍是低于 50000 才吃料理。再检查最高级出战宠物。
/// 执行序第一步（StepID 9）选第一项，第六步（StepID 4）选第二项。
/// 最后一步（StepID 1，地图 31814）按难度选：简单第一项、困难第二项、噩梦第三项。
/// 点到第三项时记一笔。三种难度点过之后，这场战斗结束就停掉任务并回城，再从治疗开下一轮。
/// 第二步（StepID 8）前村庄传送伊尔村，第三步（StepID 7）前挂机传送索奇亚海底洞窟，
/// 第四步（StepID 6）前村庄传送圣拉鲁卡村，第五步（StepID 5）前挂机传送奇怪的洞窟怪。
/// 第八步（StepID 2）按名字使用火鸡秘密据点信标。进入据点后等 1 秒再取线路列表，然后切到 5 线。战败暂停。
/// 信标不存个人银行，打完也不从银行取。这场打完就停任务，等 2 秒回城治疗，再开下一轮。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int ThanksMissionId = 124;
    /// <summary>执行序第一步：里谢里雅堡接任务，选第一项。</summary>
    private const int ThanksAcceptStep = 9;
    /// <summary>执行序第六步：四块信标齐了，回去制作，选第二项。</summary>
    private const int ThanksCraftStep = 4;
    /// <summary>执行序第二步：伊尔村。开始前村庄传送。</summary>
    private const int ThanksIleStep = 8;
    /// <summary>执行序第三步：维诺亚。开始前挂机传送索奇亚海底洞窟。</summary>
    private const int ThanksVinoStep = 7;
    /// <summary>执行序第四步：圣拉鲁卡。开始前村庄传送。</summary>
    private const int ThanksLarukaStep = 6;
    /// <summary>执行序第五步：亚留特。开始前挂机传送奇怪的洞窟怪。</summary>
    private const int ThanksYaliuteStep = 5;
    /// <summary>执行序第七步。启动时已经在这一步，检查完就直接使用信标。</summary>
    private const int ThanksSeventhStep = 3;
    /// <summary>执行序第八步：使用火鸡秘密据点信标进据点。</summary>
    private const int ThanksBeaconStep = 2;
    private const int ThanksIleWarpId = 2;
    private const int ThanksIleWarpFloor = 2099;
    private const int ThanksIleVillageFloor = 2000;
    private const int ThanksLarukaWarpId = 3;
    private const int ThanksLarukaWarpFloor = 2399;
    private const int ThanksLarukaVillageFloor = 2300;
    private const int ThanksSuoqiyaTeleportId = 4;
    private const int ThanksSuoqiyaFloor = 15005;
    private const int ThanksVinoFloor = 2100;
    private const int ThanksCaveTeleportId = 2;
    private const int ThanksCaveFloor = 52140;
    private const int ThanksYaliuteFloor = 2400;
    private const string ThanksBeaconItemName = "火鸡秘密据点信标";
    private const long ThanksTravelLandMs = 2000;
    /// <summary>发出后只等这一段时间看落点，到点就交给任务，不再补发。</summary>
    private const long ThanksTravelGiveUpMs = 12000;
    /// <summary>执行序最后一步：火鸡先驱者。</summary>
    private const int ThanksBossStep = 1;
    private const int ThanksBeaconItemId = 920506;
    private const int ThanksBossFloor = 31814;
    private const int ThanksMpLow = 50000;
    /// <summary>简单模式：每个号非绑定金币不低于这个数。不查魔池，也不补魔。</summary>
    private const long ThanksEasyGoldMin = 3000;
    private const long ThanksBossLineWaitMs = 1000;
    private const long ThanksBossLineSettleMs = 3000;
    private const long ThanksBeaconRetryMs = 2000;
    private const long ThanksBossReturnWaitMs = 2000;

    private const int ThanksDiffEasy = 0;
    private const int ThanksDiffHard = 1;
    private const int ThanksDiffNightmare = 2;

    private const int ThanksPhasePrep = 1;
    private const int ThanksPhaseHeal = 2;
    private const int ThanksPhaseMp = 3;
    private const int ThanksPhasePet = 4;
    private const int ThanksPhaseEscort = 5;
    private const int ThanksPhaseBossReturn = 6;
    private static bool _thanksActive;
    private static int _thanksDiff;
    private static bool _thanksDiffLoaded;
    private static int _thanksPhase;
    private static int _thanksRound;
    private static string _thanksNote = "";
    private static bool _thanksOwnsEscort;
    private static bool _thanksQueueSaved;
    private static bool _thanksPetChecked;
    private static bool _thanksPaused;
    private static bool _thanksSawForceQuit;
    private static bool _thanksPrevInBattle;
    private static long _thanksDefeatWatchAt;
    private static long _thanksWaitMs;
    private static long _thanksNoteAt;
    private static long _thanksPickAt;
    private static long _thanksBeaconAt;
    private static int _thanksTravelStep;
    private static long _thanksTravelAtMs;
    private static long _thanksTravelLandedMs;
    /// <summary>本轮已经发过传送的步骤。切图不再补发。</summary>
    private static int _thanksWarpSentMask;
    /// <summary>本轮这一步的传送等待已经结束，之后只走任务。</summary>
    private static int _thanksWarpReleasedMask;
    /// <summary>最后一步难度已经点过。这场战斗结束才停任务回城。</summary>
    private static bool _thanksBossMarked;
    private static long _thanksBossReturnAtMs;
    /// <summary>最后一步难度已经点过，下一扇小窗要点确定才会开战。</summary>
    private static bool _thanksBossNeedConfirm;
    private static long _thanksBossDiffPickMs;
    private static bool _thanksDirectBeacon;
    /// <summary>去打先驱者的信标已经用过。1 等进据点后再满 1 秒，2 取列表并切线，3 等切完。0 表示没有在等。</summary>
    private static int _thanksBossLineStep;
    private static long _thanksBossLineAt;
    /// <summary>第一次站上火鸡据点的时刻。从这一刻起再等 1 秒才取线路列表。</summary>
    private static long _thanksBossLineTick;
    private static long _thanksBossLineLogAt;
    private static int _thanksSavedIndex = -1;
    private static readonly List<EscortCandidate> _thanksSavedQueue = new List<EscortCandidate>();

    private const string ThanksDiffFileName = "SeqChapterThanksDiff.txt";
    private const string ThanksBossRecordFileName = "SeqChapterThanksBoss.txt";
    private const long ThanksWatchMs = 250;

    private static string ThanksDiffLabel()
    {
        EnsureThanksDiffLoaded();
        switch (_thanksDiff)
        {
            case ThanksDiffHard:
                return "困难";
            case ThanksDiffNightmare:
                return "噩梦";
            default:
                return "简单";
        }
    }

    private static int ThanksDiffPickIndex()
    {
        EnsureThanksDiffLoaded();
        if (_thanksDiff == ThanksDiffNightmare)
        {
            return 2;
        }

        return _thanksDiff == ThanksDiffHard ? 1 : 0;
    }

    private static string ThanksPhaseText()
    {
        switch (_thanksPhase)
        {
            case ThanksPhasePrep:
                return "准备法兰治疗";
            case ThanksPhaseHeal:
                return "医院回复";
            case ThanksPhaseMp:
                return "吃料理补魔";
            case ThanksPhasePet:
                return "检查宠物出战";
            case ThanksPhaseEscort:
                return (_escortPaused ? "护航已暂停" : ("护航任务#" + ThanksMissionId))
                       + " · " + ThanksDiffLabel();
            case ThanksPhaseBossReturn:
                return "先驱者打完，取信标";
            default:
                return "等待";
        }
    }

    private static void EnsureThanksDiffLoaded()
    {
        if (_thanksDiffLoaded)
        {
            return;
        }

        _thanksDiffLoaded = true;
        _thanksDiff = ThanksDiffEasy;
        try
        {
            EnsureLogPath();
            var dir = Path.GetDirectoryName(GetLogPath());
            if (string.IsNullOrEmpty(dir))
            {
                return;
            }

            var path = Path.Combine(dir, ThanksDiffFileName);
            if (!File.Exists(path))
            {
                return;
            }

            var text = (File.ReadAllText(path, Encoding.UTF8) ?? "").Trim();
            if (text.StartsWith("nightmare", StringComparison.OrdinalIgnoreCase) || text == "2" || text == "噩梦")
            {
                _thanksDiff = ThanksDiffNightmare;
            }
            else if (text.StartsWith("hard", StringComparison.OrdinalIgnoreCase) || text == "1" || text == "困难")
            {
                _thanksDiff = ThanksDiffHard;
            }
        }
        catch (Exception ex)
        {
            WriteLog("thanks diff load EX: " + RootMessage(ex));
        }
    }

    private static void SaveThanksDiff()
    {
        try
        {
            EnsureLogPath();
            var dir = Path.GetDirectoryName(GetLogPath());
            if (string.IsNullOrEmpty(dir))
            {
                return;
            }

            var token = _thanksDiff == ThanksDiffNightmare
                ? "nightmare"
                : (_thanksDiff == ThanksDiffHard ? "hard" : "easy");
            File.WriteAllText(Path.Combine(dir, ThanksDiffFileName), token, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            WriteLog("thanks diff save EX: " + RootMessage(ex));
        }
    }

    private static void CycleThanksDifficulty()
    {
        EnsureThanksDiffLoaded();
        _thanksDiff = (_thanksDiff + 1) % 3;
        SaveThanksDiff();
        var label = ThanksDiffLabel();
        Tip("感恩循环：难度" + label);
        WriteLog("thanks diff " + label);
        TryRebuildEscortTab();
    }

    private static void ToggleThanksLoop()
    {
        if (!EnableThanksLoop)
        {
            return;
        }

        if (_thanksPaused)
        {
            ResumeThanks();
            return;
        }

        if (_thanksActive)
        {
            StopThanks("已停止");
            return;
        }

        StartThanks();
    }

    private static void StartThanks()
    {
        if (IsInBattleNow())
        {
            Tip("感恩循环：战斗中不能启动");
            return;
        }

        if (_relicActive)
        {
            StopRelicLoop("已切换到感恩循环");
        }

        if (_illusionActive)
        {
            StopIllusionLoop("已切换到感恩循环");
        }

        if (_chongyangActive)
        {
            StopChongyang("已切换到感恩循环");
        }

        if (_halloweenActive)
        {
            StopHalloween("已切换到感恩循环");
        }

        if (!IsLocalCaptain())
        {
            Tip("感恩循环：只有队长可以发起");
            return;
        }

        if (_floraHealActive || _dojoRunActive || _dojoHellActive || _fullScriptActive || _brownActive || _petSplitActive || _hangNavActive || _sellStoneActive)
        {
            Tip("感恩循环：请先停掉治疗、百人或全套脚本");
            return;
        }

        EnsureThanksDiffLoaded();
        if (IsSuperAiModeAllowed(_battleMode) && !_superAiActive)
        {
            StartSuperAi();
        }

        EnsureOfficialAutoBattleOn("感恩循环", "感恩循环：已打开自动战斗");
        _thanksActive = true;
        _thanksRound = 0;
        _thanksNote = "";
        _thanksPaused = false;
        _thanksBossMarked = false;
        _thanksSawForceQuit = false;
        _thanksPrevInBattle = false;
        BeginThanksRound();
        WriteLog("thanks start mission=" + ThanksMissionId + " diff=" + ThanksDiffLabel());
        Tip("感恩循环已开启：" + ThanksDiffLabel() + "，护航#" + ThanksMissionId);
        TryRebuildEscortTab();
    }

    private static void BeginThanksRound()
    {
        _relicMpDone = false;
        _relicMpStep = 0;
        _relicMpPickId = 0;
        _relicMpWaitMs = 0;
        _relicMpWhOpenMs = 0;
        _relicMpWhTabDone = false;
        _thanksPetChecked = false;
        _thanksWaitMs = 0;
        _thanksBeaconAt = 0;
        _thanksTravelStep = 0;
        _thanksTravelAtMs = 0;
        _thanksTravelLandedMs = 0;
        _thanksWarpSentMask = 0;
        _thanksWarpReleasedMask = 0;
        _thanksBossMarked = false;
        _thanksBossNeedConfirm = false;
        _thanksBossDiffPickMs = 0;
        _thanksBossReturnAtMs = 0;
        ThanksClearBossLine();
        _thanksPhase = ThanksPhasePrep;
    }

    private static void StopThanks(string reason)
    {
        if (!_thanksActive)
        {
            Tip("感恩循环：未在运行");
            return;
        }

        var text = string.IsNullOrEmpty(reason) ? "已停止" : reason;
        _thanksActive = false;
        _thanksPhase = 0;
        _thanksNote = text;
        _thanksOwnsEscort = false;
        _thanksPaused = false;
        _thanksSawForceQuit = false;
        _thanksPrevInBattle = false;
        _thanksDefeatWatchAt = 0;
        _thanksBossMarked = false;
        _thanksBossNeedConfirm = false;
        _thanksBossDiffPickMs = 0;
        _thanksBossReturnAtMs = 0;
        ThanksClearBossLine();
        _thanksBeaconAt = 0;
        _thanksTravelStep = 0;
        _thanksTravelAtMs = 0;
        _thanksTravelLandedMs = 0;
        _thanksWarpSentMask = 0;
        _thanksWarpReleasedMask = 0;
        StopEscortAlertRing();
        if (_floraHealActive)
        {
            StopFloraHeal("感恩循环停止", false);
        }

        if (_escortActive)
        {
            CleanupEscortRuntime(true);
        }

        ThanksRestoreQueue();
        WriteLog("thanks stop " + text + " rounds=" + _thanksRound);
        Tip("感恩循环：" + text);
        TryRebuildEscortTab();
    }

    private static void TickThanksDefeatWatch()
    {
        if (!_thanksActive)
        {
            _thanksPrevInBattle = false;
            return;
        }

        var now = NowMs();
        if (now - _thanksDefeatWatchAt < ThanksWatchMs)
        {
            return;
        }

        _thanksDefeatWatchAt = now;
        var inBattle = false;
        try
        {
            inBattle = Convert.ToBoolean(GetStaticMember("BattleDataHolder", "IsInBattle") ?? false);
        }
        catch
        {
            // ignore
        }

        if (_thanksPaused)
        {
            _thanksPrevInBattle = inBattle;
            return;
        }

        if (inBattle && !_thanksPrevInBattle)
        {
            _thanksSawForceQuit = false;
            _thanksBossNeedConfirm = false;
        }

        if (inBattle && IsForceQuitBattleNow())
        {
            _thanksSawForceQuit = true;
        }

        var exiting = _thanksPrevInBattle && !inBattle;
        if (exiting && (_thanksSawForceQuit || IsForceQuitBattleNow()))
        {
            _thanksBossMarked = false;
            PauseThanksOnDefeat();
        }
        else if (exiting && _thanksBossMarked)
        {
            _thanksBossMarked = false;
            ScheduleThanksBossReturn();
        }

        _thanksPrevInBattle = inBattle;
    }

    private static void PauseThanksOnDefeat()
    {
        if (!_thanksActive || _thanksPaused)
        {
            _thanksSawForceQuit = false;
            return;
        }

        const string text = "战败已暂停，点继续感恩";
        _thanksPaused = true;
        _thanksSawForceQuit = false;
        _thanksBossMarked = false;
        _thanksBossNeedConfirm = false;
        _thanksBossDiffPickMs = 0;
        _thanksBossReturnAtMs = 0;
        ThanksClearBossLine();
        if (_thanksPhase == ThanksPhaseBossReturn)
        {
            _thanksPhase = ThanksPhaseEscort;
        }

        _thanksNote = text;
        AbortEscortTaskPathFully("thanks-defeat");
        WriteLog("thanks defeat pause phase=" + _thanksPhase);
        if (_escortActive && !_escortPaused)
        {
            PauseEscort("感恩循环：" + text, true);
        }
        else
        {
            Tip("感恩循环：" + text);
            StartEscortAlertRing();
        }

        TryRebuildEscortTab();
    }

    private static void ResumeThanks()
    {
        if (!_thanksPaused)
        {
            return;
        }

        if (_escortActive && _escortPaused && GetEscortTeamNum() < EscortTeamMinMembers)
        {
            Tip("队伍仍不足" + EscortTeamMinMembers + "人，请组好再继续");
            return;
        }

        StopEscortAlertRing();
        if (_escortActive && _escortPaused)
        {
            ResumeEscort();
        }

        if (_escortActive && _escortPaused)
        {
            return;
        }

        _thanksPaused = false;
        _thanksSawForceQuit = false;
        _thanksNote = "继续";
        Tip("感恩循环：继续");
        WriteLog("thanks resume phase=" + _thanksPhase);
        TryRebuildEscortTab();
    }

    private static void TickThanks()
    {
        if (!_thanksActive)
        {
            return;
        }

        var now = NowMs();
        if (_thanksBossLineStep != 0 && !_thanksPaused)
        {
            ThanksBossLineBlocking(now);
        }

        if (_thanksPaused)
        {
            if (string.IsNullOrEmpty(_thanksNote))
            {
                _thanksNote = "战败已暂停，点继续感恩";
            }

            return;
        }

        switch (_thanksPhase)
        {
            case ThanksPhasePrep:
                TickThanksPrep();
                break;
            case ThanksPhaseHeal:
                TickThanksHeal(now);
                break;
            case ThanksPhaseMp:
                TickRelicMp(now);
                break;
            case ThanksPhasePet:
                TickThanksPet(now);
                break;
            case ThanksPhaseEscort:
                if (_thanksDirectBeacon)
                {
                    TickThanksDirectBeacon(now);
                    break;
                }

                TickThanksEscort(now);
                break;
            case ThanksPhaseBossReturn:
                TickThanksBossReturn(now);
                break;
        }
    }

    private static void TickThanksPrep()
    {
        if (IsInBattleNow())
        {
            _thanksNote = "战斗中，等结束再治疗";
            return;
        }

        StartFloraHeal(false);
        if (!_floraHealActive)
        {
            StopThanks("法兰治疗未能启动");
            return;
        }

        _thanksPhase = ThanksPhaseHeal;
        _thanksNote = "第" + (_thanksRound + 1) + "轮 法兰治疗";
    }

    private static void TickThanksHeal(long now)
    {
        if (_floraHealActive)
        {
            _thanksNote = "法兰治疗 " + (_floraHealNote ?? "");
            return;
        }

        if (!_floraHealLastOk)
        {
            StopThanks("法兰治疗失败");
            return;
        }

        if (ThanksIsEasy())
        {
            string goldFail;
            if (!ThanksEasyGoldOk(out goldFail))
            {
                PauseThanksForGold(goldFail);
                return;
            }

            _relicMpDone = true;
            _thanksPhase = ThanksPhasePet;
            _thanksPetChecked = false;
            _thanksNote = "金币够，不补魔";
            WriteLog("thanks easy skip mp");
            return;
        }

        if (_relicMpDone)
        {
            _thanksPhase = ThanksPhasePet;
            _thanksPetChecked = false;
            _thanksNote = "治疗完成，检查宠物";
            return;
        }

        var uid = GetMainPlayerUidSafe();
        var mp = string.IsNullOrEmpty(uid) ? -1 : ReadMpPond(uid);
        if (mp < 0)
        {
            if (_thanksWaitMs == 0)
            {
                _thanksWaitMs = now;
            }

            if (now - _thanksWaitMs >= 3000)
            {
                StopThanks("读不到魔池");
            }
            else
            {
                _thanksNote = "等魔池读数";
            }

            return;
        }

        WriteLog("thanks mp after return " + mp);
        if (ThanksMpNeedsFood(mp))
        {
            _relicMpStep = 1;
            _relicMpWaitMs = now;
            _relicMpWhTabDone = false;
            _relicMpWhOpenMs = 0;
            _thanksWaitMs = 0;
            _thanksPhase = ThanksPhaseMp;
            _thanksNote = "魔池" + mp + "，吃料理";
            Tip("感恩循环：魔池" + mp + "，吃料理");
            return;
        }

        _relicMpDone = true;
        _thanksPhase = ThanksPhasePet;
        _thanksPetChecked = false;
        _thanksNote = "魔池" + mp + "，不用吃料理";
        WriteLog("thanks skip food mp=" + mp);
    }

    private static void TickThanksPet(long now)
    {
        if (!_thanksPetChecked)
        {
            TryEnsureHighestBattlePet("感恩循环");
            _thanksPetChecked = true;
            _thanksWaitMs = now;
            _thanksNote = "已检查出战，准备护航#" + ThanksMissionId;
            return;
        }

        if (now - _thanksWaitMs < 500)
        {
            return;
        }

        if (ThanksReadMissionStep() == ThanksSeventhStep)
        {
            _thanksDirectBeacon = true;
            _thanksPhase = ThanksPhaseEscort;
            _thanksBeaconAt = 0;
            _thanksNote = "第七步，使用" + ThanksBeaconItemName;
            Tip("感恩循环：第七步，直接使用信标");
            WriteLog("thanks step7 direct beacon");
            return;
        }

        TryStartThanksEscort();
    }

    private static void TickThanksDirectBeacon(long now)
    {
        if (ThanksHoldBeacon(now))
        {
            return;
        }

        _thanksDirectBeacon = false;
        _thanksNote = "已进入据点";
        TryStartThanksEscort();
    }

    /// <summary>困难和噩梦低于 50000 才吃。简单模式不走这里。</summary>
    private static bool ThanksMpNeedsFood(int mp)
    {
        return mp < ThanksMpLow;
    }

    private static bool ThanksIsEasy()
    {
        EnsureThanksDiffLoaded();
        return _thanksDiff == ThanksDiffEasy;
    }

    /// <summary>简单模式：在线每个号的非绑定金币都要不低于 3000。</summary>
    private static bool ThanksEasyGoldOk(out string fail)
    {
        fail = "";
        var uids = CollectTeamOrMultiUids();
        if (uids.Count == 0)
        {
            fail = "没有队员，无法检查金币";
            return false;
        }

        var fails = new List<string>();
        for (var i = 0; i < uids.Count; i++)
        {
            var uid = uids[i];
            if (string.IsNullOrEmpty(uid))
            {
                continue;
            }

            var gold = GetPlayerUnbindGold(uid);
            if (gold < ThanksEasyGoldMin)
            {
                fails.Add(FormatBaptismPlayerShort(uid) + " " + gold);
            }
        }

        if (fails.Count == 0)
        {
            WriteLog("thanks easy gold ok n=" + uids.Count + " min=" + ThanksEasyGoldMin);
            return true;
        }

        fail = "非绑定金币不足（需≥" + ThanksEasyGoldMin + "）：" + string.Join("；", fails.ToArray());
        return false;
    }

    private static void PauseThanksForGold(string detail)
    {
        var text = string.IsNullOrEmpty(detail) ? "非绑定金币不足，已暂停" : detail;
        if (!_thanksActive || _thanksPaused)
        {
            return;
        }

        _thanksPaused = true;
        _thanksNote = text;
        AbortEscortTaskPathFully("thanks-gold");
        WriteLog("thanks gold pause " + text);
        if (_escortActive && !_escortPaused)
        {
            PauseEscort("感恩循环：" + text, true);
        }
        else
        {
            Tip("感恩循环：" + text);
            StartEscortAlertRing();
        }

        TryRebuildEscortTab();
    }

    private static void ThanksArmBossLine(long now)
    {
        _thanksBossLineAt = now;
        _thanksBossLineTick = 0;
        _thanksBossLineLogAt = 0;
        _thanksBossLineStep = 1;
    }

    /// <summary>用完信标并进入据点后，等 1 秒再取线路列表，然后切 5 线。返回 true 表示还不能继续。</summary>
    private static bool ThanksBossLineBlocking(long now)
    {
        if (_thanksBossLineStep == 0)
        {
            return false;
        }

        AbortEscortTaskPathFully("thanks-boss-line");
        if (_thanksBossLineStep == 1)
        {
            if (!ThanksOnBossFloor())
            {
                if (now - _thanksBossLineAt >= 12000)
                {
                    _thanksBossLineStep = 0;
                    WriteLog("thanks line5 give up before floor");
                    return false;
                }

                _thanksNote = "用完信标，等进入据点";
                return true;
            }

            if (_thanksBossLineTick <= 0)
            {
                _thanksBossLineTick = now;
                WriteLog("thanks line5 floor, wait 1s for list");
            }

            if (now - _thanksBossLineTick < ThanksBossLineWaitMs)
            {
                _thanksNote = "等1秒再取线路";
                return true;
            }

            _thanksBossLineAt = now;
            _thanksBossLineLogAt = 0;
            _thanksBossLineStep = 2;
        }

        if (_thanksBossLineStep == 2)
        {
            bool sent;
            if (!TrySwitchFifthLine("感恩循环：切到5线", "thanks line5", out sent))
            {
                if (now - _thanksBossLineAt < 8000)
                {
                    if (_thanksBossLineLogAt == 0 || now - _thanksBossLineLogAt >= 1000)
                    {
                        _thanksBossLineLogAt = now;
                        int target;
                        int current;
                        var listed = TryRelicFifthLineId(out target, out current);
                        WriteLog("thanks line5 fetch list=" + listed + " cur=" + current + " target=" + target);
                    }

                    _thanksNote = "取线路列表";
                    return true;
                }

                _thanksBossLineStep = 0;
                WriteLog("thanks line5 give up");
                return false;
            }

            if (!sent)
            {
                _thanksBossLineStep = 0;
                _thanksNote = "已在5线";
                WriteLog("thanks line5 already");
                return false;
            }

            _thanksBossLineAt = now;
            _thanksBossLineStep = 3;
            _thanksNote = "切到5线";
            return true;
        }

        if (IsRelicOnFifthLine() || now - _thanksBossLineAt >= ThanksBossLineSettleMs)
        {
            _thanksBossLineStep = 0;
            WriteLog("thanks line5 ready on5=" + IsRelicOnFifthLine());
            return false;
        }

        _thanksNote = "等切到5线";
        return true;
    }

    /// <summary>切 5 线还没完成时，别点任务，也别再使用信标。</summary>
    private static bool ThanksBossLineDue(long now)
    {
        if (!_thanksActive || _thanksPaused || _thanksBossLineStep == 0)
        {
            return false;
        }

        return ThanksBossLineBlocking(now);
    }

    private static int ThanksReadMissionStep()
    {
        try
        {
            var mission = GetMissionDataById(ThanksMissionId);
            if (mission == null)
            {
                return -1;
            }

            return Convert.ToInt32(GetMember(mission, "missionStepNum") ?? -1);
        }
        catch (Exception ex)
        {
            WriteLog("thanks step EX " + RootMessage(ex));
            return -1;
        }
    }

    private static void TickThanksEscort(long now)
    {
        if (_thanksOwnsEscort && _escortActive)
        {
            if (_escortPaused)
            {
                _thanksNote = string.IsNullOrEmpty(_escortPauseReason)
                    ? "护航已暂停"
                    : _escortPauseReason;
            }
            else if (now - _thanksNoteAt >= 500 && !ThanksTravelStep(GetEscortMissionStepNum()))
            {
                _thanksNoteAt = now;
                var marked = _thanksBossMarked ? " · 已选难度" : "";
                _thanksNote = "护航#" + ThanksMissionId + " " + GetEscortMissionTitleWithStep() + marked;
            }

            return;
        }

        if (_thanksPhase != ThanksPhaseEscort)
        {
            return;
        }

        StopThanks("护航已停止");
    }

    /// <summary>赶路或用信标时先别点任务。落地后再等 2 秒交给官方导航。</summary>
    private static bool ThanksTravelDue(long now)
    {
        if (!_thanksActive || !_thanksOwnsEscort || _escortMissionId != ThanksMissionId || _thanksPaused)
        {
            return false;
        }

        var step = GetEscortMissionStepNum();
        if (!ThanksTravelStep(step))
        {
            return false;
        }

        if (step == ThanksBeaconStep)
        {
            return ThanksHoldBeacon(now);
        }

        if (_thanksTravelStep != step && !ThanksWarpReleased(step))
        {
            _thanksTravelLandedMs = 0;
        }

        _thanksTravelStep = step;
        return ThanksHoldWarp(now, step);
    }

    private static bool ThanksTravelStep(int step)
    {
        return step == ThanksIleStep || step == ThanksVinoStep || step == ThanksLarukaStep
               || step == ThanksYaliuteStep || step == ThanksBeaconStep;
    }

    private static bool ThanksHoldBeacon(long now)
    {
        if (ThanksBossLineBlocking(now))
        {
            return true;
        }

        if (ThanksOnBossFloor())
        {
            return false;
        }

        _thanksNote = "使用" + ThanksBeaconItemName;
        AbortEscortTaskPathFully("thanks-beacon");
        if (IsInBattleNow() || now - _thanksBeaconAt < ThanksBeaconRetryMs)
        {
            return true;
        }

        _thanksBeaconAt = now;
        var uid = GetMainPlayerUidSafe();
        if (string.IsNullOrEmpty(uid) || !TryUseMemoryItem(uid, ThanksBeaconItemName, true))
        {
            _thanksNote = "背包没有" + ThanksBeaconItemName;
            WriteLog("thanks beacon missing uid=" + (uid ?? ""));
            return true;
        }

        ThanksArmBossLine(now);
        WriteLog("thanks beacon use name=" + ThanksBeaconItemName);
        Tip("感恩循环：使用" + ThanksBeaconItemName);
        return true;
    }

    private static bool ThanksHoldWarp(long now, int step)
    {
        int floor;
        string floorName;
        int mapResId;
        var known = TryGetCurrentMapInfo(out floor, out floorName, out mapResId);
        if (ThanksWarpReleased(step))
        {
            return false;
        }

        if (ThanksWarpSent(step))
        {
            return ThanksHoldWarpAfterSend(now, step, known, floor, floorName);
        }

        if (known && ThanksWarpReady(step, floor, floorName))
        {
            ThanksMarkWarpReleased(step);
            return false;
        }

        if (IsInBattleNow())
        {
            _thanksNote = "战斗中，等结束再传送";
            return true;
        }

        AbortEscortTaskPathFully("thanks-warp");
        var village = step == ThanksIleStep || step == ThanksLarukaStep;
        var id = ThanksWarpId(step);
        var ok = village ? TrySendVillageWarp(id) : TrySendHangupTeleport(id);
        ThanksMarkWarpSent(step);
        _thanksTravelAtMs = now;
        _thanksTravelLandedMs = 0;
        if (!ok)
        {
            _thanksNote = ThanksWarpNote(step) + "没发出";
            WriteLog("thanks warp fail once step=" + step + " id=" + id);
            return true;
        }

        _thanksNote = ThanksWarpNote(step);
        Tip("感恩循环：" + _thanksNote);
        WriteLog("thanks warp once step=" + step + " id=" + id + " village=" + village);
        return true;
    }

    /// <summary>这一步已经发过。只等落点和 2 秒，切图也不再传。</summary>
    private static bool ThanksHoldWarpAfterSend(long now, int step, bool known, int floor, string floorName)
    {
        if (_thanksTravelLandedMs <= 0)
        {
            if (known && ThanksWarpReady(step, floor, floorName))
            {
                _thanksTravelLandedMs = now;
            }
            else if (_thanksTravelAtMs > 0 && now - _thanksTravelAtMs >= ThanksTravelGiveUpMs)
            {
                ThanksMarkWarpReleased(step);
                WriteLog("thanks warp give up step=" + step);
                return false;
            }
            else
            {
                AbortEscortTaskPathFully("thanks-warp-wait");
                _thanksNote = ThanksWarpNote(step);
                return true;
            }
        }

        if (now - _thanksTravelLandedMs < ThanksTravelLandMs)
        {
            AbortEscortTaskPathFully("thanks-warp-landed");
            _thanksNote = "已传送，2秒后点任务";
            return true;
        }

        ThanksMarkWarpReleased(step);
        return false;
    }

    private static int ThanksWarpBit(int step)
    {
        return step >= 0 && step < 30 ? 1 << step : 0;
    }

    private static bool ThanksWarpSent(int step)
    {
        var bit = ThanksWarpBit(step);
        return bit != 0 && (_thanksWarpSentMask & bit) != 0;
    }

    private static bool ThanksWarpReleased(int step)
    {
        var bit = ThanksWarpBit(step);
        return bit != 0 && (_thanksWarpReleasedMask & bit) != 0;
    }

    private static void ThanksMarkWarpSent(int step)
    {
        _thanksWarpSentMask |= ThanksWarpBit(step);
    }

    private static void ThanksMarkWarpReleased(int step)
    {
        var bit = ThanksWarpBit(step);
        _thanksWarpSentMask |= bit;
        _thanksWarpReleasedMask |= bit;
    }

    private static int ThanksWarpId(int step)
    {
        if (step == ThanksIleStep)
        {
            return ThanksIleWarpId;
        }

        if (step == ThanksLarukaStep)
        {
            return ThanksLarukaWarpId;
        }

        return step == ThanksVinoStep ? ThanksSuoqiyaTeleportId : ThanksCaveTeleportId;
    }

    private static string ThanksWarpNote(int step)
    {
        if (step == ThanksIleStep)
        {
            return "村庄传送伊尔村";
        }

        if (step == ThanksLarukaStep)
        {
            return "村庄传送圣拉鲁卡村";
        }

        return step == ThanksVinoStep ? "挂机传送索奇亚海底洞窟" : "挂机传送奇怪的洞窟怪";
    }

    private static bool ThanksWarpReady(int step, int floor, string floorName)
    {
        var name = floorName ?? "";
        if (step == ThanksIleStep)
        {
            return floor == ThanksIleWarpFloor || floor == ThanksIleVillageFloor
                   || name.IndexOf("伊尔", StringComparison.Ordinal) >= 0;
        }

        if (step == ThanksLarukaStep)
        {
            return floor == ThanksLarukaWarpFloor || floor == ThanksLarukaVillageFloor
                   || name.IndexOf("圣拉鲁卡", StringComparison.Ordinal) >= 0;
        }

        if (step == ThanksVinoStep)
        {
            return floor == ThanksSuoqiyaFloor || floor == ThanksVinoFloor
                   || name.IndexOf("维诺亚", StringComparison.Ordinal) >= 0
                   || name.IndexOf("索奇亚海底", StringComparison.Ordinal) >= 0;
        }

        return floor == ThanksCaveFloor || floor == ThanksYaliuteFloor
               || name.IndexOf("亚留特", StringComparison.Ordinal) >= 0
               || name.IndexOf("奇怪的洞窟", StringComparison.Ordinal) >= 0;
    }

    private static bool TryStartThanksEscort()
    {
        string why;
        if (!TryThanksMissionReady(out why))
        {
            _thanksNote = why;
            return false;
        }

        if (!_thanksQueueSaved)
        {
            _thanksSavedQueue.Clear();
            for (var i = 0; i < _escortQueue.Count; i++)
            {
                _thanksSavedQueue.Add(_escortQueue[i]);
            }

            _thanksSavedIndex = _escortQueueIndex;
            _thanksQueueSaved = true;
        }

        if (_escortActive)
        {
            CleanupEscortRuntime(true);
        }

        _escortQueue.Clear();
        _escortQueue.Add(new EscortCandidate
        {
            Id = ThanksMissionId,
            Title = why,
            Status = "感恩"
        });
        _thanksOwnsEscort = true;
        _thanksPhase = ThanksPhaseEscort;
        try
        {
            StartEscortQueue();
        }
        catch (Exception ex)
        {
            WriteLog("thanks escort EX " + RootMessage(ex));
            StopThanks("护航启动失败");
            return false;
        }

        if (_thanksPhase != ThanksPhaseEscort)
        {
            return true;
        }

        if (!_escortActive)
        {
            StopThanks("护航未能启动");
            return false;
        }

        _thanksNote = "开始护航#" + ThanksMissionId;
        WriteLog("thanks escort start id=" + ThanksMissionId + " diff=" + ThanksDiffLabel());
        return true;
    }

    private static bool TryThanksMissionReady(out string titleOrWhy)
    {
        titleOrWhy = "";
        try
        {
            var mission = GetMissionDataById(ThanksMissionId);
            if (mission == null)
            {
                titleOrWhy = "找不到任务#" + ThanksMissionId + "，等待接取";
                return false;
            }

            var st = Convert.ToString(GetMember(mission, "taskstatus") ?? "") ?? "";
            if (st.EndsWith("Ended", StringComparison.Ordinal) || st == "2")
            {
                titleOrWhy = "任务#" + ThanksMissionId + "已结束，等待可接";
                return false;
            }

            var title = Convert.ToString(GetMember(mission, "title") ?? "") ?? "";
            titleOrWhy = string.IsNullOrEmpty(title) ? ("#" + ThanksMissionId) : title;
            return true;
        }
        catch (Exception ex)
        {
            titleOrWhy = "读任务失败";
            WriteLog("thanks mission EX " + RootMessage(ex));
            return false;
        }
    }

    private static void ScheduleThanksBossReturn()
    {
        if (!_thanksActive || _thanksPaused)
        {
            return;
        }

        AbortEscortTaskPathFully("thanks-boss-done");
        _thanksBossNeedConfirm = false;
        _thanksBossReturnAtMs = NowMs() + ThanksBossReturnWaitMs;
        _thanksPhase = ThanksPhaseBossReturn;
        if (_escortActive)
        {
            CleanupEscortRuntime(true);
        }

        _thanksOwnsEscort = false;
        Tip("感恩循环：先驱者打完，准备回城");
        WriteLog("thanks boss done, return in 2s");
        TryRebuildEscortTab();
    }

    private static void ThanksClearBossLine()
    {
        _thanksDirectBeacon = false;
        _thanksBossLineStep = 0;
        _thanksBossLineAt = 0;
        _thanksBossLineTick = 0;
        _thanksBossLineLogAt = 0;
    }

    private static void TickThanksBossReturn(long now)
    {
        if (IsInBattleNow())
        {
            _thanksNote = "先驱者战斗中";
            return;
        }

        if (now < _thanksBossReturnAtMs)
        {
            _thanksNote = "先驱者打完，等回城";
            return;
        }

        _thanksRound++;
        BeginThanksRound();
        WriteLog("thanks next round " + _thanksRound);
    }

    private static void ThanksRestoreQueue()
    {
        if (!_thanksQueueSaved)
        {
            return;
        }

        _escortQueue.Clear();
        for (var i = 0; i < _thanksSavedQueue.Count; i++)
        {
            _escortQueue.Add(_thanksSavedQueue[i]);
        }

        _escortQueueIndex = _thanksSavedIndex;
        _thanksSavedQueue.Clear();
        _thanksSavedIndex = -1;
        _thanksQueueSaved = false;
        _thanksOwnsEscort = false;
    }

    private static bool ThanksOnBossFloor()
    {
        int floor;
        string floorName;
        int mapResId;
        return TryGetCurrentMapInfo(out floor, out floorName, out mapResId) && floor == ThanksBossFloor;
    }

    /// <summary>
    /// 任务 124 的指定对话。第一步选一，第六步选二，最后一步按难度选一/二/三。
    /// 点到第三项时追加记录。点过最后一步之后，出战斗由战败监视停任务回城。
    /// </summary>
    private static bool TryPickThanksOption(Array buttonData, out int pickValue, out string pickName)
    {
        pickValue = -1;
        pickName = null;
        if (!_thanksActive || buttonData == null)
        {
            return false;
        }

        if (!_thanksOwnsEscort || _escortMissionId != ThanksMissionId)
        {
            return false;
        }

        var step = GetEscortMissionStepNum();
        int want;
        if (step == ThanksAcceptStep)
        {
            want = 0;
        }
        else if (step == ThanksCraftStep)
        {
            want = 1;
        }
        else if (step == ThanksBossStep && ThanksOnBossFloor())
        {
            want = ThanksDiffPickIndex();
        }
        else
        {
            _thanksBossNeedConfirm = false;
            return false;
        }

        if (_thanksBossNeedConfirm)
        {
            if (NowMs() - _thanksBossDiffPickMs >= 400
                && TryPickThanksBossConfirm(buttonData, out pickValue, out pickName))
            {
                _thanksBossNeedConfirm = false;
                _thanksPickAt = NowMs();
                WriteLog("thanks boss confirm pick=" + pickName + " v=" + pickValue);
                Tip("感恩循环：已点确定");
                return true;
            }

            return true;
        }

        if (NowMs() - _thanksPickAt < 800)
        {
            return true;
        }

        var values = new List<int>();
        var names = new List<string>();
        for (var i = 0; i < buttonData.Length && i < 9; i++)
        {
            var btn = buttonData.GetValue(i);
            if (btn == null)
            {
                continue;
            }

            var name = (Convert.ToString(GetMember(btn, "name") ?? "") ?? "").Trim();
            var value = Convert.ToInt32(GetMember(btn, "value") ?? -1);
            if (string.IsNullOrEmpty(name) || value < 0
                || IsDialogueCancelName(name) || IsDialogueNextName(name) || IsDialogueSendName(name))
            {
                continue;
            }

            values.Add(value);
            names.Add(name);
        }

        if (values.Count == 0)
        {
            return false;
        }

        var idx = want < values.Count ? want : values.Count - 1;
        pickValue = values[idx];
        pickName = names[idx];
        _thanksPickAt = NowMs();
        if (step == ThanksBossStep)
        {
            _thanksBossMarked = true;
            _thanksBossNeedConfirm = true;
            _thanksBossDiffPickMs = NowMs();
            var recorded = idx == 2;
            if (recorded)
            {
                AppendThanksBossRecord(pickName, pickValue);
            }

            WriteLog("thanks boss " + ThanksDiffLabel()
                     + " pick=" + pickName + " v=" + pickValue
                     + " idx=" + idx + "/" + values.Count
                     + (recorded ? " recorded" : " marked"));
            Tip(recorded
                ? "感恩循环：已选噩梦并记录"
                : ("感恩循环：已选" + ThanksDiffLabel()));
        }
        else
        {
            WriteLog("thanks step=" + step + " pick=" + pickName + " v=" + pickValue + " idx=" + idx);
        }

        return true;
    }

    /// <summary>选完难度后，对话窗里的确定。</summary>
    private static bool TryPickThanksBossConfirm(Array buttonData, out int pickValue, out string pickName)
    {
        pickValue = -1;
        pickName = null;
        if (buttonData == null)
        {
            return false;
        }

        for (var i = 0; i < buttonData.Length && i < 9; i++)
        {
            var btn = buttonData.GetValue(i);
            if (btn == null)
            {
                continue;
            }

            var name = (Convert.ToString(GetMember(btn, "name") ?? "") ?? "").Trim();
            var value = Convert.ToInt32(GetMember(btn, "value") ?? -1);
            if (string.IsNullOrEmpty(name) || value < 0 || IsDialogueCancelName(name))
            {
                continue;
            }

            if (IsDialogueSendName(name) || name.IndexOf("确定", StringComparison.Ordinal) >= 0)
            {
                pickValue = value;
                pickName = name;
                return true;
            }
        }

        return false;
    }

    /// <summary>难度点过之后，对话关了就点小窗确定。</summary>
    private static bool TryConfirmThanksBossPopup()
    {
        if (!_thanksBossNeedConfirm || NowMs() - _thanksBossDiffPickMs < 400)
        {
            return false;
        }

        if (IsDialoguePanelOpen())
        {
            return false;
        }

        if (!TryConfirmMessageBoxPanel() && !TryClickWindowsMessageOkOnly())
        {
            return false;
        }

        _thanksBossNeedConfirm = false;
        _lastDialogueClickMs = NowMs();
        WriteLog("thanks boss confirm box");
        Tip("感恩循环：已点确定");
        return true;
    }

    private static void AppendThanksBossRecord(string pickName, int pickValue)
    {
        try
        {
            EnsureLogPath();
            var dir = Path.GetDirectoryName(GetLogPath());
            if (string.IsNullOrEmpty(dir))
            {
                return;
            }

            var line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                       + " 任务124 最后一步选三 " + (pickName ?? "")
                       + " v=" + pickValue
                       + Environment.NewLine;
            File.AppendAllText(Path.Combine(dir, ThanksBossRecordFileName), line, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            WriteLog("thanks boss record EX: " + RootMessage(ex));
        }
    }
}
