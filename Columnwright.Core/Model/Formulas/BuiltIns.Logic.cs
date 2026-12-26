namespace Columnwright;

/// <summary>More logic: choosing between values (all lazy, so only the chosen branch is evaluated) and a type test.</summary>
internal static partial class BuiltIns
{
    private static void AddMoreLogic()
    {
        Add("IFS", 2, -1, Ifs);
        Add("SWITCH", 3, -1, Switch);
        Add("CHOOSE", 2, -1, Choose);
        Add("COUNTBYID", 1, 1, (ev, a) => ev.Eval(a[0]) is var ids && ids.IsError
            ? ids
            : FormulaValue.FromNumber(GridModel.SplitLinks(ids.ToDisplay()).Count));
        Add("ISTEXT", 1, 1, (ev, a) => FormulaValue.FromBool(ev.Eval(a[0]).Kind == FormulaValue.Kinds.Text));
    }

    /// <summary>IFS(condition1, value1, condition2, value2, ...): the value of the first condition that is true.</summary>
    private static FormulaValue Ifs(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        if (a.Count % 2 != 0)
            return FormulaValue.Error(FormulaErrors.Value, "IFS needs pairs: a condition, then the value to give when it is true");

        for (int i = 0; i < a.Count; i += 2)
        {
            if (!ev.TryNumber(a[i], out double condition, out var error)) return error;
            if (condition != 0) return ev.Eval(a[i + 1]);
        }
        return FormulaValue.Error(FormulaErrors.NotAvailable, "None of the conditions was true");
    }

    /// <summary>SWITCH(expression, value1, result1, value2, result2, ..., [default]).</summary>
    private static FormulaValue Switch(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        var subject = ev.Eval(a[0]);
        if (subject.IsError) return subject;

        int rest = a.Count - 1;
        bool hasDefault = rest % 2 == 1;
        for (int i = 0; i < rest / 2; i++)
        {
            var candidate = ev.Eval(a[1 + 2 * i]);
            if (candidate.IsError) return candidate;
            if (FormulaEvaluator.AreEqual(subject, candidate)) return ev.Eval(a[2 + 2 * i]);
        }

        return hasDefault
            ? ev.Eval(a[^1])
            : FormulaValue.Error(FormulaErrors.NotAvailable, "No value matched, and there is no default");
    }

    /// <summary>CHOOSE(index, value1, value2, ...): the value in position index (the first is 1).</summary>
    private static FormulaValue Choose(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        if (!ev.TryNumber(a[0], out double index, out var error)) return error;
        if (index < 1 || index >= a.Count)
            return FormulaValue.Error(FormulaErrors.Value, $"CHOOSE has {a.Count - 1} value(s), so the index must be from 1 to {a.Count - 1}");
        return ev.Eval(a[(int)index]);
    }
}
