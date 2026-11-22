using System.Globalization;
using PocketEngine.App.Presentation;

namespace PocketEngine.App;

public sealed partial class MatchController
{
    private readonly EnglishTextResolver _textResolver = new(culture ?? CultureInfo.InvariantCulture);
    private MessageRef _messageReference = MessageRef.Create("controller.initial");
    public CultureInfo Culture => _textResolver.Culture;
    public MessageRef MessageReference { get => _messageReference; private set => SetOwned(ref _messageReference, value); }
    public MessageRef? DecisionRefusalMessage { get; private set; }
    private static MessageRef R(string key, params MessageArgument[] args) => MessageRef.Create(key, args);
    private static TextArgument TextArg(string name, string? value) => new(name, value ?? "");
    private static MessageRef Fallback(string text) => R("content.text", TextArg("text", text));
    private static MessageRef FailureMessage(Exception error) => MessageErrors.Reference(error) ?? Fallback(error.Message);
    private TException WithMessage<TException>(TException error, MessageRef message) where TException : Exception
    {
        return MessageErrors.Attach(error, message);
    }
}
