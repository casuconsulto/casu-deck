using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

namespace CasuDeck.LaBroker
{
    // registry view window: the capability graph in
    // one pane, findings in another, match-override
    // controls under the graph. rendering only --
    // the graph text shaping lives in core
    // (BrokerGraphText) and matching lives in the
    // host engine. state is shape + label, never
    // colour alone.
    public sealed class BrokerWindow : Window
    {
        private readonly IModuleHostContext _host;
        private readonly TextBox _graphText;
        private readonly TextBox _findingsText;
        private readonly WrapPanel _overrides;
        private readonly TextBlock _status;

        public BrokerWindow(IModuleHostContext host)
        {
            _host = host;
            Title = "la.broker";
            Width = 860;
            Height = 600;

            var root = new DockPanel();
            _status = new TextBlock
            {
                Margin = new Thickness(8, 6, 8, 6),
                Text = "capability graph",
            };
            DockPanel.SetDock(_status, Dock.Top);
            root.Children.Add(_status);

            _overrides = new WrapPanel
            {
                Margin = new Thickness(8, 0, 8, 8),
            };
            DockPanel.SetDock(_overrides, Dock.Bottom);
            root.Children.Add(_overrides);

            var tabs = new TabControl
            {
                Margin = new Thickness(8, 0, 8, 8),
            };
            _graphText = GraphBox();
            _findingsText = GraphBox();
            tabs.Items.Add(new TabItem
            {
                Header = "graph",
                Content = _graphText,
            });
            tabs.Items.Add(new TabItem
            {
                Header = "findings",
                Content = _findingsText,
            });
            root.Children.Add(tabs);
            Content = root;
        }

        private static TextBox GraphBox() => new TextBox
        {
            IsReadOnly = true,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            VerticalScrollBarVisibility =
                ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility =
                ScrollBarVisibility.Auto,
            TextWrapping = TextWrapping.NoWrap,
            BorderThickness = new Thickness(0),
        };

        // called on graph change from whatever thread
        // drove the swap; marshal before touching ui.
        public void Refresh(BrokerGraphSnapshot graph)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(
                    () => Refresh(graph)));
                return;
            }
            _graphText.Text =
                BrokerGraphText.Render(graph);
            _findingsText.Text = graph.Findings.Count ==
                    0
                ? "no findings: every need is met"
                : string.Join("\n",
                    graph.Findings.Select(f =>
                        BrokerGraphText.SeverityMark(
                            f.Severity) + " " +
                        f.Message));
            var unmet = graph.Findings.Count(f =>
                f.Severity == "error");
            _status.Text = graph.Capabilities.Count +
                " capabilities, " + graph.Events.Count +
                " event topics, " +
                graph.Findings.Count + " findings" +
                (unmet > 0
                    ? " (" + unmet + " unmet needs)"
                    : "");
            RebuildOverrides(graph);
        }

        // one button per candidate provider for each
        // consumer with a choice to make, plus clear.
        // the override is visible in the graph to
        // everyone; ambiguity is never silently bound.
        private void RebuildOverrides(
            BrokerGraphSnapshot graph)
        {
            _overrides.Children.Clear();
            foreach (var capability in
                graph.Capabilities)
            {
                foreach (var consumer in
                    capability.Consumers)
                {
                    if (!consumer.Active ||
                        consumer.CandidateProviders
                            .Count < 2)
                        continue;
                    var label = new TextBlock
                    {
                        Text = consumer.ModuleId +
                            " " + capability.Name +
                            " -> ",
                        Margin = new Thickness(
                            0, 4, 4, 4),
                        VerticalAlignment =
                            VerticalAlignment.Center,
                    };
                    _overrides.Children.Add(label);
                    foreach (var candidate in
                        consumer.CandidateProviders)
                    {
                        var providerModule = candidate
                            .Split(' ')[0];
                        var button = new Button
                        {
                            Content = candidate,
                            Margin = new Thickness(
                                0, 2, 4, 2),
                            Padding = new Thickness(
                                8, 2, 8, 2),
                        };
                        var consumerId =
                            consumer.ModuleId;
                        var capabilityName =
                            capability.Name;
                        button.Click += (_, _) =>
                            Override(consumerId,
                                capabilityName,
                                providerModule);
                        _overrides.Children.Add(button);
                    }
                    if (consumer
                            .OverrideProviderModuleId !=
                        "")
                    {
                        var clear = new Button
                        {
                            Content = "clear override",
                            Margin = new Thickness(
                                0, 2, 12, 2),
                            Padding = new Thickness(
                                8, 2, 8, 2),
                        };
                        var consumerId =
                            consumer.ModuleId;
                        var capabilityName =
                            capability.Name;
                        clear.Click += (_, _) =>
                            Override(consumerId,
                                capabilityName, null);
                        _overrides.Children.Add(clear);
                    }
                }
            }
        }

        private void Override(string consumerModuleId,
            string capability,
            string? providerModuleId)
        {
            try
            {
                _host.Broker.SetMatchOverride(
                    consumerModuleId, capability,
                    providerModuleId);
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "la.broker match override", ex);
                _host.ShowError(
                    "match override refused: " +
                    ex.Message);
            }
        }
    }
}
