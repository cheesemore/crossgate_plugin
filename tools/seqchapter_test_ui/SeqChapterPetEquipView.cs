using System;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// 中控「宠装查看」：只读所选窗口的队长背包，回报格子、分数和词条数值。
/// 词条名和上限由中控里预读的配置表补上，这里不读配置。
/// 不看身上装备、仓库、超银。
/// </summary>
public static partial class SeqChapterTestUi
{
    /// <summary>成功以「已查看」开头。第二行 petview1，后面是原始数值。</summary>
    public static string TryViewPetEquipFromControl()
    {
        var uid = GetCaptainUid();
        if (string.IsNullOrEmpty(uid))
        {
            SetControlResult(false, "读不到队长");
            return "读不到队长";
        }

        EnsurePetEquipItemIds();
        var items = GetItemDatasFromUid(uid);
        if (items == null)
        {
            SetControlResult(false, "读不到队长背包");
            return "读不到队长背包";
        }

        var rows = new List<string>();
        var scores = new List<int>();
        var levels = new List<int>();
        var grids = new List<int>();
        for (var i = PetComposeBagStart; i < items.Count; i++)
        {
            int level;
            int itemId;
            int index;
            if (!TryReadPetEquipSlot(items[i], i, out level, out itemId, out index) || index < PetComposeBagStart)
            {
                continue;
            }

            var data = GetMember(items[i], "data") ?? GetProp(items[i], "data");
            var attr = data == null ? null : (GetMember(data, "PetEquipAttr") ?? GetProp(data, "PetEquipAttr"));
            var score = PetViewInt(attr, "Score");
            rows.Add(FormatPetViewRaw(data, itemId, level, index, attr));
            scores.Add(score);
            levels.Add(level);
            grids.Add(index);
        }

        var order = new List<int>();
        for (var i = 0; i < rows.Count; i++)
        {
            order.Add(i);
        }

        order.Sort((a, b) =>
        {
            var c = scores[b].CompareTo(scores[a]);
            if (c != 0)
            {
                return c;
            }

            c = levels[b].CompareTo(levels[a]);
            if (c != 0)
            {
                return c;
            }

            return grids[a].CompareTo(grids[b]);
        });

        var sb = new StringBuilder();
        sb.Append("已查看\npetview1\ncaptain\t").Append(PetViewCell(PetViewCaptainName()));
        for (var n = 0; n < order.Count; n++)
        {
            sb.Append('\n').Append(rows[order[n]]);
        }

        var msg = sb.ToString();
        SetControlResult(true, msg);
        Tip("宠装查看：队长背包 " + rows.Count + " 件");
        WriteLog("pet-view captain=" + uid + " n=" + rows.Count);
        return msg;
    }

    private static string FormatPetViewRaw(object data, int itemId, int level, int index, object attr)
    {
        var part = PetViewPartOf(itemId);
        var bound = IsBoundItem(data) || PetViewBool(attr, "Bind");
        var sb = new StringBuilder();
        sb.Append("item\t").Append(index)
            .Append('\t').Append(level)
            .Append('\t').Append(part)
            .Append('\t').Append(PetViewInt(attr, "Score"))
            .Append('\t').Append(bound ? 1 : 0)
            .Append('\t').Append(PetViewCell(PetViewBagName(data)))
            .Append('\t').Append(PetViewCell(PetViewItemName(data, itemId)));
        if (attr == null)
        {
            return sb.ToString();
        }

        var baseType = PetViewInt(attr, "BaseAttrType");
        if (baseType > 0)
        {
            sb.Append("\nbase\t").Append(baseType).Append('\t').Append(PetViewInt(attr, "BaseAttrValue"));
        }

        for (var n = 1; n <= 6; n++)
        {
            var type = PetViewInt(attr, "RandAttr" + n + "Type");
            if (type <= 0)
            {
                continue;
            }

            sb.Append("\nrand\t").Append(type).Append('\t').Append(PetViewInt(attr, "RandAttr" + n + "Value"));
        }

        return sb.ToString();
    }

    private static string PetViewItemName(object data, int itemId)
    {
        var cfg = TryGetItemConfigById(itemId);
        var candidates = new[]
        {
            PetViewStr(cfg, "Secretname"),
            PetViewStr(cfg, "Name"),
            PetViewStr(data, "Secretname"),
            PetViewStr(data, "Name"),
        };
        for (var i = 0; i < candidates.Length; i++)
        {
            var text = candidates[i] == null ? "" : candidates[i].Trim();
            if (text.Length == 0 || text.IndexOf('？') >= 0 || text.IndexOf('?') >= 0)
            {
                continue;
            }

            return text;
        }

        return "";
    }

    private static string PetViewBagName(object data)
    {
        var name = PetViewStr(data, "Name");
        if (!string.IsNullOrWhiteSpace(name))
        {
            return name.Trim();
        }

        var secret = PetViewStr(data, "Secretname");
        return string.IsNullOrWhiteSpace(secret) ? "" : secret.Trim();
    }

    private static int PetViewPartOf(int itemId)
    {
        for (var part = 1; part <= PetComposePartCount; part++)
        {
            for (var lv = 1; lv <= 5; lv++)
            {
                if (PetEquipItemId(part, lv) == itemId)
                {
                    return part;
                }
            }
        }

        return 0;
    }

    private static string PetViewCaptainName()
    {
        try
        {
            var teamData = GetStaticMember("PlayerDataHolder", "teamData") as Array;
            if (teamData != null && teamData.Length > 0)
            {
                var slot0 = teamData.GetValue(0);
                if (slot0 != null && Convert.ToInt32(GetMember(slot0, "UseFlag") ?? 0) == 1)
                {
                    var player = GetMember(slot0, "Player");
                    var name = Convert.ToString(GetMember(player, "Name") ?? GetMember(player, "name") ?? "") ?? "";
                    if (!string.IsNullOrEmpty(name))
                    {
                        return name;
                    }
                }
            }
        }
        catch
        {
            // ignore
        }

        return "";
    }

    private static string PetViewCell(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        return text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }

    private static int PetViewInt(object obj, string name)
    {
        if (obj == null || string.IsNullOrEmpty(name))
        {
            return 0;
        }

        try
        {
            return Convert.ToInt32(GetProp(obj, name) ?? GetMember(obj, name) ?? 0);
        }
        catch
        {
            return 0;
        }
    }

    private static bool PetViewBool(object obj, string name)
    {
        if (obj == null)
        {
            return false;
        }

        try
        {
            var v = GetProp(obj, name) ?? GetMember(obj, name);
            return v is bool && (bool)v;
        }
        catch
        {
            return false;
        }
    }

    private static string PetViewStr(object obj, string name)
    {
        if (obj == null || string.IsNullOrEmpty(name))
        {
            return "";
        }

        try
        {
            return Convert.ToString(GetProp(obj, name) ?? GetMember(obj, name) ?? "") ?? "";
        }
        catch
        {
            return "";
        }
    }
}
