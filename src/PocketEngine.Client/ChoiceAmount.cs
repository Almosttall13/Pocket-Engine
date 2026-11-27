namespace PocketEngine.Client;

internal sealed class ChoiceAmount : FlowLayoutPanel
{
    private readonly Button _minus = new() { Text = "−", Name = "RemoveUnit", AutoSize = true, MinimumSize = new Size(28, 28) };
    private readonly Button _plus = new() { Text = "+", Name = "AddUnit", AutoSize = true, MinimumSize = new Size(28, 28) };
    private readonly Label _count = new() { AutoSize = true, Anchor = AnchorStyles.None };
    private readonly string _target;

    public ChoiceAmount(string target, int maximum)
    {
        _target = target;
        Maximum = maximum;
        AutoSize = true;
        WrapContents = false;
        AccessibleName = $"Units for {target}";
        _minus.AccessibleName = $"Remove one from {target}";
        _plus.AccessibleName = $"Add one to {target}";
        Controls.AddRange([_minus, _count, _plus]);
        _minus.Click += (_, _) => SetValue(Value - 1);
        _plus.Click += (_, _) => SetValue(Value + 1);
        UpdateControls();
    }

    public int Maximum { get; }
    public int Value { get; private set; }
    public event Action? ValueChanged;

    public bool FocusInput() => (_plus.Enabled ? _plus : _minus).Focus();

    public void Clear() => SetValue(0);
    public void ShowValue(int value) => SetValue(value);

    private void SetValue(int value)
    {
        if (value < 0 || value > Maximum || value == Value) return;
        Value = value;
        UpdateControls();
        ValueChanged?.Invoke();
    }

    private void UpdateControls()
    {
        _count.Text = Value.ToString();
        _count.AccessibleName = $"{Value} assigned to {_target}";
        _minus.Enabled = Value > 0;
        _plus.Enabled = Value < Maximum;
    }
}
