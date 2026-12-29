using System.Globalization;

namespace Columnwright;

internal enum ChartAlign { Left, Center, Right }

/// <summary>What a bar or point says when pointed at, and the rows behind it.</summary>
internal sealed record ChartHit(string Tip, IReadOnlyList<int> Rows);

/// <summary>Something to draw. Colours are 0xRRGGBB, and lengths are in pixels from the top left.</summary>
internal abstract record ChartShape;

internal sealed record ChartRect(double X, double Y, double Width, double Height, int Color, ChartHit? Hit = null) : ChartShape;

internal sealed record ChartLine(double X1, double Y1, double X2, double Y2, int Color, double Thickness = 1) : ChartShape;

internal sealed record ChartDot(double X, double Y, double Radius, int Color, ChartHit? Hit = null) : ChartShape;

/// <param name="Y">The middle of the line of text.</param>
internal sealed record ChartText(double X, double Y, string Text, ChartAlign Align, int Color, double Size, bool Bold = false) : ChartShape;

/// <summary>
/// Works out where everything of a chart goes, as plain shapes, so that the screen and an exported page draw the same
/// chart and neither has to work anything out.
/// </summary>
internal sealed class ChartLayout
{
    private static readonly int[] Palette =
    {
        0x2A78D6, 0xEB6834, 0x1BAF7A, 0xEDA100, 0x4A3AA7, 0xE34948, 0xE87BA4, 0x008300
    };

    private const int OtherColor = 0x9A9A9A, Ink = 0x1F1F1F, Quiet = 0x666666, Grid = 0xE4E4E4, Axis = 0x9A9A9A;
    private const double TitleSize = 16, Size = 12, Margin = 12, Row = 18;

    private readonly ChartData _data;
    private readonly double _width, _height;
    private readonly Func<string, double, double> _measure;
    private readonly CultureInfo _culture;
    private readonly List<ChartShape> _shapes = new();
    private bool _axisTitles = true;
    private double _left, _top, _right, _bottom; // of the plot

    private ChartLayout(ChartData data, double width, double height, Func<string, double, double> measure, CultureInfo culture)
    {
        _data = data;
        _width = width;
        _height = height;
        _measure = measure;
        _culture = culture;
    }

    /// <param name="measure">The width of a text at a size; an estimate is made when there is nothing to measure with.</param>
    public static IReadOnlyList<ChartShape> Build(ChartData data, double width, double height,
        Func<string, double, double>? measure = null, CultureInfo? culture = null, bool axisTitles = true)
    {
        var layout = new ChartLayout(data, width, height, measure ?? ((text, size) => text.Length * size * 0.56),
            culture ?? CultureInfo.CurrentCulture);
        layout._axisTitles = axisTitles;
        layout.Run();
        return layout._shapes;
    }

    private static int ColorOf(ChartSeries series, int index) =>
        series.Name == ChartBuilder.Other ? OtherColor : Palette[index % Palette.Length];

    private void Run()
    {
        double y = Margin;
        if (_data.Title.Length > 0)
        {
            Text(Margin, y + 10, Fit(_data.Title, _width - 2 * Margin, TitleSize), ChartAlign.Left, Ink, TitleSize, bold: true);
            y += 24;
        }
        if (_data.Subtitle.Length > 0)
        {
            Text(Margin, y + 8, Fit(_data.Subtitle, _width - 2 * Margin, Size), ChartAlign.Left, Quiet);
            y += Row;
        }
        if (_data.Problem != null)
        {
            Text(_width / 2, Math.Max(y + 30, _height / 2), Fit(_data.Problem, _width - 2 * Margin, Size), ChartAlign.Center, Quiet);
            return;
        }

        if (_data.Series.Count > 1) y = Legend(y + 4);

        _top = y + 10;
        _right = _width - Margin - 8;
        _bottom = _height - Margin - Row - (_axisTitles && _data.XTitle.Length > 0 ? Row : 0);
        if (_data.Type == "bar") Bars();
        else Upright();
    }

    private double Legend(double y)
    {
        double x = Margin;
        for (int s = 0; s < _data.Series.Count; s++)
        {
            string name = Fit(_data.Series[s].Name, 200, Size);
            double width = 16 + _measure(name, Size) + 14;
            if (x + width > _width - Margin && x > Margin)
            {
                x = Margin;
                y += Row;
            }
            _shapes.Add(new ChartRect(x, y + 3, 10, 10, ColorOf(_data.Series[s], s)));
            Text(x + 15, y + 8, name, ChartAlign.Left, Ink);
            x += width;
        }
        return y + Row;
    }

    // ── the value axis ──────────────────────────────────────────────────

    /// <summary>The range to show and the step between lines, at round numbers.</summary>
    internal static (double Low, double High, double Step) Scale(double low, double high, int steps = 5)
    {
        if (high - low <= 0)
        {
            double pad = high == 0 ? 1 : Math.Abs(high) / 2;
            (low, high) = (low - pad, high + pad);
        }
        double rough = (high - low) / Math.Max(1, steps);
        double unit = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        double step = unit * new[] { 1, 2, 2.5, 5, 10 }.First(m => m * unit >= rough * 0.999);
        return (Math.Floor(low / step + 1e-9) * step, Math.Ceiling(high / step - 1e-9) * step, step);
    }

    private static IEnumerable<double> Ticks(double low, double high, double step)
    {
        for (int i = 0; i <= 100 && low + i * step <= high + step / 2; i++)
            yield return Math.Round(low + i * step, 10);
    }

    private string Number(double value) => value.ToString("#,##0.##########", _culture);

    private string Exact(double value) => value.ToString("#,##0.##", _culture);

    private (double Min, double Max) Extent()
    {
        var values = new List<double>();
        if (_data.Type == "scatter") values.AddRange(_data.Points.Select(p => p.Y));
        else if (_data.Stacked)
            for (int c = 0; c < _data.Categories.Count; c++)
            {
                values.Add(_data.Series.Sum(s => Math.Max(0, s.Values[c] ?? 0)));
                values.Add(_data.Series.Sum(s => Math.Min(0, s.Values[c] ?? 0)));
            }
        else
            values.AddRange(_data.Series.SelectMany(s => s.Values).Where(v => v != null).Select(v => v!.Value));
        return values.Count == 0 ? (0, 1) : (values.Min(), values.Max());
    }

    /// <summary>Bars are measured from nothing; lines and dots are too, unless that would flatten them.</summary>
    private (double Low, double High, double Step) ValueScale()
    {
        var (min, max) = Extent();
        bool fromZero = _data.Type is "column" or "bar" || (min >= 0 && min <= max / 2) || (max <= 0 && max >= min / 2);
        if (fromZero) (min, max) = (Math.Min(0, min), Math.Max(0, max));
        return Scale(min, max);
    }

    // ── columns, lines and dots ─────────────────────────────────────────

    private void Upright()
    {
        var (low, high, step) = ValueScale();
        var ticks = Ticks(low, high, step).ToList();
        _left = Margin + ticks.Max(t => _measure(Number(t), Size)) + 8;
        double Y(double value) => _bottom - (value - low) / (high - low) * (_bottom - _top);

        foreach (double tick in ticks)
        {
            _shapes.Add(new ChartLine(_left, Y(tick), _right, Y(tick), tick == 0 ? Axis : Grid));
            Text(_left - 6, Y(tick), Number(tick), ChartAlign.Right, Quiet);
        }
        if (_axisTitles && _data.XTitle.Length > 0)
            Text((_left + _right) / 2, _height - Margin - 6, Fit(_data.XTitle, _right - _left, Size), ChartAlign.Center, Quiet);

        if (_data.Type == "scatter") Scatter(Y);
        else if (_data.Type == "line") Lines(Y);
        else Columns(Y, low);
    }

    private void Columns(Func<double, double> y, double low)
    {
        int count = _data.Categories.Count;
        double slot = (_right - _left) / count;
        double gap = Math.Min(slot * 0.2, 24);
        int across = _data.Stacked ? 1 : _data.Series.Count;
        double bar = (slot - gap) / across;

        for (int c = 0; c < count; c++)
        {
            double up = 0, down = 0;
            for (int s = 0; s < _data.Series.Count; s++)
            {
                if (_data.Series[s].Values[c] is not { } value) continue;
                double from = 0, to = value;
                if (_data.Stacked)
                {
                    from = value >= 0 ? up : down;
                    to = from + value;
                    if (value >= 0) up = to; else down = to;
                }
                double x = _left + c * slot + gap / 2 + (_data.Stacked ? 0 : s * bar);
                double a = y(Math.Max(from, low)), b = y(to);
                _shapes.Add(new ChartRect(x, Math.Min(a, b), Math.Max(1, bar - (bar > 6 ? 1 : 0)), Math.Abs(a - b),
                    ColorOf(_data.Series[s], s), Hit(s, c, value)));
            }
        }
        CategoryLabels(c => _left + (c + 0.5) * slot, slot);
    }

    private void Lines(Func<double, double> y)
    {
        int count = _data.Categories.Count;
        Func<int, double> x;
        if (_data.Axis == ChartAxis.Category || count < 2)
        {
            double slot = (_right - _left) / count;
            x = c => _left + (c + 0.5) * slot;
            CategoryLabels(x, slot);
        }
        else
        {
            // Spaced by what they are, so that a missing month is a gap in time and not squeezed out.
            double first = _data.Categories.Min(c => c.Position), last = _data.Categories.Max(c => c.Position);
            double span = last > first ? last - first : 1;
            double At(double position) => _left + 8 + (position - first) / span * (_right - _left - 16);
            x = c => At(_data.Categories[c].Position);
            ScaleLabels(first, last, At);
        }

        for (int s = 0; s < _data.Series.Count; s++)
        {
            var series = _data.Series[s];
            int color = ColorOf(series, s);
            (double X, double Y)? from = null;
            for (int c = 0; c < count; c++)
            {
                // joined over a gap: split series seldom have a value at every place, and the dots show which they have
                if (series.Values[c] is not { } value) continue;
                var to = (X: x(c), Y: y(value));
                if (from is { } a) _shapes.Add(new ChartLine(a.X, a.Y, to.X, to.Y, color, 2));
                from = to;
            }
            for (int c = 0; c < count; c++)
                if (series.Values[c] is { } value)
                    _shapes.Add(new ChartDot(x(c), y(value), count > 80 ? 2 : 3.5, color, Hit(s, c, value)));
        }
    }

    private void Scatter(Func<double, double> y)
    {
        double min = _data.Points.Min(p => p.X), max = _data.Points.Max(p => p.X);
        if (_data.Axis != ChartAxis.Date)
        {
            var (low, high, _) = Scale(min, max);
            (min, max) = (low, high);
        }
        double span = max > min ? max - min : 1;
        double At(double value) => _left + 8 + (value - min) / span * (_right - _left - 16);
        ScaleLabels(min, max, At);

        foreach (var point in _data.Points)
        {
            string at = _data.Axis == ChartAxis.Date ? Date(point.X, "yyyy-MM-dd") : Exact(point.X);
            string name = _data.Series.Count > 1 ? _data.Series[point.Series].Name + "\n" : string.Empty;
            _shapes.Add(new ChartDot(At(point.X), y(point.Y), 3.5, ColorOf(_data.Series[point.Series], point.Series),
                new ChartHit($"{name}{_data.XTitle}: {at}\n{_data.YTitle}: {Exact(point.Y)}", new[] { point.Row })));
        }
    }

    private static string Date(double serial, string format) => DateTime.FromOADate(serial).ToString(format, CultureInfo.InvariantCulture);

    /// <summary>Labels along an axis of numbers or dates.</summary>
    private void ScaleLabels(double first, double last, Func<double, double> at)
    {
        int room = Math.Max(2, (int)((_right - _left) / 90));
        var labels = new List<(double, string)>();
        if (_data.Axis != ChartAxis.Date)
        {
            var (low, high, step) = Scale(first, last, room);
            labels.AddRange(Ticks(low, high, step).Where(t => t >= first && t <= last).Select(t => (t, Number(t))));
        }
        else if (last - first > 75)
        {
            // Starts of months, or of years when there are too many of those.
            var from = DateTime.FromOADate(first);
            var to = DateTime.FromOADate(last);
            int months = (to.Year - from.Year) * 12 + to.Month - from.Month;
            int step = new[] { 1, 2, 3, 6, 12, 24, 60, 120, 600 }.First(m => months / m <= room);
            var tick = new DateTime(from.Year, step >= 12 ? 1 : (from.Month - 1) / step * step + 1, 1);
            for (; tick <= to; tick = tick.AddMonths(step))
                if (tick >= from)
                    labels.Add((tick.ToOADate(), tick.ToString(step >= 12 ? "yyyy" : "MMM yyyy", CultureInfo.InvariantCulture)));
        }
        else
        {
            int step = Math.Max(1, (int)Math.Ceiling((last - first) / room));
            for (double day = Math.Floor(first); day <= last; day += step)
                if (day >= first) labels.Add((day, Date(day, "d MMM")));
        }

        foreach (var (value, label) in labels)
        {
            _shapes.Add(new ChartLine(at(value), _bottom, at(value), _bottom + 4, Axis));
            Text(at(value), _bottom + 11, label, ChartAlign.Center, Quiet);
        }
    }

    private void CategoryLabels(Func<int, double> x, double slot)
    {
        int count = _data.Categories.Count;
        double widest = Math.Min(90, _data.Categories.Max(c => _measure(c.Label, Size)));
        int every = Math.Max(1, (int)Math.Ceiling(Math.Min(widest + 8, 60) / slot)); // thinned where they would run together
        for (int c = 0; c < count; c += every)
            Text(x(c), _bottom + 11, Fit(_data.Categories[c].Label, slot * every - 4, Size), ChartAlign.Center, Quiet);
    }

    // ── bars ────────────────────────────────────────────────────────────

    private void Bars()
    {
        var (low, high, step) = ValueScale();
        int count = _data.Categories.Count;
        double widest = Math.Min(_width * 0.35, _data.Categories.Max(c => _measure(c.Label, Size)));
        _left = Margin + widest + 8;
        _right -= 8;
        double X(double value) => _left + (value - low) / (high - low) * (_right - _left);

        foreach (double tick in Ticks(low, high, step))
        {
            _shapes.Add(new ChartLine(X(tick), _top, X(tick), _bottom, tick == 0 ? Axis : Grid));
            Text(X(tick), _bottom + 11, Number(tick), ChartAlign.Center, Quiet);
        }
        if (_axisTitles && _data.YTitle.Length > 0)
            Text((_left + _right) / 2, _height - Margin - 6, Fit(_data.YTitle, _right - _left, Size), ChartAlign.Center, Quiet);

        double slot = Math.Min(48, (_bottom - _top) / count);
        double gap = slot * 0.2;
        int across = _data.Stacked ? 1 : _data.Series.Count;
        double bar = (slot - gap) / across;
        int every = Math.Max(1, (int)Math.Ceiling(13 / slot));
        for (int c = 0; c < count; c++)
        {
            if (c % every == 0)
                Text(_left - 6, _top + (c + 0.5) * slot, Fit(_data.Categories[c].Label, widest, Size), ChartAlign.Right, Ink);
            double up = 0, down = 0;
            for (int s = 0; s < _data.Series.Count; s++)
            {
                if (_data.Series[s].Values[c] is not { } value) continue;
                double from = 0, to = value;
                if (_data.Stacked)
                {
                    from = value >= 0 ? up : down;
                    to = from + value;
                    if (value >= 0) up = to; else down = to;
                }
                double y = _top + c * slot + gap / 2 + (_data.Stacked ? 0 : s * bar);
                double a = X(Math.Max(from, low)), b = X(to);
                _shapes.Add(new ChartRect(Math.Min(a, b), y, Math.Abs(a - b), Math.Max(1, bar - (bar > 6 ? 1 : 0)),
                    ColorOf(_data.Series[s], s), Hit(s, c, value)));
            }
        }
    }

    // ── text ────────────────────────────────────────────────────────────

    private ChartHit Hit(int series, int category, double value)
    {
        string name = _data.Series.Count > 1 ? _data.Series[series].Name : _data.YTitle;
        return new ChartHit($"{_data.Categories[category].Label}\n{name}: {Exact(value)}", _data.Series[series].Rows[category]);
    }

    private void Text(double x, double y, string text, ChartAlign align, int color, double size = Size, bool bold = false) =>
        _shapes.Add(new ChartText(x, y, text, align, color, size, bold));

    private string Fit(string text, double width, double size)
    {
        text = text.ReplaceLineEndings(" ");
        if (_measure(text, size) <= width) return text;
        int keep = text.Length;
        while (keep > 0 && _measure(text[..keep] + "…", size) > width) keep--;
        return keep == 0 ? string.Empty : text[..keep] + "…";
    }
}
