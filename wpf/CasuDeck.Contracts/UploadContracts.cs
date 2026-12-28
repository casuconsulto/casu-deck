using System;
using System.Collections.Generic;

namespace CasuDeck.Contracts
{
    // shared upload rules capability (contract v22,
    // oz dec 27 2026 core-extraction step 4): the
    // classification/cap/content-type logic that
    // lived in core IrcFormat.cs is shared domain --
    // la.irc stages and uploads attachments,
    // la.screenshots uploads to the indexer -- so
    // it moved to la.broker as the upload.rules
    // provider and both consumers declare wants.
    // neither side references the other; these DTOs
    // and factories are the whole shared surface,
    // built by both sides so signatures cannot
    // drift.
    //
    // absence is a value, named: with no provider
    // generation, Assess returns an error naming
    // upload.rules (staging/upload refuses with
    // that reason instead of guessing caps) and
    // ContentType falls back to
    // application/octet-stream, the same value an
    // unknown extension always produced.
    public enum UploadKind
    {
        Image,
        Audio,
        Video,
        Text,
        Unknown,
        Rejected,
    }

    public sealed class UploadAssessRequest
    {
        public string FileName { get; set; } = "";
        // null = derive from the file name
        // provider-side, as the old call sites did
        // with ContentTypeFor first
        public string? ContentType { get; set; }
        public long SizeBytes { get; set; }
        // caps ride in mb, the ini/config unit;
        // the provider converts (mb-to-bytes was
        // part of the moved rules)
        public double ImageCapMb { get; set; } = 10;
        public double MediaCapMb { get; set; } = 50;
        public double TextCapMb { get; set; } = 5;
    }

    public sealed class UploadAssessResult
    {
        // "" = stageable, else the rejection
        // reason shown to oz verbatim
        public string Error { get; set; } = "";
        public UploadKind Kind { get; set; } =
            UploadKind.Unknown;
        public string ContentType { get; set; } =
            "application/octet-stream";
    }

    public static class UploadCapabilities
    {
        public const string Rules = "upload.rules";
        public const int Version = 1;

        public const string AssessMethod = "assess";
        public const string ContentTypeMethod =
            "content-type";

        public static BrokerMethodDescriptor
            AssessDescriptor() =>
            new BrokerMethodDescriptor
            {
                Name = AssessMethod,
                Kind = BrokerMethodKind.Sync,
                InputType =
                    typeof(UploadAssessRequest),
                OutputType =
                    typeof(UploadAssessResult),
            };

        public static BrokerMethodDescriptor
            ContentTypeDescriptor() =>
            new BrokerMethodDescriptor
            {
                Name = ContentTypeMethod,
                Kind = BrokerMethodKind.Sync,
                InputType = typeof(string),
                OutputType = typeof(string),
            };

        // consumer declaration: want, degrade --
        // staging names the absence, content-type
        // falls back to octet-stream.
        public static BrokerConsumeDescriptor Want(
            Action<BrokerDelivery>? onDelivery)
        {
            var receivers =
                new List<BrokerReceiverMethod>
                {
                    new BrokerReceiverMethod
                    {
                        Name = "on-delivery",
                        Kinds =
                            BrokerDeliveryKinds.All,
                        Handler = onDelivery ??
                            (_ => { }),
                    },
                };
            return new BrokerConsumeDescriptor
            {
                Capability = Rules,
                MinVersion = Version,
                MaxVersion = Version,
                Kind = BrokerNeedKind.Want,
                Absence =
                    BrokerAbsenceBehavior.Degrade,
                ExpectedMethods = new[]
                {
                    AssessDescriptor(),
                    ContentTypeDescriptor(),
                },
                Receivers = receivers,
            };
        }

        // consumer call helpers: absence/provider
        // failure becomes a named result, never a
        // throw across staging or upload code.
        public static UploadAssessResult Assess(
            IBrokerSession broker,
            UploadAssessRequest request)
        {
            var call = broker.Invoke(Rules,
                AssessMethod, request);
            if (call.Delivered &&
                call.Value is UploadAssessResult r)
                return r;
            return new UploadAssessResult
            {
                Error = "upload rules unavailable: " +
                    call.Error,
                Kind = UploadKind.Unknown,
                ContentType =
                    "application/octet-stream",
            };
        }

        public static string ContentType(
            IBrokerSession broker, string fileName)
        {
            var call = broker.Invoke(Rules,
                ContentTypeMethod, fileName);
            return call.Delivered &&
                call.Value is string s && s != ""
                ? s
                : "application/octet-stream";
        }
    }
}
