using Content.Shared.Dataset;
using Robust.Shared.Prototypes;

namespace Content.Shared._Polonium.Hallucinations.Effects;

/// <summary>
/// Someone the player can see says something to them. It shows in their chat and as a speech bubble,
/// but nobody else hears it and the speaker never said it.
/// </summary>
public sealed partial class HallucinationSpeechEffect : HallucinationEffect
{
    /// <inheritdoc/>
    public override bool ServerSide => true;

    /// <summary>
    /// Lines to pick one from. Each may use <c>{$name}</c>, the hallucinating player's first name,
    /// and <c>{$target}</c>, the player, e.g. for <c>GENDER()</c>.
    /// </summary>
    [DataField(required: true)]
    public ProtoId<LocalizedDatasetPrototype> Messages;

    /// <summary>
    /// How far away in tiles the speaker can be.
    /// </summary>
    [DataField]
    public float Range = 7f;
}
