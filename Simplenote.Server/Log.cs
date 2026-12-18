namespace Simplenote.Server
{
    internal static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Database: {Path}. Sign-up allowed: {AllowSignup}.")]
        public static partial void Started(ILogger logger, string path, bool allowSignup);

        [LoggerMessage(Level = LogLevel.Debug, Message = "A client sent a change that isn't JSON")]
        public static partial void UnreadableChange(ILogger logger, Exception exception);
    }
}