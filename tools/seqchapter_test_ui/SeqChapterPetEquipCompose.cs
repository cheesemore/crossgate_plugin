using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// 脚本页「一键合成宠装」：每个角色先用一级材料合，凑不齐再换二级材料，直到设置里的最高级。
/// 合成有成功率。材料少了就算这一次过了，继续合。成品进背包，不用账号仓库，不洗炼。
/// </summary>
public static partial class SeqChapterTestUi
{
    private static bool _petComposeActive;
    private static bool _petComposeFromControl;
    private static List<string> _petComposeUids;
    private static int _petComposeUidIdx;
    private static int _petComposeTarget = 2;
    private static int _petComposeMaxLevel = 3;
    private static string _petComposeMaxLevelStr = "3";
    private static object _petComposeMaxLevelInput;
    private static int _petComposeMade;
    private static Dictionary<string, int[]> _petComposeCounts;
    private static string _petComposeNote = "";
    private static bool _petComposePending;
    private static string _petComposePendUid = "";
    private static int _petComposePendPart;
    private static int _petComposePendMatLevel;
    private static int _petComposePendItemId;
    private static int[] _petComposePendIndexes;
    private static int _petComposeRecheck;
    private static int _petComposePendMatCount;
    private static int _petComposePendProductCount;
    private static readonly HashSet<string> _petComposeSkip = new HashSet<string>();
    private static long _petComposeCheckAtMs;
    private static long _petComposeNextAtMs;
    private static readonly Dictionary<int, int> _petComposeItemIds = new Dictionary<int, int>();
    private static bool _petComposeIdsReady;

    private const int PetComposeBagStart = 8;
    private const int PetComposePartCount = 4;
    private const long PetComposeCheckMs = 1200;
    private static readonly string[] PetComposePartNames = { "项圈", "护甲", "护符", "饰物" };
    private static readonly string[] PetComposeLevelWords = { "", "一", "二", "三", "四", "五" };

    private static void TogglePetEquipCompose()
    {
        if (_petComposeActive)
        {
            StopPetEquipCompose("已手动停止");
            RefreshScriptTabIfVisible();
            return;
        }

        StartPetEquipCompose();
    }

    private static void StartPetEquipCompose()
    {
        if (_petPipeActive)
        {
            _petComposeNote = "请先停宠装传递合成";
            Tip("一键合成宠装：请先停宠装传递合成");
            return;
        }

        var uids = CollectTeamOrMultiUids();
        if (uids.Count == 0)
        {
            var cap = GetCaptainUid();
            if (!string.IsNullOrEmpty(cap))
            {
                uids.Add(cap);
            }
        }

        if (uids.Count == 0)
        {
            _petComposeNote = "未找到角色";
            Tip("一键合成宠装：未找到角色");
            return;
        }

        if (uids.Count > JunkDropMaxUids)
        {
            uids = uids.GetRange(0, JunkDropMaxUids);
        }

        ReadPetComposeMaxLevel();
        EnsurePetEquipItemIds();
        _petComposeUids = uids;
        _petComposeUidIdx = 0;
        _petComposeTarget = 2;
        _petComposeMade = 0;
        _petComposeCounts = new Dictionary<string, int[]>();
        for (var i = 0; i < uids.Count; i++)
        {
            _petComposeCounts[uids[i]] = new int[6];
        }

        _petComposePending = false;
        _petComposePendIndexes = null;
        _petComposeSkip.Clear();
        _petComposeNextAtMs = 0;
        _petComposeActive = true;
        _petComposeNote = "从二级做到" + PetComposeLevelWords[_petComposeMaxLevel] + "级";
        WriteLog("pet-compose start uids=" + uids.Count + " max=" + _petComposeMaxLevel);
        Tip("一键合成宠装已开启：做到" + PetComposeLevelWords[_petComposeMaxLevel] + "级，成品进背包");
        RefreshScriptTabIfVisible();
        RefreshScriptRunStatus();
    }

    private static void StopPetEquipCompose(string reason)
    {
        if (!_petComposeActive && string.IsNullOrEmpty(reason))
        {
            return;
        }

        var fromControl = _petComposeFromControl;
        _petComposeFromControl = false;
        _petComposeActive = false;
        _petComposePending = false;
        var text = string.IsNullOrEmpty(reason) ? "已停止" : reason;
        if (_petComposeCounts != null && _petComposeUids != null && _petComposeUids.Count > 0)
        {
            text = text + "。" + FormatPetComposeAccountReport();
        }

        _petComposeNote = text;
        WriteLog("pet-compose stop " + text + " made=" + _petComposeMade);
        Tip("一键合成宠装：" + text);
        if (fromControl)
        {
            var ok = (reason ?? "").StartsWith("完成", StringComparison.Ordinal);
            SetControlResult(ok, "一键合成宠装 " + text);
        }

        RefreshScriptRunStatus();
    }

    /// <summary>中控「一键合成宠装」。最高级用设置页，默认 3。成功返回「已启动」。</summary>
    public static string TryStartPetEquipComposeFromControl()
    {
        if (_petComposeActive)
        {
            SetControlResult(false, "一键合成宠装已在运行");
            return "一键合成宠装已在运行";
        }

        _petComposeFromControl = false;
        _petComposeNote = "";
        StartPetEquipCompose();
        if (!_petComposeActive)
        {
            var note = string.IsNullOrEmpty(_petComposeNote) ? "未启动" : _petComposeNote;
            SetControlResult(false, "一键合成宠装 " + note);
            return note;
        }

        _petComposeFromControl = true;
        SetControlResult(false, "进行中 一键合成宠装");
        return "已启动";
    }

    private static string FormatPetEquipComposeStatus()
    {
        if (!_petComposeActive)
        {
            return "一键合成宠装: 未启动\n先合一级，凑不齐再换二级；材料少了就继续；成品进背包";
        }

        var total = _petComposeUids != null ? _petComposeUids.Count : 0;
        var cur = _petComposeUidIdx + 1;
        if (cur > total)
        {
            cur = total;
        }

        var part = _petComposePendPart >= 1 && _petComposePendPart <= PetComposePartNames.Length
            ? PetComposePartNames[_petComposePendPart - 1]
            : "";
        return "一键合成宠装: 角色 " + cur + "/" + total
               + " 最高" + _petComposeMaxLevel
               + " 做" + _petComposeTarget + "级"
               + (string.IsNullOrEmpty(part) ? "" : (" " + part))
               + " 已合成" + _petComposeMade
               + "\n" + (_petComposeNote ?? "");
    }

    private static void TickPetEquipCompose()
    {
        if (!_petComposeActive)
        {
            return;
        }

        try
        {
            var now = NowMs();
            if (now < _petComposeNextAtMs)
            {
                return;
            }

            if (IsInBattleNow())
            {
                _petComposeNote = "战斗中，等出战";
                _petComposeNextAtMs = now + 500;
                return;
            }

            if (_petComposePending)
            {
                if (now < _petComposeCheckAtMs)
                {
                    _petComposeNote = "等合成结果";
                    return;
                }

                PetEquipComposeCheckOnce();
                return;
            }

            if (_petComposeUids == null || _petComposeUidIdx >= _petComposeUids.Count)
            {
                StopPetEquipCompose("完成，共" + _petComposeMade + "件");
                RefreshScriptTabIfVisible();
                return;
            }

            var uid = _petComposeUids[_petComposeUidIdx];
            if (_petComposeTarget > _petComposeMaxLevel)
            {
                _petComposeUidIdx++;
                _petComposeTarget = 2;
                _petComposeNote = "换下一个角色";
                _petComposeNextAtMs = now + 300;
                return;
            }

            int part;
            int itemId;
            int[] indexes;
            var matLevel = _petComposeTarget - 1;
            if (!TryFindPetComposeMats(uid, matLevel, out part, out itemId, out indexes))
            {
                _petComposeNote = PetComposeLevelWords[matLevel] + "级凑不齐，改用"
                                  + PetComposeLevelWords[matLevel + 1] + "级材料";
                _petComposeTarget++;
                _petComposeNextAtMs = now + 200;
                return;
            }

            if (!SendPetEquipCompose(uid, _petComposeTarget - 1, part, indexes))
            {
                StopPetEquipCompose("合成发包失败");
                RefreshScriptTabIfVisible();
                return;
            }

            _petComposePending = true;
            _petComposePendUid = uid;
            _petComposePendPart = part;
            _petComposePendMatLevel = _petComposeTarget - 1;
            _petComposePendItemId = itemId;
            _petComposePendIndexes = indexes;
            _petComposeRecheck = 0;
            _petComposePendMatCount = CountPetComposeStacks(uid, itemId, matLevel);
            _petComposePendProductCount = CountPetComposeStacks(
                uid, PetEquipItemId(part, _petComposeTarget), _petComposeTarget);
            _petComposeCheckAtMs = now + PetComposeCheckMs;
            _petComposeNote = "已发" + PetComposePartNames[part - 1]
                              + " " + _petComposeTarget + "级，等检查";
            WriteLog("pet-compose send uid=" + uid
                     + " target=" + _petComposeTarget
                     + " part=" + part
                     + " mats=" + indexes[0] + "," + indexes[1] + "," + indexes[2]);
        }
        catch (Exception ex)
        {
            WriteLog("TickPetEquipCompose EX: " + RootMessage(ex));
            StopPetEquipCompose("异常: " + RootMessage(ex));
            RefreshScriptTabIfVisible();
        }
    }

    /// <summary>材料数量少了就继续合这一级。没少就再等，仍没少就换下一组。</summary>
    private static void PetEquipComposeCheckOnce()
    {
        var targetLevel = _petComposePendMatLevel + 1;
        var matNow = CountPetComposeStacks(
            _petComposePendUid, _petComposePendItemId, _petComposePendMatLevel);
        var prodNow = CountPetComposeStacks(
            _petComposePendUid, PetEquipItemId(_petComposePendPart, targetLevel), targetLevel);
        WriteLog("pet-compose check mat " + _petComposePendMatCount + "->" + matNow
                 + " prod " + _petComposePendProductCount + "->" + prodNow);
        if ((matNow < 0 || matNow >= _petComposePendMatCount) && _petComposeRecheck < 3)
        {
            _petComposeRecheck++;
            _petComposeCheckAtMs = NowMs() + PetComposeCheckMs;
            _petComposeNote = "等背包刷新";
            return;
        }

        _petComposePending = false;
        if (matNow >= 0 && matNow < _petComposePendMatCount)
        {
            var gained = prodNow - _petComposePendProductCount;
            if (gained < 0)
            {
                gained = 0;
            }

            if (gained > 0)
            {
                _petComposeMade += gained;
                int[] row;
                if (_petComposeCounts != null
                    && _petComposeCounts.TryGetValue(_petComposePendUid, out row)
                    && targetLevel >= 2
                    && targetLevel < row.Length)
                {
                    row[targetLevel] += gained;
                }

                _petComposeNote = "已合成 " + PetComposePartNames[_petComposePendPart - 1]
                                  + " " + targetLevel + "级";
            }
            else
            {
                _petComposeNote = PetComposePartNames[_petComposePendPart - 1] + "材料已减少，继续";
            }

            WriteLog("pet-compose continue made=" + _petComposeMade + " gained=" + gained);
            _petComposeNextAtMs = NowMs() + 200;
            RefreshScriptRunStatus();
            return;
        }

        if (_petComposePendIndexes != null)
        {
            for (var i = 0; i < _petComposePendIndexes.Length; i++)
            {
                _petComposeSkip.Add(PetComposeSkipKey(
                    _petComposePendUid, _petComposePendMatLevel, _petComposePendIndexes[i]));
            }
        }

        _petComposeNote = "这组材料没减少，换一组";
        WriteLog("pet-compose skip unchanged");
        _petComposeNextAtMs = NowMs() + 200;
        RefreshScriptRunStatus();
    }

    private static string PetComposeSkipKey(string uid, int matLevel, int index)
    {
        return (uid ?? "") + "|" + matLevel + "|" + index;
    }

    private static int CountPetComposeStacks(string uid, int itemId, int level)
    {
        if (itemId <= 0 || level <= 0)
        {
            return 0;
        }

        var items = GetItemDatasFromUid(uid);
        if (items == null)
        {
            return -1;
        }

        var n = 0;
        for (var i = PetComposeBagStart; i < items.Count; i++)
        {
            var item = items[i];
            if (item == null || Convert.ToInt32(GetMember(item, "useFlag") ?? 0) != 1)
            {
                continue;
            }

            var data = GetMember(item, "data") ?? GetProp(item, "data");
            if (data == null)
            {
                continue;
            }

            var dataId = Convert.ToInt32(GetMember(data, "Id") ?? GetProp(data, "Id") ?? 0);
            if (dataId != itemId)
            {
                continue;
            }

            var lv = 0;
            var attr = GetMember(data, "PetEquipAttr") ?? GetProp(data, "PetEquipAttr");
            if (attr != null)
            {
                lv = Convert.ToInt32(GetMember(attr, "Level") ?? GetProp(attr, "Level") ?? 0);
            }

            if (lv > 0 && lv != level)
            {
                continue;
            }

            var pile = Convert.ToInt32(GetMember(data, "Pile") ?? GetProp(data, "Pile") ?? 1);
            if (pile < 1)
            {
                pile = 1;
            }

            n += pile;
        }

        return n;
    }

    private static bool TryFindPetComposeMats(
        string uid, int matLevel, out int part, out int itemId, out int[] indexes)
    {
        part = 0;
        itemId = 0;
        indexes = null;
        for (var p = 1; p <= PetComposePartCount; p++)
        {
            var id = PetEquipItemId(p, matLevel);
            if (id <= 0)
            {
                continue;
            }

            var found = new List<int>();
            var items = GetItemDatasFromUid(uid);
            if (items == null)
            {
                return false;
            }

            for (var i = PetComposeBagStart; i < items.Count && found.Count < 3; i++)
            {
                var item = items[i];
                if (item == null || Convert.ToInt32(GetMember(item, "useFlag") ?? 0) != 1)
                {
                    continue;
                }

                var data = GetMember(item, "data") ?? GetProp(item, "data");
                if (data == null)
                {
                    continue;
                }

                var dataId = Convert.ToInt32(GetMember(data, "Id") ?? GetProp(data, "Id") ?? 0);
                if (dataId != id)
                {
                    continue;
                }

                var attr = GetMember(data, "PetEquipAttr") ?? GetProp(data, "PetEquipAttr");
                if (attr != null)
                {
                    var lv = Convert.ToInt32(GetMember(attr, "Level") ?? GetProp(attr, "Level") ?? 0);
                    if (lv > 0 && lv != matLevel)
                    {
                        continue;
                    }
                }

                var grid = Convert.ToInt32(GetMember(data, "Index") ?? GetProp(data, "Index") ?? -1);
                if (grid < 0 || found.Contains(grid))
                {
                    continue;
                }

                if (_petComposeSkip.Contains(PetComposeSkipKey(uid, matLevel, grid)))
                {
                    continue;
                }

                found.Add(grid);
            }

            if (found.Count >= 3)
            {
                part = p;
                itemId = id;
                indexes = new[] { found[0], found[1], found[2] };
                return true;
            }
        }

        return false;
    }

    private static bool SendPetEquipCompose(string uid, int matLevel, int part, int[] indexes)
    {
        try
        {
            if (!string.IsNullOrEmpty(uid))
            {
                SetStaticMember("PlayerDataHolder", "SelectPlayerUid", uid);
            }
        }
        catch
        {
            // ignore
        }

        var mgr = GetManagerInstance("PetManager");
        if (mgr == null)
        {
            return false;
        }

        var send = mgr.GetType().GetMethod(
            "SendPetEquipCompose",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            new[]
            {
                typeof(int), typeof(List<int>), typeof(string), typeof(int), typeof(int), typeof(int),
            },
            null);
        if (send == null)
        {
            WriteLog("pet-compose SendPetEquipCompose missing");
            return false;
        }

        var grids = new List<int> { indexes[0], indexes[1], indexes[2] };
        send.Invoke(mgr, new object[] { matLevel, grids, uid, 0, 0, part });
        return true;
    }

    private static void ReadPetComposeMaxLevel()
    {
        try
        {
            if (_petComposeMaxLevelInput != null && !IsUnityNull(_petComposeMaxLevelInput))
            {
                var t = Convert.ToString(
                    GetProp(_petComposeMaxLevelInput, "text")
                    ?? GetMember(_petComposeMaxLevelInput, "text")
                    ?? "");
                if (!string.IsNullOrEmpty(t))
                {
                    _petComposeMaxLevelStr = t.Trim();
                }
            }
        }
        catch
        {
            // keep cached
        }

        int n;
        if (!int.TryParse(_petComposeMaxLevelStr, out n))
        {
            n = 3;
        }

        if (n < 2)
        {
            n = 2;
        }

        if (n > 5)
        {
            n = 5;
        }

        _petComposeMaxLevel = n;
        _petComposeMaxLevelStr = n.ToString();
    }

    private static string FormatPetComposeAccountReport()
    {
        var max = _petComposeMaxLevel;
        if (max < 2)
        {
            max = 2;
        }

        if (max > 5)
        {
            max = 5;
        }

        if (_petComposeUids == null || _petComposeUids.Count == 0)
        {
            return "无角色";
        }

        var parts = new List<string>();
        for (var i = 0; i < _petComposeUids.Count; i++)
        {
            var uid = _petComposeUids[i];
            int[] row = null;
            if (_petComposeCounts != null)
            {
                _petComposeCounts.TryGetValue(uid, out row);
            }

            var bits = new List<string>();
            for (var lv = 2; lv <= max; lv++)
            {
                var n = row != null && lv < row.Length ? row[lv] : 0;
                bits.Add(PetComposeLevelWords[lv] + "级" + n + "件");
            }

            parts.Add(PetComposeCharName(uid) + " " + string.Join(" ", bits));
        }

        return string.Join("；", parts);
    }

    private static string PetComposeCharName(string uid)
    {
        try
        {
            var player = GetPlayer(uid);
            var name = Convert.ToString(GetMember(player, "Name") ?? "");
            if (!string.IsNullOrEmpty(name) && name != uid)
            {
                return name;
            }
        }
        catch
        {
            // ignore
        }

        return string.IsNullOrEmpty(uid) ? "角色" : uid;
    }

    private static int PetEquipItemId(int part, int level)
    {
        EnsurePetEquipItemIds();
        int id;
        if (_petComposeItemIds.TryGetValue(part * 10 + level, out id) && id > 0)
        {
            return id;
        }

        if (part >= 1 && part <= 4 && level >= 1 && level <= 5)
        {
            return 883400 + part * 10 + level;
        }

        return 0;
    }

    private static void EnsurePetEquipItemIds()
    {
        if (_petComposeIdsReady)
        {
            return;
        }

        _petComposeIdsReady = true;
        try
        {
            var cfg = GetManagerInstance("ConfigManager");
            var table = cfg == null
                ? null
                : cfg.GetType().GetMethod(
                    "GetTbPetEquipItemConfig",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    ?.Invoke(cfg, null);
            var map = table == null
                ? null
                : (GetProp(table, "DataMap") ?? GetMember(table, "_dataMap")) as IDictionary;
            if (map == null)
            {
                WriteLog("pet-compose item table miss, use builtin ids");
                return;
            }

            foreach (DictionaryEntry entry in map)
            {
                var row = entry.Value;
                if (row == null)
                {
                    continue;
                }

                var id = Convert.ToInt32(GetProp(row, "Id") ?? GetMember(row, "Id") ?? 0);
                var part = Convert.ToInt32(GetProp(row, "Part") ?? GetMember(row, "Part") ?? 0);
                var level = Convert.ToInt32(GetProp(row, "Level") ?? GetMember(row, "Level") ?? 0);
                if (id > 0 && part > 0 && level > 0)
                {
                    _petComposeItemIds[part * 10 + level] = id;
                }
            }

            WriteLog("pet-compose item ids " + _petComposeItemIds.Count);
        }
        catch (Exception ex)
        {
            WriteLog("pet-compose item ids EX: " + RootMessage(ex));
        }
    }
}
