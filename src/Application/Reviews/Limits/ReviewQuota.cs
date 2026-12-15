namespace CleanArchitectureBase.Application.Reviews.Limits;

/// <summary>
/// Hạn mức ôn tập còn lại trong ngày: một hạn mức chung và hạn mức riêng của từng nút (thư mục/bộ).
/// Nút không có trong từ điển là không giới hạn. Lớp thuần, không đụng DB.
/// </summary>
public sealed class ReviewQuota
{
    private readonly Dictionary<Guid, int> _nodeRemaining;

    public ReviewQuota(int globalRemaining, IReadOnlyDictionary<Guid, int> nodeRemaining)
    {
        GlobalRemaining = Math.Max(0, globalRemaining);
        _nodeRemaining = nodeRemaining.ToDictionary(pair => pair.Key, pair => Math.Max(0, pair.Value));
    }

    public int GlobalRemaining { get; private set; }

    /// <summary>Có nút nào mang giới hạn riêng không (không thì chỉ còn hạn mức chung)</summary>
    public bool HasNodeLimits => _nodeRemaining.Count > 0;

    /// <summary>Nhận một thẻ nếu hạn mức chung và mọi nút có giới hạn trên đường dẫn còn chỗ</summary>
    public bool TryTake(IReadOnlyList<Guid> path)
    {
        return TakeMany(path, 1) == 1;
    }

    /// <summary>Nhận tối đa <paramref name="count"/> thẻ, trả về số thẻ thực sự nhận được</summary>
    public int TakeMany(IReadOnlyList<Guid> path, int count)
    {
        int taken = Math.Min(Math.Max(0, count), RemainingFor(path));
        if (taken == 0)
        {
            return 0;
        }

        GlobalRemaining -= taken;
        foreach (Guid node in path.Distinct())
        {
            if (_nodeRemaining.ContainsKey(node))
            {
                _nodeRemaining[node] -= taken;
            }
        }

        return taken;
    }

    /// <summary>Số thẻ còn nhận được qua đường dẫn này: nhỏ nhất của hạn mức chung và các nút có giới hạn</summary>
    public int RemainingFor(IReadOnlyList<Guid> path)
    {
        int remaining = GlobalRemaining;
        foreach (Guid node in path)
        {
            if (_nodeRemaining.TryGetValue(node, out int nodeRemaining))
            {
                remaining = Math.Min(remaining, nodeRemaining);
            }
        }

        return remaining;
    }
}
