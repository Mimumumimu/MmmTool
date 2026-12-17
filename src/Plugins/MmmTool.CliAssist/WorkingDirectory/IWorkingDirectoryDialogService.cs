namespace MmmTool.CliAssist.WorkingDirectory;

/// <summary>作業ディレクトリ変更ダイアログを開く</summary>
public interface IWorkingDirectoryDialogService
{
    /// <summary>フォルダを選ぶダイアログを開く</summary>
    /// <param name="title">ダイアログのタイトル</param>
    /// <param name="primaryButtonText">決定ボタンの文言</param>
    /// <param name="openDirectories">ほかのタブが開いているフォルダ (選べないようにする)</param>
    /// <param name="currentDirectory">
    /// 入力欄に最初に入れる、今のフォルダ。
    /// null なら最後に移動したフォルダ。
    /// </param>
    /// <returns>
    /// 選ばれたフォルダ
    /// キャンセルなら null
    /// </returns>
    Task<string?> ShowAsync(string title, string primaryButtonText, IReadOnlyList<string> openDirectories, string? currentDirectory);
}
