using System;
using System.Collections.Generic;

namespace Laplaya.Core
{
    // queue filter (oz dec 16 2026 21:24 cst: "in the
    // player, needs to be a way to filter in queue").
    // pure matching so it is testable without wpf: every
    // whitespace-separated term must appear (case-insensitive
    // substring) in title or artist; empty query matches
    // everything. filtering is a view over the rows only --
    // it never reorders or mutates the queue itself, and
    // rows keep their real queue index for play/remove/move.
    public static class QueueFilter
    {
        public static string[] Terms(string? query) =>
            string.IsNullOrWhiteSpace(query)
                ? Array.Empty<string>()
                : query.Split(
                    new[] { ' ', '\t', '\r', '\n' },
                    StringSplitOptions.RemoveEmptyEntries);

        public static bool IsFiltering(string? query) =>
            Terms(query).Length > 0;

        public static bool Matches(string title, string artist,
            string? query)
        {
            var hay = (title ?? "") + " " + (artist ?? "");
            foreach (var term in Terms(query))
            {
                // rename aliases + diacritic fold: 888hgc
                // finds hgc, ozmos finds ożmøs (dec 18).
                if (!ArtistNames.TermMatches(hay,
                        ArtistNames.NormalizeTerm(
                            term.ToLowerInvariant())))
                    return false;
            }
            return true;
        }

        // indices of matching rows, original order preserved
        public static List<int> MatchingIndices(
            IReadOnlyList<(string Title, string Artist)> rows,
            string? query)
        {
            var result = new List<int>();
            for (int i = 0; i < rows.Count; i++)
                if (Matches(rows[i].Title, rows[i].Artist, query))
                    result.Add(i);
            return result;
        }
    }
}
