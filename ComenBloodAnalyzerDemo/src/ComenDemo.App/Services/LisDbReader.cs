using System.Data;
using ComenDemo.App.Models;
using Microsoft.Data.SqlClient;

namespace ComenDemo.App.Services;

/// <summary>
/// ZKLIS 只读访问。所有业务表查询必须带 SectionNo / EquipNo / SampleNo 等键，禁止全表扫描。
/// </summary>
public sealed class LisDbReader
{
    private readonly string _connectionString;

    public LisDbReader(string connectionString)
    {
        _connectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));
    }

    public async Task TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);
        await using var cmd = new SqlCommand("SELECT DB_NAME()", conn);
        _ = await cmd.ExecuteScalarAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<LisSection>> GetSectionsAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT TOP 200 SectionNo, CName, ISNULL(ShortCode, '') AS ShortCode
            FROM dbo.PGroup WITH (NOLOCK)
            ORDER BY SectionNo
            """;

        var list = new List<LisSection>();
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);
        await using var cmd = new SqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(new LisSection
            {
                SectionNo = reader.GetInt32(0),
                CName = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                ShortCode = reader.IsDBNull(2) ? string.Empty : reader.GetString(2)
            });
        }
        return list;
    }

    public async Task<IReadOnlyList<LisEquipment>> GetEquipmentsAsync(int? sectionNo = null, CancellationToken cancellationToken = default)
    {
        var sql = sectionNo.HasValue
            ? """
              SELECT TOP 100 EquipNo, CName, ISNULL(ShortCode, '') AS ShortCode, SectionNo, ISNULL(DoubleDir, 0) AS DoubleDir
              FROM dbo.Equipment WITH (NOLOCK)
              WHERE SectionNo = @SectionNo
              ORDER BY EquipNo
              """
            : """
              SELECT TOP 100 EquipNo, CName, ISNULL(ShortCode, '') AS ShortCode, SectionNo, ISNULL(DoubleDir, 0) AS DoubleDir
              FROM dbo.Equipment WITH (NOLOCK)
              ORDER BY EquipNo
              """;

        var list = new List<LisEquipment>();
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);
        await using var cmd = new SqlCommand(sql, conn);
        if (sectionNo.HasValue)
            cmd.Parameters.Add("@SectionNo", SqlDbType.Int).Value = sectionNo.Value;

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(new LisEquipment
            {
                EquipNo = reader.GetInt32(0),
                CName = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                ShortCode = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                SectionNo = reader.IsDBNull(3) ? null : reader.GetInt32(3),
                DoubleDir = reader.IsDBNull(4) ? 0 : reader.GetInt32(4)
            });
        }
        return list;
    }

    public async Task<IReadOnlyList<EquipChannelBinding>> GetChannelBindingsAsync(int equipNo, CancellationToken cancellationToken = default)
    {
        if (equipNo <= 0)
            throw new ArgumentOutOfRangeException(nameof(equipNo), "必须指定 EquipNo");

        const string sql = """
            SELECT TOP 500 e.EquipNo, ISNULL(e.ItemCode, '') AS ItemCode, e.ItemNo,
                   ISNULL(t.CName, '') AS ItemCName, ISNULL(t.EName, '') AS EName, ISNULL(t.Unit, '') AS Unit
            FROM dbo.EquipItem e WITH (NOLOCK)
            LEFT JOIN dbo.TestItem t WITH (NOLOCK) ON e.ItemNo = t.ItemNo
            WHERE e.EquipNo = @EquipNo
            ORDER BY e.ItemCode
            """;

        var list = new List<EquipChannelBinding>();
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);
        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.Add("@EquipNo", SqlDbType.Int).Value = equipNo;

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(new EquipChannelBinding
            {
                EquipNo = reader.GetInt32(0),
                ItemCode = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                ItemNo = reader.GetInt32(2),
                ItemCName = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                EName = reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
                Unit = reader.IsDBNull(5) ? string.Empty : reader.GetString(5)
            });
        }
        return list;
    }

    /// <summary>
    /// 按小组 + 样本键查询工单（必须带 SectionNo，禁止无小组条件查询）。
    /// </summary>
    public async Task<WorkOrderInfo?> FindWorkOrderAsync(
        int sectionNo,
        string sampleKey,
        string queryKeyKind,
        CancellationToken cancellationToken = default)
    {
        if (sectionNo <= 0)
            throw new ArgumentOutOfRangeException(nameof(sectionNo), "必须指定 SectionNo");
        if (string.IsNullOrWhiteSpace(sampleKey))
            return null;

        var column = queryKeyKind switch
        {
            "TubeBarCode" => "TubeBarCode",
            "SerialNo" => "SerialNo",
            _ => "SampleNo"
        };

        // 列名来自白名单，参数化样本值
        var sql = $"""
            SELECT TOP 1 ReceiveDate, SectionNo, SampleNo, ISNULL(PatNo, '') AS PatNo,
                   ISNULL(CName, '') AS CName, ISNULL(GenderNo, 0) AS GenderNo, Age,
                   SerialNo, TubeBarCode, ISNULL(StatusNo, 0) AS StatusNo
            FROM dbo.RequestForm WITH (NOLOCK)
            WHERE SectionNo = @SectionNo AND {column} = @SampleKey
            ORDER BY ReceiveDate DESC
            """;

        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);
        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.Add("@SectionNo", SqlDbType.Int).Value = sectionNo;
        cmd.Parameters.Add("@SampleKey", SqlDbType.VarChar, 40).Value = sampleKey.Trim();

        WorkOrderInfo? order = null;
        await using (var reader = await cmd.ExecuteReaderAsync(cancellationToken))
        {
            if (await reader.ReadAsync(cancellationToken))
            {
                order = new WorkOrderInfo
                {
                    ReceiveDate = reader.GetDateTime(0),
                    SectionNo = reader.GetInt32(1),
                    SampleNo = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                    PatNo = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                    PatientName = reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
                    GenderNo = reader.IsDBNull(5) ? 0 : reader.GetInt32(5),
                    Age = reader.IsDBNull(6) ? null : reader.GetDouble(6),
                    SerialNo = reader.IsDBNull(7) ? null : reader.GetString(7),
                    TubeBarCode = reader.IsDBNull(8) ? null : reader.GetString(8),
                    StatusNo = reader.IsDBNull(9) ? 0 : reader.GetInt32(9)
                };
            }
        }

        if (order == null)
            return null;

        order.Items.AddRange(await GetWorkOrderItemsAsync(conn, order.SectionNo, order.SampleNo, order.ReceiveDate, cancellationToken));
        return order;
    }

    private static async Task<List<WorkOrderItem>> GetWorkOrderItemsAsync(
        SqlConnection conn,
        int sectionNo,
        string sampleNo,
        DateTime receiveDate,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT TOP 200 ri.ItemNo, ri.ParItemNo,
                   ISNULL(t.CName, '') AS ItemName, ISNULL(t.EName, '') AS EName, ISNULL(t.Unit, '') AS Unit
            FROM dbo.RequestItem ri WITH (NOLOCK)
            LEFT JOIN dbo.TestItem t WITH (NOLOCK) ON ri.ItemNo = t.ItemNo
            WHERE ri.SectionNo = @SectionNo
              AND ri.SampleNo = @SampleNo
              AND ri.ReceiveDate = @ReceiveDate
            ORDER BY ri.ItemNo
            """;

        var list = new List<WorkOrderItem>();
        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.Add("@SectionNo", SqlDbType.Int).Value = sectionNo;
        cmd.Parameters.Add("@SampleNo", SqlDbType.VarChar, 20).Value = sampleNo;
        cmd.Parameters.Add("@ReceiveDate", SqlDbType.DateTime).Value = receiveDate;

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(new WorkOrderItem
            {
                ItemNo = reader.GetInt32(0),
                ParItemNo = reader.IsDBNull(1) ? null : reader.GetInt32(1),
                ItemName = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                EName = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                Unit = reader.IsDBNull(4) ? string.Empty : reader.GetString(4)
            });
        }
        return list;
    }
}
