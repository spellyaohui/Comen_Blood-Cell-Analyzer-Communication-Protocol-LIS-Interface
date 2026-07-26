namespace ComenDemo.Protocol;

public sealed class Hl7Message
{
    public List<Hl7Segment> Segments { get; } = new();

    public string MessageType => GetField("MSH", 9) ?? string.Empty;
    public string MessageControlId => GetField("MSH", 10) ?? string.Empty;
    public string SendingApplication => GetField("MSH", 3) ?? string.Empty;
    public string SendingFacility => GetField("MSH", 4) ?? string.Empty;

    public string? GetField(string segmentName, int fieldIndex, int segmentIndex = 0)
    {
        var segment = Segments.Where(s => s.Name == segmentName).Skip(segmentIndex).FirstOrDefault();
        return segment?.GetField(fieldIndex);
    }

    public IEnumerable<Hl7Segment> GetSegments(string segmentName) =>
        Segments.Where(s => s.Name == segmentName);

    public static Hl7Message Parse(string raw)
    {
        var message = new Hl7Message();
        var lines = raw
            .Replace("\r\n", "\r")
            .Replace("\n", "\r")
            .Split('\r', StringSplitOptions.RemoveEmptyEntries);

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            message.Segments.Add(Hl7Segment.Parse(line));
        }

        return message;
    }

    public string ToHl7String()
    {
        return string.Join('\r', Segments.Select(s => s.ToString()));
    }

    public override string ToString() => ToHl7String();
}

public sealed class Hl7Segment
{
    public string Name { get; private set; } = string.Empty;
    public List<string> Fields { get; } = new();

    public string? GetField(int fieldIndex)
    {
        if (fieldIndex < 1 || fieldIndex >= Fields.Count)
            return null;
        return Fields[fieldIndex];
    }

    public static Hl7Segment Parse(string line)
    {
        var segment = new Hl7Segment();
        var parts = line.Split('|');
        if (parts.Length == 0)
            return segment;

        segment.Name = parts[0];
        segment.Fields.Add(parts[0]);
        // HL7 特例：MSH-1 是字段分隔符 "|" 本身，被 Split 当分隔符消耗。
        // 为让 GetField(k) 对 MSH 也返回第 k 字段，补一个占位 "|" 作为 MSH-1。
        if (parts[0] == "MSH")
            segment.Fields.Add("|");
        segment.Fields.AddRange(parts.Skip(1));
        return segment;
    }

    public override string ToString() => string.Join('|', Fields);
}
