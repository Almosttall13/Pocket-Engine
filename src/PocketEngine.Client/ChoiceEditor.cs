using PocketEngine.Actions;
using PocketEngine.App.Presentation;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Client;

/// <summary>Edits a response to one viewer-visible choice. The session host submits it to engine admission.</summary>
internal sealed class ChoiceEditor : UserControl
{
    private readonly ChoicePresentation _choice;
    private Func<ChoiceResponse?> _read = () => null;
    private Control? _firstInput;
    private Action? _clear;
    private readonly Dictionary<string, Action> _cardInputs = new(StringComparer.Ordinal);

    public event EventHandler? ResponseChanged;
    public ChoiceResponse? ReadResponse() => _read();

    public bool FocusInput() => _firstInput?.Focus() == true;

    public void ClearDraft()
    {
        if (_clear == null) return;
        _clear();
        FocusInput();
    }

    public bool FocusCard(string instanceId)
    {
        if (!_cardInputs.TryGetValue(instanceId, out var focus)) return false;
        focus();
        return true;
    }

    public ChoiceEditor(ChoicePresentation choice)
    {
        _choice = choice;
        Name = "ChoiceEditor";
        Dock = DockStyle.Fill;
        switch (choice.Kind)
        {
            case ChoiceKind.Select when !choice.Candidates.IsEmpty || choice.Options.IsEmpty:
                BuildCounts(null);
                break;
            case ChoiceKind.Distribute when choice.Allocation is { } allocation
                && (!choice.Candidates.IsEmpty || choice.Options.IsEmpty):
                BuildCounts(allocation);
                break;
            case ChoiceKind.Instance:
                BuildOptions(single: choice.MaxCount == 1);
                break;
            case ChoiceKind.Attack:
            case ChoiceKind.Confirm:
            case ChoiceKind.EnergyType:
                BuildOptions(single: true);
                break;
            case ChoiceKind.Order:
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

    private void BuildOptions(bool single)
    {
        var options = _choice.Options.Select(option => new Option(option.Id, option.Label)).ToArray();
        if (single)
        {
            var list = NewList();
            if (_choice.MinCount == 0 && _choice.Kind != ChoiceKind.EnergyType)
                list.Items.Add(new Option("", "Choose none"));
            MapOptions(list, list.Items.Count);
            list.Items.AddRange(options);
            _read = () => list.SelectedItem switch
            {
                Option { Id: "" } => ChoiceResponse.ForInstances(_choice.ContextId, Array.Empty<string>()),
                Option option when _choice.Kind == ChoiceKind.EnergyType => ChoiceResponse.ForEnergyType(_choice.ContextId, option.Id),
                Option option => ChoiceResponse.ForInstance(_choice.ContextId, option.Id),
                _ => null,
            };
            _firstInput = list;
            _clear = list.ClearSelected;
            list.SelectedIndexChanged += (_, _) => NotifyChanged();
            string instruction = _choice.MinCount == 0 && _choice.Kind != ChoiceKind.EnergyType
                ? "Choose one option or choose none to skip."
                : _choice.Kind switch
                {
                    ChoiceKind.Attack => "Choose the attack to use.",
                    ChoiceKind.EnergyType => "Choose an Energy type.",
                    ChoiceKind.Confirm => "Choose Yes to accept or No to decline.",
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
            var total = TotalLabel();
            _read = () => WithinBounds(selected.Count, _choice.MinCount, _choice.MaxCount)
                ? ChoiceResponse.ForInstances(_choice.ContextId, options.Where(selected.Contains).Select(item => item.Id).ToArray())
                : null;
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

    private void BuildCounts(DistributeCardinality? allocation)
    {
        var rows = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
        rows.SuspendLayout();
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var inputs = new List<(string Id, NumericUpDown Count)>();
        var offered = _choice.Candidates.Select(candidate => new Candidate(candidate.Id, candidate.Limit)).ToArray();
        var total = TotalLabel();
        int min = allocation == null ? _choice.MinCount : allocation.Exact ? allocation.Total : 0;
        int max = allocation?.Total ?? _choice.MaxCount;
        foreach (var candidate in _choice.Candidates)
        {
            string name = candidate.Label;
            int maximum = candidate.Limit;
            bool showLimit = allocation != null || maximum > 1;
            string target = showLimit ? $"{name} (up to {maximum})" : name;
            var input = new NumericUpDown { Maximum = maximum, Width = 70, AccessibleName = $"Units for {target}" };
            rows.Controls.Add(new Label { Text = target, AutoSize = true, Anchor = AnchorStyles.Left }, 0, inputs.Count);
            rows.Controls.Add(input, 1, inputs.Count);
            inputs.Add((candidate.Id, input));
            _firstInput ??= input;
            if (candidate.CardId is { } cardId) _cardInputs.TryAdd(cardId, () => input.Focus());
            input.TextChanged += (_, _) => UpdateDraft();
        }
        rows.ResumeLayout(performLayout: false);
        scroll.Controls.Add(rows);

        ChoiceResponse? response = null;
        _read = () => response;
        if (inputs.Count > 0)
            _clear = () =>
            {
                foreach (var (_, input) in inputs)
                {
                    input.Value = 0;
                    input.Text = "0";
                }
                UpdateDraft();
            };
        string instruction = allocation == null
            ? BoundsText(min, max)
            : $"Allocate {(allocation.Exact ? "exactly" : "up to")} {allocation.Total} unit(s). Use ↑/↓ to adjust a target."
                + (allocation.DistinctTypes ? " Use each Energy type once." : "");
        ShowEditor(scroll, instruction, total);
        UpdateDraft();

        void UpdateDraft()
        {
            var picks = new List<Candidate>();
            long count = 0;
            foreach (var (id, input) in inputs)
            {
                if (!int.TryParse(input.Text, out int amount) || amount < 0 || amount > input.Maximum)
                {
                    response = null;
                    total.Text = "Enter a whole number within each target's limit.";
                    NotifyChanged();
                    return;
                }
                count += amount;
                if (amount > 0) picks.Add(new Candidate(id, amount));
            }
            bool complete = WithinBounds(count, min, max);
            bool conflicting = complete && allocation != null && Multisets.NormalizeAllocation(offered, picks, allocation) == null;
            response = complete && !conflicting
                ? allocation == null
                    ? ChoiceResponse.ForSelected(_choice.ContextId, picks)
                    : ChoiceResponse.ForAllocations(_choice.ContextId, picks)
                : null;
            total.Text = allocation == null
                ? SelectionProgress(count, min, max)
                : conflicting ? $"Use each Energy type once. {count} of {max} allocated."
                : AllocationProgress(count, allocation.Total, allocation.Exact);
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
        _read = () => ChoiceResponse.ForInstances(_choice.ContextId, list.Items.Cast<Option>().Select(item => item.Id).ToArray());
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

    private void ShowEditor(Control body, string instruction, Control? footer = null)
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
        layout.SuspendLayout();
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(new Label { Name = "ChoiceInstruction", Text = instruction, Dock = DockStyle.Fill, AutoSize = true }, 0, 0);
        layout.Controls.Add(body, 0, 1);
        if (footer != null || _clear != null)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var controls = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1 };
            if (footer != null) controls.Controls.Add(footer);
            if (_clear != null)
            {
                var clear = new Button { Text = "Reset answer", Name = "ClearChoiceDraft", AutoSize = true };
                clear.Click += (_, _) => ClearDraft();
                controls.Controls.Add(clear);
            }
            layout.Controls.Add(controls, 0, 2);
        }
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label
        {
            AutoSize = true, Dock = DockStyle.Fill, Text = _clear == null ? "Ctrl+Enter submits the answer."
                : "Ctrl+Enter submits • Ctrl+Backspace resets.",
        }, 0, footer != null || _clear != null ? 3 : 2);
        layout.ResumeLayout(performLayout: false);
        Controls.Add(layout);
    }

    private static ListBox NewList() => new() { Name = "ChoiceOptions", Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };

    private static Label TotalLabel() => new() { Name = "ChoiceProgress", Dock = DockStyle.Fill, AutoSize = true };

    private void NotifyChanged() => ResponseChanged?.Invoke(this, EventArgs.Empty);

    private static bool WithinBounds(long count, int min, int max) => count >= min && count <= max;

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
