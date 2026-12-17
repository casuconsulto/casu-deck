using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Laplaya.Core.Hub
{
    // la.irc grouping / layout (oz dec 16 2026 21:02 cst,
    // bownser go/STATE-STORE.md): the shared layout document
    // both la.irc and hardchats read/write on the daemon
    // (GET/PUT /state/layout, rev-checked, ws fan-out).
    // pure model + render algorithm + drag/menu mutations +
    // sync state machine; the window owns drag geometry,
    // menus, ini cache io, and http. render is fixture-
    // tested against copies of bownser's
    // go/state/fixtures/layout/*.json (the daemon repo is
    // the source of truth -- keep the copies in sync).
    //
    // model in one breath: two typed trees (rooms/dms) that
    // never interleave; each tree has a pinned list (entries
    // and groups interleaved), an order list (its groups +
    // its derived bucket $rooms/$dms), flat typed groups,
    // and a bucket internal-order list. one home per entry.
    // collapsed is per-client view state, never in the doc.

    public sealed class IrcLayoutGroup
    {
        public string Name { get; set; } = "";
        public string Color { get; set; } = "";
        public List<string> Entries { get; } =
            new List<string>();
        internal Dictionary<string, JsonNode?> Extra { get; } =
            new Dictionary<string, JsonNode?>();
    }

    public sealed class IrcLayoutPinned
    {
        public string Kind { get; set; } = ""; // entry|group
        public string Id { get; set; } = "";
        internal Dictionary<string, JsonNode?> Extra { get; } =
            new Dictionary<string, JsonNode?>();
    }

    public sealed class IrcLayoutTree
    {
        public List<IrcLayoutPinned> Pinned { get; } =
            new List<IrcLayoutPinned>();
        public List<string> Order { get; } = new List<string>();
        // insertion-ordered (dictionary preserves it here;
        // render sorts only corrupt orphan groups, like go)
        public Dictionary<string, IrcLayoutGroup> Groups
            { get; } =
            new Dictionary<string, IrcLayoutGroup>();
        public List<string> Bucket { get; } =
            new List<string>();
        internal Dictionary<string, JsonNode?> Extra { get; } =
            new Dictionary<string, JsonNode?>();
    }

    public enum IrcLayoutRowKind
    {
        Entry, GroupHeader, BucketHeader, Divider,
    }

    // one rendered conversation-list row. headers carry
    // their known member ids for unread/mention rollup;
    // ContainerKey is the collapse key (group id / bucket
    // token) for headers and the owning container for
    // entries ("pinned:rooms", group id, or bucket token).
    public sealed class IrcLayoutRow
    {
        public IrcLayoutRowKind Kind { get; set; }
        public string Tree { get; set; } = ""; // rooms|dms
        public string GroupId { get; set; } = "";
        public string EntryId { get; set; } = "";
        public string Name { get; set; } = "";
        public string Color { get; set; } = "";
        public bool PinnedSection { get; set; }
        public bool Collapsed { get; set; }
        public string ContainerKey { get; set; } = "";
        public List<string> MemberIds { get; } =
            new List<string>();
        public bool IsHeader =>
            Kind == IrcLayoutRowKind.GroupHeader ||
            Kind == IrcLayoutRowKind.BucketHeader;
    }

    public sealed class IrcLayoutRender
    {
        public List<IrcLayoutRow> Rows { get; } =
            new List<IrcLayoutRow>();
        // fixture shapes: entry ids in exact render order
        public List<string> PinnedIds { get; } =
            new List<string>();
        public List<string> RegularIds { get; } =
            new List<string>();
        // flattened nav = visible entry rows (collapsed
        // groups contribute their header, not members)
        public List<string> NavIds { get; } =
            new List<string>();
        // every entry in render order incl. collapsed
        // members (next-unread scans this)
        public List<string> AllIds { get; } =
            new List<string>();
        // derived bucket members per tree, render order
        // (drag materializes the bucket list from this)
        public Dictionary<string, List<string>>
            BucketMembers { get; } =
            new Dictionary<string, List<string>>
            {
                ["rooms"] = new List<string>(),
                ["dms"] = new List<string>(),
            };
    }

    public sealed class IrcLayoutDoc
    {
        public const int KnownVersion = 1;
        public const string Rooms = "rooms";
        public const string Dms = "dms";
        // color tokens the menu offers; the doc accepts any
        // token, unknown renders default (spec)
        public static readonly string[] ColorTokens =
        {
            "", "mint", "pink", "cyan", "amber", "violet",
            "orange", "red",
        };

        public int Version { get; private set; } =
            KnownVersion;
        public List<string> TypeOrder { get; } =
            new List<string> { Rooms, Dms };
        public IrcLayoutTree RoomsTree { get; } =
            new IrcLayoutTree();
        public IrcLayoutTree DmsTree { get; } =
            new IrcLayoutTree();
        // v > known, or a shape we cannot read: render
        // buckets-only and never write over it (protect
        // the newer client's data). raw json is kept so
        // the cache round-trips it untouched.
        public bool IsFuture { get; private set; }
        public bool IsUnreadable { get; private set; }
        public bool ReadOnly => IsFuture || IsUnreadable;
        private string _raw = "";
        internal Dictionary<string, JsonNode?> Extra { get; } =
            new Dictionary<string, JsonNode?>();

        public static string BucketToken(string tree) =>
            tree == Rooms ? "$rooms" : "$dms";

        public IrcLayoutTree TreeOf(string tree) =>
            tree == Dms ? DmsTree : RoomsTree;

        public static IrcLayoutDoc Default()
        {
            var doc = new IrcLayoutDoc();
            doc.RoomsTree.Order.Add("$rooms");
            doc.DmsTree.Order.Add("$dms");
            return doc;
        }

        // ---- entry ids ----

        // irc:<user>:<server>:<target>, legacy
        // irc:<server>:<target> (user ""). target #/&
        // prefixed = room, otherwise dm (daemon rule).
        public static bool TrySplitEntryId(string id,
            out string user, out string server,
            out string target)
        {
            user = server = target = "";
            if (string.IsNullOrEmpty(id)) return false;
            var parts = id.Split(new[] { ':' }, 4);
            if (parts.Length < 3 || parts[0] != "irc")
                return false;
            if (parts.Length == 3)
            {
                server = parts[1];
                target = parts[2];
            }
            else
            {
                user = parts[1];
                server = parts[2];
                target = parts[3];
                // a dotted user segment is a hostname, i.e.
                // a legacy id with a colon in the target --
                // not a shape the daemon mints (go rule)
                if (!IsUserSegment(user)) return false;
            }
            return ValidSegment(server) &&
                ValidSegment(target);
        }

        private static bool IsUserSegment(string s)
        {
            if (s == "") return false;
            foreach (var c in s)
                if (!(c is >= 'a' and <= 'z' ||
                      c is >= '0' and <= '9' ||
                      c == '_' || c == '-'))
                    return false;
            return s[0] is >= 'a' and <= 'z' ||
                s[0] is >= '0' and <= '9';
        }

        private static bool ValidSegment(string s)
        {
            if (s == "") return false;
            foreach (var c in s)
                if (c <= ' ' || c == '\x7f') return false;
            return true;
        }

        // "rooms" | "dms" | "" (unparseable)
        public static string EntryType(string id) =>
            TrySplitEntryId(id, out _, out _, out var target)
                ? target.StartsWith("#") ||
                  target.StartsWith("&") ? Rooms : Dms
                : "";

        public static string NormalizeEntryId(string id,
            string defaultUser)
        {
            if (!TrySplitEntryId(id, out var user,
                    out var server, out var target))
                return "";
            if (user == "") user = defaultUser;
            if (user == "") return "";
            return "irc:" + user + ":" + server + ":" +
                target;
        }

        // same conversation, allowing a legacy id on either
        // side to match the full form by server+target
        public static bool SameEntry(string a, string b)
        {
            if (a == b) return a != "";
            if (!TrySplitEntryId(a, out var ua, out var sa,
                    out var ta) ||
                !TrySplitEntryId(b, out var ub, out var sb,
                    out var tb))
                return false;
            return sa == sb && ta == tb &&
                (ua == "" || ub == "" || ua == ub);
        }

        // ---- parse / serialize (unknown fields preserved
        // at every level, forward compat within v1) ----

        // null/empty/"null" -> null (never written)
        public static IrcLayoutDoc? Parse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json) ||
                json.Trim() == "null")
                return null;
            JsonNode? root;
            try { root = JsonNode.Parse(json); }
            catch (JsonException)
            {
                return new IrcLayoutDoc
                {
                    IsUnreadable = true, _raw = json,
                };
            }
            if (root is not JsonObject obj ||
                obj["v"] is not JsonValue vNode ||
                !vNode.TryGetValue<int>(out var version))
                return new IrcLayoutDoc
                {
                    IsUnreadable = true, _raw = json,
                };
            if (version > KnownVersion)
                return new IrcLayoutDoc
                {
                    Version = version,
                    IsFuture = true,
                    _raw = json,
                };
            var doc = new IrcLayoutDoc { Version = version };
            foreach (var kv in obj)
                if (kv.Key is not ("v" or "type_order" or
                        "rooms" or "dms"))
                    doc.Extra[kv.Key] = kv.Value?.DeepClone();
            doc.TypeOrder.Clear();
            foreach (var t in StringList(obj["type_order"]))
                if ((t == Rooms || t == Dms) &&
                    !doc.TypeOrder.Contains(t))
                    doc.TypeOrder.Add(t);
            foreach (var t in new[] { Rooms, Dms })
                if (!doc.TypeOrder.Contains(t))
                    doc.TypeOrder.Add(t);
            ParseTree(obj["rooms"], doc.RoomsTree);
            ParseTree(obj["dms"], doc.DmsTree);
            return doc;
        }

        private static void ParseTree(JsonNode? node,
            IrcLayoutTree tree)
        {
            if (node is not JsonObject obj) return;
            foreach (var kv in obj)
                if (kv.Key is not ("pinned" or "order" or
                        "groups" or "bucket"))
                    tree.Extra[kv.Key] =
                        kv.Value?.DeepClone();
            if (obj["pinned"] is JsonArray pinned)
                foreach (var item in pinned)
                {
                    if (item is not JsonObject p) continue;
                    var entry = new IrcLayoutPinned
                    {
                        Kind = Str(p["kind"]),
                        Id = Str(p["id"]),
                    };
                    foreach (var kv in p)
                        if (kv.Key is not ("kind" or "id"))
                            entry.Extra[kv.Key] =
                                kv.Value?.DeepClone();
                    if (entry.Id != "")
                        tree.Pinned.Add(entry);
                }
            tree.Order.AddRange(StringList(obj["order"]));
            if (obj["groups"] is JsonObject groups)
                foreach (var kv in groups)
                {
                    if (kv.Value is not JsonObject g)
                        continue;
                    var group = new IrcLayoutGroup
                    {
                        Name = Str(g["name"]),
                        Color = Str(g["color"]),
                    };
                    group.Entries.AddRange(
                        StringList(g["entries"]));
                    foreach (var f in g)
                        if (f.Key is not ("name" or "color"
                                or "entries"))
                            group.Extra[f.Key] =
                                f.Value?.DeepClone();
                    tree.Groups[kv.Key] = group;
                }
            tree.Bucket.AddRange(StringList(obj["bucket"]));
        }

        private static string Str(JsonNode? node) =>
            node is JsonValue v &&
            v.TryGetValue<string>(out var s) ? s : "";

        private static List<string> StringList(JsonNode? node)
        {
            var list = new List<string>();
            if (node is JsonArray arr)
                foreach (var item in arr)
                {
                    var s = Str(item);
                    if (s != "") list.Add(s);
                }
            return list;
        }

        public string ToJson()
        {
            if (ReadOnly) return _raw;
            var root = new JsonObject
            {
                ["v"] = Version,
                ["type_order"] = Arr(TypeOrder),
                ["rooms"] = TreeJson(RoomsTree),
                ["dms"] = TreeJson(DmsTree),
            };
            MergeExtra(root, Extra);
            return root.ToJsonString();
        }

        private static JsonObject TreeJson(IrcLayoutTree tree)
        {
            var pinned = new JsonArray();
            foreach (var p in tree.Pinned)
            {
                var o = new JsonObject
                {
                    ["kind"] = p.Kind,
                    ["id"] = p.Id,
                };
                MergeExtra(o, p.Extra);
                pinned.Add(o);
            }
            var groups = new JsonObject();
            foreach (var kv in tree.Groups)
            {
                var o = new JsonObject
                {
                    ["name"] = kv.Value.Name,
                };
                if (kv.Value.Color != "")
                    o["color"] = kv.Value.Color;
                o["entries"] = Arr(kv.Value.Entries);
                MergeExtra(o, kv.Value.Extra);
                groups[kv.Key] = o;
            }
            var obj = new JsonObject
            {
                ["pinned"] = pinned,
                ["order"] = Arr(tree.Order),
                ["groups"] = groups,
                ["bucket"] = Arr(tree.Bucket),
            };
            MergeExtra(obj, tree.Extra);
            return obj;
        }

        private static JsonArray Arr(IEnumerable<string> items)
        {
            var arr = new JsonArray();
            foreach (var s in items) arr.Add(s);
            return arr;
        }

        private static void MergeExtra(JsonObject obj,
            Dictionary<string, JsonNode?> extra)
        {
            foreach (var kv in extra)
                if (!obj.ContainsKey(kv.Key))
                    obj[kv.Key] = kv.Value?.DeepClone();
        }

        public IrcLayoutDoc Clone() =>
            Parse(ToJson()) ?? Default();

        // semantic equality (key order / whitespace free)
        public bool JsonEquals(IrcLayoutDoc? other)
        {
            if (other == null) return false;
            if (ReadOnly || other.ReadOnly)
                return ToJson() == other.ToJson();
            return ToJson() == other.ToJson();
        }

        // ---- repair: make a tolerant-parsed / corrupt doc
        // writable (the daemon validator is strict; a client
        // bug or hand-edited cache must not 422 forever).
        // first home wins (pinned > groups > bucket), wrong-
        // tree placements drop (the entry derives into its
        // own bucket), orphan groups join order, the bucket
        // token is present exactly once. valid docs: no-op.
        public void Repair()
        {
            if (ReadOnly) return;
            var seenGroups = new HashSet<string>();
            foreach (var treeName in new[] { Rooms, Dms })
            {
                var tree = TreeOf(treeName);
                foreach (var gid in tree.Groups.Keys
                             .Where(g => !seenGroups.Add(g))
                             .ToList())
                    tree.Groups.Remove(gid);
            }
            var homes = new HashSet<string>();
            bool Claim(string treeName, string id) =>
                EntryType(id) == treeName &&
                homes.Add(NormalizeKey(id));
            foreach (var treeName in new[] { Rooms, Dms })
            {
                var tree = TreeOf(treeName);
                var pinnedGroups = new HashSet<string>();
                tree.Pinned.RemoveAll(p =>
                {
                    if (p.Kind == "group")
                        return !tree.Groups.ContainsKey(p.Id) ||
                            !pinnedGroups.Add(p.Id);
                    if (p.Kind != "entry") return true;
                    return !Claim(treeName, p.Id);
                });
                foreach (var group in tree.Groups.Values)
                    group.Entries.RemoveAll(id =>
                        !Claim(treeName, id));
                tree.Bucket.RemoveAll(id =>
                    !Claim(treeName, id));
                var order = new List<string>();
                foreach (var item in tree.Order)
                {
                    if (order.Contains(item)) continue;
                    if (item == BucketToken(treeName) ||
                        tree.Groups.ContainsKey(item) &&
                        !pinnedGroups.Contains(item))
                        order.Add(item);
                }
                foreach (var gid in tree.Groups.Keys)
                    if (!pinnedGroups.Contains(gid) &&
                        !order.Contains(gid))
                        order.Add(gid);
                if (!order.Contains(BucketToken(treeName)))
                    order.Add(BucketToken(treeName));
                tree.Order.Clear();
                tree.Order.AddRange(order);
                foreach (var group in tree.Groups.Values)
                {
                    if (group.Name.Trim() == "")
                        group.Name = "group";
                    if (group.Name.Length > 64)
                        group.Name =
                            group.Name.Substring(0, 64);
                    if (!IsColorToken(group.Color))
                        group.Color = "";
                }
            }
        }

        // dedupe key that treats legacy/full as one home
        private static string NormalizeKey(string id) =>
            TrySplitEntryId(id, out _, out var server,
                out var target)
                ? server + ":" + target
                : id;

        public static bool IsColorToken(string color)
        {
            if (color == "") return true;
            if (color.Length > 64) return false;
            foreach (var c in color)
                if (!(char.IsLetterOrDigit(c) &&
                      c < 128 || c == '_' || c == '-'))
                    return false;
            return char.IsLetterOrDigit(color[0]);
        }

        // ---- render (STATE-STORE.md algorithm; headers
        // are the client's, id sequences are the contract)

        public static IrcLayoutRender Render(
            IrcLayoutDoc? doc,
            IReadOnlyList<IrcConversation> conversations,
            ISet<string>? collapsed = null,
            bool includeEmptyBuckets = false)
        {
            collapsed ??= new HashSet<string>();
            // future/unreadable: buckets-only default
            var effective = doc == null || doc.ReadOnly
                ? Default() : doc;
            var known = new Dictionary<string, string>();
            var daemonOrder = new List<string>();
            foreach (var c in conversations)
            {
                if (c.Id == "" || known.ContainsKey(c.Id))
                    continue;
                known[c.Id] = c.Dm ? Dms : Rooms;
                daemonOrder.Add(c.Id);
            }

            string? Resolve(string raw, string treeName)
            {
                if (known.TryGetValue(raw, out var t))
                    return t == treeName ? raw : null;
                // legacy id in the doc: match server+target
                if (TrySplitEntryId(raw, out var user,
                        out var server, out var target) &&
                    user == "")
                    foreach (var id in daemonOrder)
                        if (known[id] == treeName &&
                            TrySplitEntryId(id, out _,
                                out var s2, out var t2) &&
                            s2 == server && t2 == target)
                            return id;
                return null;
            }

            // accounted: correct-tree home in pinned/group.
            // everything else known derives into its bucket
            // (wrong-tree placements ignored, never lost).
            var accounted = new HashSet<string>();
            foreach (var treeName in new[] { Rooms, Dms })
            {
                var tree = effective.TreeOf(treeName);
                foreach (var p in tree.Pinned)
                    if (p.Kind == "entry" &&
                        Resolve(p.Id, treeName) is { } id)
                        accounted.Add(id);
                foreach (var group in tree.Groups.Values)
                    foreach (var raw in group.Entries)
                        if (Resolve(raw, treeName) is { } id)
                            accounted.Add(id);
            }

            var result = new IrcLayoutRender();
            var rendered = new HashSet<string>();

            List<string> GroupMembers(string treeName,
                IrcLayoutGroup group)
            {
                var members = new List<string>();
                foreach (var raw in group.Entries)
                    if (Resolve(raw, treeName) is { } id &&
                        !rendered.Contains(id) &&
                        !members.Contains(id))
                        members.Add(id);
                return members;
            }

            List<string> BucketMembers(string treeName,
                IrcLayoutTree tree)
            {
                var members = new List<string>();
                foreach (var raw in tree.Bucket)
                    if (Resolve(raw, treeName) is { } id &&
                        !accounted.Contains(id) &&
                        !rendered.Contains(id) &&
                        !members.Contains(id))
                        members.Add(id);
                foreach (var id in daemonOrder)
                    if (known[id] == treeName &&
                        !accounted.Contains(id) &&
                        !rendered.Contains(id) &&
                        !members.Contains(id))
                        members.Add(id);
                return members;
            }

            void EmitEntries(List<string> ids, string treeName,
                string containerKey, bool pinnedSection,
                bool containerCollapsed, List<string> section)
            {
                foreach (var id in ids)
                {
                    rendered.Add(id);
                    section.Add(id);
                    result.AllIds.Add(id);
                    if (containerCollapsed) continue;
                    result.NavIds.Add(id);
                    result.Rows.Add(new IrcLayoutRow
                    {
                        Kind = IrcLayoutRowKind.Entry,
                        Tree = treeName,
                        EntryId = id,
                        PinnedSection = pinnedSection,
                        ContainerKey = containerKey,
                    });
                }
            }

            void EmitGroup(string treeName, string gid,
                IrcLayoutGroup group, bool pinnedSection,
                List<string> section)
            {
                var members = GroupMembers(treeName, group);
                bool isCollapsed = collapsed.Contains(gid);
                var header = new IrcLayoutRow
                {
                    Kind = IrcLayoutRowKind.GroupHeader,
                    Tree = treeName,
                    GroupId = gid,
                    Name = group.Name,
                    Color = group.Color,
                    PinnedSection = pinnedSection,
                    Collapsed = isCollapsed,
                    ContainerKey = gid,
                };
                header.MemberIds.AddRange(members);
                result.Rows.Add(header);
                EmitEntries(members, treeName, gid,
                    pinnedSection, isCollapsed, section);
            }

            // 1. pinned, partitioned by type in type_order;
            // entries and groups interleave within a type.
            foreach (var treeName in effective.TypeOrder)
            {
                var tree = effective.TreeOf(treeName);
                foreach (var p in tree.Pinned)
                {
                    if (p.Kind == "entry")
                    {
                        if (Resolve(p.Id, treeName) is { } id &&
                            !rendered.Contains(id))
                            EmitEntries(
                                new List<string> { id },
                                treeName,
                                "pinned:" + treeName,
                                pinnedSection: true,
                                containerCollapsed: false,
                                result.PinnedIds);
                    }
                    else if (p.Kind == "group" &&
                             tree.Groups.TryGetValue(p.Id,
                                 out var group))
                        EmitGroup(treeName, p.Id, group,
                            pinnedSection: true,
                            result.PinnedIds);
                }
            }

            // 2. divider (only when pinned rendered rows)
            if (result.Rows.Count > 0)
                result.Rows.Add(new IrcLayoutRow
                {
                    Kind = IrcLayoutRowKind.Divider,
                    ContainerKey = "divider",
                });

            // 3. regular: type blocks in type_order, order
            // sequence; orphan groups at the end of their
            // block, missing bucket after them (corrupt).
            foreach (var treeName in effective.TypeOrder)
            {
                var tree = effective.TreeOf(treeName);
                var placed = new HashSet<string>();
                foreach (var p in tree.Pinned)
                    if (p.Kind == "group") placed.Add(p.Id);

                void EmitBucket()
                {
                    var members =
                        BucketMembers(treeName, tree);
                    result.BucketMembers[treeName]
                        .AddRange(members);
                    var token = BucketToken(treeName);
                    bool isCollapsed =
                        collapsed.Contains(token);
                    if (members.Count > 0 ||
                        includeEmptyBuckets)
                    {
                        var header = new IrcLayoutRow
                        {
                            Kind = IrcLayoutRowKind
                                .BucketHeader,
                            Tree = treeName,
                            GroupId = token,
                            Name = treeName,
                            PinnedSection = false,
                            Collapsed = isCollapsed,
                            ContainerKey = token,
                        };
                        header.MemberIds.AddRange(members);
                        result.Rows.Add(header);
                    }
                    EmitEntries(members, treeName, token,
                        pinnedSection: false,
                        isCollapsed, result.RegularIds);
                }

                foreach (var item in tree.Order)
                {
                    if (!placed.Add(item)) continue;
                    if (item == BucketToken(treeName))
                        EmitBucket();
                    else if (tree.Groups.TryGetValue(item,
                                 out var group))
                        EmitGroup(treeName, item, group,
                            pinnedSection: false,
                            result.RegularIds);
                }
                foreach (var gid in tree.Groups.Keys
                             .Where(g => !placed.Contains(g))
                             .OrderBy(g => g,
                                 StringComparer.Ordinal)
                             .ToList())
                {
                    placed.Add(gid);
                    EmitGroup(treeName, gid,
                        tree.Groups[gid],
                        pinnedSection: false,
                        result.RegularIds);
                }
                if (!placed.Contains(BucketToken(treeName)))
                    EmitBucket();
            }
            return result;
        }

        // ---- lookups ----

        public bool TryFindGroup(string gid,
            out string treeName, out IrcLayoutGroup? group)
        {
            foreach (var t in new[] { Rooms, Dms })
                if (TreeOf(t).Groups.TryGetValue(gid,
                        out group))
                {
                    treeName = t;
                    return true;
                }
            treeName = "";
            group = null;
            return false;
        }

        public bool IsPinnedEntry(string entryId) =>
            TreeOf(EntryType(entryId)).Pinned.Any(p =>
                p.Kind == "entry" && SameEntry(p.Id, entryId));

        public bool IsPinnedGroup(string gid) =>
            TryFindGroup(gid, out var treeName, out _) &&
            TreeOf(treeName).Pinned.Any(p =>
                p.Kind == "group" && p.Id == gid);

        // group id containing the entry, "" = bucket/pinned
        public string GroupOfEntry(string entryId)
        {
            var treeName = EntryType(entryId);
            if (treeName == "") return "";
            foreach (var kv in TreeOf(treeName).Groups)
                if (kv.Value.Entries.Any(id =>
                        SameEntry(id, entryId)))
                    return kv.Key;
            return "";
        }

        private void RemoveEntryHome(string entryId)
        {
            foreach (var treeName in new[] { Rooms, Dms })
            {
                var tree = TreeOf(treeName);
                tree.Pinned.RemoveAll(p =>
                    p.Kind == "entry" &&
                    SameEntry(p.Id, entryId));
                foreach (var group in tree.Groups.Values)
                    group.Entries.RemoveAll(id =>
                        SameEntry(id, entryId));
                tree.Bucket.RemoveAll(id =>
                    SameEntry(id, entryId));
            }
        }

        private static void InsertRelative(
            List<string> list, string entryId,
            string? neighborId, bool after)
        {
            int at = -1;
            if (!string.IsNullOrEmpty(neighborId))
                for (int i = 0; i < list.Count; i++)
                    if (SameEntry(list[i], neighborId))
                    {
                        at = after ? i + 1 : i;
                        break;
                    }
            if (at < 0) list.Add(entryId);
            else list.Insert(at, entryId);
        }

        // ---- mutations (drag + menu outcomes; false =
        // invalid / cross-type, caller snaps back, no write)

        public bool MoveEntryToGroup(string entryId,
            string gid, string? neighborId = null,
            bool after = false)
        {
            if (ReadOnly || EntryType(entryId) == "" ||
                !TryFindGroup(gid, out var treeName,
                    out var group) ||
                EntryType(entryId) != treeName)
                return false;
            Repair();
            RemoveEntryHome(entryId);
            InsertRelative(group!.Entries, entryId,
                neighborId, after);
            return true;
        }

        // derivedOrder = current rendered bucket members;
        // materializing them into the bucket list is what
        // makes a within-bucket drag stick for entries the
        // list never named. unknown bucket ids (parted /
        // filtered) keep a slot at the end.
        public bool MoveEntryToBucket(string entryId,
            string? neighborId = null, bool after = false,
            IReadOnlyList<string>? derivedOrder = null)
        {
            var treeName = EntryType(entryId);
            if (ReadOnly || treeName == "") return false;
            Repair();
            var tree = TreeOf(treeName);
            var unknown = tree.Bucket
                .Where(id => !SameEntry(id, entryId) &&
                    (derivedOrder == null ||
                     !derivedOrder.Any(d =>
                         SameEntry(d, id))))
                .ToList();
            RemoveEntryHome(entryId);
            if (derivedOrder != null)
            {
                tree.Bucket.Clear();
                foreach (var id in derivedOrder)
                    if (!SameEntry(id, entryId) &&
                        EntryType(id) == treeName &&
                        !tree.Bucket.Any(b =>
                            SameEntry(b, id)))
                        tree.Bucket.Add(id);
                tree.Bucket.AddRange(unknown);
            }
            InsertRelative(tree.Bucket, entryId,
                neighborId, after);
            return true;
        }

        // pin at an index in the entry's own tree pinned
        // list (partitioned: a room can only land in the
        // rooms block of the pinned section)
        public bool PinEntry(string entryId, int index = -1)
        {
            var treeName = EntryType(entryId);
            if (ReadOnly || treeName == "") return false;
            Repair();
            RemoveEntryHome(entryId);
            var pinned = TreeOf(treeName).Pinned;
            var slot = new IrcLayoutPinned
            {
                Kind = "entry", Id = entryId,
            };
            if (index < 0 || index >= pinned.Count)
                pinned.Add(slot);
            else pinned.Insert(index, slot);
            return true;
        }

        // unpin to a group, or to the bucket (menu unpin:
        // bucket end; v1 does not remember the old group)
        public bool UnpinEntry(string entryId,
            string? toGroupId = null,
            string? neighborId = null, bool after = false,
            IReadOnlyList<string>? derivedOrder = null)
        {
            if (!IsPinnedEntry(entryId)) return false;
            return toGroupId != null
                ? MoveEntryToGroup(entryId, toGroupId,
                    neighborId, after)
                : MoveEntryToBucket(entryId, neighborId,
                    after, derivedOrder);
        }

        public bool PinGroup(string gid, int index = -1)
        {
            if (ReadOnly ||
                !TryFindGroup(gid, out var treeName, out _))
                return false;
            Repair();
            var tree = TreeOf(treeName);
            tree.Order.Remove(gid);
            tree.Pinned.RemoveAll(p =>
                p.Kind == "group" && p.Id == gid);
            var slot = new IrcLayoutPinned
            {
                Kind = "group", Id = gid,
            };
            if (index < 0 || index >= tree.Pinned.Count)
                tree.Pinned.Add(slot);
            else tree.Pinned.Insert(index, slot);
            return true;
        }

        // menu unpin: top of its type block (index 0);
        // drag unpin passes the drop index in order
        public bool UnpinGroup(string gid, int orderIndex = 0)
        {
            if (ReadOnly ||
                !TryFindGroup(gid, out var treeName, out _))
                return false;
            Repair();
            var tree = TreeOf(treeName);
            tree.Pinned.RemoveAll(p =>
                p.Kind == "group" && p.Id == gid);
            tree.Order.Remove(gid);
            int at = Math.Max(0,
                Math.Min(orderIndex, tree.Order.Count));
            tree.Order.Insert(at, gid);
            return true;
        }

        // group header drag: reorder within pinned/order,
        // or cross the divider (pin/unpin at drop index)
        public bool MoveGroup(string gid, bool toPinned,
            int index)
        {
            if (ReadOnly ||
                !TryFindGroup(gid, out var treeName, out _))
                return false;
            bool pinned = IsPinnedGroup(gid);
            if (toPinned == pinned)
            {
                Repair();
                var tree = TreeOf(treeName);
                if (pinned)
                {
                    int cur = tree.Pinned.FindIndex(p =>
                        p.Kind == "group" && p.Id == gid);
                    if (cur < 0) return false;
                    var slot = tree.Pinned[cur];
                    tree.Pinned.RemoveAt(cur);
                    int at = Math.Max(0, Math.Min(index,
                        tree.Pinned.Count));
                    tree.Pinned.Insert(at, slot);
                }
                else
                {
                    int cur = tree.Order.IndexOf(gid);
                    if (cur < 0) return false;
                    tree.Order.RemoveAt(cur);
                    int at = Math.Max(0, Math.Min(index,
                        tree.Order.Count));
                    tree.Order.Insert(at, gid);
                }
                return true;
            }
            return toPinned
                ? PinGroup(gid, index)
                : UnpinGroup(gid, index);
        }

        // bucket header drag within its type block
        public bool MoveBucket(string treeName, int index)
        {
            if (ReadOnly ||
                treeName is not (Rooms or Dms))
                return false;
            Repair();
            var tree = TreeOf(treeName);
            var token = BucketToken(treeName);
            tree.Order.Remove(token);
            int at = Math.Max(0,
                Math.Min(index, tree.Order.Count));
            tree.Order.Insert(at, token);
            return true;
        }

        // bucket header dragged across the other type
        // block: type_order swaps wholesale, rows never do
        public bool SwapTypeOrder()
        {
            if (ReadOnly) return false;
            TypeOrder.Reverse();
            return true;
        }

        public bool SetTypeOrderFirst(string treeName)
        {
            if (ReadOnly ||
                treeName is not (Rooms or Dms))
                return false;
            TypeOrder.Clear();
            TypeOrder.Add(treeName);
            TypeOrder.Add(treeName == Rooms ? Dms : Rooms);
            return true;
        }

        public static string MintGroupId() =>
            "g-" + Guid.NewGuid().ToString("N");

        // create a typed group; from an entry it takes the
        // entry in (a pinned entry's group takes its pinned
        // slot). returns the group id, "" = refused.
        public string CreateGroup(string treeName,
            string name, string? entryId = null,
            string? gid = null)
        {
            if (ReadOnly ||
                treeName is not (Rooms or Dms) ||
                string.IsNullOrWhiteSpace(name))
                return "";
            if (entryId != null &&
                EntryType(entryId) != treeName)
                return "";
            Repair();
            gid ??= MintGroupId();
            if (TryFindGroup(gid, out _, out _)) return "";
            var tree = TreeOf(treeName);
            tree.Groups[gid] = new IrcLayoutGroup
            {
                Name = name.Trim().Substring(0,
                    Math.Min(64, name.Trim().Length)),
            };
            int pinnedSlot = entryId == null ? -1
                : tree.Pinned.FindIndex(p =>
                    p.Kind == "entry" &&
                    SameEntry(p.Id, entryId));
            if (pinnedSlot >= 0)
            {
                tree.Pinned.RemoveAt(pinnedSlot);
                tree.Pinned.Insert(pinnedSlot,
                    new IrcLayoutPinned
                    {
                        Kind = "group", Id = gid,
                    });
                RemoveEntryHome(entryId!);
                tree.Groups[gid].Entries.Add(entryId!);
            }
            else
            {
                tree.Order.Add(gid);
                if (entryId != null)
                    MoveEntryToGroup(entryId, gid);
            }
            return gid;
        }

        public bool RenameGroup(string gid, string name)
        {
            if (ReadOnly ||
                string.IsNullOrWhiteSpace(name) ||
                !TryFindGroup(gid, out _, out var group))
                return false;
            group!.Name = name.Trim().Substring(0,
                Math.Min(64, name.Trim().Length));
            return true;
        }

        public bool RecolorGroup(string gid, string color)
        {
            if (ReadOnly || !IsColorToken(color) ||
                !TryFindGroup(gid, out _, out var group))
                return false;
            group!.Color = color;
            return true;
        }

        // members return to the bucket, appended in group
        // order (spec)
        public bool DeleteGroup(string gid)
        {
            if (ReadOnly ||
                !TryFindGroup(gid, out var treeName,
                    out var group))
                return false;
            Repair();
            var tree = TreeOf(treeName);
            foreach (var id in group!.Entries)
                if (!tree.Bucket.Any(b => SameEntry(b, id)))
                    tree.Bucket.Add(id);
            tree.Groups.Remove(gid);
            tree.Order.Remove(gid);
            tree.Pinned.RemoveAll(p =>
                p.Kind == "group" && p.Id == gid);
            return true;
        }
    }

    public enum IrcLayoutServerApply
    {
        Ignored,        // stale / own echo
        Adopted,        // server doc now current
        PendingKept,    // hello at base rev; flush pending
        Conflict,       // pending dropped, server wins
    }

    // sync state machine (spec client behavior): optimistic
    // local apply, one pending doc queued offline with its
    // base_rev, 409 = server wins + honest note, no merge,
    // no retry loop. cache shape (ini [bouncer]
    // layout.json): {rev, doc, pending_doc}.
    public sealed class IrcLayoutSync
    {
        public long Rev { get; private set; }
        public IrcLayoutDoc? ServerDoc { get; private set; }
        public IrcLayoutDoc? PendingDoc { get; private set; }
        public bool HasPending => PendingDoc != null;
        public IrcLayoutDoc? CurrentDoc =>
            PendingDoc ?? ServerDoc;
        public bool ReadOnly =>
            ServerDoc?.ReadOnly == true;
        // doc of the PUT currently in flight: its ws echo
        // (rev = base+1) can land before the PUT response,
        // and must not read as a conflict that drops a
        // newer pending edit made during the flight
        private string? _putInFlightJson;
        // first server contact adopts even rev 0 / no doc:
        // a fresh sync also sits at rev 0 / null, and
        // "ignored" there would leave the caller unsure
        // the server state was ever seen
        private bool _seenServer;

        public void NotePutInFlight(IrcLayoutDoc doc) =>
            _putInFlightJson = doc.ToJson();

        public void ClearPutInFlight() =>
            _putInFlightJson = null;

        public string CacheJson()
        {
            var root = new JsonObject
            {
                ["rev"] = Rev,
                ["doc"] = ServerDoc == null
                    ? null
                    : JsonNode.Parse(ServerDoc.ToJson()),
                ["pending_doc"] = PendingDoc == null
                    ? null
                    : JsonNode.Parse(PendingDoc.ToJson()),
            };
            return root.ToJsonString();
        }

        public static IrcLayoutSync ParseCache(string? json)
        {
            var sync = new IrcLayoutSync();
            if (string.IsNullOrWhiteSpace(json)) return sync;
            try
            {
                if (JsonNode.Parse(json) is not JsonObject obj)
                    return sync;
                sync._seenServer = true;
                if (obj["rev"] is JsonValue rev &&
                    rev.TryGetValue<long>(out var r) && r >= 0)
                    sync.Rev = r;
                sync.ServerDoc = IrcLayoutDoc.Parse(
                    obj["doc"]?.ToJsonString());
                var pending = IrcLayoutDoc.Parse(
                    obj["pending_doc"]?.ToJsonString());
                if (pending != null && !pending.ReadOnly &&
                    !SameDoc(pending, sync.ServerDoc))
                    sync.PendingDoc = pending;
            }
            catch (JsonException) { /* junk cache: default */ }
            return sync;
        }

        private static bool SameDoc(IrcLayoutDoc? a,
            IrcLayoutDoc? b) =>
            a == null && b == null ||
            a != null && a.JsonEquals(b);

        // hello / ws state / GET. authoritative = explicit
        // refetch (409/422 follow-up, panel-open GET): even
        // a lower rev is the truth then.
        public IrcLayoutServerApply ApplyServer(long rev,
            string? docJson, bool authoritative = false)
        {
            var doc = IrcLayoutDoc.Parse(docJson);
            var firstContact = !_seenServer;
            _seenServer = true;
            if (_putInFlightJson != null &&
                rev == Rev + 1 && doc != null &&
                doc.ToJson() == _putInFlightJson)
                return IrcLayoutServerApply.Ignored;
            if (HasPending)
            {
                if (rev == Rev && !authoritative)
                {
                    // base rev echoed back (hello after
                    // offline edits): keep pending, caller
                    // flushes the PUT
                    if (!SameDoc(doc, ServerDoc))
                        ServerDoc = doc;
                    return IrcLayoutServerApply.PendingKept;
                }
                if (rev < Rev && !authoritative)
                    return IrcLayoutServerApply.Ignored;
                // server moved past our base (or refetch
                // truth): server wins, pending dropped --
                // the caller surfaces that honestly
                Rev = rev;
                ServerDoc = doc;
                PendingDoc = null;
                return IrcLayoutServerApply.Conflict;
            }
            if (rev < Rev && !authoritative)
                return IrcLayoutServerApply.Ignored;
            if (rev == Rev && SameDoc(doc, ServerDoc) &&
                !authoritative && !firstContact)
                return IrcLayoutServerApply.Ignored;
            Rev = rev;
            ServerDoc = doc;
            return IrcLayoutServerApply.Adopted;
        }

        // optimistic local edit. false = read-only doc
        // (future version: never write over it).
        public bool ApplyLocal(IrcLayoutDoc doc)
        {
            if (ReadOnly || doc.ReadOnly) return false;
            PendingDoc = SameDoc(doc, ServerDoc)
                ? null : doc.Clone();
            return true;
        }

        // PUT landed. if the user edited again while it was
        // in flight, the newer doc stays pending on the
        // new base rev and the caller PUTs again.
        public void PutSucceeded(long newRev,
            IrcLayoutDoc putDoc)
        {
            _putInFlightJson = null;
            _seenServer = true;
            Rev = newRev;
            ServerDoc = putDoc.Clone();
            if (PendingDoc != null &&
                SameDoc(PendingDoc, putDoc))
                PendingDoc = null;
        }

        // 409 body carries the server doc: adopt it, drop
        // pending. caller refetches to confirm + notes it.
        public void PutConflict(long rev, string? docJson)
        {
            _seenServer = true;
            Rev = rev;
            ServerDoc = IrcLayoutDoc.Parse(docJson);
            PendingDoc = null;
        }

        // 422 / write refused for good: drop pending and
        // adopt the refetched server doc (caller refetches
        // first; this is the adopt half)
        public void DropPendingAdopt(long rev,
            string? docJson)
        {
            _seenServer = true;
            Rev = rev;
            ServerDoc = IrcLayoutDoc.Parse(docJson);
            PendingDoc = null;
        }
    }
}
