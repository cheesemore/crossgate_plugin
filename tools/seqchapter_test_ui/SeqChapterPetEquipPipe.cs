using System;
using System.Collections;
using System.Collections.Generic;

/// <summary>
/// 中控「宠装传递合成」。只在队长窗口跑。
/// 队员背包里的宠装经超银交给队长，队长按设置页最高级合成。
/// 从低级到高级：能放下就继续传这一级；包满或这一级传完就合成。
/// 合成会把 3 件变成 1 件，腾出空位后再传下一批。
/// 队员背包已无宠装且队长凑不齐 3 件同部位同级：成功。
/// 队长包满，且这一轮合成没有腾出空位：失败。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const int PipePhaseOpen = 1;
    private const int PipePhaseWaitBank = 2;
    private const int PipePhaseDecide = 3;
    private const int PipePhaseWaitStore = 4;
    private const int PipePhaseWaitTake = 5;
    private const int PipePhaseWaitCompose = 6;
    private const int PipePhasePersonalWait = 7;
    private const int PipePhasePersonalPut = 8;
    private const int PipeStoreMinLevel = 3;
    private const int PipeMaxTries = 3;
    private const long PipeBankWaitMs = 8000;
    private const long PipeStepWaitMs = 1200;

    private static bool _petPipeActive;
    private static bool _petPipeFromControl;
    private static int _petPipePhase;
    private static int _petPipeMaxLevel = 4;
    private static long _petPipeSinceMs;
    private static string _petPipeNote = "";
    private static int _petPipeMoved;
    private static int _petPipeMade;
    private static int _petPipeTries;
    private static string _petPipeWorkUid = "";
    private static int _petPipeBagIndex = -1;
    private static int _petPipeItemId;
    private static int _petPipeBankIndex = -1;
    private static int _petPipeExpectPile;
    private static bool _petPipeBecauseFull;
    private static int _petPipeEmptyBefore;
    private static int _petPipePendPart;
    private static int _petPipePendMatLevel;
    private static int _petPipePendItemId;
    private static int _petPipePendMatCount;
    private static int _petPipePendProductCount;
    private static int _petPipeRecheck;
    private static int[] _petPipePendIndexes;
    private static readonly HashSet<string> _petPipeSkip = new HashSet<string>();
    private static bool _petPipeStoreHigh;
    private static bool _petPipeStoreEntered;
    private static int _petPipeStored;

    public static string TryStartPetEquipPipeFromControl(bool storeHigh)
    {
        if (_petPipeActive)
        {
            SetControlResult(false, "宠装传递合成已在运行");
            return "宠装传递合成已在运行";
        }

        if (_petComposeActive || _enchantStoneActive || _gem6Active || _openBookActive || _namedItemActive
            || _itemDistActive)
        {
            SetControlResult(false, "宠装传递合成 请先停其它脚本");
            return "请先停其它脚本";
        }

        if (!IsLocalCaptain())
        {
            SetControlResult(false, "宠装传递合成 请在队长客户端运行");
            return "请在队长客户端运行";
        }

        var cap = GetCaptainUid();
        if (string.IsNullOrEmpty(cap))
        {
            SetControlResult(false, "宠装传递合成 无队长");
            return "无队长";
        }

        ReadPetComposeMaxLevel();
        EnsurePetEquipItemIds();
        _petPipeMaxLevel = _petComposeMaxLevel;
        if (_petPipeMaxLevel < 2)
        {
            _petPipeMaxLevel = 2;
        }

        if (_petPipeMaxLevel > 5)
        {
            _petPipeMaxLevel = 5;
        }

        _petPipeActive = true;
        _petPipeFromControl = true;
        _petPipePhase = PipePhaseOpen;
        _petPipeSinceMs = NowMs();
        _petPipeNote = "开超银";
        _petPipeMoved = 0;
        _petPipeMade = 0;
        _petPipeTries = 0;
        _petPipeWorkUid = "";
        _petPipeBagIndex = -1;
        _petPipeItemId = 0;
        _petPipeBankIndex = -1;
        _petPipeExpectPile = 0;
        _petPipeBecauseFull = false;
        _petPipeStoreHigh = storeHigh;
        _petPipeStoreEntered = false;
        _petPipeStored = 0;
        _petPipePendIndexes = null;
        _petPipeSkip.Clear();
        Tip("宠装传递合成：开始，做到" + PetComposeLevelWords[_petPipeMaxLevel] + "级"
            + (storeHigh ? "，完成后存3级及以上" : ""));
        WriteLog("pet-pipe start max=" + _petPipeMaxLevel + " cap尾" + TailUid(cap));
        SetControlResult(false, "进行中 宠装传递合成");
        return "已启动";
    }

    private static void TickPetEquipPipe()
    {
        if (!_petPipeActive)
        {
            return;
        }

        try
        {
            if (IsInBattleNow())
            {
                _petPipeNote = "战斗中，等出战";
                return;
            }

            var cap = GetCaptainUid();
            if (string.IsNullOrEmpty(cap))
            {
                StopPetEquipPipe("无队长");
                return;
            }

            var now = NowMs();
            switch (_petPipePhase)
            {
                case PipePhaseOpen:
                    ClearAccountBankItemCache();
                    TryOpenRemoteAccountItemBank(cap);
                    _petPipePhase = PipePhaseWaitBank;
                    _petPipeSinceMs = now;
                    _petPipeNote = "等超银回包";
                    break;
                case PipePhaseWaitBank:
                    TickPetPipeWaitBank(cap, now);
                    break;
                case PipePhaseDecide:
                    TickPetPipeDecide(cap, now);
                    break;
                case PipePhaseWaitStore:
                    TickPetPipeWaitStore(cap, now);
                    break;
                case PipePhaseWaitTake:
                    TickPetPipeWaitTake(cap, now);
                    break;
                case PipePhaseWaitCompose:
                    TickPetPipeWaitCompose(now);
                    break;
                case PipePhasePersonalWait:
                    TickPetPipePersonalWait(cap, now);
                    break;
                case PipePhasePersonalPut:
                    TickPetPipePersonalPut(cap, now);
                    break;
                default:
                    StopPetEquipPipe("未知阶段");
                    break;
            }
        }
        catch (Exception ex)
        {
            WriteLog("TickPetEquipPipe EX " + RootMessage(ex));
            StopPetEquipPipe("异常: " + RootMessage(ex));
        }
    }

    private static void StopPetEquipPipe(string reason)
    {
        var fromControl = _petPipeFromControl;
        _petPipeFromControl = false;
        _petPipeActive = false;
        var text = reason ?? "已停止";
        _petPipeNote = text;
        Tip("宠装传递合成：" + text);
        WriteLog("pet-pipe stop " + text + " moved=" + _petPipeMoved + " made=" + _petPipeMade);
        if (fromControl)
        {
            var ok = text.StartsWith("完成", StringComparison.Ordinal);
            SetControlResult(ok, "宠装传递合成 " + text);
        }
    }

    private static void TickPetPipeWaitBank(string cap, long now)
    {
        IList update;
        if (TryGetAccountBankUpdateItems(out update))
        {
            _petPipePhase = PipePhaseDecide;
            _petPipeSinceMs = now;
            _petPipeNote = "整理中";
            return;
        }

        if (now - _petPipeSinceMs > PipeBankWaitMs)
        {
            StopPetEquipPipe("超银回包超时");
            return;
        }

        if ((now - _petPipeSinceMs) >= 1500
            && ((now - _petPipeSinceMs) / 1500) != ((now - _petPipeSinceMs - 50) / 1500))
        {
            TryOpenRemoteAccountItemBank(cap);
        }

        _petPipeNote = "等超银回包 " + ((now - _petPipeSinceMs) / 1000) + "s";
    }

    private static void TickPetPipeDecide(string cap, long now)
    {
        IList update;
        if (!TryGetAccountBankUpdateItems(out update))
        {
            ClearAccountBankItemCache();
            TryOpenRemoteAccountItemBank(cap);
            _petPipePhase = PipePhaseWaitBank;
            _petPipeSinceMs = now;
            _petPipeNote = "超银缓存失效，重开";
            return;
        }

        var empty = CountBagEmptySlots(cap);
        int bankIndex;
        int bankPile;
        int bankItemId;
        var bankHas = TryFindBankPetEquip(update, 0, out bankIndex, out bankPile, out bankItemId);
        var memberLevel = LowestMemberPetEquipLevel(cap);
        int matLevel;
        int part;
        int itemId;
        int[] indexes;
        var canCompose = TryFindPipeMats(cap, 0, true, out matLevel, out part, out itemId, out indexes);

        if (memberLevel == 0 && !bankHas && !canCompose)
        {
            PetPipeOnComposeDone(cap, "");
            return;
        }

        if (empty <= 0)
        {
            if (canCompose && TryFindPipeMats(cap, 0, false, out matLevel, out part, out itemId, out indexes))
            {
                SendPipeCompose(cap, matLevel, part, itemId, indexes, true);
                return;
            }

            StopPetEquipPipe("队长背包满了，合成没有腾出空位");
            return;
        }

        if (bankHas)
        {
            SendPipeTake(cap, bankIndex, bankPile, 1);
            return;
        }

        if (!AccountBankHasEmptySlot(update))
        {
            StopPetEquipPipe("超银没有空位");
            return;
        }

        if (canCompose && matLevel > 0 && (memberLevel == 0 || matLevel < memberLevel))
        {
            if (TryFindPipeMats(cap, matLevel, false, out matLevel, out part, out itemId, out indexes))
            {
                SendPipeCompose(cap, matLevel, part, itemId, indexes, false);
                return;
            }
        }

        if (memberLevel > 0)
        {
            string uid;
            int bagIndex;
            int pile;
            int foundId;
            if (!TryFindMemberPetEquip(cap, memberLevel, out uid, out bagIndex, out pile, out foundId))
            {
                _petPipeNote = "这一级刚传完，再看";
                return;
            }

            SendPipeStore(uid, bagIndex, foundId, 1);
            return;
        }

        if (canCompose && TryFindPipeMats(cap, 0, false, out matLevel, out part, out itemId, out indexes))
        {
            SendPipeCompose(cap, matLevel, part, itemId, indexes, false);
            return;
        }

        PetPipeOnComposeDone(cap, "");
    }

    private static void PetPipeOnComposeDone(string cap, string tail)
    {
        if (_petPipeStoreHigh && !_petPipeStoreEntered)
        {
            _petPipeStoreEntered = true;
            int index;
            int itemId;
            if (TryFindCaptainPetAtLeast(cap, PipeStoreMinLevel, out index, out itemId))
            {
                ClearPersonalBankItemCache(cap);
                TryOpenRemotePersonalItemBank(cap);
                _petPipePhase = PipePhasePersonalWait;
                _petPipeSinceMs = NowMs();
                _petPipeTries = 0;
                _petPipeBagIndex = -1;
                _petPipeItemId = 0;
                _petPipeNote = "合成完，存3级及以上到仓库";
                WriteLog("pet-pipe personal store begin");
                return;
            }

            tail = "。没有3级及以上";
        }

        TryDismissItemBankAfterStore(cap);
        StopPetEquipPipe("完成，队员已无宠装，队长无可合成。已传" + _petPipeMoved
                         + " 已合成" + _petPipeMade + (tail ?? ""));
    }

    private static void TickPetPipePersonalWait(string cap, long now)
    {
        IList update;
        if (!TryGetPersonalBankUpdateItems(cap, out update))
        {
            if (now - _petPipeSinceMs > PipeBankWaitMs)
            {
                PetPipeOnComposeDone(cap, "。仓库没打开，留在背包");
                return;
            }

            if ((now - _petPipeSinceMs) >= 1500
                && ((now - _petPipeSinceMs) / 1500) != ((now - _petPipeSinceMs - 50) / 1500))
            {
                TryOpenRemotePersonalItemBank(cap);
            }

            _petPipeNote = "等仓库 " + ((now - _petPipeSinceMs) / 1000) + "s";
            return;
        }

        int index;
        int itemId;
        if (!TryFindCaptainPetAtLeast(cap, PipeStoreMinLevel, out index, out itemId))
        {
            PetPipeOnComposeDone(cap, "。已存仓库" + _petPipeStored);
            return;
        }

        if (!PersonalItemBankHasRoom(cap, update))
        {
            PetPipeOnComposeDone(cap, "。仓库已满，余下留在背包。已存" + _petPipeStored);
            return;
        }

        SendPipePersonalPut(cap, index, itemId, 1);
    }

    private static void SendPipePersonalPut(string cap, int bagIndex, int itemId, int tryNo)
    {
        if (tryNo < 1)
        {
            tryNo = 1;
        }

        TryOpenRemotePersonalItemBank(cap);
        if (!TrySendPersonalBankPutItems(cap, new List<int> { bagIndex }))
        {
            PetPipeOnComposeDone(cap, "。存不下，余下留在背包。已存" + _petPipeStored);
            return;
        }

        _petPipeBagIndex = bagIndex;
        _petPipeItemId = itemId;
        _petPipeTries = tryNo;
        _petPipePhase = PipePhasePersonalPut;
        _petPipeSinceMs = NowMs();
        _petPipeNote = "存仓库" + PipeLevelName(itemId) + " 第" + tryNo + "次";
        WriteLog("pet-pipe personal put idx=" + bagIndex + " id=" + itemId + " try=" + tryNo);
    }

    private static void TickPetPipePersonalPut(string cap, long now)
    {
        if (!PipeBagStillHas(cap, _petPipeBagIndex, _petPipeItemId))
        {
            _petPipeStored++;
            _petPipeTries = 0;
            _petPipeBagIndex = -1;
            ClearPersonalBankItemCache(cap);
            TryOpenRemotePersonalItemBank(cap);
            _petPipePhase = PipePhasePersonalWait;
            _petPipeSinceMs = now;
            _petPipeNote = "已存仓库" + _petPipeStored;
            WriteLog("pet-pipe personal stored " + _petPipeStored);
            return;
        }

        if (now - _petPipeSinceMs < PipeStepWaitMs)
        {
            return;
        }

        if (_petPipeTries >= PipeMaxTries)
        {
            PetPipeOnComposeDone(cap, "。存不下，余下留在背包。已存" + _petPipeStored);
            return;
        }

        SendPipePersonalPut(cap, _petPipeBagIndex, _petPipeItemId, _petPipeTries + 1);
    }

    private static bool TryFindCaptainPetAtLeast(string cap, int minLevel, out int index, out int itemId)
    {
        index = -1;
        itemId = 0;
        var items = GetItemDatasFromUid(cap);
        if (items == null)
        {
            return false;
        }

        for (var i = PetComposeBagStart; i < items.Count; i++)
        {
            int level;
            int id;
            int grid;
            if (!TryReadPetEquipSlot(items[i], i, out level, out id, out grid))
            {
                continue;
            }

            if (level < minLevel)
            {
                continue;
            }

            index = grid;
            itemId = id;
            return true;
        }

        return false;
    }

    private static bool PersonalItemBankHasRoom(string uid, IList update)
    {
        if (update == null)
        {
            return false;
        }

        if (update.Count == 0)
        {
            return true;
        }

        var occupied = 0;
        var sawEmpty = false;
        for (var i = 0; i < update.Count; i++)
        {
            var row = update[i];
            if (row == null)
            {
                sawEmpty = true;
                continue;
            }

            var id = Convert.ToInt32(GetMember(row, "Itemid") ?? GetProp(row, "Itemid") ?? 0);
            if (id > 0)
            {
                occupied++;
            }
            else
            {
                sawEmpty = true;
            }
        }

        if (sawEmpty)
        {
            return true;
        }

        var cap = ReadPersonalItemBankCapacity(uid);
        return cap > 0 && occupied < cap;
    }

    private static int ReadPersonalItemBankCapacity(string uid)
    {
        try
        {
            var dict = TryGetPersonalBankTypeDict(uid);
            if (dict == null || !dict.Contains("更新道具"))
            {
                return 0;
            }

            var sc = dict["更新道具"];
            var names = new[] { "GridNum", "gridNum", "AitemSize", "aitemSize" };
            for (var i = 0; i < names.Length; i++)
            {
                var v = Convert.ToInt32(GetMember(sc, names[i]) ?? GetProp(sc, names[i]) ?? 0);
                if (v > 0)
                {
                    return v;
                }
            }
        }
        catch
        {
            // ignore
        }

        return 0;
    }

    private static void SendPipeStore(string uid, int bagIndex, int itemId, int tryNo)
    {
        if (tryNo < 1)
        {
            tryNo = 1;
        }

        TryOpenRemoteAccountItemBank(uid);
        if (!TrySendAccountBankPutItems(uid, new List<int> { bagIndex }))
        {
            StopPetEquipPipe("存入发包失败");
            return;
        }

        _petPipeWorkUid = uid ?? "";
        _petPipeBagIndex = bagIndex;
        _petPipeItemId = itemId;
        _petPipeTries = tryNo;
        _petPipeBankIndex = -1;
        _petPipePhase = PipePhaseWaitStore;
        _petPipeSinceMs = NowMs();
        _petPipeNote = "队员存" + PipeLevelName(itemId) + " 第" + tryNo + "次";
        WriteLog("pet-pipe store uid尾" + TailUid(uid) + " idx=" + bagIndex
                 + " id=" + itemId + " try=" + tryNo);
    }

    private static void TickPetPipeWaitStore(string cap, long now)
    {
        if (!PipeBagStillHas(_petPipeWorkUid, _petPipeBagIndex, _petPipeItemId))
        {
            _petPipeTries = 0;
            ClearAccountBankItemCache();
            TryOpenRemoteAccountItemBank(cap);
            _petPipeBankIndex = -1;
            _petPipePhase = PipePhaseWaitTake;
            _petPipeSinceMs = now;
            _petPipeNote = "已存，队长取";
            return;
        }

        if (now - _petPipeSinceMs < PipeStepWaitMs)
        {
            return;
        }

        if (_petPipeTries >= PipeMaxTries)
        {
            StopPetEquipPipe("存入失败超过" + PipeMaxTries + "次");
            return;
        }

        SendPipeStore(_petPipeWorkUid, _petPipeBagIndex, _petPipeItemId, _petPipeTries + 1);
    }

    private static void SendPipeTake(string cap, int bankIndex, int pile, int tryNo)
    {
        if (pile < 1)
        {
            pile = 1;
        }

        if (tryNo < 1)
        {
            tryNo = 1;
        }

        if (CountBagEmptySlots(cap) <= 0)
        {
            _petPipePhase = PipePhaseDecide;
            _petPipeNote = "队长包满，先合成";
            return;
        }

        TryOpenRemoteAccountItemBank(cap);
        if (!TrySendAccountBankTakeNum(cap, bankIndex, pile))
        {
            StopPetEquipPipe("取出发包失败");
            return;
        }

        _petPipeBankIndex = bankIndex;
        _petPipeExpectPile = pile;
        _petPipeTries = tryNo;
        _petPipePhase = PipePhaseWaitTake;
        _petPipeSinceMs = NowMs();
        _petPipeNote = "队长取仓格" + bankIndex + "×" + pile;
        WriteLog("pet-pipe take idx=" + bankIndex + " pile=" + pile + " try=" + tryNo);
    }

    private static void TickPetPipeWaitTake(string cap, long now)
    {
        IList update;
        if (!TryGetAccountBankUpdateItems(out update))
        {
            if (now - _petPipeSinceMs > PipeBankWaitMs)
            {
                TryOpenRemoteAccountItemBank(cap);
                _petPipeSinceMs = now;
                _petPipeNote = "等超银刷新再取";
            }

            return;
        }

        if (_petPipeBankIndex < 0)
        {
            int bankIndex;
            int pile;
            int itemId;
            if (!TryFindBankPetEquip(update, _petPipeItemId, out bankIndex, out pile, out itemId))
            {
                if (now - _petPipeSinceMs > PipeBankWaitMs)
                {
                    _petPipePhase = PipePhaseDecide;
                    _petPipeNote = "仓里还没看到这件，再看";
                }

                return;
            }

            SendPipeTake(cap, bankIndex, pile, 1);
            return;
        }

        if (!PipeBankIndexStillHas(update, _petPipeBankIndex))
        {
            _petPipeMoved++;
            _petPipeBankIndex = -1;
            _petPipeTries = 0;
            _petPipeItemId = 0;
            _petPipePhase = PipePhaseDecide;
            _petPipeNote = "已取，累计" + _petPipeMoved;
            WriteLog("pet-pipe taken total=" + _petPipeMoved);
            return;
        }

        if (now - _petPipeSinceMs < PipeStepWaitMs)
        {
            return;
        }

        if (_petPipeTries >= PipeMaxTries)
        {
            if (CountBagEmptySlots(cap) <= 0)
            {
                _petPipePhase = PipePhaseDecide;
                _petPipeBecauseFull = true;
                _petPipeNote = "取不进去，先合成";
                return;
            }

            StopPetEquipPipe("取出失败超过" + PipeMaxTries + "次");
            return;
        }

        SendPipeTake(cap, _petPipeBankIndex, _petPipeExpectPile, _petPipeTries + 1);
    }

    private static void SendPipeCompose(
        string cap, int matLevel, int part, int itemId, int[] indexes, bool becauseFull)
    {
        if (!SendPetEquipCompose(cap, matLevel, part, indexes))
        {
            StopPetEquipPipe("合成发包失败");
            return;
        }

        _petPipeBecauseFull = becauseFull;
        _petPipeEmptyBefore = CountBagEmptySlots(cap);
        _petPipePendPart = part;
        _petPipePendMatLevel = matLevel;
        _petPipePendItemId = itemId;
        _petPipePendIndexes = indexes;
        _petPipeRecheck = 0;
        _petPipePendMatCount = CountPetComposeStacks(cap, itemId, matLevel);
        _petPipePendProductCount = CountPetComposeStacks(
            cap, PetEquipItemId(part, matLevel + 1), matLevel + 1);
        _petPipePhase = PipePhaseWaitCompose;
        _petPipeSinceMs = NowMs() + PetComposeCheckMs;
        _petPipeNote = "合成" + PetComposePartNames[part - 1]
                       + PetComposeLevelWords[matLevel + 1] + "级";
        WriteLog("pet-pipe compose mat=" + matLevel + " part=" + part
                 + " full=" + becauseFull + " empty=" + _petPipeEmptyBefore);
    }

    private static void TickPetPipeWaitCompose(long now)
    {
        if (now < _petPipeSinceMs)
        {
            _petPipeNote = "等合成结果";
            return;
        }

        var cap = GetCaptainUid();
        var targetLevel = _petPipePendMatLevel + 1;
        var matNow = CountPetComposeStacks(cap, _petPipePendItemId, _petPipePendMatLevel);
        var prodNow = CountPetComposeStacks(
            cap, PetEquipItemId(_petPipePendPart, targetLevel), targetLevel);
        if ((matNow < 0 || matNow >= _petPipePendMatCount) && _petPipeRecheck < 3)
        {
            _petPipeRecheck++;
            _petPipeSinceMs = now + PetComposeCheckMs;
            _petPipeNote = "等背包刷新";
            return;
        }

        if (matNow >= 0 && matNow < _petPipePendMatCount)
        {
            var gained = prodNow - _petPipePendProductCount;
            if (gained < 0)
            {
                gained = 0;
            }

            _petPipeMade += gained;
            _petPipeSkip.Clear();
            _petPipeBecauseFull = false;
            _petPipePhase = PipePhaseDecide;
            _petPipeNote = "已合成，累计" + _petPipeMade + "，空位"
                           + CountBagEmptySlots(cap);
            WriteLog("pet-pipe compose ok made=" + _petPipeMade
                     + " empty " + _petPipeEmptyBefore + "->" + CountBagEmptySlots(cap));
            return;
        }

        if (_petPipePendIndexes != null)
        {
            for (var i = 0; i < _petPipePendIndexes.Length; i++)
            {
                _petPipeSkip.Add(PipeSkipKey(cap, _petPipePendMatLevel, _petPipePendIndexes[i]));
            }
        }

        var emptyNow = CountBagEmptySlots(cap);
        int ignoredLevel;
        int ignoredPart;
        int ignoredId;
        int[] ignoredIndexes;
        var more = TryFindPipeMats(cap, 0, false, out ignoredLevel, out ignoredPart, out ignoredId, out ignoredIndexes);
        if (_petPipeBecauseFull && emptyNow <= _petPipeEmptyBefore && !more)
        {
            StopPetEquipPipe("队长背包满了，合成没有腾出空位");
            return;
        }

        _petPipePhase = PipePhaseDecide;
        _petPipeNote = "这组没合成，换一组";
        WriteLog("pet-pipe compose skip");
    }

    private static int LowestMemberPetEquipLevel(string cap)
    {
        var best = 0;
        var uids = CollectTeamOrMultiUids();
        if (uids == null)
        {
            return 0;
        }

        for (var i = 0; i < uids.Count; i++)
        {
            var uid = uids[i];
            if (string.IsNullOrEmpty(uid) || string.Equals(uid, cap, StringComparison.Ordinal))
            {
                continue;
            }

            var items = GetItemDatasFromUid(uid);
            if (items == null)
            {
                continue;
            }

            for (var g = PetComposeBagStart; g < items.Count; g++)
            {
                int level;
                int itemId;
                int index;
                if (!TryReadPetEquipSlot(items[g], g, out level, out itemId, out index))
                {
                    continue;
                }

                if (best == 0 || level < best)
                {
                    best = level;
                }
            }
        }

        return best;
    }

    private static bool TryFindMemberPetEquip(
        string cap, int level, out string uid, out int bagIndex, out int pile, out int itemId)
    {
        uid = null;
        bagIndex = -1;
        pile = 0;
        itemId = 0;
        var uids = CollectTeamOrMultiUids();
        if (uids == null)
        {
            return false;
        }

        for (var i = 0; i < uids.Count; i++)
        {
            var who = uids[i];
            if (string.IsNullOrEmpty(who) || string.Equals(who, cap, StringComparison.Ordinal))
            {
                continue;
            }

            var items = GetItemDatasFromUid(who);
            if (items == null)
            {
                continue;
            }

            for (var g = PetComposeBagStart; g < items.Count; g++)
            {
                int lv;
                int id;
                int index;
                if (!TryReadPetEquipSlot(items[g], g, out lv, out id, out index) || lv != level)
                {
                    continue;
                }

                var data = GetMember(items[g], "data") ?? GetProp(items[g], "data");
                var n = Convert.ToInt32(GetMember(data, "Pile") ?? GetProp(data, "Pile") ?? 1);
                if (n < 1)
                {
                    n = 1;
                }

                uid = who;
                bagIndex = index;
                pile = n;
                itemId = id;
                return true;
            }
        }

        return false;
    }

    private static bool TryReadPetEquipSlot(object item, int listIndex, out int level, out int itemId, out int index)
    {
        level = 0;
        itemId = 0;
        index = -1;
        if (item == null || Convert.ToInt32(GetMember(item, "useFlag") ?? 0) != 1)
        {
            return false;
        }

        var data = GetMember(item, "data") ?? GetProp(item, "data");
        if (data == null)
        {
            return false;
        }

        var id = Convert.ToInt32(GetMember(data, "Id") ?? GetProp(data, "Id") ?? 0);
        if (!TryPetEquipLevel(id, data, out level))
        {
            return false;
        }

        itemId = id;
        index = Convert.ToInt32(GetMember(data, "Index") ?? GetProp(data, "Index") ?? listIndex);
        return index >= 0;
    }

    private static bool TryPetEquipLevel(int itemId, object data, out int level)
    {
        level = 0;
        if (itemId <= 0)
        {
            return false;
        }

        for (var lv = 1; lv <= 5; lv++)
        {
            for (var part = 1; part <= PetComposePartCount; part++)
            {
                if (itemId == PetEquipItemId(part, lv))
                {
                    level = lv;
                    if (data != null)
                    {
                        var attr = GetMember(data, "PetEquipAttr") ?? GetProp(data, "PetEquipAttr");
                        if (attr != null)
                        {
                            var attrLv = Convert.ToInt32(GetMember(attr, "Level") ?? GetProp(attr, "Level") ?? 0);
                            if (attrLv > 0)
                            {
                                level = attrLv;
                            }
                        }
                    }

                    return level >= 1 && level <= 5;
                }
            }
        }

        return false;
    }

    private static bool TryFindPipeMats(
        string uid, int onlyLevel, bool ignoreSkip, out int matLevel, out int part, out int itemId, out int[] indexes)
    {
        matLevel = 0;
        part = 0;
        itemId = 0;
        indexes = null;
        var from = onlyLevel > 0 ? onlyLevel : 1;
        var to = onlyLevel > 0 ? onlyLevel : (_petPipeMaxLevel - 1);
        if (to > 5)
        {
            to = 5;
        }

        if (from > to || to < 1)
        {
            return false;
        }

        for (var lv = from; lv <= to; lv++)
        {
            for (var p = 1; p <= PetComposePartCount; p++)
            {
                var id = PetEquipItemId(p, lv);
                if (id <= 0)
                {
                    continue;
                }

                var found = new List<int>();
                var items = GetItemDatasFromUid(uid);
                if (items == null)
                {
                    return false;
                }

                for (var i = PetComposeBagStart; i < items.Count && found.Count < 3; i++)
                {
                    int slotLevel;
                    int slotId;
                    int grid;
                    if (!TryReadPetEquipSlot(items[i], i, out slotLevel, out slotId, out grid))
                    {
                        continue;
                    }

                    if (slotId != id || slotLevel != lv || found.Contains(grid))
                    {
                        continue;
                    }

                    if (!ignoreSkip && _petPipeSkip.Contains(PipeSkipKey(uid, lv, grid)))
                    {
                        continue;
                    }

                    found.Add(grid);
                }

                if (found.Count >= 3)
                {
                    matLevel = lv;
                    part = p;
                    itemId = id;
                    indexes = new[] { found[0], found[1], found[2] };
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryFindBankPetEquip(IList update, int onlyItemId, out int bankIndex, out int pile, out int itemId)
    {
        bankIndex = -1;
        pile = 0;
        itemId = 0;
        if (update == null)
        {
            return false;
        }

        for (var i = 0; i < update.Count; i++)
        {
            var row = update[i];
            if (row == null)
            {
                continue;
            }

            var id = Convert.ToInt32(GetMember(row, "Itemid") ?? GetProp(row, "Itemid") ?? 0);
            if (id <= 0)
            {
                continue;
            }

            if (onlyItemId > 0 && id != onlyItemId)
            {
                continue;
            }

            int level;
            if (onlyItemId <= 0 && !TryPetEquipLevel(id, null, out level))
            {
                continue;
            }

            var idx = Convert.ToInt32(GetMember(row, "Index") ?? GetProp(row, "Index") ?? -1);
            if (idx < 0)
            {
                continue;
            }

            var n = Convert.ToInt32(GetMember(row, "Pile") ?? GetProp(row, "Pile") ?? 1);
            if (n < 1)
            {
                n = 1;
            }

            bankIndex = idx;
            pile = n;
            itemId = id;
            return true;
        }

        return false;
    }

    private static bool PipeBankIndexStillHas(IList update, int bankIndex)
    {
        if (update == null || bankIndex < 0)
        {
            return false;
        }

        for (var i = 0; i < update.Count; i++)
        {
            var row = update[i];
            if (row == null)
            {
                continue;
            }

            var idx = Convert.ToInt32(GetMember(row, "Index") ?? GetProp(row, "Index") ?? -1);
            if (idx != bankIndex)
            {
                continue;
            }

            var id = Convert.ToInt32(GetMember(row, "Itemid") ?? GetProp(row, "Itemid") ?? 0);
            return id > 0;
        }

        return false;
    }

    private static bool PipeBagStillHas(string uid, int index, int itemId)
    {
        var items = GetItemDatasFromUid(uid);
        if (items == null)
        {
            return true;
        }

        for (var i = PetComposeBagStart; i < items.Count; i++)
        {
            int level;
            int id;
            int grid;
            if (!TryReadPetEquipSlot(items[i], i, out level, out id, out grid))
            {
                continue;
            }

            if (grid == index && (itemId <= 0 || id == itemId))
            {
                return true;
            }
        }

        return false;
    }

    private static string PipeSkipKey(string uid, int matLevel, int index)
    {
        return (uid ?? "") + "|" + matLevel + "|" + index;
    }

    private static string PipeLevelName(int itemId)
    {
        int level;
        if (!TryPetEquipLevel(itemId, null, out level) || level < 1 || level >= PetComposeLevelWords.Length)
        {
            return "宠装";
        }

        return PetComposeLevelWords[level] + "级宠装";
    }
}
