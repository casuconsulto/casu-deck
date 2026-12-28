using System.Collections.Generic;
using CasuDeck.Contracts;
using CasuDeck.LaBroker;
using Laplaya.Core.Hub.Modules;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // core-extraction step 4 seam (oz dec 27
    // 2026): shared upload rules in la.broker,
    // la.irc + la.screenshots reach them as the
    // upload.rules broker capability. pins the
    // moved rules verbatim (caps/kinds/content
    // types, formerly core IrcFormatTests +
    // ConfigKnobTests), the provider/consumer
    // flow through a real BrokerEngine, and
    // absence-as-named-value.
    public sealed class UploadCapabilityTests
    {
        [Fact]
        public void RulesCapsAndKindsVerbatim()
        {
            Assert.Equal(UploadKind.Image,
                UploadRules.Classify("a.png", null));
            Assert.Equal(UploadKind.Audio,
                UploadRules.Classify("a.m4a", ""));
            Assert.Equal(UploadKind.Text,
                UploadRules.Classify("a.json",
                    "application/json"));
            Assert.Equal(UploadKind.Unknown,
                UploadRules.Classify("a.bin", ""));
            Assert.Equal(UploadKind.Rejected,
                UploadRules.Classify("a.pdf",
                    "application/pdf"));
            Assert.Equal("", UploadRules.Check(
                "a.png", "image/png", 1024));
            Assert.Contains("cap", UploadRules.Check(
                "a.png", "image/png",
                UploadRules.ImageCap + 1));
            Assert.Contains("cap", UploadRules.Check(
                "a.txt", "text/plain",
                UploadRules.TextCap + 1));
            Assert.Equal("", UploadRules.Check(
                "a.mp3", "audio/mpeg",
                UploadRules.MediaCap));
            Assert.Equal("image/png",
                UploadRules.ContentTypeFor("a.PNG"));
            Assert.Equal(
                "application/octet-stream",
                UploadRules.ContentTypeFor("a.bin"));
            // ini cap knobs (mb) still drive caps
            Assert.Equal("", UploadRules.Check(
                "a.png", null,
                UploadRules.MbToBytes(2),
                UploadRules.MbToBytes(2),
                UploadRules.MbToBytes(9),
                UploadRules.MbToBytes(1)));
            Assert.Contains("cap", UploadRules.Check(
                "a.png", null,
                UploadRules.MbToBytes(3),
                UploadRules.MbToBytes(2),
                UploadRules.MbToBytes(9),
                UploadRules.MbToBytes(1)));
        }

        private static BrokerEngine EngineWithBroker()
        {
            var engine = new BrokerEngine();
            engine.SetActiveGenerations(
                new Dictionary<string, int>
                {
                    ["la.broker"] = 1,
                    ["la.irc"] = 1,
                    ["la.screenshots"] = 1,
                });
            UploadBrokerProvider.Register(
                engine.SessionFor("la.broker", 1));
            return engine;
        }

        [Fact]
        public void AssessFlowsThroughBroker()
        {
            var engine = EngineWithBroker();
            var irc = engine.SessionFor("la.irc", 1);
            using var want = irc.Consume(
                UploadCapabilities.Want(null));
            Assert.Equal(BrokerMatchState.Met,
                irc.MatchOf(
                    UploadCapabilities.Rules).State);
            var ok = UploadCapabilities.Assess(irc,
                new UploadAssessRequest
                {
                    FileName = "a.png",
                    SizeBytes = 1024,
                });
            Assert.Equal("", ok.Error);
            Assert.Equal(UploadKind.Image, ok.Kind);
            Assert.Equal("image/png",
                ok.ContentType);
            var big = UploadCapabilities.Assess(irc,
                new UploadAssessRequest
                {
                    FileName = "a.png",
                    SizeBytes =
                        UploadRules.ImageCap + 1,
                });
            Assert.Contains("cap", big.Error);
            var shots = engine.SessionFor(
                "la.screenshots", 1);
            using var shotWant = shots.Consume(
                UploadCapabilities.Want(null));
            Assert.Equal("image/png",
                UploadCapabilities.ContentType(
                    shots, "a.PNG"));
        }

        [Fact]
        public void AbsenceIsNamedNotSilent()
        {
            var engine = new BrokerEngine();
            engine.SetActiveGenerations(
                new Dictionary<string, int>
                {
                    ["la.irc"] = 1,
                    ["la.screenshots"] = 1,
                });
            var irc = engine.SessionFor("la.irc", 1);
            using var want = irc.Consume(
                UploadCapabilities.Want(null));
            Assert.Equal(BrokerMatchState.Absent,
                irc.MatchOf(
                    UploadCapabilities.Rules).State);
            var assessed = UploadCapabilities
                .Assess(irc,
                    new UploadAssessRequest
                    {
                        FileName = "a.png",
                        SizeBytes = 1024,
                    });
            Assert.Contains("upload.rules",
                assessed.Error);
            Assert.Contains("unavailable",
                assessed.Error);
            var shots = engine.SessionFor(
                "la.screenshots", 1);
            using var shotWant = shots.Consume(
                UploadCapabilities.Want(null));
            Assert.Equal(
                "application/octet-stream",
                UploadCapabilities.ContentType(
                    shots, "a.png"));
        }
    }
}
