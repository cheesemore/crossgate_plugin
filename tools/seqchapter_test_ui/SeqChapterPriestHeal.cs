using System;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// 传教单补 / 强补 / 超补：按能进血条的回复量选。
/// 比例用 1 级：单 60%、强 36%、超 24%。同一技能只拿当前还能放的最高级去放。
/// 强补是中心再加最多 3 个正交邻居，死人空位不算。满血可以当中心。
/// 超补只有打得到全部活着的友方才拿来比。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int PriestHealSkillStrong = 62;
    private const int PriestHealRateSingle = 60;
    private const int PriestHealRateStrong = 36;
    private const int PriestHealRateSuper = 24;
    private const int PriestHealFallbackPlayerRec = 250;
    private const int PriestHealFallbackPetRec = 200;

    /// <summary>站位 0–9 的正交邻居。后排 3,1,0,2,4，前排 8,6,5,7,9。</summary>
    private static readonly int[][] PriestStrongNeighbors =
    {
        new[] { 1, 2, 5 },
        new[] { 3, 0, 6 },
        new[] { 0, 4, 7 },
        new[] { 1, 8 },
        new[] { 2, 9 },
        new[] { 6, 7, 0 },
        new[] { 8, 5, 1 },
        new[] { 5, 9, 2 },
        new[] { 6, 3 },
        new[] { 7, 4 },
    };

    private struct PriestHealOption
    {
        public bool Ok;
        public int Score;
        public int Anchor;
        public string AnchorName;
        public string Detail;
        public int SkillIndex;
        public int TechIndex;
        public int Level;
        public int Flags;
        public string SkillName;
    }

    /// <summary>选出这一下该放的补血。三种都放不出时不写包。</summary>
    private static bool TryBuildPriestFormationHeal(
        SuperAiUnitSnap player, out string str, out string label)
    {
        str = "";
        label = "";
        _aiCmdReason = "";
        if (player.Unable || string.IsNullOrEmpty(player.Uid))
        {
            _aiCmdReason = "传教当前不能出手";
            return false;
        }

        var mp = ResolveSuperAiPlayerMp(player);
        PriestHealOption singleOpt;
        PriestHealOption strongOpt;
        PriestHealOption superOpt;
        var anyFallback = false;
        var anyBar = false;
        var single = ScorePriestSingle(player, mp, out singleOpt, ref anyFallback, ref anyBar);
        var strong = ScorePriestStrong(player, mp, out strongOpt, ref anyFallback, ref anyBar);
        var super = ScorePriestSuper(player, mp, out superOpt, ref anyFallback, ref anyBar);

        PriestHealOption best = default(PriestHealOption);
        var bestKind = "";
        if (super && superOpt.Ok && (!best.Ok || superOpt.Score > best.Score))
        {
            best = superOpt;
            bestKind = "超强补血";
        }

        if (strong && strongOpt.Ok && (!best.Ok || strongOpt.Score > best.Score))
        {
            best = strongOpt;
            bestKind = "强力补血";
        }

        if (single && singleOpt.Ok && (!best.Ok || singleOpt.Score > best.Score))
        {
            best = singleOpt;
            bestKind = "补血";
        }

        var sb = new StringBuilder();
        sb.Append(PriestOptionLine("单补", single, singleOpt));
        sb.Append("\n");
        sb.Append(PriestOptionLine("强补", strong, strongOpt));
        sb.Append("\n");
        sb.Append(PriestOptionLine("超补", super, superOpt));
        if (anyFallback)
        {
            sb.Append("\n回复没读到的，人按250、宠按200");
        }

        if (anyBar)
        {
            sb.Append("\n血条比属性血更低的，按血条算缺口");
        }

        if ((!best.Ok || best.Score <= 0) && super && superOpt.Ok && PriestAllLivingFull())
        {
            best = superOpt;
            bestKind = "超强补血";
            sb.Append("\n全员满血，默认超强补血");
        }
        else if (!best.Ok || best.Score <= 0)
        {
            sb.Append("\n没有人需要补，或三种都放不出");
            _aiCmdReason = sb.ToString();
            WriteLog("priest heal skip " + _aiCmdReason.Replace("\n", " | "));
            return false;
        }

        var sendTarget = ToSuperAiBattleCmdTarget(best.Flags, best.Anchor);
        str = "S|" + SuperAiHex(best.SkillIndex) + "|" + SuperAiHex(best.TechIndex) + "|"
              + SuperAiHex(sendTarget);
        var skillName = string.IsNullOrEmpty(best.SkillName) ? bestKind : best.SkillName;
        label = skillName + "L" + best.Level + "→"
                + FormatSuperAiCmdTargetLabel(best.Flags, sendTarget, best.AnchorName, best.Anchor);
        sb.Append("\n选").Append(bestKind).Append("L").Append(best.Level)
          .Append(" 回血").Append(best.Score);
        _aiCmdReason = sb.ToString();
        WriteLog("priest heal " + label + " | " + _aiCmdReason.Replace("\n", " | "));
        return true;
    }

    private static string PriestOptionLine(string name, bool resolved, PriestHealOption opt)
    {
        if (!resolved)
        {
            return name + "放不出";
        }

        if (!opt.Ok)
        {
            return name + " " + (opt.Detail ?? "");
        }

        return name + " " + opt.Score + " " + opt.Detail;
    }

    private static bool ScorePriestSingle(
        SuperAiUnitSnap player, int mp, out PriestHealOption opt,
        ref bool anyFallback, ref bool anyBar)
    {
        opt = default(PriestHealOption);
        int skillIndex;
        int techIndex;
        int level;
        int flags;
        string skillName;
        if (!TryResolveSuperAiPlayerSkillByIdOrName(
                player.Uid, mp, SuperAiSkillIdPriestHeal, "",
                out skillIndex, out techIndex, out level, out skillName, out flags))
        {
            return false;
        }

        SuperAiUnitSnap anchor;
        int score;
        bool fallback;
        bool bar;
        if (!TryBestPriestSingle(player, flags, PriestHealRateSingle, out anchor, out score, out fallback, out bar))
        {
            return false;
        }

        anyFallback |= fallback;
        anyBar |= bar;
        opt.Ok = true;
        opt.Score = score;
        opt.Anchor = anchor.Idx;
        opt.AnchorName = anchor.Name ?? "?";
        opt.Detail = (anchor.Name ?? "?") + "#" + anchor.Idx;
        opt.SkillIndex = skillIndex;
        opt.TechIndex = techIndex;
        opt.Level = level;
        opt.Flags = flags;
        opt.SkillName = skillName;
        return true;
    }

    private static bool ScorePriestStrong(
        SuperAiUnitSnap player, int mp, out PriestHealOption opt,
        ref bool anyFallback, ref bool anyBar)
    {
        opt = default(PriestHealOption);
        int skillIndex;
        int techIndex;
        int level;
        int flags;
        string skillName;
        if (!TryResolveSuperAiPlayerSkillByIdOrName(
                player.Uid, mp, PriestHealSkillStrong, "强力补血",
                out skillIndex, out techIndex, out level, out skillName, out flags))
        {
            return false;
        }

        var bestScore = -1;
        SuperAiUnitSnap best = default(SuperAiUnitSnap);
        var bestDetail = "";
        var saw = false;
        for (var i = 0; i < _superAiUnits.Count; i++)
        {
            var center = _superAiUnits[i];
            if (!PriestCanHeal(player, center, flags))
            {
                continue;
            }

            var detail = new StringBuilder();
            bool fallback;
            bool bar;
            var score = PriestUseful(center, PriestHealRateStrong, out fallback, out bar);
            anyFallback |= fallback;
            anyBar |= bar;
            detail.Append((center.Name ?? "?")).Append("#").Append(center.Idx).Append("=").Append(score);
            var place = PkPlaceOf(center.Idx);
            if (place >= 0 && place < PriestStrongNeighbors.Length)
            {
                var neighbors = PriestStrongNeighbors[place];
                for (var n = 0; n < neighbors.Length; n++)
                {
                    SuperAiUnitSnap ally;
                    if (!TryPriestAllyAtPlace(neighbors[n], out ally) || ally.Idx == center.Idx)
                    {
                        continue;
                    }

                    if (!PriestCanHeal(player, ally, flags))
                    {
                        continue;
                    }

                    var part = PriestUseful(ally, PriestHealRateStrong, out fallback, out bar);
                    anyFallback |= fallback;
                    anyBar |= bar;
                    score += part;
                    detail.Append(" ").Append(ally.Name ?? "?").Append("#").Append(ally.Idx)
                      .Append("=").Append(part);
                }
            }

            if (!saw || score > bestScore || (score == bestScore && center.Idx < best.Idx))
            {
                saw = true;
                bestScore = score;
                best = center;
                bestDetail = "中心" + detail;
            }
        }

        if (!saw)
        {
            return false;
        }

        opt.Ok = true;
        opt.Score = bestScore;
        opt.Anchor = best.Idx;
        opt.AnchorName = best.Name ?? "?";
        opt.Detail = bestDetail;
        opt.SkillIndex = skillIndex;
        opt.TechIndex = techIndex;
        opt.Level = level;
        opt.Flags = flags;
        opt.SkillName = skillName;
        return true;
    }

    private static bool ScorePriestSuper(
        SuperAiUnitSnap player, int mp, out PriestHealOption opt,
        ref bool anyFallback, ref bool anyBar)
    {
        opt = default(PriestHealOption);
        int skillIndex;
        int techIndex;
        int level;
        int flags;
        string skillName;
        if (!TryResolveSuperAiPlayerSkillByIdOrName(
                player.Uid, mp, SuperAiSkillIdPriestSuperHeal, "超强补血",
                out skillIndex, out techIndex, out level, out skillName, out flags))
        {
            return false;
        }

        var party = (flags & BtTargetAll) != 0 || (flags & BtTargetSide) != 0;
        if (!party)
        {
            opt.Ok = false;
            opt.Detail = "目标不是全员，不拿来比";
            return true;
        }

        var score = 0;
        var count = 0;
        SuperAiUnitSnap anchor = player;
        var sawAnchor = false;
        for (var i = 0; i < _superAiUnits.Count; i++)
        {
            var u = _superAiUnits[i];
            if (!u.Mine || u.Hp <= 0)
            {
                continue;
            }

            count++;
            bool fallback;
            bool bar;
            score += PriestUseful(u, PriestHealRateSuper, out fallback, out bar);
            anyFallback |= fallback;
            anyBar |= bar;
            if (!sawAnchor)
            {
                anchor = u;
                sawAnchor = true;
            }
        }

        if (count <= 0)
        {
            return false;
        }

        opt.Ok = true;
        opt.Score = score;
        opt.Anchor = anchor.Idx;
        opt.AnchorName = anchor.Name ?? "?";
        opt.Detail = "全员" + count + "人";
        opt.SkillIndex = skillIndex;
        opt.TechIndex = techIndex;
        opt.Level = level;
        opt.Flags = flags;
        opt.SkillName = skillName;
        return true;
    }

    private static bool TryBestPriestSingle(
        SuperAiUnitSnap player, int flags, int rate,
        out SuperAiUnitSnap anchor, out int score, out bool fallback, out bool bar)
    {
        anchor = default(SuperAiUnitSnap);
        score = -1;
        fallback = false;
        bar = false;
        var saw = false;
        for (var i = 0; i < _superAiUnits.Count; i++)
        {
            var u = _superAiUnits[i];
            if (!PriestCanHeal(player, u, flags))
            {
                continue;
            }

            bool oneFallback;
            bool oneBar;
            var useful = PriestUseful(u, rate, out oneFallback, out oneBar);
            fallback |= oneFallback;
            bar |= oneBar;
            if (!saw || useful > score || (useful == score && u.Idx < anchor.Idx))
            {
                saw = true;
                score = useful;
                anchor = u;
            }
        }

        return saw;
    }

    private static bool PriestCanHeal(SuperAiUnitSnap player, SuperAiUnitSnap u, int flags)
    {
        if (!u.Mine || u.Hp <= 0)
        {
            return false;
        }

        var who = BtTargetInMe | BtTargetInFriend | BtTargetInEnemy;
        var unrestricted = (flags & who) == 0;
        if (u.Idx == player.Idx)
        {
            return unrestricted || (flags & BtTargetInMe) != 0;
        }

        if (!u.IsPlayer)
        {
            return unrestricted || (flags & BtTargetInFriend) != 0 || (flags & BtTargetInPet) != 0;
        }

        return unrestricted || (flags & BtTargetInFriend) != 0;
    }

    private static bool TryPriestAllyAtPlace(int place, out SuperAiUnitSnap unit)
    {
        unit = default(SuperAiUnitSnap);
        for (var i = 0; i < _superAiUnits.Count; i++)
        {
            var u = _superAiUnits[i];
            if (!u.Mine || u.Hp <= 0)
            {
                continue;
            }

            if (PkPlaceOf(u.Idx) == place)
            {
                unit = u;
                return true;
            }
        }

        return false;
    }

    private static bool PriestAllLivingFull()
    {
        var any = false;
        for (var i = 0; i < _superAiUnits.Count; i++)
        {
            var u = _superAiUnits[i];
            if (!u.Mine || u.Hp <= 0)
            {
                continue;
            }

            any = true;
            if (u.MaxHp <= 0)
            {
                return false;
            }

            bool usedBar;
            if (PriestEffectiveHp(u, out usedBar) < u.MaxHp)
            {
                return false;
            }
        }

        return any;
    }

    private static int PriestEffectiveHp(SuperAiUnitSnap u, out bool usedBar)
    {
        usedBar = false;
        var hp = u.Hp;
        if (u.MaxHp > 0 && u.BarHpRatio >= 0f && u.BarHpRatio <= 1f)
        {
            var barHp = (int)Math.Round(u.BarHpRatio * u.MaxHp);
            if (barHp >= 0 && barHp < hp)
            {
                hp = barHp;
                usedBar = true;
            }
        }

        if (hp < 0)
        {
            hp = 0;
        }

        return hp;
    }

    private static int PriestUseful(SuperAiUnitSnap u, int ratePercent, out bool fallback, out bool usedBar)
    {
        fallback = false;
        usedBar = false;
        if (u.MaxHp <= 0)
        {
            return 0;
        }

        var hp = PriestEffectiveHp(u, out usedBar);
        var missing = u.MaxHp - hp;
        if (missing <= 0)
        {
            return 0;
        }

        var rec = u.Rec;
        if (rec <= 0)
        {
            fallback = true;
            rec = u.IsPlayer ? PriestHealFallbackPlayerRec : PriestHealFallbackPetRec;
        }

        var heal = rec * ratePercent / 100;
        return heal < missing ? heal : missing;
    }
}
