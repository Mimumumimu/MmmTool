using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using MmmSdk.Core.Components.Git;
using MmmSdk.Core.Utilities;
using MmmSdk.WinUI.Components.Clipboards;
using MmmSdk.WinUI.Components.Pages;
using MmmSdk.WinUI.Controls;

namespace MmmTool.Git.Main;

/// <summary>Git 管理のページ</summary>
/// <remarks>
/// 一覧の行は、ページより長く生きる <see cref="GitViewModel"/> が持つ。
/// 行から見ると、ページは先に消える側になる。
/// ページを捨てるときは <see cref="Release"/> で一覧との結び付きを外す。
/// </remarks>
public sealed partial class GitPage : Page, IReleasablePage
{
    /// <summary>ファイルの一覧の幅</summary>
    private const double FileListWidth = 560;

    /// <summary>ファイルの一覧の高さ</summary>
    private const double FileListHeight = 400;

    /// <summary>ウィンドウが小さいときに縮める下限</summary>
    private const double FileListMinSize = 160;

    /// <summary>ファイルの一覧の左右に要る余白</summary>
    /// <remarks>ポップアップの内側の余白と枠の分</remarks>
    private const double FileListSideSpace = 48;

    /// <summary>ファイルの一覧の上下に要る余白</summary>
    /// <remarks>ポップアップの内側の余白と枠と下のボタンの分</remarks>
    private const double FileListVerticalSpace = 96;

    /// <summary>ブランチの一覧の高さの上限</summary>
    private const double OtherBranchesMaxHeight = 320;

    /// <summary>ブランチの一覧の幅</summary>
    private const double OtherBranchesWidth = 360;

    /// <summary>クリップボード</summary>
    private readonly IClipboardService _clipboard;

    /// <summary>リポジトリの列の自動の幅の下限</summary>
    private const double NameMinWidth = 280;

    /// <summary>リポジトリの列の自動の幅の上限</summary>
    /// <remarks>固定の列なので、広げすぎるとほかの列が見えなくなる。</remarks>
    private const double NameMaxWidth = 480;

    /// <summary>ブランチの列の自動の幅の上限</summary>
    /// <remarks>短いブランチ名と「サーバーで削除済み (gone)」が並んで収まる幅</remarks>
    private const double BranchMaxWidth = 310;

    /// <summary>セルの右に出る印 1 つの幅</summary>
    /// <remarks>途中の輪・順番待ち・説明・警告の印と右の余白の分</remarks>
    private const double MarkWidth = 22;

    /// <summary>リンクの形のボタンの左右の枠の幅</summary>
    private const double LinkBorderWidth = 2;

    /// <summary>行の更新ボタンと右の余白の幅</summary>
    private const double UpdateButtonWidth = 32;

    /// <summary>2 行の見出しが収まる高さ</summary>
    private const double TwoLineHeaderHeight = 48;

    /// <summary>列の幅を中身に合わせる係</summary>
    private readonly GitColumnFitter _fitter;

    /// <summary>リポジトリの列</summary>
    private readonly TreeGridColumn _nameColumn;

    /// <summary>利用者がリポジトリの列の幅を変えたか</summary>
    /// <remarks>変えたあとは自動で直さない</remarks>
    private bool _isNameResized;

    /// <summary>リポジトリの列を広げても残すほかの列の幅</summary>
    private const double OtherColumnsMinWidth = 120;

    /// <summary>名前の幅を測った行の集まり</summary>
    /// <remarks>開閉のたびに測り直さないため</remarks>
    private IEnumerable<GitRow>? _measuredRows;

    /// <summary>測った名前に必要な幅</summary>
    private double _namesWidth;

    /// <summary>ウィンドウに戻ったかの見張り</summary>
    private InputActivationListener? _activation;

    /// <summary>ページを作る</summary>
    /// <param name="provider">ViewModel の持ち主</param>
    /// <param name="clipboard">クリップボード</param>
    public GitPage(GitViewModelProvider provider, IClipboardService clipboard)
    {
        _clipboard = clipboard;
        ViewModel = provider.ViewModel;
        InitializeComponent();

        _nameColumn = Column("Name", "リポジトリ", NameMinWidth, "NameCell", frozen: true, tree: true);
        _nameColumn.IsResizable = true;
        TreeGrid.Columns.Add(_nameColumn);
        _fitter = new GitColumnFitter(TreeGrid);
        TreeGrid.HeaderHeight = TwoLineHeaderHeight;
        AddFittedColumn("Size", "容量", null, "SizeCell", SizeCellWidth);
        AddFittedColumn("Branch", "ブランチ", "branch", "BranchCell", BranchCellWidth, BranchMaxWidth).IsResizable = true;
        TreeGrid.ColumnResized += OnColumnResized;
        TreeGrid.ColumnWidthResetRequested += OnColumnWidthResetRequested;
        TreeGrid.SizeChanged += (_, _) => FitNameColumn();
        AddFittedColumn("Others", "他ブランチ", "branch", "OthersCell", row => _fitter.TextWidth(row.OthersText) + LinkBorderWidth, BranchMaxWidth).IsResizable = true;
        AddFittedColumn("Changed", "未コミット", "commit", "ChangedCell", ChangedCellWidth);
        AddFittedColumn("Ahead", "未送信", "push", "AheadCell", row => _fitter.TextWidth(row.AheadText));
        AddFittedColumn("Behind", "更新あり", "fetch", "BehindCell", BehindCellWidth);
        AddFittedColumn("Checked", "最終確認", "fetch", "CheckedCell", row => _fitter.TextWidth(row.CheckedText) + UpdateButtonWidth);
        TreeGrid.Columns.Add(Column("Commit", "最後のコミット", 360, "CommitCell"));
        TreeGrid.RefreshColumns();
        TreeGrid.ItemsSource = ViewModel.Rows;
        TreeGrid.RowToggleRequested += (_, e) => ViewModel.Toggle((GitRow)e.Row);

        var rowMenu = new MenuFlyout();
        rowMenu.Opening += OnRowMenuOpening;
        TreeGrid.RowContextFlyout = rowMenu;
    }

    /// <summary>ページの ViewModel</summary>
    public GitViewModel ViewModel { get; }

    /// <inheritdoc />
    /// <remarks>
    /// 外す・戻す・機能をオフにするときに、捨てるページが一覧の行に掴まれ続けないようにする。
    /// 一覧の行は ViewModel が持ち、ViewModel はページを捨てたあとも残るため。
    /// </remarks>
    public void Release()
    {
        _fitter.Stop();
        TreeGrid.ItemsSource = null;
    }

    /// <summary>容量の欄に要る幅を返す</summary>
    /// <param name="row">行</param>
    /// <returns>要る幅</returns>
    /// <remarks>輪が出入りするたびに列が動かないように、輪の場所は常に取る。</remarks>
    private double SizeCellWidth(GitRow row)
        => _fitter.TextWidth(row.SizeText) + MarkWidth + (row.SizeProblem.Length > 0 ? MarkWidth : 0);

    /// <summary>今のブランチの欄に要る幅を返す</summary>
    /// <param name="row">行</param>
    /// <returns>要る幅</returns>
    /// <remarks>輪が出入りするたびに列が動かないように、輪の場所は常に取る。</remarks>
    private double BranchCellWidth(GitRow row)
        => _fitter.TextWidth(row.BranchDisplay) + MarkWidth
            // 名前のすぐ右に並ぶので、左の余白 8 が無い
            + (row.IsBranchRemoteDeleted ? _fitter.TextWidth(GitRow.RemoteDeletedText) - 8 : 0)
            + (row.BranchNote.Length > 0 ? MarkWidth : 0);

    /// <summary>未コミットの欄に要る幅を返す</summary>
    /// <param name="row">行</param>
    /// <returns>要る幅</returns>
    /// <remarks>輪が出入りするたびに列が動かないように、輪の場所は常に取る。</remarks>
    private double ChangedCellWidth(GitRow row)
        => _fitter.TextWidth(row.ChangedText) + LinkBorderWidth + MarkWidth + (row.CountProblem.Length > 0 ? MarkWidth : 0);

    /// <summary>更新ありの欄に要る幅を返す</summary>
    /// <param name="row">行</param>
    /// <returns>要る幅</returns>
    /// <remarks>確認が始まるたびに列が動かないように、確認中の文字と輪の場所は常に取る。</remarks>
    private double BehindCellWidth(GitRow row)
        => Math.Max(_fitter.TextWidth(row.BehindText), _fitter.TextWidth(GitRow.FetchingText)) + MarkWidth;

    /// <summary>幅を中身に合わせる列を表に足す</summary>
    /// <param name="key">列のキー</param>
    /// <param name="header">見出し</param>
    /// <param name="term">
    /// 見出しの下に添える git の用語
    /// 添えないなら null
    /// </param>
    /// <param name="templateKey">セルの見た目のリソースのキー</param>
    /// <param name="measure">行の中身に要る幅を返す関数</param>
    /// <param name="maxWidth">自動の幅の上限</param>
    /// <returns>足した列</returns>
    private TreeGridColumn AddFittedColumn(string key, string header, string? term, string templateKey, Func<GitRow, double> measure, double maxWidth = double.PositiveInfinity)
    {
        var column = Column(key, header, 0, templateKey);
        if (term is not null)
        {
            column.HeaderFactory = () => TwoLineHeader(header, term);
        }
        _fitter.Add(column, maxWidth, measure);
        TreeGrid.Columns.Add(column);
        return column;
    }

    /// <summary>名前の下に git の用語を添えた見出しを作る</summary>
    /// <param name="name">名前</param>
    /// <param name="term">git の用語</param>
    /// <returns>見出し</returns>
    private StackPanel TwoLineHeader(string name, string term)
    {
        var header = new StackPanel { Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(new TextBlock { Text = name, Style = (Style)Resources["HeaderNameStyle"] });
        header.Children.Add(new TextBlock { Text = term, Style = (Style)Resources["HeaderTermStyle"] });
        return header;
    }

    /// <summary>列の定義を作る</summary>
    /// <param name="key">列のキー</param>
    /// <param name="header">見出し</param>
    /// <param name="width">幅</param>
    /// <param name="templateKey">セルの見た目のリソースのキー</param>
    /// <param name="frozen">固定の列か</param>
    /// <param name="tree">木構造の列か</param>
    /// <returns>列の定義</returns>
    private TreeGridColumn Column(string key, string header, double width, string templateKey, bool frozen = false, bool tree = false)
        => new()
        {
            Key = key,
            Header = header,
            Width = width,
            IsFrozen = frozen,
            IsTree = tree,
            CellTemplate = (DataTemplate)Resources[templateKey],
        };

    /// <summary>行の更新ボタンでその行を確認する</summary>
    /// <param name="sender">更新ボタン</param>
    /// <param name="e">イベントの内容</param>
    private void OnUpdateRowClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement button && TreeGridView.GetRow(button) is GitRow row)
        {
            ViewModel.UpdateAsync(row).Forget();
        }
    }

    /// <summary>ページを表示したときに読み込む</summary>
    /// <param name="sender">ページ</param>
    /// <param name="e">イベントの内容</param>
    /// <remarks>表示している間はウィンドウに戻ったかを見張る</remarks>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        StopWatching();
        // Loaded が続けて来ても、二重に受けない
        ViewModel.RowsShown -= OnRowsShown;
        _activation = InputActivationListener.GetForWindowId(XamlRoot.ContentIslandEnvironment.AppWindowId);
        _activation.InputActivationChanged += OnActivationChanged;
        ViewModel.RowsShown += OnRowsShown;
        // 起動時の読み取りで、行がもうあることがある
        FitNameColumn();
        _fitter.Watch(ViewModel.AllRows);
        ViewModel.OpenAsync().Forget();
    }

    /// <summary>行を出し直したら列の幅を合わせる</summary>
    /// <param name="sender">ViewModel</param>
    /// <param name="e">イベントの内容</param>
    private void OnRowsShown(object? sender, EventArgs e)
    {
        FitNameColumn();
        _fitter.Watch(ViewModel.AllRows);
    }

    /// <summary>リポジトリの列の幅をいちばん長い名前に合わせる</summary>
    /// <remarks>
    /// 開閉で幅が動かないよう、閉じている階層の行も測る。
    /// 利用者が幅を変えたあとは表が狭くなって収まらないときだけ縮める。
    /// </remarks>
    private void FitNameColumn()
    {
        var width = _isNameResized ? _nameColumn.Width : Math.Min(NamesWidth(), NameMaxWidth);
        // 固定の列が表より広いと、右端のつまみが画面の外に出て戻せない
        if (TreeGrid.ActualWidth > 0)
        {
            width = Math.Min(width, Math.Max(OtherColumnsMinWidth, TreeGrid.ActualWidth - OtherColumnsMinWidth));
        }

        if (Math.Abs(_nameColumn.Width - width) >= 1)
        {
            _nameColumn.Width = width;
            TreeGrid.RefreshColumnWidths();
        }
    }

    /// <summary>全部の行の名前が収まる幅を返す</summary>
    /// <returns>下限以上の幅</returns>
    private double NamesWidth()
    {
        var rows = ViewModel.AllRows;
        if (ReferenceEquals(rows, _measuredRows))
        {
            return _namesWidth;
        }

        _measuredRows = rows;
        _namesWidth = NameMinWidth;
        foreach (var row in rows)
        {
            // 字下げ・開閉ボタン・アイコン・間隔と余白の分を足す
            _namesWidth = Math.Max(_namesWidth, Math.Ceiling(_fitter.BareTextWidth(row.Name) + (row.Level * TreeGrid.IndentWidth) + 72));
        }
        return _namesWidth;
    }

    /// <summary>利用者が変えた幅は自動で直さない</summary>
    /// <param name="sender">表</param>
    /// <param name="e">イベントの内容</param>
    private void OnColumnResized(object? sender, TreeGridColumnEventArgs e)
    {
        if (e.Column == _nameColumn)
        {
            _isNameResized = true;
        }
        else
        {
            _fitter.Keep(e.Column);
        }
    }

    /// <summary>境目のダブルクリックで自動の幅に戻す</summary>
    /// <param name="sender">表</param>
    /// <param name="e">イベントの内容</param>
    private void OnColumnWidthResetRequested(object? sender, TreeGridColumnEventArgs e)
    {
        if (e.Column == _nameColumn)
        {
            _isNameResized = false;
            FitNameColumn();
        }
        else
        {
            _fitter.Reset(e.Column);
        }
    }

    /// <summary>表示をやめたら見張りをやめる</summary>
    /// <param name="sender">ページ</param>
    /// <param name="e">イベントの内容</param>
    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.RowsShown -= OnRowsShown;
        _fitter.Stop();
        StopWatching();
    }

    /// <summary>ウィンドウの見張りをやめる</summary>
    private void StopWatching()
    {
        if (_activation is not null)
        {
            _activation.InputActivationChanged -= OnActivationChanged;
            _activation = null;
        }
    }

    /// <summary>別のアプリから戻ったら手元の状態を読み直す</summary>
    /// <param name="sender">ウィンドウの見張り</param>
    /// <param name="args">イベントの内容</param>
    private void OnActivationChanged(InputActivationListener sender, InputActivationListenerActivationChangedEventArgs args)
    {
        if (sender.State == InputActivationState.Activated)
        {
            // 一覧を書き換えるので画面のスレッドで読み直す
            DispatcherQueue.TryEnqueue(() => ViewModel.ReloadAsync().Forget());
        }
    }

    /// <summary>未コミットのファイルの一覧を出す</summary>
    /// <param name="sender">件数のボタン</param>
    /// <param name="e">イベントの内容</param>
    private void OnChangedClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement button && TreeGridView.GetRow(button) is GitRow row)
        {
            ShowChangesAsync(button, row).Forget();
        }
    }

    /// <summary>件数の下にファイルの一覧の窓を開いて読む</summary>
    /// <param name="button">件数のボタン</param>
    /// <param name="row">対象の行</param>
    /// <returns>表示の完了を表すタスク</returns>
    /// <remarks>
    /// 件数を数えたときの一覧を持っていれば、すぐ出す。
    /// どこにも無いときは読むのに時間がかかるので、読み取り中を出して読む。
    /// 窓を閉じたら読み取りをやめる。
    /// </remarks>
    private async Task ShowChangesAsync(FrameworkElement button, GitRow row)
    {
        // ウィンドウが小さいときは、下のボタンが切れない大きさに縮める
        var window = XamlRoot.Size;
        var box = new TextBox
        {
            Width = Math.Min(FileListWidth, Math.Max(FileListMinSize, window.Width - FileListSideSpace)),
            Height = Math.Min(FileListHeight, Math.Max(FileListMinSize, window.Height - FileListVerticalSpace)),
            IsReadOnly = true,
            // 表はクリックでフォーカスを移さない設定で、開いた先にも引き継がれる。フォーカスが無いと文字を選べない
            AllowFocusOnInteraction = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("BIZ UDGothic, MS Gothic, Consolas"),
        };
        ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Visible);
        ScrollViewer.SetHorizontalScrollBarVisibility(box, ScrollBarVisibility.Visible);

        var reading = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 8,
        };
        reading.Children.Add(new ProgressRing { IsActive = true });
        reading.Children.Add(new TextBlock { Text = "読み取り中", HorizontalAlignment = HorizontalAlignment.Center });

        var copy = new Button { Content = "すべてコピー", HorizontalAlignment = HorizontalAlignment.Right, IsEnabled = false };
        copy.Click += (_, _) =>
        {
            try
            {
                _clipboard.SetText(box.Text);
            }
            catch (COMException)
            {
                // クリップボードは他のアプリが使っていると書けない。もう一度押せるようにする
                copy.Content = "コピーできませんでした";
                return;
            }
            copy.Content = "すべてコピー";
        };

        var content = new StackPanel { Spacing = 8 };
        var area = new Grid();
        area.Children.Add(box);
        area.Children.Add(reading);
        content.Children.Add(area);
        content.Children.Add(copy);
        var flyout = new Flyout
        {
            Content = content,
            AllowFocusOnInteraction = true,
            FlyoutPresenterStyle = (Style)Resources["FileListFlyoutStyle"],
            Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
        };

        var cancellation = new CancellationTokenSource();
        void OnClosed(object? sender, object e) => cancellation.Cancel();
        flyout.Closed += OnClosed;
        try
        {
            // メモリに持っている一覧はすぐ返るので、読み取り中を出さない
            var keeping = ViewModel.KeptChangesAsync(row, cancellation.Token);
            reading.Visibility = keeping.IsCompleted ? Visibility.Collapsed : Visibility.Visible;
            flyout.ShowAt(button);
            var kept = await keeping;
            var read = kept is null ? await ViewModel.ReadChangesAsync(row, cancellation.Token) : null;
            var list = kept ?? read?.Changes;
            // 件数が多いと組み立てに時間がかかるので、画面のスレッドの外で行う
            box.Text = list is not null
                ? await Task.Run(() => string.Join(Environment.NewLine, list.GroupBy(c => c.Kind).OrderBy(g => g.Key)
                    .SelectMany(g => g.Select(c => $"  {c.Path}").Prepend(KindName(g.Key)))))
                : read?.Command.IsTimedOut == true ? "時間内に終わりませんでした" : "読めませんでした";
            copy.IsEnabled = list is not null;
            reading.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // 窓を閉じたので、読み取りの結果は要らない
        }
        finally
        {
            flyout.Closed -= OnClosed;
            cancellation.Dispose();
        }
    }

    /// <summary>ほかの手元のブランチの一覧を出す</summary>
    /// <param name="sender">ブランチ名のボタン</param>
    /// <param name="e">イベントの内容</param>
    private void OnOtherBranchesClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement button && TreeGridView.GetRow(button) is GitRow row)
        {
            ShowOtherBranchesAsync(button, row).Forget();
        }
    }

    /// <summary>名前の下にブランチの説明の窓を開いて読む</summary>
    /// <param name="button">ブランチ名のボタン</param>
    /// <param name="row">対象の行</param>
    /// <returns>表示の完了を表すタスク</returns>
    /// <remarks>窓を閉じたら読み取りをやめる</remarks>
    private async Task ShowOtherBranchesAsync(FrameworkElement button, GitRow row)
    {
        // 読み取り中の見せ方は、未コミットの窓とそろえる
        var reading = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Spacing = 8 };
        reading.Children.Add(new ProgressRing { IsActive = true });
        reading.Children.Add(new TextBlock { Text = "読み取り中", HorizontalAlignment = HorizontalAlignment.Center });

        // 右の余白は、常に出すスクロールバーが文字に重ならないため
        var scroller = new ScrollViewer { MaxHeight = OtherBranchesMaxHeight, VerticalScrollBarVisibility = ScrollBarVisibility.Visible, Padding = new Thickness(0, 0, 16, 0) };
        var content = new StackPanel { Spacing = 12, Width = OtherBranchesWidth };
        content.Children.Add(reading);
        content.Children.Add(scroller);
        var flyout = new Flyout { Content = content, Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };

        var cancellation = new CancellationTokenSource();
        void OnClosed(object? sender, object e) => cancellation.Cancel();
        flyout.Closed += OnClosed;
        try
        {
            flyout.ShowAt(button);
            var read = await ViewModel.ReadOtherBranchesAsync(row, cancellation.Token);
            scroller.Content = read?.Branches is { } branches
                ? BranchList(branches)
                : new TextBlock { Text = read?.Command.IsTimedOut == true ? "時間内に終わりませんでした" : "読めませんでした" };
            reading.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // 窓を閉じたので、読み取りの結果は要らない
        }
        finally
        {
            flyout.Closed -= OnClosed;
            cancellation.Dispose();
        }
    }

    /// <summary>ブランチごとに分かっている事実を並べる</summary>
    /// <param name="branches">ブランチの一覧</param>
    /// <returns>見出しと事実の行を縦に並べた入れ物</returns>
    private static StackPanel BranchList(IReadOnlyList<GitBranch> branches)
    {
        var list = new StackPanel { Spacing = 16 };
        var thisYear = DateTimeOffset.Now.Year;
        var heading = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"];
        foreach (var branch in branches)
        {
            // 見出しは、今どうなっているかを言う。リモートが無いリポジトリでは、サーバーと比べられない
            var title = branch.Unsent switch
            {
                null => $"{branch.Name} が残っています",
                0 when branch.IsRemoteDeleted => $"{branch.Name} の内容はすべてサーバーの他のブランチにあります",
                0 => $"{branch.Name} の内容はすべてサーバーにあります",
                var unsent => $"{branch.Name} に、この PC だけにあるコミットが {unsent} 件あります",
            };
            var block = new StackPanel { Spacing = 4 };
            block.Children.Add(new TextBlock { Text = title, Style = heading, TextWrapping = TextWrapping.Wrap });
            if (branch.IsRemoteDeleted)
            {
                block.Children.Add(new TextBlock { Text = $"・{GitRow.RemoteDeletedText}", TextWrapping = TextWrapping.Wrap });
            }
            if (branch.Unsent is null)
            {
                block.Children.Add(new TextBlock { Text = "・サーバーの登録が無いので、サーバーにあるかは確かめられません", TextWrapping = TextWrapping.Wrap });
            }

            // 何年のものかが分かるようにする
            var committedAt = branch.LastCommitAt.ToLocalTime();
            block.Children.Add(new TextBlock { Text = $"・最後に更新されたのは {committedAt.ToString(committedAt.Year == thisYear ? "M/d" : "yyyy/M/d")} です" });
            list.Children.Add(block);
        }
        return list;
    }

    /// <summary>変更の種類の名前を返す</summary>
    /// <param name="kind">変更の種類</param>
    /// <returns>画面に出す名前</returns>
    private static string KindName(GitChangeKind kind) => kind switch
    {
        GitChangeKind.Modified => "変更 (modified)",
        GitChangeKind.Added => "追加 (added)",
        GitChangeKind.Deleted => "削除 (deleted)",
        GitChangeKind.Renamed => "名前の変更 (renamed)",
        GitChangeKind.Conflicted => "衝突 (conflict)",
        _ => "新しいファイル (untracked)",
    };

    /// <summary>監視フォルダを外す</summary>
    /// <param name="sender">外すのボタン</param>
    /// <param name="e">イベントの内容</param>
    private void OnRemoveFolderClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is string folder)
        {
            ViewModel.RemoveFolderAsync(folder).Forget();
        }
    }

    /// <summary>対象外を戻す</summary>
    /// <param name="sender">戻すのボタン</param>
    /// <param name="e">イベントの内容</param>
    private void OnRestoreClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is string folder)
        {
            ViewModel.RestoreAsync(folder).Forget();
        }
    }

    /// <summary>行の右クリックのメニューを作る</summary>
    /// <param name="sender">開くメニュー</param>
    /// <param name="e">イベントの内容</param>
    /// <remarks>監視フォルダの行は「外す」で扱うので対象外にできない</remarks>
    private void OnRowMenuOpening(object? sender, object e)
    {
        if (sender is not MenuFlyout menu)
        {
            return;
        }

        menu.Items.Clear();
        if (TreeGridView.GetRow(menu.Target) is not GitRow row)
        {
            return;
        }

        var update = new MenuFlyoutItem { Text = "更新 (fetch)", IsEnabled = row.CanUpdate && row.UpdateVisibility == Visibility.Visible };
        update.Click += (_, _) => ViewModel.UpdateAsync(row).Forget();
        menu.Items.Add(update);

        var exclude = new MenuFlyoutItem { Text = "対象外にする", IsEnabled = row.Level > 0 && ViewModel.CanEditFolders };
        exclude.Click += (_, _) => ViewModel.ExcludeAsync(row).Forget();
        menu.Items.Add(exclude);

        menu.Items.Add(new MenuFlyoutSeparator());
        // 監視フォルダの行は名前がフルパスそのままで、2 つの項目が同じ文字列になるため、名前のほうは押せなくする
        var nameCopy = CopyItem("名前をコピー", row.Name);
        nameCopy.IsEnabled = !string.Equals(row.Name, row.FullPath, StringComparison.Ordinal);
        menu.Items.Add(nameCopy);
        menu.Items.Add(CopyItem("フルパスをコピー", row.FullPath));
    }

    /// <summary>文字列をクリップボードへ載せるメニュー項目を作る</summary>
    /// <param name="text">項目の文字</param>
    /// <param name="value">コピーする文字列</param>
    /// <returns>メニュー項目</returns>
    /// <remarks>他のアプリがクリップボードを使っていて書けないときは一覧の上のエラー表示で知らせる</remarks>
    private MenuFlyoutItem CopyItem(string text, string value)
    {
        var item = new MenuFlyoutItem { Text = text };
        item.Click += (_, _) =>
        {
            try
            {
                _clipboard.SetText(value);
            }
            catch (COMException)
            {
                ViewModel.Error.Show("クリップボードに書けませんでした。他のアプリが使っているときは、少し待ってからもう一度行ってください。");
            }
        };
        return item;
    }
}
