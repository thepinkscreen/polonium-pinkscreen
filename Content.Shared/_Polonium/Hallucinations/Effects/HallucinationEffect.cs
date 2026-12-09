namespace Content.Shared._Polonium.Hallucinations.Effects;

/// <summary>
/// One part of a <see cref="HallucinationPrototype"/>. Only the hallucinating player perceives it.
/// </summary>
[ImplicitDataDefinitionForInheritors]
public abstract partial class HallucinationEffect
{
    /// <summary>
    /// Whether the server runs this effect. The hallucinating client runs all the others.
    /// </summary>
    public virtual bool ServerSide => false;
}
