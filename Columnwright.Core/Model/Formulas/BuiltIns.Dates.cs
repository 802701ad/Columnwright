namespace Columnwright;

/// <summary>
/// Dates, as serial numbers (see <see cref="FormulaDates"/>). Everything that takes a date accepts a serial number or
/// text such as 2025-01-03; use TEXT to show a serial number as a date.
/// </summary>
internal static partial class BuiltIns
{
    private static void AddDates()
    {
        Add("DATE", 3, 3, (ev, a) =>
            !ev.TryNumber(a[0], out double y, out var e) ? e :
            !ev.TryNumber(a[1], out double m, out e) ? e :
            !ev.TryNumber(a[2], out double d, out e) ? e :
            FormulaDates.Date(y, m, d));

        Add("DATEVALUE", 1, 1, (ev, a) => FormulaDates.TryRead(ev.Eval(a[0]), out double serial, out var e)
            ? FormulaValue.FromNumber(Math.Floor(serial))
            : e);

        Add("YEAR", 1, 1, (ev, a) => DatePart(ev, a, d => d.Year));
        Add("MONTH", 1, 1, (ev, a) => DatePart(ev, a, d => d.Month));
        Add("DAY", 1, 1, (ev, a) => DatePart(ev, a, d => d.Day));
        Add("WEEKDAY", 1, 2, Weekday);
        Add("TODAY", 0, 0, (ev, a) => FormulaValue.FromNumber(Math.Floor(FormulaDates.ToSerial(DateTime.Today))));
    }

    private static FormulaValue DatePart(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a, Func<DateTime, int> part)
    {
        if (!FormulaDates.TryRead(ev.Eval(a[0]), out double serial, out var error)) return error;
        return FormulaValue.FromNumber(part(FormulaDates.ToDateTime(Math.Floor(serial))));
    }

    /// <summary>WEEKDAY(date, [type]): type 1 (default) Sunday = 1 ... Saturday = 7; type 2 Monday = 1 ... Sunday = 7; type 3 Monday = 0 ... Sunday = 6.</summary>
    private static FormulaValue Weekday(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        if (!FormulaDates.TryRead(ev.Eval(a[0]), out double serial, out var error)) return error;
        double type = 1;
        if (a.Count > 1 && !ev.TryNumber(a[1], out type, out error)) return error;

        int sunday0 = (int)FormulaDates.ToDateTime(Math.Floor(serial)).DayOfWeek; // Sunday = 0
        int monday0 = (sunday0 + 6) % 7;                                         // Monday = 0
        return type switch
        {
            1 => FormulaValue.FromNumber(sunday0 + 1),
            2 => FormulaValue.FromNumber(monday0 + 1),
            3 => FormulaValue.FromNumber(monday0),
            _ => FormulaValue.Error(FormulaErrors.Num, "The weekday type must be 1, 2 or 3")
        };
    }
}
