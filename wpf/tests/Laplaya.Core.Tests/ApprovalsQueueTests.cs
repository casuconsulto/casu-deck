using System;
using System.Collections.Generic;
using System.Text.Json;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // approvals queue + visible-only keybind guard (oz dec 16
    // 2026): y/n/u act only on an approval visible on screen,
    // never a hidden queue head, snoozed card, or off-viewport
    // entry; no visible target is a no-op, never fall-through.
    [Collection("declared-commands")]
    public class ApprovalsQueueTests
    {
        private static PendingDialogue Approval(string id,
            string policy = "veto:120") => new PendingDialogue
            {
                Id = id,
                Kind = PendingDialogue.KindApproval,
                Cmd = "hub-update",
                Title = "mcp request: hub-update",
                ApprovalClass = "hub.update",
                Policy = policy,
                ExpiresAt = DateTimeOffset.Now.AddSeconds(90),
            };

        private static PendingDialogue DialogueEntry(string id) =>
            new PendingDialogue
            {
                Id = id,
                Kind = PendingDialogue.KindDialogue,
                Title = "a question",
            };

        [Fact]
        public void HiddenQueueHeadIsNeverTarget()
        {
            var pending = new List<PendingDialogue>
                { Approval("a1"), Approval("a2") };
            // queue closed, no card: nothing visible
            Assert.Null(ApprovalsQueue.VisibleApprovalTarget(
                pending, new ApprovalVisibility()));
            // queue open but nothing selected: visible rows
            // alone do not pick a target
            Assert.Null(ApprovalsQueue.VisibleApprovalTarget(
                pending, new ApprovalVisibility
                {
                    QueueVisible = true,
                    QueueVisibleIds =
                        new HashSet<string> { "a1", "a2" },
                }));
        }

        [Fact]
        public void SelectedInViewportIsTarget()
        {
            var pending = new List<PendingDialogue>
                { Approval("a1"), Approval("a2") };
            var target = ApprovalsQueue.VisibleApprovalTarget(
                pending, new ApprovalVisibility
                {
                    QueueVisible = true,
                    QueueSelectedId = "a2",
                    QueueVisibleIds =
                        new HashSet<string> { "a1", "a2" },
                });
            Assert.Equal("a2", target?.Id);
        }

        [Fact]
        public void SelectedOffViewportIsNotTarget()
        {
            var pending = new List<PendingDialogue>
                { Approval("a1"), Approval("a2") };
            // a2 selected but scrolled out of the viewport;
            // a1 visible but unselected: no-op, no fall-through
            Assert.Null(ApprovalsQueue.VisibleApprovalTarget(
                pending, new ApprovalVisibility
                {
                    QueueVisible = true,
                    QueueSelectedId = "a2",
                    QueueVisibleIds =
                        new HashSet<string> { "a1" },
                }));
        }

        [Fact]
        public void VisibleCardIsTargetHiddenCardIsNot()
        {
            var pending = new List<PendingDialogue>
                { Approval("a1") };
            Assert.Equal("a1",
                ApprovalsQueue.VisibleApprovalTarget(pending,
                    new ApprovalVisibility
                    { CardVisibleId = "a1" })?.Id);
            // snoozed/hidden card reports no visible id
            Assert.Null(ApprovalsQueue.VisibleApprovalTarget(
                pending, new ApprovalVisibility
                { CardVisibleId = "" }));
        }

        [Fact]
        public void QueueSelectionWinsOverCard()
        {
            var pending = new List<PendingDialogue>
                { Approval("a1"), Approval("a2") };
            var target = ApprovalsQueue.VisibleApprovalTarget(
                pending, new ApprovalVisibility
                {
                    QueueVisible = true,
                    QueueSelectedId = "a2",
                    QueueVisibleIds =
                        new HashSet<string> { "a2" },
                    CardVisibleId = "a1",
                });
            Assert.Equal("a2", target?.Id);
        }

        [Fact]
        public void VisibleDialogueIsNeverBlindAnswered()
        {
            var pending = new List<PendingDialogue>
                { DialogueEntry("d1"), Approval("a1") };
            var vis = new ApprovalVisibility
            {
                QueueVisible = true,
                QueueSelectedId = "d1",
                QueueVisibleIds = new HashSet<string> { "d1" },
            };
            Assert.Equal("d1", ApprovalsQueue.VisibleTarget(
                pending, vis)?.Id);
            Assert.Null(ApprovalsQueue.VisibleApprovalTarget(
                pending, vis));
        }

        [Fact]
        public void StaleVisibleIdResolvesToNull()
        {
            var pending = new List<PendingDialogue>
                { Approval("a1") };
            Assert.Null(ApprovalsQueue.VisibleApprovalTarget(
                pending, new ApprovalVisibility
                {
                    QueueVisible = true,
                    QueueSelectedId = "gone",
                    QueueVisibleIds =
                        new HashSet<string> { "gone" },
                }));
        }

        [Fact]
        public void VisibleToastIsTargetMostRecentWins()
        {
            // oz dec 17 14:08 cst: notification on screen
            // counts as approval on screen; dec 18 15:25
            // view-first: toast-only approval routes to
            // ViewQueue, never a same-press answer (toast
            // lacks body/args)
            var pending = new List<PendingDialogue>
                { Approval("a1"), Approval("a2") };
            var vis = new ApprovalVisibility
            {
                ToastVisibleIds =
                    new List<string> { "a2", "a1" },
            };
            Assert.Equal("a2", ApprovalsQueue.VisibleTarget(
                pending, vis)?.Id);
            Assert.Null(ApprovalsQueue
                .VisibleApprovalTarget(pending, vis));
            var (target, action, surface) =
                ApprovalsQueue.RouteKeybind(pending, vis,
                    ApprovalsQueue.KeybindKey.Approve);
            Assert.Equal("a2", target?.Id);
            Assert.Equal(
                ApprovalsQueue.KeybindAction.ViewQueue,
                action);
            Assert.Equal(
                ApprovalsQueue.KeybindSurface.Toast, surface);
            // stale toast id skipped to next visible toast
            Assert.Equal("a1", ApprovalsQueue.VisibleTarget(
                pending, new ApprovalVisibility
                {
                    ToastVisibleIds = new List<string>
                        { "gone", "a1" },
                })?.Id);
            // no toast, hidden queue: still no-op
            Assert.Null(ApprovalsQueue.VisibleTarget(
                pending, new ApprovalVisibility()));
        }

        [Fact]
        public void QueueAndCardWinOverToast()
        {
            var pending = new List<PendingDialogue>
                { Approval("a1"), Approval("a2"),
                  Approval("a3") };
            var toast = new List<string> { "a3" };
            Assert.Equal("a2",
                ApprovalsQueue.VisibleApprovalTarget(pending,
                    new ApprovalVisibility
                    {
                        QueueVisible = true,
                        QueueSelectedId = "a2",
                        QueueVisibleIds =
                            new HashSet<string> { "a2" },
                        ToastVisibleIds = toast,
                    })?.Id);
            Assert.Equal("a1",
                ApprovalsQueue.VisibleApprovalTarget(pending,
                    new ApprovalVisibility
                    {
                        CardVisibleId = "a1",
                        ToastVisibleIds = toast,
                    })?.Id);
        }

        [Fact]
        public void CountdownSaysWhatSilenceDoes()
        {
            var now = DateTimeOffset.Now;
            var veto = Approval("a1");
            veto.ExpiresAt = now.AddSeconds(107);
            Assert.Equal(
                "auto-approves in 1m 47s unless vetoed",
                Dialogue.FormatApprovalCountdown(veto, now));
            var ask = Approval("a2", "ask:180");
            ask.ExpiresAt = now.AddSeconds(42);
            Assert.Equal("expires in 42s · timeout denies",
                Dialogue.FormatApprovalCountdown(ask, now));
            var paused = Approval("a3");
            paused.Paused = true;
            paused.RemainingSecs = 65;
            Assert.Equal(
                "paused · 1m 05s left before auto-approve",
                Dialogue.FormatApprovalCountdown(paused, now));
        }

        [Fact]
        public void ProposalKeybindRoutesToSigningNeverPlainAnswer()
        {
            var now = DateTimeOffset.Now;
            var d = new PendingDialogue
            {
                Id = "p1", Kind = PendingDialogue.KindProposal,
                Title = "exec proposal", Presentation = "toast",
                ApproveUrl = "https://approve.example/p1",
                ExpiresAt = now.AddSeconds(90),
            };
            var pending = new List<PendingDialogue> { d };
            Assert.Single(ApprovalsQueue.QueueEntries(pending));
            Assert.Empty(ApprovalsQueue.ApprovalsOnly(pending));
            // never a plain-answer target...
            Assert.Null(ApprovalsQueue.VisibleApprovalTarget(
                pending, new ApprovalVisibility
                {
                    QueueVisible = true, QueueSelectedId = "p1",
                    QueueVisibleIds = new HashSet<string> { "p1" },
                }));
            // ...but y/n routes to passkey signing when
            // visible (queue, card, or toast; oz dec 17
            // 14:17 cst exec approvals by keybind)
            foreach (var vis in new[]
            {
                new ApprovalVisibility
                {
                    QueueVisible = true, QueueSelectedId = "p1",
                    QueueVisibleIds = new HashSet<string> { "p1" },
                },
                new ApprovalVisibility
                    { CardVisibleId = "p1" },
                new ApprovalVisibility
                {
                    ToastVisibleIds =
                        new List<string> { "p1" },
                },
            })
            {
                var (target, action) =
                    ApprovalsQueue.VisibleKeybindTarget(
                        pending, vis);
                Assert.Equal("p1", target?.Id);
                Assert.Equal(
                    ApprovalsQueue.KeybindAction.SignProposal,
                    action);
            }
            // hidden proposal: no-op, never fall-through
            var (none, noneAction) =
                ApprovalsQueue.VisibleKeybindTarget(
                    pending, new ApprovalVisibility());
            Assert.Null(none);
            Assert.Equal(
                ApprovalsQueue.KeybindAction.None, noneAction);
            Assert.Contains("sign with passkey",
                Dialogue.FormatApprovalCountdown(d, now));
            Assert.Equal("toast",
                ApprovalPresentation.TierOf(d));
        }

        // universal approve matrix (oz dec 18 15:25 cst):
        // kind x surface x key. hidden = None for every
        // kind/key; approval answers only queue/card,
        // toast views first; proposal signs any surface,
        // any proposal_kind; dialogue/unknown view card,
        // never blind-answered; u views/other per kind.
        [Fact]
        public void UniversalKeybindRoutingMatrix()
        {
            var kinds = new List<PendingDialogue>
            {
                Approval("approval"),
                new PendingDialogue
                {
                    Id = "proposal-grant",
                    Kind = PendingDialogue.KindProposal,
                    ProposalKind = "grant",
                },
                new PendingDialogue
                {
                    Id = "proposal-update",
                    Kind = PendingDialogue.KindProposal,
                    ProposalKind = "update",
                },
                new PendingDialogue
                {
                    Id = "proposal-exec",
                    Kind = PendingDialogue.KindProposal,
                    ProposalKind = "exec",
                },
                new PendingDialogue
                {
                    Id = "proposal-ssh",
                    Kind = PendingDialogue.KindProposal,
                    ProposalKind = "ssh",
                },
                new PendingDialogue
                {
                    Id = "proposal-future",
                    Kind = PendingDialogue.KindProposal,
                    ProposalKind = "future-kind",
                },
                DialogueEntry("dialogue"),
                new PendingDialogue
                {
                    Id = "unknown", Kind = "future-thing",
                    Title = "???",
                },
            };
            ApprovalVisibility Vis(string id, string surface) =>
                surface switch
                {
                    "queue" => new ApprovalVisibility
                    {
                        QueueVisible = true,
                        QueueSelectedId = id,
                        QueueVisibleIds =
                            new HashSet<string> { id },
                    },
                    "card" => new ApprovalVisibility
                        { CardVisibleId = id },
                    "toast" => new ApprovalVisibility
                    {
                        ToastVisibleIds =
                            new List<string> { id },
                    },
                    _ => new ApprovalVisibility(),
                };
            foreach (var entry in kinds)
            {
                var pending =
                    new List<PendingDialogue> { entry };
                foreach (var surface in new[]
                    { "queue", "card", "toast", "hidden" })
                foreach (var key in new[]
                    {
                        ApprovalsQueue.KeybindKey.Approve,
                        ApprovalsQueue.KeybindKey.Deny,
                        ApprovalsQueue.KeybindKey.View,
                    })
                {
                    var (target, action, got) =
                        ApprovalsQueue.RouteKeybind(pending,
                            Vis(entry.Id, surface), key);
                    var where = entry.Id + "/" + surface +
                        "/" + key;
                    if (surface == "hidden")
                    {
                        Assert.True(target == null &&
                            action == ApprovalsQueue
                                .KeybindAction.None, where);
                        continue;
                    }
                    Assert.True(target?.Id == entry.Id, where);
                    Assert.True(got.ToString().ToLowerInvariant()
                        == surface, where);
                    var want = Expected(entry, surface, key);
                    Assert.True(action == want,
                        where + ": got " + action +
                        " want " + want);
                }
            }

            static ApprovalsQueue.KeybindAction Expected(
                PendingDialogue entry, string surface,
                ApprovalsQueue.KeybindKey key)
            {
                if (key == ApprovalsQueue.KeybindKey.View)
                {
                    if (entry.IsProposal)
                        return ApprovalsQueue.KeybindAction
                            .ViewQueue;
                    if (entry.IsApproval &&
                        surface == "queue")
                        return ApprovalsQueue.KeybindAction
                            .FocusOtherQueue;
                    return ApprovalsQueue.KeybindAction
                        .FocusOtherCard;
                }
                if (entry.IsProposal)
                    return ApprovalsQueue.KeybindAction
                        .SignProposal;
                if (entry.IsApproval)
                    return surface == "toast"
                        ? ApprovalsQueue.KeybindAction.ViewQueue
                        : ApprovalsQueue.KeybindAction.Answer;
                return ApprovalsQueue.KeybindAction.ViewCard;
            }
        }

        [Fact]
        public void PrecedenceQueueOverCardOverToastAnyKind()
        {
            // visible dialogue in queue blocks a toast
            // approval behind it (precedence, not kind
            // priority): y views the dialogue card
            var pending = new List<PendingDialogue>
                { DialogueEntry("d1"), Approval("a1") };
            var (target, action, surface) =
                ApprovalsQueue.RouteKeybind(pending,
                    new ApprovalVisibility
                    {
                        QueueVisible = true,
                        QueueSelectedId = "d1",
                        QueueVisibleIds =
                            new HashSet<string> { "d1" },
                        CardVisibleId = "a1",
                        ToastVisibleIds =
                            new List<string> { "a1" },
                    },
                    ApprovalsQueue.KeybindKey.Approve);
            Assert.Equal("d1", target?.Id);
            Assert.Equal(
                ApprovalsQueue.KeybindAction.ViewCard, action);
            Assert.Equal(
                ApprovalsQueue.KeybindSurface.Queue, surface);
        }

        [Fact]
        public void RowAndMetaCarryClassPolicyCountdown()
        {
            var now = DateTimeOffset.Now;
            var d = Approval("a1");
            d.ExpiresAt = now.AddSeconds(90);
            d.CreatedAt = now;
            var row = ApprovalsQueue.RowText(d, now);
            Assert.Contains("hub.update", row);
            Assert.Contains("veto:120", row);
            Assert.Contains("auto-approves in", row);
            var meta = ApprovalsQueue.DetailMeta(d, now);
            Assert.Contains("class hub.update", meta);
            Assert.Contains("policy veto:120", meta);
            Assert.Contains("requested", meta);
        }

        [Fact]
        public void PolicyFieldsParseFromStatus()
        {
            var json = "{\"pending_dialogues\":[{" +
                "\"id\":\"a1\",\"kind\":\"approval\"," +
                "\"cmd\":\"hub-update\",\"title\":\"t\"," +
                "\"approval_class\":\"hub.update\"," +
                "\"policy\":\"veto:120\",\"paused\":true," +
                "\"remaining_secs\":77," +
                "\"requested_at\":\"2026-12-16T08:00:00.000Z\"," +
                "\"expires_at\":\"2026-12-16T08:02:00.000Z\"," +
                "\"fields\":[]}]}";
            using var doc = JsonDocument.Parse(json);
            var parsed = Dialogue.ParsePending(doc.RootElement);
            var d = Assert.Single(parsed);
            Assert.Equal("hub.update", d.ApprovalClass);
            Assert.Equal("veto:120", d.Policy);
            Assert.True(d.IsVeto);
            Assert.True(d.Paused);
            Assert.Equal(77, d.RemainingSecs);
        }

        [Fact]
        public void IdentityFieldsParseAndRenderAskedAgain()
        {
            var json = "{\"pending_dialogues\":[{" +
                "\"id\":\"a1\",\"kind\":\"approval\"," +
                "\"cmd\":\"pause\",\"title\":\"t\"," +
                "\"dedupe_key\":\"abc123\"," +
                "\"ask_count\":3," +
                "\"last_asked_at\":\"2026-12-26T20:50:00.000Z\"," +
                "\"consequence\":\"yes: it runs once.\"," +
                "\"fields\":[]}]}";
            using var doc = JsonDocument.Parse(json);
            var d = Assert.Single(
                Dialogue.ParsePending(doc.RootElement));
            Assert.Equal("abc123", d.DedupeKey);
            Assert.Equal(3, d.AskCount);
            Assert.Contains("asked again",
                ApprovalsQueue.RowText(
                    d, DateTimeOffset.Now));
            Assert.Contains("asked 3 times",
                ApprovalsQueue.DetailMeta(
                    d, DateTimeOffset.Now));
        }

        [Fact]
        public void CountLabelAndPauseArgs()
        {
            Assert.Equal("", ApprovalsQueue.CountLabel(0));
            Assert.Equal("1 approval pending",
                ApprovalsQueue.CountLabel(1));
            Assert.Equal("3 approvals pending",
                ApprovalsQueue.CountLabel(3));
            var args = Dialogue.BuildPauseArgs("a1", true);
            Assert.Equal("a1", args["id"]?.GetValue<string>());
            Assert.True(args["paused"]?.GetValue<bool>());
        }

        [Fact]
        public void ApprovalsCommandAndBindRegistered()
        {
            DeclaredCommands.Register("la.approvals",
                new[]
                {
                    new CommandDef { Id = "hub.approvals",
                        Module = "approvals", Title = "approvals queue",
                        Action = "approvals" },
                    new CommandDef { Id = "hub.approve-top",
                        Module = "approvals", Title = "approve visible item",
                        Action = "approve-top" },
                });
            try
            {
            // la.approvals declared module command
            // (dec 20 2026 extraction): ids reserved +
            // bindable when the generation is down,
            // registered by the loaded module
            Assert.Contains(
                CommandRegistry.DeclaredModuleCommands,
                c => c.Id == "hub.approvals" &&
                     c.Action == "approvals" &&
                     c.Module == "approvals");
            Assert.Contains(
                CommandRegistry.DeclaredModuleCommands,
                c => c.Action == "approve-top");
            var registry = CommandRegistry.Default();
            Assert.DoesNotContain(registry.Commands,
                c => c.Id == "hub.approvals");
            var binds = Keybinds.Resolve(null).Binds;
            Assert.Contains(binds, b =>
                b.Action == "approvals" &&
                b.Display == "ctrl+alt+win+s");
            }
            finally
            {
                DeclaredCommands.Clear();
            }
        }
    }
}

