namespace PocketEngine.Client;

internal sealed class EnergyZoneToken : Button
{
    private readonly BattlefieldDragSource _dragSource = new();
    private bool _dragStarted;

    public EnergyZoneToken()
    {
        Name = "EnergyZoneToken";
        Dock = DockStyle.Top;
        AutoSize = true;
        MinimumSize = new Size(0, 28);
        UseMnemonic = false;
    }

    public Func<BattlefieldDrag?>? BeginDrag { get; set; }
    public Action<BattlefieldDrag>? DragStarted { get; set; }
    public Action<BattlefieldDrag>? DragEnded { get; set; }
    public BattlefieldDrag? ReadDrag(IDataObject? data) => _dragSource.Read(data);

    public void ShowEnergy(EnergyType? energy, bool available, bool armed)
    {
        string text = energy == null ? "Energy Zone: —" : armed ? $"✓ {energy} Energy selected" : $"● {energy} Energy";
        if (Text != text) Text = text;
        AccessibleName = energy == null ? "Energy Zone, empty" : $"Energy Zone, {energy} Energy";
        AccessibleDescription = armed ? "Selected. Choose a highlighted Pokémon."
            : available ? "Click to choose a Pokémon or drag the Energy onto one." : "Energy attachment unavailable.";
        UseVisualStyleBackColor = SystemInformation.HighContrast || energy == null || !available;
        BackColor = UseVisualStyleBackColor ? SystemColors.Control : BoardSymbols.EnergyColor(energy!.Value);
        ForeColor = UseVisualStyleBackColor ? SystemColors.ControlText : Color.White;
        Enabled = available;
        Visible = energy != null;
        if (!available) _dragSource.Clear();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        _dragStarted = false;
        _dragSource.Arm(e.Location, e.Button == MouseButtons.Left ? BeginDrag?.Invoke() : null);
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _dragSource.Move(this, e, drag =>
        {
            _dragStarted = true;
            DragStarted?.Invoke(drag);
        }, drag => DragEnded?.Invoke(drag));
    }

    protected override void OnClick(EventArgs e)
    {
        if (!_dragStarted) base.OnClick(e);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        _dragStarted = false;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        _dragStarted = false;
        base.OnKeyDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _dragSource.Clear();
        base.OnMouseUp(e);
    }
}
