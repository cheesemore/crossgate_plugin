using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// 采集自动提取 DLL。部署为 hotfixdata/SeqChapterAreaExtract.dll.bytes
/// 由助手面板「战斗」页开关；仅「护航战斗」模式每 30 场强制提取一轮。
/// 「脚本」页「提取采集物」为开关：开启后立刻把各格剩余全部提取，之后每 15 分钟再提一次。
/// 关掉开关立刻停掉正在跑的这一轮。采集推送和战斗页 10 分钟兜底不会提前打开这轮。
/// 不管堆叠多少都整格取出。窗口标题每秒显示距下次提取的倒计时。提不出的格子跳过，不关开关。
/// 不需要自动采集：对账号所有在线角色逐个请求采集数据，已采物品共 5 格。
/// 战斗页每 30 场仍只提满 999 的格子；脚本页每 15 分钟把格子里剩下的全部取出。
/// 脚本页这一轮按名字分流：兽皮、亚留特狮子的皮、蕃茄、海贼剑、钝刀删除；腐烂的皮、破破烂烂的剑取出到身上。其余仍进账号仓库。
/// 中控一次性提取、一次性删除不走这份名单。
/// 发包：账号仓库 SendArea("取出物品到账号仓库")；身上 SendArea("取出物品")；删除 SendArea("删除物品")。
/// 节奏：状态机 + 主线程 Timer；按角色 uid 取数/提取（只改 SelectPlayerUid，不发头像切换）。
/// 空格子同一拍看完。回包到了就继续，不再固定多等。
/// 角色覆盖：MultiInfo 在线角色（五开）→ 当前队伍 → 保底主角色。
/// 触发：开启/立刻提取强制一轮；脚本循环只等满 15 分钟。战斗页总开关仍可被采集推送和 10 分钟兜底触发。
/// </summary>
public static class SeqChapterAreaExtract
{
    public const string AssetPath = "hotfixdata/SeqChapterAreaExtract.dll.bytes";
    public const string TypeName = "SeqChapterAreaExtract";

    /// <summary>单格触发提取的堆叠数（满格）。</summary>
    public const int FullPile = 999;

    /// <summary>每角色采集仓库格数。</summary>
    private const int SlotCount = 5;

    /// <summary>脚本页提取：这些名字整格删除。中控一次性提取不用。</summary>
    private static readonly string[] ScriptDeleteNames = { "兽皮", "亚留特狮子的皮", "蕃茄", "海贼剑", "钝刀" };

    /// <summary>脚本页提取：这些名字取出到身上，不进账号仓库。中控一次性提取不用。</summary>
    private static readonly string[] ScriptBagNames = { "腐烂的皮", "破破烂烂的剑" };

    private const int SlotActBank = 1;
    private const int SlotActDelete = 2;
    private const int SlotActBag = 3;

    /// <summary>节奏 tick 间隔（秒）。</summary>
    private const float StepSec = 0.05f;

    /// <summary>发包后至少等待这么多 tick 再读回包（约 0.05s）。缓存已清掉，回包一到就继续。</summary>
    private const int MinWaitAfterSendTicks = 1;

    /// <summary>等待服务端回推的最大 tick 数（约 3s；过短会把慢回包当失败）。</summary>
    private const int WaitTicksMax = 60;

    /// <summary>切号后最少等这么多 tick 再取数（约 0.05s）。</summary>
    private const int MinWaitSwitchTicks = 1;

    /// <summary>切号等待上限（约 0.2s）。</summary>
    private const int WaitSwitchMaxTicks = 4;

    /// <summary>获取多控后等待 tick（约 0.4s）。</summary>
    private const int WaitMultiInfoTicks = 8;

    /// <summary>每个等待操作超时后再重发次数，之后跳过。</summary>
    private const int MaxOpRetries = 2;

    /// <summary>每格提取最多尝试次数；仍满格（缺金币等）则跳过该格，不卡死整轮。</summary>
    private const int MaxAttemptsPerSlot = 5;

    /// <summary>后台兜底扫描周期（毫秒）：10 分钟（战斗页总开关）。</summary>
    private const long ScanIntervalMs = 10 * 60 * 1000;

    /// <summary>脚本页「提取采集物」循环间隔：15 分钟。</summary>
    private const long ScriptLoopIntervalMs = 15 * 60 * 1000;

    /// <summary>连续多格跳过才 Tip 提醒；不再因此自动关开关（以前关开关太容易「总失败」）。</summary>
    private const int ScriptLoopWarnFails = 5;

    /// <summary>提取冷却（毫秒）：距上次实际发送提取不足此值则不开始新扫描，防重复发。</summary>
    private const long ExtractCooldownMs = 60_000;

    /// <summary>总开关。默认关闭；面板战斗页切换。</summary>
    public static volatile bool PipelineEnabled = false;

    /// <summary>脚本页开关：开则立刻跑一轮，之后每 15 分钟再跑，直到手动关。</summary>
    public static volatile bool ScriptLoopEnabled = false;

    private static bool _bootstrapped;
    private static bool _pipelineRunning;
    private static object _timer;
    private static int _state;
    private static int _waitTicks;
    private static int _pauseLeft;
    private static int _opRetryCount;
    private static List<string> _uids;
    private static int _uidIndex;
    private static int _slotIndex;
    private static int _attempt;
    private static int _extractedCount;
    private static long _lastSendMs;
    private static long _lastScanMs;
    private static bool _pendingEvent;
    /// <summary>面板开启/立刻提取：绕过冷却强制开一轮。</summary>
    private static bool _forceRun;
    private static int _fullSlotCount;
    private static int _resumeAfterPause;
    private static string _homeUid;
    private static string _switchTargetUid;
    private static int _switchNextState;
    /// <summary>脚本循环期间单格跳过累计（本轮成功提取会清零；仅用于状态提示）。</summary>
    private static int _scriptExtractFailCount;
    /// <summary>脚本页本轮：格子里有多少就全部取出，不等满 999。</summary>
    private static bool _roundExtractAll;
    /// <summary>中控一键采集提取：这一轮全部取出，但不打开每 15 分钟的循环。</summary>
    private static bool _onceExtractAll;
    /// <summary>中控一键采集删除：这一轮把有货的格子删掉，不打开循环。</summary>
    private static bool _onceDeleteAll;
    private static bool _roundDelete;
    private static bool _thisRoundOnceAll;
    private static bool _thisRoundDelete;
    private static int _sentPile;
    /// <summary>仅脚本页循环这一轮。中控一次性提取、删除、战斗页满格提取都不分流。</summary>
    private static bool _applyScriptItemRules;
    private static int _slotAct;
    private static int _deleteCount;
    private static int _bagCount;
    private static int _bankCount;

    private static bool _areaHooked;
    private static Action<object> _onAreaEvent;

    // states
    private const int StIdle = 0;
    private const int StCollect = 1;
    private const int StRequestData = 2;
    private const int StWaitData = 3;
    private const int StCheckSlot = 4;
    private const int StExtract = 5;
    private const int StWaitExtract = 6;
    private const int StPause = 7;
    private const int StNextUid = 8;
    private const int StDone = 9;
    private const int StAdvanceSlot = 10;
    private const int StWaitMulti = 11;
    private const int StWaitSwitch = 12;

    public static bool IsPipelineActive()
    {
        if (PipelineEnabled || ScriptLoopEnabled)
        {
            return true;
        }

        return ReadPipelineEnabledFromAnyCopy();
    }

    /// <summary>脚本页「提取采集物」是否开启。</summary>
    public static bool IsScriptLoopActive()
    {
        return ScriptLoopEnabled;
    }

    public static int GetScriptExtractFailCount()
    {
        return _scriptExtractFailCount;
    }

    /// <summary>立刻提取 / 护航战斗满 30 场：是否还在跑这一轮。</summary>
    public static bool IsBusy()
    {
        return _forceRun || _pipelineRunning || _state != StIdle;
    }

    /// <summary>上一轮实际提取的格数。中控一键提取用来回报结果。</summary>
    public static int GetLastExtractedCount()
    {
        return _extractedCount;
    }

    public static void Bootstrap()
    {
        if (_bootstrapped)
        {
            return;
        }

        _bootstrapped = true;
        TryHookAreaEvent();
        EnsureTimer();
    }

    /// <summary>面板战斗页：显式开/关。开启时立即开始一轮。</summary>
    public static void SetEnabled(bool enable)
    {
        Bootstrap();
        SetPipelineEnabledAllCopies(enable);
        if (enable)
        {
            TryHookAreaEvent();
            EnsureTimer();
            _forceRun = true;
            _pendingEvent = true;
        }
        else
        {
            // 战斗页关总开关时，不顺带关脚本循环（脚本有独立开关）
            if (!ScriptLoopEnabled)
            {
                StopTimer();
                _pipelineRunning = false;
                _state = StIdle;
                _uids = null;
                _forceRun = false;
                _pendingEvent = false;
            }
        }
    }

    /// <summary>脚本页「提取采集物」开/关。开：立刻一轮 + 每 15 分钟；关：立刻停掉正在跑的这一轮。</summary>
    public static void SetScriptLoopEnabled(bool enable)
    {
        Bootstrap();
        ScriptLoopEnabled = enable;
        if (enable)
        {
            TryHookAreaEvent();
            EnsureTimer();
            _scriptExtractFailCount = 0;
            _forceRun = true;
            _pendingEvent = false;
            _lastSendMs = 0;
            Tip("提取采集物已开启（每15分钟，全部提取）");
        }
        else
        {
            var busy = _state != StIdle || _pipelineRunning;
            _scriptExtractFailCount = 0;
            AbortScriptRound();
            if (!IsBattlePipelineOn())
            {
                StopTimer();
            }

            Tip(busy ? "提取采集物已停止" : "提取采集物已关闭");
        }
    }

    /// <summary>脚本页切换；返回是否开启。</summary>
    public static bool ToggleScriptLoopFromUi()
    {
        Bootstrap();
        var enable = !ScriptLoopEnabled;
        SetScriptLoopEnabled(enable);
        return enable;
    }

    /// <summary>面板战斗页：切换；返回是否开启。</summary>
    public static bool ToggleFromUi()
    {
        Bootstrap();
        var enable = !IsBattlePipelineOn();
        SetEnabled(enable);
        return enable;
    }

    private static bool IsBattlePipelineOn()
    {
        return PipelineEnabled || ReadPipelineEnabledFromAnyCopy();
    }

    /// <summary>侧栏百科切换（兼容旧入口）。</summary>
    public static bool OnWikiClick()
    {
        return ToggleFromUi();
    }

    /// <summary>面板标题协调用：后缀，未开启返回空。</summary>
    public static string BuildTitleSuffix()
    {
        if (!ScriptLoopEnabled)
        {
            return "";
        }

        if (IsBusy())
        {
            return "★提取采集★提取中";
        }

        var leftMs = ScriptLoopIntervalMs - (NowMs() - _lastScanMs);
        if (_lastScanMs <= 0 || leftMs < 0)
        {
            leftMs = 0;
        }

        var sec = (int)(leftMs / 1000);
        return string.Format("★提取采集★ {0}:{1:00}", sec / 60, sec % 60);
    }

    /// <summary>标题/计数用：当前满格总数。</summary>
    public static int GetFullSlotCount()
    {
        return _fullSlotCount;
    }

    /// <summary>立刻提取（兼容旧入口）：绕过冷却，强制开始一轮满格提取；返回当前已知满格数。</summary>
    public static int ExtractNowFromUi()
    {
        Bootstrap();
        EnsureTimer();
        _forceRun = true;
        _pendingEvent = true;
        _lastSendMs = 0;
        return _fullSlotCount;
    }

    /// <summary>中控一键采集提取：有货的格子全部取出，只跑这一轮，不打开 15 分钟循环。</summary>
    public static int ExtractAllOnceFromUi()
    {
        Bootstrap();
        EnsureTimer();
        _onceExtractAll = true;
        _onceDeleteAll = false;
        _forceRun = true;
        _pendingEvent = true;
        _lastSendMs = 0;
        return _fullSlotCount;
    }

    /// <summary>中控一键采集删除：有货的格子全部删除，只跑这一轮，不打开 15 分钟循环。</summary>
    public static int DeleteAllOnceFromUi()
    {
        Bootstrap();
        EnsureTimer();
        _onceDeleteAll = true;
        _onceExtractAll = false;
        _forceRun = true;
        _pendingEvent = true;
        _lastSendMs = 0;
        return _fullSlotCount;
    }

    // ---------------- Timer 驱动（同日常） ----------------

    private static void EnsureTimer()
    {
        if (_timer != null)
        {
            return;
        }

        try
        {
            var timerType = FindType("Timer");
            if (timerType == null)
            {
                return;
            }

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
                return;
            }

            var tick = (Action)Tick;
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
        catch
        {
            // ignore
        }
    }

    private static void StopTimer()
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

    private static void Tick()
    {
        // 总开关与脚本循环都关时：只允许进行中的强制一轮跑完
        var forced = _forceRun || _pipelineRunning || _state != StIdle;
        if (!IsPipelineActive() && !forced)
        {
            return;
        }

        try
        {
            if (ShouldAbortScriptRound())
            {
                AbortScriptRound();
                if (!IsBattlePipelineOn())
                {
                    StopTimer();
                }

                return;
            }

            StepExtract();
        }
        catch
        {
            // ignore
        }
    }

    // ---------------- 状态机：切号 → 取数 → 满格提取 ----------------

    private static void StepExtract()
    {
        for (var hop = 0; hop < 16; hop++)
        {
            var before = _state;
            StepExtractOnce();
            if (_state == before || !CanPumpState(_state))
            {
                return;
            }
        }
    }

    /// <summary>不需要等回包的状态同一拍接着跑。发包后的等待状态停在这一拍。</summary>
    private static bool CanPumpState(int state)
    {
        return state == StIdle || state == StCollect || state == StCheckSlot
               || state == StAdvanceSlot || state == StNextUid || state == StRequestData
               || state == StExtract || state == StDone;
    }

    private static bool ShouldAbortScriptRound()
    {
        if (ScriptLoopEnabled || _state == StIdle)
        {
            return false;
        }

        return _roundExtractAll && !_thisRoundOnceAll && !_thisRoundDelete;
    }

    /// <summary>停掉正在跑的遍历，并切回开始时的角色。</summary>
    private static void AbortScriptRound()
    {
        if (!string.IsNullOrEmpty(_homeUid))
        {
            try
            {
                if (!IsSelectUid(_homeUid))
                {
                    SendSwitchChar(_homeUid);
                }
            }
            catch
            {
                // ignore
            }
        }

        _pipelineRunning = false;
        _forceRun = false;
        _pendingEvent = false;
        _state = StIdle;
        _uids = null;
        _switchTargetUid = null;
        _waitTicks = 0;
        _pauseLeft = 0;
        _roundExtractAll = false;
        _roundDelete = false;
        _thisRoundOnceAll = false;
        _thisRoundDelete = false;
        _onceExtractAll = false;
        _onceDeleteAll = false;
        _applyScriptItemRules = false;
        _slotAct = 0;
    }

    private static void StepExtractOnce()
    {
        switch (_state)
        {
            case StIdle:
            {
                var now = NowMs();
                var scriptDue = ScriptLoopEnabled
                                && _lastScanMs > 0
                                && now - _lastScanMs >= ScriptLoopIntervalMs;
                if (ScriptLoopEnabled)
                {
                    // 倒计时没到就清掉采集推送，避免没满 15 分钟又遍历一轮
                    if (!_forceRun && !scriptDue)
                    {
                        _pendingEvent = false;
                        return;
                    }
                }
                else
                {
                    var pipelineDue = IsBattlePipelineOn()
                                      && _uids == null
                                      && now - _lastScanMs >= ScanIntervalMs;
                    var due = _pendingEvent || _forceRun || pipelineDue;
                    if (!due)
                    {
                        return;
                    }

                    if (!_forceRun && now - _lastSendMs < ExtractCooldownMs)
                    {
                        return;
                    }
                }

                _forceRun = false;
                _pendingEvent = false;
                _applyScriptItemRules = ScriptLoopEnabled && !_onceExtractAll && !_onceDeleteAll;
                _thisRoundDelete = _onceDeleteAll;
                _roundDelete = _onceDeleteAll;
                _thisRoundOnceAll = _onceExtractAll;
                _roundExtractAll = ScriptLoopEnabled || _onceExtractAll || _onceDeleteAll;
                _onceExtractAll = false;
                _onceDeleteAll = false;
                _slotAct = 0;
                _deleteCount = 0;
                _bagCount = 0;
                _bankCount = 0;
                _pipelineRunning = true;
                _state = StCollect;
                return;
            }
            case StCollect:
            {
                _homeUid = GetSelectUid();
                _uids = CollectUids();
                _uidIndex = 0;
                _slotIndex = 0;
                _extractedCount = 0;
                _fullSlotCount = 0;
                if ((_uids == null || _uids.Count <= 1) && !MultiInfoHasOnline())
                {
                    SendFetchMultiInfo();
                    _waitTicks = 0;
                    _state = StWaitMulti;
                    return;
                }

                StartRoundFromUids();
                return;
            }
            case StWaitMulti:
            {
                _waitTicks++;
                if (_waitTicks < WaitMultiInfoTicks)
                {
                    return;
                }

                _uids = CollectUids();
                StartRoundFromUids();
                return;
            }
            case StWaitSwitch:
            {
                _waitTicks++;
                if (_waitTicks < MinWaitSwitchTicks)
                {
                    return;
                }

                if (_waitTicks >= WaitSwitchMaxTicks || IsSelectUid(_switchTargetUid))
                {
                    _state = _switchNextState;
                }

                return;
            }
            case StRequestData:
            {
                if (_uids == null || _uidIndex >= _uids.Count)
                {
                    BeginSwitchTo(_homeUid, StDone);
                    return;
                }

                var uid = _uids[_uidIndex];
                InvalidateAreaData(uid);
                SendAreaData(uid);
                _waitTicks = 0;
                _opRetryCount = 0;
                _slotIndex = 0;
                _state = StWaitData;
                return;
            }
            case StWaitData:
            {
                _waitTicks++;
                var uid = _uids[_uidIndex];
                if (_waitTicks >= MinWaitAfterSendTicks && ReadAreaData(uid) != null)
                {
                    _state = StCheckSlot;
                    return;
                }

                if (_waitTicks >= WaitTicksMax)
                {
                    if (RetryOrSkip(StNextUid))
                    {
                        return;
                    }

                    _state = StRequestData;
                }

                return;
            }
            case StCheckSlot:
            {
                if (_slotIndex >= SlotCount)
                {
                    _state = StNextUid;
                    return;
                }

                var uid = _uids[_uidIndex];
                var act = DecideSlotAct(uid, _slotIndex);
                if (act != 0)
                {
                    _slotAct = act;
                    _fullSlotCount++;
                    _attempt = 0;
                    _state = StExtract;
                    return;
                }

                _state = StAdvanceSlot;
                return;
            }
            case StExtract:
            {
                var uid = _uids[_uidIndex];
                var act = DecideSlotAct(uid, _slotIndex);
                if (act == 0)
                {
                    _state = StAdvanceSlot;
                    return;
                }

                _slotAct = act;
                _sentPile = ReadSlotPile(uid, _slotIndex);
                var sent = _roundDelete || act == SlotActDelete
                    ? SendDeleteItem(uid, _slotIndex)
                    : act == SlotActBag
                        ? SendTakeOutToBag(uid, _slotIndex, _sentPile)
                        : SendTakeOutToAccountBank(uid, _slotIndex, _sentPile);
                if (sent)
                {
                    _lastSendMs = NowMs();
                }

                // 注意：勿在此清零 _attempt，否则缺金币等失败会无限重试
                _waitTicks = 0;
                _state = StWaitExtract;
                return;
            }
            case StWaitExtract:
            {
                _waitTicks++;
                if (_waitTicks < MinWaitAfterSendTicks)
                {
                    return;
                }

                var uid = _uids[_uidIndex];
                var cur = ReadSlotPile(uid, _slotIndex);
                // 数据暂时读不到：继续等，勿当失败（切号/回包未到）
                if (cur < 0)
                {
                    if (_waitTicks >= WaitTicksMax)
                    {
                        // 超时仍无数据：重发提取，不计入「格失败」直到 attempt 用尽
                        _attempt++;
                        if (_attempt < MaxAttemptsPerSlot)
                        {
                            _state = StExtract;
                        }
                        else
                        {
                            OnScriptExtractSlotSkipped(uid, _slotIndex, "无回包");
                            _state = StAdvanceSlot;
                        }
                    }

                    return;
                }

                if (_roundExtractAll)
                {
                    if (cur <= 0)
                    {
                        NoteSlotCleared();
                        _state = StAdvanceSlot;
                        return;
                    }

                    if (_waitTicks >= WaitTicksMax || (cur >= 0 && cur < _sentPile))
                    {
                        _attempt++;
                        if (_attempt < MaxAttemptsPerSlot)
                        {
                            _state = StExtract;
                        }
                        else
                        {
                            OnScriptExtractSlotSkipped(uid, _slotIndex, "还有剩余");
                            _state = StAdvanceSlot;
                        }
                    }

                    return;
                }

                if (cur < FullPile)
                {
                    NoteSlotCleared();
                    _state = StAdvanceSlot;
                    return;
                }

                if (_waitTicks >= WaitTicksMax)
                {
                    _attempt++;
                    if (_attempt < MaxAttemptsPerSlot)
                    {
                        _state = StExtract;
                    }
                    else
                    {
                        // 本格多次仍满（缺金币/银行满等）：跳过该格，继续后面
                        OnScriptExtractSlotSkipped(uid, _slotIndex, "仍满格");
                        _state = StAdvanceSlot;
                    }
                }

                return;
            }
            case StPause:
            {
                if (_pauseLeft > 0)
                {
                    _pauseLeft--;
                    return;
                }

                _state = _resumeAfterPause;
                return;
            }
            case StAdvanceSlot:
            {
                _slotIndex++;
                if (_slotIndex >= SlotCount)
                {
                    _state = StNextUid;
                }
                else
                {
                    _state = StCheckSlot;
                }

                return;
            }
            case StNextUid:
            {
                _uidIndex++;
                if (_uids == null || _uidIndex >= _uids.Count)
                {
                    BeginSwitchTo(_homeUid, StDone);
                }
                else
                {
                    BeginSwitchTo(_uids[_uidIndex], StRequestData);
                }

                return;
            }
            case StDone:
            {
                _lastScanMs = NowMs();
                _pendingEvent = false;
                _pipelineRunning = false;
                _uids = null;
                _switchTargetUid = null;
                if (_extractedCount > 0)
                {
                    Tip(_thisRoundDelete
                        ? "一键采集删除：删除 " + _extractedCount + " 格"
                        : _thisRoundOnceAll
                        ? "一键采集提取：提取 " + _extractedCount + " 格到账号银行"
                        : _applyScriptItemRules
                            ? "提取采集物：删除 " + _deleteCount + " 格，身上 " + _bagCount
                              + " 格，银行 " + _bankCount + " 格"
                            : ScriptLoopEnabled
                            ? "提取采集物：本轮提取 " + _extractedCount + " 格到账号银行"
                            : "自动提取：本轮提取 " + _extractedCount + " 格到账号银行");
                }
                else if (ScriptLoopEnabled && !_thisRoundDelete)
                {
                    Tip("提取采集物：本轮没有可提取");
                }

                _thisRoundOnceAll = false;
                _thisRoundDelete = false;
                _roundDelete = false;
                _applyScriptItemRules = false;
                _slotAct = 0;

                _state = StIdle;
                if (!IsPipelineActive())
                {
                    StopTimer();
                }

                return;
            }
        }
    }

    /// <summary>单格多次仍提不出：跳过；连续多次才 Tip，不关开关。</summary>
    private static void OnScriptExtractSlotSkipped(string uid, int slotIndex, string reason)
    {
        _scriptExtractFailCount++;
        if (ScriptLoopEnabled && _scriptExtractFailCount >= ScriptLoopWarnFails)
        {
            Tip("提取采集物：已连续跳过 " + _scriptExtractFailCount
                + " 格（" + reason + "），检查金币/银行后继续");
            _scriptExtractFailCount = ScriptLoopWarnFails / 2;
        }
    }

    /// <summary>空转若干 tick 后再进 nextState（格间/号间延时）。</summary>
    private static void BeginPause(int ticks, int nextState)
    {
        if (ticks <= 0)
        {
            _state = nextState;
            return;
        }

        _pauseLeft = ticks;
        _resumeAfterPause = nextState;
        _state = StPause;
    }

    /// <summary>等待超时处理：未到重试上限返回 false（调用方回发送状态重发）；已到上限跳到 skipState。</summary>
    private static bool RetryOrSkip(int skipState)
    {
        if (_opRetryCount < MaxOpRetries)
        {
            _opRetryCount++;
            return false;
        }

        _opRetryCount = 0;
        _state = skipState;
        return true;
    }

    private static void StartRoundFromUids()
    {
        if (_uids == null || _uids.Count == 0)
        {
            var main = GetMainUid();
            if (!string.IsNullOrEmpty(main))
            {
                _uids = new List<string>();
                AddUidUnique(_uids, main);
            }
        }

        if (_uids == null || _uids.Count == 0)
        {
            _lastScanMs = NowMs();
            _pipelineRunning = false;
            _thisRoundOnceAll = false;
            _state = StIdle;
            return;
        }

        PutCurrentFirst(_uids, _homeUid);
        Tip("采集提取：遍历 " + _uids.Count + " 个角色");
        _uidIndex = 0;
        _slotIndex = 0;
        BeginSwitchTo(_uids[0], StRequestData);
    }

    /// <summary>切到目标角色后再进入 nextState。已是该角色则立刻继续。不发头像切换包。</summary>
    private static void BeginSwitchTo(string uid, int nextState)
    {
        _switchTargetUid = uid ?? "";
        _switchNextState = nextState;
        if (!string.IsNullOrEmpty(uid) && !IsSelectUid(uid))
        {
            SendSwitchChar(uid);
        }

        _state = nextState;
    }

    private static string GetMainUid()
    {
        return Convert.ToString(GetStaticMember("PlayerDataHolder", "MainPlayerUid") ?? "") ?? "";
    }

    private static string GetSelectUid()
    {
        var sel = Convert.ToString(GetStaticMember("PlayerDataHolder", "SelectPlayerUid") ?? "") ?? "";
        if (!string.IsNullOrEmpty(sel))
        {
            return sel;
        }

        return GetMainUid();
    }

    private static bool IsSelectUid(string uid)
    {
        if (string.IsNullOrEmpty(uid))
        {
            return false;
        }

        return uid == GetSelectUid();
    }

    private static void PutCurrentFirst(List<string> list, string current)
    {
        if (list == null || list.Count <= 1 || string.IsNullOrEmpty(current))
        {
            return;
        }

        var idx = -1;
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] == current)
            {
                idx = i;
                break;
            }
        }

        if (idx <= 0)
        {
            return;
        }

        list.RemoveAt(idx);
        list.Insert(0, current);
    }

    private static bool MultiInfoHasOnline()
    {
        try
        {
            var teamMgr = GetManagerInstance("TeamManager");
            var multi = GetMember(teamMgr, "MultiInfo");
            var players = multi != null ? GetMember(multi, "Players") as IList : null;
            if (players == null)
            {
                return false;
            }

            var n = 0;
            foreach (var p in players)
            {
                if (p == null)
                {
                    continue;
                }

                if (Convert.ToInt32(GetMember(p, "Online") ?? 0) >= 1)
                {
                    n++;
                    if (n >= 2)
                    {
                        return true;
                    }
                }
            }
        }
        catch
        {
            // ignore
        }

        return false;
    }

    /// <summary>只改采集用的 SelectPlayerUid，不发头像切换（切头像会刷图，护航地图上容易掉线）。</summary>
    private static bool SendSwitchChar(string uid)
    {
        try
        {
            if (string.IsNullOrEmpty(uid))
            {
                return false;
            }

            SetStaticMember("PlayerDataHolder", "SelectPlayerUid", uid);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void SendFetchMultiInfo()
    {
        try
        {
            SendMultiRaw("获取多控", "", false);
        }
        catch
        {
            // ignore
        }
    }

    private static bool SendMultiRaw(string type, string uid, bool refreshPos)
    {
        var teamMgr = GetManagerInstance("TeamManager");
        if (teamMgr == null)
        {
            return false;
        }

        var playerData = GetStaticMember("PlayerDataHolder", "playerData");
        var mapId = Convert.ToInt32(GetMember(playerData, "mapId") ?? 0);
        var floor = Convert.ToInt32(GetMember(playerData, "floor") ?? 0);
        var location = GetStaticMember("PlayerDataHolder", "location");
        var sendMulti = teamMgr.GetType().GetMethod("SendMulti");
        if (sendMulti == null)
        {
            return false;
        }

        sendMulti.Invoke(teamMgr, new object[] { type, mapId, floor, location, uid ?? "" });
        if (refreshPos)
        {
            SetMember(teamMgr, "IsRefreshPos", true);
        }

        return true;
    }

    // ---------------- 数据读取 / 发送 ----------------

    /// <summary>清掉该 uid 的采集缓存，强制等本次「获取数据」回包。</summary>
    private static void InvalidateAreaData(string uid)
    {
        try
        {
            if (string.IsNullOrEmpty(uid))
            {
                return;
            }

            var cm = GetManagerInstance("CollectionManager");
            var areaInfos = GetMember(cm, "AreaInfos") as IDictionary;
            if (areaInfos == null)
            {
                return;
            }

            if (areaInfos.Contains(uid))
            {
                areaInfos.Remove(uid);
            }
        }
        catch
        {
            // ignore
        }
    }

    private static object ReadAreaData(string uid)
    {
        try
        {
            var cm = GetManagerInstance("CollectionManager");
            if (cm == null)
            {
                return null;
            }

            var areaInfos = GetMember(cm, "AreaInfos") as IDictionary;
            if (areaInfos == null)
            {
                return null;
            }

            object area = null;
            try
            {
                area = areaInfos[uid];
            }
            catch
            {
                return null;
            }

            return area;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>读某角色某格最新 Pile；读取失败返回 -1。</summary>
    private static int ReadSlotPile(string uid, int slotIndex)
    {
        try
        {
            var area = ReadAreaData(uid);
            if (area == null)
            {
                return -1;
            }

            var have = GetMember(area, "Itemhave") as IEnumerable;
            if (have == null)
            {
                return -1;
            }

            var idx = 0;
            foreach (var item in have)
            {
                if (item != null && idx == slotIndex)
                {
                    return Convert.ToInt32(GetMember(item, "Pile") ?? 0);
                }

                idx++;
            }

            return -1;
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>对齐面板：SendArea("获取数据", uid) 请求该角色采集数据，让 AreaInfos 覆盖所有角色。</summary>
    private static void SendAreaData(string uid)
    {
        var cm = GetManagerInstance("CollectionManager");
        if (cm == null)
        {
            return;
        }

        var send = FindMethod(cm.GetType(), "SendArea",
            new[] { typeof(string), typeof(string), typeof(int), typeof(int), typeof(int), typeof(int) });
        if (send == null)
        {
            send = FindMethodByParams(cm.GetType(), "SendArea", 6);
        }

        if (send == null)
        {
            return;
        }

        send.Invoke(cm, new object[] { "获取数据", uid, 0, 0, -1, 0 });
    }

    /// <summary>0=跳过。脚本页名单优先于进仓库；其它轮次仍整格进账号仓库。</summary>
    private static int DecideSlotAct(string uid, int slotIndex)
    {
        var pile = ReadSlotPile(uid, slotIndex);
        if (pile < 0)
        {
            return 0;
        }

        var take = _roundExtractAll ? pile > 0 : pile >= FullPile;
        if (!take)
        {
            return 0;
        }

        if (_roundDelete)
        {
            return SlotActDelete;
        }

        if (!_applyScriptItemRules)
        {
            return SlotActBank;
        }

        var name = ReadSlotName(uid, slotIndex);
        if (NameListed(name, ScriptDeleteNames))
        {
            return SlotActDelete;
        }

        if (NameListed(name, ScriptBagNames))
        {
            return SlotActBag;
        }

        return SlotActBank;
    }

    private static void NoteSlotCleared()
    {
        _extractedCount++;
        _scriptExtractFailCount = 0;
        if (_slotAct == SlotActDelete)
        {
            _deleteCount++;
        }
        else if (_slotAct == SlotActBag)
        {
            _bagCount++;
        }
        else
        {
            _bankCount++;
        }
    }

    private static bool NameListed(string name, string[] names)
    {
        if (string.IsNullOrEmpty(name) || names == null)
        {
            return false;
        }

        for (var i = 0; i < names.Length; i++)
        {
            if (string.Equals(name, names[i], StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string ReadSlotName(string uid, int slotIndex)
    {
        try
        {
            var area = ReadAreaData(uid);
            if (area == null)
            {
                return "";
            }

            var have = GetMember(area, "Itemhave") as IEnumerable;
            if (have == null)
            {
                return "";
            }

            var idx = 0;
            foreach (var item in have)
            {
                if (item != null && idx == slotIndex)
                {
                    return (Convert.ToString(GetMember(item, "Name") ?? "") ?? "").Trim();
                }

                idx++;
            }

            return "";
        }
        catch
        {
            return "";
        }
    }

    /// <summary>对齐面板：SendArea("取出物品到账号仓库", uid, index+1, num) 提取到账号银行。</summary>
    private static bool SendTakeOutToAccountBank(string uid, int index, int pile)
    {
        var cm = GetManagerInstance("CollectionManager");
        if (cm == null)
        {
            return false;
        }

        var send = FindMethod(cm.GetType(), "SendArea",
            new[] { typeof(string), typeof(string), typeof(int), typeof(int), typeof(int), typeof(int) });
        if (send == null)
        {
            send = FindMethodByParams(cm.GetType(), "SendArea", 6);
        }

        if (send == null)
        {
            return false;
        }

        // 与 CollectionPanel.OnTakeItemCallback 一致：SendArea(type, uid, index+1, num, -1, 0)
        send.Invoke(cm, new object[] { "取出物品到账号仓库", uid, index + 1, pile, -1, 0 });
        return true;
    }

    /// <summary>对齐面板未勾仓库：SendArea("取出物品", uid, index+1, num) 提取到身上。</summary>
    private static bool SendTakeOutToBag(string uid, int index, int pile)
    {
        var cm = GetManagerInstance("CollectionManager");
        if (cm == null)
        {
            return false;
        }

        var send = FindMethod(cm.GetType(), "SendArea",
            new[] { typeof(string), typeof(string), typeof(int), typeof(int), typeof(int), typeof(int) });
        if (send == null)
        {
            send = FindMethodByParams(cm.GetType(), "SendArea", 6);
        }

        if (send == null)
        {
            return false;
        }

        send.Invoke(cm, new object[] { "取出物品", uid, index + 1, pile, -1, 0 });
        return true;
    }

    /// <summary>对齐面板删除：SendArea("删除物品", uid, index+1)。</summary>
    private static bool SendDeleteItem(string uid, int index)
    {
        var cm = GetManagerInstance("CollectionManager");
        if (cm == null)
        {
            return false;
        }

        var send = FindMethod(cm.GetType(), "SendArea",
            new[] { typeof(string), typeof(string), typeof(int), typeof(int), typeof(int), typeof(int) });
        if (send == null)
        {
            send = FindMethodByParams(cm.GetType(), "SendArea", 6);
        }

        if (send == null)
        {
            return false;
        }

        send.Invoke(cm, new object[] { "删除物品", uid, index + 1, 0, -1, 0 });
        return true;
    }

    // ---------------- 角色收集（同日常 CollectUids） ----------------

    private static List<string> CollectUids()
    {
        var result = new List<string>();

        // 1) 五开 MultiInfo：Online>=1 的本账号角色
        try
        {
            var teamMgr = GetManagerInstance("TeamManager");
            var multi = GetMember(teamMgr, "MultiInfo");
            var players = multi != null ? GetMember(multi, "Players") as IList : null;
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
                    // 五开命中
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
                        // 队伍命中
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

    // ---------------- 事件钩子 ----------------

    private static void TryHookAreaEvent()
    {
        if (_areaHooked)
        {
            return;
        }

        try
        {
            var cm = GetManagerInstance("CollectionManager");
            if (cm == null)
            {
                return;
            }

            var evt = GetMember(cm, "OnEvent");
            if (evt == null)
            {
                return;
            }

            var add = FindMethod(evt.GetType(), "Add", new[] { typeof(Action<object>) });
            if (add == null)
            {
                return;
            }

            _onAreaEvent = OnAreaEvent;
            add.Invoke(evt, new object[] { _onAreaEvent });
            _areaHooked = true;
        }
        catch
        {
            // 钩失败：后台 10 分钟兜底仍会检查
        }
    }

    private static void OnAreaEvent(object obj)
    {
        if (!IsPipelineActive())
        {
            return;
        }

        // 本轮跑着时忽略推送，避免提取回包连环开下一轮导致卡顿
        if (_pipelineRunning || _state != StIdle)
        {
            return;
        }

        // 脚本页循环只认 15 分钟。采集推送提前开一轮，标题倒计时还没到就会开始遍历。
        if (ScriptLoopEnabled)
        {
            return;
        }

        _pendingEvent = true;
    }

    // ---------------- 反射辅助 ----------------

    private static long NowMs()
    {
        try
        {
            return DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond;
        }
        catch
        {
            return 0;
        }
    }

    private static void Tip(string msg)
    {
        try
        {
            if (string.IsNullOrEmpty(msg))
            {
                return;
            }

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

    private static void SetPipelineEnabledAllCopies(bool enabled)
    {
        PipelineEnabled = enabled;
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = null;
                try
                {
                    t = asm.GetType(TypeName, false, false);
                }
                catch
                {
                    continue;
                }

                if (t == null || t == typeof(SeqChapterAreaExtract))
                {
                    continue;
                }

                var f = t.GetField(
                    "PipelineEnabled",
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
                if (f != null && f.FieldType == typeof(bool))
                {
                    f.SetValue(null, enabled);
                }
            }
        }
        catch
        {
            // ignore
        }
    }

    private static bool ReadPipelineEnabledFromAnyCopy()
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = null;
                try
                {
                    t = asm.GetType(TypeName, false, false);
                }
                catch
                {
                    continue;
                }

                if (t == null || t == typeof(SeqChapterAreaExtract))
                {
                    continue;
                }

                var f = t.GetField(
                    "PipelineEnabled",
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
                if (f != null && f.FieldType == typeof(bool) && Convert.ToBoolean(f.GetValue(null)))
                {
                    PipelineEnabled = true;
                    return true;
                }
            }
        }
        catch
        {
            // ignore
        }

        return false;
    }

    private static object GetManagerInstance(string managerName)
    {
        try
        {
            var inner = FindType(managerName);
            if (inner == null)
            {
                return null;
            }

            var managerType = FindType("Manager`1");
            if (managerType == null)
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try
                    {
                        foreach (var t in asm.GetTypes())
                        {
                            if (t.Name == "Manager`1" && t.IsGenericTypeDefinition)
                            {
                                managerType = t;
                                break;
                            }
                        }
                    }
                    catch
                    {
                        // ignore
                    }

                    if (managerType != null)
                    {
                        break;
                    }
                }
            }

            if (managerType == null)
            {
                return null;
            }

            var closed = managerType.MakeGenericType(inner);
            var prop = closed.GetProperty(
                "Instance",
                BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
            var inst = prop?.GetValue(null, null);
            if (inst != null)
            {
                return inst;
            }

            var field = closed.GetField(
                "Instance",
                BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
            return field?.GetValue(null);
        }
        catch
        {
            return null;
        }
    }

    private static Type FindType(string name)
    {
        try
        {
            var hotfixAsm = FindHotfixAssembly();
            if (hotfixAsm != null)
            {
                var t = hotfixAsm.GetType(name, false, false)
                        ?? hotfixAsm.GetType("Hotfix." + name, false, false);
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
            return Type.GetType(name, false)
                   ?? Type.GetType(name + ", hotfix", false)
                   ?? Type.GetType("Hotfix." + name + ", hotfix", false);
        }
        catch
        {
            return null;
        }
    }

    private static Type FindLoadedType(string name)
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                var t = asm.GetType(name, false, false);
                if (t != null)
                {
                    return t;
                }
            }
            catch
            {
                // ignore
            }
        }

        return null;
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
            return p.GetValue(obj);
        }

        var f = t.GetField(
            name,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return f?.GetValue(obj);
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

    private static void SetStaticMember(string typeName, string name, object value)
    {
        var t = FindType(typeName);
        if (t == null)
        {
            return;
        }

        var p = t.GetProperty(
            name,
            BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);
        if (p != null && p.CanWrite)
        {
            p.SetValue(null, value, null);
            return;
        }

        var f = t.GetField(
            name,
            BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);
        f?.SetValue(null, value);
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

    private static MethodInfo FindMethod(Type type, string name, Type[] parameters)
    {
        return type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, parameters, null);
    }

    private static MethodInfo FindMethodByParams(Type type, string name, int paramCount)
    {
        foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
        {
            if (m.Name == name && m.GetParameters().Length == paramCount)
            {
                return m;
            }
        }

        return null;
    }
}
