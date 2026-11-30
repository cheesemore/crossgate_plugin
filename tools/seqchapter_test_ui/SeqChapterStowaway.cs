using System;
using System.Collections;

/// <summary>
/// 偷渡车头。准备：32081 上解散、走到 (20,14)、开组，先不对话。
/// 每一轮进人前才跟 (22,14) 港湾官员对话，不点确定。运送只点这个已开的窗口。
/// 第 5 人送回 32081 并开组后不再对话，下一轮开始时再开一次。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int StowMapHome = 32081;
    private const int StowMapAway = 32085;
    private const int StowStandX = 20;
    private const int StowStandY = 14;
    private const int StowHomeNpcX = 22;
    private const int StowHomeNpcY = 14;
    private const int StowAwayNpcX = 11;
    private const int StowAwayNpcY = 19;
    private const string StowHomeNpcName = "港湾官员";
    private const string StowAwayNpcName = "港湾管理官";

    private const int StowStepDisband = 1;
    private const int StowStepWalk = 2;
    private const int StowStepTeam = 3;
    private const int StowStepTalk = 4;
    private const int StowStepDialog = 5;
    private const int StowStepClick = 6;
    private const int StowStepMap = 7;

    private const long StowStepMs = 12000;
    private const long StowWalkMs = 40000;
    private const long StowMapMs = 30000;

    private static bool _stowDrvActive;
    private static string _stowDrvNote = "";
    private static int[] _stowDrvKind;
    private static int[] _stowDrvFloor;
    private static int[] _stowDrvX;
    private static int[] _stowDrvY;
    private static int _stowDrvCount;
    private static int _stowDrvIndex;
    private static long _stowDrvUntilMs;
    private static int _stowDrvTries;
    private static bool _stowDrvLooked;

    public static string TryStartStowDriverFromControl(string mode)
    {
        mode = (mode ?? "").Trim();
        if (!EnablePrivateStowaway)
        {
            SetControlResult(false, "未开放");
            return "未开放";
        }

        if (_stow2Active)
        {
            SetControlResult(false, "偷渡2还在跑");
            return "偷渡2还在跑";
        }

        if (mode == "stop")
        {
            if (_stowDrvActive)
            {
                FinishStowDriver(false, "已停止");
            }

            return "已停止";
        }

        if (_stowDrvActive)
        {
            FinishStowDriver(false, "已停止");
        }

        if (mode == "prep")
        {
            BeginStowDriver(PrepSteps(), "准备");
            return "已启动";
        }

        if (mode == "arm")
        {
            BeginStowDriver(ArmSteps(), "开对话");
            return "已启动";
        }

        if (mode == "cycle")
        {
            BeginStowDriver(CycleSteps(), "一轮");
            return "已启动";
        }

        SetControlResult(false, "车头模式不对");
        return "车头模式不对";
    }

    private static void BeginStowDriver(int[][] steps, string note)
    {
        _stowDrvKind = new int[steps.Length];
        _stowDrvFloor = new int[steps.Length];
        _stowDrvX = new int[steps.Length];
        _stowDrvY = new int[steps.Length];
        for (var i = 0; i < steps.Length; i++)
        {
            _stowDrvKind[i] = steps[i][0];
            _stowDrvFloor[i] = steps[i][1];
            _stowDrvX[i] = steps[i][2];
            _stowDrvY[i] = steps[i][3];
        }

        _stowDrvCount = steps.Length;
        _stowDrvIndex = 0;
        _stowDrvTries = 0;
        _stowDrvLooked = false;
        _stowDrvUntilMs = 0;
        _stowDrvActive = true;
        _stowDrvNote = note;
        SetControlResult(false, "进行中 车头" + note);
        Tip("偷渡车头：" + note);
        WriteLog("stow-driver start " + note);
        RefreshScriptRunStatus();
    }

    private static int[][] PrepSteps()
    {
        return new[]
        {
            new[] { StowStepDisband, 0, 0, 0 },
            new[] { StowStepWalk, StowMapHome, StowStandX, StowStandY },
            new[] { StowStepTeam, 0, 0, 0 },
        };
    }

    private static int[][] ArmSteps()
    {
        return new[]
        {
            new[] { StowStepTalk, 0, StowHomeNpcX, StowHomeNpcY },
            new[] { StowStepDialog, 0, 0, 0 },
        };
    }

    private static int[][] CycleSteps()
    {
        return new[]
        {
            new[] { StowStepClick, 0, 0, 0 },
            new[] { StowStepMap, StowMapAway, 0, 0 },
            new[] { StowStepDisband, 0, 0, 0 },
            new[] { StowStepTalk, 0, StowAwayNpcX, StowAwayNpcY },
            new[] { StowStepClick, 0, 0, 0 },
            new[] { StowStepMap, StowMapHome, 0, 0 },
            new[] { StowStepWalk, StowMapHome, StowStandX, StowStandY },
            new[] { StowStepTeam, 0, 0, 0 },
        };
    }

    private static void TickStowDriver()
    {
        if (!_stowDrvActive)
        {
            return;
        }

        try
        {
            var now = NowMs();
            if (IsInBattleNow())
            {
                if (_stowDrvIndex < _stowDrvCount)
                {
                    _stowDrvUntilMs = now + StowStepLimit(_stowDrvKind[_stowDrvIndex]);
                }

                SetStowDriverNote("战斗中暂停");
                return;
            }

            if (_stowDrvIndex >= _stowDrvCount)
            {
                FinishStowDriver(true, "已准备");
                Tip("偷渡车头：已准备");
                return;
            }

            if (_stowDrvUntilMs == 0)
            {
                _stowDrvUntilMs = now + StowStepLimit(_stowDrvKind[_stowDrvIndex]);
            }

            if (AdvanceStowDriverStep(now))
            {
                _stowDrvIndex++;
                _stowDrvUntilMs = 0;
                _stowDrvTries = 0;
                _stowDrvLooked = false;
                return;
            }

            if (now >= _stowDrvUntilMs)
            {
                FinishStowDriver(false, "车头超时 " + StowStepName(_stowDrvKind[_stowDrvIndex]));
                Tip("偷渡车头：" + _stowDrvNote);
            }
        }
        catch (Exception ex)
        {
            WriteLog("stow-driver EX " + RootMessage(ex));
            FinishStowDriver(false, "车头异常");
        }
    }

    private static bool AdvanceStowDriverStep(long now)
    {
        var kind = _stowDrvKind[_stowDrvIndex];
        int floor;
        int x;
        int y;
        StowReadPlace(out floor, out x, out y);
        var team = StowTeamNum();
        switch (kind)
        {
            case StowStepDisband:
                if (team <= 0)
                {
                    return true;
                }

                if (_stowDrvTries == 0)
                {
                    TrySendTeamOperation("解散队伍", GetMainPlayerUidSafe());
                    _stowDrvTries = 1;
                    SetStowDriverNote("解散队伍");
                }

                return team <= 0;
            case StowStepWalk:
                if (floor == _stowDrvFloor[_stowDrvIndex] && x == _stowDrvX[_stowDrvIndex] && y == _stowDrvY[_stowDrvIndex])
                {
                    return true;
                }

                if (!IsWalkSystemPathBusy()
                    && _stowDrvTries < 6
                    && now >= _stowDrvUntilMs - StowWalkMs + _stowDrvTries * 8000L)
                {
                    string how;
                    TryNavGoMove(_stowDrvFloor[_stowDrvIndex], _stowDrvX[_stowDrvIndex], _stowDrvY[_stowDrvIndex], out how);
                    _stowDrvTries++;
                    SetStowDriverNote("走向 " + _stowDrvX[_stowDrvIndex] + "," + _stowDrvY[_stowDrvIndex]);
                    WriteLog("stow-driver nav " + how);
                }

                return false;
            case StowStepTeam:
                if (team >= 1)
                {
                    return true;
                }

                if (_stowDrvTries == 0)
                {
                    TrySendTeamOperation("创建队伍", "");
                    _stowDrvTries = 1;
                    SetStowDriverNote("创建队伍");
                }

                return false;
            case StowStepTalk:
                if (_stowDrvTries > 0 && StowDialogOpen())
                {
                    return true;
                }

                if (_stowDrvTries < 3 && (_stowDrvTries == 0 || now >= _stowDrvUntilMs - StowStepMs + _stowDrvTries * 3000))
                {
                    var obj = StowFindNpc(_stowDrvX[_stowDrvIndex], _stowDrvY[_stowDrvIndex]);
                    if (obj >= 0 && FullScriptSendLookNpc(obj))
                    {
                        _stowDrvTries++;
                        SetStowDriverNote("对话 " + _stowDrvX[_stowDrvIndex] + "," + _stowDrvY[_stowDrvIndex]);
                        WriteLog("stow-driver look " + _stowDrvX[_stowDrvIndex] + "," + _stowDrvY[_stowDrvIndex] + " obj=" + obj);
                    }
                }

                return false;
            case StowStepDialog:
                if (StowDialogOpen())
                {
                    SetStowDriverNote("对话已开，不点确定");
                    return true;
                }

                return false;
            case StowStepClick:
                if (TryClickWindowsMessageOkOnly() || TryConfirmMessageBoxPanel())
                {
                    SetStowDriverNote("已点确定");
                    WriteLog("stow-driver confirm");
                    return true;
                }

                return false;
            case StowStepMap:
                SetStowDriverNote("等地图 " + _stowDrvFloor[_stowDrvIndex] + " 现" + floor);
                return floor == _stowDrvFloor[_stowDrvIndex];
            default:
                return true;
        }
    }

    private static long StowStepLimit(int kind)
    {
        if (kind == StowStepWalk)
        {
            return StowWalkMs;
        }

        if (kind == StowStepMap)
        {
            return StowMapMs;
        }

        return StowStepMs;
    }

    private static string StowStepName(int kind)
    {
        switch (kind)
        {
            case StowStepDisband: return "解散";
            case StowStepWalk: return "走路";
            case StowStepTeam: return "开组";
            case StowStepTalk: return "对话";
            case StowStepDialog: return "等对话";
            case StowStepClick: return "确定";
            case StowStepMap: return "等传送";
            default: return "步骤";
        }
    }

    private static bool StowDialogOpen()
    {
        return IsUiPanelLikelyOpen("UI_WindowsMessage") || IsUiPanelLikelyOpen("MessageBoxPanel");
    }

    private static int StowFindNpc(int nx, int ny)
    {
        try
        {
            var holder = FindType("EntityDataHolder");
            object dictObj = holder?.GetProperty(
                "characterDatas",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                ?.GetValue(null, null);
            if (dictObj == null)
            {
                dictObj = GetStaticMember("EntityDataHolder", "characterDatas");
            }

            var dict = dictObj as IDictionary;
            if (dict == null)
            {
                return -1;
            }

            foreach (DictionaryEntry e in dict)
            {
                var cd = e.Value;
                if (cd == null || !IsMapTalkNpc(cd))
                {
                    continue;
                }

                var name = Convert.ToString(GetMember(cd, "name") ?? GetProp(cd, "name") ?? "") ?? "";
                var want = nx == StowHomeNpcX && ny == StowHomeNpcY ? StowHomeNpcName : StowAwayNpcName;
                if (name.IndexOf(want, StringComparison.Ordinal) < 0)
                {
                    continue;
                }

                var x = Convert.ToInt32(GetMember(cd, "x") ?? GetProp(cd, "x") ?? 0);
                var y = Convert.ToInt32(GetMember(cd, "y") ?? GetProp(cd, "y") ?? 0);
                if (x == nx && y == ny)
                {
                    return Convert.ToInt32(GetMember(cd, "objindex") ?? GetProp(cd, "objindex") ?? -1);
                }
            }
        }
        catch (Exception ex)
        {
            WriteLog("stow-driver npc EX " + RootMessage(ex));
        }

        return -1;
    }

    private static void StowReadPlace(out int floor, out int x, out int y)
    {
        floor = 0;
        x = 0;
        y = 0;
        try
        {
            string floorName;
            int mapResId;
            TryGetCurrentMapInfo(out floor, out floorName, out mapResId);
            var loc = GetStaticMember("PlayerDataHolder", "location");
            x = Convert.ToInt32(GetMember(loc, "x") ?? GetMember(loc, "X") ?? 0);
            y = Convert.ToInt32(GetMember(loc, "y") ?? GetMember(loc, "Y") ?? 0);
        }
        catch
        {
            // 读不到就当还没到
        }
    }

    private static int StowTeamNum()
    {
        try
        {
            var tm = GetManagerInstance("TeamManager");
            var get = tm?.GetType().GetMethod("GetTeamNum");
            return Convert.ToInt32(get?.Invoke(tm, null) ?? 0);
        }
        catch
        {
            return 0;
        }
    }

    private static void SetStowDriverNote(string note)
    {
        note = note ?? "";
        if (note == _stowDrvNote)
        {
            return;
        }

        _stowDrvNote = note;
        if (_stowDrvActive)
        {
            SetControlResult(false, "进行中 " + note);
        }

        RefreshScriptRunStatus();
    }

    private static void FinishStowDriver(bool ok, string note)
    {
        _stowDrvActive = false;
        _stowDrvNote = note ?? "";
        SetControlResult(ok, note);
        WriteLog("stow-driver stop ok=" + ok + " " + note);
        RefreshScriptRunStatus();
    }
}
