using Robust.Shared.GameStates;

namespace Content.Shared._Polonium.Hallucinations;

/// <summary>
/// Slowly rotates the colours of the world on the owner's screen around the colour wheel.
/// Use only on a status effect entity.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class HueShiftStatusEffectComponent : Component
{
    /// <summary>
    /// How much of the shifted colour is mixed in, from 0 to 1.
    /// </summary>
    [DataField]
    public float Strength = 0.6f;

    /// <summary>
    /// Time of one full turn around the colour wheel.
    /// </summary>
    [DataField]
    public TimeSpan Period = TimeSpan.FromSeconds(12);

    /// <summary>
    /// Time the effect takes to reach full strength.
    /// </summary>
    [DataField]
    public TimeSpan FadeIn = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Time before the end when the effect starts fading away.
    /// </summary>
    [DataField]
    public TimeSpan FadeOut = TimeSpan.FromSeconds(5);

    /// <summary>
    /// When the effect started on this client, for the fade in. Set by the client only.
    /// </summary>
    [ViewVariables]
    public TimeSpan AppliedTime;
}
