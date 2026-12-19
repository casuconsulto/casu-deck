using System;
using System.Linq;
using CasuDeck.Contracts;
using CasuDeck.LaPet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // module entry pin (oz dec 19 2026 snapshot 275):
    // module.json entry_type must resolve in the built
    // la.pet assembly, and the assembly's references to
    // the shared contracts/core must record the pinned
    // identity -- per-artifact -p:Version stamps leaked
    // into those refs (0.3.9 vs shell-loaded 0.1.208),
    // resolution refused, and the host reported a
    // present PetModule as "entry type not found".
    public sealed class PetModuleEntryTests
    {
        [Fact]
        public void ManifestEntryTypeResolves()
        {
            var assembly = typeof(PetModule).Assembly;
            Assert.Equal("CasuDeck.LaPet",
                assembly.GetName().Name);
            var entry = assembly.GetType(
                "CasuDeck.LaPet.PetModule",
                throwOnError: true);
            Assert.NotNull(entry);
            Assert.True(typeof(ICasuModule)
                .IsAssignableFrom(entry));
            Assert.False(entry!.IsAbstract);
        }

        [Fact]
        public void SharedReferencesPinned()
        {
            var refs = typeof(PetModule).Assembly
                .GetReferencedAssemblies()
                .Where(r => r.Name ==
                        "CasuDeck.Contracts" ||
                    r.Name == "Laplaya.Core")
                .ToList();
            Assert.Equal(2, refs.Count);
            foreach (var r in refs)
                Assert.Equal(new Version(0, 1, 0, 0),
                    r.Version);
        }
    }
}
