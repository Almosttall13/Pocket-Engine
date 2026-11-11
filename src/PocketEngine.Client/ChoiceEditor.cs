using PocketEngine.Actions;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Client;

/// <summary>Edits a response to one viewer-visible choice. The session host submits it to engine admission.</summary>
internal sealed class ChoiceEditor : UserControl
{
    private readonly PendingChoiceView _choice;
    private Func<ChoiceResponse?> _read = () => null;
    private Control? _firstInput;

    public event EventHandler? ResponseChanged;
    public ChoiceResponse? ReadResponse() => _read();

    public bool FocusInput() => _firstInput?.Focus() == true;

    public ChoiceEditor(GameView view, PendingChoiceView choice, MatchText text)
    {
        _choice = choice;
        Name = "ChoiceEditor";
        Dock = DockStyle.Fill;
        string OptionName(string id) => text.VisibleName(view, id);
        string CandidateName(string id) => text.CandidateName(view, id);

        if (choice.PlayerId != view.ViewerId || choice.Options == null)
        {
            Controls.Add(new Label { Text = "Waiting for the other player.", Dock = DockStyle.Top });
            return;
        }

        switch (choice.Kind)
        {
            case ChoiceKind.Select when choice.Candidates != null || choice.Options.Count == 0:
                BuildCounts(choice.Candidates ?? [], CandidateName, null);
                break;
            case ChoiceKind.Distribute when choice.Cardinality is DistributeCardinality allocation
                && (choice.Candidates != null || choice.Options.Count == 0):
                BuildCounts(choice.Candidates ?? [], CandidateName, allocation);
                break;
            case ChoiceKind.Instance:
                BuildOptions(choice.Options, OptionName, single: choice.MaxCount == 1);
                break;
            case ChoiceKind.Attack:
            case ChoiceKind.Confirm:
            case ChoiceKind.EnergyType:
                BuildOptions(choice.Options, OptionName, single: true);
                break;
            case ChoiceKind.Order:
                BuildOrder(choice.Options, OptionName);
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

    private void BuildOptions(IReadOnlyList<string> ids, Func<string, string> label, bool single)
    {
        var options = ids.Select(id => new Option(id, label(id))).ToArray();
        if (single)
        {
            var list = NewList();
            if (_choice.MinCount == 0 && _choice.Kind != ChoiceKind.EnergyType)
                list.Items.Add(new Option("", "Choose none"));
            list.Items.AddRange(options);
            _read = () => list.SelectedItem switch
            {
                Option { Id: "" } => ChoiceResponse.ForInstances(_choice.ContextId, Array.Empty<string>()),
                Option option when _choice.Kind == ChoiceKind.EnergyType => ChoiceResponse.ForEnergyType(_choice.ContextId, option.Id),
                Option option => ChoiceResponse.ForInstance(_choice.ContextId, option.Id),
                _ => null,
            };
            _firstInput = list;
            list.SelectedIndexChanged += (_, _) => NotifyChanged();
            string instruction = _choice.MinCount == 0 && _choice.Kind != ChoiceKind.EnergyType
                ? "Choose one option or choose none to skip." : "Choose one option.";
            ShowEditor(list, instruction);
        }
        else
        {
            var list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, HorizontalScrollbar = true, IntegralHeight = false };
            list.Items.AddRange(options);
            var selected = new HashSet<Option>();
            var total = TotalLabel();
            _read = () => WithinBounds(selected.Count, _choice.MinCount, _choice.MaxCount)
                ? ChoiceResponse.ForInstances(_choice.ContextId, options.Where(selected.Contains).Select(item => item.Id).ToArray())
                : null;
            _firstInput = options.Length > 0 ? list : null;
            total.Text = SelectionProgress(0, _choice.MinCount, _choice.MaxCount);
            // ItemCheck fires before CheckedItems reflects the change.
            list.ItemCheck += (_, change) =>
            {
                if (change.NewValue == CheckState.Checked) selected.Add(options[change.Index]);
                else selected.Remove(options[change.Index]);
                total.Text = SelectionProgress(selected.Count, _choice.MinCount, _choice.MaxCount);
                NotifyChanged();
            };
            ShowEditor(list, BoundsText(_choice.MinCount, _choice.MaxCount), total);
        }
    }

    private void BuildCounts(IReadOnlyList<Candidate> candidates, Func<string, string> label, DistributeCardinality? allocation)
    {
        var rows = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        scroll.Controls.Add(rows);
        var inputs = new List<(string Id, NumericUpDown Count)>();
        var total = TotalLabel();
        int min = allocation == null ? _choice.MinCount : allocation.Exact ? allocation.Total : 0;
        int max = allocation?.Total ?? _choice.MaxCount;
        foreach (var candidate in candidates)
        {
            string name = label(candidate.Id);
            int maximum = allocation == null
                ? candidate.Count
                : Math.Min(allocation.Total, Multisets.Capacity(candidate, allocation));
            bool showLimit = allocation == null ? maximum > 1 : maximum < max;
            string target = showLimit ? $"{name} (up to {maximum})" : name;
            var input = new NumericUpDown { Maximum = maximum, Width = 70, AccessibleName = $"Units for {target}" };
            rows.Controls.Add(new Label { Text = target, AutoSize = true, Anchor = AnchorStyles.Left }, 0, inputs.Count);
            rows.Controls.Add(input, 1, inputs.Count);
            inputs.Add((candidate.Id, input));
            _firstInput ??= input;
            input.TextChanged += (_, _) => UpdateDraft();
        }

        ChoiceResponse? response = null;
        _read = () => response;
        string instruction = allocation == null
            ? BoundsText(min, max)
            : $"Allocate {(allocation.Exact ? "exactly" : "up to")} {allocation.Total} unit(s).";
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
            response = WithinBounds(count, min, max)
                ? allocation == null
                    ? ChoiceResponse.ForSelected(_choice.ContextId, picks)
                    : ChoiceResponse.ForAllocations(_choice.ContextId, picks)
                : null;
            total.Text = allocation == null
                ? SelectionProgress(count, min, max)
                : AllocationProgress(count, allocation);
            NotifyChanged();
        }
    }

    private void BuildOrder(IReadOnlyList<string> ids, Func<string, string> label)
    {
        var list = NewList();
        list.Items.AddRange(ids.Select(id => new Option(id, label(id))).ToArray());
        var up = new Button { Text = "Move up", AutoSize = true };
        var down = new Button { Text = "Move down", AutoSize = true };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        buttons.Controls.AddRange([up, down]);
        up.Click += (_, _) => Move(-1);
        down.Click += (_, _) => Move(1);
        _firstInput = ids.Count > 0 ? list : null;
        _read = () => ChoiceResponse.ForInstances(_choice.ContextId, list.Items.Cast<Option>().Select(item => item.Id).ToArray());
        ShowEditor(list, $"Arrange every item ({ids.Count}). The first item is on top.", buttons);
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

    private void ShowEditor(Control body, string instruction, Control? footer = null)
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(new Label { Name = "ChoiceInstruction", Text = instruction, Dock = DockStyle.Fill, AutoSize = true }, 0, 0);
        layout.Controls.Add(body, 0, 1);
        if (footer != null)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(footer, 0, 2);
        }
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

    private static string AllocationProgress(long count, DistributeCardinality allocation)
    {
        long left = allocation.Total - count;
        return $"{count} of {allocation.Total} allocated. " + (left < 0
            ? $"Remove {-left} unit(s)."
            : left > 0 && allocation.Exact ? $"{left} still required."
            : count == 0 && !allocation.Exact ? "Submit to skip." : "");
    }

    private static string BoundsText(int min, int max) =>
        max == 0 ? "No selection is required." : min == max ? $"Choose {min}." : min == 0 ? $"Choose up to {max}." : $"Choose {min} to {max}.";
}
