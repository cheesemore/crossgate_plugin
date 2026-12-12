using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// 中控：丢弃指定道具（慎用） / 使用指定道具（慎用）。
/// 名字或未鉴定名包含关键字即命中。背包格从 8 起，装备格不动。
/// 丢弃不发「丢弃道具」，改走卖铜钥匙的批量出售：ActivityManager.SentMulitOperateItem("批量出售装备", uid, 格子)。
/// 协议 1047，ActivityId 19，Girds 里是背包格下标。服务器卖掉并销毁这一格。
/// 每个收到指令的窗口按队伍/多控角色各做一遍，一格一次。
/// 使用时每人最多失败 3 次，用完换下一个人，不因此停掉整队。
/// 使用指定道具勾了「队长」时，只有队长窗口的队长用，队员窗口跳过。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int NamedModeDrop = 1;
    private const int NamedModeUse = 2;
    private const int NamedItemMaxUids = 5;
    private const int NamedItemBagStart = 8;
    private const int NamedItemMaxFails = 3;
    private const long NamedItemStepMs = 500;
    private const long NamedUseWaitMs = 2000;
    private const long NamedConfirmGapMs = 800;

    private static bool _namedItemActive;
    private static bool _namedItemFromControl;
    private static int _namedItemMode;
    private static string _namedItemKeyword = "";
    private static string _namedItemTitle = "";
    private static List<string> _namedItemUids;
    private static int _namedItemUidIdx;
    private static int _namedItemDone;
    private static int _namedItemFailStreak;
    private static string _namedItemNote = "";
    private static long _namedItemNextAtMs;
    private static bool _namedItemPending;
    private static string _namedItemPendUid = "";
    private static int _namedItemPendIndex = -1;
    private static int _namedItemPendId;
    private static string _namedItemPendName = "";
    private static int _namedItemPendPile;
    private static long _namedItemSentAtMs;
    private static long _namedItemConfirmAtMs;

    public static string TryStartNamedDropFromControl(string keyword)
    {
        return TryStartNamedItemFromControl(NamedModeDrop, keyword, "丢弃指定道具（慎用）");
    }

    public static string TryStartNamedUseFromControl(string keyword, bool captainOnly)
    {
        return TryStartNamedItemFromControl(NamedModeUse, keyword, "使用指定道具（慎用）", captainOnly);
    }

    private static string TryStartNamedItemFromControl(int mode, string keyword, string title)
    {
        return TryStartNamedItemFromControl(mode, keyword, title, false);
    }

    private static string TryStartNamedItemFromControl(int mode, string keyword, string title, bool captainOnly)
    {
        if (_namedItemActive)
        {
            SetControlResult(false, (_namedItemTitle ?? "指定道具") + "已在运行");
            return (_namedItemTitle ?? "指定道具") + "已在运行";
        }

        keyword = (keyword ?? "").Trim();
        if (string.IsNullOrEmpty(keyword))
        {
            SetControlResult(false, title + " 请填写道具名");
            return "请填写道具名";
        }

        if (_junkDropActive || _openBookActive || _gem6Active || _itemDistActive || _enchantStoneActive || _storeItemActive)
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

        if (uids.Count > NamedItemMaxUids)
        {
            uids = uids.GetRange(0, NamedItemMaxUids);
        }

        if (uids.Count == 0)
        {
            SetControlResult(false, title + " 未找到角色");
            Tip(title + "：未找到角色");
            return "未找到角色";
        }

        _namedItemActive = true;
        _namedItemFromControl = true;
        _namedItemMode = mode;
        _namedItemKeyword = keyword;
        _namedItemTitle = title;
        _namedItemUids = uids;
        _namedItemUidIdx = 0;
        _namedItemDone = 0;
        _namedItemFailStreak = 0;
        _namedItemPending = false;
        _namedItemNote = "准备中…";
        _namedItemNextAtMs = NowMs();
        _namedItemSentAtMs = 0;
        _namedItemConfirmAtMs = 0;
        Tip(title + "：开始「" + keyword + "」" + (captainOnly ? "仅队长" : (uids.Count + " 个角色")));
        WriteLog("NamedItem start mode=" + mode + " kw=" + keyword
            + " captainOnly=" + captainOnly + " uids=" + string.Join(",", uids.ToArray()));
        SetControlResult(false, "进行中 " + title);
        return "已启动";
    }

    private static void TickNamedItem()
    {
        if (!_namedItemActive)
        {
            return;
        }

        try
        {
            var now = NowMs();
            if (now < _namedItemNextAtMs)
            {
                return;
            }

            if (_namedItemPending)
            {
                if (_namedItemMode == NamedModeUse)
                {
                    NamedItemVerifyUse(now);
                }
                else
                {
                    NamedItemVerifyDrop();
                }

                return;
            }

            if (_namedItemUids == null || _namedItemUidIdx >= _namedItemUids.Count)
            {
                StopNamedItem("完成，共" + (_namedItemMode == NamedModeUse ? "用 " : "销毁 ")
                              + _namedItemDone + " 次");
                return;
            }

            var uid = _namedItemUids[_namedItemUidIdx];
            int index;
            object data;
            string name;
            int pile;
            if (!TryFindNamedItem(uid, out index, out data, out name, out pile))
            {
                _namedItemUidIdx++;
                _namedItemFailStreak = 0;
                _namedItemNote = "角色切换 " + Math.Min(_namedItemUidIdx + 1, _namedItemUids.Count)
                                 + "/" + _namedItemUids.Count;
                _namedItemNextAtMs = now + NamedItemStepMs;
                return;
            }

            if (_namedItemMode == NamedModeUse)
            {
                if (!SendNamedUse(uid, index, data, name, pile))
                {
                    StopNamedItem("发包失败（SendUseItem）");
                }
            }
            else if (!SendNamedDrop(uid, index, data, name, pile))
            {
                StopNamedItem("发包失败（批量出售装备）");
            }
        }
        catch (Exception ex)
        {
            WriteLog("TickNamedItem EX: " + RootMessage(ex));
            StopNamedItem("异常: " + RootMessage(ex));
        }
    }

    private static void StopNamedItem(string reason)
    {
        var fromControl = _namedItemFromControl;
        var title = string.IsNullOrEmpty(_namedItemTitle) ? "指定道具" : _namedItemTitle;
        _namedItemFromControl = false;
        _namedItemActive = false;
        _namedItemPending = false;
        _namedItemUids = null;
        _namedItemNote = reason ?? "";
        Tip(title + "：" + reason);
        WriteLog("NamedItem stop: " + reason + " done=" + _namedItemDone);
        if (fromControl)
        {
            var note = reason ?? "";
            var ok = note.StartsWith("完成", StringComparison.Ordinal);
            SetControlResult(ok, title + " " + note);
        }
    }

    private static bool TryFindNamedItem(
        string uid, out int index, out object data, out string name, out int pile)
    {
        index = -1;
        data = null;
        name = "";
        pile = 0;
        var items = GetItemDatasFromUid(uid);
        if (items == null)
        {
            return false;
        }

        for (var i = NamedItemBagStart; i < items.Count; i++)
        {
            var item = items[i];
            if (item == null || Convert.ToInt32(GetMember(item, "useFlag") ?? 0) != 1)
            {
                continue;
            }

            var d = GetMember(item, "data");
            if (d == null || !NamedItemNameHit(d))
            {
                continue;
            }

            var n = Convert.ToString(GetMember(d, "Name") ?? "") ?? "";
            if (string.IsNullOrEmpty(n))
            {
                n = Convert.ToString(GetMember(d, "Secretname") ?? "") ?? "";
            }

            var p = Convert.ToInt32(GetMember(d, "Pile") ?? 1);
            if (p < 1)
            {
                p = 1;
            }

            index = i;
            data = d;
            name = string.IsNullOrEmpty(n) ? ("#" + i) : n;
            pile = p;
            return true;
        }

        return false;
    }

    private static bool NamedItemNameHit(object data)
    {
        var locked = Convert.ToInt32(GetMember(data, "Locked") ?? 0);
        if (locked != 0)
        {
            return false;
        }

        var kw = _namedItemKeyword ?? "";
        if (string.IsNullOrEmpty(kw))
        {
            return false;
        }

        var name = Convert.ToString(GetMember(data, "Name") ?? "") ?? "";
        var secret = Convert.ToString(GetMember(data, "Secretname") ?? "") ?? "";
        return (!string.IsNullOrEmpty(name) && name.IndexOf(kw, StringComparison.Ordinal) >= 0)
               || (!string.IsNullOrEmpty(secret) && secret.IndexOf(kw, StringComparison.Ordinal) >= 0);
    }

    private static bool SendNamedDrop(string uid, int index, object data, string name, int pile)
    {
        if (!TrySendBatchSellSlot(uid, index))
        {
            return false;
        }

        var id = Convert.ToInt32(GetMember(data, "Id") ?? 0);
        _namedItemPending = true;
        _namedItemPendUid = uid;
        _namedItemPendIndex = index;
        _namedItemPendId = id;
        _namedItemPendName = name;
        _namedItemPendPile = pile;
        _namedItemSentAtMs = NowMs();
        _namedItemNote = "销毁中[" + name + "]×" + pile;
        _namedItemNextAtMs = NowMs() + NamedItemStepMs;
        WriteLog("NamedSell send uid=" + uid + " idx=" + index + " id=" + id
                 + " pile=" + pile + " name=" + name);
        return true;
    }

    /// <summary>跟卖铜钥匙一样：批量出售装备，只带这一格的下标。</summary>
    private static bool TrySendBatchSellSlot(string uid, int index)
    {
        try
        {
            var act = GetManagerInstance("ActivityManager");
            MethodInfo send = null;
            if (act != null)
            {
                foreach (var m in act.GetType().GetMethods(
                             BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (m.Name == "SentMulitOperateItem" && m.GetParameters().Length == 3)
                    {
                        send = m;
                        break;
                    }
                }
            }

            if (act == null || send == null)
            {
                return false;
            }

            var listType = send.GetParameters()[2].ParameterType;
            var list = Activator.CreateInstance(listType) as IList;
            var elem = listType.IsGenericType ? listType.GetGenericArguments()[0] : null;
            var indexProp = elem?.GetProperty("Index");
            if (list == null || elem == null || indexProp == null || !indexProp.CanWrite)
            {
                return false;
            }

            var row = Activator.CreateInstance(elem);
            indexProp.SetValue(row, index, null);
            list.Add(row);
            send.Invoke(act, new object[] { "批量出售装备", uid, list });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("NamedSell EX " + RootMessage(ex));
            return false;
        }
    }

    private static void NamedItemVerifyDrop()
    {
        var still = JunkDropSlotStillPresent(
            _namedItemPendUid, _namedItemPendIndex, _namedItemPendId, _namedItemPendName);
        if (!still)
        {
            _namedItemDone++;
            _namedItemFailStreak = 0;
            _namedItemPending = false;
            _namedItemNote = "已销毁[" + _namedItemPendName + "] 累计" + _namedItemDone;
            WriteLog("NamedSell ok uid=" + _namedItemPendUid + " idx=" + _namedItemPendIndex
                     + " name=" + _namedItemPendName);
            _namedItemNextAtMs = NowMs();
            return;
        }

        _namedItemFailStreak++;
        WriteLog("NamedSell fail#" + _namedItemFailStreak + " uid=" + _namedItemPendUid
                 + " idx=" + _namedItemPendIndex + " name=" + _namedItemPendName);
        if (_namedItemFailStreak >= NamedItemMaxFails)
        {
            _namedItemPending = false;
            StopNamedItem("同一道具销毁失败 " + NamedItemMaxFails + " 次。最后: " + _namedItemPendName);
            return;
        }

        object data;
        string name;
        int pile;
        if (!TryReadNamedSlot(_namedItemPendUid, _namedItemPendIndex, out data, out name, out pile)
            || !SendNamedDrop(_namedItemPendUid, _namedItemPendIndex, data, name, pile))
        {
            _namedItemPending = false;
            StopNamedItem("重试发包失败: " + _namedItemPendName);
        }
    }

    private static bool SendNamedUse(string uid, int index, object data, string name, int pile)
    {
        if (NamedItemConfirmOpen())
        {
            _namedItemPending = true;
            _namedItemPendUid = uid;
            _namedItemPendIndex = index;
            _namedItemPendId = Convert.ToInt32(GetMember(data, "Id") ?? 0);
            _namedItemPendName = name;
            _namedItemPendPile = pile;
            if (_namedItemSentAtMs <= 0)
            {
                _namedItemSentAtMs = NowMs();
            }

            _namedItemNote = "等待确定[" + name + "]";
            _namedItemNextAtMs = NowMs();
            return true;
        }

        var itemMgr = GetManagerInstance("ItemManager");
        if (itemMgr == null)
        {
            return false;
        }

        MethodInfo use = null;
        foreach (var m in itemMgr.GetType().GetMethods(
                     BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (m.Name != "SendUseItem")
            {
                continue;
            }

            var ps = m.GetParameters();
            if (ps.Length >= 4
                && ps[0].ParameterType == typeof(int)
                && ps[3].ParameterType == typeof(string))
            {
                use = m;
                break;
            }
        }

        if (use == null)
        {
            return false;
        }

        var x = 0;
        var y = 0;
        TryGetPlayerXY(out x, out y);
        var psUse = use.GetParameters();
        if (psUse.Length >= 7)
        {
            use.Invoke(itemMgr, new object[] { x, y, index, uid, 0, -1, 1 });
        }
        else
        {
            use.Invoke(itemMgr, new object[] { x, y, index, uid });
        }

        var id = Convert.ToInt32(GetMember(data, "Id") ?? 0);
        _namedItemPending = true;
        _namedItemPendUid = uid;
        _namedItemPendIndex = index;
        _namedItemPendId = id;
        _namedItemPendName = name;
        _namedItemPendPile = pile;
        _namedItemSentAtMs = NowMs();
        _namedItemNote = "使用中[" + name + "]";
        _namedItemNextAtMs = NowMs() + 400;
        WriteLog("NamedUse send uid=" + uid + " idx=" + index + " id=" + id
                 + " pile=" + pile + " name=" + name);
        return true;
    }

    private static void NamedItemVerifyUse(long now)
    {
        if (NamedItemSlotConsumed(_namedItemPendUid, _namedItemPendIndex, _namedItemPendId, _namedItemPendPile))
        {
            _namedItemDone++;
            _namedItemFailStreak = 0;
            _namedItemPending = false;
            _namedItemNote = "已用[" + _namedItemPendName + "] 累计" + _namedItemDone;
            WriteLog("NamedUse ok uid=" + _namedItemPendUid + " idx=" + _namedItemPendIndex
                     + " name=" + _namedItemPendName);
            _namedItemNextAtMs = now;
            return;
        }

        if (NamedItemConfirmOpen() && now - _namedItemConfirmAtMs >= NamedConfirmGapMs)
        {
            if (NamedItemTryConfirm())
            {
                _namedItemConfirmAtMs = now;
                _namedItemSentAtMs = now;
                _namedItemNote = "已点确定[" + _namedItemPendName + "]";
                _namedItemNextAtMs = now + 400;
                return;
            }
        }

        if (now - _namedItemSentAtMs < NamedUseWaitMs)
        {
            _namedItemNextAtMs = now + 200;
            return;
        }

        _namedItemFailStreak++;
        WriteLog("NamedUse fail#" + _namedItemFailStreak + " uid=" + _namedItemPendUid
                 + " idx=" + _namedItemPendIndex + " name=" + _namedItemPendName);
        if (_namedItemFailStreak >= NamedItemMaxFails)
        {
            NamedUseGiveUpUid(now, "失败" + NamedItemMaxFails + "次");
            return;
        }

        _namedItemPending = false;
        object data;
        string name;
        int pile;
        if (!TryReadNamedSlot(_namedItemPendUid, _namedItemPendIndex, out data, out name, out pile))
        {
            _namedItemFailStreak = 0;
            _namedItemNote = "格子已空，继续";
            _namedItemNextAtMs = now;
            return;
        }

        if (!SendNamedUse(_namedItemPendUid, _namedItemPendIndex, data, name, pile))
        {
            NamedUseGiveUpUid(now, "重试发包失败");
        }
    }

    /// <summary>这个角色的 3 次用完了，换下一个人。不因此停掉整队。</summary>
    private static void NamedUseGiveUpUid(long now, string why)
    {
        var who = _namedItemUidIdx + 1;
        var total = _namedItemUids != null ? _namedItemUids.Count : 0;
        WriteLog("NamedUse skip uid=" + _namedItemPendUid + " " + why
                 + " name=" + _namedItemPendName + " " + who + "/" + total);
        _namedItemPending = false;
        _namedItemFailStreak = 0;
        _namedItemUidIdx++;
        _namedItemNote = "角色" + who + "未用成，下一个 "
                         + Math.Min(_namedItemUidIdx + 1, Math.Max(total, 1)) + "/" + total;
        _namedItemNextAtMs = now + NamedItemStepMs;
    }

    private static bool TryReadNamedSlot(string uid, int index, out object data, out string name, out int pile)
    {
        data = null;
        name = "";
        pile = 0;
        var items = GetItemDatasFromUid(uid);
        if (items == null || index < 0 || index >= items.Count)
        {
            return false;
        }

        var item = items[index];
        if (item == null || Convert.ToInt32(GetMember(item, "useFlag") ?? 0) != 1)
        {
            return false;
        }

        data = GetMember(item, "data");
        if (data == null)
        {
            return false;
        }

        name = Convert.ToString(GetMember(data, "Name") ?? "") ?? "";
        if (string.IsNullOrEmpty(name))
        {
            name = "#" + index;
        }

        pile = Convert.ToInt32(GetMember(data, "Pile") ?? 1);
        if (pile < 1)
        {
            pile = 1;
        }

        return true;
    }

    /// <summary>格子空了、换成别的道具，或堆叠变少，都算用掉一次。</summary>
    private static bool NamedItemSlotConsumed(string uid, int index, int expectId, int expectPile)
    {
        try
        {
            var items = GetItemDatasFromUid(uid);
            if (items == null || index < 0 || index >= items.Count)
            {
                return true;
            }

            var item = items[index];
            if (item == null || Convert.ToInt32(GetMember(item, "useFlag") ?? 0) != 1)
            {
                return true;
            }

            var data = GetMember(item, "data");
            if (data == null)
            {
                return true;
            }

            var id = Convert.ToInt32(GetMember(data, "Id") ?? 0);
            if (expectId != 0 && id != expectId)
            {
                return true;
            }

            var pile = Convert.ToInt32(GetMember(data, "Pile") ?? 1);
            if (pile < 1)
            {
                pile = 1;
            }

            return pile < expectPile;
        }
        catch
        {
            return false;
        }
    }

    private static bool NamedItemConfirmOpen()
    {
        if (IsUiPanelLikelyOpen("MessageBoxPanel"))
        {
            return true;
        }

        int value;
        string btn;
        return TryFindNamedConfirmButton(out value, out btn);
    }

    private static bool NamedItemTryConfirm()
    {
        try
        {
            var panel = GetUiPanel("MessageBoxPanel");
            if (panel != null && IsUnityObjectActive(panel))
            {
                var select = Convert.ToInt32(GetMember(panel, "m_selectId") ?? -1);
                if (select < 0)
                {
                    SetMember(panel, "m_selectId", 0);
                }
            }
        }
        catch
        {
            // ignore
        }

        if (TryConfirmMessageBoxPanel())
        {
            WriteLog("NamedUse confirm MessageBox");
            return true;
        }

        int value;
        string btn;
        if (TryFindNamedConfirmButton(out value, out btn))
        {
            var npcMgr = GetManagerInstance("NpcManager");
            var wmdb = npcMgr != null ? GetMember(npcMgr, "wmdb") : null;
            if (wmdb != null && value >= 0 && TrySendWildExWindows(npcMgr, wmdb, value))
            {
                WriteLog("NamedUse confirm " + btn + " v=" + value);
                return true;
            }
        }

        if (TryClickWindowsMessageOkOnly())
        {
            WriteLog("NamedUse confirm window-ok");
            return true;
        }

        return false;
    }

    /// <summary>只认确定/确认/提交。有下一步时也不点下一步。</summary>
    private static bool TryFindNamedConfirmButton(out int value, out string name)
    {
        value = -1;
        name = null;
        try
        {
            var npcMgr = GetManagerInstance("NpcManager");
            var wmdb = npcMgr != null ? GetMember(npcMgr, "wmdb") : null;
            var buttonData = wmdb != null ? GetMember(wmdb, "buttonData") as Array : null;
            if (buttonData == null)
            {
                return false;
            }

            for (var i = 0; i < buttonData.Length && i < 9; i++)
            {
                var btn = buttonData.GetValue(i);
                if (btn == null)
                {
                    continue;
                }

                var n = (Convert.ToString(GetMember(btn, "name") ?? "") ?? "").Trim();
                var v = Convert.ToInt32(GetMember(btn, "value") ?? -1);
                if (v < 0 || !IsDialogueSendName(n))
                {
                    continue;
                }

                value = v;
                name = n;
                return true;
            }
        }
        catch (Exception ex)
        {
            WriteLog("TryFindNamedConfirmButton EX " + RootMessage(ex));
        }

        return false;
    }
}
