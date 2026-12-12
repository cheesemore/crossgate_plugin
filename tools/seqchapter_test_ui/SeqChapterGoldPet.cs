using System;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// 中控「金银卡宠」。1 级金卡：Level==1 且 ETRARE 从 2 起（含捕捉金卡）。1 级银卡：Level==1 且 ETRARE==1。
/// 同一窗口先按分宠的账号宠物仓，把队员的目标宠一只只存给队长。队长宠物栏只有 5 格，满了就停。
/// 队长再按道具交易把这一只摆给目标窗口。摆宠是 Proto_TradeList.Type=2，Index 用宠物 data.Index。
/// 目标宠物栏满了就回收队长身上的同档 1 级宠。回收先弹出确认框，点确定后
/// PetManager.SendPetRecycle("回收宠物", uid, index, 1, 0, 0)。
/// 慎用「队长回收金卡宠 / 银卡宠」只回收本窗口队长的对应 1 级宠。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int GoldPetLevel = 1;
    private const int GoldPetRareMin = 2;
    private const int GoldPetSlots = 5;
    private const int GoldPetMaxTries = 3;
    private const long GoldPetStepMs = 700;
    private const long GoldPetWaitMs = 8000;

    private const int GoldKindToCaptain = 1;
    private const int GoldKindRecycle = 2;

    private const int GoldPhaseOpen = 1;
    private const int GoldPhaseWaitList = 2;
    private const int GoldPhaseRest = 3;
    private const int GoldPhaseStore = 4;
    private const int GoldPhaseWaitGone = 5;
    private const int GoldPhaseWaitBank = 6;
    private const int GoldPhaseTake = 7;
    private const int GoldPhaseWaitTake = 8;
    private const int GoldPhaseRcRest = 11;
    private const int GoldPhaseRcBox = 12;
    private const int GoldPhaseRcConfirm = 13;
    private const int GoldPhaseRcWait = 14;

    /// <summary>真=只认 1 级银卡（ETRARE==1）。假=1 级金卡（ETRARE 从 2 起）。</summary>
    private static bool _goldPetSilver;
    private static bool _goldPetActive;
    private static int _goldPetKind;
    private static int _goldPetPhase;
    private static string _goldPetNote = "";
    private static long _goldPetSinceMs;
    private static long _goldPetDelayUntilMs;
    private static int _goldPetTries;
    private static bool _goldPetAll;
    private static int _goldPetRecycled;
    private static string _goldPetCaptain = "";
    private static string _goldPetMember = "";
    private static int _goldPetSlot = -1;
    private static int _goldPetIndex = -1;
    private static int _goldPetRare;
    private static string _goldPetName = "";
    private static List<int> _goldPetBankBefore;
    private static int _goldPetBankIndex = -1;
    private static List<int> _goldPetCapBefore;
    private static bool _goldPetBoxShown;
    private static bool _goldPetRecycleSent;
    private static long _goldPetRestSentMs;

    private sealed class GoldPetSnap
    {
        public string Uid;
        public int Slot;
        public int Index;
        public int Rare;
        public string Name;
        public int Status;
    }

    /// <summary>已探测 member=队员只数 cap=队长只数 free=队长空位。</summary>
    public static string TryProbeGoldPetFromControl(bool silver)
    {
        _goldPetSilver = silver;
        var cap = GetCaptainUid();
        var member = 0;
        var onCap = 0;
        var free = 0;
        if (!string.IsNullOrEmpty(cap))
        {
            onCap = GoldPetCount(cap);
            free = GoldPetFree(cap);
            var uids = CollectTeamOrMultiUids();
            for (var i = 0; i < uids.Count; i++)
            {
                if (!string.IsNullOrEmpty(uids[i]) && uids[i] != cap)
                {
                    member += GoldPetCount(uids[i]);
                }
            }
        }

        var msg = "已探测 member=" + member + " cap=" + onCap + " free=" + free;
        SetControlResult(true, msg);
        return msg;
    }

    /// <summary>队员经账号宠物仓交给队长一只。满了或没有可交时立刻结束，成功说明写在结果里。</summary>
    public static string TryStartGoldPetToCaptainFromControl(bool silver)
    {
        if (_goldPetActive)
        {
            return GoldPetKindName() + "已在运行";
        }

        _goldPetSilver = silver;

        if (!IsLocalCaptain())
        {
            SetControlResult(false, "请在队长窗口运行");
            return "请在队长窗口运行";
        }

        if (IsInBattleNow())
        {
            SetControlResult(false, "战斗中不能交宠");
            return "战斗中不能交宠";
        }

        var cap = GetMainPlayerUidSafe();
        if (string.IsNullOrEmpty(cap))
        {
            SetControlResult(false, "没有队长");
            return "没有队长";
        }

        if (GoldPetFree(cap) <= 0)
        {
            SetControlResult(true, "队长已满");
            return "已启动";
        }

        GoldPetSnap pet;
        if (!GoldPetFindMember(cap, out pet))
        {
            SetControlResult(true, "没有可交");
            return "已启动";
        }

        _goldPetActive = true;
        _goldPetKind = GoldKindToCaptain;
        _goldPetAll = false;
        _goldPetRecycled = 0;
        _goldPetCaptain = cap;
        _goldPetMember = pet.Uid;
        _goldPetSlot = pet.Slot;
        _goldPetIndex = pet.Index;
        _goldPetRare = pet.Rare;
        _goldPetName = pet.Name;
        _goldPetTries = 0;
        _goldPetDelayUntilMs = 0;
        _goldPetBankIndex = -1;
        _goldPetBoxShown = false;
        _goldPetRecycleSent = false;
        GoldPetEnter(GoldPhaseOpen, "开超银");
        SetControlResult(false, "进行中 交给队长");
        Tip(GoldPetKindName() + "：交给队长");
        WriteLog(GoldPetLogTag() + " to-cap " + TailUid(pet.Uid) + " slot=" + pet.Slot + " index=" + pet.Index);
        return "已启动";
    }

    /// <summary>队长把身上一只 1 级金卡摆给对方。接收方用 TryStartGoldPetTradeAsReceiver。</summary>
    public static string TryStartGoldPetTradeAsSender(string partnerUid, bool silver)
    {
        _goldPetSilver = silver;
        if (_playerTradeActive)
        {
            SetControlResult(false, "交易已在运行");
            return "交易已在运行";
        }

        if (!IsLocalCaptain())
        {
            SetControlResult(false, "请在队长窗口运行");
            return "请在队长窗口运行";
        }

        if (string.IsNullOrWhiteSpace(partnerUid))
        {
            SetControlResult(false, "无对方uid");
            return "无对方uid";
        }

        var uid = TradeSelfUid();
        GoldPetSnap pet;
        if (!GoldPetFindOn(uid, out pet))
        {
            SetControlResult(false, "没有1级" + GoldPetKindName());
            return "没有1级" + GoldPetKindName();
        }

        if (!EnsurePlayerTradeNetHook())
        {
            SetControlResult(false, "交易协议钩子失败");
            return "交易协议钩子失败";
        }

        if (!TryTradeManagerOpen(partnerUid.Trim()))
        {
            SetControlResult(false, "请求交易发包失败");
            return "请求交易发包失败";
        }

        ResetPlayerTradeFlags();
        _playerTradeActive = true;
        _playerTradeFromControl = true;
        _playerTradeRole = PlayerTradeRoleSender;
        _playerTradePhase = PtPhaseWaitOpen;
        _playerTradePartnerUid = partnerUid.Trim();
        _playerTradeExpectSenderUid = uid;
        _playerTradeKeyword = "";
        _playerTradeBagIndexes = null;
        _playerTradePetMode = true;
        _playerTradePetIndex = pet.Index;
        _playerTradePetCountBefore = GoldPetOccupied(uid);
        _playerTradeStartMs = NowMs();
        _playerTradeSinceMs = _playerTradeStartMs;
        _playerTradeNote = "已请求 等开窗";
        _goldPetRestSentMs = 0;
        Tip(GoldPetKindName() + "交易：已向对方发起");
        WriteLog(GoldPetLogTag() + " send partner=" + partnerUid + " index=" + pet.Index + " name=" + pet.Name);
        RefreshScriptRunStatus();
        SetControlResult(false, "进行中 " + GoldPetKindName() + "交易给出");
        return "已启动";
    }

    /// <summary>等对方把一只宠物交易过来。宠物栏没有空位时不接。</summary>
    public static string TryStartGoldPetTradeAsReceiver(string expectSenderUid, bool silver)
    {
        _goldPetSilver = silver;
        if (_playerTradeActive)
        {
            SetControlResult(false, "交易已在运行");
            return "交易已在运行";
        }

        if (string.IsNullOrWhiteSpace(expectSenderUid))
        {
            SetControlResult(false, "无发起方uid");
            return "无发起方uid";
        }

        var uid = TradeSelfUid();
        if (string.IsNullOrEmpty(uid))
        {
            SetControlResult(false, "无本机uid");
            return "无本机uid";
        }

        if (GoldPetFree(uid) <= 0)
        {
            SetControlResult(false, "宠物栏已满");
            return "宠物栏已满";
        }

        if (!EnsurePlayerTradeNetHook())
        {
            SetControlResult(false, "交易协议钩子失败");
            return "交易协议钩子失败";
        }

        ResetPlayerTradeFlags();
        _playerTradeActive = true;
        _playerTradeFromControl = true;
        _playerTradeRole = PlayerTradeRoleReceiver;
        _playerTradePhase = PtPhaseWaitRequest;
        _playerTradeExpectSenderUid = expectSenderUid.Trim();
        _playerTradePartnerUid = expectSenderUid.Trim();
        _playerTradeKeyword = "";
        _playerTradeBagIndexes = null;
        _playerTradePetMode = true;
        _playerTradePetIndex = -1;
        _playerTradePetCountBefore = GoldPetOccupied(uid);
        _playerTradeStartMs = NowMs();
        _playerTradeSinceMs = _playerTradeStartMs;
        _playerTradeNote = "等待 " + TailUid(expectSenderUid) + " 发起";
        Tip(GoldPetKindName() + "交易：接收已就绪");
        WriteLog(GoldPetLogTag() + " recv expect=" + expectSenderUid + " free=" + GoldPetFree(uid));
        RefreshScriptRunStatus();
        SetControlResult(false, "进行中 " + GoldPetKindName() + "交易接收");
        return "已启动";
    }

    /// <summary>回收 1 级金卡。all 为真时队长把身上的都回收，非队长直接结束。</summary>
    public static string TryStartGoldPetRecycleFromControl(bool all, bool silver)
    {
        if (_goldPetActive)
        {
            return GoldPetKindName() + "已在运行";
        }

        _goldPetSilver = silver;

        if (all && !IsLocalCaptain())
        {
            SetControlResult(true, "队员跟随");
            return "已启动 队员跟随";
        }

        if (IsInBattleNow())
        {
            SetControlResult(false, "战斗中不能回收");
            return "战斗中不能回收";
        }

        var uid = all ? GetMainPlayerUidSafe() : TradeSelfUid();
        if (string.IsNullOrEmpty(uid))
        {
            SetControlResult(false, "没有角色");
            return "没有角色";
        }

        GoldPetLogList(uid, all ? "队长回收" : "回收一只");
        GoldPetSnap pet;
        if (!GoldPetFindOn(uid, out pet))
        {
            WriteLog(GoldPetLogTag() + " recycle miss 没有1级" + GoldPetKindName() + " uid尾" + TailUid(uid));
            SetControlResult(true, all ? "队长没有1级" + GoldPetKindName() : "没有1级" + GoldPetKindName());
            return "已启动";
        }

        _goldPetActive = true;
        _goldPetKind = GoldKindRecycle;
        _goldPetAll = all;
        _goldPetRecycled = 0;
        _goldPetCaptain = uid;
        _goldPetMember = uid;
        _goldPetSlot = pet.Slot;
        _goldPetIndex = pet.Index;
        _goldPetRare = pet.Rare;
        _goldPetName = pet.Name;
        _goldPetTries = 0;
        _goldPetDelayUntilMs = 0;
        _goldPetBoxShown = false;
        _goldPetRecycleSent = false;
        _goldPetRestSentMs = 0;
        GoldPetEnter(GoldPhaseRcRest, all ? "队长回收" : "回收一只");
        SetControlResult(false, "进行中 " + (all ? "队长回收" + GoldPetKindName() : "回收" + GoldPetKindName()));
        Tip(all ? "队长回收" + GoldPetKindName() + "：开始" : GoldPetKindName() + "：回收一只");
        WriteLog(GoldPetLogTag() + " recycle all=" + (all ? 1 : 0) + " index=" + pet.Index);
        return "已启动";
    }

    private static void TickGoldPet()
    {
        if (!_goldPetActive)
        {
            return;
        }

        var now = NowMs();
        if (_goldPetDelayUntilMs > 0 && now < _goldPetDelayUntilMs)
        {
            return;
        }

        _goldPetDelayUntilMs = 0;
        if (IsInBattleNow())
        {
            _goldPetNote = "战斗中，等出战";
            RefreshScriptRunStatus();
            return;
        }

        if (_goldPetKind == GoldKindRecycle)
        {
            TickGoldPetRecycle(now);
        }
        else
        {
            TickGoldPetToCaptain(now);
        }

        RefreshScriptRunStatus();
    }

    private static void TickGoldPetToCaptain(long now)
    {
        switch (_goldPetPhase)
        {
            case GoldPhaseOpen:
                GoldPetOpenBank(_goldPetMember);
                GoldPetEnter(GoldPhaseWaitList, "等超银列表");
                break;
            case GoldPhaseWaitList:
                TrySwitchPetStorageToAccountTab();
                if (!PetStorageAccountListLooksReady())
                {
                    if (now - _goldPetSinceMs < GoldPetWaitMs)
                    {
                        _goldPetNote = "等超银列表";
                        break;
                    }

                    _goldPetTries++;
                    if (_goldPetTries >= GoldPetMaxTries)
                    {
                        StopGoldPet("超银列表没打开", false);
                        return;
                    }

                    GoldPetOpenBank(_goldPetMember);
                    _goldPetSinceMs = now;
                    break;
                }

                GoldPetEnter(GoldPhaseRest, "准备存");
                break;
            case GoldPhaseRest:
                int status;
                if (!PetSplitSlotAlive(_goldPetMember, _goldPetSlot, out status))
                {
                    StopGoldPet("这只宠物不在了", false);
                    return;
                }

                if (status != PetStatusRest)
                {
                    if (!PetSplitSetStatus(_goldPetMember, _goldPetSlot, PetStatusRest))
                    {
                        StopGoldPet("改休息失败", false);
                        return;
                    }

                    _goldPetNote = "改休息";
                    _goldPetDelayUntilMs = now + GoldPetStepMs;
                    _goldPetTries++;
                    if (_goldPetTries >= GoldPetMaxTries)
                    {
                        StopGoldPet("还不能存", false);
                    }

                    return;
                }

                _goldPetTries = 0;
                GoldPetEnter(GoldPhaseStore, "存给队长");
                break;
            case GoldPhaseStore:
                List<int> before;
                if (!TryListAccountPetIndexes(out before))
                {
                    StopGoldPet("存之前没读到超银", false);
                    return;
                }

                _goldPetBankBefore = before;
                var sendIndex = PetSplitSendIndex(_goldPetMember, _goldPetSlot);
                if (sendIndex < 0 || !TrySendBankPet(true, _goldPetMember, "存宠物", sendIndex))
                {
                    StopGoldPet("存宠发包失败", false);
                    return;
                }

                _goldPetIndex = sendIndex;
                GoldPetEnter(GoldPhaseWaitGone, "等离开队员");
                break;
            case GoldPhaseWaitGone:
                int goneStatus;
                if (!PetSplitSlotAlive(_goldPetMember, _goldPetSlot, out goneStatus))
                {
                    GoldPetOpenBank(_goldPetCaptain);
                    GoldPetEnter(GoldPhaseWaitBank, "等超银出现");
                    return;
                }

                if (now - _goldPetSinceMs >= GoldPetWaitMs)
                {
                    StopGoldPet("没有存进去", false);
                }

                break;
            case GoldPhaseWaitBank:
                TrySwitchPetStorageToAccountTab();
                List<int> nowIndexes;
                if (PetStorageAccountListLooksReady() && TryListAccountPetIndexes(out nowIndexes))
                {
                    var fresh = -1;
                    for (var i = 0; i < nowIndexes.Count; i++)
                    {
                        if (_goldPetBankBefore == null || !_goldPetBankBefore.Contains(nowIndexes[i]))
                        {
                            fresh = nowIndexes[i];
                            break;
                        }
                    }

                    if (fresh >= 0)
                    {
                        _goldPetBankIndex = fresh;
                        GoldPetEnter(GoldPhaseTake, "队长取出");
                        return;
                    }
                }

                if (now - _goldPetSinceMs >= GoldPetWaitMs)
                {
                    StopGoldPet("超银没看到这只", false);
                }

                break;
            case GoldPhaseTake:
                _goldPetCapBefore = PetSplitOccupiedSlots(_goldPetCaptain);
                if (!TrySendBankPet(true, _goldPetCaptain, "取宠物", _goldPetBankIndex))
                {
                    StopGoldPet("队长取宠发包失败", false);
                    return;
                }

                GoldPetEnter(GoldPhaseWaitTake, "等队长拿到");
                break;
            case GoldPhaseWaitTake:
                if (PetSplitNewSlot(_goldPetCaptain, _goldPetCapBefore) >= 0)
                {
                    try
                    {
                        TryDismissBankUiAfterStore();
                    }
                    catch
                    {
                        // ignore
                    }

                    StopGoldPet("已交给队长 " + _goldPetName, true);
                    return;
                }

                if (now - _goldPetSinceMs >= GoldPetWaitMs)
                {
                    StopGoldPet("队长没有取到", false);
                }

                break;
        }
    }

    private static void TickGoldPetRecycle(long now)
    {
        switch (_goldPetPhase)
        {
            case GoldPhaseRcRest:
                int status;
                if (!PetSplitSlotAlive(_goldPetMember, _goldPetSlot, out status))
                {
                    GoldPetRecycleNext(now);
                    return;
                }

                if (status != PetStatusRest)
                {
                    if (now - _goldPetRestSentMs >= GoldPetStepMs)
                    {
                        _goldPetRestSentMs = now;
                        if (!PetSplitSetStatus(_goldPetMember, _goldPetSlot, PetStatusRest))
                        {
                            StopGoldPet("改休息失败", false);
                            return;
                        }
                    }

                    _goldPetNote = "改休息";
                    if (now - _goldPetSinceMs > GoldPetWaitMs)
                    {
                        StopGoldPet("还不能回收", false);
                    }

                    return;
                }

                _goldPetBoxShown = false;
                _goldPetRecycleSent = false;
                GoldPetEnter(GoldPhaseRcBox, "弹出确认");
                break;
            case GoldPhaseRcBox:
                if (!_goldPetBoxShown)
                {
                    _goldPetBoxShown = true;
                    if (!GoldPetShowRecycleBox())
                    {
                        WriteLog(GoldPetLogTag() + " recycle box miss, send direct");
                        GoldPetSendRecycleNow();
                        GoldPetEnter(GoldPhaseRcWait, "等回收");
                        return;
                    }
                }

                GoldPetEnter(GoldPhaseRcConfirm, "等确定");
                break;
            case GoldPhaseRcConfirm:
                if (!_goldPetRecycleSent)
                {
                    TryConfirmMessageBoxPanel();
                }

                if (_goldPetRecycleSent)
                {
                    GoldPetEnter(GoldPhaseRcWait, "等回收");
                    return;
                }

                if (now - _goldPetSinceMs > GoldPetWaitMs)
                {
                    WriteLog(GoldPetLogTag() + " recycle confirm timeout, send direct");
                    GoldPetSendRecycleNow();
                    GoldPetEnter(GoldPhaseRcWait, "等回收");
                }

                break;
            case GoldPhaseRcWait:
                if (!GoldPetHasIndex(_goldPetMember, _goldPetIndex))
                {
                    _goldPetRecycled++;
                    GoldPetRecycleNext(now);
                    return;
                }

                if (now - _goldPetSinceMs > GoldPetWaitMs)
                {
                    StopGoldPet("回收没生效 " + _goldPetName, false);
                }

                break;
        }
    }

    private static void GoldPetRecycleNext(long now)
    {
        if (!_goldPetAll)
        {
            StopGoldPet("已回收" + _goldPetRecycled + "只", _goldPetRecycled > 0);
            return;
        }

        GoldPetSnap pet;
        if (!GoldPetFindOn(_goldPetCaptain, out pet))
        {
            StopGoldPet("已回收" + _goldPetRecycled + "只", true);
            return;
        }

        _goldPetMember = pet.Uid;
        _goldPetSlot = pet.Slot;
        _goldPetIndex = pet.Index;
        _goldPetRare = pet.Rare;
        _goldPetName = pet.Name;
        _goldPetBoxShown = false;
        _goldPetRecycleSent = false;
        _goldPetRestSentMs = 0;
        _goldPetDelayUntilMs = now + GoldPetStepMs;
        GoldPetEnter(GoldPhaseRcRest, "下一只");
    }

    private static void GoldPetEnter(int phase, string note)
    {
        _goldPetPhase = phase;
        _goldPetNote = note ?? "";
        _goldPetSinceMs = NowMs();
        _goldPetTries = 0;
    }

    private static void StopGoldPet(string reason, bool success)
    {
        if (!_goldPetActive && _goldPetPhase == 0)
        {
            return;
        }

        try
        {
            TryDismissBankUiAfterStore();
        }
        catch
        {
            // ignore
        }

        _goldPetActive = false;
        _goldPetPhase = 0;
        _goldPetNote = reason ?? "";
        var title = _goldPetKind == GoldKindRecycle && _goldPetAll
            ? "队长回收" + GoldPetKindName()
            : GoldPetKindName();
        SetControlResult(success, title + " " + _goldPetNote);
        Tip((success ? title + "成功：" : title + "失败：") + _goldPetNote);
        WriteLog(GoldPetLogTag() + " stop ok=" + success + " " + _goldPetNote);
        RefreshScriptRunStatus();
    }

    private static void GoldPetOpenBank(string uid)
    {
        TryDismissBankUiAfterStore();
        TryOpenRemoteAccountPetBank(uid);
        _lastPetStorageAccountTabMs = 0;
    }

    private static bool GoldPetShowRecycleBox()
    {
        try
        {
            var notify = GetManagerInstance("NotifyManager");
            if (notify == null)
            {
                return false;
            }

            MethodInfo show = null;
            foreach (var m in notify.GetType().GetMethods(
                         BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name != "ShowMessageBox")
                {
                    continue;
                }

                var ps = m.GetParameters();
                if (ps.Length >= 6 && ps[0].ParameterType == typeof(string) && ps[2].ParameterType == typeof(Action))
                {
                    show = m;
                    if (ps.Length == 8)
                    {
                        break;
                    }
                }
            }

            if (show == null)
            {
                return false;
            }

            var coin = _goldPetRare == 2 ? "金币" : "银币";
            var text = (_goldPetName ?? "宠物") + "宠物将会消失，兑换为宠物" + coin + "？";
            Action confirm = GoldPetSendRecycleNow;
            var psShow = show.GetParameters();
            var args = new object[psShow.Length];
            args[0] = text;
            args[1] = "宠物回收";
            args[2] = confirm;
            for (var i = 3; i < psShow.Length; i++)
            {
                var t = psShow[i].ParameterType;
                if (t == typeof(string))
                {
                    args[i] = "";
                }
                else if (t == typeof(float))
                {
                    args[i] = -1f;
                }
                else if (t == typeof(Action))
                {
                    args[i] = null;
                }
                else if (t.IsEnum)
                {
                    args[i] = Enum.ToObject(t, 0);
                }
                else
                {
                    args[i] = t.IsValueType ? Activator.CreateInstance(t) : null;
                }
            }

            show.Invoke(notify, args);
            WriteLog(GoldPetLogTag() + " recycle box " + text);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog(GoldPetLogTag() + " recycle box EX " + RootMessage(ex));
            return false;
        }
    }

    private static void GoldPetSendRecycleNow()
    {
        if (_goldPetRecycleSent)
        {
            return;
        }

        _goldPetRecycleSent = true;
        try
        {
            var petMgr = GetManagerInstance("PetManager");
            MethodInfo send = null;
            if (petMgr != null)
            {
                foreach (var m in petMgr.GetType().GetMethods(
                             BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (m.Name == "SendPetRecycle" && m.GetParameters().Length == 6)
                    {
                        send = m;
                        break;
                    }
                }
            }

            if (petMgr == null || send == null)
            {
                WriteLog(GoldPetLogTag() + " recycle send miss");
                return;
            }

            send.Invoke(petMgr, new object[] { "回收宠物", _goldPetMember, _goldPetIndex, 1, 0, 0 });
            WriteLog(GoldPetLogTag() + " recycle send index=" + _goldPetIndex + " uid尾" + TailUid(_goldPetMember));
        }
        catch (Exception ex)
        {
            WriteLog(GoldPetLogTag() + " recycle send EX " + RootMessage(ex));
        }
    }

    private static bool TryTradeSendPutPets(int petIndex)
    {
        var list = new List<int>();
        if (petIndex >= 0)
        {
            list.Add(petIndex);
        }

        return TryTradeSendPutPetList(list);
    }

    private static bool TryTradeSendPutPetList(List<int> indexes)
    {
        if (indexes == null || indexes.Count == 0)
        {
            return false;
        }

        try
        {
            var listType = FindType("Proto_TradeList") ?? FindTypeBySimpleName("Proto_TradeList");
            if (listType == null)
            {
                return false;
            }

            var indexProp = listType.GetProperty("Index", BindingFlags.Public | BindingFlags.Instance);
            if (indexProp == null)
            {
                return false;
            }

            var put = 0;
            for (var i = 0; i < indexes.Count; i++)
            {
                if (indexes[i] < 0)
                {
                    continue;
                }

                var one = Activator.CreateInstance(listType);
                SetMember(one, "Type", 2);
                var oneIndex = indexProp.GetValue(one, null);
                if (oneIndex == null)
                {
                    return false;
                }

                var oneAdd = oneIndex.GetType().GetMethod("Add", new[] { typeof(int) });
                if (oneAdd == null)
                {
                    return false;
                }

                oneAdd.Invoke(oneIndex, new object[] { indexes[i] });
                if (!TryTradeSendRaw("增加商品", null, TradeSelfUid(), one))
                {
                    return false;
                }

                WriteLog("player-trade put pet slot=" + indexes[i]);
                put++;
            }

            if (put == 0)
            {
                return false;
            }

            WriteLog("player-trade put pets n=" + put);
            return true;
        }
        catch (Exception ex)
        {
            WriteLog(GoldPetLogTag() + " put EX " + RootMessage(ex));
            return false;
        }
    }

    /// <summary>已经是休息就返回真。刚发了改休息则返回假，调用方下一拍再看。</summary>
    private static bool GoldPetEnsureRest(string uid, int petIndex, long now)
    {
        GoldPetSnap pet;
        if (!GoldPetFindIndex(uid, petIndex, out pet))
        {
            return true;
        }

        if (pet.Status == PetStatusRest)
        {
            return true;
        }

        if (now - _goldPetRestSentMs < GoldPetStepMs)
        {
            return false;
        }

        _goldPetRestSentMs = now;
        PetSplitSetStatus(uid, pet.Slot, PetStatusRest);
        return false;
    }

    private static int GoldPetOccupied(string uid)
    {
        return PetSplitOccupiedSlots(uid).Count;
    }

    private static int GoldPetFree(string uid)
    {
        var free = GoldPetSlots - GoldPetOccupied(uid);
        return free < 0 ? 0 : free;
    }

    private static int GoldPetCount(string uid)
    {
        var n = 0;
        var pets = GetPetListByUid(uid);
        if (pets == null)
        {
            return 0;
        }

        var cap = pets.Count < GoldPetSlots ? pets.Count : GoldPetSlots;
        for (var i = 0; i < cap; i++)
        {
            GoldPetSnap pet;
            if (GoldPetRead(uid, i, out pet))
            {
                n++;
            }
        }

        return n;
    }

    private static bool GoldPetHasIndex(string uid, int index)
    {
        GoldPetSnap pet;
        return GoldPetFindIndex(uid, index, out pet);
    }

    private static bool GoldPetFindMember(string captain, out GoldPetSnap pet)
    {
        pet = null;
        var uids = CollectTeamOrMultiUids();
        for (var i = 0; i < uids.Count; i++)
        {
            if (string.IsNullOrEmpty(uids[i]) || uids[i] == captain)
            {
                continue;
            }

            if (GoldPetFindOn(uids[i], out pet))
            {
                return true;
            }
        }

        return false;
    }

    private static bool GoldPetFindOn(string uid, out GoldPetSnap pet)
    {
        pet = null;
        var pets = GetPetListByUid(uid);
        if (pets == null)
        {
            return false;
        }

        var cap = pets.Count < GoldPetSlots ? pets.Count : GoldPetSlots;
        for (var i = 0; i < cap; i++)
        {
            if (GoldPetRead(uid, i, out pet))
            {
                return true;
            }
        }

        return false;
    }

    private static bool GoldPetFindIndex(string uid, int index, out GoldPetSnap pet)
    {
        pet = null;
        if (index < 0)
        {
            return false;
        }

        var pets = GetPetListByUid(uid);
        if (pets == null)
        {
            return false;
        }

        var cap = pets.Count < GoldPetSlots ? pets.Count : GoldPetSlots;
        for (var i = 0; i < cap; i++)
        {
            if (!GoldPetRead(uid, i, out pet))
            {
                continue;
            }

            if (pet.Index == index)
            {
                return true;
            }
        }

        pet = null;
        return false;
    }

    private static string GoldPetKindName()
    {
        return _goldPetSilver ? "银卡宠" : "金卡宠";
    }

    private static string GoldPetLogTag()
    {
        return _goldPetSilver ? "silver-pet" : "gold-pet";
    }

    /// <summary>银卡只要 ETRARE==1。金卡从 2 起，含捕捉金卡。</summary>
    private static bool GoldPetRareMatches(int rare)
    {
        if (rare < 0)
        {
            return false;
        }

        if (_goldPetSilver)
        {
            return rare == 1;
        }

        return rare >= GoldPetRareMin;
    }

    /// <summary>1 级、当前档、未锁、没穿灵装。出战或骑乘的调用方先改休息。</summary>
    private static bool GoldPetRead(string uid, int slot, out GoldPetSnap pet)
    {
        pet = null;
        var pets = GetPetListByUid(uid);
        if (pets == null || slot < 0 || slot >= pets.Count)
        {
            return false;
        }

        var row = pets[slot];
        if (row == null || Convert.ToInt32(GetMember(row, "useFlag") ?? 0) != 1)
        {
            return false;
        }

        var data = GetMember(row, "data");
        if (data == null)
        {
            return false;
        }

        var level = Convert.ToInt32(GetMember(data, "Level") ?? GetProp(data, "Level") ?? 0);
        var petId = Convert.ToInt32(GetMember(data, "Id") ?? GetProp(data, "Id") ?? 0);
        var rare = GoldPetConfigRare(petId);
        if (level != GoldPetLevel || !GoldPetRareMatches(rare))
        {
            return false;
        }

        var locked = Convert.ToInt32(GetMember(data, "LockStatus") ?? 0);
        var equip = Convert.ToInt32(GetMember(data, "Equip") ?? 0);
        if (locked == 1 || equip > 0)
        {
            return false;
        }

        pet = new GoldPetSnap();
        pet.Uid = uid;
        pet.Slot = slot;
        pet.Index = Convert.ToInt32(GetMember(data, "Index") ?? slot);
        pet.Rare = rare;
        pet.Status = Convert.ToInt32(GetMember(data, "DepartureBattleStatus") ?? -1);
        pet.Name = Convert.ToString(GetMember(data, "Name") ?? "") ?? "";
        return true;
    }

    /// <summary>金卡档在怪物表上，不在宠物身上。0 普，1 银，2 起是金卡。查不到返回 -1。</summary>
    private static int GoldPetConfigRare(int petId)
    {
        if (petId <= 0)
        {
            return -1;
        }

        try
        {
            var cfg = GetConfigManager();
            var getTb = cfg?.GetType().GetMethod(
                "GetTbCommEnemyBaseConfig",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var table = getTb?.Invoke(cfg, null);
            if (table == null)
            {
                return -1;
            }

            var get = table.GetType().GetMethod("GetOrDefault", new[] { typeof(int) });
            var row = get?.Invoke(table, new object[] { petId });
            if (row == null)
            {
                return -1;
            }

            return Convert.ToInt32(GetMember(row, "ETRARE") ?? GetProp(row, "ETRARE") ?? -1);
        }
        catch (Exception ex)
        {
            WriteLog(GoldPetLogTag() + " rare EX id=" + petId + " " + RootMessage(ex));
            return -1;
        }
    }

    private static void GoldPetLogList(string uid, string why)
    {
        var pets = GetPetListByUid(uid);
        if (pets == null)
        {
            WriteLog(GoldPetLogTag() + " list " + why + " uid尾" + TailUid(uid) + " pets=null");
            return;
        }

        WriteLog(GoldPetLogTag() + " list " + why + " uid尾" + TailUid(uid) + " n=" + pets.Count);
        var n = pets.Count < 8 ? pets.Count : 8;
        for (var i = 0; i < n; i++)
        {
            WriteLog(GoldPetLogTag() + " pet " + GoldPetDescribe(pets[i], i));
        }
    }

    private static string GoldPetDescribe(object row, int slot)
    {
        if (row == null)
        {
            return "slot=" + slot + " empty";
        }

        var use = Convert.ToInt32(GetMember(row, "useFlag") ?? 0);
        var data = GetMember(row, "data");
        if (data == null)
        {
            return "slot=" + slot + " use=" + use + " data=null";
        }

        var name = Convert.ToString(GetMember(data, "Name") ?? "") ?? "";
        var level = Convert.ToInt32(GetMember(data, "Level") ?? GetProp(data, "Level") ?? 0);
        var petId = Convert.ToInt32(GetMember(data, "Id") ?? GetProp(data, "Id") ?? 0);
        var rare = GoldPetConfigRare(petId);
        var locked = Convert.ToInt32(GetMember(data, "LockStatus") ?? 0);
        var equip = Convert.ToInt32(GetMember(data, "Equip") ?? 0);
        var status = Convert.ToInt32(GetMember(data, "DepartureBattleStatus") ?? -1);
        var index = Convert.ToInt32(GetMember(data, "Index") ?? slot);
        return "slot=" + slot
               + " use=" + use
               + " lv=" + level
               + " id=" + petId
               + " rare=" + rare
               + " lock=" + locked
               + " equip=" + equip
               + " st=" + status
               + " idx=" + index
               + " name=" + name;
    }
}
