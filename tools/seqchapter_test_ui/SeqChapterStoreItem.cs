using System;
using System.Collections;
using System.Collections.Generic;

/// <summary>
/// 中控「存物品」：名字或未鉴定名包含关键字的背包道具，存进角色自己的个人仓库。
/// 勾队长时只有队长窗口的队长存，其它窗口跳过。不勾则这个窗口的在线角色都存。
/// 装备格不动。锁定的不存。同一个号连续 3 次没存走就停掉整个脚本。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int StoreItemBagStart = 8;
    private const int StoreItemMaxFails = 3;
    private const long StoreItemStepMs = 500;
    private const long StoreItemVerifyMs = 1500;

    private static bool _storeItemActive;
    private static bool _storeItemFromControl;
    private static string _storeItemKeyword = "";
    private static List<string> _storeItemUids;
    private static int _storeItemUidIdx;
    private static int _storeItemDone;
    private static int _storeItemFailStreak;
    private static string _storeItemNote = "";
    private static long _storeItemNextAtMs;
    private static bool _storeItemPending;
    private static string _storeItemPendUid = "";
    private static int _storeItemPendCount;

    public static string TryStartStoreItemFromControl(string keyword, bool captainOnly)
    {
        const string title = "存物品";
        if (_storeItemActive)
        {
            SetControlResult(false, title + "已在运行");
            return title + "已在运行";
        }

        keyword = (keyword ?? "").Trim();
        if (string.IsNullOrEmpty(keyword))
        {
            SetControlResult(false, title + " 请填写道具名");
            return "请填写道具名";
        }

        if (_namedItemActive || _junkDropActive || _openBookActive || _gem6Active || _itemDistActive || _enchantStoneActive)
        {
            SetControlResult(false, title + " 请先停其它脚本");
            return "请先停其它脚本";
        }

        var uids = CollectTeamOrMultiUids();
        if (uids == null)
        {
            uids = new List<string>();
        }

        if (captainOnly)
        {
            if (!IsLocalCaptain())
            {
                SetControlResult(true, "队员跟随");
                return "已启动 队员跟随";
            }

            var captain = GetCaptainUid();
            uids = new List<string>();
            if (!string.IsNullOrEmpty(captain))
            {
                uids.Add(captain);
            }
        }
        else if (uids.Count == 0)
        {
            var self = GetMainPlayerUidSafe();
            if (string.IsNullOrEmpty(self))
            {
                self = GetCaptainUid();
            }

            if (!string.IsNullOrEmpty(self))
            {
                uids.Add(self);
            }
        }

        if (uids.Count == 0)
        {
            SetControlResult(false, title + " 未找到角色");
            Tip(title + "：未找到角色");
            return "未找到角色";
        }

        _storeItemActive = true;
        _storeItemFromControl = true;
        _storeItemKeyword = keyword;
        _storeItemUids = uids;
        _storeItemUidIdx = 0;
        _storeItemDone = 0;
        _storeItemFailStreak = 0;
        _storeItemPending = false;
        _storeItemPendUid = "";
        _storeItemPendCount = 0;
        _storeItemNote = "准备中…";
        _storeItemNextAtMs = NowMs();
        Tip(title + "：开始「" + keyword + "」" + (captainOnly ? "仅队长" : (uids.Count + " 个角色")));
        WriteLog("store-item start kw=" + keyword + " captainOnly=" + captainOnly
                 + " uids=" + string.Join(",", uids.ToArray()));
        SetControlResult(false, "进行中 " + title);
        return "已启动";
    }

    private static string FormatStoreItemStatus()
    {
        if (!_storeItemActive)
        {
            return "";
        }

        var n = _storeItemUids == null ? 0 : _storeItemUids.Count;
        var who = n <= 0 ? 0 : Math.Min(_storeItemUidIdx + 1, n);
        return "存物品: " + who + "/" + n
               + " 「" + (_storeItemKeyword ?? "") + "」"
               + " 已存" + _storeItemDone
               + " 第" + _storeItemFailStreak + "/" + StoreItemMaxFails + "次"
               + (string.IsNullOrEmpty(_storeItemNote) ? "" : " " + _storeItemNote);
    }

    private static void TickStoreItem()
    {
        if (!_storeItemActive)
        {
            return;
        }

        try
        {
            var now = NowMs();
            if (now < _storeItemNextAtMs)
            {
                return;
            }

            if (IsInBattleNow())
            {
                _storeItemNote = "战斗中";
                _storeItemNextAtMs = now + StoreItemStepMs;
                return;
            }

            if (_storeItemPending)
            {
                StoreItemVerify(now);
                return;
            }

            if (_storeItemUids == null || _storeItemUidIdx >= _storeItemUids.Count)
            {
                StopStoreItem("完成，已存 " + _storeItemDone + " 格");
                return;
            }

            var uid = _storeItemUids[_storeItemUidIdx];
            var indexes = CollectStoreItemIndexes(uid);
            if (indexes.Count == 0)
            {
                _storeItemUidIdx++;
                _storeItemFailStreak = 0;
                _storeItemNote = "下一位";
                _storeItemNextAtMs = now + StoreItemStepMs;
                return;
            }

            TryOpenRemotePersonalItemBank(uid);
            if (!TrySendPersonalBankPutItems(uid, indexes))
            {
                TryDismissItemBankAfterStore(uid);
                StoreItemCountFail(uid, indexes.Count, "发包失败");
                return;
            }

            TryDismissItemBankAfterStore(uid);
            _storeItemPending = true;
            _storeItemPendUid = uid;
            _storeItemPendCount = indexes.Count;
            _storeItemNote = "等仓库";
            _storeItemNextAtMs = now + StoreItemVerifyMs;
            WriteLog("store-item send uid尾" + TailUid(uid) + " n=" + indexes.Count
                     + " try=" + (_storeItemFailStreak + 1));
        }
        catch (Exception ex)
        {
            WriteLog("TickStoreItem EX: " + RootMessage(ex));
            StopStoreItem("异常: " + RootMessage(ex));
        }
    }

    private static void StoreItemVerify(long now)
    {
        var uid = _storeItemPendUid;
        var left = CollectStoreItemIndexes(uid);
        _storeItemPending = false;
        if (left.Count == 0)
        {
            _storeItemDone += _storeItemPendCount;
            _storeItemFailStreak = 0;
            _storeItemUidIdx++;
            _storeItemNote = "已存完这一位";
            _storeItemNextAtMs = now + StoreItemStepMs;
            WriteLog("store-item ok uid尾" + TailUid(uid) + " n=" + _storeItemPendCount);
            return;
        }

        StoreItemCountFail(uid, left.Count, "还在背包 " + left.Count + " 格");
    }

    private static void StoreItemCountFail(string uid, int left, string why)
    {
        _storeItemFailStreak++;
        _storeItemNote = why;
        WriteLog("store-item fail#" + _storeItemFailStreak + " uid尾" + TailUid(uid)
                 + " left=" + left + " " + why);
        if (_storeItemFailStreak >= StoreItemMaxFails)
        {
            StopStoreItem("同一号失败 " + StoreItemMaxFails + " 次");
            return;
        }

        _storeItemNextAtMs = NowMs() + StoreItemStepMs;
    }

    private static void StopStoreItem(string reason)
    {
        var fromControl = _storeItemFromControl;
        _storeItemFromControl = false;
        _storeItemActive = false;
        _storeItemPending = false;
        _storeItemUids = null;
        _storeItemNote = reason ?? "";
        Tip("存物品：" + reason);
        WriteLog("store-item stop: " + reason + " done=" + _storeItemDone);
        if (fromControl)
        {
            var note = reason ?? "";
            var ok = note.StartsWith("完成", StringComparison.Ordinal);
            SetControlResult(ok, "存物品 " + note);
        }
    }

    private static List<int> CollectStoreItemIndexes(string uid)
    {
        var indexes = new List<int>();
        var items = GetItemDatasFromUid(uid);
        if (items == null)
        {
            return indexes;
        }

        var kw = _storeItemKeyword ?? "";
        for (var i = StoreItemBagStart; i < items.Count; i++)
        {
            var item = items[i];
            if (item == null || Convert.ToInt32(GetMember(item, "useFlag") ?? 0) != 1)
            {
                continue;
            }

            var data = GetMember(item, "data");
            if (data == null)
            {
                continue;
            }

            if (Convert.ToInt32(GetMember(data, "Locked") ?? 0) != 0)
            {
                continue;
            }

            var name = Convert.ToString(GetMember(data, "Name") ?? "") ?? "";
            var secret = Convert.ToString(GetMember(data, "Secretname") ?? "") ?? "";
            var hit = (!string.IsNullOrEmpty(name) && name.IndexOf(kw, StringComparison.Ordinal) >= 0)
                      || (!string.IsNullOrEmpty(secret) && secret.IndexOf(kw, StringComparison.Ordinal) >= 0);
            if (!hit)
            {
                continue;
            }

            var idx = Convert.ToInt32(GetMember(data, "Index") ?? -1);
            if (idx >= 0 && !indexes.Contains(idx))
            {
                indexes.Add(idx);
            }
        }

        return indexes;
    }
}
