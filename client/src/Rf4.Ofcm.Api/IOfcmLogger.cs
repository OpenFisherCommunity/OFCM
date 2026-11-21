namespace Rf4.Ofcm.Api;

public enum OfcmLogLevel
{
    Debug,
    Information,
    Warning,
    Error
}

public interface IOfcmLogger
{
    void Log(OfcmLogLevel level, string message, Exception? exception = null);
}

public static class OfcmLoggerExtensions
{
    public static void Debug(this IOfcmLogger logger, string message) =>
        logger.Log(OfcmLogLevel.Debug, message);

    public static void Info(this IOfcmLogger logger, string message) =>
        logger.Log(OfcmLogLevel.Information, message);

    public static void Warn(this IOfcmLogger logger, string message, Exception? exception = null) =>
        logger.Log(OfcmLogLevel.Warning, message, exception);

    public static void Error(this IOfcmLogger logger, string message, Exception? exception = null) =>
        logger.Log(OfcmLogLevel.Error, message, exception);
}
