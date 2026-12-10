using Content.Shared.Chat;
using Robust.Shared.Random;
using Robust.Shared.Utility;

// Polonium: a partial of the upstream system, so its namespace follows the upstream one.
namespace Content.Server.Chat.Systems;

public sealed partial class ChatSystem
{
    /// <summary>
    /// Builds the chat line of something said aloud: the speaker's voice name, a speech verb and the message.
    /// Real speech and hallucinated speech both use it, so the two can't be told apart.
    /// </summary>
    /// <param name="source">Who speaks.</param>
    /// <param name="message">What they say, already transformed by <see cref="TransformSpeech"/>.</param>
    /// <param name="nameOverride">Name to show instead of the speaker's voice name.</param>
    /// <param name="name">The name shown.</param>
    public string WrapSpeech(EntityUid source, string message, string? nameOverride, out string name)
    {
        var speech = GetSpeechVerb(source, message);

        // get the entity's apparent name (if no override provided).
        if (nameOverride != null)
        {
            name = nameOverride;
        }
        else
        {
            var nameEv = new TransformSpeakerNameEvent(source, Name(source));
            RaiseLocalEvent(source, nameEv);
            name = nameEv.VoiceName;
            // Check for a speech verb override
            if (nameEv.SpeechVerb != null && ProtoMan.Resolve(nameEv.SpeechVerb, out var proto))
                speech = proto;
        }

        var messageName = ChatNameLinks ? $"[textlink=\"{FormattedMessage.EscapeStringParameter(name)}\" entity=\"{GetNetEntity(source)}\" entitynamecolor=\"true\"]" : FormattedMessage.EscapeText(name);

        return Loc.GetString(speech.Bold ? "chat-manager-entity-say-bold-wrap-message" : "chat-manager-entity-say-wrap-message",
            ("entityName", messageName),
            ("verb", Loc.GetString(_random.Pick(speech.SpeechVerbStrings))),
            ("fontType", speech.FontId),
            ("fontSize", speech.FontSize),
            ("message", FormattedMessage.EscapeText(message)));
    }
}
