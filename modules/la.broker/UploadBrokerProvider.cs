using System;
using CasuDeck.Contracts;

namespace CasuDeck.LaBroker
{
    // la.broker as upload.rules provider
    // (core-extraction step 4): registration in
    // BrokerModule.Initialize, staged beside the
    // running generation like every broker
    // declaration; methods are pure rules, callable
    // from Initialize onward.
    public static class UploadBrokerProvider
    {
        public static IDisposable Register(
            IBrokerSession broker) =>
            broker.Provide(
                new BrokerProvideDescriptor
                {
                    Capability =
                        UploadCapabilities.Rules,
                    Version =
                        UploadCapabilities.Version,
                    Methods = new[]
                    {
                        new BrokerProviderMethod
                        {
                            Descriptor =
                                UploadCapabilities
                                    .AssessDescriptor(),
                            Sync = value => Assess(
                                (UploadAssessRequest)
                                    value!),
                        },
                        new BrokerProviderMethod
                        {
                            Descriptor =
                                UploadCapabilities
                                    .ContentTypeDescriptor(),
                            Sync = value =>
                                UploadRules
                                    .ContentTypeFor(
                                        value as string
                                            ?? ""),
                        },
                    },
                });

        public static UploadAssessResult Assess(
            UploadAssessRequest request)
        {
            var contentType = request.ContentType ??
                UploadRules.ContentTypeFor(
                    request.FileName);
            return new UploadAssessResult
            {
                Error = UploadRules.Check(
                    request.FileName, contentType,
                    request.SizeBytes,
                    UploadRules.MbToBytes(
                        request.ImageCapMb),
                    UploadRules.MbToBytes(
                        request.MediaCapMb),
                    UploadRules.MbToBytes(
                        request.TextCapMb)),
                Kind = UploadRules.Classify(
                    request.FileName, contentType),
                ContentType = contentType,
            };
        }
    }
}
