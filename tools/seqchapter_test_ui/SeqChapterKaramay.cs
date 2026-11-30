using System;
using System.Collections;

/// <summary>
/// 中控私有「去克拉玛依」。必须在 32085，并且队伍满 5 人。
/// 32085(27,19) 对话 (28,19) 船务官，选第一项，1 秒后必须在 32084。
/// 32084(12,19) 对话 (11,19) 港湾管理官，确定后 1 秒必须在 32080。
/// 再走到 (16,31)，1 秒后必须在 32086，走到 (37,71)，1 秒后必须在 32087，再走到 (391,202)。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const string KaramayTitle = "去克拉玛依";
    private const int KaraMapStart = 32085;
    private const int KaraMapMid = 32084;
    private const int KaraMapLand = 32080;
    private const int KaraMapRoad = 32086;
    private const int KaraMapEnd = 32087;
    private const string KaraShipName = "船务官";
    private const string KaraNpcName = "港湾管理官";
    private const int KaraWhoShip = 1;
    private const int KaraWhoHarbor = 2;

    private const int KaraStepWalk = 1;
    private const int KaraStepTalk = 2;
    private const int KaraStepClick = 3;
    private const int KaraStepCheck = 4;
    private const int KaraStepOverlap = 5;
    private const int KaraStepFirst = 6;

    private const long KaraStepMs = 12000;
    private const long KaraCheckMs = 1000;
    private const long KaraWalkMs = 45000;
    private const long KaraFarMs = 180000;

    private static bool _karaActive;
    private static string _karaNote = "";
    private static string _karaFail = "";
    private static int[] _karaKind;
    private static int[] _karaFloor;
    private static int[] _karaX;
    private static int[] _karaY;
    private static int[] _karaNamed;
    private static int _karaCount;
    private static int _karaIndex;
    private static long _karaUntilMs;
    private static int _karaTries;

    public static string TryStartKaramayFromControl()
    {
        if (!EnablePrivateKaramay)
        {
            SetControlResult(false, "未开放");
            return "未开放";
        }

        if (_karaActive)
        {
            FinishKaramay(false, "已停止");
            Tip(KaramayTitle + "已停止");
            return "已停止";
        }

        if (BrownOtherScriptBusy())
        {
            SetControlResult(false, "有别的脚本在跑");
            return "有别的脚本在跑";
        }

        if (IsInBattleNow())
        {
            SetControlResult(false, "战斗中不能出发");
            Tip(KaramayTitle + "：战斗中不能出发");
            return "战斗中不能出发";
        }

        int floor;
        int x;
        int y;
        StowReadPlace(out floor, out x, out y);
        if (floor != KaraMapStart)
        {
            SetControlResult(false, "不在32085");
            Tip(KaramayTitle + "：不在32085");
            return "不在32085";
        }

        if (StowTeamNum() < 5)
        {
            SetControlResult(false, "队伍不满5人");
            Tip(KaramayTitle + "：队伍不满5人");
            return "队伍不满5人";
        }

        if (!NavGoSelfCanMove())
        {
            SetControlResult(false, "不是队长");
            Tip(KaramayTitle + "：不是队长");
            return "不是队长";
        }

        BeginKaramay();
        return "已启动";
    }

    private static void BeginKaramay()
    {
        var steps = new[]
        {
            new[] { KaraStepWalk, KaraMapStart, 27, 19, 0 },
            new[] { KaraStepTalk, 0, 28, 19, KaraWhoShip },
            new[] { KaraStepFirst, 0, 0, 0, 0 },
            new[] { KaraStepCheck, KaraMapMid, -1, -1, 0 },
            new[] { KaraStepWalk, KaraMapMid, 12, 19, 0 },
            new[] { KaraStepTalk, 0, 11, 19, KaraWhoHarbor },
            new[] { KaraStepClick, 0, 0, 0, 0 },
            new[] { KaraStepCheck, KaraMapLand, -1, -1, 0 },
            new[] { KaraStepWalk, KaraMapLand, 16, 31, KaraMapRoad },
            new[] { KaraStepCheck, KaraMapRoad, -1, -1, 0 },
            new[] { KaraStepWalk, KaraMapRoad, 37, 71, KaraMapEnd },
            new[] { KaraStepCheck, KaraMapEnd, -1, -1, 0 },
            new[] { KaraStepWalk, KaraMapEnd, 391, 202, 0 },
            new[] { KaraStepOverlap, 0, 0, 0, 0 },
        };
        _karaKind = new int[steps.Length];
        _karaFloor = new int[steps.Length];
        _karaX = new int[steps.Length];
        _karaY = new int[steps.Length];
        _karaNamed = new int[steps.Length];
        for (var i = 0; i < steps.Length; i++)
        {
            _karaKind[i] = steps[i][0];
            _karaFloor[i] = steps[i][1];
            _karaX[i] = steps[i][2];
            _karaY[i] = steps[i][3];
            _karaNamed[i] = steps[i][4];
        }

        _karaCount = steps.Length;
        _karaIndex = 0;
        _karaUntilMs = 0;
        _karaTries = 0;
        _karaFail = "";
        _karaActive = true;
        _karaNote = "出发";
        SetControlResult(false, "进行中 " + _karaNote);
        Tip(KaramayTitle + "已开启");
        WriteLog("karamay start");
        RefreshScriptRunStatus();
    }

    private static void TickKaramay()
    {
        if (!_karaActive)
        {
            return;
        }

        try
        {
            var now = NowMs();
            if (IsInBattleNow())
            {
                if (_karaIndex < _karaCount)
                {
                    _karaUntilMs = now + KaraLimit(_karaKind[_karaIndex], _karaFloor[_karaIndex]);
                }

                SetKaramayNote("战斗中暂停");
                return;
            }

            if (_karaIndex >= _karaCount)
            {
                FinishKaramay(true, "已到克拉玛依");
                Tip(KaramayTitle + "已结束");
                return;
            }

            if (_karaUntilMs == 0)
            {
                _karaUntilMs = now + KaraLimit(_karaKind[_karaIndex], _karaFloor[_karaIndex]);
            }

            if (AdvanceKaramay(now))
            {
                _karaIndex++;
                _karaUntilMs = 0;
                _karaTries = 0;
                return;
            }

            if (!string.IsNullOrEmpty(_karaFail))
            {
                FinishKaramay(false, _karaFail);
                Tip(KaramayTitle + "：" + _karaFail);
                return;
            }

            if (now >= _karaUntilMs)
            {
                var why = "超时 " + KaraStepName(_karaKind[_karaIndex]);
                FinishKaramay(false, why);
                Tip(KaramayTitle + "：" + why);
            }
        }
        catch (Exception ex)
        {
            WriteLog("karamay EX " + RootMessage(ex));
            FinishKaramay(false, "异常");
            Tip(KaramayTitle + "：异常");
        }
    }

    private static bool AdvanceKaramay(long now)
    {
        var kind = _karaKind[_karaIndex];
        int floor;
        int x;
        int y;
        StowReadPlace(out floor, out x, out y);
        switch (kind)
        {
            case KaraStepWalk:
                if (floor == _karaFloor[_karaIndex] && x == _karaX[_karaIndex] && y == _karaY[_karaIndex])
                {
                    return true;
                }

                if (_karaNamed[_karaIndex] > 0 && floor == _karaNamed[_karaIndex])
                {
                    return true;
                }

                if (!IsWalkSystemPathBusy()
                    && _karaTries < 8
                    && now >= _karaUntilMs - KaraLimit(kind, _karaFloor[_karaIndex]) + _karaTries * 8000L)
                {
                    string how;
                    TryNavGoMove(_karaFloor[_karaIndex], _karaX[_karaIndex], _karaY[_karaIndex], out how);
                    _karaTries++;
                    SetKaramayNote("走向 " + _karaFloor[_karaIndex] + " " + _karaX[_karaIndex] + "," + _karaY[_karaIndex]);
                    WriteLog("karamay nav " + how);
                }

                return false;
            case KaraStepTalk:
                if (_karaTries > 0 && StowDialogOpen())
                {
                    return true;
                }

                if (_karaTries < 3 && (_karaTries == 0 || now >= _karaUntilMs - KaraStepMs + _karaTries * 3000L))
                {
                    var obj = KaraFindNpc(_karaX[_karaIndex], _karaY[_karaIndex], KaraWhoName(_karaNamed[_karaIndex]));
                    if (obj >= 0 && FullScriptSendLookNpc(obj))
                    {
                        _karaTries++;
                        SetKaramayNote("对话 " + _karaX[_karaIndex] + "," + _karaY[_karaIndex]);
                        WriteLog("karamay look " + _karaX[_karaIndex] + "," + _karaY[_karaIndex] + " obj=" + obj);
                    }
                }

                return false;
            case KaraStepFirst:
                if (TryPickFirstDialogueOption(0, false))
                {
                    SetKaramayNote("已选第一项");
                    WriteLog("karamay first option");
                    return true;
                }

                return false;
            case KaraStepClick:
                if (TryClickWindowsMessageOkOnly() || TryConfirmMessageBoxPanel())
                {
                    SetKaramayNote("已点确定");
                    WriteLog("karamay confirm");
                    return true;
                }

                return false;
            case KaraStepCheck:
                if (now < _karaUntilMs)
                {
                    SetKaramayNote("等1秒核对地图");
                    return false;
                }

                var posOk = floor == _karaFloor[_karaIndex]
                    && (_karaX[_karaIndex] < 0 || x == _karaX[_karaIndex])
                    && (_karaY[_karaIndex] < 0 || y == _karaY[_karaIndex]);
                if (posOk)
                {
                    return true;
                }

                _karaFail = _karaX[_karaIndex] < 0
                    ? "1秒后不在" + _karaFloor[_karaIndex]
                    : "1秒后不在" + _karaFloor[_karaIndex] + "(" + _karaX[_karaIndex] + "," + _karaY[_karaIndex] + ")";
                return false;
            case KaraStepOverlap:
                if (_karaTries == 0)
                {
                    if (!TrySendTeamOperation("重叠站位", GetMainPlayerUidSafe()))
                    {
                        _karaFail = "重叠站位没发出";
                        return false;
                    }

                    _karaTries = 1;
                    SetKaramayNote("重叠站位");
                    WriteLog("karamay overlap");
                }

                return true;
            default:
                return true;
        }
    }

    private static long KaraLimit(int kind, int floor)
    {
        if (kind == KaraStepCheck)
        {
            return KaraCheckMs;
        }

        if (kind == KaraStepWalk)
        {
            return floor == KaraMapRoad || floor == KaraMapEnd ? KaraFarMs : KaraWalkMs;
        }

        return KaraStepMs;
    }

    private static string KaraStepName(int kind)
    {
        switch (kind)
        {
            case KaraStepWalk: return "走路";
            case KaraStepTalk: return "对话";
            case KaraStepClick: return "确定";
            case KaraStepFirst: return "第一项";
            case KaraStepCheck: return "核对地图";
            case KaraStepOverlap: return "重叠站位";
            default: return "步骤";
        }
    }

    private static string KaraWhoName(int who)
    {
        if (who == KaraWhoShip)
        {
            return KaraShipName;
        }

        if (who == KaraWhoHarbor)
        {
            return KaraNpcName;
        }

        return "";
    }

    private static int KaraFindNpc(int nx, int ny, string wantName)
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

                var px = Convert.ToInt32(GetMember(cd, "x") ?? GetProp(cd, "x") ?? 0);
                var py = Convert.ToInt32(GetMember(cd, "y") ?? GetProp(cd, "y") ?? 0);
                if (px != nx || py != ny)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(wantName))
                {
                    var name = Convert.ToString(GetMember(cd, "name") ?? GetProp(cd, "name") ?? "") ?? "";
                    if (name.IndexOf(wantName, StringComparison.Ordinal) < 0)
                    {
                        continue;
                    }
                }

                return Convert.ToInt32(GetMember(cd, "objindex") ?? GetProp(cd, "objindex") ?? -1);
            }
        }
        catch (Exception ex)
        {
            WriteLog("karamay npc EX " + RootMessage(ex));
        }

        return -1;
    }

    private static void SetKaramayNote(string note)
    {
        note = note ?? "";
        if (note == _karaNote)
        {
            return;
        }

        _karaNote = note;
        if (_karaActive)
        {
            SetControlResult(false, "进行中 " + note);
        }

        RefreshScriptRunStatus();
    }

    private static void FinishKaramay(bool ok, string note)
    {
        _karaActive = false;
        _karaNote = note ?? "";
        _karaFail = "";
        SetControlResult(ok, note);
        WriteLog("karamay stop ok=" + ok + " " + note);
        RefreshScriptRunStatus();
    }
}
