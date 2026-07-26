namespace ComenDemo.Protocol;

public sealed class ParsedResultItem
{
    public string SampleId { get; set; } = string.Empty;
    public string PatientName { get; set; } = string.Empty;
    public string Sex { get; set; } = string.Empty;
    public string TestMode { get; set; } = string.Empty;
    public string MessageType { get; set; } = string.Empty;
    public string MessageControlId { get; set; } = string.Empty;
    public List<ResultItem> Items { get; set; } = new();
}

public sealed class ResultItem
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public string ReferenceRange { get; set; } = string.Empty;
    public string AbnormalFlag { get; set; } = string.Empty;
}

public static class Hl7ResultParser
{
    public static ParsedResultItem ParseOru(Hl7Message message)
    {
        var result = new ParsedResultItem
        {
            MessageType = message.MessageType,
            MessageControlId = message.MessageControlId,
            SampleId = message.GetField("OBR", 3) ?? message.GetField("PID", 3)?.Split('^')[0] ?? string.Empty,
            PatientName = message.GetField("PID", 5)?.Replace("^", "") ?? string.Empty,
            Sex = message.GetField("PID", 8) ?? string.Empty
        };

        foreach (var obx in message.GetSegments("OBX"))
        {
            var identifier = obx.GetField(3) ?? string.Empty;
            var parts = identifier.Split('^');
            var value = obx.GetField(5) ?? string.Empty;
            var unit = obx.GetField(6) ?? string.Empty;
            var range = obx.GetField(7) ?? string.Empty;
            var flag = obx.GetField(8) ?? string.Empty;
            var name = parts.Length > 1 ? parts[1] : identifier;

            if (name is "Test Mode")
                result.TestMode = value;

            if (obx.GetField(2) == "NM" || obx.GetField(2) == "IS" || obx.GetField(2) == "ST")
            {
                result.Items.Add(new ResultItem
                {
                    Code = parts.Length > 0 ? parts[0] : identifier,
                    Name = name,
                    Value = value,
                    Unit = unit,
                    ReferenceRange = range,
                    AbnormalFlag = flag
                });
            }
        }

        return result;
    }

    public static string? GetOrmSampleId(Hl7Message message)
    {
        if (!message.MessageType.StartsWith("ORM", StringComparison.OrdinalIgnoreCase))
            return null;
        return message.GetField("ORC", 3);
    }

    /// <summary>
    /// 识别科曼心跳/握手包 HBR^R01。
    /// 实机常把 MSH-9 留空，把 HBR^R01 写在 MSH-10，真正控制号落在 MSH-11。
    /// </summary>
    public static bool TryGetHeartbeat(Hl7Message message, out string controlId)
    {
        controlId = message.MessageControlId;
        var type = message.MessageType;

        if (IsHbr(type))
        {
            if (string.IsNullOrWhiteSpace(controlId))
                controlId = DateTime.Now.ToString("yyyyMMddHHmmss");
            return true;
        }

        // 畸形：MSH-9 空，MSH-10=HBR^R01，MSH-11=真实控制号
        if (string.IsNullOrWhiteSpace(type) && IsHbr(controlId))
        {
            controlId = message.GetField("MSH", 11) ?? string.Empty;
            if (string.IsNullOrWhiteSpace(controlId))
                controlId = DateTime.Now.ToString("yyyyMMddHHmmss");
            return true;
        }

        return false;
    }

    private static bool IsHbr(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.StartsWith("HBR", StringComparison.OrdinalIgnoreCase);
}
