using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    // hub lifecycle (oz dec 15 2026 ~17:07 cst): status
    // hub_actions parse + hub-action-done args shape. the
    // daemon side of the contract is dialogue_test.go
    // TestHubUpdateAlwaysGatesAndQueues.
    public class HubActionTests
    {
        [Fact]
        public void ParsesQueuedHubActions()
        {
            var status = StatusSnapshot.Parse(
                "{\"ok\":true,\"hub_actions\":[" +
                "{\"id\":\"hub-1\",\"action\":\"update\"," +
                "\"reason\":\"new build\",\"origin\":\"mcp\"}," +
                "{\"id\":\"hub-2\",\"action\":\"reload\"," +
                "\"origin\":\"mcp\"}]}");
            Assert.NotNull(status);
            Assert.Equal(2, status!.HubActions.Count);
            Assert.True(status.HubActions[0].IsUpdate);
            Assert.Equal("new build", status.HubActions[0].Reason);
            Assert.True(status.HubActions[1].IsReload);
            Assert.Empty(status.HubActionParseErrors);
        }

        [Fact]
        public void RefusesMalformedHubActions()
        {
            var status = StatusSnapshot.Parse(
                "{\"hub_actions\":[" +
                "{\"id\":\"\",\"action\":\"update\"}," +
                "{\"id\":\"x\",\"action\":\"explode\"}," +
                "\"nope\"," +
                "{\"id\":\"ok\",\"action\":\"reload\"}]}");
            Assert.NotNull(status);
            Assert.Single(status!.HubActions);
            Assert.Equal("ok", status.HubActions[0].Id);
            Assert.Equal(3, status.HubActionParseErrors.Count);
        }

        [Fact]
        public void OlderDaemonHasNoHubActions()
        {
            var status = StatusSnapshot.Parse("{\"ok\":true}");
            Assert.NotNull(status);
            Assert.Empty(status!.HubActions);
        }

        [Fact]
        public void ParsesConfigSetSettings()
        {
            var status = StatusSnapshot.Parse(
                "{\"hub_actions\":[{\"id\":\"cfg-1\"," +
                "\"action\":\"config-set\",\"settings\":[" +
                "{\"section\":\"hub\"," +
                "\"key\":\"holder_enabled\"," +
                "\"value\":\"true\"}]}]}");
            Assert.NotNull(status);
            Assert.Single(status!.HubActions);
            Assert.True(status.HubActions[0].IsConfigSet);
            Assert.Single(status.HubActions[0].Settings);
            Assert.Equal("holder_enabled",
                status.HubActions[0].Settings[0].Key);
        }

        [Fact]
        public void DoneArgsShape()
        {
            var args = HubAction.BuildDoneArgs(
                "hub-1", true, "restarting into build 99", "applying");
            Assert.Equal("hub-action-done", HubAction.DoneVerb);
            Assert.Equal("hub-1", args["id"]!.GetValue<string>());
            Assert.True(args["ok"]!.GetValue<bool>());
            Assert.Equal("applying", args["phase"]!.GetValue<string>());

            var plain = HubAction.BuildDoneArgs("hub-2", false, "nope");
            Assert.Null(plain["phase"]);
        }
    }
}
