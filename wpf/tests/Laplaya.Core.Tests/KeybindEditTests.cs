using System.Linq;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // palette keybind consolidation (oz dec 18 2026): every
    // command bindable from the palette, conflicts block,
    // ini value minimal.
    public class KeybindEditTests
    {
        private static (CommandRegistry, System.Collections.Generic.List<KeybindDef>) Setup()
        {
            var registry = CommandRegistry.Default();
            return (registry, registry.ResolveBinds(null).Binds);
        }

        [Fact]
        public void EveryCommandHasAtLeastOneBindRow()
        {
            var (registry, binds) = Setup();
            foreach (var cmd in registry.Commands)
                Assert.NotEmpty(KeybindEdit.RowsFor(
                    registry, binds, cmd.Action));
        }

        [Fact]
        public void UnboundCommandGetsSlugRowAndBinds()
        {
            var (registry, binds) = Setup();
            var unbound = registry.BindableDefs()
                .First(d => d.Display == "");
            var plan = KeybindEdit.Plan(registry, binds,
                unbound.Slug, "ctrl+alt+win+f9");
            Assert.True(plan.Ok, string.Join(";", plan.Errors));
            Assert.Equal("ctrl+alt+win+f9", plan.IniValue);
        }

        [Fact]
        public void ExactDuplicateBlocks()
        {
            var (registry, binds) = Setup();
            var taken = binds.First(b => b.Display != "");
            var other = registry.BindableDefs()
                .First(d => d.Slug != taken.Slug);
            var plan = KeybindEdit.Plan(registry, binds,
                other.Slug, taken.Display);
            Assert.False(plan.Ok);
            Assert.Contains(plan.Errors,
                e => e.Contains("duplicates"));
        }

        [Fact]
        public void ClearAndDefaultEqualRemoveOverride()
        {
            var (registry, binds) = Setup();
            var def = registry.BindableDefs()
                .First(d => d.Display != "");
            Assert.Null(KeybindEdit.Plan(registry, binds,
                def.Slug, null).IniValue);
            Assert.Null(KeybindEdit.Plan(registry, binds,
                def.Slug, def.Display).IniValue);
        }

        [Fact]
        public void NarratorAndGarbageAndUnknownSlugBlock()
        {
            var (registry, binds) = Setup();
            var slug = registry.BindableDefs()[0].Slug;
            Assert.False(KeybindEdit.Plan(registry, binds,
                slug, "ctrl+win+enter").Ok);
            Assert.False(KeybindEdit.Plan(registry, binds,
                slug, "not a spec!!").Ok);
            Assert.False(KeybindEdit.Plan(registry, binds,
                "no.such.slug", "ctrl+alt+f9").Ok);
        }
    }
}
