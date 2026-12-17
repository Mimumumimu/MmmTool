namespace MmmTool.Data.Queries;

/// <summary>縦持ちの表の行を合わせる操作の計算</summary>
/// <remarks>
/// ノートと作業管理の追加の値が同じものを使う。
/// 削除済みの行を使い回すので、行の数は同時に持った最大の数で止まる。
/// </remarks>
public static class AttributeDiff
{
    /// <summary>保存済みの行を書きたい行に合わせるための操作を計算する</summary>
    /// <typeparam name="TKey">行の位置の型</typeparam>
    /// <param name="existing">保存済みの行 (削除済みを含む)</param>
    /// <param name="desired">書きたい行</param>
    /// <returns>
    /// 行があって値か削除の状態が合わないものは書き直し、行が無いものは足す。
    /// 書きたい行に無くて削除されていない行は論理削除する。
    /// 変わらない行は触らない。
    /// </returns>
    public static (List<(TKey Key, string Value)> Update, List<(TKey Key, string Value)> Insert, List<TKey> Delete) Calculate<TKey>(
        IReadOnlyList<(TKey Key, string Value, bool IsDeleted)> existing,
        IReadOnlyList<(TKey Key, string Value)> desired)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(desired);

        var existingByKey = existing.ToDictionary(row => row.Key);
        var desiredKeys = desired.Select(row => row.Key).ToHashSet();
        var update = new List<(TKey, string)>();
        var insert = new List<(TKey, string)>();
        foreach (var row in desired)
        {
            if (!existingByKey.TryGetValue(row.Key, out var saved))
            {
                insert.Add(row);
            }
            else if (saved.IsDeleted || saved.Value != row.Value)
            {
                update.Add(row);
            }
        }

        var delete = existing.Where(row => !row.IsDeleted && !desiredKeys.Contains(row.Key)).Select(row => row.Key).ToList();
        return (update, insert, delete);
    }
}
