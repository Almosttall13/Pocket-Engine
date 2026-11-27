using PocketEngine.App.Presentation;

namespace PocketEngine.Client;

/// <summary>Edits a response to one viewer-visible choice. The session host submits it to engine admission.</summary>
internal sealed class ChoiceEditor : UserControl
{
    private readonly ChoicePresentation _choice;
    private Func<ChoiceAnswer?> _read = () => null;
    private Control? _firstInput;
    private Action? _clear;
    private Action<ChoiceAnswer>? _restore;
    private bool _restoring;
    private readonly Label _validation = DecisionPanel.FieldMarker("ChoiceValidation", "Choice answer validation");
    public void ShowFieldFeedback(string message)
    {
        _validation.Text = message;
        _validation.AccessibleDescription = message;
        _validation.Visible = message.Length > 0;
    }
    public void LoadDraft(ChoiceAnswer response)
    {
        if (response.ContextId != _choice.ContextId) return;
        _restoring = true;
        try { _restore?.Invoke(response); }
        finally { _restoring = false; }
    }
    private readonly Dictionary<string, Action> _cardInputs = new(StringComparer.Ordinal);
    private Func<string, bool>? _pickSingleCard;
    private CardChoiceTray? _tray;

    public event EventHandler? ResponseChanged;
    public ChoiceAnswer? ReadResponse() => _read();

    public bool FocusInput() => _tray?.FocusFirst() == true
        || (_firstInput is ChoiceAmount amount ? amount.FocusInput() : _firstInput?.Focus() == true);

    public bool PickCard(string instanceId) => _tray?.PickCard(instanceId) == true || _pickSingleCard?.Invoke(instanceId) == true;
    public bool CanDragCard(string instanceId) => _tray?.CanPick(instanceId) == true;
    public bool IsInTray(string instanceId) => _tray?.IsSelected(instanceId) == true;
    public bool UsesCardTray => _tray != null;

    public void ClearDraft(bool focus = true)
    {
        if (_clear == null) return;
        _clear();
        // Reset is explicit input even when the controls were already empty after model cancellation.
        NotifyChanged();
        if (focus) FocusInput();
    }

    public bool FocusCard(string instanceId)
    {
        if (!_cardInputs.TryGetValue(instanceId, out var focus)) return false;
        focus();
        return true;
    }

    public ChoiceEditor(ChoicePresentation choice, ICardArtwork? artwork = null, Func<IDataObject?, string?>? readDrag = null)
    {
        _choice = choice;
        Name = "ChoiceEditor";
        Dock = DockStyle.Fill;
        if (!Enum.IsDefined(choice.Kind) || string.IsNullOrWhiteSpace(choice.ContextId)
            || choice.MinCount < 0 || choice.MaxCount < choice.MinCount || choice.Options.IsDefault || choice.Candidates.IsDefault
            || choice.Allocation is { Total: < 0 } or { PerTargetMax: < 0 }
            || choice.Options.Any(option => option == null || string.IsNullOrWhiteSpace(option.Id))
            || choice.Options.Select(option => option.Id).Distinct(StringComparer.Ordinal).Count() != choice.Options.Length
            || choice.Candidates.Any(candidate => candidate == null || string.IsNullOrWhiteSpace(candidate.Id) || candidate.Limit < 0)
            || choice.Candidates.Select(candidate => candidate.Id).Distinct(StringComparer.Ordinal).Count() != choice.Candidates.Length)
        {
            Controls.Add(new Label { Text = "The engine supplied an unsupported or malformed decision. You can still inspect the match.", AutoSize = true });
            return;
        }
        switch (choice.Kind)
        {
            case ChoiceKindView.Select when !choice.Candidates.IsEmpty && choice.Candidates.All(candidate => candidate.Limit == 1
                && candidate.IsCardSelection):
                BuildCardTray(artwork, readDrag);
                break;
            case ChoiceKindView.Select when choice.MaxCount == 1 && !choice.Candidates.IsEmpty
                && choice.Candidates.All(candidate => candidate.Limit == 1):
                BuildSingleSelection();
                break;
            case ChoiceKindView.Select when !choice.Candidates.IsEmpty || choice.Options.IsEmpty:
                BuildCounts(null);
                break;
            case ChoiceKindView.Distribute when choice.Allocation is { } allocation
                && (!choice.Candidates.IsEmpty || choice.Options.IsEmpty):
                BuildCounts(allocation);
                break;
            case ChoiceKindView.Instance:
                BuildOptions(single: choice.MaxCount == 1);
                break;
            case ChoiceKindView.Attack:
            case ChoiceKindView.Mode:
            case ChoiceKindView.Confirm:
            case ChoiceKindView.EnergyType:
                BuildOptions(single: true);
                break;
            case ChoiceKindView.Order:
                BuildOrder();
                break;
            default:
                Controls.Add(new Label { Text = "The engine did not supply the data for this decision.", Dock = DockStyle.Top, AutoSize = true });
                break;
        }
    }

    private sealed record Option(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    private void BuildCardTray(ICardArtwork? artwork, Func<IDataObject?, string?>? readDrag)
    {
        var tray = _tray = new CardChoiceTray(_choice, artwork, readDrag);
        _read = () =>
        {
            var picks = tray.Selected.Select(candidate => new ChoiceQuantity(candidate.Id)).ToArray();
            return ChoiceAnswer.ForSelected(_choice.ContextId, picks);
        };
        _clear = tray.Clear;
        _restore = response =>
        {
            tray.Clear();
            foreach (var pick in response.Selected ?? [])
                if (_choice.Candidates.FirstOrDefault(candidate => candidate.Id == pick.Id)?.CardId is { } card) tray.PickCard(card);
        };
        tray.Changed += NotifyChanged;
        string instruction = readDrag == null ? "Click a card to choose it." : "Click a card or drag it from your hand.";
        ShowEditor(tray, $"{BoundsText(_choice.MinCount, _choice.MaxCount)} {instruction}",
            showShortcuts: false, showReset: false);
    }

    private void BuildSingleSelection()
    {
        var list = NewList();
        int offset = _choice.MinCount == 0 ? 1 : 0;
        if (offset != 0) list.Items.Add("Choose none");
        list.Items.AddRange(_choice.Candidates.Select(candidate => candidate.Label).ToArray());
        _firstInput = list;
        _clear = list.ClearSelected;
        _restore = response =>
        {
            var id = response.Selected?.FirstOrDefault().Id;
            list.SelectedIndex = id == null ? offset == 1 ? 0 : -1 : _choice.Candidates.ToList().FindIndex(candidate => candidate.Id == id) + offset;
        };
        _read = () => list.SelectedIndex < 0 ? null : ChoiceAnswer.ForSelected(_choice.ContextId,
            list.SelectedIndex < offset ? [] : [new ChoiceQuantity(_choice.Candidates[list.SelectedIndex - offset].Id)]);
        _pickSingleCard = id =>
        {
            for (int index = 0; index < _choice.Candidates.Length; index++)
            {
                if (_choice.Candidates[index].CardId != id) continue;
                list.SelectedIndex = index + offset;
                return true;
            }
            return false;
        };
        foreach (var candidate in _choice.Candidates)
            if (candidate.CardId is { } id)
                _cardInputs.TryAdd(id, () =>
                {
                    PickCard(id);
                    list.Focus();
                });
        list.SelectedIndexChanged += (_, _) => NotifyChanged();
        ShowEditor(list, offset == 0 ? "Choose one option." : "Choose one option or choose none to skip.");
    }

    private void BuildOptions(bool single)
    {
        var options = _choice.Options.Select(option => new Option(option.Id, option.Label)).ToArray();
        if (single)
        {
            var list = NewList();
            if (_choice.MinCount == 0 && _choice.Kind != ChoiceKindView.EnergyType)
                list.Items.Add(new Option("", "Choose none"));
            MapOptions(list, list.Items.Count);
            list.Items.AddRange(options);
            _read = () => list.SelectedItem switch
            {
                Option { Id: "" } => ChoiceAnswer.ForInstances(_choice.ContextId, Array.Empty<string>()),
                Option option when _choice.Kind == ChoiceKindView.EnergyType => ChoiceAnswer.ForEnergyType(_choice.ContextId, option.Id),
                Option option => ChoiceAnswer.ForInstance(_choice.ContextId, option.Id),
                _ => null,
            };
            _firstInput = list;
            _clear = list.ClearSelected;
            _restore = response =>
            {
                string? id = _choice.Kind == ChoiceKindView.EnergyType ? response.EnergyOptionId : response.InstanceIds?.FirstOrDefault();
                list.SelectedIndex = list.Items.Cast<Option>().ToList().FindIndex(option => option.Id == (id ?? ""));
            };
            list.SelectedIndexChanged += (_, _) => NotifyChanged();
            string instruction = _choice.MinCount == 0 && _choice.Kind != ChoiceKindView.EnergyType
                ? "Choose one option or choose none to skip."
                : _choice.Kind switch
                {
                    ChoiceKindView.Attack => "Choose the attack to use.",
                    ChoiceKindView.EnergyType => "Choose an Energy type.",
                    ChoiceKindView.Confirm => "Choose Yes to accept or No to decline.",
                    _ => "Choose one option.",
                };
            ShowEditor(list, instruction);
        }
        else
        {
            var list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, HorizontalScrollbar = true, IntegralHeight = false };
            list.Items.AddRange(options);
            MapOptions(list, 0);
            var selected = new HashSet<Option>();
            _restore = response =>
            {
                for (int index = 0; index < options.Length; index++) list.SetItemChecked(index, response.InstanceIds?.Contains(options[index].Id) == true);
            };
            var total = TotalLabel();
            _read = () => ChoiceAnswer.ForInstances(_choice.ContextId, options.Where(selected.Contains).Select(item => item.Id).ToArray());
            _firstInput = options.Length > 0 ? list : null;
            if (options.Length > 0)
                _clear = () =>
                {
                    for (int index = 0; index < options.Length; index++) list.SetItemChecked(index, false);
                };
            total.Text = SelectionProgress(0, _choice.MinCount, _choice.MaxCount);
            // ItemCheck fires before CheckedItems reflects the change.
            list.ItemCheck += (_, change) =>
            {
                if (change.NewValue == CheckState.Checked) selected.Add(options[change.Index]);
                else selected.Remove(options[change.Index]);
                total.Text = SelectionProgress(selected.Count, _choice.MinCount, _choice.MaxCount);
                NotifyChanged();
            };
            ShowEditor(list, $"{BoundsText(_choice.MinCount, _choice.MaxCount)} Press Space to check or uncheck.", total);
        }
    }

    private void BuildCounts(AllocationView? allocation)
    {
        var rows = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1 };
        rows.SuspendLayout();
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var inputs = new List<(string Id, ChoiceAmount Count)>();
        var total = TotalLabel();
        int min = allocation == null ? _choice.MinCount : allocation.Exact ? allocation.Total : 0;
        int max = allocation?.Total ?? _choice.MaxCount;
        foreach (var candidate in _choice.Candidates)
        {
            string name = candidate.Label;
            int maximum = candidate.Limit;
            bool showLimit = allocation != null || maximum > 1;
            string target = showLimit ? $"{name} (up to {maximum})" : name;
            var input = new ChoiceAmount(target, maximum);
            rows.Controls.Add(new Label { Text = target, AutoSize = true, Dock = DockStyle.Fill }, 0, inputs.Count * 2);
            rows.Controls.Add(input, 0, inputs.Count * 2 + 1);
            inputs.Add((candidate.Id, input));
            _firstInput ??= input;
            if (candidate.CardId is { } cardId) _cardInputs.TryAdd(cardId, () => input.FocusInput());
            input.ValueChanged += UpdateDraft;
        }
        rows.ResumeLayout(performLayout: false);
        scroll.Controls.Add(rows);

        _restore = draft =>
        {
            var picks = allocation == null ? draft.Selected : draft.Allocations;
            foreach (var (id, input) in inputs) input.ShowValue(picks?.Where(pick => pick.Id == id).Sum(pick => pick.Count) ?? 0);
        };
        ChoiceAnswer? response = null;
        _read = () => response;
        if (inputs.Count > 0)
            _clear = () =>
            {
                foreach (var (_, input) in inputs)
                {
                    input.Clear();
                }
                UpdateDraft();
            };
        string instruction = allocation == null
            ? BoundsText(min, max)
            : $"Allocate {(allocation.Exact ? "exactly" : "up to")} {allocation.Total} unit(s). Use + or − beside each target."
                + (allocation.DistinctTypes ? " Use each Energy type once." : "");
        ShowEditor(scroll, instruction, total);
        UpdateDraft();

        void UpdateDraft()
        {
            var picks = new List<ChoiceQuantity>();
            long count = 0;
            foreach (var (id, input) in inputs)
            {
                int amount = input.Value;
                count += amount;
                if (amount > 0) picks.Add(new ChoiceQuantity(id, amount));
            }
            response = allocation == null ? ChoiceAnswer.ForSelected(_choice.ContextId, picks) : ChoiceAnswer.ForAllocations(_choice.ContextId, picks);
            total.Text = allocation == null ? SelectionProgress(count, min, max) : AllocationProgress(count, allocation.Total, allocation.Exact);
            NotifyChanged();
        }
    }

    private void BuildOrder()
    {
        var list = NewList();
        list.Items.AddRange(_choice.Options.Select(option => new Option(option.Id, option.Label)).ToArray());
        foreach (var option in _choice.Options)
            if (option.CardId is { } cardId)
                _cardInputs.TryAdd(cardId, () =>
                {
                    list.SelectedIndex = list.Items.Cast<Option>().ToList().FindIndex(item => item.Id == option.Id);
                    list.Focus();
                });
        var up = new Button { Text = "Move up", AutoSize = true };
        var down = new Button { Text = "Move down", AutoSize = true };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        buttons.Controls.AddRange([up, down]);
        up.Click += (_, _) => Move(-1);
        down.Click += (_, _) => Move(1);
        list.KeyDown += (_, e) =>
        {
            if (!e.Control || e.KeyCode is not (Keys.Up or Keys.Down)) return;
            e.SuppressKeyPress = true;
            Move(e.KeyCode == Keys.Up ? -1 : 1);
        };
        _firstInput = _choice.Options.Length > 0 ? list : null;
        if (_firstInput != null)
            _clear = () =>
            {
                list.Items.Clear();
                list.Items.AddRange(_choice.Options.Select(option => new Option(option.Id, option.Label)).ToArray());
                list.SelectedIndex = 0;
                NotifyChanged();
            };
        _read = () => ChoiceAnswer.ForInstances(_choice.ContextId, list.Items.Cast<Option>().Select(item => item.Id).ToArray());
        _restore = response =>
        {
            if (response.InstanceIds is not { } ids || ids.Length != _choice.Options.Length) return;
            var ordered = ids.Select(id => _choice.Options.FirstOrDefault(option => option.Id == id)).ToArray();
            if (ordered.Any(option => option == null)) return;
            list.Items.Clear();
            list.Items.AddRange(ordered.Select(option => new Option(option!.Id, option.Label)).ToArray());
        };
        ShowEditor(list, $"Arrange every item ({_choice.Options.Length}). The first item is on top. Ctrl+↑/↓ moves an item.", buttons);
        list.SelectedIndexChanged += (_, _) => UpdateButtons();
        if (list.Items.Count > 0) list.SelectedIndex = 0;
        UpdateButtons();

        void UpdateButtons()
        {
            up.Enabled = list.SelectedIndex > 0;
            down.Enabled = list.SelectedIndex >= 0 && list.SelectedIndex < list.Items.Count - 1;
        }

        void Move(int offset)
        {
            int from = list.SelectedIndex;
            int to = from + offset;
            if (from < 0 || to < 0 || to >= list.Items.Count) return;
            var item = list.Items[from];
            list.Items.RemoveAt(from);
            list.Items.Insert(to, item);
            list.SelectedIndex = to;
            list.Focus();
            NotifyChanged();
        }
    }

    private void MapOptions(ListBox list, int offset)
    {
        for (int index = 0; index < _choice.Options.Length; index++)
        {
            if (_choice.Options[index].CardId is not { } id) continue;
            int row = index + offset;
            _cardInputs.TryAdd(id, () =>
            {
                list.SelectedIndex = row;
                list.Focus();
            });
        }
    }

    private void ShowEditor(Control body, string instruction, Control? footer = null, bool showShortcuts = true, bool showReset = true)
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
        layout.SuspendLayout();
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(new Label { Name = "ChoiceInstruction", Text = instruction, Dock = DockStyle.Fill, AutoSize = true }, 0, 0);
        layout.Controls.Add(_validation, 0, 1);
        layout.Controls.Add(body, 0, 2);
        bool hasFooter = footer != null || (showReset && _clear != null);
        if (hasFooter)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var controls = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1 };
            if (footer != null) controls.Controls.Add(footer);
            if (showReset && _clear != null)
            {
                var clear = new Button { Text = "Reset answer", Name = "ClearChoiceDraft", AutoSize = true };
                clear.Click += (_, _) => ClearDraft();
                controls.Controls.Add(clear);
            }
            layout.Controls.Add(controls, 0, 3);
        }
        if (showShortcuts)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(new Label
            {
                AutoSize = true, Dock = DockStyle.Fill, Text = _clear == null ? "Ctrl+Enter submits the answer."
                    : "Ctrl+Enter submits • Ctrl+Backspace resets.",
            }, 0, hasFooter ? 4 : 3);
        }
        layout.ResumeLayout(performLayout: false);
        Controls.Add(layout);
    }

    private static ListBox NewList() => new() { Name = "ChoiceOptions", Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };

    private static Label TotalLabel() => new() { Name = "ChoiceProgress", Dock = DockStyle.Fill, AutoSize = true };

    private void NotifyChanged() { if (!_restoring) ResponseChanged?.Invoke(this, EventArgs.Empty); }


    private static string SelectionProgress(long count, int min, int max) => $"{count} selected. " + (count < min
        ? $"Choose {min - count} more."
        : count > max ? $"Remove {count - max}."
        : count == 0 ? "Submit to skip." : "");

    private static string AllocationProgress(long count, int total, bool exact)
    {
        long left = total - count;
        return $"{count} of {total} allocated. " + (left < 0
            ? $"Remove {-left} unit(s)."
            : left > 0 && exact ? $"{left} still required."
            : count == 0 && !exact ? $"{left} available. Submit to skip."
            : left > 0 ? $"{left} available." : "Ready to submit.");
    }

    private static string BoundsText(int min, int max) =>
        max == 0 ? "No selection is required." : min == max ? $"Choose {min}." : min == 0 ? $"Choose up to {max}." : $"Choose {min} to {max}.";
}
