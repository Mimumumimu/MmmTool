using System.Globalization;
using System.Text;
using MmmTool.CodeMaster.Core;

namespace MmmTool.WorkItems.Core;

/// <summary>作業報告を組み立てる</summary>
/// <remarks>
/// UI と保存先に依存しない整形。
/// 形と規則は docs/specs/work-report.md。
/// 実績は期間 (実績の開始日から報告日の前日まで)に工数が記入された作業か、完了にした作業で、実績に含めない印が無い作業。
/// 予定は状態が作業予定・作業中で、予定に含めない印が無い作業。
/// 保留は状態が保留で、予定に含めない印が無い作業で、1 件も無いか、切り替え (<c>showOnHold</c>)がオフなら区画を出さない。
/// 並びは画面に表示している順で、案件は案件の並び順、グループと作業は同じ親の下の並び順。
/// 画面の表示の設定には従わない。
/// </remarks>
public static class WorkReportBuilder
{
    /// <summary>1 段の字下げ</summary>
    private const string Indent = "　";

    /// <summary>作業の行の頭に付ける印</summary>
    /// <remarks>
    /// 1 件の始まりを見分けるため
    /// 全角 1 文字
    /// </remarks>
    private const string Bullet = "・";

    /// <summary>行の区切り</summary>
    private const string NewLine = "\r\n";

    /// <summary>実績・予定が 1 件も無いときの文</summary>
    public const string EmptyText = "なし";

    /// <summary>作業報告のテキストを組み立てる</summary>
    /// <param name="data">読んだ内容</param>
    /// <param name="from">実績の開始日 (実績を拾い始める日)</param>
    /// <param name="reportDate">
    /// 報告日で、予定の日。
    /// 実績はこの日より前だけ。
    /// </param>
    /// <param name="showHours">実績の各作業に、期間内の工数の合計を添えるか。</param>
    /// <param name="showProgress">実績と予定の各作業に、進捗度を添えるか。</param>
    /// <param name="showOnHold">
    /// 保留の区画 (■保留)を出すか。
    /// オフなら、保留の作業があっても区画ごと出さない。
    /// </param>
    /// <param name="projectOrder">
    /// 案件の並び順で、画面に表示している順と同じにする。
    /// null なら番号の順。
    /// </param>
    /// <returns>
    /// テキストで、行の区切りは CRLF。
    /// 末尾に改行は付けない。
    /// </returns>
    /// <remarks>
    /// 日報メモ (<see cref="WorkDayNote"/>)は報告日の分だけをいちばん最後の「■日報メモ」に、全角スペース 1 つの字下げをつけて出す。
    /// 実績・予定・保留の中には出さない。
    /// 空 (空白だけも含む)のメモは無いものとして扱う。
    /// </remarks>
    public static string Build(WorkReportData data, DateOnly from, DateOnly reportDate, bool showHours, bool showProgress, bool showOnHold, WorkProjectOrder? projectOrder = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        var order = projectOrder ?? WorkProjectOrder.Default;
        var codes = new CodeBook(data.Content.Codes);
        var projects = data.Content.Projects.Where(p => !p.IsDeleted).ToDictionary(p => p.Id);
        var groups = ValidGroups(data.Content.Groups, projects);
        var items = data.Content.Items
            .Where(i => !i.IsDeleted && projects.ContainsKey(i.ProjectId) && (i.GroupId == 0 || groups.ContainsKey(i.GroupId)))
            .ToDictionary(i => i.Id);

        var records = data.Records
            .Where(r => !r.IsDeleted && items.ContainsKey(r.WorkItemId))
            .GroupBy(r => r.WorkItemId)
            .ToDictionary(g => g.Key, g => g.OrderBy(r => r.Date).ThenBy(r => r.Id).ToList());

        // 実績: 期間内に、工数が 0 より大きい記録があるか、完了にした作業。備考は、共通の備考 → 期間内の備考 (日)の順。実績に含めない印のある作業は除く
        var done = new List<ReportEntry>();
        foreach (var item in items.Values.Where(i => i.ReportExclusion != WorkReportExclusion.PlanAndActual))
        {
            var inRange = records.TryGetValue(item.Id, out var itemRecords)
                ? itemRecords.Where(r => r.Date >= from && r.Date < reportDate).ToList()
                : [];
            var closedInRange = item.IsFinished && item.CompletedDate is { } completed && completed >= from && completed < reportDate;
            if (!closedInRange && !inRange.Any(r => r.Hours > 0))
            {
                continue;
            }
            var hours = WorkActualTotal.Calculate(inRange.Select(r => r.Hours));
            done.Add(new ReportEntry(item, Distinct([.. Lines(item.Note), .. inRange.SelectMany(r => Lines(r.Note))]), showHours ? hours : null));
        }

        // 予定: 状態が作業予定・作業中で、予定に含めない印が無い作業。共通の備考は、実績に出した作業でも、予定に出す
        var planned = new List<ReportEntry>();
        // 保留: 状態が保留で、予定に含めない印が無い作業。待ちの相手などを書いた備考を、予定と同じ形で出す。1 件も無ければ、区画ごと出さない
        var onHold = new List<ReportEntry>();
        foreach (var item in items.Values.Where(i => i.ReportExclusion == WorkReportExclusion.None && (i.Status.IsReportPlanned() || i.Status.IsReportOnHold())))
        {
            IEnumerable<string> todayNotes = records.TryGetValue(item.Id, out var itemRecords)
                ? itemRecords.Where(r => r.Date == reportDate).SelectMany(r => Lines(r.Note))
                : [];
            (item.Status.IsReportOnHold() ? onHold : planned).Add(new ReportEntry(item, Distinct([.. Lines(item.Note), .. todayNotes]), null));
        }

        // 日報メモ: 報告日の分だけ、いちばん最後の独立した区画に出す (実績の期間内のメモは読まない)
        var dayNoteLines = data.DayNotes.Where(n => n.HasText && n.Date == reportDate).SelectMany(n => ManualLines(n.Note)).ToList();

        var builder = new StringBuilder();
        builder.Append("■実績").Append(NewLine);
        AppendSection(builder, done, projects, groups, codes, showProgress, order);
        builder.Append(NewLine).Append("■予定").Append(NewLine);
        AppendSection(builder, planned, projects, groups, codes, showProgress, order);
        if (showOnHold && onHold.Count > 0)
        {
            builder.Append(NewLine).Append("■保留").Append(NewLine);
            AppendSection(builder, onHold, projects, groups, codes, showProgress, order);
        }
        if (dayNoteLines.Count > 0)
        {
            builder.Append(NewLine).Append("■日報メモ").Append(NewLine);
            foreach (var line in dayNoteLines)
            {
                // 作業の行と同じく、見出しより 1 段 (全角スペース 1 つ)字下げする。空の行は、そのまま
                builder.Append(line.Length == 0 ? line : Indent + line).Append(NewLine);
            }
        }
        return builder.ToString().TrimEnd('\r', '\n');
    }

    /// <summary>案件・親のグループをたどれるグループだけを返す</summary>
    /// <param name="source">読んだグループ</param>
    /// <param name="projects">削除されていない案件</param>
    /// <returns>グループの番号をキーにした、残したグループ (論理削除済みは含まない)。</returns>
    /// <remarks>削除された案件・グループの中のグループを外す</remarks>
    private static Dictionary<int, WorkGroup> ValidGroups(IEnumerable<WorkGroup> source, Dictionary<int, WorkProject> projects)
    {
        var valid = source.Where(g => !g.IsDeleted).ToDictionary(g => g.Id);
        bool pruned;
        do
        {
            pruned = false;
            foreach (var group in valid.Values.Where(g => !projects.ContainsKey(g.ProjectId) || (g.ParentGroupId != 0 && !valid.ContainsKey(g.ParentGroupId))).ToList())
            {
                valid.Remove(group.Id);
                pruned = true;
            }
        }
        while (pruned);
        return valid;
    }

    /// <summary>備考を空でない行に分ける</summary>
    /// <param name="note">備考</param>
    /// <returns>
    /// 行で、行末の空白を除く。
    /// 行頭の空白は書いた人の字下げなので残す。
    /// 空白だけの行は含まない。
    /// </returns>
    /// <remarks>
    /// 改行は CRLF・CR・LF のどれでも区切る
    /// WinUI の複数行の入力欄は改行を CR 1 文字で持つことがある
    /// </remarks>
    private static IEnumerable<string> Lines(string note)
        => note.Split(["\r\n", "\r", "\n"], StringSplitOptions.None).Select(l => l.TrimEnd()).Where(l => l.Length > 0);

    /// <summary>同じ行を 1 つにする</summary>
    /// <param name="lines">行</param>
    /// <returns>重なりを除いた行</returns>
    /// <remarks>最初に出たものを残す</remarks>
    private static List<string> Distinct(IEnumerable<string> lines) => [.. lines.Distinct(StringComparer.Ordinal)];

    /// <summary>実績または予定の 1 区画を書き出す</summary>
    /// <param name="builder">書き出し先</param>
    /// <param name="entries">区画に出す作業</param>
    /// <param name="projects">案件</param>
    /// <param name="groups">グループ</param>
    /// <param name="codes">コードブック (状態・進捗度の名前を引く)</param>
    /// <param name="showProgress">各作業に、進捗度を添えるか。</param>
    /// <param name="order">案件の並び順</param>
    private static void AppendSection(StringBuilder builder, List<ReportEntry> entries, Dictionary<int, WorkProject> projects, Dictionary<int, WorkGroup> groups, CodeBook codes, bool showProgress, WorkProjectOrder order)
    {
        if (entries.Count == 0)
        {
            builder.Append(EmptyText).Append(NewLine);
            return;
        }

        // 出す作業と、その祖先だけで木を作る
        var roots = new Dictionary<int, Node>();
        var groupNodes = new Dictionary<int, Node>();
        foreach (var entry in entries)
        {
            var parent = EnsureParent(entry.Item.ProjectId, entry.Item.GroupId, projects, groups, roots, groupNodes);
            parent.Children.Add(new Node(NodeKind.Work, entry.Item.Id, entry.Item.Name, entry.Item.SortOrder) { Entry = entry });
        }

        foreach (var root in roots.Values.OrderBy(n => n.Id, Comparer<int>.Create(order.Compare)))
        {
            builder.Append('【').Append(root.Name).Append('】').Append(NewLine);
            AppendChildren(builder, root, 1, codes, showProgress);
        }
    }

    /// <summary>日報メモを行に分ける</summary>
    /// <param name="text">日報メモ</param>
    /// <returns>
    /// 行で、字下げは残す。
    /// 途中の空行も残す。
    /// </returns>
    /// <remarks>
    /// 書いたとおりで、前後の空行と行末の空白だけを除く。
    /// 改行は CRLF・CR・LF のどれでも区切る。
    /// </remarks>
    private static List<string> ManualLines(string text)
    {
        var lines = text.Split(["\r\n", "\r", "\n"], StringSplitOptions.None).Select(l => l.TrimEnd()).ToList();
        while (lines.Count > 0 && lines[0].Length == 0)
        {
            lines.RemoveAt(0);
        }
        while (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }
        return lines;
    }

    /// <summary>作業の親を無ければ作って返す</summary>
    /// <param name="projectId">案件の番号</param>
    /// <param name="groupId">グループの番号 (0 は案件の直下)</param>
    /// <param name="projects">案件</param>
    /// <param name="groups">グループ</param>
    /// <param name="roots">案件の行</param>
    /// <param name="groupNodes">グループの行</param>
    /// <returns>親の行</returns>
    /// <remarks>案件の行か、グループの行。</remarks>
    private static Node EnsureParent(int projectId, int groupId, Dictionary<int, WorkProject> projects, Dictionary<int, WorkGroup> groups, Dictionary<int, Node> roots, Dictionary<int, Node> groupNodes)
    {
        if (groupId == 0)
        {
            if (!roots.TryGetValue(projectId, out var root))
            {
                root = new Node(NodeKind.Project, projectId, projects[projectId].Name, 0);
                roots.Add(projectId, root);
            }
            return root;
        }

        if (groupNodes.TryGetValue(groupId, out var existing))
        {
            return existing;
        }
        var group = groups[groupId];
        var node = new Node(NodeKind.Group, group.Id, group.Name, group.SortOrder);
        groupNodes.Add(groupId, node);
        EnsureParent(group.ProjectId, group.ParentGroupId, projects, groups, roots, groupNodes).Children.Add(node);
        return node;
    }

    /// <summary>行の子を並び順に書き出す</summary>
    /// <param name="builder">書き出し先</param>
    /// <param name="parent">親の行</param>
    /// <param name="depth">子の字下げの段数</param>
    /// <param name="codes">コードブック</param>
    /// <param name="showProgress">各作業に、進捗度を添えるか。</param>
    /// <remarks>子がグループ 1 つだけのグループは 1 行につなぐ</remarks>
    private static void AppendChildren(StringBuilder builder, Node parent, int depth, CodeBook codes, bool showProgress)
    {
        foreach (var child in parent.Children.OrderBy(c => c.SortOrder).ThenBy(c => c.Kind).ThenBy(c => c.Id))
        {
            var indent = string.Concat(Enumerable.Repeat(Indent, depth));
            if (child.Kind == NodeKind.Work)
            {
                AppendWork(builder, child.Entry!, indent, depth, codes, showProgress);
                continue;
            }

            var names = new List<string> { child.Name };
            var current = child;
            while (current.Children.Count == 1 && current.Children[0].Kind == NodeKind.Group)
            {
                current = current.Children[0];
                names.Add(current.Name);
            }
            builder.Append(indent).Append('[').Append(string.Join(" > ", names)).Append(']').Append(NewLine);
            AppendChildren(builder, current, depth + 1, codes, showProgress);
        }
    }

    /// <summary>作業の行と備考を書き出す</summary>
    /// <param name="builder">書き出し先</param>
    /// <param name="entry">作業と、出す備考・工数。</param>
    /// <param name="indent">作業の行の字下げ</param>
    /// <param name="depth">作業の行の字下げの段数</param>
    /// <param name="codes">コードブック</param>
    /// <param name="showProgress">進捗度 (<c>70% (レビュー中)</c> の形)を添えるか</param>
    private static void AppendWork(StringBuilder builder, ReportEntry entry, string indent, int depth, CodeBook codes, bool showProgress)
    {
        builder.Append(indent).Append(Bullet).Append(entry.Item.Name).Append('：').Append(WorkCodes.Display(codes, WorkCodes.StatusCategory, (int)entry.Item.Status));
        if (showProgress)
        {
            builder.Append(' ').Append(WorkCodes.Display(codes, WorkCodes.ProgressCategory, entry.Item.ProgressCodeNo));
        }
        if (entry.Hours is { } hours)
        {
            builder.Append(" [").Append(hours.ToString("0.##", CultureInfo.InvariantCulture)).Append("h]");
        }
        // 備考は、1 行でも次の行に出す。作業の行の末尾に続けると、読み飛ばされるため。
        // 字下げは、作業名の位置 (「・」の幅の分だけ右)より、さらに 1 段深くする。作業名の続きの文に見えず、作業の中身だと分かるため。
        builder.Append(NewLine);
        var noteIndent = string.Concat(Enumerable.Repeat(Indent, depth + 2));
        foreach (var note in entry.Notes)
        {
            builder.Append(noteIndent).Append(note).Append(NewLine);
        }
    }

    /// <summary>区画に出す作業 1 件</summary>
    /// <param name="Item">作業</param>
    /// <param name="Notes">
    /// 出す備考で、行ごと。
    /// 重なりを除いた。
    /// </param>
    /// <param name="Hours">添える工数 (添えないなら null)</param>
    private sealed record ReportEntry(WorkItem Item, List<string> Notes, double? Hours);

    /// <summary>木の行の種類で、並びの決めに使う</summary>
    /// <remarks>同じ並び順なら、グループが作業より先。</remarks>
    private enum NodeKind
    {
        /// <summary>案件</summary>
        Project = 0,

        /// <summary>グループ</summary>
        Group = 1,

        /// <summary>作業</summary>
        Work = 2,
    }

    /// <summary>出力用の木の行</summary>
    /// <param name="Kind">種類</param>
    /// <param name="Id">番号</param>
    /// <param name="Name">名前</param>
    /// <param name="SortOrder">同じ親の下の並び順</param>
    private sealed record Node(NodeKind Kind, int Id, string Name, int SortOrder)
    {
        /// <summary>子の行</summary>
        public List<Node> Children { get; } = [];

        /// <summary>作業の行のときの出す内容</summary>
        public ReportEntry? Entry { get; init; }
    }
}
