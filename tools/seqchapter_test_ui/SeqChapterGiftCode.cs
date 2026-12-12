using System;
using System.Collections.Generic;

/// <summary>
/// 中控「领礼包码」。没有游戏内按钮。
/// 不填则领默认码；填了只领这一条。本窗口每个在线角色、每个码各发一次。
/// 码含 N_ 时走 giftCode，否则 CDKey兑换。
/// </summary>
public static partial class SeqChapterTestUi
{
    private const long GiftCodeStepMs = 400;

    private static readonly string[] GiftCodeDefaults =
    {
        "mlbb1209",
        "VIP666",
        "VIP777",
        "VIP888",
        "VIP999",
        "MLBB666",
        "MLBB777",
    };

    private static bool _giftCodeActive;
    private static string _giftCodeNote = "";
    private static List<string> _giftCodeUids;
    private static List<string> _giftCodes;
    private static int _giftCodeIndex;
    private static int _giftCodeCodeIndex;
    private static int _giftCodeSent;
    private static int _giftCodeFail;
    private static long _giftCodeNextMs;

    /// <summary>中控领礼包码。空码用默认列表。成功以「已启动」开头。</summary>
    public static string TryStartGiftCodeFromControl(string code)
    {
        code = (code ?? "").Trim();
        if (_giftCodeActive)
        {
            return "领礼包码已在运行";
        }

        var uids = CollectTeamOrMultiUids();
        if (uids == null || uids.Count == 0)
        {
            SetControlResult(false, "没有在线角色");
            return "没有在线角色";
        }

        var codes = new List<string>();
        if (string.IsNullOrEmpty(code))
        {
            codes.AddRange(GiftCodeDefaults);
        }
        else
        {
            codes.Add(code);
        }

        _giftCodeActive = true;
        _giftCodes = codes;
        _giftCodeUids = uids;
        _giftCodeIndex = 0;
        _giftCodeCodeIndex = 0;
        _giftCodeSent = 0;
        _giftCodeFail = 0;
        _giftCodeNextMs = 0;
        _giftCodeNote = "准备 0/" + uids.Count + " ×" + codes.Count;
        SetControlResult(false, "进行中 领礼包码");
        Tip(string.IsNullOrEmpty(code)
            ? ("领礼包码：默认" + codes.Count + "个，" + uids.Count + "个角色")
            : ("领礼包码：" + code + "，" + uids.Count + "个角色"));
        WriteLog("gift-code start n=" + uids.Count + " codes=" + codes.Count
                 + (string.IsNullOrEmpty(code) ? " default" : " code=" + code));
        return "已启动";
    }

    private static void TickGiftCode()
    {
        if (!_giftCodeActive)
        {
            return;
        }

        var now = NowMs();
        if (_giftCodeNextMs > 0 && now < _giftCodeNextMs)
        {
            return;
        }

        if (_giftCodeUids == null || _giftCodes == null || _giftCodes.Count == 0
            || _giftCodeIndex >= _giftCodeUids.Count)
        {
            FinishGiftCode();
            return;
        }

        var uid = _giftCodeUids[_giftCodeIndex];
        var one = _giftCodes[_giftCodeCodeIndex];
        var ok = TrySendGiftCode(uid, one);
        if (ok)
        {
            _giftCodeSent++;
        }
        else
        {
            _giftCodeFail++;
        }

        _giftCodeCodeIndex++;
        if (_giftCodeCodeIndex >= _giftCodes.Count)
        {
            _giftCodeCodeIndex = 0;
            _giftCodeIndex++;
        }

        _giftCodeNote = "角色" + Math.Min(_giftCodeIndex + 1, _giftCodeUids.Count) + "/" + _giftCodeUids.Count
                        + " 码" + one
                        + " 已发" + _giftCodeSent
                        + (_giftCodeFail > 0 ? " 失败" + _giftCodeFail : "");
        WriteLog("gift-code send role=" + _giftCodeIndex + "/" + _giftCodeUids.Count
                 + " code=" + one + " ok=" + ok + " uid尾" + TailUid(uid));
        if (_giftCodeIndex >= _giftCodeUids.Count)
        {
            FinishGiftCode();
            return;
        }

        _giftCodeNextMs = now + GiftCodeStepMs;
    }

    private static void FinishGiftCode()
    {
        var sent = _giftCodeSent;
        var fail = _giftCodeFail;
        var total = _giftCodeUids != null ? _giftCodeUids.Count : 0;
        var codes = _giftCodes != null ? _giftCodes.Count : 0;
        _giftCodeActive = false;
        _giftCodeUids = null;
        _giftCodes = null;
        _giftCodeNextMs = 0;
        var msg = "已尝试" + total + "个角色、" + codes + "个码，发出" + sent + "次";
        if (fail > 0)
        {
            msg += "，失败" + fail;
        }

        _giftCodeNote = msg;
        SetControlResult(sent > 0, msg);
        Tip("领礼包码：" + msg);
        WriteLog("gift-code done " + msg);
    }

    /// <summary>与 Com_Cdkey / 日常礼包码一致。</summary>
    private static bool TrySendGiftCode(string uid, string code)
    {
        if (string.IsNullOrEmpty(uid) || string.IsNullOrEmpty(code))
        {
            return false;
        }

        var type = code.IndexOf("N_", StringComparison.Ordinal) >= 0 ? "giftCode" : "CDKey兑换";
        return TrySendActivity(type, uid, 0, 4, code);
    }
}
