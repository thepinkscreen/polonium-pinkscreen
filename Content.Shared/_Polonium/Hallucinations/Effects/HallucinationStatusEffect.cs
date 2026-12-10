using Robust.Shared.Prototypes;

namespace Content.Shared._Polonium.Hallucinations.Effects;

/// <summary>
/// Gives the hallucinating player a status effect for a while, e.g. a short burst of the screen waving.
/// </summary>
public sealed partial class HallucinationStatusEffect : HallucinationEffect
{
    /// <inheritdoc/>
    public override bool ServerSide => true;

    /// <summary>
    /// The status effect to add.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId EffectProto;

    /// <summary>
    /// How long the status effect lasts at least: it only lengthens an effect that would end sooner, it doesn't stack.
    /// </summary>
    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(15);
}
