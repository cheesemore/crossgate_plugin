using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

/// <summary>
/// 中控「制造」：读当前角色的制造技能，按配方从背包材料制造进背包。
/// 循环制造卖出：回法兰城 150,123 对话平民武器贩售处卖掉。
/// 循环制造拆解：只需回到地图 1000，造完后批量拆解 7 级及以上可制造装备（有确认窗就点确定）。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int CraftMap = 1000;
    private const int CraftStandX = 150;
    private const int CraftStandY = 123;
    private const int CraftNpcX = 150;
    private const int CraftNpcY = 122;
    private const int CraftBagStart = 8;
    private const int CraftDismantleMinLevel = 7;
    private const int CraftMaxCount = 20;
    private const int CraftMaxLoops = 999;
    private const int CraftProbeRecipeId = 0;
    private const long CraftFreshMs = 500;
    private const long CraftQueryMs = 8000;
    private const long CraftMakeMs = 12000;
    private const long CraftTalkMs = 8000;
    private const long CraftShopMs = 12000;
    private const long CraftSoldMs = 8000;
    private const long CraftWindowGapMs = 2100;
    private const long CraftLookGapMs = 1200;
    private const long CraftPanelCloseDelayMs = 1000;

    private const int ModeRefresh = 1;
    private const int ModeMake = 2;
    private const int ModeSell = 3;
    private const int ModeLoop = 4;
    private const int ModeLoopDismantle = 5;

    private const int PhaseSkill = 1;
    private const int PhaseQuery = 2;
    private const int PhaseCheck = 3;
    private const int PhaseMade = 4;
    private const int PhaseLook = 5;
    private const int PhaseTalk = 6;
    private const int PhaseShop = 7;
    private const int PhaseSold = 8;
    private const int PhaseReturn = 9;
    private const int PhaseReturnWait = 10;
    private const int PhaseWalk = 11;
    private const int PhaseDismantle = 12;
    private const int PhaseDismantleWait = 13;

    private static bool _craftActive;
    private static int _craftMode;
    private static int _craftPhase;
    private static int _craftRecipeId;
    private static int _craftMakeId;
    private static int _craftCount;
    private static int _craftLoopLeft;
    private static int _craftLoopDone;
    private static int _craftLoopTotal;
    private static int _craftBagBefore;
    private static int _craftSoldPieces;
    private static int _craftLookTries;
    private static long _craftDeadline;
    private static long _craftNextMs;
    private static long _craftLookAt;
    private static string _craftUid = "";
    private static string _craftNote = "";
    private static string _craftResult = "";
    private static bool _craftOk;
    private static object _craftInfoSeen;
    private static long _craftHoldCloseUntil;
    private static long _craftPanelOpenedAt;
    private static int _craftPanelOpen;
    private static bool _craftFromWarehouse;
    private static int _craftBeforeFloor;
    private static int _craftBeforeX;
    private static int _craftBeforeY;
    private static int _craftWalkX;
    private static int _craftWalkY;
    private static long _craftReturnSentAt;
    private static long _craftWalkAt;
    private static long _craftSoldCloseAt;
    private static long _craftStoreOpenedAt;
    private static long _craftForeignOpenAt;
    private static bool _craftHoldTalk;
    private static int _craftDismantleNeed;
    private static bool _craftDismantleClicked;
    private static bool _craftDismantleConfirmed;
    private static long _craftDismantleOpenedAt;
    private static int _sellWatchSeq = int.MinValue;
    private static int _sellWatchType = int.MinValue;
    private static string _sellWatchData = "";
    private static long _sellWatchUntil;

    public static string TryCraftSkillsFromControl()
    {
        var busy = CraftBusyReason();
        if (!string.IsNullOrEmpty(busy))
        {
            return busy;
        }

        var uid = CraftUid();
        if (string.IsNullOrEmpty(uid))
        {
            return "无法读取：没有角色";
        }

        if (GetEncounterStatus() != 0)
        {
            return "无法读取：正在战斗";
        }

        _craftFromWarehouse = false;
        _craftUid = uid;
        _craftMode = ModeRefresh;
        _craftRecipeId = CraftProbeRecipeId;
        _craftMakeId = 0;
        _craftCount = 0;
        _craftLoopLeft = 0;
        _craftLoopDone = 0;
        _craftLoopTotal = 0;
        CraftArm(PhaseSkill, "读取制造技能");
        return "已请求";
    }

    public static string TryCraftMakeFromControl(int recipeId, int count, int makeId, bool fromWarehouse)
    {
        var reason = CraftRejectJob(recipeId, count, makeId);
        if (!string.IsNullOrEmpty(reason))
        {
            return reason;
        }

        _craftFromWarehouse = fromWarehouse;
        _craftMode = ModeMake;
        _craftRecipeId = recipeId;
        _craftMakeId = makeId;
        _craftCount = count;
        _craftLoopLeft = 0;
        _craftLoopDone = 0;
        _craftLoopTotal = 1;
        CraftArm(PhaseQuery, "制造 " + count + " 件");
        return "已请求";
    }

    public static string TryCraftSellFromControl(int makeId)
    {
        var busy = CraftBusyReason();
        if (!string.IsNullOrEmpty(busy))
        {
            return busy;
        }

        if (makeId <= 0)
        {
            return "无法卖出：没有选中装备";
        }

        var uid = CraftUid();
        if (string.IsNullOrEmpty(uid))
        {
            return "无法卖出：没有角色";
        }

        if (GetEncounterStatus() != 0)
        {
            return "无法卖出：正在战斗";
        }

        _craftUid = uid;
        _craftMode = ModeSell;
        _craftRecipeId = 0;
        _craftMakeId = makeId;
        _craftCount = 0;
        _craftLoopLeft = 0;
        _craftLoopDone = 0;
        _craftLoopTotal = 1;
        CraftArm(PhaseLook, "卖出");
        return "已请求";
    }

    public static string TryCraftLoopFromControl(int recipeId, int count, int makeId, int loops, bool fromWarehouse)
    {
        var reason = CraftRejectJob(recipeId, count, makeId);
        if (!string.IsNullOrEmpty(reason))
        {
            return reason;
        }

        if (loops < 1)
        {
            return "循环次数至少 1";
        }

        if (loops > CraftMaxLoops)
        {
            return "循环最多 " + CraftMaxLoops + " 轮";
        }

        _craftFromWarehouse = fromWarehouse;
        _craftMode = ModeLoop;
        _craftRecipeId = recipeId;
        _craftMakeId = makeId;
        _craftCount = count;
        _craftLoopLeft = loops;
        _craftLoopDone = 0;
        _craftLoopTotal = loops;
        if (CraftAtStand())
        {
            CraftArm(PhaseQuery, CraftRoundNote("制造"));
        }
        else
        {
            CraftArm(PhaseReturn, "回法兰城");
        }

        return "已请求";
    }

    /// <summary>循环制造拆解：只要在地图 1000。仅拆 7 级及以上可制造装备。</summary>
    public static string TryCraftLoopDismantleFromControl(
        int recipeId, int count, int makeId, int loops, bool fromWarehouse)
    {
        var reason = CraftRejectJob(recipeId, count, makeId);
        if (!string.IsNullOrEmpty(reason))
        {
            return reason;
        }

        if (loops < 1)
        {
            return "循环次数至少 1";
        }

        if (loops > CraftMaxLoops)
        {
            return "循环最多 " + CraftMaxLoops + " 轮";
        }

        var level = CraftItemLevel(makeId);
        if (level < CraftDismantleMinLevel)
        {
            return "无法拆解：只支持" + CraftDismantleMinLevel + "级及以上装备";
        }

        _craftFromWarehouse = fromWarehouse;
        _craftMode = ModeLoopDismantle;
        _craftRecipeId = recipeId;
        _craftMakeId = makeId;
        _craftCount = count;
        _craftLoopLeft = loops;
        _craftLoopDone = 0;
        _craftLoopTotal = loops;
        if (CraftOnTown())
        {
            CraftArm(PhaseQuery, CraftRoundNote("制造"));
        }
        else
        {
            CraftArm(PhaseReturn, "回法兰城");
        }

        return "已请求";
    }

    public static string TryReadCraftFromControl()
    {
        if (_craftActive)
        {
            return "等待 " + (_craftNote ?? "");
        }

        return string.IsNullOrEmpty(_craftResult) ? "等待" : _craftResult;
    }

    public static string TryStopCraftFromControl()
    {
        if (!_craftActive)
        {
            return "已停止";
        }

        CraftFinish(false, CraftWithRounds("已停止"), true);
        return "已停止";
    }

    private static string CraftRejectJob(int recipeId, int count, int makeId)
    {
        var busy = CraftBusyReason();
        if (!string.IsNullOrEmpty(busy))
        {
            return busy;
        }

        if (recipeId < 0 || makeId <= 0)
        {
            return "无法制造：没有选中装备";
        }

        if (count < 1)
        {
            return "无法制造：数量至少 1";
        }

        if (count > CraftMaxCount)
        {
            return "无法制造：单次最多 " + CraftMaxCount + " 件";
        }

        var uid = CraftUid();
        if (string.IsNullOrEmpty(uid))
        {
            return "无法制造：没有角色";
        }

        if (GetEncounterStatus() != 0)
        {
            return "无法制造：正在战斗";
        }

        _craftUid = uid;
        return "";
    }

    private static void CraftArm(int phase, string note)
    {
        _craftActive = true;
        _craftPhase = phase;
        _craftNote = note ?? "";
        _craftResult = "";
        _craftOk = false;
        _craftDeadline = 0;
        _craftNextMs = 0;
        _craftLookTries = 0;
        _craftLookAt = 0;
        _craftBagBefore = 0;
        _craftSoldPieces = 0;
        _craftReturnSentAt = 0;
        _craftWalkAt = 0;
        _craftSoldCloseAt = 0;
        _craftStoreOpenedAt = 0;
        _craftForeignOpenAt = 0;
        _craftDismantleNeed = 0;
        _craftDismantleClicked = false;
        _craftDismantleConfirmed = false;
        _craftDismantleOpenedAt = 0;
        Tip("制造：" + _craftNote);
        WriteLog("craft start mode=" + _craftMode + " recipe=" + _craftRecipeId
                 + " make=" + _craftMakeId + " count=" + _craftCount
                 + " loops=" + _craftLoopTotal + " uid=" + _craftUid);
        SetControlResult(false, "进行中 制造");
    }

    private static bool CraftIsLoopMode()
    {
        return _craftMode == ModeLoop || _craftMode == ModeLoopDismantle;
    }

    private static string CraftTownFail(string why)
    {
        return _craftMode == ModeLoopDismantle
            ? "无法拆解：" + why
            : "无法卖出：" + why;
    }

    private static bool CraftOnTown()
    {
        int floor;
        string floorName;
        int mapResId;
        return TryGetCurrentMapInfo(out floor, out floorName, out mapResId) && floor == CraftMap;
    }

    private static int CraftItemLevel(int makeId)
    {
        var cfg = TryGetItemConfigById(makeId);
        if (cfg == null)
        {
            return 0;
        }

        return CraftInt(cfg, "Level", 0);
    }

    private static string CraftBusyReason()
    {
        if (_craftActive)
        {
            return "正在进行";
        }

        if (_storeItemActive)
        {
            return "正在存物品";
        }

        if (_shopActive)
        {
            return "正在买东西";
        }

        if (_oreBarActive)
        {
            return "正在换矿条";
        }

        return "";
    }

    private static string CraftRoundNote(string action)
    {
        var round = _craftLoopDone + 1;
        var total = _craftLoopTotal < 1 ? 1 : _craftLoopTotal;
        return "第" + round + "/" + total + "轮" + action;
    }

    private static string CraftWithRounds(string msg)
    {
        if ((_craftMode != ModeLoop && _craftMode != ModeLoopDismantle) || _craftLoopDone <= 0)
        {
            return msg ?? "";
        }

        return (msg ?? "") + "（已完成" + _craftLoopDone + "轮）";
    }

    private static void TickCraft()
    {
        if (!_craftActive)
        {
            if (_craftHoldCloseUntil > 0 && NowMs() < _craftHoldCloseUntil)
            {
                CraftNoteMakePanel();
                CraftDismissMakePanel();
            }

            if (_craftHoldTalk
                && (_craftStoreOpenedAt == 0 || NowMs() - _craftStoreOpenedAt >= CraftPanelCloseDelayMs))
            {
                CraftCloseTalkWindows();
                _craftHoldTalk = false;
                _craftStoreOpenedAt = 0;
            }

            return;
        }

        try
        {
            CraftNoteMakePanel();
            if (NowMs() < _craftNextMs)
            {
                return;
            }

            if (_craftPhase == PhaseSkill)
            {
                CraftTickSkill();
            }
            else if (_craftPhase == PhaseQuery)
            {
                CraftTickQuery();
            }
            else if (_craftPhase == PhaseCheck)
            {
                CraftTickCheck();
            }
            else if (_craftPhase == PhaseMade)
            {
                CraftTickMade();
            }
            else if (_craftPhase == PhaseLook)
            {
                CraftTickLook();
            }
            else if (_craftPhase == PhaseTalk)
            {
                CraftTickTalk();
            }
            else if (_craftPhase == PhaseShop)
            {
                CraftTickShop();
            }
            else if (_craftPhase == PhaseSold)
            {
                CraftTickSold();
            }
            else if (_craftPhase == PhaseReturn)
            {
                CraftTickReturn();
            }
            else if (_craftPhase == PhaseReturnWait)
            {
                CraftTickReturnWait();
            }
            else if (_craftPhase == PhaseWalk)
            {
                CraftTickWalk();
            }
            else if (_craftPhase == PhaseDismantle)
            {
                CraftTickDismantle();
            }
            else if (_craftPhase == PhaseDismantleWait)
            {
                CraftTickDismantleWait();
            }
            else
            {
                CraftFinish(false, "无法制造：状态中断", false);
            }
        }
        catch (Exception ex)
        {
            WriteLog("craft tick EX " + RootMessage(ex));
            CraftFinish(false, CraftFailPrefix() + "出错", false);
        }
    }

    private static void CraftTickSkill()
    {
        if (_craftDeadline == 0)
        {
            if (!CraftSendQuery(CraftProbeRecipeId))
            {
                CraftFinish(false, "无法读取：发送失败", false);
                return;
            }

            _craftNextMs = NowMs() + CraftFreshMs;
            _craftDeadline = NowMs() + CraftQueryMs;
            return;
        }

        var one = CraftOneInfo();
        if (!CraftInfoFresh(one, CraftProbeRecipeId))
        {
            if (NowMs() >= _craftDeadline)
            {
                CraftFinish(false, "无法读取：没有制造数据", false);
            }

            return;
        }

        var text = CraftFormatSkills(one);
        CraftFinish(true, text, false);
    }

    private static void CraftTickQuery()
    {
        if (GetEncounterStatus() != 0)
        {
            CraftFinish(false, CraftWithRounds("无法制造：正在战斗"), false);
            return;
        }

        _craftBagBefore = CraftCountItem(_craftUid, _craftMakeId);
        if (_craftBagBefore < 0)
        {
            CraftFinish(false, CraftWithRounds("无法制造：读不到背包"), false);
            return;
        }

        if (!CraftSendMake(_craftRecipeId, _craftCount))
        {
            CraftFinish(false, CraftWithRounds("无法制造：发送失败"), false);
            return;
        }

        _craftPhase = PhaseMade;
        _craftNote = CraftIsLoopMode() ? CraftRoundNote("等待成品") : "等待成品";
        _craftNextMs = NowMs() + 400;
        _craftDeadline = NowMs() + CraftMakeMs;
    }

    private static void CraftTickCheck()
    {
        var one = CraftOneInfo();
        if (!CraftInfoFresh(one, _craftRecipeId))
        {
            if (NowMs() >= _craftDeadline)
            {
                CraftFinish(false, CraftWithRounds("无法制造：没有这件配方的数据"), false);
            }

            return;
        }

        if (!CraftBool(one, "Canmake"))
        {
            CraftFinish(false, CraftWithRounds("无法制造：还不能制造这件"), false);
            return;
        }

        var maxNum = CraftInt(one, "Maxnum", 0);
        if (maxNum < _craftCount)
        {
            CraftFinish(false, CraftWithRounds("无法制造：这次最多 " + maxNum + " 件"), false);
            return;
        }

        _craftBagBefore = CraftCountItem(_craftUid, _craftMakeId);
        if (_craftBagBefore < 0)
        {
            if (NowMs() >= _craftDeadline)
            {
                CraftFinish(false, CraftWithRounds("无法制造：读不到背包"), false);
            }

            return;
        }

        if (!CraftSendMake(_craftRecipeId, _craftCount))
        {
            CraftFinish(false, CraftWithRounds("无法制造：发送失败"), false);
            return;
        }

        _craftPhase = PhaseMade;
        _craftNote = CraftIsLoopMode() ? CraftRoundNote("等待成品") : "等待成品";
        _craftNextMs = NowMs() + 400;
        _craftDeadline = NowMs() + CraftMakeMs;
    }

    private static void CraftTickMade()
    {
        var now = CraftCountItem(_craftUid, _craftMakeId);
        if (now < 0)
        {
            if (NowMs() >= _craftDeadline)
            {
                CraftFinish(false, CraftWithRounds("无法制造：读不到背包"), false);
            }

            return;
        }

        if (now >= _craftBagBefore + _craftCount)
        {
            if (!CraftMakePanelReadyToClose())
            {
                return;
            }

            CraftDismissMakePanel();
            if (_craftMode == ModeMake)
            {
                CraftFinish(true, "完成 制造了" + _craftCount + "件", false);
                return;
            }

            if (_craftMode == ModeLoopDismantle)
            {
                _craftPhase = PhaseDismantle;
                _craftNote = CraftRoundNote("拆解");
                _craftDismantleClicked = false;
                _craftDismantleConfirmed = false;
                _craftDismantleOpenedAt = 0;
                _craftDismantleNeed = 0;
                _craftBagBefore = now;
                _craftNextMs = NowMs() + 400;
                _craftDeadline = NowMs() + CraftMakeMs;
                return;
            }

            _craftPhase = PhaseLook;
            _craftNote = CraftRoundNote("卖出");
            _craftNextMs = NowMs() + 400;
            _craftDeadline = 0;
            _craftLookTries = 0;
            return;
        }

        if (NowMs() >= _craftDeadline)
        {
            var got = Math.Max(0, now - _craftBagBefore);
            CraftFinish(false, CraftWithRounds("无法制造：只做成了" + got + "/" + _craftCount + "件"), false);
        }
    }

    private static void CraftTickLook()
    {
        if (GetEncounterStatus() != 0)
        {
            CraftFinish(false, CraftWithRounds("无法卖出：正在战斗"), false);
            return;
        }

        var where = CraftStandReason();
        if (!string.IsNullOrEmpty(where))
        {
            CraftFinish(false, CraftWithRounds("无法卖出：" + where), false);
            return;
        }

        if (CraftTalkWindowOpen())
        {
            if (_craftDeadline == 0)
            {
                _craftDeadline = NowMs() + 8000;
            }

            if (NowMs() >= _craftDeadline)
            {
                CraftFinish(false, CraftWithRounds("无法卖出：关不掉当前窗口"), false);
                return;
            }

            if (_craftForeignOpenAt == 0)
            {
                _craftForeignOpenAt = NowMs();
            }

            if (NowMs() - _craftForeignOpenAt < CraftPanelCloseDelayMs)
            {
                return;
            }

            CraftCloseTalkWindows();
            _craftForeignOpenAt = 0;
            _craftNextMs = NowMs() + 400;
            return;
        }

        _craftForeignOpenAt = 0;
        int obj;
        string seen;
        if (!CraftFindVendor(out obj, out seen))
        {
            var tail = string.IsNullOrEmpty(seen) ? "" : "（看到" + seen + "）";
            CraftFinish(false, CraftWithRounds("无法卖出：150,122 没有平民武器贩售处" + tail), false);
            return;
        }

        if (!FullScriptSendLookNpc(obj))
        {
            CraftFinish(false, CraftWithRounds("无法卖出：对话没有发出去"), false);
            return;
        }

        _craftLookTries = 1;
        _craftLookAt = NowMs();
        _craftPhase = PhaseTalk;
        _craftNote = _craftMode == ModeLoop ? CraftRoundNote("对话") : "对话贩售处";
        _craftNextMs = NowMs() + 400;
        _craftDeadline = NowMs() + CraftTalkMs;
    }

    private static void CraftTickTalk()
    {
        string name;
        var ready = CraftReadSecondOption(out name);
        if (ready < 0)
        {
            if (NowMs() >= _craftDeadline)
            {
                CraftFinish(false, CraftWithRounds("无法卖出：没有打开对话"), false);
                return;
            }

            if (!IsDialoguePanelOpen()
                && _craftLookTries < 4
                && NowMs() - _craftLookAt >= CraftLookGapMs)
            {
                int obj;
                string seen;
                if (CraftFindVendor(out obj, out seen))
                {
                    FullScriptSendLookNpc(obj);
                    _craftLookTries++;
                    _craftLookAt = NowMs();
                }
            }

            return;
        }

        if (ready == 0 || name.IndexOf("出售", StringComparison.Ordinal) < 0)
        {
            var shown = string.IsNullOrEmpty(name) ? "没有第二个选项" : name;
            CraftFinish(false, CraftWithRounds("无法卖出：第二个选项不是我要出售（" + shown + "）"), false);
            return;
        }

        if (!TryPickFirstDialogueOption(1, false))
        {
            CraftFinish(false, CraftWithRounds("无法卖出：没有点到我要出售"), false);
            return;
        }

        _craftPhase = PhaseShop;
        _craftNote = _craftMode == ModeLoop ? CraftRoundNote("出售列表") : "出售列表";
        _craftNextMs = NowMs() + CraftWindowGapMs;
        _craftDeadline = NowMs() + CraftShopMs;
    }

    private static void CraftTickShop()
    {
        if (_craftStoreOpenedAt == 0 && CraftTalkWindowOpen())
        {
            _craftStoreOpenedAt = NowMs();
        }

        var rows = CraftShopRows();
        if (rows == null || rows.Count == 0)
        {
            if (NowMs() >= _craftDeadline)
            {
                CraftFinish(false, CraftWithRounds("无法卖出：没有出售窗口"), false);
            }

            return;
        }

        var owned = CraftCountItem(_craftUid, _craftMakeId);
        if (owned < 0)
        {
            if (NowMs() >= _craftDeadline)
            {
                CraftFinish(false, CraftWithRounds("无法卖出：读不到背包"), false);
            }

            return;
        }

        _craftBagBefore = owned;
        string fail;
        if (!CraftPanelSell(rows, owned, out _craftSoldPieces, out fail))
        {
            if (fail == "面板还没准备好" && NowMs() < _craftDeadline)
            {
                return;
            }

            CraftFinish(false, CraftWithRounds("无法卖出：" + fail), false);
            return;
        }
        _craftPhase = PhaseSold;
        _craftNote = _craftMode == ModeLoop ? CraftRoundNote("确认卖出") : "确认卖出";
        _craftNextMs = NowMs() + 800;
        _craftDeadline = NowMs() + CraftSoldMs;
    }

    private static void CraftTickSold()
    {
        var now = CraftCountItem(_craftUid, _craftMakeId);
        if (now < 0)
        {
            if (NowMs() >= _craftDeadline)
            {
                CraftFinish(false, CraftWithRounds("无法卖出：读不到背包"), false);
            }

            return;
        }

        if (now <= _craftBagBefore - _craftSoldPieces)
        {
            if (_craftSoldCloseAt == 0)
            {
                var closeAt = NowMs() + CraftPanelCloseDelayMs;
                if (_craftStoreOpenedAt > 0)
                {
                    var opened = _craftStoreOpenedAt + CraftPanelCloseDelayMs;
                    if (opened > closeAt)
                    {
                        closeAt = opened;
                    }
                }

                _craftSoldCloseAt = closeAt;
                _craftNote = _craftMode == ModeLoop ? CraftRoundNote("等1秒关窗口") : "等1秒关窗口";
                return;
            }

            if (NowMs() < _craftSoldCloseAt)
            {
                return;
            }

            CraftCloseTalkWindows();
            _craftSoldCloseAt = 0;
            _craftStoreOpenedAt = 0;
            if (_craftMode == ModeSell)
            {
                CraftFinish(true, "完成 卖出了" + _craftSoldPieces + "件", false);
                return;
            }

            _craftLoopDone++;
            _craftLoopLeft--;
            if (_craftLoopLeft <= 0)
            {
                CraftFinish(true, "完成 循环" + _craftLoopDone + "轮，每轮制造" + _craftCount + "件并卖出", false);
                return;
            }

            _craftPhase = PhaseQuery;
            _craftNote = CraftRoundNote("制造");
            _craftDeadline = 0;
            _craftNextMs = NowMs() + 600;
            return;
        }

        if (NowMs() >= _craftDeadline)
        {
            var left = Math.Max(0, now);
            CraftFinish(false, CraftWithRounds("无法卖出：还剩" + left + "件"), false);
        }
    }

    private static string CraftFailPrefix()
    {
        if (_craftPhase == PhaseLook || _craftPhase == PhaseTalk
            || _craftPhase == PhaseShop || _craftPhase == PhaseSold)
        {
            return "无法卖出：";
        }

        if (_craftPhase == PhaseDismantle || _craftPhase == PhaseDismantleWait
            || (_craftMode == ModeLoopDismantle
                && (_craftPhase == PhaseReturn || _craftPhase == PhaseReturnWait)))
        {
            return "无法拆解：";
        }

        return "无法制造：";
    }

    private static void CraftFinish(bool ok, string msg, bool stopped)
    {
        _craftActive = false;
        _craftPhase = 0;
        _craftOk = ok;
        _craftResult = msg ?? "";
        _craftNote = "";
        _craftHoldCloseUntil = NowMs() + 3000;
        CraftDismissMakePanel();
        CraftCloseDismantleWindows();
        if (stopped || _craftMode == ModeSell || _craftMode == ModeLoop || _craftMode == ModeLoopDismantle)
        {
            if (_craftStoreOpenedAt > 0 && NowMs() - _craftStoreOpenedAt < CraftPanelCloseDelayMs)
            {
                _craftHoldTalk = true;
                var until = _craftStoreOpenedAt + CraftPanelCloseDelayMs + 300;
                if (until > _craftHoldCloseUntil)
                {
                    _craftHoldCloseUntil = until;
                }
            }
            else
            {
                CraftCloseTalkWindows();
            }
        }

        if (stopped)
        {
            Tip("制造已停止");
        }
        else if (ok && (msg ?? "").StartsWith("已列出"))
        {
            Tip("制造数据已刷新");
        }
        else if (ok)
        {
            Tip(string.IsNullOrEmpty(msg) ? "制造完成" : msg);
        }
        else
        {
            Tip(string.IsNullOrEmpty(msg) ? "制造失败" : msg);
        }

        WriteLog("craft end ok=" + ok + " " + _craftResult);
        SetControlResult(ok, _craftResult);
    }

    /// <summary>制造回包会把制造面板打开。打开后要等 1 秒再关，关早了人会走不了。</summary>
    private static void CraftNoteMakePanel()
    {
        var open = false;
        try
        {
            var panel = FindExistingUiByType("makePanel", "FindUIPanelByType");
            if (panel != null)
            {
                var state = Convert.ToInt32(GetProp(panel, "eUIState") ?? GetMember(panel, "eUIState") ?? 0);
                open = state == 3;
            }
        }
        catch
        {
            open = false;
        }

        if (open && _craftPanelOpen != 1)
        {
            _craftPanelOpen = 1;
            _craftPanelOpenedAt = NowMs();
            var until = _craftPanelOpenedAt + CraftPanelCloseDelayMs + 800;
            if (until > _craftHoldCloseUntil)
            {
                _craftHoldCloseUntil = until;
            }

            return;
        }

        if (!open)
        {
            _craftPanelOpen = 0;
        }
    }

    private static bool CraftMakePanelReadyToClose()
    {
        CraftNoteMakePanel();
        if (_craftPanelOpen != 1)
        {
            return true;
        }

        return NowMs() - _craftPanelOpenedAt >= CraftPanelCloseDelayMs;
    }

    private static void CraftDismissMakePanel()
    {
        if (!CraftMakePanelReadyToClose() || _craftPanelOpen != 1)
        {
            return;
        }

        try
        {
            TryCloseExistingUiPanel("makePanel");
            _craftPanelOpen = 0;
            var player = GetManagerInstance("PlayerManager");
            var movable = player?.GetType().GetMethod(
                "SetMovable",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            movable?.Invoke(player, new object[] { true });
        }
        catch (Exception ex)
        {
            WriteLog("craft dismiss EX " + RootMessage(ex));
        }
    }

    private static void NoteSellWindow()
    {
        try
        {
            var npc = GetManagerInstance("NpcManager");
            var wmdb = npc == null ? null : GetMember(npc, "wmdb");
            if (wmdb == null)
            {
                return;
            }

            var seq = Convert.ToInt32(GetMember(wmdb, "seqno") ?? 0);
            var type = Convert.ToInt32(GetMember(wmdb, "windowType") ?? 0);
            var data = Convert.ToString(GetMember(wmdb, "data") ?? "") ?? "";
            if (seq == _sellWatchSeq && type == _sellWatchType && data == _sellWatchData)
            {
                return;
            }

            _sellWatchSeq = seq;
            _sellWatchType = type;
            _sellWatchData = data;
            var buttons = CraftWatchButtons(wmdb);
            var npcName = Convert.ToString(GetMember(wmdb, "npcName") ?? "") ?? "";
            var sellText = buttons.IndexOf("出售", StringComparison.Ordinal) >= 0
                           || data.IndexOf("出售", StringComparison.Ordinal) >= 0
                           || npcName.IndexOf("武器", StringComparison.Ordinal) >= 0;
            if (sellText)
            {
                _sellWatchUntil = NowMs() + 12000;
            }

            var shopType = type == 5 || type == 6 || type == 7 || type == 20 || type == 22 || type == 28;
            if (!sellText && !shopType && NowMs() >= _sellWatchUntil)
            {
                return;
            }

            var obj = Convert.ToInt32(GetMember(wmdb, "objindex") ?? 0);
            var ext = GetMember(wmdb, "Extensions");
            var extLen = 0;
            if (ext != null)
            {
                extLen = Convert.ToInt32(GetProp(ext, "Length") ?? GetMember(ext, "Length") ?? 0);
            }

            var store = CraftStorePanel();
            var sells = store == null ? -1 : CraftWatchSellCount(store);
            var shown = data.Replace("\r", " ").Replace("\n", " ");
            if (shown.Length > 160)
            {
                shown = shown.Substring(0, 160);
            }

            WriteLog("sell-watch type=" + type + " " + CraftWatchTypeName(type)
                     + " seq=" + seq + " obj=" + obj
                     + " npc=" + npcName
                     + " buttons=[" + buttons + "]"
                     + " data=" + shown
                     + " ext=" + extLen
                     + " store=" + (store != null)
                     + " sells=" + sells);
        }
        catch (Exception ex)
        {
            WriteLog("sell-watch EX " + RootMessage(ex));
        }
    }

    private static string CraftWatchButtons(object wmdb)
    {
        var buttonData = GetMember(wmdb, "buttonData") as Array;
        if (buttonData == null)
        {
            return "";
        }

        var sb = new StringBuilder();
        for (var i = 0; i < buttonData.Length && i < 8; i++)
        {
            var btn = buttonData.GetValue(i);
            if (btn == null)
            {
                continue;
            }

            var text = (Convert.ToString(GetMember(btn, "name") ?? "") ?? "").Trim();
            if (text.Length == 0)
            {
                continue;
            }

            if (sb.Length > 0)
            {
                sb.Append('|');
            }

            sb.Append(text);
        }

        return sb.ToString();
    }

    private static int CraftWatchSellCount(object panel)
    {
        var info = GetMember(panel, "m_Info") ?? GetProp(panel, "m_Info");
        var raw = info == null ? null : CraftGet(info, "Sells");
        var en = raw as IEnumerable;
        if (en == null || raw is string)
        {
            return 0;
        }

        var count = 0;
        foreach (var row in en)
        {
            if (row != null)
            {
                count++;
            }
        }

        return count;
    }

    private static string CraftWatchTypeName(int type)
    {
        switch (type)
        {
            case 0: return "对话";
            case 2: return "选择";
            case 5: return "商店菜单";
            case 6: return "商店购买";
            case 7: return "商店出售";
            case 20: return "鉴定";
            case 22: return "修理";
            case 28: return "刷子选择";
            default: return "其他";
        }
    }

    private static void CraftTickReturn()
    {
        if (GetEncounterStatus() != 0)
        {
            CraftFinish(false, CraftTownFail("正在战斗"), false);
            return;
        }

        int floor;
        string floorName;
        int mapResId;
        TryGetCurrentMapInfo(out floor, out floorName, out mapResId);
        TryGetPlayerXY(out _craftBeforeX, out _craftBeforeY);
        _craftBeforeFloor = floor;
        if (!CraftSendReturnTown())
        {
            CraftFinish(false, CraftTownFail("回城没有发出去"), false);
            return;
        }

        _craftReturnSentAt = NowMs();
        _craftPhase = PhaseReturnWait;
        _craftNote = "等回法兰城";
        _craftNextMs = NowMs() + 800;
        _craftDeadline = NowMs() + 15000;
    }

    private static void CraftTickReturnWait()
    {
        if (GetEncounterStatus() != 0)
        {
            CraftFinish(false, CraftTownFail("正在战斗"), false);
            return;
        }

        int floor;
        string floorName;
        int mapResId;
        var onTown = TryGetCurrentMapInfo(out floor, out floorName, out mapResId) && floor == CraftMap;
        int x;
        int y;
        TryGetPlayerXY(out x, out y);
        var moved = floor != _craftBeforeFloor || x != _craftBeforeX || y != _craftBeforeY;
        var stayed = onTown && NowMs() - _craftReturnSentAt >= 3000;
        if (onTown && (moved || stayed))
        {
            StopTaskNavigation(false);
            if (_craftMode == ModeLoopDismantle)
            {
                _craftPhase = PhaseQuery;
                _craftNote = CraftRoundNote("制造");
                _craftNextMs = NowMs() + 2000;
                _craftDeadline = 0;
                return;
            }

            _craftPhase = PhaseWalk;
            _craftWalkAt = 0;
            _craftNote = "去150,123";
            _craftNextMs = NowMs() + 2000;
            _craftDeadline = 0;
            return;
        }

        if (NowMs() >= _craftDeadline)
        {
            CraftFinish(false, CraftTownFail("回城后不在法兰"), false);
        }
    }

    private static void CraftTickWalk()
    {
        if (GetEncounterStatus() != 0)
        {
            CraftFinish(false, "无法卖出：正在战斗", false);
            return;
        }

        if (CraftAtStand())
        {
            _craftPhase = PhaseQuery;
            _craftNote = CraftRoundNote("制造");
            _craftDeadline = 0;
            _craftNextMs = NowMs() + 400;
            return;
        }

        int x;
        int y;
        TryGetPlayerXY(out x, out y);
        var stuck = _craftWalkAt > 0
            && NowMs() - _craftWalkAt >= 4000
            && x == _craftWalkX
            && y == _craftWalkY;
        if (_craftWalkAt == 0 || stuck)
        {
            _craftWalkX = x;
            _craftWalkY = y;
            _craftWalkAt = NowMs();
            if (_craftDeadline == 0)
            {
                _craftDeadline = NowMs() + 45000;
            }

            if (!TryWalkTo(CraftStandX, CraftStandY) && NowMs() >= _craftDeadline)
            {
                CraftFinish(false, "无法卖出：没有走到150,123", false);
            }

            return;
        }

        if (NowMs() >= _craftDeadline)
        {
            CraftFinish(false, "无法卖出：没有走到150,123", false);
        }
    }

    private static bool CraftAtStand()
    {
        return string.IsNullOrEmpty(CraftStandReason());
    }

    private static void CraftTickDismantle()
    {
        if (GetEncounterStatus() != 0)
        {
            CraftFinish(false, CraftWithRounds("无法拆解：正在战斗"), false);
            return;
        }

        if (!CraftOnTown())
        {
            CraftFinish(false, CraftWithRounds("无法拆解：需要在地图1000"), false);
            return;
        }

        if (_craftDismantleClicked)
        {
            if (!_craftDismantleConfirmed)
            {
                if (IsUiPanelLikelyOpen("MessageBoxPanel"))
                {
                    if (TryConfirmMessageBoxPanel() || TryClickWindowsMessageOkOnly())
                    {
                        _craftDismantleConfirmed = true;
                        WriteLog("craft dismantle confirm");
                        _craftPhase = PhaseDismantleWait;
                        _craftNote = CraftRoundNote("等拆解");
                        _craftNextMs = NowMs() + 600;
                        if (_craftDeadline == 0)
                        {
                            _craftDeadline = NowMs() + CraftSoldMs;
                        }
                    }

                    return;
                }

                _craftDismantleConfirmed = true;
                _craftPhase = PhaseDismantleWait;
                _craftNote = CraftRoundNote("等拆解");
                _craftNextMs = NowMs() + 600;
                if (_craftDeadline == 0)
                {
                    _craftDeadline = NowMs() + CraftSoldMs;
                }

                return;
            }

            return;
        }

        IList selected;
        string fail;
        if (!CraftCollectDismantleItems(out selected, out fail))
        {
            CraftFinish(false, CraftWithRounds("无法拆解：" + fail), false);
            return;
        }

        _craftDismantleNeed = selected.Count;
        _craftBagBefore = CraftCountItem(_craftUid, _craftMakeId);
        if (_craftBagBefore < 0)
        {
            CraftFinish(false, CraftWithRounds("无法拆解：读不到背包"), false);
            return;
        }

        if (!CraftOpenDismantlePanel(selected))
        {
            CraftFinish(false, CraftWithRounds("无法拆解：打不开拆解面板"), false);
            return;
        }

        _craftDismantleOpenedAt = NowMs();
        if (!CraftClickDismantleSubmit())
        {
            CraftFinish(false, CraftWithRounds("无法拆解：点不了确定"), false);
            return;
        }

        _craftDismantleClicked = true;
        _craftNote = CraftRoundNote("拆解确定");
        _craftNextMs = NowMs() + 300;
        _craftDeadline = NowMs() + CraftSoldMs;
        WriteLog("craft dismantle submit need=" + _craftDismantleNeed
                 + " bag=" + _craftBagBefore);
    }

    private static void CraftTickDismantleWait()
    {
        if (GetEncounterStatus() != 0)
        {
            CraftFinish(false, CraftWithRounds("无法拆解：正在战斗"), false);
            return;
        }

        if (!_craftDismantleConfirmed && IsUiPanelLikelyOpen("MessageBoxPanel"))
        {
            if (TryConfirmMessageBoxPanel() || TryClickWindowsMessageOkOnly())
            {
                _craftDismantleConfirmed = true;
                WriteLog("craft dismantle confirm late");
            }

            return;
        }

        var now = CraftCountItem(_craftUid, _craftMakeId);
        if (now < 0)
        {
            if (NowMs() >= _craftDeadline)
            {
                CraftFinish(false, CraftWithRounds("无法拆解：读不到背包"), false);
            }

            return;
        }

        if (now <= _craftBagBefore - _craftDismantleNeed)
        {
            if (_craftSoldCloseAt == 0)
            {
                var closeAt = NowMs() + CraftPanelCloseDelayMs;
                if (_craftDismantleOpenedAt > 0)
                {
                    var opened = _craftDismantleOpenedAt + CraftPanelCloseDelayMs;
                    if (opened > closeAt)
                    {
                        closeAt = opened;
                    }
                }

                _craftSoldCloseAt = closeAt;
                _craftNote = CraftRoundNote("等1秒关窗口");
                return;
            }

            if (NowMs() < _craftSoldCloseAt)
            {
                return;
            }

            CraftCloseDismantleWindows();
            _craftSoldCloseAt = 0;
            _craftDismantleOpenedAt = 0;
            _craftLoopDone++;
            _craftLoopLeft--;
            if (_craftLoopLeft <= 0)
            {
                CraftFinish(
                    true,
                    "完成 循环" + _craftLoopDone + "轮，每轮制造" + _craftCount + "件并拆解",
                    false);
                return;
            }

            _craftDismantleClicked = false;
            _craftDismantleConfirmed = false;
            _craftDismantleNeed = 0;
            _craftPhase = PhaseQuery;
            _craftNote = CraftRoundNote("制造");
            _craftDeadline = 0;
            _craftNextMs = NowMs() + 600;
            return;
        }

        if (NowMs() >= _craftDeadline)
        {
            CraftFinish(
                false,
                CraftWithRounds("无法拆解：还剩" + Math.Max(0, now) + "件"),
                false);
        }
    }

    private static bool CraftCollectDismantleItems(out IList selected, out string fail)
    {
        selected = null;
        fail = "";
        var items = GetItemDatasFromUid(_craftUid);
        if (items == null)
        {
            fail = "读不到背包";
            return false;
        }

        Type itemType = null;
        var picked = new List<object>();
        var start = Math.Min(CraftBagStart, items.Count);
        for (var i = start; i < items.Count && picked.Count < _craftCount; i++)
        {
            var item = items[i];
            if (item == null || Convert.ToInt32(GetMember(item, "useFlag") ?? 0) != 1)
            {
                continue;
            }

            var data = GetMember(item, "data");
            if (data == null || CraftInt(data, "Id", -1) != _craftMakeId)
            {
                continue;
            }

            if (CraftInt(data, "Level", 0) < CraftDismantleMinLevel)
            {
                continue;
            }

            if (itemType == null)
            {
                itemType = data.GetType();
            }

            picked.Add(data);
        }

        if (picked.Count < _craftCount)
        {
            fail = "可拆只有" + picked.Count + "/" + _craftCount + "件";
            return false;
        }

        if (itemType == null)
        {
            fail = "没有可拆装备";
            return false;
        }

        try
        {
            var listType = typeof(List<>).MakeGenericType(itemType);
            selected = Activator.CreateInstance(listType) as IList;
            if (selected == null)
            {
                fail = "拆解列表建不起来";
                return false;
            }

            for (var i = 0; i < picked.Count; i++)
            {
                selected.Add(picked[i]);
            }

            return true;
        }
        catch (Exception ex)
        {
            WriteLog("craft dismantle list EX " + RootMessage(ex));
            fail = "拆解列表建不起来";
            return false;
        }
    }

    private static bool CraftOpenDismantlePanel(IList selected)
    {
        try
        {
            var panel = GetUiPanel("EquipDismantlePanel");
            if (panel == null)
            {
                return false;
            }

            MethodInfo open = null;
            foreach (var m in panel.GetType().GetMethods(
                         BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name != "Open")
                {
                    continue;
                }

                var ps = m.GetParameters();
                if (ps.Length == 2
                    && ps[0].ParameterType == typeof(string)
                    && typeof(IList).IsAssignableFrom(ps[1].ParameterType))
                {
                    open = m;
                    break;
                }
            }

            if (open == null)
            {
                return false;
            }

            open.Invoke(panel, new object[] { _craftUid, selected });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("craft dismantle open EX " + RootMessage(ex));
            return false;
        }
    }

    private static bool CraftClickDismantleSubmit()
    {
        try
        {
            var panel = GetUiPanel("EquipDismantlePanel");
            if (panel == null)
            {
                return false;
            }

            var click = panel.GetType().GetMethod(
                "OnClickSubmit",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                Type.EmptyTypes,
                null);
            if (click == null)
            {
                return false;
            }

            click.Invoke(panel, null);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("craft dismantle submit EX " + RootMessage(ex));
            return false;
        }
    }

    private static void CraftCloseDismantleWindows()
    {
        TryCloseUiPanel("MessageBoxPanel");
        TryCloseUiPanel("EquipDismantlePanel");
        TryCloseUiPanel("MulitSelectItemPanel");
    }

    private static bool CraftSendReturnTown()
    {
        var role = GetManagerInstance("RoleManager");
        if (role == null)
        {
            return false;
        }

        try
        {
            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var send = role.GetType().GetMethod(
                "SendMenu", flags, null, new[] { typeof(int), typeof(string) }, null);
            if (send != null)
            {
                send.Invoke(role, new object[] { 3, "-1" });
                WriteLog("craft return SendMenu(3,-1)");
                return true;
            }

            send = role.GetType().GetMethod(
                "SendMenu",
                flags,
                null,
                new[] { typeof(int), typeof(string), typeof(string), typeof(string) },
                null);
            if (send == null)
            {
                return false;
            }

            send.Invoke(role, new object[] { 3, "-1", "", "" });
            WriteLog("craft return SendMenu(3,-1) 4arg");
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("craft return EX " + RootMessage(ex));
            return false;
        }
    }

    private static bool CraftTalkWindowOpen()
    {
        if (IsDialoguePanelOpen())
        {
            return true;
        }

        var panel = FindExistingUiByType("NPCStorePanel", "FindUIPanelByType");
        if (panel == null)
        {
            panel = FindExistingUiByType("NPCStorePanel", "FindChildPanelByType");
        }

        if (panel == null)
        {
            return false;
        }

        var state = Convert.ToInt32(GetProp(panel, "eUIState") ?? GetMember(panel, "eUIState") ?? 0);
        return state == 3;
    }

    private static void CraftCloseTalkWindows()
    {
        TryCloseExistingUiPanel("NPCStorePanel");
        TryCloseExistingUiPanel("NPCChatPanel");
        TryCloseExistingUiPanel("UI_WindowsMessage");
    }

    private static bool CraftSendQuery(int recipeId)
    {
        _craftInfoSeen = CraftOneInfo();
        CraftClearOne();
        return CraftSendRecipe("获取数据", recipeId, 0);
    }

    /// <summary>回包会换成新的配方对象。面板上还留着发出去之前那份时，不能拿来判断。</summary>
    private static bool CraftInfoFresh(object one, int wantId)
    {
        if (one == null || ReferenceEquals(one, _craftInfoSeen))
        {
            return false;
        }

        return CraftInt(one, "Id", -1) == wantId;
    }

    private static bool CraftSendMake(int recipeId, int count)
    {
        return CraftSendRecipe("制造道具", recipeId, count);
    }

    private static bool CraftSendRecipe(string type, int recipeId, int count)
    {
        try
        {
            var mgr = GetManagerInstance("MakeManager");
            if (mgr == null || string.IsNullOrEmpty(_craftUid))
            {
                return false;
            }

            CraftSetBool(mgr, "IsUseBag", !_craftFromWarehouse);
            CraftSetBool(mgr, "IsPutInBag", true);
            var method = mgr.GetType().GetMethod(
                "SendRecipe",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (method == null)
            {
                return false;
            }

            method.Invoke(mgr, new object[] { type, _craftUid, recipeId, -1, count });
            WriteLog("craft send " + type + " id=" + recipeId + " num=" + count
                     + " warehouse=" + (_craftFromWarehouse ? 1 : 0));
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("craft send EX " + RootMessage(ex));
            return false;
        }
    }

    private static void CraftSetBool(object obj, string name, bool value)
    {
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var field = obj.GetType().GetField(name, flags);
        if (field != null)
        {
            field.SetValue(obj, value);
            return;
        }

        var prop = obj.GetType().GetProperty(name, flags);
        if (prop != null && prop.CanWrite)
        {
            prop.SetValue(obj, value, null);
        }
    }

    private static void CraftClearOne()
    {
        try
        {
            var panel = FindExistingUiByType("makePanel", "FindUIPanelByType");
            var field = panel?.GetType().GetField(
                "m_oneInfoData",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            field?.SetValue(panel, null);
        }
        catch
        {
            // ignore
        }
    }

    private static object CraftOneInfo()
    {
        var panel = FindExistingUiByType("makePanel", "FindUIPanelByType");
        if (panel == null)
        {
            return null;
        }

        var state = Convert.ToInt32(GetProp(panel, "eUIState") ?? GetMember(panel, "eUIState") ?? 0);
        if (state != 3)
        {
            return null;
        }

        return GetMember(panel, "m_oneInfoData") ?? GetProp(panel, "m_oneInfoData");
    }

    private static string CraftFormatSkills(object one)
    {
        var sb = new StringBuilder();
        sb.Append("已列出");
        var raw = CraftGet(one, "Skilllist");
        var list = raw as IEnumerable;
        if (list != null && !(raw is string))
        {
            foreach (var row in list)
            {
                if (row == null)
                {
                    continue;
                }

                var id = CraftInt(row, "Id", -1);
                var level = CraftInt(row, "Level", 0);
                if (id < 0)
                {
                    continue;
                }

                sb.Append('\n').Append(id).Append(' ').Append(level);
            }
        }

        return sb.ToString();
    }

    private static string CraftStandReason()
    {
        int floor;
        string floorName;
        int mapResId;
        if (!TryGetCurrentMapInfo(out floor, out floorName, out mapResId) || floor != CraftMap)
        {
            return "需要站在地图1000的150,123";
        }

        var loc = GetStaticMember("PlayerDataHolder", "location");
        var x = Convert.ToInt32(GetMember(loc, "x") ?? GetMember(loc, "X") ?? -1);
        var y = Convert.ToInt32(GetMember(loc, "y") ?? GetMember(loc, "Y") ?? -1);
        if (x != CraftStandX || y != CraftStandY)
        {
            return "需要站在150,123，现在是" + x + "," + y;
        }

        return "";
    }

    private static bool CraftFindVendor(out int obj, out string seen)
    {
        obj = -1;
        seen = "";
        try
        {
            var holder = FindType("EntityDataHolder");
            object dictObj = holder?.GetProperty(
                "characterDatas",
                BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null, null);
            if (dictObj == null)
            {
                dictObj = GetStaticMember("EntityDataHolder", "characterDatas");
            }

            var dict = dictObj as IDictionary;
            if (dict == null)
            {
                return false;
            }

            var names = new List<string>();
            foreach (DictionaryEntry entry in dict)
            {
                var cd = entry.Value;
                if (cd == null || !IsMapTalkNpc(cd))
                {
                    continue;
                }

                var x = Convert.ToInt32(GetMember(cd, "x") ?? GetProp(cd, "x") ?? -999);
                var y = Convert.ToInt32(GetMember(cd, "y") ?? GetProp(cd, "y") ?? -999);
                if (x != CraftNpcX || y != CraftNpcY)
                {
                    continue;
                }

                var name = (Convert.ToString(GetMember(cd, "name") ?? GetProp(cd, "name") ?? "") ?? "").Trim();
                var index = Convert.ToInt32(GetMember(cd, "objindex") ?? GetProp(cd, "objindex") ?? -1);
                if (index < 0)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(name))
                {
                    names.Add(name);
                }

                if (string.IsNullOrEmpty(name) || name.IndexOf("平民武器", StringComparison.Ordinal) >= 0)
                {
                    obj = index;
                    seen = name;
                    if (!string.IsNullOrEmpty(name))
                    {
                        return true;
                    }
                }
            }

            if (obj >= 0)
            {
                return true;
            }

            seen = names.Count == 0 ? "" : string.Join("/", names.ToArray());
            return false;
        }
        catch (Exception ex)
        {
            WriteLog("craft vendor EX " + RootMessage(ex));
            return false;
        }
    }

    /// <summary>-1 对话还没开；0 第二个选项不是出售；1 可以点。</summary>
    private static int CraftReadSecondOption(out string name)
    {
        name = "";
        try
        {
            if (!IsDialoguePanelOpen())
            {
                return -1;
            }

            var npcMgr = GetManagerInstance("NpcManager");
            var wmdb = npcMgr == null ? null : GetMember(npcMgr, "wmdb");
            var buttonData = wmdb == null ? null : GetMember(wmdb, "buttonData") as Array;
            if (buttonData == null || buttonData.Length == 0)
            {
                return -1;
            }

            var matched = 0;
            var found = false;
            for (var i = 0; i < buttonData.Length && i < 9; i++)
            {
                var btn = buttonData.GetValue(i);
                if (btn == null)
                {
                    continue;
                }

                var text = (Convert.ToString(GetMember(btn, "name") ?? "") ?? "").Trim();
                var value = Convert.ToInt32(GetMember(btn, "value") ?? -1);
                if (string.IsNullOrEmpty(text) || value < 0 || IsDialogueCancelName(text))
                {
                    continue;
                }

                if (matched != 1)
                {
                    matched++;
                    continue;
                }

                name = text;
                found = true;
                break;
            }

            if (!found)
            {
                return 0;
            }

            return name.IndexOf("出售", StringComparison.Ordinal) >= 0 ? 1 : 0;
        }
        catch (Exception ex)
        {
            WriteLog("craft option EX " + RootMessage(ex));
            return -1;
        }
    }

    private static List<object> CraftShopRows()
    {
        var panel = FindExistingUiByType("NPCStorePanel", "FindUIPanelByType");
        if (panel == null)
        {
            panel = FindExistingUiByType("NPCStorePanel", "FindChildPanelByType");
        }

        if (panel == null)
        {
            return null;
        }

        var state = Convert.ToInt32(GetProp(panel, "eUIState") ?? GetMember(panel, "eUIState") ?? 0);
        if (state != 3)
        {
            return null;
        }

        var info = GetMember(panel, "m_Info") ?? GetProp(panel, "m_Info");
        var raw = info == null ? null : CraftGet(info, "Sells");
        if (raw == null || raw is string)
        {
            return null;
        }

        var list = new List<object>();
        var en = raw as IEnumerable;
        if (en == null)
        {
            return null;
        }

        foreach (var row in en)
        {
            if (row != null)
            {
                list.Add(row);
            }
        }

        return list;
    }

    private static bool CraftPanelSell(List<object> rows, int owned, out int pieces, out string fail)
    {
        pieces = 0;
        fail = "没有这件装备";
        var panel = CraftStorePanel();
        if (panel == null)
        {
            fail = "没有出售窗口";
            return false;
        }

        var dict = GetMember(panel, "sellItemNumDict") ?? GetProp(panel, "sellItemNumDict");
        if (dict == null)
        {
            fail = "面板还没准备好";
            return false;
        }

        try
        {
            dict.GetType().GetMethod("Clear")?.Invoke(dict, null);
        }
        catch (Exception ex)
        {
            WriteLog("craft sell clear EX " + RootMessage(ex));
            fail = "出售没有发出去";
            return false;
        }

        var setter = dict.GetType().GetProperty("Item");
        if (setter == null)
        {
            fail = "出售没有发出去";
            return false;
        }

        var byIndex = CraftBagIndexes(_craftUid, _craftMakeId);
        var used = new HashSet<int>();
        var picked = new StringBuilder();
        for (var i = 0; i < rows.Count; i++)
        {
            var bagIndex = CraftInt(rows[i], "Index", -1);
            if (bagIndex < 0 || used.Contains(bagIndex) || !byIndex.ContainsKey(bagIndex))
            {
                continue;
            }

            var pile = byIndex[bagIndex];
            var max = CraftSellMax(panel, i);
            if (max > 0 && max < pile)
            {
                pile = max;
            }

            if (pile < 1)
            {
                continue;
            }

            try
            {
                setter.SetValue(dict, pile, new object[] { i });
            }
            catch (Exception ex)
            {
                WriteLog("craft sell set EX " + RootMessage(ex));
                fail = "出售没有发出去";
                return false;
            }

            used.Add(bagIndex);
            pieces += pile;
            picked.Append(i).Append(':').Append(bagIndex).Append('x').Append(pile).Append(' ');
        }

        if (pieces < 1)
        {
            fail = "没有这件装备";
            return false;
        }

        if (pieces < owned)
        {
            fail = "出售列表里只有" + pieces + "件，背包有" + owned + "件";
            return false;
        }

        try
        {
            var sell = panel.GetType().GetMethod(
                "SellItem",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (sell == null)
            {
                fail = "出售没有发出去";
                return false;
            }

            sell.Invoke(panel, null);
            WriteLog("craft panel sell " + picked);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("craft SellItem EX " + RootMessage(ex));
            fail = "出售没有发出去";
            return false;
        }
    }

    private static int CraftSellMax(object panel, int index)
    {
        try
        {
            var method = panel.GetType().GetMethod(
                "GetSellMaxNum",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (method == null)
            {
                return 0;
            }

            return Convert.ToInt32(method.Invoke(panel, new object[] { index }));
        }
        catch
        {
            return 0;
        }
    }

    private static object CraftStorePanel()
    {
        var panel = FindExistingUiByType("NPCStorePanel", "FindUIPanelByType");
        if (panel == null)
        {
            panel = FindExistingUiByType("NPCStorePanel", "FindChildPanelByType");
        }

        if (panel == null)
        {
            return null;
        }

        var state = Convert.ToInt32(GetProp(panel, "eUIState") ?? GetMember(panel, "eUIState") ?? 0);
        return state == 3 ? panel : null;
    }

    private static Dictionary<int, int> CraftBagIndexes(string uid, int makeId)
    {
        var map = new Dictionary<int, int>();
        var items = GetItemDatasFromUid(uid);
        if (items == null)
        {
            return map;
        }

        var start = Math.Min(CraftBagStart, items.Count);
        for (var i = start; i < items.Count; i++)
        {
            var item = items[i];
            if (item == null || Convert.ToInt32(GetMember(item, "useFlag") ?? 0) != 1)
            {
                continue;
            }

            var data = GetMember(item, "data");
            if (data == null || CraftInt(data, "Id", -1) != makeId)
            {
                continue;
            }

            var pile = CraftInt(data, "Pile", 1);
            if (pile < 1)
            {
                pile = 1;
            }

            // 出售窗口的 Index 是背包列表下标，不是道具自己的 Index。
            if (!map.ContainsKey(i))
            {
                map[i] = pile;
            }
        }

        return map;
    }

    private static int CraftCountItem(string uid, int makeId)
    {
        var items = GetItemDatasFromUid(uid);
        if (items == null)
        {
            return -1;
        }

        var count = 0;
        var start = Math.Min(CraftBagStart, items.Count);
        for (var i = start; i < items.Count; i++)
        {
            var item = items[i];
            if (item == null || Convert.ToInt32(GetMember(item, "useFlag") ?? 0) != 1)
            {
                continue;
            }

            var data = GetMember(item, "data");
            if (data == null || CraftInt(data, "Id", -1) != makeId)
            {
                continue;
            }

            var pile = CraftInt(data, "Pile", 1);
            count += pile < 1 ? 1 : pile;
        }

        return count;
    }

    private static object CraftGet(object obj, string name)
    {
        if (obj == null)
        {
            return null;
        }

        var value = GetProp(obj, name);
        if (value != null)
        {
            return value;
        }

        value = GetMember(obj, name);
        if (value != null)
        {
            return value;
        }

        try
        {
            var method = obj.GetType().GetMethod(
                "get_" + name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (method != null && method.GetParameters().Length == 0)
            {
                return method.Invoke(obj, null);
            }
        }
        catch
        {
            // ignore
        }

        return null;
    }

    private static int CraftInt(object obj, string name, int fallback)
    {
        var value = CraftGet(obj, name);
        if (value == null)
        {
            return fallback;
        }

        try
        {
            return Convert.ToInt32(value);
        }
        catch
        {
            return fallback;
        }
    }

    private static bool CraftBool(object obj, string name)
    {
        var value = CraftGet(obj, name);
        if (value == null)
        {
            return false;
        }

        try
        {
            return Convert.ToBoolean(value);
        }
        catch
        {
            return false;
        }
    }

    private static string CraftUid()
    {
        var uid = Convert.ToString(GetStaticMember("PlayerDataHolder", "SelectPlayerUid") ?? "") ?? "";
        if (string.IsNullOrEmpty(uid))
        {
            uid = GetCaptainUid();
        }

        if (string.IsNullOrEmpty(uid))
        {
            uid = GetMainPlayerUidSafe();
        }

        return uid ?? "";
    }

    private static string FormatCraftStatus()
    {
        if (!_craftActive)
        {
            return "";
        }

        return "制造: " + (_craftNote ?? "");
    }
}
