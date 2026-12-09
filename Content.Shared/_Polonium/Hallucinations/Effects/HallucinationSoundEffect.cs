using Robust.Shared.Audio;

namespace Content.Shared._Polonium.Hallucinations.Effects;

/// <summary>
/// Plays a sound somewhere near the hallucinating player, heard only by them.
/// </summary>
public sealed partial class HallucinationSoundEffect : HallucinationEffect
{
    /// <summary>
    /// The sound to play.
    /// </summary>
    [DataField(required: true)]
    public SoundSpecifier Sound = default!;

    /// <summary>
    /// Whether the sound comes from a spot near the player.
    /// Turn it off for stereo sounds, which can't be positioned, e.g. distant explosions.
    /// </summary>
    [DataField]
    public bool Positional = true;

    /// <summary>
    /// Smallest distance in tiles between the player and the sound.
    /// </summary>
    [DataField]
    public float MinDistance = 2f;

    /// <summary>
    /// Largest distance in tiles between the player and the sound.
    /// </summary>
    [DataField]
    public float MaxDistance = 6f;

    /// <summary>
    /// Fewest times the sound repeats from the same place, e.g. a burst of gunshots.
    /// </summary>
    [DataField]
    public int MinCount = 1;

    /// <summary>
    /// Most times the sound repeats from the same place.
    /// </summary>
    [DataField]
    public int MaxCount = 1;

    /// <summary>
    /// Time between repeats.
    /// </summary>
    [DataField]
    public TimeSpan Delay = TimeSpan.FromSeconds(0.4);
}
