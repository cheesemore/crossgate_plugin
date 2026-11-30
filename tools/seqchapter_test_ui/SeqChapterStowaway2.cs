using System;
using System.Reflection;

/// <summary>
/// 偷渡2车头。回城点1上解散、开组、用冥界之雨，不点确定。
/// 人进齐后才点确定，到 60273 等 1 秒，解散，再回回城点1。回来后不再用雨。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int Stow2HomeFloor = 1000;
    private const int Stow2HomeX = 141;
    private const int Stow2HomeY = 148;
    private const int Stow2AwayFloor = 60273;
    private const string Stow2RainName = "冥界之雨";

    private const int Stow2StepHome = 1;
    private const int Stow2StepDisband = 2;
    private const int Stow2StepTeam = 3;
    private const int Stow2StepRain = 4;
    private const int Stow2StepDialog = 5;
    private const int Stow2StepClick = 6;
    private const int Stow2StepMap = 7;
    private const int Stow2StepPause = 8;

    private const long Stow2StepMs = 12000;
    private const long Stow2HomeMs = 25000;
    private const long Stow2MapMs = 30000;
    private const long Stow2PauseMs = 1000;

    private static bool _stow2Active;
    private static string _stow2Note = "";
    private static string _stow2Fail = "";
    private static int[] _stow2Kind;
    private static int _stow2Count;
    private static int _stow2Index;
    private static long _stow2UntilMs;
    private static long _stow2StepAtMs;
    private static int _stow2Tries;

    /// <summary>中控偷渡2车头。mode 为 arm、cycle、stop。成功以「已启动」开头。</summary>
    public static string TryStartStow2DriverFromControl(string mode)
    {
        mode = (mode ?? "").Trim();
        if (!EnablePrivateStowaway)
        {
            SetControlResult(false, "未开放");
            return "未开放";
        }

        if (mode == "stop")
        {
            if (_stow2Active)
            {
                FinishStow2(false, "已停止");
            }

            return "已停止";
        }

        if (_stowDrvActive)
        {
            SetControlResult(false, "偷渡还在跑");
            return "偷渡还在跑";
        }

        if (_stow2Active)
        {
            FinishStow2(false, "已停止");
        }

        if (IsInBattleNow())
        {
            SetControlResult(false, "战斗中");
            return "战斗中";
        }

        if (mode == "arm")
        {
            BeginStow2(Arm2Steps(), "开雨");
            return "已启动";
        }

        if (mode == "cycle")
        {
            BeginStow2(Cycle2Steps(), "一轮");
            return "已启动";
        }

        SetControlResult(false, "车头模式不对");
        return "车头模式不对";
    }

    /// <summary>发回城记录点。index 从 1 起，1 是法兰 (141,148)。返回「已发送」。</summary>
    public static string TrySendRecordPointFromControl(int index)
    {
        if (!EnablePrivateStowaway)
        {
            SetControlResult(false, "未开放");
            return "未开放";
        }

        if (index < 1 || index > 6)
        {
            return "回城点不对";
        }

        if (!SendRecordPointMenu(index))
        {
            return "回城没发出";
        }

        WriteLog("stow2 record-point " + index);
        return "已发送";
    }

    private static int[] Arm2Steps()
    {
        return new[]
        {
            Stow2StepHome,
            Stow2StepDisband,
            Stow2StepTeam,
            Stow2StepRain,
            Stow2StepDialog,
        };
    }

    private static int[] Cycle2Steps()
    {
        return new[]
        {
            Stow2StepClick,
            Stow2StepMap,
            Stow2StepPause,
            Stow2StepDisband,
            Stow2StepHome,
        };
    }

    private static void BeginStow2(int[] steps, string note)
    {
        _stow2Kind = steps;
        _stow2Count = steps.Length;
        _stow2Index = 0;
        _stow2Tries = 0;
        _stow2UntilMs = 0;
        _stow2StepAtMs = 0;
        _stow2Fail = "";
        _stow2Active = true;
        _stow2Note = note;
        SetControlResult(false, "进行中 车头" + note);
        Tip("偷渡2车头：" + note);
        WriteLog("stow2-driver start " + note);
        RefreshScriptRunStatus();
    }

    private static void TickStow2Driver()
    {
        if (!_stow2Active)
        {
            return;
        }

        try
        {
            var now = NowMs();
            if (!string.IsNullOrEmpty(_stow2Fail))
            {
                FinishStow2(false, _stow2Fail);
                Tip("偷渡2车头：" + _stow2Note);
                return;
            }

            if (IsInBattleNow())
            {
                if (_stow2Index < _stow2Count)
                {
                    _stow2UntilMs = now + Stow2StepLimit(_stow2Kind[_stow2Index]);
                    _stow2StepAtMs = now;
                }

                SetStow2Note("战斗中暂停");
                return;
            }

            if (_stow2Index >= _stow2Count)
            {
                FinishStow2(true, "已准备");
                Tip("偷渡2车头：已准备");
                return;
            }

            if (_stow2UntilMs == 0)
            {
                _stow2StepAtMs = now;
                _stow2UntilMs = now + Stow2StepLimit(_stow2Kind[_stow2Index]);
            }

            if (AdvanceStow2Step(now))
            {
                _stow2Index++;
                _stow2UntilMs = 0;
                _stow2StepAtMs = 0;
                _stow2Tries = 0;
                return;
            }

            if (now >= _stow2UntilMs)
            {
                FinishStow2(false, "车头超时 " + Stow2StepName(_stow2Kind[_stow2Index]));
                Tip("偷渡2车头：" + _stow2Note);
            }
        }
        catch (Exception ex)
        {
            WriteLog("stow2-driver EX " + RootMessage(ex));
            FinishStow2(false, "车头异常");
        }
    }

    private static bool AdvanceStow2Step(long now)
    {
        var kind = _stow2Kind[_stow2Index];
        int floor;
        int x;
        int y;
        StowReadPlace(out floor, out x, out y);
        var team = StowTeamNum();
        switch (kind)
        {
            case Stow2StepHome:
                if (Stow2AtHome(floor, x, y))
                {
                    return true;
                }

                if (_stow2Tries < 3 && now >= _stow2StepAtMs + _stow2Tries * 8000L)
                {
                    SendRecordPointMenu(1);
                    _stow2Tries++;
                    SetStow2Note("回城点1 " + _stow2Tries + "/3 现" + floor + " " + x + "," + y);
                    WriteLog("stow2-driver record-point 1 try=" + _stow2Tries);
                }

                return false;
            case Stow2StepDisband:
                if (team <= 0)
                {
                    return true;
                }

                if (_stow2Tries == 0)
                {
                    TrySendTeamOperation("解散队伍", GetMainPlayerUidSafe());
                    _stow2Tries = 1;
                    SetStow2Note("解散队伍");
                }

                return team <= 0;
            case Stow2StepTeam:
                if (team >= 1)
                {
                    return true;
                }

                if (_stow2Tries == 0)
                {
                    TrySendTeamOperation("创建队伍", "");
                    _stow2Tries = 1;
                    SetStow2Note("创建队伍");
                }

                return false;
            case Stow2StepRain:
                return Stow2UseRain(now);
            case Stow2StepDialog:
                if (StowDialogOpen())
                {
                    SetStow2Note("雨已开，不点确定");
                    return true;
                }

                return false;
            case Stow2StepClick:
                if (TryClickWindowsMessageOkOnly() || TryConfirmMessageBoxPanel())
                {
                    SetStow2Note("已点确定");
                    WriteLog("stow2-driver confirm");
                    return true;
                }

                return false;
            case Stow2StepMap:
                SetStow2Note("等地图 " + Stow2AwayFloor + " 现" + floor);
                return floor == Stow2AwayFloor;
            case Stow2StepPause:
                SetStow2Note("传送后等1秒");
                return now >= _stow2StepAtMs + Stow2PauseMs;
            default:
                return true;
        }
    }

    private static bool Stow2UseRain(long now)
    {
        var uid = GetMainPlayerUidSafe();
        if (_stow2Tries == 0 && CountBagItemByKeyword(uid, Stow2RainName) <= 0)
        {
            _stow2Fail = "没有冥界之雨";
            return false;
        }

        if (_stow2Tries > 0 && now < _stow2StepAtMs + _stow2Tries * 2000L)
        {
            return false;
        }

        if (!TryUseBagItemByKeyword(uid, Stow2RainName))
        {
            _stow2Tries++;
            SetStow2Note("用冥界之雨 " + _stow2Tries + "/3");
            if (_stow2Tries >= 3)
            {
                _stow2Fail = "使用冥界之雨失败";
            }

            return false;
        }

        SetStow2Note("已用冥界之雨");
        WriteLog("stow2-driver rain");
        return true;
    }

    private static bool Stow2AtHome(int floor, int x, int y)
    {
        return floor == Stow2HomeFloor
               && Math.Abs(x - Stow2HomeX) + Math.Abs(y - Stow2HomeY) <= 1;
    }

    private static bool SendRecordPointMenu(int index)
    {
        var role = GetManagerInstance("RoleManager");
        if (role == null)
        {
            return false;
        }

        try
        {
            var data = index.ToString();
            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var send = role.GetType().GetMethod(
                "SendMenu", flags, null, new[] { typeof(int), typeof(string) }, null);
            if (send != null)
            {
                send.Invoke(role, new object[] { 3, data });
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

            send.Invoke(role, new object[] { 3, data, "", "" });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("stow2 SendMenu EX " + RootMessage(ex));
            return false;
        }
    }

    private static long Stow2StepLimit(int kind)
    {
        if (kind == Stow2StepHome)
        {
            return Stow2HomeMs;
        }

        if (kind == Stow2StepMap)
        {
            return Stow2MapMs;
        }

        if (kind == Stow2StepPause)
        {
            return 3000;
        }

        return Stow2StepMs;
    }

    private static string Stow2StepName(int kind)
    {
        switch (kind)
        {
            case Stow2StepHome: return "回城点1";
            case Stow2StepDisband: return "解散";
            case Stow2StepTeam: return "开组";
            case Stow2StepRain: return "冥界之雨";
            case Stow2StepDialog: return "等对话";
            case Stow2StepClick: return "确定";
            case Stow2StepMap: return "等传送";
            case Stow2StepPause: return "等1秒";
            default: return "步骤";
        }
    }

    private static void SetStow2Note(string note)
    {
        note = note ?? "";
        if (note == _stow2Note)
        {
            return;
        }

        _stow2Note = note;
        if (_stow2Active)
        {
            SetControlResult(false, "进行中 " + note);
        }

        RefreshScriptRunStatus();
    }

    private static void FinishStow2(bool ok, string note)
    {
        _stow2Active = false;
        _stow2Fail = "";
        _stow2Note = note ?? "";
        SetControlResult(ok, note);
        WriteLog("stow2-driver stop ok=" + ok + " " + note);
        RefreshScriptRunStatus();
    }
}
