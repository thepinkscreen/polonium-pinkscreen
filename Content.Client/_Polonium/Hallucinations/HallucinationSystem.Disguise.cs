using System.Numerics;
using Content.Client._Polonium.Perception;
using Content.Client.Effects;
using Content.Client.Stealth;
using Content.Shared._Polonium.Hallucinations;
using Content.Shared._Polonium.Hallucinations.Effects;
using Content.Shared.Chat;
using Content.Shared.Effects;
using Content.Shared.Humanoid;
using Content.Shared.Polymorph.Components;
using Content.Shared.Stealth.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Client._Polonium.Hallucinations;

public sealed partial class HallucinationSystem
{
    /// <summary>
    /// Chat channels heard straight from the speaker, where a disguised person shows under their costume's name.
    /// </summary>
    private const ChatChannel DisguisedChannels = ChatChannel.Local | ChatChannel.Whisper | ChatChannel.Emotes;

    private const string NameTagStart = "[Name]";
    private const string NameTagEnd = "[/Name]";
    private const string EmoteWrapMessage = "chat-manager-entity-me-wrap-message";

    private readonly HashSet<Entity<HumanoidProfileComponent>> _nearbyHumanoids = new();
    private readonly List<EntityUid> _disguiseCandidates = new();

    private void InitializeDisguise()
    {
        SubscribeLocalEvent<HallucinationCostumeComponent, ComponentShutdown>(OnCostumeShutdown);
        SubscribeLocalEvent<HallucinationDisguisedComponent, GetFlashEffectTargetEvent>(OnGetFlashEffectTarget);
        SubscribeLocalEvent<HallucinationDisguisedComponent, BeforePostShaderRenderEvent>(OnDisguisedShaderRender,
            after: [typeof(StealthSystem)]);
        SubscribeLocalEvent<GetSeenEntityEvent>(OnGetSeenEntity);
        SubscribeLocalEvent<ChatMessageReceivedEvent>(OnChatMessageReceived);
    }

    /// <summary>
    /// Puts costumes on random people the player can see. Their real sprite is made see-through
    /// instead of hidden, so the player can still click them.
    /// </summary>
    private void Disguise(EntityUid player, HallucinationDisguiseEffect effect)
    {
        if (effect.Costumes.Count == 0)
            return;

        _nearbyHumanoids.Clear();
        _disguiseCandidates.Clear();
        _lookup.GetEntitiesInRange(Transform(player).Coordinates, effect.Range, _nearbyHumanoids);
        foreach (var humanoid in _nearbyHumanoids)
        {
            // A running hit flash would fade the sprite back to its visible colour under the costume.
            if (!CanUsePerson(player, humanoid, effect.Range)
                || HasComp<HallucinationDisguisedComponent>(humanoid)
                || HasComp<ColorFlashEffectComponent>(humanoid)
                || !TryComp<SpriteComponent>(humanoid, out var sprite)
                || !sprite.Visible)
                continue;

            _disguiseCandidates.Add(humanoid);
        }

        _random.Shuffle(_disguiseCandidates);
        var endTime = _timing.CurTime + effect.Duration;
        var count = Math.Min(effect.MaxTargets, _disguiseCandidates.Count);
        for (var i = 0; i < count; i++)
        {
            var disguised = _disguiseCandidates[i];
            var sprite = Comp<SpriteComponent>(disguised);
            var uid = SpawnAttachedTo(_random.Pick(effect.Costumes), new EntityCoordinates(disguised, Vector2.Zero));
            var costume = EnsureComp<HallucinationCostumeComponent>(uid);
            costume.Disguised = disguised;
            costume.OriginalColor = sprite.Color;
            costume.EndTime = endTime;
            AddComp<HallucinationDisguisedComponent>(disguised).Costume = uid;
            _sprite.SetColor((disguised, sprite), sprite.Color.WithAlpha(0f));
        }
    }

    private void OnCostumeShutdown(Entity<HallucinationCostumeComponent> ent, ref ComponentShutdown args)
    {
        var disguised = ent.Comp.Disguised;
        if (TerminatingOrDeleted(disguised))
            return;

        RemCompDeferred<HallucinationDisguisedComponent>(disguised);

        // Only undo our own change, the alpha: something else, e.g. stealth, may have recoloured the sprite meanwhile.
        if (TryComp<SpriteComponent>(disguised, out var sprite) && sprite.Color.A == 0f)
            _sprite.SetColor((disguised, sprite), sprite.Color.WithAlpha(ent.Comp.OriginalColor.A));
    }

    /// <summary>
    /// Keeps a costume in step with the person under it. Returns false if the costume must go away.
    /// </summary>
    private bool UpdateCostume(Entity<HallucinationCostumeComponent> ent)
    {
        var disguised = ent.Comp.Disguised;

        // Turned into an object with a chameleon projector: the player sees that object, not a monster.
        // Fell down: a monster standing over a body nobody can see would hide a patient.
        if (TerminatingOrDeleted(disguised)
            || HasComp<ChameleonDisguisedComponent>(disguised)
            || MobState.IsIncapacitated(disguised))
            return false;

        // Stealth resets the colour when it turns off, which would show the real person under the costume.
        if (TryComp<SpriteComponent>(disguised, out var sprite) && sprite.Color.A != 0f)
            _sprite.SetColor((disguised, sprite), sprite.Color.WithAlpha(0f));

        // A person who cloaks takes the costume with them, or it would show where they hide.
        if (TryComp<StealthComponent>(disguised, out var stealth) && stealth.Enabled)
        {
            var costumeStealth = EnsureComp<StealthComponent>(ent);
            _stealth.SetVisibility(ent, _stealth.GetVisibility(disguised, stealth), costumeStealth);
        }
        else
        {
            RemComp<StealthComponent>(ent);
        }

        return true;
    }

    /// <summary>
    /// Stealth makes the sprite visible again every time it draws it, so the person stays hidden under their costume.
    /// </summary>
    private void OnDisguisedShaderRender(Entity<HallucinationDisguisedComponent> ent, ref BeforePostShaderRenderEvent args)
    {
        _sprite.SetColor((ent, args.Sprite), args.Sprite.Color.WithAlpha(0f));
    }

    /// <summary>
    /// The see-through person must not flash red when hit: their costume does instead.
    /// </summary>
    private void OnGetFlashEffectTarget(Entity<HallucinationDisguisedComponent> ent, ref GetFlashEffectTargetEvent args)
    {
        args.Target = ent.Comp.Costume;
    }

    /// <summary>
    /// Examining or right-clicking a disguised person shows their costume.
    /// </summary>
    private void OnGetSeenEntity(ref GetSeenEntityEvent args)
    {
        if (args.Viewer == _player.LocalEntity && TryComp<HallucinationDisguisedComponent>(args.Target, out var disguised))
            args.Target = disguised.Costume;
    }

    /// <summary>
    /// What a disguised person says shows under their costume's name.
    /// </summary>
    private void OnChatMessageReceived(ref ChatMessageReceivedEvent ev)
    {
        var message = ev.Message;
        if ((message.Channel & DisguisedChannels) == 0
            || !TryGetEntity(message.SenderEntity, out var sender)
            || !TryComp<HallucinationDisguisedComponent>(sender, out var disguised))
            return;

        // Emotes have no name tag, so the whole line is built again as if the costume did the emote.
        if (message.Channel == ChatChannel.Emotes)
        {
            message.WrappedMessage = Loc.GetString(EmoteWrapMessage,
                ("entityName", FormattedMessage.EscapeText(Name(disguised.Costume))),
                ("entity", disguised.Costume),
                ("message", FormattedMessage.RemoveMarkupPermissive(message.Message)));
            ev.NameReplaced = true;
            return;
        }

        var wrapped = message.WrappedMessage;
        var start = wrapped.IndexOf(NameTagStart, StringComparison.Ordinal);
        var end = wrapped.IndexOf(NameTagEnd, StringComparison.Ordinal);
        if (start < 0 || end < start)
            return;

        start += NameTagStart.Length;
        message.WrappedMessage = wrapped[..start] + FormattedMessage.EscapeText(Name(disguised.Costume)) + wrapped[end..];
        ev.NameReplaced = true;
    }
}
