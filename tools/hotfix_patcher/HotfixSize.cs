namespace CrossgateMod.Patcher;

internal static class HotfixSize
{
    /// <summary>序章干净/补丁体积。</summary>
    public const int Expected = 8_605_184;

    /// <summary>觉醒（龙之守护）干净体积。</summary>
    public const int ExpectedAwakening = 8_864_768;

    public static int Require(byte[] data, string label = "源文件")
    {
        if (data.Length == Expected || data.Length == ExpectedAwakening)
        {
            return data.Length;
        }

        throw new InvalidOperationException(
            $"{label}体积应为 {Expected}（序章）或 {ExpectedAwakening}（觉醒），实际 {data.Length}。请用更新后的 hotfix 重新创建 .orig");
    }

    public static void EnsureUnchanged(byte[] data, int expectedSize)
    {
        if (data.Length != expectedSize)
        {
            throw new InvalidOperationException(
                $"二进制补丁改变了文件大小 ({expectedSize} -> {data.Length})，已中止");
        }
    }
}
