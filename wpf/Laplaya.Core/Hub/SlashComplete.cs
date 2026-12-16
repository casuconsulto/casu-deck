using System;
using System.Collections.Generic;
using System.Linq;

namespace Laplaya.Core.Hub
{
    // grammar-driven slash completion (oz dec 16 16:03 cst,
    // dsl-ide rules from dec 4): only offer what is
    // syntactically acceptable at the caret; popup only
    // mid-edit on a partial token or explicit tab; never on
    // a complete token / complete valid line; invalid-but-
    // close command gets a did-you-mean correction separate
    // from completion; glue insertion lands the caret on a
    // selected placeholder, typing replaces it; signature
    // strip follows the caret with the active arg marked.
    // pure: sources (channels/nicks) are passed in.
    public enum SlashArgKind
    {
        Channel, Nick, Choice, Freeform, Rest,
    }

    public sealed class SlashArg
    {
        public string Name { get; set; } = "";
        public SlashArgKind Kind { get; set; }
        public bool Required { get; set; } = true;
        public string[] Choices { get; set; } =
            Array.Empty<string>();
        public string Placeholder => "<" + Name + ">";
    }

    public sealed class SlashItem
    {
        public string Insert { get; set; } = "";
        public string Label { get; set; } = "";
        public string Detail { get; set; } = "";
        public bool DidYouMean { get; set; }
    }

    public sealed class SlashCompletion
    {
        public bool Open { get; set; }
        public List<SlashItem> Items { get; set; } =
            new List<SlashItem>();
        public int ReplaceStart { get; set; }
        public int ReplaceEnd { get; set; }
        public SlashCommand? Command { get; set; }
        // -1 = command position, else arg index
        public int ActiveArg { get; set; } = -1;
        // signature strip: (text, isActiveArg) segments
        public List<(string Text, bool Active)> Signature
        { get; set; } = new List<(string, bool)>();
        public bool SignatureOnly =>
            !Open && Signature.Count > 0;
    }

    // bash-semantics tab (oz dec 16 2026 ~16:28 cst, via
    // la.irc chat): one candidate completes fully (glue
    // placeholder / trailing space stays); multiple extend
    // the token to the longest common prefix when that is
    // longer than typed, popup stays listing candidates;
    // prefix == typed leaves text unchanged, popup is the
    // feedback; zero candidates does nothing. matching +
    // prefix computation case-insensitive, inserted text
    // uses candidate casing. arrow/enter/click accept is
    // unchanged -- tab no longer accepts/cycles.
    public enum SlashTabKind
    {
        None,     // zero candidates: text untouched
        Complete, // single candidate applied (with glue)
        Extend,   // multiple: token extended to the lcp
        Show,     // multiple, lcp == typed: popup feedback
        Advance,  // complete command -> first-arg glue
    }

    public sealed class SlashTabResult
    {
        public SlashTabKind Kind { get; set; } =
            SlashTabKind.None;
        // popup state to render after the tab
        public SlashCompletion Completion { get; set; } =
            new SlashCompletion();
        public string Text { get; set; } = "";
        public int SelStart { get; set; }
        public int SelLen { get; set; }
        public bool TextChanged { get; set; }
    }

    public static class SlashComplete
    {
        // longest common prefix, case-insensitive compare,
        // first candidate's casing in the result
        public static string LongestCommonPrefix(
            IReadOnlyList<string> candidates)
        {
            if (candidates.Count == 0) return "";
            var first = candidates[0];
            int len = first.Length;
            for (int i = 1; i < candidates.Count; i++)
            {
                var c = candidates[i];
                int n = Math.Min(len, c.Length);
                int j = 0;
                while (j < n && char.ToLowerInvariant(first[j])
                        == char.ToLowerInvariant(c[j]))
                    j++;
                len = j;
                if (len == 0) break;
            }
            return first.Substring(0, len);
        }

        // one tab press, every context: slash command /
        // channel / nick / choice arg, plain-message nick.
        public static SlashTabResult TabComplete(string text,
            int caret, IReadOnlyList<string> channels,
            IReadOnlyList<string> nicks)
        {
            caret = Math.Clamp(caret, 0, text.Length);
            var result = new SlashTabResult
            {
                Text = text,
                SelStart = caret,
            };
            bool slash = text.StartsWith("/",
                    StringComparison.Ordinal) &&
                !text.StartsWith("//",
                    StringComparison.Ordinal);
            var completion = slash
                ? Complete(text, caret, channels, nicks,
                    explicitTab: true)
                : PlainNick(text, caret, nicks);
            result.Completion = completion;

            if (completion.Items.Count == 1)
            {
                var item = completion.Items[0];
                var (newText, sel, len) = slash
                    ? Apply(text, completion, item)
                    : ApplyPlainNick(text, completion, item);
                result.Kind = SlashTabKind.Complete;
                result.Text = newText;
                result.SelStart = sel;
                result.SelLen = len;
                result.TextChanged = newText != text;
                // popup after a full completion: signature
                // follows the caret, offers close (same as
                // enter/click accept)
                result.Completion = slash
                    ? Complete(newText, sel + len, channels,
                        nicks, explicitTab: false)
                    : new SlashCompletion();
                if (slash)
                {
                    result.Completion.Items =
                        new List<SlashItem>();
                    result.Completion.Open = false;
                }
                return result;
            }

            if (completion.Items.Count > 1)
            {
                // typed = token text up to the caret; a
                // selected glue placeholder counts as empty
                int start = completion.ReplaceStart;
                int end = completion.ReplaceEnd;
                var token = text.Substring(start,
                    Math.Max(0, end - start));
                bool placeholder = token.Length >= 2 &&
                    token[0] == '<' &&
                    token[token.Length - 1] == '>';
                var typed = placeholder ? ""
                    : text.Substring(start,
                        Math.Max(0,
                            Math.Min(caret, end) - start));
                var lcp = LongestCommonPrefix(completion
                    .Items.Select(i => i.Insert).ToList());
                bool extends = lcp.Length > typed.Length &&
                    !string.Equals(lcp, typed,
                        StringComparison.OrdinalIgnoreCase);
                if (!extends)
                {
                    result.Kind = SlashTabKind.Show;
                    return result;
                }
                var newText = text.Substring(0, start) + lcp +
                    text.Substring(end);
                result.Kind = SlashTabKind.Extend;
                result.Text = newText;
                result.SelStart = start + lcp.Length;
                result.SelLen = 0;
                result.TextChanged = true;
                // popup stays, narrowed to the extended
                // prefix, replace span follows the token
                var narrowed = new SlashCompletion
                {
                    Open = true,
                    Items = completion.Items.Where(i =>
                        i.Insert.StartsWith(lcp,
                            StringComparison
                                .OrdinalIgnoreCase)).ToList(),
                    ReplaceStart = start,
                    ReplaceEnd = start + lcp.Length,
                    Command = completion.Command,
                    ActiveArg = completion.ActiveArg,
                    Signature = completion.Signature,
                };
                result.Completion = narrowed;
                return result;
            }

            // zero candidates: complete command advances to
            // its first-arg placeholder (existing glue);
            // anything else does nothing
            if (slash)
            {
                var adv = ApplyAdvance(text, caret);
                if (adv != null)
                {
                    result.Kind = SlashTabKind.Advance;
                    result.Text = adv.Value.Text;
                    result.SelStart = adv.Value.SelStart;
                    result.SelLen = adv.Value.SelLen;
                    result.TextChanged = true;
                    result.Completion = Complete(
                        adv.Value.Text,
                        adv.Value.SelStart + adv.Value.SelLen,
                        channels, nicks, explicitTab: false);
                    result.Completion.Items =
                        new List<SlashItem>();
                    result.Completion.Open = false;
                }
            }
            return result;
        }

        private static SlashArg A(string name,
            SlashArgKind kind, bool req = true,
            params string[] choices) => new SlashArg
            {
                Name = name, Kind = kind, Required = req,
                Choices = choices,
            };

        // syntax schema per command (registry in Slash)
        public static readonly Dictionary<string, SlashArg[]>
            Schema = new Dictionary<string, SlashArg[]>
        {
            ["ai"] = new[] { A("question", SlashArgKind.Rest) },
            ["np"] = Array.Empty<SlashArg>(),
            ["me"] = new[] { A("action", SlashArgKind.Rest) },
            ["msg"] = new[]
            {
                A("nick", SlashArgKind.Nick),
                A("message", SlashArgKind.Rest),
            },
            ["join"] = new[]
                { A("channel", SlashArgKind.Channel) },
            ["part"] = new[]
                { A("#channel", SlashArgKind.Channel, false) },
            ["topic"] = new[]
                { A("new topic", SlashArgKind.Rest, false) },
            ["op"] = new[] { A("nick", SlashArgKind.Nick) },
            ["deop"] = new[] { A("nick", SlashArgKind.Nick) },
            ["voice"] = new[] { A("nick", SlashArgKind.Nick) },
            ["devoice"] = new[]
                { A("nick", SlashArgKind.Nick) },
            ["kick"] = new[]
            {
                A("nick", SlashArgKind.Nick),
                A("reason", SlashArgKind.Rest, false),
            },
            // masks are freeform-valid; nicks still complete
            ["ban"] = new[]
                { A("nick|mask", SlashArgKind.Nick) },
            ["unban"] = new[]
                { A("nick|mask", SlashArgKind.Nick) },
            ["mode"] = new[]
            {
                A("#chan|+modes", SlashArgKind.Choice, true,
                    "+o", "-o", "+v", "-v", "+m", "-m",
                    "+i", "-i", "+t", "-t", "+n", "-n"),
                A("args", SlashArgKind.Rest, false),
            },
            ["invite"] = new[]
            {
                A("nick", SlashArgKind.Nick),
                A("#chan", SlashArgKind.Channel, false),
            },
            ["whois"] = new[]
                { A("nick", SlashArgKind.Nick) },
            ["nick"] = new[]
                { A("newnick", SlashArgKind.Freeform) },
            ["notice"] = new[]
            {
                A("nick", SlashArgKind.Nick),
                A("message", SlashArgKind.Rest),
            },
            ["away"] = new[]
                { A("message", SlashArgKind.Rest, false) },
            ["back"] = Array.Empty<SlashArg>(),
            ["quote"] = new[]
                { A("raw irc line", SlashArgKind.Rest) },
        };

        private sealed class Span
        {
            public int Start; public int End;
            public string Text = "";
        }

        private static List<Span> Tokenize(string text)
        {
            var spans = new List<Span>();
            int i = 0;
            while (i < text.Length)
            {
                if (char.IsWhiteSpace(text[i])) { i++; continue; }
                int s = i;
                while (i < text.Length &&
                       !char.IsWhiteSpace(text[i])) i++;
                spans.Add(new Span
                {
                    Start = s, End = i,
                    Text = text.Substring(s, i - s),
                });
            }
            return spans;
        }

        public static SlashCompletion Complete(string text,
            int caret, IReadOnlyList<string> channels,
            IReadOnlyList<string> nicks, bool explicitTab)
        {
            var none = new SlashCompletion();
            if (string.IsNullOrEmpty(text) ||
                text.Contains("\n") ||
                !text.StartsWith("/", StringComparison.Ordinal) ||
                text.StartsWith("//", StringComparison.Ordinal))
                return none;
            caret = Math.Clamp(caret, 0, text.Length);
            var spans = Tokenize(text);
            if (spans.Count == 0) return none;

            // which token is the caret in / after?
            int tok = -1;
            for (int i = 0; i < spans.Count; i++)
                if (caret >= spans[i].Start &&
                    caret <= spans[i].End) { tok = i; break; }
            bool trailingSpace = caret > 0 &&
                char.IsWhiteSpace(text[caret - 1]) &&
                caret == text.Length;
            if (tok < 0 && trailingSpace)
                tok = spans.Count; // empty next slot
            if (tok < 0) return none; // caret in a gap

            if (tok == 0)
                return CommandPosition(text, caret, spans[0],
                    explicitTab, channels, nicks);

            var cmdName = spans[0].Text.Substring(1)
                .ToLowerInvariant();
            var cmd = Slash.Commands.FirstOrDefault(
                c => c.Name == cmdName);
            if (cmd == null) return none;
            var args = Schema[cmdName];
            int argIndex = tok - 1;
            var result = new SlashCompletion
            {
                Command = cmd,
                ActiveArg = Math.Min(argIndex,
                    Math.Max(0, args.Length - 1)),
                Signature = SignatureFor(cmd, args, argIndex),
            };
            if (argIndex >= args.Length)
            {
                // past the schema: rest/freeform territory
                // or extra tokens -- complete valid, no popup
                result.ActiveArg = args.Length - 1;
                return result;
            }
            var arg = args[argIndex];
            // a rest arg swallows following tokens
            if (arg.Kind == SlashArgKind.Rest ||
                arg.Kind == SlashArgKind.Freeform)
                return result; // signature only, never popup

            string partial; int rStart, rEnd;
            if (tok < spans.Count)
            {
                partial = spans[tok].Text
                    .Substring(0, caret - spans[tok].Start);
                rStart = spans[tok].Start;
                rEnd = spans[tok].End;
            }
            else
            {
                partial = ""; rStart = rEnd = caret;
            }
            // placeholder glue token: tab completes it as an
            // empty partial; typing replaces the selection
            if (partial == arg.Placeholder ||
                (tok < spans.Count &&
                 spans[tok].Text == arg.Placeholder))
            {
                partial = "";
                if (tok < spans.Count)
                { rStart = spans[tok].Start; rEnd = spans[tok].End; }
            }
            if (partial == "" && !explicitTab)
                return result; // empty slot: tab summons

            var items = Offers(arg, partial, channels, nicks);
            // complete token: exact match, caret at its end,
            // not explicit -> no popup
            if (!explicitTab && tok < spans.Count &&
                caret == spans[tok].End &&
                items.Any(it => string.Equals(it.Insert,
                    spans[tok].Text,
                    StringComparison.OrdinalIgnoreCase)))
                return result;
            result.Items = items;
            result.Open = items.Count > 0;
            result.ReplaceStart = rStart;
            result.ReplaceEnd = rEnd;
            return result;
        }

        private static SlashCompletion CommandPosition(
            string text, int caret, Span span,
            bool explicitTab,
            IReadOnlyList<string> channels,
            IReadOnlyList<string> nicks)
        {
            var partial = span.Text
                .Substring(1, Math.Max(0, caret - span.Start - 1))
                .ToLowerInvariant();
            var exact = Slash.Commands.FirstOrDefault(
                c => c.Name == span.Text.Substring(1)
                    .ToLowerInvariant());
            var result = new SlashCompletion
            {
                ReplaceStart = span.Start + 1,
                ReplaceEnd = span.End,
                ActiveArg = -1,
            };
            if (exact != null && caret == span.End)
            {
                result.Command = exact;
                result.Signature = SignatureFor(exact,
                    Schema[exact.Name], -1);
                if (!explicitTab)
                    return result; // complete token: no popup
                // explicit tab on complete command: offer
                // nothing, signature only (ui advances to
                // first arg placeholder via ApplyAdvance)
                return result;
            }
            var matches = Slash.Filter(partial);
            if (matches.Count > 0)
            {
                result.Items = matches.Select(c =>
                    new SlashItem
                    {
                        Insert = c.Name,
                        Label = c.Usage,
                        Detail = c.Description,
                    }).ToList();
                result.Open = true;
                if (matches.Count == 1)
                {
                    result.Command = matches[0];
                    result.Signature = SignatureFor(matches[0],
                        Schema[matches[0].Name], -1);
                }
                return result;
            }
            // invalid-but-close: did-you-mean, separate from
            // completion
            var close = Slash.Commands
                .Select(c => (c, d: Distance(partial, c.Name)))
                .Where(x => x.d <= 2)
                .OrderBy(x => x.d).ThenBy(x => x.c.Name)
                .Take(3).ToList();
            result.Items = close.Select(x => new SlashItem
            {
                Insert = x.c.Name,
                Label = "did you mean /" + x.c.Name + "?",
                Detail = x.c.Description,
                DidYouMean = true,
            }).ToList();
            result.Open = result.Items.Count > 0;
            return result;
        }

        private static List<SlashItem> Offers(SlashArg arg,
            string partial, IReadOnlyList<string> channels,
            IReadOnlyList<string> nicks)
        {
            IEnumerable<string> source;
            string detail;
            switch (arg.Kind)
            {
                case SlashArgKind.Channel:
                    source = channels; detail = "channel";
                    break;
                case SlashArgKind.Nick:
                    source = nicks; detail = "nick";
                    break;
                case SlashArgKind.Choice:
                    // mode target also accepts channels
                    source = arg.Choices.Concat(channels);
                    detail = "mode / channel";
                    break;
                default:
                    return new List<SlashItem>();
            }
            var p = partial.TrimStart('#').ToLowerInvariant();
            return source
                .Where(s => s.TrimStart('#')
                    .ToLowerInvariant()
                    .StartsWith(p, StringComparison.Ordinal))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s,
                    StringComparer.OrdinalIgnoreCase)
                .Select(s => new SlashItem
                {
                    Insert = s, Label = s, Detail = detail,
                }).ToList();
        }

        public static List<(string, bool)> SignatureFor(
            SlashCommand cmd, SlashArg[] args, int activeArg)
        {
            if (args.Length > 0 && activeArg >= args.Length)
                activeArg = args.Length - 1;
            var parts = new List<(string, bool)>
                { ("/" + cmd.Name, activeArg < 0) };
            for (int i = 0; i < args.Length; i++)
            {
                var a = args[i];
                var label = a.Required
                    ? a.Placeholder
                    : "[" + a.Name + "]";
                parts.Add((" ", false));
                parts.Add((label, i == activeArg));
            }
            parts.Add(("  —  " + cmd.Description, false));
            return parts;
        }

        // apply an accepted item: replace the partial token,
        // then glue: space + selected placeholder for the
        // next required arg (or optional completable arg is
        // left to tab). returns new text + selection.
        public static (string Text, int SelStart, int SelLen)
            Apply(string text, SlashCompletion completion,
                SlashItem item)
        {
            var before = text.Substring(0,
                completion.ReplaceStart);
            var after = text.Substring(completion.ReplaceEnd);
            var inserted = item.Insert;
            var head = before + inserted;
            // figure out command + next arg
            var probe = head + after;
            var spans = Tokenize(probe);
            string? cmdName = null;
            int tokIndex = -1;
            if (spans.Count > 0 &&
                spans[0].Text.StartsWith("/"))
                cmdName = spans[0].Text.Substring(1)
                    .ToLowerInvariant();
            // token index of the inserted token
            int insertEnd = before.Length + inserted.Length;
            for (int i = 0; i < spans.Count; i++)
                if (insertEnd > spans[i].Start &&
                    insertEnd <= spans[i].End + 1)
                    tokIndex = i;
            if (cmdName == null ||
                !Schema.TryGetValue(cmdName, out var args))
                return (probe, insertEnd, 0);
            int nextArg = tokIndex; // tok0=cmd -> arg0 next
            bool afterIsEmpty = after.Trim() == "";
            if (afterIsEmpty && nextArg < args.Length &&
                args[nextArg].Required)
            {
                var ph = args[nextArg].Placeholder;
                var glued = head + " " + ph;
                return (glued, head.Length + 1, ph.Length);
            }
            if (afterIsEmpty && nextArg < args.Length)
            {
                // optional next: trailing space, tab summons
                return (head + " ", head.Length + 1, 0);
            }
            if (afterIsEmpty)
                return (head + " ", head.Length + 1, 0);
            return (probe, insertEnd, 0);
        }

        // explicit tab on a complete command token: advance
        // to first arg placeholder (required) or space.
        public static (string Text, int SelStart, int SelLen)?
            ApplyAdvance(string text, int caret)
        {
            var spans = Tokenize(text);
            if (spans.Count != 1 || caret != spans[0].End)
                return null;
            var name = spans[0].Text.Substring(1)
                .ToLowerInvariant();
            if (!Schema.TryGetValue(name, out var args))
                return null;
            if (args.Length > 0 && args[0].Required)
            {
                var ph = args[0].Placeholder;
                return (text + " " + ph, text.Length + 1,
                    ph.Length);
            }
            if (args.Length > 0)
                return (text + " ", text.Length + 1, 0);
            return null; // no args: complete valid line
        }

        // plain-message nick completion, tab-only (classic
        // irc): word at caret prefix-matches a nick.
        public static SlashCompletion PlainNick(string text,
            int caret, IReadOnlyList<string> nicks)
        {
            var none = new SlashCompletion();
            if (text.StartsWith("/", StringComparison.Ordinal))
                return none;
            caret = Math.Clamp(caret, 0, text.Length);
            int s = caret;
            while (s > 0 && !char.IsWhiteSpace(text[s - 1]))
                s--;
            if (s == caret) return none;
            var partial = text.Substring(s, caret - s);
            var items = nicks
                .Where(n => n.ToLowerInvariant().StartsWith(
                    partial.ToLowerInvariant(),
                    StringComparison.Ordinal) &&
                    !string.Equals(n, partial,
                        StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n,
                    StringComparer.OrdinalIgnoreCase)
                .Select(n => new SlashItem
                {
                    Insert = n, Label = n, Detail = "nick",
                }).ToList();
            if (items.Count == 0) return none;
            return new SlashCompletion
            {
                Open = true, Items = items,
                ReplaceStart = s, ReplaceEnd = caret,
            };
        }

        public static (string Text, int SelStart, int SelLen)
            ApplyPlainNick(string text,
                SlashCompletion completion, SlashItem item)
        {
            var before = text.Substring(0,
                completion.ReplaceStart);
            var after = text.Substring(completion.ReplaceEnd);
            // address form at line start, plain space else
            var glue = before == "" ? ": " : " ";
            var head = before + item.Insert + glue;
            return (head + after, head.Length, 0);
        }

        // damerau-ish distance (transposition = 1, so
        // /jion -> join)
        public static int Distance(string a, string b)
        {
            int n = a.Length, m = b.Length;
            var d = new int[n + 1, m + 1];
            for (int i = 0; i <= n; i++) d[i, 0] = i;
            for (int j = 0; j <= m; j++) d[0, j] = j;
            for (int i = 1; i <= n; i++)
                for (int j = 1; j <= m; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    d[i, j] = Math.Min(
                        Math.Min(d[i - 1, j] + 1,
                            d[i, j - 1] + 1),
                        d[i - 1, j - 1] + cost);
                    if (i > 1 && j > 1 &&
                        a[i - 1] == b[j - 2] &&
                        a[i - 2] == b[j - 1])
                        d[i, j] = Math.Min(d[i, j],
                            d[i - 2, j - 2] + 1);
                }
            return d[n, m];
        }
    }
}
