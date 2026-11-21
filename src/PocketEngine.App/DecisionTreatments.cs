using System.Collections.Frozen;
using PocketEngine.Ai;
using PocketEngine.Model;

namespace PocketEngine.App;

public enum RendererTreatment { Dedicated, Generic, SafeUnsupported }
public sealed record DecisionTreatment(RendererTreatment Treatment, string Renderer);

/// <summary>Declared client handling, not engine legality or a wire catalog. New enum members require an explicit treatment.</summary>
public static class DecisionTreatments
{
    public static IReadOnlyDictionary<DecisionKind, DecisionTreatment> Decisions { get; } =
        new Dictionary<DecisionKind, DecisionTreatment>
        {
            [DecisionKind.Setup] = new(RendererTreatment.Dedicated, "DecisionPanel opening placement"),
            [DecisionKind.Action] = new(RendererTreatment.Dedicated, "ContextualActionPanel and All moves"),
            [DecisionKind.PendingChoice] = new(RendererTreatment.Generic, "ChoiceEditor using the ChoiceKind treatment"),
        }.ToFrozenDictionary();

    public static IReadOnlyDictionary<ChoiceKind, DecisionTreatment> Choices { get; } =
        new Dictionary<ChoiceKind, DecisionTreatment>
        {
            [ChoiceKind.Select] = new(RendererTreatment.Generic, "Card tray, single selection, numeric counts or option selection"),
            [ChoiceKind.Distribute] = new(RendererTreatment.Generic, "Numeric allocation or option counts"),
            [ChoiceKind.Instance] = new(RendererTreatment.Generic, "Single or multiple option selection"),
            [ChoiceKind.EnergyType] = new(RendererTreatment.Generic, "Single Energy option selection"),
            [ChoiceKind.Order] = new(RendererTreatment.Generic, "Ordered option list"),
            [ChoiceKind.Confirm] = new(RendererTreatment.Generic, "Yes/no option selection"),
            [ChoiceKind.Attack] = new(RendererTreatment.Generic, "Single attack option selection"),
            [ChoiceKind.Mode] = new(RendererTreatment.Generic, "Single mode option selection"),
        }.ToFrozenDictionary();
}
