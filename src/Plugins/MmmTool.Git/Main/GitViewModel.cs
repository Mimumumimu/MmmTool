using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MmmSdk.Core.Components.Git;
using MmmSdk.Core.Components.Logging;
using MmmSdk.Core.Components.Storage;
using MmmSdk.Core.Utilities;
using MmmSdk.WinUI.Components.Dialogs;
using MmmSdk.WinUI.Components.Errors;
using MmmSdk.WinUI.Controls;
using MmmTool.Git.Core;

namespace MmmTool.Git.Main;

/// <summary>Git 管理のページの ViewModel</summary>
/// <param name="repository">監視フォルダの保存先</param>
/// <param name="folderPicker">フォルダの選択</param>
/// <param name="log">エラーのログ</param>
public sealed partial class GitViewModel(IGitSettingsRepository repository, IFolderPickerService folderPicker, ErrorLog log) : ObservableObject, IDisposable
{
    /// <summary>同時に読むリポジトリの数</summary>
    /// <remarks>リポジトリが多くても PC と相手のサーバーを重くしないため</remarks>
    private const int Parallelism = 4;

    /// <summary>ページを捨てたら処理を止める</summary>
    private readonly CancellationTokenSource _disposed = new();

    /// <summary>閉じているフォルダ</summary>
    private readonly HashSet<string> _collapsed = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>確認の失敗の表示</summary>
    private const string FetchFailedText = "リモートを確認できませんでした (fetch)";

    /// <summary>git.exe が無いときの表示</summary>
    private const string GitMissingText = "Git が見つかりません。Git for Windows をインストールしてから、更新ボタンを押してください。";

    /// <summary>確認に失敗したリポジトリ</summary>
    private readonly HashSet<string> _fetchFailed = new(StringComparer.OrdinalIgnoreCase);

    // 2 つの枠は破棄しない。ページを捨てたあとも、途中の処理が枠を返すため。
    /// <summary>同時に読む数の枠</summary>
    /// <remarks>一覧全体の更新と行の更新で共有する</remarks>
    private readonly SemaphoreSlim _gate = new(Parallelism);

    /// <summary>手元だけの読み直しで同時に読む数の枠</summary>
    private readonly SemaphoreSlim _reloadGate = new(Parallelism);

    /// <summary>更新の順番待ちか途中のリポジトリ</summary>
    /// <remarks>同じリポジトリを重ねて確認しないため</remarks>
    private readonly HashSet<string> _busy = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>確認の日時を保存するまで待つ時間</summary>
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(3);

    /// <summary>保存していない確認の日時があるか</summary>
    private bool _hasNewFetchedAt;

    /// <summary>確認の日時の保存を待っている途中か</summary>
    private bool _isSaveScheduled;

    /// <summary>ページを一度開いたか</summary>
    private bool _isOpened;

    /// <summary>読み取りの途中か</summary>
    private bool _isReading;

    /// <summary>読み取りの途中で呼ばれた読み直し</summary>
    private (bool Fetch, bool AllowPrompt)? _pending;

    /// <summary>ログに残した失敗</summary>
    /// <remarks>つながらない間は開くたびに失敗するので、同じ失敗はアプリの起動中に 1 回だけ残す。</remarks>
    private readonly HashSet<string> _logged = [];

    /// <summary>監視フォルダごとの階層</summary>
    private List<GitTreeNode> _roots = [];

    /// <summary>フォルダごとの行</summary>
    /// <remarks>開閉しても読み取った状態が消えないよう、行を使い回す。</remarks>
    private Dictionary<GitTreeNode, GitRow> _rowsByNode = [];

    /// <summary>保存内容</summary>
    private GitSettings _settings = new();

    /// <summary>保存内容を読み込めたか</summary>
    private bool _isLoaded;

    /// <summary>見えている行</summary>
    public ObservableCollection<GitRow> Rows { get; } = [];

    /// <summary>監視フォルダ</summary>
    public ObservableCollection<string> Folders { get; } = [];

    /// <summary>対象外のフォルダ</summary>
    public ObservableCollection<string> ExcludedFolders { get; } = [];

    /// <summary>対象外があるか</summary>
    [ObservableProperty]
    public partial bool HasExcluded { get; private set; }

    /// <summary>エラーの表示</summary>
    public ErrorState Error { get; } = new();

    /// <summary>リモートも確認する更新の途中か</summary>
    /// <remarks>手元だけの読み直しはすぐ終わるので、画面の表示と操作を変えない。</remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle), nameof(CanEditFolders))]
    public partial bool IsFetching { get; private set; }

    /// <summary>監視フォルダと対象外を変えられるか</summary>
    /// <remarks>
    /// 行の更新の途中で一覧を作り直すと途中の表示が消えるので、
    /// その間も変えられないようにする。
    /// </remarks>
    public bool CanEditFolders => !IsFetching && _busy.Count == 0;

    /// <summary>操作できるか</summary>
    public bool IsIdle => !IsFetching;

    /// <summary>一覧が空のときの案内</summary>
    /// <remarks>行があれば空文字</remarks>
    [ObservableProperty]
    public partial string EmptyMessage { get; private set; } = "";

    /// <summary>監視フォルダが 1 つも無いか</summary>
    [ObservableProperty]
    public partial bool HasNoFolders { get; private set; }

    /// <summary>ページを表示したときに読み込む</summary>
    /// <returns>読み直しの完了を表すタスク</returns>
    /// <remarks>
    /// 最初の 1 回はリモートも確認する。
    /// 2 回目からは手元だけを読み直す。
    /// 項目を切り替えるたびに更新が走らないよう、リモートへは問い合わせない。
    /// 確認が進んでいる間は手元も読むので重ねない。
    /// 利用者の操作ではないので認証の入力画面を出さない。
    /// </remarks>
    public Task OpenAsync()
    {
        if (!_isOpened)
        {
            _isOpened = true;
            return RefreshAsync(fetch: true, allowPrompt: false);
        }

        return IsFetching ? Task.CompletedTask : ReloadAsync();
    }

    /// <summary>行の下のリポジトリだけを読み直して確認する</summary>
    /// <param name="row">対象の行</param>
    /// <returns>確認の完了を表すタスク</returns>
    /// <remarks>リポジトリの行はそのリポジトリだけ、フォルダの行は下の全部を確認する。</remarks>
    public async Task UpdateAsync(GitRow row)
    {
        static IEnumerable<GitTreeNode> Repositories(GitTreeNode node)
            => node.IsRepository ? [node] : node.Children.SelectMany(Repositories);

        var targets = Repositories(row.Node).Select(n => _rowsByNode.GetValueOrDefault(n)).OfType<GitRow>().ToList();
        var cancellationToken = _disposed.Token;
        try
        {
            var client = await Task.Run(GitClient.Locate, cancellationToken);
            if (client is null)
            {
                Error.Show(GitMissingText);
                return;
            }

            await UpdateRowsAsync(client, targets, fetch: true, allowPrompt: true, fetchWithoutUpstream: true, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // ページを捨てたので、続きは要らない
        }
    }

    /// <summary>手元の状態だけを読み直す</summary>
    /// <returns>読み直しの完了を表すタスク</returns>
    /// <remarks>リモートへは問い合わせない</remarks>
    public Task ReloadAsync() => RefreshAsync(fetch: false, allowPrompt: false);

    /// <summary>1 つのリポジトリの未コミットの一覧を読む</summary>
    /// <param name="row">対象の行</param>
    /// <returns>
    /// 変更のあるファイルの一覧
    /// 読めなければ null
    /// </returns>
    /// <remarks>全部の行の一覧を持ち続けないように開くたびに読む</remarks>
    public async Task<IReadOnlyList<GitChange>?> ReadChangesAsync(GitRow row)
    {
        var client = await Task.Run(GitClient.Locate);
        return client is null ? null : await Task.Run(() => client.ReadChangesAsync(row.FullPath));
    }

    /// <summary>読み直してリモートの更新を確認する</summary>
    /// <returns>確認の完了を表すタスク</returns>
    [RelayCommand]
    private Task CheckAsync() => RefreshAsync(fetch: true, allowPrompt: true);

    /// <summary>監視フォルダを足す</summary>
    /// <returns>追加の完了を表すタスク</returns>
    [RelayCommand]
    private async Task AddFolderAsync()
    {
        if (!CanEditFolders || await folderPicker.PickFolderAsync() is not { } folder)
        {
            return;
        }

        // 重なる監視フォルダは、同じリポジトリが 2 回出るので足さない
        if (_settings.Folders.Any(f => IsSameOrInside(f, folder) || IsSameOrInside(folder, f)))
        {
            Error.Show("監視フォルダと重なるフォルダは追加できません。");
            return;
        }

        _settings.Folders.Add(folder);
        await SaveAndRefreshAsync();
    }

    /// <summary>監視フォルダを外す</summary>
    /// <param name="folder">外すフォルダ</param>
    /// <returns>削除の完了を表すタスク</returns>
    /// <remarks>一覧から外すだけでフォルダは残る</remarks>
    public async Task RemoveFolderAsync(string folder)
    {
        if (CanEditFolders && _settings.Folders.Remove(folder))
        {
            await SaveAndRefreshAsync();
        }
    }

    /// <summary>フォルダを対象外にする</summary>
    /// <param name="row">対象外にする行</param>
    /// <returns>保存と読み直しの完了を表すタスク</returns>
    /// <remarks>下の階層も一覧に出なくなる</remarks>
    public async Task ExcludeAsync(GitRow row)
    {
        if (CanEditFolders && !_settings.Excluded.Contains(row.FullPath, StringComparer.OrdinalIgnoreCase))
        {
            _settings.Excluded.Add(row.FullPath);
            await SaveAndRefreshAsync();
        }
    }

    /// <summary>対象外を戻す</summary>
    /// <param name="folder">戻すフォルダ</param>
    /// <returns>保存と読み直しの完了を表すタスク</returns>
    public async Task RestoreAsync(string folder)
    {
        if (CanEditFolders && _settings.Excluded.Remove(folder))
        {
            await SaveAndRefreshAsync();
        }
    }

    /// <summary>行の開閉を切り替える</summary>
    /// <param name="row">切り替える行</param>
    public void Toggle(GitRow row)
    {
        row.IsExpanded = !row.IsExpanded;
        if (row.IsExpanded)
        {
            _collapsed.Remove(row.FullPath);
        }
        else
        {
            _collapsed.Add(row.FullPath);
        }
        ShowRows();
    }

    /// <summary>設定を保存して読み直す</summary>
    /// <returns>読み直しの完了を表すタスク</returns>
    private async Task SaveAndRefreshAsync()
    {
        var failure = await SaveSettingsAsync();
        ShowFolders();
        await RefreshAsync(fetch: true, allowPrompt: false);
        // 読み直しがエラーの表示を消すので、あとで出す
        if (failure is not null)
        {
            Error.Show(failure);
        }
    }

    /// <summary>保存内容を書き出す</summary>
    /// <returns>
    /// 失敗の理由
    /// 成功なら null
    /// </returns>
    /// <remarks>
    /// 書き出しは画面のスレッドの外で進むので、途中で変わらない写しを渡す。
    /// 監視フォルダの外になった確認の日時は残さない。
    /// </remarks>
    private async Task<string?> SaveSettingsAsync()
    {
        var snapshot = new GitSettings
        {
            Folders = [.. _settings.Folders],
            Excluded = [.. _settings.Excluded],
            FetchedAt = _settings.FetchedAt
                .Where(p => _settings.Folders.Any(f => IsSameOrInside(f, p.Key)))
                .ToDictionary(),
        };
        _hasNewFetchedAt = false;
        try
        {
            await repository.SaveAsync(snapshot);
            return null;
        }
        catch (DataFileException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>確認の日時を少し待ってからまとめて保存する</summary>
    /// <returns>保存の完了を表すタスク</returns>
    /// <remarks>
    /// 全部の確認が終わる前にアプリを終えても残るように、途中でも保存する。
    /// 1 件ごとに書き直さないよう、待つ間の分はまとめる。
    /// </remarks>
    private async Task SaveLaterAsync()
    {
        if (_isSaveScheduled)
        {
            return;
        }

        _isSaveScheduled = true;
        await Task.Delay(SaveDelay);
        _isSaveScheduled = false;
        // 捨てたあとの分は、捨てるときに保存済み。古い内容で新しい保存を上書きしない
        if (!_disposed.IsCancellationRequested && _hasNewFetchedAt && await SaveSettingsAsync() is { } failure)
        {
            Error.Show(failure);
        }
    }

    /// <summary>同じフォルダか中のフォルダか</summary>
    /// <param name="parent">外側のフォルダ</param>
    /// <param name="folder">調べるフォルダ</param>
    /// <returns><paramref name="folder"/> が同じか中にあれば true</returns>
    private static bool IsSameOrInside(string parent, string folder)
    {
        var relative = Path.GetRelativePath(parent, folder);
        return relative == "."
            || (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    /// <summary>リポジトリを探して状態を読む</summary>
    /// <param name="fetch">リモートの更新も確認するか</param>
    /// <param name="allowPrompt">認証の入力画面を出してよいか</param>
    /// <returns>読み直しの完了を表すタスク</returns>
    /// <remarks>
    /// 途中で呼ばれた分は終わってからもう 1 回だけ読み直す。
    /// フォルダの選択から戻ったときの読み直しと、追加の読み直しが重なるため。
    /// </remarks>
    private async Task RefreshAsync(bool fetch, bool allowPrompt)
    {
        if (_isReading)
        {
            _pending = (fetch || _pending is { Fetch: true }, allowPrompt || _pending is { AllowPrompt: true });
            return;
        }

        _isReading = true;
        try
        {
            // 自動の読み直しでは、操作の失敗の表示を消さない
            if (fetch)
            {
                Error.Clear();
            }

            (bool Fetch, bool AllowPrompt)? next = (fetch, allowPrompt);
            while (next is { } request)
            {
                _pending = null;
                IsFetching = request.Fetch;
                await ReadAllAsync(request.Fetch, request.AllowPrompt, _disposed.Token);
                next = _pending;
            }
        }
        catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
        {
            // ページを捨てたので、続きは要らない
        }
        finally
        {
            _isReading = false;
            IsFetching = false;
        }
    }

    /// <summary>全部の監視フォルダを読む</summary>
    /// <param name="fetch">リモートの更新も確認するか</param>
    /// <param name="allowPrompt">認証の入力画面を出してよいか</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>読み取りの完了を表すタスク</returns>
    private async Task ReadAllAsync(bool fetch, bool allowPrompt, CancellationToken cancellationToken)
    {
        await LoadSettingsAsync(cancellationToken);

        var client = await Task.Run(GitClient.Locate, cancellationToken);
        if (client is null)
        {
            Error.Show(GitMissingText);
            return;
        }

        var folders = _settings.Folders.ToList();
        var excluded = _settings.Excluded.ToList();
        var roots = await Task.Run(
            () => folders.Select(f => GitTreeNode.Build(f, GitRepositoryFinder.Find(
                f, d => excluded.Any(e => IsSameOrInside(e, d)), cancellationToken))).ToList(),
            cancellationToken);
        // 構成が同じなら行を使い回して、選んだ行とスクロールの位置を保つ
        if (!CanKeepRows(roots))
        {
            _roots = roots;
            CreateRows();
        }
        ShowRows();

        var targets = _rowsByNode.Values.Where(r => r.Node.IsRepository).ToList();
        await UpdateRowsAsync(client, targets, fetch, allowPrompt, fetchWithoutUpstream: false, cancellationToken);
    }

    /// <summary>リポジトリの行を読み直す</summary>
    /// <param name="client">git の呼び出し</param>
    /// <param name="rows">対象の行</param>
    /// <param name="fetch">リモートの更新も確認するか</param>
    /// <param name="allowPrompt">認証の入力画面を出してよいか</param>
    /// <param name="fetchWithoutUpstream">追跡するリモートのブランチが無い行も確認するか</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>読み直しの完了を表すタスク</returns>
    /// <remarks>
    /// サーバーの応答を待たずに手元の状態が出るよう、全部の行の手元を読んでからリモートを確認する。
    /// 手元だけの読み直しは利用者の操作ではないので、ボタンは押せるままにする。
    /// </remarks>
    private async Task UpdateRowsAsync(GitClient client, List<GitRow> rows, bool fetch, bool allowPrompt, bool fetchWithoutUpstream, CancellationToken cancellationToken)
    {
        var targets = fetch ? rows.Where(r => _busy.Add(r.FullPath)).ToList() : rows;
        OnPropertyChanged(nameof(CanEditFolders));
        // 手元だけの読み直しは、行の更新が出している途中の表示を変えない
        if (fetch)
        {
            foreach (var row in targets)
            {
                row.IsBusy = true;
            }
        }
        // 手元だけの読み直しは、順番を待っている確認の後ろに並ばせない
        var gate = fetch ? _gate : _reloadGate;

        void Finish(GitRow row)
        {
            if (fetch)
            {
                _busy.Remove(row.FullPath);
                row.IsBusy = false;
                OnPropertyChanged(nameof(CanEditFolders));
            }
        }

        var needsFetch = await Task.WhenAll(targets.Select(async row =>
        {
            var needs = false;
            await RunInGateAsync(gate, async () =>
            {
                // 手元だけの読み直しは、行の更新が出している途中の輪を変えない
                if (fetch || !_busy.Contains(row.FullPath))
                {
                    row.IsReadingLocal = true;
                }
                var status = await ReadLocalAsync(client, row, yieldToUpdate: !fetch, cancellationToken);
                if (fetch || !_busy.Contains(row.FullPath))
                {
                    row.IsReadingLocal = false;
                }
                // 一覧全体の確認では、追跡するリモートのブランチが無い行は出す数が無いので問い合わせない
                needs = fetch && status is not null && (fetchWithoutUpstream || status.Behind is not null);
                // 問い合わせない行には、前の確認の失敗を出し続ける
                if (!needs && status is not null && !_busy.Contains(row.FullPath) && _fetchFailed.Contains(row.FullPath))
                {
                    row.ShowProblem(FetchFailedText);
                }
            }, cancellationToken);
            if (!needs)
            {
                Finish(row);
            }
            return needs;
        }).ToList());

        await Task.WhenAll(targets.Where((_, i) => needsFetch[i]).Select(async row =>
        {
            await RunInGateAsync(gate, async () =>
            {
                row.IsFetchingRemote = true;
                await FetchRowAsync(client, row, allowPrompt, cancellationToken);
                row.IsFetchingRemote = false;
            }, cancellationToken);
            Finish(row);
        }).ToList());

        // 途中で一覧を作り直したときは、今の行へ表示を移す
        var stale = targets.Where(r => _rowsByNode.GetValueOrDefault(r.Node) != r).ToList();
        if (stale.Count > 0)
        {
            var current = _rowsByNode.Values.DistinctBy(r => r.FullPath).ToDictionary(r => r.FullPath);
            foreach (var row in stale)
            {
                if (current.TryGetValue(row.FullPath, out var now))
                {
                    now.CopyFrom(row);
                    now.IsBusy = _busy.Contains(row.FullPath);
                }
            }
        }
    }

    /// <summary>同時に動かす数の枠の中で処理する</summary>
    /// <param name="gate">使う枠</param>
    /// <param name="action">処理</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>処理の完了を表すタスク</returns>
    private static async Task RunInGateAsync(SemaphoreSlim gate, Func<Task> action, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            await action();
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>保存内容を初回だけ読み込む</summary>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>読み込みの完了を表すタスク</returns>
    private async Task LoadSettingsAsync(CancellationToken cancellationToken)
    {
        if (_isLoaded)
        {
            return;
        }

        try
        {
            var result = await repository.LoadAsync(cancellationToken);
            _settings = result.Value;
            // パスは大文字と小文字を区別せずに引く
            var fetchedAt = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
            foreach (var (path, at) in _settings.FetchedAt)
            {
                fetchedAt[path] = at;
            }
            _settings.FetchedAt = fetchedAt;
            Error.Set(result.RecoveryMessage);
            _isLoaded = true;
            ShowFolders();
        }
        catch (DataFileException ex)
        {
            Error.Show(ex.Message);
        }
    }

    /// <summary>1 つのリポジトリの手元の状態を読む</summary>
    /// <param name="client">git の呼び出し</param>
    /// <param name="row">表示する行</param>
    /// <param name="yieldToUpdate">行の更新が進んでいるなら、表示を変えないか</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>
    /// 読み取った状態
    /// 読めなければ null
    /// </returns>
    /// <remarks>手元だけの読み直しが確認のあとの新しい表示を古い状態で上書きしないよう、行の更新が進んでいる行は表示を変えない。</remarks>
    private async Task<GitRepositoryStatus?> ReadLocalAsync(GitClient client, GitRow row, bool yieldToUpdate, CancellationToken cancellationToken)
    {
        var read = await Task.Run(() => client.ReadStatusAsync(row.FullPath, cancellationToken), cancellationToken);
        var keepDisplay = yieldToUpdate && _busy.Contains(row.FullPath);
        if (read.Status is not { } status)
        {
            if (!keepDisplay)
            {
                row.ShowProblem(read.Command.IsUnsafeOwner ? "持ち主が違うため読めません (safe.directory)" : "読めませんでした");
            }
            Log("git status", row, read.Command);
            return null;
        }

        if (!keepDisplay)
        {
            row.Show(status);
        }
        return status;
    }

    /// <summary>1 つのリポジトリのリモートを確認する</summary>
    /// <param name="client">git の呼び出し</param>
    /// <param name="row">表示する行</param>
    /// <param name="allowPrompt">認証の入力画面を出してよいか</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>確認の完了を表すタスク</returns>
    private async Task FetchRowAsync(GitClient client, GitRow row, bool allowPrompt, CancellationToken cancellationToken)
    {
        var fetched = await Task.Run(() => client.FetchAsync(row.FullPath, allowPrompt, cancellationToken), cancellationToken);
        if (!fetched.Succeeded)
        {
            _fetchFailed.Add(row.FullPath);
            row.ShowProblem(FetchFailedText);
            Log("git fetch", row, fetched);
            return;
        }
        _fetchFailed.Remove(row.FullPath);
        var checkedAt = DateTimeOffset.Now;
        _settings.FetchedAt[row.FullPath] = checkedAt;
        _hasNewFetchedAt = true;
        SaveLaterAsync().Forget();
        row.ShowCheckedAt(checkedAt);

        var after = await Task.Run(() => client.ReadStatusAsync(row.FullPath, cancellationToken), cancellationToken);
        if (after.Status is { } latest)
        {
            row.Show(latest);
        }
    }

    /// <summary>git の失敗をログに残す</summary>
    /// <param name="step">段階の名前</param>
    /// <param name="row">対象の行</param>
    /// <param name="result">コマンドの結果</param>
    private void Log(string step, GitRow row, GitCommandResult result)
    {
        if (_logged.Add($"{step}|{row.FullPath}|{result.Error}"))
        {
            log.Write($"{step}: {row.FullPath} (終了コード {result.ExitCode})", new InvalidOperationException(result.Error));
        }
    }

    /// <summary>監視フォルダの表示を作り直す</summary>
    private void ShowFolders()
    {
        Folders.Clear();
        foreach (var folder in _settings.Folders)
        {
            Folders.Add(folder);
        }

        ExcludedFolders.Clear();
        foreach (var folder in _settings.Excluded)
        {
            ExcludedFolders.Add(folder);
        }
        HasExcluded = ExcludedFolders.Count > 0;
    }

    /// <summary>開閉に合わせて見えている行を直す</summary>
    private void ShowRows()
    {
        var visible = new List<GitRow>();
        foreach (var root in _roots)
        {
            // リポジトリが 1 つも無い監視フォルダは出さない。フォルダが見つからない行は、理由があるので出す。
            if (root.IsRepository || root.Children.Count > 0 || _rowsByNode[root].CommitText.Length > 0)
            {
                Append(root, visible);
            }
        }
        TreeGridRowSync.Sync(Rows, visible);
        HasNoFolders = _settings.Folders.Count == 0;

        EmptyMessage = _settings.Folders.Count == 0 ? "監視フォルダを追加すると、中の Git リポジトリが表示されます。"
            : _rowsByNode.Values.Any(r => r.Node.IsRepository) ? ""
            : "監視フォルダに Git リポジトリが見つかりません。";
    }

    /// <summary>1 件と開いている下の階層を見える行にする</summary>
    /// <param name="node">階層の 1 件</param>
    /// <param name="rows">追加先</param>
    private void Append(GitTreeNode node, List<GitRow> rows)
    {
        var row = _rowsByNode[node];
        rows.Add(row);
        if (row.IsExpanded)
        {
            foreach (var child in node.Children)
            {
                Append(child, rows);
            }
        }
    }

    /// <summary>今の行を使い回せるか</summary>
    /// <param name="roots">読み直した階層</param>
    /// <returns>構成が同じで、監視フォルダの有無の表示も変わらなければ true。</returns>
    private bool CanKeepRows(List<GitTreeNode> roots)
    {
        static bool IsSame(GitTreeNode a, GitTreeNode b)
            => a.Path == b.Path && a.IsRepository == b.IsRepository && a.Children.Count == b.Children.Count
                && a.Children.Zip(b.Children).All(pair => IsSame(pair.First, pair.Second));

        return roots.Count == _roots.Count
            && _roots.Zip(roots).All(pair => IsSame(pair.First, pair.Second)
                && Directory.Exists(pair.First.Path)
                && (pair.First.IsRepository || _rowsByNode[pair.First].CommitText.Length == 0));
    }

    /// <summary>階層の全部の行を作り直す</summary>
    /// <remarks>読み直しの間も表示が消えないよう、前の行の表示を引き継ぐ。</remarks>
    private void CreateRows()
    {
        // 保存ファイルを手で直すと監視フォルダが重なることがあるので、同じパスの行は 1 つだけ覚える
        var previous = new Dictionary<string, GitRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var old in _rowsByNode.Values)
        {
            previous.TryAdd(old.FullPath, old);
        }
        var rows = new Dictionary<GitTreeNode, GitRow>();

        void Create(GitTreeNode node, int level)
        {
            // リポジトリでなくなったフォルダに、前のブランチや件数を残さない
            GitRow? old = null;
            if (node.IsRepository && previous.Remove(node.Path, out var found) && found.Node.IsRepository)
            {
                old = found;
            }
            // 段と開閉の印が変わらない行は同じものを使い、途中の確認の輪と結果が出るようにする
            GitRow row;
            if (old is not null && old.Level == level && old.HasChildren == (node.Children.Count > 0) && old.FullPath == node.Path)
            {
                row = old;
                row.Reuse(node);
            }
            else
            {
                row = new GitRow(node, level);
                if (old is not null)
                {
                    row.CopyFrom(old);
                }
                // 更新の途中の行は、新しい行でも押せなくする
                row.IsBusy = _busy.Contains(node.Path);
            }
            row.IsExpanded = !_collapsed.Contains(node.Path);
            if (node.IsRepository && _settings.FetchedAt.TryGetValue(node.Path, out var checkedAt))
            {
                row.ShowCheckedAt(checkedAt);
            }
            rows[node] = row;
            foreach (var child in node.Children)
            {
                Create(child, level + 1);
            }
        }

        foreach (var root in _roots)
        {
            Create(root, 0);
            if (!Directory.Exists(root.Path))
            {
                rows[root].ShowProblem("フォルダが見つかりません");
            }
        }
        _rowsByNode = rows;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // 捨てたあとに途中の処理がトークンを読むので、破棄はせず取り消しだけにする
        _disposed.Cancel();
        // 待っていた確認の日時を、捨てる前に残す
        if (_hasNewFetchedAt)
        {
            SaveSettingsAsync().Forget();
        }
    }
}
