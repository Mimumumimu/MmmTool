# 全体構成

アプリ全体の構成 (プロジェクト・フォルダ・DI・起動と終了の順序・エラーの扱い・C# の書き方・開発時の注意)と、その決定の理由。

## プロジェクト

- コードは `src/` の下に、役割ごとのフォルダ (`App/` ホスト・`Plugins/` 機能・`Data/` DB・`Users/` ユーザー・`CodeMaster/` コードマスタ・`DayContent/` 日ごとの内容の契約・`NotificationChannels/` 通知の送信先・`Auth/` Web 版のログイン)で置く
  - `App/` の中で、複数のプロジェクトでできているアプリ (`MmmToolWeb`)は、アプリの名前のフォルダの下に `Server/` と `Client/` を置く
  - どのフォルダも「役割 / プロジェクト」の形にする
  - `external/` (SDK のサブモジュール)・`docs/`・`scripts/` は `src/` の外に置く
  - ソリューションのフォルダも同じ名前にそろえる

| プロジェクト | 対象 | 役割 |
| --- | --- | --- |
| `src/App/MmmTool` | `net10.0-windows10.0.19041.0`(WinUI 3) | ホスト。メインウィンドウ・サイドバー・トレイ・機能のオン・オフ・設定ページを持ち、機能のプラグインを参照して登録する |
| `src/App/MmmToolWeb/Server` / `src/App/MmmToolWeb/Client` | `net10.0`(ASP.NET Core) / `net10.0`(Blazor WebAssembly・AnyCPU) | 複数人が iPhone のホーム画面から使う Web 版で、別のソリューション `MmmToolWeb.slnx` にある。`Server` は画面の配信と API を持つ常駐する EXE で、`Client` はブラウザで動く画面。仕様は [specs/web.md](specs/web.md) |
| `src/Plugins/MmmToolWeb.Features` / `src/Plugins/MmmToolWeb.Features.Client` | `net10.0` (ASP.NET Core) / `net10.0` (Razor クラスライブラリ・AnyCPU) | Web 版の、機能の差し込み口。サーバー側の `IWebFeature` と、ブラウザ側の `ClientFeature`・ホーム画面・上のバー。機能は、これを通して足し、本体に機能の名前を書かない。MmmTool は参照しない。仕様は [specs/web.md](specs/web.md) |
| `src/Plugins/MmmToolWeb.Notes` / `src/Plugins/MmmToolWeb.Notes.Client` | `net10.0` (ASP.NET Core) / `net10.0` (Razor クラスライブラリ・AnyCPU) | ノートの Web 版のサーバー側の API と、ブラウザ側の画面・API の型。ノートの読み書きは、MmmTool と同じ `MmmTool.Notes.Core` と `MmmTool.Data.SqlServer` を使う |
| `src/Plugins/MmmToolWeb.Reminders` / `src/Plugins/MmmToolWeb.Reminders.Client` | `net10.0` (ASP.NET Core) / `net10.0` (Razor クラスライブラリ・AnyCPU) | リマインダーの Web 版のサーバー側の API と、ブラウザ側の画面・API の型。読み書きは、要求ごとに作る `SqlServerReminderWebRepository` で、SQL は PC 版の `SqlServerReminderRepository` と共有する `ReminderSql`。判定は、MmmTool と同じ `MmmTool.Reminders.Core` を使う。仕様は [specs/web.md](specs/web.md) の「リマインダー (Web 版)」 |
| `src/Plugins/MmmToolWeb.WorkItems` | `net10.0` (ASP.NET Core) | 作業管理の Web 版のサーバー側。画面と API は持たず、ノートの画面に作業報告を出すための提供元 `WorkReportDayContentSource` を登録するだけ。読みは、MmmTool と同じ `MmmTool.WorkItems.Core` と `MmmTool.Data.SqlServer` を使う |
| `src/Plugins/MmmToolWeb.Messages` / `src/Plugins/MmmToolWeb.Messages.Client` | `net10.0` (ASP.NET Core) / `net10.0` (Razor クラスライブラリ・AnyCPU) | メッセージの Web 版のサーバー側の API と、ブラウザ側の画面・API の型。宛先の読み出しと依頼の保存は、MmmTool と同じ `MmmTool.Messages.Core` と `MmmTool.Data.SqlServer` を使う。外部へ送る処理は無い |
| `src/Auth/MmmToolWeb.Auth.Core` / `src/Data/MmmToolWeb.Data.SqlServer` | `net10.0` | MmmTool は参照しない。Web 版のパスキーの手続き (画面に依存しない) / Web 版の認証用の表の保存 (SQL Server だけ) |
| `src/App/MmmBatch` | `net10.0-windows10.0.19041.0`(WinUI 3) | サーバーで動かし続けるバッチ処理のホストで、別のソリューション `MmmBatch.slnx` にある。リマインダー・メッセージ・ノートの送信 (ntfy・Discord・Web 版通知)を持つ。仕様は [specs/mmmbatch.md](specs/mmmbatch.md) |
| `src/Plugins/MmmBatch.Sending.Core` / `src/Plugins/MmmBatch.Sending` | `net10.0` / `net10.0-windows10.0.19041.0` | MmmBatch の、機能に共通の部分で、送る口・ntfy / Discord・送信のログ・仕事を動かす監視 `BatchMonitor`・仕事の口 `IBatchJob`・通知の窓口と、機能に共通の画面の部品を持つ。**外部へ送る処理は、MmmBatch のプロジェクトだけに置く** (MmmTool は参照しない) |
| `src/Plugins/MmmBatch.ReminderSending(.Core)` / `src/Plugins/MmmBatch.MessageSending(.Core)` / `src/Plugins/MmmBatch.NoteSending(.Core)` | `net10.0` / `net10.0-windows10.0.19041.0` | MmmBatch の機能 (バッチ処理)ごとのプラグイン。定期の仕事・ページ (サイドバーの項目)・DI 登録の入口を持つ。ホストは機能の名前を持たないので、機能が増えたら、このプラグインを足す。`MmmTool.Reminders.Core`・`MmmTool.Messages.Core`・`MmmTool.Notes.Core`・`MmmTool.NotificationChannels.Core` の型は使うが、`MmmTool.Reminders` などの画面は参照しない。機能のプラグインどうしは参照しない |
| `src/App/MmmToolAdmin` | `net10.0-windows10.0.19041.0`(WinUI 3) | サーバーモードの管理ツールのホストで、別のソリューション `MmmToolAdmin.slnx` にある。機能は、ユーザー・共通設定・選択肢 (コードマスタ)の 3 つで、`AddFeaturePlugin` の 1 行で足す。仕様は [specs/mmmtooladmin.md](specs/mmmtooladmin.md) |
| `src/Data/MmmTool.Data.SqlServer.WinUI` | `net10.0-windows10.0.19041.0`(WinUI 3 のライブラリ) | DB の接続の入力欄 (`DatabaseConnectionForm` と ViewModel)と、接続の設定画面を開く口 `IConnectionSettingsDialogService`・登録 `AddConnectionSettingsDialog`・DB を読む画面の ViewModel の基底 `DatabaseViewModelBase`・読み込みの失敗の帯 `ConnectionErrorBar` を持ち、MmmTool・MmmBatch・MmmToolAdmin で共有する (入力欄は SQL Server の接続に依存するので、`MmmTool.Data.SqlServer` の隣に置く) |
| `src/Data/MmmToolAdmin.Data.SqlServer` | `net10.0` | MmmToolAdmin の DB の登録の入口 `AddMmmToolAdminSqlServer`。ログインとパスワードの保存名は MmmTool と同じにして、ユーザーと登録用コードの保存先を登録する |
| `src/Plugins/MmmToolAdmin.CommonSettings` | `net10.0-windows10.0.19041.0` | MmmToolAdmin の機能「共通設定」で、各機能が登録した設定の部品を並べるページを持つ。個々の部品を知らない |
| `src/Plugins/MmmToolAdmin.CodeMaster` | `net10.0-windows10.0.19041.0` | 共通設定に並ぶ設定の部品「選択肢」で、コードマスタの名前を編集できる区分を並べる。並べる部品と編集ウィンドウは、`MmmTool.CodeMaster` と共有する。編集できる区分は、プラグインに 1 行ずつ足す |
| `src/Plugins/MmmToolAdmin.Users` | `net10.0-windows10.0.19041.0` | MmmToolAdmin の機能「ユーザー」で、ユーザーの一覧と、登録用コードの発行のページを持つ |
| `src/Data/MmmBatch.Data.SqlServer` | `net10.0` | MmmTool には参照させない。MmmBatch が使う DB の実装で、`ReminderSendStatus` と、送る対象を読む問い合わせ、メッセージの通知の状態 `MessageDelivery` の読み出しと更新を持つ |
| `src/Plugins/MmmTool.<機能>.Core` | `net10.0` (Messages・Notes・Reminders は AnyCPU) | 機能の、UI に依存しない処理 (Entity・Repository・サービス)を持ち、Windows / WinUI を参照しない。Messages・Notes・Reminders の `.Core` は、Web 版の画面側 (ブラウザ)が、判定と上限を共有するために参照するので、AnyCPU にする。参照先の `CodeMaster.Core`・`DayContent.Core`・`NotificationChannels.Core`・`Users.Core`・`MmmSdk.Core` も AnyCPU。機能は Backlog / CliAssist / ClipboardTransfer / Git / Links / Messages / Notes / Reminders / Tools / WorkItems の 10 個 |
| `src/Plugins/MmmTool.<機能>` | `net10.0-windows10.0.19041.0`(WinUI 3 のライブラリ) | 機能の画面・ViewModel・DI 登録の入口 (`<機能>Plugin`)・機能が持つ資材 (CLI補助の補助スクリプト) |
| `src/Users/MmmTool.Users.Core` | `net10.0` | 機能をまたいで共有する、ユーザー。`AppUser`・今のユーザー `CurrentUser`・ログイン名とパスワードからの特定を持つ。画面は持たない。DB の保存先 (`IAppUserRepository`)のインターフェースだけを持ち、実装は `MmmTool.Data.<種類>` |
| `src/CodeMaster/MmmTool.CodeMaster.Core` | `net10.0` | 機能をまたいで共有する、コードマスタ。番号と名前と数値の組で、選択肢などに使う。コードマスタの 1 件 (`CodeMasterEntry`)・引くための入れ物 (`CodeBook`)・機能番号の台帳 (`CodeFeatures`)と、名前を編集する保存先の口 (`ICodeMasterRepository`)・編集できる区分の登録 (`CodeCategoryEditor`)を持つ。依存は SDK の Core だけ。機能番号は DB の値で、重なると意味が壊れ、ユーザーの Core や MmmBatch の SQL が機能の Core を参照せずに使えるので、各機能の Core に分けずこの台帳に置く。保存先の実装は `MmmTool.Data.<種類>` の表 `CodeMaster` ([specs/database.md](specs/database.md)) |
| `src/CodeMaster/MmmTool.CodeMaster` | `net10.0-windows` | コードマスタの名前を編集する画面で、設定ページの「選択肢」と編集ウィンドウ。登録された区分を並べるだけで、特定の機能を知らない。機能は `AddCodeCategoryEditor` で区分を足す ([specs/settings.md](specs/settings.md)の「選択肢」) |
| `src/DayContent/MmmTool.DayContent.Core` | `net10.0` | 機能をまたいで共有する、日ごとの内容の契約 `IDayContentSource`。提供する機能 (作業管理の作業報告など)と、使う機能 (ノート)の両方が、これだけを参照するので、機能どうしは参照しない。画面は持たず、依存は無い。仕様は [specs/notes-sources.md](specs/notes-sources.md) |
| `src/NotificationChannels/MmmTool.NotificationChannels.Core` | `net10.0` | 機能をまたいで共有する、通知の送信先。`NotificationChannel`・区分・規則・`INotificationChannelRepository` を持つ。リマインダーとメッセージの両方が使うので、どちらの機能の Core にも置かない。画面は持たず、登録の画面は `MmmTool.NotificationChannels` にある。保存先の実装は `MmmTool.Data.<種類>` |
| `src/NotificationChannels/MmmTool.NotificationChannels` | `net10.0-windows` | 通知の送信先の画面。送信先の一覧と登録のウィンドウ・設定ページの「送信先」「通知先」「通知を受け取る機能」の節・画面を開く口 `INotificationChannelDialogService` を持ち、`AddNotificationChannelScreens` で登録する。どの機能にも属さない共通の部品なので、リマインダーの機能には置かない。リマインダーの一覧画面は、この口で送信先の画面を開く |
| `src/Data/MmmTool.Data` | `net10.0` | DB の種類に依存しない部分で、DB の行のクラスと、アプリの型との変換・接続の設定・保存先を設定で選んで登録する共通の部品 `AddStorage` を持つ。全機能の分をここに集める。参照するのは、DB に保存する機能の `.Core`(Reminders・Messages・WorkItems・Notes)と `MmmTool.Users.Core`・`MmmTool.CodeMaster.Core`・`MmmTool.NotificationChannels.Core`。MmmBatch も参照するので、SQLite など DB の種類ごとの依存は入れない |
| `src/Data/MmmTool.Data.<種類>` | `net10.0` | その DB の Repository の実装で、`MmmTool.Data.SqlServer`・`MmmTool.Data.Sqlite` がある。SDK の `MmmSdk.Db.<種類>` を参照する。保存先の選び方は、「DI と起動」の「保存先」に書く |
| `src/Data/MmmTool.Data.Storage` | `net10.0` | ローカルは SQLite、DB モードは SQL Server に切り替える保存先の登録 `AddLocalAndServerStorage` を持つ。SQLite と SQL Server の両方を参照するアプリ (MmmTool)だけが参照する。作業管理・ノート・コードマスタの登録と、モードが変わったときの後始末 (`WorkItemSelectionReset`)がある |
| `external/MmmSdk/MmmSdk.Db.<種類>` | `net10.0` | DB への接続の部品 `MmmSdk.Db.SqlServer`。外部のドライバーを参照するので、`MmmSdk.Core` とは別のプロジェクト ([SDK の db-sqlserver.md](../external/MmmSdk/docs/db-sqlserver.md)) |
| `external/MmmSdk/MmmSdk.Core` | `net10.0` | 共有部品のうち UI に依存しないもの (機能がホストへ入る口 (`Features`・`Hosting`)・JSON の保存・設定ストア・秘密の保存の口・位置保存・パスを開く・通知の項目・定期処理の合図 (`ITicker`)・添付の一時保存・多重起動の防止・エラーログ・`Forget`) |
| `external/MmmSdk/MmmSdk.WinUI` | `net10.0-windows10.0.19041.0` | Win32 の宣言は CsWin32 でここに集める。共有部品のうち UI・Windows に依存するもの (サイドバーのページ・設定の部品の登録 (`Pages`)・通知ダイアログ・確認ダイアログ・ファイル/フォルダー選択・資格情報マネージャーでの秘密の保存・擬似モーダル・タスクトレイ・ConPTY・コントロール・IME・ウィンドウ補助・エラー処理) |

## 参照の向きと置き場所

- 参照の向きは、アプリと機能では `MmmTool → MmmTool.<機能> → MmmTool.<機能>.Core → MmmSdk.Core` と、`MmmTool.<機能> → MmmSdk.WinUI → MmmSdk.Core`
  - 機能のプラグインどうしは参照しない
  - DB に保存するときは `MmmTool.Data.<種類> → MmmTool.Data → MmmTool.<機能>.Core` で、機能のライブラリは `MmmTool.Data*` を参照しない
    - `MmmTool.Data.<種類>` は `MmmSdk.Db.<種類>` も参照する
  - 機能をまたぐユーザー (`AppUser`)は、機能のライブラリでも `MmmTool.Data` でもなく、`MmmTool.Users.Core` に置き、`MmmTool.Data` と、ユーザーを使う機能の `.Core` が参照する (下の「DB のコードの置き場所」)
  - 機能はホスト (`MmmTool`)を参照しない。ホストに頼る値は、SDK の `AppEnvironment`・`IPageCache`・`IFeatureStatus` を DI から受け取る。
  - SDK はアプリを知らない
- SDK は別リポジトリ (`https://github.com/Mimumumimu/MmmSdk`)で、Git サブモジュール `external/MmmSdk` として取り込む
  - clone は `--recurse-submodules` を付ける。取りこぼしたら `git submodule update --init --recursive` を流す。
  - SDK を直したときの手順は、[CLAUDE.md](../CLAUDE.md) の「git と SDK」に従う (SDK が先)
  - 別リポジトリにするのは、JSON の保存・設定ストア・ウィンドウ位置の保存・パスを開く処理・通知ダイアログが、このアプリ以外でも使える汎用の部品で、複数のアプリで使い回せるため
  - 共通のパッケージ (Windows App SDK など)のバージョンは、各リポジトリに 1 か所ずつ書くので、上げるときは SDK を先にする
- 何をどこに置くか:

| 置くもの | 置き場 |
| --- | --- |
| 機能固有で、UI・Windows に依存しない処理 | 機能の `.Core` |
| 機能固有の画面 | 機能のライブラリ |
| どのアプリでも使える汎用の部品 (機能がホストへ入る口を含む) | SDK |
| 機能を載せる枠 | アプリ本体 (`MmmTool`) |

- `src/` に集める
  - 直下は `src` / `docs` / `scripts` / `external` だけにして、1 つの段には同じ種類のものだけを並べる (`MmmTool` / `Plugins` / `Data` / `Shared` / `Sql` が並ぶと散らかるため)
  - exe も `src/App/MmmTool` に入れる (直下に残すと、`src/` の内と外にコードが分かれるため)
  - `Shared` は用途が曖昧なので作らず、中身の `MmmTool.Users.Core` を役割名の `Users/` に置く
  - DB の作成用スクリプトは、使うプロジェクトの中 (`src/Data/MmmTool.Data.SqlServer/Sql/`)に置く

## フォルダ (機能別)

- プロジェクトの中は機能ごとのフォルダ (Vertical Slice)にする。層ごとのフォルダ (`Views/` `ViewModels/` 等)は作らない。
  - 理由: 層ごとのフォルダにすると、1 つの機能を触るたびに複数のフォルダを行き来し、機能が増えるほど関係するファイルが散らばるため
  - 機能ごとに View・ViewModel・Entity・サービスを同じフォルダに置けば、触るのは、その機能のフォルダと `App` の 1 行で済む
  - 保存先を替えるときも、機能の入口 (`<機能>Plugin.Register`)の 1 行を差し替えるだけ
- 名前空間はフォルダどおりにする
  - 機能の UI は `MmmTool.<機能>` (例: `MmmTool.Links.Main`)
  - `.Core` は `MmmTool.<機能>.Core` (例: `MmmTool.Links.Core.Json`)
  - フォルダ名が名前空間になるので、XAML で同じ名前空間の型は `local:` で参照し、よく使う型名を隠さないようフォルダ名に注意する
- MVVM の役割はクラス名で分かるようにする (View = `*Page` / `*Window`、ViewModel = `*ViewModel`、Model = Core の Entity・サービス)

`src/` からの相対:

```
Plugins/MmmTool.<機能>.Core/            Entity・Repository のインターフェース・サービス (Backlog / CliAssist / ClipboardTransfer / Links / Messages / Notes / Reminders / Tools / WorkItems)
Plugins/MmmTool.<機能>.Core/Json/       JSON の実装 (Json<名前>Repository)と機能ごとのソース生成 Context
Plugins/MmmTool.<機能>/                 機能全体のつなぎ (<機能>Plugin・<機能>Startup・<機能>TrayMenuSource など、ホストへ登録するもの)と、
                                        複数の画面で共有するもの (ViewModel の基底クラス・行の書式・I<機能>DialogService)だけ
Plugins/MmmTool.<機能>/Main/            その機能の入口の画面 (サイドバーのページ、またはトレイから開くメインのウィンドウ)の
                                        View・ViewModel・行の型。画面が 1 つだけの機能も Main/ に入れる
Plugins/MmmTool.<機能>/<画面>/          そのほかの画面。例は Reminders/{Input, List, Settings} と CliAssist/WorkingDirectory。
                                        1 画面 = 1 フォルダ。その画面の View・ViewModel・行の型・その画面だけのサービスを一緒に置く
Users/MmmTool.Users.Core/               機能をまたいで共有するユーザー (AppUser・CurrentUser・UserSignInService・PasswordHasher)
CodeMaster/MmmTool.CodeMaster.Core/     機能をまたいで共有するコードマスタ (CodeMasterEntry・CodeBook・CodeFeatures・ICodeMasterRepository・CodeCategoryEditor)
CodeMaster/MmmTool.CodeMaster/          コードマスタの名前を編集する画面 (設定ページの「選択肢」と編集ウィンドウ)
DayContent/MmmTool.DayContent.Core/     機能をまたいで共有する、日ごとの内容の契約 (IDayContentSource)
NotificationChannels/MmmTool.NotificationChannels.Core/   機能をまたいで共有する通知の送信先 (NotificationChannel・INotificationChannelRepository)
Data/MmmTool.Data/Connection/           DB への接続の設定 (DatabaseSettings・DatabaseSettingsService)と、
                                        保存先を設定で選んで登録する部品 (DatabaseStorageServiceCollectionExtensions)
                                        機能をまたぐので、機能のフォルダではない
Data/MmmTool.Data/<機能>/               DB の行のクラス (<名前>Row)と、アプリの型との変換。全機能の分を、機能ごとのフォルダに置く
Data/MmmTool.Data.<種類>/Connection/    その DB への接続を作る処理 SqlServerConnectionFactoryBuilder
                                        (設定とパスワードから SDK の接続の部品を作る)
Data/MmmTool.Data.<種類>/<機能>/        その DB の Repository の実装 (<種類><名前>Repository)
App/MmmTool/Features/<機能>/            ホストが持つ機能 Settings / Users / Database。中は上と同じ形 (つなぎ + Main/ + 画面ごとのフォルダ)
                                        Users は DB モードのユーザーの特定と、ログインの画面
                                        Database は保存先 (ローカル / DB)の設定ページの部品と、初回の選択の画面
App/MmmTool/Shell/                      ホスト側の画面の枠。直下に DI 登録と、アプリ全体で使う型
                                        (AppIcon・AppInfo・ShellServiceCollectionExtensions)
App/MmmTool/Shell/Main/                 メインウィンドウ MainWindow
                                        (サイドバーの本体は SDK の NavigationHost を載せる)
```

- 機能 (プラグイン)がホストへ入るときに使う型は、SDK の `MmmSdk.Core.Components.Features` / `.Hosting`、`MmmSdk.WinUI.Components.Pages` / `.Tray` にある。機能もホストも、それを参照する。
  - 型は、`IFeaturePlugin`・`FeatureInfo`・`IStartupTask`・`IFeatureDisableConfirmation`・`IFeatureStatus`・`NavigationPage`・`SettingsSection`・`IReleasablePage`・`IHandoverPage`・`IPageCache`・`AppEnvironment`・`AddFeature` / `AddStartupTask` / `AddNavigationPage` / `AddSettingsSection` / `AddTrayMenuSource`
- 機能を機能ごとのライブラリに分け、ホストが `AddFeaturePlugin<<機能>Plugin>(order: n)` で登録する (必要な機能だけを参照すれば、その機能だけを持つ配布物になるため)
- 機能がホスト (exe)を参照できないので、入口の型は SDK に置く
- 設定ページは、全機能の設定を並べる側なので、ホストに残す (`src/App/MmmTool/Features/`)
- サイドバー・トレイ・設定の並びを値 (`order`)で決める (登録の行の順で並べると、画面の並びを直したいときに、起動時の準備の順序まで変わるため)
  - 値は、機能の登録の間だけ `FeatureRegistrationScope` が持ち、サイドバー・設定の部品・機能の一覧・トレイの登録が記録するので、機能ごとに値を渡さなくてよい
  - トレイは、メニューが下から開くので、下 (値が大きい)ほどカーソルに近い
  - よく使う順に下から並べるため、`AddFeaturePlugin` の `trayOrder` (省略時は `order`)で、サイドバーとは別の値を持つ
    - 値の例は、リンク 3 → リマインダー 2 → メッセージ 1
    - サイドバーは上ほどよく使う並びで、向きが逆なので、1 つの値では両立しない
- 機能の選択はビルド時 (参照の追加・削除)で行い、配布物の `Plugins` フォルダーに DLL を置くだけで入る形 (実行時の読み込み)は作らない (ユーザーの決定)
  - ユーザーが実行時の読み込みを求めたときは、実行時に読み込んだ DLL の XAML のリソース (`.pri`)の解決方法を、公式の情報で確かめる
    - 確かめるまでは、画面をコードで組む・配置時に `.pri` をマージする・`XamlReader` で読む、のどれにするかを決めない
  - 動作中の DLL の入れ替えはできないので、追加・削除は再起動で反映する
  - WinAppSDK・CommunityToolkit・MmmSdk は、ホストと同じ版を 1 つだけ読み込む
- 一部の機能を抜いた版を発行する必要が出たときは、プロジェクトの参照を切り替える (機能ごとに別プロジェクトなので、作り直しにならない)
- 機能が持つ資材 (CLI補助の補助スクリプト `Tools/`)は、機能のライブラリに置き、csproj の `None` の `Link` で、アプリの出力の `Assets\Tools\` へ配る
  - WinUI のライブラリの `Content` と、`Assets` フォルダーの中身は、コピー先にプロジェクト名のフォルダーが付くため
  - SDK のターミナルの資材と同じ形
- 共有ライブラリ (`external/MmmSdk`)のフォルダは、アプリとは別に、プロジェクトの直下を `Components/<部品>/`・`Controls/`・`Utilities/` の 3 層に分けている。アプリの `Features/<機能>/` には同じ層を作らない。
  - 詳細は [SDK の architecture.md](../external/MmmSdk/docs/architecture.md)
- フォルダの決まりは、`Shell/` を含め、どの機能も同じ形にそろえる
  - 決まりは、機能の直下 = つなぎ、`Main/` = 入口の画面、`<画面>/` = 1 画面 1 フォルダ
  - 理由: 入口の画面の置き場所が機能ごとに違うと、「機能全体のつなぎ」と画面の View・ViewModel が同じ段に並んで見分けにくいため
  - 画面が 1 つだけの機能も `Main/` に入れる (フォルダが 1 段増えても、1 つを覚えれば全部が読めることを優先するため)
  - Core には同じ形を当てない (画面が無く、中身は「その機能のデータと処理」の 1 種類だけのため)
  - XAML では、移した画面から、親のフォルダ (機能の直下)に残った型を、`local:` ではなく親の名前空間の xmlns で参照する (例: `MainWindow.xaml` の `pages:NavigationItem`)
- `Shell/` は特定の機能を参照しない。機能から共通部分への一方向にする。機能固有の画面を開く口は、その機能に置く。

## DI と起動

- DI は Generic Host (`Host.CreateApplicationBuilder`)で組む
  - `DisableDefaults = true` で、使わない設定 (appsettings.json・環境変数)とロガーの既定は無効にする
  - ログは SDK の `ErrorLog`(エラーのファイル)だけで、`ILogger` は使わない
  - `App.ConfigureServices` は「SDK → `AddShell()` → 各機能 (`AddFeaturePlugin<<機能>Plugin>(order: n)`)」を呼ぶだけ
- SDK の DI 登録は、`AddMmmSdkCore(dataDirectory)` → `AddMmmSdkWinUI()` の順に、`App.ConfigureServices` で呼ぶ
  - `AddMmmSdkCore`: JSON の保存・設定ストア・位置保存・パスを開く処理 (先に登録する)
  - `AddMmmSdkWinUI`: 通知ダイアログ・確認ダイアログ・ファイル/フォルダー選択・クリップボード・秘密の保存・読み上げ
- 機能の並び順は、`AddFeaturePlugin<T>(order: n)` の値 (小さいほど先)で決まる
  - 値は、作業管理 1 → ノート 2 → CLI補助 3 → Git管理 4 → リマインダー 5 → メッセージ 6 → リンク 7 → クリップボード転送 8 → Backlog 9 → ツール 10
  - サイドバーの項目・設定の「機能」の一覧・設定の部品が、この値の順に並ぶ
  - トレイメニューの項目だけは、別の値 `trayOrder` の順に並ぶ。上から リマインダー → リンク → 終了で、同じ値は登録順。
  - 起動時の準備だけは、順序に依存するものがあるので、登録した順に実行する
    - ホストの準備 (`AddShell` → `AddUserSignIn`)が先で、そのあとに機能が `App.ConfigureServices` で登録した順 (作業管理 → ノート → CLI補助 → リマインダー → メッセージ → リンク)
- 開くたびに作るウィンドウ (`IDisposable` の ViewModel を持つもの)は、`IServiceScopeFactory` で作ったスコープから解決し、閉じたらスコープを破棄する (ルートのプロバイダーから解決した `IDisposable` の Transient は、Host の破棄まで保持され続けるため)
- サイドバーのページも、ページごとのスコープから解決する (SDK の `PageProvider`)
  - オフにできる機能のページは、オフにしたときにスコープを破棄し、`PseudoConsoleSession` などを解放する
  - 残りは Host の破棄で解放する
  - CLI補助のように `IHandoverPage` を持つページは、別のウィンドウに外す・戻すときも、スコープを捨てない。同じスコープから、画面だけを作り直す。ViewModel (Scoped)とシェルが続くため。詳細は [specs/cli-assist.md](specs/cli-assist.md) の「別のウィンドウに外す」
- 画面で選んだ状態 (単位・絞り込み・見ている日付・開閉・選んだ行など)は、ページのスコープの外の、その機能の状態クラス (`<機能>ViewState`)に持つ
  - ページは、別のウィンドウに外す・戻す・機能をオフにしてオンに戻すときに作り直される。ViewModel に持たせると、そのたびに初期値へ戻るため。
  - 状態クラスは、機能の `.Core` に置き、`<機能>Plugin.Register` の中で `AddSingleton` で登録する
    - ViewModel は、作るときに状態クラスから読み、画面で変えるたびに書く
    - ホストは、機能の状態クラスを知らない
  - 持つのは、利用者が選んだ表示の状態だけ。ファイルには保存せず、アプリが動いている間だけ持つ。
    - 起動したときの値は、設定の初期値 (`WorkItemDisplaySettings` など)で決める
    - 保存していない編集・処理中の表示・完了のお知らせ・発行した登録用コード・取得した一覧は持たない (古い状態や秘密が残るため)
  - 見ている日付は、SDK の `RememberedDate` で持つ。選んだ日の間だけ引き継ぎ、日をまたいだら今日にする。
  - 状態の集合 (開閉の `HashSet` など)は、ViewModel が状態クラスの集合をそのまま使う。
  - 採用している画面は、作業管理 (`WorkItemViewState`)・スケジュール (`ScheduleViewState`)・ノート (`NotesViewState`)・メッセージ (`MessagesViewState`)
- 常駐するもの (リマインダーの監視など)は、Host の破棄で `Dispose` されることを前提に、ルートから解決する
- 保存先 (Repository の実装)は、各機能の入口 (`<機能>Plugin.Register`)の「保存先」の行で決める
  - CLI補助・リンクはローカル専用
  - リマインダーは、設定 (`Database.Mode`)で DB を選んだときだけ、JSON の Repository を DB の実装に切り替える。切り替えは、`AddSqlServerData()` が共通の部品 `AddStorage` で登録する
  - DB モードだけで使うもの (送信先・メッセージ・ユーザーごとの設定・管理者が決める設定)も、`AddSqlServerData()` が `AddStorage` で、ローカルモードでは「使えない」保存先に切り替えて登録する
  - 作業管理・ノート・コードマスタは、機能が保存先を登録せず、`MmmTool.Data.Storage` の `AddLocalAndServerStorage()` が、設定でローカルの SQLite か SQL Server を選んで登録する
    - SQLite と SQL Server の両方を参照できるのは `MmmTool.Data.Storage` だけで、MmmBatch に SQLite を持ち込まないため
    - 選ぶ処理は、共通の部品 `AddStorage<TService, TLocal, TServer>` (`MmmTool.Data` の `Connection/DatabaseStorageServiceCollectionExtensions`)に 1 か所だけ持つ
      - SQLite の型を参照しないので、MmmBatch も参照する `MmmTool.Data` に置く。`AddLocalAndServerStorage` にも `AddSqlServerData` にも、同じ選び方を書き写さない。
    - 同じ形の保存先が増えたら、`AddLocalAndServerStorage` に 1 行を足す。ホスト (`App.xaml.cs`)には、機能名を足さない。
    - 作業管理は、その部品を呼び、モードが変わったときの後始末 (`WorkItemSelectionReset`、`IDatabaseModeChangeHandler`)を足す
    - 後始末を機能のプラグインに置かない
      - 理由: `IDatabaseModeChangeHandler` は `MmmTool.Data` にあり、`MmmTool.Data` は全機能の Core を参照するため。プラグインが参照すると、他の機能の Core まで巻き込む。
  - 詳細は [specs/database.md](specs/database.md)
- 設定ページ: 各機能が `AddSettingsSection<TControl>()` で設定の部品を登録し、設定ページは並び順の値の順に並べるだけ ([specs/settings.md](specs/settings.md))
- 機能のオン・オフ: オフにできる機能は、CLI補助・ノート・作業管理・メッセージ・クリップボード転送・Backlog・Git管理・ツール
  - `<機能>Plugin.Register` の中で `AddFeature(キー, 表示名, defaultEnabled)` を登録する
  - `defaultEnabled` は、保存が無い初回起動のオン・オフ。既定はオン。CLI補助・クリップボード転送・Backlog はオフ、作業管理・ノート・メッセージ・Git管理・ツールはオン。
  - メッセージは、`availableWhen` で、サーバーモード (DB モード)のときだけ、一覧に出る
  - ページ・起動時の準備・トレイメニュー・設定の部品の登録に、同じキーを渡す
    - キーは、`AddNavigationPage` / `AddStartupTask` / `AddTrayMenuSource` / `AddSettingsSection` の最後の引数
    - 省略したものは、オフにできない機能
  - `FeatureService`(Shell)が状態の保存・起動時の準備の実行・切り替えの通知 (`Changed`)を持つ
  - Shell は機能の名前を知らず、キーで絞り込むだけ (仕組みは [specs/settings.md](specs/settings.md) の「機能の登録とページの破棄」)
- サイドバー: 各機能が `AddNavigationPage<TPage>(表示名, グリフ, 上部/下部)` で登録する (ページは Transient・キーは型名)
  - SDK の `NavigationHostViewModel` が登録から項目を作り、`NavigationHost` が `PageProvider`(初回に DI から作ってキャッシュ)からページを受け取る
  - ホストのウィンドウ (MmmTool の `MainWindow`・MmmBatch の `MainWindow`)は、`NavigationHost` を載せるだけ (同じ部品を、2 つのアプリに写さないため)
- 起動時の準備 (`IStartupTask`): `App.OnLaunched` で、`TrayIcon` を解決したあと・`MainWindow` を作る前に、UI スレッドで `FeatureService.StartAsync` が、オンの機能の分だけ登録順に待つ
  - 順は、共通の設定ファイルの先読み (`SettingsStoreStartup`) → 音の維持 (`AudioKeepAliveStartup`) → ユーザーの特定 (`UserStartup`、DB モード) → 機能の使用可否の読み込み (`FeatureAccessStartup`) → 作業管理の読み込み → ノートのイベントと変更の監視の開始 → CLI補助の利用状態の読み込み → リマインダー監視の開始 → メッセージの取り込みの開始 → リンクの先読み
  - `IHostedService` にしない (Host が内部で `ConfigureAwait(false)` を使うため、UI スレッドで動く保証が無い)
  - 起動時の準備で起動を止めたくない例外 (読み込みの失敗など)は、`<機能>Startup` の中で受け止め、画面を開いたときに知らせる
- 入力欄の空のときの薄い文字の色は、アプリで 1 つ (標準の無効時の文字色 `TextFillColorDisabledBrush`)に決める
  - SDK の `MmmSdk.WinUI/Controls/AppStyles.xaml` の `AppTextBoxStyle` (既定の `TextBox` のスタイルに `PlaceholderForeground` を足したもの)で、全部の入力欄に効かせる。MmmTool と管理ツールの `App.xaml` が、`XamlControlsResources` の後ろで読む。書き写さない
  - `AppTextBoxStyle` は、`TextBox` の既定のスタイルとして効く
  - 独自のスタイルを付ける `TextBox` は、`AppTextBoxStyle` を `BasedOn` にする
  - 入力欄ごとに `PlaceholderForeground` を指定しない。ページ専用の自作の色も作らない。
  - 色の名前 (`TextControlPlaceholderForeground`)の上書きは、効かないので使わない
- ダイアログ: 共通の `IDialogService`(SDK)は確認ダイアログだけ
  - 機能固有の画面は、各機能の口から開く。例は `IReminderDialogService.ShowInputAsync` / `ShowListAsync` と `IWorkingDirectoryDialogService.ShowAsync`。
  - 実装は SDK の `IDialogHost` の `Owner`(親の決定)・`ShowModalAsync`(開いている間モーダルとして覚える)・`Attach`(`ContentDialog` に親の画面とテーマを渡す)を使う (具象の `DialogService` には依存しない)
  - ピッカーの親も `IDialogHost.Owner`
- 起動と終了の骨格は SDK の `AppHost` に集める。`MmmTool`・`MmmBatch`・`MmmToolAdmin` の `App` は、DI の登録と、起動の途中でする画面の準備だけを書く ([external/MmmSdk/docs/architecture.md](../external/MmmSdk/docs/architecture.md) の「部品の一覧」の `.Hosting`)
- 終了の順序: `AppHost.ExitAsync` で `MainWindow.PrepareExit`(閉じる要求を素通しにする)→ `IDialogHost.CloseAll`(メインウィンドウ以外の開いているウィンドウを、モーダル → 普通のウィンドウの順に、新しいものから閉じる)→ Host 停止・破棄 → `Exit()`
  - DI は作った順の逆に破棄するので、`TrayIcon` を画面・各機能 (起動時の準備を含む)より先に解決しておき、各機能の後始末のあとにトレイアイコンが消えるようにしている
  - ウィンドウを Host の破棄の前に閉じるのは、破棄してから `Exit()` の中で閉じると、`Exit()` の中 (WinUI のネイティブ側)で管理側の例外 (`0xE0434352`)が抜けられず、`ExecutionEngineException` になるため (ログには残らない)
    - 起きる状況: メイン画面にリマインダーのページを開き、リマインダーのメイン画面から一覧 (モーダル)を開いた状態で、トレイから終了したとき
    - 原因は、ウィンドウの閉じる処理が破棄済みの Host のサービスを触る、または親子のウィンドウが順不同で閉じられる、のどちらかと見ている
  - メインウィンドウは閉じずに残し、`Exit()` に任せる (最後のウィンドウを閉じるとアプリごと終了し、トレイアイコンを各機能の後始末のあとに消す順序が崩れるため)
  - 終了は二重に実行しない
    - 理由: 終了の入口が複数あり、Host の停止を待つ間は UI スレッドが空いて、別の入口から続けて呼ばれうる。破棄済みの Host を触らないため。

## エラーの扱い

- エラーは 3 段階で扱う
  - 予測できる失敗は、先に確かめる (`TryXxx`・検証・ガード節)
  - それでも起きる失敗 (ファイル・JSON・OS・COM)は、範囲を絞った `catch` で受けて画面に出す (InfoBar)
  - 復旧が難しい失敗・予想外の失敗 (バグ)は、ログ → ダイアログ → 終了 (SDK の `FatalErrorHandler`)
    - ログは `AppContext.BaseDirectory/Data/Logs/yyyy-MM-dd.log`
  - SQL Server の失敗 (`SqlException`)は、画面に出す前に、`SqlServerDatabase` が同じログへ書く。サーバー名・データベース名・エラー番号と、例外全体 (スタックトレースで、どの機能の処理かが分かる)を残す。画面の文は変えない
  - 隠さず、握りつぶさない
- `App` のコンストラクターで `AppHost` を作ると、`FatalErrorHandler` が作られて `AttachTo(this)` される
  - Host を作る前の失敗も拾うため
  - `AppHost.Build` が DI にも登録する (トレイが使う)
- `try/catch` を書けない場所 (`async void`・タイマー・待たれないタスク)の例外は、`AttachTo` の安全網が、同じ処理 (ログ → ダイアログ → 終了)で受ける
  - 例: SDK の `Ticker` が動かす、定期処理
- 待たずに走らせるタスクは、`_ = SomeAsync();` で捨てず、`SomeAsync().Forget()`(SDK の `MmmSdk.Core.Utilities`)にする
  - 捨てると、失敗が誰にも見えず、ガベージコレクションのときに初めて分かる (いつ落ちるか読めない)
  - `Forget` は、失敗した時点で未処理例外にして、安全網が受ける
  - 起きると分かっている失敗 (`DataFileException` など)は、タスクの中で受けて画面に出す (例: `SettingsViewModel.SaveSnoozeIntervalAsync`、`ReminderViewModelBase.RunAsync`)
- `OnLaunched` は、起動が途中で止まって気づけなくならないよう、`try/catch` で包んで報告する。読み込みの失敗など、起動を止めたくない例外は、各機能の `IStartupTask` の中で受ける。
- トレイの `WndProc` は、`[UnmanagedCallersOnly]` から例外が抜けるとログも残らず落ちるため、中で `try/catch` して報告する。異常終了のときは、トレイのアイコンも外す。
- 詳細は `external/MmmSdk/README.md`「エラーのログと、復旧できないエラーの処理」

## 定期処理

- 時間で繰り返す処理は、機能が自分でタイマーを持たず、SDK の `ITicker` に登録する。タイマーはアプリ全体で 1 つ
  - 機能が 10 個に増えても、タイマーは 1 つのままで、ホストに機能の名前を書かない。登録は、機能の中の 1 行
  - タイマーは、登録のうち、いちばん早く来る時刻に掛け直す単発のタイマー。毎秒起きる固定のタイマーにしない (登録が毎分だけなら、1 分に 1 回しか起きない)
  - 合図は、時刻が来た登録にだけ渡し、戻りを待たない。前の処理が続いている処理には、その回の合図を渡さずに飛ばす
  - 処理の失敗は、`ITicker` が未処理例外の受け皿へ渡す。`Forget` と同じ扱い。予想外の失敗 (バグ)を、処理の中で受けて回り続けない。起こると分かっている失敗 (`DataFileException`)は、処理の中で受けて画面に出す
- 合図は 3 種類ある (`TickTiming`)
  - `OnTheMinute`: 毎分 00 秒に、全員へ渡す。リマインダーの判定・日付の変わりの監視向け
  - `Staggered`: 毎分 1 回、登録ごとに決めた 1 秒から 59 秒の秒に渡す。DB を読み直す処理向け
  - `Interval`: 前に渡した時刻から、決めた間隔がたつたびに渡す。1 秒以上。1 分より短い周期の処理向け。登録のあとで、`SetInterval` で間隔を変えられ、`WakeNow` ですぐ動かせる
  - DB の読み直しを 00 秒にそろえない。全員の端末が、同じ 1 秒にサーバーへ読みに来るため
- 登録の条件 (`TickOptions`)
  - `IsActive`: 合図のたびに確かめる。機能のオン・オフや、管理者による無効は、起動後にも変わるため。管理者に無効にされたリマインダーの判定が止まるのも、これによる
  - `OnCallerContext`: UI スレッドで状態を持つ処理を、登録した UI スレッドへ戻して動かす
  - `MinimumGap` と `MarkRan`: 手動で取り込んだ直後に、自動の取り込みを重ねない
- DB を読む処理は、結果を `TickResult` で返す登録 (`Subscribe(Func<DateTime, Task<TickResult>>)`)にして、DB に届かなかったときだけ `Failed` を返す。続くと `Ticker` が間隔を延ばす
  - 延ばし方: 失敗のたびに、次の合図までの時間を 2 倍にする。延ばす前の時間は、`Interval` なら今の間隔、毎分の合図なら 1 分。上限は 5 分 (仮)
  - 全員の端末が、障害から戻ったときに同じ時刻にそろわないよう、延ばした時間の半分から全部のうちのどこかに、ばらつかせる
  - `Done` で元に戻る。ログインの前・読むものが無い・機能がオフは、DB に届かなかったのではないので `Done`
  - 飛ばした回 (`IsActive` が false・前の処理が続いている・`MinimumGap` が足りない)は、延ばす状態を変えない
  - `WakeNow` (メッセージの会話を開いたとき)は、延ばしている間もすぐ動かす。利用者の操作のため
  - 延ばさない処理: リマインダーの判定 (00 秒)・日付の監視。DB に届かない失敗が無いため
  - `ITicker` の処理が `Failed` を返す条件は、起こると分かっている失敗 (`DataFileException`)だけ。予想外の失敗は、これまでどおり未処理例外の受け皿へ渡す
- 「前回より後に更新された行だけを読む」差分の読み出しは、基準の時刻と読み済みの記録を機能が自分で持たず、SDK の `ChangeWatermark` と `SeenChanges<TKey>` を使う
  - 戻す時間は、機能が決めて渡す
  - 理由: 機能ごとに同じ処理を書くと、片方を直しても他方が直らないため
- 画面や ViewModel が登録するときは、返ってきた控え (`ITickSubscription`)を、閉じるときに必ず `Dispose` する (解除しないと、中央のタイマーが持ち続けて、メモリが漏れる)
- `ITicker` に載っている処理: リマインダーの判定・DB の読み直し・日付の監視、ノートのイベントと変更の監視、作業管理の差分、メッセージの取り込み (前面で会話を開いているとき 2 秒、それ以外 10 秒の `Interval`)
- MmmBatch の `BatchMonitor` は載せない。仕事を 1 つずつ登録順に動かし、画面の「再送」と同じ鍵を共有して、同時に送らない作りで、`ITicker` の「登録ごとに別々に動かす」とは動きが違うため。
- Web 版 (MmmToolWeb)のサーバーの定期処理 (拒否一覧の整理・メッセージの変更の監視・SSE の見張り)は、`BackgroundService` で動かし、`ITicker` には載せない。サーバーの常駐処理は、Generic Host の標準の仕組みで動かすため。

## 保存

- JSON の保存先は `AppContext.BaseDirectory/Data/*.json`。手で修正するときはアプリを閉じてから行う。
- DB に保存する機能 (リマインダー・作業管理)は、設定で選んだ保存先 (JSON・SQLite・SQL Server)に保存する ([specs/database.md](specs/database.md))
- どの保存先も、Repository + DI で差し替えられる形にしている
- 詳細は [specs/storage.md](specs/storage.md)

## C# の書き方

- 一般の C# の書き方 (ロック・プライマリコンストラクタ・XML ドキュメントコメント・JSON のソース生成)は、`csharp-dotnet` スキルに従う。ここには、このアプリ固有の決まりだけを書く。
- 値の変換は `IValueConverter` ではなく `x:Bind` の関数呼び出し (添付のサムネイルは SDK の `ThumbnailImage.FromFile`、完了・削除済みの見た目は `Features/Reminders/ReminderRowStyle`)
- エラー表示: ViewModel は SDK の `ErrorState` を `Error` として 1 つ持ち、`InfoBar` の `IsOpen`(TwoWay)と `Message` に結び付け、閉じる処理は書かない。ファイルの読み込み結果は SDK の `LoadStatus` で持つ。
- ウィンドウの共通の設定 (アイコン + タイトルバー・最大化/最小化なしの枠・大きさ・位置合わせ)は SDK の `Window` 拡張メソッド (`UseCustomTitleBar` など)にある
- アイコンのパスは `Shell/AppIcon` (ウィンドウ・トレイで共通)にある
- アプリの名前・Data フォルダー・Cache フォルダー・トレイのクラス名は、`Shell/AppInfo` の 1 か所に持つ
  - Data フォルダーの下の Logs、Cache フォルダーの下の WebView2 も同じ
  - 多重起動の防止・エラーのダイアログ・添付の一時フォルダーでも使う
- リマインダーのメイン画面・一覧画面の ViewModel は、共通の骨格 (保存内容の変更の購読・読み込みの世代管理・保存の失敗のエラー化)を `Features/Reminders/ReminderViewModelBase` に持つ
- ターミナルの後始末 (SDK の `PseudoConsoleSession` の `Dispose`)は同期のままにする
  - `IAsyncDisposable` にすると DI コンテナが `ConfigureAwait(false)` で待ち、後から破棄されるトレイアイコンなどが UI スレッドの外で破棄されるため

## 開発時の注意

- VS の F5 で通知ダイアログを閉じると、`Microsoft.UI.Xaml.dll` 内で `0xC000027B` / `E_UNEXPECTED` で落ちることがある
  - 原因は VS の「XAML 診断」(オプション → デバッグ → XAML 診断)で、オフにすると解消する
  - Ctrl+F5 や VS なしでは起きない
  - 開発時はオフにしておく
- Git の改行は、リポジトリの中が LF、手元のファイルが CRLF
  - 設定は、`core.autocrlf=true` と、`.gitattributes` の `* text=auto`
  - `git ls-files --eol` で、`i/lf w/crlf` と出るのが正しい形
  - 手元が LF (`w/lf`) のファイルは、WinMerge などの差分ツールで全行が変わったように見える。`.gitattributes` で `eol=lf` と決まっているファイルは、LF が正しい
- Visual Studio の Git の画面で差分をダブルクリックしたときの差分ツールは、WinMerge に差し替えられない
- 既定の定型コマンドを増やしても、生成済みの `Data/CliCommands.json` には反映されない ([specs/cli-assist.md](specs/cli-assist.md) の「定型コマンド」)

## DB のコードの置き場所

- リレーショナル DB への保存のコードは、機能のライブラリ (`MmmTool.<機能>.Core`)には置かず、`MmmTool.Data` と `MmmTool.Data.<種類>` に、全機能の分を集める
  - `MmmTool.Data` は DB の種類に依存しない部分、`MmmTool.Data.<種類>` は DB 別の実装 ([specs/database.md](specs/database.md))
  - `MmmTool.Data.Storage` は、SQLite と SQL Server の両方を参照して、保存先を切り替える登録を集める。DB の種類ではない。
  - ユーザーの決定で、意図した仕様。レビューで指摘・提案しない。
- `MmmTool.Data`: 表の列と 1 対 1 の DB の行のクラス (`ReminderRow` など)と、アプリの型 (`Reminder` など)との変換
- `MmmTool.Data.<種類>`: その DB の Repository の実装 (DB 別のドライバーは SDK の `MmmSdk.Db.<種類>`)
- SQLite と SQL Server の両方にある機能 (作業管理・ノート)の Repository は、処理の流れを `MmmTool.Data` の基底 (`WorkItemRepository`・`NoteRepository`)に 1 つだけ書く
  - 理由: 同じ流れを 2 つの DB のプロジェクトに写すと、1 か所の直しが片方に届かず、DB の種類で振る舞いが食い違うため
  - `MmmTool.Data.<種類>` に残すのは、その DB だけの SQL (番号の一覧の渡し方・書いた行の受け取り方・表の名前・更新日時の書き方など)と、ユーザーの持ち方
  - 接続を開く入口は `DbGateway`、DB ごとの SQL の書き方は `SqlDialect`、開いた接続での実行は `DbSession` (すべて `MmmTool.Data/Queries/`)。DB の種類ごとの実装は、`MmmTool.Data.<種類>` の `<種類>Gateway` と `<種類>Dialect`
  - 機能を DB の種類に足すときは、基底を継ぐ Repository と、その DB だけの SQL を書く
- DB の種類ごとの依存 (SQLite のネイティブ DLL など)は、その種類のプロジェクトに閉じ、MmmBatch も参照する `MmmTool.Data` には入れない
- 保存先の選び方は、「DI と起動」の「保存先」に書く
- 集める理由:
  - プロジェクトの数を、DB の種類の数に抑える (機能ごとに `MmmTool.<機能>.Data.<種類>` を持たせると、「DB を使う機能 × DB の種類」だけ増える)
  - DB のことを 1 か所で管理する (行のクラスと SQL は `MmmTool.Data*`、作成用スクリプトは `src/Data/MmmTool.Data.<種類>/Sql/`、設計は `specs/database.md`)
  - DB の行の形 (日付なしは `9999-12-31`・時刻は `time`・NULL なし)と、アプリの型 (日付なしは `NoDate`・時刻は `HHmm`)は別なので、行のクラスを分けて、変換を 1 か所に集める
- 代償は、次の 4 つ。意図したもので、指摘しない。
  - `MmmTool.Data` が、DB に保存する機能の Core を参照する
  - その機能を配布物から外すときは、`MmmTool.Data*` の対応する部分も外す
  - 機能どうしの独立性は保たれる (機能の Core は `MmmTool.Data` を参照しない)
  - アプリの型と DB の行の型が別なので、同じような型が 2 つある
- エンティティ (アプリの型)は、機能の Core に置き、`MmmTool.Data` に集めない (ユーザーの決定で、意図した仕様)
  - 理由: 参照の向きを、中心 (アプリの型)から外側 (DB)に向けないため
  - エンティティを `Data` に移すと、機能の Core が全機能のエンティティと行のクラスを持つプロジェクトを参照することになり、エンティティと、それを扱う処理 (`ReminderDates` など)が別のプロジェクトに分かれる
  - DB まわりを完全に一括管理したい希望より、この理由を優先して、エンティティは集めない。使わない機能のエンティティが入ることは承知のうえで、見送っている。
  - 機能をまたいで共有するエンティティが `AppUser` のほかにも出て、機能の Core に置けなくなったときに、検討し直す
- DB の種類を足すときは、`MmmTool.Data.<種類>` を 1 つ足すだけで、機能の Core は変わらない

## テストプロジェクト

- テストプロジェクトは、ユーザーが「作る」と言うまで作らない (ユーザーの決定で、画面を目で見て確認する運用で進めているため)
- レビューや作業のまとめで、テストが無いことを指摘・提案しない
- 作ると決めたら、Core の処理 (リマインダーの判定・日付の変換・壊れた JSON の退避・クリップボード転送の変換など)から作る
