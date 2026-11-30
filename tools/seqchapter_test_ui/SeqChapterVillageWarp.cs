using System;
using System.Collections;
using System.Reflection;

/// <summary>
/// 中控私有「村庄传送」。挂机切页村庄按钮：TaskManager.SendMisc("村庄传送", DirectWarpConfig.Id)。
/// 点村庄名字只选中。这里按表里的岛屿和名字直接发包，跳过客户端月卡、冷却和花费检查。
/// </summary>
public static partial class SeqChapterTestUi
{
    /// <summary>中控「村庄传送」。成功以「已」开头。非队长不发包。</summary>
    public static string TryStartVillageWarpFromControl(int id, string island, string name)
    {
        if (!EnablePrivateVillageWarp)
        {
            SetControlResult(false, "村庄传送未开放");
            return "村庄传送未开放";
        }

        island = (island ?? "").Trim();
        name = (name ?? "").Trim();
        if (id <= 0 && string.IsNullOrEmpty(name))
        {
            SetControlResult(false, "没有这个村庄");
            return "没有这个村庄";
        }

        if (!IsLocalCaptain())
        {
            SetControlResult(true, "队员跟随");
            return "已传送 队员跟随";
        }

        if (IsInBattleNow())
        {
            SetControlResult(false, "战斗中不能传送");
            return "战斗中不能传送";
        }

        int liveId;
        string liveName;
        if (!TryResolveVillageWarp(id, island, name, out liveId, out liveName))
        {
            SetControlResult(false, "没有这个村庄");
            Tip("没有这个村庄");
            return "没有这个村庄";
        }

        if (!TrySendVillageWarp(liveId))
        {
            SetControlResult(false, "村庄传送失败");
            Tip("村庄传送失败");
            return "村庄传送失败";
        }

        SetControlResult(true, "已传送 " + liveName);
        Tip("村庄传送：" + liveName);
        WriteLog("village-warp id=" + liveId + " " + island + " " + liveName);
        return "已传送 " + liveName;
    }

    private static bool TryResolveVillageWarp(int id, string island, string name, out int liveId, out string liveName)
    {
        liveId = 0;
        liveName = "";
        try
        {
            var cfgMgr = GetManagerInstance("ConfigManager");
            var getTb = cfgMgr?.GetType().GetMethod(
                "GetTbDirectWarpConfig",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var tb = getTb?.Invoke(cfgMgr, null);
            var list = GetProp(tb, "DataList") as IList ?? GetMember(tb, "DataList") as IList;
            if (list == null)
            {
                return false;
            }

            object nameHit = null;
            for (var i = 0; i < list.Count; i++)
            {
                var row = list[i];
                if (row == null || !VillageWarpRowMatches(row, island, name))
                {
                    continue;
                }

                var rowId = Convert.ToInt32(GetProp(row, "Id") ?? GetMember(row, "Id") ?? 0);
                if (id > 0 && rowId == id)
                {
                    liveId = rowId;
                    liveName = Convert.ToString(GetProp(row, "Name") ?? GetMember(row, "Name") ?? "") ?? "";
                    return liveId > 0 && !string.IsNullOrEmpty(liveName);
                }

                if (nameHit == null)
                {
                    nameHit = row;
                }
            }

            if (nameHit == null)
            {
                return false;
            }

            liveId = Convert.ToInt32(GetProp(nameHit, "Id") ?? GetMember(nameHit, "Id") ?? 0);
            liveName = Convert.ToString(GetProp(nameHit, "Name") ?? GetMember(nameHit, "Name") ?? "") ?? "";
            return liveId > 0 && !string.IsNullOrEmpty(liveName);
        }
        catch (Exception ex)
        {
            WriteLog("village-warp resolve EX " + RootMessage(ex));
            return false;
        }
    }

    private static bool VillageWarpRowMatches(object row, string island, string name)
    {
        var rowName = Convert.ToString(GetProp(row, "Name") ?? GetMember(row, "Name") ?? "") ?? "";
        if (!string.IsNullOrEmpty(name) && !string.Equals(rowName, name, StringComparison.Ordinal))
        {
            return false;
        }

        if (string.IsNullOrEmpty(island))
        {
            return !string.IsNullOrEmpty(rowName);
        }

        var rowIsland = Convert.ToString(GetProp(row, "Island") ?? GetMember(row, "Island") ?? "") ?? "";
        return string.Equals(rowIsland, island, StringComparison.Ordinal);
    }

    private static bool TrySendVillageWarp(int id)
    {
        if (id <= 0)
        {
            return false;
        }

        try
        {
            if (GetEncounterStatus() != 0)
            {
                TrySendEscortAutoBattle("停止挂机");
            }

            StopTaskNavigation();
            var tm = GetManagerInstance("TaskManager");
            var cancel = tm?.GetType().GetMethod(
                "CancelTaskPathfinding",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            cancel?.Invoke(tm, null);
            var send = tm?.GetType().GetMethod(
                "SendMisc",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(int) },
                null);
            if (send == null)
            {
                WriteLog("village-warp SendMisc miss");
                return false;
            }

            send.Invoke(tm, new object[] { "村庄传送", id });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("village-warp EX " + RootMessage(ex));
            return false;
        }
    }
}
