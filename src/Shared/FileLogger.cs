namespace HomeCommandAgent.Shared;

public sealed class FileLogger
{
    private readonly string _logFile;
    private readonly object _gate = new();

    public FileLogger(string logDirectory, string name)
    {
        Directory.CreateDirectory(logDirectory);
        _logFile = Path.Combine(logDirectory, $"{name}-{DateTimeOffset.UtcNow:yyyyMMdd}.log");
    }

    public void Info(string message) => Write("INFO", message);

    public void Error(string message) => Write("ERROR", message);

    private void Write(string level, string message)
    {
        var line = $"{DateTimeOffset.UtcNow:O} [{level}] {message}{Environment.NewLine}";
        lock (_gate)
        {
            File.AppendAllText(_logFile, line);
        }
    }
}
