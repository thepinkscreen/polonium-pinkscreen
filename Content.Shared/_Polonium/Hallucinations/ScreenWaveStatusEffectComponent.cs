using Robust.Shared.GameStates;

namespace Content.Shared._Polonium.Hallucinations;

/// <summary>
/// Makes the whole world on the owner's screen wave like heat haze.
/// Use only on a status effect entity.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class ScreenWaveStatusEffectComponent : Component
{
    /// <summary>
    /// How far the image shifts, as a fraction of the screen size.
    /// </summary>
    [DataField]
    public float Amplitude = 0.004f;

    /// <summary>
    /// How many waves fit across the screen.
    /// </summary>
    [DataField]
    public float Frequency = 6f;

    /// <summary>
    /// How fast the waves move.
    /// </summary>
    [DataField]
    public float Speed = 1f;

    /// <summary>
    /// Time the effect takes to reach full strength.
    /// </summary>
    [DataField]
    public TimeSpan FadeIn = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Time before the end when the effect starts fading away.
    /// </summary>
    [DataField]
    public TimeSpan FadeOut = TimeSpan.FromSeconds(3);

    /// <summary>
    /// When the effect started on this client, for the fade in. Set by the client only.
    /// </summary>
    [ViewVariables]
    public TimeSpan AppliedTime;
}
