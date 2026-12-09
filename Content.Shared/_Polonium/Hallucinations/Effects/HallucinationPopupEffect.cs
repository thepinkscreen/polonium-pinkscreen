using Content.Shared.Popups;

namespace Content.Shared._Polonium.Hallucinations.Effects;

/// <summary>
/// Shows the hallucinating player a popup over themselves, e.g. a prick they never felt.
/// </summary>
public sealed partial class HallucinationPopupEffect : HallucinationEffect
{
    /// <summary>
    /// Messages to pick one from.
    /// </summary>
    [DataField(required: true)]
    public List<LocId> Messages = new();

    /// <summary>
    /// How the popup looks.
    /// </summary>
    [DataField]
    public PopupType Type = PopupType.Medium;
}
