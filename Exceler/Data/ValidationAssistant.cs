using System.Data.SQLite;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Exceler;

/// <summary>A suggested validation and how it fares against the table as it is.</summary>
/// <param name="Error">Why it can't be used; null if it can.</param>
/// <param name="FailingRows">The rows that break it, counted from 0.</param>
/// <param name="TableFails">True when it is about the table as a whole and is not met.</param>
internal sealed record ValidationProposal(string Name, string Formula, string Reason, string? Error,
    IReadOnlyList<int> FailingRows, bool TableFails);

/// <summary>
/// A conversation with the service about validations for one table. Every suggestion is checked here, on this
/// machine; validations that can't work are sent back to be mended without troubling the user. No cell values are sent unless
/// asked for, and of the checks only the service's own mistakes are.
/// </summary>
internal sealed class ValidationAssistant
{
    private const int Repairs = 2;
    private const int SampleCount = 5;
    private const int SampleLength = 40;

    private const string Task =
        "You suggest validations for a table in Exceler. A validation is a formula that is true (non-zero) for good data. " +
        "A row validation is checked on every row; one using columns only inside COLUMN_* or ROW_COUNT is checked once. " +
        "Suggest validations that follow from what the columns mean, not ones that only describe the values seen so far. " +
        "Don't repeat existing validations, don't use SQL(), and allow blanks where a value may not be known yet. " +
        "Columns marked (calculated) are worked out by formulas: suggest no validation that uses one. " +
        "Reply with only JSON: {\"validations\":[{\"name\":\"what to tell the user when it fails\",\"formula\":\"...\"," +
        "\"reason\":\"why\"}],\"note\":\"a short question or comment, or empty\"}. " +
        "Every reply holds the whole current list of suggestions.";

    private readonly SqlAssistantSettings? _settings;
    private readonly HttpClient? _client;
    private readonly GridModel _original;
    private readonly GridModel _trial; // a copy to try validations on
    private readonly IReadOnlyList<TableEntry> _tables;
    private readonly string _tableName;
    private readonly bool _probed;
    private List<JsonObject> _history = new();
    private string? _copied; // the request last made into a prompt

    public ValidationAssistant(SqlAssistantSettings? settings, IReadOnlyList<TableEntry> tables, string tableName,
        HttpClient? client = null)
    {
        _settings = settings;
        _client = client;
        _tables = tables;
        _tableName = tableName;

        var copies = AiEdits.Copy(tables);
        try
        {
            SqlExecution.Run(copies);
        }
        catch (SQLiteException)
        {
            // Columns filled by queries stay unanswered; validations on them will show as failing.
        }
        _original = tables.First(t => t.Name == tableName).Model;
        _trial = copies.First(t => t.Name == tableName).Model;

        // Validations are only run on rows with something in them, so an empty table gets one, to find unknown names.
        int id = _trial.IdColumn;
        bool Blank(int r) => Enumerable.Range(0, _trial.ColumnCount)
            .All(c => c == id || string.IsNullOrWhiteSpace(_trial.GetSource(r, c)));
        if (Enumerable.Range(0, _trial.RowCount).All(Blank))
        {
            var row = Enumerable.Range(0, _trial.ColumnCount).Select(c => c == id ? "" : "0").ToArray();
            _trial.AddRow(row);
            _probed = true;
        }
    }

    public IReadOnlyList<ValidationProposal> Proposals { get; private set; } = Array.Empty<ValidationProposal>();

    /// <summary>The AI's question or comment.</summary>
    public string Note { get; private set; } = string.Empty;

    /// <summary>Asks for a first list. Returns why it failed, or null. Cancelling throws.</summary>
    public System.Threading.Tasks.Task<string?> SuggestAsync(string hint, bool includeSamples, CancellationToken cancel)
    {
        _history = new List<JsonObject> { SqlAssistant.Message("system", Instructions()) };
        return ExchangeAsync(Request(hint, includeSamples), cancel);
    }

    /// <summary>The same first request as one text, to paste into the user's own assistant.</summary>
    public string Prompt(string hint, bool includeSamples)
    {
        _copied = Request(hint, includeSamples);
        return (Instructions() + "\n\n" + _copied).ReplaceLineEndings("\r\n");
    }

    /// <summary>
    /// Takes the reply of the user's own assistant, checking its validations as the AI's are. Returns why it can't, or null.
    /// </summary>
    public string? Accept(string reply)
    {
        if (reply.Contains(Task, StringComparison.Ordinal))
            return "That is the prompt. Copy your assistant's reply, then choose Paste Reply.";
        if (Parse(reply) is not { } parsed) return "The clipboard doesn't hold a reply with validations in it.";

        Proposals = Check(parsed.Validations);
        Note = parsed.Note;
        _history = new List<JsonObject>
        {
            SqlAssistant.Message("system", Instructions()),
            SqlAssistant.Message("user", _copied ?? Describe(includeSamples: false)),
            SqlAssistant.Message("assistant", reply)
        };
        return null;
    }

    private static string Instructions() => Task + "\n\n" + AiGuide.FormulaReference();

    private string Request(string hint, bool includeSamples)
    {
        string request = Describe(includeSamples);
        return hint.Trim().Length > 0 ? request + "\nFROM THE USER: " + hint.Trim() : request;
    }

    /// <summary>Passes on what the user says, about one validation or in general.</summary>
    public System.Threading.Tasks.Task<string?> ReviseAsync(string comment, string? about, CancellationToken cancel) =>
        ExchangeAsync(about == null ? comment.Trim() : $"About the validation \"{about}\": {comment.Trim()}", cancel);

    private async System.Threading.Tasks.Task<string?> ExchangeAsync(string request, CancellationToken cancel)
    {
        if (_settings == null) return "No AI service is set up.";

        // Kept apart until it succeeds, so that a failure or cancelling leaves the conversation as it was.
        var history = new List<JsonObject>(_history) { SqlAssistant.Message("user", request) };
        List<ValidationProposal> proposals;
        string note;

        for (int attempt = 0; ; attempt++)
        {
            var messages = new JsonArray(history.Select(m => (JsonNode)m.DeepClone()).ToArray());
            var (reply, error) = await SqlAssistant.ChatAsync(_settings, messages, cancel, _client);
            if (reply == null) return error;
            if (Parse(reply) is not { } parsed) return "The AI's answer was not a list of validations.";

            history.Add(SqlAssistant.Message("assistant", reply));
            note = parsed.Note;
            proposals = Check(parsed.Validations);

            var broken = proposals.Where(p => p.Error != null).ToList();
            if (broken.Count == 0 || attempt == Repairs) break;
            history.Add(SqlAssistant.Message("user", "These validations can't be used. Correct or drop them, and send the whole list.\n" +
                string.Join("\n", broken.Select(p => $"- \"{p.Name}\": {p.Error}"))));
        }

        _history = history;
        Proposals = proposals;
        Note = note;
        return null;
    }

    private static (List<(string Name, string Formula, string Reason)> Validations, string Note)? Parse(string reply)
    {
        int start = reply.IndexOf('{'), end = reply.LastIndexOf('}');
        if (start < 0 || end < start) return null;
        try
        {
            var json = JsonNode.Parse(reply[start..(end + 1)])!;
            static string Text(JsonNode? node) => node?.GetValue<string>().ReplaceLineEndings(" ").Trim() ?? string.Empty;

            var validations = json["validations"]!.AsArray()
                .Select(r => (Text(r!["name"]), Text(r["formula"]), Text(r["reason"])))
                .ToList();
            return (validations, Text(json["note"]));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NullReferenceException
                                       or FormatException or ArgumentException)
        {
            return null;
        }
    }

    private List<ValidationProposal> Check(List<(string Name, string Formula, string Reason)> validations)
    {
        validations = validations.Where(r => !UsesCalculated(r.Name, r.Formula)).ToList();

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var errors = validations.Select(r =>
            !names.Add(r.Name) ? "Two validations have this name."
            : Regex.IsMatch(r.Formula, @"\bSQL\s*\(", RegexOptions.IgnoreCase) ? "Validations can't use SQL()."
            : _original.CheckValidation(r.Name, r.Formula, existing: null)).ToList();

        _trial.SetValidationDefinitions(validations.Where((_, i) => errors[i] == null)
            .Select(r => new KeyValuePair<string, string>(r.Name, r.Formula)));
        var failures = _trial.GetValidationReport().Failures.ToDictionary(f => f.Name);

        return validations.Select((r, i) =>
        {
            var failure = errors[i] == null ? failures.GetValueOrDefault(r.Name) : null;
            string? error = errors[i] ?? (failure is { CannotCheck: true } ? failure.Problem : null);
            bool fails = error == null && failure != null && !_probed;
            return new ValidationProposal(r.Name, r.Formula, r.Reason, error,
                fails ? failure!.Rows : Array.Empty<int>(), fails && failure!.Rows.Count == 0);
        }).ToList();
    }

    /// <summary>A column with a formula of its own, or whose filled cells are all formulas.</summary>
    private bool IsCalculated(int column)
    {
        if (_original.Columns[column].Formula != null) return true;
        var filled = Enumerable.Range(0, _original.RowCount)
            .Select(r => _original.GetSource(r, column))
            .Where(s => s.Length > 0).ToList();
        return filled.Count > 0 && filled.All(FormulaSyntax.IsFormula);
    }

    private bool UsesCalculated(string name, string formula)
    {
        _trial.SetValidationDefinitions(new[] { new KeyValuePair<string, string>(name, formula) });
        return Enumerable.Range(0, _trial.ColumnCount)
            .Any(c => IsCalculated(c) && _trial.CountValidationsReferencing(c) > 0);
    }

    /// <summary>The table as the AI is told of it: names, settings and formulas; values only when asked.</summary>
    internal string Describe(bool includeSamples)
    {
        var text = new StringBuilder($"TABLE {_tableName}\nCOLUMNS\n");
        int id = _original.IdColumn;
        for (int c = 0; c < _original.ColumnCount; c++)
        {
            if (c == id) continue;
            var column = _original.Columns[c];
            text.Append("- ").Append(column.Header);
            if (IsCalculated(c)) text.Append(" (calculated)");
            if (GridTomlSerializer.HasSettings(column)) text.Append(' ').Append(GridTomlSerializer.SerializeColumnSettings(column));
            if (includeSamples)
            {
                var samples = Enumerable.Range(0, _original.RowCount)
                    .Select(r => _original.GetCell(r, c).ReplaceLineEndings(" ").Trim())
                    .Where(v => v.Length > 0).Distinct().Take(SampleCount)
                    .Select(v => v.Length > SampleLength ? v[..SampleLength] + "..." : v).ToList();
                if (samples.Count > 0) text.Append("  e.g. ").AppendJoin(" | ", samples);
            }
            text.Append('\n');
        }

        void Section(string title, IEnumerable<KeyValuePair<string, string>> definitions)
        {
            var list = definitions.ToList();
            if (list.Count == 0) return;
            text.Append(title).Append('\n');
            foreach (var (name, formula) in list) text.Append("- ").Append(name).Append(" = ").Append(formula).Append('\n');
        }
        Section("CUSTOM FUNCTIONS", _original.EffectiveFunctionDefinitions);
        Section("VALUES", _original.ValueDefinitions);
        Section("EXISTING VALIDATIONS", _original.ValidationDefinitions);

        foreach (var (name, model) in _tables.Where(t => t.Name != _tableName))
            text.Append("OTHER TABLE ").Append(name).Append(": ")
                .AppendJoin(", ", model.Columns.Select(c => c.Header)).Append('\n');
        return text.ToString();
    }
}
