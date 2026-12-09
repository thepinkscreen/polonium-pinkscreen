using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;

namespace Content.Client._Polonium.Hallucinations;

/// <summary>
/// Waves the world and turns its colours for a hallucinating player.
/// <see cref="HallucinationScreenSystem"/> sets the strength every frame.
/// </summary>
public sealed partial class HallucinationScreenOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> Shader = "PoloniumHallucination";

    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool RequestScreenTexture => true;

    private readonly ShaderInstance _shader;

    public float WaveAmplitude;
    public float WaveFrequency;
    public float WaveTime;
    public float HueAngle;
    public float HueStrength;

    public HallucinationScreenOverlay(IPrototypeManager prototypes)
    {
        _shader = prototypes.Index(Shader).InstanceUnique();
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        return WaveAmplitude > 0f || HueStrength > 0f;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null)
            return;

        _shader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
        _shader.SetParameter("waveAmplitude", WaveAmplitude);
        _shader.SetParameter("waveFrequency", WaveFrequency);
        _shader.SetParameter("waveTime", WaveTime);
        _shader.SetParameter("hueAngle", HueAngle);
        _shader.SetParameter("hueStrength", HueStrength);

        var handle = args.WorldHandle;
        handle.UseShader(_shader);
        handle.DrawRect(args.WorldBounds, Color.White);
        handle.UseShader(null);
    }
}
