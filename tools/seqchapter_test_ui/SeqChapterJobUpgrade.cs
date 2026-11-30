using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

/// <summary>
/// 中控慎用「一键进阶」。本窗口队伍里每个角色只试一次。
/// 条件没齐或已经满阶就跳过。够了就发确认框那一包：SendChangeJob("职业进阶", uid, -1)。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const long JobUpgradeWaitMs = 2000;
    private const long JobUpgradeGapMs = 300;

    private static bool _jobUpgradeActive;
    private static List<string> _jobUpgradeUids;
    private static int _jobUpgradeIndex;
    private static bool _jobUpgradeWaiting;
    private static int _jobUpgradeBefore;
    private static long _jobUpgradeUntilMs;
    private static long _jobUpgradeNextMs;
    private static int _jobUpgradeOk;
    private static int _jobUpgradeSkip;
    private static int _jobUpgradeMiss;
    private static StringBuilder _jobUpgradeDetail = new StringBuilder();
    private static string _jobUpgradeNote = "";

    public static string TryStartJobUpgradeFromControl()
    {
        if (!EnablePrivateJobUpgrade)
        {
            SetControlResult(false, "未开放");
            return "未开放";
        }

        if (_jobUpgradeActive)
        {
            FinishJobUpgrade(true, "已停止");
            Tip("一键进阶已停止");
            return "已启动";
        }

        if (IsInBattleNow())
        {
            SetControlResult(false, "战斗中不能进阶");
            return "战斗中不能进阶";
        }

        var uids = CollectTeamOrMultiUids();
        if (uids == null || uids.Count == 0)
        {
            SetControlResult(false, "没有角色");
            return "没有角色";
        }

        _jobUpgradeActive = true;
        _jobUpgradeUids = uids;
        _jobUpgradeIndex = 0;
        _jobUpgradeWaiting = false;
        _jobUpgradeBefore = 0;
        _jobUpgradeUntilMs = 0;
        _jobUpgradeNextMs = 0;
        _jobUpgradeOk = 0;
        _jobUpgradeSkip = 0;
        _jobUpgradeMiss = 0;
        _jobUpgradeDetail = new StringBuilder();
        _jobUpgradeNote = "准备 " + uids.Count + " 人";
        SetControlResult(false, "进行中 " + _jobUpgradeNote);
        Tip("一键进阶已开启");
        WriteLog("job-upgrade start n=" + uids.Count);
        return "已启动";
    }

    private static void TickJobUpgrade()
    {
        if (!_jobUpgradeActive)
        {
            return;
        }

        try
        {
            var now = NowMs();
            if (IsInBattleNow())
            {
                if (_jobUpgradeWaiting)
                {
                    _jobUpgradeUntilMs = now + JobUpgradeWaitMs;
                }

                SetJobUpgradeNote("战斗中暂停");
                return;
            }

            if (now < _jobUpgradeNextMs)
            {
                return;
            }

            if (_jobUpgradeWaiting)
            {
                TickJobUpgradeWait(now);
                return;
            }

            if (_jobUpgradeUids == null || _jobUpgradeIndex >= _jobUpgradeUids.Count)
            {
                FinishJobUpgrade(true, JobUpgradeSummary());
                Tip("一键进阶：" + _jobUpgradeNote);
                return;
            }

            var uid = _jobUpgradeUids[_jobUpgradeIndex];
            string why;
            if (!JobUpgradeReady(uid, out why))
            {
                _jobUpgradeSkip++;
                _jobUpgradeDetail.Append('\n').Append(PlayerLabel(uid)).Append(" 跳过 ").Append(why);
                WriteLog("job-upgrade skip " + TailUid(uid) + " " + why);
                _jobUpgradeIndex++;
                _jobUpgradeNextMs = now + JobUpgradeGapMs;
                SetJobUpgradeNote(PlayerLabel(uid) + " 跳过 " + why);
                return;
            }

            if (!TrySendJobUpgrade(uid))
            {
                _jobUpgradeMiss++;
                _jobUpgradeDetail.Append('\n').Append(PlayerLabel(uid)).Append(" 没发出");
                WriteLog("job-upgrade send fail " + TailUid(uid));
                _jobUpgradeIndex++;
                _jobUpgradeNextMs = now + JobUpgradeGapMs;
                return;
            }

            _jobUpgradeBefore = ReadPlayerJob(uid);
            _jobUpgradeWaiting = true;
            _jobUpgradeUntilMs = now + JobUpgradeWaitMs;
            SetJobUpgradeNote(PlayerLabel(uid) + " 已点确定");
            WriteLog("job-upgrade send " + TailUid(uid) + " job=" + _jobUpgradeBefore);
        }
        catch (Exception ex)
        {
            WriteLog("job-upgrade tick EX " + RootMessage(ex));
            FinishJobUpgrade(false, "异常 " + RootMessage(ex));
            Tip("一键进阶：" + _jobUpgradeNote);
        }
    }

    private static void TickJobUpgradeWait(long now)
    {
        var uid = _jobUpgradeIndex >= 0 && _jobUpgradeUids != null && _jobUpgradeIndex < _jobUpgradeUids.Count
            ? _jobUpgradeUids[_jobUpgradeIndex]
            : "";
        var job = ReadPlayerJob(uid);
        if (job >= 0 && _jobUpgradeBefore >= 0 && job != _jobUpgradeBefore)
        {
            _jobUpgradeOk++;
            _jobUpgradeDetail.Append('\n').Append(PlayerLabel(uid)).Append(" 进阶 ").Append(_jobUpgradeBefore).Append("→").Append(job);
            WriteLog("job-upgrade ok " + TailUid(uid) + " " + _jobUpgradeBefore + "->" + job);
            _jobUpgradeWaiting = false;
            _jobUpgradeIndex++;
            _jobUpgradeNextMs = now + JobUpgradeGapMs;
            return;
        }

        if (now < _jobUpgradeUntilMs)
        {
            return;
        }

        _jobUpgradeMiss++;
        _jobUpgradeDetail.Append('\n').Append(PlayerLabel(uid)).Append(" 未进阶");
        WriteLog("job-upgrade miss " + TailUid(uid) + " job=" + job);
        _jobUpgradeWaiting = false;
        _jobUpgradeIndex++;
        _jobUpgradeNextMs = now + JobUpgradeGapMs;
    }

    private static string JobUpgradeSummary()
    {
        return "成功" + _jobUpgradeOk + " 跳过" + _jobUpgradeSkip + " 未成" + _jobUpgradeMiss
               + (_jobUpgradeDetail == null ? "" : _jobUpgradeDetail.ToString());
    }

    private static void SetJobUpgradeNote(string note)
    {
        note = note ?? "";
        if (note == _jobUpgradeNote)
        {
            return;
        }

        _jobUpgradeNote = note;
        if (_jobUpgradeActive)
        {
            SetControlResult(false, "进行中 " + note);
        }

        RefreshScriptRunStatus();
    }

    private static void FinishJobUpgrade(bool ok, string note)
    {
        _jobUpgradeActive = false;
        _jobUpgradeWaiting = false;
        _jobUpgradeNote = note ?? "";
        SetControlResult(ok, "一键进阶 " + _jobUpgradeNote);
        WriteLog("job-upgrade stop ok=" + ok + " " + _jobUpgradeNote.Replace("\n", " | "));
        RefreshScriptRunStatus();
    }

    private static int ReadPlayerJob(string uid)
    {
        var player = GetPlayer(uid);
        if (player == null)
        {
            return -1;
        }

        return Convert.ToInt32(GetMember(player, "Job") ?? GetProp(player, "Job") ?? -1);
    }

    /// <summary>跟进阶页一样：满阶、任务、声望、任意一个技能等级。够了才发。</summary>
    private static bool JobUpgradeReady(string uid, out string why)
    {
        why = "";
        var job = ReadPlayerJob(uid);
        if (job < 0)
        {
            why = "读不到职业";
            return false;
        }

        var max = ReadMaxJobLevel();
        if (max > 0 && job % 10 >= max)
        {
            why = "已满阶";
            return false;
        }

        var next = ReadNextJobConfig(job + 1);
        if (next == null)
        {
            why = "没有下一职业";
            return false;
        }

        var taskId = Convert.ToInt32(GetProp(next, "JOBSNEEDTASK") ?? GetMember(next, "JOBSNEEDTASK") ?? -1);
        if (taskId >= 0 && !JobTaskEnded(taskId, uid))
        {
            why = "任务未完成";
            return false;
        }

        var fameNeed = Convert.ToInt32(GetProp(next, "JOBSREQUIREFAME") ?? GetMember(next, "JOBSREQUIREFAME") ?? 0);
        var player = GetPlayer(uid);
        var fame = Convert.ToInt32(GetMember(player, "fame") ?? GetProp(player, "fame") ?? 0);
        if (fame < fameNeed)
        {
            why = "声望不足";
            return false;
        }

        if (!JobSkillReady(uid, next))
        {
            why = "技能不足";
            return false;
        }

        return true;
    }

    private static int ReadMaxJobLevel()
    {
        var mgr = GetManagerInstance("SkillManager");
        if (mgr == null)
        {
            return 0;
        }

        return Convert.ToInt32(GetMember(mgr, "mMaxJobLevel") ?? GetProp(mgr, "mMaxJobLevel") ?? 0);
    }

    private static object ReadNextJobConfig(int jobId)
    {
        var cfg = GetConfigManager();
        var getTb = cfg?.GetType().GetMethod(
            "GetTbJobsConfig",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        var table = getTb?.Invoke(cfg, null);
        var get = table?.GetType().GetMethod("GetOrDefault", new[] { typeof(int) });
        if (get == null && table != null)
        {
            foreach (var m in table.GetType().GetMethods())
            {
                if (m.Name == "GetOrDefault" && m.GetParameters().Length == 1)
                {
                    get = m;
                    break;
                }
            }
        }

        return get?.Invoke(table, new object[] { jobId });
    }

    private static bool JobTaskEnded(int taskId, string uid)
    {
        var holder = FindType("MissionDataHolder");
        if (holder == null)
        {
            return false;
        }

        foreach (var m in holder.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
        {
            if (m.Name != "IsEnd" || m.GetParameters().Length != 2)
            {
                continue;
            }

            return Convert.ToBoolean(m.Invoke(null, new object[] { taskId, uid }));
        }

        return false;
    }

    private static bool JobSkillReady(string uid, object nextJob)
    {
        var skills = GetProp(nextJob, "JOBSREQUIRESKILL") ?? GetMember(nextJob, "JOBSREQUIRESKILL");
        var list = skills as IList;
        if (list == null || list.Count == 0)
        {
            return true;
        }

        var levels = GetProp(nextJob, "JOBSEQUIPSKILLLEVEL") ?? GetMember(nextJob, "JOBSEQUIPSKILLLEVEL");
        var levelList = levels as IList;
        var need = 0;
        if (levelList != null && levelList.Count > 0)
        {
            need = Convert.ToInt32(levelList[0]);
        }

        var holder = FindType("PlayerDataHolder");
        MethodInfo getMagic = null;
        if (holder != null)
        {
            foreach (var m in holder.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (m.Name == "GetMagicDatasFromUid" && m.GetParameters().Length == 1)
                {
                    getMagic = m;
                    break;
                }
            }
        }

        var dict = getMagic?.Invoke(null, new object[] { uid }) as IEnumerable;
        if (dict == null)
        {
            return false;
        }

        for (var i = 0; i < list.Count; i++)
        {
            var skillId = Convert.ToInt32(list[i]);
            foreach (var kv in dict)
            {
                var magic = GetProp(kv, "Value") ?? GetMember(kv, "Value");
                if (magic == null)
                {
                    continue;
                }

                var sid = Convert.ToInt32(GetMember(magic, "skillId") ?? GetProp(magic, "skillId") ?? 0);
                var lv = Convert.ToInt32(GetMember(magic, "level") ?? GetProp(magic, "level") ?? 0);
                if (sid == skillId && lv >= need)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TrySendJobUpgrade(string uid)
    {
        try
        {
            var role = GetManagerInstance("RoleManager");
            MethodInfo send = null;
            if (role != null)
            {
                foreach (var m in role.GetType().GetMethods(
                             BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (m.Name == "SendChangeJob" && m.GetParameters().Length == 3)
                    {
                        send = m;
                        break;
                    }
                }
            }

            if (role == null || send == null)
            {
                return false;
            }

            send.Invoke(role, new object[] { "职业进阶", uid, -1 });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("job-upgrade send EX " + RootMessage(ex));
            return false;
        }
    }
}
