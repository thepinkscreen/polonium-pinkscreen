using Robust.Shared.Configuration;

namespace Content.Shared.CCVar;

public sealed partial class CCVars
{
    /// <summary>
    /// Turns off the waving of the screen during hallucinations and makes the colour shift weaker and still.
    /// </summary>
    public static readonly CVarDef<bool> HallucinationReducedMotion =
        CVarDef.Create("accessibility.hallucination_reduced_motion", false, CVar.CLIENTONLY | CVar.ARCHIVE);
}
