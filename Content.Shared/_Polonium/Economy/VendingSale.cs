using Robust.Shared.Prototypes;

namespace Content.Shared._Polonium.Economy;

/// <summary>
/// An approved purchase in a paid vending machine that waits for the item to come out, so it can be logged.
/// </summary>
/// <param name="Item">Prototype of the bought item.</param>
/// <param name="Buyer">Name from the buyer's ID card, or null when the card has none or there is no card.</param>
/// <param name="Payment">How the buyer paid.</param>
/// <param name="Logged">False for buyers who never leave access logs, such as admin ghosts.</param>
public readonly record struct VendingSale(EntProtoId Item, string? Buyer, VendingPayment Payment, bool Logged);

public enum VendingPayment : byte
{
    Free,
    Cash,
    Card,
}
