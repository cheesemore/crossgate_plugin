using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

/// <summary>
/// 中控私有「转职忍者」。队伍里除传教系列、忍者系列以外的人：
/// 依次重置 2 号任务，选一名非传教且非忍者当队长，护航 2 号到就业指导的欧帕对话前停下。
/// 停在旁边后再走到 1091(15,9)，等 1 秒，重叠站位，再解散。
/// 之后按偷渡的头像切号，每人等 1 秒再对话欧帕：
/// 第一项、第六项、第一项，第四句点取消，再确认背包有试用平民枪。
/// 全部做完后一键召唤，队伍到 5 人结束。战败暂停，中控再点一次继续。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int NinjaMissionId = 2;
    private const int NinjaResetFallback = 1030;
    private const int NinjaOpaFloor = 1091;
    private const int NinjaOpaX = 15;
    private const int NinjaOpaY = 9;
    private const string NinjaOpaName = "就业指导的欧帕";
    private const string NinjaSpear = "试用平民枪";
    private const int NinjaPriestAncestry = 60;
    private const int NinjaAncestry = 150;

    private const int NinjaPhaseReset = 1;
    private const int NinjaPhaseCaptain = 2;
    private const int NinjaPhaseEscort = 3;
    private const int NinjaPhaseStand = 13;
    private const int NinjaPhaseOverlap = 12;
    private const int NinjaPhaseDisband = 4;
    private const int NinjaPhaseSwitch = 5;
    private const int NinjaPhaseWalk = 6;
    private const int NinjaPhaseLook = 7;
    private const int NinjaPhasePick = 8;
    private const int NinjaPhaseItem = 9;
    private const int NinjaPhaseSummon = 10;
    private const int NinjaPhaseTeam = 11;

    private static readonly int[] NinjaPickIndex = { 0, 5, 0, -1 };

    private static bool _ninjaJobActive;
    private static bool _ninjaJobPaused;
    private static bool _ninjaOwnsEscort;
    private static bool _ninjaSawQuit;
    private static string _ninjaJobNote = "";
    private static int _ninjaPhase;
    private static int _ninjaIndex;
    private static int _ninjaPickStep;
    private static int _ninjaTries;
    private static int _ninjaSeq;
    private static long _ninjaWaitUntil;
    private static long _ninjaDeadline;
    private static string _ninjaCaptainUid = "";
    private static List<string> _ninjaUids = new List<string>();
    private static List<EscortCandidate> _ninjaSavedQueue = new List<EscortCandidate>();
    private static int _ninjaSavedIndex = -1;

    public static string TryStartNinjaJobFromControl()
    {
        if (!EnablePrivateNinjaJob)
        {
            SetControlResult(false, "未开放");
            return "未开放";
        }

        if (_ninjaJobActive && _ninjaJobPaused)
        {
            _ninjaJobPaused = false;
            _ninjaSawQuit = false;
            _ninjaWaitUntil = 0;
            _ninjaTries = 0;
            if (_ninjaDeadline < NowMs())
            {
                _ninjaDeadline = NowMs() + 60000;
            }
            if (_ninjaOwnsEscort && _escortPaused)
            {
                ResumeEscort();
            }

            NinjaSetNote("已继续");
            Tip("转职忍者已继续");
            NinjaRefreshButton();
            return "已启动";
        }

        if (_ninjaJobActive)
        {
            StopNinjaJob("已停止");
            return "已停止";
        }

        if (BrownOtherScriptBusy() || _escortActive)
        {
            const string busy = "有别的脚本或护航在跑";
            SetControlResult(false, busy);
            Tip("转职忍者：" + busy);
            return busy;
        }

        if (IsInBattleNow())
        {
            const string battle = "战斗中不能开始";
            SetControlResult(false, battle);
            Tip("转职忍者：" + battle);
            return battle;
        }

        if (!IsLocalCaptain())
        {
            const string cap = "需要本窗口是队长";
            SetControlResult(false, cap);
            Tip("转职忍者：" + cap);
            return cap;
        }

        _ninjaUids = NinjaCollectTargets();
        if (_ninjaUids.Count == 0)
        {
            const string none = "队伍里没有非传教且非忍者";
            SetControlResult(false, none);
            Tip("转职忍者：" + none);
            return none;
        }

        _ninjaJobActive = true;
        _ninjaJobPaused = false;
        _ninjaSawQuit = false;
        _ninjaIndex = 0;
        _ninjaPickStep = 0;
        _ninjaTries = 0;
        _ninjaSeq = 0;
        _ninjaWaitUntil = 0;
        _ninjaCaptainUid = _ninjaUids[0];
        _ninjaPhase = NinjaPhaseReset;
        NinjaSetNote("重置任务 " + NinjaWho(_ninjaUids[0]));
        Tip("转职忍者已开启，" + _ninjaUids.Count + " 个非传教非忍者");
        WriteLog("ninja-job start n=" + _ninjaUids.Count + " cap=" + _ninjaCaptainUid);
        NinjaRefreshButton();
        return "已启动";
    }

    private static void TickNinjaJob()
    {
        if (!_ninjaJobActive || _ninjaJobPaused)
        {
            return;
        }

        try
        {
            if (IsInBattleNow())
            {
                if (IsForceQuitBattleNow())
                {
                    _ninjaSawQuit = true;
                }

                return;
            }

            if (_ninjaSawQuit)
            {
                _ninjaSawQuit = false;
                PauseNinjaJob("战败暂停");
                return;
            }

            if (_ninjaPhase == NinjaPhaseEscort && _escortPaused)
            {
                PauseNinjaJob(string.IsNullOrEmpty(_escortPauseReason) ? "护航已暂停" : _escortPauseReason);
                return;
            }

            var now = NowMs();
            switch (_ninjaPhase)
            {
                case NinjaPhaseReset:
                    NinjaTickReset(now);
                    break;
                case NinjaPhaseCaptain:
                    NinjaTickCaptain(now);
                    break;
                case NinjaPhaseEscort:
                    NinjaSetNote("护航职业试炼，到欧帕对话前停");
                    break;
                case NinjaPhaseStand:
                    NinjaTickStand(now);
                    break;
                case NinjaPhaseOverlap:
                    NinjaTickOverlap(now);
                    break;
                case NinjaPhaseDisband:
                    NinjaTickDisband(now);
                    break;
                case NinjaPhaseSwitch:
                    NinjaTickSwitch(now);
                    break;
                case NinjaPhaseWalk:
                    NinjaTickWalk(now);
                    break;
                case NinjaPhaseLook:
                    NinjaTickLook(now);
                    break;
                case NinjaPhasePick:
                    NinjaTickPick(now);
                    break;
                case NinjaPhaseItem:
                    NinjaTickItem(now);
                    break;
                case NinjaPhaseSummon:
                    NinjaTickSummon(now);
                    break;
                case NinjaPhaseTeam:
                    NinjaTickTeam(now);
                    break;
            }
        }
        catch (Exception ex)
        {
            WriteLog("ninja-job EX " + RootMessage(ex));
            PauseNinjaJob("出错了");
        }
    }

    private static void NinjaTickReset(long now)
    {
        if (now < _ninjaWaitUntil)
        {
            return;
        }

        if (_ninjaIndex >= _ninjaUids.Count)
        {
            _ninjaIndex = 0;
            _ninjaTries = 0;
            _ninjaPhase = NinjaPhaseCaptain;
            _ninjaWaitUntil = now + 1000;
            NinjaSetNote("选队长 " + NinjaWho(_ninjaCaptainUid));
            return;
        }

        var uid = _ninjaUids[_ninjaIndex];
        if (!NinjaSendReset(uid))
        {
            PauseNinjaJob("重置任务失败 " + NinjaWho(uid));
            return;
        }

        _ninjaIndex++;
        _ninjaWaitUntil = now + 800;
        if (_ninjaIndex < _ninjaUids.Count)
        {
            NinjaSetNote("重置任务 " + NinjaWho(_ninjaUids[_ninjaIndex]));
        }
        else
        {
            NinjaSetNote("任务已重置，准备换队长");
        }
    }

    private static void NinjaTickCaptain(long now)
    {
        if (_ninjaTries == 0 && now < _ninjaWaitUntil)
        {
            return;
        }

        var main = GetMainPlayerUidSafe();
        if (string.Equals(main, _ninjaCaptainUid, StringComparison.Ordinal)
            && string.Equals(GetCaptainUid(), _ninjaCaptainUid, StringComparison.Ordinal))
        {
            if (!NinjaBeginEscort())
            {
                PauseNinjaJob("职业试炼护航没开起来");
                return;
            }

            _ninjaPhase = NinjaPhaseEscort;
            _ninjaTries = 0;
            NinjaSetNote("护航职业试炼，到欧帕对话前停");
            Tip("转职忍者：开始护航，到欧帕面前停");
            return;
        }

        if (_ninjaTries == 0)
        {
            if (!NinjaSendMulti("头像切换角色", _ninjaCaptainUid, true))
            {
                PauseNinjaJob("换队长失败");
                return;
            }

            _ninjaTries = 1;
            _ninjaDeadline = now + 8000;
            NinjaSetNote("换队长 " + NinjaWho(_ninjaCaptainUid));
            return;
        }

        if (now >= _ninjaDeadline)
        {
            PauseNinjaJob("换队长超时");
        }
    }

    private static void NinjaTickStand(long now)
    {
        TryNinjaCancelDialogue();
        int floor;
        string floorName;
        int mapRes;
        int x;
        int y;
        var onSpot = NinjaReadPlace(out floor, out floorName, out mapRes, out x, out y)
            && floor == NinjaOpaFloor
            && x == NinjaOpaX
            && y == NinjaOpaY;
        if (onSpot)
        {
            if (_ninjaPickStep == 0)
            {
                try
                {
                    StopTaskNavigation(false);
                }
                catch
                {
                    // ignore
                }

                _ninjaPickStep = 1;
                _ninjaTries = 0;
                _ninjaWaitUntil = now + 1000;
                NinjaSetNote("已到 15,9，等 1 秒");
                Tip("转职忍者：已到 15,9");
                return;
            }

            if (now < _ninjaWaitUntil)
            {
                return;
            }

            _ninjaPickStep = 0;
            _ninjaTries = 0;
            _ninjaWaitUntil = 0;
            _ninjaPhase = NinjaPhaseOverlap;
            NinjaSetNote("准备重叠队伍");
            return;
        }

        _ninjaPickStep = 0;
        if (_ninjaTries < 6 && !IsWalkSystemPathBusy() && now >= _ninjaWaitUntil)
        {
            string how;
            TryNavigateTo(NinjaOpaFloor, NinjaOpaX, NinjaOpaY, out how);
            _ninjaTries++;
            _ninjaWaitUntil = now + 2000;
            NinjaSetNote("补走到 15,9");
            WriteLog("ninja-job stand " + how + " at " + x + "," + y);
            return;
        }

        if ((_ninjaTries >= 6 && now >= _ninjaWaitUntil) || now >= _ninjaDeadline)
        {
            PauseNinjaJob("没走到 15,9");
        }
    }

    private static void NinjaTickOverlap(long now)
    {
        if (_ninjaTries == 0)
        {
            var uid = GetCaptainUid();
            if (string.IsNullOrEmpty(uid))
            {
                uid = GetMainPlayerUidSafe();
            }

            if (!TrySendTeamOperation("重叠站位", uid))
            {
                PauseNinjaJob("重叠站位失败");
                return;
            }

            _ninjaTries = 1;
            _ninjaWaitUntil = now + 1000;
            NinjaSetNote("重叠队伍");
            Tip("转职忍者：重叠队伍");
            return;
        }

        if (now < _ninjaWaitUntil)
        {
            return;
        }

        _ninjaTries = 0;
        _ninjaWaitUntil = 0;
        _ninjaPhase = NinjaPhaseDisband;
        NinjaSetNote("重叠完，解散队伍");
    }

    private static void NinjaTickDisband(long now)
    {
        TryNinjaCancelDialogue();
        if (_ninjaTries == 0)
        {
            if (!TrySendTeamOperation("解散队伍", GetCaptainUid()))
            {
                PauseNinjaJob("解散队伍失败");
                return;
            }

            _ninjaTries = 1;
            _ninjaDeadline = now + 5000;
            NinjaSetNote("解散队伍");
            Tip("转职忍者：已解散队伍");
            return;
        }

        if (GetEscortTeamNum() <= 1)
        {
            _ninjaIndex = 0;
            _ninjaTries = 0;
            _ninjaPhase = NinjaPhaseSwitch;
            _ninjaWaitUntil = 0;
            NinjaSetNote("已解散，准备对话");
            return;
        }

        if (now >= _ninjaDeadline)
        {
            PauseNinjaJob("解散后队伍还在");
        }
    }

    private static void NinjaTickSwitch(long now)
    {
        if (_ninjaIndex >= _ninjaUids.Count)
        {
            _ninjaTries = 0;
            _ninjaPhase = NinjaPhaseSummon;
            _ninjaWaitUntil = 0;
            return;
        }

        var uid = _ninjaUids[_ninjaIndex];
        if (_ninjaTries == 0)
        {
            if (!IsUidInLocalMulti(uid))
            {
                PauseNinjaJob(NinjaWho(uid) + " 不在本窗口多控");
                return;
            }

            if (!string.Equals(GetMainPlayerUidSafe(), uid, StringComparison.Ordinal))
            {
                if (!NinjaSendMulti("头像切换角色", uid, true))
                {
                    PauseNinjaJob("切号失败 " + NinjaWho(uid));
                    return;
                }
            }

            _ninjaTries = 1;
            _ninjaWaitUntil = now + 1000;
            _ninjaDeadline = now + 8000;
            NinjaSetNote("切到 " + NinjaWho(uid));
            return;
        }

        if (now < _ninjaWaitUntil)
        {
            return;
        }

        if (string.Equals(GetMainPlayerUidSafe(), uid, StringComparison.Ordinal))
        {
            _ninjaTries = 0;
            _ninjaPhase = NinjaPhaseWalk;
            _ninjaWaitUntil = 0;
            _ninjaDeadline = now + 60000;
            NinjaSetNote(NinjaWho(uid) + " 走向欧帕");
            return;
        }

        if (now >= _ninjaDeadline)
        {
            PauseNinjaJob("切号超时 " + NinjaWho(uid));
        }
    }

    private static void NinjaTickWalk(long now)
    {
        int floor;
        string floorName;
        int mapRes;
        int x;
        int y;
        if (NinjaReadPlace(out floor, out floorName, out mapRes, out x, out y)
            && floor == NinjaOpaFloor
            && Math.Abs(x - NinjaOpaX) + Math.Abs(y - NinjaOpaY) <= 2)
        {
            _ninjaTries = 0;
            _ninjaPhase = NinjaPhaseLook;
            _ninjaWaitUntil = 0;
            return;
        }

        if (_ninjaTries < 6 && !IsWalkSystemPathBusy())
        {
            string how;
            TryNavigateTo(NinjaOpaFloor, NinjaOpaX, NinjaOpaY, out how);
            _ninjaTries++;
            _ninjaWaitUntil = now + 4000;
            WriteLog("ninja-job walk " + how);
        }
        else if ((_ninjaTries >= 6 && now >= _ninjaWaitUntil) || now >= _ninjaDeadline)
        {
            PauseNinjaJob("走不到欧帕 " + NinjaWho(GetMainPlayerUidSafe()));
        }
    }

    private static void NinjaTickLook(long now)
    {
        if (IsWindowsMessagePanelOpen())
        {
            _ninjaPickStep = 0;
            _ninjaSeq = NinjaDialogSeq();
            _ninjaTries = 0;
            _ninjaPhase = NinjaPhasePick;
            _ninjaWaitUntil = now + 400;
            return;
        }

        if (now < _ninjaWaitUntil)
        {
            return;
        }

        if (_ninjaTries >= 4)
        {
            PauseNinjaJob("欧帕对话没打开 " + NinjaWho(GetMainPlayerUidSafe()));
            return;
        }

        var obj = FindNpcObjIndexByNameOrPos(NinjaOpaName, "欧帕", NinjaOpaX, NinjaOpaY);
        if (obj >= 0 && FullScriptSendLookNpc(obj))
        {
            _ninjaTries++;
            _ninjaWaitUntil = now + 1500;
            NinjaSetNote(NinjaWho(GetMainPlayerUidSafe()) + " 对话欧帕");
            WriteLog("ninja-job look obj=" + obj);
        }
    }

    private static void NinjaTickPick(long now)
    {
        if (_ninjaPickStep >= NinjaPickIndex.Length)
        {
            NinjaGoCheckItem(now);
            return;
        }

        var index = NinjaPickIndex[_ninjaPickStep];
        if (now < _ninjaWaitUntil)
        {
            return;
        }

        if (!IsWindowsMessagePanelOpen())
        {
            if (index < 0)
            {
                NinjaGoCheckItem(now);
                return;
            }

            if (_ninjaTries > 0 && now >= _ninjaDeadline)
            {
                PauseNinjaJob("对话中途关了 " + NinjaWho(GetMainPlayerUidSafe()));
            }

            return;
        }

        var seq = NinjaDialogSeq();
        if (_ninjaPickStep > 0 && seq == _ninjaSeq)
        {
            if (now >= _ninjaDeadline)
            {
                if (index < 0)
                {
                    NinjaGoCheckItem(now);
                    return;
                }

                PauseNinjaJob("下一句对话没来 " + NinjaWho(GetMainPlayerUidSafe()));
            }

            return;
        }

        if (index < 0)
        {
            NinjaLogFourthChoices();
        }

        var picked = index < 0
            ? TryNinjaCancelDialogue()
            : TryPickFirstDialogueOption(index, false);
        if (!picked)
        {
            if (index < 0)
            {
                NinjaSetNote(NinjaWho(GetMainPlayerUidSafe()) + " 没有取消，查背包");
                Tip("转职忍者：没有取消，开始查背包");
                NinjaGoCheckItem(now);
                return;
            }

            PauseNinjaJob("选不了第" + (index + 1) + "项 " + NinjaWho(GetMainPlayerUidSafe()));
            return;
        }

        _ninjaSeq = seq;
        _ninjaPickStep++;
        _ninjaTries++;
        _ninjaWaitUntil = now + 400;
        _ninjaDeadline = now + 8000;
        NinjaSetNote(NinjaWho(GetMainPlayerUidSafe())
            + (index < 0 ? " 已选取消" : " 已选第" + (index + 1) + "项"));
    }

    private static void NinjaLogFourthChoices()
    {
        try
        {
            var text = "";
            var panel = GetUiPanel("UI_WindowsMessage");
            if (panel != null)
            {
                var label = GetMember(panel, "m_Txt_Content");
                text = Convert.ToString(GetProp(label, "text") ?? GetMember(label, "text") ?? "") ?? "";
                text = text.Replace("\r", " ").Replace("\n", " ");
                if (text.Length > 40)
                {
                    text = text.Substring(0, 40);
                }
            }

            var data = new StringBuilder();
            var npcMgr = GetManagerInstance("NpcManager");
            var wmdb = npcMgr == null ? null : GetMember(npcMgr, "wmdb");
            var buttonData = wmdb == null ? null : GetMember(wmdb, "buttonData") as Array;
            var real = 0;
            if (buttonData != null)
            {
                for (var i = 0; i < buttonData.Length && i < 9; i++)
                {
                    var btn = buttonData.GetValue(i);
                    if (btn == null)
                    {
                        continue;
                    }

                    var name = (Convert.ToString(GetMember(btn, "name") ?? "") ?? "").Trim();
                    var value = Convert.ToInt32(GetMember(btn, "value") ?? -1);
                    if (data.Length > 0)
                    {
                        data.Append(" | ");
                    }

                    if (string.IsNullOrEmpty(name))
                    {
                        data.Append("空");
                        continue;
                    }

                    var cancel = IsDialogueCancelName(name);
                    if (!cancel && value >= 0)
                    {
                        real++;
                        data.Append("第").Append(real).Append("项 ");
                    }

                    data.Append(name).Append("=").Append(value);
                    if (cancel)
                    {
                        data.Append("(取消)");
                    }
                }
            }

            var ui = new StringBuilder();
            if (panel != null)
            {
                string[] fields =
                {
                    "m_Btn_Commond1", "m_Btn_Commond2", "m_Btn_Commond3", "m_Btn_Commond4",
                    "m_Btn_Commond5", "m_Btn_Commond6", "m_Btn_Commond7", "m_Btn_Commond8",
                    "m_Btn_Commond9"
                };
                for (var i = 0; i < fields.Length; i++)
                {
                    var btn = GetMember(panel, fields[i]);
                    if (btn == null)
                    {
                        continue;
                    }

                    var title = (GetCustomButtonTitle(btn) ?? "").Trim();
                    if (string.IsNullOrEmpty(title) && !IsUnityObjectActive(btn))
                    {
                        continue;
                    }

                    if (ui.Length > 0)
                    {
                        ui.Append(" | ");
                    }

                    ui.Append(i + 1).Append(":").Append(string.IsNullOrEmpty(title) ? "空" : title);
                    if (!IsUnityObjectActive(btn))
                    {
                        ui.Append("(隐藏)");
                    }
                }
            }

            var line = "ninja-job 4th text=" + text
                + " data=[" + data + "] ui=[" + ui + "]";
            WriteLog(line);
        }
        catch (Exception ex)
        {
            WriteLog("ninja-job 4th EX " + RootMessage(ex));
        }
    }

    private static void NinjaGoCheckItem(long now)
    {
        _ninjaPhase = NinjaPhaseItem;
        _ninjaTries = 0;
        _ninjaWaitUntil = now + 800;
    }

    private static void NinjaTickItem(long now)
    {
        var uid = GetMainPlayerUidSafe();
        if (IsWindowsMessagePanelOpen() || NinjaConfirmOpen())
        {
            if (now < _ninjaWaitUntil)
            {
                return;
            }

            TryClickWindowsMessageOkOnly();
            TryConfirmMessageBoxPanel();
            _ninjaWaitUntil = now + 600;
            return;
        }

        if (FindBagItemSlotByKeyword(uid, NinjaSpear) >= 0)
        {
            Tip("转职忍者：" + NinjaWho(uid) + " 已有试用平民枪");
            WriteLog("ninja-job spear ok " + uid);
            _ninjaIndex++;
            _ninjaTries = 0;
            _ninjaPickStep = 0;
            _ninjaPhase = NinjaPhaseSwitch;
            _ninjaWaitUntil = now + 400;
            return;
        }

        if (_ninjaTries == 0)
        {
            _ninjaTries = 1;
            _ninjaWaitUntil = now + 3000;
            NinjaSetNote("查试用平民枪 " + NinjaWho(uid));
            return;
        }

        if (now >= _ninjaWaitUntil)
        {
            PauseNinjaJob(NinjaWho(uid) + " 背包没有试用平民枪");
        }
    }

    private static void NinjaTickSummon(long now)
    {
        var uid = GetMainPlayerUidSafe();
        if (!NinjaSendMulti("一键召唤", uid, false))
        {
            PauseNinjaJob("一键召唤失败");
            return;
        }

        _ninjaPhase = NinjaPhaseTeam;
        _ninjaTries = 0;
        _ninjaDeadline = now + 30000;
        NinjaSetNote("一键召唤，等 5 人");
        Tip("转职忍者：一键召唤");
        WriteLog("ninja-job summon " + uid);
    }

    private static void NinjaTickTeam(long now)
    {
        var n = GetEscortTeamNum();
        NinjaSetNote("队伍 " + n + " 人");
        if (n >= 5)
        {
            StopNinjaJob("完成，队伍 5 人");
            return;
        }

        if (now >= _ninjaDeadline)
        {
            PauseNinjaJob("召唤后队伍是 " + n + " 人");
        }
    }

    private static bool NinjaJobReachedOpa()
    {
        int floor;
        string floorName;
        int mapRes;
        int x;
        int y;
        if (!NinjaReadPlace(out floor, out floorName, out mapRes, out x, out y))
        {
            return false;
        }

        if (floor != NinjaOpaFloor)
        {
            return false;
        }

        var dist = Math.Abs(x - NinjaOpaX) + Math.Abs(y - NinjaOpaY);
        if (dist <= 2)
        {
            return true;
        }

        return dist <= 8 && IsWindowsMessagePanelOpen();
    }

    private static void NinjaJobLeaveEscort()
    {
        if (!_ninjaJobActive || _ninjaPhase != NinjaPhaseEscort)
        {
            return;
        }

        WriteLog("ninja-job leave escort");
        TryNinjaCancelDialogue();
        NinjaReleaseEscort();
        _ninjaPhase = NinjaPhaseStand;
        _ninjaTries = 0;
        _ninjaPickStep = 0;
        _ninjaWaitUntil = 0;
        _ninjaDeadline = NowMs() + 60000;
        NinjaSetNote("补走到 15,9");
        Tip("转职忍者：已到欧帕面前，停止护航");
    }

    private static bool NinjaBeginEscort()
    {
        _ninjaSavedQueue.Clear();
        for (var i = 0; i < _escortQueue.Count; i++)
        {
            _ninjaSavedQueue.Add(_escortQueue[i]);
        }

        _ninjaSavedIndex = _escortQueueIndex;
        _escortQueue.Clear();
        _escortQueueIndex = -1;
        _escortQueue.Add(new EscortCandidate
        {
            Id = NinjaMissionId,
            Title = "职业试炼",
            Status = "转职"
        });
        _ninjaOwnsEscort = true;
        try
        {
            StartEscortQueue();
        }
        catch (Exception ex)
        {
            WriteLog("ninja-job escort EX " + RootMessage(ex));
        }

        if (!_escortActive)
        {
            NinjaReleaseEscort();
            return false;
        }

        return true;
    }

    private static void NinjaReleaseEscort()
    {
        if (!_ninjaOwnsEscort)
        {
            return;
        }

        _ninjaOwnsEscort = false;
        try
        {
            AbortEscortTaskPathFully("ninja-job");
        }
        catch
        {
            // ignore
        }

        var wasActive = _escortActive;
        _escortPicking = false;
        _escortActive = false;
        _escortPaused = false;
        _escortPauseReason = "";
        _escortLastDiag = "";
        StopEscortAlertRing();
        _escortMissionId = -1;
        _escortMissionTitle = "";
        _escortQueueIndex = -1;
        _escortBetweenTasksWaitMs = 0;
        _escortAwaitingReadyMs = 0;
        _escortRecoverAttempts = 0;
        ClearEscortStuckPending();
        _escortFinishWaitMs = 0;
        StopEscortEncounterWait("ninja-job", false);
        _escortPrevInBattle = false;
        _escortQueue.Clear();
        for (var i = 0; i < _ninjaSavedQueue.Count; i++)
        {
            _escortQueue.Add(_ninjaSavedQueue[i]);
        }

        _escortQueueIndex = _ninjaSavedIndex;
        _ninjaSavedQueue.Clear();
        _ninjaSavedIndex = -1;
        if (wasActive)
        {
            try
            {
                StopTaskNavigation(false);
            }
            catch
            {
                // ignore
            }
        }

        TryRebuildEscortTab();
    }

    private static void PauseNinjaJob(string reason)
    {
        if (!_ninjaJobActive || _ninjaJobPaused)
        {
            return;
        }

        _ninjaJobPaused = true;
        _ninjaSawQuit = false;
        if (_ninjaOwnsEscort && _escortActive && !_escortPaused)
        {
            PauseEscort(reason, false);
        }

        NinjaSetNote(reason ?? "已暂停");
        SetControlResult(false, _ninjaJobNote);
        Tip("转职忍者：" + _ninjaJobNote + "，中控再点一次继续");
        WriteLog("ninja-job pause " + _ninjaJobNote + " phase=" + _ninjaPhase);
        NinjaRefreshButton();
    }

    private static void StopNinjaJob(string reason)
    {
        if (_ninjaOwnsEscort)
        {
            NinjaReleaseEscort();
        }

        _ninjaJobActive = false;
        _ninjaJobPaused = false;
        _ninjaSawQuit = false;
        _ninjaPhase = 0;
        _ninjaUids = new List<string>();
        NinjaSetNote(reason ?? "已停止");
        var done = (_ninjaJobNote ?? "").IndexOf("完成", StringComparison.Ordinal) >= 0;
        SetControlResult(done, _ninjaJobNote);
        Tip("转职忍者：" + _ninjaJobNote);
        WriteLog("ninja-job stop " + _ninjaJobNote);
        NinjaRefreshButton();
    }

    private static void NinjaSetNote(string note)
    {
        _ninjaJobNote = note ?? "";
        if (_ninjaJobActive && !_ninjaJobPaused)
        {
            SetControlResult(false, "进行中 " + _ninjaJobNote);
        }

        RefreshScriptRunStatus();
    }

    private static void NinjaRefreshButton()
    {
        RefreshScriptRunStatus();
        if (_visible && _tab == TabScript)
        {
            ClearBody();
            BuildScriptBody();
            RefreshTabButtonLabels();
        }
    }

    private static List<string> NinjaCollectTargets()
    {
        var list = new List<string>();
        try
        {
            var teamData = GetStaticMember("PlayerDataHolder", "teamData") as Array;
            if (teamData == null)
            {
                return list;
            }

            for (var i = 0; i < teamData.Length; i++)
            {
                var slot = teamData.GetValue(i);
                if (slot == null || Convert.ToInt32(GetMember(slot, "UseFlag") ?? 0) != 1)
                {
                    continue;
                }

                var raw = GetMember(slot, "Player");
                var uid = Convert.ToString(GetMember(raw, "Uid") ?? "") ?? "";
                if (string.IsNullOrEmpty(uid) || list.Contains(uid))
                {
                    continue;
                }

                var player = GetPlayer(uid) ?? raw;
                var job = Convert.ToString(GetMember(player, "JobName") ?? "") ?? "";
                if (job.IndexOf("佣兵", StringComparison.Ordinal) >= 0)
                {
                    continue;
                }

                if (NinjaIsPriest(player) || NinjaIsNinja(player))
                {
                    WriteLog("ninja-job skip " + (NinjaIsNinja(player) ? "ninja " : "priest ")
                             + uid + " " + job);
                    continue;
                }

                list.Add(uid);
            }
        }
        catch (Exception ex)
        {
            WriteLog("ninja-job collect EX " + RootMessage(ex));
        }

        return list;
    }

    private static bool NinjaIsPriest(object player)
    {
        if (player == null)
        {
            return false;
        }

        var ancestryId = Convert.ToInt32(GetMember(player, "JobAncestry") ?? -1);
        if (ancestryId == NinjaPriestAncestry)
        {
            return true;
        }

        var ancestry = Convert.ToString(GetMember(player, "JobAncestryName") ?? "") ?? "";
        var job = Convert.ToString(GetMember(player, "JobName") ?? "") ?? "";
        return ancestry.IndexOf("传教", StringComparison.Ordinal) >= 0
               || job.IndexOf("传教", StringComparison.Ordinal) >= 0;
    }

    private static bool NinjaIsNinja(object player)
    {
        if (player == null)
        {
            return false;
        }

        var ancestryId = Convert.ToInt32(GetMember(player, "JobAncestry") ?? -1);
        if (ancestryId == NinjaAncestry)
        {
            return true;
        }

        var ancestry = Convert.ToString(GetMember(player, "JobAncestryName") ?? "") ?? "";
        var job = Convert.ToString(GetMember(player, "JobName") ?? "") ?? "";
        return ancestry.IndexOf("忍者", StringComparison.Ordinal) >= 0
               || job.IndexOf("忍者", StringComparison.Ordinal) >= 0;
    }

    private static bool NinjaSendReset(string uid)
    {
        try
        {
            var resetId = NinjaResetFallback;
            var mission = NinjaMissionOf(uid);
            if (mission != null)
            {
                var live = Convert.ToInt32(GetMember(mission, "resetId") ?? 0);
                if (live > 0)
                {
                    resetId = live;
                }
            }

            var resetType = FindType("Proto_CS_ResetTask");
            var lss = FindType("LSSPROTO");
            var opcodeField = lss?.GetField("LSSPROTO_RESET_TASK_FUNC", BindingFlags.Public | BindingFlags.Static);
            var net = GetManagerInstance("NetManager");
            var send = net?.GetType().GetMethod("SendMessage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (resetType == null || opcodeField == null || net == null || send == null)
            {
                WriteLog("ninja-job reset missing reflect");
                return false;
            }

            var msg = Activator.CreateInstance(resetType);
            SetMember(msg, "Type", "重置任务");
            SetMember(msg, "Id", resetId.ToString());
            SetMember(msg, "KUid", uid);
            send.Invoke(net, new object[] { opcodeField.GetValue(null), msg });
            WriteLog("ninja-job reset uid=" + uid + " id=" + resetId);
            Tip("转职忍者：重置职业试炼 " + NinjaWho(uid));
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("ninja-job reset EX " + RootMessage(ex));
            return false;
        }
    }

    private static object NinjaMissionOf(string uid)
    {
        try
        {
            var holder = FindType("MissionDataHolder");
            var get = holder?.GetMethod(
                "GetMissionDataFromUid",
                BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
            var dictObj = get?.Invoke(null, new object[] { uid });
            if (dictObj == null)
            {
                return null;
            }

            if (dictObj is IDictionary idict)
            {
                return idict.Contains(NinjaMissionId) ? idict[NinjaMissionId] : null;
            }

            var contains = dictObj.GetType().GetMethod("ContainsKey");
            if (contains != null
                && !Convert.ToBoolean(contains.Invoke(dictObj, new object[] { NinjaMissionId })))
            {
                return null;
            }

            return dictObj.GetType().GetProperty("Item")?.GetValue(dictObj, new object[] { NinjaMissionId });
        }
        catch
        {
            return null;
        }
    }

    private static bool NinjaSendMulti(string op, string uid, bool refreshPos)
    {
        try
        {
            var teamMgr = GetManagerInstance("TeamManager");
            var pd = GetStaticMember("PlayerDataHolder", "playerData");
            var location = GetStaticMember("PlayerDataHolder", "location");
            if (teamMgr == null || pd == null || location == null || string.IsNullOrEmpty(uid))
            {
                return false;
            }

            var mapId = Convert.ToInt32(GetMember(pd, "mapId") ?? 0);
            var floor = Convert.ToInt32(GetMember(pd, "floor") ?? 0);
            var send = teamMgr.GetType().GetMethod(
                "SendMulti",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(int), typeof(int), location.GetType(), typeof(string) },
                null);
            if (send == null)
            {
                return false;
            }

            send.Invoke(teamMgr, new object[] { op, mapId, floor, location, uid });
            if (refreshPos)
            {
                SetMember(teamMgr, "IsRefreshPos", true);
            }

            WriteLog("ninja-job multi " + op + " " + uid);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog("ninja-job multi EX " + RootMessage(ex));
            return false;
        }
    }

    private static bool NinjaReadPlace(out int floor, out string floorName, out int mapRes, out int x, out int y)
    {
        x = 0;
        y = 0;
        if (!TryGetCurrentMapInfo(out floor, out floorName, out mapRes))
        {
            return false;
        }

        return TryGetPlayerXY(out x, out y);
    }

    private static int NinjaDialogSeq()
    {
        try
        {
            var wmdb = GetMember(GetManagerInstance("NpcManager"), "wmdb");
            return Convert.ToInt32(GetMember(wmdb, "seqno") ?? 0);
        }
        catch
        {
            return 0;
        }
    }

    private static bool NinjaConfirmOpen()
    {
        try
        {
            var panel = GetUiPanel("MessageBoxPanel");
            return panel != null && IsUnityObjectActive(panel);
        }
        catch
        {
            return false;
        }
    }

    private static bool TryNinjaCancelDialogue()
    {
        try
        {
            var panel = GetUiPanel("UI_WindowsMessage");
            if (panel == null || !IsUnityObjectActive(panel))
            {
                return false;
            }

            string[] names =
            {
                "m_Btn_Commond1", "m_Btn_Commond2", "m_Btn_Commond3", "m_Btn_Commond4",
                "m_Btn_Commond5", "m_Btn_Commond6", "m_Btn_Commond7", "m_Btn_Commond8",
                "m_Btn_Commond9"
            };
            foreach (var fieldName in names)
            {
                var btn = GetMember(panel, fieldName);
                if (btn == null || !IsUnityObjectActive(btn))
                {
                    continue;
                }

                var title = GetCustomButtonTitle(btn);
                if (IsDialogueCancelName(title) && InvokeButtonClick(btn))
                {
                    WriteLog("ninja-job cancel dialog");
                    return true;
                }
            }

            if (TryPickFirstDialogueOption(0, false, true))
            {
                WriteLog("ninja-job cancel send");
                return true;
            }
        }
        catch (Exception ex)
        {
            WriteLog("ninja-job cancel EX " + RootMessage(ex));
        }

        return false;
    }

    private static string NinjaWho(string uid)
    {
        try
        {
            var name = Convert.ToString(GetMember(GetPlayer(uid), "name") ?? "") ?? "";
            if (!string.IsNullOrEmpty(name))
            {
                return name;
            }
        }
        catch
        {
            // ignore
        }

        return string.IsNullOrEmpty(uid) ? "角色" : uid;
    }
}
