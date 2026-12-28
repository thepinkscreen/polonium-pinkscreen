namespace Content.Shared._Polonium.VendingMachines;

/// <summary>
/// Raised on a vending machine on the server after an item came out of it, whoever or whatever caused that.
/// </summary>
/// <param name="Item">The item that came out.</param>
[ByRefEvent]
public readonly record struct VendingMachineItemEjectedEvent(EntityUid Item);
