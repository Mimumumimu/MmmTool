using MmmSdk.Core.Components.Storage;

namespace MmmTool.Git.Core;

/// <summary>Git の機能の保存先</summary>
public interface IGitSettingsRepository
{
    /// <summary>保存内容を読み込む</summary>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>保存内容と、壊れたファイルを退避したときのメッセージ。</returns>
    /// <remarks>保存先がまだ無ければ空の内容を返す</remarks>
    /// <exception cref="DataFileException">読み込みに失敗した</exception>
    Task<DataLoadResult<GitSettings>> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>保存内容を保存する</summary>
    /// <param name="settings">保存する内容</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>保存の完了を表すタスク</returns>
    /// <exception cref="DataFileException">保存に失敗した</exception>
    Task SaveAsync(GitSettings settings, CancellationToken cancellationToken = default);
}
