using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MmmSdk.Core.Components.Git;
using MmmSdk.Core.Components.Logging;
using MmmSdk.Core.Components.Storage;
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

    /// <summary>確認に失敗したリポジトリ</summary>
    private readonly HashSet<string> _fetchFailed = new(StringComparer.OrdinalIgnoreCase);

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
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsFetching { get; private set; }

    /// <summary>操作できるか</summary>
    public bool IsIdle => !IsFetching;

    /// <summary>一覧が空のときの案内</summary>
    /// <remarks>行があれば空文字</remarks>
    [ObservableProperty]
    public partial string EmptyMessage { get; private set; } = "";

    /// <summary>監視フォルダが 1 つも無いか</summary>
    [ObservableProperty]
    public partial bool HasNoFolders { get; private set; }

    /// <summary>ページを開いたときに読み直して確認する</summary>
    /// <returns>読み直しの完了を表すタスク</returns>
    /// <remarks>利用者の操作ではないので認証の入力画面を出さない</remarks>
    public Task OpenAsync() => RefreshAsync(fetch: true, allowPrompt: false);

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
        if (IsFetching || await folderPicker.PickFolderAsync() is not { } folder)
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
        if (!IsFetching && _settings.Folders.Remove(folder))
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
        if (!IsFetching && !_settings.Excluded.Contains(row.FullPath, StringComparer.OrdinalIgnoreCase))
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
        if (!IsFetching && _settings.Excluded.Remove(folder))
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
        string? failure = null;
        try
        {
            await repository.SaveAsync(_settings);
        }
        catch (DataFileException ex)
        {
            failure = ex.Message;
        }
        ShowFolders();
        await RefreshAsync(fetch: true, allowPrompt: false);
        // 読み直しがエラーの表示を消すので、あとで出す
        if (failure is not null)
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
            Error.Show("Git が見つかりません。Git for Windows をインストールしてから、更新ボタンを押してください。");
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

        using var gate = new SemaphoreSlim(Parallelism);

        var targets = _rowsByNode.Values.Where(r => r.Node.IsRepository).ToList();
        // 手元だけの読み直しはすぐ終わり、輪がちらつくので出さない
        foreach (var row in targets)
        {
            row.IsUpdating = fetch;
        }

        await Task.WhenAll(targets.Select(async row =>
        {
            try
            {
                await gate.WaitAsync(cancellationToken);
                try
                {
                    await ReadRepositoryAsync(client, row, fetch, allowPrompt, cancellationToken);
                }
                finally
                {
                    gate.Release();
                }
            }
            finally
            {
                row.IsUpdating = false;
            }
        }).ToList());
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
            Error.Set(result.RecoveryMessage);
            _isLoaded = true;
            ShowFolders();
        }
        catch (DataFileException ex)
        {
            Error.Show(ex.Message);
        }
    }

    /// <summary>1 つのリポジトリを読んで確認する</summary>
    /// <param name="client">git の呼び出し</param>
    /// <param name="row">表示する行</param>
    /// <param name="fetch">リモートの更新も確認するか</param>
    /// <param name="allowPrompt">認証の入力画面を出してよいか</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>読み取りの完了を表すタスク</returns>
    private async Task ReadRepositoryAsync(GitClient client, GitRow row, bool fetch, bool allowPrompt, CancellationToken cancellationToken)
    {
        var read = await Task.Run(() => client.ReadStatusAsync(row.FullPath, cancellationToken), cancellationToken);
        if (read.Status is not { } status)
        {
            row.ShowProblem(read.Command.IsUnsafeOwner ? "持ち主が違うため読めません (safe.directory)" : "読めませんでした");
            Log("git status", row, read.Command);
            return;
        }
        row.Show(status);

        // 追跡するリモートのブランチが無ければ、確認しても出す数が無い
        if (status.Behind is null)
        {
            return;
        }

        if (!fetch)
        {
            // 手元だけの読み直しでは、前の確認の失敗を出し続ける
            if (_fetchFailed.Contains(row.FullPath))
            {
                row.ShowProblem(FetchFailedText);
            }
            return;
        }

        var fetched = await Task.Run(() => client.FetchAsync(row.FullPath, allowPrompt, cancellationToken), cancellationToken);
        if (!fetched.Succeeded)
        {
            _fetchFailed.Add(row.FullPath);
            row.ShowProblem(FetchFailedText);
            Log("git fetch", row, fetched);
            return;
        }
        _fetchFailed.Remove(row.FullPath);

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
            var row = new GitRow(node, level) { IsExpanded = !_collapsed.Contains(node.Path) };
            // リポジトリでなくなったフォルダに、前のブランチや件数を残さない
            if (node.IsRepository && previous.TryGetValue(node.Path, out var old) && old.Node.IsRepository)
            {
                row.CopyFrom(old);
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
        _disposed.Cancel();
        _disposed.Dispose();
    }
}
