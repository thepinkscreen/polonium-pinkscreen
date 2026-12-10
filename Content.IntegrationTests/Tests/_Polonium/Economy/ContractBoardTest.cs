using Content.IntegrationTests.Fixtures;
using Content.Server._Polonium.Economy;
using Content.Shared._Polonium.Economy;
using Content.Shared.Mind;
using Content.Shared.Roles;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Polonium.Economy;

[TestFixture]
[TestOf(typeof(ContractBoardSystem))]
public sealed class ContractBoardTest : GameTest
{
    private static readonly ProtoId<JobPrototype> Passenger = "Passenger";

    /// <summary>
    /// Posting takes the reward and the fee; withdrawing an open contract returns the reward; the reward reaches
    /// whoever took the contract only when the poster confirms; an arbiter settles taken contracts of others.
    /// </summary>
    [Test]
    public async Task RewardWaitsOnTheBoard()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;

        var bank = entMan.System<PersonalBankSystem>();
        var contracts = entMan.System<ContractBoardSystem>();

        await server.WaitAssertion(() =>
        {
            var stationUid = entMan.Spawn();
            Entity<PersonalBankComponent> station = (stationUid, entMan.AddComponent<PersonalBankComponent>(stationUid));
            var user = entMan.Spawn(null, MapCoordinates.Nullspace);

            var poster = OpenAccount(entMan, bank, station, "Zleceniodawca");
            var taker = OpenAccount(entMan, bank, station, "Wykonawca");
            var arbiter = OpenAccount(entMan, bank, station, "Kierownik");
            bank.AdjustBalance(station, poster, 1000 - poster.Balance, PersonalBankTransactionKind.AdminAdjustment);
            var takerStart = taker.Balance;

            Assert.Multiple(() =>
            {
                Assert.That(contracts.TryPost(station, poster, " ", "", 100, user), Is.Not.Null, "A contract needs a title.");
                Assert.That(contracts.TryPost(station, poster, "Tanie", "", contracts.MinReward - 1, user), Is.Not.Null, "The reward has a minimum.");
                Assert.That(contracts.TryPost(station, poster, "Za drogie", "", 5000, user), Is.Not.Null, "The poster must afford it.");
                Assert.That(contracts.TryPost(station, poster, "Za drogie", "", int.MaxValue, user), Is.Not.Null, "A huge reward doesn't overflow.");
                Assert.That(poster.Balance, Is.EqualTo(1000), "Nothing is charged for a refused contract.");

                Assert.That(contracts.TryPost(station, poster, "Przynieś kawę", "Do mostka", 100, user), Is.Null);
                var fee = contracts.GetFee(100);
                Assert.That(poster.Balance, Is.EqualTo(1000 - 100 - fee), "The reward and the fee leave the account.");

                var contract = contracts.GetContracts(stationUid)[0];
                Assert.That(contracts.TryAct(station, poster, contract.Id, contract.Revision, BankContractAction.Take, false, user), Is.Not.Null,
                    "The poster can't take their own contract.");
                Assert.That(contracts.TryAct(station, poster, contract.Id, contract.Revision, BankContractAction.Cancel, false, user), Is.Null);
                Assert.That(poster.Balance, Is.EqualTo(1000 - fee), "Withdrawing returns the reward but not the fee.");
                Assert.That(contracts.GetContracts(stationUid), Is.Empty);

                Assert.That(contracts.TryPost(station, poster, "Napraw okno", "", 200, user), Is.Null);
                contract = contracts.GetContracts(stationUid)[0];
                var seenOpen = contract.Revision;
                Assert.That(contracts.TryAct(station, taker, contract.Id, contract.Revision, BankContractAction.Take, false, user), Is.Null);
                Assert.That(contracts.TryAct(station, poster, contract.Id, seenOpen, BankContractAction.Confirm, false, user), Is.Not.Null,
                    "Confirming refuses a contract that changed since the poster's PDA showed it.");
                Assert.That(contracts.TryAct(station, poster, contract.Id, contract.Revision, BankContractAction.Cancel, false, user), Is.Not.Null,
                    "A taken contract can't be withdrawn.");
                Assert.That(contracts.TryAct(station, taker, contract.Id, contract.Revision, BankContractAction.Confirm, false, user), Is.Not.Null,
                    "Only the poster confirms.");
                Assert.That(contracts.TryAct(station, poster, contract.Id, contract.Revision, BankContractAction.Confirm, false, user), Is.Null);
                Assert.That(taker.Balance, Is.EqualTo(takerStart + 200), "The reward goes to whoever took the contract.");

                Assert.That(contracts.TryPost(station, poster, "Sporne", "", 50, user), Is.Null);
                contract = contracts.GetContracts(stationUid)[0];
                Assert.That(contracts.TryAct(station, taker, contract.Id, contract.Revision, BankContractAction.Take, false, user), Is.Null);
                Assert.That(contracts.TryAct(station, arbiter, contract.Id, contract.Revision, BankContractAction.PayTaker, false, user), Is.Not.Null,
                    "Only an arbiter settles disputes.");
                Assert.That(contracts.TryAct(station, taker, contract.Id, contract.Revision, BankContractAction.PayTaker, true, user), Is.Not.Null,
                    "An arbiter can't settle their own contract.");
                Assert.That(contracts.TryAct(station, arbiter, contract.Id, contract.Revision, BankContractAction.PayTaker, true, user), Is.Null);
                Assert.That(taker.Balance, Is.EqualTo(takerStart + 250));
            });
        });
    }

    private static PersonalBankAccount OpenAccount(IEntityManager entMan,
        PersonalBankSystem bank,
        Entity<PersonalBankComponent> station,
        string name)
    {
        var mind = entMan.System<SharedMindSystem>().CreateMind(null, name);
        return bank.OpenAccount(station, name, Passenger, null, mind, null);
    }
}
