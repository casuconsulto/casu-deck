using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // oz dec 18 2026 14:56 cst: ctrl+alt+win+p (daemon
    // status -> options debug) popped settings over and
    // over, killing and reopening instead of toggling.
    public class OptionsToggleTests
    {
        [Fact]
        public void SameFocusAgainCloses()
        {
            // daemon status pressed twice
            Assert.Equal(OptionsToggleAction.Close,
                OptionsToggle.Decide(true,
                    OptionsFocus.Debug, OptionsFocus.Debug));
            Assert.Equal(OptionsToggleAction.Close,
                OptionsToggle.Decide(true,
                    OptionsFocus.Fonts, OptionsFocus.Fonts));
            Assert.Equal(OptionsToggleAction.Close,
                OptionsToggle.Decide(true,
                    OptionsFocus.Auth, OptionsFocus.Auth));
            // pet settings pressed twice (oz dec 19 13:57)
            Assert.Equal(OptionsToggleAction.Close,
                OptionsToggle.Decide(true,
                    OptionsFocus.Pet, OptionsFocus.Pet));
        }

        [Fact]
        public void PlainOptionsTogglesClosed()
        {
            Assert.Equal(OptionsToggleAction.Close,
                OptionsToggle.Decide(true,
                    OptionsFocus.None, OptionsFocus.None));
            Assert.Equal(OptionsToggleAction.Close,
                OptionsToggle.Decide(true,
                    OptionsFocus.Debug, OptionsFocus.None));
        }

        [Fact]
        public void DifferentFocusRefocusesInPlace()
        {
            // options already open plain, daemon status
            // refocuses debug without kill+recreate
            Assert.Equal(OptionsToggleAction.Refocus,
                OptionsToggle.Decide(true,
                    OptionsFocus.None, OptionsFocus.Debug));
            Assert.Equal(OptionsToggleAction.Refocus,
                OptionsToggle.Decide(true,
                    OptionsFocus.Debug, OptionsFocus.Fonts));
            Assert.Equal(OptionsToggleAction.Refocus,
                OptionsToggle.Decide(true,
                    OptionsFocus.Fonts, OptionsFocus.Pet));
            Assert.Equal(OptionsToggleAction.Refocus,
                OptionsToggle.Decide(true,
                    OptionsFocus.Pet, OptionsFocus.Debug));
        }

        [Fact]
        public void HiddenAlwaysShows()
        {
            Assert.Equal(OptionsToggleAction.Show,
                OptionsToggle.Decide(false,
                    OptionsFocus.Debug, OptionsFocus.Debug));
            Assert.Equal(OptionsToggleAction.Show,
                OptionsToggle.Decide(false,
                    OptionsFocus.None, OptionsFocus.None));
        }
    }
}
