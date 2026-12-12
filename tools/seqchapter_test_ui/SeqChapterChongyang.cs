using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

/// <summary>
/// 重阳活动：每轮法兰治疗，回来后查背包丢蘑菇和绿头盔；魔池低于 50000 才吃料理，否则不吃。然后检查宠物、护航。
/// 最后一步交完会从步骤 1 跳回步骤 10，这时算一轮结束。下一轮开始前停留：大多 1–3 秒，大约五次里有一次 3–10 秒（临时）。然后重新治疗、丢道具。
/// 去亚留特村（StepID=8）：人在法兰先挂机传送到奇怪的洞窟，走出洞口到芙蕾雅，再走到村口进亚留特，进村后才点任务。
/// 雪山之顶点挑战之前切一次二线，失败也继续打。战败暂停，点继续再跑。
/// 洞窟和芙蕾雅同图走时，停住超过 5 秒就随机挪一格再继续，避免卡楼梯。
/// 任务 ID 以后只改 <see cref="ChongyangMissionId"/>。
/// </summary>
public static partial class SeqChapterTestUi
{
    /// <summary>重阳登高。以后改任务只改这一处。</summary>
    private const int ChongyangMissionId = 122;
    /// <summary>回来后魔池低于这个数才吃料理。</summary>
    private const int ChongyangMpLow = 50000;
    /// <summary>雪山之顶。打山魈王的对话只在这张图上改选项。</summary>
    private const int ChongyangBossFloor = 15522;
    /// <summary>前往亚留特村找茱萸圃人。执行序 StepID=8，落点 2400 (50,44)。</summary>
    private const int ChongyangYaliuteStep = 8;
    /// <summary>重阳登高做完最后一步（1）会直接回到第一步（10），任务状态仍是进行中。</summary>
    private const int ChongyangLastStep = 1;
    private const int ChongyangFirstStep = 10;
    private const int ChongyangYaliuteFloor = 2400;
    private const int ChongyangYaliuteX = 50;
    private const int ChongyangYaliuteY = 44;
    /// <summary>洞窟 52140 出口，出到芙蕾雅 (543,36)。</summary>
    private const int ChongyangCaveExitX = 22;
    private const int ChongyangCaveExitY = 46;
    /// <summary>芙蕾雅进亚留特村的传送点。</summary>
    private const int ChongyangFieldFloor = 100;
    private const int ChongyangFieldGateX = 587;
    private const int ChongyangFieldGateY = 51;
    private static long _chongyangCaveExitNavMs;
    /// <summary>洞窟/芙蕾雅同图走时，用来判断是不是卡在楼梯上。</summary>
    private static int _chongyangWalkFloor = int.MinValue;
    private static int _chongyangWalkStuckX = int.MinValue;
    private static int _chongyangWalkStuckY = int.MinValue;
    private static long _chongyangWalkStuckMs;
    private static bool _chongyangWalkStuckPending;
    private static long _chongyangWalkStuckMoveAtMs;
    private static int _chongyangWalkStuckTries;
    /// <summary>本轮打王前已经尝试过切二线。</summary>
    private static bool _chongyangBossLineTried;
    /// <summary>切二线包已发出，等到这个时间再点任务。</summary>
    private static long _chongyangBossLineWaitMs;
    /// <summary>莎莲娜蘑菇。配表显示名是「莎莲娜磨菇」，未鉴定也是这个 Id。</summary>
    private const int ChongyangMushroomItemId = 18568;
    /// <summary>绿头盔。未鉴定显示「头盔？」，Id 仍是这个。</summary>
    private const int ChongyangGreenHelmetItemId = 18195;
    private const int ChongyangPhasePrep = 1;
    private const int ChongyangPhaseHeal = 2;
    private const int ChongyangPhaseMp = 3;
    private const int ChongyangPhasePet = 4;
    private const int ChongyangPhaseEscort = 5;
    /// <summary>一轮交完后、下一轮治疗前的停留。</summary>
    private const int ChongyangPhaseGap = 6;
    private static long _chongyangGapUntilMs;

    private static bool _chongyangActive;
    /// <summary>打王对话：关=第一项简单，开=第二项困难。</summary>
    private static bool _chongyangHard;
    private static int _chongyangPhase;
    private static int _chongyangRound;
    private static string _chongyangNote = "";
    private static bool _chongyangOwnsEscort;
    private static bool _chongyangQueueSaved;
    private static bool _chongyangPetChecked;
    /// <summary>这一轮回来后已经查过丢道具。</summary>
    private static bool _chongyangReturnChecked;
    /// <summary>丢蘑菇、绿头盔时一件一件发，避免同一瞬间的后一件被丢掉。</summary>
    private static long _chongyangDropNextMs;
    private static string _chongyangDropLastKey = "";
    private static int _chongyangDropLastFails;
    private static readonly HashSet<string> _chongyangDropSkip = new HashSet<string>();
    /// <summary>战败后停住整个重阳脚本，点继续才再跑。</summary>
    private static bool _chongyangPaused;
    private static bool _chongyangSawForceQuit;
    /// <summary>这一场里见过山魈王。出战后等 2 秒查队长背包的重阳信物。</summary>
    private static bool _chongyangBossFight;
    private static long _chongyangBossSettleAt;
    private static bool _chongyangPrevInBattle;
    private static long _chongyangDefeatWatchAt;
    private const string ChongyangBossName = "山魈王";
    private const string ChongyangTokenName = "重阳信物";
    private const int ChongyangBossSettleMs = 2000;
    private static int _chongyangSavedIndex = -1;
    private static long _chongyangWaitMs;
    private static readonly List<EscortCandidate> _chongyangSavedQueue = new List<EscortCandidate>();

    private static string ChongyangPhaseText()
    {
        switch (_chongyangPhase)
        {
            case ChongyangPhasePrep:
                return "准备法兰治疗";
            case ChongyangPhaseHeal:
                return "医院回复";
            case ChongyangPhaseMp:
                return "吃料理补魔";
            case ChongyangPhasePet:
                return "检查宠物出战";
            case ChongyangPhaseEscort:
                return (_escortPaused ? "护航已暂停" : ("护航任务#" + ChongyangMissionId))
                       + " · " + (_chongyangHard ? "困难" : "简单");
            case ChongyangPhaseGap:
                return "下一轮前停留";
            default:
                return "等待";
        }
    }

    private static bool _chongyangHardLoaded;
    private const string ChongyangHardFileName = "SeqChapterChongyangHard.txt";

    private static void EnsureChongyangHardLoaded()
    {
        if (_chongyangHardLoaded)
        {
            return;
        }

        _chongyangHardLoaded = true;
        _chongyangHard = false;
        try
        {
            EnsureLogPath();
            var dir = Path.GetDirectoryName(GetLogPath());
            if (string.IsNullOrEmpty(dir))
            {
                return;
            }

            var path = Path.Combine(dir, ChongyangHardFileName);
            if (!File.Exists(path))
            {
                return;
            }

            var text = (File.ReadAllText(path, Encoding.UTF8) ?? "").Trim();
            _chongyangHard = text.StartsWith("hard", StringComparison.OrdinalIgnoreCase)
                             || text == "1"
                             || text == "困难";
        }
        catch (Exception ex)
        {
            WriteLog("chongyang hard load EX: " + RootMessage(ex));
        }
    }

    private static void SaveChongyangHard()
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
                Path.Combine(dir, ChongyangHardFileName),
                _chongyangHard ? "hard" : "easy",
                new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            WriteLog("chongyang hard save EX: " + RootMessage(ex));
        }
    }

    private static void ToggleChongyangHard()
    {
        EnsureChongyangHardLoaded();
        _chongyangHard = !_chongyangHard;
        SaveChongyangHard();
        Tip(_chongyangHard ? "重阳：困难（打王选第二项）" : "重阳：简单（打王选第一项）");
        TryRebuildEscortTab();
    }

    /// <summary>雪山之顶打王时，简单点第一个非取消选项，困难点第二个。</summary>
    private static bool TryPickChongyangBossOption(Array buttonData, out int pickValue, out string pickName)
    {
        pickValue = -1;
        pickName = null;
        EnsureChongyangHardLoaded();
        if (!IsChongyangBossDialog() || buttonData == null)
        {
            return false;
        }

        if (ChongyangBossLineBlocksClick())
        {
            pickValue = -1;
            pickName = null;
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

        var idx = _chongyangHard && values.Count >= 2 ? 1 : 0;
        pickValue = values[idx];
        pickName = names[idx];
        WriteLog("chongyang boss " + (_chongyangHard ? "hard" : "easy")
                 + " pick=" + pickName + " v=" + pickValue + " n=" + values.Count);
        return true;
    }

    private static bool IsChongyangBossDialog()
    {
        if (!_chongyangActive || !_chongyangOwnsEscort || _escortMissionId != ChongyangMissionId)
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

        if (floor == ChongyangBossFloor)
        {
            return true;
        }

        return !string.IsNullOrEmpty(floorName)
               && floorName.IndexOf("雪山之顶", StringComparison.Ordinal) >= 0;
    }

    private static void ToggleChongyang()
    {
        if (_chongyangPaused)
        {
            ResumeChongyang();
            return;
        }

        if (_chongyangActive)
        {
            StopChongyang("已停止");
            return;
        }

        StartChongyang();
    }

    private static void StartChongyang()
    {
        if (IsInBattleNow())
        {
            Tip("重阳活动：战斗中不能启动");
            return;
        }

        if (_relicActive)
        {
            StopRelicLoop("已切换到重阳活动");
        }

        if (_illusionActive)
        {
            StopIllusionLoop("已切换到重阳活动");
        }

        if (!IsLocalCaptain())
        {
            Tip("重阳活动：只有队长可以发起");
            return;
        }

        if (_floraHealActive || _dojoRunActive || _dojoHellActive || _fullScriptActive || _brownActive || _petSplitActive || _hangNavActive || _sellStoneActive)
        {
            Tip("重阳活动：请先停掉治疗、百人或全套脚本");
            return;
        }

        if (!IsSuperAiModeAllowed(_battleMode))
        {
            Tip("重阳活动：请先到战斗页选常规，才能开AI战斗");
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
            WriteLog("chongyang disable AI魔物");
        }

        _superAiChongyangMode = true;
        WriteLog("chongyang enable AI重阳");

        if (_tab == TabSuperAi)
        {
            ClearBody();
            BuildSuperAiBody();
            RefreshTabButtonLabels();
        }

        _chongyangActive = true;
        _chongyangRound = 0;
        _chongyangNote = "";
        BeginChongyangRound();
        WriteLog("chongyang start mission=" + ChongyangMissionId);
        Tip("重阳活动已开启：AI战斗+AI重阳，护航#" + ChongyangMissionId);
        TryRebuildEscortTab();
    }

    /// <summary>每轮回来后按道具号丢掉全队背包里的莎莲娜蘑菇和绿头盔。装备栏不动，一次只丢一格。</summary>
    private static bool ChongyangDropStillPending(long now)
    {
        if (now < _chongyangDropNextMs)
        {
            return true;
        }

        string uid;
        int index;
        int pile;
        string label;
        if (!TryFindChongyangDrop(out uid, out index, out pile, out label))
        {
            _chongyangDropLastKey = "";
            _chongyangDropLastFails = 0;
            return false;
        }

        var key = uid + "|" + index;
        if (key == _chongyangDropLastKey)
        {
            _chongyangDropLastFails++;
        }
        else
        {
            _chongyangDropLastKey = key;
            _chongyangDropLastFails = 0;
        }

        if (_chongyangDropLastFails >= 3)
        {
            _chongyangDropSkip.Add(key);
            _chongyangDropLastFails = 0;
            _chongyangDropNextMs = now + 500;
            WriteLog("chongyang drop skip stuck " + key + " " + label);
            return true;
        }

        if (!SendChongyangDrop(uid, index, pile, label))
        {
            _chongyangDropNextMs = now + 500;
            return true;
        }

        _chongyangDropNextMs = now + 500;
        Tip("重阳活动：已丢弃" + label);
        return true;
    }

    private static bool TryFindChongyangDrop(out string uid, out int index, out int pile, out string label)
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

        foreach (var one in uids)
        {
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
                if (_chongyangDropSkip.Contains(key))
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
                if (data == null || !TryChongyangDropLabel(data, out label))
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

    /// <summary>道具号或鉴定名对上才丢。收集卷名字里也有绿头盔，不能丢。</summary>
    private static bool TryChongyangDropLabel(object data, out string label)
    {
        label = "";
        var id = Convert.ToInt32(GetMember(data, "Id") ?? GetProp(data, "Id") ?? 0);
        var name = Convert.ToString(GetMember(data, "Name") ?? GetProp(data, "Name") ?? "") ?? "";
        var secret = Convert.ToString(GetMember(data, "Secretname") ?? GetProp(data, "Secretname") ?? "") ?? "";
        if (id == ChongyangMushroomItemId
            || name == "莎莲娜蘑菇" || name == "莎莲娜磨菇"
            || secret == "莎莲娜蘑菇" || secret == "莎莲娜磨菇")
        {
            label = "莎莲娜蘑菇";
            return true;
        }

        if (id == ChongyangGreenHelmetItemId || name == "绿头盔" || secret == "绿头盔")
        {
            label = "绿头盔";
            return true;
        }

        return false;
    }

    private static bool SendChongyangDrop(string uid, int index, int pile, string label)
    {
        try
        {
            var itemMgr = GetManagerInstance("ItemManager");
            var send = FindSendBackPackMessage(itemMgr);
            if (send == null)
            {
                WriteLog("chongyang drop send miss uid=" + uid);
                return false;
            }

            send.Invoke(itemMgr, new object[] { "丢弃道具", index, pile, uid });
            WriteLog("chongyang drop uid=" + uid + " " + label + " idx=" + index + " pile=" + pile);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("chongyang drop EX uid=" + uid + " " + RootMessage(ex));
            return false;
        }
    }

    private static void BeginChongyangRound()
    {
        _relicMpDone = false;
        _relicMpStep = 0;
        _relicMpPickId = 0;
        _relicMpWaitMs = 0;
        _relicMpWhOpenMs = 0;
        _relicMpWhTabDone = false;
        _chongyangPetChecked = false;
        _chongyangReturnChecked = false;
        _chongyangDropNextMs = 0;
        _chongyangDropLastKey = "";
        _chongyangDropLastFails = 0;
        _chongyangDropSkip.Clear();
        _chongyangWaitMs = 0;
        _chongyangCaveExitNavMs = 0;
        ResetChongyangWalkStuck();
        _chongyangBossLineTried = false;
        _chongyangBossLineWaitMs = 0;
        _chongyangPhase = ChongyangPhasePrep;
    }

    private static void StopChongyang(string reason)
    {
        if (!_chongyangActive)
        {
            Tip("重阳活动：未在运行");
            return;
        }

        var text = string.IsNullOrEmpty(reason) ? "已停止" : reason;
        _chongyangActive = false;
        _superAiChongyangMode = false;
        _chongyangPhase = 0;
        _chongyangNote = text;
        _chongyangOwnsEscort = false;
        _chongyangPaused = false;
        _chongyangSawForceQuit = false;
        _chongyangBossFight = false;
        _chongyangBossSettleAt = 0;
        _chongyangPrevInBattle = false;
        _chongyangDefeatWatchAt = 0;
        StopEscortAlertRing();
        _chongyangCaveExitNavMs = 0;
        ResetChongyangWalkStuck();
        _chongyangBossLineTried = false;
        _chongyangBossLineWaitMs = 0;
        if (_floraHealActive)
        {
            StopFloraHeal("重阳活动停止", false);
        }

        try
        {
            TryDismissItemBankAfterStore(GetMainPlayerUidSafe());
        }
        catch
        {
            // ignore
        }

        if (_escortActive)
        {
            CleanupEscortRuntime(true);
        }

        ChongyangRestoreQueue();
        WriteLog("chongyang stop " + text + " rounds=" + _chongyangRound);
        Tip("重阳活动：" + text);
        TryRebuildEscortTab();
    }

    /// <summary>重阳全程看战败。山魈王打完等 2 秒，队长背包没有重阳信物算失败。</summary>
    private static void TickChongyangDefeatWatch()
    {
        if (!_chongyangActive)
        {
            _chongyangPrevInBattle = false;
            _chongyangBossFight = false;
            _chongyangBossSettleAt = 0;
            return;
        }

        var nowWatch = NowMs();
        if (nowWatch - _chongyangDefeatWatchAt < 250)
        {
            return;
        }

        _chongyangDefeatWatchAt = nowWatch;

        var inBattle = false;
        try
        {
            inBattle = Convert.ToBoolean(GetStaticMember("BattleDataHolder", "IsInBattle") ?? false);
        }
        catch
        {
            // ignore
        }

        if (_chongyangPaused)
        {
            _chongyangPrevInBattle = inBattle;
            return;
        }

        if (inBattle && !_chongyangPrevInBattle)
        {
            _chongyangSawForceQuit = false;
            _chongyangBossFight = false;
            _chongyangBossSettleAt = 0;
        }

        if (inBattle)
        {
            if (IsForceQuitBattleNow())
            {
                _chongyangSawForceQuit = true;
            }

            if (ChongyangSeeBossName())
            {
                _chongyangBossFight = true;
            }
        }

        var exiting = _chongyangPrevInBattle && !inBattle;
        if (exiting && ChongyangSeeBossName())
        {
            _chongyangBossFight = true;
        }

        if (exiting && (_chongyangSawForceQuit || IsForceQuitBattleNow()))
        {
            _chongyangBossFight = false;
            _chongyangBossSettleAt = 0;
            PauseChongyangOnDefeat(null);
        }
        else if (!inBattle)
        {
            MaybeBeginChongyangBossSettle();
        }

        if (_chongyangBossSettleAt > 0 && NowMs() >= _chongyangBossSettleAt)
        {
            FinishChongyangBossSettle();
        }

        _chongyangPrevInBattle = inBattle;
    }

    private static bool ChongyangBossSettleBlocking()
    {
        return _chongyangActive && !_chongyangPaused && _chongyangBossSettleAt > 0;
    }

    /// <summary>山魈王战斗刚结束：先停住脚本，2 秒后再查信物。</summary>
    private static void MaybeBeginChongyangBossSettle()
    {
        if (!_chongyangActive || _chongyangPaused || !_chongyangBossFight || _chongyangBossSettleAt > 0)
        {
            return;
        }

        if (IsInBattleNow())
        {
            return;
        }

        _chongyangBossFight = false;
        _chongyangBossSettleAt = NowMs() + ChongyangBossSettleMs;
        AbortEscortTaskPathFully("chongyang-boss-settle");
        _chongyangNote = "Boss结束，等2秒查重阳信物";
        WriteLog("chongyang boss settle wait 2s");
    }

    private static void FinishChongyangBossSettle()
    {
        var state = ChongyangCaptainToken();
        if (state < 0)
        {
            if (NowMs() < _chongyangBossSettleAt + ChongyangBossSettleMs)
            {
                _chongyangNote = "等队长背包";
                return;
            }

            _chongyangBossSettleAt = 0;
            WriteLog("chongyang boss settle bag unreadable");
            PauseChongyangOnDefeat("读不到队长背包，已暂停");
            return;
        }

        _chongyangBossSettleAt = 0;
        if (state > 0)
        {
            _chongyangNote = "Boss胜利";
            WriteLog("chongyang boss win token");
            Tip("重阳活动：Boss胜利");
            return;
        }

        WriteLog("chongyang boss lose no token");
        PauseChongyangOnDefeat("没有重阳信物，已暂停");
    }

    /// <summary>1=队长背包有重阳信物，0=没有，-1=背包没读到。</summary>
    private static int ChongyangCaptainToken()
    {
        try
        {
            var uid = GetCaptainUid();
            if (string.IsNullOrEmpty(uid))
            {
                return -1;
            }

            var items = FindType("PlayerDataHolder")?.GetMethod(
                    "GetItemDatasFromUid", BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic)
                ?.Invoke(null, new object[] { uid }) as System.Collections.IList;
            if (items == null)
            {
                return -1;
            }

            for (var i = 8; i < items.Count; i++)
            {
                var item = items[i];
                if (item == null || Convert.ToInt32(GetMember(item, "useFlag") ?? 0) != 1)
                {
                    continue;
                }

                var data = GetMember(item, "data") ?? GetProp(item, "data");
                if (data == null)
                {
                    continue;
                }

                var name = Convert.ToString(GetMember(data, "Name") ?? GetProp(data, "Name") ?? "") ?? "";
                var secret = Convert.ToString(GetMember(data, "Secretname") ?? GetProp(data, "Secretname") ?? "") ?? "";
                if (name.IndexOf(ChongyangTokenName, StringComparison.Ordinal) >= 0
                    || secret.IndexOf(ChongyangTokenName, StringComparison.Ordinal) >= 0)
                {
                    return 1;
                }
            }

            return 0;
        }
        catch (Exception ex)
        {
            WriteLog("chongyang token EX: " + RootMessage(ex));
            return -1;
        }
    }

    private static bool ChongyangSeeBossName()
    {
        try
        {
            var dic = FindType("BattleRoleContainer")
                ?.GetField("BattleRoleDic", BindingFlags.Public | BindingFlags.Static)
                ?.GetValue(null) as IDictionary;
            if (dic == null)
            {
                return false;
            }

            var playerIdx = Convert.ToInt32(GetStaticMember("BattleDataHolder", "battlePlayerIndex") ?? -1);
            var allySide = playerIdx < 10;
            foreach (DictionaryEntry kv in dic)
            {
                var role = kv.Value;
                if (role == null)
                {
                    continue;
                }

                var idx = Convert.ToInt32(GetMember(role, "Index") ?? kv.Key ?? -1);
                var mine = (allySide && idx < 10) || (!allySide && idx >= 10);
                if (mine)
                {
                    continue;
                }

                var roleData = GetMember(role, "RoleData");
                var ch = roleData != null ? GetMember(roleData, "Char") : null;
                var name = Convert.ToString(ch != null ? GetMember(ch, "Name") : null) ?? "";
                if (name.IndexOf(ChongyangBossName, StringComparison.Ordinal) >= 0)
                {
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            WriteLog("chongyang boss name EX: " + RootMessage(ex));
        }

        return false;
    }

    /// <summary>战斗里见过 forceQuit。出战后由护航边沿调用。</summary>
    private static void NoteChongyangForceQuit()
    {
        if (_chongyangActive)
        {
            _chongyangSawForceQuit = true;
        }
    }

    /// <summary>战败：停住重阳。护航还在就一起暂停并保留队列。</summary>
    private static void PauseChongyangOnDefeat(string reason)
    {
        if (!_chongyangActive || _chongyangPaused)
        {
            _chongyangSawForceQuit = false;
            return;
        }

        var text = string.IsNullOrEmpty(reason) ? "战败已暂停，点继续重阳" : reason;
        _chongyangPaused = true;
        _chongyangSawForceQuit = false;
        _chongyangBossFight = false;
        _chongyangBossSettleAt = 0;
        _chongyangNote = text;
        AbortEscortTaskPathFully("chongyang-defeat");
        WriteLog("chongyang defeat pause phase=" + _chongyangPhase + " " + text);
        if (_escortActive && !_escortPaused)
        {
            PauseEscort("重阳活动：" + text, true);
        }
        else
        {
            Tip("重阳活动：" + text);
            StartEscortAlertRing();
        }

        TryRebuildEscortTab();
    }

    private static void ResumeChongyang()
    {
        if (!_chongyangPaused)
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

        _chongyangPaused = false;
        _chongyangSawForceQuit = false;
        _chongyangBossFight = false;
        _chongyangBossSettleAt = 0;
        _chongyangNote = "继续";
        Tip("重阳活动：继续");
        WriteLog("chongyang resume phase=" + _chongyangPhase);
        TryRebuildEscortTab();
    }

    private static void TickChongyang()
    {
        if (!_chongyangActive)
        {
            return;
        }

        _superAiChongyangMode = true;
        if (_superAiRelicMode)
        {
            _superAiRelicMode = false;
        }

        var now = NowMs();
        if (_chongyangPaused)
        {
            if (string.IsNullOrEmpty(_chongyangNote))
            {
                _chongyangNote = "战败已暂停，点继续重阳";
            }

            return;
        }

        if (ChongyangBossSettleBlocking())
        {
            _chongyangNote = "Boss结束，等2秒查重阳信物";
            return;
        }

        switch (_chongyangPhase)
        {
            case ChongyangPhasePrep:
                TickChongyangPrep();
                break;
            case ChongyangPhaseHeal:
                TickChongyangHeal(now);
                break;
            case ChongyangPhaseMp:
                TickRelicMp(now);
                break;
            case ChongyangPhasePet:
                TickChongyangPet(now);
                break;
            case ChongyangPhaseEscort:
                TickChongyangEscort();
                break;
            case ChongyangPhaseGap:
                TickChongyangGap(now);
                break;
        }
    }

    private static void TickChongyangGap(long now)
    {
        if (IsInBattleNow())
        {
            _chongyangNote = "战斗中，停留结束后再开下一轮";
            return;
        }

        if (now < _chongyangGapUntilMs)
        {
            var left = (int)(_chongyangGapUntilMs - now);
            _chongyangNote = "下一轮前停留 剩" + FormatLoopGap(left);
            return;
        }

        BeginChongyangRound();
        _chongyangNote = "第" + (_chongyangRound + 1) + "轮 准备治疗";
    }

    private static void TickChongyangPrep()
    {
        if (IsInBattleNow())
        {
            _chongyangNote = "战斗中，等结束再治疗";
            return;
        }

        StartFloraHeal(false);
        if (!_floraHealActive)
        {
            StopChongyang("法兰治疗未能启动");
            return;
        }

        _chongyangPhase = ChongyangPhaseHeal;
        _chongyangNote = "第" + (_chongyangRound + 1) + "轮 法兰治疗";
    }

    private static void TickChongyangHeal(long now)
    {
        if (_floraHealActive)
        {
            _chongyangNote = "法兰治疗 " + (_floraHealNote ?? "");
            return;
        }

        if (!_floraHealLastOk)
        {
            StopChongyang("法兰治疗失败");
            return;
        }

        if (_relicMpDone)
        {
            _chongyangPhase = ChongyangPhasePet;
            _chongyangPetChecked = false;
            _chongyangNote = "治疗完成，检查宠物";
            return;
        }

        if (!_chongyangReturnChecked)
        {
            if (ChongyangDropStillPending(now))
            {
                _chongyangNote = "丢蘑菇和绿头盔";
                return;
            }

            _chongyangReturnChecked = true;
        }

        var uid = GetMainPlayerUidSafe();
        var mp = string.IsNullOrEmpty(uid) ? -1 : ReadMpPond(uid);
        if (mp < 0)
        {
            if (_chongyangWaitMs == 0)
            {
                _chongyangWaitMs = now;
            }

            if (now - _chongyangWaitMs >= 3000)
            {
                StopChongyang("读不到魔池");
            }
            else
            {
                _chongyangNote = "等魔池读数";
            }

            return;
        }

        WriteLog("chongyang mp after return " + mp);
        if (mp < ChongyangMpLow)
        {
            _relicMpStep = 1;
            _relicMpWaitMs = now;
            _relicMpWhTabDone = false;
            _relicMpWhOpenMs = 0;
            _chongyangWaitMs = 0;
            _chongyangPhase = ChongyangPhaseMp;
            _chongyangNote = "魔池" + mp + "，吃料理";
            Tip("重阳活动：魔池" + mp + "，吃料理");
            return;
        }

        _relicMpDone = true;
        _chongyangPhase = ChongyangPhasePet;
        _chongyangPetChecked = false;
        _chongyangNote = "魔池" + mp + "，不用吃料理";
        WriteLog("chongyang skip food mp=" + mp);
    }

    private static void TickChongyangPet(long now)
    {
        if (!_chongyangPetChecked)
        {
            TryEnsureHighestBattlePet("重阳活动");
            _chongyangPetChecked = true;
            _chongyangWaitMs = now;
            _chongyangNote = "已检查出战，准备护航#" + ChongyangMissionId;
            return;
        }

        if (now - _chongyangWaitMs < 500)
        {
            return;
        }

        if (!TryStartChongyangEscort())
        {
            _chongyangWaitMs = now;
        }
    }

    private static void TickChongyangEscort()
    {
        if (_chongyangOwnsEscort && _escortActive)
        {
            if (_chongyangBossLineWaitMs > 0)
            {
                _chongyangNote = "打王前切二线，等1秒";
            }
            else if (_escortHangupTeleportPending)
            {
                _chongyangNote = _escortHangupTeleportLandedMs > 0
                    ? "已到洞窟，1秒后前往亚留特"
                    : "传送奇怪的洞窟怪，再到亚留特村";
            }
            else if (_escortPaused)
            {
                _chongyangNote = string.IsNullOrEmpty(_escortPauseReason)
                    ? "护航已暂停"
                    : _escortPauseReason;
            }
            else
            {
                _chongyangNote = "护航#" + ChongyangMissionId + " " + GetEscortMissionTitleWithStep();
            }

            return;
        }

        if (_chongyangPhase != ChongyangPhaseEscort)
        {
            return;
        }

        StopChongyang("护航已停止");
    }

    private static bool TryStartChongyangEscort()
    {
        string why;
        if (!TryChongyangMissionReady(out why))
        {
            _chongyangNote = why;
            return false;
        }

        if (!_chongyangQueueSaved)
        {
            _chongyangSavedQueue.Clear();
            for (var i = 0; i < _escortQueue.Count; i++)
            {
                _chongyangSavedQueue.Add(_escortQueue[i]);
            }

            _chongyangSavedIndex = _escortQueueIndex;
            _chongyangQueueSaved = true;
        }

        if (_escortActive)
        {
            CleanupEscortRuntime(true);
        }

        _escortQueue.Clear();
        _escortQueue.Add(new EscortCandidate
        {
            Id = ChongyangMissionId,
            Title = why,
            Status = "重阳"
        });
        _chongyangOwnsEscort = true;
        _chongyangCaveExitNavMs = 0;
        _chongyangBossLineTried = false;
        _chongyangBossLineWaitMs = 0;
        _chongyangPhase = ChongyangPhaseEscort;
        try
        {
            StartEscortQueue();
        }
        catch (Exception ex)
        {
            WriteLog("chongyang escort EX " + RootMessage(ex));
            StopChongyang("护航启动失败");
            return false;
        }

        if (_chongyangPhase != ChongyangPhaseEscort)
        {
            return true;
        }

        if (!_escortActive)
        {
            StopChongyang("护航未能启动");
            return false;
        }

        _chongyangNote = "开始护航#" + ChongyangMissionId;
        WriteLog("chongyang escort start id=" + ChongyangMissionId);
        return true;
    }

    /// <summary>能护航时 out 任务名。不能护航时 out 等待原因。</summary>
    private static bool TryChongyangMissionReady(out string titleOrWhy)
    {
        titleOrWhy = "";
        try
        {
            var mission = GetMissionDataById(ChongyangMissionId);
            if (mission == null)
            {
                titleOrWhy = "找不到任务#" + ChongyangMissionId + "，等待接取";
                return false;
            }

            var st = Convert.ToString(GetMember(mission, "taskstatus") ?? "") ?? "";
            if (st.EndsWith("Ended", StringComparison.Ordinal) || st == "2")
            {
                titleOrWhy = "任务#" + ChongyangMissionId + "已结束，等待可接";
                return false;
            }

            var title = Convert.ToString(GetMember(mission, "title") ?? "") ?? "";
            titleOrWhy = string.IsNullOrEmpty(title) ? ("#" + ChongyangMissionId) : title;
            return true;
        }
        catch (Exception ex)
        {
            titleOrWhy = "读任务失败";
            WriteLog("chongyang mission EX " + RootMessage(ex));
            return false;
        }
    }

    private static void ChongyangOnMissionDone(int doneId)
    {
        _chongyangRound++;
        _chongyangOwnsEscort = false;
        WriteLog("chongyang mission done id=" + doneId + " round=" + _chongyangRound);
        CleanupEscortRuntime(false);
        ChongyangRestoreQueue();
        var gap = RollLoopGapMs();
        _chongyangGapUntilMs = NowMs() + gap;
        _chongyangPhase = ChongyangPhaseGap;
        AbortEscortTaskPathFully("chongyang-loop-gap");
        var gapText = FormatLoopGap(gap);
        _chongyangNote = "第" + _chongyangRound + "轮完成，停留" + gapText;
        Tip("重阳活动：第" + _chongyangRound + "轮完成，停留" + gapText);
        WriteLog("chongyang loop gap ms=" + gap);
        TryRebuildEscortTab();
    }

    /// <summary>最后一步交完会跳回第一步，奖励已发，但任务不会变成已结束。</summary>
    private static bool TryChongyangRoundWrapped(int prevStep, int stepNum)
    {
        if (!_chongyangOwnsEscort || _escortMissionId != ChongyangMissionId)
        {
            return false;
        }

        if (prevStep != ChongyangLastStep || stepNum != ChongyangFirstStep)
        {
            return false;
        }

        WriteLog("chongyang round wrap " + prevStep + "->" + stepNum);
        AbortEscortTaskPathFully("chongyang-round-wrap");
        ChongyangOnMissionDone(_escortMissionId);
        return true;
    }

    /// <summary>
    /// 前往亚留特这一步：人在法兰或别的图就先挂机传送到洞窟，
    /// 走到洞窟出口进芙蕾雅，再走到村口传送进亚留特。不要在法兰点任务。
    /// 返回 true 表示这拍先别点任务。
    /// </summary>
    private static bool TryHoldChongyangYaliute(long now)
    {
        if (!_chongyangOwnsEscort || _escortMissionId != ChongyangMissionId
            || GetEscortMissionStepNum() != ChongyangYaliuteStep)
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

        if (floor == ChongyangYaliuteFloor)
        {
            if (_escortHangupTeleportExpectFloor == ZhongyuanHangupBFloor)
            {
                _escortHangupTeleportPending = false;
            }

            return false;
        }

        try
        {
            if (Convert.ToBoolean(GetStaticMember("BattleDataHolder", "IsInBattle") ?? false))
            {
                return true;
            }
        }
        catch
        {
            // ignore
        }

        if (floor == ChongyangFieldFloor)
        {
            _escortHangupTeleportPending = false;
            TickChongyangLocalWalkWithUnstuck(
                now, ChongyangFieldFloor, ChongyangFieldGateX, ChongyangFieldGateY, "芙蕾雅进亚留特");
            _chongyangNote = _chongyangWalkStuckPending ? "卡楼梯，挪一格后继续" : "芙蕾雅进亚留特";
            return true;
        }

        if (floor == ZhongyuanHangupBFloor)
        {
            if (_escortHangupTeleportLandedMs <= 0)
            {
                _escortHangupTeleportLandedMs = now;
            }

            if (now - _escortHangupTeleportLandedMs < ChongyangAfterTeleportNavMs)
            {
                AbortEscortTaskPathFully("chongyang-hangup-landed");
                _chongyangNote = "已到洞窟，1秒后出洞";
                return true;
            }

            TickChongyangLocalWalkWithUnstuck(
                now, ZhongyuanHangupBFloor, ChongyangCaveExitX, ChongyangCaveExitY, "走出洞窟");
            _chongyangNote = _chongyangWalkStuckPending ? "卡楼梯，挪一格后继续" : "走出洞窟去亚留特";
            return true;
        }

        if (_escortHangupTeleportPending
            && now - _escortHangupTeleportAtMs < EscortHangupTeleportWaitMs)
        {
            AbortEscortTaskPathFully("chongyang-wait-cave");
            _chongyangNote = "传送奇怪的洞窟怪，再到亚留特村";
            return true;
        }

        _escortHangupTeleportPending = false;
        if (!IsLocalCaptain())
        {
            return true;
        }

        if (!TrySendHangupTeleport(ZhongyuanHangupBId))
        {
            WriteLog("chongyang hangup-teleport send fail");
            return true;
        }

        _escortHangupTeleportPending = true;
        _escortHangupTeleportAtMs = now;
        _escortHangupTeleportLandedMs = 0;
        _escortHangupTeleportExpectFloor = ZhongyuanHangupBFloor;
        _chongyangCaveExitNavMs = 0;
        _chongyangNote = "传送奇怪的洞窟怪，再到亚留特村";
        Tip("重阳活动：已传送奇怪的洞窟怪");
        WriteLog("chongyang hangup-teleport floor=" + ZhongyuanHangupBFloor);
        return true;
    }

    private static void ResetChongyangWalkStuck()
    {
        _chongyangWalkFloor = int.MinValue;
        _chongyangWalkStuckX = int.MinValue;
        _chongyangWalkStuckY = int.MinValue;
        _chongyangWalkStuckMs = 0;
        _chongyangWalkStuckPending = false;
        _chongyangWalkStuckMoveAtMs = 0;
        _chongyangWalkStuckTries = 0;
    }

    /// <summary>
    /// 洞窟和芙蕾雅这段不点任务，护航的卡楼梯检测进不来。
    /// 人在动就别打断；停满 5 秒就随机挪一格，再继续走向出口。
    /// </summary>
    private static void TickChongyangLocalWalkWithUnstuck(long now, int floor, int x, int y, string label)
    {
        if (_chongyangWalkFloor != floor)
        {
            _chongyangWalkFloor = floor;
            _chongyangCaveExitNavMs = 0;
            _chongyangWalkStuckPending = false;
            _chongyangWalkStuckMs = now;
            _chongyangWalkStuckTries = 0;
            _chongyangWalkStuckX = int.MinValue;
            _chongyangWalkStuckY = int.MinValue;
        }

        if (_chongyangWalkStuckPending)
        {
            if (now - _chongyangWalkStuckMoveAtMs < StuckResumeDelayMs)
            {
                return;
            }

            _chongyangWalkStuckPending = false;
            _chongyangWalkStuckMs = now;
            if (TryGetPlayerXY(out var sx, out var sy))
            {
                _chongyangWalkStuckX = sx;
                _chongyangWalkStuckY = sy;
            }

            _chongyangCaveExitNavMs = now;
            AbortEscortTaskPathFully("chongyang-walk-after-step");
            string resumeHow;
            TryChongyangLocalWalk(floor, x, y, out resumeHow);
            WriteLog("chongyang walk resume " + label + " " + resumeHow);
            return;
        }

        var moved = false;
        if (TryGetPlayerXY(out var px, out var py))
        {
            moved = px != _chongyangWalkStuckX || py != _chongyangWalkStuckY;
            if (moved)
            {
                _chongyangWalkStuckX = px;
                _chongyangWalkStuckY = py;
                _chongyangWalkStuckMs = now;
                _chongyangWalkStuckTries = 0;
            }
            else if (_chongyangWalkStuckMs <= 0)
            {
                _chongyangWalkStuckMs = now;
            }
        }

        var idle = _chongyangWalkStuckMs > 0 ? now - _chongyangWalkStuckMs : 0;
        if (_chongyangCaveExitNavMs > 0 && !moved && idle >= StuckIdleMs)
        {
            _chongyangWalkStuckTries++;
            WriteLog("chongyang walk stuck " + label + " tries=" + _chongyangWalkStuckTries
                     + " xy=" + _chongyangWalkStuckX + "," + _chongyangWalkStuckY);
            if (_chongyangWalkStuckTries >= EscortMaxRecoverFails)
            {
                _chongyangWalkStuckTries = 0;
                _chongyangWalkStuckMs = now;
                PauseEscort("卡楼梯多次未解开，已暂停，请手动处理后点继续", true);
                return;
            }

            if (TryRandomStepOne())
            {
                _chongyangWalkStuckPending = true;
                _chongyangWalkStuckMoveAtMs = now;
                _chongyangWalkStuckMs = now;
                Tip((_halloweenOwnsEscort && _escortMissionId == HalloweenMissionId ? "万圣活动" : "重阳活动")
                    + "：卡楼梯，挪一格后继续");
                WriteLog("chongyang random step " + label);
                return;
            }

            _chongyangWalkStuckMs = now;
        }

        if (moved && _chongyangCaveExitNavMs > 0)
        {
            return;
        }

        if (_chongyangCaveExitNavMs > 0 && now - _chongyangCaveExitNavMs < 2000)
        {
            return;
        }

        _chongyangCaveExitNavMs = now;
        string how;
        TryChongyangLocalWalk(floor, x, y, out how);
        WriteLog("chongyang local " + label + " " + how);
    }

    /// <summary>同图走到坐标。只用 GeneralPointMoveTo，避免任务寻路绕回法兰。</summary>
    private static bool TryChongyangLocalWalk(int floor, int x, int y, out string how)
    {
        how = "";
        object mapPoint;
        if (!TryMakeNavMapPoint(floor, x, y, out mapPoint))
        {
            how = "MapPoint创建失败";
            return false;
        }

        try
        {
            var pm = GetManagerInstance("PlayerManager");
            var entity = GetProp(pm, "playerEntity") ?? GetMember(pm, "playerEntity");
            if (entity != null && InvokeNavWithMapPoint(entity, "GeneralPointMoveTo", mapPoint))
            {
                how = "GeneralPointMoveTo";
                return true;
            }
        }
        catch (Exception ex)
        {
            how = RootMessage(ex);
            return false;
        }

        how = "GeneralPointMoveTo失败";
        return false;
    }

    /// <summary>旧入口。亚留特这一步交给 <see cref="TryHoldChongyangYaliute"/>。</summary>
    private static bool TryStartChongyangCaveTeleport(int stepNum, string reason)
    {
        if (stepNum != ChongyangYaliuteStep)
        {
            return false;
        }

        var hold = TryHoldChongyangYaliute(NowMs());
        if (hold)
        {
            WriteLog("chongyang yaliute hold " + reason);
        }

        return hold;
    }

    /// <summary>雪山之顶还没切完二线时，先别点挑战。</summary>
    private static bool ChongyangBossLineBlocksClick()
    {
        return _chongyangOwnsEscort
               && _escortMissionId == ChongyangMissionId
               && (!_chongyangBossLineTried || _chongyangBossLineWaitMs > 0);
    }

    /// <summary>
    /// 到达雪山之顶、点挑战之前切一次二线。发出去就等 1 秒再继续；
    /// 已在二线、没有二线或发包失败都当没切成，马上继续打。
    /// </summary>
    private static bool TryTickChongyangBossLine(long now)
    {
        if (!_chongyangOwnsEscort || _escortMissionId != ChongyangMissionId)
        {
            return false;
        }

        if (_chongyangBossLineWaitMs > 0)
        {
            AbortEscortTaskPathFully("chongyang-line2");
            if (now - _chongyangBossLineWaitMs < 1000)
            {
                return true;
            }

            _chongyangBossLineWaitMs = 0;
            ClickEscortTaskNav("chongyang-after-line2");
            return true;
        }

        if (_chongyangBossLineTried || !IsChongyangBossDialog())
        {
            return false;
        }

        try
        {
            if (Convert.ToBoolean(GetStaticMember("BattleDataHolder", "IsInBattle") ?? false))
            {
                return false;
            }
        }
        catch
        {
            // ignore
        }

        _chongyangBossLineTried = true;
        if (!TryChongyangSwitchToSecondLine())
        {
            WriteLog("chongyang line2 not sent, continue boss");
            return false;
        }

        AbortEscortTaskPathFully("chongyang-line2");
        _chongyangBossLineWaitMs = now;
        _chongyangNote = "打王前切二线";
        Tip("重阳活动：打王前切到二线");
        return true;
    }

    /// <summary>线路按 LineId 排序后的第 2 条。已在该线或失败返回 false，不打断打王。</summary>
    private static bool TryChongyangSwitchToSecondLine()
    {
        try
        {
            var role = GetManagerInstance("RoleManager");
            var info = role == null ? null : (GetProp(role, "OnLineInfo") ?? GetMember(role, "OnLineInfo"));
            if (info == null)
            {
                return false;
            }

            var cur = Convert.ToInt32(GetProp(info, "LineId") ?? GetMember(info, "LineId") ?? -1);
            var linesObj = GetProp(info, "LineInfos") ?? GetMember(info, "LineInfos");
            var list = linesObj as System.Collections.IList;
            if (list == null || list.Count < 2)
            {
                return false;
            }

            var line = list[1];
            if (line == null)
            {
                return false;
            }

            var id = Convert.ToInt32(GetProp(line, "LineId") ?? GetMember(line, "LineId") ?? -1);
            if (id <= 0 || id == cur)
            {
                return false;
            }

            var uid = Convert.ToString(GetStaticMember("PlayerDataHolder", "MainPlayerUid") ?? "");
            if (string.IsNullOrEmpty(uid))
            {
                uid = GetCaptainUid();
            }

            if (string.IsNullOrEmpty(uid))
            {
                return false;
            }

            var send = role.GetType().GetMethod(
                "SendSwitchServer",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(int) },
                null);
            if (send == null)
            {
                return false;
            }

            send.Invoke(role, new object[] { uid, id });
            WriteLog("chongyang line2 id=" + id + " from=" + cur);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("chongyang line2 skip " + RootMessage(ex));
            return false;
        }
    }

    private static void ChongyangRestoreQueue()
    {
        if (!_chongyangQueueSaved)
        {
            return;
        }

        _escortQueue.Clear();
        for (var i = 0; i < _chongyangSavedQueue.Count; i++)
        {
            _escortQueue.Add(_chongyangSavedQueue[i]);
        }

        _escortQueueIndex = _chongyangSavedIndex;
        _chongyangSavedQueue.Clear();
        _chongyangSavedIndex = -1;
        _chongyangQueueSaved = false;
    }
}
