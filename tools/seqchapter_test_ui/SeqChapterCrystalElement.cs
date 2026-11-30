using System;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// 中控私有：改水晶元素。本窗口小队最多 5 人，跳过佣兵。
/// 地水火风四个数加起来等于 10，只能 1 种或相邻的 2 种。
/// 发包跟水晶面板点确定一样：RoleManager.SendCrystal("调整属性", uid, 地, 水, 火, 风)。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int CrystalElemMaxPeople = 5;
    private const long CrystalElemGapMs = 800;

    private static bool _crystalElemActive;
    private static int _crystalElemEarth;
    private static int _crystalElemWater;
    private static int _crystalElemFire;
    private static int _crystalElemWind;
    private static List<string> _crystalElemUids;
    private static int _crystalElemIndex;
    private static int _crystalElemSent;
    private static int _crystalElemMiss;
    private static long _crystalElemNextMs;
    private static string _crystalElemNote = "";

    public static string TryStartCrystalElementFromControl(int earth, int water, int fire, int wind)
    {
        if (!EnablePrivateCrystalElement)
        {
            SetControlResult(false, "未开放");
            return "未开放";
        }

        if (_crystalElemActive)
        {
            FinishCrystalElem(true, "已停止");
            Tip("改水晶元素已停止");
            return "已启动";
        }

        string why;
        if (!CrystalElemValid(earth, water, fire, wind, out why))
        {
            SetControlResult(false, why);
            return why;
        }

        if (BrownOtherScriptBusy())
        {
            SetControlResult(false, "有别的脚本在跑");
            return "有别的脚本在跑";
        }

        var uids = GuildCollectFive();
        if (uids.Count > CrystalElemMaxPeople)
        {
            uids.RemoveRange(CrystalElemMaxPeople, uids.Count - CrystalElemMaxPeople);
        }

        if (uids.Count == 0)
        {
            SetControlResult(false, "没有可改的角色");
            return "没有可改的角色";
        }

        _crystalElemEarth = earth;
        _crystalElemWater = water;
        _crystalElemFire = fire;
        _crystalElemWind = wind;
        _crystalElemUids = uids;
        _crystalElemIndex = 0;
        _crystalElemSent = 0;
        _crystalElemMiss = 0;
        _crystalElemNextMs = 0;
        _crystalElemActive = true;
        _crystalElemNote = "准备 " + uids.Count + " 人";
        SetControlResult(false, "进行中 " + _crystalElemNote);
        Tip("改水晶元素已开启");
        WriteLog("crystal-elem start n=" + uids.Count
            + " " + earth + " " + water + " " + fire + " " + wind);
        RefreshScriptRunStatus();
        return "已启动";
    }

    private static void TickCrystalElem()
    {
        if (!_crystalElemActive)
        {
            return;
        }

        try
        {
            var now = NowMs();
            if (now < _crystalElemNextMs)
            {
                return;
            }

            if (_crystalElemUids == null || _crystalElemIndex >= _crystalElemUids.Count)
            {
                var note = "已改 " + _crystalElemSent + " 人 "
                    + _crystalElemEarth + " " + _crystalElemWater + " "
                    + _crystalElemFire + " " + _crystalElemWind;
                if (_crystalElemMiss > 0)
                {
                    note += "，没发出 " + _crystalElemMiss;
                }

                var need = _crystalElemUids == null ? 0 : _crystalElemUids.Count;
                var ok = need > 0 && _crystalElemMiss == 0 && _crystalElemSent >= need;
                FinishCrystalElem(ok, note);
                Tip("改水晶元素：" + note);
                return;
            }

            var uid = _crystalElemUids[_crystalElemIndex];
            var label = PlayerLabel(uid);
            if (!CrystalElemSend(uid))
            {
                _crystalElemMiss++;
                _crystalElemIndex++;
                SetCrystalElemNote(label + " 没发出");
                _crystalElemNextMs = now + CrystalElemGapMs;
                return;
            }

            _crystalElemSent++;
            _crystalElemIndex++;
            SetCrystalElemNote(label + " " + _crystalElemIndex + "/" + _crystalElemUids.Count);
            _crystalElemNextMs = now + CrystalElemGapMs;
        }
        catch (Exception ex)
        {
            FinishCrystalElem(false, "出错 " + RootMessage(ex));
            Tip("改水晶元素出错");
        }
    }

    private static void SetCrystalElemNote(string note)
    {
        _crystalElemNote = note ?? "";
        if (_crystalElemActive)
        {
            SetControlResult(false, "进行中 " + _crystalElemNote);
        }

        RefreshScriptRunStatus();
    }

    private static void FinishCrystalElem(bool ok, string note)
    {
        _crystalElemActive = false;
        _crystalElemNote = note ?? "";
        SetControlResult(ok, "改水晶元素 " + _crystalElemNote);
        WriteLog("crystal-elem stop ok=" + ok + " " + _crystalElemNote);
        RefreshScriptRunStatus();
    }

    /// <summary>地水火风。总和 10，1 种或相邻 2 种。地火、水风不行。</summary>
    private static bool CrystalElemValid(int earth, int water, int fire, int wind, out string why)
    {
        why = "";
        if (earth < 0 || water < 0 || fire < 0 || wind < 0)
        {
            why = "元素不能是负数";
            return false;
        }

        if (earth + water + fire + wind != 10)
        {
            why = "地水火风加起来要等于10";
            return false;
        }

        var vals = new[] { earth, water, fire, wind };
        var used = new List<int>();
        for (var i = 0; i < vals.Length; i++)
        {
            if (vals[i] > 0)
            {
                used.Add(i);
            }
        }

        if (used.Count < 1 || used.Count > 2)
        {
            why = "只能有1种或2种属性";
            return false;
        }

        if (used.Count == 2)
        {
            var a = used[0];
            var b = used[1];
            var adjacent = b - a == 1 || (a == 0 && b == 3);
            if (!adjacent)
            {
                why = "两种属性必须相邻，地火和水风不行";
                return false;
            }
        }

        return true;
    }

    private static bool CrystalElemSend(string uid)
    {
        try
        {
            var mgr = GetManagerInstance("RoleManager");
            if (mgr == null)
            {
                return false;
            }

            MethodInfo send = null;
            foreach (var m in mgr.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name != "SendCrystal")
                {
                    continue;
                }

                var ps = m.GetParameters();
                if (ps.Length == 6
                    && ps[0].ParameterType == typeof(string)
                    && ps[1].ParameterType == typeof(string)
                    && ps[2].ParameterType == typeof(int)
                    && ps[3].ParameterType == typeof(int)
                    && ps[4].ParameterType == typeof(int)
                    && ps[5].ParameterType == typeof(int))
                {
                    send = m;
                    break;
                }
            }

            if (send == null)
            {
                return false;
            }

            send.Invoke(mgr, new object[]
            {
                "调整属性",
                uid,
                _crystalElemEarth,
                _crystalElemWater,
                _crystalElemFire,
                _crystalElemWind,
            });
            return true;
        }
        catch
        {
            return false;
        }
    }
}
