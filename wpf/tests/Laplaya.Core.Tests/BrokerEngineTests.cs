using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;
using Laplaya.Core.Hub.Modules;
using Xunit;

namespace Laplaya.Core.Tests
{
    // la.broker skeleton (contract v19, oz dec 27
    // 2026 core-extraction spec): capability
    // matching provides/needs/wants, methods on both
    // sides, method collections + partial
    // satisfaction, multiple-provider resolution,
    // version refusal, absence-as-value, lifecycle
    // across generations, events, grant checks, and
    // the graph/findings surface.
    public sealed class BrokerEngineTests
    {
        private static void Activate(BrokerEngine engine,
            params (string Id, int Gen)[] gens) =>
            engine.SetActiveGenerations(gens.ToDictionary(
                g => g.Id, g => g.Gen,
                StringComparer.OrdinalIgnoreCase));

        private static BrokerProviderMethod SyncMethod(
            string name, Func<object?, object?> body,
            Type? input = null, Type? output = null) =>
            new BrokerProviderMethod
            {
                Descriptor = new BrokerMethodDescriptor
                {
                    Name = name,
                    Kind = BrokerMethodKind.Sync,
                    InputType = input,
                    OutputType = output ?? typeof(string),
                },
                Sync = body,
            };

        private static IDisposable Provide(
            IBrokerSession session, string capability,
            params BrokerProviderMethod[] methods) =>
            session.Provide(new BrokerProvideDescriptor
            {
                Capability = capability,
                Version = 1,
                Methods = methods,
            });

        private static BrokerMethodDescriptor Expected(
            string name, Type? input = null,
            BrokerMethodKind kind =
                BrokerMethodKind.Sync) =>
            new BrokerMethodDescriptor
            {
                Name = name,
                Kind = kind,
                InputType = input,
                OutputType = typeof(string),
            };

        private static IDisposable Consume(
            IBrokerSession session, string capability,
            List<BrokerDelivery> deliveries,
            BrokerNeedKind kind = BrokerNeedKind.Need,
            BrokerAbsenceBehavior absence =
                BrokerAbsenceBehavior.Degrade,
            int minVersion = 1, int maxVersion = 1,
            string preferred = "",
            params BrokerMethodDescriptor[] expected) =>
            session.Consume(new BrokerConsumeDescriptor
            {
                Capability = capability,
                MinVersion = minVersion,
                MaxVersion = maxVersion,
                Kind = kind,
                Absence = absence,
                PreferredProviderModuleId = preferred,
                ExpectedMethods = expected,
                Receivers = new[]
                {
                    new BrokerReceiverMethod
                    {
                        Name = "on-delivery",
                        Kinds = BrokerDeliveryKinds.All,
                        Handler = deliveries.Add,
                    },
                },
            });

        [Fact]
        public void RegistrationRefusesIncomplete()
        {
            var engine = new BrokerEngine();
            var session = engine.SessionFor("la.fake", 1);
            // provides with no method
            var ex = Assert.Throws<ArgumentException>(
                () => session.Provide(
                    new BrokerProvideDescriptor
                    {
                        Capability = "fake.thing",
                        Version = 1,
                    }));
            Assert.Contains("no method", ex.Message);
            // bad capability name
            Assert.Throws<ArgumentException>(() =>
                Provide(session, "Fake Thing",
                    SyncMethod("go", _ => "x")));
            // delegate does not match declared kind
            Assert.Throws<ArgumentException>(() =>
                session.Provide(
                    new BrokerProvideDescriptor
                    {
                        Capability = "fake.thing",
                        Version = 1,
                        Methods = new[]
                        {
                            new BrokerProviderMethod
                            {
                                Descriptor =
                                    new BrokerMethodDescriptor
                                    {
                                        Name = "go",
                                        Kind =
                                            BrokerMethodKind
                                                .Async,
                                    },
                                Sync = _ => "x",
                            },
                        },
                    }));
            // acts-on-behalf without a grant scope
            var grantless = SyncMethod("send",
                _ => "x");
            grantless.Descriptor.ActsOnBehalf = true;
            ex = Assert.Throws<ArgumentException>(() =>
                Provide(session, "fake.send",
                    grantless));
            Assert.Contains("grant scope",
                ex.Message);
            // consume with no receiver method
            ex = Assert.Throws<ArgumentException>(
                () => session.Consume(
                    new BrokerConsumeDescriptor
                    {
                        Capability = "fake.thing",
                    }));
            Assert.Contains("no receiver",
                ex.Message);
            // receivers not covering withdrawal
            ex = Assert.Throws<ArgumentException>(
                () => session.Consume(
                    new BrokerConsumeDescriptor
                    {
                        Capability = "fake.thing",
                        Receivers = new[]
                        {
                            new BrokerReceiverMethod
                            {
                                Name = "only-matched",
                                Kinds =
                                    BrokerDeliveryKinds
                                        .Matched,
                                Handler = _ => { },
                            },
                        },
                    }));
            Assert.Contains("withdrawn", ex.Message);
            // want + refuse-load
            Assert.Throws<ArgumentException>(() =>
                Consume(session, "fake.thing",
                    new List<BrokerDelivery>(),
                    BrokerNeedKind.Want,
                    BrokerAbsenceBehavior.RefuseLoad));
            // inverted version range
            Assert.Throws<ArgumentException>(() =>
                Consume(session, "fake.thing",
                    new List<BrokerDelivery>(),
                    minVersion: 3, maxVersion: 2));
            // duplicates in one generation
            Provide(session, "fake.thing",
                SyncMethod("go", _ => "x"));
            ex = Assert.Throws<ArgumentException>(
                () => Provide(session, "fake.thing",
                    SyncMethod("go", _ => "y")));
            Assert.Contains("already provided",
                ex.Message);
            Consume(session, "fake.other",
                new List<BrokerDelivery>());
            ex = Assert.Throws<ArgumentException>(
                () => Consume(session, "fake.other",
                    new List<BrokerDelivery>()));
            Assert.Contains("already declared",
                ex.Message);
        }

        [Fact]
        public void MatchFormsAndCallRoutes()
        {
            var engine = new BrokerEngine();
            var provider = engine.SessionFor(
                "la.provider", 1);
            var consumer = engine.SessionFor(
                "la.consumer", 1);
            Provide(provider, "thing.lookup",
                SyncMethod("lookup",
                    arg => "found:" + arg,
                    input: typeof(string)));
            var deliveries = new List<BrokerDelivery>();
            Consume(consumer, "thing.lookup",
                deliveries,
                expected: Expected("lookup",
                    typeof(string)));
            // nobody active yet: no delivery, call
            // resolves absent naming the generation
            Assert.Empty(deliveries);
            Activate(engine, ("la.provider", 1),
                ("la.consumer", 1));
            var delivery = Assert.Single(deliveries);
            Assert.Equal(BrokerDeliveryKind.Matched,
                delivery.Kind);
            Assert.Equal(BrokerMatchState.Met,
                delivery.State);
            Assert.Equal("la.provider",
                delivery.ProviderModuleId);
            var result = consumer.Invoke(
                "thing.lookup", "lookup", "cat");
            Assert.True(result.Delivered);
            Assert.Equal("found:cat", result.Value);
            Assert.Equal("la.provider",
                result.ProviderModuleId);
            // undeclared capability call refused so
            // the graph stays honest
            var refused = consumer.Invoke(
                "thing.other", "lookup", "cat");
            Assert.Equal(BrokerCallOutcome.Refused,
                refused.Outcome);
            Assert.Contains("without declaring",
                refused.Error);
        }

        [Fact]
        public void AbsenceIsAValueAcrossWithdrawal()
        {
            var logs = new List<string>();
            var engine = new BrokerEngine(logs.Add);
            var consumer = engine.SessionFor(
                "la.consumer", 1);
            var deliveries = new List<BrokerDelivery>();
            Consume(consumer, "thing.lookup",
                deliveries,
                expected: Expected("lookup"));
            Activate(engine, ("la.consumer", 1));
            // absence delivered, logged, and a finding
            var absent = Assert.Single(deliveries);
            Assert.Equal(BrokerDeliveryKind.Withdrawn,
                absent.Kind);
            Assert.Equal(BrokerMatchState.Absent,
                absent.State);
            Assert.Contains(logs, l =>
                l.Contains("unmet need"));
            var graph = engine.Graph();
            Assert.Contains(graph.Findings, f =>
                f.Kind == "unmet-need" &&
                f.Severity == "error" &&
                f.ModuleId == "la.consumer");
            var call = consumer.Invoke(
                "thing.lookup", "lookup", null);
            Assert.Equal(BrokerCallOutcome.Absent,
                call.Outcome);
            Assert.Contains("no active provider",
                call.Error);

            // provider appears: match lights up
            var provider = engine.SessionFor(
                "la.provider", 1);
            var handle = Provide(provider,
                "thing.lookup",
                SyncMethod("lookup", _ => "here"));
            Activate(engine, ("la.consumer", 1),
                ("la.provider", 1));
            Assert.Equal(BrokerDeliveryKind.Matched,
                deliveries.Last().Kind);
            Assert.True(consumer.Invoke(
                "thing.lookup", "lookup", null)
                .Delivered);
            Assert.DoesNotContain(engine.Graph()
                .Findings, f =>
                    f.Kind == "unmet-need");

            // provider withdraws: fallback territory
            handle.Dispose();
            Assert.Equal(BrokerDeliveryKind.Withdrawn,
                deliveries.Last().Kind);
            Assert.Equal(BrokerCallOutcome.Absent,
                consumer.Invoke("thing.lookup",
                    "lookup", null).Outcome);
            var node = engine.Graph().Capabilities
                .Single(c => c.Name == "thing.lookup");
            Assert.Equal(2, node.Consumers.Single()
                .AbsentResolutions);
        }

        [Fact]
        public void StagedGenerationDoesNotDisplace()
        {
            var engine = new BrokerEngine();
            var consumer = engine.SessionFor(
                "la.consumer", 1);
            var deliveries = new List<BrokerDelivery>();
            Consume(consumer, "thing.lookup",
                deliveries,
                expected: Expected("lookup"));
            var gen1 = engine.SessionFor(
                "la.provider", 1);
            Provide(gen1, "thing.lookup",
                SyncMethod("lookup", _ => "gen1"));
            Activate(engine, ("la.consumer", 1),
                ("la.provider", 1));
            Assert.Equal("gen1", consumer.Invoke(
                "thing.lookup", "lookup", null).Value);

            // candidate generation registers beside
            // the running one: match unchanged, no
            // delivery
            var gen2 = engine.SessionFor(
                "la.provider", 2);
            Provide(gen2, "thing.lookup",
                SyncMethod("lookup", _ => "gen2"));
            Assert.Equal("gen1", consumer.Invoke(
                "thing.lookup", "lookup", null).Value);
            Assert.Single(deliveries);

            // cutover flips the match whole
            Activate(engine, ("la.consumer", 1),
                ("la.provider", 2));
            Assert.Equal(BrokerDeliveryKind.Changed,
                deliveries.Last().Kind);
            Assert.Equal("gen2", consumer.Invoke(
                "thing.lookup", "lookup", null).Value);

            // old generation drains after cutover:
            // silent, match already moved
            engine.WithdrawGeneration("la.provider", 1);
            Assert.Equal(2, deliveries.Count);
            Assert.Equal("gen2", consumer.Invoke(
                "thing.lookup", "lookup", null).Value);
        }

        [Fact]
        public void MultipleProvidersResolveInOrder()
        {
            var engine = new BrokerEngine();
            var consumer = engine.SessionFor(
                "la.consumer", 1);
            var deliveries = new List<BrokerDelivery>();
            Consume(consumer, "thing.lookup",
                deliveries,
                expected: Expected("lookup"));
            var first = engine.SessionFor(
                "la.first", 1);
            Provide(first, "thing.lookup",
                SyncMethod("lookup", _ => "first"));
            var second = engine.SessionFor(
                "la.second", 1);
            Provide(second, "thing.lookup",
                SyncMethod("lookup", _ => "second"));
            Activate(engine, ("la.consumer", 1),
                ("la.first", 1), ("la.second", 1));
            // tie on preference + priority: first
            // registered wins, ambiguity surfaced
            Assert.Equal("first", consumer.Invoke(
                "thing.lookup", "lookup", null).Value);
            Assert.True(deliveries.Last().Ambiguous);
            Assert.Contains(engine.Graph().Findings,
                f => f.Kind == "ambiguous-match");

            // registry-view override beats the tie
            var broker = engine.SessionFor(
                "la.broker", 1);
            broker.SetMatchOverride("la.consumer",
                "thing.lookup", "la.second");
            Assert.Equal("second", consumer.Invoke(
                "thing.lookup", "lookup", null).Value);
            Assert.False(deliveries.Last().Ambiguous);
            broker.SetMatchOverride("la.consumer",
                "thing.lookup", null);
            Assert.Equal("first", consumer.Invoke(
                "thing.lookup", "lookup", null).Value);

            // a third party may not override
            var meddler = engine.SessionFor(
                "la.meddler", 1);
            Assert.Throws<InvalidOperationException>(
                () => meddler.SetMatchOverride(
                    "la.consumer", "thing.lookup",
                    "la.second"));
        }

        [Fact]
        public void PreferenceAndPriorityBeatOrder()
        {
            var engine = new BrokerEngine();
            var low = engine.SessionFor("la.low", 1);
            low.Provide(new BrokerProvideDescriptor
            {
                Capability = "thing.lookup",
                Version = 1,
                Priority = 1,
                Methods = new[]
                {
                    SyncMethod("lookup", _ => "low"),
                },
            });
            var high = engine.SessionFor("la.high", 1);
            high.Provide(new BrokerProvideDescriptor
            {
                Capability = "thing.lookup",
                Version = 1,
                Priority = 9,
                Methods = new[]
                {
                    SyncMethod("lookup", _ => "high"),
                },
            });
            var deliveries = new List<BrokerDelivery>();
            var consumer = engine.SessionFor(
                "la.consumer", 1);
            Consume(consumer, "thing.lookup",
                deliveries,
                expected: Expected("lookup"));
            Activate(engine, ("la.low", 1),
                ("la.high", 1), ("la.consumer", 1));
            Assert.Equal("high", consumer.Invoke(
                "thing.lookup", "lookup", null).Value);
            Assert.False(deliveries.Last().Ambiguous);

            // declared preference beats priority
            var picky = engine.SessionFor(
                "la.picky", 1);
            Consume(picky, "thing.lookup",
                new List<BrokerDelivery>(),
                preferred: "la.low",
                expected: Expected("lookup"));
            Activate(engine, ("la.low", 1),
                ("la.high", 1), ("la.consumer", 1),
                ("la.picky", 1));
            Assert.Equal("low", picky.Invoke(
                "thing.lookup", "lookup", null).Value);
        }

        [Fact]
        public void VersionRefusalIsLoud()
        {
            var engine = new BrokerEngine();
            var provider = engine.SessionFor(
                "la.provider", 1);
            provider.Provide(
                new BrokerProvideDescriptor
                {
                    Capability = "thing.lookup",
                    Version = 3,
                    Methods = new[]
                    {
                        SyncMethod("lookup",
                            _ => "v3"),
                    },
                });
            var consumer = engine.SessionFor(
                "la.consumer", 1);
            var deliveries = new List<BrokerDelivery>();
            Consume(consumer, "thing.lookup",
                deliveries, minVersion: 1,
                maxVersion: 2,
                expected: Expected("lookup"));
            Activate(engine, ("la.provider", 1),
                ("la.consumer", 1));
            Assert.Equal(BrokerMatchState.Absent,
                deliveries.Last().State);
            Assert.Contains("version refused",
                deliveries.Last().Reason);
            Assert.Contains(engine.Graph().Findings,
                f => f.Kind == "version-refused" &&
                    f.Severity == "error");
            Assert.Equal(BrokerCallOutcome.Absent,
                consumer.Invoke("thing.lookup",
                    "lookup", null).Outcome);

            // provider registers the older version
            // beside the new one during transition
            provider.Provide(
                new BrokerProvideDescriptor
                {
                    Capability = "thing.lookup",
                    Version = 2,
                    Methods = new[]
                    {
                        SyncMethod("lookup",
                            _ => "v2"),
                    },
                });
            Assert.Equal(BrokerDeliveryKind.Matched,
                deliveries.Last().Kind);
            Assert.Equal(2,
                deliveries.Last().ProviderVersion);
            Assert.Equal("v2", consumer.Invoke(
                "thing.lookup", "lookup", null).Value);
        }

        [Fact]
        public void PartialSatisfactionComposes()
        {
            var engine = new BrokerEngine();
            var consumer = engine.SessionFor(
                "la.consumer", 1);
            var deliveries = new List<BrokerDelivery>();
            Consume(consumer, "thing.full",
                deliveries,
                expected: new[]
                {
                    Expected("alpha"),
                    Expected("beta"),
                    Expected("gamma"),
                });
            var partial = engine.SessionFor(
                "la.partial", 1);
            Provide(partial, "thing.full",
                SyncMethod("alpha", _ => "a"),
                SyncMethod("beta", _ => "b"));
            Activate(engine, ("la.consumer", 1),
                ("la.partial", 1));
            var delivery = deliveries.Last();
            Assert.Equal(BrokerMatchState.Partial,
                delivery.State);
            Assert.Equal(new[] { "gamma" },
                delivery.MissingMethods.ToArray());
            Assert.Contains(engine.Graph().Findings,
                f => f.Kind == "partial-need");
            // satisfied methods route; the missing
            // one resolves absent naming the partial
            Assert.Equal("a", consumer.Invoke(
                "thing.full", "alpha", null).Value);
            var missing = consumer.Invoke(
                "thing.full", "gamma", null);
            Assert.Equal(BrokerCallOutcome.Absent,
                missing.Outcome);
            Assert.Contains("partially met",
                missing.Error);

            // a second provider composes the remainder
            var rest = engine.SessionFor("la.rest", 1);
            Provide(rest, "thing.full",
                SyncMethod("gamma", _ => "g"));
            Activate(engine, ("la.consumer", 1),
                ("la.partial", 1), ("la.rest", 1));
            Assert.Equal(BrokerMatchState.Met,
                deliveries.Last().State);
            var routed = consumer.Invoke(
                "thing.full", "gamma", null);
            Assert.Equal("g", routed.Value);
            Assert.Equal("la.rest",
                routed.ProviderModuleId);
        }

        [Fact]
        public async Task MethodCollectionDispatchesByFit()
        {
            var engine = new BrokerEngine();
            var provider = engine.SessionFor(
                "la.provider", 1);
            Provide(provider, "thing.convert",
                SyncMethod("convert",
                    arg => "text:" + arg,
                    input: typeof(string)),
                SyncMethod("convert",
                    arg => "number:" + arg,
                    input: typeof(int)),
                new BrokerProviderMethod
                {
                    Descriptor =
                        new BrokerMethodDescriptor
                        {
                            Name = "fetch",
                            Kind = BrokerMethodKind
                                .Async,
                            OutputType =
                                typeof(string),
                        },
                    Async = _ => Task.FromResult<
                        object?>("fetched"),
                },
                new BrokerProviderMethod
                {
                    Descriptor =
                        new BrokerMethodDescriptor
                        {
                            Name = "watch",
                            Kind = BrokerMethodKind
                                .Streaming,
                            OutputType =
                                typeof(string),
                        },
                    Stream = (_, sink) =>
                    {
                        sink("one");
                        sink("two");
                        return Task.CompletedTask;
                    },
                });
            var consumer = engine.SessionFor(
                "la.consumer", 1);
            Consume(consumer, "thing.convert",
                new List<BrokerDelivery>(),
                expected: new[]
                {
                    Expected("convert",
                        typeof(string)),
                    Expected("fetch", null,
                        BrokerMethodKind.Async),
                    Expected("watch", null,
                        BrokerMethodKind.Streaming),
                });
            Activate(engine, ("la.provider", 1),
                ("la.consumer", 1));
            Assert.Equal("text:cat", consumer.Invoke(
                "thing.convert", "convert", "cat")
                .Value);
            Assert.Equal("number:7", consumer.Invoke(
                "thing.convert", "convert", 7)
                .Value);
            var mismatch = consumer.Invoke(
                "thing.convert", "convert", 1.5);
            Assert.Equal(
                BrokerCallOutcome.SignatureMismatch,
                mismatch.Outcome);
            var fetched = await consumer.InvokeAsync(
                "thing.convert", "fetch", null);
            Assert.Equal("fetched", fetched.Value);
            var items = new List<object?>();
            var streamed = await consumer
                .InvokeStreamAsync("thing.convert",
                    "watch", null, items.Add);
            Assert.True(streamed.Delivered);
            Assert.Equal(2, streamed.Value);
            Assert.Equal(new object?[] { "one", "two" },
                items.ToArray());
        }

        [Fact]
        public void ProviderFailureIsAValue()
        {
            var engine = new BrokerEngine();
            var provider = engine.SessionFor(
                "la.provider", 1);
            Provide(provider, "thing.boom",
                SyncMethod("boom", _ =>
                    throw new InvalidOperationException(
                        "kaput")));
            var consumer = engine.SessionFor(
                "la.consumer", 1);
            Consume(consumer, "thing.boom",
                new List<BrokerDelivery>(),
                expected: Expected("boom"));
            Activate(engine, ("la.provider", 1),
                ("la.consumer", 1));
            var result = consumer.Invoke(
                "thing.boom", "boom", null);
            Assert.Equal(
                BrokerCallOutcome.ProviderError,
                result.Outcome);
            Assert.Contains("kaput", result.Error);
            Assert.Contains("la.provider",
                result.Error);
        }

        [Fact]
        public void GrantCheckLivesAtBroker()
        {
            BrokerProvideDescriptor Sending() =>
                new BrokerProvideDescriptor
                {
                    Capability = "thing.send",
                    Version = 1,
                    Methods = new[]
                    {
                        new BrokerProviderMethod
                        {
                            Descriptor =
                                new BrokerMethodDescriptor
                                {
                                    Name = "send",
                                    Kind =
                                        BrokerMethodKind
                                            .Sync,
                                    OutputType =
                                        typeof(string),
                                    ActsOnBehalf = true,
                                    GrantScope =
                                        "send-message",
                                },
                            Sync = _ => "sent",
                        },
                    },
                };

            // no checker configured: refused by name
            var uncheckedEngine = new BrokerEngine();
            uncheckedEngine.SessionFor("la.provider", 1)
                .Provide(Sending());
            var consumer = uncheckedEngine.SessionFor(
                "la.consumer", 1);
            Consume(consumer, "thing.send",
                new List<BrokerDelivery>(),
                expected: Expected("send"));
            Activate(uncheckedEngine,
                ("la.provider", 1),
                ("la.consumer", 1));
            var refused = consumer.Invoke(
                "thing.send", "send", null);
            Assert.Equal(BrokerCallOutcome.Refused,
                refused.Outcome);
            Assert.Contains("grant send-message",
                refused.Error);

            // checker sees the whole request and can
            // allow or refuse
            var seen = new List<BrokerGrantRequest>();
            var allow = true;
            var engine = new BrokerEngine(null,
                request =>
                {
                    seen.Add(request);
                    return allow;
                });
            engine.SessionFor("la.provider", 1)
                .Provide(Sending());
            var consumer2 = engine.SessionFor(
                "la.consumer", 1);
            Consume(consumer2, "thing.send",
                new List<BrokerDelivery>(),
                expected: Expected("send"));
            Activate(engine, ("la.provider", 1),
                ("la.consumer", 1));
            Assert.Equal("sent", consumer2.Invoke(
                "thing.send", "send", null).Value);
            var request = Assert.Single(seen);
            Assert.Equal("la.consumer",
                request.ConsumerModuleId);
            Assert.Equal("la.provider",
                request.ProviderModuleId);
            Assert.Equal("send-message",
                request.GrantScope);
            allow = false;
            Assert.Equal(BrokerCallOutcome.Refused,
                consumer2.Invoke("thing.send",
                    "send", null).Outcome);
        }

        [Fact]
        public void EventsPublishSubscribeAbsence()
        {
            var engine = new BrokerEngine();
            var publisher = engine.SessionFor(
                "la.publisher", 1);
            var subscriber = engine.SessionFor(
                "la.subscriber", 1);
            var received = new List<object?>();
            subscriber.SubscribeEvent("thing.changed",
                typeof(string), received.Add);
            Activate(engine, ("la.publisher", 1),
                ("la.subscriber", 1));
            // publishing an undeclared topic refused
            var undeclared = publisher.PublishEvent(
                "thing.changed", "hello");
            Assert.False(undeclared.Accepted);
            Assert.Contains("without declaring",
                undeclared.Error);

            publisher.DeclareEvent("thing.changed",
                typeof(string));
            // wrong payload type refused by name
            var wrong = publisher.PublishEvent(
                "thing.changed", 42);
            Assert.False(wrong.Accepted);
            Assert.Contains("String", wrong.Error);
            var ok = publisher.PublishEvent(
                "thing.changed", "hello");
            Assert.True(ok.Accepted);
            Assert.Equal(1, ok.Delivered);
            Assert.Equal(new object?[] { "hello" },
                received.ToArray());

            // subscriber expecting another shape is
            // skipped and counted, never crashed into
            var picky = engine.SessionFor(
                "la.picky", 1);
            picky.SubscribeEvent("thing.changed",
                typeof(int), _ => { });
            Activate(engine, ("la.publisher", 1),
                ("la.subscriber", 1),
                ("la.picky", 1));
            var mixed = publisher.PublishEvent(
                "thing.changed", "again");
            Assert.Equal(1, mixed.Delivered);
            Assert.Equal(1,
                mixed.SkippedTypeMismatch);

            // graph names topic, publisher, subscribers
            var topic = engine.Graph().Events.Single();
            Assert.Equal("thing.changed", topic.Topic);
            Assert.Contains(topic.Publishers, p =>
                p.Contains("la.publisher"));
            Assert.Equal(2, topic.Subscribers.Count);
        }

        [Fact]
        public void RefuseLoadBlockersNamed()
        {
            var engine = new BrokerEngine();
            var consumer = engine.SessionFor(
                "la.consumer", 2);
            Consume(consumer, "thing.lookup",
                new List<BrokerDelivery>(),
                BrokerNeedKind.Need,
                BrokerAbsenceBehavior.RefuseLoad,
                expected: Expected("lookup"));
            var blockers = engine.RefuseLoadBlockers(
                "la.consumer", 2);
            var blocker = Assert.Single(blockers);
            Assert.Contains("thing.lookup", blocker);
            Assert.Contains("refuse-load", blocker);

            // the outgoing generation of the same
            // module does not satisfy the gate
            var old = engine.SessionFor(
                "la.consumer", 1);
            Provide(old, "thing.lookup",
                SyncMethod("lookup", _ => "old"));
            Activate(engine, ("la.consumer", 1));
            Assert.Single(engine.RefuseLoadBlockers(
                "la.consumer", 2));

            // another active provider clears it
            var provider = engine.SessionFor(
                "la.provider", 1);
            Provide(provider, "thing.lookup",
                SyncMethod("lookup", _ => "here"));
            Activate(engine, ("la.consumer", 1),
                ("la.provider", 1));
            Assert.Empty(engine.RefuseLoadBlockers(
                "la.consumer", 2));
        }

        [Fact]
        public void ReceiverSetSplitsByKind()
        {
            var engine = new BrokerEngine();
            var matched = new List<BrokerDelivery>();
            var withdrawn = new List<BrokerDelivery>();
            var consumer = engine.SessionFor(
                "la.consumer", 1);
            consumer.Consume(
                new BrokerConsumeDescriptor
                {
                    Capability = "thing.lookup",
                    ExpectedMethods = new[]
                    {
                        Expected("lookup"),
                    },
                    Receivers = new[]
                    {
                        new BrokerReceiverMethod
                        {
                            Name = "on-matched",
                            Kinds =
                                BrokerDeliveryKinds
                                    .Matched |
                                BrokerDeliveryKinds
                                    .Changed,
                            Handler = matched.Add,
                        },
                        new BrokerReceiverMethod
                        {
                            Name = "on-withdrawn",
                            Kinds =
                                BrokerDeliveryKinds
                                    .Withdrawn,
                            Handler = withdrawn.Add,
                        },
                    },
                });
            Activate(engine, ("la.consumer", 1));
            Assert.Single(withdrawn);
            Assert.Empty(matched);
            var provider = engine.SessionFor(
                "la.provider", 1);
            var handle = Provide(provider,
                "thing.lookup",
                SyncMethod("lookup", _ => "here"));
            Activate(engine, ("la.consumer", 1),
                ("la.provider", 1));
            Assert.Single(matched);
            handle.Dispose();
            Assert.Equal(2, withdrawn.Count);
            Assert.Single(matched);
        }

        [Fact]
        public void DrainedSessionIsRefused()
        {
            var engine = new BrokerEngine();
            var provider = engine.SessionFor(
                "la.provider", 1);
            Provide(provider, "thing.lookup",
                SyncMethod("lookup", _ => "here"));
            Activate(engine, ("la.provider", 1));
            engine.WithdrawGeneration("la.provider", 1);
            Assert.Throws<InvalidOperationException>(
                () => Provide(provider, "thing.other",
                    SyncMethod("go", _ => "x")));
            Assert.Empty(engine.Graph().Capabilities);
            // same generation asked again stays dead
            var again = engine.SessionFor(
                "la.provider", 1);
            Assert.Throws<InvalidOperationException>(
                () => Provide(again, "thing.other",
                    SyncMethod("go", _ => "x")));
        }

        [Fact]
        public void ShellParticipatesAsConsumer()
        {
            var engine = new BrokerEngine();
            var deliveries = new List<BrokerDelivery>();
            Consume(engine.ShellSession(),
                "pet.preview", deliveries,
                BrokerNeedKind.Want,
                expected: Expected("entries"));
            // shell is always active: absence is
            // delivered immediately as a dark want
            Assert.Single(deliveries);
            Assert.Contains(engine.Graph().Findings,
                f => f.Kind == "dark-want" &&
                    f.Severity == "info" &&
                    f.ModuleId == "shell");
            var pet = engine.SessionFor("la.pet", 1);
            Provide(pet, "pet.preview",
                SyncMethod("entries", _ => "[]"));
            Activate(engine, ("la.pet", 1));
            Assert.Equal(BrokerDeliveryKind.Matched,
                deliveries.Last().Kind);
            Assert.Equal("[]", engine.ShellSession()
                .Invoke("pet.preview", "entries", null)
                .Value);
        }

        [Fact]
        public void GraphTextRendersShapeAndLabel()
        {
            var engine = new BrokerEngine();
            var consumer = engine.SessionFor(
                "la.consumer", 1);
            Consume(consumer, "thing.lookup",
                new List<BrokerDelivery>(),
                expected: Expected("lookup"));
            Activate(engine, ("la.consumer", 1));
            var text = BrokerGraphText.Render(
                engine.Graph());
            Assert.Contains("thing.lookup", text);
            Assert.Contains("○ absent", text);
            Assert.Contains("■ [error]", text);
            Assert.Contains("unmet", text);
            var summary = engine.SummaryFor(
                "la.consumer");
            Assert.Contains(summary, line =>
                line.Contains("needs thing.lookup") &&
                line.Contains("absent"));
        }
    }
}
