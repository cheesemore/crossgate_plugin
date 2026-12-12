using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

/// <summary>
/// 万圣之夜（任务 123）。新脚本，不走重阳的洞窟、丢蘑菇和切线。
/// 每轮法兰治疗，魔池低于 50000 才吃料理，然后检查宠物，再按当前步骤点官方任务。
/// 步骤由任务条件自己跳：领三村糖果 → 内心世界打鬼魂 → 买南瓜合成南瓜头 → 亚诺曼城做手电筒 → 史莱姆临时住所打巫师的爸爸。
/// 对话里点了简单或困难才记下首领战开始。这场战斗结束才等 1 秒回城，再从补血和查料理重新开始。最后一个首领两种难度：简单点第一项，困难点第二项。只在这一步、人已经在临时住所时改对话，选完再点一次确定。
/// 去亚留特找夏金：先挂机传送奇怪的洞窟，过 1 秒走出洞，再到芙蕾雅村口，进村后才点任务。
/// 去伊尔村找克尼卡托：先挂机传送哈巴鲁洞穴，过 1 秒再点任务。
/// 圣拉鲁卡村用糖：人到村里后使用背包里任意一颗糖果。用完先回城点1，再挂机传送内心，然后才点任务。
/// 步骤 21 打鬼魂不再挂机传送。
/// 启动和每轮重开前，在线队员非绑金币都要大于 10000，否则不启动。每轮治疗前丢掉绿头盔、锥形水晶，以及名字里带杰克的道具。手电筒 40302 不在这里丢，到达指定地图后再丢，丢完重新点任务。
/// 战败暂停，点继续万圣再跑。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int HalloweenMissionId = 123;
    /// <summary>巫师的爸爸。执行序 StepID=5。</summary>
    private const int HalloweenBossStep = 5;
    /// <summary>领三颗糖。打完王回到这一步。</summary>
    private const int HalloweenStartStep = 26;
    /// <summary>史莱姆的临时住所。寻路第一点。</summary>
    private const int HalloweenBossFloor = 32046;
    private const int HalloweenMpLow = 50000;
    /// <summary>启动和每轮重开：每人非绑金币必须大于这个数。</summary>
    private const long HalloweenUnbindGoldMin = 10000;
    private const int HalloweenGreenHelmetItemId = 18195;
    /// <summary>手电筒。未鉴定名是「工具？」。只在到达下面这张图时按编号丢。</summary>
    private const int HalloweenFlashlightItemId = 40302;
    /// <summary>到达地图 30010 才丢手电筒。</summary>
    private const int HalloweenFlashlightDropFloor = 30010;
    /// <summary>回城点1。法兰 1000 (141,148)。SendMenu(3,"1")。</summary>
    private const int HalloweenRecord1Floor = 1000;
    private const int HalloweenRecord1X = 141;
    private const int HalloweenRecord1Y = 148;
    /// <summary>进战单位名。对话 NPC 仍是巫师的爸爸。</summary>
    private const string HalloweenBossName = "腐烂南瓜";
    /// <summary>亚留特村村长家找万圣夏金。执行序 StepID=25。</summary>
    private const int HalloweenYaliuteStep = 25;
    /// <summary>伊尔村村长家找万圣克尼卡托。执行序 StepID=24。</summary>
    private const int HalloweenIleStep = 24;
    /// <summary>圣拉鲁卡村使用任意一颗糖果。执行序 StepID=22。</summary>
    private const int HalloweenCandyStep = 22;
    /// <summary>打败鬼魂。执行序 StepID=21。这一步不传送。</summary>
    private const int HalloweenGhostStep = 21;
    /// <summary>挂机传送 Id=7「内心」，30-40 级。落点 floor=30192。</summary>
    private const int HalloweenInnerTeleportId = 7;
    private const int HalloweenInnerFloor = 30192;
    private const int HalloweenYaliuteFloor = 2400;
    private const int HalloweenYaliuteHouseFloor = 2412;
    private const int HalloweenIleFloor = 2000;
    private const int HalloweenIleHouseFloor = 2012;
    private const int HalloweenLarukaFloor = 2300;
    private const int HalloweenCandyXia = 920455;
    private const int HalloweenCandyKeni = 920454;
    private const int HalloweenCandySaba = 920453;

    private const int HalloweenPhasePrep = 1;
    private const int HalloweenPhaseHeal = 2;
    private const int HalloweenPhaseMp = 3;
    private const int HalloweenPhasePet = 4;
    private const int HalloweenPhaseEscort = 5;
    private const int HalloweenPhaseGap = 6;
    /// <summary>首领打完：等 1 秒再回城，然后重新补血、查料理。</summary>
    private const int HalloweenPhaseBossReturn = 7;

    private static bool _halloweenActive;
    private static bool _halloweenHard;
    private static int _halloweenPhase;
    private static int _halloweenRound;
    private static string _halloweenNote = "";
    private static bool _halloweenOwnsEscort;
    private static bool _halloweenQueueSaved;
    private static bool _halloweenPetChecked;
    private static bool _halloweenPaused;
    private static bool _halloweenSawForceQuit;
    private static bool _halloweenPrevInBattle;
    private static long _halloweenDefeatWatchAt;
    private static int _halloweenCachedStep = int.MinValue;
    private static long _halloweenCachedStepAt;
    private static long _halloweenBossLineCheckAt;
    private static long _halloweenNoteAt;
    private const long HalloweenWatchMs = 250;
    private static long _halloweenGapUntilMs;
    private static long _halloweenWaitMs;
    private static int _halloweenSavedIndex = -1;
    private static readonly List<EscortCandidate> _halloweenSavedQueue = new List<EscortCandidate>();

    /// <summary>万圣脚本开着时：腐烂南瓜这场写集火锚点，出手交给自动或 VIP。</summary>
    private static bool _superAiHalloweenMode;
    private static int _halloweenAoeTipBattle = -1;
    /// <summary>难度已经点过，下一扇窗要点确定。</summary>
    private static bool _halloweenBossNeedConfirm;
    private static long _halloweenBossDiffPickMs;
    /// <summary>这一次进巫师的爸爸地图已经尝试过切二线。</summary>
    private static bool _halloweenBossLineTried;
    private static long _halloweenBossLineWaitMs;
    private static int _halloweenTravelStep;
    private static bool _halloweenTravelSent;
    private static long _halloweenTravelAtMs;
    private static long _halloweenTravelLandedMs;
    private static bool _halloweenIleNavReady;
    private static bool _halloweenCandyUsed;
    private static int _halloweenCandyTries;
    /// <summary>0 还没走回城；1 等回城点1；2 等内心。</summary>
    private static int _halloweenCandyPhase;
    /// <summary>每一轮治疗前丢绿头盔、锥形水晶、杰克和手电筒。</summary>
    private static bool _halloweenNeedDrop;
    private static long _halloweenDropNextMs;
    private static string _halloweenDropLastKey = "";
    private static int _halloweenDropLastFails;
    private static readonly HashSet<string> _halloweenDropSkip = new HashSet<string>();
    /// <summary>0 这趟还没丢；1 正在丢手电筒；2 丢完并已重新点任务。</summary>
    private static int _halloweenFlashDropPhase;
    private static long _halloweenFlashDropNextMs;
    private static string _halloweenFlashDropLastKey = "";
    private static int _halloweenFlashDropLastFails;
    private static readonly HashSet<string> _halloweenFlashDropSkip = new HashSet<string>();
    /// <summary>对话里已经点了简单或困难。之后这场战斗结束，才算首领打完。</summary>
    private static bool _halloweenBossFight;
    /// <summary>腐烂南瓜这场里见过我方人物全倒。出战时暂停，不传送。</summary>
    private static bool _halloweenPumpkinWiped;
    private static long _halloweenBossReturnAtMs;

    private static string HalloweenPhaseText()
    {
        switch (_halloweenPhase)
        {
            case HalloweenPhasePrep:
                return "准备法兰治疗";
            case HalloweenPhaseHeal:
                return "医院回复";
            case HalloweenPhaseMp:
                return "吃料理补魔";
            case HalloweenPhasePet:
                return "检查宠物出战";
            case HalloweenPhaseEscort:
                return (_escortPaused ? "护航已暂停" : ("护航任务#" + HalloweenMissionId))
                       + " · " + (_halloweenHard ? "困难" : "简单");
            case HalloweenPhaseGap:
                return "下一轮前停留";
            case HalloweenPhaseBossReturn:
                return "首领打完，等回城";
            default:
                return "等待";
        }
    }

    private static bool _halloweenHardLoaded;
    private const string HalloweenHardFileName = "SeqChapterHalloweenHard.txt";
    /// <summary>万圣战栗抽蓝的默认。本机和自用 true；融合版、高阶版打包时改成 false。</summary>
    private const bool EnableHalloweenDrainDefault = true;
    private static bool _halloweenDrainOn = EnableHalloweenDrainDefault;
    private static bool _halloweenDrainLoaded;
    private const string HalloweenDrainFileName = "SeqChapterHalloweenDrain.txt";

    private static void EnsureHalloweenHardLoaded()
    {
        if (_halloweenHardLoaded)
        {
            return;
        }

        _halloweenHardLoaded = true;
        _halloweenHard = false;
        try
        {
            EnsureLogPath();
            var dir = Path.GetDirectoryName(GetLogPath());
            if (string.IsNullOrEmpty(dir))
            {
                return;
            }

            var path = Path.Combine(dir, HalloweenHardFileName);
            if (!File.Exists(path))
            {
                return;
            }

            var text = (File.ReadAllText(path, Encoding.UTF8) ?? "").Trim();
            _halloweenHard = text.StartsWith("hard", StringComparison.OrdinalIgnoreCase)
                             || text == "1"
                             || text == "困难";
        }
        catch (Exception ex)
        {
            WriteLog("halloween hard load EX: " + RootMessage(ex));
        }
    }

    private static void SaveHalloweenHard()
    {
        try
        {
            EnsureLogPath();
            var dir = Path.GetDirectoryName(GetLogPath());
            if (string.IsNullOrEmpty(dir))
            {
                return;
            }

            File.WriteAllText(
                Path.Combine(dir, HalloweenHardFileName),
                _halloweenHard ? "hard" : "easy",
                new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            WriteLog("halloween hard save EX: " + RootMessage(ex));
        }
    }

    private static void EnsureHalloweenDrainLoaded()
    {
        if (_halloweenDrainLoaded)
        {
            return;
        }

        _halloweenDrainLoaded = true;
        try
        {
            EnsureLogPath();
            var dir = Path.GetDirectoryName(GetLogPath());
            if (string.IsNullOrEmpty(dir))
            {
                return;
            }

            var path = Path.Combine(dir, HalloweenDrainFileName);
            if (!File.Exists(path))
            {
                return;
            }

            var text = (File.ReadAllText(path, Encoding.UTF8) ?? "").Trim();
            if (text == "1" || text.Equals("on", StringComparison.OrdinalIgnoreCase)
                || text.Equals("true", StringComparison.OrdinalIgnoreCase) || text == "开")
            {
                _halloweenDrainOn = true;
            }
            else if (text == "0" || text.Equals("off", StringComparison.OrdinalIgnoreCase)
                     || text.Equals("false", StringComparison.OrdinalIgnoreCase) || text == "关")
            {
                _halloweenDrainOn = false;
            }
        }
        catch (Exception ex)
        {
            WriteLog("halloween drain load EX: " + RootMessage(ex));
        }
    }

    private static void SaveHalloweenDrain()
    {
        try
        {
            EnsureLogPath();
            var dir = Path.GetDirectoryName(GetLogPath());
            if (string.IsNullOrEmpty(dir))
            {
                return;
            }

            File.WriteAllText(
                Path.Combine(dir, HalloweenDrainFileName),
                _halloweenDrainOn ? "1" : "0",
                new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            WriteLog("halloween drain save EX: " + RootMessage(ex));
        }
    }

    private static void ToggleHalloweenDrain()
    {
        EnsureHalloweenDrainLoaded();
        _halloweenDrainOn = !_halloweenDrainOn;
        SaveHalloweenDrain();
        Tip(_halloweenDrainOn ? "万圣战栗抽蓝已开启" : "万圣战栗抽蓝已关闭");
        WriteLog("halloween drain enabled=" + _halloweenDrainOn);
    }

    private static bool HalloweenDrainEnabled()
    {
        EnsureHalloweenDrainLoaded();
        return _halloweenDrainOn;
    }

    private static void ToggleHalloweenHard()
    {
        EnsureHalloweenHardLoaded();
        _halloweenHard = !_halloweenHard;
        SaveHalloweenHard();
        Tip(_halloweenHard ? "万圣：困难（打王选第二项）" : "万圣：简单（打王选第一项）");
        TryRebuildEscortTab();
    }

    /// <summary>临时住所打巫师的爸爸时，简单点第一个非取消选项，困难点第二个。</summary>
    private static bool TryPickHalloweenBossOption(Array buttonData, out int pickValue, out string pickName)
    {
        pickValue = -1;
        pickName = null;
        EnsureHalloweenHardLoaded();
        if (!IsHalloweenBossDialog() || buttonData == null)
        {
            _halloweenBossNeedConfirm = false;
            return false;
        }

        if (HalloweenBossLineBlocksClick())
        {
            return true;
        }

        if (_halloweenBossNeedConfirm && TryPickHalloweenBossConfirm(buttonData, out pickValue, out pickName))
        {
            _halloweenBossNeedConfirm = false;
            WriteLog("halloween boss confirm pick=" + pickName + " v=" + pickValue);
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

        var idx = _halloweenHard && values.Count >= 2 ? 1 : 0;
        pickValue = values[idx];
        pickName = names[idx];
        _halloweenBossNeedConfirm = true;
        _halloweenBossDiffPickMs = NowMs();
        _halloweenBossFight = true;
        WriteLog("halloween boss " + (_halloweenHard ? "hard" : "easy")
                 + " pick=" + pickName + " v=" + pickValue + " n=" + values.Count
                 + " marked");
        return true;
    }

    /// <summary>选完简单或困难后，弹窗里的确定。</summary>
    private static bool TryPickHalloweenBossConfirm(Array buttonData, out int pickValue, out string pickName)
    {
        pickValue = -1;
        pickName = null;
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

    /// <summary>难度点过之后，对话关了就点 MessageBox 的确定。</summary>
    private static bool TryConfirmHalloweenBossPopup()
    {
        if (!_halloweenBossNeedConfirm || NowMs() - _halloweenBossDiffPickMs < 400)
        {
            return false;
        }

        if (IsDialoguePanelOpen())
        {
            return false;
        }

        if (!TryConfirmMessageBoxPanel())
        {
            return false;
        }

        _halloweenBossNeedConfirm = false;
        _lastDialogueClickMs = NowMs();
        WriteLog("halloween boss confirm box");
        Tip("万圣活动：已点确定");
        return true;
    }

    private static bool IsHalloweenBossDialog()
    {
        if (!_halloweenActive || !_halloweenOwnsEscort || _escortMissionId != HalloweenMissionId)
        {
            return false;
        }

        if (GetEscortMissionStepNum() != HalloweenBossStep)
        {
            return false;
        }

        int floor;
        string floorName;
        int mapId;
        if (!TryGetCurrentMapInfo(out floor, out floorName, out mapId))
        {
            return false;
        }

        if (floor == HalloweenBossFloor)
        {
            return true;
        }

        return !string.IsNullOrEmpty(floorName)
               && (floorName.IndexOf("临时住所", StringComparison.Ordinal) >= 0
                   || floorName.IndexOf("巫师的爸爸", StringComparison.Ordinal) >= 0);
    }

    private static void ToggleHalloween()
    {
        Tip("万圣活动已下架");
    }

    private static void StartHalloween()
    {
        if (IsInBattleNow())
        {
            Tip("万圣活动：战斗中不能启动");
            return;
        }

        if (_relicActive)
        {
            StopRelicLoop("已切换到万圣活动");
        }

        if (_illusionActive)
        {
            StopIllusionLoop("已切换到万圣活动");
        }

        if (_chongyangActive)
        {
            StopChongyang("已切换到万圣活动");
        }

        if (!IsLocalCaptain())
        {
            Tip("万圣活动：只有队长可以发起");
            return;
        }

        string goldFail;
        if (!HalloweenTeamUnbindGoldOk(out goldFail))
        {
            Tip("万圣活动：" + goldFail);
            WriteLog("halloween gold fail " + goldFail);
            return;
        }

        if (_floraHealActive || _dojoRunActive || _dojoHellActive || _fullScriptActive || _brownActive || _petSplitActive || _hangNavActive || _sellStoneActive)
        {
            Tip("万圣活动：请先停掉治疗、百人或全套脚本");
            return;
        }

        if (!IsSuperAiModeAllowed(_battleMode))
        {
            Tip("万圣活动：请先到战斗页选常规，才能开AI战斗");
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

        if (_superAiRelicMode)
        {
            _superAiRelicMode = false;
        }

        _superAiChongyangMode = false;
        _superAiHalloweenMode = true;
        WriteLog("halloween enable AI万圣");

        if (_tab == TabSuperAi)
        {
            ClearBody();
            BuildSuperAiBody();
            RefreshTabButtonLabels();
        }

        _halloweenActive = true;
        _halloweenRound = 0;
        _halloweenNote = "";
        _halloweenPaused = false;
        BeginHalloweenRound(false);
        _halloweenNeedDrop = true;
        _halloweenDropNextMs = 0;
        _halloweenDropLastKey = "";
        _halloweenDropLastFails = 0;
        _halloweenDropSkip.Clear();
        WriteLog("halloween start mission=" + HalloweenMissionId);
        Tip("万圣活动已开启：AI战斗+AI万圣，护航#" + HalloweenMissionId);
        TryRebuildEscortTab();
    }

    private static void BeginHalloweenRound(bool checkGold)
    {
        if (checkGold)
        {
            string goldFail;
            if (!HalloweenTeamUnbindGoldOk(out goldFail))
            {
                PauseHalloweenForGold(goldFail);
                return;
            }
        }

        _relicMpDone = false;
        _relicMpStep = 0;
        _relicMpPickId = 0;
        _relicMpWaitMs = 0;
        _relicMpWhOpenMs = 0;
        _relicMpWhTabDone = false;
        _halloweenPetChecked = false;
        _halloweenWaitMs = 0;
        _halloweenBossLineTried = false;
        _halloweenBossLineWaitMs = 0;
        _halloweenNeedDrop = true;
        _halloweenDropNextMs = 0;
        _halloweenDropLastKey = "";
        _halloweenDropLastFails = 0;
        _halloweenDropSkip.Clear();
        _halloweenPhase = HalloweenPhasePrep;
    }

    private static void StopHalloween(string reason)
    {
        if (!_halloweenActive)
        {
            Tip("万圣活动：未在运行");
            return;
        }

        var text = string.IsNullOrEmpty(reason) ? "已停止" : reason;
        _halloweenActive = false;
        _superAiHalloweenMode = false;
        _halloweenPhase = 0;
        _halloweenNote = text;
        _halloweenOwnsEscort = false;
        _halloweenPaused = false;
        _halloweenSawForceQuit = false;
        _halloweenPrevInBattle = false;
        _halloweenDefeatWatchAt = 0;
        _halloweenCachedStep = int.MinValue;
        _halloweenCachedStepAt = 0;
        _halloweenBossLineCheckAt = 0;
        _halloweenNoteAt = 0;
        _halloweenBossNeedConfirm = false;
        _halloweenBossLineTried = false;
        _halloweenBossLineWaitMs = 0;
        _halloweenTravelSent = false;
        _halloweenIleNavReady = false;
        _halloweenCandyUsed = false;
        _halloweenCandyPhase = 0;
        _halloweenNeedDrop = false;
        _halloweenDropSkip.Clear();
        _halloweenFlashDropPhase = 0;
        _halloweenFlashDropNextMs = 0;
        _halloweenFlashDropLastKey = "";
        _halloweenFlashDropLastFails = 0;
        _halloweenFlashDropSkip.Clear();
        _halloweenBossFight = false;
        _halloweenPumpkinWiped = false;
        _halloweenBossReturnAtMs = 0;
        StopEscortAlertRing();
        if (_floraHealActive)
        {
            StopFloraHeal("万圣活动停止", false);
        }

        if (_escortActive)
        {
            CleanupEscortRuntime(true);
        }

        HalloweenRestoreQueue();
        WriteLog("halloween stop " + text + " rounds=" + _halloweenRound);
        Tip("万圣活动：" + text);
        TryRebuildEscortTab();
    }

    private static void TickHalloweenDefeatWatch()
    {
        if (!_halloweenActive)
        {
            _halloweenPrevInBattle = false;
            return;
        }

        var now = NowMs();
        if (now - _halloweenDefeatWatchAt < HalloweenWatchMs)
        {
            return;
        }

        _halloweenDefeatWatchAt = now;

        var inBattle = false;
        try
        {
            inBattle = Convert.ToBoolean(GetStaticMember("BattleDataHolder", "IsInBattle") ?? false);
        }
        catch
        {
            // ignore
        }

        if (_halloweenPaused)
        {
            _halloweenPrevInBattle = inBattle;
            return;
        }

        if (inBattle && !_halloweenPrevInBattle)
        {
            _halloweenSawForceQuit = false;
            _halloweenPumpkinWiped = false;
        }

        var pumpkin = IsHalloweenPumpkinFight();
        if (inBattle && IsForceQuitBattleNow())
        {
            _halloweenSawForceQuit = true;
        }

        if (inBattle && pumpkin && HalloweenMinePlayersWiped())
        {
            _halloweenPumpkinWiped = true;
        }

        var exiting = _halloweenPrevInBattle && !inBattle;
        var defeated = exiting
                       && (_halloweenSawForceQuit || IsForceQuitBattleNow() || _halloweenPumpkinWiped
                           || (pumpkin && HalloweenCaptainHpDead()));
        if (defeated)
        {
            _halloweenBossFight = false;
            _halloweenPumpkinWiped = false;
            PauseHalloweenOnDefeat(pumpkin ? "腐烂南瓜战败已暂停，点继续万圣" : null);
        }
        else if (exiting && _halloweenBossFight)
        {
            _halloweenBossFight = false;
            ScheduleHalloweenBossReturn();
        }

        _halloweenPrevInBattle = inBattle;
    }

    private static void PauseHalloweenOnDefeat(string reason)
    {
        if (!_halloweenActive || _halloweenPaused)
        {
            _halloweenSawForceQuit = false;
            return;
        }

        var text = string.IsNullOrEmpty(reason) ? "战败已暂停，点继续万圣" : reason;
        _halloweenPaused = true;
        _halloweenSawForceQuit = false;
        _halloweenPumpkinWiped = false;
        _halloweenBossFight = false;
        _halloweenBossReturnAtMs = 0;
        _halloweenTravelSent = false;
        if (_halloweenPhase == HalloweenPhaseBossReturn)
        {
            _halloweenPhase = HalloweenPhaseEscort;
        }

        _halloweenNote = text;
        AbortEscortTaskPathFully("halloween-defeat");
        WriteLog("halloween defeat pause phase=" + _halloweenPhase + " " + text);
        if (_escortActive && !_escortPaused)
        {
            PauseEscort("万圣活动：" + text, true);
        }
        else
        {
            Tip("万圣活动：" + text);
            StartEscortAlertRing();
        }

        TryRebuildEscortTab();
    }

    private static void ResumeHalloween()
    {
        if (!_halloweenPaused)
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

        _halloweenPaused = false;
        _halloweenSawForceQuit = false;
        _halloweenNote = "继续";
        Tip("万圣活动：继续");
        WriteLog("halloween resume phase=" + _halloweenPhase);
        TryRebuildEscortTab();
    }

    private static void TickHalloween()
    {
        if (!_halloweenActive)
        {
            return;
        }

        _superAiHalloweenMode = true;
        if (_superAiRelicMode)
        {
            _superAiRelicMode = false;
        }

        if (_superAiChongyangMode)
        {
            _superAiChongyangMode = false;
        }

        var now = NowMs();
        if (_halloweenPaused)
        {
            if (string.IsNullOrEmpty(_halloweenNote))
            {
                _halloweenNote = "战败已暂停，点继续万圣";
            }

            return;
        }

        switch (_halloweenPhase)
        {
            case HalloweenPhasePrep:
                TickHalloweenPrep();
                break;
            case HalloweenPhaseHeal:
                TickHalloweenHeal(now);
                break;
            case HalloweenPhaseMp:
                TickRelicMp(now);
                break;
            case HalloweenPhasePet:
                TickHalloweenPet(now);
                break;
            case HalloweenPhaseEscort:
                TickHalloweenEscort();
                break;
            case HalloweenPhaseGap:
                TickHalloweenGap(now);
                break;
            case HalloweenPhaseBossReturn:
                TickHalloweenBossReturn(now);
                break;
        }
    }

    /// <summary>点过简单或困难的这场打完：停掉这一轮护航，1 秒后回城并重新补血、查料理。</summary>
    private static void ScheduleHalloweenBossReturn()
    {
        if (!_halloweenActive || _halloweenPaused || _halloweenPhase == HalloweenPhaseBossReturn)
        {
            return;
        }

        _halloweenRound++;
        _halloweenOwnsEscort = false;
        CleanupEscortRuntime(false);
        HalloweenRestoreQueue();
        AbortEscortTaskPathFully("halloween-boss-return");
        _halloweenBossReturnAtMs = NowMs() + 1000;
        _halloweenPhase = HalloweenPhaseBossReturn;
        _halloweenNote = "首领打完，1秒后回城";
        Tip("万圣活动：首领打完，1秒后回城补血");
        WriteLog("halloween boss return in 1s round=" + _halloweenRound);
        TryRebuildEscortTab();
    }

    private static void TickHalloweenBossReturn(long now)
    {
        AbortEscortTaskPathFully("halloween-boss-return");
        if (IsInBattleNow() || now < _halloweenBossReturnAtMs)
        {
            _halloweenNote = "首领打完，1秒后回城";
            return;
        }

        WriteLog("halloween boss return now");
        BeginHalloweenRound(true);
    }

    private static void TickHalloweenGap(long now)
    {
        if (now < _halloweenGapUntilMs)
        {
            return;
        }

        BeginHalloweenRound(true);
        _halloweenNote = "第" + (_halloweenRound + 1) + "轮 准备治疗";
    }

    private static void TickHalloweenPrep()
    {
        if (IsInBattleNow())
        {
            _halloweenNote = "战斗中，等结束再治疗";
            return;
        }

        if (_halloweenNeedDrop)
        {
            if (HalloweenDropStillPending(NowMs()))
            {
                _halloweenNote = "丢弃绿头盔、锥形水晶和杰克";
                return;
            }

            _halloweenNeedDrop = false;
        }

        StartFloraHeal(false);
        if (!_floraHealActive)
        {
            StopHalloween("法兰治疗未能启动");
            return;
        }

        _halloweenPhase = HalloweenPhaseHeal;
        _halloweenNote = "第" + (_halloweenRound + 1) + "轮 法兰治疗";
    }

    private static void TickHalloweenHeal(long now)
    {
        if (_floraHealActive)
        {
            _halloweenNote = "法兰治疗 " + (_floraHealNote ?? "");
            return;
        }

        if (!_floraHealLastOk)
        {
            StopHalloween("法兰治疗失败");
            return;
        }

        if (_relicMpDone)
        {
            _halloweenPhase = HalloweenPhasePet;
            _halloweenPetChecked = false;
            _halloweenNote = "治疗完成，检查宠物";
            return;
        }

        var uid = GetMainPlayerUidSafe();
        var mp = string.IsNullOrEmpty(uid) ? -1 : ReadMpPond(uid);
        if (mp < 0)
        {
            if (_halloweenWaitMs == 0)
            {
                _halloweenWaitMs = now;
            }

            if (now - _halloweenWaitMs >= 3000)
            {
                StopHalloween("读不到魔池");
            }
            else
            {
                _halloweenNote = "等魔池读数";
            }

            return;
        }

        WriteLog("halloween mp after return " + mp);
        if (mp < HalloweenMpLow)
        {
            _relicMpStep = 1;
            _relicMpWaitMs = now;
            _relicMpWhTabDone = false;
            _relicMpWhOpenMs = 0;
            _halloweenWaitMs = 0;
            _halloweenPhase = HalloweenPhaseMp;
            _halloweenNote = "魔池" + mp + "，吃料理";
            Tip("万圣活动：魔池" + mp + "，吃料理");
            return;
        }

        _relicMpDone = true;
        _halloweenPhase = HalloweenPhasePet;
        _halloweenPetChecked = false;
        _halloweenNote = "魔池" + mp + "，不用吃料理";
        WriteLog("halloween skip food mp=" + mp);
    }

    private static void TickHalloweenPet(long now)
    {
        if (!_halloweenPetChecked)
        {
            TryEnsureHighestBattlePet("万圣活动");
            _halloweenPetChecked = true;
            _halloweenWaitMs = now;
            _halloweenNote = "已检查出战，准备护航#" + HalloweenMissionId;
            return;
        }

        if (now - _halloweenWaitMs < 500)
        {
            return;
        }

        TryStartHalloweenEscort();
    }

    private static void TickHalloweenEscort()
    {
        if (_halloweenOwnsEscort && _escortActive)
        {
            if (_escortPaused)
            {
                _halloweenNote = string.IsNullOrEmpty(_escortPauseReason)
                    ? "护航已暂停"
                    : _escortPauseReason;
            }
            else if (NowMs() - _halloweenNoteAt >= 500)
            {
                _halloweenNoteAt = NowMs();
                _halloweenNote = "护航#" + HalloweenMissionId + " " + GetEscortMissionTitleWithStep();
            }

            return;
        }

        if (_halloweenPhase != HalloweenPhaseEscort)
        {
            return;
        }

        StopHalloween("护航已停止");
    }

    private static bool TryStartHalloweenEscort()
    {
        string why;
        if (!TryHalloweenMissionReady(out why))
        {
            _halloweenNote = why;
            return false;
        }

        if (!_halloweenQueueSaved)
        {
            _halloweenSavedQueue.Clear();
            for (var i = 0; i < _escortQueue.Count; i++)
            {
                _halloweenSavedQueue.Add(_escortQueue[i]);
            }

            _halloweenSavedIndex = _escortQueueIndex;
            _halloweenQueueSaved = true;
        }

        if (_escortActive)
        {
            CleanupEscortRuntime(true);
        }

        _escortQueue.Clear();
        _escortQueue.Add(new EscortCandidate
        {
            Id = HalloweenMissionId,
            Title = why,
            Status = "万圣"
        });
        _halloweenOwnsEscort = true;
        _halloweenPhase = HalloweenPhaseEscort;
        try
        {
            StartEscortQueue();
        }
        catch (Exception ex)
        {
            WriteLog("halloween escort EX " + RootMessage(ex));
            StopHalloween("护航启动失败");
            return false;
        }

        if (_halloweenPhase != HalloweenPhaseEscort)
        {
            return true;
        }

        if (!_escortActive)
        {
            StopHalloween("护航未能启动");
            return false;
        }

        _halloweenNote = "开始护航#" + HalloweenMissionId;
        WriteLog("halloween escort start id=" + HalloweenMissionId);
        return true;
    }

    private static bool TryHalloweenMissionReady(out string titleOrWhy)
    {
        titleOrWhy = "";
        try
        {
            var mission = GetMissionDataById(HalloweenMissionId);
            if (mission == null)
            {
                titleOrWhy = "找不到任务#" + HalloweenMissionId + "，等待接取";
                return false;
            }

            var st = Convert.ToString(GetMember(mission, "taskstatus") ?? "") ?? "";
            if (st.EndsWith("Ended", StringComparison.Ordinal) || st == "2")
            {
                titleOrWhy = "任务#" + HalloweenMissionId + "已结束，等待可接";
                return false;
            }

            var title = Convert.ToString(GetMember(mission, "title") ?? "") ?? "";
            titleOrWhy = string.IsNullOrEmpty(title) ? ("#" + HalloweenMissionId) : title;
            return true;
        }
        catch (Exception ex)
        {
            titleOrWhy = "读任务失败";
            WriteLog("halloween mission EX " + RootMessage(ex));
            return false;
        }
    }

    private static void HalloweenOnMissionDone(int doneId)
    {
        _halloweenRound++;
        _halloweenOwnsEscort = false;
        WriteLog("halloween mission done id=" + doneId + " round=" + _halloweenRound);
        CleanupEscortRuntime(false);
        HalloweenRestoreQueue();
        var gap = RollLoopGapMs();
        _halloweenGapUntilMs = NowMs() + gap;
        _halloweenPhase = HalloweenPhaseGap;
        AbortEscortTaskPathFully("halloween-loop-gap");
        var gapText = FormatLoopGap(gap);
        _halloweenNote = "第" + _halloweenRound + "轮完成，停留" + gapText;
        Tip("万圣活动：第" + _halloweenRound + "轮完成，停留" + gapText);
        WriteLog("halloween loop gap ms=" + gap);
        TryRebuildEscortTab();
    }

    /// <summary>步骤从 5 回到 26 不再当成首领打完。回城只看对话里点过简单或困难之后的战斗结束。</summary>
    private static bool TryHalloweenRoundWrapped(int prevStep, int stepNum)
    {
        if (prevStep == HalloweenBossStep && stepNum == HalloweenStartStep)
        {
            WriteLog("halloween step " + prevStep + "->" + stepNum + " ignored");
        }

        return false;
    }

    private static void HalloweenRestoreQueue()
    {
        if (!_halloweenQueueSaved)
        {
            return;
        }

        _escortQueue.Clear();
        for (var i = 0; i < _halloweenSavedQueue.Count; i++)
        {
            _escortQueue.Add(_halloweenSavedQueue[i]);
        }

        _escortQueueIndex = _halloweenSavedIndex;
        _halloweenSavedQueue.Clear();
        _halloweenSavedIndex = -1;
        _halloweenQueueSaved = false;
    }

    private static bool HalloweenBossSingleToAoeNow()
    {
        return EnableSingleToAoeFeature
            && _singleToAoeEnabled
            && _superAiActive && _superAiHalloweenMode && SuperAiStartNamesContain(HalloweenBossName);
    }

    /// <summary>这场是腐烂南瓜：对话已标记，或进战名字对上。</summary>
    private static bool IsHalloweenPumpkinFight()
    {
        return _halloweenBossFight || SuperAiStartNamesContain(HalloweenBossName);
    }

    /// <summary>场上见过我方人物，且当前没有一个血量大于 0。</summary>
    private static bool HalloweenMinePlayersWiped()
    {
        var seen = false;
        for (var i = 0; i < _superAiUnits.Count; i++)
        {
            var u = _superAiUnits[i];
            if (!u.Mine || !u.IsPlayer)
            {
                continue;
            }

            seen = true;
            if (u.Hp > 0)
            {
                return false;
            }
        }

        return seen;
    }

    /// <summary>队长当前血量为 0。读不到不算死。</summary>
    private static bool HalloweenCaptainHpDead()
    {
        try
        {
            var uid = GetMainPlayerUidSafe();
            if (string.IsNullOrEmpty(uid))
            {
                return false;
            }

            var getPlayer = FindType("PlayerDataHolder")?.GetMethod(
                "GetPlayerFromUid",
                BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
            if (getPlayer == null)
            {
                return false;
            }

            var player = getPlayer.Invoke(null, new object[] { uid });
            if (player == null)
            {
                return false;
            }

            var hp = Convert.ToInt32(GetMember(player, "hp") ?? -1);
            var maxHp = Convert.ToInt32(GetMember(player, "maxHp") ?? 0);
            return maxHp > 0 && hp <= 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>人已经在巫师的爸爸这张图、二线还没切完时，先别点挑战。</summary>
    private static bool HalloweenBossLineBlocksClick()
    {
        return IsHalloweenBossDialog()
               && (!_halloweenBossLineTried || _halloweenBossLineWaitMs > 0);
    }

    /// <summary>
    /// 到达巫师的爸爸这张图时切一次二线。发出去就等 1 秒再点任务。
    /// 已在二线、没有二线或发包失败都继续打。
    /// </summary>
    private static bool TryTickHalloweenBossLine(long now)
    {
        if (!_halloweenOwnsEscort || _escortMissionId != HalloweenMissionId)
        {
            return false;
        }

        if (_halloweenBossLineWaitMs > 0)
        {
            AbortEscortTaskPathFully("halloween-line2");
            if (now - _halloweenBossLineWaitMs < 1000)
            {
                _halloweenNote = "切二线，等1秒";
                return true;
            }

            _halloweenBossLineWaitMs = 0;
            ClickEscortTaskNav("halloween-after-line2");
            return true;
        }

        if (!IsHalloweenBossDialog())
        {
            int floor;
            string floorName;
            int mapId;
            if (TryGetCurrentMapInfo(out floor, out floorName, out mapId)
                && floor != HalloweenBossFloor
                && (string.IsNullOrEmpty(floorName)
                    || (floorName.IndexOf("临时住所", StringComparison.Ordinal) < 0
                        && floorName.IndexOf("巫师的爸爸", StringComparison.Ordinal) < 0)))
            {
                _halloweenBossLineTried = false;
            }

            return false;
        }

        if (_halloweenBossLineTried || HalloweenInBattle())
        {
            return false;
        }

        _halloweenBossLineTried = true;
        if (!TryChongyangSwitchToSecondLine())
        {
            WriteLog("halloween line2 not sent, continue boss");
            return false;
        }

        AbortEscortTaskPathFully("halloween-line2");
        _halloweenBossLineWaitMs = now;
        _halloweenNote = "切到二线";
        Tip("万圣活动：切到二线");
        WriteLog("halloween line2 sent");
        return true;
    }

    /// <summary>
    /// 步骤 25 先去奇怪的洞窟再进亚留特；步骤 24 先去哈巴鲁洞穴再去伊尔村；
    /// 步骤 22 到圣拉鲁卡村后使用背包糖果，再回城点1、传送内心。
    /// 步骤 21 不传送。返回 true 表示这拍先别点任务。
    /// </summary>
    private static void HalloweenRememberStep(int step, long now)
    {
        _halloweenCachedStep = step;
        _halloweenCachedStepAt = now;
    }

    private static int HalloweenStepCached(long now)
    {
        if (_halloweenCachedStep != int.MinValue && now - _halloweenCachedStepAt < HalloweenWatchMs)
        {
            return _halloweenCachedStep;
        }

        _halloweenCachedStep = GetEscortMissionStepNum();
        _halloweenCachedStepAt = now;
        return _halloweenCachedStep;
    }

    /// <summary>不在赶路那几步时，最多 250ms 看一次步骤。正在传送或用糖才每帧继续挡导航。</summary>
    private static bool HalloweenTravelDue(long now)
    {
        if (!_halloweenOwnsEscort || _escortMissionId != HalloweenMissionId)
        {
            return false;
        }

        if (_halloweenPaused || _halloweenCandyPhase == 1 || _halloweenCandyPhase == 2)
        {
            return TryHoldHalloweenTravel(now);
        }

        var step = HalloweenStepCached(now);
        if (step != HalloweenYaliuteStep && step != HalloweenIleStep && step != HalloweenCandyStep)
        {
            return false;
        }

        return TryHoldHalloweenTravel(now);
    }

    /// <summary>切线等待中每帧掐路径。不在首领那一步、也没在等，就隔 250ms 再看。</summary>
    private static bool HalloweenBossLineDue(long now)
    {
        if (!_halloweenOwnsEscort || _escortMissionId != HalloweenMissionId)
        {
            return false;
        }

        if (_halloweenBossLineWaitMs > 0)
        {
            return TryTickHalloweenBossLine(now);
        }

        if (now - _halloweenBossLineCheckAt < HalloweenWatchMs && !_halloweenBossLineTried)
        {
            return false;
        }

        var step = HalloweenStepCached(now);
        if (step != HalloweenBossStep && !_halloweenBossLineTried)
        {
            return false;
        }

        _halloweenBossLineCheckAt = now;
        return TryTickHalloweenBossLine(now);
    }

    private static bool TryHoldHalloweenTravel(long now)
    {
        if (_halloweenPaused)
        {
            return true;
        }

        if (!_halloweenOwnsEscort || _escortMissionId != HalloweenMissionId)
        {
            return false;
        }

        if (_halloweenCandyPhase == 1 || _halloweenCandyPhase == 2)
        {
            return TickHalloweenCandyRoute(now);
        }

        var step = GetEscortMissionStepNum();
        if (step != HalloweenYaliuteStep && step != HalloweenIleStep
            && step != HalloweenCandyStep && step != HalloweenGhostStep)
        {
            _halloweenTravelSent = false;
            _halloweenIleNavReady = false;
            _halloweenCandyUsed = false;
            _halloweenCandyPhase = 0;
            _halloweenCandyTries = 0;
            return false;
        }

        if (_halloweenTravelStep != step)
        {
            _halloweenTravelStep = step;
            _halloweenTravelSent = false;
            _halloweenTravelLandedMs = 0;
            _halloweenIleNavReady = false;
            _halloweenCandyUsed = false;
            _halloweenCandyPhase = 0;
            _halloweenCandyTries = 0;
        }

        if (step == HalloweenGhostStep)
        {
            return false;
        }

        if (step == HalloweenYaliuteStep)
        {
            return TryHoldHalloweenYaliute(now);
        }

        if (step == HalloweenIleStep)
        {
            return TryHoldHalloweenIle(now);
        }

        return TryHoldHalloweenCandy(now);
    }

    private static bool TryHoldHalloweenYaliute(long now)
    {
        int floor;
        string floorName;
        int mapResId;
        if (!TryGetCurrentMapInfo(out floor, out floorName, out mapResId))
        {
            return true;
        }

        if (HalloweenOnYaliute(floor, floorName))
        {
            _halloweenTravelSent = false;
            return false;
        }

        if (HalloweenInBattle())
        {
            return true;
        }

        if (floor == ChongyangFieldFloor)
        {
            _halloweenTravelSent = false;
            TickChongyangLocalWalkWithUnstuck(
                now, ChongyangFieldFloor, ChongyangFieldGateX, ChongyangFieldGateY, "芙蕾雅进亚留特");
            _halloweenNote = "芙蕾雅进亚留特";
            return true;
        }

        if (floor == ZhongyuanHangupBFloor)
        {
            if (_halloweenTravelLandedMs <= 0)
            {
                _halloweenTravelLandedMs = now;
            }

            if (now - _halloweenTravelLandedMs < ChongyangAfterTeleportNavMs)
            {
                AbortEscortTaskPathFully("halloween-cave-landed");
                _halloweenNote = "已到洞窟，1秒后出洞";
                return true;
            }

            TickChongyangLocalWalkWithUnstuck(
                now, ZhongyuanHangupBFloor, ChongyangCaveExitX, ChongyangCaveExitY, "走出洞窟");
            _halloweenNote = "走出洞窟去亚留特";
            return true;
        }

        if (_halloweenTravelSent && now - _halloweenTravelAtMs < EscortHangupTeleportWaitMs)
        {
            AbortEscortTaskPathFully("halloween-wait-cave");
            _halloweenNote = "传送奇怪的洞窟，再到亚留特";
            return true;
        }

        _halloweenTravelSent = false;
        if (!IsLocalCaptain())
        {
            return true;
        }

        if (!TrySendHangupTeleport(ZhongyuanHangupBId))
        {
            WriteLog("halloween hangup-teleport cave fail");
            return true;
        }

        _halloweenTravelSent = true;
        _halloweenTravelAtMs = now;
        _halloweenTravelLandedMs = 0;
        _halloweenNote = "传送奇怪的洞窟，再到亚留特";
        Tip("万圣活动：已传送奇怪的洞窟");
        WriteLog("halloween hangup-teleport cave floor=" + ZhongyuanHangupBFloor);
        return true;
    }

    private static bool TryHoldHalloweenIle(long now)
    {
        if (_halloweenIleNavReady)
        {
            return false;
        }

        int floor;
        string floorName;
        int mapResId;
        if (!TryGetCurrentMapInfo(out floor, out floorName, out mapResId))
        {
            return true;
        }

        if (HalloweenOnIle(floor, floorName))
        {
            _halloweenTravelSent = false;
            _halloweenIleNavReady = true;
            return false;
        }

        if (HalloweenInBattle())
        {
            return true;
        }

        if (floor == MoonRabbitHabaruTeleportFloor)
        {
            if (_halloweenTravelLandedMs <= 0)
            {
                _halloweenTravelLandedMs = now;
            }

            if (now - _halloweenTravelLandedMs < ChongyangAfterTeleportNavMs)
            {
                AbortEscortTaskPathFully("halloween-habaru-landed");
                _halloweenNote = "已到哈巴鲁洞穴，1秒后去伊尔村";
                return true;
            }

            _halloweenIleNavReady = true;
            _halloweenTravelSent = false;
            _halloweenNote = "去伊尔村";
            return false;
        }

        if (_halloweenTravelSent)
        {
            var leftCave = _halloweenTravelLandedMs > 0 && floor != MoonRabbitHabaruTeleportFloor;
            if (leftCave || now - _halloweenTravelAtMs >= EscortHangupTeleportWaitMs)
            {
                _halloweenIleNavReady = true;
                _halloweenNote = "去伊尔村";
                return false;
            }

            AbortEscortTaskPathFully("halloween-wait-habaru");
            _halloweenNote = "传送哈巴鲁洞穴，再到伊尔村";
            return true;
        }

        if (!IsLocalCaptain())
        {
            return true;
        }

        if (!TrySendHangupTeleport(MoonRabbitHabaruTeleportId))
        {
            WriteLog("halloween hangup-teleport habaru fail");
            return true;
        }

        _halloweenTravelSent = true;
        _halloweenTravelAtMs = now;
        _halloweenTravelLandedMs = 0;
        _halloweenIleNavReady = false;
        _halloweenNote = "传送哈巴鲁洞穴，再到伊尔村";
        Tip("万圣活动：已传送哈巴鲁洞穴");
        WriteLog("halloween hangup-teleport habaru floor=" + MoonRabbitHabaruTeleportFloor);
        return true;
    }

    private static bool TryHoldHalloweenCandy(long now)
    {
        int floor;
        string floorName;
        int mapResId;
        if (!TryGetCurrentMapInfo(out floor, out floorName, out mapResId))
        {
            return true;
        }

        if (!HalloweenOnLarukaVillage(floor, floorName))
        {
            return false;
        }

        if (HalloweenInBattle())
        {
            return true;
        }

        AbortEscortTaskPathFully("halloween-candy");
        if (_halloweenCandyUsed)
        {
            return false;
        }

        var uid = GetMainPlayerUidSafe();
        var usedId = 0;
        if (TryUseBagItemById(uid, HalloweenCandyXia))
        {
            usedId = HalloweenCandyXia;
        }
        else if (TryUseBagItemById(uid, HalloweenCandyKeni))
        {
            usedId = HalloweenCandyKeni;
        }
        else if (TryUseBagItemById(uid, HalloweenCandySaba))
        {
            usedId = HalloweenCandySaba;
        }

        if (usedId <= 0)
        {
            _halloweenCandyTries++;
            _halloweenNote = "背包没有糖果";
            if (_halloweenCandyTries >= 3)
            {
                PauseHalloweenOnDefeat("背包没有糖果，已暂停");
            }

            return true;
        }

        _halloweenCandyUsed = true;
        _halloweenCandyTries = 0;
        _halloweenCandyPhase = 1;
        _halloweenTravelAtMs = 0;
        _halloweenTravelLandedMs = 0;
        _halloweenNote = "使用糖果#" + usedId;
        Tip("万圣活动：使用糖果");
        WriteLog("halloween use candy id=" + usedId);
        return true;
    }

    /// <summary>糖果用完：回城点1，再到内心，然后才把任务交回去。</summary>
    private static bool TickHalloweenCandyRoute(long now)
    {
        if (HalloweenInBattle())
        {
            return true;
        }

        int floor;
        int x;
        int y;
        StowReadPlace(out floor, out x, out y);

        if (_halloweenCandyPhase == 1)
        {
            if (floor == HalloweenRecord1Floor
                && Math.Abs(x - HalloweenRecord1X) + Math.Abs(y - HalloweenRecord1Y) <= 1)
            {
                if (_halloweenTravelAtMs > 0 && now - _halloweenTravelAtMs < 500)
                {
                    return true;
                }

                _halloweenTravelAtMs = now;
                _halloweenTravelLandedMs = 0;
                if (!IsLocalCaptain() || !TrySendHangupTeleport(HalloweenInnerTeleportId))
                {
                    _halloweenCandyTries++;
                    WriteLog("halloween hangup-teleport inner fail floor=" + floor);
                    if (_halloweenCandyTries >= 3)
                    {
                        PauseHalloweenOnDefeat("传送内心失败，已暂停");
                    }

                    return true;
                }

                _halloweenCandyPhase = 2;
                _halloweenTravelAtMs = now;
                _halloweenNote = "传送内心，1秒后继续";
                Tip("万圣活动：已传送内心");
                WriteLog("halloween hangup-teleport inner id=" + HalloweenInnerTeleportId
                         + " floor=" + HalloweenInnerFloor);
                return true;
            }

            if (_halloweenTravelAtMs == 0 || now - _halloweenTravelAtMs >= 8000)
            {
                _halloweenCandyTries++;
                if (_halloweenCandyTries > 3)
                {
                    PauseHalloweenOnDefeat("回城点1未到达，已暂停");
                    return true;
                }

                SendRecordPointMenu(1);
                _halloweenTravelAtMs = now;
                AbortEscortTaskPathFully("halloween-record1");
                _halloweenNote = "回城点1";
                Tip("万圣活动：回城点1");
                WriteLog("halloween record point 1 try=" + _halloweenCandyTries + " floor=" + floor);
                return true;
            }

            AbortEscortTaskPathFully("halloween-record1");
            _halloweenNote = "回城点1";
            return true;
        }

        if (floor == HalloweenInnerFloor)
        {
            if (_halloweenTravelLandedMs <= 0)
            {
                _halloweenTravelLandedMs = now;
            }

            if (now - _halloweenTravelLandedMs < ChongyangAfterTeleportNavMs)
            {
                AbortEscortTaskPathFully("halloween-inner");
                _halloweenNote = "已到内心，1秒后继续";
                return true;
            }

            _halloweenCandyPhase = 0;
            WriteLog("halloween inner ready floor=" + floor);
            return false;
        }

        if (now - _halloweenTravelAtMs >= 8000)
        {
            _halloweenCandyTries++;
            if (_halloweenCandyTries >= 3)
            {
                PauseHalloweenOnDefeat("传送内心失败，已暂停");
                return true;
            }

            if (IsLocalCaptain() && TrySendHangupTeleport(HalloweenInnerTeleportId))
            {
                _halloweenTravelAtMs = now;
                WriteLog("halloween hangup-teleport inner retry floor=" + floor);
            }
        }

        AbortEscortTaskPathFully("halloween-inner");
        _halloweenNote = "传送内心";
        return true;
    }

    private static bool HalloweenInBattle()
    {
        try
        {
            return Convert.ToBoolean(GetStaticMember("BattleDataHolder", "IsInBattle") ?? false);
        }
        catch
        {
            return false;
        }
    }

    private static bool HalloweenOnYaliute(int floor, string floorName)
    {
        if (floor == HalloweenYaliuteFloor || floor == HalloweenYaliuteHouseFloor)
        {
            return true;
        }

        return !string.IsNullOrEmpty(floorName)
               && floorName.IndexOf("亚留特", StringComparison.Ordinal) >= 0;
    }

    private static bool HalloweenOnIle(int floor, string floorName)
    {
        if (floor == HalloweenIleFloor || floor == HalloweenIleHouseFloor)
        {
            return true;
        }

        return !string.IsNullOrEmpty(floorName)
               && floorName.IndexOf("伊尔", StringComparison.Ordinal) >= 0;
    }

    private static bool HalloweenOnLarukaVillage(int floor, string floorName)
    {
        if (floor == HalloweenLarukaFloor)
        {
            return true;
        }

        if (floor == 2312 || string.IsNullOrEmpty(floorName))
        {
            return false;
        }

        return floorName.IndexOf("圣拉鲁卡", StringComparison.Ordinal) >= 0
               && floorName.IndexOf("村长", StringComparison.Ordinal) < 0;
    }

    private static bool HalloweenTeamUnbindGoldOk(out string fail)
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
            if (gold <= HalloweenUnbindGoldMin)
            {
                fails.Add(FormatBaptismPlayerShort(uid) + " " + gold);
            }
        }

        if (fails.Count == 0)
        {
            WriteLog("halloween gold ok n=" + uids.Count);
            return true;
        }

        fail = "非绑金币不足（需>" + HalloweenUnbindGoldMin + "）：" + string.Join("；", fails.ToArray());
        return false;
    }

    private static void PauseHalloweenForGold(string detail)
    {
        var text = string.IsNullOrEmpty(detail) ? "非绑金币不足，已暂停" : detail;
        WriteLog("halloween gold pause " + text);
        Tip("万圣活动：" + text);
        if (!_halloweenActive || _halloweenPaused)
        {
            return;
        }

        _halloweenPaused = true;
        _halloweenNote = "非绑金币不足，已暂停";
        AbortEscortTaskPathFully("halloween-gold");
        if (_escortActive && !_escortPaused)
        {
            PauseEscort("万圣活动：非绑金币不足，已暂停", true);
        }
        else
        {
            StartEscortAlertRing();
        }

        TryRebuildEscortTab();
    }

    /// <summary>全队背包一次丢一格绿头盔、锥形水晶或杰克。没有了返回 false。</summary>
    private static bool HalloweenDropStillPending(long now)
    {
        if (now < _halloweenDropNextMs)
        {
            return true;
        }

        string uid;
        int index;
        int pile;
        string label;
        if (!TryFindHalloweenDrop(out uid, out index, out pile, out label))
        {
            _halloweenDropLastKey = "";
            _halloweenDropLastFails = 0;
            return false;
        }

        var key = uid + "|" + index;
        if (key == _halloweenDropLastKey)
        {
            _halloweenDropLastFails++;
        }
        else
        {
            _halloweenDropLastKey = key;
            _halloweenDropLastFails = 0;
        }

        if (_halloweenDropLastFails >= 3)
        {
            _halloweenDropSkip.Add(key);
            _halloweenDropLastFails = 0;
            _halloweenDropNextMs = now + 500;
            WriteLog("halloween drop skip stuck " + key + " " + label);
            return true;
        }

        if (!SendHalloweenDrop(uid, index, pile, label))
        {
            _halloweenDropNextMs = now + 500;
            return true;
        }

        _halloweenDropNextMs = now + 500;
        Tip("万圣活动：已丢弃" + label);
        return true;
    }

    private static bool TryFindHalloweenDrop(out string uid, out int index, out int pile, out string label)
    {
        uid = "";
        index = -1;
        pile = 1;
        label = "";
        var uids = CollectTeamOrMultiUids();
        if (uids.Count == 0)
        {
            var cap = GetCaptainUid();
            if (!string.IsNullOrEmpty(cap))
            {
                uids.Add(cap);
            }
        }

        for (var u = 0; u < uids.Count; u++)
        {
            var one = uids[u];
            if (string.IsNullOrEmpty(one))
            {
                continue;
            }

            System.Collections.IList items = null;
            try
            {
                items = FindType("PlayerDataHolder")?.GetMethod(
                    "GetItemDatasFromUid", BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic)
                    ?.Invoke(null, new object[] { one }) as System.Collections.IList;
            }
            catch
            {
                continue;
            }

            if (items == null)
            {
                continue;
            }

            for (var i = 8; i < items.Count; i++)
            {
                var key = one + "|" + i;
                if (_halloweenDropSkip.Contains(key))
                {
                    continue;
                }

                var item = items[i];
                if (item == null)
                {
                    continue;
                }

                var useFlag = Convert.ToInt32(GetMember(item, "useFlag") ?? 0);
                if (useFlag != 1)
                {
                    continue;
                }

                var data = GetMember(item, "data") ?? GetProp(item, "data");
                if (data == null || !TryHalloweenDropLabel(data, out label))
                {
                    continue;
                }

                pile = Convert.ToInt32(GetMember(data, "Pile") ?? GetProp(data, "Pile") ?? 1);
                if (pile < 1)
                {
                    pile = 1;
                }

                uid = one;
                index = i;
                return true;
            }
        }

        return false;
    }

    /// <summary>绿头盔、锥形水晶按全名。杰克按名字包含。收集卷不丢。手电筒不在这里。</summary>
    private static bool TryHalloweenDropLabel(object data, out string label)
    {
        label = "";
        var id = Convert.ToInt32(GetMember(data, "Id") ?? GetProp(data, "Id") ?? 0);
        var name = Convert.ToString(GetMember(data, "Name") ?? GetProp(data, "Name") ?? "") ?? "";
        var secret = Convert.ToString(GetMember(data, "Secretname") ?? GetProp(data, "Secretname") ?? "") ?? "";
        if (name.IndexOf("收集", StringComparison.Ordinal) >= 0
            || secret.IndexOf("收集", StringComparison.Ordinal) >= 0)
        {
            return false;
        }

        if (id == HalloweenGreenHelmetItemId || name == "绿头盔" || secret == "绿头盔")
        {
            label = "绿头盔";
            return true;
        }

        if (name == "锥形水晶" || secret == "锥形水晶")
        {
            label = "锥形水晶";
            return true;
        }

        if (name.IndexOf("杰克", StringComparison.Ordinal) >= 0
            || secret.IndexOf("杰克", StringComparison.Ordinal) >= 0)
        {
            label = "杰克";
            return true;
        }

        return false;
    }

    private static bool SendHalloweenDrop(string uid, int index, int pile, string label)
    {
        try
        {
            var itemMgr = GetManagerInstance("ItemManager");
            var send = FindSendBackPackMessage(itemMgr);
            if (send == null)
            {
                WriteLog("halloween drop send miss uid=" + uid);
                return false;
            }

            send.Invoke(itemMgr, new object[] { "丢弃道具", index, pile, uid });
            WriteLog("halloween drop uid=" + uid + " " + label + " idx=" + index + " pile=" + pile);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("halloween drop EX uid=" + uid + " " + RootMessage(ex));
            return false;
        }
    }

    /// <summary>丢手电筒的过程中，别让护航又把任务点下去。</summary>
    private static bool HalloweenFlashlightDropBlocking()
    {
        return _halloweenFlashDropPhase == 1;
    }

    /// <summary>到达指定地图时掐住导航，全队丢掉 40302，丢完再点一次任务。</summary>
    private static bool HalloweenFlashlightDue(long now)
    {
        if (!_halloweenOwnsEscort || _escortMissionId != HalloweenMissionId || HalloweenFlashlightDropFloor <= 0)
        {
            return false;
        }

        int floor;
        string floorName;
        int mapId;
        var onMap = TryGetCurrentMapInfo(out floor, out floorName, out mapId)
                    && floor == HalloweenFlashlightDropFloor;
        if (!onMap)
        {
            if (_halloweenFlashDropPhase != 0)
            {
                _halloweenFlashDropPhase = 0;
            }

            return false;
        }

        if (_halloweenFlashDropPhase == 2)
        {
            return false;
        }

        if (IsInBattleNow())
        {
            return _halloweenFlashDropPhase == 1;
        }

        AbortEscortTaskPathFully("halloween-flashlight");
        if (_halloweenFlashDropPhase != 1)
        {
            _halloweenFlashDropPhase = 1;
            _halloweenFlashDropNextMs = 0;
            _halloweenFlashDropLastKey = "";
            _halloweenFlashDropLastFails = 0;
            _halloweenFlashDropSkip.Clear();
            _halloweenNote = "到达地图，丢手电筒";
            Tip("万圣活动：到达地图，丢手电筒");
            WriteLog("halloween flashlight begin floor=" + floor);
        }

        if (HalloweenFlashlightStillPending(now))
        {
            _halloweenNote = "丢手电筒";
            return true;
        }

        if (!ClickEscortTaskNav("halloween-after-flashlight"))
        {
            _halloweenNote = "手电筒已丢，等重新护航";
            return true;
        }

        _halloweenFlashDropPhase = 2;
        _halloweenNote = "手电筒已丢，重新护航";
        Tip("万圣活动：手电筒已丢，重新护航");
        WriteLog("halloween flashlight done floor=" + floor);
        return true;
    }

    /// <summary>全队背包一次丢一格编号 40302。没有了返回 false。</summary>
    private static bool HalloweenFlashlightStillPending(long now)
    {
        if (now < _halloweenFlashDropNextMs)
        {
            return true;
        }

        string uid;
        int index;
        int pile;
        if (!TryFindHalloweenFlashlight(out uid, out index, out pile))
        {
            _halloweenFlashDropLastKey = "";
            _halloweenFlashDropLastFails = 0;
            return false;
        }

        var key = uid + "|" + index;
        if (key == _halloweenFlashDropLastKey)
        {
            _halloweenFlashDropLastFails++;
        }
        else
        {
            _halloweenFlashDropLastKey = key;
            _halloweenFlashDropLastFails = 0;
        }

        if (_halloweenFlashDropLastFails >= 3)
        {
            _halloweenFlashDropSkip.Add(key);
            _halloweenFlashDropLastFails = 0;
            _halloweenFlashDropNextMs = now + 500;
            WriteLog("halloween flashlight skip stuck " + key);
            return true;
        }

        if (!SendHalloweenDrop(uid, index, pile, "手电筒"))
        {
            _halloweenFlashDropNextMs = now + 500;
            return true;
        }

        _halloweenFlashDropNextMs = now + 500;
        Tip("万圣活动：已丢弃手电筒");
        return true;
    }

    private static bool TryFindHalloweenFlashlight(out string uid, out int index, out int pile)
    {
        uid = "";
        index = -1;
        pile = 1;
        var uids = CollectTeamOrMultiUids();
        if (uids.Count == 0)
        {
            var cap = GetCaptainUid();
            if (!string.IsNullOrEmpty(cap))
            {
                uids.Add(cap);
            }
        }

        for (var u = 0; u < uids.Count; u++)
        {
            var one = uids[u];
            if (string.IsNullOrEmpty(one))
            {
                continue;
            }

            System.Collections.IList items = null;
            try
            {
                items = FindType("PlayerDataHolder")?.GetMethod(
                    "GetItemDatasFromUid", BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic)
                    ?.Invoke(null, new object[] { one }) as System.Collections.IList;
            }
            catch
            {
                continue;
            }

            if (items == null)
            {
                continue;
            }

            for (var i = 8; i < items.Count; i++)
            {
                var key = one + "|" + i;
                if (_halloweenFlashDropSkip.Contains(key))
                {
                    continue;
                }

                var item = items[i];
                if (item == null)
                {
                    continue;
                }

                var useFlag = Convert.ToInt32(GetMember(item, "useFlag") ?? 0);
                if (useFlag != 1)
                {
                    continue;
                }

                var data = GetMember(item, "data") ?? GetProp(item, "data");
                if (data == null)
                {
                    continue;
                }

                var itemId = Convert.ToInt32(GetMember(data, "Id") ?? GetProp(data, "Id") ?? 0);
                if (itemId != HalloweenFlashlightItemId)
                {
                    continue;
                }

                pile = Convert.ToInt32(GetMember(data, "Pile") ?? GetProp(data, "Pile") ?? 1);
                if (pile < 1)
                {
                    pile = 1;
                }

                uid = one;
                index = i;
                return true;
            }
        }

        return false;
    }
}
