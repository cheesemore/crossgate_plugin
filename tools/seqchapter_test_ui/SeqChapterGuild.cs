using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// 中控慎用：加入公会、退出公会、公会签到。
/// 只处理本窗口小队，最多 5 人。发包带每个人的角色号，不用切号。
/// 加入是申请加入；退出的协议字是「退出工会」。
/// 签到跟日常一样，每人发 3 次魔币捐献。勾了「领进度奖励」时，5 人都签完后每人再把 4 档各领一次，领不到不影响成败。不勾不领。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int GuildOpMaxPeople = 5;
    private const int GuildSignTimes = 3;
    private const long GuildOpGapMs = 800;
    private const int GuildOpJoin = 1;
    private const int GuildOpQuit = 2;
    private const int GuildOpSign = 3;

    private static bool _guildOpActive;
    private static int _guildOpMode;
    private static string _guildOpId = "";
    private static List<string> _guildOpUids;
    private static int _guildOpIndex;
    private static int _guildOpLeft;
    private static long _guildOpNextMs;
    private static int _guildOpSent;
    private static int _guildOpMiss;
    private static string _guildOpNote = "";
    private static bool _guildOpClaiming;
    private static bool _guildOpClaimDone;
    private static int _guildOpClaimUid;
    private static int _guildOpClaimTier;
    private static List<string> _guildOpAwardIds;
    private static bool _guildOpWantClaim;

    public static string TryStartGuildJoinFromControl(string id)
    {
        id = (id ?? "").Trim();
        if (id.Length == 0)
        {
            SetControlResult(false, "没有公会ID");
            return "没有公会ID";
        }

        return StartGuildOp(GuildOpJoin, id, "加入公会");
    }

    public static string TryStartGuildQuitFromControl()
    {
        return StartGuildOp(GuildOpQuit, "", "退出公会");
    }

    public static string TryStartGuildSignFromControl(bool claim)
    {
        return StartGuildOp(GuildOpSign, "", "公会签到", claim);
    }

    private static string StartGuildOp(int mode, string id, string title, bool claim = false)
    {
        if (_guildOpActive)
        {
            if (_guildOpMode == mode)
            {
                FinishGuildOp(true, "已停止");
                Tip(title + "已停止");
                return "已启动";
            }

            SetControlResult(false, "有别的公会脚本在跑");
            return "有别的公会脚本在跑";
        }

        if (BrownOtherScriptBusy())
        {
            SetControlResult(false, "有别的脚本在跑");
            return "有别的脚本在跑";
        }

        var uids = GuildCollectFive();
        if (uids.Count == 0)
        {
            SetControlResult(false, "没有角色");
            return "没有角色";
        }

        _guildOpActive = true;
        _guildOpMode = mode;
        _guildOpId = id ?? "";
        _guildOpUids = uids;
        _guildOpIndex = 0;
        _guildOpLeft = mode == GuildOpSign ? GuildSignTimes : 1;
        _guildOpNextMs = 0;
        _guildOpSent = 0;
        _guildOpMiss = 0;
        _guildOpClaiming = false;
        _guildOpClaimDone = false;
        _guildOpClaimUid = 0;
        _guildOpClaimTier = 0;
        _guildOpAwardIds = null;
        _guildOpWantClaim = claim && mode == GuildOpSign;
        _guildOpNote = "准备 " + uids.Count + " 人";
        SetControlResult(false, "进行中 " + _guildOpNote);
        Tip(title + "已开启");
        WriteLog("guild-op start mode=" + mode + " n=" + uids.Count + " id=" + _guildOpId);
        return "已启动";
    }

    private static void TickGuildOp()
    {
        if (!_guildOpActive)
        {
            return;
        }

        try
        {
            var now = NowMs();
            if (now < _guildOpNextMs)
            {
                return;
            }

            if (_guildOpUids == null || _guildOpIndex >= _guildOpUids.Count)
            {
                if (_guildOpMode == GuildOpSign && _guildOpWantClaim && !_guildOpClaimDone && GuildTickClaim(now))
                {
                    return;
                }

                var need = _guildOpUids == null
                    ? 0
                    : _guildOpUids.Count * (_guildOpMode == GuildOpSign ? GuildSignTimes : 1);
                var note = GuildOpSummary();
                if (_guildOpMiss > 0)
                {
                    note += "，没发出 " + _guildOpMiss;
                }

                if (_guildOpClaimDone && _guildOpAwardIds != null && _guildOpAwardIds.Count > 0)
                {
                    note += "，已尝试领奖励";
                }

                var ok = need > 0 && _guildOpMiss == 0 && _guildOpSent >= need;
                FinishGuildOp(ok, note);
                Tip(GuildOpTitle() + "：" + note);
                return;
            }

            var uid = _guildOpUids[_guildOpIndex];
            var label = PlayerLabel(uid);
            string type;
            string familyId;
            if (_guildOpMode == GuildOpJoin)
            {
                type = "申请加入";
                familyId = _guildOpId;
            }
            else if (_guildOpMode == GuildOpQuit)
            {
                type = "退出工会";
                familyId = "";
            }
            else
            {
                type = "捐献";
                familyId = "魔币";
            }

            if (!GuildSendFamily(type, familyId, uid))
            {
                _guildOpMiss++;
                _guildOpIndex++;
                _guildOpLeft = _guildOpMode == GuildOpSign ? GuildSignTimes : 1;
                SetGuildOpNote(label + " 没发出");
                _guildOpNextMs = now + GuildOpGapMs;
                return;
            }

            _guildOpSent++;
            _guildOpLeft--;
            if (_guildOpMode == GuildOpSign && _guildOpLeft > 0)
            {
                SetGuildOpNote(label + " 签到 " + (GuildSignTimes - _guildOpLeft) + "/" + GuildSignTimes);
            }
            else
            {
                _guildOpIndex++;
                _guildOpLeft = _guildOpMode == GuildOpSign ? GuildSignTimes : 1;
                SetGuildOpNote(label + " 已发");
            }

            _guildOpNextMs = now + GuildOpGapMs;
        }
        catch (Exception ex)
        {
            FinishGuildOp(false, "出错 " + ex.Message);
            Tip("公会脚本出错");
        }
    }

    private static string GuildOpTitle()
    {
        if (_guildOpMode == GuildOpQuit)
        {
            return "退出公会";
        }

        if (_guildOpMode == GuildOpSign)
        {
            return "公会签到";
        }

        return "加入公会";
    }

    /// <summary>
    /// 5 人都签完后，每人把进度奖励档位各领一次。领不到不影响签到成败。
    /// 返回 true 表示这一轮还没发完。
    /// </summary>
    private static bool GuildTickClaim(long now)
    {
        if (!_guildOpClaiming)
        {
            _guildOpClaiming = true;
            _guildOpClaimUid = 0;
            _guildOpClaimTier = 0;
            _guildOpAwardIds = GuildReadAwardIds();
            if (_guildOpAwardIds.Count == 0 || _guildOpUids == null || _guildOpUids.Count == 0)
            {
                _guildOpClaimDone = true;
                return false;
            }

            SetGuildOpNote("开始领进度奖励");
        }

        if (_guildOpClaimUid >= _guildOpUids.Count)
        {
            _guildOpClaimDone = true;
            return false;
        }

        var uid = _guildOpUids[_guildOpClaimUid];
        var awardId = _guildOpAwardIds[_guildOpClaimTier];
        GuildSendFamily("捐献奖励", awardId, uid);
        _guildOpClaimTier++;
        if (_guildOpClaimTier >= _guildOpAwardIds.Count)
        {
            _guildOpClaimTier = 0;
            _guildOpClaimUid++;
            SetGuildOpNote(PlayerLabel(uid) + " 已尝试领奖励");
        }
        else
        {
            SetGuildOpNote(PlayerLabel(uid) + " 领奖励 " + _guildOpClaimTier + "/" + _guildOpAwardIds.Count);
        }

        _guildOpNextMs = now + GuildOpGapMs;
        if (_guildOpClaimUid >= _guildOpUids.Count)
        {
            _guildOpClaimDone = true;
            return false;
        }

        return true;
    }

    private static List<string> GuildReadAwardIds()
    {
        var ids = new List<string>();
        try
        {
            var mgr = GetManagerInstance("FamilyManager");
            var list = GetMember(mgr, "DonateExpAwardConfig") as IList;
            if (list == null)
            {
                return ids;
            }

            for (var i = 0; i < list.Count && ids.Count < 4; i++)
            {
                var id = Convert.ToInt32(GetMember(list[i], "Id") ?? 0);
                if (id <= 0)
                {
                    continue;
                }

                ids.Add(id.ToString());
            }
        }
        catch (Exception ex)
        {
            WriteLog("guild-op award ids " + ex.Message);
        }

        return ids;
    }

    private static string GuildOpSummary()
    {
        if (_guildOpMode == GuildOpSign)
        {
            return "已签到 " + _guildOpSent + " 次";
        }

        if (_guildOpMode == GuildOpQuit)
        {
            return "已发退出 " + _guildOpSent + " 人";
        }

        return "已申请 " + _guildOpSent + " 人";
    }

    private static void SetGuildOpNote(string note)
    {
        _guildOpNote = note ?? "";
        if (_guildOpActive)
        {
            SetControlResult(false, "进行中 " + _guildOpNote);
        }

        WriteLog("guild-op " + _guildOpNote);
    }

    private static void FinishGuildOp(bool ok, string note)
    {
        var title = GuildOpTitle();
        _guildOpActive = false;
        _guildOpNote = note ?? "";
        SetControlResult(ok, title + " " + _guildOpNote);
        WriteLog("guild-op stop ok=" + ok + " " + _guildOpNote);
        RefreshScriptRunStatus();
    }

    private static List<string> GuildCollectFive()
    {
        var list = new List<string>();
        var all = CollectTeamOrMultiUids();
        if (all == null)
        {
            return list;
        }

        for (var i = 0; i < all.Count && list.Count < GuildOpMaxPeople; i++)
        {
            var uid = all[i];
            if (string.IsNullOrEmpty(uid))
            {
                continue;
            }

            var player = GetPlayer(uid);
            var job = Convert.ToString(GetMember(player, "JobName") ?? "") ?? "";
            if (job.IndexOf("佣兵", StringComparison.Ordinal) >= 0)
            {
                continue;
            }

            list.Add(uid);
        }

        return list;
    }

    private static bool GuildSendFamily(string type, string id, string uid)
    {
        try
        {
            var mgr = GetManagerInstance("FamilyManager");
            if (mgr == null)
            {
                return false;
            }

            MethodInfo send = null;
            foreach (var m in mgr.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name != "SendFamily")
                {
                    continue;
                }

                var ps = m.GetParameters();
                if (ps.Length >= 7
                    && ps[0].ParameterType == typeof(string)
                    && ps[1].ParameterType == typeof(int)
                    && ps[2].ParameterType == typeof(string)
                    && ps[6].ParameterType == typeof(string))
                {
                    send = m;
                    break;
                }
            }

            if (send == null)
            {
                return false;
            }

            send.Invoke(mgr, new object[] { type, 0, id ?? "", "", "", 0, uid ?? "" });
            WriteLog("guild-op send " + type + " id=" + (id ?? "") + " uid=" + TailUid(uid));
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("guild-op send fail " + ex.Message);
            return false;
        }
    }
}
