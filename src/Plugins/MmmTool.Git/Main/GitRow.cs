using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using MmmSdk.Core.Components.Git;
using MmmSdk.WinUI.Controls;
using MmmTool.Git.Core;

namespace MmmTool.Git.Main;

/// <summary>一覧の 1 行</summary>
public sealed partial class GitRow : ObservableObject, ITreeGridRow
{
    /// <summary>数が 0 の欄の濃さ</summary>
    private const double MutedOpacity = 0.45;

    /// <summary>行を作る</summary>
    /// <param name="node">階層の 1 件</param>
    /// <param name="level">字下げの段</param>
    public GitRow(GitTreeNode node, int level)
    {
        Node = node;
        Level = level;
    }

    /// <summary>階層の 1 件</summary>
    public GitTreeNode Node { get; }

    /// <inheritdoc />
    public int Level { get; }

    /// <inheritdoc />
    public bool HasChildren => Node.Children.Count > 0;

    /// <inheritdoc />
    [ObservableProperty]
    public partial bool IsExpanded { get; set; } = true;

    /// <summary>名前</summary>
    public string Name => Node.Name;

    /// <summary>フォルダのフルパス</summary>
    public string FullPath => Node.Path;

    /// <summary>フォルダかリポジトリかを示すアイコン</summary>
    public string Glyph => Node.IsRepository ? "" : "";

    /// <summary>更新の途中か</summary>
    /// <remarks>順番を待つ間も true</remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RingVisibility), nameof(IconVisibility))]
    public partial bool IsUpdating { get; set; }

    /// <summary>回る輪の表示</summary>
    public Visibility RingVisibility => IsUpdating ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>アイコンの表示</summary>
    public Visibility IconVisibility => IsUpdating ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>今のブランチの表示</summary>
    [ObservableProperty]
    public partial string BranchText { get; private set; } = "";

    /// <summary>ブランチにいないときの説明</summary>
    /// <remarks>ブランチにいるときは空文字</remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoteVisibility))]
    public partial string BranchNote { get; private set; } = "";

    /// <summary>説明の印の表示</summary>
    public Visibility NoteVisibility => BranchNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>未コミットの表示</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountButtonVisibility), nameof(CountTextVisibility))]
    public partial string ChangedText { get; private set; } = "";

    /// <summary>一覧を開く件数の表示</summary>
    public Visibility CountButtonVisibility => ChangedText.EndsWith('件') ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>押せない件数の表示</summary>
    public Visibility CountTextVisibility => ChangedText.EndsWith('件') ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>未コミットの欄の濃さ</summary>
    [ObservableProperty]
    public partial double ChangedOpacity { get; private set; } = 1;

    /// <summary>未送信の表示</summary>
    [ObservableProperty]
    public partial string AheadText { get; private set; } = "";

    /// <summary>未送信の欄の濃さ</summary>
    [ObservableProperty]
    public partial double AheadOpacity { get; private set; } = 1;

    /// <summary>更新ありの表示</summary>
    [ObservableProperty]
    public partial string BehindText { get; private set; } = "";

    /// <summary>更新ありの欄の濃さ</summary>
    [ObservableProperty]
    public partial double BehindOpacity { get; private set; } = 1;

    /// <summary>最後のコミットの表示</summary>
    /// <remarks>読めなかったときと確認できなかったときは理由を出す</remarks>
    [ObservableProperty]
    public partial string CommitText { get; private set; } = "";

    /// <summary>読み取った状態を表示にする</summary>
    /// <param name="status">リポジトリの状態</param>
    public void Show(GitRepositoryStatus status)
    {
        (BranchText, BranchNote) = Branch(status);
        (ChangedText, ChangedOpacity) = Count(status.ChangedFiles);
        (AheadText, AheadOpacity) = Count(status.Ahead);
        (BehindText, BehindOpacity) = Count(status.Behind);
        CommitText = status.LastCommitAt is { } at
            ? $"{at.ToLocalTime():M/d} {status.LastCommitSubject}"
            : "コミットなし";
    }

    /// <summary>前の行の表示を引き継ぐ</summary>
    /// <param name="old">同じフォルダの前の行</param>
    public void CopyFrom(GitRow old)
    {
        (BranchText, BranchNote, CommitText) = (old.BranchText, old.BranchNote, old.CommitText);
        (ChangedText, ChangedOpacity) = (old.ChangedText, old.ChangedOpacity);
        (AheadText, AheadOpacity) = (old.AheadText, old.AheadOpacity);
        (BehindText, BehindOpacity) = (old.BehindText, old.BehindOpacity);
    }

    /// <summary>失敗の理由を出す</summary>
    /// <param name="message">理由</param>
    public void ShowProblem(string message) => CommitText = message;

    /// <summary>ブランチの欄の表示と説明を返す</summary>
    /// <param name="status">リポジトリの状態</param>
    /// <returns>表示と説明</returns>
    private static (string Text, string Note) Branch(GitRepositoryStatus status)
    {
        if (status.Branch is { } branch)
        {
            return (branch, "");
        }

        var taken = status.IsPinnedByParent
            ? "親のリポジトリが指定したコミットを、直接取り出しています (detached)。"
            : "コミットを直接取り出しています (detached)。";
        return status.ContainingBranch is { } source
            ? ($"{source} の中身 (detached)", $"{taken}\n{source} ブランチには乗っていません。\n使うだけなら、このままで問題ありません。")
            : ("ブランチなし (detached)", $"{taken}\nどのブランチにも乗っていません。\nこのままコミットすると、あとで見失いやすくなります。");
    }

    /// <summary>数の欄の表示と濃さを返す</summary>
    /// <param name="count">
    /// 数
    /// 出さない欄なら null
    /// </param>
    /// <returns>表示と濃さ</returns>
    private static (string Text, double Opacity) Count(int? count) => count switch
    {
        null => ("", 1),
        0 => ("なし", MutedOpacity),
        _ => ($"{count} 件", 1),
    };
}
