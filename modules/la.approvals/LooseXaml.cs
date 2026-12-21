using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace CasuDeck.LaApprovals
{
    // loose-xaml load (la.irc pattern, dec 20 2026):
    // surface markup ships as embedded resource
    // parsed by XamlReader, never compiled baml --
    // baml roots module types in the default
    // context and pins the collectible generation
    // (docs/hot-swap.md tier 2). styles/brushes/
    // fonts resolve from shell application
    // resources. a missing x:Name is a construct-
    // time throw the module host health-checks by
    // name, never a null field discovered on click.
    internal static class LooseXaml
    {
        public static void Load(Window window,
            string resourceName)
        {
            var asm = typeof(LooseXaml).Assembly;
            using var stream = asm
                .GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException(
                    "la.approvals embedded xaml missing: " +
                    resourceName);
            var root = (Border)XamlReader.Load(stream);
            window.Content = root;
            var scope = NameScope.GetNameScope(root);
            if (scope != null)
                NameScope.SetNameScope(window, scope);
        }

        public static T Named<T>(Window window,
            string name) where T : class
        {
            var hit = window.FindName(name) as T;
            if (hit != null) return hit;
            hit = FindNamedInTree(window.Content, name)
                as T;
            return hit ?? throw new
                InvalidOperationException(
                    "la.approvals xaml name missing: " +
                    name);
        }

        private static object? FindNamedInTree(
            object? node, string name)
        {
            if (node is FrameworkElement el)
            {
                if (el.Name == name) return el;
                foreach (var child in LogicalTreeHelper
                             .GetChildren(el))
                {
                    var hit = FindNamedInTree(child, name);
                    if (hit != null) return hit;
                }
            }
            return null;
        }
    }
}
