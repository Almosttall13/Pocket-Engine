using Avalonia.Controls;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// What the table's components share (Milestone 4 B4): the session and the coordinator, the language and text size on screen, the publication
/// drawn, the artwork, and the components themselves. One per <see cref="BattlefieldView"/>; the view is the composition root and only wires
/// them. Components read state through here instead of reaching into the view.
/// </summary>
internal sealed class TableContext
{
    public TableContext(BattlefieldView view, SceneCoordinator coordinator, ArtworkCache artwork)
    {
        View = view; Coordinator = coordinator; Artwork = artwork;
    }

    public BattlefieldView View { get; }
    public SceneCoordinator Coordinator { get; }
    public ArtworkCache Artwork { get; }
    public ClientSession? Session => Coordinator.Session;
    public SceneStateMachine Machine => Coordinator.Machine;
    /// <summary>The token of the render on screen: closures over one publication hold it.</summary>
    public SceneToken Token => Coordinator.Token;
    public TopLevel? TopLevel => Coordinator.TopLevel;
    public PreparedScenes? Scenes { get; set; }
    public bool Spanish { get; set; }
    public double TextScale { get; set; } = 1;
    /// <summary>How the player wants cards to move (<see cref="ClientSettings.Motion"/>), and how fast.</summary>
    public string? MotionChoice { get; set; }
    public double AnimationPace { get; set; } = 1;
    public ClientSettings Settings => new(Spanish, TextScale) { Motion = MotionChoice, AnimationPace = AnimationPace };
    /// <summary>Cards fade instead of travelling: the player's choice, or the device's until there is one.</summary>
    public bool ReducedMotion => Settings.Reduces(ClientHost.DeviceReducesMotion?.Invoke() == true);
    /// <summary>The publication drawn now; null before the first render, while another match loads and after closing.</summary>
    public BattlefieldPresentation? Model { get; set; }
    /// <summary>What the table shows: the publication drawn, else the prepared preview in the language on screen.</summary>
    public BattlefieldPresentation? Presentation => Model ?? (Scenes == null ? null : Spanish ? Scenes.Spanish : Scenes.English);
    /// <summary>The stamp of the publication drawn.</summary>
    public DisplayStamp? Stamp => Model == null ? null : DisplayStamp.Of(Model);
    /// <summary>True for a live match (not the start screen's preview).</summary>
    public bool Started => Session?.Started == true;

    /// <summary>Playing with someone on the same network; null until this session has done so.</summary>
    public LanPlay? Lan => Session is { } session ? LanPlay.Of(session) : null;

    public OverlayHost Overlay { get; set; } = null!;
    public CardSheet Cards { get; set; } = null!;
    public ResultSheet Results { get; set; } = null!;
    public SidePanels Panels { get; set; } = null!;
    public ChoicePresenter Choice { get; set; } = null!;
    public FeedbackPresenter Feedback { get; set; } = null!;
    public TableRenderer Table { get; set; } = null!;
    public TableInteraction Interaction { get; set; } = null!;
    public CardMotion Motion { get; set; } = null!;
    public TableGlides Glides { get; set; } = null!;

    public string T(string key) => SceneText.T(Spanish, key);
    public ArtworkSource? Art(CardPresentation card) => Art(card.ArtworkKey);
    /// <summary>The art of a card by its definition key; null when it has none.</summary>
    public ArtworkSource? Art(string key) => Scenes?.Artwork.GetValueOrDefault(key);
    public bool Admits(DisplayStamp stamp) => Coordinator.Admits(stamp);
    /// <summary>Keeps a control's enabled state in step with admission until <paramref name="owner"/> draws it again (or the table is rebuilt).</summary>
    public void AddAdmission(object owner, Action update) => Coordinator.AddAdmission(owner, update);
    /// <summary><paramref name="owner"/> draws its controls again: the admissions of the old ones go.</summary>
    public void ClearAdmissions(object owner) => Coordinator.ClearAdmissions(owner);
    /// <summary>Carries out a session operation for an intent through the coordinator, which gives it a correlation id (TD-17).</summary>
    public void Run(Intent intent, Func<Task> operation) => _ = Coordinator.Dispatch(intent, operation);
    public void Run(IntentKind kind, Func<Task> operation) => _ = Coordinator.Dispatch(new Intent(kind), operation);
}
