using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

/// <summary>
/// 测试页「获取队伍属性」：写出战角色和出战宠能读到的数值，含回复。
/// </summary>
public static partial class SeqChapterTestUi
{
    private static void DumpTeamAttrs()
    {
        try
        {
            var uids = CollectTeamBattleUids();
            var sb = new StringBuilder();
            sb.Append("team-attr begin n=").Append(uids.Count);
            var written = 0;
            for (var i = 0; i < uids.Count; i++)
            {
                if (AppendTeamMemberAttrs(sb, i + 1, uids[i]))
                {
                    written++;
                }
            }

            sb.Append("\nteam-attr end ok=").Append(written);
            WriteLog(sb.ToString());
            if (written > 0)
            {
                Tip("获取队伍属性成功");
                _sniffNote = "已获取 " + written + " 个出战角色，写入 SeqChapterTestUi.log";
            }
            else
            {
                Tip("获取队伍属性失败");
                _sniffNote = "没有读到出战角色";
            }
        }
        catch (Exception ex)
        {
            WriteLog("team-attr EX " + RootMessage(ex));
            Tip("获取队伍属性失败");
            _sniffNote = "获取失败：" + RootMessage(ex);
        }

        if (_tab == TabSniff && _visible && !_minimized)
        {
            BuildSniffBody();
        }
    }

    private static List<string> CollectTeamBattleUids()
    {
        var result = new List<string>();
        try
        {
            var teamData = GetStaticMember("PlayerDataHolder", "teamData") as Array;
            if (teamData != null)
            {
                foreach (var slot in teamData)
                {
                    if (slot == null || Convert.ToInt32(GetMember(slot, "UseFlag") ?? 0) != 1)
                    {
                        continue;
                    }

                    var uid = Convert.ToString(GetMember(GetMember(slot, "Player"), "Uid") ?? "");
                    if (!string.IsNullOrEmpty(uid) && !result.Contains(uid))
                    {
                        result.Add(uid);
                    }
                }
            }
        }
        catch
        {
            // ignore
        }

        if (result.Count == 0)
        {
            var main = Convert.ToString(GetStaticMember("PlayerDataHolder", "MainPlayerUid") ?? "");
            if (!string.IsNullOrEmpty(main))
            {
                result.Add(main);
            }
        }

        return result;
    }

    private static bool AppendTeamMemberAttrs(StringBuilder sb, int pos, string uid)
    {
        var player = GetPlayer(uid);
        sb.Append("\n## 人 ").Append(pos).Append(" uid=").Append(TailUid(uid));
        if (player == null)
        {
            sb.Append(" 读不到角色");
            return false;
        }

        sb.Append(" name=").Append(TeamAttrText(player, "name", "Name"));
        sb.Append(" job=").Append(TeamAttrText(player, "JobName"));
        sb.Append(" ancestry=").Append(TeamAttrText(player, "JobAncestryName"));
        sb.Append(" lv=").Append(TeamAttrText(player, "level", "Level"));
        sb.Append(" hp=").Append(TeamAttrText(player, "hp", "Hp"));
        sb.Append("/").Append(TeamAttrText(player, "maxHp", "MaxHp"));
        sb.Append(" mp=").Append(TeamAttrText(player, "mp", "Mp"));
        sb.Append("/").Append(TeamAttrText(player, "maxMp", "MaxMp"));
        sb.Append(" 攻=").Append(TeamAttrText(player, "AttackPower"));
        sb.Append(" 防=").Append(TeamAttrText(player, "DefencePower"));
        sb.Append(" 敏=").Append(TeamAttrText(player, "Agility"));
        sb.Append(" 魔=").Append(TeamAttrText(player, "MagicPower"));
        sb.Append(" 回复=").Append(TeamAttrText(player, "Recovery"));
        AppendTeamAttrScalars(sb, player, "  ");
        AppendTeamAttrSkills(sb, uid);

        var battlePetId = -1;
        try
        {
            battlePetId = Convert.ToInt32(GetMember(player, "battlePetID") ?? GetMember(player, "BattlePetID") ?? -1);
        }
        catch
        {
            battlePetId = -1;
        }

        var pets = GetPetListByUid(uid);
        var petCount = 0;
        if (pets != null)
        {
            var cap = pets.Count < 5 ? pets.Count : 5;
            for (var i = 0; i < cap; i++)
            {
                var row = pets[i];
                if (row == null || Convert.ToInt32(GetMember(row, "useFlag") ?? 0) != 1)
                {
                    continue;
                }

                var data = GetMember(row, "data");
                if (data == null)
                {
                    continue;
                }

                var status = Convert.ToInt32(GetMember(data, "DepartureBattleStatus") ?? -1);
                if (status != RelayPetBattle && i != battlePetId)
                {
                    continue;
                }

                petCount++;
                AppendTeamPetAttrs(sb, i, status, data);
            }
        }

        if (petCount == 0)
        {
            sb.Append("\n  无出战宠");
        }

        return true;
    }

    private static void AppendTeamPetAttrs(StringBuilder sb, int slot, int status, object data)
    {
        sb.Append("\n  宠 slot=").Append(slot);
        sb.Append(" status=").Append(status);
        sb.Append(" name=").Append(TeamAttrText(data, "FreeName", "Name"));
        sb.Append(" lv=").Append(TeamAttrText(data, "Level", "level"));
        sb.Append(" hp=").Append(TeamAttrText(data, "Hp", "hp"));
        sb.Append("/").Append(TeamAttrText(data, "MaxHp", "maxHp"));
        sb.Append(" mp=").Append(TeamAttrText(data, "Mp", "mp"));
        sb.Append("/").Append(TeamAttrText(data, "MaxMp", "maxMp"));
        sb.Append(" 攻=").Append(TeamAttrText(data, "AttackPower"));
        sb.Append(" 防=").Append(TeamAttrText(data, "DefencePower"));
        sb.Append(" 敏=").Append(TeamAttrText(data, "Agility"));
        sb.Append(" 魔=").Append(TeamAttrText(data, "MagicPower"));
        sb.Append(" 回复=").Append(TeamAttrText(data, "Recovery"));
        AppendTeamAttrScalars(sb, data, "    ");
        AppendTeamAttrPetSkills(sb, data);
    }

    private static void AppendTeamAttrSkills(StringBuilder sb, string uid)
    {
        var slots = new List<KeyValuePair<int, object>>();
        if (!TryGetPlayerMagicSlots(uid, slots) || slots.Count == 0)
        {
            return;
        }

        var n = 0;
        for (var i = 0; i < slots.Count && n < 20; i++)
        {
            var magic = slots[i].Value;
            if (magic == null || Convert.ToInt32(GetMember(magic, "useFlag") ?? 0) != 1)
            {
                continue;
            }

            var name = Convert.ToString(GetMember(magic, "name") ?? GetMember(magic, "Name") ?? "") ?? "";
            var skillId = Convert.ToInt32(GetMember(magic, "skillId") ?? 0);
            var lv = TeamAttrSkillLevel(magic);
            sb.Append("\n  技能 #").Append(slots[i].Key)
                .Append(" id=").Append(skillId)
                .Append(" lv=").Append(lv)
                .Append(" ").Append(name);
            n++;
        }
    }

    private static int TeamAttrSkillLevel(object magic)
    {
        var techs = GetMember(magic, "techs") as IList;
        if (techs == null)
        {
            return 0;
        }

        var best = 0;
        for (var i = 0; i < techs.Count; i++)
        {
            var tech = techs[i];
            if (tech == null)
            {
                continue;
            }

            var use = Convert.ToBoolean(GetMember(tech, "Use") ?? GetMember(tech, "use") ?? false);
            var flg = Convert.ToBoolean(GetMember(tech, "Flg") ?? GetMember(tech, "flg") ?? false);
            if (!use && !flg)
            {
                continue;
            }

            var lv = Convert.ToInt32(GetMember(tech, "Level") ?? GetMember(tech, "level") ?? (i + 1));
            if (lv > best)
            {
                best = lv;
            }
        }

        return best;
    }

    private static void AppendTeamAttrPetSkills(StringBuilder sb, object data)
    {
        var skills = GetMember(data, "PetSkills") as IList;
        if (skills == null || skills.Count == 0)
        {
            return;
        }

        var n = 0;
        for (var i = 0; i < skills.Count && n < 12; i++)
        {
            var skill = skills[i];
            if (skill == null)
            {
                continue;
            }

            var name = Convert.ToString(GetMember(skill, "Name") ?? GetMember(skill, "name") ?? "") ?? "";
            var id = Convert.ToString(GetMember(skill, "SkillId") ?? GetMember(skill, "Id") ?? GetMember(skill, "skillId") ?? "");
            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(id))
            {
                continue;
            }

            sb.Append("\n    宠技 id=").Append(id).Append(" ").Append(name);
            n++;
        }
    }

    private static void AppendTeamAttrScalars(StringBuilder sb, object obj, string indent)
    {
        var lines = new List<string>();
        var nested = new StringBuilder();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        CollectTeamAttrScalars(obj, lines, nested, seen, true);
        lines.Sort(StringComparer.Ordinal);
        for (var i = 0; i < lines.Count; i++)
        {
            sb.Append('\n').Append(indent).Append(lines[i]);
        }

        if (nested.Length > 0)
        {
            var text = nested.ToString().TrimStart('\n').Replace("\n", "\n" + indent);
            sb.Append('\n').Append(indent).Append(text);
        }
    }

    private static void CollectTeamAttrScalars(
        object obj,
        List<string> lines,
        StringBuilder nestedOut,
        HashSet<string> seen,
        bool allowNest)
    {
        if (obj == null || lines.Count >= 240)
        {
            return;
        }

        var type = obj.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var nested = allowNest ? new List<KeyValuePair<string, object>>() : null;
        foreach (var prop in type.GetProperties(flags))
        {
            if (lines.Count >= 240)
            {
                break;
            }

            if (prop.GetIndexParameters().Length > 0 || !prop.CanRead || seen.Contains(prop.Name))
            {
                continue;
            }

            if (TeamAttrIsSecret(prop.Name))
            {
                continue;
            }

            object value;
            try
            {
                value = prop.GetValue(obj, null);
            }
            catch
            {
                continue;
            }

            if (TeamAttrTake(prop.Name, prop.PropertyType, value, lines, seen))
            {
                continue;
            }

            if (nested != null && TeamAttrNestable(prop.Name, value))
            {
                nested.Add(new KeyValuePair<string, object>(prop.Name, value));
            }
        }

        foreach (var field in type.GetFields(flags))
        {
            if (field.IsStatic || lines.Count >= 240)
            {
                continue;
            }

            var bare = TeamAttrBareName(field.Name);
            if (seen.Contains(bare) || TeamAttrIsSecret(bare))
            {
                continue;
            }

            object value;
            try
            {
                value = field.GetValue(obj);
            }
            catch
            {
                continue;
            }

            if (TeamAttrTake(bare, field.FieldType, value, lines, seen))
            {
                continue;
            }

            if (nested != null && TeamAttrNestable(bare, value))
            {
                nested.Add(new KeyValuePair<string, object>(bare, value));
            }
        }

        if (nested == null || nestedOut == null)
        {
            return;
        }

        var used = 0;
        for (var i = 0; i < nested.Count && used < 8; i++)
        {
            var child = nested[i].Value;
            if (!TeamAttrWorthNesting(nested[i].Key, child))
            {
                continue;
            }

            used++;
            var inner = new List<string>();
            var innerSeen = new HashSet<string>(StringComparer.Ordinal);
            CollectTeamAttrScalars(child, inner, null, innerSeen, false);
            if (inner.Count == 0)
            {
                continue;
            }

            inner.Sort(StringComparer.Ordinal);
            nestedOut.Append('\n').Append(nested[i].Key).Append(" {");
            for (var k = 0; k < inner.Count; k++)
            {
                nestedOut.Append("\n  ").Append(nested[i].Key).Append('.').Append(inner[k]);
            }

            nestedOut.Append("\n}");
        }
    }

    private static bool TeamAttrTake(string name, Type type, object value, List<string> lines, HashSet<string> seen)
    {
        if (!TeamAttrIsScalar(type) && !(value is string))
        {
            return false;
        }

        if (value == null)
        {
            return true;
        }

        var text = Convert.ToString(value) ?? "";
        if (text.Length == 0)
        {
            return true;
        }

        if (text.Length > 160)
        {
            text = text.Substring(0, 160);
        }

        text = text.Replace("\r", " ").Replace("\n", " ");
        seen.Add(name);
        lines.Add(name + "=" + text);
        return true;
    }

    private static bool TeamAttrIsScalar(Type type)
    {
        if (type == null)
        {
            return false;
        }

        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal);
    }

    private static bool TeamAttrNestable(string name, object value)
    {
        if (value == null || value is string || value is IEnumerable)
        {
            return false;
        }

        var type = value.GetType();
        if (type.IsPrimitive || type.IsEnum)
        {
            return false;
        }

        var full = type.FullName ?? "";
        if (full.StartsWith("UnityEngine", StringComparison.Ordinal)
            || full.StartsWith("System.", StringComparison.Ordinal))
        {
            return false;
        }

        return !TeamAttrSkipNest(name) && !TeamAttrSkipNest(type.Name);
    }

    private static bool TeamAttrWorthNesting(string name, object value)
    {
        var typeName = value.GetType().Name ?? "";
        var blob = (name + " " + typeName).ToLowerInvariant();
        if (blob.IndexOf("attr", StringComparison.Ordinal) >= 0
            || blob.IndexOf("point", StringComparison.Ordinal) >= 0
            || blob.IndexOf("element", StringComparison.Ordinal) >= 0
            || blob.IndexOf("vital", StringComparison.Ordinal) >= 0
            || blob.IndexOf("ability", StringComparison.Ordinal) >= 0
            || blob.IndexOf("status", StringComparison.Ordinal) >= 0
            || blob.IndexOf("crystal", StringComparison.Ordinal) >= 0)
        {
            return true;
        }

        return GetMember(value, "Recovery") != null || GetMember(value, "recovery") != null;
    }

    private static bool TeamAttrIsSecret(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return true;
        }

        var n = name.ToLowerInvariant();
        return n.IndexOf("token", StringComparison.Ordinal) >= 0
               || n.IndexOf("password", StringComparison.Ordinal) >= 0
               || n.IndexOf("session", StringComparison.Ordinal) >= 0;
    }

    private static bool TeamAttrSkipNest(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return true;
        }

        var n = name.ToLowerInvariant();
        return n.IndexOf("item", StringComparison.Ordinal) >= 0
               || n.IndexOf("skill", StringComparison.Ordinal) >= 0
               || n.IndexOf("magic", StringComparison.Ordinal) >= 0
               || n.IndexOf("equip", StringComparison.Ordinal) >= 0
               || n.IndexOf("sprite", StringComparison.Ordinal) >= 0
               || n.IndexOf("icon", StringComparison.Ordinal) >= 0
               || n.IndexOf("pet", StringComparison.Ordinal) >= 0;
    }

    private static string TeamAttrBareName(string name)
    {
        if (name != null
            && name.StartsWith("<", StringComparison.Ordinal)
            && name.EndsWith(">k__BackingField", StringComparison.Ordinal))
        {
            return name.Substring(1, name.Length - 1 - ">k__BackingField".Length);
        }

        return name ?? "";
    }

    private static string TeamAttrText(object obj, params string[] names)
    {
        if (obj == null || names == null)
        {
            return "?";
        }

        for (var i = 0; i < names.Length; i++)
        {
            try
            {
                var value = GetMember(obj, names[i]);
                if (value == null)
                {
                    continue;
                }

                var text = Convert.ToString(value) ?? "";
                if (text.Length > 0)
                {
                    return text;
                }
            }
            catch
            {
                // ignore
            }
        }

        return "?";
    }
}
