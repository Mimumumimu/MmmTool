namespace MmmTool.Git.Core.Json;

/// <summary>リポジトリの一覧の控えのファイルの内容</summary>
internal sealed class GitRepositoryList
{
    /// <summary>リポジトリのフォルダのフルパスの一覧</summary>
    public List<string> Repositories { get; set; } = [];
}
