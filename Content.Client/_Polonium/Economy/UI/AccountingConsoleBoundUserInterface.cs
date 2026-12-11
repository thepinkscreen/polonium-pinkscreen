using Content.Shared._Polonium.Economy;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client._Polonium.Economy.UI;

[UsedImplicitly]
public sealed partial class AccountingConsoleBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    [ViewVariables]
    private AccountingConsoleWindow? _window;

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<AccountingConsoleWindow>();
        _window.Panel.SendMessagesWith(SendMessage);
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is AccountingConsoleUiState consoleState)
            _window?.Panel.UpdateState(consoleState);
    }
}
