namespace Exchange.Core.Localization;

/// <summary>Localizes displayed errors while preserving their standard exception types.</summary>
public static class LocalizedError
{
    private const string DataKey = "6rFlip.LocalizedMessage";
    public static T Create<T>(Func<string, T> factory, string key, params object?[] arguments) where T : Exception
    {
        var message = new LocalizedMessage(key, arguments);
        var error = factory(message.Text);
        error.Data[DataKey] = message;
        return error;
    }
    public static string Message(Exception error) => error.Data[DataKey] is LocalizedMessage message ? message.Text : error.Message;
}
