using Content.IntegrationTests.Fixtures;
using Content.Server._Polonium.Hallucinations;
using Content.Shared._Polonium.Hallucinations;
using Content.Shared.StatusEffectNew;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Polonium.Hallucinations;

/// <summary>
/// Hallucinations get worse the longer the effect has left, need a player to see them,
/// and a voice needs somebody nearby to speak.
/// </summary>
[TestFixture]
public sealed class HallucinationTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId Hallucinations = "StatusEffectPoloniumHallucinations";
    private static readonly EntProtoId ScreenWave = "StatusEffectPoloniumScreenWave";
    private static readonly ProtoId<HallucinationPrototype> Voice = "PoloniumHallucinationVoice";
    private static readonly ProtoId<HallucinationPrototype> Waves = "PoloniumHallucinationWaves";
    private static readonly ProtoId<HallucinationPoolPrototype> Mild = "PoloniumHallucinationsMild";
    private static readonly ProtoId<HallucinationPoolPrototype> Moderate = "PoloniumHallucinationsModerate";
    private static readonly ProtoId<HallucinationPoolPrototype> Severe = "PoloniumHallucinationsSevere";

    [Test]
    public async Task TierFollowsRemainingTime()
    {
        var map = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var mob = SEntMan.SpawnAtPosition("MobHuman", map.GridCoords);
            Assert.That(SEntMan.System<StatusEffectsSystem>()
                .TryAddStatusEffectDuration(mob, Hallucinations, out var effect, TimeSpan.FromSeconds(10)));

            var hallucination = SEntMan.GetComponent<HallucinationStatusEffectComponent>(effect!.Value);
            Assert.Multiple(() =>
            {
                Assert.That(HallucinationSystem.GetTier(hallucination, TimeSpan.FromSeconds(5))?.Pool, Is.EqualTo(Mild));
                Assert.That(HallucinationSystem.GetTier(hallucination, TimeSpan.FromSeconds(30))?.Pool, Is.EqualTo(Moderate));
                Assert.That(HallucinationSystem.GetTier(hallucination, TimeSpan.FromSeconds(100))?.Pool, Is.EqualTo(Severe));
            });
        });
    }

    [Test]
    public async Task NeedsAPlayerToSeeIt()
    {
        var map = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var hallucinations = SEntMan.System<HallucinationSystem>();
            var statusEffects = SEntMan.System<StatusEffectsSystem>();
            var nobody = SEntMan.SpawnAtPosition("MobHuman", map.GridCoords);
            var player = SEntMan.SpawnAtPosition("MobHuman", map.GridCoords);
            Server.ResolveDependency<ISharedPlayerManager>().SetAttachedEntity(ServerSession!, player);

            Assert.Multiple(() =>
            {
                Assert.That(hallucinations.TryHallucinate(nobody, Waves), Is.False, "Nobody controls this mob.");
                Assert.That(statusEffects.HasStatusEffect(nobody, ScreenWave), Is.False);
                Assert.That(hallucinations.TryHallucinate(player, Waves), Is.True);
                Assert.That(statusEffects.HasStatusEffect(player, ScreenWave), Is.True);
            });
        });
    }

    [Test]
    public async Task VoiceNeedsSomebodyNearby()
    {
        var map = await Pair.CreateTestMap();
        EntityUid player = default;

        await Server.WaitAssertion(() =>
        {
            player = SEntMan.SpawnAtPosition("MobHuman", map.GridCoords);
            Server.ResolveDependency<ISharedPlayerManager>().SetAttachedEntity(ServerSession!, player);

            Assert.That(SEntMan.System<HallucinationSystem>().TryHallucinate(player, Voice), Is.False, "Nobody is around to speak.");

            SEntMan.SpawnAtPosition("MobHuman", map.GridCoords);
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<HallucinationSystem>().TryHallucinate(player, Voice), Is.True);
        });
    }
}
