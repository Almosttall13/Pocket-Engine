using PocketEngine.Actions;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Client;

/// <summary>Edits a response to one viewer-visible choice. The session host submits it to engine admission.</summary>
internal sealed class ChoiceEditor : UserControl
{
    private readonly PendingChoiceView _choice;
    private Func<ChoiceResponse?> _read = () => null;

    public event EventHandler? ResponseChanged;
    public ChoiceResponse? ReadResponse() => _read();

    public ChoiceEditor(GameView view, PendingChoiceView choice, MatchText text)
    {
        _choice = choice;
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
            case ChoiceKind.Select when choice.Candidates != null:
                BuildCounts(choice.Candidates, CandidateName, null);
                break;
            case ChoiceKind.Distribute when choice.Candidates != null && choice.Cardinality is DistributeCardinality allocation:
                BuildCounts(choice.Candidates, CandidateName, allocation);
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
            list.SelectedIndexChanged += (_, _) => ResponseChanged?.Invoke(this, EventArgs.Empty);
            ShowEditor(list, BoundsText(_choice.MinCount, _choice.MaxCount));
        }
        else
        {
            var list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, HorizontalScrollbar = true, IntegralHeight = false };
            list.Items.AddRange(options);
            _read = () => ChoiceResponse.ForInstances(_choice.ContextId, list.CheckedItems.Cast<Option>().Select(item => item.Id).ToArray());
            ShowEditor(list, BoundsText(_choice.MinCount, _choice.MaxCount));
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
        var total = new Label { Dock = DockStyle.Fill, AutoSize = true };
        foreach (var candidate in candidates)
        {
            string name = label(candidate.Id);
            int maximum = allocation == null
                ? candidate.Count
                : Math.Min(allocation.Total, Multisets.Capacity(candidate, allocation));
            var input = new NumericUpDown { Maximum = maximum, Width = 70, AccessibleName = $"Units for {name}" };
            rows.Controls.Add(new Label { Text = name, AutoSize = true, Anchor = AnchorStyles.Left }, 0, inputs.Count);
            rows.Controls.Add(input, 1, inputs.Count);
            inputs.Add((candidate.Id, input));
            input.ValueChanged += (_, _) => UpdateTotal();
        }
        UpdateTotal();

        _read = () =>
        {
            var picks = inputs.Where(item => item.Count.Value > 0)
                .Select(item => new Candidate(item.Id, (int)item.Count.Value));
            return allocation == null
                ? ChoiceResponse.ForSelected(_choice.ContextId, picks)
                : ChoiceResponse.ForAllocations(_choice.ContextId, picks);
        };
        string instruction = allocation == null
            ? BoundsText(_choice.MinCount, _choice.MaxCount)
            : $"Allocate {(allocation.Exact ? "exactly" : "up to")} {allocation.Total} unit(s).";
        ShowEditor(scroll, instruction, total);

        void UpdateTotal() => total.Text = $"Total selected: {inputs.Sum(item => item.Count.Value):0}";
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
        _read = () => ChoiceResponse.ForInstances(_choice.ContextId, list.Items.Cast<Option>().Select(item => item.Id).ToArray());
        ShowEditor(list, "Arrange every item. The first item is on top.", buttons);

        void Move(int offset)
        {
            int from = list.SelectedIndex;
            int to = from + offset;
            if (from < 0 || to < 0 || to >= list.Items.Count) return;
            var item = list.Items[from];
            list.Items.RemoveAt(from);
            list.Items.Insert(to, item);
            list.SelectedIndex = to;
        }
    }

    private void ShowEditor(Control body, string instruction, Control? footer = null)
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(new Label { Text = instruction, Dock = DockStyle.Fill, AutoSize = true }, 0, 0);
        layout.Controls.Add(body, 0, 1);
        if (footer != null)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(footer, 0, 2);
        }
        Controls.Add(layout);
    }

    private static ListBox NewList() => new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };

    private static string BoundsText(int min, int max) =>
        min == max ? $"Choose {min}." : min == 0 ? $"Choose up to {max}." : $"Choose {min} to {max}.";
}
