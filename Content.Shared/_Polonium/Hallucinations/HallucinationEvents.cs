using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Polonium.Hallucinations;

/// <summary>
/// Sent by the server only to the hallucinating player, so their client runs the client-side effects of a hallucination.
/// </summary>
[Serializable, NetSerializable]
public sealed class HallucinationEvent(NetEntity target, ProtoId<HallucinationPrototype> hallucination) : EntityEventArgs
{
    /// <summary>
    /// The hallucinating entity.
    /// </summary>
    public readonly NetEntity Target = target;

    /// <summary>
    /// The hallucination to show.
    /// </summary>
    public readonly ProtoId<HallucinationPrototype> Hallucination = hallucination;
}
