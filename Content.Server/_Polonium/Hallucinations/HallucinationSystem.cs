using Content.Server.Administration.Logs;
using Content.Server.Chat.Managers;
using Content.Server.Chat.Systems;
using Content.Shared._Polonium.Body;
using Content.Shared._Polonium.Hallucinations;
using Content.Shared._Polonium.Hallucinations.Effects;
using Content.Shared.Chat;
using Content.Shared.Database;
using Content.Shared.Humanoid;
using Content.Shared.Random.Helpers;
using Content.Shared.StatusEffectNew;
using Content.Shared.StatusEffectNew.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Polonium.Hallucinations;

/// <summary>
/// Decides when a hallucinating player hallucinates and what. Runs the server side of a hallucination
/// (fake speech, status effects) and sends the rest only to that player's client.
/// </summary>
public sealed partial class HallucinationSystem : SharedHallucinationSystem
{
    [Dependency] private IAdminLogManager _adminLog = default!;
    [Dependency] private IChatManager _chatManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private StatusEffectsSystem _statusEffects = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    /// <summary>
    /// How many hallucinations are tried when the picked one can't happen, e.g. a voice with nobody around.
    /// </summary>
    private const int PickAttempts = 3;

    private readonly HashSet<Entity<HumanoidProfileComponent>> _nearbyHumanoids = new();
    private readonly List<EntityUid> _people = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<HallucinationStatusEffectComponent, StatusEffectEndTimeUpdatedEvent>(OnEndTimeUpdated);
    }

    /// <summary>
    /// Cuts the effect down to <see cref="HallucinationStatusEffectComponent.MaxDuration"/> whenever time is added.
    /// </summary>
    private void OnEndTimeUpdated(Entity<HallucinationStatusEffectComponent> ent, ref StatusEffectEndTimeUpdatedEvent args)
    {
        if (ent.Comp.MaxDuration is not { } maxDuration
            || args.EndTime is not { } endTime
            || endTime - _timing.CurTime <= maxDuration
            || Prototype(ent) is not { } proto)
            return;

        _statusEffects.TrySetStatusEffectDuration(args.Target, proto.ID, maxDuration);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<HallucinationStatusEffectComponent, StatusEffectComponent>();
        while (query.MoveNext(out var uid, out var hallucination, out var effect))
        {
            if (effect.AppliedTo is not { } target || now < effect.StartEffectTime)
                continue;

            if (hallucination.NextHallucination is not { } next)
            {
                hallucination.NextHallucination = now + _random.Next(hallucination.MaxFirstDelay);
                continue;
            }

            if (now < next)
                continue;

            var remaining = effect.EndEffectTime is { } end ? end - now : TimeSpan.MaxValue;
            var tier = GetTier(hallucination, remaining);
            var multiplier = tier?.IntervalMultiplier ?? 1f;
            hallucination.NextHallucination = now + _random.Next(hallucination.MinInterval, hallucination.MaxInterval) * multiplier;

            if (tier == null || !CanHallucinate(target))
                continue;

            for (var i = 0; i < tier.Count; i++)
            {
                TryHallucinateFromPool(target, tier.Pool);
            }
        }
    }

    /// <summary>
    /// Returns the strongest tier whose <see cref="HallucinationTier.MinRemaining"/> the remaining time reaches,
    /// or null if none does.
    /// </summary>
    public static HallucinationTier? GetTier(HallucinationStatusEffectComponent hallucination, TimeSpan remaining)
    {
        HallucinationTier? best = null;
        foreach (var tier in hallucination.Tiers)
        {
            if (remaining < tier.MinRemaining)
                continue;

            if (best == null || tier.MinRemaining > best.MinRemaining)
                best = tier;
        }

        return best;
    }

    /// <summary>
    /// Shows the player a random hallucination from the pool. Tries a few times if the picked one can't happen.
    /// </summary>
    public bool TryHallucinateFromPool(Entity<ActorComponent?> target, ProtoId<HallucinationPoolPrototype> poolId)
    {
        if (!Resolve(target, ref target.Comp, false)
            || !_proto.Resolve(poolId, out var pool)
            || pool.Weights.Count == 0)
            return false;

        for (var i = 0; i < PickAttempts; i++)
        {
            if (TryHallucinate(target, _random.Pick(pool.Weights)))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Shows the player one hallucination. Fails if the player isn't controlled by anyone
    /// or the hallucination needs something that isn't there, e.g. somebody to speak.
    /// </summary>
    public bool TryHallucinate(Entity<ActorComponent?> target, ProtoId<HallucinationPrototype> hallucinationId)
    {
        if (!Resolve(target, ref target.Comp, false)
            || !_proto.Resolve(hallucinationId, out var hallucination))
            return false;

        // Check everything first, so a hallucination never happens only halfway.
        EntityUid? speaker = null;
        var hasClientEffects = false;
        foreach (var effect in hallucination.Effects)
        {
            if (!effect.ServerSide)
                hasClientEffects = true;

            if (effect is HallucinationSpeechEffect speech
                && speaker == null
                && !TryPickPerson(target, speech.Range, out speaker))
                return false;

            // A disguise needs somebody to put it on.
            if (effect is HallucinationDisguiseEffect disguise && !TryPickPerson(target, disguise.Range, out _))
                return false;
        }

        foreach (var effect in hallucination.Effects)
        {
            switch (effect)
            {
                case HallucinationSpeechEffect speech when speaker != null:
                    FakeSpeech(target, speaker.Value, speech, target.Comp.PlayerSession);
                    break;
                case HallucinationStatusEffect status:
                    _statusEffects.TryUpdateStatusEffectDuration(target, status.EffectProto, status.Duration);
                    break;
                // The player may attack somebody they see as a monster, admins need to know when that could happen.
                case HallucinationDisguiseEffect disguise:
                    _adminLog.Add(LogType.Hallucination, LogImpact.Medium,
                        $"{ToPrettyString(target):player} hallucinates up to {disguise.MaxTargets} people nearby as monsters for {disguise.Duration.TotalSeconds} seconds");
                    break;
            }
        }

        if (hasClientEffects)
            RaiseNetworkEvent(new HallucinationEvent(GetNetEntity(target), hallucinationId), target.Comp.PlayerSession);

        return true;
    }

    private bool CanHallucinate(EntityUid target)
    {
        return HasComp<ActorComponent>(target) && !MobState.IsIncapacitated(target);
    }

    /// <summary>
    /// Picks a random person near the player that a hallucination may use.
    /// Whether they could really speak isn't checked: CanSpeak has side effects (popups for the muted, it uses up
    /// a sleeper's crit speech), and a muzzled person "speaking" is a fair hint for the player that they hallucinate.
    /// </summary>
    private bool TryPickPerson(EntityUid target, float range, out EntityUid? person)
    {
        person = null;
        _nearbyHumanoids.Clear();
        _people.Clear();
        _lookup.GetEntitiesInRange(Transform(target).Coordinates, range, _nearbyHumanoids);

        foreach (var humanoid in _nearbyHumanoids)
        {
            if (!CanUsePerson(target, humanoid, range))
                continue;

            _people.Add(humanoid);
        }

        if (_people.Count == 0)
            return false;

        person = _random.Pick(_people);
        return true;
    }

    /// <summary>
    /// Puts a line in the player's chat, and a speech bubble over the speaker, as if the speaker said it.
    /// Only the player gets it.
    /// </summary>
    private void FakeSpeech(EntityUid target, EntityUid speaker, HallucinationSpeechEffect speech, ICommonSession session)
    {
        if (!_proto.Resolve(speech.Messages, out var dataset) || dataset.Values.Count == 0)
            return;

        var fullName = Name(target);
        var spaceIndex = fullName.IndexOf(' ');
        var firstName = spaceIndex > 0 ? fullName[..spaceIndex] : fullName;

        // Goes through the same steps as real speech (accent, voice name, the listener's hearing), so it looks the same.
        var message = Loc.GetString(dataset.Values[_random.Next(dataset.Values.Count)], ("name", firstName), ("target", target));
        message = _chat.TransformSpeech(speaker, message);
        if (message.Length == 0)
            return;

        var wrapped = _chat.WrapSpeech(speaker, message, null, out _);
        var distance = (_transform.GetWorldPosition(target) - _transform.GetWorldPosition(speaker)).Length();
        var heard = new ListenerHearsMessageEvent(ChatChannel.Local, distance, message, wrapped);
        RaiseLocalEvent(target, ref heard);

        _chatManager.ChatMessageToOne(ChatChannel.Local, heard.Message, heard.WrappedMessage, speaker, false, session.Channel);
    }
}
