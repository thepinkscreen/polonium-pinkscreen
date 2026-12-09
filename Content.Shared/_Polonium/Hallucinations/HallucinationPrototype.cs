using Content.Shared._Polonium.Hallucinations.Effects;
using Robust.Shared.Prototypes;

namespace Content.Shared._Polonium.Hallucinations;

/// <summary>
/// A single hallucination: everything in <see cref="Effects"/> happens at once, only for the hallucinating player.
/// </summary>
[Prototype]
public sealed partial class HallucinationPrototype : IPrototype
{
    /// <inheritdoc/>
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    /// What the player hears, sees or reads. Run together when the hallucination is picked.
    /// </summary>
    [DataField(required: true)]
    public List<HallucinationEffect> Effects = new();
}
