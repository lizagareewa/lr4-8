using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using LogHub.Assembly.Creational;

namespace LogHub.Assembly.Structural
{
    public interface ISqlLikeLogTarget
    {
        void Save(DateTime date, int severity, string message);
    }

    public class SqlLikeExternalSink : ISqlLikeLogTarget
    {
        public List<string> SavedRows { get; } = new List<string>();
        public virtual void Save(DateTime date, int severity, string message) =>
            SavedRows.Add($"{date:yyyy-MM-ddTHH:mm:ss}|{severity}|{message}");
    }

    public interface IJsonDocumentTarget
    {
        void Push(JsonDocument doc);
    }

    public class JsonDocumentExternalSink : IJsonDocumentTarget
    {
        public List<string> PushedJson { get; } = new List<string>();
        public virtual void Push(JsonDocument doc) => PushedJson.Add(doc.RootElement.GetRawText());
    }

    public sealed class SqlObjectAdapter : ILogSink
    {
        private readonly ISqlLikeLogTarget _sqlTarget;
        private readonly LogSeverity _defaultSeverity;

        public SqlObjectAdapter(ISqlLikeLogTarget sqlTarget, LogSeverity defaultSeverity = LogSeverity.Info)
        {
            _sqlTarget = sqlTarget;
            _defaultSeverity = defaultSeverity;
        }

        public void Write(LogEntry entry) =>
            _sqlTarget.Save(DateTime.UtcNow, (int)_defaultSeverity, (entry.Message ?? string.Empty));
    }

    public sealed class JsonObjectAdapter : ILogSink
    {
        private readonly IJsonDocumentTarget _jsonTarget;

        public JsonObjectAdapter(IJsonDocumentTarget jsonTarget) => _jsonTarget = jsonTarget;

        public void Write(LogEntry entry)
        {
            var payload = JsonSerializer.Serialize(new { message = (entry.Message ?? string.Empty), severity = entry.Severity.ToString() });
            using var doc = JsonDocument.Parse(payload);
            _jsonTarget.Push(doc);
        }
    }

    public sealed class SqlClassAdapter : SqlLikeExternalSink, ILogSink
    {
        public void Write(LogEntry entry) =>
            Save(DateTime.UtcNow, (int)entry.Severity, (entry.Message ?? string.Empty));
    }

    public sealed class JsonClassAdapter : JsonDocumentExternalSink, ILogSink
    {
        public void Write(LogEntry entry)
        {
            var payload = JsonSerializer.Serialize(new { message = (entry.Message ?? string.Empty), severity = entry.Severity.ToString() });
            using var doc = JsonDocument.Parse(payload);
            Push(doc);
        }
    }

    public abstract class LogSinkDecoratorBase : ILogSink
    {
        protected readonly ILogSink Inner;
        protected LogSinkDecoratorBase(ILogSink inner) => Inner = inner;
        public abstract void Write(LogEntry entry);
    }

    public sealed class TimingSinkDecorator : LogSinkDecoratorBase
    {
        private readonly List<TimeSpan> _durations = new List<TimeSpan>();
        public IReadOnlyList<TimeSpan> Durations => _durations;

        public TimingSinkDecorator(ILogSink inner) : base(inner) { }

        public override void Write(LogEntry entry)
        {
            var sw = Stopwatch.StartNew();
            Inner.Write(entry);
            sw.Stop();
            _durations.Add(sw.Elapsed);
        }
    }

    public sealed class RetrySinkDecorator : LogSinkDecoratorBase
    {
        private readonly int _maxRetries;
        public int AttemptCount { get; private set; }

        public RetrySinkDecorator(ILogSink inner, int maxRetries = 2) : base(inner)
        {
            _maxRetries = Math.Max(0, maxRetries);
        }

        public override void Write(LogEntry entry)
        {
            Exception? lastError = null;
            for (var attempt = 0; attempt <= _maxRetries; attempt++)
            {
                AttemptCount++;
                try
                {
                    Inner.Write(entry);
                    return;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            throw lastError ?? new InvalidOperationException("Retry failed.");
        }
    }

    public sealed class BufferingSinkDecorator : LogSinkDecoratorBase
    {
        private readonly int _capacity;
        private readonly List<LogEntry> _buffer = new List<LogEntry>();
        public IReadOnlyList<LogEntry> BufferedItems => _buffer;

        public BufferingSinkDecorator(ILogSink inner, int capacity = 3) : base(inner)
        {
            _capacity = Math.Max(1, capacity);
        }

        public override void Write(LogEntry entry)
        {
            _buffer.Add(entry);
            if (_buffer.Count >= _capacity)
            {
                Flush();
            }
        }

        public void Flush()
        {
            foreach (var item in _buffer)
            {
                Inner.Write(item);
            }
            _buffer.Clear();
        }
    }

    public interface IDatabaseConnection
    {
        bool IsOpen { get; }
        void Open();
        void Execute(string sql);
    }

    public sealed class RealDatabaseConnection : IDatabaseConnection
    {
        public bool IsOpen { get; private set; }
        public List<string> ExecutedCommands { get; } = new List<string>();

        public void Open() => IsOpen = true;

        public void Execute(string sql)
        {
            if (!IsOpen)
            {
                throw new InvalidOperationException("Connection must be opened before executing commands.");
            }
            ExecutedCommands.Add(sql);
        }
    }

    public sealed class LazyDatabaseConnectionProxy : IDatabaseConnection
    {
        private readonly Func<IDatabaseConnection> _connectionFactory;
        private IDatabaseConnection? _realConnection;

        public bool IsOpen => _realConnection?.IsOpen ?? false;

        public LazyDatabaseConnectionProxy(Func<IDatabaseConnection> connectionFactory) =>
            _connectionFactory = connectionFactory;

        private IDatabaseConnection EnsureOpened()
        {
            if (_realConnection == null)
            {
                _realConnection = _connectionFactory();
            }
            if (!_realConnection.IsOpen)
            {
                _realConnection.Open();
            }
            return _realConnection;
        }

        public void Open() => EnsureOpened();

        public void Execute(string sql) => EnsureOpened().Execute(sql);
    }

    public interface ILookupSource
    {
        int CallCount { get; }
        string GetValue(string key);
    }

    public sealed class SlowLookupSource : ILookupSource
    {
        private readonly IReadOnlyDictionary<string, string> _data;
        public int CallCount { get; private set; }

        public SlowLookupSource(IDictionary<string, string> data) => _data = new Dictionary<string, string>(data);

        public string GetValue(string key)
        {
            CallCount++;
            return _data.TryGetValue(key, out var value) ? value : "UNKNOWN";
        }
    }

    public sealed class CachingLookupProxy : ILookupSource
    {
        private readonly ILookupSource _inner;
        private readonly Dictionary<string, string> _cache = new Dictionary<string, string>();

        public int CallCount => _inner.CallCount;

        public CachingLookupProxy(ILookupSource inner) => _inner = inner;

        public string GetValue(string key)
        {
            if (_cache.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var value = _inner.GetValue(key);
            _cache[key] = value;
            return value;
        }
    }
}
