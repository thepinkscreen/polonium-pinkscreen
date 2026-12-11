using Content.Shared.Access.Systems;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.Containers.ItemSlots;
using Robust.Shared.Prototypes;

namespace Content.Shared._Polonium.Economy;

/// <summary>
/// Registers the ID card slot of the accounting console on both sides, so inserting a card is predicted,
/// and decides who manages which accounts, so the client knows when to show the accounts tab of a request console.
/// Admin consoles and request consoles get no slot.
/// </summary>
public abstract partial class SharedAccountingConsoleSystem : EntitySystem
{
    [Dependency] private AccessReaderSystem _accessReader = default!;
    [Dependency] private ItemSlotsSystem _itemSlots = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<AccountingConsoleComponent, ComponentInit>(OnComponentInit);
        SubscribeLocalEvent<AccountingConsoleComponent, ComponentRemove>(OnComponentRemove);
    }

    private void OnComponentInit(Entity<AccountingConsoleComponent> ent, ref ComponentInit args)
    {
        // admin consoles and request consoles take no card
        if (!HasSlot(ent.Comp))
            return;

        _itemSlots.AddItemSlot(ent.Owner, AccountingConsoleComponent.IdSlotId, ent.Comp.IdSlot);
    }

    private void OnComponentRemove(Entity<AccountingConsoleComponent> ent, ref ComponentRemove args)
    {
        if (!HasSlot(ent.Comp))
            return;

        _itemSlots.RemoveItemSlot(ent.Owner, ent.Comp.IdSlot);
    }

    /// <summary>
    /// Rounds a requested salary multiplier to the console's step and clamps it to its range.
    /// </summary>
    public static float ClampMultiplier(AccountingConsoleComponent console, float multiplier)
    {
        var steps = MathF.Round(multiplier / console.MultiplierStep);
        return Math.Clamp(steps * console.MultiplierStep, console.MinMultiplier, console.MaxMultiplier);
    }

    private static bool HasSlot(AccountingConsoleComponent console)
    {
        return console.AdminSignature == null && console.Department == null;
    }

    /// <summary>
    /// What decides access on the console: the user on a request console, otherwise the ID card in the slot.
    /// Null on an admin console, which needs nothing, or when the slot is empty.
    /// </summary>
    public EntityUid? GetAccessHolder(Entity<AccountingConsoleComponent> ent, EntityUid? user)
    {
        if (ent.Comp.AdminSignature != null)
            return null;

        return ent.Comp.Department != null ? user : ent.Comp.IdSlot.Item;
    }

    /// <summary>
    /// Departments whose accounts the user manages on the console.
    /// </summary>
    /// <param name="user">Who uses the console. Only request consoles look at it, the others at the card in the slot.</param>
    /// <param name="scope">The departments, or null for every account.</param>
    /// <param name="canFreeze">Whether accounts can be frozen: only with full access.</param>
    /// <returns>Whether the user manages anyone at all.</returns>
    public bool TryGetScope(Entity<AccountingConsoleComponent> ent,
        EntityUid? user,
        out HashSet<ProtoId<CargoAccountPrototype>>? scope,
        out bool canFreeze)
    {
        scope = null;
        canFreeze = true;
        if (ent.Comp.AdminSignature != null)
            return true;

        canFreeze = false;
        if (GetAccessHolder(ent, user) is not { } holder)
            return false;

        // The access lists below decide, not the console's access reader: on a department request console
        // that reader guards the orders, so it lets in every engineer but would keep out the Head of Personnel.
        // A card in the slot counts alone, a user with everything they carry.
        var tags = ent.Comp.Department == null
            ? _accessReader.FindAccessTags(holder, new HashSet<EntityUid> { holder })
            : _accessReader.FindAccessTags(holder);

        var full = false;
        foreach (var access in ent.Comp.FullAccess)
        {
            if (tags.Contains(access))
                full = true;
        }

        if (ent.Comp.Department is { } department)
        {
            scope = new HashSet<ProtoId<CargoAccountPrototype>> { department };
            canFreeze = full;
            if (full)
                return true;

            foreach (var (access, headDepartment) in ent.Comp.DepartmentAccess)
            {
                if (headDepartment == department && tags.Contains(access))
                    return true;
            }

            scope = null;
            return false;
        }

        if (full)
        {
            canFreeze = true;
            return true;
        }

        scope = new HashSet<ProtoId<CargoAccountPrototype>>();
        foreach (var (access, headDepartment) in ent.Comp.DepartmentAccess)
        {
            if (tags.Contains(access))
                scope.Add(headDepartment);
        }

        return scope.Count > 0;
    }
}
