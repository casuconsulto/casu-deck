using System.Collections.Generic;
using System.Text;
using CasuDeck.Contracts;

namespace Laplaya.Core.Hub
{
    // plain-text rendering of the la.broker
    // capability graph: the registry view window
    // shows these lines, and diagnostics can log
    // them verbatim. state is shape + label, never
    // colour alone.
    public static class BrokerGraphText
    {
        public static string StateMark(string state) =>
            state switch
            {
                "met" => "● met",
                "partial" => "◐ partial",
                "absent" => "○ absent",
                "staged" => "◌ staged",
                _ => "? " + state,
            };

        public static List<string> Lines(
            BrokerGraphSnapshot graph)
        {
            var lines = new List<string>();
            if (graph.Capabilities.Count == 0 &&
                graph.Events.Count == 0)
            {
                lines.Add(
                    "no capabilities declared yet");
                lines.Add(
                    "modules declare provides / " +
                    "needs / wants as they move " +
                    "onto the broker");
                return lines;
            }
            foreach (var capability in
                graph.Capabilities)
            {
                lines.Add(capability.Name);
                foreach (var provider in
                    capability.Providers)
                    lines.Add("  provides  " +
                        provider.ModuleId + " gen " +
                        provider.Generation + " v" +
                        provider.Version +
                        (provider.Priority != 0
                            ? " priority " +
                              provider.Priority
                            : "") +
                        (provider.Active
                            ? "" : " (staged)") +
                        "  [" +
                        string.Join("; ",
                            provider.Methods) + "]");
                foreach (var consumer in
                    capability.Consumers)
                {
                    var line = "  " +
                        (consumer.Kind == "need"
                            ? "needs   "
                            : "wants   ") + "  " +
                        consumer.ModuleId + " gen " +
                        consumer.Generation + " v" +
                        consumer.MinVersion + ".." +
                        consumer.MaxVersion + "  " +
                        StateMark(consumer.State);
                    if (consumer
                            .MatchedProviderModuleId !=
                        "")
                        line += " via " +
                            consumer
                                .MatchedProviderModuleId +
                            " v" +
                            consumer
                                .MatchedProviderVersion;
                    if (consumer.Ambiguous)
                        line += "  ⚠ ambiguous (" +
                            string.Join(", ",
                                consumer
                                    .CandidateProviders) +
                            ")";
                    if (consumer.MissingMethods
                            .Count > 0)
                        line += "  missing " +
                            string.Join(", ",
                                consumer.MissingMethods);
                    if (consumer
                            .OverrideProviderModuleId !=
                        "")
                        line += "  override -> " +
                            consumer
                                .OverrideProviderModuleId;
                    else if (consumer
                            .PreferredProviderModuleId !=
                        "")
                        line += "  prefers " +
                            consumer
                                .PreferredProviderModuleId;
                    if (consumer.AbsentResolutions > 0)
                        line += "  absent calls " +
                            consumer.AbsentResolutions;
                    lines.Add(line);
                    if (consumer.Reason != "")
                        lines.Add("      " +
                            consumer.Reason);
                }
            }
            foreach (var topic in graph.Events)
            {
                lines.Add("event " + topic.Topic +
                    (topic.PayloadType == ""
                        ? ""
                        : " (" + topic.PayloadType +
                          ")"));
                foreach (var publisher in
                    topic.Publishers)
                    lines.Add("  publishes  " +
                        publisher);
                foreach (var subscriber in
                    topic.Subscribers)
                    lines.Add("  subscribes " +
                        subscriber);
            }
            if (graph.Findings.Count > 0)
            {
                lines.Add("");
                lines.Add("findings");
                foreach (var finding in graph.Findings)
                    lines.Add("  " +
                        SeverityMark(finding.Severity) +
                        " " + finding.Message);
            }
            return lines;
        }

        public static string SeverityMark(
            string severity) => severity switch
        {
            "error" => "■ [error]",
            "warning" => "▲ [warning]",
            _ => "● [info]",
        };

        public static string Render(
            BrokerGraphSnapshot graph)
        {
            var builder = new StringBuilder();
            foreach (var line in Lines(graph))
                builder.AppendLine(line);
            return builder.ToString().TrimEnd();
        }
    }
}
