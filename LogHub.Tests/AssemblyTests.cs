using System;
using System.Collections.Generic;
using Xunit;
using LogHub.Assembly.Creational;
using LogHub.Assembly.Structural;

namespace LogHub.Tests
{
    public class AssemblyTests
    {
        [Fact]
        public void FactoryMethod_CreatesExpectedImporter_BySourceType()
        {
            var factory = new DefaultLogImporterFactory();
            var importer = factory.CreateImporter("in-memory", new[] { "Line 1" });

            Assert.IsType<InMemoryTextImporter>(importer);
            Assert.Single(importer.ReadEntries());
        }

        [Fact]
        public void FactoryMethod_ThrowsOnUnsupportedSourceType()
        {
            var factory = new DefaultLogImporterFactory();

            Assert.Throws<ArgumentException>(() => factory.CreateImporter("unknown-type", Array.Empty<string>()));
        }

        [Fact]
        public void AbstractFactory_ProducesCompatibleFamily_WithoutMixing()
        {
            ILogEnvironmentFactory devFactory = new DevelopmentEnvironmentFactory(_ => { });
            var devBundle = devFactory.CreateBundle();

            Assert.IsType<ConsoleLogSink>(devBundle.Sink);
            Assert.IsType<InMemoryLogStorage>(devBundle.Storage);
            Assert.IsType<VerboseLogFormatter>(devBundle.Formatter);

            ILogEnvironmentFactory prodFactory = new ProductionEnvironmentFactory();
            var prodBundle = prodFactory.CreateBundle();

            Assert.IsType<FileLogSink>(prodBundle.Sink);
            Assert.IsType<DatabaseLogStorage>(prodBundle.Storage);
            Assert.IsType<CompactLogFormatter>(prodBundle.Formatter);
        }

        [Fact]
        public void Builder_ThrowsClearError_WhenRequiredStepIsMissing()
        {
            var builder = new StandardPipelineBuilder();
            builder.SetSource("in-memory");

            var ex = Assert.Throws<InvalidOperationException>(() => builder.Build());
            Assert.Contains("MinSeverity", ex.Message);
        }

        [Fact]
        public void Builder_DirectorAndFluent_ProduceSameResult()
        {
            var sharedSink = new ConsoleLogSink(_ => { });
            var director = new PipelineDirector(new StandardPipelineBuilder());
            var fromDirector = director.BuildDefault(sharedSink);

            var fromFluent = new PipelineBuilder()
                .FromFile("windows-event-json")
                .FilterBySeverity(LogSeverity.Info)
                .WriteTo(sharedSink)
                .Build();

            Assert.Equal(fromDirector.SourceName, fromFluent.SourceName);
            Assert.Equal(fromDirector.MinSeverity, fromFluent.MinSeverity);
            Assert.Same(fromDirector.Sink, fromFluent.Sink);
        }

        [Fact]
        public void Prototype_ShallowCopy_MutatingCloneAffectsOriginal()
        {
            var original = new ShallowConfigPrototype
            {
                ProfileName = "Base",
                Options = new ProfileOptions { Sinks = new List<string> { "Console" } }
            };

            var clone = original.CloneShallow();
            clone.Options.Sinks.Add("File");

            Assert.Contains("File", original.Options.Sinks);
        }

        [Fact]
        public void Prototype_DeepCopy_MutatingCloneDoesNotAffectOriginal()
        {
            var original = new DeepConfigPrototype
            {
                ProfileName = "Base",
                Options = new ProfileOptions { Sinks = new List<string> { "Console" } }
            };

            var clone = original.CloneDeep();
            clone.Options.Sinks.Add("File");

            Assert.DoesNotContain("File", original.Options.Sinks);
            Assert.Contains("File", clone.Options.Sinks);
        }

        [Fact]
        public void Adapter_ObjectAndClassAdapters_ConvertCallsProperly()
        {
            var sqlTarget = new SqlLikeExternalSink();
            ILogSink sqlObjectAdapter = new SqlObjectAdapter(sqlTarget, LogSeverity.Error);
            sqlObjectAdapter.Write(new SimpleLogEntry { Severity = LogSeverity.Error, Message = "sql-msg" });
            Assert.Single(sqlTarget.SavedRows);

            var jsonTarget = new JsonDocumentExternalSink();
            ILogSink jsonObjectAdapter = new JsonObjectAdapter(jsonTarget);
            jsonObjectAdapter.Write(new SimpleLogEntry { Severity = LogSeverity.Info, Message = "json-msg" });
            Assert.Single(jsonTarget.PushedJson);

            var sqlClassAdapter = new SqlClassAdapter();
            sqlClassAdapter.Write(new SimpleLogEntry { Severity = LogSeverity.Info, Message = "class-sql" });
            Assert.Single(sqlClassAdapter.SavedRows);

            var jsonClassAdapter = new JsonClassAdapter();
            jsonClassAdapter.Write(new SimpleLogEntry { Severity = LogSeverity.Info, Message = "class-json" });
            Assert.Single(jsonClassAdapter.PushedJson);
        }

        [Fact]
        public void Decorator_OrderChangesBehavior_AndFlushPreventsDataLoss()
        {
            var logA = new List<LogEntry>();
            var bufferA = new BufferingSinkDecorator(new RecordingSink(logA), capacity: 10);
            var timedA = new TimingSinkDecorator(bufferA);

            timedA.Write(new SimpleLogEntry { Severity = LogSeverity.Info, Message = "first" });
            Assert.Empty(logA);

            bufferA.Flush();
            Assert.Single(logA);
            Assert.Single(timedA.Durations);

            var logB = new List<LogEntry>();
            var timedB = new TimingSinkDecorator(new RecordingSink(logB));
            var bufferB = new BufferingSinkDecorator(timedB, capacity: 10);

            bufferB.Write(new SimpleLogEntry { Severity = LogSeverity.Info, Message = "second" });
            Assert.Empty(logB);

            bufferB.Flush();
            Assert.Single(logB);
            Assert.Single(timedB.Durations);
        }

        private sealed class RecordingSink : ILogSink
        {
            private readonly List<LogEntry> _target;
            public RecordingSink(List<LogEntry> target) => _target = target;
            public void Write(LogEntry entry) => _target.Add(entry);
        }

        private sealed class FlakyOnceSink : ILogSink
        {
            private int _calls;
            public List<LogEntry> Accepted { get; } = new List<LogEntry>();

            public void Write(LogEntry entry)
            {
                _calls++;
                if (_calls == 1)
                {
                    throw new TimeoutException("Temporary failure");
                }
                Accepted.Add(entry);
            }
        }

        [Fact]
        public void Decorator_RetryRecoversAfterTransientFailure()
        {
            var flaky = new FlakyOnceSink();
            var retry = new RetrySinkDecorator(flaky, maxRetries: 2);

            retry.Write(new SimpleLogEntry { Severity = LogSeverity.Error, Message = "recovered" });

            Assert.Equal(2, retry.AttemptCount);
            Assert.Single(flaky.Accepted);
        }

        [Fact]
        public void Proxy_VirtualConnection_DoesNotOpenBeforeFirstUse()
        {
            RealDatabaseConnection? created = null;
            var proxy = new LazyDatabaseConnectionProxy(() =>
            {
                created = new RealDatabaseConnection();
                return created;
            });

            Assert.False(proxy.IsOpen);
            Assert.Null(created);

            proxy.Execute("SELECT 1");

            Assert.True(proxy.IsOpen);
            Assert.NotNull(created);
            Assert.Single(created!.ExecutedCommands);
        }

        [Fact]
        public void Proxy_CachingLookup_QueriesUnderlyingSourceOncePerKey()
        {
            var source = new SlowLookupSource(new Dictionary<string, string> { ["1001"] = "ServiceStarted" });
            var cache = new CachingLookupProxy(source);

            var first = cache.GetValue("1001");
            var second = cache.GetValue("1001");

            Assert.Equal(first, second);
            Assert.Equal(1, source.CallCount);
        }

        [Fact]
        public void Composite_AndOrNotRules_EvaluateAccurately()
        {
            ILogFilterRule rule = new And(
                new SeverityAtLeast(LogSeverity.Warning),
                new Not(new MessageContains("healthcheck")));

            var healthcheckWarning = new SimpleLogEntry { Severity = LogSeverity.Warning, Message = "healthcheck ok" };
            var realError = new SimpleLogEntry { Severity = LogSeverity.Error, Message = "disk full" };

            Assert.False(rule.IsMatch(healthcheckWarning));
            Assert.True(rule.IsMatch(realError));
        }

        [Fact]
        public void Composite_LeafAndCompositeShareSameInterface()
        {
            ILogFilterRule leaf = new Or(new MessageContains("timeout"), new MessageContains("refused"));
            var entry = new SimpleLogEntry { Severity = LogSeverity.Info, Message = "Connection refused" };

            Assert.True(leaf.IsMatch(entry));
        }

        [Fact]
        public void Facade_RunsDefaultConfigurationCleanly()
        {
            var output = new List<string>();
            var runResult = LogHubRunner.Run(new LogHubRunConfig
            {
                Environment = "Development",
                SourceType = "in-memory",
                RawEntries = new List<string> { "Event A", "Event B" },
                MinSeverity = LogSeverity.Info,
                ConsoleWriter = line => output.Add(line)
            });

            Assert.Equal(2, runResult.ProcessedMessages.Count);
            Assert.Equal(2, output.Count);
            Assert.Equal(2, runResult.StoredItems.Count);
        }
    }
}