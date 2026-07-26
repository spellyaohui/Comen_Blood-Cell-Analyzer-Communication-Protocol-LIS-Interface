namespace ComenDemo.App.Models;

/// <summary>
/// 接口薄配置：小组 + 仪器是核心，通道绑定只读 LIS。
/// </summary>
public sealed class InterfaceSettings
{
    /// <summary>检验小组编号（PGroup.SectionNo）</summary>
    public int SectionNo { get; set; }

    /// <summary>仪器编号（Equipment.EquipNo）</summary>
    public int EquipNo { get; set; }

    /// <summary>TCP 监听端口</summary>
    public int ListenPort { get; set; } = 5000;

    /// <summary>是否双向（支持 ORM 工单查询）</summary>
    public bool Bidirectional { get; set; } = true;

    /// <summary>ZKLIS 连接串（只读查工单/通道；回写阶段再开写权限）</summary>
    public string ConnectionString { get; set; } =
        "Server=127.0.0.1;Database=ZKLIS;User Id=sa;Password=;TrustServerCertificate=True;Encrypt=False;";

    /// <summary>样本查询键：SampleNo / TubeBarCode / SerialNo</summary>
    public string SampleQueryKey { get; set; } = "SampleNo";

    /// <summary>当前阶段是否真实回写 ReportItem（默认 false，仅映射预览）</summary>
    public bool EnableResultWrite { get; set; }

    /// <summary>启动后自动开始 TCP 监听。</summary>
    public bool AutoStartListener { get; set; } = true;

    public string SectionDisplayName { get; set; } = string.Empty;
    public string EquipDisplayName { get; set; } = string.Empty;

    public InterfaceSettings Clone() => new()
    {
        SectionNo = SectionNo,
        EquipNo = EquipNo,
        ListenPort = ListenPort,
        Bidirectional = Bidirectional,
        ConnectionString = ConnectionString,
        SampleQueryKey = SampleQueryKey,
        EnableResultWrite = EnableResultWrite,
        AutoStartListener = AutoStartListener,
        SectionDisplayName = SectionDisplayName,
        EquipDisplayName = EquipDisplayName
    };
}

public enum SampleQueryKeyKind
{
    SampleNo,
    TubeBarCode,
    SerialNo
}
