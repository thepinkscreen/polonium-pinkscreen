using Content.Shared._Polonium.Economy;
using Content.Shared.Cargo.Components;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.CCVar;
using Content.Shared.Database;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Server._Polonium.Economy;

/// <summary>
/// Departments and their people: which department an account belongs to, bonuses a head pays from the
/// department's money and department helpers, who sign up from NanoBank and are accepted by the head.
/// </summary>
public sealed partial class PersonalBankSystem
{
    private float _bonusLimit;

    private void InitializeDepartments()
    {
        Subs.CVar(_cfg, CCVars.EconomyBonusLimit, value => _bonusLimit = Math.Clamp(value, 0f, 1f), true);
    }

    // Separate fields, because tests validate the ids only in static fields, not inside the dictionary.
    // They come before the dictionary, which reads them when it is built.
    private static readonly ProtoId<CargoAccountPrototype> CargoAccount = "Cargo";
    private static readonly ProtoId<CargoAccountPrototype> EngineeringAccount = "Engineering";
    private static readonly ProtoId<CargoAccountPrototype> MedicalAccount = "Medical";
    private static readonly ProtoId<CargoAccountPrototype> ScienceAccount = "Science";
    private static readonly ProtoId<CargoAccountPrototype> SecurityAccount = "Security";
    private static readonly ProtoId<CargoAccountPrototype> ServiceAccount = "Service";
    private static readonly ProtoId<DepartmentPrototype> CargoDepartment = "Cargo";
    private static readonly ProtoId<DepartmentPrototype> EngineeringDepartment = "Engineering";
    private static readonly ProtoId<DepartmentPrototype> MedicalDepartment = "Medical";
    private static readonly ProtoId<DepartmentPrototype> ScienceDepartment = "Science";
    private static readonly ProtoId<DepartmentPrototype> SecurityDepartment = "Security";
    private static readonly ProtoId<DepartmentPrototype> CivilianDepartment = "Civilian";

    /// <summary>
    /// Department accounts and the departments they belong to, for showing their names. Helpers can sign up
    /// to each of them.
    /// </summary>
    private static readonly Dictionary<ProtoId<CargoAccountPrototype>, ProtoId<DepartmentPrototype>> Departments = new()
    {
        [CargoAccount] = CargoDepartment,
        [EngineeringAccount] = EngineeringDepartment,
        [MedicalAccount] = MedicalDepartment,
        [ScienceAccount] = ScienceDepartment,
        [SecurityAccount] = SecurityDepartment,
        [ServiceAccount] = CivilianDepartment,
    };

    /// <summary>
    /// Department accounts a helper can sign up to.
    /// </summary>
    public IEnumerable<ProtoId<CargoAccountPrototype>> GetDepartments()
    {
        return Departments.Keys;
    }

    /// <summary>
    /// The department that pays the owner's salary, or null when Central Command pays it or there is none.
    /// </summary>
    public ProtoId<CargoAccountPrototype>? GetDepartment(PersonalBankAccount account)
    {
        return GetSalary(account).Account;
    }

    /// <summary>
    /// Whether the account belongs to the department: it pays the owner's salary, the owner helps there
    /// or asked to help there.
    /// </summary>
    public bool IsInDepartment(PersonalBankAccount account, ProtoId<CargoAccountPrototype> department)
    {
        return GetDepartment(account) == department
               || account.HelperDepartment == department
               || account.HelperRequest == department;
    }

    #region Bonuses

    /// <summary>
    /// How much the department can still pay in bonuses in this pay cycle.
    /// </summary>
    public int GetBonusLimit(Entity<PersonalBankComponent> station, ProtoId<CargoAccountPrototype> department)
    {
        if (!TryComp<StationBankAccountComponent>(station, out var departments)
            || !_cargo.TryGetAccount((station, departments), department, out var balance))
            return 0;

        // Counting what was paid keeps the limit the same however the bonuses are split.
        var paid = station.Comp.BonusesPaid.GetValueOrDefault(department);
        // Decimal, because a float fraction such as 0.7 would floor one speso short.
        var limit = (int) Math.Floor((decimal) _bonusLimit * (Math.Max(0, balance) + paid)) - paid;
        return Math.Clamp(limit, 0, Math.Max(0, balance));
    }

    /// <summary>
    /// Pays a one-off bonus from the department's account to the owner.
    /// </summary>
    /// <param name="department">The department that pays. The owner must belong to it or help there.</param>
    /// <param name="changedBy">Name of whoever gave it, for the account's history.</param>
    public PersonalBankResult TryGiveBonus(Entity<PersonalBankComponent> station,
        PersonalBankAccount account,
        ProtoId<CargoAccountPrototype> department,
        int amount,
        string changedBy,
        EntityUid user)
    {
        // A helper who got another job since no longer counts, or two departments could pay one person.
        if (account.HelperDepartment != null && !CanBeHelper(station, account))
            ClearHelper(station, account);

        if (GetDepartment(account) != department && account.HelperDepartment != department)
            return PersonalBankResult.NotInDepartment;

        // Freezing stops every payment, and a head can't lift it.
        if (account.Frozen)
            return PersonalBankResult.Frozen;

        if (amount <= 0)
            return PersonalBankResult.InvalidAmount;

        if (amount > GetBonusLimit(station, department))
            return PersonalBankResult.BonusLimit;

        if (!TryComp<StationBankAccountComponent>(station, out var departments))
            return PersonalBankResult.DepartmentShort;

        _cargo.UpdateBankAccount((station, departments), -amount, department);
        station.Comp.BonusesPaid[department] = station.Comp.BonusesPaid.GetValueOrDefault(department) + amount;
        AdjustBalance(station, account, amount, PersonalBankTransactionKind.Bonus, changedBy);

        _adminLog.Add(LogType.Economy, LogImpact.Medium,
            $"{ToPrettyString(user):user} paid a bonus of {amount} spesos from {department} to account {account.Number} ({account.OwnerName})");
        return PersonalBankResult.Success;
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Whether the owner's job lets them sign up as a department helper.
    /// </summary>
    public bool CanBeHelper(Entity<PersonalBankComponent> station, PersonalBankAccount account)
    {
        return GetJob(account) is { } job && station.Comp.HelperJobs.Contains(job);
    }

    /// <summary>
    /// Ends helping and drops requests of everyone on the station whose job no longer allows it, e.g. a passenger
    /// who was hired since. Runs at the start of each pay cycle.
    /// </summary>
    public void ClearStaleHelpers(Entity<PersonalBankComponent> station)
    {
        foreach (var account in station.Comp.Accounts.Values)
        {
            if ((account.HelperDepartment != null || account.HelperRequest != null) && !CanBeHelper(station, account))
                ClearHelper(station, account);
        }
    }

    private void ClearHelper(Entity<PersonalBankComponent> station, PersonalBankAccount account)
    {
        account.HelperRequest = null;
        _changedAccounts.Add(account.Number);
        if (account.HelperDepartment is not { } department)
            return;

        account.HelperDepartment = null;
        AddHistory(station, account, PersonalBankTransactionKind.HelperLeft, 0, DepartmentName(department));
    }

    /// <summary>
    /// Asks the department's head to take the owner on as a helper. Replaces an earlier request.
    /// </summary>
    public PersonalBankResult TryRequestHelper(Entity<PersonalBankComponent> station,
        PersonalBankAccount account,
        ProtoId<CargoAccountPrototype> department,
        EntityUid user)
    {
        if (!CanBeHelper(station, account))
            return PersonalBankResult.NotHelperJob;

        if (account.HelperDepartment != null)
            return PersonalBankResult.AlreadyHelper;

        // The client picks from GetDepartments, so anything else is a forged message. Ids from the network can be null.
        if (department.Id == null || !Departments.ContainsKey(department))
            return PersonalBankResult.NotInDepartment;

        account.HelperRequest = department;
        _changedAccounts.Add(account.Number);

        _adminLog.Add(LogType.Economy, LogImpact.Low,
            $"{ToPrettyString(user):user} asked to help {department} with account {account.Number} ({account.OwnerName})");
        return PersonalBankResult.Success;
    }

    /// <summary>
    /// Accepts the owner's request to help the department.
    /// </summary>
    /// <param name="changedBy">Name of the head who accepted, for the account's history.</param>
    public PersonalBankResult TryAcceptHelper(Entity<PersonalBankComponent> station,
        PersonalBankAccount account,
        string changedBy,
        EntityUid user)
    {
        if (account.HelperRequest is not { } department)
            return PersonalBankResult.NotInDepartment;

        // The owner asked as a passenger but may have got another job since.
        if (!CanBeHelper(station, account))
        {
            ClearHelper(station, account);
            return PersonalBankResult.NotHelperJob;
        }

        account.HelperRequest = null;
        account.HelperDepartment = department;
        AddHistory(station, account, PersonalBankTransactionKind.HelperJoined, 0, DepartmentName(department));

        _adminLog.Add(LogType.Economy, LogImpact.Low,
            $"{ToPrettyString(user):user} ({changedBy}) accepted account {account.Number} ({account.OwnerName}) as a helper of {department}");
        return PersonalBankResult.Success;
    }

    /// <summary>
    /// Turns down a request or ends the owner's time as a helper. Both the owner and the head can do it.
    /// </summary>
    public void EndHelper(Entity<PersonalBankComponent> station, PersonalBankAccount account, EntityUid user)
    {
        if (account.HelperRequest != null)
        {
            account.HelperRequest = null;
            _changedAccounts.Add(account.Number);
        }

        if (account.HelperDepartment is not { } department)
            return;

        account.HelperDepartment = null;
        AddHistory(station, account, PersonalBankTransactionKind.HelperLeft, 0, DepartmentName(department));

        _adminLog.Add(LogType.Economy, LogImpact.Low,
            $"{ToPrettyString(user):user} ended the helper status of account {account.Number} ({account.OwnerName}) in {department}");
    }

    /// <summary>
    /// Name of the department behind a department account, as players see it.
    /// </summary>
    public string DepartmentName(ProtoId<CargoAccountPrototype> department)
    {
        if (Departments.TryGetValue(department, out var id) && _proto.TryIndex(id, out var proto))
            return Loc.GetString(proto.Name);

        return _proto.TryIndex(department, out var account) ? Loc.GetString(account.Name) : department.Id;
    }

    #endregion
}
