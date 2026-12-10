using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared._Polonium.Hallucinations.Effects;

/// <summary>
/// Spawns something only the hallucinating player can see, on a free tile they can see.
/// The prototype should have <see cref="HallucinationApparitionComponent"/>, so it goes away again.
/// </summary>
public sealed partial class HallucinationApparitionEffect : HallucinationEffect
{
    /// <summary>
    /// What appears.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Prototype;

    /// <summary>
    /// Smallest distance in tiles from the player.
    /// </summary>
    [DataField]
    public float MinDistance = 3f;

    /// <summary>
    /// Largest distance in tiles from the player.
    /// </summary>
    [DataField]
    public float MaxDistance = 6f;

    /// <summary>
    /// Played where it appears, heard only by the player. Nothing plays if it can't appear.
    /// </summary>
    [DataField]
    public SoundSpecifier? Sound;
}
