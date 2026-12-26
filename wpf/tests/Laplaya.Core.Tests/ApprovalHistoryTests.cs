using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    public class ApprovalHistoryTests
    {
        [Fact]
        public void ParsePageAndRowText()
        {
            var page = ApprovalHistory.Parse(
                "{\"entries\":[{\"seq\":3,\"id\":\"r1\"," +
                "\"kind\":\"exec\",\"title\":\"ping drill\"," +
                "\"resolution\":\"refused\"," +
                "\"resolved_at\":\"2026-12-17T07:00:00Z\"," +
                "\"answered_via\":\"phone\"," +
                "\"source\":\"api\"}]," +
                "\"next_before\":\"x|r1\",\"sync\":{" +
                "\"cached\":3,\"last_error\":\"\"," +
                "\"last_sync\":\"2026-12-17T07:01:00Z\"}}");
            Assert.Single(page.Entries);
            Assert.Equal("x|r1", page.NextBefore);
            Assert.Contains("refused", page.Entries[0].RowText());
            Assert.Contains("ping drill",
                page.Entries[0].RowText());
            Assert.Contains("synced", page.SyncStatus);
        }

        [Fact]
        public void ParseIdentityKeyAndAskCount()
        {
            var page = ApprovalHistory.Parse(
                "{\"entries\":[{\"id\":\"r1\"," +
                "\"kind\":\"approval\",\"title\":\"pause\"," +
                "\"resolution\":\"approved\"," +
                "\"dedupe_key\":\"abc123\"," +
                "\"ask_count\":3,\"source\":\"local\"}],\" +
                "\"sync\":{\"cached\":1}}");
            var e = Assert.Single(page.Entries);
            Assert.Equal("abc123", e.DedupeKey);
            Assert.Equal(3, e.AskCount);
            Assert.Contains("asked", e.RowText());
            Assert.Contains("dedupe key abc123",
                e.DetailText());
        }

        [Fact]
        public void ParseOfflineSyncStatus()
        {
            var page = ApprovalHistory.Parse(
                "{\"entries\":[],\"sync\":{\"cached\":0," +
                "\"last_error\":\"ledger http 401\"}}");
            Assert.Contains("offline/cache", page.SyncStatus);
        }
    }
}
