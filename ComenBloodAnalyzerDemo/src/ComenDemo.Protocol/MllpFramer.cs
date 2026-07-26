using System.Text;

namespace ComenDemo.Protocol;

/// <summary>
/// 科曼血液细胞分析仪 MLLP 帧封装/解封装。
/// 结束符 0x1C + 0x0D；起始符同时兼容 0x1B（文档写法）与标准 0x0B（VT）。
/// </summary>
public static class MllpFramer
{
    /// <summary>科曼文档常见写法：ESC。</summary>
    public const byte StartBlockEsc = 0x1B;

    /// <summary>HL7 MLLP 标准起始符：VT。</summary>
    public const byte StartBlockVt = 0x0B;

    /// <summary>默认出站起始符（发送 ACK/ORR 时若未知入站起始符则用此值）。</summary>
    public const byte StartBlock = StartBlockEsc;

    public const byte EndBlock = 0x1C;
    public const byte CarriageReturn = 0x0D;

    public static bool IsStartBlock(byte b) => b == StartBlockEsc || b == StartBlockVt;

    public static byte[] Wrap(string hl7Message, byte startBlock = StartBlock)
    {
        if (!IsStartBlock(startBlock))
            startBlock = StartBlock;

        var body = Encoding.UTF8.GetBytes(NormalizeSegments(hl7Message));
        var frame = new byte[body.Length + 3];
        frame[0] = startBlock;
        Buffer.BlockCopy(body, 0, frame, 1, body.Length);
        frame[^2] = EndBlock;
        frame[^1] = CarriageReturn;
        return frame;
    }

    public static string Unwrap(byte[] frame)
    {
        if (frame.Length < 3 || !IsStartBlock(frame[0]))
            throw new InvalidOperationException("无效的 MLLP 帧：缺少起始符 0x0B/0x1B");

        var endIndex = Array.IndexOf(frame, EndBlock, 1);
        if (endIndex < 0)
            throw new InvalidOperationException("无效的 MLLP 帧：缺少结束符 0x1C");

        return Encoding.UTF8.GetString(frame, 1, endIndex - 1);
    }

    /// <summary>
    /// 从流缓冲区中提取完整 MLLP 帧。同时识别 0x0B / 0x1B 起始符。
    /// 找不到起始符时不清空缓冲（避免静默丢包）；由上层决定何时丢弃垃圾字节。
    /// </summary>
    public static bool TryExtractFrame(List<byte> buffer, out byte[]? frame)
    {
        frame = null;
        if (buffer.Count < 3)
            return false;

        var startEsc = buffer.IndexOf(StartBlockEsc);
        var startVt = buffer.IndexOf(StartBlockVt);
        var start = MinNonNegative(startEsc, startVt);
        if (start < 0)
            return false;

        if (start > 0)
            buffer.RemoveRange(0, start);

        var end = buffer.IndexOf(EndBlock, 1);
        if (end < 0)
            return false;

        // 需要 EB 后跟 CR
        if (buffer.Count <= end + 1)
            return false;

        var length = end + 2;
        frame = buffer.Take(length).ToArray();
        buffer.RemoveRange(0, length);
        return true;
    }

    public static string ToHexPreview(byte[] data, int maxBytes = 64)
    {
        var n = Math.Min(data.Length, maxBytes);
        var sb = new StringBuilder(n * 3);
        for (var i = 0; i < n; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(data[i].ToString("X2"));
        }
        if (data.Length > maxBytes)
            sb.Append($" ...(+{data.Length - maxBytes}B)");
        return sb.ToString();
    }

    public static string DescribeByte(byte b) => b switch
    {
        StartBlockVt => "SB(0x0B/VT)",
        StartBlockEsc => "SB(0x1B/ESC)",
        EndBlock => "EB(0x1C)",
        CarriageReturn => "CR",
        0x05 => "ENQ",
        0x06 => "ACK",
        0x02 => "STX",
        0x03 => "ETX",
        0x04 => "EOT",
        _ => $"0x{b:X2}"
    };

    private static int MinNonNegative(int a, int b)
    {
        if (a < 0) return b;
        if (b < 0) return a;
        return Math.Min(a, b);
    }

    private static string NormalizeSegments(string hl7Message)
    {
        var lines = hl7Message
            .Replace("\r\n", "\r")
            .Replace("\n", "\r")
            .Split('\r', StringSplitOptions.RemoveEmptyEntries);
        return string.Join('\r', lines);
    }
}
