using System.Text.Json;
using MmmTool.Data.Queries;
using MmmTool.WorkItems.Core;

namespace MmmTool.Data.WorkItems;

/// <summary>WorkAttribute の種類の番号</summary>
/// <remarks>
/// 種類を足すときは最後の番号の次を足す
/// 一度使った番号は同じ意味のまま変えない
/// </remarks>
public static class WorkAttributeKind
{
    /// <summary>リンク</summary>
    public const int Link = 1;
}

/// <summary>WorkAttribute の項目の番号</summary>
/// <remarks>
/// 項目の番号は種類ごとに決まる
/// 一度使った番号は同じ意味のまま変えない
/// </remarks>
public static class WorkAttributeItem
{
    /// <summary>リンク先のパス</summary>
    public const int LinkPath = 1;

    /// <summary>リンクの表示名</summary>
    public const int LinkName = 2;
}

/// <summary>WorkAttribute の読んだ 1 行</summary>
/// <param name="Owner">付け先の行</param>
/// <param name="BranchNo">何個目か</param>
/// <param name="CodeNo">項目の番号</param>
/// <param name="Value">値</param>
/// <param name="IsDeleted">論理削除されているか</param>
/// <param name="UpdatedAt">更新日時</param>
public sealed record WorkAttributeRow(WorkKey Owner, int BranchNo, int CodeNo, string Value, bool IsDeleted, DateTimeOffset UpdatedAt);

/// <summary>WorkAttribute の行とリンクを相互に変える共通の処理</summary>
/// <remarks>SQLite と SQL Server の保存先が同じものを使う</remarks>
public static class WorkAttributes
{
    /// <summary>読んだ行を付け先ごとのリンクにする</summary>
    /// <param name="rows">リンクの種類の行 (削除済みを含んでもよい)</param>
    /// <returns>
    /// 付け先ごとのリンクで、枝番の順。
    /// 削除されていない行が無い付け先は空の一覧。
    /// </returns>
    public static IReadOnlyList<WorkOwnerLinks> ToLinks(IEnumerable<WorkAttributeRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return [.. rows.GroupBy(row => row.Owner).Select(owner => new WorkOwnerLinks(
            owner.Key,
            [.. owner.Where(row => !row.IsDeleted)
                .GroupBy(row => row.BranchNo)
                .OrderBy(branch => branch.Key)
                .Select(branch => new WorkLink(
                    branch.FirstOrDefault(row => row.CodeNo == WorkAttributeItem.LinkPath)?.Value ?? "",
                    branch.FirstOrDefault(row => row.CodeNo == WorkAttributeItem.LinkName)?.Value ?? ""))
                .Where(link => link.Path.Length > 0)],
            owner.Max(row => row.UpdatedAt)))];
    }

    /// <summary>保存済みの行をリンクの一覧に合わせるための操作を JSON にする</summary>
    /// <param name="existing">その付け先の保存済みの行 (削除済みを含む)</param>
    /// <param name="links">並びの順のリンク</param>
    /// <returns>
    /// 書き直す行・足す行・論理削除する行の JSON
    /// 変える行が無ければ null
    /// </returns>
    /// <remarks>
    /// 要素は <c>branchNo</c>・<c>codeNo</c> で、書き直す行と足す行は <c>value</c> も持つ。
    /// 表示名が空のリンクは表示名の行を持たない。
    /// </remarks>
    public static (string Update, string Insert, string Delete)? Changes(IReadOnlyList<WorkAttributeRow> existing, IReadOnlyList<WorkLink> links)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(links);

        var desired = new List<((int BranchNo, int CodeNo) Key, string Value)>();
        for (var index = 0; index < links.Count; index++)
        {
            desired.Add(((index + 1, WorkAttributeItem.LinkPath), links[index].Path));
            if (links[index].Name.Length > 0)
            {
                desired.Add(((index + 1, WorkAttributeItem.LinkName), links[index].Name));
            }
        }

        var (update, insert, delete) = AttributeDiff.Calculate<(int BranchNo, int CodeNo)>(
            [.. existing.Select(row => ((row.BranchNo, row.CodeNo), row.Value, row.IsDeleted))],
            desired);
        if (update.Count == 0 && insert.Count == 0 && delete.Count == 0)
        {
            return null;
        }

        return (
            JsonSerializer.Serialize(update.Select(row => new { branchNo = row.Key.BranchNo, codeNo = row.Key.CodeNo, value = row.Value })),
            JsonSerializer.Serialize(insert.Select(row => new { branchNo = row.Key.BranchNo, codeNo = row.Key.CodeNo, value = row.Value })),
            JsonSerializer.Serialize(delete.Select(key => new { branchNo = key.BranchNo, codeNo = key.CodeNo })));
    }
}
