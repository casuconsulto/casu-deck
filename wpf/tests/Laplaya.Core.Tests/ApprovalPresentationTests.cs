using System;
using System.Text.Json;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // presentation tiers (oz dec 16 22:37 cst): tier
    // reading/defaults, escalation schedule, badge.
    public class ApprovalPresentationTests
    {
        private static PendingDialogue Card(
            string tier, string kind =
                PendingDialogue.KindApproval,
            double createdAgoSecs = 0,
            double expiresInSecs = 120,
            bool paused = false)
        {
            var now = DateTimeOffset.UnixEpoch.AddDays(1);
            return new PendingDialogue
            {
                Id = "a1", Kind = kind, Cmd = "hub-update",
                Title = "mcp request: hub-update",
                ApprovalClass = "hub.lifecycle",
                Policy = "veto:120", Presentation = tier,
                CreatedAt = now.AddSeconds(-createdAgoSecs),
                ExpiresAt = now.AddSeconds(expiresInSecs),
                Paused = paused,
            };
        }

        private static DateTimeOffset Now =>
            DateTimeOffset.UnixEpoch.AddDays(1);

        [Theory]
        [InlineData("queue", "queue")]
        [InlineData("toast", "toast")]
        [InlineData("card", "card")]
        [InlineData(" Card ", "card")]
        [InlineData("", "toast")] // old daemon approval
        [InlineData("scream", "toast")]
        public void TierOfApproval(string raw, string want) =>
            Assert.Equal(want, ApprovalPresentation.TierOf(
                Card(raw)));

        [Fact]
        public void TierOfDialogueDefaultsCard() =>
            Assert.Equal("card", ApprovalPresentation.TierOf(
                Card("", PendingDialogue.KindDialogue)));

        [Fact]
        public void ToastAndPopGates()
        {
            Assert.False(ApprovalPresentation.Toasts(
                Card("queue")));
            Assert.True(ApprovalPresentation.Toasts(
                Card("toast")));
            Assert.False(ApprovalPresentation.PopsCard(
                Card("toast")));
            Assert.True(ApprovalPresentation.PopsCard(
                Card("card")));
        }

        [Fact]
        public void EscalationSchedule()
        {
            // 240s window: half at 120s elapsed
            Assert.Equal(ApprovalPresentation.StageNone,
                ApprovalPresentation.EscalationStage(
                    Card("toast", createdAgoSecs: 60,
                        expiresInSecs: 180), Now));
            Assert.Equal(ApprovalPresentation.StageHalfLife,
                ApprovalPresentation.EscalationStage(
                    Card("toast", createdAgoSecs: 130,
                        expiresInSecs: 110), Now));
            Assert.Equal(
                ApprovalPresentation.StageFinalMinute,
                ApprovalPresentation.EscalationStage(
                    Card("toast", createdAgoSecs: 200,
                        expiresInSecs: 40), Now));
            // expired / paused never escalate
            Assert.Equal(ApprovalPresentation.StageNone,
                ApprovalPresentation.EscalationStage(
                    Card("toast", createdAgoSecs: 300,
                        expiresInSecs: -10), Now));
            Assert.Equal(ApprovalPresentation.StageNone,
                ApprovalPresentation.EscalationStage(
                    Card("toast", createdAgoSecs: 200,
                        expiresInSecs: 40, paused: true),
                    Now));
        }

        [Fact]
        public void ShortWindowSkipsHalfLife()
        {
            // 90s window, half at 45s elapsed leaves 45s:
            // inside final minute, so no half-life stage,
            // final-minute only
            Assert.Equal(ApprovalPresentation.StageNone,
                ApprovalPresentation.EscalationStage(
                    Card("toast", createdAgoSecs: 20,
                        expiresInSecs: 70), Now));
            Assert.Equal(
                ApprovalPresentation.StageFinalMinute,
                ApprovalPresentation.EscalationStage(
                    Card("toast", createdAgoSecs: 50,
                        expiresInSecs: 40), Now));
        }

        [Fact]
        public void BadgeAndToastText()
        {
            Assert.Equal("", ApprovalPresentation
                .BadgeText(0));
            Assert.Equal("⚠ 2", ApprovalPresentation
                .BadgeText(2));
            var d = Card("toast");
            Assert.Contains("approval:",
                ApprovalPresentation.ToastTitle(d));
            Assert.Contains("click to open the approvals",
                ApprovalPresentation.ToastBody(d, Now));
            Assert.Contains("click to open the card",
                ApprovalPresentation.ToastBody(
                    Card("card"), Now));
        }

        [Fact]
        public void ParseCarriesPresentation()
        {
            using var doc = JsonDocument.Parse(
                "{\"pending_dialogues\":[{\"id\":\"a1\"," +
                "\"kind\":\"approval\",\"title\":\"t\"," +
                "\"presentation\":\"card\",\"fields\":[]}]}");
            var parsed = Dialogue.ParsePending(
                doc.RootElement);
            Assert.Single(parsed);
            Assert.Equal("card", parsed[0].Presentation);
        }
    }
}
