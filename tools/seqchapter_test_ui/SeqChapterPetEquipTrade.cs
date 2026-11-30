using System;
using System.Collections.Generic;

/// <summary>
/// 中控「宠装交易」：多个账号把身上的宠装交易给一个账号。
/// 每成交一轮，接收方按宠装传递合成的规则合一次（3 件同部位同级 → 1 件），直到凑不齐。
/// 不存超银、不从超银取。堆叠按 1。绑定的不交易。
/// </summary>
public static partial class SeqChapterTestUi
{
    private static bool _petTradeComposeActive;
    private static string _petTradeComposeUid = "";
    private static int _petTradeComposeMax = 4;
    private static int _petTradeComposeMade;
    private static bool _petTradeComposePending;
    private static int _petTradeComposeRecheck;
    private static int _petTradeComposePendPart;
    private static int _petTradeComposePendMat;
    private static int _petTradeComposePendItemId;
    private static int[] _petTradeComposePendIndexes;
    private static int _petTradeComposePendMatCount;
    private static int _petTradeComposePendProdCount;
    private static long _petTradeComposeCheckAt;
    private static readonly HashSet<string> _petTradeComposeSkip = new HashSet<string>();

    /// <summary>本窗口背包里可交易的宠装格数。成功「已探测 n=…」。</summary>
    public static string TryProbePetEquipTradeFromControl()
    {
        var uid = PetTradeLocalUid();
        if (string.IsNullOrEmpty(uid))
        {
            SetControlResult(false, "无本机uid");
            return "无本机uid";
        }

        EnsurePetEquipItemIds();
        var n = CollectPetEquipTradeIndexes(uid).Count;
        var msg = "已探测 n=" + n;
        SetControlResult(true, msg);
        return msg;
    }

    /// <summary>把身上的宠装交易给对方。堆叠按 1，一格一件。</summary>
    public static string TryStartPetEquipTradeAsSender(string partnerUid, int maxSlots)
    {
        if (_playerTradeActive)
        {
            SetControlResult(false, "道具交易已在运行");
            return "道具交易已在运行";
        }

        if (string.IsNullOrWhiteSpace(partnerUid))
        {
            SetControlResult(false, "无对方uid");
            return "无对方uid";
        }

        partnerUid = partnerUid.Trim();
        var uid = PetTradeLocalUid();
        if (string.IsNullOrEmpty(uid))
        {
            SetControlResult(false, "无本机uid");
            return "无本机uid";
        }

        EnsurePetEquipItemIds();
        var idxs = CollectPetEquipTradeIndexes(uid);
        if (idxs.Count == 0)
        {
            SetControlResult(false, "无宠装");
            return "无宠装";
        }

        var err = OpenPlayerTradeSender(true, uid, partnerUid, "宠装", idxs, maxSlots);
        if (!string.IsNullOrEmpty(err))
        {
            SetControlResult(false, err);
            return err;
        }

        SetControlResult(false, "进行中 宠装交易给出");
        return "已启动";
    }

    /// <summary>接收方刚收到一轮宠装：把能凑齐的都合成，凑不齐也算完成。</summary>
    public static string TryStartPetTradeComposeFromControl()
    {
        if (_petTradeComposeActive)
        {
            SetControlResult(false, "宠装合成已在运行");
            return "宠装合成已在运行";
        }

        if (_petComposeActive || _petPipeActive || _playerTradeActive)
        {
            SetControlResult(false, "请先停其它脚本");
            return "请先停其它脚本";
        }

        var uid = PetTradeLocalUid();
        if (string.IsNullOrEmpty(uid))
        {
            SetControlResult(false, "无本机uid");
            return "无本机uid";
        }

        ReadPetComposeMaxLevel();
        EnsurePetEquipItemIds();
        _petTradeComposeMax = _petComposeMaxLevel;
        if (_petTradeComposeMax < 2)
        {
            _petTradeComposeMax = 2;
        }

        if (_petTradeComposeMax > 5)
        {
            _petTradeComposeMax = 5;
        }

        _petTradeComposeActive = true;
        _petTradeComposeUid = uid;
        _petTradeComposeMade = 0;
        _petTradeComposePending = false;
        _petTradeComposeRecheck = 0;
        _petTradeComposePendIndexes = null;
        _petTradeComposeCheckAt = 0;
        _petTradeComposeSkip.Clear();
        SetControlResult(false, "进行中 宠装交易合成");
        WriteLog("pet-trade compose start uid尾" + TailUid(uid) + " max=" + _petTradeComposeMax);
        return "已启动";
    }

    private static void TickPetTradeCompose()
    {
        if (!_petTradeComposeActive)
        {
            return;
        }

        try
        {
            var now = NowMs();
            if (IsInBattleNow())
            {
                return;
            }

            if (_petTradeComposePending)
            {
                if (now < _petTradeComposeCheckAt)
                {
                    return;
                }

                PetTradeComposeCheckOnce();
                return;
            }

            int part;
            int itemId;
            int matLevel;
            int[] indexes;
            if (!TryFindPetTradeComposeMats(out matLevel, out part, out itemId, out indexes))
            {
                var msg = _petTradeComposeMade > 0
                    ? "完成 合成" + _petTradeComposeMade
                    : "完成 无可合成";
                StopPetTradeCompose(msg, true);
                return;
            }

            if (!SendPetEquipCompose(_petTradeComposeUid, matLevel, part, indexes))
            {
                StopPetTradeCompose("合成发包失败", false);
                return;
            }

            _petTradeComposePending = true;
            _petTradeComposeRecheck = 0;
            _petTradeComposePendPart = part;
            _petTradeComposePendMat = matLevel;
            _petTradeComposePendItemId = itemId;
            _petTradeComposePendIndexes = indexes;
            _petTradeComposePendMatCount = CountPetComposeStacks(_petTradeComposeUid, itemId, matLevel);
            _petTradeComposePendProdCount = CountPetComposeStacks(
                _petTradeComposeUid, PetEquipItemId(part, matLevel + 1), matLevel + 1);
            _petTradeComposeCheckAt = now + PetComposeCheckMs;
            WriteLog("pet-trade compose send lv=" + matLevel
                     + " part=" + part
                     + " grids=" + indexes[0] + "," + indexes[1] + "," + indexes[2]);
        }
        catch (Exception ex)
        {
            WriteLog("TickPetTradeCompose EX: " + RootMessage(ex));
            StopPetTradeCompose("异常: " + RootMessage(ex), false);
        }
    }

    private static void PetTradeComposeCheckOnce()
    {
        var matNow = CountPetComposeStacks(
            _petTradeComposeUid, _petTradeComposePendItemId, _petTradeComposePendMat);
        var prodNow = CountPetComposeStacks(
            _petTradeComposeUid,
            PetEquipItemId(_petTradeComposePendPart, _petTradeComposePendMat + 1),
            _petTradeComposePendMat + 1);
        if (matNow < _petTradeComposePendMatCount || prodNow > _petTradeComposePendProdCount)
        {
            _petTradeComposeMade++;
            _petTradeComposePending = false;
            _petTradeComposePendIndexes = null;
            return;
        }

        _petTradeComposeRecheck++;
        if (_petTradeComposeRecheck < 3)
        {
            _petTradeComposeCheckAt = NowMs() + PetComposeCheckMs;
            return;
        }

        if (_petTradeComposePendIndexes != null)
        {
            for (var i = 0; i < _petTradeComposePendIndexes.Length; i++)
            {
                _petTradeComposeSkip.Add(
                    _petTradeComposePendMat + "|" + _petTradeComposePendIndexes[i]);
            }
        }

        _petTradeComposePending = false;
        _petTradeComposePendIndexes = null;
        WriteLog("pet-trade compose skip lv=" + _petTradeComposePendMat);
    }

    private static void StopPetTradeCompose(string reason, bool success)
    {
        if (!_petTradeComposeActive)
        {
            return;
        }

        _petTradeComposeActive = false;
        _petTradeComposePending = false;
        var text = reason ?? "";
        SetControlResult(success, text);
        if (success)
        {
            Tip("宠装交易：" + text);
        }
        else
        {
            Tip("宠装交易合成失败：" + text);
        }

        WriteLog("pet-trade compose stop ok=" + success + " " + text + " made=" + _petTradeComposeMade);
    }

    private static bool TryFindPetTradeComposeMats(
        out int matLevel, out int part, out int itemId, out int[] indexes)
    {
        matLevel = 0;
        part = 0;
        itemId = 0;
        indexes = null;
        var items = GetItemDatasFromUid(_petTradeComposeUid);
        if (items == null)
        {
            return false;
        }

        var top = _petTradeComposeMax - 1;
        if (top > 4)
        {
            top = 4;
        }

        for (var lv = 1; lv <= top; lv++)
        {
            for (var p = 1; p <= PetComposePartCount; p++)
            {
                var id = PetEquipItemId(p, lv);
                if (id <= 0)
                {
                    continue;
                }

                var found = new List<int>();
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

                    if (_petTradeComposeSkip.Contains(lv + "|" + grid))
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

    private static List<int> CollectPetEquipTradeIndexes(string uid)
    {
        var list = new List<int>();
        try
        {
            var items = GetItemDatasFromUid(uid);
            if (items == null)
            {
                return list;
            }

            var gridNum = TryReadItemGridNum(uid);
            if (gridNum <= FloraHealBagStart)
            {
                gridNum = items.Count;
            }

            var end = gridNum < items.Count ? gridNum : items.Count;
            for (var i = FloraHealBagStart; i < end; i++)
            {
                var item = items[i];
                int level;
                int itemId;
                int index;
                if (!TryReadPetEquipSlot(item, i, out level, out itemId, out index) || index < 0)
                {
                    continue;
                }

                var data = GetMember(item, "data") ?? GetProp(item, "data");
                if (IsBoundItem(data) || list.Contains(index))
                {
                    continue;
                }

                list.Add(index);
            }
        }
        catch (Exception ex)
        {
            WriteLog("CollectPetEquipTradeIndexes EX " + RootMessage(ex));
        }

        return list;
    }

    private static string PetTradeLocalUid()
    {
        var uid = GetMainPlayerUidSafe();
        if (string.IsNullOrEmpty(uid))
        {
            uid = Convert.ToString(GetStaticMember("PlayerDataHolder", "MainPlayerUid") ?? "") ?? "";
        }

        return uid ?? "";
    }
}
