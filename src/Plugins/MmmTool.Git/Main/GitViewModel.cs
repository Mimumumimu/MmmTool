using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MmmSdk.Core.Components.FolderSizes;
using MmmSdk.Core.Components.Git;
using MmmSdk.Core.Components.Logging;
using MmmSdk.Core.Components.Shells;
using MmmSdk.Core.Components.Storage;
using MmmSdk.Core.Utilities;
using MmmSdk.WinUI.Components.Dialogs;
using MmmSdk.WinUI.Components.Errors;
using MmmSdk.WinUI.Controls;
using MmmTool.Git.Core;

namespace MmmTool.Git.Main;

/// <summary>Git 管理のページの ViewModel</summary>
/// <param name="repository">監視フォルダの保存先</param>
/// <param name="cache">前回見つけたリポジトリの一覧の控え</param>
/// <param name="folderPicker">フォルダの選択</param>
/// <param name="log">エラーのログ</param>
public sealed partial class GitViewModel(IGitSettingsRepository repository, IGitRepositoryCache cache, IFolderPickerService folderPicker, ErrorLog log) : ObservableObject, IDisposable
{
    /// <summary>リモートの確認を同時に動かす数</summary>
    /// <remarks>リポジトリが多くても相手のサーバーを重くしないため</remarks>
    private const int FetchParallelism = 4;

    /// <summary>軽い読み取りを同時に動かす数</summary>
    private const int LocalParallelism = 4;

    /// <summary>未コミットを数える処理を同時に動かす数</summary>
    /// <remarks>ファイルを全部調べるので、ほかの読み取りより少なくする。</remarks>
    private const int CountParallelism = 2;

    /// <summary>容量を調べる処理を同時に動かす数</summary>
    /// <remarks>ファイルを全部たどるので、未コミットを数える数とそろえる。</remarks>
    private const int SizeParallelism = 2;

    /// <summary>リポジトリごとの最後に読んだときの記録の日時</summary>
    /// <remarks>読めなかったリポジトリは入れない</remarks>
    private readonly Dictionary<string, long> _stamps = new(StringComparer.OrdinalIgnoreCase);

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

    // 5 つの枠は破棄しない。ページを捨てたあとも、途中の処理が枠を返すため。
    /// <summary>軽い読み取りを同時に動かす数の枠</summary>
    /// <remarks>一覧全体の更新と行の更新と手元だけの読み直しで共有する</remarks>
    private readonly SemaphoreSlim _gate = new(LocalParallelism);

    /// <summary>未コミットを数える処理を同時に動かす数の枠</summary>
    /// <remarks>大きいフォルダを数えている間も、ほかの行の軽い読み取りを待たせないため、枠を分ける。</remarks>
    private readonly SemaphoreSlim _countGate = new(CountParallelism);

    /// <summary>リモートの確認を同時に動かす数の枠</summary>
    /// <remarks>手元の読み取りを待たせないため、枠を分ける。</remarks>
    private readonly SemaphoreSlim _fetchGate = new(FetchParallelism);

    /// <summary>容量を調べる処理を同時に動かす数の枠</summary>
    private readonly SemaphoreSlim _sizeGate = new(SizeParallelism);

    /// <summary>WSL の中の容量を 1 つのディストリビューションずつ調べる枠</summary>
    /// <remarks>WSL の起動を待つ間も、ほかの行の容量を待たせないため、枠を分ける。</remarks>
    private readonly SemaphoreSlim _wslSizeGate = new(1);

    /// <summary>容量を調べる順番待ちか途中のリポジトリ</summary>
    /// <remarks>同じリポジトリを重ねて調べないため</remarks>
    private readonly HashSet<string> _sizing = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>リポジトリごとの最後に調べた容量のバイト数</summary>
    private readonly Dictionary<string, long> _sizes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>未コミットを数えている途中のリポジトリ</summary>
    /// <remarks>同じリポジトリを重ねて数えないため</remarks>
    private readonly Dictionary<string, Task> _counting = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>行を読むか確認している処理の数</summary>
    private int _checkingRows;

    /// <summary>監視フォルダの中を一度は全部探したか</summary>
    private bool _isListed;

    /// <summary>数え始めたときの記録の日時</summary>
    private readonly Dictionary<string, long> _countStamps = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>今の分が終わったあとに数え直すリポジトリ</summary>
    private readonly HashSet<string> _recount = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>一覧の窓で件数を出したときの読み始めの番号</summary>
    /// <remarks>先に始まっていた数えの古い結果で上書きしないため</remarks>
    private readonly Dictionary<string, long> _shownByDialog = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>未コミットを読み始めた順の番号</summary>
    private long _readNumber;

    /// <summary>この起動で読んだ未コミットの一覧</summary>
    /// <remarks>件数を押したらすぐ出すために持つ</remarks>
    private readonly Dictionary<string, IReadOnlyList<GitChange>> _changes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>リポジトリごとの最後の未コミットの一覧の書き込み</summary>
    /// <remarks>同じファイルへの書き込みを順に行うため</remarks>
    private readonly Dictionary<string, Task> _changesWrites = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>未コミットの一覧の控えをこの起動で片付けたか</summary>
    private bool _isChangesPruned;

    /// <summary>この起動で数えた未コミットの数</summary>
    /// <remarks>状態を控える前に数え終わった分も控えに残すため</remarks>
    private readonly Dictionary<string, int> _counts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>パスで引く行の索引の元</summary>
    private Dictionary<GitTreeNode, GitRow>? _indexedRows;

    /// <summary>パスで引く行の索引</summary>
    private Dictionary<string, GitRow> _rowsByPath = [];

    /// <summary>更新の順番待ちか途中のリポジトリ</summary>
    /// <remarks>同じリポジトリを重ねて確認しないため</remarks>
    private readonly HashSet<string> _busy = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>確認の日時を保存するまで待つ時間</summary>
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(3);

    /// <summary>保存していない確認の日時があるか</summary>
    private bool _hasNewFetchedAt;

    /// <summary>確認の日時の保存を待っている途中か</summary>
    private bool _isSaveScheduled;

    /// <summary>控えに書くリポジトリ</summary>
    private HashSet<string> _cachedRepositories = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>リポジトリごとの最後に読んだ状態</summary>
    private readonly Dictionary<string, GitSavedStatus> _statuses = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>控えに書いていない変更があるか</summary>
    private bool _isCacheDirty;

    /// <summary>控えの保存を待っている途中か</summary>
    private bool _isCacheSaveScheduled;

    /// <summary>控えの書き込みを 1 つずつにする枠</summary>
    private readonly SemaphoreSlim _cacheGate = new(1);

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
    /// <remarks>手元だけの読み直しは含まない</remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle), nameof(IsChecking), nameof(CanEditFolders))]
    public partial bool IsFetching { get; private set; }

    /// <summary>探すか読むか確認するか数えるか容量を調べるかのどれかが動いているか</summary>
    public bool IsChecking => !IsIdle || _sizing.Count > 0;

    /// <summary>監視フォルダと対象外を変えられるか</summary>
    /// <remarks>
    /// 行の更新の途中で一覧を作り直すと途中の表示が消えるので、
    /// その間も変えられないようにする。
    /// </remarks>
    public bool CanEditFolders => !IsFetching && _busy.Count == 0;

    /// <summary>右上の更新を始められるか</summary>
    /// <remarks>
    /// 容量は時間がかかるので、調べている間も始められる。
    /// 調べている途中と順番待ちの容量は <see cref="StartSizing"/> が重ねて調べない。
    /// </remarks>
    public bool IsIdle => !IsFetching && !IsSearching && _checkingRows == 0 && _counting.Count == 0;

    /// <summary>行を出し直した</summary>
    public event EventHandler? RowsShown;

    /// <summary>閉じている階層も含めた全部の行</summary>
    public IEnumerable<GitRow> AllRows => _rowsByNode.Values;

    /// <summary>監視フォルダの中のリポジトリを探している途中か</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle), nameof(IsChecking))]
    public partial bool IsSearching { get; private set; }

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
    /// 利用者の操作ではないので認証の入力画面を出さない。
    /// </remarks>
    public Task OpenAsync()
    {
        if (!_isOpened)
        {
            _isOpened = true;
            return RefreshAsync(fetch: true, allowPrompt: false);
        }

        return ReloadAsync();
    }

    /// <summary>行の下のリポジトリだけを読み直して確認する</summary>
    /// <param name="row">対象の行</param>
    /// <returns>確認の完了を表すタスク</returns>
    /// <remarks>リポジトリの行はそのリポジトリだけ、フォルダの行は下の全部を確認する。</remarks>
    public async Task UpdateAsync(GitRow row)
    {
        static IEnumerable<GitTreeNode> Repositories(GitTreeNode node)
            => node.IsRepository ? (GitTreeNode[])[node] : node.Children.SelectMany(Repositories);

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

            await UpdateRowsAsync(client, targets, fetch: true, allowPrompt: true, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // ページを捨てたので、続きは要らない
        }
    }

    /// <summary>手元の状態だけを読み直す</summary>
    /// <returns>読み直しの完了を表すタスク</returns>
    /// <remarks>
    /// リモートへは問い合わせない。
    /// 一覧にある行は場所が分かっているので、リポジトリを探さずに読む。
    /// 読み直すのは git の操作があった行と、前に読めなかった行だけにする。
    /// 探している途中の更新を待たずに読む。
    /// 一覧がまだ無いときだけ探す。
    /// </remarks>
    public async Task ReloadAsync()
    {
        if (_roots.Count == 0)
        {
            // 最初の探索が進んでいる間は、その中で行がそろうので、重ねて探さない
            if (_isReading)
            {
                return;
            }
            await RefreshAsync(fetch: false, allowPrompt: false);
            return;
        }

        var cancellationToken = _disposed.Token;
        // 操作があったかを調べる間も、確認中の表示にする
        _checkingRows++;
        NotifyChecking();
        try
        {
            var client = await Task.Run(GitClient.Locate, cancellationToken);
            if (client is null)
            {
                Error.Show(GitMissingText);
                return;
            }

            var rows = KnownRows();
            var stamps = new Dictionary<string, long>(_stamps, StringComparer.OrdinalIgnoreCase);
            var changed = await Task.Run(
                () =>
                {
                    var paths = rows
                        .Where(r => !stamps.TryGetValue(r.FullPath, out var stamp) || GitChangeStamp.Read(r.FullPath) != stamp)
                        .Select(r => r.FullPath)
                        .ToList();
                    // サブモジュールの操作は親の記録を変えないので、中の行が変わった親も読み直す
                    var affected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var path in paths)
                    {
                        for (var folder = path; folder is not null && affected.Add(folder); folder = Path.GetDirectoryName(folder))
                        {
                        }
                    }
                    return rows.Where(r => affected.Contains(r.FullPath)).ToList();
                },
                cancellationToken);
            if (changed.Count > 0)
            {
                // 数えている途中の行は、終わったあとに数え直す
                foreach (var row in changed)
                {
                    _countStamps.Remove(row.FullPath);
                }
                await UpdateRowsAsync(client, changed, fetch: false, allowPrompt: false, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // ページを捨てたので、続きは要らない
        }
        finally
        {
            _checkingRows--;
            NotifyChecking();
        }
    }

    /// <summary>1 つのリポジトリの未コミットの一覧を読む</summary>
    /// <param name="row">対象の行</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>
    /// 読み取りの結果
    /// git.exe が無ければ null
    /// </returns>
    /// <remarks>持っている一覧が無いときに使う</remarks>
    public async Task<GitChangesReadResult?> ReadChangesAsync(GitRow row, CancellationToken cancellationToken)
    {
        var client = await Task.Run(GitClient.Locate, cancellationToken);
        if (client is null)
        {
            return null;
        }

        var number = ++_readNumber;
        var read = await Task.Run(() => client.ReadChangesAsync(row.FullPath, cancellationToken), cancellationToken);
        // 一覧を開いて読んだ件数は、列にも出す
        if (read.Changes is { } changes)
        {
            KeepChanges(row.FullPath, changes);
            ShowChanged(row.FullPath, changes.Count);
            _shownByDialog[row.FullPath] = number;
        }
        return read;
    }

    /// <summary>1 つのリポジトリのほかの手元のブランチを読む</summary>
    /// <param name="row">対象の行</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>
    /// 読み取りの結果
    /// git.exe が無ければ null
    /// </returns>
    public async Task<GitBranchesReadResult?> ReadOtherBranchesAsync(GitRow row, CancellationToken cancellationToken)
    {
        var client = await Task.Run(GitClient.Locate, cancellationToken);
        return client is null
            ? null
            : await Task.Run(() => client.ReadOtherBranchesAsync(row.FullPath, cancellationToken), cancellationToken);
    }

    /// <summary>持っている未コミットの一覧を返す</summary>
    /// <param name="row">対象の行</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>
    /// 列の件数を数えたときの一覧
    /// どこにも持っていなければ null
    /// </returns>
    /// <remarks>この起動でまだ数えていない行は控えのファイルから読む</remarks>
    public async Task<IReadOnlyList<GitChange>?> KeptChangesAsync(GitRow row, CancellationToken cancellationToken)
    {
        var path = row.FullPath;
        if (!_changes.ContainsKey(path)
            && await Task.Run(() => cache.LoadChangesAsync(path, cancellationToken), cancellationToken) is { } saved)
        {
            // 読んでいる間に数え終わった分は、新しいのでそのまま使う
            _changes.TryAdd(path, saved);
        }
        return _changes.GetValueOrDefault(path);
    }

    /// <summary>読んだ未コミットの一覧をメモリと控えに残す</summary>
    /// <param name="path">リポジトリのフォルダのパス</param>
    /// <param name="changes">読んだ一覧</param>
    private void KeepChanges(string path, IReadOnlyList<GitChange> changes)
    {
        // 同じ内容は書き直さない
        if (_changes.TryGetValue(path, out var kept) && kept.SequenceEqual(changes))
        {
            return;
        }

        _changes[path] = changes;
        var write = SaveChangesAsync(path, _changesWrites.GetValueOrDefault(path) ?? Task.CompletedTask);
        _changesWrites[path] = write;
        write.Forget();
    }

    /// <summary>未コミットの一覧を控えに書く</summary>
    /// <param name="path">リポジトリのフォルダのパス</param>
    /// <param name="previous">同じリポジトリの前の書き込み</param>
    /// <returns>書き込みの完了を表すタスク</returns>
    /// <remarks>
    /// 前の書き込みを待ってから、その時点の最新の一覧を書く。
    /// 一覧から消えたリポジトリと、控えと同じ内容は書かない。
    /// 書けなくても動けるので、画面には出さずログに残す。
    /// </remarks>
    private async Task SaveChangesAsync(string path, Task previous)
    {
        await previous;
        if (!_cachedRepositories.Contains(path) || !_changes.TryGetValue(path, out var changes))
        {
            return;
        }

        try
        {
            await Task.Run(async () =>
            {
                var saved = await cache.LoadChangesAsync(path);
                if (saved is null || !saved.SequenceEqual(changes))
                {
                    await cache.SaveChangesAsync(path, changes);
                }
            });
        }
        catch (DataFileException ex)
        {
            if (_logged.Add($"changes|{ex.Message}"))
            {
                log.Write("未コミットの一覧の控えを保存できませんでした", ex);
            }
        }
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
        await SaveAndApplyAsync(folder);
    }

    /// <summary>監視フォルダを外す</summary>
    /// <param name="folder">外すフォルダ</param>
    /// <returns>削除の完了を表すタスク</returns>
    /// <remarks>一覧から外すだけでフォルダは残る</remarks>
    public async Task RemoveFolderAsync(string folder)
    {
        if (CanEditFolders && _settings.Folders.Remove(folder))
        {
            await SaveAndApplyAsync(null);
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
            await SaveAndApplyAsync(null);
        }
    }

    /// <summary>対象外を戻す</summary>
    /// <param name="folder">戻すフォルダ</param>
    /// <returns>保存と読み直しの完了を表すタスク</returns>
    public async Task RestoreAsync(string folder)
    {
        if (CanEditFolders && _settings.Excluded.Remove(folder))
        {
            await SaveAndApplyAsync(folder);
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

    /// <summary>設定を保存して一覧に反映する</summary>
    /// <param name="searchFolder">
    /// 中のリポジトリを探すフォルダ
    /// 行を消すだけなら null
    /// </param>
    /// <returns>反映の完了を表すタスク</returns>
    private async Task SaveAndApplyAsync(string? searchFolder)
    {
        var failure = await SaveSettingsAsync();
        ShowFolders();
        await ApplyFolderChangeAsync(searchFolder);
        // 反映がエラーの表示を消すので、あとで出す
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
            ExcludedNames = [.. _settings.ExcludedNames],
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
        var IsExcluded = CreateExclusion();

        // 最初は前回の一覧をすぐ出す
        if (_roots.Count == 0 && folders.Count > 0 && await LoadCachedRepositoriesAsync(folders, IsExcluded, cancellationToken) is { Count: > 0 } cached)
        {
            _roots = await Task.Run(() => BuildRoots(folders, cached), cancellationToken);
            CreateRows();
            ShowRows();
        }

        // 一覧にある行は場所が分かっているので、探し終わりを待たずに読む
        var knownRows = KnownRows();
        var knownPaths = new HashSet<string>(knownRows.Select(r => r.FullPath), StringComparer.OrdinalIgnoreCase);
        var knownRead = UpdateRowsAsync(client, knownRows, fetch, allowPrompt, cancellationToken);

        IsSearching = true;
        List<string> found;
        List<GitTreeNode> roots;
        try
        {
            (found, roots) = await Task.Run(() =>
            {
                var repositories = folders.SelectMany(f => GitRepositoryFinder.Find(f, IsExcluded, cancellationToken)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                return (repositories, BuildRoots(folders, repositories));
            }, cancellationToken);
        }
        finally
        {
            IsSearching = false;
        }
        RememberRepositories(found);

        // 構成が同じなら行を使い回して、選んだ行とスクロールの位置を保つ
        if (!CanKeepRows(roots))
        {
            _roots = roots;
            CreateRows();
        }
        ShowRows();

        var targets = _rowsByNode.Values.Where(r => r.Node.IsRepository && !knownPaths.Contains(r.FullPath)).ToList();
        await Task.WhenAll(
            knownRead,
            UpdateRowsAsync(client, targets, fetch, allowPrompt, cancellationToken));
        _isListed = true;
    }

    /// <summary>今の設定でフォルダを調べないかを返す処理を作る</summary>
    /// <returns>true のフォルダは下の階層も調べない</returns>
    /// <remarks>別のスレッドから呼ぶので設定の写しを持つ</remarks>
    private Func<string, bool> CreateExclusion()
    {
        var excluded = _settings.Excluded.ToList();
        var excludedNames = new HashSet<string>(_settings.ExcludedNames, StringComparer.OrdinalIgnoreCase);
        // 監視フォルダは利用者が選んだものなので、探さない名前でも探す
        var watchFolders = TrimmedPaths(_settings.Folders);
        return directory => (excludedNames.Contains(Path.GetFileName(directory)) && !watchFolders.Contains(Path.TrimEndingDirectorySeparator(directory)))
            || excluded.Any(e => IsSameOrInside(e, directory));
    }

    /// <summary>監視フォルダや対象外の変更を変えた所だけ一覧に反映する</summary>
    /// <param name="searchFolder">
    /// 中のリポジトリを探すフォルダ
    /// 行を消すだけなら null
    /// </param>
    /// <returns>反映の完了を表すタスク</returns>
    /// <remarks>
    /// 読んで確認するのは新しく出た行だけにする
    /// まだ一度も全部を探していなければ全部を読み直す
    /// </remarks>
    private async Task ApplyFolderChangeAsync(string? searchFolder)
    {
        if (_isReading || !_isListed)
        {
            await RefreshAsync(fetch: true, allowPrompt: false);
            return;
        }

        var cancellationToken = _disposed.Token;
        _isReading = true;
        IsFetching = true;
        try
        {
            Error.Clear();
            var client = await Task.Run(GitClient.Locate, cancellationToken);
            if (client is null)
            {
                Error.Show(GitMissingText);
                return;
            }

            var folders = _settings.Folders.ToList();
            var excluded = _settings.Excluded.ToList();
            var isExcluded = CreateExclusion();
            var listed = _cachedRepositories.ToList();
            var shown = new HashSet<string>(KnownRows().Select(r => r.FullPath), StringComparer.OrdinalIgnoreCase);
            List<string> repositories;
            List<GitTreeNode> roots;
            IsSearching = searchFolder is not null;
            try
            {
                (repositories, roots) = await Task.Run(() =>
                {
                    var found = searchFolder is not null && folders.Any(f => IsSameOrInside(f, searchFolder))
                        ? GitRepositoryFinder.Find(searchFolder, isExcluded, cancellationToken)
                        : [];
                    var next = listed
                        .Where(r => folders.Any(f => IsSameOrInside(f, r)) && !excluded.Any(e => IsSameOrInside(e, r)))
                        .Concat(found)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    return (next, BuildRoots(folders, next));
                }, cancellationToken);
            }
            finally
            {
                IsSearching = false;
            }
            RememberRepositories(repositories);

            if (!CanKeepRows(roots))
            {
                _roots = roots;
                CreateRows();
            }
            ShowRows();

            var added = _rowsByNode.Values.Where(r => r.Node.IsRepository && !shown.Contains(r.FullPath)).ToList();
            await UpdateRowsAsync(client, added, fetch: true, allowPrompt: false, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // ページを捨てたので、続きは要らない
        }
        finally
        {
            _isReading = false;
            IsFetching = false;
        }

        // 反映の途中で呼ばれた読み直しを行う
        if (_pending is { } next)
        {
            _pending = null;
            await RefreshAsync(next.Fetch, next.AllowPrompt);
        }
    }

    /// <summary>一覧にある行のうち今も監視の対象の行を返す</summary>
    /// <returns>リポジトリの行</returns>
    private List<GitRow> KnownRows()
        => [.. _rowsByNode.Values.Where(r => r.Node.IsRepository
            && _settings.Folders.Any(f => IsSameOrInside(f, r.FullPath))
            && !_settings.Excluded.Any(e => IsSameOrInside(e, r.FullPath)))];

    /// <summary>パスから今の行を引く</summary>
    /// <param name="path">リポジトリのフォルダのパス</param>
    /// <returns>
    /// 今の一覧の行
    /// 無ければ null
    /// </returns>
    private GitRow? FindRow(string path)
    {
        if (_indexedRows != _rowsByNode)
        {
            _indexedRows = _rowsByNode;
            _rowsByPath = _rowsByNode.Values
                .Where(r => r.Node.IsRepository)
                .DistinctBy(r => r.FullPath, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(r => r.FullPath, StringComparer.OrdinalIgnoreCase);
        }
        return _rowsByPath.GetValueOrDefault(path);
    }

    /// <summary>見つけたリポジトリから監視フォルダごとの階層を作る</summary>
    /// <param name="folders">監視フォルダ</param>
    /// <param name="repositories">見つけたリポジトリ</param>
    /// <returns>監視フォルダごとの階層</returns>
    private static List<GitTreeNode> BuildRoots(IEnumerable<string> folders, IReadOnlyList<string> repositories)
        => [.. folders.Select(f => GitTreeNode.Build(f, repositories.Where(r => IsSameOrInside(f, r))))];

    /// <summary>末尾の区切りを除いたパスの集まりを返す</summary>
    /// <param name="paths">フォルダのパス</param>
    /// <returns>大文字と小文字を区別しない集まり</returns>
    /// <remarks>監視フォルダは末尾に区切りが付いて保存されていることがあるため</remarks>
    private static HashSet<string> TrimmedPaths(IEnumerable<string> paths)
        => paths.Select(Path.TrimEndingDirectorySeparator).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>控えから今もあるリポジトリを返す</summary>
    /// <param name="folders">監視フォルダ</param>
    /// <param name="isExcluded">対象外のフォルダか</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>リポジトリのフォルダのフルパスの一覧</returns>
    /// <remarks>今の監視フォルダの中にあり、対象外でなく、フォルダが残っているものだけを返す。</remarks>
    private async Task<List<string>> LoadCachedRepositoriesAsync(List<string> folders, Func<string, bool> isExcluded, CancellationToken cancellationToken)
    {
        var list = await cache.LoadAsync(cancellationToken);
        var saved = list.Repositories;
        _cachedRepositories = new HashSet<string>(saved, StringComparer.OrdinalIgnoreCase);
        // この起動で読んだ状態があれば、控えより新しいので残す
        foreach (var (path, status) in list.Statuses)
        {
            _statuses.TryAdd(path, status);
        }
        foreach (var (path, bytes) in list.Sizes)
        {
            _sizes.TryAdd(path, bytes);
        }
        // 探すときと同じ結果になるよう、監視フォルダまでの途中のフォルダも対象外かを見る
        var watchFolders = TrimmedPaths(folders);
        bool IsReachable(string repository)
        {
            for (var directory = Path.TrimEndingDirectorySeparator(repository); directory is not null; directory = Path.GetDirectoryName(directory))
            {
                if (isExcluded(directory))
                {
                    return false;
                }
                if (watchFolders.Contains(directory))
                {
                    return true;
                }
            }
            return false;
        }

        return await Task.Run(
            () => saved.Where(r => IsReachable(r) && Directory.Exists(r)).ToList(),
            cancellationToken);
    }

    /// <summary>見つけたリポジトリを控えに反映する</summary>
    /// <param name="found">見つけたリポジトリ</param>
    /// <remarks>
    /// 一覧から消えたリポジトリの確認の日時も消す
    /// 移動や削除をしたフォルダの分が保存ファイルに残り続けないようにする
    /// </remarks>
    private void RememberRepositories(List<string> found)
    {
        var listed = new HashSet<string>(found, StringComparer.OrdinalIgnoreCase);
        var vanished = _settings.FetchedAt.Keys.Where(p => !listed.Contains(p)).ToList();
        if (vanished.Count > 0)
        {
            foreach (var path in vanished)
            {
                _settings.FetchedAt.Remove(path);
            }
            _hasNewFetchedAt = true;
            SaveLaterAsync().Forget();
        }

        var isSame = _cachedRepositories.SetEquals(found);
        // 一覧から消えたリポジトリの、未コミットの一覧の控えも消す
        // 消したあとに書かれた分が残らないよう、起動して最初の 1 回は同じ一覧でも消す
        if (!isSame || !_isChangesPruned)
        {
            _isChangesPruned = true;
            Task.Run(() => cache.RemoveChangesExcept(found)).Forget();
        }
        if (isSame)
        {
            return;
        }

        _cachedRepositories = new HashSet<string>(found, StringComparer.OrdinalIgnoreCase);
        _isCacheDirty = true;
        SaveCacheLaterAsync().Forget();
    }

    /// <summary>読んだ状態を控えに反映する</summary>
    /// <param name="path">リポジトリのフォルダのパス</param>
    /// <param name="status">読んだ状態</param>
    /// <remarks>
    /// 変わったときだけ書き直す
    /// 項目を切り替えるたびに書き直さないため
    /// </remarks>
    private void RememberStatus(string path, GitRepositoryStatus status)
    {
        // 未コミットは別に数えるので、前の件数を残す
        Remember(path, GitSavedStatus.From(status) with { ChangedFiles = _counts.TryGetValue(path, out var counted) ? counted : _statuses.GetValueOrDefault(path)?.ChangedFiles });
    }

    /// <summary>数えた未コミットの数を控えに反映する</summary>
    /// <param name="path">リポジトリのフォルダのパス</param>
    /// <param name="count">未コミットのファイルの数</param>
    private void RememberChanged(string path, int count)
    {
        _counts[path] = count;
        if (_statuses.TryGetValue(path, out var saved))
        {
            Remember(path, saved with { ChangedFiles = count });
        }
    }

    /// <summary>変わった状態を控えに書く</summary>
    /// <param name="path">リポジトリのフォルダのパス</param>
    /// <param name="saved">控えに残す状態</param>
    private void Remember(string path, GitSavedStatus saved)
    {
        if (saved.IsSameAs(_statuses.GetValueOrDefault(path)))
        {
            return;
        }

        _statuses[path] = saved;
        _isCacheDirty = true;
        SaveCacheLaterAsync().Forget();
    }

    /// <summary>少し待ってから控えを保存する</summary>
    /// <returns>保存の完了を表すタスク</returns>
    /// <remarks>1 件ごとに書き直さないよう、待つ間の分はまとめる。</remarks>
    private async Task SaveCacheLaterAsync()
    {
        if (_isCacheSaveScheduled)
        {
            return;
        }

        _isCacheSaveScheduled = true;
        await Task.Delay(SaveDelay);
        _isCacheSaveScheduled = false;
        // 捨てたあとの分は、捨てるときに保存済み
        if (!_disposed.IsCancellationRequested)
        {
            await SaveCacheAsync();
        }
    }

    /// <summary>控えを保存する</summary>
    /// <returns>保存の完了を表すタスク</returns>
    /// <remarks>書けなくても動けるので、画面には出さずログに残す。</remarks>
    private async Task SaveCacheAsync()
    {
        await _cacheGate.WaitAsync();
        try
        {
            if (!_isCacheDirty)
            {
                return;
            }

            _isCacheDirty = false;
            var list = new GitRepositoryList
            {
                Repositories = [.. _cachedRepositories],
                Statuses = _statuses.Where(p => _cachedRepositories.Contains(p.Key)).ToDictionary(),
                Sizes = _sizes.Where(p => _cachedRepositories.Contains(p.Key)).ToDictionary(),
            };
            await cache.SaveAsync(list);
        }
        catch (DataFileException ex)
        {
            // 次の保存でもう一度書く
            _isCacheDirty = true;
            if (_logged.Add($"cache|{ex.Message}"))
            {
                log.Write("リポジトリの一覧の控えを保存できませんでした", ex);
            }
        }
        finally
        {
            _cacheGate.Release();
        }
    }

    /// <summary>リポジトリの行を読み直す</summary>
    /// <param name="client">git の呼び出し</param>
    /// <param name="rows">対象の行</param>
    /// <param name="fetch">リモートの更新も確認するか</param>
    /// <param name="allowPrompt">認証の入力画面を出してよいか</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>読み直しの完了を表すタスク</returns>
    /// <remarks>
    /// 手元の軽い読み取りを終えた行から、すぐリモートを確認する。
    /// 未コミットは裏で数えて、終わりを待たない。
    /// </remarks>
    private async Task UpdateRowsAsync(GitClient client, List<GitRow> rows, bool fetch, bool allowPrompt, CancellationToken cancellationToken)
    {
        _checkingRows++;
        NotifyChecking();
        try
        {
            await ReadRowsAsync(client, rows, fetch, allowPrompt, cancellationToken);
        }
        finally
        {
            _checkingRows--;
            NotifyChecking();
        }
    }

    /// <summary>リポジトリの行を読んで必要なら確認する</summary>
    /// <param name="client">git の呼び出し</param>
    /// <param name="rows">対象の行</param>
    /// <param name="fetch">リモートの更新も確認するか</param>
    /// <param name="allowPrompt">認証の入力画面を出してよいか</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>読み直しの完了を表すタスク</returns>
    private async Task ReadRowsAsync(GitClient client, List<GitRow> rows, bool fetch, bool allowPrompt, CancellationToken cancellationToken)
    {
        // 手元だけの読み直しは、更新が持っている行を読まない
        var targets = rows.Where(r => fetch ? _busy.Add(r.FullPath) : !_busy.Contains(r.FullPath)).ToList();
        OnPropertyChanged(nameof(CanEditFolders));
        // 手元だけの読み直しは、行の更新が出している途中の表示を変えない
        if (fetch)
        {
            foreach (var row in targets)
            {
                row.IsBusy = true;
            }
        }

        // 途中で一覧を作り直したときは、今の行へ表示と輪と印を移す
        // 行の更新が持っている行は、手元だけの読み直しの結果で上書きしない
        void Mirror(GitRow row)
        {
            if (_rowsByNode.GetValueOrDefault(row.Node) == row || (!fetch && _busy.Contains(row.FullPath)))
            {
                return;
            }
            if (FindRow(row.FullPath) is { } now)
            {
                now.CopyStatusFrom(row);
                now.IsBusy = _busy.Contains(row.FullPath);
            }
        }

        void Finish(GitRow row)
        {
            if (fetch)
            {
                _busy.Remove(row.FullPath);
                row.IsBusy = false;
                OnPropertyChanged(nameof(CanEditFolders));
            }
            Mirror(row);
        }

        // 順番を待つ行にも、対象だと分かる印を出す
        foreach (var row in targets)
        {
            // 手元だけの読み直しが読んでいる行は、輪が出ているので印を重ねない
            if ((fetch || !_busy.Contains(row.FullPath)) && !row.IsReadingLocal)
            {
                row.IsWaitingLocal = true;
            }
        }

        // 戻るたびにファイルを全部たどらないよう、手元だけの読み直しでは容量を調べない
        // git で読めないリポジトリでも容量は出せるので、読み取りの結果を待たない
        if (fetch)
        {
            StartSizing(targets.Select(r => r.FullPath), cancellationToken);
        }

        await Task.WhenAll(targets.Select(async row =>
        {
            var needs = false;
            var isReadable = false;
            await RunInGateAsync(_gate, async () =>
            {
                // 手元だけの読み直しは、行の更新が出している途中の輪を変えない
                if (fetch || !_busy.Contains(row.FullPath))
                {
                    row.IsWaitingLocal = false;
                    row.IsReadingLocal = true;
                    Mirror(row);
                }
                var status = await ReadLocalAsync(client, row, yieldToUpdate: !fetch, cancellationToken);
                if (fetch || !_busy.Contains(row.FullPath))
                {
                    row.IsReadingLocal = false;
                }
                isReadable = status is not null;
                needs = fetch && status is not null;
                // 問い合わせない行には、前の確認の失敗を出し続ける
                if (!needs && status is not null && !_busy.Contains(row.FullPath) && _fetchFailed.Contains(row.FullPath))
                {
                    row.ShowProblem(FetchFailedText);
                }
            }, cancellationToken);
            if (isReadable)
            {
                CountAsync(client, row.FullPath, cancellationToken).Forget();
            }
            // 手元の読み取りが終わった行から、すぐリモートの確認に進む
            if (needs)
            {
                row.IsWaitingRemote = true;
                Mirror(row);
                await RunInGateAsync(_fetchGate, async () =>
                {
                    row.IsWaitingRemote = false;
                    row.IsFetchingRemote = true;
                    Mirror(row);
                    await FetchRowAsync(client, row, allowPrompt, cancellationToken);
                    row.IsFetchingRemote = false;
                }, cancellationToken);
            }
            Finish(row);
        }).ToList());
    }

    /// <summary>未コミットを数える</summary>
    /// <param name="client">git の呼び出し</param>
    /// <param name="path">リポジトリのフォルダのパス</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>数え終わりを表すタスク</returns>
    /// <remarks>同じリポジトリを数えている途中なら、その処理を返す。</remarks>
    private Task CountAsync(GitClient client, string path, CancellationToken cancellationToken)
    {
        if (_counting.TryGetValue(path, out var running))
        {
            // 数え始めたあとに git の操作があれば、今の分が終わったあとにもう一度数える
            // 日時が取れない行は操作の有無が分からないので、数え直す
            if (!_stamps.TryGetValue(path, out var stamp) || !_countStamps.TryGetValue(path, out var counted) || stamp != counted)
            {
                _recount.Add(path);
            }
            return running;
        }

        var task = CountCoreAsync(client, path, cancellationToken);
        if (!task.IsCompleted)
        {
            _counting[path] = task;
            NotifyChecking();
        }
        return task;
    }

    /// <summary>枠の順番を待って未コミットを数え今の行に出す</summary>
    /// <param name="client">git の呼び出し</param>
    /// <param name="path">リポジトリのフォルダのパス</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>数え終わりを表すタスク</returns>
    /// <remarks>途中で一覧を作り直すことがあるので、行はその都度パスで引く。</remarks>
    private async Task CountCoreAsync(GitClient client, string path, CancellationToken cancellationToken)
    {
        // 呼び出し元が途中のタスクとして覚えてから進む
        await Task.Yield();
        try
        {
            if (FindRow(path) is { } waiting)
            {
                waiting.IsWaitingCount = true;
            }
            await RunInGateAsync(_countGate, async () =>
            {
                if (FindRow(path) is { } started)
                {
                    started.IsWaitingCount = false;
                    started.IsCounting = true;
                }

                do
                {
                    _recount.Remove(path);
                    _countStamps[path] = _stamps.GetValueOrDefault(path);
                    var number = ++_readNumber;
                    var read = await Task.Run(() => client.ReadChangesAsync(path, cancellationToken), cancellationToken);
                    if (_shownByDialog.GetValueOrDefault(path) > number)
                    {
                        continue;
                    }
                    if (read.Changes is { } changes)
                    {
                        KeepChanges(path, changes);
                        ShowChanged(path, changes.Count);
                        continue;
                    }

                    // 数えられなかった行は、次に戻ったときにもう一度読む
                    _stamps.Remove(path);
                    FindRow(path)?.ShowCountProblem(read.Command.IsTimedOut ? "未コミットを時間内に数えられませんでした" : "未コミットを数えられませんでした");
                    Log("git status", path, read.Command);
                }
                while (_recount.Contains(path));
            }, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // ページを捨てたので、続きは要らない
        }
        finally
        {
            _counting.Remove(path);
            NotifyChecking();
            if (FindRow(path) is { } finished)
            {
                finished.IsWaitingCount = false;
                finished.IsCounting = false;
            }
        }
    }

    /// <summary>数えた未コミットの数を行と控えに出す</summary>
    /// <param name="path">リポジトリのフォルダのパス</param>
    /// <param name="count">未コミットのファイルの数</param>
    private void ShowChanged(string path, int count)
    {
        FindRow(path)?.ShowChanged(count);
        RememberChanged(path, count);
    }

    /// <summary>容量を裏で調べ始める</summary>
    /// <param name="paths">リポジトリのフォルダのパス</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <remarks>
    /// WSL の中のフォルダはディストリビューションごとにまとめて WSL の中で調べる
    /// Windows から読むと遅いため
    /// </remarks>
    private void StartSizing(IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        var windowsPaths = new List<string>();
        var wslPaths = new Dictionary<string, List<(string Path, string LinuxPath)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths.Where(_sizing.Add))
        {
            if (FindRow(path) is { } row)
            {
                row.IsWaitingSize = true;
            }

            if (!WslPath.TryParseShare(path, out var distribution, out var linuxPath))
            {
                windowsPaths.Add(path);
            }
            else if (wslPaths.TryGetValue(distribution, out var group))
            {
                group.Add((path, linuxPath));
            }
            else
            {
                wslPaths[distribution] = [(path, linuxPath)];
            }
        }
        NotifyChecking();

        foreach (var path in windowsPaths)
        {
            SizeAsync(path, cancellationToken).Forget();
        }
        foreach (var (distribution, group) in wslPaths)
        {
            SizeWslAsync(distribution, group, cancellationToken).Forget();
        }
    }

    /// <summary>枠の順番を待って 1 つのリポジトリの容量を調べる</summary>
    /// <param name="path">リポジトリのフォルダのパス</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>調べ終わりを表すタスク</returns>
    private async Task SizeAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            await RunInGateAsync(_sizeGate, async () =>
            {
                ShowSizing(path);
                ShowSize(path, await FolderSizeReader.ReadAsync(path, cancellationToken));
            }, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // ページを捨てたので、続きは要らない
        }
        finally
        {
            FinishSizing(path);
        }
    }

    /// <summary>枠の順番を待って 1 つのディストリビューションの容量をまとめて調べる</summary>
    /// <param name="distribution">ディストリビューションの名前</param>
    /// <param name="folders">リポジトリのフォルダのパスと、WSL の中から見たパス。</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>調べ終わりを表すタスク</returns>
    private async Task SizeWslAsync(string distribution, List<(string Path, string LinuxPath)> folders, CancellationToken cancellationToken)
    {
        var index = 0;
        try
        {
            await RunInGateAsync(_wslSizeGate, async () =>
            {
                // 終わった行から順に容量を出し、次の行に輪を移す
                ShowSizing(folders[index].Path);
                await foreach (var result in FolderSizeReader.ReadWslAsync(distribution, folders.ConvertAll(f => f.LinuxPath), cancellationToken))
                {
                    ShowSize(folders[index].Path, result);
                    FinishSizing(folders[index].Path);
                    index++;
                    if (index < folders.Count)
                    {
                        ShowSizing(folders[index].Path);
                    }
                }
            }, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // ページを捨てたので、続きは要らない
        }
        finally
        {
            // 終わった行は、もう次の分が順番を待っていることがあるので触らない
            foreach (var (path, _) in folders.Skip(index))
            {
                FinishSizing(path);
            }
        }
    }

    /// <summary>容量の順番待ちの印を途中の輪に替える</summary>
    /// <param name="path">リポジトリのフォルダのパス</param>
    private void ShowSizing(string path)
    {
        if (FindRow(path) is { } row)
        {
            row.IsWaitingSize = false;
            row.IsSizing = true;
        }
    }

    /// <summary>容量を調べ終えた表示にする</summary>
    /// <param name="path">リポジトリのフォルダのパス</param>
    private void FinishSizing(string path)
    {
        _sizing.Remove(path);
        if (FindRow(path) is { } row)
        {
            row.IsWaitingSize = false;
            row.IsSizing = false;
        }
        NotifyChecking();
    }

    /// <summary>調べた容量を行と控えに出す</summary>
    /// <param name="path">リポジトリのフォルダのパス</param>
    /// <param name="result">読み取りの結果</param>
    private void ShowSize(string path, FolderSizeResult result)
    {
        if (result.Bytes is not { } bytes)
        {
            FindRow(path)?.ShowSizeProblem(result.IsTimedOut ? "容量を時間内に調べられませんでした" : "容量を調べられませんでした");
            if (_logged.Add($"size|{path}|{result.Error}"))
            {
                log.Write($"容量: {path}", new InvalidOperationException(result.Error));
            }
            return;
        }

        FindRow(path)?.ShowSize(bytes);
        if (!_sizes.TryGetValue(path, out var saved) || saved != bytes)
        {
            _sizes[path] = bytes;
            _isCacheDirty = true;
            SaveCacheLaterAsync().Forget();
        }
    }

    /// <summary>確認中かどうかで変わる表示を知らせる</summary>
    private void NotifyChecking()
    {
        OnPropertyChanged(nameof(IsChecking));
        OnPropertyChanged(nameof(IsIdle));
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
        // 読んでいる間の操作を次に拾えるよう、記録の日時は読む前に控える
        var stamp = await Task.Run(() => GitChangeStamp.Read(row.FullPath), cancellationToken);
        // 読み始めに行の更新が動いていた行は、先に終わっても古い値を出さない
        var startedBusy = yieldToUpdate && _busy.Contains(row.FullPath);
        var read = await Task.Run(() => client.ReadStatusAsync(row.FullPath, cancellationToken), cancellationToken);
        var keepDisplay = startedBusy || (yieldToUpdate && _busy.Contains(row.FullPath));
        if (!keepDisplay)
        {
            if (read.Status is not null && stamp is { } value)
            {
                _stamps[row.FullPath] = value;
            }
            else
            {
                _stamps.Remove(row.FullPath);
            }
        }
        if (read.Status is not { } status)
        {
            if (!keepDisplay)
            {
                row.ShowProblem(read.Command.IsUnsafeOwner ? "持ち主が違うため読めません (safe.directory)"
                    : read.Command.IsTimedOut ? "時間内に終わりませんでした"
                    : "読めませんでした");
                // 控えの状態は消さない。次に起動したときも、最後に読めた状態を出すため
            }
            Log("git read", row.FullPath, read.Command);
            return null;
        }

        if (!keepDisplay)
        {
            row.Show(status);
            RememberStatus(row.FullPath, status);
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
        if (fetched is null)
        {
            // 手元のブランチが動く設定なので、自動では確認しない
            return;
        }
        if (!fetched.Succeeded)
        {
            _fetchFailed.Add(row.FullPath);
            row.ShowProblem(FetchFailedText);
            Log("git fetch", row.FullPath, fetched);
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
            RememberStatus(row.FullPath, latest);
        }
    }

    /// <summary>git の失敗をログに残す</summary>
    /// <param name="step">段階の名前</param>
    /// <param name="path">対象のリポジトリのフォルダのパス</param>
    /// <param name="result">コマンドの結果</param>
    private void Log(string step, string path, GitCommandResult result)
    {
        if (_logged.Add($"{step}|{path}|{result.Error}"))
        {
            log.Write($"{step}: {path} (終了コード {result.ExitCode})", new InvalidOperationException(result.Error));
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
        RowsShown?.Invoke(this, EventArgs.Empty);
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
                else if (node.IsRepository && _statuses.TryGetValue(node.Path, out var saved))
                {
                    // 読み終わるまでは、前に読んだ状態を出す
                    row.Show(saved.ToStatus());
                    if (saved.ChangedFiles is { } count)
                    {
                        row.ShowChanged(count);
                    }
                }
                // git で読めないリポジトリは状態の控えが無いので、容量は別に出す
                if (old is null && node.IsRepository && _sizes.TryGetValue(node.Path, out var bytes))
                {
                    row.ShowSize(bytes);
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

        // 一覧から消えたリポジトリの分は持ち続けない
        var paths = rows.Values.Select(r => r.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in _changes.Keys.Where(p => !paths.Contains(p)).ToList())
        {
            _changes.Remove(path);
        }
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
        if (_isCacheDirty)
        {
            SaveCacheAsync().Forget();
        }
    }
}
