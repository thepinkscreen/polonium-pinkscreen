using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared._Polonium.Hallucinations;

/// <summary>
/// Makes a <see cref="HallucinationApparitionComponent"/> run at the hallucinating player and attack them
/// like a real mob until the player hits it back or it runs out of time.
/// The attacks only look and sound real: they do no damage and nobody else sees them.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(SharedHallucinationSystem))]
public sealed partial class HallucinationChaseComponent : Component
{
    /// <summary>
    /// How fast it moves towards the player, in tiles per second.
    /// </summary>
    [DataField]
    public float Speed = 3.5f;

    /// <summary>
    /// How close it gets before it attacks, in tiles.
    /// </summary>
    [DataField]
    public float AttackRange = 0.8f;

    /// <summary>
    /// Time between two attacks.
    /// </summary>
    [DataField]
    public TimeSpan AttackInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The weapon arc shown on an attack, like the one of a real mob's melee weapon.
    /// </summary>
    [DataField]
    public EntProtoId AttackAnimation = "WeaponArcBite";

    /// <summary>
    /// Played on every attack.
    /// </summary>
    [DataField]
    public SoundSpecifier? HitSound;

    /// <summary>
    /// When it attacks next. Set by the client only, at run time:
    /// never saved or networked, so it has no data field or offset serializer.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan NextAttack;
}
