namespace MmmTool.WorkItems.Core;

/// <summary>案件・グループ・作業に付けるリンク</summary>
/// <param name="Path">URL・フォルダ・ファイルのパス</param>
/// <param name="Name">表示名で、無いときは空文字。</param>
public sealed record WorkLink(string Path, string Name)
{
    /// <summary>画面に出す名前</summary>
    /// <remarks>表示名が無いときはパス</remarks>
    public string DisplayName => Name.Length > 0 ? Name : Path;
}

/// <summary>1 つの行が持つリンクの一覧</summary>
/// <param name="Owner">付け先の行</param>
/// <param name="Links">
/// 並びの順のリンク
/// 空はリンクが無いこと
/// </param>
/// <param name="UpdatedAt">読んだ行のうち、いちばん新しい更新日時。</param>
public sealed record WorkOwnerLinks(WorkKey Owner, IReadOnlyList<WorkLink> Links, DateTimeOffset UpdatedAt);
