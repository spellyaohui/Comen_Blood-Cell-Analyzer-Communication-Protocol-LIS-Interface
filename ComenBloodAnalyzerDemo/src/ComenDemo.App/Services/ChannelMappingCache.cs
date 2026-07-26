using System.Collections.Concurrent;
using ComenDemo.App.Models;

namespace ComenDemo.App.Services;

/// <summary>
/// 按 EquipNo 缓存 EquipItem 通道码 → LIS ItemNo。
/// </summary>
public sealed class ChannelMappingCache
{
    private readonly ConcurrentDictionary<string, EquipChannelBinding> _byCode =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<int, EquipChannelBinding> _byItemNo = new();

    public int EquipNo { get; private set; }
    public int Count => _byCode.Count;

    public void Replace(int equipNo, IEnumerable<EquipChannelBinding> bindings)
    {
        EquipNo = equipNo;
        _byCode.Clear();
        _byItemNo.Clear();
        foreach (var b in bindings)
        {
            if (string.IsNullOrWhiteSpace(b.ItemCode))
                continue;
            _byCode[b.ItemCode.Trim()] = b;
            _byItemNo[b.ItemNo] = b;
        }
    }

    public void Clear()
    {
        EquipNo = 0;
        _byCode.Clear();
        _byItemNo.Clear();
    }

    public bool TryMap(string channelCode, out EquipChannelBinding? binding)
    {
        binding = null;
        if (string.IsNullOrWhiteSpace(channelCode))
            return false;

        // 科曼 OBX 可能是 "6690-2^WBC^LN" 或纯 "WBC"
        var code = channelCode.Trim();
        if (_byCode.TryGetValue(code, out binding))
            return true;

        var parts = code.Split('^');
        foreach (var part in parts)
        {
            if (_byCode.TryGetValue(part.Trim(), out binding))
                return true;
        }

        return false;
    }

    /// <summary>按 LIS ItemNo 查找本机通道绑定（用于 RequestItem ∩ EquipItem）。</summary>
    public bool TryGetByItemNo(int itemNo, out EquipChannelBinding? binding) =>
        _byItemNo.TryGetValue(itemNo, out binding);

    public IReadOnlyList<EquipChannelBinding> Snapshot() =>
        _byCode.Values.OrderBy(x => x.ItemCode).ToList();
}
