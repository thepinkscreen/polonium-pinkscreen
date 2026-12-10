using Content.Shared.Chat;

namespace Content.Client._Polonium.Perception;

/// <summary>
/// Raised as a broadcast when the client gets a chat message, before it is coloured and shown.
/// Handlers may change <see cref="ChatMessage.WrappedMessage"/>, e.g. to show the sender under another name.
/// </summary>
[ByRefEvent]
public record struct ChatMessageReceivedEvent(ChatMessage Message)
{
    /// <summary>
    /// Set when a handler put another name in place of the sender's, so it is not coloured like the sender's name.
    /// </summary>
    public bool NameReplaced;
}
