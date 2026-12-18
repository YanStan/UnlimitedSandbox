using System;
using UnityEngine;

namespace Unlimited.Caves
{
    // Filters managed Unity Debug output before it reaches the Console.
    public static class CaveOnlyLogging
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            var logger = Debug.unityLogger;
            if (!(logger.logHandler is CaveLogHandler))
                logger.logHandler = new CaveLogHandler(logger.logHandler);
        }

        private sealed class CaveLogHandler : ILogHandler
        {
            private readonly ILogHandler original;
            public CaveLogHandler(ILogHandler original) { this.original = original; }

            public void LogFormat(LogType type, UnityEngine.Object context, string format, params object[] args)
            {
                // Preserve errors, assertions and exceptions for debugging.
                if (type == LogType.Error || type == LogType.Assert || type == LogType.Exception)
                {
                    original.LogFormat(type, context, format, args);
                    return;
                }
                string message = format ?? string.Empty;
                if (args != null && args.Length != 0)
                {
                    try { message = string.Format(message, args); }
                    catch (FormatException) { }
                }
                if (message.StartsWith("[StartupDiag]", StringComparison.Ordinal) || message.IndexOf("cave", StringComparison.OrdinalIgnoreCase) >= 0)
                    original.LogFormat(type, context, format, args);
            }

            public void LogException(Exception exception, UnityEngine.Object context)
            {
                original.LogException(exception, context);
            }
        }
    }
}
