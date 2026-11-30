using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// 中控「一键设置月卡」。没有游戏内按钮。
/// 本窗口每个在线角色：自动销毁勾上名字里带「羽毛」的项（红蓝凤凰羽毛），
/// 权益状态里销毁、贩卖魔石、疗伤打开，维修跟中控勾选。
/// 再改角色开关：屏蔽玩家设为全部，受伤停战关掉。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const long MonthCardStepMs = 400;
    private const int MonthCardShieldAll = 0x80;
    private const int MonthCardFullMembers = 0x8000;
    private const int MonthCardBattleInjury = 0x10;

    private static bool _monthCardActive;
    private static bool _monthCardRepair;
    private static string _monthCardNote = "";
    private static List<string> _monthCardUids;
    private static List<int> _monthCardDestroyIndexes;
    private static int _monthCardIndex;
    private static int _monthCardSent;
    private static int _monthCardFail;
    private static long _monthCardNextMs;

    /// <summary>中控一键设置月卡。repair 为真才打开自动维修，为假则关掉。成功以「已启动」开头。</summary>
    public static string TryStartMonthCardSetupFromControl(bool repair)
    {
        if (_monthCardActive)
        {
            return "一键设置月卡已在运行";
        }

        var uids = CollectTeamOrMultiUids();
        if (uids == null || uids.Count == 0)
        {
            SetControlResult(false, "没有在线角色");
            return "没有在线角色";
        }

        _monthCardActive = true;
        _monthCardRepair = repair;
        _monthCardUids = uids;
        _monthCardDestroyIndexes = ReadMonthCardDestroyIndexes();
        _monthCardIndex = 0;
        _monthCardSent = 0;
        _monthCardFail = 0;
        _monthCardNextMs = 0;
        _monthCardNote = "准备 0/" + uids.Count + (repair ? " 含维修" : " 不含维修");
        SetControlResult(false, "进行中 一键设置月卡");
        Tip(repair
            ? ("一键设置月卡：羽毛丢弃、屏蔽全部、受伤停战关、贩卖、疗伤、维修，" + uids.Count + "个角色")
            : ("一键设置月卡：羽毛丢弃、屏蔽全部、受伤停战关、贩卖、疗伤，维修关闭，" + uids.Count + "个角色"));
        WriteLog("month-card start n=" + uids.Count
                 + " repair=" + repair
                 + " destroyItems=" + (_monthCardDestroyIndexes != null ? _monthCardDestroyIndexes.Count : 0));
        return "已启动";
    }

    private static void TickMonthCard()
    {
        if (!_monthCardActive)
        {
            return;
        }

        var now = NowMs();
        if (_monthCardNextMs > 0 && now < _monthCardNextMs)
        {
            return;
        }

        if (_monthCardUids == null || _monthCardIndex >= _monthCardUids.Count)
        {
            FinishMonthCard();
            return;
        }

        var uid = _monthCardUids[_monthCardIndex];
        var ok = TryApplyMonthCard(uid, _monthCardRepair);
        if (ok)
        {
            _monthCardSent++;
        }
        else
        {
            _monthCardFail++;
        }

        _monthCardIndex++;
        _monthCardNote = "角色" + _monthCardIndex + "/" + _monthCardUids.Count
                         + " 已发" + _monthCardSent
                         + (_monthCardFail > 0 ? " 失败" + _monthCardFail : "");
        WriteLog("month-card send " + _monthCardIndex + "/" + _monthCardUids.Count
                 + " ok=" + ok + " uid尾" + TailUid(uid));
        if (_monthCardIndex >= _monthCardUids.Count)
        {
            FinishMonthCard();
            return;
        }

        _monthCardNextMs = now + MonthCardStepMs;
    }

    private static void FinishMonthCard()
    {
        var sent = _monthCardSent;
        var fail = _monthCardFail;
        var total = _monthCardUids != null ? _monthCardUids.Count : 0;
        var items = _monthCardDestroyIndexes != null ? _monthCardDestroyIndexes.Count : 0;
        var repair = _monthCardRepair;
        _monthCardActive = false;
        _monthCardUids = null;
        _monthCardDestroyIndexes = null;
        _monthCardNextMs = 0;
        var msg = "已尝试" + total + "个角色，发出" + sent + "次";
        if (fail > 0)
        {
            msg += "，失败" + fail;
        }

        msg += repair ? "，维修开" : "，维修关";
        if (items <= 0)
        {
            msg += "，销毁清单为空";
        }

        _monthCardNote = msg;
        SetControlResult(sent > 0, msg);
        Tip("一键设置月卡：" + msg);
        WriteLog("month-card done " + msg);
    }

    /// <summary>先勾羽毛丢弃，再四个权益开关，然后屏蔽全部并关掉受伤停战。</summary>
    private static bool TryApplyMonthCard(string uid, bool repair)
    {
        if (string.IsNullOrEmpty(uid))
        {
            return false;
        }

        var destroyOk = TrySendMonthCardDestroyAll(uid);
        var statusOk = TrySendMonthCardSwitches(uid, repair);
        var viewOk = TrySendMonthCardView(uid);
        return destroyOk && statusOk && viewOk;
    }

    private static bool TrySendMonthCardSwitches(string uid, bool repair)
    {
        try
        {
            var mgr = GetManagerInstance("ActivityManager");
            if (mgr == null)
            {
                WriteLog("month-card no ActivityManager");
                return false;
            }

            MethodInfo send = null;
            foreach (var m in mgr.GetType().GetMethods(
                         BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name != "SendMonthCardStatus")
                {
                    continue;
                }

                var ps = m.GetParameters();
                if (ps.Length >= 3
                    && ps[0].ParameterType == typeof(string)
                    && ps[1].ParameterType == typeof(string))
                {
                    send = m;
                    break;
                }
            }

            if (send == null)
            {
                WriteLog("month-card no SendMonthCardStatus");
                return false;
            }

            var status = new List<bool> { true, true, repair, true };
            var psAll = send.GetParameters();
            var args = new object[psAll.Length];
            args[0] = "更新权益状态";
            args[1] = uid;
            args[2] = status;
            for (var i = 3; i < psAll.Length; i++)
            {
                args[i] = psAll[i].HasDefaultValue ? psAll[i].DefaultValue : null;
            }

            send.Invoke(mgr, args);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("month-card status EX: " + RootMessage(ex));
            return false;
        }
    }

    private static bool TrySendMonthCardDestroyAll(string uid)
    {
        try
        {
            var protoType = FindType("Proto_CS_MonthCard");
            if (protoType == null)
            {
                WriteLog("month-card no Proto_CS_MonthCard");
                return false;
            }

            var proto = Activator.CreateInstance(protoType);
            SetMember(proto, "Type", "更新自动销毁");
            SetMember(proto, "KUid", uid);
            SetMember(proto, "IsDestroyCard", true);
            SetMember(proto, "IsDestroyCrystal", true);
            var map = GetProp(proto, "DestroyIndexMap") ?? GetMember(proto, "DestroyIndexMap");
            var added = 0;
            if (map != null && _monthCardDestroyIndexes != null)
            {
                var add = map.GetType().GetMethod("Add", new[] { typeof(int), typeof(bool) });
                if (add == null)
                {
                    WriteLog("month-card DestroyIndexMap.Add missing");
                    return false;
                }

                foreach (var index in _monthCardDestroyIndexes)
                {
                    add.Invoke(map, new object[] { index, true });
                    added++;
                }
            }

            var mgr = GetManagerInstance("ActivityManager");
            var send = mgr?.GetType().GetMethod(
                "SendMonthCardMsg",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (send == null)
            {
                WriteLog("month-card no SendMonthCardMsg");
                return false;
            }

            send.Invoke(mgr, new[] { proto });
            WriteLog("month-card destroy uid尾" + TailUid(uid) + " items=" + added);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("month-card destroy EX: " + RootMessage(ex));
            return false;
        }
    }

    /// <summary>屏蔽玩家设为全部，受伤停战关掉。其余开关不动。</summary>
    private static bool TrySendMonthCardView(string uid)
    {
        try
        {
            var player = GetPlayer(uid);
            if (player == null)
            {
                WriteLog("month-card view no player uid尾" + TailUid(uid));
                return false;
            }

            var etcObj = GetMember(player, "etcFlag");
            var flg = Convert.ToInt32(etcObj ?? 0);
            var newFlg = (flg | MonthCardShieldAll) & ~MonthCardFullMembers & ~MonthCardBattleInjury;
            var roleMgr = GetManagerInstance("RoleManager");
            var send = roleMgr?.GetType().GetMethod(
                "SendConfig",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(int), typeof(string) },
                null);
            if (roleMgr == null || send == null)
            {
                WriteLog("month-card view no SendConfig");
                return false;
            }

            send.Invoke(roleMgr, new object[] { newFlg, uid });
            try
            {
                var etcType = etcObj?.GetType();
                if (etcType != null && etcType.IsEnum)
                {
                    SetMember(player, "etcFlag", Enum.ToObject(etcType, newFlg));
                }
                else
                {
                    SetMember(player, "etcFlag", newFlg);
                }
            }
            catch
            {
                // 本地镜像失败不影响已经发出的开关包
            }

            WriteLog("month-card view uid尾" + TailUid(uid) + " flg " + flg + "->" + newFlg);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("month-card view EX: " + RootMessage(ex));
            return false;
        }
    }

    /// <summary>自动销毁里名字带「羽毛」的项。表里没有羽毛时仍勾上全部，避免空清单。</summary>
    private static List<int> ReadMonthCardDestroyIndexes()
    {
        var all = new List<int>();
        var feather = new List<int>();
        try
        {
            var cfg = GetManagerInstance("ConfigManager");
            var table = cfg == null
                ? null
                : cfg.GetType().GetMethod(
                    "GetTbMonthCardAutoDestroyConfig",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    ?.Invoke(cfg, null);
            var rows = table == null
                ? null
                : (GetProp(table, "DataList") ?? GetMember(table, "DataList")) as IEnumerable;
            if (rows == null)
            {
                WriteLog("month-card destroy table miss");
                return all;
            }

            foreach (var row in rows)
            {
                if (row == null)
                {
                    continue;
                }

                var raw = GetProp(row, "Index") ?? GetMember(row, "Index");
                if (raw == null)
                {
                    continue;
                }

                var index = Convert.ToInt32(raw);
                all.Add(index);
                var name = Convert.ToString(GetProp(row, "Name") ?? GetMember(row, "Name") ?? "");
                if (name.IndexOf("羽毛", StringComparison.Ordinal) >= 0)
                {
                    feather.Add(index);
                }
            }

            WriteLog("month-card destroy indexes all=" + all.Count + " feather=" + feather.Count);
        }
        catch (Exception ex)
        {
            WriteLog("month-card destroy indexes EX: " + RootMessage(ex));
        }

        return feather.Count > 0 ? feather : all;
    }
}
