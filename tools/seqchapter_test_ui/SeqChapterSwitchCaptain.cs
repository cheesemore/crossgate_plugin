using System;
using System.Collections;
using System.Reflection;

/// <summary>
/// 慎用：把控制和队长一起切给队伍里第 X 个人。1 号是现在的队长。
/// 跟多控面板点头像一样：TeamManager.SendMulti("头像切换角色", ...)。
/// </summary>
public static partial class SeqChapterTestUi
{
    public static string TrySwitchCaptainFromControl(int index)
    {
        if (!EnablePrivateSwitchCaptain)
        {
            SetControlResult(false, "没有这个脚本");
            return "没有这个脚本";
        }

        if (index < 1 || index > 5)
        {
            const string bad = "第几人要填1到5";
            SetControlResult(false, bad);
            return bad;
        }

        var captain = GetCaptainUid();
        if (string.IsNullOrEmpty(captain))
        {
            const string none = "没有队伍";
            SetControlResult(false, none);
            Tip(none);
            return none;
        }

        if (!IsLocalCaptain())
        {
            const string skip = "已跳过 不是队长";
            SetControlResult(true, skip);
            return skip;
        }

        if (IsHangEncounter())
        {
            const string hang = "请停止挂机后重试";
            SetControlResult(false, hang);
            Tip(hang);
            return hang;
        }

        string uid;
        string name;
        string job;
        if (!TryReadTeamSlot(index - 1, out uid, out name, out job))
        {
            var empty = "第" + index + "人没有人";
            SetControlResult(false, empty);
            Tip(empty);
            return empty;
        }

        if (!string.IsNullOrEmpty(job) && job.IndexOf("佣兵", StringComparison.Ordinal) >= 0)
        {
            const string merc = "不能将队长转让给佣兵";
            SetControlResult(false, merc);
            Tip(merc);
            return merc;
        }

        if (string.Equals(uid, captain, StringComparison.Ordinal))
        {
            var stay = "第" + index + "人已经是队长";
            SetControlResult(true, "已是队长");
            Tip(stay);
            return "已是队长";
        }

        if (!IsUidInLocalMulti(uid))
        {
            var missing = "第" + index + "人不在本窗口多控";
            SetControlResult(false, missing);
            Tip(missing);
            return missing;
        }

        if (!TrySendHeadSwitch(uid))
        {
            const string fail = "切换失败";
            SetControlResult(false, fail);
            Tip(fail);
            return fail;
        }

        var who = string.IsNullOrEmpty(name) ? "" : " " + name;
        var done = "已切到第" + index + "人" + who;
        SetControlResult(true, done);
        Tip(done);
        return done;
    }

    private static bool IsHangEncounter()
    {
        try
        {
            var pd = GetStaticMember("PlayerDataHolder", "playerData");
            var enc = Convert.ToInt32(GetMember(pd, "encounterStatus") ?? 0);
            return enc == 1 || enc == 2;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsUidInLocalMulti(string uid)
    {
        if (string.IsNullOrEmpty(uid))
        {
            return false;
        }

        try
        {
            var teamMgr = GetManagerInstance("TeamManager");
            var players = GetMember(GetMember(teamMgr, "MultiInfo"), "Players") as IList;
            if (players == null)
            {
                return false;
            }

            foreach (var player in players)
            {
                if (player == null)
                {
                    continue;
                }

                var id = Convert.ToString(GetMember(player, "Uid") ?? "") ?? "";
                if (string.Equals(id.Trim(), uid, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    /// <summary>与 MulitPanel.OnClickHead 相同：切主控，服务器连队长一起转过来。</summary>
    private static bool TrySendHeadSwitch(string uid)
    {
        try
        {
            var teamMgr = GetManagerInstance("TeamManager");
            var pd = GetStaticMember("PlayerDataHolder", "playerData");
            if (teamMgr == null || pd == null || string.IsNullOrEmpty(uid))
            {
                return false;
            }

            var mapId = Convert.ToInt32(GetMember(pd, "mapId") ?? 0);
            var floor = Convert.ToInt32(GetMember(pd, "floor") ?? 0);
            var location = GetStaticMember("PlayerDataHolder", "location");
            if (location == null)
            {
                return false;
            }

            var send = teamMgr.GetType().GetMethod(
                "SendMulti",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(int), typeof(int), location.GetType(), typeof(string) },
                null);
            if (send == null)
            {
                return false;
            }

            send.Invoke(teamMgr, new object[] { "头像切换角色", mapId, floor, location, uid });
            SetMember(teamMgr, "IsRefreshPos", true);
            WriteLog("switch-captain head " + uid);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("switch-captain EX " + RootMessage(ex));
            return false;
        }
    }

    private static bool TryReadTeamSlot(int slot, out string uid, out string name, out string job)
    {
        uid = "";
        name = "";
        job = "";
        if (slot < 0)
        {
            return false;
        }

        try
        {
            var teamData = GetStaticMember("PlayerDataHolder", "teamData") as Array;
            if (teamData == null || slot >= teamData.Length)
            {
                return false;
            }

            var data = teamData.GetValue(slot);
            if (data == null || Convert.ToInt32(GetMember(data, "UseFlag") ?? 0) != 1)
            {
                return false;
            }

            var player = GetMember(data, "Player");
            uid = Convert.ToString(GetMember(player, "Uid") ?? "") ?? "";
            uid = uid.Trim();
            name = Convert.ToString(GetMember(player, "Name") ?? "") ?? "";
            name = name.Trim();
            job = Convert.ToString(GetMember(player, "Job") ?? "") ?? "";
            return uid.Length > 0;
        }
        catch
        {
            return false;
        }
    }
}
