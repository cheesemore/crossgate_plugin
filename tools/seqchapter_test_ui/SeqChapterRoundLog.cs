using System;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// 回合指令日志。只在 AI 开着时记。面板在屏幕左边，开关在 AI 页下方。
/// 下一场战斗开始时清掉上一场。
/// </summary>
public static partial class SeqChapterTestUi
{
    private static bool _aiRoundLogOn;
    private static readonly List<string> _aiRoundLines = new List<string>();
    private static int _aiRoundBattle = int.MinValue;
    private static int _aiRoundTurn = int.MinValue;
    private static int _aiRoundBlockStart = -1;
    private static string _aiRoundPlayerAct = "自动";
    private static string _aiRoundPlayerAct2 = "";
    private static string _aiRoundPetAct = "自动";
    private static bool _aiRoundNoPet;
    private static int _aiRoundTakeoverBattle = int.MinValue;
    private static string _aiRoundLastKey = "";
    private static string _aiCmdReason = "";
    private static bool _aiRoundDirty = true;
    private static object _aiRoundGo;
    private static object _aiRoundText;

    private static void ToggleAiRoundLog()
    {
        _aiRoundLogOn = !_aiRoundLogOn;
        _aiRoundDirty = true;
        Tip(_aiRoundLogOn ? "回合指令日志已开启" : "回合指令日志已关闭");
        WriteLog("AI round log " + _aiRoundLogOn);
        RefreshAiRoundLogPanel();
        if (_tab == TabSuperAi)
        {
            ClearBody();
            BuildSuperAiBody();
            RefreshTabButtonLabels();
        }
    }

    private static void AiRoundLogBeginBattle(int battle)
    {
        if (battle < 0 || battle == _aiRoundBattle)
        {
            return;
        }

        _aiRoundBattle = battle;
        _aiRoundTurn = int.MinValue;
        _aiRoundBlockStart = -1;
        _aiRoundPlayerAct = "自动";
        _aiRoundPlayerAct2 = "";
        _aiRoundPetAct = "自动";
        _aiRoundNoPet = false;
        _aiRoundTakeoverBattle = int.MinValue;
        _aiRoundLastKey = "";
        _aiRoundLines.Clear();
        _aiRoundLines.Add("新战斗");
        _aiRoundDirty = true;
        RefreshAiRoundLogPanel();
    }

    private static void AiRoundLogNoteTakeover()
    {
        if (!_superAiActive || _aiRoundBattle < 0 || _aiRoundTakeoverBattle == _aiRoundBattle)
        {
            return;
        }

        _aiRoundTakeoverBattle = _aiRoundBattle;
        _aiRoundLines.Add(DescribeAiTakeover());
        _aiRoundDirty = true;
        RefreshAiRoundLogPanel();
    }

    private static string DescribeAiTakeover()
    {
        if (_superAiTakeoverFailed)
        {
            return "接管失败，开战信息没齐";
        }

        if (SuperAiPkBattleTypeNow())
        {
            return "AIPK接管";
        }

        if (!_superAiIsBossBattle)
        {
            return "非首领战，不接管";
        }

        if (_superAiDojoMode)
        {
            return "AI百人 · " + FormatSuperAiHandoffShort();
        }

        if (_superAiRelicMode)
        {
            return "AI魔物，人物交给自动";
        }

        if (_superAiIllusionMode)
        {
            return "AI魔域 · " + FormatSuperAiHandoffShort();
        }

        var title = "";
        try
        {
            title = FormatSuperAiBattleTitle();
        }
        catch
        {
            title = "";
        }

        if (string.IsNullOrEmpty(title))
        {
            title = "首领战";
        }

        return title + " · " + FormatSuperAiHandoffShort();
    }

    private static void NoteAiRoundDecision(string actor, bool taken, string action, string reason)
    {
        if (!_superAiActive)
        {
            return;
        }

        var turn = 0;
        try
        {
            turn = GetSuperAiBattleTurn();
        }
        catch
        {
            turn = 0;
        }

        var key = _aiRoundBattle + "|" + turn + "|" + (actor ?? "") + "|" + taken
                  + "|" + (action ?? "") + "|" + (reason ?? "");
        if (key == _aiRoundLastKey)
        {
            return;
        }

        _aiRoundLastKey = key;
        if (turn != _aiRoundTurn)
        {
            _aiRoundTurn = turn;
            _aiRoundBlockStart = _aiRoundLines.Count;
            _aiRoundPlayerAct = "自动";
            _aiRoundPlayerAct2 = "";
            _aiRoundPetAct = "自动";
            _aiRoundNoPet = false;
        }

        var text = taken ? ShortAiRoundAct(action) : "自动";
        if (string.Equals(actor, "宠", StringComparison.Ordinal))
        {
            if (taken || _aiRoundPetAct == "自动")
            {
                _aiRoundPetAct = text;
            }
        }
        else if (string.Equals(actor, "人物二动", StringComparison.Ordinal))
        {
            _aiRoundNoPet = true;
            if (taken || string.IsNullOrEmpty(_aiRoundPlayerAct2) || _aiRoundPlayerAct2 == "自动")
            {
                _aiRoundPlayerAct2 = text;
            }
        }
        else if (taken || _aiRoundPlayerAct == "自动")
        {
            _aiRoundPlayerAct = text;
        }

        RewriteAiRoundBlock(turn);

        while (_aiRoundLines.Count > 180)
        {
            _aiRoundLines.RemoveAt(0);
            if (_aiRoundBlockStart > 0)
            {
                _aiRoundBlockStart--;
            }
        }

        _aiRoundDirty = true;
        RefreshAiRoundLogPanel();
    }

    private static void RewriteAiRoundBlock(int turn)
    {
        if (_aiRoundBlockStart < 0)
        {
            _aiRoundBlockStart = _aiRoundLines.Count;
        }

        if (_aiRoundBlockStart > _aiRoundLines.Count)
        {
            _aiRoundBlockStart = _aiRoundLines.Count;
        }

        while (_aiRoundLines.Count > _aiRoundBlockStart)
        {
            _aiRoundLines.RemoveAt(_aiRoundLines.Count - 1);
        }

        _aiRoundLines.Add("");
        _aiRoundLines.Add("——— 第" + (turn + 1) + "回合——");
        _aiRoundLines.Add("集火" + AiRoundFocusName());

        var selfUid = "";
        var selfIdx = -1;
        try
        {
            selfUid = Convert.ToString(GetStaticMember("BattleDataHolder", "CurrentAccount") ?? "") ?? "";
            selfIdx = Convert.ToInt32(GetStaticMember("BattleDataHolder", "battlePlayerIndex") ?? -1);
        }
        catch
        {
            selfUid = "";
        }

        var shown = 0;
        var order = new List<int>();
        for (var i = 0; i < _superAiUnits.Count; i++)
        {
            var u = _superAiUnits[i];
            if (!u.Mine || !u.IsPlayer || u.Hp <= 0)
            {
                continue;
            }

            order.Add(i);
        }

        order.Sort(delegate(int a, int b)
        {
            return _superAiUnits[a].Idx.CompareTo(_superAiUnits[b].Idx);
        });
        for (var n = 0; n < order.Count && shown < 5; n++)
        {
            var u = _superAiUnits[order[n]];
            var self = (selfIdx >= 0 && u.Idx == selfIdx)
                       || (!string.IsNullOrEmpty(selfUid)
                           && string.Equals(u.Uid, selfUid, StringComparison.Ordinal));
            var playerAct = self ? AiRoundSelfPlayerText() : "自动";
            var petAct = self ? (_aiRoundNoPet ? "无" : _aiRoundPetAct) : "自动";
            var job = u.JobAncestry;
            if (string.IsNullOrEmpty(job))
            {
                job = u.JobName;
            }

            if (string.IsNullOrEmpty(job))
            {
                job = "?";
            }

            _aiRoundLines.Add((string.IsNullOrEmpty(u.Name) ? "?" : u.Name)
                              + "（" + job + "）人" + playerAct + " 宠" + petAct);
            shown++;
        }

        if (shown == 0)
        {
            _aiRoundLines.Add("（人未读到）人" + AiRoundSelfPlayerText()
                              + " 宠" + (_aiRoundNoPet ? "无" : _aiRoundPetAct));
        }
    }

    private static string AiRoundSelfPlayerText()
    {
        if (string.IsNullOrEmpty(_aiRoundPlayerAct2))
        {
            return _aiRoundPlayerAct;
        }

        return _aiRoundPlayerAct + "/" + _aiRoundPlayerAct2;
    }

    private static string AiRoundFocusName()
    {
        if (!string.IsNullOrEmpty(_superAiLastFocusAnchorName))
        {
            return _superAiLastFocusAnchorName;
        }

        if (SuperAiPkBattleTypeNow())
        {
            for (var i = 0; i < _superAiPkOrder.Count; i++)
            {
                SuperAiUnitSnap u;
                if (!TryFindSuperAiUnitByIdx(_superAiPkOrder[i], out u) || u.Hp <= 0)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(u.Name))
                {
                    return u.Name;
                }
            }
        }

        return "无";
    }

    private static string ShortAiRoundAct(string action)
    {
        if (string.IsNullOrEmpty(action))
        {
            return "代发";
        }

        var sb = new StringBuilder();
        var s = action.Trim();
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '#' || (c == 'L' && i + 1 < s.Length && s[i + 1] >= '0' && s[i + 1] <= '9'))
            {
                i++;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                {
                    i++;
                }

                i--;
                continue;
            }

            sb.Append(c);
        }

        var text = sb.ToString().Trim();
        return text.Length == 0 ? "代发" : text;
    }

    private static void RefreshAiRoundLogPanel()
    {
        var show = _superAiActive && _aiRoundLogOn;
        if (!show)
        {
            HideAiRoundLogPanel();
            return;
        }

        if (_canvasGo == null || IsUnityNull(_canvasGo))
        {
            return;
        }

        try
        {
            EnsureAiRoundLogGo();
            if (_aiRoundText == null || IsUnityNull(_aiRoundText))
            {
                return;
            }

            if (!_aiRoundDirty)
            {
                return;
            }

            _aiRoundDirty = false;
            SetText(_aiRoundText, FormatAiRoundLogText(), 12);
            try
            {
                SetProp(_aiRoundText, "alignment", EnumValue("UnityEngine.TextAnchor", "UpperLeft", 0));
            }
            catch
            {
                // ignore
            }
        }
        catch (Exception ex)
        {
            WriteLog("AI round log UI EX: " + RootMessage(ex));
        }
    }

    private static string FormatAiRoundLogText()
    {
        if (_aiRoundLines.Count == 0)
        {
            return "回合指令\n等待进入战斗";
        }

        var fit = 28;
        try
        {
            var screen = FindType("UnityEngine.Screen");
            var height = Convert.ToInt32(screen?.GetProperty("height")?.GetValue(null, null) ?? 640);
            fit = (height - 40) / 16;
            if (fit < 12)
            {
                fit = 12;
            }

            if (fit > 42)
            {
                fit = 42;
            }
        }
        catch
        {
            fit = 28;
        }

        var start = _aiRoundLines.Count > fit ? _aiRoundLines.Count - fit : 0;
        var sb = new StringBuilder();
        sb.Append("回合指令");
        for (var i = start; i < _aiRoundLines.Count; i++)
        {
            sb.Append('\n').Append(_aiRoundLines[i]);
        }

        return sb.ToString();
    }

    private static void EnsureAiRoundLogGo()
    {
        if (_aiRoundGo != null && !IsUnityNull(_aiRoundGo))
        {
            SetGoActive(_aiRoundGo, true);
            return;
        }

        var rtType = RequireType("UnityEngine.RectTransform");
        _aiRoundGo = CreateUiChild(_canvasGo, "RoundLog", rtType);
        var h = 560f;
        try
        {
            var screen = FindType("UnityEngine.Screen");
            var height = Convert.ToInt32(screen?.GetProperty("height")?.GetValue(null, null) ?? 640);
            h = height - 16f;
            if (h < 280f)
            {
                h = 280f;
            }

            if (h > 760f)
            {
                h = 760f;
            }
        }
        catch
        {
            h = 560f;
        }

        SetAnchoredTopLeft(RequireRect(_aiRoundGo, "roundlog"), 8f, -8f, 340f, h);
        var img = AddComp(_aiRoundGo, "UnityEngine.UI.Image");
        SetColor(img, 0.05f, 0.07f, 0.1f, 0.82f);
        try { SetProp(img, "raycastTarget", false); } catch { }
        var mask = FindType("UnityEngine.UI.RectMask2D");
        if (mask != null)
        {
            AddComp(_aiRoundGo, mask);
        }

        var textGo = CreateUiChild(_aiRoundGo, "T", rtType);
        var textRt = RequireRect(textGo, "roundlogt");
        StretchFull(textRt);
        SetProp(textRt, "offsetMin", Vec2(8f, 8f));
        SetProp(textRt, "offsetMax", Vec2(-8f, -8f));
        _aiRoundText = AddText(textGo);
        try { SetProp(_aiRoundText, "raycastTarget", false); } catch { }
        try
        {
            SetProp(_aiRoundText, "horizontalOverflow", EnumValue("UnityEngine.HorizontalWrapMode", "Wrap", 0));
            SetProp(_aiRoundText, "verticalOverflow", EnumValue("UnityEngine.VerticalWrapMode", "Overflow", 1));
            SetProp(_aiRoundText, "alignment", EnumValue("UnityEngine.TextAnchor", "UpperLeft", 0));
        }
        catch
        {
            // ignore
        }

        _aiRoundDirty = true;
    }

    private static void HideAiRoundLogPanel()
    {
        try
        {
            if (_aiRoundGo != null && !IsUnityNull(_aiRoundGo))
            {
                SetGoActive(_aiRoundGo, false);
            }
        }
        catch
        {
            // ignore
        }
    }
}
