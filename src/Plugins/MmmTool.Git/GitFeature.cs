namespace MmmTool.Git;

/// <summary>Git 管理の機能としての識別</summary>
public static class GitFeature
{
    /// <summary>機能のキー</summary>
    /// <remarks>設定ファイルにも使うので、変えると保存済みのオン・オフが外れる。</remarks>
    public const string Key = "Git";

    /// <summary>設定ページ・サイドバーに出す機能の名前</summary>
    public const string DisplayName = "Git管理";
}
