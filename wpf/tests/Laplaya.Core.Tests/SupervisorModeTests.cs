using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    // supervisor slice 1: CASU_SUPERVISOR=1 is the whole
    // contract -- supervised shell suppresses its tray
    // and daemon autolaunch; anything else is today.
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
        public void MissingExitReasonParsesEmpty()
        {
            var parsed = ShellState.Parse(
                "{\"state\":\"exiting\",\"pid\":7}");
            Assert.NotNull(parsed);
            Assert.Equal("", parsed!.ExitReason);
        }
    }
}
