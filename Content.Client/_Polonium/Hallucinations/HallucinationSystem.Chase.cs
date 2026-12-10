using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared._Polonium.Hallucinations;
using Content.Shared.Physics;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Client.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Client._Polonium.Hallucinations;

public sealed partial class HallucinationSystem
{
    /// <summary>
    /// Width of the arc shown when a chasing apparition attacks, the default of real melee weapons.
    /// </summary>
    private static readonly Angle AttackArc = Angle.FromDegrees(60);

    /// <summary>
    /// How close in tiles to an apparition the player has to click for a light attack to hit it.
    /// It can't be clicked itself: it exists only on this client, so the server would reject the target.
    /// </summary>
    private const float LightAttackHitRadius = 0.6f;

    private readonly List<EntityUid> _flashTargets = new();

    private void InitializeChase()
    {
        // The player's own attacks, raised locally as they are predicted.
        SubscribeLocalEvent<LightAttackEvent>(OnLightAttack);
        SubscribeLocalEvent<HeavyAttackEvent>(OnHeavyAttack);
    }

    /// <summary>
    /// Moves a chasing apparition straight at the player and attacks them once it's close.
    /// It doesn't go through walls: it waits until the way is free.
    /// </summary>
    private void Chase(Entity<HallucinationChaseComponent> ent, EntityUid player, TimeSpan now, float frameTime)
    {
        var position = _transform.GetWorldPosition(ent);
        var playerPosition = _transform.GetWorldPosition(player);
        var toPlayer = playerPosition - position;
        var distance = toPlayer.Length();
        if (distance <= 0f)
            return;

        var direction = toPlayer / distance;
        _transform.SetWorldRotation(ent, direction.ToWorldAngle());

        if (distance <= ent.Comp.AttackRange)
        {
            if (now >= ent.Comp.NextAttack)
                FakeAttack(ent, player, playerPosition, now);

            return;
        }

        var next = position + direction * MathF.Min(ent.Comp.Speed * frameTime, distance - ent.Comp.AttackRange);
        var nextCoordinates = _transform.ToCoordinates(new MapCoordinates(next, Transform(ent).MapID));
        if (_turf.TryGetTileRef(nextCoordinates, out var tile) && _turf.IsTileBlocked(tile.Value, CollisionGroup.Impassable))
            return;

        _transform.SetWorldPosition(ent, next);
    }

    /// <summary>
    /// Plays everything a real melee hit shows the victim: the lunge, the weapon arc, the hit sound and the red flash.
    /// Nothing is sent to the server and no damage is done.
    /// </summary>
    private void FakeAttack(Entity<HallucinationChaseComponent> ent, EntityUid player, Vector2 playerPosition, TimeSpan now)
    {
        ent.Comp.NextAttack = now + ent.Comp.AttackInterval;

        // Same maths as the real lunge: the target's position in the attacker's own frame.
        var xform = Transform(ent);
        var localPos = Vector2.Transform(playerPosition, _transform.GetInvWorldMatrix(xform));
        localPos = xform.LocalRotation.RotateVec(localPos);
        _melee.DoLunge(ent, ent, AttackArc, localPos, ent.Comp.AttackAnimation, predicted: false);

        if (ent.Comp.HitSound != null)
            _audio.PlayGlobal(ent.Comp.HitSound, player);

        _flashTargets.Clear();
        _flashTargets.Add(player);
        _colorFlash.RaiseEffect(Color.Red, _flashTargets, Filter.Local());
    }

    private void OnLightAttack(LightAttackEvent ev)
    {
        if (!_timing.IsFirstTimePredicted
            || _player.LocalEntity is not { } player
            || !TryGetAttack(player, ev.Weapon, ev.Coordinates, out var playerPosition, out var aim, out var melee))
            return;

        var query = EntityQueryEnumerator<HallucinationChaseComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out _, out var sprite))
        {
            var position = _transform.GetWorldPosition(uid);
            if (Vector2.Distance(position, playerPosition) > melee.Range)
                continue;

            // Clicking anywhere on what the player sees hits it, also when its sprite is drawn off its position.
            if (Vector2.Distance(position, aim) <= LightAttackHitRadius
                || _sprite.CalculateBounds((uid, sprite), position, _transform.GetWorldRotation(uid), _eye.CurrentEye.Rotation).Contains(aim))
                QueueDel(uid);
        }
    }

    private void OnHeavyAttack(HeavyAttackEvent ev)
    {
        if (!_timing.IsFirstTimePredicted
            || _player.LocalEntity is not { } player
            || !TryGetAttack(player, ev.Weapon, ev.Coordinates, out var playerPosition, out var aim, out var melee))
            return;

        var aimAngle = (aim - playerPosition).ToWorldAngle();
        var query = EntityQueryEnumerator<HallucinationChaseComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            var toApparition = _transform.GetWorldPosition(uid) - playerPosition;
            if (toApparition.Length() <= melee.Range
                && Math.Abs(Angle.ShortestDistance(aimAngle, toApparition.ToWorldAngle()).Theta) <= melee.Angle.Theta / 2)
                QueueDel(uid);
        }
    }

    /// <summary>
    /// Gets where the player attacked from, where they aimed and with what, in world positions.
    /// </summary>
    private bool TryGetAttack(EntityUid player,
        NetEntity weapon,
        NetCoordinates coordinates,
        out Vector2 playerPosition,
        out Vector2 aim,
        [NotNullWhen(true)] out MeleeWeaponComponent? melee)
    {
        playerPosition = default;
        aim = default;

        if (!TryComp(GetEntity(weapon), out melee))
            return false;

        var aimCoordinates = _transform.ToMapCoordinates(GetCoordinates(coordinates));
        var playerCoordinates = _transform.GetMapCoordinates(player);
        if (aimCoordinates.MapId != playerCoordinates.MapId)
            return false;

        playerPosition = playerCoordinates.Position;
        aim = aimCoordinates.Position;
        return true;
    }
}
