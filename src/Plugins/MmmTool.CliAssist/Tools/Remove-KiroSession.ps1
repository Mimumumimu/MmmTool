<#
.SYNOPSIS
  Kiro CLI の会話履歴を選んで削除する。

.DESCRIPTION
  ターミナル内で完結し、別ウィンドウは出さない。
  1. 作業フォルダの一覧から選ぶ
  2. 選んだフォルダ内のセッションを選ぶ
  3. 確認のうえ、削除 → 2 に戻る (q で終了するまで繰り返せる)

  一覧の取得と削除は、kiro-cli で行う。
    - V2 (旧方式)の一覧と削除は、公式コマンド (chat --list-sessions / --delete-session)。
      V2 の子は、~/.kiro/sessions/cli/<ID>.json の parent_session_id で親を判断する。
    - V3 (新方式)の一覧は、kiro-cli acp --agent-engine v3 の session/list (JSON-RPC 2.0)で取る。
      chat --list-sessions には V3 が出ない。子は、親ごとに filter.subagentOf (Kiro の内部の仕様)を付けて取る。
      削除は、V2 と同じ chat --delete-session。
  Kiro の削除は戻せない。ごみ箱へは送らない。

  親子の扱い:
    - サブエージェントの会話 (子)は、親の下に「└」で並べる。親には「(子 N 件)」と付ける。
    - 子だけを選べば、子だけを消す。親を選ぶと、子も一緒に消す。
    - V3 は、親を消すと Kiro が子も消すので、子には --delete-session を呼ばず、消し残しのファイルの片付けだけをする。
      V2 は、親を消しても子が残るので、子にも --delete-session を呼ぶ。

  操作: ↑↓ 移動 / Space 選択・解除 / Tab 選択・解除して下へ (Shift+Tab は上へ) / a 全選択・全解除 / Enter 決定 (未選択ならカーソル行)
        Backspace Esc 1 つ前に戻る / q 終了
  入力がリダイレクトされている場合は番号入力 (例: 1,3,5-7 / a / b=戻る / q=終了)になる。

  -All を付けると手順 2 を省略し、選んだフォルダの全セッションを対象にする。
  -WhatIf を付けると、削除せず対象を表示するだけ。
  V3 で開いている会話 (~/.kiro/session-leases/<ID>.lease がある)は、一覧に「[開いています]」と出し、削除の対象から外す。
  開いている親の子も、開いているものとして扱う。V2 は開いているかを判定できないので、先に閉じておく。
#>
[CmdletBinding()]
param(
    [switch]$All,
    [switch]$WhatIf
)

$ErrorActionPreference = 'Stop'

# 画面部品 (矢印キーで選ぶ画面)は同じフォルダの SessionMenu.ps1
. (Join-Path $PSScriptRoot 'SessionMenu.ps1')

if (-not (Get-Command kiro-cli -ErrorAction SilentlyContinue)) {
    Write-Host 'kiro-cli が見つかりません。'
    return
}

$KiroTimeoutSeconds = 60

# Kiro の保存先。公式の削除コマンドが消し残す <id>.history / <id>.lock と、V2 の <id>.json (親の ID)は sessions\cli にあり、
# V3 で開いている会話の <id>.lease は session-leases にある
$kiroHome = if ($env:KIRO_HOME) { $env:KIRO_HOME } else { Join-Path $env:USERPROFILE '.kiro' }
$sessionDir = Join-Path $kiroHome 'sessions\cli'
$leaseDir = Join-Path $kiroHome 'session-leases'

# kiro-cli を動かして標準出力の行を返す。エラー出力は捨てる (結果は一覧の取り直しで確かめる)
# 動いている間は、スピナーと $Message を出す (kiro-cli は応答に時間がかかり、何も出さないと止まって見えるため)
# $KiroTimeoutSeconds で終わらなければ、kiro-cli を止めて、分かるエラーを出す
function Invoke-Kiro([string[]]$KiroArgs, [string]$Message) {
    $old = [Console]::OutputEncoding
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
    try {
        $lines = Invoke-WithSpinner $Message {
            param($KiroArgs)
            $ErrorActionPreference = 'Continue'   # 標準エラーの出力で止まらないように
            & kiro-cli @KiroArgs 2>$null
        } @(, $KiroArgs) $KiroTimeoutSeconds
        return @($lines | ForEach-Object { [string]$_ })
    }
    catch [System.TimeoutException] { throw "kiro-cli が $KiroTimeoutSeconds 秒以内に応答しませんでした。" }
    finally { [Console]::OutputEncoding = $old }
}

# V3 の一覧 (kiro-cli acp)を取る。制限時間は、全体ではなく、1 件の応答ごとに当てる (会話が多いと、やり取りの回数が増えるため)
# 別のスレッドで動くので、このスクリプトの関数や変数は見えない。値は引数で渡す
$fetchV3Action = {
    param($TimeoutSeconds)
    $ErrorActionPreference = 'Continue'   # 標準エラーの出力で止まらないように

    # acp: 標準入出力で 1 行 1 件の JSON-RPC 2.0 をやり取りする
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = (Get-Command kiro-cli -ErrorAction Stop).Source
    $psi.Arguments = 'acp --agent-engine v3'
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = New-Object System.Text.UTF8Encoding($false)
    # Windows PowerShell 5.1 は、送る文字列の先頭に BOM を付けてしまう。起動する間だけ、入力の文字コードを BOM なしの UTF-8 にして避ける
    $oldInputEncoding = [Console]::InputEncoding
    try { [Console]::InputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }
    try { $proc = [System.Diagnostics.Process]::Start($psi) }
    finally { try { [Console]::InputEncoding = $oldInputEncoding } catch { } }
    $errTask = $proc.StandardError.ReadToEndAsync()   # エラー出力は捨てる。読み捨てないと、たまって止まるため
    $nextId = @{ Value = 1 }

    # 要求を 1 件送って、同じ id の応答の result を返す。通知と、Kiro から来る要求は読み捨てる
    function Invoke-Acp([string]$Method, $Params) {
        $id = $nextId.Value
        $nextId.Value++
        $json = ConvertTo-Json ([ordered]@{ jsonrpc = '2.0'; id = $id; method = $Method; params = $Params }) -Depth 10 -Compress
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($json + "`n")
        $proc.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length)
        $proc.StandardInput.BaseStream.Flush()

        $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
        while ($true) {
            $remain = [int]($deadline - [DateTime]::UtcNow).TotalMilliseconds
            if ($remain -le 0) { throw "kiro-cli が $TimeoutSeconds 秒以内に応答しませんでした。" }
            $task = $proc.StandardOutput.ReadLineAsync()
            if (-not $task.Wait($remain)) { throw "kiro-cli が $TimeoutSeconds 秒以内に応答しませんでした。" }
            $line = $task.Result
            if ($null -eq $line) { throw 'kiro-cli acp が途中で終了しました。' }
            try { $msg = $line | ConvertFrom-Json } catch { continue }
            if ($null -eq $msg -or $msg.id -ne $id -or $msg.PSObject.Properties['method']) { continue }
            if ($msg.PSObject.Properties['error']) {
                throw "kiro-cli acp が $Method でエラーを返しました: $($msg.error | ConvertTo-Json -Compress)"
            }
            return $msg.result
        }
    }

    # session/list を、nextCursor が返らなくなるまで繰り返して、セッションを全部返す
    function Get-AcpSessions($Filter) {
        $items = @()
        $cursor = $null
        while ($true) {
            $params = @{}
            foreach ($key in $Filter.Keys) { $params[$key] = $Filter[$key] }
            if ($cursor) { $params['cursor'] = $cursor }
            $result = Invoke-Acp 'session/list' $params
            if ($result.sessions) { $items += $result.sessions }
            $cursor = $result.nextCursor
            if (-not $cursor) { return $items }
        }
    }

    $v3 = New-Object 'System.Collections.Generic.List[object]'
    try {
        [void](Invoke-Acp 'initialize' @{ protocolVersion = 1; clientCapabilities = @{} })
        # 親は、全作業フォルダ分が返る。子は、親ごとに filter.subagentOf で取る
        # filter.subagentOf は Kiro の内部の仕様で、公式の説明は無い。取れないときは、ここで止めて分かるエラーを出す
        foreach ($p in @(Get-AcpSessions @{})) {
            if (-not $p.sessionId) { continue }
            $parentId = [string]$p.sessionId
            $v3.Add([pscustomobject]@{ Id = $parentId; Cwd = $p.cwd; Title = $p.title; UpdatedAt = $p.updatedAt; Parent = $null })
            $filter = @{ _meta = @{ kiro = @{ filter = @{ subagentOf = $parentId } } } }
            foreach ($c in @(Get-AcpSessions $filter)) {
                if (-not $c.sessionId) { continue }
                $cwd = if ($c.cwd) { $c.cwd } else { $p.cwd }
                $v3.Add([pscustomobject]@{ Id = [string]$c.sessionId; Cwd = $cwd; Title = $c.title; UpdatedAt = $c.updatedAt; Parent = $parentId })
            }
        }
    }
    finally {
        try { $proc.StandardInput.Close() } catch { }
        if (-not $proc.HasExited) { $proc.Kill() }
        $proc.Dispose()
    }
    [pscustomobject]@{ V3 = $v3.ToArray() }
}

# V2 の一覧 (公式コマンド)と V3 の一覧を続けて取る。文言が同じなので、スピナーは 1 つに見える
function Invoke-KiroFetch([string]$Message) {
    $v2Text = @(Invoke-Kiro @('chat', '--list-sessions', '--all-cwds', '--format', 'json') $Message) -join "`n"

    $old = [Console]::OutputEncoding
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
    try {
        $result = @(Invoke-WithSpinner $Message $fetchV3Action @($KiroTimeoutSeconds))
        return [pscustomobject]@{ V2Text = $v2Text; V3 = $result[0].V3 }
    }
    catch {
        # 別のスレッドで起きた例外は、包まれて届く。中の文言だけを出す
        $inner = $_.Exception
        while ($inner.InnerException) { $inner = $inner.InnerException }
        throw $inner.Message
    }
    finally { [Console]::OutputEncoding = $old }
}

# 更新日時 (ISO 8601 の文字列、PowerShell が変換した日時、またはエポックからの秒・ミリ秒)をローカル時刻にする
function ConvertTo-LocalTime($Value) {
    if ($null -eq $Value) { return [datetimeoffset]::FromUnixTimeSeconds(0).LocalDateTime }
    if ($Value -is [datetime]) { return $Value.ToLocalTime() }
    if ($Value -is [int] -or $Value -is [long] -or $Value -is [double]) {
        if ($Value -gt 1e11) { return [datetimeoffset]::FromUnixTimeMilliseconds([long]$Value).LocalDateTime }
        return [datetimeoffset]::FromUnixTimeSeconds([long]$Value).LocalDateTime
    }
    return [datetimeoffset]::Parse([string]$Value, [Globalization.CultureInfo]::InvariantCulture).LocalDateTime
}

# タイトルを 1 行にして 60 文字で切り詰める
function Format-Title($Title) {
    $text = ([string]$Title -replace '\s+', ' ').Trim()
    if (-not $text) { return '(タイトルなし)' }
    if ($text.Length -gt 60) { $text = $text.Substring(0, 60) + '…' }
    return $text
}

# ID はファイル名に使うので、英数字・ハイフン・アンダースコアだけを受け付ける
function Test-SafeId([string]$Id) {
    return $Id -match '^[0-9A-Za-z_-]+$'
}

# Source は v2 / v3、Parent は親の ID (親が無ければ $null)
function New-KiroSession($Id, $Cwd, $UpdatedAt, $Title, [string]$Source, $Parent) {
    [pscustomobject]@{
        Id       = [string]$Id
        Updated  = ConvertTo-LocalTime $UpdatedAt
        Title    = Format-Title $Title
        Cwd      = if ($Cwd) { [string]$Cwd } else { '(cwd 不明)' }
        Source   = $Source
        Parent   = $Parent
        Open     = $false
        Children = New-Object 'System.Collections.Generic.List[object]'
    }
}

# V2 の子は、~/.kiro/sessions/cli/<ID>.json の parent_session_id が親の ID
function Get-V2ParentId([string]$Id) {
    if (-not (Test-SafeId $Id)) { return $null }
    $path = Join-Path $sessionDir "$Id.json"
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $null }
    try { $parent = (Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json).parent_session_id }
    catch { return $null }
    if ($parent) { return [string]$parent }
    return $null
}

# いちばん上の親を返す。孫がいても親にまとめるため、親をたどる。輪になっていても止まるように、たどる回数を数える
function Get-RootSession($Session, $ById) {
    for ($i = 0; $i -lt $ById.Count; $i++) {
        if (-not $Session.Parent -or -not $ById.ContainsKey([string]$Session.Parent)) { return $Session }
        $Session = $ById[[string]$Session.Parent]
    }
    return $Session
}

# 全作業フォルダのセッションを、フォルダごとにまとめて新しい順に返す。子は親にぶら下げる
function Get-Groups([string]$Message = 'セッション一覧を読み込んでいます…') {
    # Kiro の保存先が無ければ、会話データは無い (kiro-cli を動かさず、保存先も作らせない)
    if (-not (Test-Path -LiteralPath $kiroHome -PathType Container)) { return @() }

    $fetched = Invoke-KiroFetch $Message
    $byId = New-Object 'System.Collections.Generic.Dictionary[string,object]'

    $text = [string]$fetched.V2Text
    $start = $text.IndexOfAny([char[]]@('[', '{'))
    if ($start -ge 0) {
        try { $data = ConvertFrom-Json -InputObject $text.Substring($start) }
        catch { throw "セッション一覧を読み取れません。kiro-cli の出力: $text" }
        foreach ($entry in @($data)) {
            foreach ($s in @($entry.sessions)) {
                if (-not $s.sessionId) { continue }
                $id = [string]$s.sessionId
                $byId[$id] = New-KiroSession $id $entry.cwd $s.updatedAt $s.title 'v2' (Get-V2ParentId $id)
            }
        }
    }
    # 同じ ID は V3 を優先する (V2 の一覧に V3 が混ざっても、重ならないように)
    foreach ($s in @($fetched.V3)) {
        $session = New-KiroSession $s.Id $s.Cwd $s.UpdatedAt $s.Title 'v3' $s.Parent
        $session.Open = (Test-SafeId $session.Id) -and (Test-Path -LiteralPath (Join-Path $leaseDir "$($session.Id).lease") -PathType Leaf)
        $byId[$session.Id] = $session
    }

    $tops = New-Object 'System.Collections.Generic.List[object]'
    foreach ($s in @($byId.Values)) {
        $root = Get-RootSession $s $byId
        if ([object]::ReferenceEquals($root, $s)) { $tops.Add($s) } else { $root.Children.Add($s) }
    }

    foreach ($top in $tops) {
        $sorted = @($top.Children | Sort-Object Updated -Descending)
        $top.Children.Clear()
        $top.Children.AddRange([object[]]$sorted)
        # 開いている親の子は、開いているもの。子が開いている親は、子ごと消してしまうので、開いているもの
        if ($top.Open) { foreach ($child in $top.Children) { $child.Open = $true } }
        elseif (@($top.Children | Where-Object { $_.Open }).Count -gt 0) { $top.Open = $true }
    }

    $groups = [ordered]@{}
    foreach ($top in $tops) {
        if (-not $groups.Contains($top.Cwd)) {
            $groups[$top.Cwd] = [pscustomobject]@{
                Name     = $top.Cwd
                Count    = 0
                Last     = $top.Updated
                Sessions = New-Object 'System.Collections.Generic.List[object]'
            }
        }
        $group = $groups[$top.Cwd]
        $group.Count += 1 + $top.Children.Count
        if ($top.Updated -gt $group.Last) { $group.Last = $top.Updated }
        $group.Sessions.Add($top)
    }
    @($groups.Values | Sort-Object Last -Descending)
}

# 選ぶ画面の行。親を新しい順に並べ、各親のすぐ下に子を並べる
function Get-Rows([object[]]$Groups) {
    $tops = @($Groups | ForEach-Object { $_.Sessions } | Sort-Object Updated -Descending)
    @(& {
        foreach ($top in $tops) {
            [pscustomobject]@{ Kind = 'parent'; Session = $top }
            foreach ($child in $top.Children) { [pscustomobject]@{ Kind = 'child'; Session = $child } }
        }
    })
}

function Format-Row($Row, [bool]$Multi) {
    $s = $Row.Session
    if ($Row.Kind -eq 'child') {
        $text = '  └ {0:yyyy-MM-dd HH:mm} | {1}' -f $s.Updated, $s.Title
    }
    else {
        $text = '{0:yyyy-MM-dd HH:mm} | {1}' -f $s.Updated, $s.Title
        if ($s.Children.Count -gt 0) { $text += " (子 $($s.Children.Count) 件)" }
    }
    if ($s.Open) { $text += ' [開いています]' }
    if ($Multi -and $Row.Kind -eq 'parent') { $text += "  [$($s.Cwd)]" }
    $text
}

# 選んだ行から、削除する対象を作る。親を選ぶと子も入れる。開いているものは、対象から外して別に返す
function Expand-Targets([object[]]$Rows) {
    $seen = New-Object 'System.Collections.Generic.HashSet[string]'
    $targets = New-Object 'System.Collections.Generic.List[object]'
    $excluded = New-Object 'System.Collections.Generic.List[object]'
    foreach ($row in $Rows) {
        $s = $row.Session
        $list = New-Object 'System.Collections.Generic.List[object]'
        $list.Add($s)
        if ($row.Kind -eq 'parent') { $list.AddRange($s.Children) }
        foreach ($t in $list) {
            if (-not $seen.Add($t.Id)) { continue }
            if ($t.Open) { $excluded.Add($t) } else { $targets.Add($t) }
        }
    }
    [pscustomobject]@{ Targets = $targets.ToArray(); Excluded = $excluded.ToArray() }
}

# 確認の一覧の 1 行。親も一緒に消える子は、字下げして「└」を付ける
function Format-Target($Target, $TargetIds) {
    $indent = if ($Target.Parent -and $TargetIds.Contains([string]$Target.Parent)) { '└ ' } else { '' }
    '  {0}{1:yyyy-MM-dd HH:mm} | {2}' -f $indent, $Target.Updated, $Target.Title
}

# $CallKiro が $false の子 (V3 で親と一緒に消える)は、Kiro の削除を呼ばず、消し残しの片付けだけをする
function Remove-KiroSession($Session, [bool]$CallKiro, [string]$Message) {
    if (-not (Test-SafeId $Session.Id)) { return }
    if ($CallKiro) {
        # v3 のセッションは、削除できていても「見つからない」というエラーが出るので、結果は呼び出し側が一覧の取り直しで確かめる
        [void](Invoke-Kiro @('chat', '--delete-session', $Session.Id) $Message)
    }
    foreach ($ext in 'history', 'lock') {
        $path = Join-Path $sessionDir "$($Session.Id).$ext"
        if (Test-Path -LiteralPath $path -PathType Leaf) { Remove-Item -LiteralPath $path -Force }
    }
}

# 画面の流れ: 1 作業フォルダ選択 → 2 セッション選択 → 3 確認・削除 → 2 へ
$step = 1
$pickedGroups = @()
$rows = @()
$pickedRows = @()

while ($true) {
    if ($step -eq 1) {
        $groups = Get-Groups
        if (-not $groups) { Write-Host '履歴がありません。'; return }

        $r = Read-Selection $groups {
            param($g) '{0:yyyy-MM-dd HH:mm} | {1,3} 件 | {2}' -f $g.Last, $g.Count, $g.Name
        } '作業フォルダを選択' '終了'
        if ($r.Action -ne 'ok') { Write-Host '終了しました。'; return }

        $pickedGroups = $r.Items
        $rows = @(Get-Rows $pickedGroups)
        $step = 2
    }
    elseif ($step -eq 2) {
        if ($All) { $pickedRows = $rows; $step = 3; continue }

        $multi = @($pickedGroups).Count -gt 1
        $r = Read-Selection $rows {
            param($row) Format-Row $row $multi
        } '削除するセッションを選択' '戻る'
        if ($r.Action -eq 'quit') { Write-Host '終了しました。'; return }
        if ($r.Action -eq 'back') { $step = 1; continue }

        $pickedRows = $r.Items
        $step = 3
    }
    else {
        $expanded = Expand-Targets $pickedRows
        $targets = @($expanded.Targets)
        $excluded = @($expanded.Excluded)

        Write-Host ''
        if ($excluded.Count -gt 0) {
            Write-Host "開いているため、$($excluded.Count) 件を対象から外しました。" -ForegroundColor Yellow
            $excluded | ForEach-Object { Write-Host ('  {0:yyyy-MM-dd HH:mm} | {1}' -f $_.Updated, $_.Title) }
        }
        if ($targets.Count -eq 0) {
            Write-Host '削除できるセッションがありません。'
            $step = if ($All) { 1 } else { 2 }
            Write-Host ''
            continue
        }

        $targetIds = New-Object 'System.Collections.Generic.HashSet[string]'
        foreach ($t in $targets) { [void]$targetIds.Add($t.Id) }
        Write-Host "$($targets.Count) 件を削除します。戻せません。"
        $targets | ForEach-Object { Write-Host (Format-Target $_ $targetIds) }

        if ($WhatIf) {
            Write-Host '(-WhatIf のため削除しません)'
            $step = if ($All) { 1 } else { 2 }
            continue
        }
        $answer = Read-Host '実行しますか？ (y/N)'
        if ($answer.Normalize([System.Text.NormalizationForm]::FormKC) -match '^[yY]') {
            $count = $targets.Count
            $n = 0
            foreach ($t in $targets) {
                $n++
                # V3 の子は、親を消すと Kiro が一緒に消す。親も対象なら、Kiro の削除は呼ばない
                $callKiro = -not ($t.Source -eq 'v3' -and $t.Parent -and $targetIds.Contains([string]$t.Parent))
                Remove-KiroSession $t $callKiro ('削除しています ({0}/{1}) {2:yyyy-MM-dd HH:mm} | {3}' -f $n, $count, $t.Updated, $t.Title)
            }

            # 一覧を取り直して、消えたかを確かめる。同じフォルダのセッション選択へ戻る (残りが 1 件も無ければフォルダ選択へ)
            $groups = Get-Groups '削除できたかを確かめています…'
            $remainIds = @($groups | ForEach-Object { $_.Sessions } | ForEach-Object { $_; $_.Children } | ForEach-Object { $_.Id })
            $failed = @($targets | Where-Object { $remainIds -contains $_.Id })
            if ($failed.Count -gt 0) {
                Write-Host "$($failed.Count) 件を削除できませんでした。Kiro で開いていないか確認してください。" -ForegroundColor Yellow
                $failed | ForEach-Object { Write-Host ('  {0:yyyy-MM-dd HH:mm} | {1}' -f $_.Updated, $_.Title) }
            }
            if ($failed.Count -lt $targets.Count) { Write-Host '完了しました。' -ForegroundColor Green }

            $names = @($pickedGroups | ForEach-Object { $_.Name })
            $pickedGroups = @($groups | Where-Object { $names -contains $_.Name })
            $rows = if ($pickedGroups.Count -gt 0) { @(Get-Rows $pickedGroups) } else { @() }
            $step = if ($rows.Count -gt 0 -and -not $All) { 2 } else { 1 }
        }
        else {
            Write-Host '取りやめました。'
            $step = if ($All) { 1 } else { 2 }
        }
        Write-Host ''
    }
}
