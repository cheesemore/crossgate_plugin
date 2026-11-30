using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

/// <summary>
/// 日常 / 新手礼包码 DLL。部署为 hotfixdata/SeqChapterDailyClaim.dll.bytes
/// 侧栏分享 OnShareClick：切页（日常 | 新手礼包码）+ 再点开始（主线程 Timer）。
/// 月卡：2026-09 起改挂背包第 3 页（BackPackPanel.OpenMonthCard，活动 Id=19）；
///   日常流水线每人先开背包领月卡，领完关掉背包，再签到/在线。
///   有公会的号在进下一个角色前，用魔币捐献（公会签到）最多 3 次。
/// 礼包码协议：ActivityManager.SendActivity("CDKey兑换", uid, id=0, activityId=4, code)
///   （码含 "N_" 时改发 giftCode，与 Com_Cdkey 一致）。
/// 不占用 OnApplicationPause / 百科，可与九动/抓宠/烧卡/加速并存。
/// </summary>
public static class SeqChapterDailyClaim
{
    public const string AssetPath = "hotfixdata/SeqChapterDailyClaim.dll.bytes";

    private const float StepSec = 0.4f;
    private const int WaitTicksMax = 13; // 约 5.2s：服务器慢时操作要 5s+ 才返回，多等一会；读到即继续
    private const int MaxOpRetries = 2; // 每个等待操作超时后再重发 2 次，才跳过
    private const int MaxUsePerSlot = 20;
    /// <summary>整条流水线最长 tick，超时强制结束（约 6 分钟）。</summary>
    private const int MaxPipelineTicks = 900;
    /// <summary>同格堆积数不变时最多连用次数，防止用不掉死循环。</summary>
    private const int MaxStaleUsesPerSlot = 3;
    /// <summary>礼包码最多尝试角色数（与五开一致）。</summary>
    private const int MaxGiftUids = 5;
    /// <summary>切页后需在此毫秒内再点分享才开始，否则下次点击切换切页。</summary>
    private const int ShareArmMs = 2000;

    /// <summary>内置默认礼包码（无外部文件时使用）。</summary>
    private static readonly string[] DefaultNewbieGiftCodes =
    {
        "mlbb1121",
        "VIP666",
        "VIP777",
        "VIP888",
        "VIP999",
        "MLBB666",
        "MLBB777",
    };

    /// <summary>运行时列表：优先读 hotfixdata/seqchapter_gift_codes.txt（一行一个，# 注释）。</summary>
    private static string[] _giftCodes;

    private static bool _bootstrapped;
    private static string _statusPath;
    private static bool _pipelineRunning;
    private static object _timer;
    private static int _state;
    private static int _waitTicks;
    /// <summary>当前操作已重试次数（超时后重发请求）。</summary>
    private static int _opRetryCount;
    private static List<string> _uids;
    private static string _uidSource = "";
    private static int _uidIndex;
    /// <summary>0=日常领取 1=新手礼包码。</summary>
    private static int _sharePage;
    private static int _shareArmStartTick;
    private static bool _shareArmed;
    private static int _giftUidIndex;
    private static int _giftCodeIndex;
    private static int _giftSent;
    /// <summary>当前流水线是否礼包码页（决定 Trace 前缀）。</summary>
    private static bool _runningGift;
    /// <summary>当前流水线是否「仅用背包道具」（脚本独立按钮，不跑签到/月卡/在线）。</summary>
    private static bool _runningUseItems;
    private static int _signTitleId;
    private static int _monthTitleId;
    private static int _onlineTitleId;
    private static List<object> _onlineClaimable;
    private static int _onlineClaimIndex;
    private static int _useUidIndex;
    private static int _useSlot;
    private static int _useAttempt;
    private static int _signClaims;
    private static int _monthClaims;
    private static int _onlineClaims;
    private static int _itemUses;
    private static int _mailClaims;
    private static int _mailUidIndex;
    private static int _guildSigns;
    /// <summary>当前角色还要捐几次。-1 表示还没看过这个号。</summary>
    private static int _guildLeft = -1;
    private static int _guildWait;
    private static string _guildUid = "";
    private static string _expectInfoType;
    private static string _expectUid;

    private static readonly HashSet<int> UseItemIds = new HashSet<int>
    {
        661313, 661314, 880338, 880339, 920063,
        661100, 661140, 920019, 920047,
        661091, 661141, 661142, 661143, 661144, 661145, 661146, 661147, 661148, 661149, 661150,
        661366, 661367, 661368, 661552, 880188, 880253, 880254, 880255, 883140, 883141,
        661105, 661542, 880407, 883260,
        661106, 661543, 880408, 883261,
        920050, 1005736,
        661318, 661319, 661320, 661321, 661322, 661323,
        661330, 661331, 661332, 661333, 661334, 661335, 661538,
        // 工时小闹钟（含 3小时 / 6小时）— 使用后常弹 MessageBox 二次确认
        661355, 661536, 920043,
    };

    /// <summary>
    /// 按名字白名单（Name/Secretname 包含即用）。与 UseItemIds 并列；
    /// 「恢复之石」一类不依赖固定道具 Id。
    /// </summary>
    private static readonly string[] UseItemNameKeywords =
    {
        "恢复之石",
    };

    /// <summary>使用后需点 MessageBox 确定才会真正消耗的道具。</summary>
    private static readonly HashSet<int> ConfirmUseItemIds = new HashSet<int>
    {
        661355, 661536, 920043,
    };

    private static bool _awaitingUseConfirm;
    private static int _confirmWaitTicks;
    private static int _pipelineTicks;
    private static int _skipConfirmTicks;
    private static int _staleUseCount;
    private static int _stalePile;
    private static int _staleItemId;
    private static int _staleSlot;

    /// <summary>调试 Tip：状态变化必提示；同态每 5 tick（约 2 秒）心跳一次。</summary>
    private static int _tracePrevState = -1;
    private static int _traceSameTicks;
    private const int TraceHeartbeatEvery = 5;


    /// <summary>官方 BackPackPanel.OpenMonthCard 写死的月卡活动 TitleId / ActivityId。</summary>
    private const int MonthCardActivityId = 19;

    // states
    private const int StSendList = 1;
    private const int StWaitList = 2;
    private const int StSendSignInfo = 13;
    private const int StWaitSignInfo = 14;
    private const int StClaimSign = 15;
    /// <summary>开背包并切月卡页（原发月卡活动信息）。</summary>
    private const int StSendMonthInfo = 3;
    private const int StWaitMonthInfo = 4;
    private const int StClaimMonth = 5;
    /// <summary>领完月卡后关背包，再进活动列表。</summary>
    private const int StCloseMonthBag = 16;
    private const int StSendOnlineInfo = 6;
    private const int StWaitOnlineInfo = 7;
    private const int StClaimOnline = 8;
    private const int StNextUid = 9;
    private const int StUsePrep = 10;
    private const int StUseTick = 11;
    private const int StDone = 12;
    private const int StGiftSend = 20;
    private const int StGiftDone = 21;
    /// <summary>用道具之前：每个角色发一次「领取邮件」。</summary>
    private const int StMailPrep = 22;
    private const int StMailTick = 23;
    /// <summary>有公会则魔币捐献，每个号最多 3 次。</summary>
    private const int StGuildSign = 24;
    private const int GuildSignTimes = 3;

    /// <summary>最近一次日常流水线给中控看的结果。进行中时文本为「进行中」。</summary>
    public static string ControlResultText = "";
    public static bool ControlResultOk;
    public static long ControlResultUnix;

    public static void Bootstrap()
    {
        if (_bootstrapped)
        {
            return;
        }

        _bootstrapped = true;
        try
        {
            EnsureStatusPath();
            WriteStatus("mounted", "daily_share_timer_gift");
            LoadShareOpts();
        }
        catch (Exception ex)
        {
            try
            {
                WriteStatus("boot_error", ex.GetType().Name + ": " + ex.Message);
            }
            catch
            {
                // ignore
            }
        }
    }

    /// <summary>opts：hotfixdata/seqchapter_share_opts.txt 内 daily=0/1 gift=0/1；缺省都开。</summary>
    private static bool _optDaily = true;
    private static bool _optGift = true;

    private static string[] ActiveGiftCodes
    {
        get
        {
            if (_giftCodes != null && _giftCodes.Length > 0)
            {
                return _giftCodes;
            }

            return DefaultNewbieGiftCodes;
        }
    }

    private static void LoadShareOpts()
    {
        _optDaily = true;
        _optGift = true;
        try
        {
            foreach (var path in HotfixdataFileCandidates("seqchapter_share_opts.txt"))
            {
                if (!File.Exists(path))
                {
                    continue;
                }

                var text = File.ReadAllText(path);
                if (text.IndexOf("daily=0", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _optDaily = false;
                }

                if (text.IndexOf("gift=0", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _optGift = false;
                }

                WriteStatus("share_opts", path + " daily=" + (_optDaily ? 1 : 0) + " gift=" + (_optGift ? 1 : 0));
                break;
            }
        }
        catch
        {
            // ignore
        }

        if (!_optDaily && !_optGift)
        {
            _optDaily = true;
        }

        if (!_optDaily)
        {
            _sharePage = 1;
        }
        else if (!_optGift)
        {
            _sharePage = 0;
        }

        LoadGiftCodes();
    }

    /// <summary>从 seqchapter_gift_codes.txt 读可编辑礼包码；无文件/空则用内置默认。</summary>
    private static void LoadGiftCodes()
    {
        _giftCodes = null;
        try
        {
            foreach (var path in HotfixdataFileCandidates("seqchapter_gift_codes.txt"))
            {
                if (!File.Exists(path))
                {
                    continue;
                }

                var lines = File.ReadAllLines(path);
                var list = new List<string>();
                for (var i = 0; i < lines.Length; i++)
                {
                    var s = (lines[i] ?? "").Trim();
                    if (s.Length == 0 || s[0] == '#')
                    {
                        continue;
                    }

                    list.Add(s);
                }

                if (list.Count > 0)
                {
                    _giftCodes = list.ToArray();
                    WriteStatus("gift_codes", path + " n=" + list.Count);
                    return;
                }
            }
        }
        catch
        {
            // ignore
        }

        WriteStatus("gift_codes", "default n=" + DefaultNewbieGiftCodes.Length);
    }

    private static List<string> HotfixdataFileCandidates(string fileName)
    {
        var list = new List<string>();
        try
        {
            var dataPath = Convert.ToString(
                FindType("UnityEngine.Application")
                    ?.GetProperty("dataPath", BindingFlags.Public | BindingFlags.Static)
                    ?.GetValue(null, null) ?? "") ?? "";
            if (!string.IsNullOrEmpty(dataPath))
            {
                var gameRoot = Path.GetFullPath(Path.Combine(dataPath, ".."));
                list.Add(Path.Combine(gameRoot, "cg37_Data", "assets", "hotfixdata", fileName));
                list.Add(Path.Combine(gameRoot, "hotfixdata", fileName));
            }
        }
        catch
        {
            // ignore
        }

        list.Add(Path.Combine("cg37_Data", "assets", "hotfixdata", fileName));
        return list;
    }

    /// <summary>测试 UI / 脚本：开/停日常流水线（不经分享切页）。</summary>
    public static bool ToggleDailyFromUi()
    {
        Bootstrap();
        if (_pipelineRunning || IsAnyCopyPipelineRunning())
        {
            AbortDailyAllCopies();
            Tip("日常：已停止");
            return false;
        }

        return StartDailyPipeline();
    }

    /// <summary>测试 UI / 脚本：开/停新手礼包码流水线（读 seqchapter_gift_codes.txt）。</summary>
    public static bool ToggleGiftFromUi()
    {
        Bootstrap();
        if (_pipelineRunning || IsAnyCopyPipelineRunning())
        {
            AbortDailyAllCopies();
            Tip("礼包码：已停止");
            return false;
        }

        return StartGiftPipeline();
    }

    /// <summary>测试 UI / 脚本：开/停「用背包道具」流水线（原做日常末尾扫包，现独立）。</summary>
    public static bool ToggleUseItemsFromUi()
    {
        Bootstrap();
        if (_pipelineRunning || IsAnyCopyPipelineRunning())
        {
            AbortDailyAllCopies();
            Tip("用道具：已停止");
            return false;
        }

        return StartUseItemsPipeline();
    }

    /// <summary>中控「做日常」。已在跑则失败，不把进行中的流水线停掉。</summary>
    public static string StartDailyFromControl()
    {
        Bootstrap();
        if (_pipelineRunning || IsAnyCopyPipelineRunning())
        {
            return "日常已在运行";
        }

        SetControlResult(false, "进行中");
        if (!StartDailyPipeline())
        {
            SetControlResult(false, "未找到角色");
            return "未找到角色";
        }

        return "已启动";
    }

    /// <summary>
    /// 分享：切页（日常 / 新手礼包码）→ 限时内再点开始；进行中再点则停止。
    /// 返回值仅兼容加载器；提示一律走 Tip()。
    /// </summary>
    public static bool OnShareClick()
    {
        Bootstrap();
        if (_pipelineRunning || IsAnyCopyPipelineRunning())
        {
            AbortDailyAllCopies();
            Tip("分享：已停止");
            return false;
        }

        var now = Environment.TickCount;
        if (_shareArmed)
        {
            var elapsed = now - _shareArmStartTick;
            if (elapsed >= 0 && elapsed < ShareArmMs)
            {
                var started = StartSharePage(_sharePage);
                _shareArmed = false;
                return started;
            }

            // 超时后再点：切页并重新武装
            ToggleSharePage();
        }
        else if (!_optDaily || !_optGift)
        {
            _sharePage = _optGift && !_optDaily ? 1 : 0;
        }

        _shareArmed = true;
        _shareArmStartTick = now;
        Tip(_sharePage == 0
            ? "切页·日常领取 — 2秒内再点分享开始"
            : "切页·新手礼包码 — 2秒内再点分享开始（最多5角色）");
        return false;
    }

    private static void ToggleSharePage()
    {
        if (_optDaily && _optGift)
        {
            _sharePage = _sharePage == 0 ? 1 : 0;
        }
        else if (_optGift && !_optDaily)
        {
            _sharePage = 1;
        }
        else
        {
            _sharePage = 0;
        }
    }

    private static bool StartSharePage(int page)
    {
        if (page == 1 && _optGift)
        {
            return StartGiftPipeline();
        }

        if (_optDaily)
        {
            return StartDailyPipeline();
        }

        if (_optGift)
        {
            return StartGiftPipeline();
        }

        Tip("分享：日常/礼包码均未启用");
        return false;
    }

    private static bool StartDailyPipeline()
    {
        _uids = CollectUids();
        if (_uids == null || _uids.Count == 0)
        {
            Tip("日常：未找到角色");
            return false;
        }

        _runningGift = false;
        _runningUseItems = false;
        _pipelineRunning = true;
        SyncPipelineRunningAllCopies(true);
        _signClaims = 0;
        _monthClaims = 0;
        _onlineClaims = 0;
        _itemUses = 0;
        _mailClaims = 0;
        _mailUidIndex = 0;
        _guildSigns = 0;
        _guildLeft = -1;
        _guildWait = 0;
        _guildUid = "";
        _uidIndex = 0;
        _state = StSendMonthInfo;
        _waitTicks = 0;
        _onlineClaimable = null;
        _onlineClaimIndex = 0;
        _awaitingUseConfirm = false;
        _confirmWaitTicks = 0;
        _pipelineTicks = 0;
        _skipConfirmTicks = 0;
        _staleUseCount = 0;
        _stalePile = -1;
        _staleItemId = 0;
        _staleSlot = -1;
        _tracePrevState = -1;
        _traceSameTicks = 0;
        Tip(string.Format("日常：开始 角色{0}个（{1}）", _uids.Count, _uidSource));
        StartDailyTimer();
        return true;
    }

    private static bool StartGiftPipeline()
    {
        LoadGiftCodes();
        if (ActiveGiftCodes.Length == 0)
        {
            Tip("礼包码：列表为空（请在补丁 GUI 填写或检查 seqchapter_gift_codes.txt）");
            return false;
        }

        _uids = CollectUids();
        if (_uids == null || _uids.Count == 0)
        {
            Tip("礼包码：未找到角色");
            return false;
        }

        if (_uids.Count > MaxGiftUids)
        {
            _uids = _uids.GetRange(0, MaxGiftUids);
        }

        _runningGift = true;
        _runningUseItems = false;
        _pipelineRunning = true;
        SyncPipelineRunningAllCopies(true);
        _giftUidIndex = 0;
        _giftCodeIndex = 0;
        _giftSent = 0;
        _uidIndex = 0;
        _state = StGiftSend;
        _waitTicks = 0;
        _pipelineTicks = 0;
        _tracePrevState = -1;
        _traceSameTicks = 0;
        Tip(string.Format(
            "新手礼包码：开始 角色{0}个×{1}码（{2}）",
            _uids.Count,
            ActiveGiftCodes.Length,
            _uidSource));
        StartDailyTimer();
        return true;
    }

    /// <summary>仅扫背包用道具（原日常末尾步骤）；多角色与日常同一套 uid 收集。</summary>
    private static bool StartUseItemsPipeline()
    {
        return BeginUseItems(CollectUids(), true);
    }

    /// <summary>集字失败或领完后调用。只扫给出的角色。已有流水线在跑则返回 false。</summary>
    public static bool StartUseItemsForUids(IList uids)
    {
        Bootstrap();
        if (_pipelineRunning || IsAnyCopyPipelineRunning())
        {
            return false;
        }

        var list = new List<string>();
        if (uids != null)
        {
            foreach (var item in uids)
            {
                var uid = Convert.ToString(item);
                if (!string.IsNullOrEmpty(uid))
                {
                    list.Add(uid);
                }
            }
        }

        return BeginUseItems(list, false);
    }

    /// <summary>用道具流水线是否还在跑。</summary>
    public static bool IsUseItemsPipelineRunning()
    {
        return _pipelineRunning && _runningUseItems;
    }

    /// <summary>最近一次用道具实际使用次数。流水线结束后仍可读。</summary>
    public static int GetLastUseItemCount()
    {
        return _itemUses;
    }

    private static bool BeginUseItems(List<string> uids, bool tipIfEmpty)
    {
        if (_pipelineRunning || IsAnyCopyPipelineRunning())
        {
            return false;
        }

        if (uids == null || uids.Count == 0)
        {
            if (tipIfEmpty)
            {
                Tip("用道具：未找到角色");
            }

            return false;
        }

        _uids = uids;
        _runningGift = false;
        _runningUseItems = true;
        _pipelineRunning = true;
        SyncPipelineRunningAllCopies(true);
        _signClaims = 0;
        _monthClaims = 0;
        _onlineClaims = 0;
        _itemUses = 0;
        _uidIndex = 0;
        _useUidIndex = 0;
        _useSlot = 8;
        _useAttempt = 0;
        _awaitingUseConfirm = false;
        _confirmWaitTicks = 0;
        _pipelineTicks = 0;
        _skipConfirmTicks = 0;
        _staleUseCount = 0;
        _stalePile = -1;
        _staleItemId = 0;
        _staleSlot = -1;
        _tracePrevState = -1;
        _traceSameTicks = 0;
        _state = StUsePrep;
        Tip(string.Format("用道具：开始 角色{0}个（{1}）", _uids.Count, tipIfEmpty ? _uidSource : "集字"));
        StartDailyTimer();
        return _pipelineRunning && _runningUseItems;
    }

    private static string StateName(int state)
    {
        switch (state)
        {
            case StSendList: return "发列表";
            case StWaitList: return "等列表";
            case StSendSignInfo: return "发签到信息";
            case StWaitSignInfo: return "等签到信息";
            case StClaimSign: return "领签到";
            case StSendMonthInfo: return "开背包月卡";
            case StWaitMonthInfo: return "等月卡信息";
            case StClaimMonth: return "领月卡";
            case StCloseMonthBag: return "关背包";
            case StSendOnlineInfo: return "发在线信息";
            case StWaitOnlineInfo: return "等在线信息";
            case StClaimOnline: return "领在线";
            case StNextUid: return "下一角色";
            case StUsePrep: return "用道具准备";
            case StUseTick: return "用道具";
            case StMailPrep: return "领邮件准备";
            case StMailTick: return "领邮件";
            case StGuildSign: return "公会签到";
            case StDone: return "完成";
            case StGiftSend: return "发礼包码";
            case StGiftDone: return "礼包码完成";
            default: return "s" + state;
        }
    }

    /// <summary>短 Tip：日常/礼包[态] t序号 角i/n · 详情</summary>
    private static void TraceTip(string detail)
    {
        var uidN = _uids != null ? _uids.Count : 0;
        var head = _runningGift ? "礼包" : (_runningUseItems ? "用道具" : "日常");
        var ang = _runningGift ? _giftUidIndex : (_runningUseItems ? _useUidIndex : _uidIndex);
        var msg = string.Format(
            "{0}[{1}] t{2} 角{3}/{4} · {5}",
            head,
            StateName(_state),
            _pipelineTicks,
            ang,
            uidN,
            detail ?? "");
        Tip(msg);
        try
        {
            WriteStatus("daily_trace", msg);
        }
        catch
        {
            // ignore
        }
    }

    private static void TraceStatePulse()
    {
        if (_state != _tracePrevState)
        {
            _tracePrevState = _state;
            _traceSameTicks = 0;
            TraceTip("进入");
            return;
        }

        _traceSameTicks++;
        if (_traceSameTicks % TraceHeartbeatEvery != 0)
        {
            return;
        }

        if (_state == StUseTick)
        {
            TraceTip(string.Format(
                "心跳 用角{0} 格{1} 次{2} 等确认{3}/{4} stale{5}",
                _useUidIndex,
                _useSlot,
                _useAttempt,
                _awaitingUseConfirm ? 1 : 0,
                _confirmWaitTicks,
                _staleUseCount));
            return;
        }

        TraceTip(string.Format("心跳 等待{0}/{1}", _waitTicks, WaitTicksMax));
    }

    /// <summary>
    /// 等待超时处理：未到重试上限则返回 false（调用方回发送状态重发请求）；
    /// 已重试 MaxOpRetries 次则跳到 skipState 并返回 true。读到即继续的机制不变。
    /// </summary>
    private static bool RetryOrSkip(string opName, int skipState)
    {
        if (_opRetryCount < MaxOpRetries)
        {
            _opRetryCount++;
            TraceTip(opName + "超时→重试" + _opRetryCount + "/" + MaxOpRetries);
            return false;
        }

        _opRetryCount = 0;
        TraceTip(opName + "超时→跳过");
        _state = skipState;
        return true;
    }


    private static void StartDailyTimer()
    {
        StopDailyTimer();
        try
        {
            var timerType = FindType("Timer");
            MethodInfo create = null;
            foreach (var m in timerType.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (m.Name != "Create")
                {
                    continue;
                }

                var ps = m.GetParameters();
                if (ps.Length >= 3
                    && ps[0].ParameterType.Name == "Action"
                    && ps[1].ParameterType == typeof(float)
                    && ps[2].ParameterType == typeof(int))
                {
                    create = m;
                    break;
                }
            }

            if (create == null)
            {
                FinishDaily("日常：无 Timer，已中止");
                return;
            }

            var tick = (Action)DailyTick;
            var psAll = create.GetParameters();
            object[] args;
            if (psAll.Length >= 4)
            {
                args = new object[] { tick, StepSec, -1, true };
                if (psAll.Length > 4)
                {
                    var more = new object[psAll.Length];
                    Array.Copy(args, more, 4);
                    for (var i = 4; i < psAll.Length; i++)
                    {
                        more[i] = psAll[i].HasDefaultValue ? psAll[i].DefaultValue : null;
                    }

                    args = more;
                }
            }
            else
            {
                args = new object[] { tick, StepSec, -1 };
            }

            _timer = create.Invoke(null, args);
            var start = _timer?.GetType().GetMethod(
                "Start",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            start?.Invoke(_timer, null);
        }
        catch (Exception ex)
        {
            FinishDaily("日常：Timer 失败 " + ex.GetType().Name);
        }
    }

    private static void StopDailyTimer()
    {
        if (_timer == null)
        {
            return;
        }

        try
        {
            var stop = _timer.GetType().GetMethod(
                "Stop",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            stop?.Invoke(_timer, null);
        }
        catch
        {
            // ignore
        }

        _timer = null;
    }

    private static void DailyTick()
    {
        if (!_pipelineRunning)
        {
            StopDailyTimer();
            return;
        }

        try
        {
            StepDaily();
        }
        catch (Exception ex)
        {
            var detail = ex.GetType().Name + ": " + (ex.Message ?? "");
            WriteStatus("daily_tick_err", detail);
            FinishDaily("日常异常：" + detail);
        }
    }

    private static void StepDaily()
    {
        _pipelineTicks++;
        if (_pipelineTicks > MaxPipelineTicks)
        {
            TraceTip("整条流水线超时，强制结束");
            FinishDaily(string.Format(
                "日常超时结束：签到{0} · 月卡{1} · 在线{2}档 · 公会{3} · 邮件{4} · 用道具{5}次",
                _signClaims,
                _monthClaims,
                _onlineClaims,
                _guildSigns,
                _mailClaims,
                _itemUses));
            return;
        }

        TraceStatePulse();

        switch (_state)
        {
            case StSendList:
            {
                if (_uidIndex >= _uids.Count)
                {
                    TraceTip("列表角色已走完→领邮件");
                    _state = StMailPrep;
                    return;
                }

                var uid = _uids[_uidIndex];
                ClearActiveListInfo();
                SendActivity("活动列表", uid, 0, 0);
                TraceTip("已发活动列表");
                _waitTicks = 0;
                _state = StWaitList;
                return;
            }
            case StWaitList:
            {
                _waitTicks++;
                var list = GetActiveListInfo();
                if (list != null && TitlesOf(list).Count > 0)
                {
                    var titles = TitlesOf(list);
                    _signTitleId = FindTitleId(titles, "周期14日签到", "每日签到", "签到");
                    _monthTitleId = FindTitleId(titles, "特权月卡", "超值月卡");
                    _onlineTitleId = FindTitleId(titles, "累计在线奖励", "在线礼包", "在线奖励");
                    TraceTip(string.Format(
                        "列表OK 签到{0} 月卡{1} 在线{2}",
                        _signTitleId,
                        _monthTitleId,
                        _onlineTitleId));
                    _opRetryCount = 0;
                    _state = StSendSignInfo;
                    return;
                }

                if (_waitTicks >= WaitTicksMax)
                {
                    if (RetryOrSkip("等列表", StGuildSign))
                    {
                        return;
                    }

                    _state = StSendList; // 重发活动列表
                }

                return;
            }
            case StSendSignInfo:
            {
                if (_signTitleId < 0)
                {
                    TraceTip("无签到活动→在线");
                    _state = StSendOnlineInfo;
                    return;
                }

                var uid = _uids[_uidIndex];
                _expectUid = uid;
                _expectInfoType = "周期14日签到";
                SendActivity("活动信息", uid, _signTitleId, 0);
                TraceTip("已发签到信息 id=" + _signTitleId);
                _waitTicks = 0;
                _state = StWaitSignInfo;
                return;
            }
            case StWaitSignInfo:
            {
                _waitTicks++;
                var info = FindActivityInfo("周期14日签到", _uids[_uidIndex]);
                if (info != null)
                {
                    _pendingInfo = info;
                    _opRetryCount = 0;
                    TraceTip("签到信息到→领取");
                    _state = StClaimSign;
                    return;
                }

                if (_waitTicks >= WaitTicksMax)
                {
                    if (RetryOrSkip("等签到信息", StSendOnlineInfo))
                    {
                        return;
                    }

                    _state = StSendSignInfo; // 重发签到信息
                }

                return;
            }
            case StClaimSign:
            {
                var info = _pendingInfo;
                _pendingInfo = null;
                if (info != null && TryClaimSignIn(info, _uids[_uidIndex]))
                {
                    _signClaims++;
                    TraceTip("签到已领 +" + _signClaims);
                }
                else
                {
                    TraceTip("签到跳过(已领/不可领)");
                }

                _state = StSendOnlineInfo;
                return;
            }
            case StSendMonthInfo:
            {
                if (_uids == null || _uidIndex >= _uids.Count)
                {
                    TraceTip("月卡角色已走完→领邮件");
                    _state = StMailPrep;
                    return;
                }

                var uid = _uids[_uidIndex];
                _expectUid = uid;
                _expectInfoType = "特权月卡";
                _pendingInfo = null;
                if (!TryOpenBackPackMonthTab(uid))
                {
                    TraceTip("开背包失败→协议领月卡");
                    SendActivity("活动信息", uid, MonthCardActivityId, 0);
                    SendMonthCardStatus("更新权益状态", uid);
                }

                TraceTip("已开背包月卡页 uid尾" + TailUid(uid));
                _waitTicks = 0;
                _opRetryCount = 0;
                _state = StWaitMonthInfo;
                return;
            }
            case StWaitMonthInfo:
            {
                _waitTicks++;
                var wantUid = _uids[_uidIndex];
                var info = FindMonthCardActivityInfo(wantUid);
                if (info != null)
                {
                    _pendingInfo = info;
                    _opRetryCount = 0;
                    TraceTip("月卡信息到→领取");
                    _state = StClaimMonth;
                    return;
                }

                // 诊断：背包里有月卡对象但 uid/Type 对不上（常见于 Open 后仍是 SelectPlayerUid）
                if (_waitTicks == 3 || _waitTicks == WaitTicksMax)
                {
                    try
                    {
                        var bag = FindExistingUiPanel("BackPackPanel");
                        var bagUid = Convert.ToString(GetMember(bag, "m_Uid") ?? "") ?? "";
                        var raw = GetMember(bag, "m_MonthCardActivityInfo");
                        var rawUid = Convert.ToString(GetMember(raw, "KUid") ?? "") ?? "";
                        var rawType = Convert.ToString(GetMember(raw, "Type") ?? "") ?? "";
                        var rawAid = Convert.ToInt32(GetMember(raw, "ActivityId") ?? 0);
                        TraceTip(string.Format(
                            "等月卡诊断 want尾{0} bag尾{1} raw尾{2} type={3} aid={4} tick={5}",
                            TailUid(wantUid),
                            TailUid(bagUid),
                            TailUid(rawUid),
                            string.IsNullOrEmpty(rawType) ? "(空)" : rawType,
                            rawAid,
                            _waitTicks));
                    }
                    catch
                    {
                        // ignore
                    }
                }

                if (_waitTicks >= WaitTicksMax)
                {
                    if (_opRetryCount < MaxOpRetries)
                    {
                        _opRetryCount++;
                        TraceTip("等月卡超时→重开 " + _opRetryCount + "/" + MaxOpRetries);
                        _state = StSendMonthInfo;
                        return;
                    }

                    TraceTip("等月卡信息超时→关背包");
                    _state = StCloseMonthBag;
                }

                return;
            }
            case StClaimMonth:
            {
                var info = _pendingInfo;
                _pendingInfo = null;
                if (info != null)
                {
                    var tqkTime = Convert.ToInt32(GetMember(info, "TqkTime") ?? 0);
                    var tqkbDay = Convert.ToBoolean(GetMember(info, "TqkbDay") ?? true);
                    var activityId = Convert.ToInt32(GetMember(info, "ActivityId") ?? 0);
                    if (activityId <= 0)
                    {
                        activityId = MonthCardActivityId;
                    }

                    var now = GetServerTime();
                    if (tqkTime > now && !tqkbDay && activityId > 0)
                    {
                        SendActivity("领取每日奖励", _uids[_uidIndex], 0, activityId);
                        _monthClaims++;
                        TraceTip("月卡每日已领 +" + _monthClaims);
                    }
                    else
                    {
                        TraceTip(string.Format(
                            "月卡跳过 tqk={0} day={1} aid={2}",
                            tqkTime,
                            tqkbDay ? 1 : 0,
                            activityId));
                    }
                }
                else
                {
                    TraceTip("月卡无数据");
                }

                _state = StCloseMonthBag;
                return;
            }
            case StCloseMonthBag:
            {
                TryCloseBackPackPanel();
                TraceTip("已关背包→活动列表");
                _state = StSendList;
                return;
            }
            case StSendOnlineInfo:
            {
                if (_onlineTitleId < 0)
                {
                    TraceTip("无在线活动→公会签到");
                    _state = StGuildSign;
                    return;
                }

                var uid = _uids[_uidIndex];
                _expectUid = uid;
                _expectInfoType = "累计在线奖励";
                SendActivity("活动信息", uid, _onlineTitleId, 0);
                TraceTip("已发在线信息 id=" + _onlineTitleId);
                _waitTicks = 0;
                _state = StWaitOnlineInfo;
                return;
            }
            case StWaitOnlineInfo:
            {
                _waitTicks++;
                var info = FindActivityInfo("累计在线奖励", _uids[_uidIndex]);
                if (info != null)
                {
                    _pendingInfo = info;
                    _onlineClaimable = CollectClaimableTiers(info);
                    _onlineClaimIndex = 0;
                    TraceTip("在线信息到 可领档=" + (_onlineClaimable != null ? _onlineClaimable.Count : 0));
                    _state = StClaimOnline;
                    return;
                }

                if (_waitTicks >= WaitTicksMax)
                {
                    TraceTip("等在线信息超时→公会签到");
                    _state = StGuildSign;
                }

                return;
            }
            case StClaimOnline:
            {
                if (_onlineClaimable == null || _onlineClaimIndex >= _onlineClaimable.Count)
                {
                    _pendingInfo = null;
                    TraceTip("在线档领完→公会签到");
                    _state = StGuildSign;
                    return;
                }

                var activityId = Convert.ToInt32(GetMember(_pendingInfo, "ActivityId") ?? 0);
                var tier = _onlineClaimable[_onlineClaimIndex++];
                var tierId = Convert.ToInt32(GetMember(tier, "Id") ?? 0);
                if (activityId > 0 && tierId > 0)
                {
                    SendActivity("累计在线奖励领取", _uids[_uidIndex], tierId, activityId);
                    _onlineClaims++;
                    TraceTip(string.Format("领在线档 tier={0} 累计{1}", tierId, _onlineClaims));
                }
                else
                {
                    TraceTip(string.Format("在线档无效 aid={0} tier={1}", activityId, tierId));
                }

                return;
            }
            case StGuildSign:
            {
                if (_guildWait > 0)
                {
                    _guildWait--;
                    return;
                }

                if (_uids == null || _uidIndex >= _uids.Count)
                {
                    _state = StNextUid;
                    return;
                }

                var uid = _uids[_uidIndex];
                if (!string.Equals(_guildUid, uid, StringComparison.Ordinal))
                {
                    _guildUid = uid;
                    _guildLeft = -1;
                }

                if (_guildLeft < 0)
                {
                    if (!HasGuild(uid))
                    {
                        TraceTip("无公会→下一角色");
                        _state = StNextUid;
                        return;
                    }

                    var target = GuildSignTimes;
                    var cap = ReadGuildDonateCap();
                    if (cap > 0 && cap < target)
                    {
                        target = cap;
                    }

                    var already = ReadGuildCoinDonateTimes(uid);
                    _guildLeft = already < 0 ? target : Math.Max(0, target - already);
                    TraceTip(_guildLeft > 0
                        ? "公会签到还要 " + _guildLeft + " 次"
                        : "公会签到已满");
                    if (_guildLeft <= 0)
                    {
                        _state = StNextUid;
                        return;
                    }
                }

                if (!SendGuildCoinDonate(uid))
                {
                    TraceTip("公会签到发送失败→下一角色");
                    _state = StNextUid;
                    return;
                }

                _guildLeft--;
                _guildSigns++;
                TraceTip("公会魔币签到 +" + _guildSigns);
                if (_guildLeft <= 0)
                {
                    _state = StNextUid;
                    return;
                }

                _guildWait = 2;
                return;
            }
            case StNextUid:
            {
                _uidIndex++;
                if (_uids == null || _uidIndex >= _uids.Count)
                {
                    TraceTip("全部角色领完→领邮件");
                    _state = StMailPrep;
                    return;
                }

                TraceTip("切换下一角色");
                _state = StSendMonthInfo;
                return;
            }
            case StMailPrep:
            {
                _mailUidIndex = 0;
                _waitTicks = 0;
                TraceTip("开始领取邮件");
                _state = StMailTick;
                return;
            }
            case StMailTick:
            {
                if (_waitTicks > 0)
                {
                    _waitTicks--;
                    return;
                }

                if (_uids == null || _mailUidIndex >= _uids.Count)
                {
                    TraceTip("邮件领完→用道具 已发" + _mailClaims);
                    _state = StUsePrep;
                    return;
                }

                SendClaimAllMail(_uids[_mailUidIndex]);
                _mailClaims++;
                _mailUidIndex++;
                _waitTicks = 2;
                return;
            }
            case StUsePrep:
            {
                _useUidIndex = 0;
                _useSlot = 8;
                _useAttempt = 0;
                _awaitingUseConfirm = false;
                _confirmWaitTicks = 0;
                _skipConfirmTicks = 0;
                _staleUseCount = 0;
                _stalePile = -1;
                _staleItemId = 0;
                _staleSlot = -1;
                TraceTip("开始扫背包用道具");
                _state = StUseTick;
                return;
            }
            case StUseTick:
            {
                if (_uids == null || _useUidIndex >= _uids.Count)
                {
                    TraceTip("用道具角色扫完→结束");
                    _state = StDone;
                    return;
                }

                // 工时小闹钟等：仅在「刚用完等确认」时点 MessageBox；
                // 禁止每 tick 无条件点弹窗（残留面板会导致死循环点确定）。
                if (_awaitingUseConfirm)
                {
                    if (TryConfirmMessageBox())
                    {
                        TraceTip("MessageBox已点确定");
                        _awaitingUseConfirm = false;
                        _confirmWaitTicks = 0;
                        _skipConfirmTicks = 2;
                        return;
                    }

                    _confirmWaitTicks++;
                    if (_confirmWaitTicks >= WaitTicksMax)
                    {
                        TraceTip("等确认超时→跳下一格");
                        _awaitingUseConfirm = false;
                        _confirmWaitTicks = 0;
                        _useSlot++;
                        _useAttempt = 0;
                        _staleUseCount = 0;
                    }

                    return;
                }

                if (_skipConfirmTicks > 0)
                {
                    _skipConfirmTicks--;
                }

                if (TryUseOne())
                {
                    _itemUses++;
                }

                return;
            }
            case StDone:
            {
                if (_runningUseItems)
                {
                    FinishDaily(string.Format("用道具完成：角色{0} · 使用{1}次",
                        _uids != null ? _uids.Count : 0,
                        _itemUses));
                }
                else
                {
                    FinishDaily(string.Format(
                        "日常完成：签到{0} · 月卡{1} · 在线{2}档 · 公会{3} · 邮件{4} · 用道具{5}次",
                        _signClaims,
                        _monthClaims,
                        _onlineClaims,
                        _guildSigns,
                        _mailClaims,
                        _itemUses));
                }

                return;
            }
            case StGiftSend:
            {
                if (_uids == null || _giftUidIndex >= _uids.Count)
                {
                    _state = StGiftDone;
                    return;
                }

                var codes = ActiveGiftCodes;
                if (_giftCodeIndex >= codes.Length)
                {
                    _giftCodeIndex = 0;
                    _giftUidIndex++;
                    if (_giftUidIndex >= _uids.Count)
                    {
                        _state = StGiftDone;
                        return;
                    }
                }

                var uid = _uids[_giftUidIndex];
                var code = codes[_giftCodeIndex];
                SendCdKeyExchange(uid, code);
                _giftSent++;
                TraceTip(string.Format("已发 {0} → 角{1}", code, _giftUidIndex + 1));
                _giftCodeIndex++;
                return;
            }
            case StGiftDone:
            {
                FinishDaily(string.Format(
                    "新手礼包码完成：角色{0} · 已尝试发送{1}次（已领过会由服务端忽略）",
                    _uids != null ? _uids.Count : 0,
                    _giftSent));
                return;
            }
        }
    }

    private static object _pendingInfo;

    /// <summary>
    /// 周期14日签到：Status=可领天数(1-based)，Month[day-1]=是否已领。
    /// 可领时 SendActivity("每日签到", uid, Status, ActivityId)。
    /// </summary>
    private static bool TryClaimSignIn(object info, string uid)
    {
        try
        {
            var status = Convert.ToInt32(GetMember(info, "Status") ?? 0);
            var activityId = Convert.ToInt32(GetMember(info, "ActivityId") ?? 0);
            if (status <= 0 || activityId <= 0)
            {
                return false;
            }

            var month = GetMember(info, "Month") as IList;
            if (month != null && status - 1 < month.Count)
            {
                if (Convert.ToBoolean(month[status - 1]))
                {
                    return false; // 今日已签
                }
            }

            SendActivity("每日签到", uid, status, activityId);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryUseOne()
    {
        while (_useUidIndex < _uids.Count)
        {
            var uid = _uids[_useUidIndex];
            var holder = FindType("PlayerDataHolder");
            var getItems = holder?.GetMethod(
                "GetItemDatasFromUid",
                BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
            var getPlayer = holder?.GetMethod(
                "GetPlayerFromUid",
                BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
            var player = getPlayer?.Invoke(null, new object[] { uid });
            var gridNum = player != null ? Convert.ToInt32(GetMember(player, "itemGridNum") ?? 0) : 0;
            if (gridNum <= 8)
            {
                _useUidIndex++;
                _useSlot = 8;
                _useAttempt = 0;
                continue;
            }

            while (_useSlot < gridNum)
            {
                var items = getItems?.Invoke(null, new object[] { uid }) as IList;
                if (items == null || _useSlot >= items.Count)
                {
                    _useSlot++;
                    _useAttempt = 0;
                    continue;
                }

                var slot = items[_useSlot];
                if (slot == null || Convert.ToInt32(GetMember(slot, "useFlag") ?? 0) != 1)
                {
                    _useSlot++;
                    _useAttempt = 0;
                    continue;
                }

                var data = GetMember(slot, "data");
                var itemId = data != null ? Convert.ToInt32(GetMember(data, "Id") ?? 0) : 0;
                var itemName = data != null
                    ? (Convert.ToString(GetMember(data, "Name") ?? "") ?? "")
                    : "";
                var itemSecret = data != null
                    ? (Convert.ToString(GetMember(data, "Secretname") ?? "") ?? "")
                    : "";
                // 不做「水晶石」：日常/单独用道具都跳过
                if ((!string.IsNullOrEmpty(itemName)
                     && itemName.IndexOf("水晶石", StringComparison.Ordinal) >= 0)
                    || (!string.IsNullOrEmpty(itemSecret)
                        && itemSecret.IndexOf("水晶石", StringComparison.Ordinal) >= 0))
                {
                    _useSlot++;
                    _useAttempt = 0;
                    _staleUseCount = 0;
                    continue;
                }

                if (!UseItemIds.Contains(itemId) && !ItemNameMatchesUseKeyword(itemName, itemSecret))
                {
                    _useSlot++;
                    _useAttempt = 0;
                    _staleUseCount = 0;
                    continue;
                }

                if (_useAttempt >= MaxUsePerSlot)
                {
                    TraceTip(string.Format("格{0}用满{1}次跳过 id={2}", _useSlot, MaxUsePerSlot, itemId));
                    _useSlot++;
                    _useAttempt = 0;
                    _staleUseCount = 0;
                    continue;
                }

                var pile = 0;
                try
                {
                    pile = Convert.ToInt32(GetMember(data, "Pile") ?? GetMember(slot, "Pile") ?? 0);
                }
                catch
                {
                    pile = 0;
                }

                // 同一格同一道具堆积数一直不变 → 服务端没用掉，跳过避免死循环
                if (_staleSlot == _useSlot && _staleItemId == itemId && _stalePile == pile && _useAttempt > 0)
                {
                    _staleUseCount++;
                    if (_staleUseCount >= MaxStaleUsesPerSlot)
                    {
                        TraceTip(string.Format(
                            "格{0}堆积不变跳过 id={1} pile={2}",
                            _useSlot,
                            itemId,
                            pile));
                        _useSlot++;
                        _useAttempt = 0;
                        _staleUseCount = 0;
                        _stalePile = -1;
                        continue;
                    }
                }
                else
                {
                    _staleSlot = _useSlot;
                    _staleItemId = itemId;
                    _stalePile = pile;
                    _staleUseCount = 0;
                }

                var slotIndex = Convert.ToInt32(GetMember(data, "Index") ?? _useSlot);
                if (!SendUseItem(slotIndex, uid))
                {
                    TraceTip(string.Format("用道具发包失败 格{0} id={1}", _useSlot, itemId));
                    _useSlot++;
                    _useAttempt = 0;
                    _staleUseCount = 0;
                    continue;
                }

                _useAttempt++;
                if (ConfirmUseItemIds.Contains(itemId))
                {
                    _awaitingUseConfirm = true;
                    _confirmWaitTicks = 0;
                    TraceTip(string.Format(
                        "已用待确认 格{0} id={1} pile={2} 次{3}",
                        _useSlot,
                        itemId,
                        pile,
                        _useAttempt));
                }
                else
                {
                    TraceTip(string.Format(
                        "已用 格{0} id={1} pile={2} 次{3}",
                        _useSlot,
                        itemId,
                        pile,
                        _useAttempt));
                }

                return true;
            }

            _useUidIndex++;
            _useSlot = 8;
            _useAttempt = 0;
        }

        _state = StDone;
        return false;
    }

    private static void FinishDaily(string tip)
    {
        StopDailyTimer();
        _pipelineRunning = false;
        _runningGift = false;
        _runningUseItems = false;
        _shareArmed = false;
        SyncPipelineRunningAllCopies(false);
        _state = 0;
        _awaitingUseConfirm = false;
        _confirmWaitTicks = 0;
        _pipelineTicks = 0;
        _skipConfirmTicks = 0;
        if (tip != null && tip.StartsWith("日常"))
        {
            // 领在线礼包时客户端会打开主界面「福利」并切到在线礼包页，做完关掉。
            TryCloseActivityPanel();
        }

        Tip(tip);
        WriteStatus("daily_done", tip);
        if (tip != null && tip.StartsWith("日常"))
        {
            var ok = tip.StartsWith("日常完成");
            SetControlResult(ok, tip);
        }
    }

    private static void SetControlResult(bool ok, string text)
    {
        ControlResultOk = ok;
        ControlResultText = text ?? "";
        ControlResultUnix = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
    }

    /// <summary>每个角色一键领邮件。与邮箱「全部领取」相同：Type=领取邮件，Id=0。</summary>
    private static void SendClaimAllMail(string uid)
    {
        if (string.IsNullOrEmpty(uid))
        {
            return;
        }

        try
        {
            var mgr = GetManagerInstance("ChatManager");
            if (mgr == null)
            {
                TraceTip("领邮件失败：没有 ChatManager");
                return;
            }

            var send = mgr.GetType().GetMethod(
                "ProcessSendMail",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(string), typeof(string) },
                null);
            if (send == null)
            {
                TraceTip("领邮件失败：没有 ProcessSendMail");
                return;
            }

            send.Invoke(mgr, new object[] { "领取邮件", "0", uid });
            TraceTip("已领邮件 uid尾" + (uid.Length > 4 ? uid.Substring(uid.Length - 4) : uid));
        }
        catch (Exception ex)
        {
            TraceTip("领邮件异常 " + ex.GetType().Name);
        }
    }

    /// <summary>强制中止：停 Timer、清状态；并尽量同步其它已 Load 的 DLL 副本。</summary>
    private static void AbortDailyAllCopies()
    {
        try
        {
            StopDailyTimer();
        }
        catch
        {
            // ignore
        }

        var closeWelfare = _pipelineRunning && !_runningGift && !_runningUseItems;
        _pipelineRunning = false;
        _runningGift = false;
        _runningUseItems = false;
        _shareArmed = false;
        _state = 0;
        _awaitingUseConfirm = false;
        _confirmWaitTicks = 0;
        _pipelineTicks = 0;
        _skipConfirmTicks = 0;
        _uids = null;
        _onlineClaimable = null;
        _pendingInfo = null;
        if (closeWelfare)
        {
            TryCloseActivityPanel();
        }

        if (ControlResultText == "进行中")
        {
            SetControlResult(false, "日常已停止");
        }
        WriteStatus("daily_aborted", "user_stop");

        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = null;
                try
                {
                    t = asm.GetType("SeqChapterDailyClaim", false, false);
                }
                catch
                {
                    continue;
                }

                if (t == null || t == typeof(SeqChapterDailyClaim))
                {
                    continue;
                }

                try
                {
                    var abort = t.GetMethod(
                        "AbortDailyLocal",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    if (abort != null)
                    {
                        abort.Invoke(null, null);
                        continue;
                    }
                }
                catch
                {
                    // fall through to field clear
                }

                try
                {
                    var f = t.GetField(
                        "_pipelineRunning",
                        BindingFlags.NonPublic | BindingFlags.Static);
                    if (f != null && f.FieldType == typeof(bool))
                    {
                        f.SetValue(null, false);
                    }

                    var stop = t.GetMethod(
                        "StopDailyTimer",
                        BindingFlags.NonPublic | BindingFlags.Static);
                    stop?.Invoke(null, null);
                }
                catch
                {
                    // ignore
                }
            }
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>供其它程序集副本反射调用：只清本副本。</summary>
    public static void AbortDailyLocal()
    {
        try
        {
            StopDailyTimer();
        }
        catch
        {
            // ignore
        }

        _pipelineRunning = false;
        _state = 0;
        _awaitingUseConfirm = false;
        _confirmWaitTicks = 0;
        _pipelineTicks = 0;
        _skipConfirmTicks = 0;
        _uids = null;
        _onlineClaimable = null;
        _pendingInfo = null;
    }

    private static void SyncPipelineRunningAllCopies(bool running)
    {
        _pipelineRunning = running;
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = null;
                try
                {
                    t = asm.GetType("SeqChapterDailyClaim", false, false);
                }
                catch
                {
                    continue;
                }

                if (t == null || t == typeof(SeqChapterDailyClaim))
                {
                    continue;
                }

                try
                {
                    var f = t.GetField(
                        "_pipelineRunning",
                        BindingFlags.NonPublic | BindingFlags.Static);
                    if (f != null && f.FieldType == typeof(bool))
                    {
                        f.SetValue(null, running);
                    }
                }
                catch
                {
                    // ignore
                }
            }
        }
        catch
        {
            // ignore
        }
    }

    private static bool IsAnyCopyPipelineRunning()
    {
        if (_pipelineRunning)
        {
            return true;
        }

        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = null;
                try
                {
                    t = asm.GetType("SeqChapterDailyClaim", false, false);
                }
                catch
                {
                    continue;
                }

                if (t == null)
                {
                    continue;
                }

                try
                {
                    var f = t.GetField(
                        "_pipelineRunning",
                        BindingFlags.NonPublic | BindingFlags.Static);
                    if (f != null && f.FieldType == typeof(bool) && Convert.ToBoolean(f.GetValue(null)))
                    {
                        return true;
                    }
                }
                catch
                {
                    // ignore
                }
            }
        }
        catch
        {
            // ignore
        }

        return false;
    }

    private static List<object> CollectClaimableTiers(object info)
    {
        var result = new List<object>();
        var listInfo = GetMember(info, "ListInfo") as IEnumerable;
        if (listInfo == null)
        {
            return result;
        }

        foreach (var tier in listInfo)
        {
            if (tier == null)
            {
                continue;
            }

            if (Convert.ToInt32(GetMember(tier, "Status") ?? 0) == 1)
            {
                result.Add(tier);
            }
        }

        return result;
    }

    private static object FindActivityInfo(string type, string uid)
    {
        // 1) ActivityPanel.m_Info
        try
        {
            var panel = GetUiPanel("ActivityPanel");
            var info = GetMember(panel, "m_Info");
            if (InfoMatches(info, type, uid))
            {
                return info;
            }
        }
        catch
        {
            // ignore
        }

        // 2) 背包挂载的月卡页（2026-09 起特权月卡从活动页挪到背包）
        if (type.IndexOf("特权", StringComparison.Ordinal) >= 0 || type.IndexOf("月卡", StringComparison.Ordinal) >= 0)
        {
            var month = FindMonthCardActivityInfo(uid);
            if (month != null)
            {
                return month;
            }
        }

        // 3) MonthCardChildPanel.m_ActivityInfo
        if (type.IndexOf("特权", StringComparison.Ordinal) >= 0 || type.IndexOf("月卡", StringComparison.Ordinal) >= 0)
        {
            try
            {
                var child = GetUiChildPanel("MonthCardChildPanel");
                var info = GetMember(child, "m_ActivityInfo");
                if (InfoMatches(info, type, uid) || IsMonthCardActivityInfo(info, uid))
                {
                    return info;
                }
            }
            catch
            {
                // ignore
            }
        }

        // 4) SingInChildPanel.m_info（周期签到）
        if (type.IndexOf("签到", StringComparison.Ordinal) >= 0)
        {
            try
            {
                var child = GetUiChildPanel("SingInChildPanel");
                var info = GetMember(child, "m_info");
                if (InfoMatches(info, type, uid))
                {
                    return info;
                }
            }
            catch
            {
                // ignore
            }
        }

        return null;
    }

    /// <summary>
    /// 背包月卡：优先 BackPackPanel.m_MonthCardActivityInfo，再 MonthCardChildPanel。
    /// ActivityId=19 即视为月卡详情（Type 可能是「特权月卡」或尚未写 Type 的占位）。
    /// </summary>
    private static object FindMonthCardActivityInfo(string uid)
    {
        try
        {
            var bag = FindExistingUiPanel("BackPackPanel") ?? GetUiPanel("BackPackPanel");
            var info = GetMember(bag, "m_MonthCardActivityInfo");
            if (IsMonthCardActivityInfo(info, uid))
            {
                return info;
            }
        }
        catch
        {
            // ignore
        }

        try
        {
            var child = FindExistingUiChild("MonthCardChildPanel") ?? GetUiChildPanel("MonthCardChildPanel");
            var info = GetMember(child, "m_ActivityInfo");
            if (IsMonthCardActivityInfo(info, uid))
            {
                return info;
            }
        }
        catch
        {
            // ignore
        }

        return null;
    }

    private static bool IsMonthCardActivityInfo(object info, string uid)
    {
        if (info == null)
        {
            return false;
        }

        var k = Convert.ToString(GetMember(info, "KUid") ?? "") ?? "";
        if (!string.IsNullOrEmpty(uid) && !string.IsNullOrEmpty(k)
            && !string.Equals(k, uid, StringComparison.Ordinal))
        {
            return false;
        }

        var activityId = Convert.ToInt32(GetMember(info, "ActivityId") ?? 0);
        var t = Convert.ToString(GetMember(info, "Type") ?? "") ?? "";
        // OpenMonthCardPanel 会先塞 ActivityId=19 的空 Type 占位；等「活动信息」回包才算数。
        if (activityId == MonthCardActivityId)
        {
            return !string.IsNullOrEmpty(t);
        }

        return t.IndexOf("月卡", StringComparison.Ordinal) >= 0
               || string.Equals(t, "特权月卡", StringComparison.Ordinal);
    }

    /// <summary>
    /// 开背包并切到月卡页，再按目标 uid 拉活动信息。
    /// 注意：BackPackPanel.OnShow 会把 m_Uid 写成 SelectPlayerUid，必须在 Open 之后强制 OnChangeUid(目标)
    /// （并清缓存后手发「活动信息」+「更新权益状态」），否则多角色日常会一直等错号的月卡回包。
    /// </summary>
    private static bool TryOpenBackPackMonthTab(string uid)
    {
        try
        {
            var panel = GetUiPanel("BackPackPanel");
            if (panel == null)
            {
                return false;
            }

            // Open(2) → OnShow 会订阅 Tab3，并把 mOpenPage=2 时切到月卡页
            var openInt = panel.GetType().GetMethod(
                "Open",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(int) },
                null);
            if (openInt != null)
            {
                openInt.Invoke(panel, new object[] { 2 });
            }
            else
            {
                var open0 = panel.GetType().GetMethod(
                    "Open",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    Type.EmptyTypes,
                    null);
                open0?.Invoke(panel, null);
            }

            // OnShow 已覆盖 m_Uid；Tab3 可能已用 SelectPlayerUid 发过包。强制切到目标角色。
            if (!string.IsNullOrEmpty(uid))
            {
                var onChange = panel.GetType().GetMethod(
                    "OnChangeUid",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(string) },
                    null);
                if (onChange != null)
                {
                    // Tab3 已亮时：清 m_MonthCardActivityInfo + 以本 uid 重发两包
                    onChange.Invoke(panel, new object[] { uid });
                }

                SetMember(panel, "m_Uid", uid);
                SetMember(panel, "m_MonthCardActivityInfo", null);
                SetMember(panel, "m_WaitingMonthCard", true);

                // 无论 OnChangeUid 是否走到 Tab3 分支，都按目标 uid 再发官方两包（幂等）
                SendActivity("活动信息", uid, MonthCardActivityId, 0);
                SendMonthCardStatus("更新权益状态", uid);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void TryCloseBackPackPanel()
    {
        TryCloseNamedPanel("BackPackPanel");
    }

    /// <summary>关掉主界面福利（ActivityPanel，在线礼包是它的切页）。已关则忽略。</summary>
    private static void TryCloseActivityPanel()
    {
        if (TryCloseNamedPanel("ActivityPanel"))
        {
            TraceTip("已关福利界面");
        }
    }

    private static bool TryCloseNamedPanel(string typeName)
    {
        try
        {
            var panel = FindExistingUiPanel(typeName);
            if (panel == null)
            {
                return false;
            }

            MethodInfo close = null;
            for (var t = panel.GetType(); t != null; t = t.BaseType)
            {
                close = t.GetMethod(
                    "Close",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                    null,
                    Type.EmptyTypes,
                    null);
                if (close != null)
                {
                    break;
                }
            }

            close?.Invoke(panel, null);
            return close != null;
        }
        catch
        {
            // ignore
        }

        return false;
    }

    private static object FindExistingUiPanel(string typeName)
    {
        return FindExistingUiByType(typeName, "FindUIPanelByType");
    }

    private static object FindExistingUiChild(string typeName)
    {
        return FindExistingUiByType(typeName, "FindChildPanelByType");
    }

    private static object FindExistingUiByType(string typeName, string findMethodName)
    {
        try
        {
            var ui = FindType("UIManager");
            var panelType = FindType(typeName);
            if (ui == null || panelType == null)
            {
                return null;
            }

            foreach (var m in ui.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic))
            {
                if (m.Name != findMethodName || !m.IsGenericMethodDefinition)
                {
                    continue;
                }

                try
                {
                    return m.MakeGenericMethod(panelType).Invoke(null, null);
                }
                catch
                {
                    // next
                }
            }
        }
        catch
        {
            // ignore
        }

        return null;
    }

    private static void SendMonthCardStatus(string type, string uid)
    {
        try
        {
            var mgr = GetManagerInstance("ActivityManager");
            if (mgr == null)
            {
                return;
            }

            MethodInfo send = null;
            foreach (var m in mgr.GetType().GetMethods(
                         BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name != "SendMonthCardStatus")
                {
                    continue;
                }

                var ps = m.GetParameters();
                if (ps.Length >= 2
                    && ps[0].ParameterType == typeof(string)
                    && ps[1].ParameterType == typeof(string))
                {
                    send = m;
                    break;
                }
            }

            if (send == null)
            {
                return;
            }

            var psAll = send.GetParameters();
            var args = new object[psAll.Length];
            args[0] = type;
            args[1] = uid;
            for (var i = 2; i < psAll.Length; i++)
            {
                args[i] = psAll[i].HasDefaultValue ? psAll[i].DefaultValue : null;
            }

            send.Invoke(mgr, args);
        }
        catch
        {
            // ignore
        }
    }

    private static string TailUid(string uid)
    {
        var s = uid ?? "";
        if (s.Length <= 4)
        {
            return s;
        }

        return s.Substring(s.Length - 4);
    }

    private static bool InfoMatches(object info, string type, string uid)
    {
        if (info == null)
        {
            return false;
        }

        var t = Convert.ToString(GetMember(info, "Type") ?? "") ?? "";
        if (!string.Equals(t, type, StringComparison.Ordinal))
        {
            return false;
        }

        var k = Convert.ToString(GetMember(info, "KUid") ?? "") ?? "";
        return string.IsNullOrEmpty(uid) || string.Equals(k, uid, StringComparison.Ordinal);
    }

    private static object GetUiPanel(string typeName)
    {
        var ui = FindType("UIManager");
        var panelType = FindType(typeName);
        if (ui == null || panelType == null)
        {
            return null;
        }

        foreach (var m in ui.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic))
        {
            if (m.Name != "GetUIPanel" || !m.IsGenericMethodDefinition)
            {
                continue;
            }

            try
            {
                return m.MakeGenericMethod(panelType).Invoke(null, null);
            }
            catch
            {
                // next
            }
        }

        return null;
    }

    private static object GetUiChildPanel(string typeName)
    {
        var ui = FindType("UIManager");
        var panelType = FindType(typeName);
        if (ui == null || panelType == null)
        {
            return null;
        }

        foreach (var m in ui.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic))
        {
            if (m.Name != "GetChildPanel" || !m.IsGenericMethodDefinition)
            {
                continue;
            }

            try
            {
                return m.MakeGenericMethod(panelType).Invoke(null, null);
            }
            catch
            {
                // next
            }
        }

        return null;
    }

    private static object GetActiveListInfo()
    {
        var mgr = GetManagerInstance("ActivityManager");
        return GetMember(mgr, "activeListInfo");
    }

    private static void ClearActiveListInfo()
    {
        try
        {
            var mgr = GetManagerInstance("ActivityManager");
            SetMember(mgr, "activeListInfo", null);
        }
        catch
        {
            // ignore
        }
    }

    private static List<object> TitlesOf(object listProto)
    {
        var result = new List<object>();
        var titles = GetMember(listProto, "Titles") as IEnumerable;
        if (titles == null)
        {
            return result;
        }

        foreach (var t in titles)
        {
            if (t != null)
            {
                result.Add(t);
            }
        }

        return result;
    }

    private static int FindTitleId(List<object> titles, params string[] keys)
    {
        foreach (var t in titles)
        {
            var name = Convert.ToString(GetMember(t, "Name") ?? "") ?? "";
            foreach (var key in keys)
            {
                if (name.IndexOf(key, StringComparison.Ordinal) >= 0)
                {
                    return Convert.ToInt32(GetMember(t, "Id") ?? -1);
                }
            }
        }

        return -1;
    }

    /// <summary>角色身上有公会名才捐。和官方 FamilyManager.Open 用的是同一个字段。</summary>
    private static bool HasGuild(string uid)
    {
        try
        {
            var holder = FindType("PlayerDataHolder");
            var getPlayer = holder?.GetMethod(
                "GetPlayerFromUid",
                BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
            var player = getPlayer?.Invoke(null, new object[] { uid });
            if (player == null)
            {
                return false;
            }

            var name = Convert.ToString(GetMember(player, "familyName") ?? "") ?? "";
            if (!string.IsNullOrEmpty(name))
            {
                return true;
            }

            return Convert.ToInt32(GetMember(player, "familyId") ?? 0) > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>配置里的每日捐献上限。读不到就按 3 次发。</summary>
    private static int ReadGuildDonateCap()
    {
        try
        {
            var mgr = GetManagerInstance("FamilyManager");
            var cfg = GetMember(mgr, "BaseConfig") ?? GetMember(mgr, "FamilyCfg");
            return Convert.ToInt32(GetMember(cfg, "DonateTimes") ?? 0);
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// 公会界面已经开着时，读这个号的魔币捐献次数。
    /// 界面没开、对不上号时返回 -1，调用方按满 3 次发，多出来的由服务器拒绝。
    /// </summary>
    private static int ReadGuildCoinDonateTimes(string uid)
    {
        try
        {
            object info = null;
            var child = FindExistingUiChild("FamilyBankChildPanel");
            info = GetMember(child, "m_Info");
            if (info == null)
            {
                var panel = FindExistingUiPanel("FamilyMainPanel");
                info = GetMember(panel, "m_Info");
            }

            if (info == null)
            {
                return -1;
            }

            var kuid = Convert.ToString(GetMember(info, "KUid") ?? "") ?? "";
            if (!string.Equals(kuid, uid, StringComparison.Ordinal))
            {
                return -1;
            }

            var self = GetMember(info, "SelfInfo");
            if (self == null)
            {
                return -1;
            }

            return Convert.ToInt32(GetMember(self, "CoinDonateTimes") ?? 0);
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>FamilyManager.SendFamily("捐献", 0, "魔币", "", "", 0, uid)。</summary>
    private static bool SendGuildCoinDonate(string uid)
    {
        try
        {
            var mgr = GetManagerInstance("FamilyManager");
            if (mgr == null || string.IsNullOrEmpty(uid))
            {
                return false;
            }

            MethodInfo send = null;
            foreach (var m in mgr.GetType().GetMethods(
                         BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name != "SendFamily")
                {
                    continue;
                }

                var ps = m.GetParameters();
                if (ps.Length >= 7
                    && ps[0].ParameterType == typeof(string)
                    && ps[2].ParameterType == typeof(string)
                    && ps[6].ParameterType == typeof(string))
                {
                    send = m;
                    break;
                }
            }

            if (send == null)
            {
                return false;
            }

            send.Invoke(mgr, new object[] { "捐献", 0, "魔币", "", "", 0, uid });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void SendActivity(string type, string uid, int id, int activityId)
    {
        SendActivityFull(type, uid, id, activityId, "");
    }

    /// <summary>与 Com_Cdkey 一致：无 N_ → CDKey兑换；含 N_ → giftCode。activityId=4。</summary>
    private static void SendCdKeyExchange(string uid, string code)
    {
        if (string.IsNullOrEmpty(code))
        {
            return;
        }

        var type = code.IndexOf("N_", StringComparison.Ordinal) >= 0 ? "giftCode" : "CDKey兑换";
        SendActivityFull(type, uid, 0, 4, code);
    }

    private static void SendActivityFull(string type, string uid, int id, int activityId, string code)
    {
        var mgr = GetManagerInstance("ActivityManager");
        if (mgr == null)
        {
            return;
        }

        MethodInfo send = null;
        foreach (var m in mgr.GetType().GetMethods(
                     BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (m.Name != "SendActivity")
            {
                continue;
            }

            var ps = m.GetParameters();
            if (ps.Length >= 2
                && ps[0].ParameterType == typeof(string)
                && ps[1].ParameterType == typeof(string))
            {
                send = m;
                break;
            }
        }

        if (send == null)
        {
            return;
        }

        var psAll = send.GetParameters();
        var args = new object[psAll.Length];
        args[0] = type;
        args[1] = uid;
        for (var i = 2; i < psAll.Length; i++)
        {
            if (i == 2)
            {
                args[i] = id;
            }
            else if (i == 3)
            {
                args[i] = activityId;
            }
            else if (i == 4 && psAll[i].ParameterType == typeof(string))
            {
                args[i] = code ?? "";
            }
            else if (psAll[i].HasDefaultValue)
            {
                args[i] = psAll[i].DefaultValue;
            }
            else if (psAll[i].ParameterType == typeof(int))
            {
                args[i] = 0;
            }
            else if (psAll[i].ParameterType == typeof(string))
            {
                args[i] = "";
            }
            else
            {
                args[i] = null;
            }
        }

        send.Invoke(mgr, args);
    }

    private static bool ItemNameMatchesUseKeyword(string name, string secret)
    {
        if (UseItemNameKeywords == null || UseItemNameKeywords.Length == 0)
        {
            return false;
        }

        for (var i = 0; i < UseItemNameKeywords.Length; i++)
        {
            var kw = UseItemNameKeywords[i];
            if (string.IsNullOrEmpty(kw))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(name) && name.IndexOf(kw, StringComparison.Ordinal) >= 0)
            {
                return true;
            }

            if (!string.IsNullOrEmpty(secret) && secret.IndexOf(kw, StringComparison.Ordinal) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool SendUseItem(int haveItemIndex, string uid)
    {
        try
        {
            var itemMgr = GetManagerInstance("ItemManager");
            if (itemMgr == null)
            {
                return false;
            }

            var loc = GetStaticMember("PlayerDataHolder", "location");
            var x = loc != null ? Convert.ToInt32(GetMember(loc, "x") ?? 0) : 0;
            var y = loc != null ? Convert.ToInt32(GetMember(loc, "y") ?? 0) : 0;

            MethodInfo send = null;
            foreach (var m in itemMgr.GetType().GetMethods(
                         BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name != "SendUseItem")
                {
                    continue;
                }

                var ps = m.GetParameters();
                if (ps.Length >= 4
                    && ps[0].ParameterType == typeof(int)
                    && ps[1].ParameterType == typeof(int)
                    && ps[2].ParameterType == typeof(int)
                    && ps[3].ParameterType == typeof(string))
                {
                    send = m;
                    break;
                }
            }

            if (send == null)
            {
                return false;
            }

            var psAll = send.GetParameters();
            var args = new object[psAll.Length];
            args[0] = x;
            args[1] = y;
            args[2] = haveItemIndex;
            args[3] = uid;
            for (var i = 4; i < psAll.Length; i++)
            {
                if (psAll[i].HasDefaultValue)
                {
                    args[i] = psAll[i].DefaultValue;
                }
                else if (psAll[i].ParameterType == typeof(int))
                {
                    args[i] = i == 5 ? -1 : (i == 6 ? 1 : 0);
                }
                else
                {
                    args[i] = null;
                }
            }

            send.Invoke(itemMgr, args);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 点掉 MessageBoxPanel 二次确认（服务端 1049 / 客户端 ShowMessageBox）。
    /// 工时小闹钟用后常见此弹窗；OnSubmit 会 SendMessageBox(btntype=0) 或执行客户端回调。
    /// </summary>
    private static bool TryConfirmMessageBox()
    {
        try
        {
            var panel = GetUiPanel("MessageBoxPanel");
            if (panel == null || !IsUiPanelLikelyOpen(panel))
            {
                return false;
            }

            // 有服务端/客户端内容才点，避免空壳面板误点
            var sever = GetMember(panel, "m_SeverInfo");
            var client = GetMember(panel, "m_ClientInfo");
            var type = Convert.ToString(GetMember(panel, "m_type") ?? "");
            if (sever == null && client == null && string.IsNullOrEmpty(type))
            {
                return false;
            }

            var onSubmit = panel.GetType().GetMethod(
                "OnSubmit",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                Type.EmptyTypes,
                null);
            if (onSubmit == null)
            {
                return false;
            }

            onSubmit.Invoke(panel, null);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsUiPanelLikelyOpen(object panel)
    {
        try
        {
            // UIPanel 常见：IsShow / isShow / m_IsShow
            foreach (var name in new[] { "IsShow", "isShow", "m_IsShow", "IsOpen", "isOpen" })
            {
                var v = GetMember(panel, name);
                if (v is bool b)
                {
                    return b;
                }
            }

            var goProp = panel.GetType().GetProperty(
                "gameObject",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var go = goProp != null ? goProp.GetValue(panel, null) : GetMember(panel, "gameObject");
            if (go != null)
            {
                var active = go.GetType().GetProperty("activeInHierarchy")
                    ?? go.GetType().GetProperty("activeSelf");
                if (active != null)
                {
                    return Convert.ToBoolean(active.GetValue(go, null));
                }
            }
        }
        catch
        {
            // fall through：看内容字段决定
        }

        return true;
    }

    /// <summary>
    /// 日常只扫「本账号多开在线」或「当前队伍」角色。
    /// 禁止 GetAllPlayers：切队长/点头像后字典会堆历史角色，出现角8/22 这类假人数，需重进才清。
    /// </summary>
    private static List<string> CollectUids()
    {
        var result = new List<string>();
        _uidSource = "none";

        // 1) 五开 MultiInfo：Online>=1 的本账号角色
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
                    if (!string.IsNullOrEmpty(uid) && online >= 1)
                    {
                        AddUidUnique(result, uid);
                    }
                }

                if (result.Count > 0)
                {
                    _uidSource = "multi";
                }
            }
        }
        catch
        {
            // ignore
        }

        // 2) 当前队伍 teamData（UseFlag==1）
        if (result.Count == 0)
        {
            try
            {
                var teamData = GetStaticMember("PlayerDataHolder", "teamData") as Array;
                if (teamData != null)
                {
                    foreach (var slot in teamData)
                    {
                        if (slot == null)
                        {
                            continue;
                        }

                        if (Convert.ToInt32(GetMember(slot, "UseFlag") ?? 0) != 1)
                        {
                            continue;
                        }

                        var player = GetMember(slot, "Player");
                        var uid = Convert.ToString(GetMember(player, "Uid") ?? "");
                        AddUidUnique(result, uid);
                    }

                    if (result.Count > 0)
                    {
                        _uidSource = "team";
                    }
                }
            }
            catch
            {
                // ignore
            }
        }

        // 3) 保底：主角色 / 当前选中
        if (result.Count == 0)
        {
            var main = Convert.ToString(GetStaticMember("PlayerDataHolder", "MainPlayerUid") ?? "");
            if (string.IsNullOrEmpty(main))
            {
                var pd = GetStaticMember("PlayerDataHolder", "playerData");
                main = Convert.ToString(GetMember(pd, "Uid") ?? GetMember(pd, "uid") ?? "");
            }

            AddUidUnique(result, main);
            var select = Convert.ToString(GetStaticMember("PlayerDataHolder", "SelectPlayerUid") ?? "");
            AddUidUnique(result, select);
            if (result.Count > 0)
            {
                _uidSource = "main";
            }
        }

        return result;
    }

    private static void AddUidUnique(List<string> list, string uid)
    {
        if (string.IsNullOrEmpty(uid))
        {
            return;
        }

        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] == uid)
            {
                return;
            }
        }

        list.Add(uid);
    }

    private static int GetServerTime()
    {
        try
        {
            var tm = FindType("TimeManager");
            var m = tm?.GetMethod(
                "GetServerTime",
                BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
            if (m != null)
            {
                return Convert.ToInt32(m.Invoke(null, null));
            }
        }
        catch
        {
            // ignore
        }

        return (int)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
    }

    private static void Tip(string msg)
    {
        try
        {
            var notify = GetManagerInstance("NotifyManager");
            if (notify == null)
            {
                return;
            }

            MethodInfo tip = null;
            MethodInfo oneArg = null;
            foreach (var m in notify.GetType().GetMethods(
                         BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name != "Tip")
                {
                    continue;
                }

                var ps = m.GetParameters();
                if (ps.Length == 2
                    && ps[0].ParameterType.FullName == "System.String"
                    && ps[1].ParameterType.FullName == "System.Boolean")
                {
                    tip = m;
                    break;
                }

                if (ps.Length == 1 && ps[0].ParameterType.FullName == "System.String")
                {
                    oneArg = m;
                }
            }

            tip ??= oneArg;
            if (tip == null)
            {
                return;
            }

            if (tip.GetParameters().Length == 2)
            {
                tip.Invoke(notify, new object[] { msg, false });
            }
            else
            {
                tip.Invoke(notify, new object[] { msg });
            }
        }
        catch
        {
            // ignore
        }
    }





    private static object GetManagerInstance(string typeName)
    {
        var t = FindType(typeName);
        if (t == null)
        {
            return null;
        }

        for (var cur = t; cur != null; cur = cur.BaseType)
        {
            var flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic
                        | BindingFlags.FlattenHierarchy;
            try
            {
                var instProp = cur.GetProperty("Instance", flags);
                var inst = instProp?.GetValue(null, null);
                if (inst != null)
                {
                    return inst;
                }
            }
            catch
            {
                // next
            }

            try
            {
                var getter = cur.GetMethod("get_Instance", flags, null, Type.EmptyTypes, null);
                var inst = getter?.Invoke(null, null);
                if (inst != null)
                {
                    return inst;
                }
            }
            catch
            {
                // next
            }
        }

        return null;
    }

    private static Type FindType(string typeName)
    {
        try
        {
            var hotfixAsm = FindHotfixAssembly();
            if (hotfixAsm != null)
            {
                var t = hotfixAsm.GetType(typeName, false, false)
                        ?? hotfixAsm.GetType("Hotfix." + typeName, false, false);
                if (t != null)
                {
                    return t;
                }
            }
        }
        catch
        {
            // ignore
        }

        try
        {
            return Type.GetType(typeName, false)
                   ?? Type.GetType(typeName + ", hotfix", false);
        }
        catch
        {
            return null;
        }
    }

    private static Assembly FindHotfixAssembly()
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                if (string.Equals(asm.GetName().Name, "hotfix", StringComparison.OrdinalIgnoreCase))
                {
                    return asm;
                }
            }
            catch
            {
                // ignore
            }
        }

        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                if (asm.GetType("BattleDataHolder") != null)
                {
                    return asm;
                }
            }
            catch
            {
                // ignore
            }
        }

        return null;
    }

    private static object GetMember(object obj, string name)
    {
        if (obj == null)
        {
            return null;
        }

        var t = obj.GetType();
        var p = t.GetProperty(
            name,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (p != null)
        {
            return p.GetValue(obj, null);
        }

        var f = t.GetField(
            name,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return f?.GetValue(obj);
    }

    private static void SetMember(object obj, string name, object value)
    {
        if (obj == null)
        {
            return;
        }

        var t = obj.GetType();
        var p = t.GetProperty(
            name,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (p != null && p.CanWrite)
        {
            p.SetValue(obj, value, null);
            return;
        }

        var f = t.GetField(
            name,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        f?.SetValue(obj, value);
    }

    private static object GetStaticMember(string typeName, string name)
    {
        var t = FindType(typeName);
        if (t == null)
        {
            return null;
        }

        var p = t.GetProperty(
            name,
            BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);
        if (p != null)
        {
            return p.GetValue(null, null);
        }

        var f = t.GetField(
            name,
            BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);
        return f?.GetValue(null);
    }

    private static void EnsureStatusPath()
    {
        if (!string.IsNullOrEmpty(_statusPath))
        {
            return;
        }

        _statusPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".seqchapter_helper",
            "daily_claim.status");
        Directory.CreateDirectory(Path.GetDirectoryName(_statusPath)!);
    }

    private static void WriteStatus(string key, string value)
    {
        try
        {
            EnsureStatusPath();
            var line = key + "=" + value + "\n" + DateTime.Now.ToString("o");
            File.WriteAllText(_statusPath, line);
            // 追加滚动日志，便于事后查看「等月卡」等过程（status 本身只保留最后一条）
            var logPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".seqchapter_helper",
                "daily_claim.log");
            File.AppendAllText(
                logPath,
                DateTime.Now.ToString("HH:mm:ss") + " " + key + "=" + value + "\n");
        }
        catch
        {
            // ignore
        }
    }
}
