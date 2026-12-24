using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using MmmSdk.Core.Components.Git;
using MmmSdk.Core.Utilities;
using MmmSdk.WinUI.Controls;
using MmmTool.Git.Core;

namespace MmmTool.Git.Main;

/// <summary>一覧の 1 行</summary>
public sealed partial class GitRow : ObservableObject, ITreeGridRow
{
    /// <summary>追跡先がサーバーで削除されたブランチに添える文字</summary>
    public const string RemoteDeletedText = "サーバーで削除済み (gone)";

    /// <summary>リモートを確認している間に更新ありの欄に出す文字</summary>
    public const string FetchingText = "確認中";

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
    public GitTreeNode Node { get; private set; }

    /// <summary>読み直した階層の同じフォルダに付け替える</summary>
    /// <param name="node">読み直した階層の 1 件</param>
    public void Reuse(GitTreeNode node) => Node = node;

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

    /// <summary>更新の順番待ちか途中か</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUpdate))]
    public partial bool IsBusy { get; set; }

    /// <summary>この行の更新を始められるか</summary>
    /// <remarks>
    /// この行を読むか確認するか数える間は始められない
    /// 容量は時間がかかるので調べている間も始められる
    /// </remarks>
    public bool CanUpdate => !IsBusy && !IsWaitingLocal && !IsReadingLocal && !IsWaitingRemote && !IsFetchingRemote && !IsWaitingCount && !IsCounting;

    /// <summary>行の更新ボタンの表示</summary>
    /// <remarks>下にリポジトリが無い行には出さない</remarks>
    public Visibility UpdateVisibility => Node.IsRepository || HasChildren ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>手元の状態を読んでいる途中か</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LocalRingVisibility), nameof(BranchDisplay), nameof(CanUpdate))]
    public partial bool IsReadingLocal { get; set; }

    /// <summary>手元の読み取りの輪の表示</summary>
    public Visibility LocalRingVisibility => IsReadingLocal ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>リモートを確認している途中か</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemoteRingVisibility), nameof(BehindDisplay), nameof(BehindDisplayOpacity), nameof(CanUpdate))]
    public partial bool IsFetchingRemote { get; set; }

    /// <summary>リモートの確認の輪の表示</summary>
    public Visibility RemoteRingVisibility => IsFetchingRemote ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>手元の読み取りの順番を待っているか</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LocalWaitVisibility), nameof(CanUpdate))]
    public partial bool IsWaitingLocal { get; set; }

    /// <summary>手元の読み取りの順番待ちの印の表示</summary>
    public Visibility LocalWaitVisibility => IsWaitingLocal ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>リモートの確認の順番を待っているか</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemoteWaitVisibility), nameof(CanUpdate))]
    public partial bool IsWaitingRemote { get; set; }

    /// <summary>リモートの確認の順番待ちの印の表示</summary>
    public Visibility RemoteWaitVisibility => IsWaitingRemote ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>未コミットを数えている途中か</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountRingVisibility), nameof(CanUpdate))]
    public partial bool IsCounting { get; set; }

    /// <summary>未コミットを数える輪の表示</summary>
    public Visibility CountRingVisibility => IsCounting ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>未コミットを数える順番を待っているか</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountWaitVisibility), nameof(CanUpdate))]
    public partial bool IsWaitingCount { get; set; }

    /// <summary>未コミットを数える順番待ちの印の表示</summary>
    public Visibility CountWaitVisibility => IsWaitingCount ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>未コミットを数えられなかった理由</summary>
    /// <remarks>数えられたときは空文字</remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountProblemVisibility))]
    public partial string CountProblem { get; private set; } = "";

    /// <summary>数えられなかった印の表示</summary>
    public Visibility CountProblemVisibility => CountProblem.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>容量の表示</summary>
    /// <remarks>まだ調べていなければ空文字</remarks>
    [ObservableProperty]
    public partial string SizeText { get; private set; } = "";

    /// <summary>容量を調べている途中か</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeRingVisibility))]
    public partial bool IsSizing { get; set; }

    /// <summary>容量を調べる輪の表示</summary>
    public Visibility SizeRingVisibility => IsSizing ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>容量を調べる順番を待っているか</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeWaitVisibility))]
    public partial bool IsWaitingSize { get; set; }

    /// <summary>容量を調べる順番待ちの印の表示</summary>
    public Visibility SizeWaitVisibility => IsWaitingSize ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>容量を調べられなかった理由</summary>
    /// <remarks>調べられたときは空文字</remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeProblemVisibility))]
    public partial string SizeProblem { get; private set; } = "";

    /// <summary>容量を調べられなかった印の表示</summary>
    public Visibility SizeProblemVisibility => SizeProblem.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>今のブランチの表示</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BranchDisplay))]
    public partial string BranchText { get; private set; } = "";

    /// <summary>今のブランチの欄に出す文字</summary>
    public string BranchDisplay => IsReadingLocal && BranchText.Length == 0 ? "読み取り中" : BranchText;

    /// <summary>今のブランチがサーバーで削除済みか</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemoteDeletedVisibility))]
    public partial bool IsBranchRemoteDeleted { get; private set; }

    /// <summary>今のブランチに添える文字の表示</summary>
    public Visibility RemoteDeletedVisibility => IsBranchRemoteDeleted ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>今のブランチの状態の説明</summary>
    /// <remarks>説明が要らない状態では空文字</remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoteVisibility))]
    public partial string BranchNote { get; private set; } = "";

    /// <summary>説明の印の表示</summary>
    public Visibility NoteVisibility => BranchNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>他のブランチの名前の表示</summary>
    /// <remarks>無いときは空文字</remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OthersVisibility))]
    public partial string OthersText { get; private set; } = "";

    /// <summary>他のブランチの説明を開くボタンの表示</summary>
    public Visibility OthersVisibility => OthersText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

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
    [NotifyPropertyChangedFor(nameof(BehindDisplay))]
    public partial string BehindText { get; private set; } = "";

    /// <summary>更新ありの欄の濃さ</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BehindDisplayOpacity))]
    public partial double BehindOpacity { get; private set; } = 1;

    /// <summary>更新ありの欄に出す文字</summary>
    public string BehindDisplay => IsFetchingRemote ? FetchingText : BehindText;

    /// <summary>更新ありの欄に出す文字の濃さ</summary>
    public double BehindDisplayOpacity => IsFetchingRemote ? 1 : BehindOpacity;

    /// <summary>最終確認の表示</summary>
    [ObservableProperty]
    public partial string CheckedText { get; private set; } = "";

    /// <summary>最後のコミットの表示</summary>
    /// <remarks>読めなかったときと確認できなかったときは理由を出す</remarks>
    [ObservableProperty]
    public partial string CommitText { get; private set; } = "";

    /// <summary>読み取った状態を表示にする</summary>
    /// <param name="status">リポジトリの状態</param>
    public void Show(GitRepositoryStatus status)
    {
        (BranchText, BranchNote) = Branch(status);
        IsBranchRemoteDeleted = status.Branch is { } current && IsRemoteDeleted(current, status);
        OthersText = string.Join("、", (status.OtherBranchNames ?? []).Select(name => WithRemoteState(name, status)));
        (AheadText, AheadOpacity) = Count(status.Ahead);
        (BehindText, BehindOpacity) = Count(status.Behind);
        CommitText = status.LastCommitAt is { } at
            ? $"{at.ToLocalTime():M/d} {status.LastCommitSubject}"
            : "コミットなし";
    }

    /// <summary>未コミットの数を表示にする</summary>
    /// <param name="count">未コミットのファイルの数</param>
    public void ShowChanged(int count)
    {
        (ChangedText, ChangedOpacity) = Count(count);
        CountProblem = "";
    }

    /// <summary>未コミットを数えられなかった理由を出す</summary>
    /// <param name="message">理由</param>
    /// <remarks>前に数えた件数は残す</remarks>
    public void ShowCountProblem(string message) => CountProblem = message;

    /// <summary>容量を表示にする</summary>
    /// <param name="bytes">容量のバイト数</param>
    public void ShowSize(long bytes)
    {
        SizeText = FileSizeFormatter.Format(bytes);
        SizeProblem = "";
    }

    /// <summary>容量を調べられなかった理由を出す</summary>
    /// <param name="message">理由</param>
    /// <remarks>前に調べた容量は残す</remarks>
    public void ShowSizeProblem(string message) => SizeProblem = message;

    /// <summary>前の行の表示を引き継ぐ</summary>
    /// <param name="old">同じフォルダの前の行</param>
    public void CopyFrom(GitRow old)
    {
        CopyStatusFrom(old);
        (ChangedText, ChangedOpacity, CountProblem) = (old.ChangedText, old.ChangedOpacity, old.CountProblem);
        (IsWaitingCount, IsCounting) = (old.IsWaitingCount, old.IsCounting);
        (SizeText, SizeProblem) = (old.SizeText, old.SizeProblem);
        (IsWaitingSize, IsSizing) = (old.IsWaitingSize, old.IsSizing);
    }

    /// <summary>前の行の未コミットと容量以外の表示を引き継ぐ</summary>
    /// <param name="old">同じフォルダの前の行</param>
    /// <remarks>未コミットと容量は数える処理が今の行へ直接書くので写さない</remarks>
    public void CopyStatusFrom(GitRow old)
    {
        (BranchText, BranchNote, CommitText) = (old.BranchText, old.BranchNote, old.CommitText);
        (IsBranchRemoteDeleted, OthersText) = (old.IsBranchRemoteDeleted, old.OthersText);
        (AheadText, AheadOpacity) = (old.AheadText, old.AheadOpacity);
        (BehindText, BehindOpacity) = (old.BehindText, old.BehindOpacity);
        CheckedText = old.CheckedText;
        (IsWaitingLocal, IsReadingLocal) = (old.IsWaitingLocal, old.IsReadingLocal);
        (IsWaitingRemote, IsFetchingRemote) = (old.IsWaitingRemote, old.IsFetchingRemote);
    }

    /// <summary>リモートの確認が成功した日時を出す</summary>
    /// <param name="at">日時</param>
    public void ShowCheckedAt(DateTimeOffset at) => CheckedText = $"{at.ToLocalTime():M/d HH:mm}";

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
            return (branch, IsRemoteDeleted(branch, status) ? "サーバーにこのブランチがないため、プルできません (pull)。" : "");
        }

        var taken = status.IsPinnedByParent
            ? "親のリポジトリが指定したコミットを、直接取り出しています (detached)。"
            : "コミットを直接取り出しています (detached)。";
        return status.ContainingBranch is { } source
            ? ($"{source} の中身 (detached)", $"{taken}\n{source} ブランチには乗っていません。\n使うだけなら、このままで問題ありません。")
            : ("ブランチなし (detached)", $"{taken}\nどのブランチにも乗っていません。\nこのままコミットすると、あとで見失いやすくなります。");
    }

    /// <summary>ブランチ名にサーバーで削除済みかを添える</summary>
    /// <param name="name">ブランチ名</param>
    /// <param name="status">リポジトリの状態</param>
    /// <returns>画面に出す文字</returns>
    private static string WithRemoteState(string name, GitRepositoryStatus status)
        => IsRemoteDeleted(name, status) ? $"{name}　{RemoteDeletedText}" : name;

    /// <summary>サーバーで削除済みのブランチか</summary>
    /// <param name="name">ブランチ名</param>
    /// <param name="status">リポジトリの状態</param>
    /// <returns>削除済みなら true</returns>
    private static bool IsRemoteDeleted(string name, GitRepositoryStatus status)
        => status.RemoteDeletedBranchNames?.Contains(name) == true;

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
