using Content.Shared._Polonium.Hallucinations;
using Content.Shared.CCVar;
using Content.Shared.StatusEffectNew;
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

    public override void Initialize()
    {
        base.Initialize();

        _overlay = new HallucinationScreenOverlay(_proto);
        _overlays.AddOverlay(_overlay);
        Subs.CVar(_config, CCVars.HallucinationReducedMotion, value => _reducedMotion = value, true);
        SubscribeLocalEvent<ScreenWaveStatusEffectComponent, StatusEffectAppliedEvent>(OnWaveApplied);
        SubscribeLocalEvent<HueShiftStatusEffectComponent, StatusEffectAppliedEvent>(OnHueApplied);
    }

    private void OnWaveApplied(Entity<ScreenWaveStatusEffectComponent> ent, ref StatusEffectAppliedEvent args)
    {
        ent.Comp.AppliedTime = _timing.CurTime;
    }

    private void OnHueApplied(Entity<HueShiftStatusEffectComponent> ent, ref StatusEffectAppliedEvent args)
    {
        ent.Comp.AppliedTime = _timing.CurTime;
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
            return;

        var now = _timing.CurTime;

        var waveSpeed = 0f;
        var waves = EntityQueryEnumerator<ScreenWaveStatusEffectComponent, StatusEffectComponent>();
        while (waves.MoveNext(out var wave, out var effect))
        {
            if (effect.AppliedTo != player)
                continue;

            var amplitude = wave.Amplitude * GetFade(now, wave.AppliedTime, effect.EndEffectTime, wave.FadeIn, wave.FadeOut);
            if (amplitude <= _overlay.WaveAmplitude)
                continue;

            _overlay.WaveAmplitude = amplitude;
            _overlay.WaveFrequency = wave.Frequency;
            waveSpeed = wave.Speed;
        }

        var hueTurnsPerSecond = 0f;
        var hues = EntityQueryEnumerator<HueShiftStatusEffectComponent, StatusEffectComponent>();
        while (hues.MoveNext(out var hue, out var effect))
        {
            if (effect.AppliedTo != player)
                continue;

            var strength = hue.Strength * GetFade(now, hue.AppliedTime, effect.EndEffectTime, hue.FadeIn, hue.FadeOut);
            if (strength <= _overlay.HueStrength)
                continue;

            _overlay.HueStrength = strength;
            hueTurnsPerSecond = hue.Period > TimeSpan.Zero ? 1f / (float) hue.Period.TotalSeconds : 0f;
        }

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
    /// Strength from 0 to 1: rises during the fade in after the effect starts and falls during the fade out before it ends.
    /// </summary>
    private static float GetFade(TimeSpan now, TimeSpan applied, TimeSpan? end, TimeSpan fadeIn, TimeSpan fadeOut)
    {
        var fade = 1f;

        if (fadeIn > TimeSpan.Zero && applied > TimeSpan.Zero)
            fade = Math.Min(fade, (float) ((now - applied) / fadeIn));

        if (fadeOut > TimeSpan.Zero && end is { } endTime)
            fade = Math.Min(fade, (float) ((endTime - now) / fadeOut));

        return Math.Clamp(fade, 0f, 1f);
    }
}
