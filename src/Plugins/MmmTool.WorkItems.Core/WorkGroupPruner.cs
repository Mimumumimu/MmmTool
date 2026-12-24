namespace MmmTool.WorkItems.Core;

/// <summary>削除されたグループの中のグループを外す処理</summary>
/// <remarks>
/// グループを削除しても、削除の印はそのグループの行だけに付く。
/// 中のグループと作業には印が無いので、読んだあとに親をたどって外す。
/// </remarks>
public static class WorkGroupPruner
{
    /// <summary>案件・親のグループをたどれるグループだけを返す</summary>
    /// <param name="source">読んだグループ</param>
    /// <param name="hasProject">案件の番号から、その案件が削除されずに残っているかを返す処理。</param>
    /// <returns>グループの番号をキーにした、残したグループ。</returns>
    /// <remarks>
    /// 論理削除されたグループも外す。
    /// 画面に出る作業は案件の直下のものと、入っているグループがこの結果にあるもの。
    /// </remarks>
    public static Dictionary<int, WorkGroup> Reachable(IEnumerable<WorkGroup> source, Func<int, bool> hasProject)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(hasProject);

        var valid = source.Where(g => !g.IsDeleted).ToDictionary(g => g.Id);
        bool pruned;
        do
        {
            pruned = false;
            foreach (var group in valid.Values.Where(g => !hasProject(g.ProjectId) || (g.ParentGroupId != 0 && !valid.ContainsKey(g.ParentGroupId))).ToList())
            {
                valid.Remove(group.Id);
                pruned = true;
            }
        }
        while (pruned);
        return valid;
    }
}
