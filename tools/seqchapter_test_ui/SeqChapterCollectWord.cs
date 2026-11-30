using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

/// <summary>
/// 中控「一键领字」。福利里的集字活动。
/// 对本窗口每个在线角色：活动列表 → 活动信息。按固定顺序逐个判断，先看还有没有次数，再看 8 个字够不够，够才领。
/// 100 段要「序章开篇巨龙临空」，200 段要「龙归云去守护永存」。每次领取后等新的集字包，再判下一项。
/// 不领 102、107、207、111、211。同一档最多领 3 次，仍不刷新就按日常末尾的用道具清一次背包再领。用过道具后还是领失败，脚本结束并算失败。全部领完后再用一次道具。
/// 中控勾选打钱号时只看 109、209、104、204、106、206、105、205、112、212。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const long CollectWordStepMs = 400;
    private const long CollectWordWaitMs = 8000;
    private const int CollectWordStepList = 0;
    private const int CollectWordStepWaitList = 1;
    private const int CollectWordStepWaitInfo = 2;
    private const int CollectWordStepDecide = 3;
    private const int CollectWordStepWaitRefresh = 4;
    private const int CollectWordStepWaitUse = 5;
    private const int CollectWordMaxClaimTries = 3;
    private const int CollectWordUseAfterFail = 1;
    private const int CollectWordUseAfterAll = 2;

    private static readonly int[] CollectWordOrder =
    {
        109, 209, 104, 204, 105, 205, 106, 206, 110, 210,
        202, 101, 201, 103, 203, 108, 208, 112, 212,
    };

    private static readonly int[] CollectWordMoneyOrder =
    {
        109, 209, 104, 204, 106, 206, 105, 205, 112, 212,
    };

    private static readonly string[] CollectWordPhrase1 = { "序", "章", "开", "篇", "巨", "龙", "临", "空" };
    private static readonly string[] CollectWordPhrase2 = { "龙", "归", "云", "去", "守", "护", "永", "存" };

    private static bool _collectWordActive;
    private static string _collectWordNote = "";
    private static List<string> _collectWordUids;
    private static int _collectWordUidIndex;
    private static int _collectWordStep;
    private static int _collectWordRetries;
    private static int _collectWordTitleId;
    private static int _collectWordActivityId;
    private static int _collectWordPos;
    private static int _collectWordSent;
    private static int _collectWordSkip;
    private static long _collectWordNextMs;
    private static long _collectWordWaitStartMs;
    private static int[] _collectWordOrder;
    private static object _collectWordInfo;
    private static object _collectWordSnap;
    private static string _collectWordSnapPrint = "";
    private static int _collectWordClaimTries;
    private static int _collectWordUseKind;
    private static bool _collectWordRetriedAfterUse;
    private static bool _collectWordUseItemsUseless;

    private static void RunCollectWord()
    {
        var msg = TryStartCollectWordFromControl(false);
        if (msg != "已启动")
        {
            Tip("一键领字：" + msg);
        }
    }

    /// <summary>中控一键领字。打钱号只领 109、209、104、204、106、206、105、205、112、212。成功以「已启动」开头。</summary>
    public static string TryStartCollectWordFromControl(bool moneyFarm)
    {
        if (_collectWordActive)
        {
            return "一键领字已在运行";
        }

        var uids = CollectTeamOrMultiUids();
        if (uids == null || uids.Count == 0)
        {
            SetControlResult(false, "没有在线角色");
            return "没有在线角色";
        }

        _collectWordUids = uids;
        _collectWordUidIndex = 0;
        _collectWordStep = CollectWordStepList;
        _collectWordRetries = 0;
        _collectWordTitleId = -1;
        _collectWordActivityId = 0;
        _collectWordPos = 0;
        _collectWordSent = 0;
        _collectWordSkip = 0;
        _collectWordNextMs = 0;
        _collectWordWaitStartMs = 0;
        _collectWordOrder = moneyFarm ? CollectWordMoneyOrder : CollectWordOrder;
        _collectWordInfo = null;
        _collectWordSnap = null;
        _collectWordSnapPrint = "";
        _collectWordClaimTries = 0;
        _collectWordUseKind = 0;
        _collectWordRetriedAfterUse = false;
        _collectWordUseItemsUseless = false;
        _collectWordActive = true;
        _collectWordNote = "0/" + uids.Count;
        SetControlResult(false, moneyFarm ? "进行中 一键领字打钱号" : "进行中 一键领字");
        Tip(moneyFarm ? "一键领字：打钱号" : "一键领字：开始");
        WriteLog("collect-word start n=" + uids.Count + " money=" + (moneyFarm ? 1 : 0));
        RefreshScriptRunStatus();
        return "已启动";
    }

    private static void TickCollectWord()
    {
        if (!_collectWordActive)
        {
            return;
        }

        try
        {
            var now = NowMs();
            if (_collectWordStep == CollectWordStepWaitUse)
            {
                PollCollectWordUseItems();
                return;
            }

            if (_collectWordNextMs > 0 && now < _collectWordNextMs)
            {
                return;
            }

            if (_collectWordUids == null || _collectWordUidIndex >= _collectWordUids.Count)
            {
                FinishCollectWord();
                return;
            }

            switch (_collectWordStep)
            {
                case CollectWordStepList:
                    BeginCollectWordList(now);
                    break;
                case CollectWordStepWaitList:
                    PollCollectWordList(now);
                    break;
                case CollectWordStepWaitInfo:
                    PollCollectWordInfo(now);
                    break;
                case CollectWordStepWaitRefresh:
                    PollCollectWordRefresh(now);
                    break;
                case CollectWordStepWaitUse:
                    PollCollectWordUseItems();
                    break;
                default:
                    DecideCollectWord(now);
                    break;
            }
        }
        catch (Exception ex)
        {
            WriteLog("collect-word tick EX " + RootMessage(ex));
            FinishCollectWord();
        }
    }

    private static void BeginCollectWordList(long now)
    {
        var uid = _collectWordUids[_collectWordUidIndex];
        ClearCollectWordListCache();
        _collectWordTitleId = -1;
        _collectWordActivityId = 0;
        _collectWordPos = 0;
        _collectWordInfo = null;
        _collectWordSnap = null;
        _collectWordRetries = 0;
        _collectWordClaimTries = 0;
        _collectWordRetriedAfterUse = false;
        _collectWordUseItemsUseless = false;
        if (!SendCollectWordActivity("活动列表", uid, 0, 0))
        {
            CollectWordSkipPerson("活动列表没发出");
            return;
        }

        _collectWordStep = CollectWordStepWaitList;
        _collectWordWaitStartMs = now;
        _collectWordNote = _collectWordUidIndex + "/" + _collectWordUids.Count;
    }

    private static void PollCollectWordList(long now)
    {
        var uid = _collectWordUids[_collectWordUidIndex];
        var list = CollectWordListInfo(uid);
        var titleId = FindCollectWordTitleId(list, out var titleCount, out var titleNames);
        if (titleId >= 0)
        {
            _collectWordTitleId = titleId;
            _collectWordSnap = CollectWordPanelInfo();
            _collectWordRetries = 0;
            if (!SendCollectWordActivity("活动信息", uid, titleId, 0))
            {
                CollectWordSkipPerson("活动信息没发出");
                return;
            }

            _collectWordStep = CollectWordStepWaitInfo;
            _collectWordWaitStartMs = now;
            WriteLog("collect-word info uid尾" + TailUid(uid) + " title=" + titleId);
            return;
        }

        if (titleCount > 0)
        {
            WriteLog("collect-word no title uid尾" + TailUid(uid) + " " + titleNames);
            CollectWordSkipPerson("没有集字活动");
            return;
        }

        if (now - _collectWordWaitStartMs < CollectWordWaitMs)
        {
            return;
        }

        _collectWordRetries++;
        if (_collectWordRetries <= 1)
        {
            ClearCollectWordListCache();
            SendCollectWordActivity("活动列表", uid, 0, 0);
            _collectWordWaitStartMs = now;
            return;
        }

        CollectWordSkipPerson("活动列表超时");
    }

    private static void PollCollectWordInfo(long now)
    {
        var uid = _collectWordUids[_collectWordUidIndex];
        var info = CollectWordPanelInfo();
        if (info != null && !ReferenceEquals(info, _collectWordSnap) && CollectWordInfoMatches(info, uid))
        {
            _collectWordInfo = info;
            _collectWordActivityId = Convert.ToInt32(GetMember(info, "ActivityId") ?? 0);
            _collectWordPos = 0;
            _collectWordRetries = 0;
            _collectWordStep = CollectWordStepDecide;
            _collectWordNextMs = 0;
            WriteLog("collect-word ready uid尾" + TailUid(uid) + " act=" + _collectWordActivityId);
            return;
        }

        if (now - _collectWordWaitStartMs < CollectWordWaitMs)
        {
            return;
        }

        _collectWordRetries++;
        if (_collectWordRetries <= 1)
        {
            _collectWordSnap = info;
            SendCollectWordActivity("活动信息", uid, _collectWordTitleId, 0);
            _collectWordWaitStartMs = now;
            return;
        }

        CollectWordSkipPerson("集字活动没返回");
    }

    private static void DecideCollectWord(long now)
    {
        var uid = _collectWordUids[_collectWordUidIndex];
        var live = CollectWordPanelInfo();
        if (CollectWordInfoMatches(live, uid))
        {
            _collectWordInfo = live;
        }

        var info = _collectWordInfo;
        var order = CollectWordActiveOrder();
        while (_collectWordPos < order.Length)
        {
            var id = order[_collectWordPos];
            if (!CollectWordHasTimes(info, id))
            {
                WriteLog("collect-word skip id=" + id + " 没次数 uid尾" + TailUid(uid));
                _collectWordPos++;
                _collectWordClaimTries = 0;
                _collectWordRetriedAfterUse = false;
                continue;
            }

            if (!CollectWordEnough(info, id))
            {
                WriteLog("collect-word skip id=" + id + " 字不够 uid尾" + TailUid(uid));
                _collectWordPos++;
                _collectWordClaimTries = 0;
                _collectWordRetriedAfterUse = false;
                continue;
            }

            _collectWordSnap = info;
            _collectWordSnapPrint = CollectWordPrint(info);
            if (!SendCollectWordActivity("领取集字活动奖励", uid, id, _collectWordActivityId))
            {
                CollectWordSkipPerson("领奖没发出");
                return;
            }

            _collectWordClaimTries++;
            _collectWordSent++;
            _collectWordStep = CollectWordStepWaitRefresh;
            _collectWordRetries = 0;
            _collectWordWaitStartMs = now;
            _collectWordNextMs = now + CollectWordStepMs;
            _collectWordNote = (_collectWordUidIndex + 1) + "/" + _collectWordUids.Count;
            WriteLog("collect-word claim id=" + id + " uid尾" + TailUid(uid));
            return;
        }

        CollectWordNextPerson(false);
    }

    private static void PollCollectWordRefresh(long now)
    {
        var uid = _collectWordUids[_collectWordUidIndex];
        var info = CollectWordPanelInfo();
        if (info != null && CollectWordInfoMatches(info, uid))
        {
            var print = CollectWordPrint(info);
            if (!ReferenceEquals(info, _collectWordSnap) || print != _collectWordSnapPrint)
            {
                _collectWordInfo = info;
                _collectWordActivityId = Convert.ToInt32(GetMember(info, "ActivityId") ?? _collectWordActivityId);
                _collectWordPos++;
                _collectWordClaimTries = 0;
                _collectWordRetriedAfterUse = false;
                _collectWordRetries = 0;
                _collectWordStep = CollectWordStepDecide;
                _collectWordNextMs = 0;
                return;
            }
        }

        if (now - _collectWordWaitStartMs < CollectWordWaitMs)
        {
            return;
        }

        _collectWordRetries++;
        if (_collectWordRetries <= 1)
        {
            _collectWordSnap = info;
            SendCollectWordActivity("活动信息", uid, _collectWordTitleId, 0);
            _collectWordWaitStartMs = now;
            return;
        }

        var order = CollectWordActiveOrder();
        var id = _collectWordPos >= 0 && _collectWordPos < order.Length ? order[_collectWordPos] : 0;
        if (_collectWordClaimTries < CollectWordMaxClaimTries)
        {
            WriteLog("collect-word claim again id=" + id + " try=" + _collectWordClaimTries
                + "/" + CollectWordMaxClaimTries + " uid尾" + TailUid(uid));
            _collectWordRetries = 0;
            _collectWordStep = CollectWordStepDecide;
            _collectWordNextMs = 0;
            return;
        }

        if (!_collectWordRetriedAfterUse && !_collectWordUseItemsUseless)
        {
            WriteLog("collect-word claim fail id=" + id + " uid尾" + TailUid(uid));
            BeginCollectWordUseItems(CollectWordUseAfterFail);
            return;
        }

        WriteLog("collect-word fail after use id=" + id + " uid尾" + TailUid(uid));
        FinishCollectWord("用道具后领取失败");
    }

    private static void CollectWordNextPerson(bool skipped)
    {
        if (skipped)
        {
            _collectWordSkip++;
        }

        _collectWordUidIndex++;
        _collectWordStep = CollectWordStepList;
        _collectWordNextMs = NowMs() + CollectWordStepMs;
        _collectWordNote = Math.Min(_collectWordUidIndex, _collectWordUids.Count) + "/" + _collectWordUids.Count;
        if (_collectWordUidIndex >= _collectWordUids.Count)
        {
            BeginCollectWordUseItems(CollectWordUseAfterAll);
        }
    }

    private static void CollectWordSkipPerson(string why)
    {
        var uid = _collectWordUids != null && _collectWordUidIndex < _collectWordUids.Count
            ? _collectWordUids[_collectWordUidIndex]
            : "";
        WriteLog("collect-word skip uid尾" + TailUid(uid) + " " + why);
        CollectWordNextPerson(true);
    }

    private static void BeginCollectWordUseItems(int kind)
    {
        _collectWordUseKind = kind;
        _collectWordStep = CollectWordStepWaitUse;
        _collectWordWaitStartMs = NowMs();
        System.Collections.IList uids;
        if (kind == CollectWordUseAfterAll)
        {
            uids = _collectWordUids;
            _collectWordNote = "领完用道具";
            Tip("一键领字：领完，开始用道具");
        }
        else
        {
            var one = new List<string>();
            if (_collectWordUids != null && _collectWordUidIndex >= 0 && _collectWordUidIndex < _collectWordUids.Count)
            {
                one.Add(_collectWordUids[_collectWordUidIndex]);
            }

            uids = one;
            _collectWordNote = "用道具";
            Tip("一键领字：领奖失败，先用道具");
        }

        WriteLog("collect-word use-items kind=" + kind);
        if (!StartCollectWordUseItems(uids))
        {
            WriteLog("collect-word use-items skip");
            FinishCollectWordUseItems(false);
        }
    }

    private static void PollCollectWordUseItems()
    {
        if (CollectWordUseItemsRunning())
        {
            return;
        }

        FinishCollectWordUseItems(true);
    }

    private static void FinishCollectWordUseItems(bool ran)
    {
        var kind = _collectWordUseKind;
        _collectWordUseKind = 0;
        if (kind == CollectWordUseAfterAll)
        {
            FinishCollectWord();
            return;
        }

        if (ran && CollectWordLastUseCount() > 0)
        {
            _collectWordRetriedAfterUse = true;
            _collectWordClaimTries = 0;
            _collectWordRetries = 0;
            _collectWordStep = CollectWordStepDecide;
            _collectWordNextMs = 0;
            Tip("一键领字：继续");
            return;
        }

        if (ran)
        {
            _collectWordUseItemsUseless = true;
        }

        _collectWordPos++;
        _collectWordClaimTries = 0;
        _collectWordRetriedAfterUse = false;
        _collectWordRetries = 0;
        _collectWordStep = CollectWordStepDecide;
        _collectWordNextMs = 0;
        if (ran)
        {
            Tip("一键领字：继续");
        }
    }

    private static bool StartCollectWordUseItems(System.Collections.IList uids)
    {
        try
        {
            var t = EnsureFeatureType("SeqChapterDailyClaim", "hotfixdata/SeqChapterDailyClaim.dll.bytes");
            var m = t?.GetMethod("StartUseItemsForUids", BindingFlags.Public | BindingFlags.Static);
            if (m == null)
            {
                return false;
            }

            return m.Invoke(null, new object[] { uids }) is bool ok && ok;
        }
        catch (Exception ex)
        {
            WriteLog("collect-word use-items EX " + RootMessage(ex));
            return false;
        }
    }

    private static bool CollectWordUseItemsRunning()
    {
        try
        {
            var t = FindLoadedType("SeqChapterDailyClaim");
            var m = t?.GetMethod("IsUseItemsPipelineRunning", BindingFlags.Public | BindingFlags.Static);
            return m != null && m.Invoke(null, null) is bool running && running;
        }
        catch
        {
            return false;
        }
    }

    private static int CollectWordLastUseCount()
    {
        try
        {
            var t = FindLoadedType("SeqChapterDailyClaim");
            var m = t?.GetMethod("GetLastUseItemCount", BindingFlags.Public | BindingFlags.Static);
            if (m == null)
            {
                return 0;
            }

            return Convert.ToInt32(m.Invoke(null, null) ?? 0);
        }
        catch
        {
            return 0;
        }
    }

    private static void FinishCollectWord(string failWhy = null)
    {
        var people = _collectWordUids != null ? _collectWordUids.Count : 0;
        var note = "已领" + _collectWordSent + "个/" + people + "人";
        if (_collectWordSkip > 0)
        {
            note += " 跳过" + _collectWordSkip;
        }

        var failed = !string.IsNullOrEmpty(failWhy);
        if (failed)
        {
            note = failWhy + " " + note;
        }

        var ok = !failed && (_collectWordSent > 0 || (people > 0 && _collectWordSkip < people));
        _collectWordActive = false;
        _collectWordNote = note;
        _collectWordInfo = null;
        try
        {
            TryCloseExistingUiPanel("ActivityPanel");
        }
        catch
        {
            // ignore
        }

        ClearCollectWordListCache();
        SetControlResult(ok, note);
        Tip((ok ? "一键领字：" : "一键领字失败：") + note);
        WriteLog("collect-word stop ok=" + ok + " " + note);
        RefreshScriptRunStatus();
    }

    private static int[] CollectWordActiveOrder()
    {
        return _collectWordOrder ?? CollectWordOrder;
    }

    private static bool CollectWordHasTimes(object info, int id)
    {
        CollectWordLimits(id, out var dayLimit, out var totalLimit);
        if (totalLimit > 0)
        {
            var shop = GetMember(info, "Shop");
            if (CollectWordTryMap(shop, id, out var got) && got >= totalLimit)
            {
                return false;
            }
        }

        if (dayLimit > 0)
        {
            var today = GetMember(info, "TodayGotAwards");
            if (CollectWordTryMap(today, id, out var got) && got >= dayLimit)
            {
                return false;
            }
        }

        return true;
    }

    private static void CollectWordLimits(int id, out int dayLimit, out int totalLimit)
    {
        if (id == 101 || id == 201)
        {
            dayLimit = 0;
            totalLimit = 1;
            return;
        }

        dayLimit = 1;
        totalLimit = 0;
    }

    private static bool CollectWordEnough(object info, int id)
    {
        var need = id >= 200 ? CollectWordPhrase2 : CollectWordPhrase1;
        var words = GetMember(info, "CollectWords");
        for (var i = 0; i < need.Length; i++)
        {
            if (!CollectWordTryMap(words, need[i], out var got) || got < 1)
            {
                return false;
            }
        }

        return true;
    }

    private static string CollectWordPrint(object info)
    {
        var sb = new StringBuilder();
        var words = GetMember(info, "CollectWords");
        AppendCollectWordCounts(sb, words, CollectWordPhrase1);
        AppendCollectWordCounts(sb, words, CollectWordPhrase2);
        var shop = GetMember(info, "Shop");
        var today = GetMember(info, "TodayGotAwards");
        var order = CollectWordActiveOrder();
        for (var i = 0; i < order.Length; i++)
        {
            var id = order[i];
            CollectWordTryMap(shop, id, out var shopGot);
            CollectWordTryMap(today, id, out var todayGot);
            sb.Append(id).Append(':').Append(shopGot).Append('/').Append(todayGot).Append(';');
        }

        return sb.ToString();
    }

    private static void AppendCollectWordCounts(StringBuilder sb, object words, string[] keys)
    {
        for (var i = 0; i < keys.Length; i++)
        {
            CollectWordTryMap(words, keys[i], out var got);
            sb.Append(keys[i]).Append(got).Append(',');
        }
    }

    private static bool CollectWordTryMap(object map, object key, out int value)
    {
        value = 0;
        if (map == null || key == null)
        {
            return false;
        }

        try
        {
            foreach (var method in map.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public))
            {
                if (method.Name != "TryGetValue")
                {
                    continue;
                }

                var ps = method.GetParameters();
                if (ps.Length != 2 || !ps[1].ParameterType.IsByRef)
                {
                    continue;
                }

                if (!ps[0].ParameterType.IsAssignableFrom(key.GetType()))
                {
                    continue;
                }

                var args = new object[] { key, 0 };
                var ok = (bool)method.Invoke(map, args);
                if (!ok || args[1] == null)
                {
                    return false;
                }

                value = Convert.ToInt32(args[1]);
                return true;
            }
        }
        catch (Exception ex)
        {
            WriteLog("collect-word map EX " + RootMessage(ex));
        }

        return false;
    }

    private static void ClearCollectWordListCache()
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

    private static object CollectWordListInfo(string uid)
    {
        var cached = GetMember(GetManagerInstance("ActivityManager"), "activeListInfo");
        if (CollectWordListMatches(cached, uid))
        {
            return cached;
        }

        var info = CollectWordPanelInfo();
        if (CollectWordListMatches(info, uid))
        {
            return info;
        }

        return null;
    }

    private static bool CollectWordListMatches(object info, string uid)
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

    private static object CollectWordPanelInfo()
    {
        var panel = FindExistingUiByType("ActivityPanel", "FindUIPanelByType");
        return GetMember(panel, "m_Info");
    }

    private static bool CollectWordInfoMatches(object info, string uid)
    {
        if (info == null)
        {
            return false;
        }

        var type = Convert.ToString(GetMember(info, "Type") ?? "") ?? "";
        if (type != "集字活动信息")
        {
            return false;
        }

        var kuid = Convert.ToString(GetMember(info, "KUid") ?? "") ?? "";
        return string.IsNullOrEmpty(kuid) || string.Equals(kuid, uid, StringComparison.Ordinal);
    }

    private static int FindCollectWordTitleId(object list, out int titleCount, out string titleNames)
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

            if (name.IndexOf("集字", StringComparison.Ordinal) >= 0)
            {
                hit = Convert.ToInt32(GetMember(title, "Id") ?? -1);
            }
        }

        titleNames = string.Join(",", names.ToArray());
        return hit;
    }

    private static bool SendCollectWordActivity(string type, string uid, int id, int activityId)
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
            WriteLog("collect-word send EX " + RootMessage(ex));
            return false;
        }
    }
}
