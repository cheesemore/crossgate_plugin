using System;
using System.Reflection;

/// <summary>
/// 中控「回登入点」。慎用页。更多菜单第 4 项，确认后 LoginManager.SendLoginGate。
/// 不是左下角回法兰（SendMenu(3,"-1")）。队员不发，战斗中不发。
/// </summary>
public static partial class SeqChapterTestUi
{
    public static string TryReturnLoginPointFromControl()
    {
        if (!EnablePrivateLoginGate)
        {
            SetControlResult(false, "未开放");
            return "未开放";
        }

        if (!IsLocalCaptain())
        {
            const string skip = "已跳过 不是队长";
            SetControlResult(true, skip);
            return skip;
        }

        if (IsInBattleNow())
        {
            const string battle = "战斗中无法回登入点";
            SetControlResult(false, battle);
            Tip(battle);
            return battle;
        }

        try
        {
            var login = GetManagerInstance("LoginManager");
            var send = login?.GetType().GetMethod(
                "SendLoginGate",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                Type.EmptyTypes,
                null);
            if (send == null)
            {
                const string miss = "没有回登入点接口";
                SetControlResult(false, miss);
                Tip(miss);
                return miss;
            }

            send.Invoke(login, null);
            const string done = "已回登入点";
            SetControlResult(true, done);
            Tip(done);
            WriteLog("login-gate sent");
            return done;
        }
        catch (Exception ex)
        {
            var why = RootMessage(ex);
            SetControlResult(false, why);
            Tip("回登入点失败");
            WriteLog("login-gate EX " + why);
            return why;
        }
    }
}
