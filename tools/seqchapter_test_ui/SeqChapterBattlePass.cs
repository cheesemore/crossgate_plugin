using System;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// 中控「一键领取战令」。日常活动点奖励后的确认键。
/// 尊享特权卡（免费）是月卡页：SendDailyPass("领取月卡奖励", uid, 0)。
/// 战令是通行证页：SendDailyPass("领取通行证奖励", uid, 0)。
/// 本窗口每个在线角色两包都发，每包隔 400ms。Level 固定 0，一次领完能领的档。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const long BattlePassStepMs = 400;
    private const int BattlePassStepsPerPerson = 2;

    private static bool _battlePassActive;
    private static string _battlePassNote = "";
    private static List<string> _battlePassUids;
    private static List<string> _battlePassTypes;
    private static int _battlePassPeople;
    private static int _battlePassIndex;
    private static int _battlePassSent;
    private static int _battlePassFail;
    private static long _battlePassNextMs;

    private static void RunClaimBattlePass()
    {
        TryStartBattlePassFromControl();
    }

    /// <summary>中控一键领取战令。成功以「已启动」开头。</summary>
    public static string TryStartBattlePassFromControl()
    {
        if (_battlePassActive)
        {
            return "一键领取战令已在运行";
        }

        var uids = CollectTeamOrMultiUids();
        if (uids == null || uids.Count == 0)
        {
            SetControlResult(false, "没有在线角色");
            return "没有在线角色";
        }

        _battlePassUids = new List<string>();
        _battlePassTypes = new List<string>();
        _battlePassPeople = 0;
        foreach (var uid in uids)
        {
            if (string.IsNullOrEmpty(uid))
            {
                continue;
            }

            _battlePassUids.Add(uid);
            _battlePassTypes.Add("领取月卡奖励");
            _battlePassUids.Add(uid);
            _battlePassTypes.Add("领取通行证奖励");
            _battlePassPeople++;
        }

        if (_battlePassPeople == 0)
        {
            SetControlResult(false, "没有在线角色");
            return "没有在线角色";
        }

        _battlePassActive = true;
        _battlePassIndex = 0;
        _battlePassSent = 0;
        _battlePassFail = 0;
        _battlePassNextMs = 0;
        _battlePassNote = "0/" + _battlePassPeople;
        SetControlResult(false, "进行中 一键领取战令");
        Tip("一键领取战令：开始");
        WriteLog("battle-pass start n=" + _battlePassPeople);
        RefreshScriptRunStatus();
        return "已启动";
    }

    private static void TickBattlePass()
    {
        if (!_battlePassActive)
        {
            return;
        }

        var now = NowMs();
        if (_battlePassNextMs > 0 && now < _battlePassNextMs)
        {
            return;
        }

        if (_battlePassUids == null || _battlePassIndex >= _battlePassUids.Count)
        {
            FinishBattlePass();
            return;
        }

        var uid = _battlePassUids[_battlePassIndex];
        var type = _battlePassTypes != null && _battlePassIndex < _battlePassTypes.Count
            ? _battlePassTypes[_battlePassIndex]
            : "";
        if (TrySendDailyPass(type, uid))
        {
            _battlePassSent++;
        }
        else
        {
            _battlePassFail++;
        }

        _battlePassIndex++;
        var donePeople = _battlePassIndex / BattlePassStepsPerPerson;
        if (donePeople > _battlePassPeople)
        {
            donePeople = _battlePassPeople;
        }

        _battlePassNote = donePeople + "/" + _battlePassPeople;
        _battlePassNextMs = now + BattlePassStepMs;
        if (_battlePassIndex >= _battlePassUids.Count)
        {
            FinishBattlePass();
        }
    }

    private static void FinishBattlePass()
    {
        var ok = _battlePassSent > 0;
        var note = "已领取" + (_battlePassSent / BattlePassStepsPerPerson) + "人";
        if (_battlePassFail > 0)
        {
            note += " 失败" + _battlePassFail;
        }

        _battlePassActive = false;
        _battlePassNote = note;
        SetControlResult(ok, note);
        Tip((ok ? "一键领取战令：" : "一键领取战令失败：") + note);
        WriteLog("battle-pass stop ok=" + ok + " " + note);
        RefreshScriptRunStatus();
    }

    private static bool TrySendDailyPass(string type, string uid)
    {
        try
        {
            var act = GetManagerInstance("ActivityManager");
            if (act == null || string.IsNullOrEmpty(type) || string.IsNullOrEmpty(uid))
            {
                return false;
            }

            var send = act.GetType().GetMethod(
                "SendDailyPass",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(string), typeof(int) },
                null);
            if (send == null)
            {
                return false;
            }

            send.Invoke(act, new object[] { type, uid, 0 });
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("battle-pass send EX " + RootMessage(ex));
            return false;
        }
    }
}
