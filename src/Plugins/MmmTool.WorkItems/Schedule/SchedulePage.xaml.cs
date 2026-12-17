using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using MmmSdk.Core.Utilities;
using MmmSdk.WinUI.Components.Pages;
using MmmSdk.WinUI.Controls;
using MmmTool.WorkItems.ViewOptions;

namespace MmmTool.WorkItems.Schedule;

/// <summary>スケジュールのページで、作業の予定と実績を日付を横に並べて見る</summary>
/// <remarks>
/// サイドバーでは作業管理の子。
/// 表 <see cref="TreeGridView"/> の左に、名前・担当・実績・状態・進捗を固定して置き、右の 1 つの広い列に、<see cref="ScheduleTimelineCell"/> で日付の棒を行ごとに描く。
/// 日付の軸が変わったとき (範囲・単位)は広い列の幅と見出しを作り直す。
/// 単位を変えたときは見ている範囲の中央の日付を保つ。
/// </remarks>
public sealed partial class SchedulePage : Page
{
    /// <summary>今日を開いたとき・「今日」を押したときに今日を置く位置</summary>
    private const double TodayRatio = 0.25;

    /// <summary>日付の棒を出す広い列</summary>
    private readonly TreeGridColumn _timelineColumn;

    /// <summary>実績の列</summary>
    private readonly TreeGridColumn _hoursColumn;

    /// <summary>状態の列</summary>
    private readonly TreeGridColumn _statusColumn;

    /// <summary>文字に幅を合わせる列の幅の下限</summary>
    private const double TextColumnMinWidth = 64;

    /// <summary>文字の幅の測定に使う部品</summary>
    private readonly TextBlock _measurer = new();

    /// <summary>単位を変えたときに見ている範囲の中央に保つ日付</summary>
    /// <remarks>軸が作り直されたら、その日付へ動かす。</remarks>
    private DateOnly? _anchor;

    /// <summary>保つ日付を置く位置で、見える範囲の左端からの割合</summary>
    /// <remarks>今日を基準にするときは TodayRatio、見ている範囲の中央を保つときは 0.5。</remarks>
    private double _anchorRatio = 0.5;

    /// <summary>マウスカーソルを処理待ちの形にする口</summary>
    private readonly IBusyCursor _busyCursor;

    /// <summary>読み込み中の処理待ちの入れ物</summary>
    private IDisposable? _busyScope;

    /// <summary>ページの ViewModel</summary>
    public ScheduleViewModel ViewModel { get; }

    /// <summary>「表示」のボタンに見え方の設定を並べた入れ物を付ける</summary>
    /// <remarks>
    /// 続けて何個も切り替えられるよう、メニューではなく、開いたままの入れ物にする。
    /// 作業管理の「過去の完了」とは別の設定で、選びは保存しない。
    /// </remarks>
    private void BuildViewFlyout()
    {
        var completed = new CompletedDisplaySection("完了", null, index => ViewModel.CompletedIndex = index);
        var flyout = new Flyout { Content = completed, Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        flyout.Opening += (_, _) => completed.Select(ViewModel.CompletedIndex);
        ViewButton.Flyout = flyout;
    }

    /// <summary>ページを作る</summary>
    /// <param name="viewModel">ページの ViewModel</param>
    /// <param name="busyCursor">マウスカーソルを処理待ちの形にする口</param>
    public SchedulePage(ScheduleViewModel viewModel, IBusyCursor busyCursor)
    {
        ViewModel = viewModel;
        _busyCursor = busyCursor;
        InitializeComponent();
        ProjectPickerControl.Attach(ViewModel.ProjectPicker);
        BuildViewFlyout();

        // 引き継いだ単位を選んでおく。XAML は何も選ばずに作り、ここで ViewModel の単位と同じ項目を選ぶので、選択の変更は何もしない
        UnitBar.SelectedItem = UnitBar.Items[ViewModel.UnitIndex];

        // 日付の棒の列は、表示だけで、フォーカスを受けない。幅が表より広く、フォーカスが来ると、左端までスクロールが動くため。見出しは、軸ごとに作る
        _timelineColumn = new TreeGridColumn
        {
            Key = "Timeline",
            Header = "",
            Width = 100,
            IsFocusable = false,
            CellTemplate = (DataTemplate)Resources["TimelineCell"],
            HeaderFactory = BuildTimelineHeader,
        };
        _hoursColumn = Column("TotalHours", "実績", TextColumnMinWidth, "TotalHoursCell");
        _statusColumn = Column("Status", "状態", TextColumnMinWidth, "StatusCell");
        TimelineGrid.Columns.Add(Column("Name", "名前", 260, "NameCell", tree: true));
        TimelineGrid.Columns.Add(Column("Assignee", "担当", 96, "AssigneeCell", visible: ViewModel.HasAssignees));
        TimelineGrid.Columns.Add(_hoursColumn);
        TimelineGrid.Columns.Add(_statusColumn);
        TimelineGrid.Columns.Add(Column("Progress", "進捗", 96, "ProgressCell"));
        TimelineGrid.Columns.Add(_timelineColumn);
        TimelineGrid.HeaderHeight = ScheduleHeader.Height;
        TimelineGrid.RefreshColumns();
        TimelineGrid.ItemsSource = ViewModel.Rows;
        TimelineGrid.RowToggleRequested += (_, e) => ViewModel.Toggle((ScheduleRow)e.Row);

        ViewModel.AxisChanged += OnAxisChanged;

        // 案件 1 つぶんの行の塊を差し込む・抜いたあとは、表に行を付け直させる (見える範囲に、行が作り直されないことがあるため)
        ViewModel.RowsBlockChanged += (_, _) =>
        {
            ApplyTotalRow();
            FitTextColumns();
            TimelineGrid.RebindRows();
        };
        ViewModel.Rebuilt += (_, _) =>
        {
            ApplyTotalRow();
            FitTextColumns();
        };
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ScheduleViewModel.IsLoading))
            {
                ApplyLoadingCursor();
            }
        };
        Unloaded += (_, _) =>
        {
            ViewModel.Suspend();
            _busyScope?.Dispose();
            _busyScope = null;
        };
        ActualThemeChanged += (_, _) => RefreshTimeline();
    }

    /// <summary>読み込み中はウィンドウ全体のマウスカーソルを砂時計にする</summary>
    /// <remarks>サイドバーを押した直後はマウスがサイドバーの上にあるためで、終わったら、元に戻す。</remarks>
    private void ApplyLoadingCursor()
    {
        if (ViewModel.IsLoading)
        {
            _busyScope ??= _busyCursor.Begin();
        }
        else if (_busyScope is { } scope)
        {
            _busyScope = null;
            EndBusyAfterRenderAsync(scope).Forget();
        }
    }

    /// <summary>表の行・見出しが画面に描かれてから処理待ちを終える</summary>
    /// <param name="scope">終える処理待ちの入れ物</param>
    /// <returns>終わりの完了を表すタスク</returns>
    /// <remarks>
    /// 読み込みが終わった時点では行と見出しはまだ作られていない。
    /// そのあとのレイアウトで作られる。
    /// 続けて動かす位置の指定 (<see cref="ScrollTo"/>)のあとに終えるため、2 回待つ。
    /// </remarks>
    private async Task EndBusyAfterRenderAsync(IDisposable scope)
    {
        await WaitForRenderAsync();
        await WaitForRenderAsync();
        scope.Dispose();
    }

    /// <summary>左の固定の列の定義を作る</summary>
    /// <param name="key">列のキー</param>
    /// <param name="header">見出し</param>
    /// <param name="width">幅</param>
    /// <param name="templateKey">セルの見た目のリソースのキー</param>
    /// <param name="tree">木構造の列か</param>
    /// <param name="visible">表示するか</param>
    /// <returns>列の定義 (固定の列)</returns>
    private TreeGridColumn Column(string key, string header, double width, string templateKey, bool tree = false, bool visible = true)
        => new()
        {
            Key = key,
            Header = header,
            Width = width,
            IsFrozen = true,
            IsTree = tree,
            IsVisible = visible,
            CellTemplate = (DataTemplate)Resources[templateKey],
        };

    /// <summary>総合計の行を表の上に固定して出す</summary>
    /// <remarks>
    /// 行が 1 つも無い間は出さない
    /// 行が無い間は表に案内だけを出すため
    /// </remarks>
    private void ApplyTotalRow() => TimelineGrid.PinnedTopRows = ViewModel.IsEmpty ? [] : (MmmSdk.WinUI.Controls.ITreeGridRow[])[ViewModel.TotalRow];

    /// <summary>実績と状態の列の幅を見出しといちばん長い文字に合わせる</summary>
    /// <remarks>
    /// 幅が変わったときだけ、表に列を付け直させる。
    /// 実績は総合計の行の数字も含めて測る。
    /// </remarks>
    private void FitTextColumns()
    {
        var changed = FitColumn(_hoursColumn, ViewModel.Rows.Select(row => row.TotalHoursText).Append(ViewModel.TotalRow.TotalHoursText));
        changed |= FitColumn(_statusColumn, ViewModel.Rows.Select(row => row.StatusText));
        if (changed)
        {
            TimelineGrid.RefreshColumns();
        }
    }

    /// <summary>列の幅をいちばん長い文字に合わせる</summary>
    /// <param name="column">合わせる列</param>
    /// <param name="texts">列に出す文字</param>
    /// <returns>幅が変わったら true</returns>
    /// <remarks>数字と、状態の名前 (全角の文字)は文字の幅がそろっているので、文字数がいちばん多いものだけを測る。</remarks>
    private bool FitColumn(TreeGridColumn column, IEnumerable<string> texts)
    {
        var longest = texts.MaxBy(text => text.Length) ?? "";
        var width = Math.Ceiling(Math.Max(TextColumnMinWidth, TextWidth(longest) + 24));
        if (Math.Abs(column.Width - width) < 1)
        {
            return false;
        }

        column.Width = width;
        return true;
    }

    /// <summary>文字を表示したときの幅を測る</summary>
    /// <param name="text">文字</param>
    /// <returns>幅</returns>
    private double TextWidth(string text)
    {
        _measurer.Text = text;
        _measurer.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        return _measurer.DesiredSize.Width;
    }

    /// <summary>日付の棒の列の見出しを作る</summary>
    /// <returns>見出しの部品 (軸がまだ無いときは空)</returns>
    private UIElement BuildTimelineHeader()
        => ViewModel.Axis is { } axis ? ScheduleHeader.Build(axis, SchedulePalette.For(ActualTheme), ViewModel.Today) : new Grid();

    /// <summary>ページを開いたときに保存先から読み直して、今日が見える位置へ動かす</summary>
    /// <param name="sender">イベントの送信元</param>
    /// <param name="e">イベントの情報</param>
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 砂時計は、画面に載った直後に出す (見出しの作り直しや、描画の待ちより先に)
        ViewModel.BeginLoading();

        // 単位を変えたときに保つ日付は、開くたびに捨てる。単位と「完了」は戻さない (ページは使い回されるので、前に選んだままが残る)
        _anchor = null;

        // ページは使い回されるので、見えない間にテーマが変わっていても、開いたときの見出しの色を、今のテーマに合わせる
        RefreshTimeline();

        // 画面を先に切り替えて描いてから、読み込みを始める (クリックした瞬間に固まらないため)
        await WaitForRenderAsync();
        await ViewModel.InitializeAsync();
        ScrollTo(ViewModel.Today, TodayRatio);
    }

    /// <summary>画面の切り替えが描かれるまで待つ</summary>
    /// <returns>待ちの完了を表すタスク</returns>
    /// <remarks>低い優先度で呼ばれるので、すでに待っている描画・レイアウトのあとに動く。</remarks>
    private Task WaitForRenderAsync()
    {
        var source = new TaskCompletionSource();
        if (!DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => source.SetResult()))
        {
            source.SetResult();
        }
        return source.Task;
    }

    /// <summary>「今日」が押されたら今日が見える位置へ動かす</summary>
    /// <param name="sender">ボタン</param>
    /// <param name="e">イベントの情報</param>
    private void OnTodayClick(object sender, RoutedEventArgs e) => ScrollTo(ViewModel.Today, TodayRatio);

    /// <summary>単位が選ばれたら、見ている範囲の中央の日付を保って、軸を作り直す</summary>
    /// <param name="sender">単位の選択</param>
    /// <param name="args">選択の情報</param>
    private void OnUnitSelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        var index = sender.Items.IndexOf(sender.SelectedItem);
        if (index < 0 || index == ViewModel.UnitIndex)
        {
            return;
        }

        if (ViewModel.Axis is { } visual)
        {
            // 軸の全体が見えているとき (月の単位)は、「見ている範囲の中央」に意味が無い (軸の真ん中や、軸の外の日付になる)ので、今日を基準にする。
            // 途中を見ているときは、見ている範囲の中央の日付を保つ
            var visible = TimelineGrid.ViewportWidth - TimelineGrid.FrozenWidth;
            var allVisible = visual.Axis.Width <= visible;
            _anchor = allVisible
                ? ViewModel.Today
                : visual.Axis.DateAt(TimelineGrid.HorizontalOffset + (visible / 2));
            _anchorRatio = allVisible ? TodayRatio : 0.5;
        }
        ViewModel.UnitIndex = index;
    }

    /// <summary>日付の軸が変わったら、広い列の幅と見出しを作り直し、保つ日付があれば、その日付を決めた位置に動かす</summary>
    /// <param name="sender">ViewModel</param>
    /// <param name="e">イベントの情報</param>
    private void OnAxisChanged(object? sender, EventArgs e)
    {
        RefreshTimeline();
        if (_anchor is { } anchor)
        {
            _anchor = null;
            ScrollTo(anchor, _anchorRatio);
        }
    }

    /// <summary>広い列の幅を軸に合わせ見出しとセルを作り直す</summary>
    private void RefreshTimeline()
    {
        if (ViewModel.Axis is not { } visual)
        {
            return;
        }

        _timelineColumn.Width = visual.Axis.Width;
        TimelineGrid.RefreshColumns();
    }

    /// <summary>日付が見える範囲の決まった位置になるよう横に動かす</summary>
    /// <param name="date">日付</param>
    /// <param name="ratio">見える範囲 (固定の列を除く)の左端からの割合 (0.5 で中央)</param>
    /// <remarks>列の幅を変えた直後は幅が決まっていないので、レイアウトが済んでから動かす。</remarks>
    private void ScrollTo(DateOnly date, double ratio)
        => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (ViewModel.Axis is not { } visual)
            {
                return;
            }

            var visible = TimelineGrid.ViewportWidth - TimelineGrid.FrozenWidth;
            TimelineGrid.ScrollHorizontally(visual.Axis.X(date) + (visual.Axis.DayWidth / 2) - (visible * ratio));
        });
}
