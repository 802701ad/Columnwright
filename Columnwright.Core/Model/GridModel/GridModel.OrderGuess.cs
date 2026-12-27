using System.Globalization;
using System.Text.RegularExpressions;

namespace Columnwright;

/// <summary>What the order of a table seems to be.</summary>
/// <param name="Order">The order to suggest.</param>
/// <param name="Sure">
/// True when the rows as entered bear it out; false for a guess from the names of the columns and what is in them.
/// </param>
internal sealed record OrderGuess(TableOrder Order, bool Sure);

// Guessing the order of a table from the way its rows were entered. It is only ever a suggestion for the user to accept.
public sealed partial class GridModel
{
    private const int GuessRows = 5_000, GuessColumns = 12, MaxTextLength = 60;

    private (int Generation, ExternalSource? Source, OrderGuess? Guess)? _orderGuess;

    /// <summary>What the order of this table seems to be; null when there are too few rows to say anything.</summary>
    internal OrderGuess? GuessRowOrder()
    {
        SyncLookups();
        if (_orderGuess is not { } known || known.Generation != _generation || known.Source != External)
            _orderGuess = known = (_generation, External, WorkOutOrder());
        return known.Guess;
    }

    /// <summary>
    /// The order to put forward when one has to be chosen now, however few rows there are: the guess, or else a column whose
    /// name suggests it, or the first that could be it.
    /// </summary>
    internal TableOrder SuggestRowOrder()
    {
        if (GuessRowOrder() is { } guess) return guess.Order;

        var possible = Enumerable.Range(0, _columns.Count).Where(c => WhyNotOrderBy(c) == null && _columnFormulaCounts[c] == 0).ToList();
        var used = possible.Where(c => _rows.Any(row => !string.IsNullOrWhiteSpace(row[c]))).ToList();
        if (used.Count > 0) possible = used;
        int best = possible.FindIndex(c => WordsOf(_columns[c].Header).Any(w => TimeWords.Contains(w) || SequenceWords.Contains(w)));
        return possible.Count > 0
            ? TableOrder.Of(_columns[possible[Math.Max(0, best)]].Header)
            : OrderAsListed();
    }

    private static List<string> WordsOf(string name) =>
        Regex.Split(name, @"[\s_\-./()]+|(?<=\p{Ll})(?=\p{Lu})").Where(w => w.Length > 0).ToList();

    /// <summary>One column as evidence: each row's value as its rank among the column's values, -1 for blank.</summary>
    private sealed record Evidence(int Column, string Name, int[] Ranks, bool ByName, bool IsTime, bool IsCycle, bool IsText, int Distinct)
    {
        /// <summary>The month or weekday the ranks count from, when it isn't the usual one.</summary>
        public string? First { get; init; }

        public bool Filled => Array.IndexOf(Ranks, -1) < 0;
    }

    private static readonly HashSet<string> TimeWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "date", "day", "when", "time", "timestamp", "period", "year", "month", "week", "weekday", "quarter", "fy", "season", "datum"
    };
    private static readonly HashSet<string> SequenceWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "no", "nr", "num", "number", "#", "seq", "sequence", "step", "line", "entry", "order", "index", "position", "chapter", "round", "level"
    };

    private OrderGuess? WorkOutOrder()
    {
        var rows = Enumerable.Range(0, _rows.Count).Where(HasData).Take(GuessRows).ToList();
        if (rows.Count < 2) return null;

        var known = External?.Order.Where(name => ResolveColumn(name) is var c && c >= 0 && WhyNotOrderBy(c) == null).ToArray();
        if (known is { Length: > 0 }) return new OrderGuess(TableOrder.Of(known), true);

        var columns = Enumerable.Range(0, _columns.Count)
            .Where(c => c != IdColumn && !IsSharedList(c) && !IsMultiLink(c) && _columnFormulaCounts[c] == 0)
            .Select(c => Weigh(c, rows)).OfType<Evidence>().Take(GuessColumns).ToList();

        return Entered(columns, rows.Count)
            ?? Named(columns)
            ?? Proposed(columns, rows.Count)
            ?? new OrderGuess(OrderAsListed(), false);
    }

    /// <summary>The order the rows are in now, which takes a column of row numbers to keep.</summary>
    internal TableOrder OrderAsListed() => new() { By = new[] { NewRowNumberName() }, Numbered = true };

    /// <summary>
    /// What to put forward for a table about to be saved. <c>Open</c>: it is only a guess and would move rows, whose
    /// present order may be somebody's and can't be had back later, so the user has to say.
    /// </summary>
    internal (TableOrder Order, bool Open) OrderForSaving()
    {
        var guess = GuessRowOrder();
        var order = guess?.Order ?? SuggestRowOrder();
        return (order, guess is not { Sure: true } && CountOutOfPlace(order) > 0);
    }

    /// <summary>
    /// The order the table is sorted by for now, with what decided before for the rows it leaves equal. What was only
    /// suggested comes in no further than it takes to tell the rows apart.
    /// </summary>
    internal TableOrder OrderAsSorted()
    {
        var sorts = View.Sorts;
        var by = sorts.Select(s => _columns[s.Column].Header).ToList();
        var before = _rowOrder ?? GuessRowOrder()?.Order;
        foreach (string name in before?.By.Where(name => !by.Contains(name)).ToList() ?? new List<string>())
            if (_rowOrder != null || OrderProblems(new TableOrder { By = by }).Any(p => p.Tie))
                by.Add(name);
        by = by.Take(3).ToList();
        return new TableOrder
        {
            By = by,
            LastFirst = sorts[0].Descending,
            First = before?.First,
            Numbered = before is { Numbered: true } && by[^1] == before.By[^1]
        };
    }

    private Evidence? Weigh(int column, List<int> rows)
    {
        var keys = rows.Select(r => OrderKey(r, column)).ToArray();
        int filled = keys.Count(k => !k.IsBlank);
        if (filled == 0 || keys.Any(k => k.Text.Length > MaxTextLength)) return null;

        string name = _columns[column].Header;
        var words = WordsOf(name);
        bool isDate = _columns[column].Format?.IsDate == true ||
            keys.All(k => k.IsBlank || k.Kind == 0) &&
            rows.All(r => GetCell(r, column) is var text && (text.Length == 0 || (text.Length >= 8 && FormulaDates.TryParseAnyIso(text, out _))));
        bool isText = keys.Count(k => k.Kind == 1) * 2 > filled;
        bool isCycle = CalendarNames.Apply(keys);
        bool isNamed = isCycle || (isText && keys.Count(k => k.Kind == 0) * 2 > filled); // "Mar 2025"

        var evidence = new Evidence(column, name, Rank(keys, out int distinct),
            ByName: isDate || isNamed || words.Any(w => TimeWords.Contains(w) || SequenceWords.Contains(w)),
            IsTime: isDate || isNamed || words.Any(TimeWords.Contains),
            isCycle, isText && !isNamed, distinct);
        return evidence;
    }

    private static int[] Rank(SortKey[] keys, out int distinct)
    {
        var order = Enumerable.Range(0, keys.Length).Where(i => !keys[i].IsBlank).ToArray();
        static int Compare(SortKey a, SortKey b) => SortKey.Compare(a, b, false, CultureInfo.InvariantCulture);
        Array.Sort(order, (a, b) => Compare(keys[a], keys[b]));
        var ranks = new int[keys.Length];
        Array.Fill(ranks, -1);
        distinct = 0;
        for (int i = 0; i < order.Length; i++)
        {
            if (i == 0 || Compare(keys[order[i - 1]], keys[order[i]]) != 0) distinct++;
            ranks[order[i]] = distinct - 1;
        }
        return ranks;
    }

    /// <summary>
    /// The order the rows were entered in, if some columns account for it: the fewest that make every row different and
    /// rise (or fall) from row to row.
    /// </summary>
    private OrderGuess? Entered(List<Evidence> columns, int count)
    {
        var filled = columns.Where(c => c.Filled).ToList();

        // One column. A number that happens to rise, such as a balance, is not taken for an order unless it is the first
        // column or there are many rows.
        // Two rows go up or down by chance, so only the likeliest column counts.
        foreach (var c in filled.OrderByDescending(c => c.ByName).ThenBy(c => c.Column).Take(count < 3 ? 1 : filled.Count))
        {
            if (!c.ByName && c.Column != columns[0].Column && count < 8) continue;
            if (Rises(count, c)) return Found(false, c);
            if (count >= 3 && Rises(count, true, c)) return Found(true, c);
        }

        // Dates that rise with repeats, as in a ledger, are considered after pairs: Date with Line says more.
        foreach (int size in new[] { 2, 3 })
            foreach (bool falling in new[] { false, true })
                foreach (var set in Choices(filled, size))
                {
                    if (!Plausible(set, count)) continue;
                    if (falling && !set[0].IsTime) continue;
                    foreach (var turned in Turns(set[^1]))
                    {
                        var tried = set[..^1].Append(turned).ToArray();
                        if (Rises(count, falling, tried)) return Found(falling, tried);
                    }
                }

        // Months with no year, from whichever comes first.
        foreach (var c in filled.Where(c => c.IsCycle && count >= 3))
            foreach (var turned in Turns(c, OrderKey(FirstRow(), c.Column).Text))
                if (Rises(count, turned)) return Found(false, turned);

        foreach (var c in filled.Where(c => c.IsTime))
            foreach (bool falling in new[] { false, true })
                if (count >= 3 && c.Distinct > 1 && RisesWithRepeats(c, falling))
                    return new OrderGuess(new TableOrder
                    {
                        By = new[] { c.Name, NewRowNumberName() }, Numbered = true, LastFirst = falling, First = c.First
                    }, true);

        // A row or two out of place among many that are in order.
        foreach (var c in filled.Where(c => c.ByName && c.Distinct == count && count >= 4))
            if (count - LongestRise(c.Ranks) <= Math.Max(1, count / 10))
                return Found(false, c);
        return null;
    }

    /// <summary>A column (or two) whose name says what the order is, though the rows were not entered in it.</summary>
    private static OrderGuess? Named(List<Evidence> columns)
    {
        var named = columns.Where(c => c.ByName).ToList();
        if (named.Find(c => c.Filled && c.Distinct == c.Ranks.Length) is { } one) return Found(false, one) with { Sure = false };
        foreach (var a in named.Where(c => c.Filled))
            foreach (var b in named.Where(c => c.Filled && c != a))
                if (a.Ranks.Zip(b.Ranks).Distinct().Count() == a.Ranks.Length && a.Distinct <= b.Distinct)
                    return Found(false, a, b) with { Sure = false };
        return null;
    }

    /// <summary>
    /// An order for rows that seem to have been entered in none: the fewest columns that tell all of them apart, starting
    /// with one whose name says order, or else one of names or labels. Row numbers come in only for rows that are the same
    /// in every column. Null when no column will do.
    /// </summary>
    private OrderGuess? Proposed(List<Evidence> columns, int count)
    {
        // The last row may be still being filled in, which is no reason to suggest something else for a moment.
        var usable = columns.Where(c => c.Distinct > 1 && Array.IndexOf(c.Ranks, -1) is var blank && (blank < 0 || (blank == count - 1 && count > 2)))
            .OrderBy(Likelihood).ThenBy(c => c.Column).Take(8).ToList();
        if (usable.Count == 0) return null;
        static int Likelihood(Evidence c) => c.ByName ? 0 : c.IsText ? 1 : 2;

        int best = Likelihood(usable[0]);
        IEnumerable<Evidence[]> Sets(int size) => Choices(usable, size).Where(set => Likelihood(set[0]) == best);

        int full = Enumerable.Range(0, count).Count(r => usable.All(c => c.Ranks[r] >= 0));
        if (CountDifferent(usable, count) == full) // otherwise no choice of them can do it
            for (int size = 1; size <= Math.Min(3, usable.Count); size++)
                foreach (var set in Sets(size))
                    if (CountDifferent(set, count) == Enumerable.Range(0, count).Count(r => set.All(c => c.Ranks[r] >= 0)))
                        return Found(false, set) with { Sure = false };

        var most = Sets(1).Concat(Sets(2)).MaxBy(set => CountDifferent(set, count))!; // the first of the best
        return new OrderGuess(new TableOrder { By = most.Select(c => c.Name).Append(NewRowNumberName()).ToList(), Numbered = true }, false);
    }

    /// <summary>How many different rows there are by these columns, leaving out those with a blank in one.</summary>
    private static int CountDifferent(IReadOnlyList<Evidence> by, int count)
    {
        var seen = new HashSet<UInt128>();
        for (int r = 0; r < count; r++)
        {
            UInt128 key = 0; // 13 bits for each of at most 8 columns: ranks stay below GuessRows
            bool blank = false;
            foreach (var c in by)
            {
                blank |= c.Ranks[r] < 0;
                key = (key << 13) | (uint)Math.Max(0, c.Ranks[r]);
            }
            if (!blank) seen.Add(key);
        }
        return seen.Count;
    }

    private static OrderGuess Found(bool falling, params Evidence[] by) => new(new TableOrder
    {
        By = by.Select(c => c.Name).ToList(),
        // Months go on into the next year; the entries of one account have nothing to do with those of another.
        Separate = by.Length == 1 || !by[^1].ByName ? Array.Empty<string>()
            : by.Take(by.Length - 1).TakeWhile(c => !c.IsTime).Select(c => c.Name).ToList(),
        LastFirst = falling,
        First = by.Select(c => c.First).FirstOrDefault(f => f != null)
    }, true);

    /// <summary>
    /// Whether columns could be an order together: the last must be one that counts something, such as a month or a line
    /// number. With labels only, all must be labels.
    /// </summary>
    private static bool Plausible(Evidence[] set, int count)
    {
        if (set.Any(c => c.Distinct < 2) && count > 2) return false;
        if (set[^1].ByName) return set[..^1].All(c => c.Distinct < count && (c.IsText || c.ByName));
        return set.All(c => c.IsText);
    }

    /// <summary>Every choice of columns in every order, those that name an order first, then from the left.</summary>
    private static IEnumerable<Evidence[]> Choices(List<Evidence> columns, int size)
    {
        var some = columns.OrderByDescending(c => c.ByName).ThenBy(c => c.Column).Take(8).ToList();
        IEnumerable<Evidence[]> Extend(Evidence[] start) => start.Length == size
            ? new[] { start }
            : some.Where(c => !start.Contains(c)).SelectMany(c => Extend(start.Append(c).ToArray()));
        return Extend(Array.Empty<Evidence>());
    }

    private int FirstRow() => Enumerable.Range(0, _rows.Count).First(HasData);

    // The months that years other than the calendar's most often start with.
    private static readonly string[] UsualStarts = { "April", "July", "October", "September" };

    /// <summary>The column as it is and, for months or weekdays, counted from each of the others, the likeliest first.</summary>
    private IEnumerable<Evidence> Turns(Evidence c, string? likeliest = null)
    {
        yield return c;
        if (!c.IsCycle) yield break;

        var rows = Enumerable.Range(0, _rows.Count).Where(HasData).Take(GuessRows).ToList();
        var texts = rows.Select(r => OrderKey(r, c.Column)).ToArray();
        bool months = texts.Any(k => CalendarNames.IsMonth(k.Text));
        var names = months ? CalendarNames.MonthNames : CalendarNames.WeekdayNames;
        foreach (string first in names.Skip(1)
            .OrderByDescending(name => likeliest?.Length >= 3 && name.StartsWith(likeliest[..3], StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(name => UsualStarts.Contains(name)))
        {
            var keys = texts.ToArray();
            CalendarNames.Apply(keys, first: first);
            yield return c with { Ranks = Rank(keys, out _), First = first };
        }
    }

    private static bool Rises(int count, params Evidence[] by) => Rises(count, false, by);

    /// <summary>True if every row comes after the one before it by these columns.</summary>
    private static bool Rises(int count, bool falling, params Evidence[] by)
    {
        for (int r = 1; r < count; r++)
        {
            int cmp = 0;
            for (int k = 0; k < by.Length && cmp == 0; k++)
                cmp = by[k].Ranks[r].CompareTo(by[k].Ranks[r - 1]);
            if (falling ? cmp >= 0 : cmp <= 0) return false;
        }
        return true;
    }

    private static bool RisesWithRepeats(Evidence c, bool falling)
    {
        for (int r = 1; r < c.Ranks.Length; r++)
            if (falling ? c.Ranks[r] > c.Ranks[r - 1] : c.Ranks[r] < c.Ranks[r - 1]) return false;
        return true;
    }

    private static int LongestRise(int[] values)
    {
        var tails = new List<int>();
        foreach (int v in values)
        {
            int at = tails.BinarySearch(v);
            if (at >= 0) continue;
            if (~at == tails.Count) tails.Add(v); else tails[~at] = v;
        }
        return tails.Count;
    }
}