using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    // supervisor: CASU_SUPERVISOR=1 (spawned) or
    // adoption in-process (cutover dec 28 2026) --
    // supervised means lifecycle + daemon autolaunch
    // move to the supervisor; the shell tray stays
    // and heartbeats tray_present (tray restore dec
    // 28 2026) so the rescue tray can hide. anything
    // else is today.
    public class SupervisorModeTests
    {
        [Fact]
        public void OnlyExactOneIsSupervised()
        {
            Assert.True(SupervisorMode.IsSupervised(
                _ => "1"));
            Assert.False(SupervisorMode.IsSupervised(
                _ => null));
            Assert.False(SupervisorMode.IsSupervised(
                _ => ""));
            Assert.False(SupervisorMode.IsSupervised(
                _ => "true"));
            Assert.False(SupervisorMode.IsSupervised(
                _ => "0"));
        }

        [Fact]
        public void ExitReasonRoundTrips()
        {
            var state = new ShellState
            {
                State = "exiting",
                ExitReason = "handoff",
                Pid = 4242,
            };
            var json = state.ToJson();
            Assert.Contains(
                "\"exit_reason\":\"handoff\"", json);
            var parsed = ShellState.Parse(json);
            Assert.NotNull(parsed);
            Assert.Equal("exiting", parsed!.State);
            Assert.Equal("handoff", parsed.ExitReason);
        }

        [Fact]
        public void AdoptionMarksSupervised()
        {
            SupervisorMode.MarkAdopted();
            Assert.True(SupervisorMode.Adopted);
            Assert.True(SupervisorMode.IsSupervised());
            // env check stays pure either way
            Assert.False(SupervisorMode.IsSupervised(
                _ => null));
        }

        [Fact]
        public void SupervisedRoundTrips()
        {
            var state = new ShellState
            {
                State = "running",
                Pid = 4242,
                Supervised = true,
            };
            var json = state.ToJson();
            Assert.Contains(
                "\"supervised\":true", json);
            var parsed = ShellState.Parse(json);
            Assert.NotNull(parsed);
            Assert.True(parsed!.Supervised);
        }

        [Fact]
        public void TrayPresentRoundTrips()
        {
            var state = new ShellState
            {
                State = "running",
                Pid = 4242,
                Supervised = true,
                TrayPresent = true,
            };
            var json = state.ToJson();
            Assert.Contains(
                "\"tray_present\":true", json);
            var parsed = ShellState.Parse(json);
            Assert.NotNull(parsed);
            Assert.True(parsed!.TrayPresent);
        }

        [Fact]
        public void MissingTrayPresentParsesFalse()
        {
            // pre-restore heartbeat: field absent, so
            // the supervisor rescue tray stays up.
            var parsed = ShellState.Parse(
                "{\"state\":\"running\",\"pid\":7," +
                "\"supervised\":true}");
            Assert.NotNull(parsed);
            Assert.False(parsed!.TrayPresent);
        }

        [Fact]
        public void MissingSupervisedParsesFalse()
        {
            // pre-cutover heartbeat: field absent.
            var parsed = ShellState.Parse(
                "{\"state\":\"running\",\"pid\":7}");
            Assert.NotNull(parsed);
            Assert.False(parsed!.Supervised);
        }

        [Fact]
        public void MissingExitReasonParsesEmpty()
        {
            var parsed = ShellState.Parse(
                "{\"state\":\"exiting\",\"pid\":7}");
            Assert.NotNull(parsed);
            Assert.Equal("", parsed!.ExitReason);
        }
    }
}
