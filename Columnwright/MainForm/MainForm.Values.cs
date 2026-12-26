namespace Columnwright
{
    // What the panel's Values tab asks for, and "Total this column".
    public partial class MainForm
    {
        private void AddValue()
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;
            PromptForValue(model, "Add Value", string.Empty, string.Empty, existing: null);
        }

        private void EditValue(string name)
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;
            var entry = model.ValueDefinitions.FirstOrDefault(v => v.Key == name);
            if (entry.Key == null) return;
            PromptForValue(model, "Edit Value", entry.Key, entry.Value, existing: entry.Key);
        }

        private void PromptForValue(GridModel model, string title, string name, string formula, string? existing)
        {
            var answer = DefinitionDialog.ShowPrompt(this, FormulaKind.Values, title, new Definition(name, formula, false), entered =>
            {
                var (n, f, _) = entered;
                // A value that already clashes with a column can still have its formula edited.
                if (n != existing && model.CheckValueName(n, existing) is { } problem) return problem;
                if (f.Length == 0) return "The formula cannot be empty.";
                return FormulaParser.ParseCell(f.StartsWith('=') ? f : "=" + f).Error;
            }, model.EffectiveFunctionDefinitions);
            if (answer is not { } value) return;

            RunReversibly($"{(existing == null ? "add" : "edit")} value \"{existing ?? value.Name}\"",
                () => model.DefineValue(value.Name, value.Formula, existing));
            _formulasPanel.Select(new PanelItem(FormulaKind.Values, value.Name));
        }

        private void DeleteValue(string name)
        {
            if (!TryCommitAndGetActiveModel(out var model) || !model.HasValue(name)) return;

            int uses = model.CountReferencesToValue(name);
            string message = $"Delete the value \"{name}\"?";
            if (uses > 0)
                message += uses == 1
                    ? "\n\n1 formula uses it and will show #NAME? until it is fixed."
                    : $"\n\n{uses:N0} formulas use it and will show #NAME? until they are fixed.";
            if (MessageBox.Show(this, message, "Delete value", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            RunReversibly($"delete value \"{name}\"", () => model.RemoveValue(name));
        }

        /// <summary>Adds "Total column = COLUMN_SUM(column)" and shows it.</summary>
        private void TotalColumn(int columnIndex)
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;
            if (columnIndex < 0 || columnIndex >= model.ColumnCount) return;

            string column = model.Columns[columnIndex].Header;
            string formula = $"COLUMN_SUM({FormulaSyntax.QuoteColumnName(column)})";

            string name = model.ValueDefinitions.FirstOrDefault(v => v.Value == formula).Key;
            if (name == null)
            {
                name = $"Total {column.ReplaceLineEndings(" ")}";
                for (int i = 2; model.CheckValueName(name, null) != null; i++)
                    name = $"Total {column.ReplaceLineEndings(" ")} {i}";
                RunReversibly($"add value \"{name}\"", () => model.DefineValue(name, formula));
            }

            _formulasPanel.Expanded = true;
            RefreshFormulasPanel();
            _formulasPanel.Select(new PanelItem(FormulaKind.Values, name));
        }
    }
}
