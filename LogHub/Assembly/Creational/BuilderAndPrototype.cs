using System;
using System.Collections.Generic;
using System.Linq;

namespace LogHub.Assembly.Creational
{
    public sealed class AssembledPipeline
    {
        public string SourceName { get; }
        public LogSeverity MinSeverity { get; }
        public ILogSink Sink { get; }
        public IReadOnlyList<string> Steps { get; }

        public AssembledPipeline(string sourceName, LogSeverity minSeverity, ILogSink sink, IEnumerable<string> steps)
        {
            SourceName = sourceName;
            MinSeverity = minSeverity;
            Sink = sink;
            Steps = steps.ToList();
        }
    }

    public interface IPipelineBuilder
    {
        void Reset();
        void SetSource(string source);
        void SetMinSeverity(LogSeverity severity);
        void SetSink(ILogSink sink);
        AssembledPipeline Build();
    }

    public sealed class StandardPipelineBuilder : IPipelineBuilder
    {
        private string? _source;
        private LogSeverity? _minSeverity;
        private ILogSink? _sink;
        private readonly List<string> _steps = new List<string>();

        public StandardPipelineBuilder() => Reset();

        public void Reset()
        {
            _source = null;
            _minSeverity = null;
            _sink = null;
            _steps.Clear();
        }

        public void SetSource(string source)
        {
            _source = source;
            _steps.Add($"Source:{source}");
        }

        public void SetMinSeverity(LogSeverity severity)
        {
            _minSeverity = severity;
            _steps.Add($"MinSeverity:{severity}");
        }

        public void SetSink(ILogSink sink)
        {
            _sink = sink;
            _steps.Add($"Sink:{sink.GetType().Name}");
        }

        public AssembledPipeline Build()
        {
            if (string.IsNullOrWhiteSpace(_source))
                throw new InvalidOperationException("Required step missing: Source is not configured.");
            if (!_minSeverity.HasValue)
                throw new InvalidOperationException("Required step missing: MinSeverity is not configured.");
            if (_sink == null)
                throw new InvalidOperationException("Required step missing: Sink is not configured.");

            var result = new AssembledPipeline(_source!, _minSeverity.Value, _sink, _steps);
            Reset();
            return result;
        }
    }

    public sealed class PipelineDirector
    {
        private readonly IPipelineBuilder _builder;

        public PipelineDirector(IPipelineBuilder builder) => _builder = builder;

        public AssembledPipeline BuildDefault(ILogSink? sink = null)
        {
            _builder.Reset();
            _builder.SetSource("windows-event-json");
            _builder.SetMinSeverity(LogSeverity.Info);
            _builder.SetSink(sink ?? new ConsoleLogSink());
            return _builder.Build();
        }
    }

    public sealed class PipelineBuilder
    {
        private string? _source;
        private LogSeverity _minSeverity = LogSeverity.Info;
        private bool _hasSeverity;
        private ILogSink? _sink;
        private readonly List<string> _steps = new List<string>();

        public PipelineBuilder FromFile(string path)
        {
            _source = path;
            _steps.Add($"Source:{path}");
            return this;
        }

        public PipelineBuilder FilterBySeverity(LogSeverity severity)
        {
            _minSeverity = severity;
            _hasSeverity = true;
            _steps.Add($"MinSeverity:{severity}");
            return this;
        }

        public PipelineBuilder WriteTo(ILogSink sink)
        {
            _sink = sink;
            _steps.Add($"Sink:{sink.GetType().Name}");
            return this;
        }

        public AssembledPipeline Build()
        {
            if (string.IsNullOrWhiteSpace(_source))
                throw new InvalidOperationException("Required step missing: Source is not configured.");
            if (!_hasSeverity)
                throw new InvalidOperationException("Required step missing: MinSeverity is not configured.");
            if (_sink == null)
                throw new InvalidOperationException("Required step missing: Sink is not configured.");

            return new AssembledPipeline(_source!, _minSeverity, _sink, _steps);
        }
    }

    public sealed class ProfileOptions
    {
        public string Format { get; set; } = "WindowsEventJson";
        public List<string> Sinks { get; set; } = new List<string> { "Console" };
        public Dictionary<string, string> Settings { get; set; } = new Dictionary<string, string>();
    }

    public sealed class ShallowConfigPrototype
    {
        public string ProfileName { get; set; } = "Default";
        public ProfileOptions Options { get; set; } = new ProfileOptions();

        public ShallowConfigPrototype CloneShallow() => (ShallowConfigPrototype)MemberwiseClone();
    }

    public sealed class DeepConfigPrototype
    {
        public string ProfileName { get; set; } = "Default";
        public ProfileOptions Options { get; set; } = new ProfileOptions();

        public DeepConfigPrototype CloneDeep()
        {
            var copy = (DeepConfigPrototype)MemberwiseClone();
            copy.Options = new ProfileOptions
            {
                Format = Options.Format,
                Sinks = new List<string>(Options.Sinks),
                Settings = new Dictionary<string, string>(Options.Settings)
            };
            return copy;
        }
    }
}