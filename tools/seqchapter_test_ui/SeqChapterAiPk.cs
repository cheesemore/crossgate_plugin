using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

/// <summary>
/// AIPK：只在 PVP（battleModeFlag = P_vs_P）接管。
/// 对方人物的集火顺序一场随机一次，本场固定。打不到就顺延，人都打不到再随机。
/// 人物按职业代发。弓箭手用乱射。巫师交给自动战斗。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int PkBattleTypePvp = 2;
    private const int PkChaosCastsPerBattle = 2;
    private const int PkSkillBarrage = 95;
    private const int PkSkillChaseMoon = 2005;
    private const int PkSkillSwift = 1006;
    private const int PkSkillKarma = 1010;
    private const int PkSkillQiGong = 4;
    private const int PkSkillChaos = 48;
    private const int PkSkillStone = 46;
    private const int PkJobArcher = 40;
    private const int PkJobSword = 10;
    private const int PkJobAxe = 20;
    private const int PkJobKnight = 30;
    private const int PkJobFighter = 140;

    private static bool _superAiPkMode;
    private static int _superAiPkOrderBattle = int.MinValue;
    private static int _superAiPkLogBattle = int.MinValue;
    private static int _superAiPkLogTurn = int.MinValue;
    private static string _superAiPkPosSig = "";
    private static bool _superAiPkPendingChaos;
    private static int _superAiPkPendingPriestIdx = -1;
    private static readonly List<int> _superAiPkOrder = new List<int>();
    private static readonly Dictionary<string, int> _superAiPkChaosUsed =
        new Dictionary<string, int>(StringComparer.Ordinal);
    private static readonly HashSet<int> _superAiPkPriestGuardClaimed = new HashSet<int>();
    private static readonly Random _superAiPkRng = new Random();
    private static readonly string[] PkPetPowerMagicNames =
    {
        "强力陨石魔法", "强力冰冻魔法", "强力火焰魔法", "强力风刃魔法",
    };
    private static readonly string[] PkPetBasicMagicNames =
    {
        "陨石魔法", "冰冻魔法", "火焰魔法", "风刃魔法",
    };

    private static bool SuperAiPkBattleTypeNow()
    {
        if (!_superAiPkMode || !_superAiActive)
        {
            return false;
        }

        if (!Convert.ToBoolean(GetStaticMember("BattleDataHolder", "IsInBattle") ?? false))
        {
            return false;
        }

        return GetSuperAiBattleModeFlag() == PkBattleTypePvp;
    }

    private static bool SuperAiPkTakingOver()
    {
        return SuperAiPkBattleTypeNow() && _superAiStartInfoReady && !_superAiTakeoverFailed;
    }

    private static void ClearSuperAiPkRound()
    {
        _superAiPkOrderBattle = int.MinValue;
        _superAiPkLogBattle = int.MinValue;
        _superAiPkLogTurn = int.MinValue;
        _superAiPkPosSig = "";
        _superAiPkPendingChaos = false;
        _superAiPkPendingPriestIdx = -1;
        _superAiPkOrder.Clear();
        _superAiPkChaosUsed.Clear();
        _superAiPkPriestGuardClaimed.Clear();
    }

    private static string SuppressSuperAiModesForPk()
    {
        var closed = new List<string>();
        if (_superAiDojoMode)
        {
            _superAiDojoMode = false;
            closed.Add("AI百人");
            WriteLog("AIPK关闭 AI百人");
        }

        if (_superAiRelicMode)
        {
            _superAiRelicMode = false;
            _superAiRelicBossBattle = -1;
            _superAiRelicBossIdx = -1;
            closed.Add("AI魔物");
            WriteLog("AIPK关闭 AI魔物");
        }

        if (_superAiIllusionMode)
        {
            _superAiIllusionMode = false;
            closed.Add("AI魔域");
            WriteLog("AIPK关闭 AI魔域");
        }

        return closed.Count == 0 ? "" : "，已关闭" + string.Join("、", closed.ToArray());
    }

    private static void ToggleSuperAiPkMode()
    {
        _superAiPkMode = !_superAiPkMode;
        var closed = "";
        if (_superAiPkMode)
        {
            closed = SuppressSuperAiModesForPk();
        }
        else
        {
            ClearSuperAiPkRound();
        }

        Tip((_superAiPkMode ? "AIPK已开启" : "AIPK已关闭") + closed);
        WriteLog("SuperAI pkMode=" + _superAiPkMode);
        if (_tab == TabSuperAi)
        {
            ClearBody();
            BuildSuperAiBody();
            RefreshTabButtonLabels();
        }
    }

    private static bool PkJobNameHas(SuperAiUnitSnap u, int ancestryId, string keyword, string exclude)
    {
        if (u.JobAncestryId == ancestryId)
        {
            return true;
        }

        var a = u.JobAncestry ?? "";
        var j = u.JobName ?? "";
        if (!string.IsNullOrEmpty(exclude)
            && (a.IndexOf(exclude, StringComparison.Ordinal) >= 0
                || j.IndexOf(exclude, StringComparison.Ordinal) >= 0))
        {
            return false;
        }

        return a.IndexOf(keyword, StringComparison.Ordinal) >= 0
               || j.IndexOf(keyword, StringComparison.Ordinal) >= 0;
    }

    private static bool PkIsArcher(SuperAiUnitSnap u)
    {
        return PkJobNameHas(u, PkJobArcher, "弓箭", null);
    }

    private static bool PkIsSwordAxeKnight(SuperAiUnitSnap u)
    {
        return PkIsSwordOrAxe(u)
               || PkJobNameHas(u, PkJobKnight, "骑士", "圣骑");
    }

    private static bool PkIsSwordOrAxe(SuperAiUnitSnap u)
    {
        return PkJobNameHas(u, PkJobSword, "剑士", "魔剑")
               || PkJobNameHas(u, PkJobAxe, "战斧", null);
    }

    private static bool PkIsFighter(SuperAiUnitSnap u)
    {
        return PkJobNameHas(u, PkJobFighter, "格斗", null);
    }

    private static int PkPlaceOf(int idx)
    {
        if (idx >= 0 && idx < SuperAiPlaceOfIndex.Length)
        {
            return SuperAiPlaceOfIndex[idx] % 10;
        }

        return idx % 10;
    }

    private static string PkRowLabel(int idx)
    {
        return PkPlaceOf(idx) >= 5 ? "前" : "后";
    }

    /// <summary>官方 CheckFront：双方都在后排，且各自前排还有活人，近战打不到。</summary>
    private static bool PkMeleeBlocked(int roleIndex, int targetIndex)
    {
        if (roleIndex % 10 >= 5 || targetIndex % 10 >= 5)
        {
            return false;
        }

        var blocked = 0;
        SuperAiUnitSnap front;
        if (TryFindSuperAiUnitByIdx(roleIndex + 5, out front) && front.Hp > 0)
        {
            blocked++;
        }

        if (TryFindSuperAiUnitByIdx(targetIndex + 5, out front) && front.Hp > 0)
        {
            blocked++;
        }

        return blocked == 2;
    }

    private static bool PkSkillCanHit(int actorIdx, SuperAiUnitSnap target, int techFlags)
    {
        if (target.Hp <= 0)
        {
            return false;
        }

        if ((techFlags & BtTargetCheckWeapon) != 0 && PkMeleeBlocked(actorIdx, target.Idx))
        {
            return false;
        }

        return true;
    }

    private static void RefreshSuperAiPkOrder()
    {
        if (!SuperAiPkBattleTypeNow())
        {
            return;
        }

        var battle = Convert.ToInt32(GetStaticMember("BattleDataHolder", "BattleIndex") ?? -1);
        if (battle != _superAiPkOrderBattle)
        {
            _superAiPkOrderBattle = battle;
            _superAiPkOrder.Clear();
            _superAiPkChaosUsed.Clear();
            _superAiPkPriestGuardClaimed.Clear();
            _superAiPkPosSig = "";
            _superAiPkLogBattle = int.MinValue;
            _superAiPkLogTurn = int.MinValue;
        }

        var living = new List<int>();
        var sig = new StringBuilder();
        for (var i = 0; i < _superAiUnits.Count; i++)
        {
            var u = _superAiUnits[i];
            if (u.Mine || !u.IsPlayer || u.Hp <= 0)
            {
                continue;
            }

            living.Add(u.Idx);
            if (sig.Length > 0)
            {
                sig.Append(",");
            }

            sig.Append(u.Idx).Append(":").Append(PkPlaceOf(u.Idx)).Append(":").Append(u.Hp);
        }

        var turn = GetSuperAiBattleTurn();
        var posSig = sig.ToString();
        if (battle != _superAiPkLogBattle || turn != _superAiPkLogTurn || posSig != _superAiPkPosSig)
        {
            _superAiPkLogBattle = battle;
            _superAiPkLogTurn = turn;
            _superAiPkPosSig = posSig;
            var sb = new StringBuilder();
            sb.Append("AIPK 对方人 turn=").Append(turn).Append(" n=").Append(living.Count);
            for (var i = 0; i < living.Count; i++)
            {
                SuperAiUnitSnap u;
                var name = TryFindSuperAiUnitByIdx(living[i], out u) ? (u.Name ?? "?") : "?";
                sb.Append(" #").Append(living[i]).Append(name)
                    .Append(PkRowLabel(living[i])).Append(PkPlaceOf(living[i]));
            }

            WriteLog(sb.ToString());
        }

        if (living.Count == 0)
        {
            return;
        }

        if (_superAiPkOrder.Count == 0)
        {
            for (var i = living.Count - 1; i > 0; i--)
            {
                var j = _superAiPkRng.Next(i + 1);
                var tmp = living[i];
                living[i] = living[j];
                living[j] = tmp;
            }

            _superAiPkOrder.AddRange(living);
            WriteLog("AIPK 集火顺序 " + FormatSuperAiPkOrderLine());
            return;
        }

        var still = new List<int>();
        for (var i = 0; i < _superAiPkOrder.Count; i++)
        {
            if (living.Contains(_superAiPkOrder[i]))
            {
                still.Add(_superAiPkOrder[i]);
            }
        }

        living.Sort();
        for (var i = 0; i < living.Count; i++)
        {
            if (!still.Contains(living[i]))
            {
                still.Add(living[i]);
            }
        }

        _superAiPkOrder.Clear();
        _superAiPkOrder.AddRange(still);
    }

    private static string FormatSuperAiPkOrderLine()
    {
        if (_superAiPkOrder.Count == 0)
        {
            return "集火顺序未定";
        }

        var sb = new StringBuilder();
        for (var i = 0; i < _superAiPkOrder.Count; i++)
        {
            if (i > 0)
            {
                sb.Append("→");
            }

            SuperAiUnitSnap u;
            var name = TryFindSuperAiUnitByIdx(_superAiPkOrder[i], out u) ? (u.Name ?? "?") : "?";
            sb.Append(name).Append("#").Append(_superAiPkOrder[i]);
        }

        return sb.ToString();
    }

    private static bool TryPkFirstFocus(out int idx, out string name)
    {
        idx = -1;
        name = "";
        for (var i = 0; i < _superAiPkOrder.Count; i++)
        {
            SuperAiUnitSnap u;
            if (!TryFindSuperAiUnitByIdx(_superAiPkOrder[i], out u))
            {
                continue;
            }

            if (u.Mine || !u.IsPlayer || u.Hp <= 0)
            {
                continue;
            }

            idx = u.Idx;
            name = u.Name ?? "?";
            return true;
        }

        return false;
    }

    private static bool TryPickPkAttackTarget(
        SuperAiUnitSnap actor, int techFlags, out int idx, out string name, out bool random)
    {
        idx = -1;
        name = "";
        random = false;
        for (var i = 0; i < _superAiPkOrder.Count; i++)
        {
            SuperAiUnitSnap u;
            if (!TryFindSuperAiUnitByIdx(_superAiPkOrder[i], out u))
            {
                continue;
            }

            if (u.Mine || !u.IsPlayer || !PkSkillCanHit(actor.Idx, u, techFlags))
            {
                continue;
            }

            idx = u.Idx;
            name = u.Name ?? "?";
            return true;
        }

        var pool = new List<int>();
        for (var i = 0; i < _superAiUnits.Count; i++)
        {
            var u = _superAiUnits[i];
            if (u.Mine || !PkSkillCanHit(actor.Idx, u, techFlags))
            {
                continue;
            }

            pool.Add(u.Idx);
        }

        if (pool.Count == 0)
        {
            for (var i = 0; i < _superAiUnits.Count; i++)
            {
                var u = _superAiUnits[i];
                if (!u.Mine && u.Hp > 0)
                {
                    pool.Add(u.Idx);
                }
            }
        }

        if (pool.Count == 0)
        {
            return false;
        }

        random = true;
        idx = pool[_superAiPkRng.Next(pool.Count)];
        SuperAiUnitSnap picked;
        name = TryFindSuperAiUnitByIdx(idx, out picked) ? (picked.Name ?? "?") : "?";
        return true;
    }

    private static bool TryPkAttackSkill(
        SuperAiUnitSnap player, int skillId, string keyword,
        out string str, out string label)
    {
        str = "";
        label = "";
        int skillIndex;
        int techIndex;
        int level;
        int targetFlags;
        string skillName;
        var mp = ResolveSuperAiPlayerMp(player);
        if (!TryResolveSuperAiPlayerSkillByIdOrName(
                player.Uid, mp, skillId, keyword,
                out skillIndex, out techIndex, out level, out skillName, out targetFlags))
        {
            return false;
        }

        int idx;
        string name;
        bool random;
        if (!TryPickPkAttackTarget(player, targetFlags, out idx, out name, out random))
        {
            WriteLog("AIPK 技能无目标 id=" + skillId + " " + (skillName ?? keyword));
            return false;
        }

        var sendTarget = ToSuperAiBattleCmdTarget(targetFlags, idx);
        str = "S|" + SuperAiHex(skillIndex) + "|" + SuperAiHex(techIndex) + "|"
              + SuperAiHex(sendTarget);
        if (string.IsNullOrEmpty(skillName))
        {
            skillName = keyword ?? "";
        }

        label = skillName + "L" + level + "→"
                + (random ? "随机" : "")
                + FormatSuperAiCmdTargetLabel(targetFlags, sendTarget, name, idx);
        return true;
    }

    private static int PkChaosCount(string uid)
    {
        if (string.IsNullOrEmpty(uid))
        {
            return PkChaosCastsPerBattle;
        }

        int n;
        _superAiPkChaosUsed.TryGetValue(uid, out n);
        return n;
    }

    private static void NotePkChaosSent(string uid)
    {
        if (string.IsNullOrEmpty(uid))
        {
            return;
        }

        _superAiPkChaosUsed[uid] = PkChaosCount(uid) + 1;
        WriteLog("AIPK 第1回合控制已发出 uid尾" + TailUid(uid));
    }

    private static int PkLivingEnemyPlayerCount()
    {
        var n = 0;
        for (var i = 0; i < _superAiUnits.Count; i++)
        {
            var u = _superAiUnits[i];
            if (!u.Mine && u.IsPlayer && u.Hp > 0)
            {
                n++;
            }
        }

        return n;
    }

    /// <summary>敌方只剩 1 个活人（不算宠），并且迅速果断打得到这个人。</summary>
    private static bool TryPkSwiftOnLastEnemyPlayer(
        SuperAiUnitSnap player, out string str, out string label)
    {
        str = "";
        label = "";
        if (PkLivingEnemyPlayerCount() != 1)
        {
            return false;
        }

        SuperAiUnitSnap target = default(SuperAiUnitSnap);
        var found = false;
        for (var i = 0; i < _superAiUnits.Count; i++)
        {
            var u = _superAiUnits[i];
            if (!u.Mine && u.IsPlayer && u.Hp > 0)
            {
                target = u;
                found = true;
                break;
            }
        }

        if (!found)
        {
            return false;
        }

        int skillIndex;
        int techIndex;
        int level;
        int targetFlags;
        string skillName;
        var mp = ResolveSuperAiPlayerMp(player);
        if (!TryResolveSuperAiPlayerSkillByIdOrName(
                player.Uid, mp, PkSkillSwift, "迅速果断",
                out skillIndex, out techIndex, out level, out skillName, out targetFlags))
        {
            return false;
        }

        if (!PkSkillCanHit(player.Idx, target, targetFlags))
        {
            return false;
        }

        var sendTarget = ToSuperAiBattleCmdTarget(targetFlags, target.Idx);
        str = "S|" + SuperAiHex(skillIndex) + "|" + SuperAiHex(techIndex) + "|"
              + SuperAiHex(sendTarget);
        if (string.IsNullOrEmpty(skillName))
        {
            skillName = "迅速果断";
        }

        label = skillName + "L" + level + "→"
                + FormatSuperAiCmdTargetLabel(targetFlags, sendTarget, target.Name, target.Idx);
        return true;
    }

    /// <summary>攻击无效打给还没有该状态的传教。同一回合已排上的传教不再重复。</summary>
    private static bool TryPkAtkInvalidOnPriest(
        SuperAiUnitSnap player, out string str, out string label)
    {
        str = "";
        label = "";
        int skillIndex;
        int techIndex;
        int level;
        int targetFlags;
        string skillName;
        var mp = ResolveSuperAiPlayerMp(player);
        if (!TryResolveSuperAiPlayerSkillByIdOrName(
                player.Uid, mp, SuperAiSkillIdAtkInvalid, "攻击无效",
                out skillIndex, out techIndex, out level, out skillName, out targetFlags))
        {
            return false;
        }

        SuperAiUnitSnap priest = default(SuperAiUnitSnap);
        var found = false;
        for (var i = 0; i < _superAiUnits.Count; i++)
        {
            var u = _superAiUnits[i];
            if (!u.Mine || !u.IsPlayer || u.Hp <= 0 || !IsSuperAiPriestJob(u))
            {
                continue;
            }

            if ((u.Bc & BcAtkInvalid) != 0 || _superAiPkPriestGuardClaimed.Contains(u.Idx))
            {
                continue;
            }

            if (!found || u.Idx < priest.Idx)
            {
                priest = u;
                found = true;
            }
        }

        if (!found)
        {
            return false;
        }

        var sendTarget = ToSuperAiBattleCmdTarget(targetFlags, priest.Idx);
        str = "S|" + SuperAiHex(skillIndex) + "|" + SuperAiHex(techIndex) + "|"
              + SuperAiHex(sendTarget);
        if (string.IsNullOrEmpty(skillName))
        {
            skillName = "攻击无效";
        }

        label = skillName + "L" + level + "→"
                + FormatSuperAiCmdTargetLabel(targetFlags, sendTarget, priest.Name, priest.Idx);
        _superAiPkPendingPriestIdx = priest.Idx;
        return true;
    }

    private static bool TryPkGuard(out string str, out string label)
    {
        str = "G";
        label = "防御";
        return true;
    }

    private static bool TryPkNormalAttack(SuperAiUnitSnap player, out string str, out string label)
    {
        str = "";
        label = "";
        int idx;
        string name;
        bool random;
        if (!TryPickPkAttackTarget(player, BtTargetCheckWeapon | BtTargetInEnemy, out idx, out name, out random))
        {
            return false;
        }

        str = "H|" + SuperAiHex(idx);
        label = (random ? "随机普攻→" : "普攻→") + name + "#" + idx;
        return true;
    }

    private static bool TryPkHealSkill(
        SuperAiUnitSnap player, int skillId, string keyword, out string str, out string label)
    {
        str = "";
        label = "";
        int skillIndex;
        int techIndex;
        int level;
        int targetFlags;
        string skillName;
        var mp = ResolveSuperAiPlayerMp(player);
        if (!TryResolveSuperAiPlayerSkillByIdOrName(
                player.Uid, mp, skillId, keyword,
                out skillIndex, out techIndex, out level, out skillName, out targetFlags))
        {
            return false;
        }

        var allowSelf = (targetFlags & BtTargetInMe) != 0
                        || (targetFlags & (BtTargetInMe | BtTargetInFriend | BtTargetInEnemy)) == 0;
        var allowFriend = (targetFlags & BtTargetInFriend) != 0
                          || (targetFlags & (BtTargetInMe | BtTargetInFriend | BtTargetInEnemy)) == 0;
        int idx;
        string name;
        if (!TryPickSuperAiLowestHpAlly(player, allowSelf, allowFriend, out idx, out name))
        {
            return false;
        }

        var sendTarget = ToSuperAiBattleCmdTarget(targetFlags, idx);
        str = "S|" + SuperAiHex(skillIndex) + "|" + SuperAiHex(techIndex) + "|"
              + SuperAiHex(sendTarget);
        if (string.IsNullOrEmpty(skillName))
        {
            skillName = string.IsNullOrEmpty(keyword) ? "补血" : keyword;
        }

        label = skillName + "L" + level + "→"
                + FormatSuperAiCmdTargetLabel(targetFlags, sendTarget, name, idx);
        return true;
    }

    private static bool TryBuildSuperAiPkCmd(SuperAiUnitSnap player, string tag, out string str, out string label)
    {
        str = "";
        label = "";
        _superAiPkPendingChaos = false;
        _superAiPkPendingPriestIdx = -1;
        RefreshSuperAiPkOrder();
        if (string.Equals(tag, "PlayerAuto2", StringComparison.Ordinal))
        {
            if (IsSuperAiSorcererJob(player) || IsSuperAiPriestJob(player))
            {
                TryPkGuard(out str, out label);
                _aiCmdReason = IsSuperAiSorcererJob(player)
                    ? "没有宠，咒术第二动防御"
                    : "没有宠，传教第二动防御";
                return true;
            }

            if (TryPkNormalAttack(player, out str, out label))
            {
                _aiCmdReason = "没有宠，第二动普攻";
                return true;
            }

            TryPkGuard(out str, out label);
            _aiCmdReason = "没有宠，普攻放不出，第二动防御";
            return true;
        }

        if (PkIsArcher(player))
        {
            if (TryPkAttackSkill(player, PkSkillBarrage, "乱射", out str, out label))
            {
                _aiCmdReason = "弓箭手，乱射跟集火";
                return true;
            }

            _aiCmdReason = "乱射放不出，交给自动";
            WriteLog("AIPK 弓箭乱射放不出，交给自动 " + tag);
            return false;
        }

        if (IsSuperAiWizardJob(player))
        {
            _aiCmdReason = "巫师交给自动战斗";
            WriteLog("AIPK 巫师交给自动 " + tag);
            return false;
        }

        if (IsSuperAiPriestJob(player))
        {
            if (TryBuildPriestFormationHeal(player, out str, out label))
            {
                return true;
            }

            var why = _aiCmdReason;
            if (TryPkGuard(out str, out label))
            {
                _aiCmdReason = string.IsNullOrEmpty(why) ? "补血放不出，防御" : why + "\n改为防御";
                return true;
            }

            _aiCmdReason = why;
            return false;
        }

        if (IsSuperAiSorcererJob(player))
        {
            if (GetSuperAiBattleTurn() <= 0)
            {
                if (TryPkAttackSkill(player, PkSkillChaos, "超强混乱", out str, out label))
                {
                    _superAiPkPendingChaos = true;
                    _aiCmdReason = "第1回合超强混乱，第2回合起改补血";
                    return true;
                }

                if (TryPkAttackSkill(player, PkSkillStone, "超强石化", out str, out label))
                {
                    _superAiPkPendingChaos = true;
                    _aiCmdReason = "第1回合超强混乱放不出，改超强石化";
                    return true;
                }

                if (TryPkAtkInvalidOnPriest(player, out str, out label))
                {
                    _superAiPkPendingChaos = true;
                    _aiCmdReason = "混乱和石化都放不出，攻击无效给传教";
                    return true;
                }
            }

            return TryBuildPkSorcererHeal(player, out str, out label);
        }

        if (PkIsFighter(player))
        {
            if (TryPkAttackSkill(player, PkSkillQiGong, "气功", out str, out label))
            {
                _aiCmdReason = "格斗，气功弹跟集火";
                return true;
            }

            if (TryPkNormalAttack(player, out str, out label))
            {
                _aiCmdReason = "气功弹放不出，普攻";
                return true;
            }

            _aiCmdReason = "气功弹和普攻都放不出，交给自动";
            return false;
        }

        if (PkIsSwordAxeKnight(player))
        {
            if (PkIsSwordOrAxe(player)
                && TryPkSwiftOnLastEnemyPlayer(player, out str, out label))
            {
                _aiCmdReason = "敌方只剩1个人，迅速果断打得到";
                return true;
            }

            if (TryPkAttackSkill(player, PkSkillChaseMoon, "追月", out str, out label))
            {
                _aiCmdReason = "剑士/战斧/骑士，追月跟集火";
                return true;
            }

            if (TryPkAttackSkill(player, PkSkillSwift, "迅速果断", out str, out label))
            {
                _aiCmdReason = "追月放不出，改迅速果断";
                return true;
            }

            if (TryPkNormalAttack(player, out str, out label))
            {
                _aiCmdReason = "追月和迅速果断都放不出，普攻";
                return true;
            }

            _aiCmdReason = "追月、迅速果断、普攻都放不出，交给自动";
            return false;
        }

        if (TryPkAttackSkill(player, PkSkillChaseMoon, "追月", out str, out label))
        {
            _aiCmdReason = "其它职业，追月跟集火";
            return true;
        }

        if (TryPkAttackSkill(player, PkSkillQiGong, "气功", out str, out label))
        {
            _aiCmdReason = "追月放不出，改气功弹";
            return true;
        }

        if (TryPkAttackSkill(player, PkSkillKarma, "因果报应", out str, out label))
        {
            _aiCmdReason = "追月和气功弹放不出，改因果报应";
            return true;
        }

        if (TryPkNormalAttack(player, out str, out label))
        {
            _aiCmdReason = "技能都放不出，普攻";
            return true;
        }

        _aiCmdReason = "追月、气功弹、因果报应、普攻都放不出，交给自动";
        return false;
    }

    /// <summary>第 2 回合起，或第 1 回合混乱放不出：有友方血量低于 30% 就单补，否则超补。</summary>
    private static bool TryBuildPkSorcererHeal(SuperAiUnitSnap player, out string str, out string label)
    {
        str = "";
        label = "";
        int lowIdx;
        string lowName;
        var low = TryFindPkAllyBelowRatio(0.30, out lowIdx, out lowName);
        if (low && TryPkHealSkill(player, SuperAiSkillIdPriestHeal, "", out str, out label))
        {
            _aiCmdReason = "友方血量低于30%：" + lowName + "#" + lowIdx + "，单补";
            return true;
        }

        if (TryPkHealSkill(player, SuperAiSkillIdPriestSuperHeal, "超强补血", out str, out label))
        {
            _aiCmdReason = low
                ? "单补放不出，改超强补血"
                : "没有血量低于30%的友方，超强补血";
            return true;
        }

        TryPkGuard(out str, out label);
        _aiCmdReason = low ? "单补和超补都放不出，防御" : "超强补血放不出，防御";
        return true;
    }

    private static bool TryFindPkAllyBelowRatio(double ratio, out int idx, out string name)
    {
        idx = -1;
        name = "";
        var best = 2.0;
        for (var i = 0; i < _superAiUnits.Count; i++)
        {
            var u = _superAiUnits[i];
            if (!u.Mine || u.Hp <= 0 || u.MaxHp <= 0)
            {
                continue;
            }

            bool usedBar;
            var hp = PriestEffectiveHp(u, out usedBar);
            var pct = (double)hp / u.MaxHp;
            if (pct >= ratio)
            {
                continue;
            }

            if (pct < best || (Math.Abs(pct - best) < 1e-6 && u.Idx < idx))
            {
                best = pct;
                idx = u.Idx;
                name = u.Name ?? "?";
            }
        }

        return idx >= 0;
    }

    private static bool TrySuperAiPkPlayerForce(string tag)
    {
        if (!SuperAiPkTakingOver())
        {
            return false;
        }

        try
        {
            if (!EnsureSuperAiHookContext())
            {
                return false;
            }

            SuperAiUnitSnap player;
            SuperAiUnitSnap pet;
            bool hasPlayer;
            bool hasPet;
            if (!TryGetSuperAiSelfUnits(out player, out hasPlayer, out pet, out hasPet) || !hasPlayer)
            {
                return false;
            }

            if (player.Unable)
            {
                return false;
            }

            string str;
            string label;
            var actor = string.Equals(tag, "PlayerAuto2", StringComparison.Ordinal) ? "人物二动" : "人物";
            if (!TryBuildSuperAiPkCmd(player, tag, out str, out label))
            {
                NoteAiRoundDecision(actor, false, "", _aiCmdReason);
                return false;
            }

            var bm = GetManagerInstance("BattleManager");
            var uid = Convert.ToString(GetStaticMember("BattleDataHolder", "CurrentAccount") ?? "") ?? "";
            if (!SendSuperAiBattleCmd(bm, uid, str))
            {
                WriteLog("AIPK HOOK FAIL " + tag + " " + str + " · " + label);
                _superAiPkPendingChaos = false;
                _superAiPkPendingPriestIdx = -1;
                NoteAiRoundDecision(actor, false, label, "发包失败\n" + _aiCmdReason);
                return false;
            }

            if (_superAiPkPendingChaos)
            {
                NotePkChaosSent(player.Uid);
                _superAiPkPendingChaos = false;
            }

            if (_superAiPkPendingPriestIdx >= 0)
            {
                _superAiPkPriestGuardClaimed.Add(_superAiPkPendingPriestIdx);
                _superAiPkPendingPriestIdx = -1;
            }

            WriteLog("AIPK HOOK " + tag + " " + str + " · " + label
                     + " 顺序 " + FormatSuperAiPkOrderLine());
            NoteAiRoundDecision(actor, true, label, _aiCmdReason);
            ArmSuperAiNoPetSecondFocus();
            return true;
        }
        catch (Exception ex)
        {
            _superAiPkPendingChaos = false;
            _superAiPkPendingPriestIdx = -1;
            WriteLog("AIPK HOOK EX " + tag + ": " + RootMessage(ex));
            return false;
        }
    }

    private static bool TryPkScanPetSkill(
        string uid, int petMp, string exactName, int skillFamily,
        out int slot, out int targetFlags, out string skillName)
    {
        slot = -1;
        targetFlags = 0;
        skillName = exactName ?? "";
        if (string.IsNullOrEmpty(uid))
        {
            return false;
        }

        try
        {
            var getPlayer = FindType("PlayerDataHolder")?.GetMethod(
                "GetPlayerFromUid", BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
            var player = getPlayer?.Invoke(null, new object[] { uid });
            var battlePetId = player != null ? Convert.ToInt32(GetMember(player, "battlePetID") ?? -1) : -1;
            if (battlePetId < 0)
            {
                return false;
            }

            var getPets = FindType("PlayerDataHolder")?.GetMethod(
                "GetPetDatasFromUid", BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
            var pets = getPets?.Invoke(null, new object[] { uid }) as IList;
            if (pets == null || battlePetId >= pets.Count || pets[battlePetId] == null)
            {
                return false;
            }

            var pd = GetMember(pets[battlePetId], "data");
            var skills = GetMember(pd, "PetSkills") as IList;
            if (skills == null)
            {
                return false;
            }

            for (var i = 0; i < skills.Count; i++)
            {
                var tech = skills[i];
                if (tech == null)
                {
                    continue;
                }

                var use = Convert.ToBoolean(GetMember(tech, "Use") ?? GetMember(tech, "use") ?? false);
                if (!use)
                {
                    continue;
                }

                var tname = Convert.ToString(GetMember(tech, "Name") ?? GetMember(tech, "name") ?? "") ?? "";
                var nameOk = !string.IsNullOrEmpty(exactName)
                             && string.Equals(tname, exactName, StringComparison.Ordinal);
                var idOk = skillFamily >= 0 && SuperAiPetTechMatchesWant(tech, skillFamily);
                if (!nameOk && !idOk)
                {
                    continue;
                }

                var fp = Convert.ToInt32(GetMember(tech, "Fp") ?? GetMember(tech, "fp") ?? 0);
                if (petMp < fp)
                {
                    continue;
                }

                slot = i;
                targetFlags = Convert.ToInt32(GetMember(tech, "Target") ?? GetMember(tech, "target") ?? 0);
                if (!string.IsNullOrEmpty(tname))
                {
                    skillName = tname;
                }

                return true;
            }
        }
        catch (Exception ex)
        {
            WriteLog("AIPK pet skill EX: " + RootMessage(ex));
        }

        return false;
    }

    private static bool TryPkPetSkillOnOrder(
        SuperAiUnitSnap pet, string uid, int petMp, string exactName, int skillFamily,
        out string str, out string label)
    {
        str = "";
        label = "";
        int slot;
        int flags;
        string skillName;
        if (!TryPkScanPetSkill(uid, petMp, exactName, skillFamily, out slot, out flags, out skillName)
            || slot < 0)
        {
            return false;
        }

        int idx;
        string name;
        bool random;
        if (!TryPickPkAttackTarget(pet, flags, out idx, out name, out random))
        {
            WriteLog("AIPK 宠技能无目标 " + skillName);
            return false;
        }

        var sendTarget = ToSuperAiBattleCmdTarget(flags, idx);
        str = "W|" + SuperAiHex(slot) + "|" + SuperAiHex(sendTarget);
        label = skillName + "→" + (random ? "随机" : "")
                + FormatSuperAiCmdTargetLabel(flags, sendTarget, name, idx);
        return true;
    }

    private static bool TryBuildSuperAiPkPetCmd(
        SuperAiUnitSnap player, SuperAiUnitSnap pet, out string str, out string label)
    {
        str = "";
        label = "";
        RefreshSuperAiPkOrder();
        var uid = player.Uid ?? "";
        var petMp = pet.Mp;
        for (var pass = 0; pass < 2; pass++)
        {
            var names = pass == 0 ? PkPetPowerMagicNames : PkPetBasicMagicNames;
            for (var i = 0; i < names.Length; i++)
            {
                if (TryPkPetSkillOnOrder(pet, uid, petMp, names[i], -1, out str, out label))
                {
                    _aiCmdReason = pass == 0
                        ? "有强力属性魔法，目标跟集火"
                        : "没有强力属性魔法，用基础属性魔法";
                    return true;
                }
            }
        }

        if (TryPkPetSkillOnOrder(pet, uid, petMp, SuperAiPetComboExExactName, -1, out str, out label)
            || TryPkPetSkillOnOrder(pet, uid, petMp, "连击EX", -1, out str, out label))
        {
            _aiCmdReason = "没有属性魔法，用连击·EX";
            return true;
        }

        if (TryPkPetSkillOnOrder(pet, uid, petMp, null, SuperAiSkillIdQiankun, out str, out label))
        {
            _aiCmdReason = "没有连击·EX，用乾坤一掷";
            return true;
        }

        _aiCmdReason = "没有属性魔法、连击·EX、乾坤，交给自动";
        return false;
    }

    private static bool TrySuperAiPkPetForce()
    {
        if (!SuperAiPkTakingOver())
        {
            return false;
        }

        try
        {
            if (!EnsureSuperAiHookContext())
            {
                return false;
            }

            SuperAiUnitSnap player;
            SuperAiUnitSnap pet;
            bool hasPlayer;
            bool hasPet;
            if (!TryGetSuperAiSelfUnits(out player, out hasPlayer, out pet, out hasPet)
                || !hasPlayer || !hasPet || pet.Unable || string.IsNullOrEmpty(player.Uid))
            {
                return false;
            }

            string str;
            string label;
            if (!TryBuildSuperAiPkPetCmd(player, pet, out str, out label))
            {
                WriteLog("AIPK 宠无属性/连击EX/乾坤 " + (pet.Name ?? "?") + "#" + pet.Idx);
                NoteAiRoundDecision("宠", false, "", _aiCmdReason);
                return false;
            }

            var bm = GetManagerInstance("BattleManager");
            var uid = Convert.ToString(GetStaticMember("BattleDataHolder", "CurrentAccount") ?? "") ?? "";
            if (!SendSuperAiBattleCmd(bm, uid, str))
            {
                WriteLog("AIPK HOOK pet FAIL " + str + " · " + label);
                NoteAiRoundDecision("宠", false, label, "发包失败\n" + _aiCmdReason);
                return false;
            }

            WriteLog("AIPK HOOK pet " + str + " · " + label
                     + " 顺序 " + FormatSuperAiPkOrderLine());
            NoteAiRoundDecision("宠", true, label, _aiCmdReason);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("AIPK HOOK pet EX: " + RootMessage(ex));
            return false;
        }
    }

    private const long PkAutoBattleDelayMs = 5000;
    private static long _superAiPkBattleEnterMs;
    private static bool _superAiPkAutoClicked;

    /// <summary>进战斗满 5 秒再看自动战斗。点早了站位和人物还没采完。</summary>
    private static void TickAipkAutoBattleOnEnter()
    {
        if (!IsInBattleNow())
        {
            _superAiPkBattleEnterMs = 0;
            _superAiPkAutoClicked = false;
            return;
        }

        var now = NowMs();
        if (_superAiPkBattleEnterMs == 0)
        {
            _superAiPkBattleEnterMs = now;
        }

        if (!_superAiPkMode || _superAiPkAutoClicked)
        {
            return;
        }

        if (now - _superAiPkBattleEnterMs < PkAutoBattleDelayMs)
        {
            return;
        }

        _superAiPkAutoClicked = true;
        EnsureOfficialAutoBattleOn("AIPK", "AIPK：已打开自动战斗");
    }

    /// <summary>头 5 秒还没帮点自动时，PVP 保持也不要提前点。</summary>
    private static bool PkAutoBattleDelayPending()
    {
        return _superAiPkMode
               && _superAiPkBattleEnterMs > 0
               && !_superAiPkAutoClicked
               && NowMs() - _superAiPkBattleEnterMs < PkAutoBattleDelayMs;
    }

    /// <summary>已经开着就不动。关掉百人、魔物、魔域。</summary>
    private static void EnsureSuperAiPkOn()
    {
        if (_superAiPkMode)
        {
            return;
        }

        _superAiPkMode = true;
        var closed = SuppressSuperAiModesForPk();
        Tip("AIPK已开启" + closed);
        WriteLog("SuperAI pkMode=true");
        if (_tab == TabSuperAi)
        {
            ClearBody();
            BuildSuperAiBody();
            RefreshTabButtonLabels();
        }
    }
}
