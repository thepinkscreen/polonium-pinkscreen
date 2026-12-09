using Robust.Shared.Prototypes;

namespace Content.Shared._Polonium.Hallucinations;

/// <summary>
/// A weighted list of hallucinations that one tier of <see cref="HallucinationStatusEffectComponent"/> draws from.
/// </summary>
[Prototype]
public sealed partial class HallucinationPoolPrototype : IPrototype
{
    /// <inheritdoc/>
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    /// Hallucinations and their relative chance of being picked.
    /// </summary>
    [DataField(required: true)]
    public Dictionary<ProtoId<HallucinationPrototype>, float> Weights = new();
}
