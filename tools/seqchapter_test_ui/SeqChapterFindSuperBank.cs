using System;

/// <summary>
/// 找超银：回城点3 到 1000(242,100)，走到 (238,111) 进 1121，再到 (11,13)，发重叠站位。
/// 不打开银行。调用方自己 Tick。以后别的脚本也可以 Begin / Tick。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int FindBankTownFloor = 1000;
    private const int FindBankReturnX = 242;
    private const int FindBankReturnY = 100;
    private const int FindBankDoorX = 238;
    private const int FindBankDoorY = 111;
    private const int FindBankFloor = 1121;
    private const int FindBankStandX = 11;
    private const int FindBankStandY = 13;
    private const int FindBankMaxTries = 3;
    private const long FindBankReturnWaitMs = 8000;
    private const long FindBankAfterReturnMs = 2000;
    private const long FindBankNavWaitMs = 20000;
    private const long FindBankStuckMs = 6000;
    private const long FindBankAfterWarpMs = 2000;

    private const int FindBankPhaseReturn = 1;
    private const int FindBankPhaseWaitReturn = 2;
    private const int FindBankPhaseNavDoor = 3;
    private const int FindBankPhaseWaitWarp = 4;
    private const int FindBankPhaseAfterWarp = 5;
    private const int FindBankPhaseNavStand = 6;
    private const int FindBankPhaseWaitStand = 7;
    private const int FindBankPhaseOverlap = 8;

    private static bool _findBankRunning;
    private static bool _findBankOk;
    private static int _findBankPhase;
    private static int _findBankTries;
    private static long _findBankSinceMs;
    private static long _findBankDelayUntilMs;
    private static int _findBankLastX = int.MinValue;
    private static int _findBankLastY = int.MinValue;
    private static string _findBankNote = "";
    private static string _findBankFail = "";

    private static bool FindSuperBankRunning()
    {
        return _findBankRunning;
    }

    private static bool FindSuperBankOk()
    {
        return _findBankOk;
    }

    private static string FindSuperBankNote()
    {
        return _findBankNote ?? "";
    }

    private static string FindSuperBankFail()
    {
        return _findBankFail ?? "";
    }

    private static void CancelFindSuperBank()
    {
        _findBankRunning = false;
        _findBankPhase = 0;
        _findBankDelayUntilMs = 0;
    }

    private static void BeginFindSuperBank()
    {
        _findBankRunning = true;
        _findBankOk = false;
        _findBankFail = "";
        _findBankTries = 0;
        _findBankLastX = int.MinValue;
        _findBankLastY = int.MinValue;
        _findBankDelayUntilMs = 0;
        FindBankEnter(FindBankPhaseReturn, "回城点3");
        WriteLog("find-bank start");
    }

    private static void FindBankEnter(int phase, string note)
    {
        _findBankPhase = phase;
        _findBankNote = note ?? "";
        _findBankSinceMs = NowMs();
        _findBankTries = 0;
    }

    private static bool FindBankAt(int floor, int x, int y, int wantFloor, int tx, int ty)
    {
        return floor == wantFloor && Math.Abs(x - tx) + Math.Abs(y - ty) <= 2;
    }

    private static void TickFindSuperBank()
    {
        if (!_findBankRunning)
        {
            return;
        }

        var now = NowMs();
        if (_findBankDelayUntilMs > 0 && now < _findBankDelayUntilMs)
        {
            return;
        }

        _findBankDelayUntilMs = 0;
        if (IsInBattleNow())
        {
            _findBankNote = "战斗中，等出战";
            return;
        }

        int floor;
        string floorName;
        int mapRes;
        TryGetCurrentMapInfo(out floor, out floorName, out mapRes);
        TryGetPlayerXY(out var x, out var y);

        switch (_findBankPhase)
        {
            case FindBankPhaseReturn:
                if (floor == FindBankFloor && FindBankAt(floor, x, y, FindBankFloor, FindBankStandX, FindBankStandY))
                {
                    FindBankEnter(FindBankPhaseOverlap, "已在(11,13)，重叠站位");
                    break;
                }

                if (floor == FindBankFloor)
                {
                    FindBankEnter(FindBankPhaseNavStand, "已在1121，去(11,13)");
                    break;
                }

                if (FindBankAt(floor, x, y, FindBankTownFloor, FindBankReturnX, FindBankReturnY))
                {
                    _findBankPhase = FindBankPhaseNavDoor;
                    _findBankNote = "已在(242,100)，2秒后去门口";
                    _findBankDelayUntilMs = now + FindBankAfterReturnMs;
                    break;
                }

                if (!SaveGoldSendReturn())
                {
                    FindBankFail("回城点3发包失败");
                    return;
                }

                FindBankEnter(FindBankPhaseWaitReturn, "已发回城点3，等(242,100)");
                break;

            case FindBankPhaseWaitReturn:
                if (FindBankAt(floor, x, y, FindBankTownFloor, FindBankReturnX, FindBankReturnY))
                {
                    _findBankPhase = FindBankPhaseNavDoor;
                    _findBankNote = "已到(242,100)，2秒后去门口";
                    _findBankDelayUntilMs = now + FindBankAfterReturnMs;
                    break;
                }

                if (now - _findBankSinceMs < FindBankReturnWaitMs)
                {
                    _findBankNote = "等回城点3 现" + floor + " " + x + "," + y;
                    break;
                }

                _findBankTries++;
                if (_findBankTries >= FindBankMaxTries)
                {
                    FindBankFail("回城点3三次未到位");
                    return;
                }

                SaveGoldSendReturn();
                _findBankSinceMs = now;
                _findBankNote = "重试回城点3 " + _findBankTries + "/" + FindBankMaxTries;
                break;

            case FindBankPhaseNavDoor:
                FindBankNav(FindBankTownFloor, FindBankDoorX, FindBankDoorY, FindBankPhaseWaitWarp, "走向(238,111)");
                break;

            case FindBankPhaseWaitWarp:
                if (floor == FindBankFloor)
                {
                    _findBankPhase = FindBankPhaseAfterWarp;
                    _findBankNote = "已进1121，等2秒";
                    _findBankDelayUntilMs = now + FindBankAfterWarpMs;
                    break;
                }

                if (x != _findBankLastX || y != _findBankLastY)
                {
                    _findBankLastX = x;
                    _findBankLastY = y;
                    _findBankSinceMs = now;
                    _findBankNote = "走向(238,111) 现" + x + "," + y;
                    break;
                }

                if (now - _findBankSinceMs < FindBankStuckMs)
                {
                    _findBankNote = "等动身去门口 现" + floor + " " + x + "," + y;
                    break;
                }

                _findBankTries++;
                if (_findBankTries >= FindBankMaxTries)
                {
                    FindBankFail("未能切到1121");
                    return;
                }

                FindBankNav(FindBankTownFloor, FindBankDoorX, FindBankDoorY, FindBankPhaseWaitWarp, "重走(238,111)", false);
                break;

            case FindBankPhaseAfterWarp:
                FindBankEnter(FindBankPhaseNavStand, "去(11,13)");
                FindBankNav(FindBankFloor, FindBankStandX, FindBankStandY, FindBankPhaseWaitStand, "走向(11,13)");
                break;

            case FindBankPhaseNavStand:
                FindBankNav(FindBankFloor, FindBankStandX, FindBankStandY, FindBankPhaseWaitStand, "走向(11,13)");
                break;

            case FindBankPhaseWaitStand:
                if (FindBankAt(floor, x, y, FindBankFloor, FindBankStandX, FindBankStandY))
                {
                    FindBankEnter(FindBankPhaseOverlap, "重叠站位");
                    break;
                }

                if (x != _findBankLastX || y != _findBankLastY)
                {
                    _findBankLastX = x;
                    _findBankLastY = y;
                    _findBankSinceMs = now;
                }

                if (now - _findBankSinceMs < FindBankNavWaitMs)
                {
                    _findBankNote = "等(11,13) 现" + floor + " " + x + "," + y;
                    break;
                }

                _findBankTries++;
                if (_findBankTries >= FindBankMaxTries)
                {
                    FindBankFail("未走到(11,13)");
                    return;
                }

                FindBankNav(FindBankFloor, FindBankStandX, FindBankStandY, FindBankPhaseWaitStand, "重走(11,13)", false);
                break;

            case FindBankPhaseOverlap:
                var uid = GetMainPlayerUidSafe();
                if (!TrySendTeamOperation("重叠站位", uid))
                {
                    FindBankFail("重叠站位发包失败");
                    return;
                }

                _findBankRunning = false;
                _findBankOk = true;
                _findBankPhase = 0;
                _findBankNote = "已重叠站位";
                Tip("找超银：已重叠站位");
                WriteLog("find-bank overlap ok uid尾" + TailUid(uid));
                break;
        }
    }

    private static void FindBankNav(int floor, int x, int y, int nextPhase, string note, bool resetTries = true)
    {
        string how;
        if (!TryNavigateTo(floor, x, y, out how))
        {
            FindBankFail(note + "失败");
            return;
        }

        _findBankPhase = nextPhase;
        _findBankSinceMs = NowMs();
        _findBankLastX = int.MinValue;
        _findBankLastY = int.MinValue;
        if (resetTries)
        {
            _findBankTries = 0;
        }

        _findBankNote = note + " " + how;
        WriteLog("find-bank nav " + floor + " " + x + "," + y + " " + how);
    }

    private static void FindBankFail(string reason)
    {
        _findBankRunning = false;
        _findBankOk = false;
        _findBankPhase = 0;
        _findBankFail = reason ?? "找超银失败";
        _findBankNote = _findBankFail;
        WriteLog("find-bank fail " + _findBankFail);
    }
}
