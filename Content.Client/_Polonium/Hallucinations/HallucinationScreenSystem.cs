using Content.Shared._Polonium.Hallucinations;
using Content.Shared.CCVar;
using Content.Shared.StatusEffectNew.Components;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Polonium.Hallucinations;

/// <summary>
/// Drives <see cref="HallucinationScreenOverlay"/> from the local player's
/// <see cref="ScreenWaveStatusEffectComponent"/> and <see cref="HueShiftStatusEffectComponent"/> status effects.
/// When several are active, the strongest one of each kind wins.
/// </summary>
public sealed partial class HallucinationScreenSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IPrototypeManager _proto = default!;

    /// <summary>
    /// Fixed colour turn used with reduced motion, so the colours stay odd but still.
    /// </summary>
    private const float StillHueAngle = MathF.Tau / 3f;

    /// <summary>
    /// How much weaker the colour shift is with reduced motion.
    /// </summary>
    private const float ReducedHueStrength = 0.5f;

    private HallucinationScreenOverlay _overlay = default!;
    private bool _reducedMotion;
    private float _hueTime;

    // Strengths shown last frame. They rise no faster than the effect's fade in, also when an effect that was
    // fading out gets lengthened, so the screen never jumps to full strength.
    private float _waveAmplitude;
    private float _hueStrength;

    public override void Initialize()
    {
        base.Initialize();

        _overlay = new HallucinationScreenOverlay(_proto, EntityManager, _player);
        _overlays.AddOverlay(_overlay);
        Subs.CVar(_config, CCVars.HallucinationReducedMotion, value => _reducedMotion = value, true);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlays.RemoveOverlay(_overlay);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        _overlay.WaveAmplitude = 0f;
        _overlay.HueStrength = 0f;

        if (_player.LocalEntity is not { } player)
        {
            _waveAmplitude = 0f;
            _hueStrength = 0f;
            return;
        }

        var now = _timing.CurTime;

        var waveTarget = 0f;
        var waveRise = float.PositiveInfinity;
        var waveSpeed = 0f;
        var waves = EntityQueryEnumerator<ScreenWaveStatusEffectComponent, StatusEffectComponent>();
        while (waves.MoveNext(out var wave, out var effect))
        {
            if (effect.AppliedTo != player)
                continue;

            var amplitude = wave.Amplitude * GetFadeOut(now, effect.EndEffectTime, wave.FadeOut);
            if (amplitude <= waveTarget)
                continue;

            waveTarget = amplitude;
            waveRise = GetRiseRate(wave.Amplitude, wave.FadeIn);
            _overlay.WaveFrequency = wave.Frequency;
            waveSpeed = wave.Speed;
        }

        var hueTarget = 0f;
        var hueRise = float.PositiveInfinity;
        var hueTurnsPerSecond = 0f;
        var hues = EntityQueryEnumerator<HueShiftStatusEffectComponent, StatusEffectComponent>();
        while (hues.MoveNext(out var hue, out var effect))
        {
            if (effect.AppliedTo != player)
                continue;

            var strength = hue.Strength * GetFadeOut(now, effect.EndEffectTime, hue.FadeOut);
            if (strength <= hueTarget)
                continue;

            hueTarget = strength;
            hueRise = GetRiseRate(hue.Strength, hue.FadeIn);
            hueTurnsPerSecond = hue.Period > TimeSpan.Zero ? 1f / (float) hue.Period.TotalSeconds : 0f;
        }

        _waveAmplitude = Approach(_waveAmplitude, waveTarget, waveRise * frameTime);
        _hueStrength = Approach(_hueStrength, hueTarget, hueRise * frameTime);
        _overlay.WaveAmplitude = _waveAmplitude;
        _overlay.HueStrength = _hueStrength;

        if (_reducedMotion)
        {
            _overlay.WaveAmplitude = 0f;
            _overlay.HueStrength *= ReducedHueStrength;
            _overlay.HueAngle = StillHueAngle;
            return;
        }

        _overlay.WaveTime = (_overlay.WaveTime + frameTime * waveSpeed) % (MathF.Tau * 100f);
        _hueTime = (_hueTime + frameTime * hueTurnsPerSecond) % 1f;
        _overlay.HueAngle = _hueTime * MathF.Tau;
    }

    /// <summary>
    /// Strength from 0 to 1: falls during the fade out before the effect ends.
    /// </summary>
    private static float GetFadeOut(TimeSpan now, TimeSpan? end, TimeSpan fadeOut)
    {
        if (fadeOut <= TimeSpan.Zero || end is not { } endTime)
            return 1f;

        return Math.Clamp((float) ((endTime - now) / fadeOut), 0f, 1f);
    }

    /// <summary>
    /// How fast the strength may rise, per second, to go from nothing to full strength in the fade in time.
    /// </summary>
    private static float GetRiseRate(float fullStrength, TimeSpan fadeIn)
    {
        return fadeIn > TimeSpan.Zero ? fullStrength / (float) fadeIn.TotalSeconds : float.PositiveInfinity;
    }

    /// <summary>
    /// Moves the shown strength to the target. It drops at once, as the fade out is already smooth,
    /// but rises by at most the given step.
    /// </summary>
    private static float Approach(float current, float target, float maxRise)
    {
        return target <= current ? target : MathF.Min(target, current + maxRise);
    }
}
