using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._Polonium.Hallucinations;

/// <summary>
/// Status effect that makes its owner see and hear things that aren't there.
/// The more time the effect has left, the stronger the tier of hallucinations and the more often they come.
/// Use only on a status effect entity.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(SharedHallucinationSystem))]
public sealed partial class HallucinationStatusEffectComponent : Component
{
    /// <summary>
    /// Tiers of hallucinations. The tier with the highest <see cref="HallucinationTier.MinRemaining"/>
    /// that the effect's remaining time reaches is used.
    /// </summary>
    [DataField(required: true)]
    public List<HallucinationTier> Tiers = new();

    /// <summary>
    /// Shortest time between two hallucinations, before the tier's multiplier.
    /// </summary>
    [DataField]
    public TimeSpan MinInterval = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Longest time between two hallucinations, before the tier's multiplier.
    /// </summary>
    [DataField]
    public TimeSpan MaxInterval = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Longest wait for the first hallucination after the effect starts. The first one comes at a random time up to this.
    /// </summary>
    [DataField]
    public TimeSpan MaxFirstDelay = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The effect never has more time left than this, however much is added. Null for no limit.
    /// </summary>
    [DataField]
    public TimeSpan? MaxDuration;

    /// <summary>
    /// When the next hallucination happens. Null until the effect is first processed.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan? NextHallucination;
}

/// <summary>
/// One strength level of a <see cref="HallucinationStatusEffectComponent"/>.
/// </summary>
[DataDefinition]
public sealed partial class HallucinationTier
{
    /// <summary>
    /// Remaining time of the status effect needed for this tier.
    /// </summary>
    [DataField]
    public TimeSpan MinRemaining = TimeSpan.Zero;

    /// <summary>
    /// Hallucinations this tier picks from.
    /// </summary>
    [DataField(required: true)]
    public ProtoId<HallucinationPoolPrototype> Pool;

    /// <summary>
    /// Multiplies the time between hallucinations. Below 1 makes them more frequent.
    /// </summary>
    [DataField]
    public float IntervalMultiplier = 1f;

    /// <summary>
    /// How many hallucinations from <see cref="Pool"/> happen at once each time.
    /// </summary>
    [DataField]
    public int Count = 1;
}
