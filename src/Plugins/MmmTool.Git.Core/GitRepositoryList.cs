namespace MmmTool.Git.Core;

/// <summary>リポジトリの一覧の控えの内容</summary>
public sealed class GitRepositoryList
{
    /// <summary>リポジトリのフォルダのフルパスの一覧</summary>
    public List<string> Repositories { get; set; } = [];

    /// <summary>リポジトリごとの最後に読んだ状態</summary>
    /// <remarks>キーはリポジトリのフォルダのパス</remarks>
    public Dictionary<string, GitSavedStatus> Statuses { get; set; } = [];

    /// <summary>リポジトリごとの最後に調べた容量のバイト数</summary>
    /// <remarks>
    /// キーはリポジトリのフォルダのパス。
    /// git で読めないリポジトリでも容量は残すので、<see cref="Statuses"/> と分ける。
    /// </remarks>
    public Dictionary<string, long> Sizes { get; set; } = [];
}
