namespace Columnwright;

/// <summary>Something the order bar offers to do.</summary>
internal enum OrderAction
{
    None,
    /// <summary>Declare the order suggested.</summary>
    Accept,
    /// <summary>Open the dialog to choose or change the order.</summary>
    Choose,
    /// <summary>Put the rows that are out of place in order.</summary>
    Arrange,
    /// <summary>Stop sorting what is shown.</summary>
    ClearSort,
    /// <summary>Declare the order shown.</summary>
    UseSort,
    /// <summary>Go to the row a problem is about.</summary>
    GoTo,
    /// <summary>Add the validation suggested.</summary>
    AcceptValidation,
    /// <summary>Don't suggest that validation again.</summary>
    DeclineValidation,
    /// <summary>Change the validation suggested before adding it.</summary>
    EditValidation,
    /// <summary>Go to the next row that the validation suggested doesn't hold for.</summary>
    GoToException
}

internal enum OrderPartKind
{
    /// <summary>A quiet word that says what the next part is.</summary>
    Label,
    /// <summary>A column that rows go by, after an arrow for its direction.</summary>
    Column,
    /// <summary>Something to look at.</summary>
    Note,
    /// <summary>Something to click.</summary>
    Link
}

/// <summary>One piece of the order bar. <paramref name="Apart"/>: it starts a matter of its own.</summary>
internal sealed record OrderPart(OrderPartKind Kind, string Text, bool Descending = false, OrderAction Action = OrderAction.None,
    bool Apart = false)
{
    public string Arrow => Kind != OrderPartKind.Column ? string.Empty : Descending ? "↓" : "↑";
}

/// <summary>What the bar above the grid says about the order of the table.</summary>
/// <remarks>
/// The bar is always in sight, so it is made to be taken in at a glance: the columns and their direction, and more only
/// when there is something to do. Whole sentences are left to the tip.
/// </remarks>
/// <param name="Parts">What is shown, from left to right.</param>
/// <param name="Tip">The same as a sentence, for whoever rests the pointer on it.</param>
/// <param name="Urgent">True when results depend on something that nobody has settled.</param>
/// <param name="Order">The order that <see cref="OrderAction.Accept"/> declares.</param>
/// <param name="Row">The row that <see cref="OrderAction.GoTo"/> goes to.</param>
/// <param name="Validation">The validation asked about, once there is nothing left to say about the order.</param>
internal sealed record OrderStatus(IReadOnlyList<OrderPart> Parts, string Tip, bool Urgent = false, TableOrder? Order = null, int Row = -1,
    SuggestedValidation? Validation = null)
{
    /// <summary>Works out what to say. <paramref name="editing"/>: a row is being filled in, so it may be out of place for now.</summary>
    public static OrderStatus Of(GridModel model, bool editing) =>
        model.View.IsSorted ? Sorted(model)
        : model.RowOrder is { } order ? Declared(model, order, editing)
        : NotDeclared(model);

    private static OrderPart Label(string text, bool apart = false) => new(OrderPartKind.Label, text, Apart: apart);

    private static OrderPart Note(string text) => new(OrderPartKind.Note, text, Apart: true);

    private static OrderPart Link(string text, OrderAction action) => new(OrderPartKind.Link, text, Action: action);

    /// <summary>
    /// An order as arrows and names. A column whose every value starts over is not something the rows go up by, so it reads
    /// "per Account".
    /// </summary>
    private static List<OrderPart> Show(TableOrder order)
    {
        var parts = new List<OrderPart> { Label("Order") };
        parts.AddRange(order.By.Select(name => order.IsSeparate(name)
            ? Label("per " + name)
            : new OrderPart(OrderPartKind.Column, name, order.LastFirst)));
        parts.AddRange(order.Separate.Where(name => !order.By.Contains(name)).Select(name => Label("per " + name)));
        if (order.First != null) parts.Add(Label("from " + order.First));
        return parts;
    }

    private static OrderStatus Sorted(GridModel model)
    {
        var sorts = model.View.Sorts;
        // Where formulas go by the order, the two are told apart by what they are for. They always count upwards.
        bool matters = model.RowOrder != null && model.FunctionsGoingByRows().Count > 0;
        var parts = model.RowOrder is { } order ? Show(matters ? order with { LastFirst = false } : order) : new List<OrderPart> { Label("Order not set") };
        if (matters) parts[0] = Label("Calculated by");
        parts.Add(Label(matters ? "Shown by" : "Sorted for now by", apart: true));
        parts.AddRange(sorts.Select(s => new OrderPart(OrderPartKind.Column, model.Columns[s.Column].Header, s.Descending)));
        parts.Add(Link("Clear sort", OrderAction.ClearSort));
        if (sorts.All(s => model.WhyNotOrderBy(s.Column) == null)) parts.Add(Link("Keep this order", OrderAction.UseSort));
        return new OrderStatus(parts, "Sorting changes only what you see. Formulas and the saved file go by the order of the table.");
    }

    private static OrderStatus NotDeclared(GridModel model)
    {
        var functions = model.FunctionsInTableOrder();
        var parts = new List<OrderPart>();
        string tip;
        TableOrder? suggested = null;
        int moving = 0;
        if (model.GuessRowOrder() is { } guess)
        {
            suggested = guess.Order;
            if (suggested is { Numbered: true, By.Count: 1 })
            {
                // The last resort. The link says what it does to the table, which "Yes" wouldn't.
                parts.Add(Label("Order as listed?"));
                parts.Add(Link($"Add a {suggested.By[0]} column", OrderAction.Accept));
                tip = $"No column says which row comes first. One called {suggested.By[0]} can keep the order you enter them in.";
            }
            else
            {
                parts.AddRange(Show(suggested));
                if (suggested.Numbered) // that column isn't there yet, so its name would mean nothing
                    parts[parts.FindLastIndex(p => p.Kind == OrderPartKind.Column)] = Label("then as listed");
                parts[^1] = parts[^1] with { Text = parts[^1].Text + "?" };
                parts.Add(Link("Yes", OrderAction.Accept));
                moving = model.CountOutOfPlace(suggested);
                tip = $"The rows {(guess.Sure ? "seem to" : "might")} go by {suggested.Describe(adding: true)}." +
                      (moving > 0 && !guess.Sure ? " If the order they are in now means something, choose Other." : string.Empty);
            }
            parts.Add(Link("Other", OrderAction.Choose));
        }
        else
        {
            parts.Add(Label("Order not set"));
            parts.Add(Link("Choose", OrderAction.Choose));
            tip = "Which columns decide which row comes first? Previous rows and running totals go by that.";
        }
        if (moving > 0) parts.Add(Note($"{Capital(Rows(moving))} would move"));
        if (functions.Count > 0 && suggested != null && model.ExampleOf(suggested) is { } example)
            tip += $"\n{example.Text} Is that right?";
        if (functions.Count > 0) parts.Add(Note($"{Join(functions)} {(functions.Count == 1 ? "depends" : "depend")} on it"));
        return new OrderStatus(parts, tip, functions.Count > 0, suggested);
    }

    private static OrderStatus Declared(GridModel model, TableOrder order, bool editing)
    {
        var parts = Show(order);
        parts.Add(Link("Change", OrderAction.Choose));
        string tip = $"The rows go by {order.Describe()}. " +
                     (order.LastFirst ? "Formulas still count upwards, so the row before is the one below." : "Previous rows and running totals follow that.");
        if (editing) return AskingForValidation(model, parts, tip);

        if (model.CountOutOfPlace(order) is var moving && moving > 0)
        {
            parts.Add(Note($"{Capital(Rows(moving))} out of place"));
            parts.Add(Link("Put in order", OrderAction.Arrange));
            return new OrderStatus(parts, tip);
        }
        if (model.OrderProblems() is { Count: > 0 } problems)
        {
            parts.Add(Note(problems[0].Text + (problems.Count > 1 ? $" (+{problems.Count - 1:N0})" : string.Empty)));
            parts.Add(Link("Show", OrderAction.GoTo));
            return new OrderStatus(parts, $"{problems[0].Text}, which leaves the order open. Correct it, or add a column to the order.",
                model.FunctionsGoingByRows().Count > 0, Row: problems[0].Row);
        }
        return AskingForValidation(model, parts, tip);
    }

    /// <summary>With the order settled, there is room for a question about what is in the table.</summary>
    private static OrderStatus AskingForValidation(GridModel model, List<OrderPart> parts, string tip)
    {
        if (model.SuggestValidation() is not { } asked) return new OrderStatus(parts, tip);
        parts.Add(Label(asked.Name + "?", apart: true));
        if (asked.Exceptions.Count > 0) parts.Add(Link("Not in " + RowNumbers(asked.Exceptions), OrderAction.GoToException));
        parts.Add(Link("Yes", OrderAction.AcceptValidation));
        parts.Add(Link("No", OrderAction.DeclineValidation));
        parts.Add(Link("Other", OrderAction.EditValidation));
        return new OrderStatus(parts, $"{tip}\nYes adds the validation {asked.Formula}. A red banner then shows whenever a row breaks it.",
            Validation: asked);
    }

    private static string RowNumbers(IReadOnlyList<int> rows) => rows.Count switch
    {
        1 => $"row {rows[0] + 1:N0}",
        2 => $"rows {rows[0] + 1:N0} and {rows[1] + 1:N0}",
        _ => $"rows {rows[0] + 1:N0}, {rows[1] + 1:N0} and {rows.Count - 2:N0} more"
    };

    /// <summary>The bar in plain text, with what can be clicked in brackets.</summary>
    public override string ToString() => (Urgent ? "! " : string.Empty) + string.Join(" ",
        Parts.Select(p => p.Kind == OrderPartKind.Link ? $"[{p.Text}]" : p.Kind == OrderPartKind.Note ? $"({p.Text})" : p.Arrow + p.Text));

    private static string Rows(int count) => count == 1 ? "one row" : $"{count:N0} rows";

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    private static string Join(IReadOnlyList<string> names) => names.Count switch
    {
        1 => names[0],
        <= 3 => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
        _ => $"{names[0]}, {names[1]} and {names.Count - 2} more"
    };
}
