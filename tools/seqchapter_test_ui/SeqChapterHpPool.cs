using System;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// 中控「打开血魔池」。慎用页。
/// 角色状态里的两个开关：SendHpFp("开启血池"/"关闭血池") 和 SendHpFp("开启魔池"/"关闭魔池")。
/// 血池、魔池阈值都设成 50：SendHpFp("血池阈值"/"魔池阈值", uid, 50)。
/// 只有队长窗口发。1 全队开，2 全队关，3 队长开、队员关。每包隔 400ms。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const long HpPoolStepMs = 400;
    private const int HpPoolRate = 50;
    private const int HpPoolStepsPerPerson = 4;

    private static bool _hpPoolActive;
    private static string _hpPoolNote = "";
    private static List<string> _hpPoolUids;
    private static List<string> _hpPoolTypes;
    private static List<int> _hpPoolRates;
    private static int _hpPoolPeople;
    private static int _hpPoolIndex;
    private static int _hpPoolSent;
    private static int _hpPoolFail;
    private static long _hpPoolNextMs;
    private static string _hpPoolModeName = "";

    /// <summary>中控打开血魔池。mode：1 全队开，2 全队关，3 队长开队员关。成功以「已启动」开头。</summary>
    public static string TryStartHpPoolFromControl(int mode)
    {
        if (!EnablePrivateHpPool)
        {
            SetControlResult(false, "未开放");
            return "未开放";
        }

        if (_hpPoolActive)
        {
            return "打开血魔池已在运行";
        }

        string modeName;
        if (mode == 1)
        {
            modeName = "全队开";
        }
        else if (mode == 2)
        {
            modeName = "全队关";
        }
        else if (mode == 3)
        {
            modeName = "队长开队员关";
        }
        else
        {
            SetControlResult(false, "模式无效");
            return "模式无效";
        }

        if (!IsLocalCaptain())
        {
            SetControlResult(true, "队员跟随");
            return "已启动 队员跟随";
        }

        var uids = CollectTeamOrMultiUids();
        if (uids == null || uids.Count == 0)
        {
            SetControlResult(false, "没有在线角色");
            return "没有在线角色";
        }

        var captain = GetCaptainUid();
        _hpPoolUids = new List<string>();
        _hpPoolTypes = new List<string>();
        _hpPoolRates = new List<int>();
        _hpPoolPeople = 0;
        foreach (var uid in uids)
        {
            if (string.IsNullOrEmpty(uid))
            {
                continue;
            }

            var on = mode == 1
                || (mode == 3 && string.Equals(uid, captain, StringComparison.Ordinal));
            QueueHpPool(uid, on ? "开启血池" : "关闭血池", 0);
            QueueHpPool(uid, on ? "开启魔池" : "关闭魔池", 0);
            QueueHpPool(uid, "血池阈值", HpPoolRate);
            QueueHpPool(uid, "魔池阈值", HpPoolRate);
            _hpPoolPeople++;
        }

        if (_hpPoolPeople == 0)
        {
            SetControlResult(false, "没有在线角色");
            return "没有在线角色";
        }

        _hpPoolActive = true;
        _hpPoolModeName = modeName;
        _hpPoolIndex = 0;
        _hpPoolSent = 0;
        _hpPoolFail = 0;
        _hpPoolNextMs = 0;
        _hpPoolNote = modeName + " 0/" + _hpPoolPeople;
        SetControlResult(false, "进行中 打开血魔池");
        Tip("打开血魔池：" + modeName);
        WriteLog("hp-pool start mode=" + mode + " n=" + _hpPoolPeople);
        RefreshScriptRunStatus();
        return "已启动";
    }

    private static void TickHpPool()
    {
        if (!_hpPoolActive)
        {
            return;
        }

        var now = NowMs();
        if (_hpPoolNextMs > 0 && now < _hpPoolNextMs)
        {
            return;
        }

        if (_hpPoolUids == null || _hpPoolIndex >= _hpPoolUids.Count)
        {
            FinishHpPool();
            return;
        }

        var uid = _hpPoolUids[_hpPoolIndex];
        var type = _hpPoolTypes != null && _hpPoolIndex < _hpPoolTypes.Count
            ? _hpPoolTypes[_hpPoolIndex]
            : "";
        var rate = _hpPoolRates != null && _hpPoolIndex < _hpPoolRates.Count
            ? _hpPoolRates[_hpPoolIndex]
            : 0;
        if (TrySendHpPoolSwitch(uid, type, rate))
        {
            _hpPoolSent++;
        }
        else
        {
            _hpPoolFail++;
        }

        _hpPoolIndex++;
        var donePeople = _hpPoolIndex / HpPoolStepsPerPerson;
        if (donePeople > _hpPoolPeople)
        {
            donePeople = _hpPoolPeople;
        }

        _hpPoolNote = _hpPoolModeName + " " + donePeople + "/" + _hpPoolPeople;
        _hpPoolNextMs = now + HpPoolStepMs;
        if (_hpPoolIndex >= _hpPoolUids.Count)
        {
            FinishHpPool();
        }
    }

    private static void FinishHpPool()
    {
        var ok = _hpPoolSent > 0;
        var note = _hpPoolModeName + " 已设置" + (_hpPoolSent / HpPoolStepsPerPerson) + "人";
        if (_hpPoolFail > 0)
        {
            note += " 失败" + _hpPoolFail;
        }

        _hpPoolActive = false;
        _hpPoolNote = note;
        SetControlResult(ok, note);
        Tip((ok ? "打开血魔池：" : "打开血魔池失败：") + note);
        WriteLog("hp-pool stop ok=" + ok + " " + note);
        RefreshScriptRunStatus();
    }

    private static void QueueHpPool(string uid, string type, int rate)
    {
        _hpPoolUids.Add(uid);
        _hpPoolTypes.Add(type);
        _hpPoolRates.Add(rate);
    }

    private static bool TrySendHpPoolSwitch(string uid, string type, int rate)
    {
        try
        {
            var role = GetManagerInstance("RoleManager");
            if (role == null || string.IsNullOrEmpty(uid) || string.IsNullOrEmpty(type))
            {
                return false;
            }

            var send = role.GetType().GetMethod(
                "SendHpFp",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(string), typeof(int) },
                null);
            if (send == null)
            {
                return false;
            }

            send.Invoke(role, new object[] { type, uid, rate });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("hp-pool send EX " + RootMessage(ex));
            return false;
        }
    }
}
