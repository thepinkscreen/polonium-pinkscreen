using Content.Shared.Chat;

namespace Content.Client._Polonium.Perception;

/// <summary>
/// Raised as a broadcast when the client gets a chat message, before it is coloured and shown.
/// Handlers may change <see cref="ChatMessage.WrappedMessage"/>, e.g. to show the sender under another name.
/// </summary>
public readonly record struct ChatMessageReceivedEvent(ChatMessage Message);
