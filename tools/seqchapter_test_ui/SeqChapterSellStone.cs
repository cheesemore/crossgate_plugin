using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// 中控「无月卡卖石头」。慎用页。
/// 背包「一键出售魔石」：确认后 SendActivity("远程出售魔石", uid, 0, 19)。
/// 本窗口每个在线角色各发一次，发完就结束。不走路、不找收购员、不切主控。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const long SellStoneStepMs = 400;

    private static bool _sellStoneActive;
    private static int _sellStoneIndex;
    private static int _sellStoneSent;
    private static int _sellStoneFail;
    private static long _sellStoneNextMs;
    private static string _sellStoneNote = "";
    private static List<string> _sellStoneUids = new List<string>();

    /// <summary>中控「无月卡卖石头」。成功以「已启动」开头。非队长立刻结束。</summary>
    public static string TryStartSellStoneFromControl()
    {
        if (!EnablePrivateSellStone)
        {
            SetControlResult(false, "未开放");
            return "未开放";
        }

        if (_sellStoneActive)
        {
            return "无月卡卖石头已在运行";
        }

        if (!IsLocalCaptain())
        {
            SetControlResult(true, "队员跟随");
            return "已启动 队员跟随";
        }

        if (_floraHealActive || _dojoRunActive || _dojoHellActive || _fullScriptActive
            || _brawlSignActive || _moneyFarmActive || _crystalChallengeActive
            || _saveGoldActive || _coinExActive || _brownActive || _escortActive || _relicActive || _chongyangActive
            || _petSplitActive || _hangNavActive)
        {
            SetControlResult(false, "请先停其它脚本");
            return "请先停其它脚本";
        }

        _sellStoneUids = SellStoneCollectUids();
        if (_sellStoneUids.Count == 0)
        {
            SetControlResult(false, "没有可卖的角色");
            return "没有可卖的角色";
        }

        _sellStoneActive = true;
        _sellStoneIndex = 0;
        _sellStoneSent = 0;
        _sellStoneFail = 0;
        _sellStoneNextMs = 0;
        _sellStoneNote = "准备出售 共" + _sellStoneUids.Count + "人";
        SetControlResult(false, "进行中 无月卡卖石头");
        Tip("无月卡卖石头已开启");
        WriteLog("sell-stone start n=" + _sellStoneUids.Count);
        RefreshScriptRunStatus();
        return "已启动";
    }

    private static void StopSellStone(string reason, bool success)
    {
        _sellStoneActive = false;
        _sellStoneNote = reason ?? "";
        SetControlResult(success, "无月卡卖石头 " + _sellStoneNote);
        Tip((success ? "无月卡卖石头成功：" : "无月卡卖石头失败：") + _sellStoneNote);
        WriteLog("sell-stone stop ok=" + success + " " + _sellStoneNote);
        RefreshScriptRunStatus();
    }

    private static void TickSellStone()
    {
        if (!_sellStoneActive)
        {
            return;
        }

        var now = NowMs();
        if (now < _sellStoneNextMs)
        {
            return;
        }

        if (_sellStoneUids == null || _sellStoneIndex >= _sellStoneUids.Count)
        {
            var note = "已出售" + _sellStoneSent + "人";
            if (_sellStoneFail > 0)
            {
                note += " 失败" + _sellStoneFail;
            }

            StopSellStone(note, _sellStoneSent > 0);
            return;
        }

        var uid = _sellStoneUids[_sellStoneIndex];
        _sellStoneIndex++;
        _sellStoneNextMs = now + SellStoneStepMs;
        if (SellStoneSend(uid))
        {
            _sellStoneSent++;
            _sellStoneNote = "已出售 " + _sellStoneIndex + "/" + _sellStoneUids.Count;
            WriteLog("sell-stone sent " + _sellStoneIndex + "/" + _sellStoneUids.Count + " 尾" + TailUid(uid));
        }
        else
        {
            _sellStoneFail++;
            _sellStoneNote = "发送失败 " + _sellStoneIndex + "/" + _sellStoneUids.Count;
            WriteLog("sell-stone fail " + _sellStoneIndex + "/" + _sellStoneUids.Count + " 尾" + TailUid(uid));
        }

        RefreshScriptRunStatus();
    }

    /// <summary>多控在线角色。没有多控名单时用当前主控。</summary>
    private static List<string> SellStoneCollectUids()
    {
        var uids = new List<string>();
        try
        {
            var teamMgr = GetManagerInstance("TeamManager");
            var multi = GetMember(teamMgr, "MultiInfo");
            var players = GetMember(multi, "Players") as IList;
            if (players != null)
            {
                foreach (var p in players)
                {
                    if (p == null)
                    {
                        continue;
                    }

                    var uid = Convert.ToString(GetMember(p, "Uid") ?? "");
                    var online = Convert.ToInt32(GetMember(p, "Online") ?? 0);
                    if (string.IsNullOrEmpty(uid) || online < 1 || uids.Contains(uid))
                    {
                        continue;
                    }

                    uids.Add(uid);
                }
            }
        }
        catch (Exception ex)
        {
            WriteLog("sell-stone roster EX " + RootMessage(ex));
        }

        if (uids.Count == 0)
        {
            var main = GetMainPlayerUidSafe();
            if (!string.IsNullOrEmpty(main))
            {
                uids.Add(main);
            }
        }

        return uids;
    }

    /// <summary>与背包确认出售相同：远程出售魔石，id=0，activityId=19。</summary>
    private static bool SellStoneSend(string uid)
    {
        if (string.IsNullOrEmpty(uid))
        {
            return false;
        }

        try
        {
            var actMgr = GetManagerInstance("ActivityManager");
            if (actMgr == null)
            {
                return false;
            }

            MethodInfo send = null;
            foreach (var method in actMgr.GetType().GetMethods(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (method.Name != "SendActivity")
                {
                    continue;
                }

                var ps = method.GetParameters();
                if (ps.Length >= 4
                    && ps[0].ParameterType == typeof(string)
                    && ps[1].ParameterType == typeof(string)
                    && ps[2].ParameterType == typeof(int)
                    && ps[3].ParameterType == typeof(int))
                {
                    send = method;
                    break;
                }
            }

            if (send == null)
            {
                return false;
            }

            var preferred = new object[] { "远程出售魔石", uid, 0, 19, "", 0 };
            var args = new object[send.GetParameters().Length];
            var parameters = send.GetParameters();
            for (var i = 0; i < parameters.Length; i++)
            {
                if (i < preferred.Length)
                {
                    args[i] = preferred[i];
                    continue;
                }

                args[i] = parameters[i].HasDefaultValue
                    ? parameters[i].DefaultValue
                    : (parameters[i].ParameterType == typeof(string) ? "" : Activator.CreateInstance(parameters[i].ParameterType));
            }

            send.Invoke(actMgr, args);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("sell-stone send EX " + RootMessage(ex));
            return false;
        }
    }
}
