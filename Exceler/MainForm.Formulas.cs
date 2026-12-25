namespace Exceler
{
    // The panel on the right: what it shows, and what its Add, Edit and Delete do for functions and validations.
    // (Values are in MainForm.Values.cs.)
    public partial class MainForm
    {
        private GridModel? LibraryModel =>
            CollectTables().FirstOrDefault(t => FunctionLibrary.IsLibrary(t.Name))?.Model;

        private void RefreshFormulasPanel()
        {
            var model = CurrentModel;
            if (model == null)
            {
                _formulasPanel.ShowContents(Array.Empty<ValueResult>(), Array.Empty<KnownFunction>(), Array.Empty<ValidationInfo>(),
                    Array.Empty<(string, string)>());
                return;
            }

            var report = model.GetValidationReport();
            var validations = model.ValidationDefinitions.Select(validation =>
            {
                var failure = report.Failures.FirstOrDefault(f => f.Name == validation.Key);
                string status = failure == null ? "Met"
                    : failure.CannotCheck ? "Can't check"
                    : failure.Rows.Count == 0 ? "Not met"
                    : failure.Rows.Count == 1 ? $"Row {failure.Rows[0] + 1}"
                    : $"{failure.Rows.Count:N0} rows";
                return new ValidationInfo(validation.Key, validation.Value, status, failure?.Describe());
            }).ToList();

            _formulasPanel.ShowContents(model.GetValueResults(), FunctionLibrary.Describe(model, LibraryModel), validations,
                model.External?.Describe() ?? Array.Empty<(string, string)>());
        }

        private void AddFromPanel(FormulaKind kind)
        {
            switch (kind)
            {
                case FormulaKind.Values: AddValue(); break;
                case FormulaKind.Functions: AddFunction(); break;
                case FormulaKind.Validations: AddValidation(); break;
                case FormulaKind.External: PromptExternalSource(); break;
            }
        }

        private void EditFromPanel(PanelItem item)
        {
            switch (item.Kind)
            {
                case FormulaKind.Values: EditValue(item.Name); break;
                case FormulaKind.Functions: EditFunction(item); break;
                case FormulaKind.Validations: EditValidation(item.Name); break;
                case FormulaKind.External: PromptExternalSource(); break;
            }
        }

        private void DeleteFromPanel(PanelItem item)
        {
            switch (item.Kind)
            {
                case FormulaKind.Values: DeleteValue(item.Name); break;
                case FormulaKind.Functions: DeleteFunction(item); break;
                case FormulaKind.Validations: DeleteValidation(item.Name); break;
                case FormulaKind.External: DeleteExternalSource(); break;
            }
        }

        // ── functions ───────────────────────────────────────────────────

        private void AddFunction()
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;
            PromptForFunction(model, "Add Function", new Definition(string.Empty, string.Empty, false), existing: null);
        }

        private void EditFunction(PanelItem item)
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;
            var source = item.Shared
                ? LibraryModel is { } library ? FunctionLibrary.Read(library) : Array.Empty<KeyValuePair<string, string>>()
                : model.FunctionDefinitions;
            var entry = source.FirstOrDefault(d => d.Key == item.Name);
            if (entry.Key == null) return;
            PromptForFunction(model, "Edit Function", new Definition(entry.Key, entry.Value, item.Shared), existing: item);
        }

        private void PromptForFunction(GridModel model, string title, Definition start, PanelItem? existing)
        {
            var answer = DefinitionDialog.ShowPrompt(this, FormulaKind.Functions, title, start, entered =>
            {
                var library = LibraryModel;
                if (entered.Shared && library != null && !FunctionLibrary.CanHold(library))
                    return $"The {FunctionLibrary.TableName} table needs columns called {FunctionLibrary.NameColumn} " +
                        $"and {FunctionLibrary.DefinitionColumn}.";

                var shared = library == null ? Array.Empty<KeyValuePair<string, string>>() : FunctionLibrary.Read(library);
                // A shared function can only call shared ones. A table's own can call both, and may reuse a shared
                // name, which it then stands in for.
                var others = entered.Shared ? shared : model.FunctionDefinitions.Concat(shared.Where(d =>
                    !string.Equals(d.Key, entered.Name, StringComparison.OrdinalIgnoreCase)));
                string? replaced = existing != null && existing.Shared == entered.Shared ? existing.Name : null;
                return GridModel.CheckFunction(entered.Name, entered.Formula, others, replaced);
            }, model.EffectiveFunctionDefinitions);
            if (answer == null) return;

            if (existing != null && !string.Equals(existing.Name, answer.Name, StringComparison.OrdinalIgnoreCase)
                && !ConfirmLosingCalls(model, existing, "Rename function",
                    $"Rename \"{existing.Name}\" to \"{answer.Name}\"?")) return;

            bool moving = existing != null && existing.Shared != answer.Shared;
            string? over = existing != null && !moving ? existing.Name : null;

            bool newLibrary = answer.Shared && LibraryModel == null;
            RunReversibly($"{(existing == null ? "add" : "edit")} function \"{existing?.Name ?? answer.Name}\"", () =>
            {
                if (moving) RemoveFunctionFrom(model, existing!);
                if (answer.Shared)
                    FunctionLibrary.Define(LibraryModel ?? CreateLibrary(), answer.Name, answer.Formula, over);
                else
                    model.DefineFunction(answer.Name, answer.Formula, over);
            });
            if (newLibrary) _hint.Text = $"Added a {FunctionLibrary.TableName} table to hold functions for all tables.";
            _formulasPanel.Select(new PanelItem(FormulaKind.Functions, answer.Name, answer.Shared));
        }

        private void DeleteFunction(PanelItem item)
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;
            string where = item.Shared ? "all tables" : "this table";
            if (!ConfirmLosingCalls(model, item, "Delete function", $"Delete the function \"{item.Name}\" from {where}?",
                    always: true)) return;

            RunReversibly($"delete function \"{item.Name}\"", () => RemoveFunctionFrom(model, item));
        }

        private void RemoveFunctionFrom(GridModel model, PanelItem item)
        {
            if (!item.Shared) model.RemoveFunction(item.Name);
            else if (LibraryModel is { } library) FunctionLibrary.Remove(library, item.Name);
        }

        /// <summary>
        /// Asks before a function's name goes away while formulas call it. With <paramref name="always"/>, asks even when
        /// none does.
        /// </summary>
        private bool ConfirmLosingCalls(GridModel model, PanelItem function, string title, string question, bool always = false)
        {
            bool Own(GridModel table) => table.FunctionDefinitions.Any(d =>
                string.Equals(d.Key, function.Name, StringComparison.OrdinalIgnoreCase));

            // A shared function is called from any table that has none of its own by that name. A table's own that
            // stands in for a shared one leaves the calls working when it goes.
            int calls = function.Shared
                ? CollectTables().Where(t => !Own(t.Model)).Sum(t => t.Model.CountCallsTo(function.Name))
                : LibraryModel is { } library && FunctionLibrary.Read(library).Any(d =>
                    string.Equals(d.Key, function.Name, StringComparison.OrdinalIgnoreCase))
                    ? 0
                    : model.CountCallsTo(function.Name);
            if (calls == 0 && !always) return true;

            if (calls > 0)
                question += calls == 1
                    ? "\n\n1 formula calls it and will show #NAME? until it is fixed."
                    : $"\n\n{calls:N0} formulas call it and will show #NAME? until they are fixed.";
            return MessageBox.Show(this, question, title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private GridModel CreateLibrary()
        {
            var library = FunctionLibrary.CreateTable();
            AttachModel(library);
            _tableTabs.AddTab(FunctionLibrary.TableName, library, select: false);
            RefreshLibrary(); // names the table
            return library;
        }


        // ── validations ───────────────────────────────────────────────────────

        private void AddValidation()
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;
            PromptForValidation(model, "Add Validation", string.Empty, string.Empty, existing: null);
        }

        private void EditValidation(string name)
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;
            var entry = model.ValidationDefinitions.FirstOrDefault(v => v.Key == name);
            if (entry.Key == null) return;
            PromptForValidation(model, "Edit Validation", entry.Key, entry.Value, existing: entry.Key);
        }

        private void PromptForValidation(GridModel model, string title, string name, string formula, string? existing)
        {
            var answer = DefinitionDialog.ShowPrompt(this, FormulaKind.Validations, title, new Definition(name, formula, false),
                entered => model.CheckValidation(entered.Name, entered.Formula, existing), model.EffectiveFunctionDefinitions);
            if (answer == null) return;

            RunReversibly($"{(existing == null ? "add" : "edit")} validation \"{existing ?? answer.Name}\"",
                () => model.DefineValidation(answer.Name, answer.Formula, existing));
            _formulasPanel.Select(new PanelItem(FormulaKind.Validations, answer.Name));
        }

        private void SuggestValidations()
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;
            var tables = CollectTables();
            using var dialog = new SuggestValidationsDialog(tables, tables.First(t => t.Model == model).Name);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            var chosen = dialog.Chosen;
            if (chosen.Count == 0) return;
            RunReversibly("add validations", () =>
            {
                foreach (var validation in chosen)
                    model.DefineValidation(validation.Name, validation.Formula);
            });
            _formulasPanel.Select(new PanelItem(FormulaKind.Validations, chosen[0].Name));
        }

        private void DeleteValidation(string name)        {
            if (!TryCommitAndGetActiveModel(out var model)) return;
            if (MessageBox.Show(this, $"Delete the validation \"{name}\"?", "Delete validation", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            RunReversibly($"delete validation \"{name}\"", () => model.RemoveValidation(name));
        }
    }
}
