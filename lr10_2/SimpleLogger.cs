namespace lr10_2
{
    public static class SimpleLogger
    {
        public enum LogLevel { Debug, Information, Warning, Error }

        private static string _logFilePath = string.Empty;
        private static LogLevel _minLevel = LogLevel.Information;
        private static readonly object _lock = new();

        public static void Initialize(string logFilePath, string levelString)
        {
            _logFilePath = logFilePath;
            if (Enum.TryParse<LogLevel>(levelString, true, out var lvl))
                _minLevel = lvl;

            // Создаём папку для логов
            var dir = Path.GetDirectoryName(_logFilePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
        }

        public static void Log(LogLevel level, string message, Exception? ex = null)
        {
            if (level < _minLevel) return;

            var timestamp = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff");
            var line = $"{timestamp} [{level}] {message}";
            if (ex != null) line += $"\n  Exception: {ex.GetType().Name}: {ex.Message}";

            lock (_lock)
            {
                Console.WriteLine(line);
                if (!string.IsNullOrEmpty(_logFilePath))
                {
                    try { File.AppendAllText(_logFilePath, line + Environment.NewLine); }
                    catch {  }
                }
            }
        }

        public static void Debug(string msg) => Log(LogLevel.Debug, msg);
        public static void Info(string msg) => Log(LogLevel.Information, msg);
        public static void Warn(string msg) => Log(LogLevel.Warning, msg);
        public static void Error(string msg, Exception? ex = null) => Log(LogLevel.Error, msg, ex);
    }
}