using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Shared._Polonium.Economy;
using Content.Server.Popups;
using Content.Server.Power.EntitySystems;
using Content.Shared.Access.Systems;
using Content.Shared.Cargo.Components;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.Power;
using Content.Shared.Station.Systems;
using Content.Shared.UserInterface;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Server._Polonium.Economy;

/// <summary>
/// The accounting console: lists the personal accounts of its station and lets whoever has the console's access
/// on the inserted ID card change salaries, pay bonuses and advances and answer department helpers.
/// A department head sees and manages only their department; the Head of Personnel and the Captain manage
/// everyone and can also freeze accounts. Nobody can change their own account.
/// An admin console needs no card and works with the accounts of every station.
/// Consoles with another main screen (department request consoles, funding allocation) open the accounts
/// through a verb instead.
/// </summary>
public sealed partial class AccountingConsoleSystem : SharedAccountingConsoleSystem
{
    [Dependency] private AccessReaderSystem _accessReader = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private PersonalBankSystem _bank = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private PowerReceiverSystem _power = default!;
    [Dependency] private SharedIdCardSystem _idCard = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    [Dependency] private StationSystem _station = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<AccountingConsoleComponent, BoundUIOpenedEvent>(OnUiOpened);
        SubscribeLocalEvent<AccountingConsoleComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
        SubscribeLocalEvent<AccountingConsoleComponent, PowerChangedEvent>(OnPowerChanged);
        SubscribeLocalEvent<AccountingConsoleComponent, EntInsertedIntoContainerMessage>(OnCardChanged);
        SubscribeLocalEvent<AccountingConsoleComponent, EntRemovedFromContainerMessage>(OnCardChanged);
        SubscribeLocalEvent<AccountingConsoleComponent, AccountingConsoleSelectMessage>(OnSelect);
        SubscribeLocalEvent<AccountingConsoleComponent, AccountingConsoleSetMultiplierMessage>(OnSetMultiplier);
        SubscribeLocalEvent<AccountingConsoleComponent, AccountingConsoleSetFrozenMessage>(OnSetFrozen);
        SubscribeLocalEvent<AccountingConsoleComponent, AccountingConsoleAdvanceMessage>(OnAdvance);
        SubscribeLocalEvent<AccountingConsoleComponent, AccountingConsoleBonusMessage>(OnBonus);
        SubscribeLocalEvent<AccountingConsoleComponent, AccountingConsoleHelperMessage>(OnHelper);
        SubscribeLocalEvent<PersonalBankAccountsChangedEvent>(OnAccountsChanged);
        SubscribeLocalEvent<BankBalanceUpdatedEvent>(OnDepartmentBalanceChanged);
    }

    private void OnUiOpened(Entity<AccountingConsoleComponent> ent, ref BoundUIOpenedEvent args)
    {
        UpdateUi(ent, null);
    }

    /// <summary>
    /// Offers the accounts on consoles whose activation opens another screen.
    /// </summary>
    private void OnGetVerbs(Entity<AccountingConsoleComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || args.Hands == null)
            return;

        if (TryComp<ActivatableUIComponent>(ent, out var activatable) &&
            Equals(activatable.Key, AccountingConsoleUiKey.Key))
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("accounting-console-open-verb"),
            // above ejecting the card, so alt-click opens the accounts
            Priority = 10,
            Act = () => OpenAccounts(ent, user),
        });
    }

    private void OpenAccounts(Entity<AccountingConsoleComponent> ent, EntityUid user)
    {
        if (!_power.IsPowered(ent.Owner))
        {
            _popup.PopupEntity(Loc.GetString("accounting-console-not-powered"), ent, user);
            return;
        }

        _ui.OpenUi(ent.Owner, AccountingConsoleUiKey.Key, user);
    }

    /// <summary>
    /// Closes the accounts when the console loses power. The console's own screen is closed by
    /// <c>ActivatableUIRequiresPower</c>, which doesn't know about the accounts opened through the verb.
    /// </summary>
    private void OnPowerChanged(Entity<AccountingConsoleComponent> ent, ref PowerChangedEvent args)
    {
        if (!args.Powered)
            _ui.CloseUi(ent.Owner, AccountingConsoleUiKey.Key);
    }

    private void OnCardChanged<T>(Entity<AccountingConsoleComponent> ent, ref T args) where T : ContainerModifiedMessage
    {
        if (args.Container.ID == AccountingConsoleComponent.IdSlotId)
            UpdateUi(ent, null);
    }

    private void OnAccountsChanged(ref PersonalBankAccountsChangedEvent args)
    {
        var query = EntityQueryEnumerator<AccountingConsoleComponent>();
        while (query.MoveNext(out var uid, out var console))
        {
            if (_ui.IsUiOpen(uid, AccountingConsoleUiKey.Key))
                UpdateUi((uid, console), null);
        }
    }

    /// <summary>
    /// The bonus limit follows the department's balance, so open consoles of the station show the new one.
    /// </summary>
    private void OnDepartmentBalanceChanged(ref BankBalanceUpdatedEvent args)
    {
        var query = EntityQueryEnumerator<AccountingConsoleComponent>();
        while (query.MoveNext(out var uid, out var console))
        {
            if (_ui.IsUiOpen(uid, AccountingConsoleUiKey.Key)
                && (console.AdminSignature != null || _station.GetOwningStation(uid) == args.Station))
                UpdateUi((uid, console), null);
        }
    }

    private void OnSelect(Entity<AccountingConsoleComponent> ent, ref AccountingConsoleSelectMessage args)
    {
        LocId? error = null;
        if (TryGetStationAccount(ent, args.Account, out _, out var account)
            && TryGetScope(ent, out var scope)
            && IsVisible(scope, account))
            ent.Comp.SelectedAccount = args.Account;
        else
            error = "accounting-console-error-no-account";

        UpdateUi(ent, error);
    }

    private void OnSetMultiplier(Entity<AccountingConsoleComponent> ent, ref AccountingConsoleSetMultiplierMessage args)
    {
        // NaN gets through the clamp, because every comparison with it is false.
        if (!float.IsFinite(args.Multiplier))
        {
            Log.Info($"{ToPrettyString(args.Actor)} sent salary multiplier {args.Multiplier} to {ToPrettyString(ent)}, ignored");
            return;
        }

        var error = TryGetTarget(ent, args.Account, out var station, out var account, out var changedBy, out var scope);
        if (error == null && !InScope(scope, _bank.GetDepartment(account!)))
            error = "accounting-console-error-department";

        if (error == null)
        {
            var result = _bank.TrySetSalaryMultiplier(station, account!, ClampMultiplier(ent.Comp, args.Multiplier), changedBy, args.Actor);
            error = ToError(result);
        }

        UpdateUi(ent, error);
    }

    private void OnSetFrozen(Entity<AccountingConsoleComponent> ent, ref AccountingConsoleSetFrozenMessage args)
    {
        var error = TryGetTarget(ent, args.Account, out var station, out var account, out var changedBy, out var scope);
        // Freezing stops every payment, so it stays with whoever manages the whole crew.
        if (error == null && scope != null)
            error = "accounting-console-error-full-access";

        if (error == null)
            _bank.SetFrozen(station, account!, args.Frozen, changedBy, args.Actor);

        UpdateUi(ent, error);
    }

    private void OnAdvance(Entity<AccountingConsoleComponent> ent, ref AccountingConsoleAdvanceMessage args)
    {
        var error = TryGetTarget(ent, args.Account, out var station, out var account, out var changedBy, out var scope);
        if (error == null && !InScope(scope, _bank.GetDepartment(account!)))
            error = "accounting-console-error-department";

        if (error == null)
        {
            var result = _bank.TryGiveAdvance(station, account!, args.Amount, changedBy, args.Actor);
            error = ToError(result);
        }

        UpdateUi(ent, error);
    }

    private void OnBonus(Entity<AccountingConsoleComponent> ent, ref AccountingConsoleBonusMessage args)
    {
        var error = TryGetTarget(ent, args.Account, out var station, out var account, out var changedBy, out var scope);
        if (error == null)
        {
            if (GetBonusDepartment(scope, account!) is { } department)
                error = ToError(_bank.TryGiveBonus(station, account!, department, args.Amount, changedBy, args.Actor));
            else
                error = "accounting-console-error-department";
        }

        UpdateUi(ent, error);
    }

    private void OnHelper(Entity<AccountingConsoleComponent> ent, ref AccountingConsoleHelperMessage args)
    {
        var error = TryGetTarget(ent, args.Account, out var station, out var account, out var changedBy, out var scope);
        if (error == null && !CanManageHelper(scope, account!))
            error = "accounting-console-error-department";

        if (error == null)
        {
            if (args.Accept)
                error = ToError(_bank.TryAcceptHelper(station, account!, changedBy, args.Actor));
            else
                _bank.EndHelper(station, account!, args.Actor);
        }

        UpdateUi(ent, error);
    }

    /// <summary>
    /// Departments the card in the console manages.
    /// </summary>
    /// <param name="scope">The departments, or null if the card manages everyone.</param>
    /// <returns>Whether the card manages anyone at all.</returns>
    private bool TryGetScope(Entity<AccountingConsoleComponent> ent, out HashSet<ProtoId<CargoAccountPrototype>>? scope)
    {
        scope = null;
        if (ent.Comp.AdminSignature != null)
            return true;

        // The access lists below decide, not the console's access reader: on a department request console
        // that reader guards the orders, so it lets in every engineer but would keep out the Head of Personnel.
        if (ent.Comp.IdSlot.Item is not { } card)
            return false;

        var tags = _accessReader.FindAccessTags(card, new HashSet<EntityUid> { card });
        foreach (var access in ent.Comp.FullAccess)
        {
            if (tags.Contains(access))
                return true;
        }

        scope = new HashSet<ProtoId<CargoAccountPrototype>>();
        foreach (var (access, department) in ent.Comp.DepartmentAccess)
        {
            if (tags.Contains(access))
                scope.Add(department);
        }

        return scope.Count > 0;
    }

    private static bool InScope(HashSet<ProtoId<CargoAccountPrototype>>? scope, ProtoId<CargoAccountPrototype>? department)
    {
        return scope == null || department is { } id && scope.Contains(id);
    }

    /// <summary>
    /// Whether the console shows the account: everyone with full access, otherwise the people of the managed
    /// departments and those who help there or asked to.
    /// </summary>
    private bool IsVisible(HashSet<ProtoId<CargoAccountPrototype>>? scope, PersonalBankAccount account)
    {
        if (scope == null)
            return true;

        foreach (var department in scope)
        {
            if (_bank.IsInDepartment(account, department))
                return true;
        }

        return false;
    }

    /// <summary>
    /// The department that pays a bonus given from this console: the one the owner helps, if the card manages it,
    /// otherwise the one that pays the owner's salary.
    /// </summary>
    private ProtoId<CargoAccountPrototype>? GetBonusDepartment(HashSet<ProtoId<CargoAccountPrototype>>? scope, PersonalBankAccount account)
    {
        if (account.HelperDepartment is { } helper && InScope(scope, helper))
            return helper;

        if (_bank.GetDepartment(account) is { } department && InScope(scope, department))
            return department;

        return null;
    }

    private static bool CanManageHelper(HashSet<ProtoId<CargoAccountPrototype>>? scope, PersonalBankAccount account)
    {
        return account.HelperRequest is { } request && InScope(scope, request)
               || account.HelperDepartment is { } helper && InScope(scope, helper);
    }

    private static LocId? ToError(PersonalBankResult result)
    {
        return result == PersonalBankResult.Success ? (LocId?) null : PersonalBankSystem.GetErrorLocId(result);
    }

    /// <summary>
    /// Checks that the card in the slot may change the given account.
    /// </summary>
    /// <returns>Why the change is refused, or null if it is allowed.</returns>
    private LocId? TryGetTarget(Entity<AccountingConsoleComponent> ent,
        int number,
        out Entity<PersonalBankComponent> station,
        out PersonalBankAccount? account,
        out string changedBy,
        out HashSet<ProtoId<CargoAccountPrototype>>? scope)
    {
        station = default;
        account = null;
        changedBy = string.Empty;

        if (!TryGetScope(ent, out scope))
            return "accounting-console-error-access";

        if (ent.Comp.AdminSignature is { } signature)
        {
            if (!TryGetStationAccount(ent, number, out station, out account))
                return "accounting-console-error-no-account";

            changedBy = Loc.GetString(signature);
            return null;
        }

        if (ent.Comp.IdSlot.Item is not { } card)
            return "accounting-console-error-access";

        if (!TryGetStationAccount(ent, number, out station, out account) || !IsVisible(scope, account))
            return "accounting-console-error-no-account";

        if (_bank.TryGetCardAccount(card, out _, out var own) && own.Number == number)
            return "accounting-console-error-own";

        changedBy = GetCardName(card);
        return null;
    }

    /// <summary>
    /// Finds an account of the console's own station. Accounts of other stations stay hidden,
    /// except on an admin console, which finds any account.
    /// </summary>
    private bool TryGetStationAccount(Entity<AccountingConsoleComponent> console,
        int number,
        out Entity<PersonalBankComponent> station,
        [NotNullWhen(true)] out PersonalBankAccount? account)
    {
        station = default;
        if (!_bank.TryGetAccount(number, out var accountStation, out account)
            || console.Comp.AdminSignature == null && accountStation.Value.Owner != _station.GetOwningStation(console))
        {
            account = null;
            return false;
        }

        station = accountStation.Value;
        return true;
    }

    private string GetCardName(EntityUid card)
    {
        return _idCard.TryGetIdCard(card, out var id) && id.Comp.FullName is { } name
            ? name
            : Name(card);
    }

    private void UpdateUi(Entity<AccountingConsoleComponent> ent, LocId? error)
    {
        var admin = ent.Comp.AdminSignature;
        var card = admin == null ? ent.Comp.IdSlot.Item : null;
        var authorized = TryGetScope(ent, out var scope);
        var cardName = admin != null ? Loc.GetString(admin.Value) : card == null ? null : GetCardName(card.Value);
        var state = new AccountingConsoleUiState(authorized, cardName)
        {
            Card = GetNetEntity(card),
            CardJob = admin != null
                ? Loc.GetString("accounting-console-full-access")
                : card != null && _idCard.TryGetIdCard(card.Value, out var id) ? id.Comp.LocalizedJobTitle ?? string.Empty : string.Empty,
            NoCard = admin != null,
            Error = error,
            MinMultiplier = ent.Comp.MinMultiplier,
            MaxMultiplier = ent.Comp.MaxMultiplier,
            MultiplierStep = ent.Comp.MultiplierStep,
            FullAccess = scope == null,
            Departments = scope == null ? string.Empty : string.Join(", ", scope.Select(_bank.DepartmentName)),
        };

        // Without access the console shows nothing about the accounts.
        // An admin console lists every station, a normal one only its own.
        var station = admin == null ? _station.GetOwningStation(ent) : null;
        if (authorized && (admin != null || station != null))
        {
            int? own = card != null && _bank.TryGetCardAccount(card.Value, out _, out var ownAccount) ? ownAccount.Number : null;

            state.Accounts = _bank.GetAllAccounts()
                .Where(a => (admin != null || a.Station.Owner == station) && IsVisible(scope, a.Account))
                .Select(a => ToEntry(a.Station, a.Account, own, scope))
                .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            if (ent.Comp.SelectedAccount is { } selected
                && TryGetStationAccount(ent, selected, out _, out var selectedAccount)
                && IsVisible(scope, selectedAccount))
            {
                state.Selected = selected;
                state.History = new(selectedAccount.History);
                state.History.Reverse();
            }
        }

        _ui.SetUiState(ent.Owner, AccountingConsoleUiKey.Key, state);
    }

    private AccountingConsoleAccount ToEntry(Entity<PersonalBankComponent> station,
        PersonalBankAccount account,
        int? own,
        HashSet<ProtoId<CargoAccountPrototype>>? scope)
    {
        var bonusDepartment = GetBonusDepartment(scope, account);
        var salary = _bank.GetSalary(account);
        var job = _bank.GetJob(account) is { } jobId && _proto.TryIndex(jobId, out var jobProto)
            ? jobProto.LocalizedName
            : string.Empty;

        return new AccountingConsoleAccount
        {
            Number = account.Number,
            Name = account.OwnerName,
            Job = job,
            Balance = account.Balance,
            Salary = salary.Amount,
            BaseSalary = _bank.GetUnroundedBaseSalary(account),
            Multiplier = account.SalaryMultiplier,
            Frozen = account.Frozen,
            AdvanceOwed = account.AdvanceOwed,
            CentralCommandPaid = salary is { Amount: > 0, Account: null },
            Own = account.Number == own,
            CanManageSalary = salary.Account != null && InScope(scope, salary.Account),
            BonusDepartment = bonusDepartment is { } bonus ? _bank.DepartmentName(bonus) : null,
            BonusLimit = bonusDepartment is { } limited ? _bank.GetBonusLimit(station, limited) : 0,
            HelperDepartment = account.HelperDepartment is { } helper ? _bank.DepartmentName(helper) : null,
            HelperRequest = account.HelperRequest is { } request ? _bank.DepartmentName(request) : null,
            CanManageHelper = CanManageHelper(scope, account),
        };
    }
}
