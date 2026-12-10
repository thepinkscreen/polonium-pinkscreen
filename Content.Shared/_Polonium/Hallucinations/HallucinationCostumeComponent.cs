using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._Polonium.Hallucinations;

/// <summary>
/// What a disguised person looks like to a hallucinating player. It exists only on their client,
/// sits on the disguised person and hides their real sprite until it goes away.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(SharedHallucinationSystem))]
public sealed partial class HallucinationCostumeComponent : Component
{
    /// <summary>
    /// The person wearing this costume.
    /// </summary>
    [ViewVariables]
    public EntityUid Disguised;

    /// <summary>
    /// The colour of the person's sprite before it was made see-through.
    /// </summary>
    [ViewVariables]
    public Color OriginalColor;

    /// <summary>
    /// When the costume goes away.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan EndTime;
}
