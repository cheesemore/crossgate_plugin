using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

/// <summary>
/// 中控「洗礼查看」。只读队长背包里的洗礼项链，原始属性交回中控。
/// 卖哪些格子由中控发来。一键鉴定走 6 级宝石那套鉴定道具，直到背包里没有未鉴定的。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const string BaptismViewNecklace = "洗礼的项链";
    private const int BaptismAppraiseMaxFails = 5;

    private static readonly string[] BaptismAttrNames =
    {
        "攻击", "防御", "敏捷", "精神", "回复",
        "毒抗", "睡抗", "石抗", "醉抗", "乱抗", "忘抗",
        "必杀", "反击", "命中", "闪避",
        "生命", "魔法", "魅力", "魔攻", "魔抗",
    };

    private static readonly string[] BaptismEquipFields =
    {
        "AttackPower", "DefencePower", "Agility", "MagicPower", "Recovery",
        "Poison", "Sleep", "Stone", "Drunk", "Confusion", "Amnesia",
        "ModCritical", "ModCounter", "ModHitrate", "ModAvoid",
        "Hp", "Forcepoint", "FixCharm", "Adm", "Rss",
    };

    private static readonly string[] BaptismCfgFields =
    {
        "Attack", "Defence", "Agility", "Magic", "Recovery",
        "Poison", "Sleep", "Stone", "Drunk", "Confusion", "Amnesia",
        "Critical", "Counter", "Hitrate", "Avoid",
        "Hp", "Fp", "Charisma", "Adm", "Rss",
    };

    private static bool _baptismSellActive;
    private static bool _baptismAppraiseActive;
    private static int _baptismJobTries;
    private static int _baptismJobDone;
    private static int _baptismJobIndex = -1;
    private static long _baptismJobSinceMs;
    private static long _baptismJobDelayUntilMs;
    private static bool _baptismJobSent;
    private static string _baptismJobUid = "";
    private static List<int> _baptismSellIndexes;

    /// <summary>成功以「已查看」开头。第二行 baptview1。</summary>
    public static string TryViewBaptismFromControl()
    {
        var uid = GetCaptainUid();
        if (string.IsNullOrEmpty(uid))
        {
            SetControlResult(false, "读不到队长");
            return "读不到队长";
        }

        var items = GetItemDatasFromUid(uid);
        if (items == null)
        {
            SetControlResult(false, "读不到队长背包");
            return "读不到队长背包";
        }

        var sb = new StringBuilder();
        sb.Append("已查看\nbaptview1\ncaptain\t").Append(PetViewCell(PetViewCaptainName()));
        var count = 0;
        for (var i = FloraHealBagStart; i < items.Count; i++)
        {
            var data = BaptismSlotData(items[i]);
            if (data == null || !BaptismReadyNameEquals(data, BaptismViewNecklace))
            {
                continue;
            }

            count++;
            var index = Convert.ToInt32(GetMember(data, "Index") ?? i);
            var name = BaptismInstanceName(data);
            var unknown = BaptismLooksUnidentified(data) ? 1 : 0;
            var bound = IsBoundItem(data) ? 1 : 0;
            sb.Append("\nitem\t").Append(index)
                .Append('\t').Append(bound)
                .Append('\t').Append(unknown)
                .Append('\t').Append(PetViewCell(name));
            if (unknown == 0)
            {
                BaptismAppendAttrs(sb, data);
            }
        }

        var msg = sb.ToString();
        SetControlResult(true, msg);
        Tip("洗礼查看：队长背包 " + count + " 条");
        WriteLog("baptism-view captain=" + uid + " n=" + count);
        return msg;
    }

    public static string TryStartBaptismSellFromControl(string indexes)
    {
        if (_baptismSellActive || _baptismAppraiseActive)
        {
            SetControlResult(false, "洗礼操作还在进行");
            return "洗礼操作还在进行";
        }

        var uid = GetCaptainUid();
        if (string.IsNullOrEmpty(uid))
        {
            SetControlResult(false, "读不到队长");
            return "读不到队长";
        }

        var list = BaptismParseIndexes(indexes);
        if (list.Count == 0)
        {
            SetControlResult(false, "没有要卖的格子");
            return "没有要卖的格子";
        }

        _baptismSellActive = true;
        _baptismJobUid = uid;
        _baptismSellIndexes = list;
        _baptismJobTries = 0;
        _baptismJobSent = false;
        _baptismJobSinceMs = NowMs();
        _baptismJobDelayUntilMs = 0;
        SetControlResult(true, "进行中 卖项链");
        WriteLog("baptism-sell start " + indexes);
        return "已启动";
    }

    public static string TryStartBaptismAppraiseFromControl()
    {
        if (_gem6Active)
        {
            SetControlResult(false, "请先停宝石传递");
            return "请先停宝石传递";
        }

        if (_baptismSellActive || _baptismAppraiseActive)
        {
            SetControlResult(false, "洗礼操作还在进行");
            return "洗礼操作还在进行";
        }

        var uid = GetCaptainUid();
        if (string.IsNullOrEmpty(uid))
        {
            SetControlResult(false, "读不到队长");
            return "读不到队长";
        }

        string name;
        if (!BaptismFindUnappraised(uid, out _baptismJobIndex, out name))
        {
            SetControlResult(true, "已鉴定 没有未鉴定道具");
            return "已鉴定 没有未鉴定道具";
        }

        _baptismAppraiseActive = true;
        _baptismJobUid = uid;
        _baptismJobTries = 0;
        _baptismJobDone = 0;
        _baptismJobSent = false;
        _gem6WorkUid = uid;
        _gem6AppraiseUseUnbind = GetPlayerBoundGold(uid) <= 0;
        _gem6AppraisePayPicked = false;
        _baptismJobSinceMs = NowMs();
        _baptismJobDelayUntilMs = 0;
        SetControlResult(true, "进行中 鉴定");
        WriteLog("baptism-appraise start");
        return "已启动";
    }

    private static void TickBaptismView()
    {
        try
        {
            if (_baptismSellActive)
            {
                TickBaptismSell();
            }
            else if (_baptismAppraiseActive)
            {
                TickBaptismAppraise();
            }
        }
        catch (Exception ex)
        {
            WriteLog("baptism-view EX " + RootMessage(ex));
            BaptismJobStop(false, "异常");
        }
    }

    private static void TickBaptismSell()
    {
        var now = NowMs();
        if (_baptismJobDelayUntilMs > 0 && now < _baptismJobDelayUntilMs)
        {
            return;
        }

        var left = BaptismSellStillThere(_baptismJobUid, _baptismSellIndexes);
        if (left.Count == 0)
        {
            BaptismJobStop(true, "已卖出 " + _baptismSellIndexes.Count + " 条");
            return;
        }

        if (!_baptismJobSent || now - _baptismJobSinceMs >= 4000)
        {
            _baptismJobTries++;
            if (_baptismJobTries > 3)
            {
                BaptismJobStop(false, "没卖掉 格子" + BaptismJoin(left));
                return;
            }

            if (!BaptismSendSell(_baptismJobUid, left))
            {
                BaptismJobStop(false, "出售发包失败");
                return;
            }

            _baptismJobSent = true;
            _baptismJobSinceMs = now;
            _baptismJobDelayUntilMs = now + 800;
            SetControlResult(true, "进行中 卖格子" + BaptismJoin(left));
        }
    }

    private static void TickBaptismAppraise()
    {
        var now = NowMs();
        if (_baptismJobDelayUntilMs > 0 && now < _baptismJobDelayUntilMs)
        {
            return;
        }

        if (IsInBattleNow())
        {
            SetControlResult(true, "进行中 战斗中等鉴定");
            return;
        }

        _gem6WorkUid = _baptismJobUid;
        if (Gem6AppraiseDialogOpen())
        {
            if (TryHandleGem6AppraiseDialog())
            {
                _baptismJobSinceMs = now;
                _baptismJobDelayUntilMs = now + 800;
            }

            SetControlResult(true, "进行中 鉴定确认");
            return;
        }

        _gem6AppraisePayPicked = false;
        string name;
        int index;
        if (!BaptismFindUnappraised(_baptismJobUid, out index, out name))
        {
            var note = _baptismJobDone > 0
                ? "已鉴定 " + _baptismJobDone + " 件"
                : "已鉴定 没有未鉴定道具";
            BaptismJobStop(true, note);
            return;
        }

        if (_baptismJobSent && _baptismJobIndex == index)
        {
            if (now - _baptismJobSinceMs < Gem6AppraiseWaitMs)
            {
                return;
            }

            var boundNow = GetPlayerBoundGold(_baptismJobUid);
            if (!_gem6AppraiseUseUnbind && boundNow <= 0)
            {
                _gem6AppraiseUseUnbind = true;
            }

            _baptismJobTries++;
            _baptismJobSent = false;
            if (_baptismJobTries >= BaptismAppraiseMaxFails)
            {
                BaptismJobStop(false, "鉴定失败超过" + BaptismAppraiseMaxFails + "次 格" + index + " " + name);
                return;
            }
        }

        if (_baptismJobIndex != index)
        {
            if (_baptismJobSent)
            {
                _baptismJobDone++;
            }

            _baptismJobIndex = index;
            _baptismJobTries = 0;
        }

        var flg = _gem6AppraiseUseUnbind ? 6 : 0;
        if (!Gem6TrySendAppraise(_baptismJobUid, index, flg))
        {
            BaptismJobStop(false, "鉴定发包失败 格" + index);
            return;
        }

        _baptismJobSent = true;
        _baptismJobSinceMs = now;
        SetControlResult(true, "进行中 鉴定 " + name + " 格" + index
                               + " 已完成" + _baptismJobDone);
        WriteLog("baptism-appraise idx=" + index + " flg=" + flg + " name=" + name);
    }

    private static void BaptismAppendAttrs(StringBuilder sb, object data)
    {
        var equip = GetMember(data, "Equip") ?? GetProp(data, "Equip");
        var itemId = Convert.ToInt32(GetMember(data, "Id") ?? GetProp(data, "Id") ?? 0);
        var cfg = TryGetItemConfigById(itemId);
        for (var i = 0; i < BaptismAttrNames.Length; i++)
        {
            var value = equip == null ? 0 : Convert.ToInt32(GetMember(equip, BaptismEquipFields[i]) ?? 0);
            var min = cfg == null ? 0 : Convert.ToInt32(GetMember(cfg, BaptismCfgFields[i] + "Min") ?? 0);
            var max = cfg == null ? 0 : Convert.ToInt32(GetMember(cfg, BaptismCfgFields[i] + "Max") ?? 0);
            if (value == 0 && min == 0 && max == 0)
            {
                continue;
            }

            sb.Append("\nattr\t").Append(BaptismAttrNames[i])
                .Append('\t').Append(value)
                .Append('\t').Append(min)
                .Append('\t').Append(max);
        }
    }

    private static bool BaptismLooksUnidentified(object data)
    {
        return BaptismNeedsAppraise(data);
    }

    /// <summary>只认显示名里的问号。问号消失就换下一格。Flg 置上是鉴定完成，不能再拿来当未鉴定。</summary>
    private static bool BaptismNeedsAppraise(object data)
    {
        if (data == null)
        {
            return false;
        }

        var name = Convert.ToString(GetMember(data, "Name") ?? "") ?? "";
        var secret = Convert.ToString(GetMember(data, "Secretname") ?? "") ?? "";
        var shown = string.IsNullOrWhiteSpace(name) ? secret : name;
        return shown.IndexOf('？') >= 0 || shown.IndexOf('?') >= 0;
    }

    private static bool BaptismFindUnappraised(string uid, out int index, out string name)
    {
        index = -1;
        name = "";
        var items = GetItemDatasFromUid(uid);
        if (items == null)
        {
            return false;
        }

        for (var i = FloraHealBagStart; i < items.Count; i++)
        {
            var data = BaptismSlotData(items[i]);
            if (data == null || !BaptismNeedsAppraise(data))
            {
                continue;
            }

            var fromData = GetMember(data, "Index") ?? GetProp(data, "Index");
            var idx = fromData == null ? i : Convert.ToInt32(fromData);
            index = idx >= FloraHealBagStart ? idx : i;
            name = BaptismInstanceName(data);
            return true;
        }

        return false;
    }

    private static List<int> BaptismSellStillThere(string uid, List<int> indexes)
    {
        var left = new List<int>();
        if (indexes == null)
        {
            return left;
        }

        var items = GetItemDatasFromUid(uid);
        for (var n = 0; n < indexes.Count; n++)
        {
            var want = indexes[n];
            if (want < FloraHealBagStart || items == null)
            {
                continue;
            }

            var still = false;
            for (var i = FloraHealBagStart; i < items.Count; i++)
            {
                var data = BaptismSlotData(items[i]);
                if (data == null)
                {
                    continue;
                }

                var index = Convert.ToInt32(GetMember(data, "Index") ?? i);
                if (index != want)
                {
                    continue;
                }

                var name = Convert.ToString(GetMember(data, "Name") ?? "") ?? "";
                var secret = Convert.ToString(GetMember(data, "Secretname") ?? "") ?? "";
                still = name == BaptismViewNecklace || secret == BaptismViewNecklace;
                break;
            }

            if (still)
            {
                left.Add(want);
            }
        }

        return left;
    }

    private static bool BaptismSendSell(string uid, List<int> indexes)
    {
        try
        {
            var act = GetManagerInstance("ActivityManager");
            MethodInfo send = null;
            if (act != null)
            {
                foreach (var method in act.GetType().GetMethods(
                             BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (method.Name == "SentMulitOperateItem" && method.GetParameters().Length == 3)
                    {
                        send = method;
                        break;
                    }
                }
            }

            if (act == null || send == null)
            {
                return false;
            }

            var listType = send.GetParameters()[2].ParameterType;
            var list = Activator.CreateInstance(listType) as IList;
            var elem = listType.IsGenericType ? listType.GetGenericArguments()[0] : null;
            var indexProp = elem?.GetProperty("Index");
            if (list == null || elem == null || indexProp == null || !indexProp.CanWrite)
            {
                return false;
            }

            for (var i = 0; i < indexes.Count; i++)
            {
                var row = Activator.CreateInstance(elem);
                indexProp.SetValue(row, indexes[i], null);
                list.Add(row);
            }

            send.Invoke(act, new object[] { "批量出售装备", uid, list });
            WriteLog("baptism-sell send n=" + indexes.Count);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("baptism-sell EX " + RootMessage(ex));
            return false;
        }
    }

    private static List<int> BaptismParseIndexes(string text)
    {
        var list = new List<int>();
        if (string.IsNullOrEmpty(text))
        {
            return list;
        }

        var parts = text.Split(new[] { ',', '，', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            int index;
            if (!int.TryParse(parts[i], out index) || index < FloraHealBagStart || list.Contains(index))
            {
                continue;
            }

            list.Add(index);
        }

        return list;
    }

    private static object BaptismSlotData(object item)
    {
        if (item == null || Convert.ToInt32(GetMember(item, "useFlag") ?? 0) != 1)
        {
            return null;
        }

        return GetMember(item, "data") ?? GetProp(item, "data");
    }

    private static string BaptismInstanceName(object data)
    {
        var name = Convert.ToString(GetMember(data, "Name") ?? "") ?? "";
        if (!string.IsNullOrWhiteSpace(name))
        {
            return name.Trim();
        }

        var secret = Convert.ToString(GetMember(data, "Secretname") ?? "") ?? "";
        return secret.Trim();
    }

    private static string BaptismJoin(List<int> indexes)
    {
        if (indexes == null || indexes.Count == 0)
        {
            return "";
        }

        var sb = new StringBuilder();
        for (var i = 0; i < indexes.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(',');
            }

            sb.Append(indexes[i]);
        }

        return sb.ToString();
    }

    private static void BaptismJobStop(bool ok, string note)
    {
        _baptismSellActive = false;
        _baptismAppraiseActive = false;
        _baptismJobSent = false;
        _baptismSellIndexes = null;
        Tip((ok ? "洗礼查看：" : "洗礼查看失败：") + (note ?? ""));
        SetControlResult(ok, note ?? "");
        WriteLog("baptism-job stop ok=" + ok + " " + note);
    }
}
