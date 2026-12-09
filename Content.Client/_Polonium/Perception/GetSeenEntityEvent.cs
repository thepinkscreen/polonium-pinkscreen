namespace Content.Client._Polonium.Perception;

/// <summary>
/// Raised as a broadcast to ask which entity the local player sees in place of <see cref="Target"/>,
/// e.g. the costume of a person a hallucinating player sees as a monster.
/// Examining and the context menu show the entity this ends up with. Leave <see cref="Target"/> as it is to change nothing.
/// </summary>
[ByRefEvent]
public record struct GetSeenEntityEvent(EntityUid Viewer, EntityUid Target);
