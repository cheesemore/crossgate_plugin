using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// 慎用「一键忍者加点」。傻瓜包保留。
/// 人物固定 2体1速1防（防是强度）：体2 力0 强1 速1 魔0。已有点数按目标扣掉，只用剩余点数补缺口。
/// 宠物固定加体，加到单属性不超过总 BP 一半为止。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const string NinjaPointTitle = "一键忍者加点";
    private static readonly int[] NinjaPointWeights = { 2, 0, 1, 1, 0 };

    /// <summary>中控一键忍者加点。成功以「已加点」开头。</summary>
    public static string TryStartNinjaPointFromControl()
    {
        if (!EnablePrivateNinjaPoint)
        {
            SetControlResult(false, NinjaPointTitle + "未开放");
            return NinjaPointTitle + "未开放";
        }

        if (_freeResetActive)
        {
            SetControlResult(false, "请先等免费重置结束");
            return "请先等免费重置结束";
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

        var players = 0;
        var pets = 0;
        foreach (var uid in uids)
        {
            if (AddNinjaPointForPlayer(uid))
            {
                players++;
            }

            pets += AddNinjaVitalForPets(uid);
        }

        var note = "人" + players + " 宠" + pets;
        var ok = players + pets > 0;
        SetControlResult(ok, ok ? note : "没有可加的点数");
        Tip((ok ? NinjaPointTitle + "：" : NinjaPointTitle + "：") + (ok ? note : "没有可加的点数"));
        WriteLog("ninja-point stop " + note);
        RefreshScriptRunStatus();
        return ok ? "已加点 " + note : "没有可加的点数";
    }

    private static bool AddNinjaPointForPlayer(string uid)
    {
        int free;
        int[] cur;
        int level;
        if (!TryReadPlayerPoint(uid, out free, out cur, out level) || free <= 0)
        {
            return false;
        }

        var totalAdd = 30 + Math.Max(0, level - 1) * 4;
        var target = NinjaDistribute(totalAdd, NinjaPointWeights);
        var maxAdd = new int[5];
        for (var i = 0; i < 5; i++)
        {
            maxAdd[i] = Math.Max(0, target[i] - cur[i]);
        }

        var add = NinjaDistributeCap(free, NinjaPointWeights, maxAdd);
        var sum = add[0] + add[1] + add[2] + add[3] + add[4];
        if (sum <= 0)
        {
            return false;
        }

        return SendPlayerBpAdd(uid, add);
    }

    private static int AddNinjaVitalForPets(string uid)
    {
        var petMgr = GetManagerInstance("PetManager");
        var pets = GetPetList(uid);
        if (petMgr == null || pets == null)
        {
            return 0;
        }

        var added = 0;
        for (var i = 0; i < pets.Count; i++)
        {
            var pet = pets[i];
            if (pet == null || Convert.ToInt32(GetMember(pet, "useFlag") ?? 0) == 0)
            {
                continue;
            }

            var data = GetMember(pet, "data");
            if (data == null)
            {
                continue;
            }

            var index = Convert.ToInt32(GetMember(data, "Index") ?? i);
            var free = Convert.ToInt32(GetMember(data, "Pointvalue") ?? 0);
            if (free <= 0)
            {
                continue;
            }

            var vital = Convert.ToInt32(GetMember(data, "Vital") ?? 0) / 100;
            var atk = Convert.ToInt32(GetMember(data, "Atk") ?? 0) / 100;
            var def = Convert.ToInt32(GetMember(data, "Def") ?? 0) / 100;
            var quick = Convert.ToInt32(GetMember(data, "Quick") ?? 0) / 100;
            var magic = Convert.ToInt32(GetMember(data, "Magic") ?? 0) / 100;
            var cap = (vital + atk + def + quick + magic + free) / 2;
            var addVital = Math.Max(0, cap - vital);
            if (addVital > free)
            {
                addVital = free;
            }

            if (addVital <= 0)
            {
                continue;
            }

            if (SendPetBpAdd(petMgr, uid, index, addVital, 0, 0, 0, 0))
            {
                added++;
                WriteLog("ninja-point pet uid尾" + TailUid(uid) + " index=" + index + " vital=" + addVital);
            }
        }

        return added;
    }

    private static List<string> CollectWindowPlayerUids()
    {
        var result = new List<string>();
        try
        {
            var holder = FindType("PlayerDataHolder");
            var method = holder?.GetMethod(
                "GetAllPlayers",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            var all = method?.Invoke(null, null) as IDictionary;
            if (all != null)
            {
                foreach (var key in all.Keys)
                {
                    var uid = Convert.ToString(key) ?? "";
                    if (!string.IsNullOrEmpty(uid) && !result.Contains(uid))
                    {
                        result.Add(uid);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            WriteLog("ninja-point players EX " + RootMessage(ex));
        }

        if (result.Count == 0)
        {
            var team = CollectTeamOrMultiUids();
            if (team != null)
            {
                result.AddRange(team);
            }
        }

        return result;
    }

    private static bool TryReadPlayerPoint(string uid, out int free, out int[] cur, out int level)
    {
        free = 0;
        cur = new int[5];
        level = 1;
        var player = GetPlayer(uid);
        if (player == null || string.IsNullOrEmpty(uid))
        {
            return false;
        }

        free = Convert.ToInt32(GetMember(player, "pointvalue") ?? 0);
        level = Convert.ToInt32(GetMember(player, "level") ?? 1);
        cur[0] = Convert.ToInt32(GetMember(player, "vital") ?? 0) / 100;
        cur[1] = Convert.ToInt32(GetMember(player, "str") ?? 0) / 100;
        cur[2] = Convert.ToInt32(GetMember(player, "tgh") ?? 0) / 100;
        cur[3] = Convert.ToInt32(GetMember(player, "dex") ?? 0) / 100;
        cur[4] = Convert.ToInt32(GetMember(player, "magic") ?? 0) / 100;
        return true;
    }

    private static int PlayerPointSum(int[] cur)
    {
        var sum = 0;
        for (var i = 0; i < cur.Length; i++)
        {
            sum += cur[i];
        }

        return sum;
    }

    private static IList GetPetList(string uid)
    {
        try
        {
            var method = FindType("PlayerDataHolder")?.GetMethod(
                "GetPetDatasFromUid",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            return method?.Invoke(null, new object[] { uid }) as IList;
        }
        catch (Exception ex)
        {
            WriteLog("ninja-point pets EX " + RootMessage(ex));
            return null;
        }
    }

    private static bool SendPlayerBpAdd(string uid, int[] add)
    {
        try
        {
            var roleMgr = GetManagerInstance("RoleManager");
            var send = roleMgr?.GetType().GetMethod(
                "SendAddOrCutBp",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(string) },
                null);
            if (send == null)
            {
                return false;
            }

            send.Invoke(roleMgr, new object[] { "加点", add[0], add[1], add[2], add[3], add[4], uid });
            WriteLog("ninja-point add uid尾" + TailUid(uid)
                + " " + add[0] + "," + add[1] + "," + add[2] + "," + add[3] + "," + add[4]);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("ninja-point add EX " + RootMessage(ex));
            return false;
        }
    }

    private static bool SendPetBpAdd(object petMgr, string uid, int index, int vital, int str, int tgh, int quick, int magic)
    {
        try
        {
            var send = petMgr.GetType().GetMethod(
                "SendResetPoint",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (send == null)
            {
                return false;
            }

            send.Invoke(petMgr, new object[] { uid, "加点", index, vital, str, tgh, quick, magic });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("ninja-point pet EX " + RootMessage(ex));
            return false;
        }
    }

    private static int[] NinjaDistribute(int total, int[] weights)
    {
        var n = weights.Length;
        var result = new int[n];
        if (total <= 0)
        {
            return result;
        }

        var wsum = 0;
        for (var i = 0; i < n; i++)
        {
            wsum += weights[i];
        }

        if (wsum <= 0)
        {
            return result;
        }

        var assigned = 0;
        var fracs = new double[n];
        for (var i = 0; i < n; i++)
        {
            var raw = (double)total * weights[i] / wsum;
            var floor = (int)Math.Floor(raw);
            result[i] = floor;
            fracs[i] = raw - floor;
            assigned += floor;
        }

        var remaining = total - assigned;
        while (remaining > 0)
        {
            var best = -1;
            var bestFrac = -1.0;
            for (var i = 0; i < n; i++)
            {
                if (weights[i] <= 0)
                {
                    continue;
                }

                if (fracs[i] > bestFrac)
                {
                    bestFrac = fracs[i];
                    best = i;
                }
            }

            if (best < 0)
            {
                break;
            }

            result[best]++;
            fracs[best] = 0;
            remaining--;
        }

        return result;
    }

    private static int[] NinjaDistributeCap(int pool, int[] weights, int[] maxAdd)
    {
        var n = weights.Length;
        var result = new int[n];
        if (pool <= 0)
        {
            return result;
        }

        var remaining = pool;
        while (remaining > 0)
        {
            var poolWeights = new int[n];
            var wsum = 0;
            for (var i = 0; i < n; i++)
            {
                if (maxAdd[i] > result[i] && weights[i] > 0)
                {
                    poolWeights[i] = weights[i];
                    wsum += weights[i];
                }
            }

            if (wsum <= 0)
            {
                break;
            }

            var round = NinjaDistribute(remaining, poolWeights);
            var changed = false;
            for (var i = 0; i < n; i++)
            {
                if (poolWeights[i] <= 0)
                {
                    continue;
                }

                var room = maxAdd[i] - result[i];
                var add = Math.Min(round[i], room);
                result[i] += add;
                remaining -= add;
                if (add > 0)
                {
                    changed = true;
                }
            }

            if (!changed)
            {
                break;
            }
        }

        return result;
    }
}
