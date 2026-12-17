using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    public class StartOnLoginTests
    {
        private const string Exe =
            @"C:\Users\oz\AppData\Local\Programs\laplaya\casu-deck.exe";

        [Fact]
        public void EnabledSetsQuotedRunValue()
        {
            Assert.Equal("\"" + Exe + "\"",
                StartOnLogin.RunValue(Exe));
            Assert.Equal(StartOnLogin.Action.Set,
                StartOnLogin.Decide(true, null, Exe));
            Assert.Equal(StartOnLogin.Action.Set,
                StartOnLogin.Decide(true,
                    @"C:\old\casu-deck.exe", Exe));
        }

        [Fact]
        public void EnabledAlreadyCorrectIsNone()
        {
            Assert.Equal(StartOnLogin.Action.None,
                StartOnLogin.Decide(true,
                    StartOnLogin.RunValue(Exe), Exe));
        }

        [Fact]
        public void DisabledRemovesOnlyWhenPresent()
        {
            Assert.Equal(StartOnLogin.Action.Remove,
                StartOnLogin.Decide(false,
                    StartOnLogin.RunValue(Exe), Exe));
            Assert.Equal(StartOnLogin.Action.None,
                StartOnLogin.Decide(false, null, Exe));
            Assert.Equal(StartOnLogin.Action.None,
                StartOnLogin.Decide(false, "", Exe));
        }

        [Fact]
        public void StagedOrForeignExeNeverRegisters()
        {
            Assert.False(StartOnLogin.IsRegistrableExe(
                @"C:\Users\oz\AppData\Local\Temp\" +
                @"casu-deck-update-152\app\casu-deck.exe"));
            Assert.False(StartOnLogin.IsRegistrableExe(
                @"C:\dev\testhost.exe"));
            Assert.False(StartOnLogin.IsRegistrableExe(null));
            Assert.True(StartOnLogin.IsRegistrableExe(Exe));
            Assert.Equal(StartOnLogin.Action.None,
                StartOnLogin.Decide(true, null,
                    @"C:\dev\testhost.exe"));
        }
    }
}
