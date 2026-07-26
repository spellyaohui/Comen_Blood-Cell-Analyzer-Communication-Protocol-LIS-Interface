namespace ComenDemo.App.Models;

public sealed class LisSection
{
    public int SectionNo { get; set; }
    public string CName { get; set; } = string.Empty;
    public string ShortCode { get; set; } = string.Empty;
    public string Display => $"{SectionNo} - {CName}";
}

public sealed class LisEquipment
{
    public int EquipNo { get; set; }
    public string CName { get; set; } = string.Empty;
    public string ShortCode { get; set; } = string.Empty;
    public int? SectionNo { get; set; }
    public int DoubleDir { get; set; }
    public string Display => $"{EquipNo} - {CName}";
}

public sealed class EquipChannelBinding
{
    public int EquipNo { get; set; }
    public string ItemCode { get; set; } = string.Empty;
    public int ItemNo { get; set; }
    public string ItemCName { get; set; } = string.Empty;
    public string EName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
}

public sealed class WorkOrderInfo
{
    public DateTime ReceiveDate { get; set; }
    public int SectionNo { get; set; }
    public string SampleNo { get; set; } = string.Empty;
    public string PatNo { get; set; } = string.Empty;
    public string PatientName { get; set; } = string.Empty;
    public int GenderNo { get; set; }
    public double? Age { get; set; }
    public string? SerialNo { get; set; }
    public string? TubeBarCode { get; set; }
    public int StatusNo { get; set; }
    public List<WorkOrderItem> Items { get; set; } = new();

    public string SexText => GenderNo switch
    {
        1 => "Male",
        2 => "Female",
        _ => "Unknown"
    };
}

public sealed class WorkOrderItem
{
    public int ItemNo { get; set; }
    public int? ParItemNo { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public string EName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
}

public sealed class MappedResultLine
{
    public string ChannelCode { get; set; } = string.Empty;
    public int? ItemNo { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    /// <summary>OBX-7 参考值范围，回写 RequestItem.RefRange。</summary>
    public string ReferenceRange { get; set; } = string.Empty;
    /// <summary>OBX-8 异常标识（H/HH/L/LL/N），回写前映射为 ReportDesc。</summary>
    public string AbnormalFlag { get; set; } = string.Empty;
    public bool Mapped => ItemNo.HasValue;
}
