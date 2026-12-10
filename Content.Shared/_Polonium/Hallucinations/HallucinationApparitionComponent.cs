using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._Polonium.Hallucinations;

/// <summary>
/// Something only one player hallucinates. It exists only on their client
/// and goes away after a while or when they come close.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(SharedHallucinationSystem))]
public sealed partial class HallucinationApparitionComponent : Component
{
    /// <summary>
    /// How long it stays at most.
    /// </summary>
    [DataField]
    public TimeSpan Lifetime = TimeSpan.FromSeconds(8);

    /// <summary>
    /// It vanishes when the player gets this close, in tiles. Not used with <see cref="HallucinationChaseComponent"/>,
    /// which vanishes when the player hits it.
    /// </summary>
    [DataField]
    public float VanishDistance = 2f;

    /// <summary>
    /// When it goes away.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan DespawnTime;
}
