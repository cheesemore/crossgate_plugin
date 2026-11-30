using System;
using System.Reflection;

/// <summary>
/// 游戏导航页和中控「一键导航」。
/// 直接让 WalkSystem.MoveTo 建寻路请求。GeneralPointMoveTo 只是先回调，跨图算不通时什么都不做。
/// 请求还在就不打断。请求没了就再发一次，不挪格、不当卡楼梯。
/// 队伍里的队员不能自己寻路，跟随队长。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int NavGoMaxRetry = 8;
    private const int NavGoArriveDist = 2;
    private const long NavGoRetryMs = 8000;

    private static bool _navGoActive;
    private static bool _navGoFromControl;
    private static int _navGoFloor;
    private static int _navGoX;
    private static int _navGoY;
    private static string _navGoName = "";
    private static string _navGoNote = "";
    private static int _navGoFails;
    private static int _navGoLastX = int.MinValue;
    private static int _navGoLastY = int.MinValue;
    private static int _navGoSeenFloor = int.MinValue;
    private static long _navGoMoveMs;
    private static bool _navGoWasBattle;

    /// <summary>中控下发导航。开始以「已启动」开头，已经在目标上以「已到达」开头。</summary>
    public static string TryStartNavGoFromControl(int floor, int x, int y, string name)
    {
        return BeginNavGo(floor, x, y, name, true);
    }

    private static string BeginNavGo(int floor, int x, int y, string name, bool fromControl)
    {
        name = (name ?? "").Trim();
        if (floor <= 0)
        {
            return FailNavGoStart(fromControl, "地图号无效");
        }

        if (IsInBattleNow())
        {
            return FailNavGoStart(fromControl, "战斗中");
        }

        if (!NavGoSelfCanMove())
        {
            if (fromControl)
            {
                SetControlResult(true, "队员跟随");
            }

            SetNavStatus("队员跟随");
            Tip("导航：队员跟随队长");
            WriteLog("nav-go follow captain floor=" + floor + " xy=" + x + "," + y);
            return "已启动 队员跟随";
        }

        var label = NavGoLabel(name, floor, x, y);
        if (NavGoArrived(floor, x, y, name == "偷渡" ? 0 : NavGoArriveDist))
        {
            StopNavGo(true, "已到达 " + label, fromControl);
            return "已到达 " + label;
        }

        string how;
        if (!TryNavGoMove(floor, x, y, out how))
        {
            WriteLog("nav-go fail floor=" + floor + " xy=" + x + "," + y + " " + how);
            return FailNavGoStart(fromControl, "导航失败 " + how);
        }

        _navGoActive = true;
        _navGoFromControl = fromControl;
        _navGoFloor = floor;
        _navGoX = x;
        _navGoY = y;
        _navGoName = name ?? "";
        _navGoFails = 0;
        _navGoLastX = int.MinValue;
        _navGoLastY = int.MinValue;
        _navGoSeenFloor = int.MinValue;
        _navGoMoveMs = NowMs();
        _navGoWasBattle = false;
        _navGoNote = "导航中 " + label;
        PublishNavGoNote(false);
        Tip("导航 → " + label);
        WriteLog("nav-go start " + label + " how=" + how + " control=" + fromControl);
        return "已启动";
    }

    private static string FailNavGoStart(bool fromControl, string msg)
    {
        if (fromControl)
        {
            SetControlResult(false, msg);
        }

        SetNavStatus(msg);
        return msg;
    }

    private static void TickNavGo()
    {
        if (!_navGoActive)
        {
            return;
        }

        var now = NowMs();
        if (IsInBattleNow())
        {
            _navGoWasBattle = true;
            _navGoMoveMs = now;
            _navGoNote = "战斗中，等出战";
            PublishNavGoNote(false);
            return;
        }

        if (_navGoWasBattle)
        {
            _navGoWasBattle = false;
            _navGoMoveMs = now;
            string how;
            TryNavGoMove(_navGoFloor, _navGoX, _navGoY, out how);
            _navGoNote = "出战后继续 " + NavGoLabel(_navGoName, _navGoFloor, _navGoX, _navGoY);
            PublishNavGoNote(false);
            WriteLog("nav-go resume after battle " + how);
        }

        if (!NavGoSelfCanMove())
        {
            StopNavGo(true, "队员跟随", _navGoFromControl);
            return;
        }

        if (NavGoArrived(_navGoFloor, _navGoX, _navGoY, _navGoName == "偷渡" ? 0 : NavGoArriveDist))
        {
            StopNavGo(true, "已到达 " + NavGoLabel(_navGoName, _navGoFloor, _navGoX, _navGoY), _navGoFromControl);
            return;
        }

        int px;
        int py;
        TryGetPlayerXY(out px, out py);
        int floor;
        string floorName;
        int mapRes;
        TryGetCurrentMapInfo(out floor, out floorName, out mapRes);
        if (floor != _navGoSeenFloor)
        {
            _navGoSeenFloor = floor;
            _navGoMoveMs = now;
        }

        if (px != _navGoLastX || py != _navGoLastY)
        {
            _navGoLastX = px;
            _navGoLastY = py;
            _navGoMoveMs = now;
        }

        if (IsWalkSystemPathBusy())
        {
            _navGoMoveMs = now;
            var busy = "导航中 " + NavGoLabel(_navGoName, _navGoFloor, _navGoX, _navGoY);
            if (busy != _navGoNote)
            {
                _navGoNote = busy;
                PublishNavGoNote(false);
            }

            return;
        }

        if (now - _navGoMoveMs < NavGoRetryMs)
        {
            return;
        }

        _navGoFails++;
        if (_navGoFails >= NavGoMaxRetry)
        {
            StopNavGo(false, "导航没有走起来", _navGoFromControl);
            return;
        }

        _navGoMoveMs = now;
        string again;
        TryNavGoMove(_navGoFloor, _navGoX, _navGoY, out again);
        _navGoNote = "再发导航 " + _navGoFails + "/" + NavGoMaxRetry
            + " 现" + floor + " " + px + "," + py;
        PublishNavGoNote(false);
        WriteLog("nav-go retry " + _navGoFails + " " + again
            + " floor=" + floor + " xy=" + px + "," + py);
    }

    /// <summary>
    /// 同一张图用当前地图寻路。跨图用 GeneralPointMoveTo。
    /// 跨图不要先发 WalkSystem.MoveTo(MapPoint)：迷宫图算不出路时它会返回请求号然后立刻失败。
    /// </summary>
    private static bool TryNavGoMove(int floor, int x, int y, out string how)
    {
        how = "";
        int curFloor;
        string floorName;
        int mapRes;
        TryGetCurrentMapInfo(out curFloor, out floorName, out mapRes);
        if (curFloor == floor)
        {
            var requestId = InvokeNavWalkMoveToXY(x, y);
            how = "同图MoveTo " + requestId;
            return requestId > 0;
        }

        object mapPoint;
        if (!TryMakeNavMapPoint(floor, x, y, out mapPoint))
        {
            how = "MapPoint创建失败";
            return false;
        }

        var gotMap = Convert.ToInt32(GetMember(mapPoint, "mapIndex") ?? -1);
        var gotX = Convert.ToInt32(GetMember(mapPoint, "x") ?? -1);
        var gotY = Convert.ToInt32(GetMember(mapPoint, "y") ?? -1);
        how = "跨图点 " + gotMap + "(" + gotX + "," + gotY + ")";
        try
        {
            var pm = GetManagerInstance("PlayerManager");
            var entity = GetProp(pm, "playerEntity") ?? GetMember(pm, "playerEntity");
            if (entity != null && InvokeNavWithMapPoint(entity, "GeneralPointMoveTo", mapPoint))
            {
                how += " GeneralPointMoveTo";
                return true;
            }
        }
        catch (Exception ex)
        {
            WriteLog("nav-go general EX: " + RootMessage(ex));
        }

        how += " 没发出";
        return false;
    }

    private static int InvokeNavWalkMoveToXY(int x, int y)
    {
        try
        {
            var walk = GetWalkSystem();
            if (walk == null)
            {
                return 0;
            }

            var v2Type = FindType("UnityEngine.Vector2Int");
            if (v2Type == null)
            {
                return 0;
            }

            object target;
            try
            {
                target = Activator.CreateInstance(v2Type, x, y);
            }
            catch
            {
                target = Activator.CreateInstance(v2Type);
                SetMember(target, "x", x);
                SetMember(target, "y", y);
            }

            foreach (var m in walk.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name != "MoveTo")
                {
                    continue;
                }

                var ps = m.GetParameters();
                if (ps.Length < 1 || ps[0].ParameterType.Name != "Vector2Int")
                {
                    continue;
                }

                var args = new object[ps.Length];
                args[0] = target;
                for (var i = 1; i < ps.Length; i++)
                {
                    if (ps[i].ParameterType == typeof(bool))
                    {
                        args[i] = false;
                    }
                    else if (ps[i].ParameterType.IsValueType && !ps[i].ParameterType.IsEnum)
                    {
                        args[i] = Activator.CreateInstance(ps[i].ParameterType);
                    }
                    else
                    {
                        args[i] = null;
                    }
                }

                return Convert.ToInt32(m.Invoke(walk, args) ?? 0);
            }
        }
        catch (Exception ex)
        {
            WriteLog("nav-go xy EX: " + RootMessage(ex));
        }

        return 0;
    }

    private static int InvokeNavWalkMoveTo(object mapPoint)
    {
        try
        {
            var walk = GetWalkSystem();
            if (walk == null || mapPoint == null)
            {
                return 0;
            }

            foreach (var m in walk.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name != "MoveTo")
                {
                    continue;
                }

                var ps = m.GetParameters();
                if (ps.Length < 1 || ps[0].ParameterType.Name != "MapPoint")
                {
                    continue;
                }

                var args = new object[ps.Length];
                args[0] = mapPoint;
                for (var i = 1; i < ps.Length; i++)
                {
                    if (ps[i].ParameterType == typeof(bool))
                    {
                        args[i] = false;
                    }
                    else if (ps[i].ParameterType.IsValueType && !ps[i].ParameterType.IsEnum)
                    {
                        args[i] = Activator.CreateInstance(ps[i].ParameterType);
                    }
                    else
                    {
                        args[i] = null;
                    }
                }

                var ret = m.Invoke(walk, args);
                return Convert.ToInt32(ret ?? 0);
            }
        }
        catch (Exception ex)
        {
            WriteLog("nav-go walk EX: " + RootMessage(ex));
        }

        return 0;
    }

    private static void StopNavGo(bool success, string msg, bool fromControl)
    {
        _navGoActive = false;
        _navGoNote = msg ?? "";
        SetNavStatus(_navGoNote);
        if (fromControl)
        {
            SetControlResult(success, _navGoNote);
        }

        Tip(_navGoNote);
        WriteLog("nav-go stop ok=" + success + " " + _navGoNote);
        RefreshScriptRunStatus();
    }

    private static void PublishNavGoNote(bool done)
    {
        SetNavStatus(_navGoNote);
        if (_navGoFromControl)
        {
            SetControlResult(done, done ? _navGoNote : ("进行中 " + _navGoNote));
        }

        RefreshScriptRunStatus();
    }

    private static bool NavGoArrived(int floor, int x, int y, int dist)
    {
        int curFloor;
        string floorName;
        int mapRes;
        TryGetCurrentMapInfo(out curFloor, out floorName, out mapRes);
        if (curFloor != floor)
        {
            return false;
        }

        int px;
        int py;
        if (!TryGetPlayerXY(out px, out py))
        {
            return false;
        }

        return Math.Abs(px - x) + Math.Abs(py - y) <= dist;
    }

    private static string NavGoLabel(string name, int floor, int x, int y)
    {
        var label = string.IsNullOrEmpty(name) ? "" : (name + " ");
        return label + floor + " (" + x + "," + y + ")";
    }

    /// <summary>队员在队伍里时官方不让自己寻路。队长和单人可以。</summary>
    private static bool NavGoSelfCanMove()
    {
        try
        {
            var pm = GetManagerInstance("PlayerManager");
            var entity = GetProp(pm, "playerEntity") ?? GetMember(pm, "playerEntity");
            if (entity == null)
            {
                return true;
            }

            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var party = entity.GetType().GetMethod("IsParty", flags, null, Type.EmptyTypes, null);
            var leader = entity.GetType().GetMethod("IsLeader", flags, null, Type.EmptyTypes, null);
            var inParty = party != null && Convert.ToBoolean(party.Invoke(entity, null));
            var isLeader = leader != null && Convert.ToBoolean(leader.Invoke(entity, null));
            return !inParty || isLeader;
        }
        catch (Exception ex)
        {
            WriteLog("nav-go can-move EX: " + RootMessage(ex));
            return true;
        }
    }
}
