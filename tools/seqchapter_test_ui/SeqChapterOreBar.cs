using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

/// <summary>
/// 交换矿条。已经在 1071 就走到 (25,9) 再开超银。否则先回法兰治疗的回城点，导航到 1000(100,61)，等 1 秒进入 1071 后再走到 (25,9)。然后按名字精确找出矿，再逐种取满、换条、存条。
/// 矿名：铜 铁 银 纯银 金 白金 幻之钢 幻之银 勒格耐席鉧 奥利哈钢。矿条是矿名加「条」。
/// NPC 优先「交换」加矿名。地图上较长的两个是「交换勒格耐席鉧条」「交换奥利哈钢条」。
/// 散矿留在身上。换完一种后如果背包没有空格，脚本停止。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int OreBarMap = 1071;
    private const int OreBarWaitMs = 1000;
    private const int OreBarTalkMs = 500;
    private const int OreBarOpenMs = 3000;
    private const int OreBarWalkMs = 20000;
    private const int OreBarBankMs = 8000;
    private const int OreWindowExchange = 28;
    private const int OrePile = 999;

    private const int OrePhaseClear = 1;
    private const int OrePhaseScanOpen = 2;
    private const int OrePhaseScanWait = 3;
    private const int OrePhaseTakeOpen = 4;
    private const int OrePhaseTakeWait = 5;
    private const int OrePhaseTakeBag = 6;
    private const int OrePhaseWalk = 7;
    private const int OrePhaseOpen = 8;
    private const int OrePhaseClose = 9;
    private const int OrePhaseStoreOpen = 10;
    private const int OrePhaseStoreWait = 11;
    private const int OrePhaseStoreBag = 12;
    private const int OrePhaseReturn = 13;
    private const int OrePhaseWaitReturn = 14;
    private const int OrePhaseNavGate = 15;
    private const int OrePhaseWaitGate = 16;
    private const int OrePhaseStand = 17;
    private const int OreGateX = 100;
    private const int OreGateY = 61;
    private const int OreStandX = 25;
    private const int OreStandY = 9;

    private static readonly string[] OreNames =
    {
        "铜", "铁", "银", "纯银", "金", "白金", "幻之钢", "幻之银", "勒格耐席鉧", "奥利哈钢"
    };

    private static bool _oreBarActive;
    private static bool _oreBarFromControl;
    private static int _oreBarPhase;
    private static int _oreBarOre = -1;
    private static int _oreBarObj;
    private static int _oreBarX;
    private static int _oreBarY;
    private static int _oreBarBagBefore;
    private static int _oreBarTakeTries;
    private static int _oreBarStoreTries;
    private static int _oreBarBagAtExchange;
    private static int _oreBarReturnTries;
    private static long _oreBarNavAt;
    private static bool _oreBarDidExchange;
    private static long _oreBarDeadline;
    private static long _oreBarWalkAt;
    private static long _oreBarTalkAt;
    private static string _oreBarUid = "";
    private static string _oreBarNpc = "";
    private static readonly int[] _oreBarPressed = new int[10];
    private static readonly bool[] _oreBarWant = new bool[10];
    private static readonly List<int> _oreBarStoreIndexes = new List<int>();

    public static string TryStartOreBarFromControl()
    {
        return OreStart(true);
    }

    private static void StartOreBarTest()
    {
        OreStart(false);
    }

    private static string OreStart(bool fromControl)
    {
        if (_oreBarActive)
        {
            var busy = "交换矿条已在运行";
            if (fromControl)
            {
                SetControlResult(false, busy);
            }
            else
            {
                Tip(busy);
            }

            return busy;
        }

        var main = GetMainPlayerUidSafe();
        var captain = GetCaptainUid() ?? "";
        if (string.IsNullOrEmpty(main) || !string.Equals(main, captain, StringComparison.Ordinal))
        {
            var skip = "不是队长，未压矿";
            if (fromControl)
            {
                SetControlResult(true, skip);
                return "已启动";
            }

            Tip("交换矿条：" + skip);
            return skip;
        }

        _oreBarFromControl = fromControl;
        _oreBarUid = main;
        _oreBarActive = true;
        _oreBarOre = -1;
        _oreBarWalkAt = 0;
        _oreBarTakeTries = 0;
        _oreBarStoreTries = 0;
        for (var i = 0; i < OreNames.Length; i++)
        {
            _oreBarPressed[i] = 0;
            _oreBarWant[i] = false;
        }

        if (OreStoreShown())
        {
            TryCloseExistingUiPanel("NPCStorePanel");
            _oreBarPhase = OrePhaseClear;
            _oreBarDeadline = NowMs() + OreBarWaitMs;
            OreProgress("先关掉卡住的兑换窗");
            return "已启动";
        }

        OreBeginPrepare();
        return "已启动";
    }

    private static string OreRefuse(bool fromControl, string reason)
    {
        var msg = "交换矿条：" + reason;
        if (fromControl)
        {
            SetControlResult(false, "压条失败：" + reason + "；已压" + OreSummary());
        }
        else
        {
            Tip(msg);
        }

        return msg;
    }

    private static void TickOreBarTest()
    {
        if (!_oreBarActive)
        {
            return;
        }

        var now = NowMs();
        if (_oreBarPhase == OrePhaseClear)
        {
            if (now < _oreBarDeadline)
            {
                return;
            }

            OreBeginPrepare();
            return;
        }

        if (_oreBarPhase == OrePhaseReturn)
        {
            if (!FloraHealSendReturnCity())
            {
                OreFail("回城发包失败");
                return;
            }

            _oreBarPhase = OrePhaseWaitReturn;
            _oreBarNavAt = now;
            _oreBarDeadline = now + 10000;
            OreProgress("回城点2");
            Tip("交换矿条：回城");
            return;
        }

        if (_oreBarPhase == OrePhaseWaitReturn)
        {
            if (now - _oreBarNavAt >= OreBarWaitMs && OreAtReturn())
            {
                _oreBarPhase = OrePhaseNavGate;
                _oreBarNavAt = 0;
                _oreBarDeadline = now + OreBarWalkMs;
                OreProgress("去100,61");
                return;
            }

            if (now < _oreBarDeadline)
            {
                return;
            }

            _oreBarReturnTries++;
            if (_oreBarReturnTries >= 3)
            {
                OreFail("回城三次未到法兰");
                return;
            }

            _oreBarPhase = OrePhaseReturn;
            return;
        }

        if (_oreBarPhase == OrePhaseNavGate)
        {
            var floor = OreFloor();
            if (floor == OreBarMap || OreAtGate())
            {
                _oreBarPhase = OrePhaseWaitGate;
                _oreBarDeadline = now + OreBarWaitMs;
                OreProgress("等进入1071");
                return;
            }

            if (now >= _oreBarDeadline)
            {
                OreFail("没有走到100,61");
                return;
            }

            if (!IsWalkSystemPathBusy() && now - _oreBarNavAt >= 1500)
            {
                _oreBarNavAt = now;
                string how;
                if (!TryNavigateTo(FloraHealReturnFloor, OreGateX, OreGateY, out how))
                {
                    WriteLog("ore-bar nav gate fail " + how);
                }
                else
                {
                    WriteLog("ore-bar nav gate " + how);
                }
            }

            return;
        }

        if (_oreBarPhase == OrePhaseWaitGate)
        {
            if (now < _oreBarDeadline)
            {
                return;
            }

            if (OreFloor() != OreBarMap)
            {
                OreFail("没有进到1071");
                return;
            }

            OreBeginStand();
            return;
        }

        if (_oreBarPhase == OrePhaseStand)
        {
            if (OreFloor() != OreBarMap)
            {
                OreFail("不在1071");
                return;
            }

            if (OreAtStand())
            {
                OreBeginScan();
                Tip("交换矿条：已到25,9，开始看超银");
                return;
            }

            if (now >= _oreBarDeadline)
            {
                OreFail("没有走到25,9");
                return;
            }

            if (!IsWalkSystemPathBusy() && now - _oreBarNavAt >= 1500)
            {
                _oreBarNavAt = now;
                if (!TryWalkTo(OreStandX, OreStandY))
                {
                    WriteLog("ore-bar stand walk fail");
                }
            }

            return;
        }

        if (_oreBarPhase == OrePhaseScanOpen || _oreBarPhase == OrePhaseTakeOpen || _oreBarPhase == OrePhaseStoreOpen)
        {
            if (now < _oreBarDeadline)
            {
                return;
            }

            if (_oreBarPhase == OrePhaseScanOpen)
            {
                _oreBarPhase = OrePhaseScanWait;
            }
            else if (_oreBarPhase == OrePhaseTakeOpen)
            {
                _oreBarPhase = OrePhaseTakeWait;
            }
            else
            {
                _oreBarPhase = OrePhaseStoreWait;
            }

            _oreBarDeadline = now + OreBarBankMs;
            return;
        }

        if (_oreBarPhase == OrePhaseScanWait)
        {
            IList update;
            if (!TryGetAccountBankUpdateItems(out update))
            {
                if (now >= _oreBarDeadline)
                {
                    OreFail("超银没有回包");
                }

                return;
            }

            OreReadBankOres(update);
            OreLogBank(update);
            if (!OreAnyWanted())
            {
                TryDismissItemBankAfterStore(_oreBarUid);
                OreFinish("超银没有矿");
                return;
            }

            _oreBarOre = -1;
            OreAdvanceOre();
            return;
        }

        if (_oreBarPhase == OrePhaseTakeWait)
        {
            IList update;
            if (!TryGetAccountBankUpdateItems(out update))
            {
                if (now >= _oreBarDeadline)
                {
                    OreFail("取矿时超银没有回包");
                }

                return;
            }

            OreSendNextTake(update);
            return;
        }

        if (_oreBarPhase == OrePhaseTakeBag)
        {
            var have = OreCountNamed(_oreBarUid, OreNames[_oreBarOre]);
            if (have > _oreBarBagBefore)
            {
                var empty = CountBagEmptySlots(_oreBarUid);
                WriteLog("ore-bar took " + OreNames[_oreBarOre] + " bag=" + have + " empty=" + empty);
                if (empty > 0)
                {
                    OreOpenBank(OrePhaseTakeOpen);
                    return;
                }

                OreGoExchange();
                return;
            }

            if (now >= _oreBarDeadline)
            {
                _oreBarTakeTries++;
                if (_oreBarTakeTries >= 2)
                {
                    OreFail("没有取出" + OreNames[_oreBarOre]);
                    return;
                }

                OreOpenBank(OrePhaseTakeOpen);
            }

            return;
        }

        if (_oreBarPhase == OrePhaseWalk)
        {
            if (!OreOnMap())
            {
                OreFail("不在1071");
                return;
            }

            if (OreNearNpc())
            {
                if (_oreBarTalkAt <= 0)
                {
                    _oreBarTalkAt = now;
                    return;
                }

                if (now - _oreBarTalkAt < OreBarTalkMs)
                {
                    return;
                }

                OreLook();
                return;
            }

            _oreBarTalkAt = 0;

            if (now >= _oreBarDeadline)
            {
                OreFail("走不到" + _oreBarNpc);
                return;
            }

            if (!IsWalkSystemPathBusy() && now - _oreBarWalkAt >= 1500)
            {
                _oreBarWalkAt = now;
                if (!TryWalkTo(_oreBarX, _oreBarY))
                {
                    WriteLog("ore-bar walk fail " + _oreBarNpc + " @" + _oreBarX + "," + _oreBarY);
                }
            }

            return;
        }

        if (_oreBarPhase == OrePhaseOpen)
        {
            if (OreWindowReady())
            {
                OreExchangeCurrent();
                _oreBarPhase = OrePhaseClose;
                _oreBarDeadline = now + OreBarWaitMs;
                return;
            }

            if (now >= _oreBarDeadline)
            {
                WriteLog("ore-bar open timeout " + OreWmdbSig());
                OreFail("没有打开" + _oreBarNpc);
            }

            return;
        }

        if (_oreBarPhase == OrePhaseClose)
        {
            if (now < _oreBarDeadline)
            {
                return;
            }

            TryCloseExistingUiPanel("NPCStorePanel");
            var empty = CountBagEmptySlots(_oreBarUid);
            WriteLog("ore-bar after " + OreNames[_oreBarOre] + " empty=" + empty + " pressed=" + _oreBarPressed[_oreBarOre]);
            if (empty <= 0)
            {
                OreFail("换完" + OreNames[_oreBarOre] + "后背包没有空格");
                return;
            }

            var left = OreCountNamed(_oreBarUid, OreNames[_oreBarOre]);
            if (!_oreBarDidExchange && left >= 20)
            {
                OreFail(OreNames[_oreBarOre] + "没有换成矿条");
                return;
            }

            if (_oreBarDidExchange && left >= 20 && left >= _oreBarBagAtExchange)
            {
                OreFail("兑换后" + OreNames[_oreBarOre] + "还在身上");
                return;
            }

            _oreBarTakeTries = 0;
            OreOpenBank(OrePhaseTakeOpen);
            return;
        }

        if (_oreBarPhase == OrePhaseStoreWait)
        {
            if (now < _oreBarDeadline && !TryGetAccountBankUpdateItems(out _))
            {
                return;
            }

            OreSendStore();
            return;
        }

        if (_oreBarPhase == OrePhaseStoreBag)
        {
            if (!OreBagStillHasIndexes(_oreBarUid, _oreBarStoreIndexes, OreNames[_oreBarOre] + "条"))
            {
                WriteLog("ore-bar stored " + (OreNames[_oreBarOre] + "条"));
                TryDismissItemBankAfterStore(_oreBarUid);
                OreAdvanceOre();
                return;
            }

            if (now >= _oreBarDeadline)
            {
                _oreBarStoreTries++;
                if (_oreBarStoreTries >= 2)
                {
                    OreFail(OreNames[_oreBarOre] + "条没有存进超银");
                    return;
                }

                OreBeginStore();
            }
        }
    }

    private static void OreBeginPrepare()
    {
        if (OreFloor() == OreBarMap)
        {
            OreBeginStand();
            Tip("交换矿条：已在1071，去25,9");
            return;
        }

        OreBeginReturn();
    }

    private static void OreBeginReturn()
    {
        _oreBarPhase = OrePhaseReturn;
        _oreBarReturnTries = 0;
        OreProgress("回城点2");
    }

    private static int OreFloor()
    {
        if (!TryGetCurrentMapInfo(out var floor, out _, out _))
        {
            return 0;
        }

        return floor;
    }

    private static bool OreAtReturn()
    {
        if (OreFloor() != FloraHealReturnFloor || !TryGetPlayerXY(out var x, out var y))
        {
            return false;
        }

        return OreNear(x, y, FloraHealReturnX, FloraHealReturnY);
    }

    private static bool OreAtGate()
    {
        if (OreFloor() != FloraHealReturnFloor || !TryGetPlayerXY(out var x, out var y))
        {
            return false;
        }

        return OreNear(x, y, OreGateX, OreGateY);
    }

    private static void OreBeginStand()
    {
        _oreBarPhase = OrePhaseStand;
        _oreBarNavAt = 0;
        _oreBarDeadline = NowMs() + OreBarWalkMs;
        OreProgress("去25,9");
    }

    private static bool OreAtStand()
    {
        if (OreFloor() != OreBarMap || !TryGetPlayerXY(out var x, out var y))
        {
            return false;
        }

        return x == OreStandX && y == OreStandY;
    }

    private static bool OreNear(int x, int y, int tx, int ty)
    {
        var dx = x - tx;
        if (dx < 0)
        {
            dx = -dx;
        }

        var dy = y - ty;
        if (dy < 0)
        {
            dy = -dy;
        }

        return dx <= 1 && dy <= 1;
    }

    private static void OreBeginScan()
    {
        TryDismissItemBankAfterStore(_oreBarUid);
        ClearAccountBankItemCache();
        TryOpenRemoteAccountItemBank(_oreBarUid);
        _oreBarPhase = OrePhaseScanOpen;
        _oreBarDeadline = NowMs() + 400;
        OreProgress("打开超银");
    }

    private static void OreAdvanceOre()
    {
        _oreBarOre++;
        while (_oreBarOre < OreNames.Length && !_oreBarWant[_oreBarOre])
        {
            _oreBarOre++;
        }

        if (_oreBarOre >= OreNames.Length)
        {
            TryDismissItemBankAfterStore(_oreBarUid);
            OreFinish(OreSummary());
            return;
        }

        _oreBarTakeTries = 0;
        _oreBarStoreTries = 0;
        OreProgress("取" + OreNames[_oreBarOre]);
        Tip("交换矿条：开始" + OreNames[_oreBarOre]);
        OreOpenBank(OrePhaseTakeOpen);
    }

    private static void OreOpenBank(int phase)
    {
        ClearAccountBankItemCache();
        TryOpenRemoteAccountItemBank(_oreBarUid);
        _oreBarPhase = phase;
        _oreBarDeadline = NowMs() + 400;
    }

    private static void OreSendNextTake(IList update)
    {
        var name = OreNames[_oreBarOre];
        int bankIndex;
        int pile;
        if (!OreFindBankStack(update, name, out bankIndex, out pile))
        {
            var bag = OreCountNamed(_oreBarUid, name);
            if (bag >= 20)
            {
                if (_oreBarDidExchange && bag >= _oreBarBagAtExchange)
                {
                    OreFail("兑换后" + name + "还在身上");
                    return;
                }

                OreGoExchange();
                return;
            }

            WriteLog("ore-bar bank empty " + name + " bag=" + bag);
            OreBeginStore();
            return;
        }

        var empty = CountBagEmptySlots(_oreBarUid);
        if (empty <= 0)
        {
            if (OreCountNamed(_oreBarUid, name) >= 20)
            {
                OreGoExchange();
                return;
            }

            OreFail("背包没有空格，取不出" + name);
            return;
        }

        var num = pile;
        var room = empty * OrePile;
        if (num > room)
        {
            num = room;
        }

        if (num < 1)
        {
            OreFail("背包没有空格，取不出" + name);
            return;
        }

        _oreBarBagBefore = OreCountNamed(_oreBarUid, name);
        if (_oreBarBagBefore < 0)
        {
            _oreBarBagBefore = 0;
        }

        if (!TrySendAccountBankTakeNum(_oreBarUid, bankIndex, num))
        {
            OreFail("取出" + name + "发包失败");
            return;
        }

        _oreBarPhase = OrePhaseTakeBag;
        _oreBarDeadline = NowMs() + OreBarBankMs;
        WriteLog("ore-bar take " + name + " idx=" + bankIndex + " num=" + num + " empty=" + empty);
        OreProgress("取出" + name + "×" + num);
    }

    private static void OreGoExchange()
    {
        TryDismissItemBankAfterStore(_oreBarUid);
        var name = OreNames[_oreBarOre];
        if (!OreFindNpc(name, out _oreBarNpc, out _oreBarObj, out _oreBarX, out _oreBarY))
        {
            OreFail("地图上没有" + name + "的交换NPC");
            return;
        }

        _oreBarDidExchange = false;
        _oreBarBagAtExchange = OreCountNamed(_oreBarUid, name);
        _oreBarPhase = OrePhaseWalk;
        _oreBarDeadline = NowMs() + OreBarWalkMs;
        _oreBarWalkAt = 0;
        _oreBarTalkAt = 0;
        WriteLog("ore-bar go " + _oreBarNpc + " @" + _oreBarX + "," + _oreBarY);
        OreProgress("去" + _oreBarNpc);
    }

    private static void OreLook()
    {
        if (!FullScriptSendLookNpc(_oreBarObj))
        {
            OreFail("对话" + _oreBarNpc + "失败");
            return;
        }

        _oreBarPhase = OrePhaseOpen;
        _oreBarDeadline = NowMs() + OreBarOpenMs;
        WriteLog("ore-bar look " + _oreBarNpc + " obj=" + _oreBarObj);
    }

    private static void OreExchangeCurrent()
    {
        var name = OreNames[_oreBarOre];
        var bar = name + "条";
        var shop = OreReadShop();
        if (shop == null)
        {
            WriteLog("ore-bar shop missing " + OreWmdbSig());
            Tip("交换矿条：读不到" + name + "的兑换列表");
            return;
        }

        var list = GetProp(shop, "Exchanges") ?? GetMember(shop, "Exchanges");
        var rows = list as IList;
        if (rows == null || rows.Count == 0)
        {
            WriteLog("ore-bar empty shop " + name);
            Tip("交换矿条：" + name + "的列表是空的");
            return;
        }

        object pick = null;
        var dump = new StringBuilder();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row == null)
            {
                continue;
            }

            var give = OreText(row, "Name");
            var need = OreText(row, "NeedName");
            var index = Convert.ToInt32(GetProp(row, "Index") ?? GetMember(row, "Index") ?? -1);
            var have = Convert.ToInt32(GetProp(row, "NeedNow") ?? GetMember(row, "NeedNow") ?? 0);
            var each = Convert.ToInt32(GetProp(row, "NeedTotal") ?? GetMember(row, "NeedTotal") ?? 0);
            if (dump.Length > 0)
            {
                dump.Append(" ; ");
            }

            dump.Append(need).Append("->").Append(give).Append(" now=").Append(have).Append(" each=").Append(each);
            if (pick == null && need == name && give == bar)
            {
                pick = row;
            }
        }

        WriteLog("ore-bar list " + dump);
        if (pick == null)
        {
            Tip("交换矿条：列表里没有" + name);
            return;
        }

        var shopIndex = Convert.ToInt32(GetProp(pick, "Index") ?? GetMember(pick, "Index") ?? -1);
        var nowHave = Convert.ToInt32(GetProp(pick, "NeedNow") ?? GetMember(pick, "NeedNow") ?? 0);
        var eachNeed = Convert.ToInt32(GetProp(pick, "NeedTotal") ?? GetMember(pick, "NeedTotal") ?? 0);
        if (shopIndex < 0 || eachNeed <= 0 || nowHave < eachNeed)
        {
            WriteLog("ore-bar short " + name + " have=" + nowHave + " each=" + eachNeed);
            Tip("交换矿条：" + name + "不够一组");
            return;
        }

        var count = nowHave / eachNeed;
        if (!OreSendWindows(shopIndex + "|" + count + "|"))
        {
            Tip("交换矿条：" + name + "发包失败");
            return;
        }

        _oreBarDidExchange = true;
        _oreBarPressed[_oreBarOre] += count;
        WriteLog("ore-bar send " + name + " bars=" + count + " total=" + _oreBarPressed[_oreBarOre]);
        Tip("交换矿条：" + name + "换了" + count + "条");
        OreProgress(name + "已换" + _oreBarPressed[_oreBarOre] + "条");
    }

    private static void OreBeginStore()
    {
        var bar = OreNames[_oreBarOre] + "条";
        _oreBarStoreIndexes.Clear();
        OreCollectBagIndexes(_oreBarUid, bar, _oreBarStoreIndexes);
        if (_oreBarStoreIndexes.Count == 0)
        {
            WriteLog("ore-bar no bars to store " + bar);
            TryDismissItemBankAfterStore(_oreBarUid);
            OreAdvanceOre();
            return;
        }

        TryDismissItemBankAfterStore(_oreBarUid);
        ClearAccountBankItemCache();
        TryOpenRemoteAccountItemBank(_oreBarUid);
        _oreBarPhase = OrePhaseStoreOpen;
        _oreBarDeadline = NowMs() + 400;
        OreProgress("存" + bar);
    }

    private static void OreSendStore()
    {
        if (_oreBarStoreIndexes.Count == 0)
        {
            OreAdvanceOre();
            return;
        }

        if (!TrySendAccountBankPutItems(_oreBarUid, _oreBarStoreIndexes))
        {
            OreFail("存" + OreNames[_oreBarOre] + "条发包失败");
            return;
        }

        _oreBarPhase = OrePhaseStoreBag;
        _oreBarDeadline = NowMs() + OreBarBankMs;
        WriteLog("ore-bar store " + (OreNames[_oreBarOre] + "条") + " n=" + _oreBarStoreIndexes.Count);
    }

    private static void OreReadBankOres(IList update)
    {
        for (var i = 0; i < OreNames.Length; i++)
        {
            _oreBarWant[i] = false;
        }

        if (update == null)
        {
            return;
        }

        for (var i = 0; i < update.Count; i++)
        {
            var row = update[i];
            if (row == null)
            {
                continue;
            }

            var itemName = OreBankItemName(row);
            for (var n = 0; n < OreNames.Length; n++)
            {
                if (itemName == OreNames[n])
                {
                    _oreBarWant[n] = true;
                }
            }
        }
    }

    private static void OreLogBank(IList update)
    {
        var sb = new StringBuilder();
        for (var n = 0; n < OreNames.Length; n++)
        {
            var pile = 0;
            if (update != null)
            {
                for (var i = 0; i < update.Count; i++)
                {
                    var row = update[i];
                    if (row == null || OreBankItemName(row) != OreNames[n])
                    {
                        continue;
                    }

                    var one = Convert.ToInt32(GetMember(row, "Pile") ?? GetProp(row, "Pile") ?? 1);
                    if (one < 1)
                    {
                        one = 1;
                    }

                    pile += one;
                }
            }

            if (sb.Length > 0)
            {
                sb.Append(' ');
            }

            sb.Append(OreNames[n]).Append('=').Append(pile);
        }

        WriteLog("ore-bar bank " + sb);
        Tip("超银矿：" + OreWantedText());
    }

    private static bool OreFindBankStack(IList update, string exactName, out int bankIndex, out int pile)
    {
        bankIndex = -1;
        pile = 0;
        if (update == null)
        {
            return false;
        }

        for (var i = 0; i < update.Count; i++)
        {
            var row = update[i];
            if (row == null || OreBankItemName(row) != exactName)
            {
                continue;
            }

            var index = Convert.ToInt32(GetMember(row, "Index") ?? GetProp(row, "Index") ?? -1);
            var one = Convert.ToInt32(GetMember(row, "Pile") ?? GetProp(row, "Pile") ?? 1);
            if (index < 0 || one < 1)
            {
                continue;
            }

            bankIndex = index;
            pile = one;
            return true;
        }

        return false;
    }

    private static string OreBankItemName(object row)
    {
        var itemId = Convert.ToInt32(GetMember(row, "Itemid") ?? GetProp(row, "Itemid") ?? 0);
        if (itemId <= 0)
        {
            return "";
        }

        return FormatItemConfigDisplayName(TryGetItemConfigById(itemId));
    }

    private static int OreCountNamed(string uid, string exactName)
    {
        var items = GetItemDatasFromUid(uid);
        if (items == null)
        {
            return -1;
        }

        var total = 0;
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item == null || Convert.ToInt32(GetMember(item, "useFlag") ?? 0) != 1)
            {
                continue;
            }

            var data = GetMember(item, "data") ?? item;
            if (FormatItemConfigDisplayName(data) != exactName)
            {
                continue;
            }

            var pile = Convert.ToInt32(GetProp(data, "Pile") ?? GetMember(data, "Pile") ?? GetMember(data, "pile") ?? 0);
            if (pile < 1)
            {
                pile = 1;
            }

            total += pile;
        }

        return total;
    }

    private static void OreCollectBagIndexes(string uid, string exactName, List<int> indexes)
    {
        indexes.Clear();
        var items = GetItemDatasFromUid(uid);
        if (items == null)
        {
            return;
        }

        var start = Math.Min(8, items.Count);
        for (var i = start; i < items.Count; i++)
        {
            var item = items[i];
            if (item == null || Convert.ToInt32(GetMember(item, "useFlag") ?? 0) != 1)
            {
                continue;
            }

            var data = GetMember(item, "data");
            if (data == null || FormatItemConfigDisplayName(data) != exactName)
            {
                continue;
            }

            var index = Convert.ToInt32(GetMember(data, "Index") ?? i);
            if (index >= 0)
            {
                indexes.Add(index);
            }
        }
    }

    private static bool OreBagStillHasIndexes(string uid, List<int> indexes, string exactName)
    {
        if (indexes == null || indexes.Count == 0)
        {
            return false;
        }

        var items = GetItemDatasFromUid(uid);
        if (items == null)
        {
            return true;
        }

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item == null || Convert.ToInt32(GetMember(item, "useFlag") ?? 0) != 1)
            {
                continue;
            }

            var data = GetMember(item, "data");
            if (data == null || FormatItemConfigDisplayName(data) != exactName)
            {
                continue;
            }

            var index = Convert.ToInt32(GetMember(data, "Index") ?? -1);
            if (indexes.Contains(index))
            {
                return true;
            }
        }

        return false;
    }

    private static bool OreFindNpc(string oreName, out string npcName, out int obj, out int x, out int y)
    {
        var first = "交换" + oreName;
        var second = first + "条";
        if (TryFindOreBarNpc(first, out obj, out x, out y, out _))
        {
            npcName = first;
            return true;
        }

        if (TryFindOreBarNpc(second, out obj, out x, out y, out _))
        {
            npcName = second;
            return true;
        }

        npcName = first;
        obj = -1;
        x = 0;
        y = 0;
        return false;
    }

    private static bool OreOnMap()
    {
        return TryGetCurrentMapInfo(out var floor, out _, out _) && floor == OreBarMap;
    }

    private static bool OreNearNpc()
    {
        if (!TryGetPlayerXY(out var x, out var y))
        {
            return false;
        }

        var dx = x - _oreBarX;
        if (dx < 0)
        {
            dx = -dx;
        }

        var dy = y - _oreBarY;
        if (dy < 0)
        {
            dy = -dy;
        }

        return dx <= 1 && dy <= 1;
    }

    private static bool OreWindowReady()
    {
        try
        {
            var npcMgr = GetManagerInstance("NpcManager");
            var wmdb = npcMgr == null ? null : GetMember(npcMgr, "wmdb");
            var windowType = Convert.ToInt32(wmdb == null ? 0 : (GetMember(wmdb, "windowType") ?? 0));
            return windowType == OreWindowExchange && OreStoreShown();
        }
        catch
        {
            return false;
        }
    }

    private static bool OreStoreShown()
    {
        var panel = FindExistingUiByType("NPCStorePanel", "FindUIPanelByType");
        return panel != null && OrePanelShown(panel);
    }

    private static bool OreAnyWanted()
    {
        for (var i = 0; i < _oreBarWant.Length; i++)
        {
            if (_oreBarWant[i])
            {
                return true;
            }
        }

        return false;
    }

    private static string OreWantedText()
    {
        var sb = new StringBuilder();
        for (var i = 0; i < OreNames.Length; i++)
        {
            if (!_oreBarWant[i])
            {
                continue;
            }

            if (sb.Length > 0)
            {
                sb.Append('、');
            }

            sb.Append(OreNames[i]);
        }

        return sb.Length == 0 ? "没有" : sb.ToString();
    }

    private static string OreSummary()
    {
        var sb = new StringBuilder();
        for (var i = 0; i < OreNames.Length; i++)
        {
            if (_oreBarPressed[i] <= 0)
            {
                continue;
            }

            if (sb.Length > 0)
            {
                sb.Append('、');
            }

            sb.Append(OreNames[i]).Append(_oreBarPressed[i]).Append("条");
        }

        return sb.Length == 0 ? "没有压成矿条" : sb.ToString();
    }

    private static void OreProgress(string note)
    {
        if (_oreBarFromControl)
        {
            SetControlResult(false, "进行中 " + note);
        }
    }

    private static void OreFinish(string summary)
    {
        _oreBarActive = false;
        _oreBarPhase = 0;
        var text = "已压条 " + summary;
        SetControlResult(true, text);
        Tip("交换矿条完成：" + summary);
        WriteLog("ore-bar done " + text);
    }

    private static void OreFail(string reason)
    {
        _oreBarActive = false;
        _oreBarPhase = 0;
        TryCloseExistingUiPanel("NPCStorePanel");
        var text = "压条失败：" + reason + "；已压" + OreSummary();
        SetControlResult(false, text);
        Tip(text);
        WriteLog("ore-bar fail " + text);
    }

    private static string OreText(object obj, string name)
    {
        return (Convert.ToString(GetProp(obj, name) ?? GetMember(obj, name) ?? "") ?? "").Trim();
    }

    private static bool OreSendWindows(string data)
    {
        try
        {
            var npcMgr = GetManagerInstance("NpcManager");
            var wmdb = npcMgr == null ? null : GetMember(npcMgr, "wmdb");
            if (npcMgr == null || wmdb == null)
            {
                return false;
            }

            var loc = GetStaticMember("PlayerDataHolder", "location");
            var x = Convert.ToInt32(GetMember(loc, "x") ?? GetMember(loc, "X") ?? 0);
            var y = Convert.ToInt32(GetMember(loc, "y") ?? GetMember(loc, "Y") ?? 0);
            var seqno = Convert.ToInt32(GetMember(wmdb, "seqno") ?? 0);
            var objindex = Convert.ToInt32(GetMember(wmdb, "objindex") ?? 0);
            var windowType = Convert.ToInt32(GetMember(wmdb, "windowType") ?? 0);
            var uid = Convert.ToString(GetMember(wmdb, "m_Uid") ?? "") ?? "";
            if (string.IsNullOrEmpty(uid))
            {
                uid = _oreBarUid;
            }

            MethodInfo send = null;
            foreach (var m in npcMgr.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name == "SendWindows" && m.GetParameters().Length >= 8)
                {
                    send = m;
                    break;
                }
            }

            if (send == null)
            {
                return false;
            }

            var ps = send.GetParameters();
            var args = new object[ps.Length];
            args[0] = x;
            args[1] = y;
            args[2] = seqno;
            args[3] = objindex;
            args[4] = 0;
            args[5] = data;
            args[6] = windowType;
            args[7] = uid;
            for (var i = 8; i < ps.Length; i++)
            {
                args[i] = ps[i].ParameterType.IsValueType
                    ? Activator.CreateInstance(ps[i].ParameterType)
                    : null;
            }

            send.Invoke(npcMgr, args);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("ore-bar send EX " + RootMessage(ex));
            return false;
        }
    }

    private static object OreReadShop()
    {
        try
        {
            var npcMgr = GetManagerInstance("NpcManager");
            var wmdb = npcMgr == null ? null : GetMember(npcMgr, "wmdb");
            var ext = wmdb == null ? null : GetMember(wmdb, "Extensions");
            var bytes = TryToByteArray(ext);
            var shopType = FindType("Proto_Shop");
            var netType = FindType("NetManager");
            if (bytes == null || bytes.Length == 0 || shopType == null || netType == null)
            {
                return null;
            }

            MethodInfo read = null;
            foreach (var m in netType.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (m.Name == "ReadMsg" && m.IsGenericMethodDefinition)
                {
                    read = m;
                    break;
                }
            }

            if (read == null)
            {
                return null;
            }

            var generic = read.MakeGenericMethod(shopType);
            var ps = generic.GetParameters();
            return ps.Length >= 2
                ? generic.Invoke(null, new object[] { bytes, null })
                : generic.Invoke(null, new object[] { bytes });
        }
        catch (Exception ex)
        {
            WriteLog("ore-bar shop EX " + RootMessage(ex));
            return null;
        }
    }

    private static bool TryFindOreBarNpc(string want, out int obj, out int x, out int y, out string seen)
    {
        obj = -1;
        x = 0;
        y = 0;
        var names = new List<string>();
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

            var dict = dictObj as IDictionary;
            if (dict != null)
            {
                foreach (DictionaryEntry e in dict)
                {
                    var cd = e.Value;
                    if (cd == null || !IsMapTalkNpc(cd))
                    {
                        continue;
                    }

                    var npc = (Convert.ToString(GetMember(cd, "name") ?? GetProp(cd, "name") ?? "") ?? "").Trim();
                    if (npc.IndexOf("交换", StringComparison.Ordinal) >= 0 && names.Count < 12)
                    {
                        names.Add(npc);
                    }

                    if (obj >= 0 || npc != want)
                    {
                        continue;
                    }

                    var objindex = Convert.ToInt32(GetMember(cd, "objindex") ?? GetProp(cd, "objindex") ?? -1);
                    if (objindex < 0)
                    {
                        continue;
                    }

                    obj = objindex;
                    x = Convert.ToInt32(GetMember(cd, "x") ?? GetProp(cd, "x") ?? 0);
                    y = Convert.ToInt32(GetMember(cd, "y") ?? GetProp(cd, "y") ?? 0);
                }
            }
        }
        catch (Exception ex)
        {
            WriteLog("ore-bar find EX " + RootMessage(ex));
        }

        seen = names.Count == 0 ? "(none)" : string.Join("/", names.ToArray());
        return obj >= 0;
    }

    private static bool OrePanelShown(object panel)
    {
        var state = Convert.ToInt32(GetProp(panel, "eUIState") ?? GetMember(panel, "eUIState") ?? 0);
        if (state != 3)
        {
            return false;
        }

        var hid = GetProp(panel, "isHided") ?? GetMember(panel, "isHided");
        return !(hid is bool && (bool)hid);
    }

    private static string OreWmdbSig()
    {
        try
        {
            var npcMgr = GetManagerInstance("NpcManager");
            var wmdb = npcMgr == null ? null : GetMember(npcMgr, "wmdb");
            if (wmdb == null)
            {
                return "wmdb=null";
            }

            var windowType = Convert.ToInt32(GetMember(wmdb, "windowType") ?? 0);
            var seqno = Convert.ToInt32(GetMember(wmdb, "seqno") ?? 0);
            return "type=" + windowType + " seq=" + seqno;
        }
        catch (Exception ex)
        {
            return "wmdb EX " + RootMessage(ex);
        }
    }
}
