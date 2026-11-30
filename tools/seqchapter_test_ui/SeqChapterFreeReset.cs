using System;
using System.Reflection;

/// <summary>
/// 慎用「免费重置」。傻瓜包保留。
/// 对本窗口每个已经加过点的角色发 SendChongZhiBP("重置BP", uid)。
/// 「所需消耗物品」标题本身不是付费。列表里只有道具就点确定。
/// 有钻石、魔币、金币、水晶这类货币需求才点取消，跳过这个人。关不掉付费窗就停下。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const string FreeResetTitle = "免费重置";
    private const long FreeResetWaitMs = 5000;
    private const long FreeResetStepMs = 400;
    private const int FreeResetSend = 0;
    private const int FreeResetWait = 1;

    private static bool _freeResetActive;
    private static string _freeResetNote = "";
    private static System.Collections.Generic.List<string> _freeResetUids;
    private static int _freeResetIndex;
    private static int _freeResetStep;
    private static int _freeResetDone;
    private static int _freeResetPaid;
    private static int _freeResetSkip;
    private static long _freeResetNextMs;
    private static long _freeResetWaitStartMs;
    private static int _freeResetBeforeFree;
    private static int _freeResetBeforeSum;
    private static bool _freeResetConfirmed;
    private static bool _freeResetDismissed;
    private static string _freeResetSeen = "";

    /// <summary>中控免费重置。成功以「已启动」开头。</summary>
    public static string TryStartFreeResetFromControl()
    {
        if (!EnablePrivateFreeReset)
        {
            SetControlResult(false, FreeResetTitle + "未开放");
            return FreeResetTitle + "未开放";
        }

        if (_freeResetActive)
        {
            return FreeResetTitle + "已在运行";
        }

        if (IsInBattleNow())
        {
            SetControlResult(false, "战斗中不能开始");
            return "战斗中不能开始";
        }

        var uids = CollectWindowPlayerUids();
        if (uids.Count == 0)
        {
            SetControlResult(false, "没有角色");
            return "没有角色";
        }

        _freeResetUids = uids;
        _freeResetIndex = 0;
        _freeResetStep = FreeResetSend;
        _freeResetDone = 0;
        _freeResetPaid = 0;
        _freeResetSkip = 0;
        _freeResetNextMs = 0;
        _freeResetWaitStartMs = 0;
        _freeResetConfirmed = false;
        _freeResetDismissed = false;
        _freeResetSeen = "";
        _freeResetActive = true;
        _freeResetNote = "0/" + uids.Count;
        SetControlResult(false, "进行中 " + FreeResetTitle);
        Tip(FreeResetTitle + "：开始");
        WriteLog("free-reset start n=" + uids.Count);
        RefreshScriptRunStatus();
        return "已启动";
    }

    private static void TickFreeReset()
    {
        if (!EnablePrivateFreeReset || !_freeResetActive)
        {
            return;
        }

        try
        {
            var now = NowMs();
            if (_freeResetNextMs > 0 && now < _freeResetNextMs)
            {
                return;
            }

            if (_freeResetUids == null || _freeResetIndex >= _freeResetUids.Count)
            {
                FinishFreeReset(true, null);
                return;
            }

            if (_freeResetStep == FreeResetWait)
            {
                PollFreeReset(now);
            }
            else
            {
                BeginFreeResetPerson();
            }
        }
        catch (Exception ex)
        {
            WriteLog("free-reset tick EX " + RootMessage(ex));
            FinishFreeReset(false, "重置异常");
        }
    }

    private static void BeginFreeResetPerson()
    {
        var uid = _freeResetUids[_freeResetIndex];
        int free;
        int[] cur;
        int level;
        if (!TryReadPlayerPoint(uid, out free, out cur, out level))
        {
            FreeResetNext(false, false, "读不到角色");
            return;
        }

        if (PlayerPointSum(cur) <= 0)
        {
            FreeResetNext(false, false, null);
            return;
        }

        _freeResetBeforeFree = free;
        _freeResetBeforeSum = PlayerPointSum(cur);
        _freeResetConfirmed = false;
        _freeResetDismissed = false;
        _freeResetSeen = "";
        if (!SendPlayerBpReset(uid))
        {
            FreeResetNext(false, false, "重置没发出");
            return;
        }

        _freeResetStep = FreeResetWait;
        _freeResetWaitStartMs = NowMs();
        _freeResetNote = "重置 " + (_freeResetIndex + 1) + "/" + _freeResetUids.Count;
        SetControlResult(false, "进行中 " + _freeResetNote);
        WriteLog("free-reset send uid尾" + TailUid(uid) + " sum=" + _freeResetBeforeSum);
    }

    private static void PollFreeReset(long now)
    {
        var uid = _freeResetUids[_freeResetIndex];
        int free;
        int[] cur;
        int level;
        if (TryReadPlayerPoint(uid, out free, out cur, out level))
        {
            var sum = PlayerPointSum(cur);
            if (free > _freeResetBeforeFree || sum < _freeResetBeforeSum)
            {
                _freeResetDone++;
                WriteLog("free-reset ok uid尾" + TailUid(uid) + " free=" + free + " sum=" + sum);
                _freeResetNextMs = now + FreeResetStepMs;
                FreeResetNext(false, false, null);
                return;
            }
        }

        var text = ReadResetDialogText();
        var kind = ClassifyResetDialog(text);
        if (kind == 2)
        {
            if (!_freeResetDismissed && TryDismissPaidResetDialog())
            {
                _freeResetDismissed = true;
                WriteLog("free-reset dismiss " + TrimResetDialog(text));
                return;
            }

            if (now - _freeResetWaitStartMs >= FreeResetWaitMs)
            {
                WriteLog("free-reset paid stuck " + TrimResetDialog(text));
                FinishFreeReset(false, "付费弹窗关不掉，已停下");
            }

            return;
        }

        if (_freeResetDismissed && string.IsNullOrEmpty(text))
        {
            _freeResetPaid++;
            var who = PlayerLabel(uid);
            Tip(FreeResetTitle + "失败：" + who + " 要付费");
            WriteLog("free-reset paid uid尾" + TailUid(uid));
            _freeResetNextMs = now + FreeResetStepMs;
            FreeResetNext(false, false, null);
            return;
        }

        if (!_freeResetConfirmed && kind == 1)
        {
            if (TryConfirmFreeResetBox())
            {
                _freeResetConfirmed = true;
                WriteLog("free-reset confirm " + TrimResetDialog(text));
            }
        }

        if (now - _freeResetWaitStartMs < FreeResetWaitMs)
        {
            return;
        }

        _freeResetSkip++;
        WriteLog("free-reset timeout uid尾" + TailUid(uid) + " " + TrimResetDialog(text));
        _freeResetNextMs = now + FreeResetStepMs;
        FreeResetNext(false, false, null);
    }

    private static void FreeResetNext(bool countPaid, bool countSkip, string why)
    {
        if (countPaid)
        {
            _freeResetPaid++;
        }

        if (countSkip)
        {
            _freeResetSkip++;
        }

        if (!string.IsNullOrEmpty(why))
        {
            var uid = _freeResetUids != null && _freeResetIndex < _freeResetUids.Count
                ? _freeResetUids[_freeResetIndex]
                : "";
            WriteLog("free-reset skip uid尾" + TailUid(uid) + " " + why);
            _freeResetSkip++;
        }

        _freeResetIndex++;
        _freeResetStep = FreeResetSend;
        _freeResetNote = Math.Min(_freeResetIndex, _freeResetUids.Count) + "/" + _freeResetUids.Count;
        if (_freeResetIndex >= _freeResetUids.Count)
        {
            FinishFreeReset(true, null);
        }
    }

    private static void FinishFreeReset(bool ok, string failNote)
    {
        var note = failNote;
        if (string.IsNullOrEmpty(note))
        {
            note = "已重置" + _freeResetDone + "人";
            if (_freeResetPaid > 0)
            {
                note += " 付费失败" + _freeResetPaid;
            }

            if (_freeResetSkip > 0)
            {
                note += " 未重置" + _freeResetSkip;
            }

            ok = _freeResetPaid == 0 && (_freeResetDone > 0 || _freeResetSkip > 0);
        }

        _freeResetActive = false;
        _freeResetNote = note;
        _freeResetUids = null;
        SetControlResult(ok, note);
        Tip((ok ? FreeResetTitle + "：" : FreeResetTitle + "失败：") + note);
        WriteLog("free-reset stop ok=" + ok + " " + note);
        RefreshScriptRunStatus();
    }

    private static bool SendPlayerBpReset(string uid)
    {
        try
        {
            var roleMgr = GetManagerInstance("RoleManager");
            var send = roleMgr?.GetType().GetMethod(
                "SendChongZhiBP",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(string) },
                null);
            if (send == null)
            {
                return false;
            }

            send.Invoke(roleMgr, new object[] { "重置BP", uid });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("free-reset send EX " + RootMessage(ex));
            return false;
        }
    }

    private static string ReadResetDialogText()
    {
        var parts = new System.Collections.Generic.List<string>();
        try
        {
            if (IsUiPanelLikelyOpen("UI_WindowsMessage"))
            {
                var panel = FindExistingUiByType("UI_WindowsMessage", "FindUIPanelByType");
                var label = GetMember(panel, "m_Txt_Content");
                var text = Convert.ToString(GetProp(label, "text") ?? GetMember(label, "text") ?? "") ?? "";
                if (string.IsNullOrEmpty(text))
                {
                    text = Gem6ReadWmdbData();
                }

                if (!string.IsNullOrEmpty(text))
                {
                    parts.Add(text);
                }
            }

            if (IsUiPanelLikelyOpen("MessageBoxPanel"))
            {
                var box = FindExistingUiByType("MessageBoxPanel", "FindUIPanelByType");
                var text = Gem6ReadMessageBoxText(box);
                if (!string.IsNullOrEmpty(text))
                {
                    parts.Add(text);
                }
            }
        }
        catch
        {
            // ignore
        }

        return string.Join(" ", parts.ToArray());
    }

    /// <summary>1 免费可确定，2 要货币，0 还没看清。</summary>
    private static int ClassifyResetDialog(string text)
    {
        var detail = DescribeResetConsume();
        if (!string.IsNullOrEmpty(detail))
        {
            text = (text ?? "") + " " + detail;
            if (detail != _freeResetSeen)
            {
                _freeResetSeen = detail;
                WriteLog("free-reset box " + TrimResetDialog(text));
            }
        }

        var paid = ResetDialogHasCurrency(text) || detail.IndexOf("货币", StringComparison.Ordinal) >= 0;
        var item = detail.IndexOf("道具", StringComparison.Ordinal) >= 0;
        var freeWord = !string.IsNullOrEmpty(text) && text.IndexOf("免费", StringComparison.Ordinal) >= 0;
        if (paid)
        {
            return 2;
        }

        if (item || freeWord)
        {
            return 1;
        }

        return 0;
    }

    private static string DescribeResetConsume()
    {
        try
        {
            if (!IsUiPanelLikelyOpen("MessageBoxPanel"))
            {
                return "";
            }

            var box = FindExistingUiByType("MessageBoxPanel", "FindUIPanelByType");
            var sever = GetMember(box, "m_SeverInfo");
            var raw = GetProp(sever, "Info") ?? GetMember(sever, "Info");
            var info = raw as System.Collections.IList;
            if (info == null && raw is System.Collections.IEnumerable rows)
            {
                var list = new System.Collections.Generic.List<object>();
                foreach (var row in rows)
                {
                    list.Add(row);
                }

                info = list;
            }

            if (info == null || info.Count == 0)
            {
                return "";
            }

            var parts = new System.Collections.Generic.List<string>();
            for (var i = 0; i < info.Count; i++)
            {
                var row = info[i];
                if (row == null)
                {
                    continue;
                }

                var itemType = Convert.ToInt32(GetProp(row, "ItemType") ?? GetMember(row, "ItemType") ?? 0);
                var need = Convert.ToInt32(GetProp(row, "Need") ?? GetMember(row, "Need") ?? 0);
                var nums = Convert.ToInt32(GetProp(row, "Nums") ?? GetMember(row, "Nums") ?? 0);
                var item = GetProp(row, "Item") ?? GetMember(row, "Item");
                var name = Convert.ToString(GetProp(item, "Name") ?? GetMember(item, "Name") ?? "") ?? "";
                if (itemType == 1 && need > 0)
                {
                    parts.Add("货币" + need);
                }
                else if (itemType == 2)
                {
                    parts.Add("道具" + name + " " + need + "/" + nums);
                }
                else if (ResetDialogHasCurrency(name))
                {
                    parts.Add("货币" + name);
                }
            }

            return string.Join(" ", parts.ToArray());
        }
        catch (Exception ex)
        {
            WriteLog("free-reset box EX " + RootMessage(ex));
            return "";
        }
    }

    private static bool ResetDialogHasCurrency(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        return text.IndexOf("钻石", StringComparison.Ordinal) >= 0
               || text.IndexOf("魔币", StringComparison.Ordinal) >= 0
               || text.IndexOf("金币", StringComparison.Ordinal) >= 0
               || text.IndexOf("水晶", StringComparison.Ordinal) >= 0;
    }

    private static bool TryConfirmFreeResetBox()
    {
        try
        {
            if (IsUiPanelLikelyOpen("MessageBoxPanel"))
            {
                var box = FindExistingUiByType("MessageBoxPanel", "FindUIPanelByType");
                if (Convert.ToInt32(GetMember(box, "m_selectId") ?? -1) < 0)
                {
                    SetMember(box, "m_selectId", 0);
                }
            }
        }
        catch
        {
            // 选中项读不到就直接点确定
        }

        return TryConfirmMessageBoxPanel() || TryClickWindowsMessageOkOnly();
    }

    private static bool TryDismissPaidResetDialog()
    {
        try
        {
            if (IsUiPanelLikelyOpen("MessageBoxPanel"))
            {
                var box = FindExistingUiByType("MessageBoxPanel", "FindUIPanelByType");
                var cancel = GetMember(box, "m_Btn_Cancel");
                if (cancel != null && IsUnityObjectActive(cancel) && InvokeButtonClick(cancel))
                {
                    return true;
                }

                var close = GetMember(box, "m_Btn_CloseEx");
                if (close != null && IsUnityObjectActive(close) && InvokeButtonClick(close))
                {
                    return true;
                }
            }

            if (!IsUiPanelLikelyOpen("UI_WindowsMessage"))
            {
                return false;
            }

            var panel = FindExistingUiByType("UI_WindowsMessage", "FindUIPanelByType");
            string[] names =
            {
                "m_Btn_Commond1", "m_Btn_Commond2", "m_Btn_Commond3", "m_Btn_Commond4",
                "m_Btn_Commond5", "m_Btn_Commond6", "m_Btn_Commond7", "m_Btn_Commond8",
                "m_Btn_Commond9"
            };
            foreach (var fieldName in names)
            {
                var btn = GetMember(panel, fieldName);
                if (btn == null || !IsUnityObjectActive(btn))
                {
                    continue;
                }

                var title = GetCustomButtonTitle(btn) ?? "";
                if (title.IndexOf("取消", StringComparison.Ordinal) < 0)
                {
                    continue;
                }

                return InvokeButtonClick(btn);
            }
        }
        catch (Exception ex)
        {
            WriteLog("free-reset dismiss EX " + RootMessage(ex));
        }

        return false;
    }

    private static string TrimResetDialog(string text)
    {
        text = (text ?? "").Replace("\r", " ").Replace("\n", " ");
        if (text.Length > 80)
        {
            return text.Substring(0, 80);
        }

        return text;
    }
}
