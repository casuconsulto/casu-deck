using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Laplaya.Core.Hub
{
    // vault fill prompt notification (oz dec 31 2026,
    // spec vault-fill-deck-dialog): the prompt is
    // agent-owned, the deck notifies only. this is the
    // pure desktop half of the daemon's vault_prompts
    // status readout: model, strict parse (third door --
    // a notice carrying a token/value/ciphertext key is
    // refused, never rendered), age + dialog lines
    // mirroring go vaultnotify. there is deliberately
    // no field for a value, token, key, or ciphertext.
    public sealed class VaultPromptNotice
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Purpose { get; set; } = "";
        public string Recipient { get; set; } = "";
        public string NodeId { get; set; } = "";
        public string Source { get; set; } = "";
        public string ScopeText { get; set; } = "";
        public List<string> FieldKinds { get; set; } =
            new List<string>();
        public DateTimeOffset? IssuedAt { get; set; }
        public DateTimeOffset? ExpiresAt { get; set; }
        public bool Dismissed { get; set; }
        public int SurfaceSeq { get; set; }
        public string Consequence { get; set; } = "";

        public string DisplayTitle =>
            Title != "" ? Title : "vault fill prompt";
    }

    public static class VaultPrompt
    {
        // keys that must never reach the deck, refused
        // at parse even if a future daemon regresses.
        private static readonly HashSet<string> Forbidden =
            new HashSet<string>(StringComparer.Ordinal)
            {
                "fill_token", "token", "value", "values",
                "fields", "ciphertext", "recipient_pubkey",
                "recipient_pubkey_spki_b64", "manifest",
                "manifest_envelope", "private_key",
                "secret", "password", "nonce",
            };

        private static readonly HashSet<string> Kinds =
            new HashSet<string>(StringComparer.Ordinal)
            {
                "password", "api-key", "totp-seed",
            };

        // parse status vault_prompts; malformed or
        // metadata-violating entries are refused with a
        // named error, valid siblings still render.
        public static List<VaultPromptNotice> Parse(
            JsonElement root, List<string> errors)
        {
            var outList = new List<VaultPromptNotice>();
            if (!root.TryGetProperty("vault_prompts",
                    out var arr) ||
                arr.ValueKind != JsonValueKind.Array)
                return outList;
            foreach (var item in arr.EnumerateArray())
            {
                var n = ParseOne(item, errors);
                if (n != null) outList.Add(n);
            }
            return outList;
        }

        public static VaultPromptNotice? ParseOne(
            JsonElement item, List<string> errors)
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add("vault prompt refused: " +
                    "entry is not an object");
                return null;
            }
            foreach (var prop in item.EnumerateObject())
            {
                if (Forbidden.Contains(prop.Name))
                {
                    errors.Add("vault prompt refused: " +
                        prop.Name + " must never reach " +
                        "the deck (metadata only)");
                    return null;
                }
            }
            var n = new VaultPromptNotice
            {
                Id = Str(item, "id"),
                Title = Str(item, "title"),
                Purpose = Str(item, "purpose"),
                Recipient = Str(item, "recipient"),
                NodeId = Str(item, "node_id"),
                Source = Str(item, "source"),
                Consequence = Str(item, "consequence"),
                Dismissed = item.TryGetProperty(
                        "dismissed", out var dis) &&
                    dis.ValueKind == JsonValueKind.True,
                SurfaceSeq = item.TryGetProperty(
                        "surface_seq", out var seq) &&
                    seq.ValueKind == JsonValueKind.Number &&
                    seq.TryGetInt32(out var s) ? s : 0,
            };
            if (n.Id == "" || n.Title == "")
            {
                errors.Add("vault prompt refused: " +
                    "id/title required");
                return null;
            }
            if (DateTimeOffset.TryParse(
                    Str(item, "issued_at"), out var issued))
                n.IssuedAt = issued;
            if (DateTimeOffset.TryParse(
                    Str(item, "expires_at"), out var expires))
                n.ExpiresAt = expires;
            if (item.TryGetProperty("field_kinds",
                    out var kinds) &&
                kinds.ValueKind == JsonValueKind.Array)
            {
                foreach (var k in kinds.EnumerateArray())
                {
                    var kind = k.ValueKind ==
                        JsonValueKind.String
                        ? k.GetString() ?? "" : "";
                    if (!Kinds.Contains(kind))
                    {
                        errors.Add("vault prompt " +
                            "refused: unknown field " +
                            "kind " + kind);
                        return null;
                    }
                    n.FieldKinds.Add(kind);
                }
            }
            if (item.TryGetProperty("scope", out var scope) &&
                scope.ValueKind == JsonValueKind.Object)
            {
                var parts = new List<string>();
                foreach (var prop in scope.EnumerateObject()
                             .OrderBy(p => p.Name,
                                 StringComparer.Ordinal))
                {
                    if (Forbidden.Contains(prop.Name))
                    {
                        errors.Add("vault prompt " +
                            "refused: scope key " +
                            prop.Name + " must never " +
                            "reach the deck");
                        return null;
                    }
                    parts.Add(prop.Name + "=" +
                        ScopeValue(prop.Value));
                }
                n.ScopeText = string.Join(" ", parts);
            }
            return n;
        }

        private static string ScopeValue(JsonElement v)
        {
            switch (v.ValueKind)
            {
                case JsonValueKind.String:
                    return v.GetString() ?? "";
                case JsonValueKind.Array:
                    return "[" + string.Join(" ",
                        v.EnumerateArray().Select(
                            ScopeValue)) + "]";
                default:
                    return v.GetRawText();
            }
        }

        private static string Str(JsonElement obj, string key)
            => obj.TryGetProperty(key, out var v) &&
               v.ValueKind == JsonValueKind.String
                ? (v.GetString() ?? "").Trim() : "";

        // prompt age, plainly (mirrors go AgeText): a
        // stale prompt must not silently collect a fill.
        public static string AgeText(
            DateTimeOffset? issued, DateTimeOffset now)
        {
            if (!issued.HasValue) return "age unknown";
            var d = now - issued.Value;
            if (d < TimeSpan.Zero)
                return "issued in the future (clock skew?)";
            if (d < TimeSpan.FromMinutes(1)) return "just now";
            if (d < TimeSpan.FromHours(1))
                return (int)d.TotalMinutes + "m old";
            if (d < TimeSpan.FromHours(24))
                return (int)d.TotalHours + "h " +
                    d.Minutes + "m old";
            return (int)d.TotalDays + "d " + d.Hours +
                "h old";
        }

        public static string ConsequenceOf(VaultPromptNotice n)
        {
            if (n.Consequence != "") return n.Consequence;
            var who = n.Recipient != ""
                ? n.Recipient
                : "the recipient named in the agent prompt";
            return "filling seals the values on this " +
                "machine to " + who + "; only " + who +
                " can open them. the deck only notifies " +
                "-- it never sees values, tokens, or " +
                "ciphertext. input happens in the agent " +
                "prompt; dismissing here cancels nothing.";
        }

        // dialog body lines, metadata only, display
        // order (mirrors go DialogLines).
        public static List<string> DialogLines(
            VaultPromptNotice n, DateTimeOffset now)
        {
            var lines = new List<string>
            {
                ConsequenceOf(n),
            };
            if (n.Purpose != "")
                lines.Add("purpose: " + n.Purpose);
            lines.Add(n.Recipient != ""
                ? "recipient: " + n.Recipient
                : "recipient: shown in the agent prompt " +
                  "(fan-out carries title/purpose only)");
            if (n.ScopeText != "")
                lines.Add("scope: " + n.ScopeText);
            if (n.FieldKinds.Count > 0)
                lines.Add("fields asked: " +
                    string.Join(", ", n.FieldKinds) +
                    " (entered in the agent prompt)");
            lines.Add("prompt age: " +
                AgeText(n.IssuedAt, now));
            lines.Add(n.ExpiresAt.HasValue
                ? "request expires: " + n.ExpiresAt.Value
                    .ToLocalTime()
                    .ToString("yyyy-MM-dd HH:mm")
                : "no deck expiry: stays until filled " +
                  "or cancelled by the requesting side");
            return lines;
        }

        public static string ToastTitle(VaultPromptNotice n)
            => "vault fill prompt: " + n.DisplayTitle;

        public static string ToastBody(
            VaultPromptNotice n, DateTimeOffset now)
            => (n.Purpose != "" ? n.Purpose + " · " : "") +
               AgeText(n.IssuedAt, now) +
               " · input in the agent prompt";
    }
}
