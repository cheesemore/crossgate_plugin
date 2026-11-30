using System;

/// <summary>
/// 中控「挂机与传送」。慎用页。点位来自挂机面板 battle_tbautobattlenavigationconfig。
/// 勾选传送：TaskManager.SendMisc(Id)，Type=挂机传送。
/// 不勾选：TaskManager.StartWayThMissionStepByID(uid, WayId)，也就是面板上的「前往」。
/// 到落点就结束，不开始遇敌。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const long HangNavTeleportWaitMs = 20000;
    private const long HangNavGoWaitMs = 480000;
    private const long HangNavStuckMs = 25000;
    private const int HangNavMaxTries = 3;
    private const int HangNavArriveDist = 8;

    private const int HangNavPhaseSend = 1;
    private const int HangNavPhaseWait = 2;

    private static bool _hangNavActive;
    private static bool _hangNavTransmit;
    private static int _hangNavPhase;
    private static int _hangNavId;
    private static int _hangNavWayId;
    private static int _hangNavFloor;
    private static int _hangNavX;
    private static int _hangNavY;
    private static string _hangNavName = "";
    private static string _hangNavNote = "";
    private static int _hangNavTries;
    private static long _hangNavSinceMs;
    private static long _hangNavSentMs;
    private static int _hangNavStuckX = int.MinValue;
    private static int _hangNavStuckY = int.MinValue;
    private static long _hangNavStuckAtMs;

    /// <summary>中控「挂机与传送」。成功以「已启动」开头。非队长立刻结束。</summary>
    public static string TryStartHangNavFromControl(
        int navId, bool transmit, int wayId, int floor, int x, int y, string name)
    {
        if (!EnablePrivateHangNav)
        {
            SetControlResult(false, "未开放");
            return "未开放";
        }

        if (_hangNavActive)
        {
            return "挂机与传送已在运行";
        }

        if (!IsLocalCaptain())
        {
            SetControlResult(true, "队员跟随");
            return "已启动 队员跟随";
        }

        if (_floraHealActive || _dojoRunActive || _dojoHellActive || _fullScriptActive
            || _brawlSignActive || _moneyFarmActive || _crystalChallengeActive
            || _saveGoldActive || _coinExActive || _brownActive || _escortActive || _relicActive || _chongyangActive
            || _petSplitActive || _sellStoneActive || _baptismReadyActive)
        {
            SetControlResult(false, "请先停其它脚本");
            return "请先停其它脚本";
        }

        if (IsInBattleNow())
        {
            SetControlResult(false, "战斗中不能开始");
            return "战斗中不能开始";
        }

        if (navId <= 0 || floor <= 0)
        {
            SetControlResult(false, "没有这个点位");
            return "没有这个点位";
        }

        if (!transmit && wayId <= 0)
        {
            SetControlResult(false, "这个点没有前往");
            return "这个点没有前往";
        }

        _hangNavActive = true;
        _hangNavTransmit = transmit;
        _hangNavId = navId;
        _hangNavWayId = wayId;
        _hangNavFloor = floor;
        _hangNavX = x;
        _hangNavY = y;
        _hangNavName = string.IsNullOrEmpty(name) ? ("Id" + navId) : name;
        _hangNavTries = 0;
        _hangNavStuckX = int.MinValue;
        _hangNavStuckY = int.MinValue;
        _hangNavPhase = HangNavPhaseSend;
        _hangNavSinceMs = NowMs();
        TrySendLocalAutoBattle("停止挂机");

        if (HangNavArrived())
        {
            StopHangNav("已在" + _hangNavName, true);
            return "已启动";
        }

        _hangNavNote = (transmit ? "传送" : "前往") + _hangNavName;
        SetControlResult(false, "进行中 挂机与传送");
        Tip("挂机与传送：" + _hangNavNote);
        WriteLog("hang-nav start id=" + navId + " transmit=" + transmit
            + " way=" + wayId + " floor=" + floor + " " + x + "," + y + " " + _hangNavName);
        RefreshScriptRunStatus();
        return "已启动";
    }

    private static void StopHangNav(string reason, bool success)
    {
        try
        {
            StopTaskNavigation();
        }
        catch
        {
            // ignore
        }

        _hangNavActive = false;
        _hangNavPhase = 0;
        _hangNavNote = reason ?? "";
        SetControlResult(success, "挂机与传送 " + _hangNavNote);
        Tip((success ? "挂机与传送成功：" : "挂机与传送失败：") + _hangNavNote);
        WriteLog("hang-nav stop ok=" + success + " " + _hangNavNote);
        RefreshScriptRunStatus();
    }

    private static void TickHangNav()
    {
        if (!_hangNavActive)
        {
            return;
        }

        if (IsInBattleNow())
        {
            _hangNavNote = "战斗中，等出战";
            RefreshScriptRunStatus();
            return;
        }

        if (HangNavArrived())
        {
            StopHangNav((_hangNavTransmit ? "已传送到" : "已前往") + _hangNavName, true);
            return;
        }

        var now = NowMs();
        if (_hangNavPhase == HangNavPhaseSend)
        {
            HangNavSend(now);
        }
        else
        {
            HangNavWait(now);
        }

        RefreshScriptRunStatus();
    }

    private static void HangNavSend(long now)
    {
        _hangNavTries++;
        if (_hangNavTries > HangNavMaxTries)
        {
            StopHangNav("没到" + _hangNavName, false);
            return;
        }

        var ok = _hangNavTransmit
            ? TrySendHangupTeleport(_hangNavId)
            : TrySendHangupGo(_hangNavWayId);
        if (!ok)
        {
            StopHangNav((_hangNavTransmit ? "传送" : "前往") + "发包失败", false);
            return;
        }

        _hangNavPhase = HangNavPhaseWait;
        _hangNavSentMs = now;
        _hangNavStuckAtMs = now;
        _hangNavStuckX = int.MinValue;
        _hangNavStuckY = int.MinValue;
        _hangNavNote = (_hangNavTransmit ? "传送" : "前往") + _hangNavName
            + " " + _hangNavTries + "/" + HangNavMaxTries;
        if (_hangNavTries == 1)
        {
            Tip("挂机与传送：" + (_hangNavTransmit ? "传送" : "前往") + _hangNavName);
        }
    }

    private static void HangNavWait(long now)
    {
        int x;
        int y;
        TryGetPlayerXY(out x, out y);
        if (x != _hangNavStuckX || y != _hangNavStuckY)
        {
            _hangNavStuckX = x;
            _hangNavStuckY = y;
            _hangNavStuckAtMs = now;
        }

        var teleportLate = _hangNavTransmit && now - _hangNavSentMs >= HangNavTeleportWaitMs;
        var goLate = !_hangNavTransmit && now - _hangNavSinceMs >= HangNavGoWaitMs;
        var goStuck = !_hangNavTransmit
            && now - _hangNavStuckAtMs >= HangNavStuckMs
            && _hangNavTries < HangNavMaxTries;
        if (!teleportLate && !goLate && !goStuck)
        {
            int floor;
            string floorName;
            int mapRes;
            TryGetCurrentMapInfo(out floor, out floorName, out mapRes);
            _hangNavNote = (_hangNavTransmit ? "等传送 " : "前往中 ")
                + _hangNavName + " 现" + floor + " " + x + "," + y;
            return;
        }

        if (goLate || (_hangNavTransmit && _hangNavTries >= HangNavMaxTries))
        {
            StopHangNav("没到" + _hangNavName, false);
            return;
        }

        _hangNavPhase = HangNavPhaseSend;
        _hangNavNote = "重试" + (_hangNavTransmit ? "传送" : "前往") + _hangNavName;
    }

    private static bool HangNavArrived()
    {
        int floor;
        string floorName;
        int mapRes;
        TryGetCurrentMapInfo(out floor, out floorName, out mapRes);
        if (floor != _hangNavFloor)
        {
            return false;
        }

        int x;
        int y;
        TryGetPlayerXY(out x, out y);
        return Math.Abs(x - _hangNavX) + Math.Abs(y - _hangNavY) <= HangNavArriveDist;
    }
}
