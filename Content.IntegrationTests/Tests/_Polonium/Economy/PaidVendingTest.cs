using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._Polonium.Economy;
using Content.Server.Cargo.Systems;
using Content.Shared.Power.EntitySystems;
using Content.Server.Station.Systems;
using Content.Server.VendingMachines;
using Content.Server.VendingMachines.Components;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared._Polonium.Economy;
using Content.Shared.Cargo.Components;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.CartridgeLoader;
using Content.Shared.CartridgeLoader.Cartridges;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Stacks;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Content.Shared.Station.Components;
using Content.Shared.Stunnable;
using Content.Shared.VendingMachines;
using Content.Shared.VendingMachines.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Polonium.Economy;

[TestFixture]
[TestOf(typeof(PaidVendingSystem))]
public sealed class PaidVendingTest : GameTest
{
    private static readonly ProtoId<JobPrototype> Engineer = "StationEngineer";
    private static readonly ProtoId<CargoAccountPrototype> Service = "Service";
    private static readonly EntProtoId IdCard = "PassengerIDCard";
    private static readonly EntProtoId DetectivePda = "DetectivePDA";
    private static readonly EntProtoId Mob = "MobHuman";
    private static readonly EntProtoId Cigs = "VendingMachineCigs";
    private static readonly EntProtoId CigPack = "CigPackGreen";
    private static readonly EntProtoId Cash = "SpaceCash100";
    private static readonly EntProtoId[] CookedSnacks = ["FoodSnackPopcorn", "FoodSnackChocolateBar"];
    private static readonly ProtoId<DamageTypePrototype> Blunt = "Blunt";

    /// <summary>
    /// The prisoner vendor inherits the paid component from the snack machine, so its items must stay unpriced.
    /// </summary>
    private static readonly EntProtoId Sustenance = "VendingMachineSustenance";

    /// <summary>
    /// Hydroponics' seed vendor inherits the paid component from the public one, but botanists don't pay for work seeds.
    /// </summary>
    private static readonly EntProtoId HydroponicsSeeds = "VendingMachineSeeds";

    private const double SellValueMargin = 1.25;

    /// <summary>
    /// Every item a paid machine can sell has a price, the price is above its cargo sell value,
    /// and the prisoner and Hydroponics vendors stay free.
    /// </summary>
    [Test]
    public async Task PaidMachinesHavePrices()
    {
        var server = Pair.Server;
        var protoMan = server.ProtoMan;
        var compFact = server.ResolveDependency<IComponentFactory>();

        await server.WaitAssertion(() =>
        {
            var paid = server.EntMan.System<PaidVendingSystem>();
            var pricing = server.EntMan.System<PricingSystem>();
            var vendingName = compFact.GetComponentName<VendingMachineComponent>();
            var checkedItems = new HashSet<string>();

            Assert.Multiple(() =>
            {
                foreach (var proto in protoMan.EnumeratePrototypes<EntityPrototype>())
                {
                    if (proto.Abstract
                        || !proto.TryComp<PaidVendingMachineComponent>(out var paidMachine, compFact)
                        || !proto.TryGetComponent<VendingMachineComponent>(vendingName, out var vending)
                        || !protoMan.TryIndex(vending.PackPrototypeId, out var pack))
                        continue;

                    var items = pack.StartingInventory.Keys
                        .Concat(pack.ContrabandInventory?.Keys ?? Enumerable.Empty<EntProtoId>())
                        .Concat(pack.EmaggedInventory?.Keys ?? Enumerable.Empty<EntProtoId>());

                    foreach (var item in items)
                    {
                        var price = paid.GetPrice(paidMachine, item);
                        if (proto.ID == Sustenance)
                        {
                            Assert.That(price, Is.Null, $"{item} in {Sustenance} has a price, but prisoners can't pay.");
                            continue;
                        }

                        if (proto.ID == HydroponicsSeeds)
                        {
                            Assert.That(price, Is.Null, $"{item} in {HydroponicsSeeds} has a price, but botanists need seeds for work.");
                            continue;
                        }

                        // Free in this machine on purpose, also when it has no price anywhere (cutlery in the condiment station).
                        if (paid.IsFreeIn(paidMachine, item))
                            continue;

                        Assert.That(price, Is.Not.Null, $"{item} in paid machine {proto.ID} has no price in vending_prices.yml.");
                        if (price == null || !checkedItems.Add(item))
                            continue;

                        var sellValue = pricing.GetEstimatedPrice(protoMan.Index(item));
                        Assert.That(price.Value, Is.GreaterThanOrEqualTo(sellValue * SellValueMargin),
                            $"{item} costs {price} but sells on a pallet for {sellValue:F0}, so buying and selling it makes money.");
                    }
                }
            });
        });
    }

    /// <summary>
    /// Buying a priced item takes the price from the account of the card in hand and pays it to Service. Without enough
    /// money nothing is vended and nothing is charged. Cash inside goes first, and too little of it is refused.
    /// </summary>
    [Test]
    public async Task PurchaseChargesAccount()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var map = await Pair.CreateTestMap();

        var bank = entMan.System<PersonalBankSystem>();
        var paid = entMan.System<PaidVendingSystem>();
        var cargo = entMan.System<CargoSystem>();
        var vending = entMan.System<SharedVendingMachineSystem>();
        var power = entMan.System<SharedPowerReceiverSystem>();
        var interaction = entMan.System<SharedInteractionSystem>();

        EntityUid station = default;
        EntityUid user = default;
        EntityUid card = default;
        EntityUid machine = default;
        EntityUid poorMachine = default;
        PersonalBankAccount account = default!;

        await server.WaitPost(() =>
        {
            var coords = new MapCoordinates(Vector2.Zero, map.MapId);
            station = entMan.Spawn();
            entMan.AddComponent<StationDataComponent>(station);
            entMan.AddComponent<StationBankAccountComponent>(station);
            var personalBank = entMan.AddComponent<PersonalBankComponent>(station);
            entMan.System<ServerStationSystem>().AddGridToStation(station, map.Grid);
            cargo.TrySetBankAccount(station, Service, 0);

            user = entMan.SpawnEntity(Mob, coords);
            card = entMan.SpawnEntity(IdCard, coords);
            Assert.That(entMan.System<SharedHandsSystem>().TryPickupAnyHand(user, card));

            var mindSystem = entMan.System<SharedMindSystem>();
            var mind = mindSystem.CreateMind(null, "Jan Kowalski");
            mindSystem.TransferTo(mind, user);
            account = bank.OpenAccount((station, personalBank), "Jan Kowalski", Engineer, card, mind, null);

            machine = entMan.SpawnEntity(Cigs, new EntityCoordinates(map.Grid, Vector2.Zero));
            // A second machine, because the first one is still busy ejecting after the first purchase.
            poorMachine = entMan.SpawnEntity(Cigs, new EntityCoordinates(map.Grid, Vector2.One));
            power.SetNeedsPower(machine, false);
            power.SetNeedsPower(poorMachine, false);
        });

        // The receivers only count as powered after a power update.
        await Pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var vendComp = entMan.GetComponent<VendingMachineComponent>(machine);
            var price = paid.GetPrice(CigPack)!.Value;
            var startStock = vendComp.Inventory[CigPack].Amount;
            var startBalance = account.Balance;

            vending.AuthorizedVend(machine, user, InventoryType.Regular, CigPack, vendComp);
            Assert.That(vendComp.Inventory[CigPack].Amount, Is.EqualTo(startStock - 1));
            Assert.That(account.Balance, Is.EqualTo(startBalance - price));
            Assert.That(account.History.Last().Kind, Is.EqualTo(PersonalBankTransactionKind.Purchase));
            Assert.That(cargo.GetBalanceFromAccount(station, Service), Is.EqualTo(price), "The payment goes to Service.");

            var poorComp = entMan.GetComponent<VendingMachineComponent>(poorMachine);
            account.Balance = price - 1;

            vending.AuthorizedVend(poorMachine, user, InventoryType.Regular, CigPack, poorComp);
            Assert.That(poorComp.Inventory[CigPack].Amount, Is.EqualTo(startStock), "Nothing is vended without enough money.");
            Assert.That(account.Balance, Is.EqualTo(price - 1), "Nothing is charged for a refused vend.");
            Assert.That(cargo.GetBalanceFromAccount(station, Service), Is.EqualTo(price));

            // Cash inside goes first and is never topped up from the account.
            account.Balance = startBalance;
            var cash = entMan.SpawnEntity(Cash, entMan.GetComponent<TransformComponent>(user).Coordinates);
            entMan.System<SharedStackSystem>().SetCount(cash, price - 1);
            Assert.That(entMan.System<SharedHandsSystem>().TryPickupAnyHand(user, cash));
            interaction.InteractUsing(user, cash, poorMachine, entMan.GetComponent<TransformComponent>(poorMachine).Coordinates, false, false);
            vending.AuthorizedVend(poorMachine, user, InventoryType.Regular, CigPack, poorComp);
            Assert.That(poorComp.Inventory[CigPack].Amount, Is.EqualTo(startStock), "Too little cash is refused, even with money in the account.");
            Assert.That(account.Balance, Is.EqualTo(startBalance));
            Assert.That(paid.GetCredit(poorMachine), Is.EqualTo(price - 1));

            entMan.EventBus.RaiseLocalEvent(poorMachine,
                new PaidVendEjectCashMessage { Actor = user, UiKey = VendingMachineUiKey.Key });
            vending.AuthorizedVend(poorMachine, user, InventoryType.Regular, CigPack, poorComp);
            Assert.That(poorComp.Inventory[CigPack].Amount, Is.EqualTo(startStock - 1), "With the cash taken out the card pays.");
            Assert.That(account.Balance, Is.EqualTo(startBalance - price));
        });
    }

    /// <summary>
    /// The card in the active hand pays before the one in the ID slot, and the access log names it. When it can't pay,
    /// the purchase is refused instead of falling back to the other card.
    /// </summary>
    [Test]
    public async Task HeldCardPaysBeforeWornCard()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var map = await Pair.CreateTestMap();

        var bank = entMan.System<PersonalBankSystem>();
        var paid = entMan.System<PaidVendingSystem>();
        var vending = entMan.System<SharedVendingMachineSystem>();
        var hands = entMan.System<SharedHandsSystem>();
        var idCards = entMan.System<SharedIdCardSystem>();

        EntityUid user = default, heldCard = default, machine = default;
        VendingMachineComponent vendComp = default!;
        PersonalBankAccount heldAccount = default!, wornAccount = default!;

        await server.WaitPost(() =>
        {
            var coords = new MapCoordinates(Vector2.Zero, map.MapId);
            var station = entMan.Spawn();
            entMan.AddComponent<StationDataComponent>(station);
            entMan.AddComponent<StationBankAccountComponent>(station);
            var personalBank = entMan.AddComponent<PersonalBankComponent>(station);
            entMan.System<ServerStationSystem>().AddGridToStation(station, map.Grid);

            user = entMan.SpawnEntity(Mob, coords);
            (heldCard, heldAccount) = SpawnCard("Anna Nowak");
            (var wornCard, wornAccount) = SpawnCard("Jan Kowalski");
            Assert.That(entMan.System<InventorySystem>().TryEquip(user, wornCard, "id", force: true));
            Assert.That(hands.TryPickupAnyHand(user, heldCard));
            Assert.That(hands.GetActiveItem(user), Is.EqualTo(heldCard));

            machine = entMan.SpawnEntity(Cigs, new EntityCoordinates(map.Grid, Vector2.Zero));
            vendComp = entMan.GetComponent<VendingMachineComponent>(machine);
            entMan.System<SharedPowerReceiverSystem>().SetNeedsPower(machine, false);

            (EntityUid, PersonalBankAccount) SpawnCard(string name)
            {
                var card = entMan.SpawnEntity(IdCard, coords);
                Assert.That(idCards.TryChangeFullName(card, name));
                return (card, bank.OpenAccount((station, personalBank), name, Engineer, card, null, null));
            }
        });
        await Pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var price = paid.GetPrice(CigPack)!.Value;
            var startStock = vendComp.Inventory[CigPack].Amount;
            heldAccount.Balance = price - 1;
            wornAccount.Balance = price;

            Buy();
            Assert.That(vendComp.Inventory[CigPack].Amount, Is.EqualTo(startStock), "The worn card doesn't cover for the held one.");
            Assert.That(wornAccount.Balance, Is.EqualTo(price));

            heldAccount.Balance = price;
            Buy();
            Assert.That(heldAccount.Balance, Is.Zero, "The held card pays.");
            Assert.That(wornAccount.Balance, Is.EqualTo(price));
        });
        await Pair.RunSeconds(3);

        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.GetComponent<AccessReaderComponent>(machine).AccessLog.Single().Accessor,
                Does.Contain("Anna Nowak"), "The log names the card that paid.");

            Assert.That(hands.TryDrop(user, heldCard));
            Buy();
            Assert.That(wornAccount.Balance, Is.Zero, "Without a held card the worn one pays.");
        });

        void Buy() => vending.AuthorizedVend(machine, user, InventoryType.Regular, CigPack, vendComp);
    }

    /// <summary>
    /// Someone else's cash inside doesn't matter: only its owner pays with it, everyone else pays with their own card.
    /// </summary>
    [Test]
    public async Task CardPaysNextToSomeoneElsesCash()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var map = await Pair.CreateTestMap();

        var paid = entMan.System<PaidVendingSystem>();
        var bank = entMan.System<PersonalBankSystem>();
        var vending = entMan.System<SharedVendingMachineSystem>();
        var power = entMan.System<SharedPowerReceiverSystem>();
        var interaction = entMan.System<SharedInteractionSystem>();
        var hands = entMan.System<SharedHandsSystem>();
        var mindSystem = entMan.System<SharedMindSystem>();

        EntityUid machine = default;
        EntityUid alice = default, aliceCard = default, bob = default;
        PersonalBankAccount aliceAccount = default!, bobAccount = default!;

        await server.WaitPost(() =>
        {
            var coords = new MapCoordinates(Vector2.Zero, map.MapId);
            var station = entMan.Spawn();
            entMan.AddComponent<StationDataComponent>(station);
            entMan.AddComponent<StationBankAccountComponent>(station);
            var personalBank = entMan.AddComponent<PersonalBankComponent>(station);
            entMan.System<ServerStationSystem>().AddGridToStation(station, map.Grid);

            (alice, aliceCard, aliceAccount) = SpawnCustomer("Anna Nowak");
            (bob, _, bobAccount) = SpawnCustomer("Jan Kowalski");

            machine = entMan.SpawnEntity(Cigs, new EntityCoordinates(map.Grid, Vector2.Zero));
            power.SetNeedsPower(machine, false);

            (EntityUid, EntityUid, PersonalBankAccount) SpawnCustomer(string name)
            {
                var mob = entMan.SpawnEntity(Mob, coords);
                var card = entMan.SpawnEntity(IdCard, coords);
                Assert.That(hands.TryPickupAnyHand(mob, card));
                var mind = mindSystem.CreateMind(null, name);
                mindSystem.TransferTo(mind, mob);
                return (mob, card, bank.OpenAccount((station, personalBank), name, Engineer, card, mind, null));
            }
        });

        await Pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var paidComp = entMan.GetComponent<PaidVendingMachineComponent>(machine);
            var vendComp = entMan.GetComponent<VendingMachineComponent>(machine);
            var coords = entMan.GetComponent<TransformComponent>(machine).Coordinates;
            var price = paid.GetPrice(CigPack)!.Value;
            var aliceStart = aliceAccount.Balance;
            var bobStart = bobAccount.Balance;

            var cash = entMan.SpawnEntity(Cash, entMan.GetComponent<TransformComponent>(bob).Coordinates);
            Assert.That(hands.TryPickupAnyHand(bob, cash));
            interaction.InteractUsing(bob, cash, machine, coords, false, false);
            Assert.That(paid.TryGetPayingCard((machine, paidComp), bob, out _), Is.False, "Whoever put cash in pays with it.");
            Assert.That(paid.TryGetPayingCard((machine, paidComp), alice, out var card));
            Assert.That(card!.Value.Owner, Is.EqualTo(aliceCard));

            vending.AuthorizedVend(machine, alice, InventoryType.Regular, CigPack, vendComp);
            Assert.That(aliceAccount.Balance, Is.EqualTo(aliceStart - price), "The other user pays from their account.");
            Assert.That(bobAccount.Balance, Is.EqualTo(bobStart));
            Assert.That(paid.GetCredit(machine), Is.EqualTo(100), "The cash stays in the machine.");
        });
    }

    /// <summary>
    /// Cash put into the machine pays for items without any account and goes to Service. Too little cash refuses the
    /// item, more cash adds to the cash inside, and the change comes back.
    /// </summary>
    [Test]
    public async Task CashPaysWithoutAccount()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var map = await Pair.CreateTestMap();

        var paid = entMan.System<PaidVendingSystem>();
        var cargo = entMan.System<CargoSystem>();
        var vending = entMan.System<SharedVendingMachineSystem>();
        var power = entMan.System<SharedPowerReceiverSystem>();
        var interaction = entMan.System<SharedInteractionSystem>();
        var hands = entMan.System<SharedHandsSystem>();
        var stacks = entMan.System<SharedStackSystem>();

        EntityUid station = default;
        EntityUid user = default;
        EntityUid machine = default;
        EntityUid poorMachine = default;

        await server.WaitPost(() =>
        {
            station = entMan.Spawn();
            entMan.AddComponent<StationDataComponent>(station);
            entMan.AddComponent<StationBankAccountComponent>(station);
            entMan.AddComponent<PersonalBankComponent>(station);
            entMan.System<ServerStationSystem>().AddGridToStation(station, map.Grid);
            cargo.TrySetBankAccount(station, Service, 0);

            user = entMan.SpawnEntity(Mob, new MapCoordinates(Vector2.Zero, map.MapId));
            machine = entMan.SpawnEntity(Cigs, new EntityCoordinates(map.Grid, Vector2.Zero));
            poorMachine = entMan.SpawnEntity(Cigs, new EntityCoordinates(map.Grid, Vector2.One));
            power.SetNeedsPower(machine, false);
            power.SetNeedsPower(poorMachine, false);
        });

        await Pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var price = paid.GetPrice(CigPack)!.Value;
            var vendComp = entMan.GetComponent<VendingMachineComponent>(machine);
            var startStock = vendComp.Inventory[CigPack].Amount;

            vending.AuthorizedVend(machine, user, InventoryType.Regular, CigPack, vendComp);
            Assert.That(vendComp.Inventory[CigPack].Amount, Is.EqualTo(startStock), "Nothing is vended before paying.");

            Insert(machine, 100);
            Insert(machine, 100);
            Assert.That(paid.GetCredit(machine), Is.EqualTo(200), "More cash adds to the cash inside.");

            vending.AuthorizedVend(machine, user, InventoryType.Regular, CigPack, vendComp);
            Assert.That(vendComp.Inventory[CigPack].Amount, Is.EqualTo(startStock - 1));
            Assert.That(paid.GetCredit(machine), Is.EqualTo(200 - price), "The price comes out of the cash inside.");
            Assert.That(cargo.GetBalanceFromAccount(station, Service), Is.EqualTo(price), "The payment goes to Service.");

            var poorComp = entMan.GetComponent<VendingMachineComponent>(poorMachine);
            Insert(poorMachine, price - 1);
            vending.AuthorizedVend(poorMachine, user, InventoryType.Regular, CigPack, poorComp);
            Assert.That(poorComp.Inventory[CigPack].Amount, Is.EqualTo(startStock), "Too little cash vends nothing.");
            Assert.That(paid.GetCredit(poorMachine), Is.EqualTo(price - 1), "A refused item takes no cash.");

            // Free the hand for the change.
            if (hands.GetActiveItem(user) is { } held)
                hands.TryDrop(user, held);
            entMan.EventBus.RaiseLocalEvent(poorMachine,
                new PaidVendEjectCashMessage { Actor = user, UiKey = VendingMachineUiKey.Key });
            Assert.That(paid.GetCredit(poorMachine), Is.Zero, "The change button empties the machine.");
            Assert.That(hands.GetActiveItem(user) is { } change && stacks.GetCount(change) == price - 1,
                "The change comes back to the user's hand.");
        });

        void Insert(EntityUid target, int amount)
        {
            var cash = entMan.SpawnEntity(Cash, entMan.GetComponent<TransformComponent>(user).Coordinates);
            stacks.SetCount(cash, amount);
            Assert.That(hands.TryPickupAnyHand(user, cash));
            interaction.InteractUsing(user, cash, target, entMan.GetComponent<TransformComponent>(target).Coordinates, false, false);
        }
    }

    /// <summary>
    /// Cash belongs to whoever put it in while they have the machine open: nobody else spends it or takes it out,
    /// and it comes back to them when they close the window.
    /// </summary>
    [Test]
    public async Task CashStaysWithItsOwner()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var map = await Pair.CreateTestMap();

        var paid = entMan.System<PaidVendingSystem>();
        var vending = entMan.System<SharedVendingMachineSystem>();
        var power = entMan.System<SharedPowerReceiverSystem>();
        var interaction = entMan.System<SharedInteractionSystem>();
        var hands = entMan.System<SharedHandsSystem>();
        var stacks = entMan.System<SharedStackSystem>();
        var itemSlots = entMan.System<ItemSlotsSystem>();
        var ui = entMan.System<SharedUserInterfaceSystem>();

        EntityUid alice = default, bob = default, machine = default;

        await server.WaitPost(() =>
        {
            var coords = new MapCoordinates(Vector2.Zero, map.MapId);
            alice = entMan.SpawnEntity(Mob, coords);
            bob = entMan.SpawnEntity(Mob, coords);
            machine = entMan.SpawnEntity(Cigs, new EntityCoordinates(map.Grid, Vector2.Zero));
            power.SetNeedsPower(machine, false);
        });

        await Pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var vendComp = entMan.GetComponent<VendingMachineComponent>(machine);
            var startStock = vendComp.Inventory[CigPack].Amount;
            ui.OpenUi(machine, VendingMachineUiKey.Key, alice);
            ui.OpenUi(machine, VendingMachineUiKey.Key, bob);

            var cash = entMan.SpawnEntity(Cash, entMan.GetComponent<TransformComponent>(alice).Coordinates);
            Assert.That(hands.TryPickupAnyHand(alice, cash));
            Assert.That(itemSlots.TryGetSlot(machine, SharedPaidVendingSystem.CashSlot, out var slot));
            Assert.That(itemSlots.TryInsert(machine, slot!, cash, alice), Is.False,
                "The slot's insert verbs would leave the cash without an owner.");
            interaction.InteractUsing(alice, cash, machine, entMan.GetComponent<TransformComponent>(machine).Coordinates, false, false);
            Assert.That(paid.GetCredit(machine), Is.EqualTo(100));

            vending.AuthorizedVend(machine, bob, InventoryType.Regular, CigPack, vendComp);
            Assert.That(vendComp.Inventory[CigPack].Amount, Is.EqualTo(startStock), "Nobody buys with someone else's cash.");

            entMan.EventBus.RaiseLocalEvent(machine,
                new PaidVendEjectCashMessage { Actor = bob, UiKey = VendingMachineUiKey.Key });
            Assert.That(itemSlots.TryEjectToHands(machine, slot!, bob), Is.False, "Nor with the slot's eject verb.");
            Assert.That(paid.GetCredit(machine), Is.EqualTo(100), "Nobody takes someone else's cash out.");

            // If the owner can't pick the cash up, ejecting or closing keeps it theirs instead of freeing it for others.
            var paidComp = entMan.GetComponent<PaidVendingMachineComponent>(machine);
            entMan.AddComponent<StunnedComponent>(alice);
            entMan.EventBus.RaiseLocalEvent(machine,
                new PaidVendEjectCashMessage { Actor = alice, UiKey = VendingMachineUiKey.Key });
            ui.CloseUi(machine, VendingMachineUiKey.Key, alice);
            Assert.That(paid.GetCredit(machine), Is.EqualTo(100), "Failed eject leaves the cash in the machine.");
            Assert.That(paid.CanUseCash((machine, paidComp), bob), Is.False, "Failed eject keeps the cash owned by the customer.");
            entMan.RemoveComponent<StunnedComponent>(alice);
            ui.OpenUi(machine, VendingMachineUiKey.Key, alice);

            ui.CloseUi(machine, VendingMachineUiKey.Key, alice);
            Assert.That(paid.GetCredit(machine), Is.Zero, "Closing the window gives the cash back.");
            Assert.That(hands.GetActiveItem(alice) is { } back && stacks.GetCount(back) == 100,
                "The cash comes back to its owner's hand.");
        });
    }

    /// <summary>
    /// Putting cash in opens the machine, so whoever walks away without buying gets it back and others can pay.
    /// </summary>
    [Test]
    public async Task CashOpensMachine()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var map = await Pair.CreateTestMap();

        var paid = entMan.System<PaidVendingSystem>();
        var interaction = entMan.System<SharedInteractionSystem>();
        var hands = entMan.System<SharedHandsSystem>();
        var power = entMan.System<SharedPowerReceiverSystem>();
        var ui = entMan.System<SharedUserInterfaceSystem>();

        EntityUid alice = default, bob = default, machine = default;

        await server.WaitPost(() =>
        {
            var coords = new MapCoordinates(Vector2.Zero, map.MapId);
            alice = entMan.SpawnEntity(Mob, coords);
            bob = entMan.SpawnEntity(Mob, coords);
            machine = entMan.SpawnEntity(Cigs, new EntityCoordinates(map.Grid, Vector2.Zero));
            power.SetNeedsPower(machine, false);
        });

        await Pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var paidComp = entMan.GetComponent<PaidVendingMachineComponent>(machine);
            var cash = entMan.SpawnEntity(Cash, entMan.GetComponent<TransformComponent>(alice).Coordinates);
            Assert.That(hands.TryPickupAnyHand(alice, cash));
            interaction.InteractUsing(alice, cash, machine, entMan.GetComponent<TransformComponent>(machine).Coordinates, false, false);

            Assert.That(paid.GetCredit(machine), Is.EqualTo(100));
            Assert.That(ui.IsUiOpen(machine, VendingMachineUiKey.Key, alice), "Putting cash in opens the machine.");
            Assert.That(paid.CanUseCash((machine, paidComp), bob), Is.False);

            ui.CloseUi(machine, VendingMachineUiKey.Key, alice);
            Assert.That(paid.GetCredit(machine), Is.Zero, "Closing the window gives the cash back.");
            Assert.That(paid.CanUseCash((machine, paidComp), bob), "The machine takes the next customer's cash.");
        });
    }

    /// <summary>
    /// Snacks the chef can make keep their cargo value; only their copies from paid machines are worth nothing.
    /// </summary>
    [Test]
    public async Task CookedSnacksKeepCargoValue()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;

        await server.WaitAssertion(() =>
        {
            var pricing = entMan.System<PricingSystem>();

            Assert.Multiple(() =>
            {
                foreach (var snack in CookedSnacks)
                {
                    var cooked = entMan.SpawnEntity(snack, MapCoordinates.Nullspace);
                    var vended = entMan.SpawnEntity(snack + "Vended", MapCoordinates.Nullspace);
                    Assert.That(pricing.GetPrice(cooked), Is.GreaterThan(0), $"{snack} made by the chef has no cargo value.");
                    Assert.That(pricing.GetPrice(vended), Is.Zero, $"{snack} from a machine has a cargo value.");
                    entMan.DeleteEntity(cooked);
                    entMan.DeleteEntity(vended);
                }
            });
        });
    }

    /// <summary>
    /// Hitting a paid machine dispenses nothing, and neither does breaking it, so its items can't be beaten out for free.
    /// </summary>
    [Test]
    public async Task BeatenMachineKeepsItems()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var map = await Pair.CreateTestMap();
        var damageable = entMan.System<DamageableSystem>();

        EntityUid machine = default;
        await server.WaitPost(() =>
        {
            machine = entMan.SpawnEntity(Cigs, new EntityCoordinates(map.Grid, Vector2.Zero));
            // A free machine would surely dispense on this hit.
            entMan.GetComponent<VendingMachineDispenseOnHitComponent>(machine).Chance = 1f;
        });

        await server.WaitAssertion(() =>
        {
            var vendComp = entMan.GetComponent<VendingMachineComponent>(machine);
            int Stock() => vendComp.Inventory.Values.Sum(entry => (int) entry.Amount);
            var start = Stock();
            var blunt = server.ProtoMan.Index(Blunt);

            damageable.TryChangeDamage(machine, new DamageSpecifier(blunt, FixedPoint2.New(10)), ignoreResistances: true);
            Assert.That(Stock(), Is.EqualTo(start), "A hit dispenses nothing from a paid machine.");

            damageable.TryChangeDamage(machine, new DamageSpecifier(blunt, FixedPoint2.New(90)), ignoreResistances: true);
            Assert.That(vendComp.Broken, "The machine still breaks.");
            Assert.That(Stock(), Is.EqualTo(start), "Breaking throws nothing out of a paid machine.");
        });
    }

    /// <summary>
    /// A PDA with an ID card inside opens the machine, unless LogProbe is open: then it reads the machine's log.
    /// </summary>
    [Test]
    public async Task OpenLogProbeScansMachine()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var map = await Pair.CreateTestMap();

        var loader = entMan.System<CartridgeLoaderSystem>();
        var ui = entMan.System<SharedUserInterfaceSystem>();
        var interaction = entMan.System<SharedInteractionSystem>();
        var hands = entMan.System<SharedHandsSystem>();

        await server.WaitAssertion(() =>
        {
            var user = entMan.SpawnEntity(Mob, new MapCoordinates(Vector2.Zero, map.MapId));
            var machine = entMan.SpawnEntity(Cigs, new EntityCoordinates(map.Grid, Vector2.Zero));
            var coords = entMan.GetComponent<TransformComponent>(machine).Coordinates;
            var reader = entMan.GetComponent<AccessReaderComponent>(machine);
            entMan.System<AccessReaderSystem>().LogAccess((machine, reader), "Anna Nowak");

            var pda = entMan.SpawnEntity(DetectivePda, coords);
            Assert.That(entMan.System<SharedIdCardSystem>().TryGetIdCard(pda, out _), "The PDA must have a card inside.");
            Assert.That(hands.TryPickupAnyHand(user, pda));

            var loaderComp = entMan.GetComponent<CartridgeLoaderComponent>(pda);
            var probe = loader.TryGetProgram<LogProbeCartridgeComponent>((pda, loaderComp))!.Value;
            loader.ActivateProgram((pda, loaderComp), probe);
            interaction.InteractUsing(user, pda, machine, coords, false, false);
            Assert.That(probe.Comp.PulledAccessLogs.Select(log => log.Accessor), Is.EqualTo(new[] { "Anna Nowak" }));
            Assert.That(ui.IsUiOpen(machine, VendingMachineUiKey.Key, user), Is.False, "Scanning doesn't open the machine.");

            loader.DeactivateProgram((pda, loaderComp), probe);
            interaction.InteractUsing(user, pda, machine, coords, false, false);
            Assert.That(ui.IsUiOpen(machine, VendingMachineUiKey.Key, user), "With LogProbe closed the PDA opens the machine.");
        });
    }

    /// <summary>
    /// The access log lists only items that came out: a refused purchase leaves nothing, a purchase leaves the name from
    /// the buyer's ID card, an item thrown out by the machine leaves no name, and a disabled log records nothing.
    /// </summary>
    [Test]
    public async Task DispensedItemsAreLogged()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var map = await Pair.CreateTestMap();

        var loc = server.ResolveDependency<ILocalizationManager>();
        var vending = entMan.System<VendingMachineSystem>();
        var access = entMan.System<AccessReaderSystem>();
        var interaction = entMan.System<SharedInteractionSystem>();
        var hands = entMan.System<SharedHandsSystem>();

        EntityUid user = default;
        EntityUid machine = default;
        VendingMachineComponent vendComp = default!;
        AccessReaderComponent reader = default!;

        await server.WaitPost(() =>
        {
            user = entMan.SpawnEntity(Mob, new MapCoordinates(Vector2.Zero, map.MapId));
            machine = entMan.SpawnEntity(Cigs, new EntityCoordinates(map.Grid, Vector2.Zero));
            vendComp = entMan.GetComponent<VendingMachineComponent>(machine);
            reader = entMan.GetComponent<AccessReaderComponent>(machine);
            entMan.System<SharedPowerReceiverSystem>().SetNeedsPower(machine, false);
        });
        await Pair.RunTicksSync(5);

        var item = server.ProtoMan.Index(CigPack).Name;

        await server.WaitAssertion(() =>
        {
            Buy();
            Assert.That(reader.AccessLog, Is.Empty, "A refused purchase isn't logged.");

            var cash = entMan.SpawnEntity(Cash, entMan.GetComponent<TransformComponent>(user).Coordinates);
            Assert.That(hands.TryPickupAnyHand(user, cash));
            interaction.InteractUsing(user, cash, machine, entMan.GetComponent<TransformComponent>(machine).Coordinates, false, false);
            Buy();
            Assert.That(reader.AccessLog, Is.Empty, "The item is logged once it comes out.");
        });
        await Pair.RunSeconds(3);

        await server.WaitAssertion(() =>
        {
            var unknown = loc.GetString("paid-vending-log-unknown");
            Assert.That(Log(), Is.EqualTo(new[] { loc.GetString("paid-vending-log-cash", ("buyer", unknown), ("item", item)) }));

            var card = entMan.SpawnEntity(IdCard, entMan.GetComponent<TransformComponent>(user).Coordinates);
            Assert.That(entMan.System<SharedIdCardSystem>().TryChangeFullName(card, "Anna Nowak"));
            Assert.That(hands.TryPickupAnyHand(user, card));
            Buy();
        });
        await Pair.RunSeconds(3);

        await server.WaitAssertion(() =>
        {
            Assert.That(Log(), Has.Length.EqualTo(2));
            Assert.That(Log()[1], Does.Contain("Anna Nowak").And.Contain(item));

            vending.EjectRandom((machine, vendComp), true);
        });
        await Pair.RunSeconds(3);

        await server.WaitAssertion(() =>
        {
            Assert.That(Log(), Has.Length.EqualTo(3));
            Assert.That(Log()[2], Does.StartWith(loc.GetString("paid-vending-log-malfunction", ("item", string.Empty)).TrimEnd()));
            Assert.That(Log()[2], Does.Not.Contain("Anna Nowak"), "A thrown out item names nobody.");

            access.SetLoggingActive((machine, reader), false);
            Buy();
        });
        await Pair.RunSeconds(3);

        await server.WaitAssertion(() =>
        {
            Assert.That(Log(), Has.Length.EqualTo(3), "Nothing is logged while the log wire is cut.");
        });

        void Buy() => vending.AuthorizedVend(machine, user, InventoryType.Regular, CigPack, vendComp);
        string[] Log() => reader.AccessLog.Select(entry => entry.Accessor).ToArray();
    }

    /// <summary>
    /// Every paid machine has an access reader, because the LogProbe reads the log from it.
    /// </summary>
    [Test]
    public async Task PaidMachinesHaveAccessReaders()
    {
        var server = Pair.Server;
        var compFact = server.ResolveDependency<IComponentFactory>();

        await server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                foreach (var proto in server.ProtoMan.EnumeratePrototypes<EntityPrototype>())
                {
                    if (proto.Abstract || !proto.TryComp<PaidVendingMachineComponent>(out _, compFact))
                        continue;

                    Assert.That(proto.TryComp<AccessReaderComponent>(out _, compFact), $"{proto.ID} has no access reader.");
                }
            });
        });
    }
}
