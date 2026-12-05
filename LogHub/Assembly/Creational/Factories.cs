using System;
using System.Collections.Generic;
using System.Text.Json;

namespace LogHub.Assembly.Creational
{
    public interface ILogSink
    {
        void Write(string formattedMessage);
    }

    public interface ILogStorage
    {
        void Save(string record);
        IReadOnlyList<string> Items { get; }
    }

    public interface ILogFormatter
    {
        string Format(LogEntry entry);
    }

    public interface ILogSourceImporter
    {
        string SourceType { get; }
        IEnumerable<LogEntry> ReadEntries();
    }

    public sealed class ConsoleLogSink : ILogSink
    {
        private readonly Action<string> _writeLine;
        public ConsoleLogSink(Action<string>? writeLine = null) => _writeLine = writeLine ?? Console.WriteLine;
        public void Write(string formattedMessage) => _writeLine(formattedMessage);
    }

    public sealed class FileLogSink : ILogSink
    {
        public string FilePath { get; }
        public List<string> WrittenLines { get; } = new List<string>();
        public FileLogSink(string filePath) => FilePath = filePath;
        public void Write(string formattedMessage) => WrittenLines.Add(formattedMessage);
    }

    public sealed class InMemoryLogStorage : ILogStorage
    {
        private readonly List<string> _items = new List<string>();
        public IReadOnlyList<string> Items => _items;
        public void Save(string record) => _items.Add(record);
    }

    public sealed class DatabaseLogStorage : ILogStorage
    {
        private readonly List<string> _rows = new List<string>();
        public string ConnectionString { get; }
        public IReadOnlyList<string> Items => _rows;
        public DatabaseLogStorage(string connectionString) => ConnectionString = connectionString;
        public void Save(string record) => _rows.Add($"DB:{record}");
    }

    public sealed class VerboseLogFormatter : ILogFormatter
    {
        public string Format(LogEntry entry) =>
            $"[{entry.Timestamp:O}] [{entry.Severity}] [{entry.Source ?? "App"}] {entry.Message}";
    }

    public sealed class CompactLogFormatter : ILogFormatter
    {
        public string Format(LogEntry entry) =>
            $"{(int)entry.Severity}:{entry.Message}";
    }

    public sealed class WindowsEventJsonImporter : ILogSourceImporter
    {
        private readonly IReadOnlyList<string> _jsonLines;
        public string SourceType => "windows-event-json";
        public WindowsEventJsonImporter(IEnumerable<string> jsonLines) => _jsonLines = new List<string>(jsonLines);

        public IEnumerable<LogEntry> ReadEntries()
        {
            foreach (var raw in _jsonLines)
            {
                using var doc = JsonDocument.Parse(raw);
                var root = doc.RootElement;
                var msg = root.TryGetProperty("Message", out var m) ? m.GetString() : raw;
                var src = root.TryGetProperty("Source", out var s) ? s.GetString() : "EventLog";
                yield return new SimpleLogEntry
                {
                    Severity = LogSeverity.Info,
                    Source = src,
                    Message = msg
                };
            }
        }
    }

    public sealed class InMemoryTextImporter : ILogSourceImporter
    {
        private readonly IReadOnlyList<string> _lines;
        public string SourceType => "in-memory";
        public InMemoryTextImporter(IEnumerable<string> lines) => _lines = new List<string>(lines);

        public IEnumerable<LogEntry> ReadEntries()
        {
            foreach (var line in _lines)
            {
                yield return new SimpleLogEntry
                {
                    Severity = LogSeverity.Info,
                    Source = "Memory",
                    Message = line
                };
            }
        }
    }

    public abstract class LogImporterFactory
    {
        public abstract ILogSourceImporter CreateImporter(string sourceType, IEnumerable<string> payload);
    }

    public sealed class DefaultLogImporterFactory : LogImporterFactory
    {
        public override ILogSourceImporter CreateImporter(string sourceType, IEnumerable<string> payload)
        {
            return sourceType.ToLowerInvariant() switch
            {
                "windows-event-json" or "json" => new WindowsEventJsonImporter(payload),
                "in-memory" or "memory" => new InMemoryTextImporter(payload),
                _ => throw new ArgumentException($"Unsupported source type: {sourceType}")
            };
        }
    }

    public sealed class LogFamilyBundle
    {
        public string FamilyName { get; }
        public ILogSink Sink { get; }
        public ILogStorage Storage { get; }
        public ILogFormatter Formatter { get; }

        public LogFamilyBundle(string familyName, ILogSink sink, ILogStorage storage, ILogFormatter formatter)
        {
            FamilyName = familyName;
            Sink = sink;
            Storage = storage;
            Formatter = formatter;
        }
    }

    public interface ILogEnvironmentFactory
    {
        string EnvironmentName { get; }
        LogFamilyBundle CreateBundle();
    }

    public sealed class DevelopmentEnvironmentFactory : ILogEnvironmentFactory
    {
        private readonly Action<string>? _consoleWriter;
        public string EnvironmentName => "Development";

        public DevelopmentEnvironmentFactory(Action<string>? consoleWriter = null) => _consoleWriter = consoleWriter;

        public LogFamilyBundle CreateBundle() => new LogFamilyBundle(
            EnvironmentName,
            new ConsoleLogSink(_consoleWriter),
            new InMemoryLogStorage(),
            new VerboseLogFormatter());
    }

    public sealed class ProductionEnvironmentFactory : ILogEnvironmentFactory
    {
        private readonly string _logFilePath;
        private readonly string _connectionString;
        public string EnvironmentName => "Production";

        public ProductionEnvironmentFactory(string logFilePath = "prod.log", string connectionString = "Server=prod;Db=logs")
        {
            _logFilePath = logFilePath;
            _connectionString = connectionString;
        }

        public LogFamilyBundle CreateBundle() => new LogFamilyBundle(
            EnvironmentName,
            new FileLogSink(_logFilePath),
            new DatabaseLogStorage(_connectionString),
            new CompactLogFormatter());
    }
}