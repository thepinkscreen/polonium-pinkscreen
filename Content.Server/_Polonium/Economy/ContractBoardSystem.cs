using System.Diagnostics.CodeAnalysis;
using Content.Shared._Polonium.Economy;
using Content.Shared.Administration.Logs;
using Content.Shared.CCVar;
using Content.Shared.Database;
using Robust.Shared.Configuration;

namespace Content.Server._Polonium.Economy;

/// <summary>
/// Contracts the crew posts for each other in NanoBank. Posting takes the reward and a fee from the poster's
/// account; the reward waits on the board until the poster confirms the work and it goes to whoever took the
/// contract. An open contract can be withdrawn for the reward back. A dispute over a taken contract is settled
/// by an arbiter, the Head of Personnel, who pays either side.
/// </summary>
public sealed partial class ContractBoardSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private ISharedAdminLogManager _adminLog = default!;
    [Dependency] private PersonalBankSystem _bank = default!;

    private int _minReward;
    private float _fee;
    private int _maxOpen;

    /// <summary>
    /// Smallest reward of a new contract.
    /// </summary>
    public int MinReward => _minReward;

    /// <summary>
    /// Fee for posting, as a fraction of the reward.
    /// </summary>
    public float Fee => _fee;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_cfg, CCVars.EconomyContractMinReward, value => _minReward = Math.Max(1, value), true);
        Subs.CVar(_cfg, CCVars.EconomyContractFee, value => _fee = Math.Clamp(value, 0f, 1f), true);
        Subs.CVar(_cfg, CCVars.EconomyContractMaxOpen, value => _maxOpen = Math.Max(1, value), true);
    }

    /// <summary>
    /// Fee for posting a contract with the given reward.
    /// </summary>
    public int GetFee(int reward)
    {
        return BankContracts.GetFee(reward, _fee);
    }

    /// <summary>
    /// Unfinished contracts on the station's board, oldest first.
    /// </summary>
    public IReadOnlyList<BankContract> GetContracts(EntityUid station)
    {
        return TryComp<ContractBoardComponent>(station, out var board) ? board.Contracts : Array.Empty<BankContract>();
    }

    /// <summary>
    /// Posts a contract and takes its reward and the fee from the account.
    /// </summary>
    /// <returns>Why it failed, or null if it was posted.</returns>
    public LocId? TryPost(Entity<PersonalBankComponent> station,
        PersonalBankAccount account,
        string title,
        string description,
        int reward,
        EntityUid user)
    {
        title = title.Trim();
        description = description.Trim();

        if (title.Length == 0)
            return "contract-board-error-no-title";

        if (title.Length > BankContracts.MaxTitleLength || description.Length > BankContracts.MaxDescriptionLength)
            return "contract-board-error-too-long";

        if (reward < _minReward)
            return "contract-board-error-min-reward";

        if (account.Frozen)
            return PersonalBankSystem.GetErrorLocId(PersonalBankResult.Frozen);

        var board = EnsureComp<ContractBoardComponent>(station);
        var posted = 0;
        foreach (var contract in board.Contracts)
        {
            if (contract.PosterAccount == account.Number)
                posted++;
        }

        if (posted >= _maxOpen)
            return "contract-board-error-too-many";

        // Checked as a long, so a huge reward can't overflow past the balance check.
        var fee = GetFee(reward);
        if ((long) reward + fee > account.Balance)
            return PersonalBankSystem.GetErrorLocId(PersonalBankResult.InsufficientFunds);

        var added = new BankContract
        {
            Id = board.NextId++,
            Title = title,
            Description = description,
            Reward = reward,
            PosterAccount = account.Number,
            PosterName = account.OwnerName,
        };
        board.Contracts.Add(added);

        _bank.AdjustBalance(station, account, -(reward + fee), PersonalBankTransactionKind.ContractPosted, title);
        _adminLog.Add(LogType.Economy, LogImpact.Low,
            $"{ToPrettyString(user):user} posted contract {added.Id} \"{title}\" for {reward} spesos (fee {fee}) from account {account.Number} ({account.OwnerName})");
        Changed(station);
        return null;
    }

    /// <summary>
    /// Does something with a contract on behalf of the account.
    /// </summary>
    /// <param name="revision">Revision of the contract the PDA showed. A different one means it changed since.</param>
    /// <param name="arbiter">The ID card can settle disputes.</param>
    /// <returns>Why it failed, or null if it worked.</returns>
    public LocId? TryAct(Entity<PersonalBankComponent> station,
        PersonalBankAccount account,
        int id,
        int revision,
        BankContractAction action,
        bool arbiter,
        EntityUid user)
    {
        if (!TryGetContract(station, id, out var board, out var contract))
            return "contract-board-error-gone";

        // Someone took or gave it up after the PDA showed it, e.g. confirming would pay a different taker.
        if (contract.Revision != revision)
            return "contract-board-error-changed";

        var mine = contract.PosterAccount == account.Number;
        var takenByMe = contract.TakerAccount == account.Number;

        switch (action)
        {
            case BankContractAction.Cancel when mine && contract.Status == BankContractStatus.Open:
                Finish(station, board, contract, payTaker: false);
                Log(user, contract, "withdrew");
                return null;

            case BankContractAction.Take when !mine && contract.Status == BankContractStatus.Open:
                contract.Status = BankContractStatus.Taken;
                contract.TakerAccount = account.Number;
                contract.TakerName = account.OwnerName;
                contract.Revision++;
                Log(user, contract, $"took it with account {account.Number} ({account.OwnerName})");
                Changed(station);
                return null;

            case BankContractAction.Abandon when takenByMe && contract.Status == BankContractStatus.Taken:
                contract.Status = BankContractStatus.Open;
                contract.TakerAccount = null;
                contract.TakerName = null;
                contract.Revision++;
                Log(user, contract, "gave it up");
                Changed(station);
                return null;

            case BankContractAction.Confirm when mine && contract.Status == BankContractStatus.Taken:
                Finish(station, board, contract, payTaker: true);
                Log(user, contract, "confirmed it");
                return null;

            // An arbiter can't settle a contract they posted or took themselves.
            case BankContractAction.PayTaker when arbiter && !mine && !takenByMe && contract.Status == BankContractStatus.Taken:
                Finish(station, board, contract, payTaker: true);
                Log(user, contract, "settled it for the taker", LogImpact.Medium);
                return null;

            case BankContractAction.RefundPoster when arbiter && !mine && !takenByMe:
                Finish(station, board, contract, payTaker: false);
                Log(user, contract, "settled it for the poster", LogImpact.Medium);
                return null;
        }

        // The board changed since the PDA last showed it, or the message is forged.
        return "contract-board-error-not-allowed";
    }

    private bool TryGetContract(EntityUid station,
        int id,
        [NotNullWhen(true)] out ContractBoardComponent? board,
        [NotNullWhen(true)] out BankContract? contract)
    {
        contract = null;
        if (!TryComp(station, out board))
            return false;

        foreach (var candidate in board.Contracts)
        {
            if (candidate.Id != id)
                continue;

            contract = candidate;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Pays the reward to whoever took the contract, or back to the poster, and takes the contract off the board.
    /// If the account that should get it is gone, the poster gets it, and if that is gone too, it leaves the round.
    /// </summary>
    private void Finish(Entity<PersonalBankComponent> station, ContractBoardComponent board, BankContract contract, bool payTaker)
    {
        board.Contracts.Remove(contract);

        if (payTaker
            && contract.TakerAccount is { } taker
            && _bank.TryGetAccount(taker, out var takerStation, out var takerAccount))
        {
            _bank.AdjustBalance(takerStation.Value, takerAccount, contract.Reward, PersonalBankTransactionKind.ContractReward, contract.Title);
        }
        else if (_bank.TryGetAccount(contract.PosterAccount, out var posterStation, out var posterAccount))
        {
            _bank.AdjustBalance(posterStation.Value, posterAccount, contract.Reward, PersonalBankTransactionKind.ContractRefunded, contract.Title);
        }

        Changed(station);
    }

    private void Log(EntityUid user, BankContract contract, string what, LogImpact impact = LogImpact.Low)
    {
        _adminLog.Add(LogType.Economy, impact,
            $"{ToPrettyString(user):user} {what}: contract {contract.Id} \"{contract.Title}\" for {contract.Reward} spesos by account {contract.PosterAccount} ({contract.PosterName})");
    }

    private void Changed(EntityUid station)
    {
        var ev = new ContractBoardChangedEvent(station);
        RaiseLocalEvent(ref ev);
    }
}

/// <summary>
/// Raised broadcast when a contract on a station's board is posted, taken, given up or finished.
/// </summary>
[ByRefEvent]
public readonly record struct ContractBoardChangedEvent(EntityUid Station);
