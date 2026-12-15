namespace MmmTool.Git.Core;

/// <summary>Git の機能の保存内容</summary>
public sealed class GitSettings
{
    /// <summary>監視フォルダの一覧</summary>
    public List<string> Folders { get; set; } = [];

    /// <summary>対象外のフォルダの一覧</summary>
    /// <remarks>下の階層のリポジトリも一覧に出さない</remarks>
    public List<string> Excluded { get; set; } = [];
}
