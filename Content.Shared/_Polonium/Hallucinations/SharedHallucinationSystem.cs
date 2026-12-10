using Content.Shared.Examine;
using Content.Shared.Mobs.Systems;
using Content.Shared.Polymorph.Components;
using Content.Shared.Stealth.Components;

namespace Content.Shared._Polonium.Hallucinations;

/// <summary>
/// Hallucination logic that the server and the client must agree on.
/// </summary>
public abstract partial class SharedHallucinationSystem : EntitySystem
{
    [Dependency] protected ExamineSystemShared Examine = default!;
    [Dependency] protected MobStateSystem MobState = default!;

    /// <summary>
    /// Whether a hallucination may use this person, e.g. to speak or to wear a costume.
    /// They must be conscious, not cloaked or disguised as an object, and not behind a wall.
    /// Darkness is not checked: real speech shows who speaks in the dark too.
    /// </summary>
    public bool CanUsePerson(EntityUid viewer, EntityUid person, float range)
    {
        return person != viewer
            && !MobState.IsIncapacitated(person)
            && !HasComp<ChameleonDisguisedComponent>(person)
            && !(TryComp<StealthComponent>(person, out var stealth) && stealth.Enabled)
            && Examine.InRangeUnOccluded(viewer, person, range);
    }
}
