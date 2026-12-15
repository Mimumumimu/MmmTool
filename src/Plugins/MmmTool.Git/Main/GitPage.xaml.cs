using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using MmmSdk.Core.Components.Git;
using MmmSdk.Core.Utilities;
using MmmSdk.WinUI.Controls;

namespace MmmTool.Git.Main;

/// <summary>Git 管理のページ</summary>
public sealed partial class GitPage : Page
{
    /// <summary>ファイルの一覧に出す数の上限</summary>
    private const int MaxFiles = 200;

    /// <summary>ウィンドウに戻ったかの見張り</summary>
    private InputActivationListener? _activation;

    /// <summary>ページを作る</summary>
    /// <param name="provider">ViewModel の持ち主</param>
    public GitPage(GitViewModelProvider provider)
    {
        ViewModel = provider.ViewModel;
        InitializeComponent();

        TreeGrid.Columns.Add(Column("Name", "リポジトリ", 280, "NameCell", frozen: true, tree: true));
        TreeGrid.Columns.Add(Column("Branch", "今のブランチ (branch)", 240, "BranchCell"));
        TreeGrid.Columns.Add(Column("Changed", "未コミット (commit)", 140, "ChangedCell"));
        TreeGrid.Columns.Add(Column("Ahead", "未送信 (push)", 120, "AheadCell"));
        TreeGrid.Columns.Add(Column("Behind", "更新あり (fetch)", 130, "BehindCell"));
        TreeGrid.Columns.Add(Column("Checked", "最終確認 (fetch)", 150, "CheckedCell"));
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
        _activation = InputActivationListener.GetForWindowId(XamlRoot.ContentIslandEnvironment.AppWindowId);
        _activation.InputActivationChanged += OnActivationChanged;
        ViewModel.OpenAsync().Forget();
    }

    /// <summary>表示をやめたら見張りをやめる</summary>
    /// <param name="sender">ページ</param>
    /// <param name="e">イベントの内容</param>
    private void OnUnloaded(object sender, RoutedEventArgs e) => StopWatching();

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

    /// <summary>ファイルの一覧を読んで件数の下に出す</summary>
    /// <param name="button">件数のボタン</param>
    /// <param name="row">対象の行</param>
    /// <returns>表示の完了を表すタスク</returns>
    private async Task ShowChangesAsync(FrameworkElement button, GitRow row)
    {
        var changes = await ViewModel.ReadChangesAsync(row);
        // 読んでいる間にページを移ったら出さない
        if (!button.IsLoaded)
        {
            return;
        }

        var list = new StackPanel { Spacing = 4 };
        if (changes is null)
        {
            list.Children.Add(new TextBlock { Text = "読めませんでした" });
        }
        else
        {
            var shown = 0;
            foreach (var group in changes.GroupBy(c => c.Kind).OrderBy(g => g.Key))
            {
                if (shown >= MaxFiles)
                {
                    break;
                }

                list.Children.Add(new TextBlock { Text = KindName(group.Key), Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
                foreach (var change in group.Take(MaxFiles - shown))
                {
                    list.Children.Add(new TextBlock { Text = change.Path, Margin = new Thickness(12, 0, 0, 0), TextWrapping = TextWrapping.Wrap });
                    shown++;
                }
            }
            if (changes.Count > shown)
            {
                list.Children.Add(new TextBlock { Text = $"ほか {changes.Count - shown} 件" });
            }
        }

        var flyout = new Flyout
        {
            Content = new ScrollViewer { Content = list, MaxHeight = 400, MinWidth = 320, Padding = new Thickness(0, 0, 12, 0) },
            Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
        };
        flyout.ShowAt(button);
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
    }
}
