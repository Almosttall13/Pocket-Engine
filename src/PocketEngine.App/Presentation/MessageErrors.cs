using System.Globalization;

namespace PocketEngine.App.Presentation;

/// <summary>Keeps semantic messages through existing exception APIs until typed failures arrive in P2a/P6.</summary>
internal static class MessageErrors
{
    private const string Key = "PocketEngine.App.MessageRef";
    private static readonly EnglishTextResolver English = new(CultureInfo.InvariantCulture);
    internal static MessageRef? Reference(Exception error) => error.Data[Key] as MessageRef;
    internal static T Attach<T>(T error, MessageRef message) where T : Exception
    {
        error.Data[Key] = message;
        return error;
    }
    internal static InvalidDataException Invalid(MessageRef message, Exception? inner = null) =>
        Attach(new InvalidDataException(English.Resolve(message), inner), message);
}
