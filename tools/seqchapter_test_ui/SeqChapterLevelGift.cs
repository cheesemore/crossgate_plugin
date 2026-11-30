using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// 中控「领取等级礼包」。福利活动里的练级达人（页签名可能是等级礼包）。
/// 对本窗口每个在线角色：活动列表 → 活动信息 → 状态为 1 的档发「练级达人奖励领取」。每包隔 400ms。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const long LevelGiftStepMs = 400;
    private const long LevelGiftWaitMs = 8000;
    private const int LevelGiftStepList = 0;
    private const int LevelGiftStepWaitList = 1;
    private const int LevelGiftStepWaitInfo = 2;
    private const int LevelGiftStepClaim = 3;

    private static bool _levelGiftActive;
    private static string _levelGiftNote = "";
    private static List<string> _levelGiftUids;
    private static int _levelGiftUidIndex;
    private static int _levelGiftStep;
    private static int _levelGiftRetries;
    private static int _levelGiftTitleId;
    private static int _levelGiftActivityId;
    private static int _levelGiftClaimPos;
    private static int _levelGiftSent;
    private static int _levelGiftSkip;
    private static long _levelGiftNextMs;
    private static long _levelGiftWaitStartMs;
    private static object _levelGiftInfoSnap;
    private static List<int> _levelGiftClaimIds;

    private static void RunClaimLevelGift()
    {
        TryStartLevelGiftFromControl();
    }

    /// <summary>中控领取等级礼包。成功以「已启动」开头。</summary>
    public static string TryStartLevelGiftFromControl()
    {
        if (_levelGiftActive)
        {
            return "领取等级礼包已在运行";
        }

        var uids = CollectTeamOrMultiUids();
        if (uids == null || uids.Count == 0)
        {
            SetControlResult(false, "没有在线角色");
            return "没有在线角色";
        }

        _levelGiftUids = uids;
        _levelGiftUidIndex = 0;
        _levelGiftStep = LevelGiftStepList;
        _levelGiftRetries = 0;
        _levelGiftTitleId = -1;
        _levelGiftActivityId = 0;
        _levelGiftClaimPos = 0;
        _levelGiftSent = 0;
        _levelGiftSkip = 0;
        _levelGiftNextMs = 0;
        _levelGiftWaitStartMs = 0;
        _levelGiftInfoSnap = null;
        _levelGiftClaimIds = null;
        _levelGiftActive = true;
        _levelGiftNote = "0/" + uids.Count;
        SetControlResult(false, "进行中 领取等级礼包");
        Tip("领取等级礼包：开始");
        WriteLog("level-gift start n=" + uids.Count);
        RefreshScriptRunStatus();
        return "已启动";
    }

    private static void TickLevelGift()
    {
        if (!_levelGiftActive)
        {
            return;
        }

        try
        {
            var now = NowMs();
            if (_levelGiftNextMs > 0 && now < _levelGiftNextMs)
            {
                return;
            }

            if (_levelGiftUids == null || _levelGiftUidIndex >= _levelGiftUids.Count)
            {
                FinishLevelGift();
                return;
            }

            switch (_levelGiftStep)
            {
                case LevelGiftStepList:
                    BeginLevelGiftList(now);
                    break;
                case LevelGiftStepWaitList:
                    PollLevelGiftList(now);
                    break;
                case LevelGiftStepWaitInfo:
                    PollLevelGiftInfo(now);
                    break;
                default:
                    SendNextLevelGift(now);
                    break;
            }
        }
        catch (Exception ex)
        {
            WriteLog("level-gift tick EX " + RootMessage(ex));
            FinishLevelGift();
        }
    }

    private static void BeginLevelGiftList(long now)
    {
        var uid = _levelGiftUids[_levelGiftUidIndex];
        ClearLevelGiftListCache();
        _levelGiftTitleId = -1;
        _levelGiftClaimIds = null;
        _levelGiftInfoSnap = null;
        _levelGiftRetries = 0;
        if (!SendLevelGiftActivity("活动列表", uid, 0, 0))
        {
            LevelGiftSkipPerson("活动列表没发出");
            return;
        }

        _levelGiftStep = LevelGiftStepWaitList;
        _levelGiftWaitStartMs = now;
        _levelGiftNote = _levelGiftUidIndex + "/" + _levelGiftUids.Count;
    }

    private static void PollLevelGiftList(long now)
    {
        var uid = _levelGiftUids[_levelGiftUidIndex];
        var list = LevelGiftListInfo(uid);
        var titleId = FindLevelGiftTitleId(list, out var titleCount, out var titleNames);
        if (titleId >= 0)
        {
            _levelGiftTitleId = titleId;
            _levelGiftInfoSnap = LevelGiftPanelInfo();
            _levelGiftRetries = 0;
            if (!SendLevelGiftActivity("活动信息", uid, titleId, 0))
            {
                LevelGiftSkipPerson("活动信息没发出");
                return;
            }

            _levelGiftStep = LevelGiftStepWaitInfo;
            _levelGiftWaitStartMs = now;
            WriteLog("level-gift info uid尾" + TailUid(uid) + " title=" + titleId);
            return;
        }

        if (titleCount > 0)
        {
            WriteLog("level-gift no title uid尾" + TailUid(uid) + " " + titleNames);
            LevelGiftSkipPerson("没有等级礼包");
            return;
        }

        if (now - _levelGiftWaitStartMs < LevelGiftWaitMs)
        {
            return;
        }

        _levelGiftRetries++;
        if (_levelGiftRetries <= 1)
        {
            ClearLevelGiftListCache();
            SendLevelGiftActivity("活动列表", uid, 0, 0);
            _levelGiftWaitStartMs = now;
            return;
        }

        LevelGiftSkipPerson("活动列表超时");
    }

    private static void PollLevelGiftInfo(long now)
    {
        var uid = _levelGiftUids[_levelGiftUidIndex];
        var info = LevelGiftPanelInfo();
        if (info != null && !ReferenceEquals(info, _levelGiftInfoSnap) && LevelGiftInfoMatches(info, uid))
        {
            _levelGiftActivityId = Convert.ToInt32(GetMember(info, "ActivityId") ?? 0);
            _levelGiftClaimIds = CollectLevelGiftClaimIds(info);
            _levelGiftClaimPos = 0;
            if (_levelGiftClaimIds.Count == 0)
            {
                WriteLog("level-gift empty uid尾" + TailUid(uid));
                LevelGiftNextPerson(false);
                return;
            }

            _levelGiftStep = LevelGiftStepClaim;
            _levelGiftNextMs = 0;
            WriteLog("level-gift claim uid尾" + TailUid(uid) + " n=" + _levelGiftClaimIds.Count
                + " act=" + _levelGiftActivityId);
            return;
        }

        if (now - _levelGiftWaitStartMs < LevelGiftWaitMs)
        {
            return;
        }

        _levelGiftRetries++;
        if (_levelGiftRetries <= 1)
        {
            _levelGiftInfoSnap = info;
            SendLevelGiftActivity("活动信息", uid, _levelGiftTitleId, 0);
            _levelGiftWaitStartMs = now;
            return;
        }

        LevelGiftSkipPerson("等级礼包没返回");
    }

    private static void SendNextLevelGift(long now)
    {
        var uid = _levelGiftUids[_levelGiftUidIndex];
        if (_levelGiftClaimIds == null || _levelGiftClaimPos >= _levelGiftClaimIds.Count)
        {
            LevelGiftNextPerson(false);
            return;
        }

        var id = _levelGiftClaimIds[_levelGiftClaimPos];
        if (SendLevelGiftActivity("练级达人奖励领取", uid, id, _levelGiftActivityId))
        {
            _levelGiftSent++;
        }

        _levelGiftClaimPos++;
        _levelGiftNote = (_levelGiftUidIndex + 1) + "/" + _levelGiftUids.Count;
        _levelGiftNextMs = now + LevelGiftStepMs;
        if (_levelGiftClaimPos >= _levelGiftClaimIds.Count)
        {
            LevelGiftNextPerson(false);
        }
    }

    private static void LevelGiftNextPerson(bool skipped)
    {
        if (skipped)
        {
            _levelGiftSkip++;
        }

        _levelGiftUidIndex++;
        _levelGiftStep = LevelGiftStepList;
        _levelGiftNextMs = NowMs() + LevelGiftStepMs;
        _levelGiftNote = Math.Min(_levelGiftUidIndex, _levelGiftUids.Count) + "/" + _levelGiftUids.Count;
        if (_levelGiftUidIndex >= _levelGiftUids.Count)
        {
            FinishLevelGift();
        }
    }

    private static void LevelGiftSkipPerson(string why)
    {
        var uid = _levelGiftUids != null && _levelGiftUidIndex < _levelGiftUids.Count
            ? _levelGiftUids[_levelGiftUidIndex]
            : "";
        WriteLog("level-gift skip uid尾" + TailUid(uid) + " " + why);
        LevelGiftNextPerson(true);
    }

    private static void FinishLevelGift()
    {
        var people = _levelGiftUids != null ? _levelGiftUids.Count : 0;
        var note = "已领" + _levelGiftSent + "档/" + people + "人";
        if (_levelGiftSkip > 0)
        {
            note += " 跳过" + _levelGiftSkip;
        }

        var ok = _levelGiftSent > 0 || (people > 0 && _levelGiftSkip < people);
        _levelGiftActive = false;
        _levelGiftNote = note;
        _levelGiftClaimIds = null;
        try
        {
            TryCloseExistingUiPanel("ActivityPanel");
        }
        catch
        {
            // ignore
        }

        ClearLevelGiftListCache();
        SetControlResult(ok, note);
        Tip((ok ? "领取等级礼包：" : "领取等级礼包失败：") + note);
        WriteLog("level-gift stop ok=" + ok + " " + note);
        RefreshScriptRunStatus();
    }

    private static void ClearLevelGiftListCache()
    {
        try
        {
            SetMember(GetManagerInstance("ActivityManager"), "activeListInfo", null);
        }
        catch
        {
            // ignore
        }
    }

    private static object LevelGiftListInfo(string uid)
    {
        var cached = GetMember(GetManagerInstance("ActivityManager"), "activeListInfo");
        if (LevelGiftListMatches(cached, uid))
        {
            return cached;
        }

        var info = LevelGiftPanelInfo();
        if (LevelGiftListMatches(info, uid))
        {
            return info;
        }

        return null;
    }

    private static bool LevelGiftListMatches(object info, string uid)
    {
        if (info == null)
        {
            return false;
        }

        var type = Convert.ToString(GetMember(info, "Type") ?? "") ?? "";
        if (type != "活动列表")
        {
            return false;
        }

        var kuid = Convert.ToString(GetMember(info, "KUid") ?? "") ?? "";
        return string.IsNullOrEmpty(kuid) || string.Equals(kuid, uid, StringComparison.Ordinal);
    }

    private static object LevelGiftPanelInfo()
    {
        var panel = FindExistingUiByType("ActivityPanel", "FindUIPanelByType");
        return GetMember(panel, "m_Info");
    }

    private static bool LevelGiftInfoMatches(object info, string uid)
    {
        var type = Convert.ToString(GetMember(info, "Type") ?? "") ?? "";
        if (type != "练级达人奖励")
        {
            return false;
        }

        var kuid = Convert.ToString(GetMember(info, "KUid") ?? "") ?? "";
        return string.IsNullOrEmpty(kuid) || string.Equals(kuid, uid, StringComparison.Ordinal);
    }

    private static int FindLevelGiftTitleId(object list, out int titleCount, out string titleNames)
    {
        titleCount = 0;
        titleNames = "";
        var titles = GetMember(list, "Titles") as IEnumerable;
        if (titles == null)
        {
            return -1;
        }

        var names = new List<string>();
        var hit = -1;
        foreach (var title in titles)
        {
            if (title == null)
            {
                continue;
            }

            titleCount++;
            var name = Convert.ToString(GetMember(title, "Name") ?? "") ?? "";
            names.Add(name);
            if (hit >= 0)
            {
                continue;
            }

            if (name.IndexOf("等级礼包", StringComparison.Ordinal) >= 0
                || name.IndexOf("练级达人", StringComparison.Ordinal) >= 0)
            {
                hit = Convert.ToInt32(GetMember(title, "Id") ?? -1);
            }
        }

        titleNames = string.Join(",", names.ToArray());
        return hit;
    }

    private static List<int> CollectLevelGiftClaimIds(object info)
    {
        var result = new List<int>();
        var listInfo = GetMember(info, "ListInfo") as IEnumerable;
        if (listInfo == null)
        {
            return result;
        }

        foreach (var tier in listInfo)
        {
            if (tier == null)
            {
                continue;
            }

            if (Convert.ToInt32(GetMember(tier, "Status") ?? 0) != 1)
            {
                continue;
            }

            result.Add(Convert.ToInt32(GetMember(tier, "Id") ?? 0));
        }

        return result;
    }

    private static bool SendLevelGiftActivity(string type, string uid, int id, int activityId)
    {
        try
        {
            var act = GetManagerInstance("ActivityManager");
            if (act == null || string.IsNullOrEmpty(type) || string.IsNullOrEmpty(uid))
            {
                return false;
            }

            var send = act.GetType().GetMethod(
                "SendActivity",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(string), typeof(int), typeof(int), typeof(string), typeof(int) },
                null);
            if (send == null)
            {
                return false;
            }

            send.Invoke(act, new object[] { type, uid, id, activityId, "", 0 });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("level-gift send EX " + RootMessage(ex));
            return false;
        }
    }
}
