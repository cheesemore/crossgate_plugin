using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

/// <summary>
/// 魔域幻境循环。进挑战界面之前跟魔物遗迹相同：5 人、治疗、补魔、回登入点、二线、43100(147,151)、43186(15,5)。
/// 然后打开第 7 页。难度 1/2/3 对应普通 80、困难 100、炼狱 120（LayerId 22/23/24），队长全包。
/// 全队价写死：钻石 500/1000/1500，金币 100000/200000/300000。货币种类看设置。
/// 战斗结束后背包里要有名字含「天赋书」的道具，全队存进超级银行的账号道具仓，再开下一轮。没有就当战败停止。
/// </summary>
public static partial class SeqChapterTestUi
{
    private static bool _illusionActive;
    private static int _illusionPhase;
    private static long _illusionPhaseAtMs;
    private static long _illusionLastActionMs;
    private static bool _illusionPrevInBattle;
    private static string _illusionNote = "";
    private static int _illusionRound;
    private static bool _illusionLoginLineSent;
    private static long _illusionLoopGapUntilMs;
    private static readonly List<string> _illusionBankUids = new List<string>();
    private static int _illusionBankIndex;
    private static int _illusionBankFail;
    private static bool _illusionBankAwait;
    private static bool _illusionBankAny;
    private static long _illusionBankAtMs;

    private const int IllusionDungeonId = 104;
    /// <summary>难度 1 普通、2 困难、3 炼狱。默认 3，和原来固定的 120 级一样。</summary>
    private const int IllusionDiffDefault = 3;
    private const int IllusionDiffMax = 3;
    private static readonly int[] IllusionLayerByDiff = { 0, 22, 23, 24 };
    private static readonly int[] IllusionLevelByDiff = { 0, 80, 100, 120 };
    private static readonly string[] IllusionDiffTitle = { "", "普通", "困难", "炼狱" };
    private static readonly long[] IllusionDiamondByDiff = { 0, 500, 1000, 1500 };
    private static readonly long[] IllusionGoldByDiff = { 0, 100000, 200000, 300000 };
    private static int _illusionDiff = IllusionDiffDefault;
    private static bool _illusionDiffLoaded;
    private const string IllusionDiffFileName = "SeqChapterIllusionDiff.txt";
    /// <summary>确认进场时货币写在 PriceType：钻石 1，金币 2。队长全包写在 BuyIndex=2。</summary>
    private const int IllusionPriceTypeDiamond = 1;
    private const int IllusionPriceTypeGold = 2;
    private const int IllusionBuyIndexTeam = 2;
    private const string IllusionBookKeyword = "天赋书";
    private const string IllusionPayFileName = "SeqChapterIllusionPay.txt";
    private static bool _illusionPayDiamond;
    private static bool _illusionPayLoaded;

    private const int IllusionPhasePrep = 1;
    private const int IllusionPhaseHeal = 2;
    private const int IllusionPhaseMp = 3;
    private const int IllusionPhaseWaitLogin = 4;
    private const int IllusionPhaseWalkGate = 5;
    private const int IllusionPhaseWaitWarp = 6;
    private const int IllusionPhaseWalkDoor = 7;
    private const int IllusionPhaseFetch = 8;
    private const int IllusionPhaseWaitInfo = 9;
    private const int IllusionPhaseWaitBattle = 10;
    private const int IllusionPhaseBattle = 11;
    private const int IllusionPhaseBank = 12;
    private const int IllusionPhaseLoopGap = 13;

    private static void ToggleIllusionLoop()
    {
        if (_illusionActive)
        {
            StopIllusionLoop("已手动停止");
            return;
        }

        StartIllusionLoop();
    }

    private static void StartIllusionLoop()
    {
        if (_relicActive)
        {
            StopRelicLoop("已切换到魔域幻境");
        }

        if (_relicNewActive)
        {
            StopRelicNewLoop("已切换到魔域幻境");
        }

        if (_chongyangActive)
        {
            StopChongyang("已切换到魔域幻境");
        }

        if (IsInBattleNow())
        {
            Tip("魔域幻境：战斗中不能启动");
            return;
        }

        if (_dragonLoopActive || _midAutumnLoopActive || _escortActive || _escortPicking || _baptismPrepActive)
        {
            CancelEscort(true, "已切换到魔域幻境");
        }

        var uid = GetCaptainUid();
        if (string.IsNullOrEmpty(uid))
        {
            Tip("魔域幻境：没有队长");
            return;
        }

        if (!IsLocalCaptain())
        {
            Tip("魔域幻境：只有队长可以发起");
            return;
        }

        if (_floraHealActive || _dojoRunActive || _dojoHellActive || _fullScriptActive || _brownActive || _petSplitActive || _hangNavActive || _sellStoneActive)
        {
            Tip("魔域幻境：请先停掉治疗、百人或全套脚本");
            return;
        }

        if (!IsSuperAiModeAllowed(_battleMode))
        {
            Tip("魔域幻境：请先到战斗页选常规，才能开AI战斗");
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

        var illusionClosed = SuppressSuperAiModesForIllusion();

        if (!_superAiIllusionMode)
        {
            _superAiIllusionMode = true;
            Tip("AI魔域已开启" + illusionClosed);
            WriteLog("illusion enable AI魔域");
        }

        if (_tab == TabSuperAi)
        {
            ClearBody();
            BuildSuperAiBody();
            RefreshTabButtonLabels();
        }

        ApplyRelicSkipAnimDelays();
        _illusionActive = true;
        _illusionPrevInBattle = false;
        _illusionRound = 0;
        BeginIllusionRound();
        WriteLog("illusion start diff=" + IllusionDiffNow() + " layer=" + IllusionLayerNow() + " pay=" + IllusionPayName());
        Tip("魔域幻境已开启：" + IllusionDiffLabel() + "，队长全包，" + IllusionPayName());
        TryRebuildEscortTab();
    }

    private static void StopIllusionLoop(string reason)
    {
        if (!_illusionActive)
        {
            Tip("魔域幻境：未在运行");
            return;
        }

        var phase = _illusionPhase;
        _illusionActive = false;
        _illusionPhase = 0;
        _illusionPrevInBattle = false;
        _illusionNote = reason ?? "";
        try
        {
            StopTaskNavigation(false);
        }
        catch
        {
            // ignore
        }

        TryCloseExistingUiPanel("BOSSChallengePanel");
        if (phase == IllusionPhaseMp || phase == IllusionPhaseBank)
        {
            CloseIllusionAccountBankUi();
        }

        if (_floraHealActive && (phase == IllusionPhaseHeal || phase == IllusionPhasePrep))
        {
            StopFloraHeal("魔域幻境已停止", false);
        }

        var text = string.IsNullOrEmpty(reason) ? "已停止" : reason;
        var defeat = text.IndexOf("战败", StringComparison.Ordinal) >= 0;
        WriteLog("illusion stop " + text);
        Tip(defeat ? "魔域幻境战败：" + text : "魔域幻境：" + text);
        TryRebuildEscortTab();
    }

    private static void BeginIllusionRound()
    {
        _illusionRound++;
        _relicMpDone = false;
        _relicMpStep = 0;
        _relicMpPickId = 0;
        IllusionEnter(IllusionPhasePrep, "第" + _illusionRound + "轮");
    }

    private static void IllusionEnter(int phase, string note)
    {
        _illusionPhase = phase;
        _illusionPhaseAtMs = NowMs();
        _illusionLastActionMs = 0;
        _illusionNote = note ?? "";
        if (phase == IllusionPhaseWaitLogin)
        {
            _illusionLoginLineSent = false;
        }

        if (phase == IllusionPhaseFetch)
        {
            TryEnsureHighestBattlePet("魔域幻境");
        }

        WriteLog("illusion phase=" + phase + " " + _illusionNote);
    }

    private static string IllusionPhaseText()
    {
        switch (_illusionPhase)
        {
            case IllusionPhasePrep: return "检查队伍货币";
            case IllusionPhaseHeal: return "法兰治疗";
            case IllusionPhaseMp: return "吃锅子补魔";
            case IllusionPhaseWaitLogin: return "回登入点";
            case IllusionPhaseWalkGate: return "走向43100门口";
            case IllusionPhaseWaitWarp: return "等切到43186";
            case IllusionPhaseWalkDoor: return "走向挑战点";
            case IllusionPhaseFetch: return "打开魔域幻境";
            case IllusionPhaseWaitInfo: return "等回包";
            case IllusionPhaseWaitBattle: return "等进战";
            case IllusionPhaseBattle: return "战斗中";
            case IllusionPhaseBank: return "存天赋书";
            case IllusionPhaseLoopGap: return "下一轮前停留";
            default: return "运行中";
        }
    }

    private static string FormatIllusionStatus()
    {
        return "魔域幻境: 第" + _illusionRound + "轮 " + IllusionDiffLabel() + " 队长全包 " + IllusionPayName()
               + "\n" + IllusionPhaseText()
               + (string.IsNullOrEmpty(_illusionNote) ? "" : "\n" + _illusionNote);
    }

    private static void TickIllusionLoop()
    {
        if (!_illusionActive)
        {
            return;
        }

        var now = NowMs();
        var inBattle = IsInBattleNow();
        if (inBattle && IsForceQuitBattleNow())
        {
            StopIllusionLoop("战败，已停止");
            return;
        }

        if (_illusionPrevInBattle && !inBattle)
        {
            _illusionPrevInBattle = false;
            if (IsForceQuitBattleNow())
            {
                StopIllusionLoop("战败，已停止");
                return;
            }

            if (_illusionPhase == IllusionPhaseBattle || _illusionPhase == IllusionPhaseWaitBattle)
            {
                BeginIllusionBookBank();
            }

            return;
        }

        _illusionPrevInBattle = inBattle;
        if (inBattle)
        {
            if (_illusionPhase == IllusionPhaseWaitBattle)
            {
                TryCloseExistingUiPanel("BOSSChallengePanel");
                IllusionEnter(IllusionPhaseBattle, "战斗中");
            }

            return;
        }

        switch (_illusionPhase)
        {
            case IllusionPhasePrep:
                TickIllusionPrep();
                break;
            case IllusionPhaseHeal:
                TickIllusionHeal(now);
                break;
            case IllusionPhaseMp:
                TickRelicMp(now);
                if (_illusionActive && _illusionPhase == IllusionPhaseMp)
                {
                    _illusionNote = _relicNote;
                }

                break;
            case IllusionPhaseWaitLogin:
                TickIllusionWaitLogin(now);
                break;
            case IllusionPhaseWalkGate:
                TickIllusionPointWalk(now, RelicLoginFloor, RelicLoginX, RelicLoginY, IllusionPhaseWaitWarp, "已到门口");
                break;
            case IllusionPhaseWaitWarp:
                TickIllusionWaitWarp(now);
                break;
            case IllusionPhaseWalkDoor:
                TickIllusionPointWalk(now, RelicDoorFloor, RelicDoorX, RelicDoorY, IllusionPhaseFetch, "已到挑战点");
                break;
            case IllusionPhaseFetch:
                TickIllusionFetch(now);
                break;
            case IllusionPhaseWaitInfo:
                TickIllusionWaitInfo(now);
                break;
            case IllusionPhaseWaitBattle:
                TickIllusionWaitBattle(now);
                break;
            case IllusionPhaseBank:
                TickIllusionBank(now);
                break;
            case IllusionPhaseLoopGap:
                TickIllusionLoopGap(now);
                break;
        }
    }

    private static bool TryIllusionTeamPay(out string why)
    {
        why = "";
        var uid = GetCaptainUid();
        var teamNum = GetEscortTeamNum();
        EnsureIllusionPayLoaded();
        var parts = new List<string>();
        if (teamNum != RelicRequiredTeam)
        {
            parts.Add("队伍需5人（现" + teamNum + "）");
        }

        if (_illusionPayDiamond)
        {
            var diamond = GetPlayerCrystal(uid);
            var needDiamond = IllusionDiamondNow();
            if (diamond < needDiamond)
            {
                parts.Add("队长钻石" + diamond + "（需" + needDiamond + "）");
            }
        }
        else
        {
            var gold = GetPlayerUnbindGold(uid);
            var needGold = IllusionGoldNow();
            if (gold < needGold)
            {
                parts.Add("队长非绑定金币" + gold + "（需" + needGold + "）");
            }
        }

        if (parts.Count == 0)
        {
            return true;
        }

        why = string.Join("，", parts.ToArray());
        return false;
    }

    private static void TickIllusionPrep()
    {
        string why;
        if (!TryIllusionTeamPay(out why))
        {
            StopIllusionLoop(why);
            return;
        }

        if (_floraHealActive)
        {
            _illusionNote = "等治疗结束";
            return;
        }

        StartFloraHeal(false);
        if (!_floraHealActive)
        {
            StopIllusionLoop("法兰治疗未能启动");
            return;
        }

        IllusionEnter(IllusionPhaseHeal, "第" + _illusionRound + "轮 法兰治疗");
    }

    private static void TickIllusionHeal(long now)
    {
        if (_floraHealActive)
        {
            _illusionNote = "法兰治疗 " + (_floraHealNote ?? "");
            return;
        }

        if (!_floraHealLastOk)
        {
            StopIllusionLoop("法兰治疗失败");
            return;
        }

        if (_illusionLastActionMs == 0)
        {
            _illusionPhaseAtMs = now;
        }

        if (!_relicMpDone)
        {
            var uid = GetMainPlayerUidSafe();
            var mp = string.IsNullOrEmpty(uid) ? -1 : ReadMpPond(uid);
            if (mp < 0)
            {
                if (_illusionLastActionMs == 0)
                {
                    _illusionLastActionMs = now;
                }

                if (now - _illusionPhaseAtMs >= 3000)
                {
                    StopIllusionLoop("读不到魔池");
                }
                else
                {
                    _illusionNote = "等魔池读数";
                }

                return;
            }

            WriteLog("illusion mp after heal " + mp);
            if (mp < RelicMpLow)
            {
                _relicMpStep = 1;
                _relicMpWaitMs = now;
                _relicMpWhTabDone = false;
                _relicMpWhOpenMs = 0;
                _relicPhaseAtMs = now;
                IllusionEnter(IllusionPhaseMp, "魔池" + mp + "，吃锅子");
                Tip("魔域幻境：魔池" + mp + "，准备吃锅子");
                return;
            }

            _relicMpDone = true;
        }

        if (_illusionLastActionMs != 0 && now - _illusionLastActionMs < RelicNavRetryMs)
        {
            _illusionNote = "准备回登入点";
            return;
        }

        if (TrySendRelicLoginGate())
        {
            IllusionEnter(IllusionPhaseWaitLogin, "已回登入点");
            return;
        }

        _illusionLastActionMs = now;
        if (now - _illusionPhaseAtMs >= RelicMapWaitMs)
        {
            StopIllusionLoop("回登入点失败");
            return;
        }

        _illusionNote = "回登入点未发出";
    }

    private static void TickIllusionWaitLogin(long now)
    {
        var waited = now - _illusionPhaseAtMs;
        int floor;
        string floorName;
        int mapRes;
        TryGetCurrentMapInfo(out floor, out floorName, out mapRes);
        if (!_illusionLoginLineSent)
        {
            if (waited < RelicSettleMs)
            {
                _illusionNote = "回登入点后等 1 秒 现" + floor;
                return;
            }

            TryRelicSwitchToSecondLine();
            _illusionLoginLineSent = true;
            _illusionLastActionMs = now;
            _illusionNote = "切到二线";
            return;
        }

        if (now - _illusionLastActionMs < RelicSettleMs)
        {
            _illusionNote = "切二线后等 1 秒 现" + floor;
            return;
        }

        if (floor == RelicLoginFloor)
        {
            IllusionEnter(IllusionPhaseWalkGate, "已到" + RelicLoginFloor);
            return;
        }

        if (waited >= RelicMapWaitMs)
        {
            StopIllusionLoop("回登入点后不是" + RelicLoginFloor + "（现" + floor + " " + floorName + "）");
            return;
        }

        _illusionNote = "等地图" + RelicLoginFloor + " 现" + floor + " " + floorName;
    }

    private static void TickIllusionWaitWarp(long now)
    {
        var waited = now - _illusionPhaseAtMs;
        int floor;
        string floorName;
        int mapRes;
        TryGetCurrentMapInfo(out floor, out floorName, out mapRes);
        if (waited < RelicSettleMs)
        {
            _illusionNote = "门口等 1 秒 现" + floor;
            return;
        }

        if (floor == RelicDoorFloor)
        {
            IllusionEnter(IllusionPhaseWalkDoor, "已到" + RelicDoorFloor);
            return;
        }

        if (waited >= RelicMapWaitMs)
        {
            StopIllusionLoop("门口没有切到" + RelicDoorFloor + "（现" + floor + " " + floorName + "）");
            return;
        }

        _illusionNote = "等切图" + RelicDoorFloor + " 现" + floor;
    }

    private static void TickIllusionPointWalk(long now, int floor, int x, int y, int nextPhase, string note)
    {
        int cur;
        string floorName;
        int mapRes;
        TryGetCurrentMapInfo(out cur, out floorName, out mapRes);
        if (floor == RelicLoginFloor && cur == RelicDoorFloor)
        {
            IllusionEnter(IllusionPhaseWaitWarp, "已切到" + cur);
            return;
        }

        int px;
        int py;
        if (!TryGetPlayerXY(out px, out py))
        {
            _illusionNote = "读不到坐标";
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

            IllusionEnter(nextPhase, note + " " + px + "," + py);
            return;
        }

        if (now - _illusionPhaseAtMs >= RelicWalkWaitMs)
        {
            StopIllusionLoop("没走到 " + x + "," + y + "（现" + cur + " " + px + "," + py + "）");
            return;
        }

        if (cur != floor)
        {
            _illusionNote = "等地图" + floor + " 现" + cur + " " + floorName;
            return;
        }

        if (_illusionLastActionMs == 0 || now - _illusionLastActionMs >= RelicNavRetryMs)
        {
            string how;
            if (TryNavigateTo(floor, x, y, out how))
            {
                _illusionNote = "走向 " + x + "," + y + " " + how + " 现" + px + "," + py;
            }
            else
            {
                _illusionNote = "寻路失败 " + how + " 现" + px + "," + py;
            }

            _illusionLastActionMs = now;
        }
    }

    private static void TickIllusionFetch(long now)
    {
        var uid = GetCaptainUid();
        if (TryOpenIllusionChallengeTab(uid))
        {
            IllusionEnter(IllusionPhaseWaitInfo, "已切魔域幻境，等回包");
            return;
        }

        if (_illusionPhaseAtMs > 0 && now - _illusionPhaseAtMs >= 5000)
        {
            StopIllusionLoop("打开挑战失败");
            return;
        }

        _illusionNote = "正在打开挑战";
    }

    private static bool TryOpenIllusionChallengeTab(string uid)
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

        if (string.IsNullOrEmpty(uid))
        {
            return false;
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
            "OnValueChangeTab7",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            new[] { typeof(bool) },
            null);
        if (tab != null)
        {
            tab.Invoke(panel, new object[] { true });
            WriteLog("illusion open tab7 uid=" + uid);
            return true;
        }

        return TrySendCrystalAndSwMsg("获取数据", IllusionDungeonId, 0, uid);
    }

    private static void TickIllusionWaitInfo(long now)
    {
        object info;
        int dung;
        int remain;
        var ready = TryReadCrystalChallengeInfo(out info, out dung, out remain) && dung == IllusionDungeonId;
        var waited = now - _illusionPhaseAtMs;
        if (ready && waited >= 1000)
        {
            var uid = GetCaptainUid();
            if (!TrySendIllusionChallenge(uid))
            {
                StopIllusionLoop("挑战发包失败");
                return;
            }

            IllusionEnter(IllusionPhaseWaitBattle, "已发队长全包 " + IllusionPayName());
            return;
        }

        if (waited >= RelicInfoWaitMs)
        {
            StopIllusionLoop("没等到魔域幻境数据");
            return;
        }

        _illusionNote = ready ? "数据已到，稍等" : "等魔域幻境回包 " + (waited / 1000) + "s";
    }

    private static bool TrySendIllusionChallenge(string uid)
    {
        try
        {
            var mgr = GetManagerInstance("BountyOfferedManager");
            if (mgr == null || string.IsNullOrEmpty(uid))
            {
                return false;
            }

            var send = mgr.GetType().GetMethod(
                "SendIllusionChallenge",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(int), typeof(int), typeof(int), typeof(string) },
                null);
            if (send == null)
            {
                WriteLog("illusion SendIllusionChallenge missing");
                return false;
            }

            EnsureIllusionPayLoaded();
            var priceType = _illusionPayDiamond ? IllusionPriceTypeDiamond : IllusionPriceTypeGold;
            var layerId = IllusionLayerNow();
            send.Invoke(mgr, new object[] { layerId, priceType, IllusionBuyIndexTeam, uid });
            WriteLog("illusion challenge diff=" + IllusionDiffNow() + " layer=" + layerId
                     + " price=" + priceType
                     + " buy=" + IllusionBuyIndexTeam
                     + " 队长全包 " + IllusionPayName());
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("illusion challenge EX " + RootMessage(ex));
            return false;
        }
    }

    private static void TickIllusionWaitBattle(long now)
    {
        if (now - _illusionPhaseAtMs >= RelicBattleWaitMs)
        {
            StopIllusionLoop("超时未进入战斗");
            return;
        }

        _illusionNote = "等进战 " + ((now - _illusionPhaseAtMs) / 1000) + "s";
    }

    private static void BeginIllusionBookBank()
    {
        _illusionBankUids.Clear();
        var uids = CollectTeamOrMultiUids();
        for (var i = 0; i < uids.Count; i++)
        {
            var uid = uids[i];
            if (!string.IsNullOrEmpty(uid) && !_illusionBankUids.Contains(uid))
            {
                _illusionBankUids.Add(uid);
            }
        }

        if (_illusionBankUids.Count == 0)
        {
            var cap = GetCaptainUid();
            if (!string.IsNullOrEmpty(cap))
            {
                _illusionBankUids.Add(cap);
            }
        }

        _illusionBankIndex = 0;
        _illusionBankFail = 0;
        _illusionBankAwait = false;
        _illusionBankAny = false;
        _illusionBankAtMs = 0;
        WriteLog("illusion bank start n=" + _illusionBankUids.Count);
        IllusionEnter(IllusionPhaseBank, "等天赋书入包");
    }

    private static bool AnyIllusionUidHasBook()
    {
        for (var i = 0; i < _illusionBankUids.Count; i++)
        {
            if (CountBagItemByKeyword(_illusionBankUids[i], IllusionBookKeyword) > 0)
            {
                return true;
            }
        }

        return false;
    }

    private static void TickIllusionBank(long now)
    {
        if (_illusionBankUids.Count == 0)
        {
            if (now - _illusionPhaseAtMs >= RelicBankAppearWaitMs)
            {
                StopIllusionLoop("战败：没有可检查的角色");
            }
            else
            {
                _illusionNote = "等队伍名单";
            }

            return;
        }

        if (_illusionBankIndex >= _illusionBankUids.Count)
        {
            if (AnyIllusionUidHasBook())
            {
                for (var i = 0; i < _illusionBankUids.Count; i++)
                {
                    if (CountBagItemByKeyword(_illusionBankUids[i], IllusionBookKeyword) > 0)
                    {
                        _illusionBankIndex = i;
                        _illusionBankAwait = false;
                        break;
                    }
                }

                return;
            }

            if (now - _illusionPhaseAtMs < RelicBankAppearWaitMs)
            {
                _illusionBankIndex = 0;
                _illusionNote = "等天赋书入包";
                return;
            }

            if (!_illusionBankAny)
            {
                StopIllusionLoop("战败：没有天赋书");
                return;
            }

            CloseIllusionAccountBankUi();
            Tip("魔域幻境：第" + _illusionRound + "轮天赋书已存入超级银行");
            WriteLog("illusion round done " + _illusionRound);
            var gap = RollLoopGapMs();
            _illusionLoopGapUntilMs = now + gap;
            AbortEscortTaskPathFully("illusion-loop-gap");
            var gapText = FormatLoopGap(gap);
            IllusionEnter(IllusionPhaseLoopGap, "第" + _illusionRound + "轮结束，停留" + gapText);
            Tip("魔域幻境：下一轮前停留" + gapText);
            return;
        }

        var uid = _illusionBankUids[_illusionBankIndex];
        var left = CountBagItemByKeyword(uid, IllusionBookKeyword);
        _illusionNote = "存天赋书 " + (_illusionBankIndex + 1) + "/" + _illusionBankUids.Count + " 余" + left;

        if (_illusionBankAwait)
        {
            if (now - _illusionBankAtMs < RelicBankGapMs)
            {
                return;
            }

            if (left <= 0)
            {
                _illusionBankFail = 0;
                _illusionBankAwait = false;
                _illusionBankIndex++;
                _illusionBankAtMs = now;
                WriteLog("illusion bank empty idx=" + _illusionBankIndex + "/" + _illusionBankUids.Count);
                return;
            }

            _illusionBankFail++;
            WriteLog("illusion bank still-have left=" + left + " fail=" + _illusionBankFail);
            if (_illusionBankFail >= RelicBankMaxFails)
            {
                StopIllusionLoop("存天赋书连续失败，已停止");
                return;
            }

            _illusionBankAwait = false;
        }

        if (_illusionBankAtMs > 0 && now - _illusionBankAtMs < RelicBankGapMs)
        {
            return;
        }

        if (left <= 0)
        {
            _illusionBankIndex++;
            return;
        }

        var sent = StoreBagItemsToAccountBank(uid, IllusionBookKeyword);
        _illusionBankAtMs = now;
        if (!sent)
        {
            _illusionBankFail++;
            WriteLog("illusion bank send-fail fail=" + _illusionBankFail);
            if (_illusionBankFail >= RelicBankMaxFails)
            {
                StopIllusionLoop("存天赋书连续失败，已停止");
            }

            return;
        }

        _illusionBankAny = true;
        _illusionBankAwait = true;
        WriteLog("illusion bank sent idx=" + (_illusionBankIndex + 1) + "/" + _illusionBankUids.Count + " left=" + left);
    }

    private static void TickIllusionLoopGap(long now)
    {
        if (IsInBattleNow())
        {
            _illusionNote = "战斗中，停留结束后再开下一轮";
            return;
        }

        if (now < _illusionLoopGapUntilMs)
        {
            var left = (int)(_illusionLoopGapUntilMs - now);
            _illusionNote = "下一轮前停留 剩" + FormatLoopGap(left);
            return;
        }

        BeginIllusionRound();
    }

    private static void CloseIllusionAccountBankUi()
    {
        try
        {
            for (var i = 0; i < _illusionBankUids.Count; i++)
            {
                TryDismissItemBankAfterStore(_illusionBankUids[i]);
            }

            if (_illusionBankUids.Count == 0)
            {
                TryDismissItemBankAfterStore(GetMainPlayerUidSafe());
            }

            TryCloseExistingUiPanel("BackPackPanel");
            TryCloseExistingUiChild("ChildWareHousePanel");
            TryCloseExistingUiPanel("BankPanel");
        }
        catch (Exception ex)
        {
            WriteLog("illusion bank close EX " + RootMessage(ex));
        }
    }

    private static bool IllusionPayIsDiamond()
    {
        EnsureIllusionPayLoaded();
        return _illusionPayDiamond;
    }

    private static string IllusionPayName()
    {
        return IllusionPayIsDiamond() ? "钻石" : "金币";
    }

    private static string IllusionPaySettingLabel()
    {
        var diff = IllusionDiffNow();
        return IllusionPayIsDiamond()
            ? "魔域幻境" + diff + IllusionDiffTitle[diff] + "：钻石（需" + IllusionDiamondByDiff[diff] + "）"
            : "魔域幻境" + diff + IllusionDiffTitle[diff] + "：金币（需" + IllusionGoldByDiff[diff] + "）";
    }

    private static int IllusionDiffNow()
    {
        EnsureIllusionDiffLoaded();
        if (_illusionDiff < 1)
        {
            _illusionDiff = 1;
        }

        if (_illusionDiff > IllusionDiffMax)
        {
            _illusionDiff = IllusionDiffMax;
        }

        return _illusionDiff;
    }

    private static int IllusionLayerNow()
    {
        return IllusionLayerByDiff[IllusionDiffNow()];
    }

    private static long IllusionDiamondNow()
    {
        return IllusionDiamondByDiff[IllusionDiffNow()];
    }

    private static long IllusionGoldNow()
    {
        return IllusionGoldByDiff[IllusionDiffNow()];
    }

    private static string IllusionDiffLabel()
    {
        var diff = IllusionDiffNow();
        return "难度" + diff + IllusionDiffTitle[diff] + IllusionLevelByDiff[diff] + "级";
    }

    private static string IllusionDiffButtonLabel()
    {
        var diff = IllusionDiffNow();
        return "幻境难度：" + diff + IllusionDiffTitle[diff];
    }

    private static void CycleIllusionDifficulty()
    {
        EnsureIllusionDiffLoaded();
        _illusionDiff = IllusionDiffNow() >= IllusionDiffMax ? 1 : IllusionDiffNow() + 1;
        SaveIllusionDiff();
        Tip("魔域幻境" + IllusionDiffLabel());
        WriteLog("illusion diff=" + _illusionDiff + " layer=" + IllusionLayerNow());
        TryRebuildEscortTab();
    }

    private static string IllusionDiffPath()
    {
        EnsureLogPath();
        var dir = Path.GetDirectoryName(GetLogPath());
        if (string.IsNullOrEmpty(dir))
        {
            dir = Environment.CurrentDirectory ?? Path.GetTempPath();
        }

        return Path.Combine(dir, IllusionDiffFileName);
    }

    private static void EnsureIllusionDiffLoaded()
    {
        if (_illusionDiffLoaded)
        {
            return;
        }

        _illusionDiffLoaded = true;
        _illusionDiff = IllusionDiffDefault;
        try
        {
            var path = IllusionDiffPath();
            if (!File.Exists(path))
            {
                return;
            }

            var text = File.ReadAllText(path).Trim();
            int diff;
            if (int.TryParse(text, out diff))
            {
                _illusionDiff = diff;
            }
        }
        catch (Exception ex)
        {
            WriteLog("illusion diff load EX: " + RootMessage(ex));
        }
    }

    private static void SaveIllusionDiff()
    {
        try
        {
            File.WriteAllText(IllusionDiffPath(), IllusionDiffNow().ToString(), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            WriteLog("illusion diff save EX: " + RootMessage(ex));
        }
    }

    private static string IllusionPayPath()
    {
        EnsureLogPath();
        var dir = Path.GetDirectoryName(GetLogPath());
        if (string.IsNullOrEmpty(dir))
        {
            dir = Environment.CurrentDirectory ?? Path.GetTempPath();
        }

        return Path.Combine(dir, IllusionPayFileName);
    }

    private static void EnsureIllusionPayLoaded()
    {
        if (_illusionPayLoaded)
        {
            return;
        }

        _illusionPayLoaded = true;
        try
        {
            var path = IllusionPayPath();
            if (!File.Exists(path))
            {
                return;
            }

            var text = (File.ReadAllText(path, Encoding.UTF8) ?? "").Trim();
            _illusionPayDiamond = text.StartsWith("diamond", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            WriteLog("illusion pay load EX: " + RootMessage(ex));
        }
    }

    private static void SaveIllusionPay()
    {
        try
        {
            File.WriteAllText(IllusionPayPath(), _illusionPayDiamond ? "diamond" : "gold", new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            WriteLog("illusion pay save EX: " + RootMessage(ex));
        }
    }
}
