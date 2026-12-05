using System;
using System.Collections.Generic;
using System.Linq;
using LogHub.Assembly.Creational;

namespace LogHub.Assembly.Structural
{
    public interface ILogFilterRule
    {
        bool IsMatch(LogEntry entry);
    }

    public sealed class SeverityAtLeast : ILogFilterRule
    {
        private readonly LogSeverity _minSeverity;
        public SeverityAtLeast(LogSeverity minSeverity) => _minSeverity = minSeverity;
        public bool IsMatch(LogEntry entry) => entry.Severity >= _minSeverity;
    }

    public sealed class MessageContains : ILogFilterRule
    {
        private readonly string _substring;
        public MessageContains(string substring) => _substring = substring;
        public bool IsMatch(LogEntry entry) =>
            (entry.Message ?? string.Empty).Contains(_substring, StringComparison.OrdinalIgnoreCase);
    }

    public sealed class Not : ILogFilterRule
    {
        private readonly ILogFilterRule _inner;
        public Not(ILogFilterRule inner) => _inner = inner;
        public bool IsMatch(LogEntry entry) => !_inner.IsMatch(entry);
    }

    public sealed class And : ILogFilterRule
    {
        private readonly IReadOnlyList<ILogFilterRule> _rules;
        public And(params ILogFilterRule[] rules) => _rules = rules;
        public bool IsMatch(LogEntry entry) => _rules.All(r => r.IsMatch(entry));
    }

    public sealed class Or : ILogFilterRule
    {
        private readonly IReadOnlyList<ILogFilterRule> _rules;
        public Or(params ILogFilterRule[] rules) => _rules = rules;
        public bool IsMatch(LogEntry entry) => _rules.Any(r => r.IsMatch(entry));
    }

    public sealed class LogHubRunConfig
    {
        public string Environment { get; set; } = "Development";
        public string SourceType { get; set; } = "in-memory";
        public List<string> RawEntries { get; set; } = new List<string>();
        public LogSeverity MinSeverity { get; set; } = LogSeverity.Info;
        public Action<string>? ConsoleWriter { get; set; }
    }

   public sealed class LogHubRunResult
{
    public List<string> ProcessedMessages { get; init; } = new List<string>();
    public IReadOnlyList<string> StoredItems { get; init; } = Array.Empty<string>();
}
}

namespace LogHub
{
    using System.Collections.Generic;
    using LogHub.Assembly.Creational;
    using LogHub.Assembly.Structural;

    public static class LogHubRunner
    {
        public static LogHubRunResult Run(LogHubRunConfig config)
        {
            ILogEnvironmentFactory envFactory = string.Equals(config.Environment, "Production", System.StringComparison.OrdinalIgnoreCase)
                ? new ProductionEnvironmentFactory()
                : new DevelopmentEnvironmentFactory(config.ConsoleWriter);

            var bundle = envFactory.CreateBundle();
            var importerFactory = new DefaultLogImporterFactory();
            var importer = importerFactory.CreateImporter(config.SourceType, config.RawEntries);
            var rule = new SeverityAtLeast(config.MinSeverity);

            var result = new LogHubRunResult();
            foreach (var entry in importer.ReadEntries())
            {
                if (!rule.IsMatch(entry))
                {
                    continue;
                }

                var formatted = bundle.Formatter.Format(entry);
                bundle.Sink.Write(formatted);
                bundle.Storage.Save(formatted);
                result.ProcessedMessages.Add(formatted);
            }

            return new LogHubRunResult
            {
                ProcessedMessages = result.ProcessedMessages,
                StoredItems = bundle.Storage.Items
            };
        }
    }
}