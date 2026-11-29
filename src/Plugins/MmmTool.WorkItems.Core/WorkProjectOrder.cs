namespace MmmTool.WorkItems.Core;

/// <summary>案件の並び順</summary>
/// <remarks>
/// 利用者が決めた順で、この PC の設定に残す。
/// 基本の順は案件の番号の順で、登録順と同じ。
/// 利用者が並べ替えた案件は、決めた順で先に並べる。
/// 決めた順に無い案件 (あとから登録された案件・別の人が登録した案件)は、その後ろに番号の順で並ぶ。
/// 作業管理の表・スケジュール・移動先の選択・作業報告・表示する案件の選択が、同じ順を使う。
/// 値は変えられない。
/// </remarks>
public sealed class WorkProjectOrder
{
    /// <summary>案件ごとの決めた順の位置</summary>
    /// <remarks>キーは案件の番号</remarks>
    private readonly Dictionary<int, int> _positions = [];

    /// <summary>決めた順が無い並び順</summary>
    /// <remarks>番号の順になる</remarks>
    public static WorkProjectOrder Default { get; } = new([]);

    /// <summary>並び順を作る</summary>
    /// <param name="ids">決めた順の案件の番号 (重なりは、先のものだけを使う)</param>
    public WorkProjectOrder(IEnumerable<int> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var list = new List<int>();
        foreach (var id in ids)
        {
            if (_positions.TryAdd(id, list.Count))
            {
                list.Add(id);
            }
        }
        Ids = list;
    }

    /// <summary>決めた順の案件の番号</summary>
    public IReadOnlyList<int> Ids { get; }

    /// <summary>2 つの案件の並びを比べる</summary>
    /// <param name="idA">1 つ目の案件の番号</param>
    /// <param name="idB">2 つ目の案件の番号</param>
    /// <returns>1 つ目が後ろなら正の値、前なら負の値、同じなら 0。</returns>
    public int Compare(int idA, int idB)
    {
        var positionA = _positions.GetValueOrDefault(idA, int.MaxValue);
        var positionB = _positions.GetValueOrDefault(idB, int.MaxValue);
        var compared = positionA.CompareTo(positionB);
        return compared != 0 ? compared : idA.CompareTo(idB);
    }

    /// <summary>設定の文字列から並び順を作る</summary>
    /// <param name="text">案件の番号をカンマでつないだ文字列 (例は <c>5,1,7</c>)</param>
    /// <returns>並び順。空や読めない部分は無いものとして扱う。</returns>
    public static WorkProjectOrder Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new WorkProjectOrder(text
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => int.TryParse(part, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : 0)
            .Where(id => id > 0));
    }

    /// <summary>設定に残す文字列にする</summary>
    /// <returns>案件の番号をカンマでつないだ文字列</returns>
    public override string ToString() => string.Join(',', Ids);
}
