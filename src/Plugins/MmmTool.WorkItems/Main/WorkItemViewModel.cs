using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MmmSdk.Core.Components.DaysOfWeek;
using MmmSdk.Core.Components.Paths;
using MmmSdk.Core.Components.Settings;
using MmmSdk.Core.Components.Storage;
using MmmSdk.Core.Utilities;
using MmmSdk.WinUI.Components.Dialogs;
using MmmSdk.WinUI.Components.Errors;
using MmmSdk.WinUI.Components.Pages;
using MmmSdk.WinUI.Controls;
using MmmTool.WorkItems.Core;
using MmmTool.WorkItems.Move;
using MmmTool.WorkItems.ProjectPicker;

namespace MmmTool.WorkItems.Main;

/// <summary>作業管理のページ</summary>
/// <remarks>
/// 木構造の表・入力日・表示列・表示する案件を扱う。
/// 表のセルへの入力は確定したとき (フォーカスが外れたとき・Enter)に、その場で保存する。
/// 保存は <c>Commit～</c> が行う。
/// 入力が受け入れられなかったときは。
/// 理由を <see cref="Error"/> に出し、入力欄を保存されている値に戻す。
/// 案件・グループの開閉・非表示の列はこの PC の設定 (設定ストア)に持つ。
/// 画面に出すのは利用者が選んだ案件だけ。
/// 他の人の更新はサービスが 60 秒ごとに取り込み、<see cref="WorkItemService.Changed"/> で表を作り直す。
/// </remarks>
public sealed partial class WorkItemViewModel : ObservableObject, IDisposable
{
    /// <summary>非表示の列を設定ストアに持つキー</summary>
    private const string HiddenColumnsKey = "WorkItems.HiddenColumns";

    /// <summary>日付として受け付ける書式</summary>
    private static readonly string[] DateFormats = ["yyyy/M/d", "yyyy-M-d", "yyyy.M.d", "yyyyMMdd", "M/d", "M-d"];

    /// <summary>作業管理の読み書き</summary>
    private readonly WorkItemService _service;

    /// <summary>設定ストア</summary>
    private readonly ISettingsStore _settings;

    /// <summary>作業管理のダイアログ</summary>
    private readonly IWorkItemDialogService _dialogs;

    /// <summary>確認ダイアログ</summary>
    private readonly IDialogService _confirm;

    /// <summary>リンクを開く処理</summary>
    private readonly IPathOpener _opener;

    /// <summary>マウスカーソルを処理待ちの形にする口</summary>
    private readonly IBusyCursor _busyCursor;

    /// <summary>行の識別から表の行を引く</summary>
    /// <remarks>使い回す</remarks>
    private readonly Dictionary<WorkKey, WorkItemRow> _rowByKey = [];

    /// <summary>画面で選んだ状態</summary>
    /// <remarks>ページを作り直しても引き継ぐためにページの外で持つ</remarks>
    private readonly WorkItemViewState _state;

    /// <summary>利用者が閉じた案件・グループ</summary>
    private readonly HashSet<WorkKey> _collapsed;

    /// <summary>利用者が開いた案件・グループ</summary>
    /// <remarks>
    /// 状態クラスと同じ集合。
    /// 既定で畳む、完了したグループを、開いたまま保つため。
    /// </remarks>
    private readonly HashSet<WorkKey> _expanded;

    /// <summary>非表示の列のキー</summary>
    private readonly HashSet<string> _hiddenColumns;

    /// <summary>隠す状態のコード番号</summary>
    /// <remarks>
    /// 保存しない。
    /// 空なら、すべての状態を出す。
    /// </remarks>
    private readonly HashSet<int> _hiddenStatuses;

    /// <summary>追加した直後で、名前を入力中の作業</summary>
    /// <remarks>
    /// 絞り込みで隠さない。
    /// 名前を確定したら、絞り込みに従う。
    /// </remarks>
    private WorkKey? _addedKey;

    /// <summary>選択欄の選択肢</summary>
    /// <remarks>コードマスタが変わらない間は同じ一覧を使い回す</remarks>
    private WorkChoices _choices = new(MmmTool.CodeMaster.Core.CodeBook.Empty);

    /// <summary>壊れたファイルを退避した知らせをもう出したか</summary>
    /// <remarks>サービスがアプリの実行中ずっと持つので、ページを開くたびには出さない。</remarks>
    private bool _recoveryMessageShown;

    /// <summary>案件マスターが空か</summary>
    /// <remarks>表示する案件が無いときの案内を決める</remarks>
    private bool _masterEmpty;

    /// <summary>ページを開いている間か</summary>
    /// <remarks>InitializeAsync から Suspend までで、離れている間はサービスの変更で表を作らない。</remarks>
    private bool _active;

    /// <summary>開いたときの読み込みが終わり表を作り終えているか</summary>
    /// <remarks>終わるまでの変更は全体を作り直す</remarks>
    private bool _synced;

    /// <summary>作っている最中か</summary>
    /// <remarks>設定の読み込みで、値の変更の処理を動かさないため。</remarks>
    private bool _initializing = true;

    /// <summary>サービスから最後に受け取った日報メモ</summary>
    /// <remarks>日付の変更で変わったかを知るため</remarks>
    private string _syncedDayNote = "";

    /// <summary>日報メモの入力欄をサービスの値に合わせている最中か</summary>
    /// <remarks>保存しないため</remarks>
    private bool _syncingDayNote;

    /// <summary>最後に始めた日報メモの保存</summary>
    /// <remarks>作業報告を開く前に終わりを待つため</remarks>
    private Task _dayNoteSave = Task.CompletedTask;

    /// <summary>表の行で、見えている行を 1 つにならしたもの</summary>
    /// <remarks>木の順</remarks>
    public ObservableCollection<WorkItemRow> Rows { get; } = [];

    /// <summary>画面に出すエラー</summary>
    public ErrorState Error { get; } = new();

    /// <summary>表示する案件を選ぶ画面の ViewModel</summary>
    public ProjectPickerViewModel ProjectPicker { get; }

    /// <summary>入力日で、実績・備考・日報メモの日</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DayNotePlaceholder))]
    public partial DateOnly InputDate { get; set; }

    /// <summary>入力日の日報メモで、入力欄の文字</summary>
    /// <remarks>フォーカスが外れたときに保存する</remarks>
    [ObservableProperty]
    public partial string DayNote { get; set; } = "";

    /// <summary>日報メモの入力欄が空のときの薄い文字で、どの日のメモかが分かるよう、入力日つき</summary>
    /// <remarks>曜日は PC の言語に依らず日本語</remarks>
    public string DayNotePlaceholder => $"{FormatDay(InputDate)} の日報メモ";

    /// <summary>入力日の実績の合計の表示</summary>
    /// <remarks>
    /// 入力日の隣に出すので、日付は付けない。
    /// 表を作り直したときに更新する。
    /// </remarks>
    [ObservableProperty]
    public partial string DayTotalText { get; private set; } = "";

    /// <summary>入力日の勤務の時間帯の表示で、9:00 ～ 21:30 の形</summary>
    /// <remarks>
    /// 実績が無いときは空。
    /// 表示する案件や「自分の担当だけ」に依らず、自分の担当の全案件の工数から作る。
    /// </remarks>
    [ObservableProperty]
    public partial string DayWorkSpanText { get; private set; } = "";

    /// <summary>勤務の時間帯の更新の通し番号</summary>
    /// <remarks>古い読み込みの結果を捨てるため</remarks>
    private int _workSpanVersion;

    /// <summary>日報メモの入力欄の最大の長さ</summary>
    public int DayNoteMaxLength => WorkItemLimits.DayNoteMaxLength;

    /// <summary>担当者を扱うか</summary>
    /// <remarks>ローカルモードは false で、担当の列と絞り込みを出さない。</remarks>
    public bool HasAssignees => _service.HasAssignees;

    /// <summary>更新ボタンを出すか</summary>
    /// <remarks>他の人の更新がある DB モードだけで、ローカルモードは false。</remarks>
    public bool CanRefresh => _service.HasAssignees;

    /// <summary>自分が担当の作業だけを表示するか</summary>
    [ObservableProperty]
    public partial bool MineOnly { get; set; }

    /// <summary>「過去の完了」の選択肢の番号</summary>
    /// <remarks>
    /// <see cref="CompletedDisplay"/> の値と同じ。
    /// 画面で選んだ値は保存しない。
    /// 状態クラス (<see cref="WorkItemViewState"/>)が引き継ぎ、起動したときの値は設定の起動時の表示 (<see cref="WorkItemDisplaySettings.PastCompleted"/>)で決まる。
    /// </remarks>
    [ObservableProperty]
    public partial int CompletedIndex { get; set; }

    /// <summary>絞り込みのボタンの文字</summary>
    /// <remarks>効いている条件があるときはその数を添える</remarks>
    [ObservableProperty]
    public partial string FilterText { get; private set; } = "絞り込み";

    /// <summary>状態の選択肢</summary>
    /// <remarks>コードマスタの表示順で、絞り込みのチェックに並べる。</remarks>
    public IReadOnlyList<WorkChoice> StatusChoices => _choices.Statuses;

    /// <summary>担当者に選べる人</summary>
    /// <remarks>先頭は未割り当て、次が自分、そのあとは表示名の順。</remarks>
    public IReadOnlyList<WorkAssignee> AssigneeChoices
    {
        get
        {
            var selectable = _service.Assignees.Where(a => a.IsSelectable).ToList();
            return
            [
                new WorkAssignee(0, "未割り当て", true),
                .. selectable.Where(a => a.UserId == _service.UserId),
                .. selectable.Where(a => a.UserId != _service.UserId),
            ];
        }
    }

    /// <summary>行が 1 つも無いか</summary>
    /// <remarks>案内を出す</remarks>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; } = true;

    /// <summary>行が無いときの案内</summary>
    /// <remarks>表示する案件を選ぶか、案件を追加するか。</remarks>
    [ObservableProperty]
    public partial string EmptyMessage { get; private set; } = "";

    /// <summary>選んだ行</summary>
    [ObservableProperty]
    public partial WorkItemRow? SelectedRow { get; set; }

    /// <summary>追加した行の名前を入力できる状態にしてほしい</summary>
    public event EventHandler<WorkItemRow>? FocusNameRequested;

    /// <summary>表示する列が変わった</summary>
    /// <remarks>起動時の読み込みを除く</remarks>
    public event EventHandler? ColumnVisibilityChanged;

    /// <summary>行の一覧を作り直した</summary>
    /// <remarks>列の幅を内容に合わせ直すため</remarks>
    public event EventHandler? RowsRebuilt;

    /// <summary>状態と進捗度・実績の食い違いを入力したセルの下に短く知らせてほしい</summary>
    public event EventHandler<WorkWarning>? WarningRaised;

    /// <summary>ViewModel を作る</summary>
    /// <param name="service">作業管理の読み書き</param>
    /// <param name="settings">設定ストア</param>
    /// <param name="dialogs">作業管理のダイアログ</param>
    /// <param name="confirm">確認ダイアログ</param>
    /// <param name="projectPicker">表示する案件を選ぶ画面の ViewModel</param>
    /// <param name="opener">リンクを開く処理</param>
    /// <param name="busyCursor">マウスカーソルを処理待ちの形にする口</param>
    /// <param name="state">画面で選んだ状態 (ページを作り直しても引き継ぐ)</param>
    public WorkItemViewModel(WorkItemService service, ISettingsStore settings, IWorkItemDialogService dialogs, IDialogService confirm, ProjectPickerViewModel projectPicker, IPathOpener opener, IBusyCursor busyCursor, WorkItemViewState state)
    {
        _busyCursor = busyCursor;
        _service = service;
        _state = state;
        _collapsed = state.Collapsed;
        _expanded = state.Expanded;
        _hiddenStatuses = state.HiddenStatuses;
        _settings = settings;
        _dialogs = dialogs;
        _confirm = confirm;
        _opener = opener;
        ProjectPicker = projectPicker;

        _hiddenColumns = [.. settings.Get(HiddenColumnsKey, "").Split(',', StringSplitOptions.RemoveEmptyEntries)];
        service.Changed += OnServiceChangedEvent;
        service.RefreshFailed += OnServiceRefreshFailed;
        service.MineOnlyChanged += OnServiceMineOnlyChanged;

        // 値の変更で表を作り直す処理が動くので、上の準備のあとに設定する
        MineOnly = settings.Get(WorkItemSettingKeys.MineOnly, false);
        CompletedIndex = (int)state.Completed;
        InputDate = state.InputDate.Resolve(service.Today);
        _initializing = false;
    }

    /// <summary>ページを開いたときに保存先から読み直して表を作り、他の人の更新の取得を始める</summary>
    /// <returns>初期化の完了を表すタスク</returns>
    public async Task InitializeAsync()
    {
        Error.Clear();
        _active = true;
        _synced = false;

        // 「自分の担当だけ」は、スケジュールでも切り替えられる。同じ設定を使う。画面を開くたびに、設定の値に合わせる。表は、作り直す
        var mineOnly = _settings.Get(WorkItemSettingKeys.MineOnly, false);
        if (mineOnly != MineOnly)
        {
            _initializing = true;
            MineOnly = mineOnly;
            _initializing = false;
        }

        // サイドバーを押した直後は、マウスがサイドバーの上にあるので、ウィンドウ全体のカーソルを砂時計にする
        await _busyCursor.RunAsync(async () =>
        {
            try
            {
                await _service.LoadAsync(InputDate);
                if (!_recoveryMessageShown && _service.RecoveryMessage is { } recovery)
                {
                    _recoveryMessageShown = true;
                    Error.Show(recovery);
                }
                await RefreshMasterAsync();
                // 行が無いときだけ、設定のある作業に、システムの今日の記録を入れる。失敗しても、上の読み込みの結果は使えるよう、最後に行う
                await _service.AddAutoEntriesAsync();
            }
            catch (DataFileException ex)
            {
                Error.Show(ex.Message);
            }
            Rebuild();
            RestoreSelection();
            _synced = _active;
        });
        _service.StartPolling();
    }

    /// <summary>引き継いだ選択行を表に戻す</summary>
    /// <remarks>
    /// ページを作り直したあとまだ選んでいる行が無いときだけ戻す。
    /// 行が無くなっていたら、何もしない。
    /// </remarks>
    private void RestoreSelection()
    {
        if (SelectedRow is null && _state.SelectedKey is { } key && _rowByKey.TryGetValue(key, out var row) && Rows.Contains(row))
        {
            SelectedRow = row;
        }
    }

    /// <summary>選んでいる行が変わったら状態クラスに覚える</summary>
    /// <param name="value">選んだ行 (選んでいなければ null)</param>
    /// <remarks>
    /// ページを作り直しても同じ行を選ぶため。
    /// ページを離れたあと (<see cref="Suspend"/>)に、画面の片付けで選択が外れても、覚えた行を消さないよう、開いている間だけ書く。
    /// </remarks>
    partial void OnSelectedRowChanged(WorkItemRow? value)
    {
        if (!_initializing && _active)
        {
            _state.SelectedKey = value?.Key;
        }
    }

    /// <summary>ページを離れたときに他の人の更新の取得を止める</summary>
    public void Suspend()
    {
        _active = false;
        _synced = false;
        _service.StopPolling();
    }

    /// <summary>サービスの変更の通知を受け取る</summary>
    /// <param name="sender">イベントの送信元</param>
    /// <param name="e">変更の内容</param>
    private void OnServiceChangedEvent(object? sender, WorkChangedEventArgs e) => OnServiceChanged(e);

    /// <summary>取り込みに失敗したことを画面のエラーに出す</summary>
    /// <param name="sender">イベントの送信元</param>
    /// <param name="message">失敗の内容</param>
    private void OnServiceRefreshFailed(object? sender, string message) => Error.Show(message);

    /// <summary>サービスの通知の購読を解除する</summary>
    /// <remarks>
    /// サービスはアプリの終了まで生きるので、購読したままだと、ページを捨てたあとも、この ViewModel とページがメモリに残り続ける。
    /// ページを開いたまま捨てられるとき (外したウィンドウを閉じる・機能をオフにする)は取得の参照も返す。
    /// </remarks>
    public void Dispose()
    {
        _service.Changed -= OnServiceChangedEvent;
        _service.RefreshFailed -= OnServiceRefreshFailed;
        _service.MineOnlyChanged -= OnServiceMineOnlyChanged;
        if (_active)
        {
            Suspend();
        }
    }

    /// <summary>列が表示されているか</summary>
    /// <param name="key">列のキー</param>
    /// <returns>表示していれば true</returns>
    public bool IsColumnVisible(string key) => !_hiddenColumns.Contains(key);

    /// <summary>列の表示・非表示を切り替えて設定に残す</summary>
    /// <param name="key">列のキー</param>
    /// <param name="isVisible">表示するか</param>
    public void SetColumnVisible(string key, bool isVisible)
    {
        if (isVisible ? !_hiddenColumns.Remove(key) : !_hiddenColumns.Add(key))
        {
            return;
        }

        _settings.SetAsync(HiddenColumnsKey, string.Join(',', _hiddenColumns)).Forget();
        ColumnVisibilityChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>入力日を前の日にする</summary>
    [RelayCommand]
    private void PreviousDay() => InputDate = InputDate.AddDays(-1);

    /// <summary>入力日を次の日にする</summary>
    [RelayCommand]
    private void NextDay() => InputDate = InputDate.AddDays(1);

    /// <summary>入力日を今日にする</summary>
    [RelayCommand]
    private void Today() => InputDate = _service.Today;

    /// <summary>他の人の更新を今すぐ取り込む</summary>
    /// <returns>取り込みの完了を表すタスク</returns>
    /// <remarks>失敗は定期的な取り込みと同じく、サービスの通知で画面に出す。</remarks>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        Error.Clear();
        await _service.RefreshNowAsync();
    }

    /// <summary>入力日が変わったら、その日の記録だけを読み直す</summary>
    /// <param name="value">新しい入力日</param>
    partial void OnInputDateChanged(DateOnly value)
    {
        if (!_initializing)
        {
            _state.InputDate.Set(value, _service.Today);
            _addedKey = null;
            ChangeDayAsync(value).Forget();
        }
    }

    /// <summary>日報メモの入力が確定したら保存する</summary>
    /// <param name="value">入力欄の文字</param>
    /// <remarks>フォーカスが外れた</remarks>
    partial void OnDayNoteChanged(string value)
    {
        if (!_initializing && !_syncingDayNote)
        {
            _dayNoteSave = CommitDayNoteAsync(InputDate, value);
            _dayNoteSave.Forget();
        }
    }

    /// <summary>日報メモを保存する</summary>
    /// <param name="date">入力した時点の入力日</param>
    /// <param name="text">入力欄の文字</param>
    /// <returns>保存の完了を表すタスク</returns>
    private async Task CommitDayNoteAsync(DateOnly date, string text)
    {
        try
        {
            if (await _service.SetDayNoteAsync(date, text) is { } error)
            {
                Error.Show(error);
                SyncDayNote(force: true);
                return;
            }
            Error.Clear();
            SyncDayNote(force: false);
        }
        catch (DataFileException ex)
        {
            Error.Show(ex.Message);
            SyncDayNote(force: true);
        }
    }

    /// <summary>入力欄の日報メモをサービスの値に合わせる</summary>
    /// <param name="force">サービスの値が前回と同じでも、入力欄を書き換えるか (保存できなかった入力を戻すとき)。</param>
    private void SyncDayNote(bool force)
    {
        var current = _service.GetDayNote();
        if (!force && current == _syncedDayNote)
        {
            return;
        }

        _syncedDayNote = current;
        _syncingDayNote = true;
        try
        {
            DayNote = current;
        }
        finally
        {
            _syncingDayNote = false;
        }
    }

    /// <summary>自分の担当だけを表示するかが変わったら、設定に残して、表を作り直す</summary>
    /// <param name="value">自分の担当だけにするか</param>
    /// <remarks>読み込みはやり直さない</remarks>
    partial void OnMineOnlyChanged(bool value)
    {
        if (_initializing)
        {
            return;
        }

        _settings.SetAsync(WorkItemSettingKeys.MineOnly, value).Forget();
        _service.NotifyMineOnlyChanged(value);
        Rebuild();
    }

    /// <summary>スケジュールで「自分の担当だけ」が変わったとき、この画面の値を合わせる</summary>
    /// <param name="sender">イベントの送信元</param>
    /// <param name="value">新しい値</param>
    /// <remarks>
    /// 設定へは変えた側が保存する。
    /// 画面が見えていなければ、次に開くときに、設定から読む。
    /// </remarks>
    private void OnServiceMineOnlyChanged(object? sender, bool value)
    {
        if (value == MineOnly)
        {
            return;
        }

        _initializing = true;
        MineOnly = value;
        _initializing = false;
        if (_active)
        {
            Rebuild();
        }
    }

    /// <summary>「完了」の選択が変わったら表を作り直す</summary>
    /// <param name="value">選択肢の番号</param>
    /// <remarks>読み込みはやり直さない</remarks>
    partial void OnCompletedIndexChanged(int value)
    {
        if (_initializing)
        {
            return;
        }

        if (Enum.IsDefined((CompletedDisplay)value))
        {
            _state.Completed = (CompletedDisplay)value;
        }
        Rebuild();
    }

    /// <summary>状態を表示するか</summary>
    /// <param name="codeNo">状態のコード番号</param>
    /// <returns>表示するなら true</returns>
    public bool IsStatusShown(int codeNo) => !_hiddenStatuses.Contains(codeNo);

    /// <summary>状態の表示・非表示を切り替えて表を作り直す</summary>
    /// <param name="codeNo">状態のコード番号</param>
    /// <param name="isShown">表示するか</param>
    /// <remarks>保存しない</remarks>
    public void SetStatusShown(int codeNo, bool isShown)
    {
        if (isShown ? !_hiddenStatuses.Remove(codeNo) : !_hiddenStatuses.Add(codeNo))
        {
            return;
        }

        _addedKey = null;
        Rebuild();
    }

    /// <summary>追加した作業の名前の入力を取りやめたときに状態の絞り込みの例外を外して、表を作り直す</summary>
    /// <param name="row">入力を取りやめた行</param>
    public void ReleaseAdded(WorkItemRow row)
    {
        if (_addedKey != row.Key)
        {
            return;
        }

        _addedKey = null;
        Rebuild();
    }

    /// <summary>開始日がまだ来ていない作業を隠すか</summary>
    public bool HideNotStarted => _state.HideNotStarted;

    /// <summary>開始日がまだ来ていない作業を隠すかを切り替えて表を作り直す</summary>
    /// <param name="hide">隠すなら true</param>
    /// <remarks>保存しない</remarks>
    public void SetHideNotStarted(bool hide)
    {
        if (_state.HideNotStarted == hide)
        {
            return;
        }

        _state.HideNotStarted = hide;
        _addedKey = null;
        Rebuild();
    }

    /// <summary>絞り込みの条件を通る作業か</summary>
    /// <param name="item">作業</param>
    /// <returns>残すなら true (すべての条件を通る作業と、名前を入力中の追加した作業)。</returns>
    /// <remarks>
    /// 隠す状態はコードマスタの選択肢から選ばれたものだけなので、選択肢に無いコードの作業は状態では隠れない。
    /// 開始日は入力日と比べ、開始日が空の作業と、開始日が入力日以前の作業は隠れない。
    /// </remarks>
    private bool KeepByFilter(WorkItem item)
        => _addedKey == new WorkKey(WorkRowKind.Work, item.Id)
        || (!_hiddenStatuses.Contains((int)item.Status)
            && !(_state.HideNotStarted && item.StartDate is { } start && start > InputDate));

    /// <summary>絞り込みを使っていないときは null、使っているときは KeepByFilter を返す</summary>
    private Func<WorkItem, bool>? ItemFilter => _hiddenStatuses.Count == 0 && !_state.HideNotStarted ? null : KeepByFilter;

    /// <summary>絞り込みのボタンの文字を効いている条件の数に合わせる</summary>
    /// <remarks>
    /// 状態の条件は隠している状態が 1 つでもあれば、1 つと数える。
    /// 開始日の条件は 1 つと数える。
    /// </remarks>
    private void UpdateFilterText()
    {
        var active = (_choices.Statuses.Any(s => _hiddenStatuses.Contains(s.CodeNo)) ? 1 : 0) + (_state.HideNotStarted ? 1 : 0);
        FilterText = active == 0 ? "絞り込み" : $"絞り込み ({active})";
    }

    /// <summary>担当者を確定する</summary>
    /// <param name="row">行 (作業)</param>
    /// <param name="userId">新しい担当者の番号 (0 は未割り当て)</param>
    /// <returns>確定の完了を表すタスク</returns>
    public async Task CommitAssigneeAsync(WorkItemRow row, int userId)
    {
        if (!row.IsLocked && userId != row.AssigneeUserId)
        {
            await UpdateItemAsync(row, item => item with { AssigneeUserId = userId });
        }
    }

    /// <summary>案件・グループを開く・閉じる</summary>
    /// <param name="row">開閉する行</param>
    /// <remarks>開閉の状態は保存しない</remarks>
    public void Toggle(WorkItemRow row)
    {
        if (row.IsExpanded)
        {
            _expanded.Remove(row.Key);
            _collapsed.Add(row.Key);
        }
        else
        {
            _collapsed.Remove(row.Key);
            _expanded.Add(row.Key);
        }
        Rebuild();
    }

    /// <summary>案件・グループを開いた状態にする</summary>
    /// <param name="key">開く行の識別</param>
    /// <returns>表示が変わる (閉じていた)なら true</returns>
    /// <remarks>
    /// 既定で畳むグループも利用者が開いたものとして覚える
    /// 作業を足して未完了に戻っても開いたままにするため
    /// </remarks>
    private bool Open(WorkKey key)
    {
        var wasOpen = _rowByKey.TryGetValue(key, out var row) && row.IsExpanded;
        _collapsed.Remove(key);
        _expanded.Add(key);
        return !wasOpen;
    }

    /// <summary>行を追加する</summary>
    /// <param name="kind">追加する行の種類</param>
    /// <param name="target">
    /// 右クリックした行で、案件・グループなら中に、作業なら同じ階層の次に追加する。
    /// 案件を追加するときは null。
    /// </param>
    /// <returns>追加の完了を表すタスク</returns>
    public async Task AddAsync(WorkRowKind kind, WorkItemRow? target)
    {
        try
        {
            WorkAddResult result;
            if (kind == WorkRowKind.Project || target is null)
            {
                result = await _service.AddProjectAsync("新しい案件");
                _masterEmpty = false;
            }
            else
            {
                var (projectId, parentGroupId, after) = target.Kind switch
                {
                    WorkRowKind.Project => (target.Id, 0, (WorkKey?)null),
                    WorkRowKind.Group when _service.GetGroup(target.Id) is { } group => (group.ProjectId, group.Id, null),
                    WorkRowKind.Work when _service.GetItem(target.Id) is { } item => (item.ProjectId, item.GroupId, target.Key),
                    _ => (0, 0, null),
                };
                if (projectId == 0)
                {
                    Error.Show("追加先は、すでに削除されています。");
                    return;
                }
                if (target.IsGroup)
                {
                    Open(target.Key);
                }

                result = await _service.AddAsync(kind, projectId, parentGroupId, after);
            }

            if (result.Error is { } error)
            {
                Error.Show(error);
                return;
            }

            Error.Clear();
            if (result.Key is { } key)
            {
                // 追加した作業が状態の絞り込みで隠れていても、名前を入力するあいだは出す
                if (key.Kind == WorkRowKind.Work && !_rowByKey.ContainsKey(key))
                {
                    _addedKey = key;
                    Rebuild();
                }
            }

            if (result.Key is { } addedKey && _rowByKey.TryGetValue(addedKey, out var row))
            {
                SelectedRow = row;
                FocusNameRequested?.Invoke(this, row);
            }
        }
        catch (DataFileException ex)
        {
            Error.Show(ex.Message);
        }
    }

    /// <summary>行を兄弟の中で上または下へ動かせるか</summary>
    /// <param name="row">行</param>
    /// <param name="delta">動かす数 (-1 で上、1 で下)。</param>
    /// <returns>
    /// 動かせれば true。
    /// 案件は、表示している案件の中で動かす。
    /// </returns>
    public bool CanShift(WorkItemRow row, int delta)
        => row.IsProject ? _service.CanShiftProject(row.Key.Id, delta) : !row.IsLocked && _service.CanShift(row.Key, delta);

    /// <summary>行を兄弟の中で上または下へ動かす</summary>
    /// <param name="row">行</param>
    /// <param name="delta">動かす数 (-1 で上、1 で下)。</param>
    /// <returns>動かしの完了を表すタスク</returns>
    public async Task ShiftAsync(WorkItemRow row, int delta)
    {
        if (row.IsLocked)
        {
            return;
        }

        try
        {
            if (row.IsProject)
            {
                await _service.ShiftProjectAsync(row.Key.Id, delta);
            }
            else
            {
                await _service.ShiftAsync(row.Key, delta);
            }
            Error.Clear();
        }
        catch (DataFileException ex)
        {
            Error.Show(ex.Message);
        }
    }

    /// <summary>移動先を選んで、行を移す</summary>
    /// <param name="row">移す行</param>
    /// <returns>移動の完了を表すタスク</returns>
    public async Task MoveAsync(WorkItemRow row)
    {
        if (row.IsLocked)
        {
            return;
        }

        var destinations = new List<MoveDestination>();
        foreach (var project in _service.BuildTree(InputDate))
        {
            destinations.Add(new MoveDestination(project.Key.Id, 0, project.Name, 0));
            AddDestinations(project.Children, project.Key.Id, row.Key, 1, destinations);
        }
        if (await _dialogs.PickDestinationAsync(destinations) is not { } destination)
        {
            return;
        }

        try
        {
            var error = await _service.MoveAsync(row.Key, destination.ProjectId, destination.GroupId);
            if (error is not null)
            {
                Error.Show(error);
                return;
            }

            Error.Clear();
            var destinationKey = destination.GroupId != 0
                ? new WorkKey(WorkRowKind.Group, destination.GroupId)
                : new WorkKey(WorkRowKind.Project, destination.ProjectId);
            if (Open(destinationKey))
            {
                Rebuild();
            }
        }
        catch (DataFileException ex)
        {
            Error.Show(ex.Message);
        }
    }

    /// <summary>確認してから行を削除する</summary>
    /// <param name="row">
    /// 削除する行で、グループまたは作業。
    /// 案件は案件の管理の画面で削除する。
    /// </param>
    /// <returns>削除の完了を表すタスク</returns>
    /// <remarks>論理削除で、グループは中身も一緒に。</remarks>
    public async Task DeleteAsync(WorkItemRow row)
    {
        if (row.IsLocked)
        {
            return;
        }

        try
        {
            var message = row.IsGroup ? $"グループ「{row.Name}」を削除します。" : $"作業「{row.Name}」を削除します。";
            if (!await _confirm.ConfirmAsync("削除の確認", message, "削除", "キャンセル"))
            {
                return;
            }

            var error = await _service.DeleteAsync(row.Key);
            if (error is null)
            {
                Error.Clear();
            }
            else
            {
                Error.Show(error);
            }
        }
        catch (DataFileException ex)
        {
            Error.Show(ex.Message);
        }
    }

    /// <summary>作業報告の画面を開く</summary>
    /// <returns>画面が閉じるまでの待機を表すタスク</returns>
    /// <remarks>
    /// 「作業報告」ボタンから開き、報告日の初期値は作業管理で開いている日。
    /// 日報メモを書いてすぐ押したときに、今書いたメモが報告に出るよう、保存が終わるのを待ってから開く。
    /// 保存は入力欄のフォーカスが外れたときに始まる。
    /// </remarks>
    [RelayCommand]
    private async Task OpenReportAsync()
    {
        await _dayNoteSave;
        await _dialogs.ShowReportAsync(InputDate);
    }

    /// <summary>案件の管理の画面を開く</summary>
    /// <returns>画面が閉じるまでの待機を表すタスク</returns>
    [RelayCommand]
    private async Task OpenProjectManagerAsync()
    {
        await _dialogs.ShowProjectManagerAsync();
        try
        {
            await RefreshMasterAsync();
            await ProjectPicker.RefreshAsync();
        }
        catch (DataFileException ex)
        {
            Error.Show(ex.Message);
        }
        Rebuild();
    }

    /// <summary>文字の入力欄の入力を確定する</summary>
    /// <param name="row">行</param>
    /// <param name="column">列のキー (Name / Start / Due / Planned / ActualDay)</param>
    /// <param name="text">入力された文字</param>
    /// <returns>確定の完了を表すタスク</returns>
    /// <remarks>
    /// 追加した作業の名前を確定したら、状態の絞り込みに従って表を作り直す。
    /// 隠れる状態の作業はここで消える。
    /// </remarks>
    public async Task CommitTextAsync(WorkItemRow row, string column, string text)
    {
        var released = column == "Name" && text.Trim().Length > 0 && _addedKey == row.Key;
        if (released)
        {
            _addedKey = null;
        }

        await CommitTextCoreAsync(row, column, text);
        if (released)
        {
            Rebuild();
        }
    }

    /// <summary>文字の入力欄の入力を確定する</summary>
    /// <param name="row">行</param>
    /// <param name="column">列のキー</param>
    /// <param name="text">入力された文字</param>
    /// <returns>確定の完了を表すタスク</returns>
    /// <remarks><see cref="CommitTextAsync"/> の本体</remarks>
    private async Task CommitTextCoreAsync(WorkItemRow row, string column, string text)
    {
        if (row.IsLocked)
        {
            return;
        }

        text = text.Trim();
        if (column == "Name" && text.Length == 0)
        {
            // 入力欄の使い回しの途中で、空の確定が来ることがある。名前は必須なので、保存せず、元に戻す
            row.Revert();
            return;
        }
        var current = column switch
        {
            "Name" => row.Name,
            "Start" => row.StartText,
            "Due" => row.DueText,
            "Planned" => row.PlannedText,
            "ActualDay" => row.ActualDayText,
            _ => text,
        };
        if (text == current)
        {
            return;
        }

        switch (column)
        {
            case "Name":
                await UpdateTextAsync(row, name: text, note: null);
                break;
            case "Start":
            case "Due":
                if (!TryParseDate(text, out var date))
                {
                    Reject(row, "日付は、2026/10/10 の形で入力してください。");
                    return;
                }
                // 開始日を期限日より後にしたら期限日を、期限日を開始日より前にしたら開始日を、入れた日に合わせる
                await UpdateItemAsync(row, item => column == "Start"
                    ? item with { StartDate = date, DueDate = date is { } s && item.DueDate is { } d && s > d ? s : item.DueDate }
                    : item with { DueDate = date, StartDate = date is { } d2 && item.StartDate is { } s2 && s2 > d2 ? d2 : item.StartDate });
                break;
            case "Planned":
                if (!TryParseHours(text, out var planned))
                {
                    Reject(row, "予定時間は、数字で入力してください。");
                    return;
                }
                await UpdateItemAsync(row, item => item with { PlannedHours = planned });
                break;
            case "ActualDay":
                if (!TryParseHours(text, out var hours))
                {
                    Reject(row, "実績は、数字で入力してください。");
                    return;
                }
                await SetRecordAsync(row, hours ?? 0, _service.GetRecord(row.Id, InputDate)?.Note ?? "", WorkWarningTrigger.Actual);
                break;
        }
    }

    /// <summary>備考の入力を確定する</summary>
    /// <param name="row">行</param>
    /// <param name="column">列のキー (Note / DayNote)</param>
    /// <param name="text">入力された文章</param>
    /// <returns>確定の完了を表すタスク</returns>
    public async Task CommitNoteAsync(WorkItemRow row, string column, string text)
    {
        if (row.IsLocked)
        {
            return;
        }

        if (column == "DayNote")
        {
            if (row.IsWork && text != row.DayNote)
            {
                await SetRecordAsync(row, _service.GetRecord(row.Id, InputDate)?.Hours ?? 0, text, WorkWarningTrigger.DayNote);
            }
        }
        else if (text != row.Note)
        {
            await UpdateTextAsync(row, name: null, note: text);
        }
    }

    /// <summary>リンクの入力を確定する</summary>
    /// <param name="row">行 (案件・グループ・作業のどれでもよい)</param>
    /// <param name="text">入力されたリンク (空にすると、リンクを消す)。</param>
    /// <returns>確定の完了を表すタスク</returns>
    public async Task CommitLinkAsync(WorkItemRow row, string text)
    {
        if (row.IsLocked)
        {
            return;
        }

        text = text.Trim();
        if (text != row.Link)
        {
            await UpdateTextAsync(row, name: null, note: null, link: text);
        }
    }

    /// <summary>作業を作業報告のどの部分から外すかを変える</summary>
    /// <param name="row">行 (作業)</param>
    /// <param name="exclusion">外す範囲</param>
    /// <returns>変更の完了を表すタスク</returns>
    /// <remarks>今と同じ値、触れない行、作業ではない行では何も書かない。</remarks>
    public async Task SetReportExclusionAsync(WorkItemRow row, WorkReportExclusion exclusion)
    {
        if (!row.IsWork || row.IsLocked || exclusion == row.ReportExclusion)
        {
            return;
        }

        await UpdateItemAsync(row, item => item with { ReportExclusion = exclusion });
    }

    /// <summary>作業の自動入力の設定を変える</summary>
    /// <param name="row">行 (作業)</param>
    /// <param name="hours">自動入力の時間 (0 以下は設定をクリアする)</param>
    /// <param name="weekdays">自動入力する曜日 (クリアするときは無視する)</param>
    /// <returns>変更の完了を表すタスク</returns>
    /// <remarks>
    /// 今と同じ値、触れない行、作業ではない行では何も書かない。
    /// 保存できたら、すぐに今日の分の自動入力を確かめる。
    /// 設定したのに、その場で入らない、を避けるため。
    /// </remarks>
    public async Task SetAutoEntryAsync(WorkItemRow row, double hours, Weekdays weekdays)
    {
        if (!row.IsWork || row.IsLocked)
        {
            return;
        }

        var (newHours, newWeekdays) = hours > 0 ? (Math.Round(hours, 2), weekdays) : (0d, Weekdays.None);
        if (newHours == row.AutoHours && newWeekdays == row.AutoWeekdays)
        {
            return;
        }

        await UpdateItemAsync(row, item => item with { AutoHours = newHours, AutoWeekdays = newWeekdays });
        if (_service.GetItem(row.Id) is not { } saved || saved.AutoHours != newHours || saved.AutoWeekdays != newWeekdays)
        {
            return;
        }

        try
        {
            await _service.AddAutoEntriesAsync();
        }
        catch (DataFileException ex)
        {
            Error.Show(ex.Message);
        }
    }

    /// <summary>入力された文字を自動入力の時間にする</summary>
    /// <param name="text">入力された文字 (空は 0 として扱う)</param>
    /// <param name="hours">時間</param>
    /// <returns>0 以上 24 以下の数として読めたとき true</returns>
    public static bool TryParseAutoHours(string text, out double hours)
    {
        hours = 0;
        text = text.Trim();
        if (text.Length == 0)
        {
            return true;
        }
        if (!TryParseHours(text, out var parsed) || parsed is not { } value || value < 0 || value > WorkItemLimits.DailyHoursMax)
        {
            return false;
        }

        hours = value;
        return true;
    }

    /// <summary>行のリンクを開く</summary>
    /// <param name="row">行</param>
    /// <returns>開く処理の完了を表すタスク</returns>
    /// <remarks>
    /// リンクが無い行では何もしない。
    /// リンクは登録されたものを種類を問わずそのまま開く。
    /// リンクの機能と同じで、開けなかったときは理由を画面に出す。
    /// </remarks>
    public async Task OpenLinkAsync(WorkItemRow row)
    {
        if (!row.HasLink)
        {
            return;
        }

        try
        {
            await _opener.OpenAsync(row.Link);
            Error.Clear();
        }
        catch (PathOpenException ex)
        {
            Error.Show(ex.Message);
        }
    }

    /// <summary>備考の入力欄に出す全文を返す</summary>
    /// <param name="row">行</param>
    /// <param name="column">列のキー (Note / DayNote)</param>
    /// <returns>備考の全文</returns>
    public static string GetNote(WorkItemRow row, string column) => column == "DayNote" ? row.DayNote : row.Note;

    /// <summary>選択欄の選択を確定する</summary>
    /// <param name="row">行</param>
    /// <param name="column">列のキー (Priority / Status / Progress)</param>
    /// <param name="index">選択位置</param>
    /// <returns>確定の完了を表すタスク</returns>
    public async Task CommitChoiceAsync(WorkItemRow row, string column, int index)
    {
        if (index < 0 || row.IsLocked)
        {
            return;
        }

        switch (column)
        {
            case "Priority" when index < row.Choices.Priorities.Count && index != row.PriorityIndex:
                await UpdateItemAsync(row, item => item with { Priority = (WorkItemPriority)row.Choices.Priorities[index].CodeNo });
                break;
            case "Status" when index < row.Choices.Statuses.Count && index != row.StatusIndex:
                await UpdateItemAsync(row, item => item with { Status = (WorkItemStatus)row.Choices.Statuses[index].CodeNo }, warn: WorkWarningTrigger.Status);
                break;
            case "Progress" when index < row.Choices.Progresses.Count && index != row.ProgressIndex:
                await UpdateItemAsync(row, item => item with { ProgressCodeNo = row.Choices.Progresses[index].CodeNo }, warn: WorkWarningTrigger.Progress);
                break;
        }
    }

    /// <summary>名前・備考・リンクを行の種類に合わせて更新する</summary>
    /// <param name="row">行</param>
    /// <param name="name">新しい名前 (変えないなら null)</param>
    /// <param name="note">新しい備考 (変えないなら null)</param>
    /// <param name="link">
    /// 新しいリンク。
    /// 変えないなら null で、空文字はリンクを消す。
    /// </param>
    /// <returns>更新の完了を表すタスク</returns>
    private async Task UpdateTextAsync(WorkItemRow row, string? name, string? note, string? link = null)
    {
        try
        {
            string? error;
            switch (row.Kind)
            {
                case WorkRowKind.Project:
                    error = await _service.UpdateProjectAsync(row.Id, name, link, note);
                    break;
                case WorkRowKind.Group when _service.GetGroup(row.Id) is { } group:
                    error = await _service.UpdateGroupAsync(group with { Name = name ?? group.Name, Link = link ?? group.Link, Note = note ?? group.Note });
                    break;
                case WorkRowKind.Work when _service.GetItem(row.Id) is { } item:
                    error = await _service.UpdateItemAsync(item with { Name = name ?? item.Name, Link = link ?? item.Link, Note = note ?? item.Note }, InputDate);
                    break;
                default:
                    return;
            }
            AcceptOrReject(row, error);
        }
        catch (DataFileException ex)
        {
            Reject(row, ex.Message);
        }
    }

    /// <summary>作業の項目を更新する</summary>
    /// <param name="row">行 (作業)</param>
    /// <param name="change">今の作業から、更新後の作業を作る処理。</param>
    /// <param name="warn">保存できたあと、食い違いを確かめるきっかけ (知らせない更新は null)。</param>
    /// <returns>更新の完了を表すタスク</returns>
    private async Task UpdateItemAsync(WorkItemRow row, Func<WorkItem, WorkItem> change, WorkWarningTrigger? warn = null)
    {
        if (_service.GetItem(row.Id) is not { } item)
        {
            return;
        }

        try
        {
            if (AcceptOrReject(row, await _service.UpdateItemAsync(change(item), InputDate)) && warn is { } trigger)
            {
                Warn(row, trigger);
            }
        }
        catch (DataFileException ex)
        {
            Reject(row, ex.Message);
        }
    }

    /// <summary>日ごとの記録を保存する</summary>
    /// <param name="row">行</param>
    /// <param name="hours">入力日の実績</param>
    /// <param name="note">入力日の備考</param>
    /// <param name="trigger">確定した入力 (Actual か DayNote)</param>
    /// <returns>保存の完了を表すタスク</returns>
    private async Task SetRecordAsync(WorkItemRow row, double hours, string note, WorkWarningTrigger trigger)
    {
        try
        {
            if (AcceptOrReject(row, await _service.SetRecordAsync(row.Id, InputDate, hours, note)))
            {
                // 入れた値 (実績は 0 より大きい値・備考は空ではない文)のときだけ確かめる
                var entered = trigger == WorkWarningTrigger.Actual ? hours > 0 : note.Length > 0;
                if (entered)
                {
                    Warn(row, trigger);
                }
            }
        }
        catch (DataFileException ex)
        {
            Reject(row, ex.Message);
        }
    }

    /// <summary>保存の結果に合わせて、エラーを消すか、入力を受け入れずに戻す</summary>
    /// <param name="row">行</param>
    /// <param name="error">
    /// 入力の誤りのメッセージ
    /// 保存できたときは null
    /// </param>
    /// <returns>保存できたとき true</returns>
    private bool AcceptOrReject(WorkItemRow row, string? error)
    {
        if (error is null)
        {
            Error.Clear();
            return true;
        }

        Reject(row, error);
        return false;
    }

    /// <summary>保存した作業に入力したきっかけの食い違いがあれば、入力したセルの下に知らせてほしいと伝える</summary>
    /// <param name="row">行 (作業)</param>
    /// <param name="trigger">確定した入力 (吹き出しはその入力のセルの下に出す)</param>
    private void Warn(WorkItemRow row, WorkWarningTrigger trigger)
    {
        if (_service.GetItem(row.Id) is { } item && WorkItemWarnings.Check(item, _service.Codes, trigger, InputDate) is { } message)
        {
            var columnKey = trigger switch
            {
                WorkWarningTrigger.Status => "Status",
                WorkWarningTrigger.Progress => "Progress",
                WorkWarningTrigger.DayNote => "DayNote",
                _ => "ActualDay",
            };
            WarningRaised?.Invoke(this, new WorkWarning(row, columnKey, message));
        }
    }

    /// <summary>入力を受け入れず、理由を出して、入力欄を保存されている値に戻す</summary>
    /// <param name="row">行</param>
    /// <param name="message">理由</param>
    private void Reject(WorkItemRow row, string message)
    {
        Error.Show(message);
        row.Revert();
    }

    /// <summary>入力日を変えたあとその日の記録を読み直す</summary>
    /// <param name="day">新しい入力日</param>
    /// <returns>読み込みの完了を表すタスク</returns>
    private async Task ChangeDayAsync(DateOnly day)
    {
        // 開閉の記録は、入力日ごとに既定 (完了して日がたったグループは畳む)から始める
        _expanded.Clear();
        _collapsed.Clear();
        try
        {
            await _service.SetDayAsync(day);
            // 入力日をシステムの今日に合わせたときも、今日の分の自動入力を確かめる
            if (day == _service.Today)
            {
                await _service.AddAutoEntriesAsync();
            }
        }
        catch (DataFileException ex)
        {
            Error.Show(ex.Message);
        }
        Rebuild();
    }

    /// <summary>案件マスターが空かを確かめる</summary>
    /// <returns>確認の完了を表すタスク</returns>
    /// <exception cref="DataFileException">読み込みに失敗した</exception>
    private async Task RefreshMasterAsync() => _masterEmpty = (await _service.SearchProjectsAsync("", false, false, false, 0, 1)).Count == 0;

    /// <summary>木構造から見えている行の一覧を作り直す</summary>
    /// <remarks>
    /// 同じ行は使い回して値だけを書き換え、行の増減・並びの変更は差分だけを一覧に反映する。
    /// 入力欄の位置とフォーカスを保つため。
    /// </remarks>
    private void Rebuild()
    {
        if (!ReferenceEquals(_choices.Book, _service.Codes))
        {
            _choices = new WorkChoices(_service.Codes);

            // 選択肢から外れた状態 (論理削除)は、チェックから外せなくなるので、隠す状態からも外す
            if (_choices.Statuses.Count > 0)
            {
                _hiddenStatuses.IntersectWith(_choices.Statuses.Select(s => s.CodeNo));
            }
        }
        UpdateFilterText();

        SyncDayNote(force: false);

        var target = new List<WorkItemRow>();
        var alive = new HashSet<WorkKey>();
        foreach (var root in _service.BuildTree(InputDate, MineOnly, (CompletedDisplay)CompletedIndex, ItemFilter))
        {
            Visit(root, 0, target, alive);
        }

        TreeGridRowSync.Sync(Rows, target);

        foreach (var key in _rowByKey.Keys.Where(key => !alive.Contains(key)).ToList())
        {
            _rowByKey.Remove(key);
        }
        AfterRowsChanged();
    }

    /// <summary>行の一覧が変わったあとの後始末</summary>
    private void AfterRowsChanged()
    {
        IsEmpty = Rows.Count == 0;
        EmptyMessage = !IsEmpty || _service.HasVisibleProjects ? "" : _masterEmpty ? "「案件の管理」から、案件を追加してください" : "表示する案件を選んでください";
        if (SelectedRow is not null && !Rows.Contains(SelectedRow))
        {
            SelectedRow = null;
        }
        UpdateDayTotals();
        RowsRebuilt?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>入力日の実績の合計をサービスの内容から作り直す</summary>
    /// <remarks>
    /// 表の行ではなく記録から数えるので、「過去の完了」で隠した作業も数える。
    /// 「自分の担当だけ」には従う。
    /// </remarks>
    private void UpdateDayTotals()
    {
        var total = _service.BuildDayTotal(MineOnly);
        DayTotalText = $"実績合計 {WorkItemRow.FormatHours(total)} 時間 ({WorkItemRow.FormatHoursAndMinutes(total)})";
        _ = UpdateDayWorkSpanAsync();
    }

    /// <summary>入力日の勤務の時間帯を保存先から読んだ、自分の担当の全案件の工数の合計から作り直す</summary>
    /// <returns>更新の完了を表すタスク</returns>
    /// <remarks>
    /// 実績の合計 (表示の設定に従う)とは別に読む。
    /// 「9 時から働いて何時まで」は自分 1 人の時間で、表示の設定で変わってはいけないため。
    /// 続けて呼ばれたときは最後の呼び出しの結果だけを反映する。
    /// </remarks>
    private async Task UpdateDayWorkSpanAsync()
    {
        var version = ++_workSpanVersion;
        try
        {
            var hours = await _service.GetMyDayHoursAsync();
            if (version == _workSpanVersion)
            {
                DayWorkSpanText = WorkDaySpan.Format(hours);
            }
        }
        catch (DataFileException ex)
        {
            if (version == _workSpanVersion)
            {
                DayWorkSpanText = "";
                Error.Show(ex.Message);
            }
        }
    }

    /// <summary>日付を曜日つきの表示にする</summary>
    /// <param name="date">日付</param>
    /// <returns>
    /// 2026/10/13 (火) の形
    /// 曜日は PC の言語に依らず日本語
    /// </returns>
    private static string FormatDay(DateOnly date) => date.ToString("yyyy/MM/dd (ddd)", CultureInfo.GetCultureInfo("ja-JP"));

    /// <summary>完了して日がたったものか</summary>
    /// <param name="node">木の行</param>
    /// <returns>そうなら true</returns>
    private bool IsPastFinished(WorkNode node)
        => node.Summary.IsFinishedBefore(InputDate);

    /// <summary>行が開いているか</summary>
    /// <param name="node">木の行</param>
    /// <returns>開いていれば true</returns>
    /// <remarks>
    /// 中身がすべて完了して日がたったグループは既定で畳む
    /// 利用者が開いたら開く
    /// 作業が 1 件も無いグループ (空)が下にあるときは畳まない
    /// 消えたように見えないため
    /// </remarks>
    private bool IsExpanded(WorkNode node)
    {
        var collapsedByDefault = node.Key.Kind == WorkRowKind.Group && IsPastFinished(node)
            && !node.Children.SelectMany(c => c.SelfAndDescendants()).Any(n => n.Key.Kind == WorkRowKind.Group && n.Summary.WorkCount == 0);
        return _expanded.Contains(node.Key) || (!_collapsed.Contains(node.Key) && !collapsedByDefault);
    }

    /// <summary>木の行から、表の行を使い回しで作り、見えている行を木の順に並べる</summary>
    /// <param name="node">木の行</param>
    /// <param name="level">字下げの段</param>
    /// <param name="target">見えている行の並び (ここに足す)</param>
    /// <param name="alive">使っている行の識別 (ここに足す)</param>
    private void Visit(WorkNode node, int level, List<WorkItemRow> target, HashSet<WorkKey> alive)
    {
        var visibleChildren = node.Children;
        if (!_rowByKey.TryGetValue(node.Key, out var row))
        {
            row = new WorkItemRow(node.Key);
            _rowByKey[node.Key] = row;
        }

        var expanded = IsExpanded(node);
        row.Update(
            node,
            level,
            visibleChildren.Count > 0,
            expanded,
            node.Item is { } item ? _service.GetRecord(item.Id, InputDate) : null,
            _choices,
            node.Item is { } work ? _service.AssigneeName(work.AssigneeUserId) : "",
            node.Item is not null && IsPastFinished(node),
            node.Item is not null ? node.Summary.OverdueDays(InputDate) : 0);
        alive.Add(node.Key);
        target.Add(row);
        if (expanded)
        {
            foreach (var child in visibleChildren)
            {
                Visit(child, level + 1, target, alive);
            }
        }
        else
        {
            // 閉じている間も、行は使い回せるよう残す
            foreach (var child in visibleChildren.SelectMany(c => c.SelfAndDescendants()))
            {
                alive.Add(child.Key);
            }
        }
    }

    /// <summary>サービスの内容が変わったときに表を更新する</summary>
    /// <param name="args">変更の内容</param>
    /// <remarks>
    /// 表示する案件の変更はその案件の行だけで応える。
    /// ページを開いていない間は作らない。
    /// 開くたびに読み直して作るため。
    /// スケジュールでの付け外しのたびに見えていない表を作り直さないため。
    /// 案件の中身はほかの案件に依存しないので、外した案件は行のかたまりを抜くだけ、加えた案件はその案件の分だけ作って、案件の並び順の位置へ差し込む。
    /// 外した案件のうち、閉じていて表に出ていなかった行は次に全体を作り直すときに、使い回しの置き場から外れる。
    /// </remarks>
    private void OnServiceChanged(WorkChangedEventArgs args)
    {
        if (!_active)
        {
            return;
        }

        var handled = _synced && args.Kind switch
        {
            WorkChangeKind.ProjectHidden => RemoveProjectRows(args.ProjectId),
            WorkChangeKind.ProjectShown => InsertProjectRows(args.ProjectId),
            _ => false,
        };
        if (!handled)
        {
            Rebuild();
        }
    }

    /// <summary>外した案件の行のかたまりを表から抜く</summary>
    /// <param name="projectId">案件の番号</param>
    /// <returns>反映できたら true (表に出ていない案件は反映できなかったことにして、全体を作り直す)。</returns>
    private bool RemoveProjectRows(int projectId)
    {
        if (ProjectBlockRows.Remove(Rows, projectId) is not { } removed)
        {
            return false;
        }

        foreach (var row in removed)
        {
            _rowByKey.Remove(row.Key);
        }
        AfterRowsChanged();
        return true;
    }

    /// <summary>加えた案件の行のかたまりを作り、案件の並び順の位置へ差し込む</summary>
    /// <param name="projectId">案件の番号</param>
    /// <returns>反映できたら true (案件を読み込んでいないとき・すでに表に出ているときは false)</returns>
    private bool InsertProjectRows(int projectId)
    {
        if (_rowByKey.ContainsKey(new WorkKey(WorkRowKind.Project, projectId))
            || _service.BuildProjectTree(projectId, InputDate, MineOnly, (CompletedDisplay)CompletedIndex, ItemFilter) is not { } node)
        {
            return false;
        }

        var target = new List<WorkItemRow>();
        Visit(node, 0, target, []);
        ProjectBlockRows.Insert(Rows, target, _service.ProjectOrder);
        AfterRowsChanged();
        return true;
    }

    /// <summary>移動先の選択肢にグループを木の順に足す</summary>
    /// <param name="nodes">並べる行</param>
    /// <param name="projectId">案件の番号</param>
    /// <param name="excluded">
    /// 選択肢に出さない行で、移す行。
    /// その中も出さない。
    /// </param>
    /// <param name="level">字下げの段</param>
    /// <param name="destinations">足し先</param>
    private static void AddDestinations(IReadOnlyList<WorkNode> nodes, int projectId, WorkKey excluded, int level, List<MoveDestination> destinations)
    {
        foreach (var node in nodes.Where(n => n.Key.Kind == WorkRowKind.Group && n.Key != excluded))
        {
            destinations.Add(new MoveDestination(projectId, node.Key.Id, node.Name, level));
            AddDestinations(node.Children, projectId, excluded, level + 1, destinations);
        }
    }

    /// <summary>入力された文字を日付にする</summary>
    /// <param name="text">入力された文字 (空は日付なし)</param>
    /// <param name="date">
    /// 日付
    /// 空なら null
    /// </param>
    /// <returns>読めたとき (空も含む) true</returns>
    private static bool TryParseDate(string text, out DateOnly? date)
    {
        date = null;
        if (text.Length == 0)
        {
            return true;
        }
        if (DateOnly.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            date = parsed;
            return true;
        }
        return false;
    }

    /// <summary>入力された文字を時間にする</summary>
    /// <param name="text">入力された文字 (空は時間なし)</param>
    /// <param name="hours">
    /// 時間
    /// 空なら null
    /// </param>
    /// <returns>読めたとき (空も含む) true</returns>
    private static bool TryParseHours(string text, out double? hours)
    {
        hours = null;
        if (text.Length == 0)
        {
            return true;
        }
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var parsed) && double.IsFinite(parsed))
        {
            hours = parsed;
            return true;
        }
        return false;
    }
}
