namespace ComenDemo.Protocol;

/// <summary>
/// 根据科曼协议文档构建常用 HL7 消息。
/// </summary>
public static class Hl7MessageBuilder
{
    public static string BuildAck(string messageControlId, string ackCode = "AA")
    {
        var now = DateTime.Now.ToString("yyyyMMddHHmmss");
        return string.Join('\r', new[]
        {
            $"MSH|^~\\&|LIS|检验科|||{now}||ACK^R01|{messageControlId}|P|2.3.1||||||UNICODE",
            $"MSA|{ackCode}|{messageControlId}"
        });
    }

    public static string BuildOrmQuery(string sampleId, string messageControlId = "1")
    {
        var now = DateTime.Now.ToString("yyyyMMddHHmmss");
        return string.Join('\r', new[]
        {
            $"MSH|^~\\&|CHxxxx|血液分析仪|||{now}||ORM^O01|{messageControlId}|P|2.3.1||||||UNICODE",
            $"ORC|RF||{sampleId}|BL"
        });
    }

    public static string BuildOrrResponse(string sampleId, string messageControlId = "1", bool success = true)
    {
        var now = DateTime.Now.ToString("yyyyMMddHHmmss");
        if (!success)
        {
            return string.Join('\r', new[]
            {
                $"MSH|^~\\&|LIS|检验科|||{now}||ORR^O02|{messageControlId}|P|2.3.1||||||UNICODE",
                $"MSA|AR|{messageControlId}"
            });
        }

        return string.Join('\r', new[]
        {
            $"MSH|^~\\&|LIS|检验科|||{now}||ORR^O02|{messageControlId}|P|2.3.1||||||UNICODE",
            $"MSA|AA|{messageControlId}",
            $"PID|1||777^^^^||张^三||19970809|Male",
            $"ORC|AF||{sampleId}|BL",
            "PV1|1|门诊|内科^病区^88|||||||||||||||||自费",
            $"OBR|1||{sampleId}|||{now}||||develop|||一般情况|{now}||||||||||HM||||develop||||admin",
            "OBX|1|IS|08001^Take Mode^99MRC||A||||||F",
            "OBX|2|IS|08002^Perprocess Mode^99MRC||W||||||F",
            "OBX|3|IS|08003^Test Mode^99MRC||CBC+DIFF||||||F",
            "OBX|4|IS|08004^Count Mode^99MRC||W||||||F",
            "OBX|5|NM|30525-0^Age^LN||26|yr|||||F",
            "OBX|6|ST|01001^Remark^99MRC||无溶血||||||F",
            "OBX|7|IS|01002^Ref Group^99MRC||General||||||F",
            "OBX|8|IS|01007^Sample Type^99MRC||W||||||F"
        });
    }

    /// <summary>
    /// 根据 LIS 工单构建 ORR^O02（患者信息 + 应检项目）。
    /// </summary>
    public static string BuildOrrFromWorkOrder(
        string sampleId,
        string messageControlId,
        string patientName,
        string sex,
        double? age,
        string patNo,
        IEnumerable<(string Code, string Name)> orderedItems)
    {
        var now = DateTime.Now.ToString("yyyyMMddHHmmss");
        var nameParts = patientName.Contains('^')
            ? patientName
            : $"^{patientName}";

        var lines = new List<string>
        {
            $"MSH|^~\\&|LIS|检验科|||{now}||ORR^O02|{messageControlId}|P|2.3.1||||||UNICODE",
            $"MSA|AA|{messageControlId}",
            $"PID|1||{patNo}^^^^||{nameParts}|||{sex}",
            $"ORC|AF||{sampleId}|BL",
            "PV1|1|体检||||||||||||||||||自费",
            $"OBR|1||{sampleId}|||{now}||||LIS|||一般情况|{now}||||||||||HM||||LIS||||admin",
            "OBX|1|IS|08001^Take Mode^99MRC||A||||||F",
            "OBX|2|IS|08002^Perprocess Mode^99MRC||W||||||F",
            "OBX|3|IS|08003^Test Mode^99MRC||CBC+DIFF||||||F",
            "OBX|4|IS|08004^Count Mode^99MRC||W||||||F"
        };

        if (age.HasValue)
            lines.Add($"OBX|5|NM|30525-0^Age^LN||{(int)age.Value}|yr|||||F");

        var seq = lines.Count;
        foreach (var item in orderedItems)
        {
            seq++;
            var code = string.IsNullOrWhiteSpace(item.Code) ? item.Name : item.Code;
            var name = string.IsNullOrWhiteSpace(item.Name) ? code : item.Name;
            lines.Add($"OBX|{seq}|ST|{code}^{name}^99MRC|||||||O");
        }

        return string.Join('\r', lines);
    }

    public static string BuildSampleOru(string sampleId, string patientName = "刘", string messageControlId = "1")
    {
        var now = DateTime.Now.ToString("yyyyMMddHHmmss");
        var lines = new List<string>
        {
            $"MSH|^~\\&|CHxxxx|血液分析仪|||{now}||ORU^R01|{messageControlId}|P|2.3.1||||||UNICODE",
            $"PID|1||{sampleId}^^^^||^{patientName} ||19950804000000|Male",
            "PV1|1|门诊|内科|||||||||||||||||自费",
            $"OBR|1||{sampleId}|00001^Automated Count^99MRC||{now}|{now}|||develop|||感冒|{now}||||||||||HM||||||||admin",
            "OBX|1|IS|08001^Take Mode^99MRC||O||||||F",
            "OBX|2|IS|08002^Blood Mode^99MRC||W||||||F",
            "OBX|3|IS|08003^Test Mode^99MRC||CBC+DIFF||||||F",
            "OBX|4|IS|01002^Ref Group^99MRC||成人||||||F",
            "OBX|5|IS|01007^Sample Type^99MRC||Venous Blood||||||F",
            "OBX|6|NM|6690-2^WBC^LN||6.50|10*9/L|3.50-9.50||||F",
            "OBX|7|NM|789-8^RBC^LN||4.80|10*12/L|3.80-5.80||||F",
            "OBX|8|NM|718-7^HGB^LN||145|g/L|115-175||||F",
            "OBX|9|NM|777-3^PLT^LN||220|10*9/L|125-350||||F",
            "OBX|10|NM|4544-3^HCT^LN||42.5|%|35.0-50.0||||F",
            "OBX|11|NM|770-8^NEU%^LN||58.2|%|40.0-75.0||||F",
            "OBX|12|NM|736-9^Lym%^LN||32.1|%|20.0-50.0||||F"
        };
        return string.Join('\r', lines);
    }
}
