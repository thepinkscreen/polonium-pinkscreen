using Robust.Shared.Prototypes;

namespace Content.Shared._Polonium.Hallucinations.Effects;

/// <summary>
/// People the player can see look like something else for a while, e.g. a spider.
/// Only their looks change, and only for the hallucinating player.
/// </summary>
public sealed partial class HallucinationDisguiseEffect : HallucinationEffect
{
    /// <summary>
    /// What people can look like. Each one gets a random costume from this list.
    /// The prototypes should have <see cref="HallucinationCostumeComponent"/>.
    /// </summary>
    [DataField(required: true)]
    public List<EntProtoId> Costumes = new();

    /// <summary>
    /// How far away in tiles people can be.
    /// </summary>
    [DataField]
    public float Range = 7f;

    /// <summary>
    /// How many people get disguised at most.
    /// </summary>
    [DataField]
    public int MaxTargets = 1;

    /// <summary>
    /// How long the disguise lasts.
    /// </summary>
    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(15);
}
