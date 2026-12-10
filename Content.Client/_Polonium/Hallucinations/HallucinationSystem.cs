using System.Numerics;
using Content.Shared._Polonium.Hallucinations;
using Content.Shared._Polonium.Hallucinations.Effects;
using Content.Shared.Effects;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Stealth;
using Content.Shared.Weapons.Melee;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Client._Polonium.Hallucinations;

/// <summary>
/// Shows the local player the hallucinations the server sends: sounds, popups and things only they can see.
/// </summary>
public sealed partial class HallucinationSystem : SharedHallucinationSystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedColorFlashEffectSystem _colorFlash = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedStealthSystem _stealth = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private TurfSystem _turf = default!;

    /// <summary>
    /// How many random tiles are tried when looking for a place for something to appear.
    /// </summary>
    private const int PlacementAttempts = 10;

    private readonly List<(TimeSpan Time, SoundSpecifier Sound, EntityCoordinates? Coordinates)> _queuedSounds = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<HallucinationEvent>(OnHallucination);
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(OnPlayerDetached);

        InitializeChase();
        InitializeDisguise();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_timing.IsFirstTimePredicted)
            return;

        var now = _timing.CurTime;
        var player = _player.LocalEntity;

        // The dead see nothing more. In crit they still roughly see what goes on around them, hallucinations included.
        if (player != null && MobState.IsDead(player.Value))
            player = null;

        for (var i = _queuedSounds.Count - 1; i >= 0; i--)
        {
            var (time, sound, coordinates) = _queuedSounds[i];
            if (now < time)
                continue;

            _queuedSounds.RemoveAt(i);
            if (player == null)
                continue;

            if (coordinates != null)
                _audio.PlayStatic(sound, player.Value, coordinates.Value);
            else
                _audio.PlayGlobal(sound, player.Value);
        }

        var query = EntityQueryEnumerator<HallucinationApparitionComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var apparition, out var xform))
        {
            // Left behind on another map, e.g. when the player's shuttle jumped away.
            if (player == null || now >= apparition.DespawnTime || xform.MapID != Transform(player.Value).MapID)
            {
                QueueDel(uid);
                continue;
            }

            if (TryComp<HallucinationChaseComponent>(uid, out var chase))
            {
                Chase((uid, chase), player.Value, now, frameTime);
                continue;
            }

            if (_transform.InRange(xform.Coordinates, Transform(player.Value).Coordinates, apparition.VanishDistance))
                QueueDel(uid);
        }

        var costumes = EntityQueryEnumerator<HallucinationCostumeComponent>();
        while (costumes.MoveNext(out var uid, out var costume))
        {
            if (player == null || now >= costume.EndTime || !UpdateCostume((uid, costume)))
                QueueDel(uid);
        }
    }

    private void OnHallucination(HallucinationEvent ev)
    {
        var target = GetEntity(ev.Target);
        if (target != _player.LocalEntity || !_proto.Resolve(ev.Hallucination, out var hallucination))
            return;

        foreach (var effect in hallucination.Effects)
        {
            switch (effect)
            {
                case HallucinationSoundEffect sound:
                    QueueSound(target, sound);
                    break;
                case HallucinationPopupEffect popup when popup.Messages.Count > 0:
                    _popup.PopupEntity(Loc.GetString(_random.Pick(popup.Messages)), target, popup.Type);
                    break;
                case HallucinationApparitionEffect apparition:
                    SpawnApparition(target, apparition);
                    break;
                case HallucinationDisguiseEffect disguise:
                    Disguise(target, disguise);
                    break;
            }
        }
    }

    private void OnPlayerDetached(LocalPlayerDetachedEvent ev)
    {
        _queuedSounds.Clear();

        var query = EntityQueryEnumerator<HallucinationApparitionComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            QueueDel(uid);
        }

        var costumes = EntityQueryEnumerator<HallucinationCostumeComponent>();
        while (costumes.MoveNext(out var uid, out _))
        {
            QueueDel(uid);
        }
    }

    private void QueueSound(EntityUid target, HallucinationSoundEffect sound)
    {
        EntityCoordinates? coordinates = sound.Positional
            ? Transform(target).Coordinates.Offset(RandomOffset(sound.MinDistance, sound.MaxDistance))
            : null;
        var count = _random.Next(sound.MinCount, Math.Max(sound.MinCount, sound.MaxCount) + 1);
        var now = _timing.CurTime;

        for (var i = 0; i < count; i++)
        {
            _queuedSounds.Add((now + sound.Delay * i, sound.Sound, coordinates));
        }
    }

    private void SpawnApparition(EntityUid target, HallucinationApparitionEffect effect)
    {
        if (!TryFindVisibleFreeTile(target, effect.MinDistance, effect.MaxDistance, out var coordinates))
            return;

        var uid = SpawnAtPosition(effect.Prototype, coordinates);
        if (TryComp<HallucinationApparitionComponent>(uid, out var apparition))
            apparition.DespawnTime = _timing.CurTime + apparition.Lifetime;

        if (effect.Sound != null)
            _audio.PlayStatic(effect.Sound, target, coordinates);
    }

    /// <summary>
    /// Finds the center of a random walkable tile the player can see, between the two distances.
    /// </summary>
    private bool TryFindVisibleFreeTile(EntityUid target, float minDistance, float maxDistance, out EntityCoordinates coordinates)
    {
        var origin = Transform(target).Coordinates;
        var originMap = _transform.ToMapCoordinates(origin);

        for (var i = 0; i < PlacementAttempts; i++)
        {
            var candidate = origin.Offset(RandomOffset(minDistance, maxDistance));
            if (!_turf.TryGetTileRef(candidate, out var tile)
                || _turf.IsSpace(tile.Value)
                || _turf.IsTileBlocked(tile.Value, CollisionGroup.Impassable))
                continue;

            coordinates = _turf.GetTileCenter(tile.Value);
            if (!Examine.InRangeUnOccluded(originMap, _transform.ToMapCoordinates(coordinates), maxDistance + 1f, null))
                continue;

            return true;
        }

        coordinates = default;
        return false;
    }

    private Vector2 RandomOffset(float minDistance, float maxDistance)
    {
        return _random.NextAngle().ToVec() * _random.NextFloat(minDistance, Math.Max(minDistance, maxDistance));
    }
}
