using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

public static partial class SeqChapterTestUi
{
    private static int _aiLearnBout;
    private static int _aiLearnBoutBattle = int.MinValue;
    private static int _aiLearnWatchBattle = int.MinValue;
    private static string _aiLearnTickKey = "";

    /// <summary>跟「记录百人怪物组」同一个开关。傻瓜包该开关不编译进可用路径。</summary>
    private static bool AiLearnSwitchOn()
    {
        return EnableDojoRosterRecord && _dojoRosterOn;
    }

    /// <summary>发包钩子：开关开着且人在百人地图时进 Rewrite，以便记下实际发出的包。</summary>
    private static bool AiLearnWantsBattleHook()
    {
        return AiLearnSwitchOn() && IsOnDojoBattleMap();
    }

    /// <summary>开关开着、人在百人地图、并且已经读到关卡，才记这一场。</summary>
    private static bool SuperAiLearnRecording()
    {
        int layer;
        string how;
        return AiLearnWantsBattleHook() && TryReadDojoStageLayer(out layer, out how);
    }

    /// <summary>怪物名+等级对上优先。普通百人对不上时才用地图名「第N道场」。噩梦只认十连窗口里对上的层，不把「第N关」当成层数。</summary>
    private static bool TryReadDojoStageLayer(out int layer, out string how)
    {
        layer = 0;
        how = "";
        if (TryGetLockedDojoLayer(out layer, out how))
        {
            return true;
        }

        int floor;
        string floorName;
        int mapResId;
        if (!TryGetCurrentMapInfo(out floor, out floorName, out mapResId) || floor != DojoBattleFloor)
        {
            return false;
        }

        if (!TryParseDojoLayerFromName(floorName, out layer) || layer <= 0)
        {
            return false;
        }

        how = "地图";
        return true;
    }

    private static void TickAiLearn()
    {
        if (!AiLearnSwitchOn())
        {
            return;
        }

        try
        {
            var inBattle = Convert.ToBoolean(GetStaticMember("BattleDataHolder", "IsInBattle") ?? false);
            if (!inBattle)
            {
                _aiLearnTickKey = "";
                _aiLearnWatchBattle = int.MinValue;
                ResetAiLearnBattleTrack();
                if (!IsOnDojoBattleMap())
                {
                    ResetAiLearnBout();
                }

                ClearDojoMatchLock();
                return;
            }

            if (!IsOnDojoBattleMap())
            {
                return;
            }

            var battleIndex = Convert.ToInt32(GetStaticMember("BattleDataHolder", "BattleIndex") ?? -1);
            if (battleIndex != _aiLearnWatchBattle)
            {
                _aiLearnWatchBattle = battleIndex;
                _aiLearnTickKey = "";
                ResetAiLearnBattleTrack();
            }

            TryLockDojoMatch(battleIndex);
            if (!SuperAiLearnRecording())
            {
                return;
            }

            LogAiLearnCreateIfNeeded(battleIndex);
            PollAiLearnActionPackets();

            var cmdRunning = false;
            try
            {
                var bm = GetManagerInstance("BattleManager");
                cmdRunning = bm != null && Convert.ToBoolean(GetMember(bm, "CmdRunningFlag") ?? false);
            }
            catch
            {
                // ignore
            }

            if (cmdRunning)
            {
                return;
            }

            var turn = GetSuperAiBattleTurn();
            var key = battleIndex + "|" + turn;
            if (key == _aiLearnTickKey)
            {
                return;
            }

            if (!_superAiActive)
            {
                CollectSuperAiRoundUnits();
            }

            _aiLearnTickKey = key;
            LogAiLearnTurn(battleIndex, turn);
        }
        catch (Exception ex)
        {
            WriteAiLearnLog("TickAiLearn EX: " + RootMessage(ex));
        }
    }

    private static void ResetAiLearnBout()
    {
        _aiLearnBout = 0;
        _aiLearnBoutBattle = int.MinValue;
    }

    private static void NoteAiLearnDojoBout(int battleIndex)
    {
        if (_aiLearnBoutBattle == battleIndex)
        {
            return;
        }

        _aiLearnBoutBattle = battleIndex;
        _aiLearnBout++;
    }

    private static void ResetAiLearnBattleTrack()
    {
        _aiLearnFullBattle = int.MinValue;
        _aiLearnFullTurn = int.MinValue;
        _aiLearnCreateLogged = int.MinValue;
        _aiLearnSeenBlobs.Clear();
    }

    private static void WriteAiLearnLog(string message)
    {
        try
        {
            EnsureLogPath();
            if (string.IsNullOrEmpty(_aiLearnLogPath))
            {
                var dir = Path.GetDirectoryName(_logPath ?? "") ?? "";
                _aiLearnLogPath = string.IsNullOrEmpty(dir)
                    ? AiLearnLogFileName
                    : Path.Combine(dir, AiLearnLogFileName);
            }

            var line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")
                       + " [pid=" + Process.GetCurrentProcess().Id + "] "
                       + (message ?? "")
                       + Environment.NewLine;
            lock (AiLearnLogLock)
            {
                using (var fs = new FileStream(
                           _aiLearnLogPath,
                           FileMode.Append,
                           FileAccess.Write,
                           FileShare.ReadWrite))
                using (var sw = new StreamWriter(fs, Encoding.UTF8))
                {
                    sw.Write(line);
                }
            }
        }
        catch
        {
            // ignore
        }
    }

    private static void LogAiLearnCreateIfNeeded(int battleIndex)
    {
        try
        {
            if (!SuperAiLearnRecording() || _aiLearnCreateLogged == battleIndex)
            {
                return;
            }

            _aiLearnCreateLogged = battleIndex;
            var replay = GetManagerInstance("BattleRelpayManager");
            var raw = GetMember(replay, "createBattleInfo") as byte[];
            var mode = GetSuperAiBattleModeFlag();
            WriteAiLearnLog("===== 开战 battle=" + battleIndex
                            + " type=" + mode + " " + FormatSuperAiBattleType(mode)
                            + " bytes=" + (raw == null ? 0 : raw.Length) + " =====");
            if (raw != null && raw.Length > 0)
            {
                WriteAiLearnLog("[开战包] " + AiLearnHex(raw));
            }
        }
        catch (Exception ex)
        {
            WriteAiLearnLog("开战记录失败 " + RootMessage(ex));
        }
    }

    private static void LogAiLearnTurn(int battleIndex, int turn)
    {
        try
        {
            if (!SuperAiLearnRecording())
            {
                return;
            }

            NoteAiLearnDojoBout(battleIndex);
            var updateOnly = _aiLearnFullBattle == battleIndex && _aiLearnFullTurn == turn;
            var replay = GetManagerInstance("BattleRelpayManager");
            var nowRound = Convert.ToInt32(GetMember(replay, "nowRound") ?? -1);
            int layer;
            string how;
            if (!TryReadDojoStageLayer(out layer, out how))
            {
                layer = 0;
                how = "";
            }

            var layerText = layer > 0
                ? (" layer=" + layer + (string.IsNullOrEmpty(how) ? "" : " " + how))
                : " layer=?";
            layerText += " 场次=" + _aiLearnBout;
            if (!updateOnly)
            {
                _aiLearnFullBattle = battleIndex;
                _aiLearnFullTurn = turn;
                WriteAiLearnLog("===== 第" + (turn + 1) + "回合 battle=" + battleIndex
                                + " turn=" + turn + " nowRound=" + nowRound + layerText
                                + " boss=" + _superAiIsBossBattle
                                + " spec=" + (_superAiSpecialRuleId ?? "")
                                + " =====");
                LogAiLearnReplayBlob(replay, "发来·玩家", "roundBattlePlayerInfo", nowRound, "Proto_SC_BattlePlayer");
                LogAiLearnReplayBlob(replay, "发来·角色", "roundCharInfo", nowRound, "Proto_SC_BattleChar");
                WriteAiLearnLog("[场面]");
                for (var i = 0; i < _superAiUnits.Count; i++)
                {
                    var u = _superAiUnits[i];
                    var side = u.Mine ? (u.IsPlayer ? "我人" : "我宠") : "敌";
                    WriteAiLearnLog("  " + side + " #" + u.Idx
                                    + " " + (u.Name ?? "?")
                                    + " lv=" + u.Level
                                    + " hp=" + u.Hp + "/" + u.MaxHp
                                    + " mp=" + u.Mp + "/" + u.MaxMp
                                    + " bc=0x" + u.Bc.ToString("X")
                                    + (string.IsNullOrEmpty(u.Status) ? "" : " " + u.Status)
                                    + (u.Unable ? " 无法行动" : "")
                                    + (u.Mine ? "" : " " + FormatSuperAiEnemyRole(u.EnemyRole))
                                    + (string.IsNullOrEmpty(u.Uid) ? "" : " uid=" + u.Uid));
                }
            }
            else
            {
                WriteAiLearnLog("[我方操作·更新] 第" + (turn + 1) + "回合 battle=" + battleIndex + layerText);
            }

            if (!_superAiActive)
            {
                WriteAiLearnLog("[我方操作] 见本回合发包");
                return;
            }

            WriteAiLearnLog("[我方操作] 锚点=" + FormatSuperAiFocusAnchorShort()
                            + " 交接=" + FormatSuperAiHandoffShort()
                            + " 攻防序=" + (_superAiRewriteAtkDef ? "开" : "关")
                            + (_superAiPotionPlanNote.Length > 0 ? " " + _superAiPotionPlanNote.Replace("\n", " | ") : ""));
            if (_superAiPlannedCmds.Count == 0)
            {
                WriteAiLearnLog("  （无规划）");
                return;
            }

            for (var i = 0; i < _superAiPlannedCmds.Count; i++)
            {
                var c = _superAiPlannedCmds[i];
                var packet = string.IsNullOrEmpty(c.Str) ? "(不代发)" : c.Str;
                WriteAiLearnLog("  " + (c.Forced ? "[强制] " : "")
                                + (c.Actor ?? "")
                                + " 包=" + packet
                                + (string.IsNullOrEmpty(c.Label) ? "" : " " + c.Label.Replace("\n", " | ")));
            }
        }
        catch (Exception ex)
        {
            WriteAiLearnLog("回合记录失败 " + RootMessage(ex));
        }
    }

    private static void PollAiLearnActionPackets()
    {
        try
        {
            if (!SuperAiLearnRecording())
            {
                return;
            }

            var replay = GetManagerInstance("BattleRelpayManager");
            var dict = GetMember(replay, "roundActionInfo") as IDictionary;
            if (dict == null)
            {
                return;
            }

            foreach (DictionaryEntry kv in dict)
            {
                var round = Convert.ToInt32(kv.Key);
                var raw = kv.Value as byte[];
                var tag = "action:" + round + ":" + AiLearnBlobTag(raw);
                if (!_aiLearnSeenBlobs.Add(tag))
                {
                    continue;
                }

                WriteAiLearnLog("[发来·行动] round=" + round + " bytes=" + (raw == null ? 0 : raw.Length));
                var msg = TryReadNetMsg("Proto_SC_BattleAction", raw);
                var text = Convert.ToString(GetProp(msg, "Str") ?? GetMember(msg, "Str") ?? "");
                if (!string.IsNullOrEmpty(text))
                {
                    WriteAiLearnLog(text);
                }
                else if (msg == null && raw != null && raw.Length > 0)
                {
                    WriteAiLearnLog("  解码失败");
                }

                if (raw != null && raw.Length > 0)
                {
                    WriteAiLearnLog("[行动包] " + AiLearnHex(raw));
                }
            }
        }
        catch (Exception ex)
        {
            WriteAiLearnLog("行动包记录失败 " + RootMessage(ex));
        }
    }

    private static void LogAiLearnReplayBlob(
        object replay, string title, string field, int round, string protoType)
    {
        var dict = GetMember(replay, field) as IDictionary;
        byte[] raw = null;
        if (dict != null && dict.Contains(round))
        {
            raw = dict[round] as byte[];
        }

        var tag = field + ":" + round + ":" + AiLearnBlobTag(raw);
        if (!_aiLearnSeenBlobs.Add(tag))
        {
            return;
        }

        WriteAiLearnLog("[" + title + "] round=" + round + " bytes=" + (raw == null ? 0 : raw.Length));
        var msg = TryReadNetMsg(protoType, raw);
        if (msg == null)
        {
            if (raw != null && raw.Length > 0)
            {
                WriteAiLearnLog("  解码失败");
            }
        }
        else
        {
            var header = FormatProtoScalars(msg);
            if (header.Length > 0)
            {
                WriteAiLearnLog("  " + header);
            }

            foreach (var p in msg.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                if (!p.CanRead || p.GetIndexParameters().Length > 0)
                {
                    continue;
                }

                if (p.Name == "Parser" || p.Name == "Descriptor")
                {
                    continue;
                }

                object val;
                try
                {
                    val = p.GetValue(msg, null);
                }
                catch
                {
                    continue;
                }

                if (val == null || val is string || val is byte[] || !(val is IEnumerable))
                {
                    continue;
                }

                foreach (var item in (IEnumerable)val)
                {
                    if (item == null)
                    {
                        continue;
                    }

                    WriteAiLearnLog("  " + FormatProtoScalars(item));
                }
            }
        }

        if (raw != null && raw.Length > 0)
        {
            WriteAiLearnLog("[" + title + "包] " + AiLearnHex(raw));
        }
    }

    private static void LogAiLearnSentPacket(string original, string sent)
    {
        try
        {
            if (!SuperAiLearnRecording())
            {
                return;
            }

            var turn = GetSuperAiBattleTurn();
            var battle = Convert.ToInt32(GetStaticMember("BattleDataHolder", "BattleIndex") ?? -1);
            if (string.Equals(original ?? "", sent ?? "", StringComparison.Ordinal))
            {
                WriteAiLearnLog("[发包] battle=" + battle + " turn=" + turn + " 发出=" + (sent ?? ""));
            }
            else
            {
                WriteAiLearnLog("[发包] battle=" + battle + " turn=" + turn
                                + " 原=" + (original ?? "")
                                + " 发出=" + (sent ?? ""));
            }
        }
        catch
        {
            // ignore
        }
    }

    private static object TryReadNetMsg(string typeName, byte[] data)
    {
        if (data == null || data.Length == 0 || string.IsNullOrEmpty(typeName))
        {
            return null;
        }

        var msgType = FindType(typeName);
        var net = FindType("NetManager");
        if (msgType == null || net == null)
        {
            return null;
        }

        foreach (var m in net.GetMethods(BindingFlags.Public | BindingFlags.Static))
        {
            if (m.Name != "ReadMsg" || !m.IsGenericMethodDefinition)
            {
                continue;
            }

            var ps = m.GetParameters();
            if (ps.Length < 1 || ps[0].ParameterType != typeof(byte[]))
            {
                continue;
            }

            var g = m.MakeGenericMethod(msgType);
            var args = ps.Length == 1
                ? new object[] { data }
                : new object[] { data, null };
            return g.Invoke(null, args);
        }

        return null;
    }

    private static string FormatProtoScalars(object obj)
    {
        if (obj == null)
        {
            return "";
        }

        var sb = new StringBuilder();
        foreach (var p in obj.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (!p.CanRead || p.GetIndexParameters().Length > 0)
            {
                continue;
            }

            if (p.Name == "Parser" || p.Name == "Descriptor")
            {
                continue;
            }

            object val;
            try
            {
                val = p.GetValue(obj, null);
            }
            catch
            {
                continue;
            }

            if (val == null)
            {
                continue;
            }

            if (val is string s)
            {
                if (s.Length == 0)
                {
                    continue;
                }

                if (sb.Length > 0)
                {
                    sb.Append(' ');
                }

                sb.Append(p.Name).Append('=').Append(s.Replace("\r", " ").Replace("\n", "\\n"));
                continue;
            }

            var t = val.GetType();
            if (t.IsPrimitive || t.IsEnum)
            {
                if (sb.Length > 0)
                {
                    sb.Append(' ');
                }

                sb.Append(p.Name).Append('=').Append(Convert.ToString(val, CultureInfo.InvariantCulture));
                continue;
            }

            if (val is byte[] raw)
            {
                if (sb.Length > 0)
                {
                    sb.Append(' ');
                }

                sb.Append(p.Name).Append("=bytes:").Append(raw.Length);
                continue;
            }

            if (val is ICollection col)
            {
                if (sb.Length > 0)
                {
                    sb.Append(' ');
                }

                sb.Append(p.Name).Append("=n:").Append(col.Count);
            }
        }

        return sb.ToString();
    }

    private static string AiLearnBlobTag(byte[] data)
    {
        if (data == null)
        {
            return "null";
        }

        unchecked
        {
            var h = data.Length;
            var step = data.Length > 64 ? data.Length / 32 : 1;
            if (step < 1)
            {
                step = 1;
            }

            for (var i = 0; i < data.Length; i += step)
            {
                h = (h * 31) + data[i];
            }

            if (data.Length > 0)
            {
                h = (h * 31) + data[data.Length - 1];
            }

            return data.Length + ":" + h.ToString("X");
        }
    }

    private static string AiLearnHex(byte[] data)
    {
        if (data == null || data.Length == 0)
        {
            return "";
        }

        const int cap = 65536;
        var n = data.Length > cap ? cap : data.Length;
        var sb = new StringBuilder(n * 2 + 24);
        for (var i = 0; i < n; i++)
        {
            sb.Append(data[i].ToString("x2"));
        }

        if (data.Length > cap)
        {
            sb.Append("…截断").Append(data.Length);
        }

        return sb.ToString();
    }
}
