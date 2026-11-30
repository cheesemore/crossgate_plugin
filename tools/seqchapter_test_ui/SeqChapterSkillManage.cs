using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

/// <summary>
/// 中控「技能管理」。人物远程学习，以及按多控顺序把每个角色的 VIP 技能抄到对应角色。
/// 学习包跟角色技能页点「学习技能」一样。服务器接着弹出费用窗口，选金币并点确定后才扣钱、才学会。
/// </summary>
public static partial class SeqChapterTestUi
{
    public static string TryListRoleSkillsFromControl()
    {
        var uids = CollectMultiPanelUids();
        if (uids.Count == 0)
        {
            return "没有角色";
        }

        var mgr = GetManagerInstance("SkillManager");
        var method = mgr?.GetType().GetMethod(
            "GetSkillLvConfigsByJobId",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (mgr == null || method == null)
        {
            return "读技能表失败";
        }

        var learnedCount = new Dictionary<int, int>();
        var all = new HashSet<int>();
        try
        {
            var ps = method.GetParameters();
            foreach (var uid in uids)
            {
                foreach (var id in ReadLearnedSkillIds(uid))
                {
                    all.Add(id);
                    learnedCount[id] = (learnedCount.ContainsKey(id) ? learnedCount[id] : 0) + 1;
                }

                var job = 0;
                var player = GetPlayer(uid);
                if (player != null)
                {
                    job = Convert.ToInt32(GetMember(player, "Job") ?? 0);
                }

                var high = Activator.CreateInstance(ps[1].ParameterType.GetElementType());
                var low = Activator.CreateInstance(ps[2].ParameterType.GetElementType());
                var args = new object[] { job, high, low };
                method.Invoke(mgr, args);
                CollectJobSkillIds(args[1] as IEnumerable, all);
                CollectJobSkillIds(args[2] as IEnumerable, all);
            }
        }
        catch (Exception ex)
        {
            WriteLog("skill-list EX: " + RootMessage(ex));
            return "读技能表失败";
        }

        if (all.Count == 0)
        {
            return "已列出";
        }

        var total = uids.Count;
        var rows = new List<string>();
        foreach (var id in all)
        {
            if (id <= 0)
            {
                continue;
            }

            var known = learnedCount.ContainsKey(id) ? learnedCount[id] : 0;
            var name = SkillName(id).Replace("\t", " ").Replace("\n", " ");
            rows.Add(id + "\t" + name + "\t" + known + "\t" + total);
        }

        rows.Sort(CompareSkillRows);
        return "已列出\n" + string.Join("\n", rows);
    }

    private const int SkillFeeWaitPanelMs = 5000;
    private const int SkillFeeWaitLearnMs = 4000;

    private static bool _skillLearnActive;
    private static readonly List<string> _skillLearnUids = new List<string>();
    private static readonly List<int> _skillLearnIds = new List<int>();
    private static int _skillLearnIndex;
    private static int _skillLearnStep;
    private static bool _skillLearnFeePicked;
    private static int _skillLearnOk;
    private static int _skillLearnKnown;
    private static int _skillLearnFail;
    private static StringBuilder _skillLearnDetail = new StringBuilder();
    private static string _skillLearnNote = "";
    private static string _skillLearnWho = "";
    private static long _skillLearnSinceMs;

    /// <summary>who=all 本窗口每个在线角色；who=captain 只有本窗口能控制的队长。发出学习包后点费用窗口确定，技能栏出现才算学会。</summary>
    public static string TryLearnRoleSkillsFromControl(string skillIds, string who)
    {
        var ids = ParseIdList(skillIds);
        if (ids.Count == 0)
        {
            return "没有选择技能";
        }

        if (IsInBattleNow())
        {
            SetControlResult(false, "战斗中不能学技能");
            return "战斗中不能学技能";
        }

        List<string> uids;
        if (string.Equals(who, "captain", StringComparison.OrdinalIgnoreCase))
        {
            var cap = GetCaptainUid() ?? "";
            var mine = CollectTeamOrMultiUids();
            if (string.IsNullOrEmpty(cap) || !mine.Contains(cap))
            {
                SetControlResult(true, "已学 跳过 不是队长");
                return "已学 跳过 不是队长";
            }

            uids = new List<string> { cap };
        }
        else
        {
            uids = CollectTeamOrMultiUids();
        }

        if (uids == null || uids.Count == 0)
        {
            SetControlResult(false, "已学 没有角色");
            return "已学 没有角色";
        }

        _skillLearnActive = false;
        _skillLearnUids.Clear();
        _skillLearnIds.Clear();
        _skillLearnKnown = 0;
        foreach (var uid in uids)
        {
            var learned = ReadLearnedSkillIds(uid);
            foreach (var skillId in ids)
            {
                if (learned.Contains(skillId))
                {
                    _skillLearnKnown++;
                    continue;
                }

                _skillLearnUids.Add(uid);
                _skillLearnIds.Add(skillId);
            }
        }

        if (_skillLearnUids.Count == 0)
        {
            var done = "已学 学会0 已会" + _skillLearnKnown + " 失败0";
            SetControlResult(true, done);
            Tip(done.Substring(3));
            return done;
        }

        _skillLearnIndex = 0;
        _skillLearnStep = 0;
        _skillLearnFeePicked = false;
        _skillLearnOk = 0;
        _skillLearnFail = 0;
        _skillLearnDetail = new StringBuilder();
        _skillLearnWho = who ?? "";
        _skillLearnSinceMs = NowMs();
        _skillLearnNote = "准备学 " + _skillLearnUids.Count + " 个";
        _skillLearnActive = true;
        SetControlResult(false, "进行中 " + _skillLearnNote);
        WriteLog("skill-learn start who=" + _skillLearnWho + " n=" + _skillLearnUids.Count
                 + " known=" + _skillLearnKnown);
        return "已启动";
    }

    /// <summary>按多控列表顺序读每个角色的人物 VIP。有人还没缓存时先请求，返回「已请求」。</summary>
    public static string TryReadVipSkillsFromControl()
    {
        var uids = CollectMultiPanelUids();
        if (uids.Count == 0)
        {
            return "没有角色";
        }

        try
        {
            var mgr = GetManagerInstance("BattleAutoSkillManager");
            if (mgr == null)
            {
                return "读VIP失败";
            }

            var getList = FindMethod(mgr.GetType(), "GetSortedSkillDataByUid", 2);
            var getSw = FindMethod(mgr.GetType(), "GetAutoSkillSwitch", 2);
            if (getList == null || getSw == null)
            {
                return "读VIP失败";
            }

            var data = new List<string>();
            var plan = new List<string>();
            var missing = false;
            for (var i = 0; i < uids.Count; i++)
            {
                var uid = uids[i];
                var player = getList.Invoke(mgr, new object[] { uid, uid }) as IList;
                if (player == null)
                {
                    RequestAutoSkill(uid);
                    missing = true;
                    continue;
                }

                var pflg = Convert.ToInt32(getSw.Invoke(mgr, new object[] { uid, 0 }) ?? 0);
                var skills = FormatAutoSkills(player, true);
                var name = PlayerLabel(uid).Replace("\t", " ").Replace("\n", " ");
                data.Add(i + "\t" + name + "\t" + pflg + "\t" + skills);
                plan.Add((i + 1) + " " + name);
                plan.Add(DescribeVipPlan(pflg, skills));
            }

            if (missing || data.Count == 0)
            {
                return "已请求";
            }

            var payload = string.Join("\n", data);
            var text = string.Join("\n", plan);
            WriteLog("vip-read " + payload.Replace("\n", " | "));
            WriteLog("vip-plan " + text.Replace("\n", " | "));
            return "已读取\nDATA\n" + payload + "\nPLAN\n" + text;
        }
        catch (Exception ex)
        {
            WriteLog("vip-read EX: " + RootMessage(ex));
            return "读VIP失败";
        }
    }

    /// <summary>
    /// 按多控列表顺序，把模板第 N 个角色的人物 VIP 写到本窗口第 N 个角色。
    /// 人物开关和人物技能跟对应角色一致。宠物技能保持目标原来的，宠物 VIP 关掉。不学技能。
    /// </summary>
    public static string TryApplyVipSkillsFromControl(string payload)
    {
        var slots = ParseVipSlots(payload);
        if (slots.Count == 0)
        {
            return "VIP内容无效";
        }

        var uids = CollectMultiPanelUids();
        if (uids.Count == 0)
        {
            return "已设置 没有角色";
        }

        var ok = 0;
        var failed = 0;
        var detail = new StringBuilder();
        var count = slots.Count < uids.Count ? slots.Count : uids.Count;
        for (var i = 0; i < count; i++)
        {
            var uid = uids[i];
            string why;
            string note;
            if (!TryApplyVipPayload(uid, slots[i], out why, out note))
            {
                failed++;
                detail.Append('\n').Append((i + 1) + " ").Append(PlayerLabel(uid)).Append(" 失败 ").Append(why);
                continue;
            }

            ok++;
            detail.Append('\n').Append((i + 1) + " ").Append(PlayerLabel(uid));
            if (!string.IsNullOrEmpty(note))
            {
                detail.Append(" ").Append(note);
            }
        }

        if (uids.Count > slots.Count)
        {
            detail.Append('\n').Append("多出 ").Append(uids.Count - slots.Count).Append(" 个角色未改");
        }

        var summary = "已设置 成功" + ok + " 失败" + failed;
        Tip("VIP技能 " + summary.Substring(4));
        WriteLog("vip-apply " + summary);
        return summary + detail;
    }

    private static void AppendSkillRows(IEnumerable list, HashSet<int> learned, HashSet<int> seen, List<string> rows)
    {
        if (list == null)
        {
            return;
        }

        foreach (var item in list)
        {
            if (item == null)
            {
                continue;
            }

            var id = Convert.ToInt32(GetMember(item, "SKILLLVSKILLID") ?? 0);
            if (id <= 0 || !seen.Add(id))
            {
                continue;
            }

            var name = SkillName(id).Replace("\t", " ").Replace("\n", " ");
            rows.Add(id + "\t" + name + "\t" + (learned.Contains(id) ? "1" : "0"));
        }
    }

    private static bool TrySendRemoteLearn(string uid, int skillId, out string why)
    {
        why = "";
        try
        {
            var mgr = GetManagerInstance("SkillManager");
            var send = mgr?.GetType().GetMethod(
                "SendRemoteLearnSkill",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (mgr == null || send == null)
            {
                why = "没有学习接口";
                return false;
            }

            send.Invoke(mgr, new object[] { "人物远程学习技能", skillId, uid, -1, -1 });
            return true;
        }
        catch (Exception ex)
        {
            why = RootMessage(ex);
            WriteLog("skill-learn EX uid尾" + TailUid(uid) + " id=" + skillId + " " + why);
            return false;
        }
    }

    private static void TickSkillLearn()
    {
        if (!_skillLearnActive)
        {
            return;
        }

        try
        {
            if (IsInBattleNow())
            {
                _skillLearnSinceMs = NowMs();
                NoteSkillLearn("战斗中暂停");
                return;
            }

            if (_skillLearnIndex >= _skillLearnUids.Count)
            {
                FinishSkillLearn();
                return;
            }

            var uid = _skillLearnUids[_skillLearnIndex];
            var skillId = _skillLearnIds[_skillLearnIndex];
            if (ReadLearnedSkillIds(uid).Contains(skillId))
            {
                if (_skillLearnStep == 0)
                {
                    _skillLearnKnown++;
                }
                else
                {
                    _skillLearnOk++;
                }

                CloseSkillFeePanel();
                NextSkillLearnJob();
                return;
            }

            if (_skillLearnStep == 0)
            {
                string why;
                if (!TrySendRemoteLearn(uid, skillId, out why))
                {
                    FailSkillLearnJob(uid, skillId, why);
                    return;
                }

                _skillLearnStep = 1;
                _skillLearnFeePicked = false;
                _skillLearnSinceMs = NowMs();
                NoteSkillLearn(PlayerLabel(uid) + " " + SkillName(skillId) + " 等费用窗口");
                return;
            }

            var panel = FindSkillFeePanel();
            if (panel != null)
            {
                if (_skillLearnStep >= 3)
                {
                    if (NowMs() - _skillLearnSinceMs >= SkillFeeWaitLearnMs)
                    {
                        CloseSkillFeePanel();
                        FailSkillLearnJob(uid, skillId, "确定后没学会");
                    }

                    return;
                }

                if (NowMs() - _skillLearnSinceMs >= SkillFeeWaitPanelMs)
                {
                    CloseSkillFeePanel();
                    FailSkillLearnJob(uid, skillId, "点确定失败");
                    return;
                }

                if (!_skillLearnFeePicked)
                {
                    if (TryPickSkillFee(panel))
                    {
                        _skillLearnFeePicked = true;
                    }

                    return;
                }

                if (TryConfirmSkillFee(panel))
                {
                    _skillLearnStep = 3;
                    _skillLearnSinceMs = NowMs();
                    NoteSkillLearn(PlayerLabel(uid) + " " + SkillName(skillId) + " 已点确定");
                }

                return;
            }

            if (_skillLearnStep < 3 && TryConfirmSkillLearnBox())
            {
                _skillLearnStep = 3;
                _skillLearnSinceMs = NowMs();
                NoteSkillLearn(PlayerLabel(uid) + " " + SkillName(skillId) + " 已点确定");
                return;
            }

            if (_skillLearnStep < 3 && TryClickWindowsMessageOkOnly())
            {
                WriteLog("skill-learn click windows 确定");
                _skillLearnStep = 3;
                _skillLearnSinceMs = NowMs();
                NoteSkillLearn(PlayerLabel(uid) + " " + SkillName(skillId) + " 已点确定");
                return;
            }

            var wait = _skillLearnStep >= 3 ? SkillFeeWaitLearnMs : SkillFeeWaitPanelMs;
            if (NowMs() - _skillLearnSinceMs >= wait)
            {
                if (_skillLearnStep < 3)
                {
                    WriteLog("skill-learn no fee open=" + SkillFeeOpenSnapshot());
                }

                FailSkillLearnJob(uid, skillId, _skillLearnStep >= 3 ? "确定后没学会" : "没有费用窗口");
            }
        }
        catch (Exception ex)
        {
            WriteLog("skill-learn tick EX " + RootMessage(ex));
            if (_skillLearnActive && _skillLearnIndex < _skillLearnUids.Count)
            {
                FailSkillLearnJob(
                    _skillLearnUids[_skillLearnIndex],
                    _skillLearnIds[_skillLearnIndex],
                    RootMessage(ex));
            }
        }
    }

    private static void NoteSkillLearn(string note)
    {
        if (_skillLearnNote == note)
        {
            return;
        }

        _skillLearnNote = note ?? "";
        SetControlResult(false, "进行中 " + _skillLearnNote);
    }

    private static void NextSkillLearnJob()
    {
        _skillLearnIndex++;
        _skillLearnStep = 0;
        _skillLearnFeePicked = false;
        _skillLearnSinceMs = NowMs();
        if (_skillLearnIndex >= _skillLearnUids.Count)
        {
            FinishSkillLearn();
        }
    }

    private static void FailSkillLearnJob(string uid, int skillId, string why)
    {
        _skillLearnFail++;
        _skillLearnDetail.Append('\n').Append(PlayerLabel(uid)).Append(" 失败 ")
            .Append(SkillName(skillId)).Append(" ").Append(why ?? "");
        WriteLog("skill-learn fail uid尾" + TailUid(uid) + " id=" + skillId + " " + (why ?? ""));
        CloseSkillFeePanel();
        NextSkillLearnJob();
    }

    private static void FinishSkillLearn()
    {
        if (!_skillLearnActive)
        {
            return;
        }

        _skillLearnActive = false;
        CloseSkillFeePanel();
        var summary = "已学 学会" + _skillLearnOk + " 已会" + _skillLearnKnown + " 失败" + _skillLearnFail;
        var text = summary + (_skillLearnDetail == null ? "" : _skillLearnDetail.ToString());
        SetControlResult(_skillLearnFail == 0, text);
        Tip(summary.Substring(3));
        WriteLog("skill-learn who=" + _skillLearnWho + " " + summary);
    }

    private static object FindSkillFeePanel()
    {
        var panel = FindExistingUiByType("UseCurrencyTipsPanel", "FindUIPanelByType");
        if (panel == null || !IsUnityObjectActive(panel))
        {
            return null;
        }

        return panel;
    }

    private static bool TryPickSkillFee(object panel)
    {
        var tip = GetMember(panel, "mTipData");
        var gold = Convert.ToInt64(GetMember(tip, "money1Num") ?? GetProp(tip, "money1Num") ?? 0);
        var coin = Convert.ToInt64(GetMember(tip, "money2Num") ?? GetProp(tip, "money2Num") ?? 0);
        var index = gold > 0 || coin <= 0 ? 0 : 1;
        var method = panel.GetType().GetMethod(
            "OnClickMoneyBtnCallback",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (method == null)
        {
            return false;
        }

        method.Invoke(panel, new object[] { index });
        WriteLog("skill-learn fee pick " + (index == 0 ? "金币" : "魔币")
                 + " gold=" + gold + " coin=" + coin);
        return true;
    }

    private static bool TryConfirmSkillFee(object panel)
    {
        var method = panel.GetType().GetMethod(
            "OnClcikConfirmCallback",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (method == null)
        {
            return false;
        }

        method.Invoke(panel, null);
        return true;
    }

    private static void CloseSkillFeePanel()
    {
        var panel = FindSkillFeePanel();
        if (panel == null)
        {
            return;
        }

        try
        {
            var close = panel.GetType().GetMethod(
                "Close",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            close?.Invoke(panel, null);
        }
        catch (Exception ex)
        {
            WriteLog("skill-learn close fee EX " + RootMessage(ex));
        }
    }

    private static bool TryConfirmSkillLearnBox()
    {
        var panel = GetUiPanel("MessageBoxPanel");
        if (panel == null || !IsUnityObjectActive(panel))
        {
            return false;
        }

        var text = Gem6ReadMessageBoxText(panel) ?? "";
        WriteLog("skill-learn click box " + text.Replace("\n", " "));
        return TryConfirmMessageBoxPanel();
    }

    private static string SkillFeeOpenSnapshot()
    {
        var names = new[]
        {
            "UseCurrencyTipsPanel", "MessageBoxPanel", "UI_WindowsMessage",
            "SkillLearnPanel", "PlayerLearnSkillPanel"
        };
        var open = new List<string>();
        for (var i = 0; i < names.Length; i++)
        {
            var panel = FindExistingUiByType(names[i], "FindUIPanelByType");
            if (panel != null && IsUnityObjectActive(panel))
            {
                open.Add(names[i]);
            }
        }

        return open.Count == 0 ? "无" : string.Join(",", open);
    }

    private static int CompareSkillRows(string a, string b)
    {
        var aa = (a ?? "").Split('\t');
        var bb = (b ?? "").Split('\t');
        var knownA = aa.Length > 2 ? FirstInt(aa[2]) : 0;
        var knownB = bb.Length > 2 ? FirstInt(bb[2]) : 0;
        var totalA = aa.Length > 3 ? FirstInt(aa[3]) : 1;
        var totalB = bb.Length > 3 ? FirstInt(bb[3]) : 1;
        var fullA = totalA > 0 && knownA >= totalA ? 0 : 1;
        var fullB = totalB > 0 && knownB >= totalB ? 0 : 1;
        var order = fullA.CompareTo(fullB);
        if (order != 0)
        {
            return order;
        }

        order = knownB.CompareTo(knownA);
        if (order != 0)
        {
            return order;
        }

        var nameA = aa.Length > 1 ? aa[1] : "";
        var nameB = bb.Length > 1 ? bb[1] : "";
        return string.Compare(nameA, nameB, StringComparison.Ordinal);
    }

    private static void CollectJobSkillIds(IEnumerable list, HashSet<int> all)
    {
        if (list == null || all == null)
        {
            return;
        }

        foreach (var item in list)
        {
            if (item == null)
            {
                continue;
            }

            var id = Convert.ToInt32(GetMember(item, "SKILLLVSKILLID") ?? 0);
            if (id > 0)
            {
                all.Add(id);
            }
        }
    }

    /// <summary>跟多控头像同一顺序：在线且未离线的在前，再按创建时间。</summary>
    private static List<string> CollectMultiPanelUids()
    {
        var ordered = new List<string>();
        try
        {
            var teamMgr = GetManagerInstance("TeamManager");
            var players = GetMember(GetMember(teamMgr, "MultiInfo"), "Players") as IList;
            var packed = new List<int[]>();
            var uids = new List<string>();
            if (players != null)
            {
                foreach (var p in players)
                {
                    if (p == null)
                    {
                        continue;
                    }

                    var uid = Convert.ToString(GetMember(p, "Uid") ?? "");
                    var online = Convert.ToInt32(GetMember(p, "Online") ?? 0);
                    if (string.IsNullOrEmpty(uid) || online < 1 || uids.Contains(uid))
                    {
                        continue;
                    }

                    var offline = Convert.ToInt32(GetMember(p, "Offline") ?? 0);
                    var create = Convert.ToInt32(GetMember(p, "CreateTime") ?? 0);
                    var front = online > 0 && offline == 0 ? 0 : 1;
                    uids.Add(uid);
                    packed.Add(new[] { front, create, uids.Count - 1 });
                }
            }

            packed.Sort(delegate(int[] a, int[] b)
            {
                var front = a[0].CompareTo(b[0]);
                return front != 0 ? front : a[1].CompareTo(b[1]);
            });
            foreach (var item in packed)
            {
                ordered.Add(uids[item[2]]);
            }
        }
        catch (Exception ex)
        {
            WriteLog("multi-order EX: " + RootMessage(ex));
        }

        if (ordered.Count == 0)
        {
            var main = Convert.ToString(GetStaticMember("PlayerDataHolder", "MainPlayerUid") ?? "") ?? "";
            if (!string.IsNullOrEmpty(main))
            {
                ordered.Add(main);
            }
        }

        return ordered;
    }

    private static List<string> ParseVipSlots(string payload)
    {
        var indexed = new List<KeyValuePair<int, string>>();
        var next = 0;
        foreach (var raw in (payload ?? "").Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line == "DATA" || line == "PLAN")
            {
                continue;
            }

            if (line.StartsWith("pflg=", StringComparison.Ordinal))
            {
                indexed.Add(new KeyValuePair<int, string>(next, line));
                next++;
                continue;
            }

            var bits = line.Split('\t');
            if (bits.Length < 4)
            {
                continue;
            }

            var index = FirstInt(bits[0]);
            var pflg = FirstInt(bits[2]);
            indexed.Add(new KeyValuePair<int, string>(index, "pflg=" + pflg + ";eflg=0;skills=" + bits[3]));
        }

        indexed.Sort(delegate(KeyValuePair<int, string> a, KeyValuePair<int, string> b)
        {
            return a.Key.CompareTo(b.Key);
        });
        var slots = new List<string>();
        foreach (var item in indexed)
        {
            slots.Add(item.Value);
        }

        return slots;
    }

    private static string DescribeVipPlan(int pflg, string skills)
    {
        var lines = new List<string>();
        lines.Add("人物开关 " + (pflg != 0 ? "开" : "关"));
        lines.Add("宠物VIP 关");
        var playerLines = DescribeVipSkillLines(skills, true);
        lines.Add(playerLines.Count == 0 ? "人物技能 无" : "人物技能");
        lines.AddRange(playerLines);
        return string.Join("\n", lines);
    }

    private static List<string> DescribeVipSkillLines(string packed, bool player)
    {
        var lines = new List<string>();
        foreach (var part in SplitBars(packed))
        {
            var bits = part.Split(',');
            if (bits.Length < 5)
            {
                continue;
            }

            var skillId = FirstInt(bits[0]);
            if (skillId <= 0)
            {
                continue;
            }

            var useLevel = FirstInt(bits[1]);
            var level = useLevel <= 0 ? "等级最高" : ("等级" + useLevel);
            var text = SkillName(skillId) + " " + level + " 优先" + FirstInt(bits[2]);
            var cond = DescribeVipCondition(skillId, FirstInt(bits[3]));
            if (!string.IsNullOrEmpty(cond))
            {
                text += " " + cond;
            }

            lines.Add((player ? "  " : "  ") + text);
        }

        return lines;
    }

    private static string DescribeVipCondition(int skillId, int cond1)
    {
        var kind = ReadVipSkillAutoType(skillId);
        if (kind == 2 || kind == 3)
        {
            return "敌人数量大于" + (cond1 <= 0 ? "最高" : cond1.ToString());
        }

        if (kind == 4)
        {
            return "敌人剩余魔力大于" + (cond1 <= 0 ? "最高" : cond1 + "%");
        }

        if (kind == 5)
        {
            return "自身血量低于" + (cond1 <= 0 ? "最高" : cond1 + "%");
        }

        if (kind == 6 || kind == 7)
        {
            return "队友平均血量低于" + (cond1 <= 0 ? "最高" : cond1 + "%");
        }

        if (kind == 8 || kind == 9 || kind == 10 || kind == 14)
        {
            return "友方血量低于" + (cond1 <= 0 ? "最高" : cond1 + "%");
        }

        if (kind == 11)
        {
            return "不存在当前技能效果";
        }

        if (kind == 12)
        {
            return "友方存在异常状态";
        }

        if (kind == 13)
        {
            return "友方有倒地或昏迷";
        }

        if (cond1 > 0)
        {
            return "条件" + cond1;
        }

        return "";
    }

    private static bool TryApplyVipPayload(string uid, string payload, out string why, out string note)
    {
        why = "";
        note = "";
        try
        {
            var map = ParsePairs(payload);
            var pflg = FirstInt(map.ContainsKey("pflg") ? map["pflg"] : "0");
            var protoType = FindType("Proto_CS_JobSwitch");
            var infoType = FindType("Proto_AutoSkillInfo");
            var petInfoType = FindType("Proto_AutoPetSkillInfo");
            if (protoType == null || infoType == null || petInfoType == null)
            {
                why = "协议缺失";
                return false;
            }

            var proto = Activator.CreateInstance(protoType);
            SetMember(proto, "Type", "自动技能设置");
            SetMember(proto, "KUid", uid);
            SetMember(proto, "PlayerAutoSkillFlg", pflg);
            SetMember(proto, "PetAutoSkillFlg", 0);

            var playerMap = GetMember(proto, "PlayerAutoSkills");
            var playerAdd = FindAdd(playerMap, 2);
            if (playerMap == null || playerAdd == null)
            {
                why = "人物技能表缺失";
                return false;
            }

            var slots = new List<KeyValuePair<int, object>>();
            TryGetPlayerMagicSlots(uid, slots);
            var wrote = 0;
            var wanted = 0;
            var skipped = new List<string>();
            foreach (var part in SplitBars(map.ContainsKey("skills") ? map["skills"] : ""))
            {
                var bits = part.Split(',');
                if (bits.Length < 5)
                {
                    continue;
                }

                var skillId = FirstInt(bits[0]);
                if (skillId <= 0)
                {
                    continue;
                }

                wanted++;
                var skillIndex = bits.Length >= 6 ? FirstInt(bits[5]) : 0;
                var useLevel = FirstInt(bits[1]);
                object magic = null;
                if (skillId != 73 && skillId != 74)
                {
                    foreach (var kv in slots)
                    {
                        var sid = Convert.ToInt32(GetMember(kv.Value, "skillId") ?? GetMember(kv.Value, "SkillId") ?? 0);
                        if (sid != skillId)
                        {
                            continue;
                        }

                        skillIndex = kv.Key;
                        magic = kv.Value;
                        break;
                    }

                    if (magic == null)
                    {
                        skipped.Add(SkillName(skillId));
                        continue;
                    }

                    var cap = MaxUsableMagicLevel(magic);
                    if (cap > 0 && useLevel > cap)
                    {
                        useLevel = cap;
                    }
                }

                var info = Activator.CreateInstance(infoType);
                SetMember(info, "SkillId", skillId);
                SetMember(info, "UseLevel", useLevel);
                SetMember(info, "Priority", FirstInt(bits[2]));
                SetMember(info, "UseCondition1", FirstInt(bits[3]));
                SetMember(info, "UseCondition2", FirstInt(bits[4]));
                SetMember(info, "SkillIndex", skillIndex);
                playerAdd.Invoke(playerMap, new[] { skillId, info });
                wrote++;
            }

            note = "人物写入" + wrote;
            if (skipped.Count > 0)
            {
                note += " 未学会跳过 " + string.Join("、", skipped);
            }

            if (wanted > 0 && wrote == 0)
            {
                why = skipped.Count > 0 ? ("未学会 " + string.Join("、", skipped)) : "没有写入";
                return false;
            }

            KeepCurrentPetAutoSkills(proto, uid, infoType, petInfoType);
            if (!SendJobSwitch(proto))
            {
                why = "发送失败";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            why = RootMessage(ex);
            WriteLog("vip-apply EX uid尾" + TailUid(uid) + " " + why);
            return false;
        }
    }

    /// <summary>宠物技能不按模板改。把目标缓存里已有的宠物技能原样放回包里，避免整包覆盖时被清空。</summary>
    private static void KeepCurrentPetAutoSkills(object proto, string uid, Type infoType, Type petInfoType)
    {
        if (proto == null || infoType == null || petInfoType == null)
        {
            return;
        }

        var mgr = GetManagerInstance("BattleAutoSkillManager");
        var getList = FindMethod(mgr?.GetType(), "GetSortedSkillDataByUid", 2);
        var petMap = GetMember(proto, "PetsAutoSkills");
        var petAdd = FindAdd(petMap, 2);
        if (mgr == null || getList == null || petMap == null || petAdd == null)
        {
            return;
        }

        foreach (var pet in ListPets(uid))
        {
            var list = getList.Invoke(mgr, new object[] { uid, pet.Key }) as IList;
            if (list == null || list.Count == 0)
            {
                continue;
            }

            var petInfo = Activator.CreateInstance(petInfoType);
            var petSkills = GetMember(petInfo, "PetSkills");
            var addSkill = FindAdd(petSkills, 1);
            if (petSkills == null || addSkill == null)
            {
                continue;
            }

            var added = 0;
            foreach (var item in list)
            {
                if (item == null)
                {
                    continue;
                }

                var skillId = Convert.ToInt32(GetMember(item, "SkillId") ?? 0);
                if (skillId <= 0)
                {
                    continue;
                }

                var info = Activator.CreateInstance(infoType);
                SetMember(info, "SkillId", skillId);
                SetMember(info, "UseLevel", Convert.ToInt32(GetMember(item, "UseLevel") ?? 0));
                SetMember(info, "Priority", Convert.ToInt32(GetMember(item, "Priority") ?? 0));
                SetMember(info, "UseCondition1", Convert.ToInt32(GetMember(item, "UseCondition1") ?? 0));
                SetMember(info, "UseCondition2", Convert.ToInt32(GetMember(item, "UseCondition2") ?? 0));
                SetMember(info, "SkillIndex", Convert.ToInt32(GetMember(item, "SkillIndex") ?? 0));
                addSkill.Invoke(petSkills, new[] { info });
                added++;
            }

            if (added > 0)
            {
                petAdd.Invoke(petMap, new object[] { pet.Key, petInfo });
            }
        }
    }

    private static bool RequestAutoSkill(string uid)
    {
        var protoType = FindType("Proto_CS_JobSwitch");
        if (protoType == null)
        {
            return false;
        }

        var proto = Activator.CreateInstance(protoType);
        SetMember(proto, "Type", "请求自动技能设置");
        SetMember(proto, "KUid", uid);
        return SendJobSwitch(proto);
    }

    private static bool SendJobSwitch(object proto)
    {
        var net = GetManagerInstance("NetManager");
        var send = FindNetSendMessage(net);
        var lss = FindType("LSSPROTO");
        var opcodeField = lss?.GetField(
            "LSSPROTO_JOBSWITCH_FUNC",
            BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
        if (net == null || send == null || proto == null || opcodeField == null)
        {
            return false;
        }

        send.Invoke(net, new object[] { opcodeField.GetValue(null), proto });
        return true;
    }

    private static string FormatAutoSkills(IList list, bool keepIndex)
    {
        var parts = new List<string>();
        if (list == null)
        {
            return "";
        }

        foreach (var item in list)
        {
            if (item == null)
            {
                continue;
            }

            var skillId = Convert.ToInt32(GetMember(item, "SkillId") ?? 0);
            if (skillId <= 0)
            {
                continue;
            }

            var line = skillId
                + "," + Convert.ToInt32(GetMember(item, "UseLevel") ?? 0)
                + "," + Convert.ToInt32(GetMember(item, "Priority") ?? 0)
                + "," + Convert.ToInt32(GetMember(item, "UseCondition1") ?? 0)
                + "," + Convert.ToInt32(GetMember(item, "UseCondition2") ?? 0);
            if (keepIndex)
            {
                line += "," + Convert.ToInt32(GetMember(item, "SkillIndex") ?? 0);
            }

            parts.Add(line);
        }

        return string.Join("|", parts);
    }

    private static HashSet<int> ReadLearnedSkillIds(string uid)
    {
        var ids = new HashSet<int>();
        var slots = new List<KeyValuePair<int, object>>();
        if (!TryGetPlayerMagicSlots(uid, slots))
        {
            return ids;
        }

        foreach (var kv in slots)
        {
            var sid = Convert.ToInt32(GetMember(kv.Value, "skillId") ?? GetMember(kv.Value, "SkillId") ?? 0);
            if (sid > 0)
            {
                ids.Add(sid);
            }
        }

        return ids;
    }

    private static List<string> ListPetUuids(string uid)
    {
        var ids = new List<string>();
        foreach (var pet in ListPets(uid))
        {
            ids.Add(pet.Key);
        }

        return ids;
    }

    private static List<KeyValuePair<string, List<object>>> ListPets(string uid)
    {
        var rows = new List<KeyValuePair<string, List<object>>>();
        try
        {
            var getPets = FindType("PlayerDataHolder")?.GetMethod(
                "GetPetDatasFromUid", BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
            var pets = getPets?.Invoke(null, new object[] { uid }) as IList;
            if (pets == null)
            {
                return rows;
            }

            foreach (var pet in pets)
            {
                if (pet == null || Convert.ToInt32(GetMember(pet, "useFlag") ?? 0) != 1)
                {
                    continue;
                }

                var data = GetMember(pet, "data");
                var uuid = Convert.ToString(GetMember(data, "Uuid") ?? "");
                var skills = GetMember(data, "PetSkills") as IList;
                if (string.IsNullOrEmpty(uuid) || skills == null)
                {
                    continue;
                }

                var techs = new List<object>();
                foreach (var tech in skills)
                {
                    if (tech != null)
                    {
                        techs.Add(tech);
                    }
                }

                rows.Add(new KeyValuePair<string, List<object>>(uuid, techs));
            }
        }
        catch (Exception ex)
        {
            WriteLog("skill-pets EX: " + RootMessage(ex));
        }

        return rows;
    }

    private static bool PetTechMatches(object tech, int want)
    {
        if (tech == null || want <= 0)
        {
            return false;
        }

        var use = Convert.ToBoolean(GetMember(tech, "Use") ?? GetMember(tech, "use") ?? false);
        if (!use)
        {
            return false;
        }

        var skillId = Convert.ToInt32(GetMember(tech, "SkillId") ?? GetMember(tech, "skillId") ?? 0);
        var techId = Convert.ToInt32(GetMember(tech, "TechId") ?? GetMember(tech, "techId") ?? 0);
        if (techId == want || skillId == want)
        {
            return true;
        }

        return want >= 100 && techId / 100 == want / 100;
    }

    /// <summary>人物技能已点亮的最高等级。VIP 等级不能高于这个。</summary>
    private static int MaxUsableMagicLevel(object magic)
    {
        var techs = GetMember(magic, "techs") ?? GetMember(magic, "Techs");
        var list = techs as IEnumerable;
        if (list == null)
        {
            return 0;
        }

        var max = 0;
        foreach (var tech in list)
        {
            if (tech == null)
            {
                break;
            }

            var use = Convert.ToBoolean(GetMember(tech, "Use") ?? GetMember(tech, "use") ?? false);
            var flg = Convert.ToBoolean(GetMember(tech, "Flg") ?? GetMember(tech, "flg") ?? false);
            if (!use || !flg)
            {
                break;
            }

            var level = Convert.ToInt32(GetMember(tech, "Level") ?? GetMember(tech, "level") ?? 0);
            if (level > max)
            {
                max = level;
            }
        }

        return max;
    }

    private static string SkillName(int skillId)
    {
        if (skillId == 73)
        {
            return "攻击";
        }

        if (skillId == 74)
        {
            return "防御";
        }

        var name = ReadConfigText("GetTbSkillConfig", skillId, "Id", "Name");
        if (string.IsNullOrEmpty(name))
        {
            name = ReadConfigText("GetTbCommSkillConfig", skillId, "SKILLID", "SKILLNAME");
        }

        if (string.IsNullOrEmpty(name))
        {
            name = FindLearnedMagicName(skillId);
        }

        return string.IsNullOrEmpty(name) ? "未命名技能" : name;
    }

    private static int ReadVipSkillAutoType(int skillId)
    {
        try
        {
            var row = FindConfigRow("GetTbSkillConfig", skillId, "Id");
            return Convert.ToInt32(ReadRowValue(row, "AutoSkillType") ?? -1);
        }
        catch
        {
            return -1;
        }
    }

    private static string ReadConfigText(string tableGetter, int skillId, string idField, string textField)
    {
        return Convert.ToString(ReadRowValue(FindConfigRow(tableGetter, skillId, idField), textField) ?? "") ?? "";
    }

    private static object GetConfigManager()
    {
        var type = FindType("cfg.ConfigManager");
        if (type == null)
        {
            return GetManagerInstance("ConfigManager");
        }

        for (var cur = type; cur != null; cur = cur.BaseType)
        {
            try
            {
                var prop = cur.GetProperty(
                    "Instance",
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);
                var inst = prop?.GetValue(null, null);
                if (inst != null)
                {
                    return inst;
                }
            }
            catch
            {
                // 换下一层
            }
        }

        return GetManagerInstance("ConfigManager");
    }

    private static object FindConfigRow(string tableGetter, int skillId, string idField)
    {
        try
        {
            var cfg = GetConfigManager();
            var table = cfg?.GetType().GetMethod(
                tableGetter,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.Invoke(cfg, null);
            if (table == null || skillId <= 0)
            {
                return null;
            }

            var byId = table.GetType().GetMethod("GetOrDefault", new[] { typeof(int) })
                       ?? table.GetType().GetMethod("Get", new[] { typeof(int) });
            if (byId != null)
            {
                try
                {
                    var hit = byId.Invoke(table, new object[] { skillId });
                    if (hit != null)
                    {
                        return hit;
                    }
                }
                catch
                {
                    // 缺这个技能时 Get 会抛，再扫表。
                }
            }

            var map = (GetProp(table, "DataMap") ?? GetMember(table, "DataMap")) as IDictionary;
            if (map != null)
            {
                if (map.Contains(skillId))
                {
                    return map[skillId];
                }

                foreach (DictionaryEntry entry in map)
                {
                    if (Convert.ToInt32(entry.Key) == skillId)
                    {
                        return entry.Value;
                    }

                    var id = Convert.ToInt32(ReadRowValue(entry.Value, idField) ?? -1);
                    if (id == skillId)
                    {
                        return entry.Value;
                    }
                }
            }

            foreach (var method in table.GetType().GetMethods(
                         BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (method.Name != "GetOrDefault" && method.Name != "Get")
                {
                    continue;
                }

                var ps = method.GetParameters();
                if (ps.Length != 1)
                {
                    continue;
                }

                try
                {
                    var row = method.Invoke(table, new object[] { skillId });
                    if (row != null)
                    {
                        return row;
                    }
                }
                catch
                {
                    // Get 在缺这个技能时会抛，换下一个取法。
                }
            }
        }
        catch (Exception ex)
        {
            WriteLog("skill-name EX id=" + skillId + " " + RootMessage(ex));
        }

        return null;
    }

    private static object ReadRowValue(object row, string field)
    {
        if (row == null || string.IsNullOrEmpty(field))
        {
            return null;
        }

        var value = GetProp(row, field) ?? GetMember(row, field);
        if (value != null)
        {
            return value;
        }

        var getter = row.GetType().GetMethod(
            "get_" + field,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return getter?.Invoke(row, null);
    }

    private static string FindLearnedMagicName(int skillId)
    {
        foreach (var uid in CollectMultiPanelUids())
        {
            var slots = new List<KeyValuePair<int, object>>();
            if (!TryGetPlayerMagicSlots(uid, slots))
            {
                continue;
            }

            foreach (var kv in slots)
            {
                var sid = Convert.ToInt32(GetMember(kv.Value, "skillId") ?? GetMember(kv.Value, "SkillId") ?? 0);
                if (sid != skillId)
                {
                    continue;
                }

                var name = Convert.ToString(GetMember(kv.Value, "name") ?? GetMember(kv.Value, "Name") ?? "");
                if (!string.IsNullOrEmpty(name))
                {
                    return name;
                }
            }
        }

        return "";
    }

    private static string PlayerLabel(string uid)
    {
        var player = GetPlayer(uid);
        var name = Convert.ToString(GetMember(player, "Name") ?? GetMember(player, "name") ?? "");
        if (string.IsNullOrEmpty(name))
        {
            name = "角色" + TailUid(uid);
        }

        return name;
    }

    private static List<int> ParseIdList(string text)
    {
        var ids = new List<int>();
        var seen = new HashSet<int>();
        foreach (var part in (text ?? "").Split(new[] { ',', ' ', '|' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(part.Trim(), out var id) || id <= 0 || !seen.Add(id))
            {
                continue;
            }

            ids.Add(id);
        }

        return ids;
    }

    private static Dictionary<string, string> ParsePairs(string payload)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in payload.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            map[part.Substring(0, eq).Trim()] = part.Substring(eq + 1);
        }

        return map;
    }

    private static List<string> SplitBars(string text)
    {
        var rows = new List<string>();
        foreach (var part in (text ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var one = part.Trim();
            if (one.Length > 0)
            {
                rows.Add(one);
            }
        }

        return rows;
    }

    private static int FirstInt(string text)
    {
        var token = (text ?? "").Trim();
        var cut = token.IndexOf(',');
        if (cut >= 0)
        {
            token = token.Substring(0, cut);
        }

        return int.TryParse(token, out var n) ? n : 0;
    }

    private static MethodInfo FindAdd(object obj, int argc)
    {
        if (obj == null)
        {
            return null;
        }

        MethodInfo found = null;
        foreach (var method in obj.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public))
        {
            if (method.Name != "Add" || method.GetParameters().Length != argc)
            {
                continue;
            }

            found = method;
            if (argc == 1 && method.GetParameters()[0].ParameterType.Name.IndexOf("IEnumerable", StringComparison.Ordinal) < 0)
            {
                return method;
            }
        }

        return found;
    }

    private static MethodInfo FindMethod(Type type, string name, int argc)
    {
        foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (method.Name == name && method.GetParameters().Length == argc)
            {
                return method;
            }
        }

        return null;
    }
}
