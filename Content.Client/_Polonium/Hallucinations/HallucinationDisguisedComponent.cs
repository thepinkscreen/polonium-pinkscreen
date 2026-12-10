namespace Content.Client._Polonium.Hallucinations;

/// <summary>
/// Marks a person the local hallucinating player sees in a <see cref="Content.Shared._Polonium.Hallucinations.HallucinationCostumeComponent"/>.
/// Exists only on this client, for as long as the costume does.
/// </summary>
[RegisterComponent, Access(typeof(HallucinationSystem))]
public sealed partial class HallucinationDisguisedComponent : Component
{
    /// <summary>
    /// The costume the player sees instead of this person.
    /// </summary>
    [ViewVariables]
    public EntityUid Costume;
}
