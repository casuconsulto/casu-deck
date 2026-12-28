using System;
using System.Text.RegularExpressions;
using CasuDeck.Contracts;

namespace CasuDeck.LaBroker
{
    // shared upload rules (core-extraction step 4,
    // oz dec 27 2026): classification + caps +
    // content-type mapping used by la.irc staging /
    // upload and la.screenshots indexer upload.
    // neither consumer references this module;
    // both declare a want on upload.rules and call
    // through the broker (contracts
    // UploadContracts.cs). logic moved verbatim
    // from core IrcFormat.cs; the Kind enum is the
    // contracts UploadKind so results cross the
    // broker without translation.
    // upload classification (web isUploadable + caps).
    // caps are the up-service's: image 10mb, audio/video
    // 50mb, text/json 5mb -- enforced client-side so a
    // too-big file fails at staging with a reason, not
    // after a long upload. unknown/no type stages and the
    // service decides (web dec 9 m4a lesson), capped at
    // the largest bucket.
    public static class UploadRules
    {
        public const long ImageCap = 10L * 1024 * 1024;
        public const long MediaCap = 50L * 1024 * 1024;
        public const long TextCap = 5L * 1024 * 1024;

        public static UploadKind Classify(string fileName,
            string? contentType)
        {
            var t = (contentType ?? "").ToLowerInvariant();
            var name = fileName ?? "";
            if (t.StartsWith("image/") || t.Contains("image"))
                return UploadKind.Image;
            if (t.StartsWith("video/") || t.Contains("video"))
                return UploadKind.Video;
            if (t.StartsWith("audio/") || t.Contains("audio"))
                return UploadKind.Audio;
            if (t == "text/plain" || t == "application/json")
                return UploadKind.Text;
            if (Regex.IsMatch(name,
                    @"\.(txt|json)$", RegexOptions.IgnoreCase))
                return UploadKind.Text;
            if (Regex.IsMatch(name,
                    @"\.(mp3|wav|m4a|ogg|flac|opus|caf|aac|aiff|amr|wma)$",
                    RegexOptions.IgnoreCase))
                return UploadKind.Audio;
            if (Regex.IsMatch(name,
                    @"\.(mp4|webm|mov|mkv)$",
                    RegexOptions.IgnoreCase))
                return UploadKind.Video;
            if (Regex.IsMatch(name,
                    @"\.(jpg|jpeg|png|webp|gif|heic|heif|bmp)$",
                    RegexOptions.IgnoreCase))
                return UploadKind.Image;
            if (t == "") return UploadKind.Unknown;
            return UploadKind.Rejected;
        }

        public static long CapFor(UploadKind kind,
            long imageCap = ImageCap, long mediaCap = MediaCap,
            long textCap = TextCap) => kind switch
        {
            UploadKind.Image => imageCap,
            UploadKind.Text => textCap,
            _ => mediaCap,
        };

        public static long MbToBytes(double mb) =>
            (long)Math.Max(1, mb * 1024 * 1024);

        // "" = stageable, else honest rejection reason
        public static string Check(string fileName,
            string? contentType, long sizeBytes,
            long imageCap = ImageCap, long mediaCap = MediaCap,
            long textCap = TextCap)
        {
            var kind = Classify(fileName, contentType);
            if (kind == UploadKind.Rejected)
                return "only images, audio, video, text " +
                       "and json — jpeg, png, webp, gif, " +
                       "heic, mp3, wav, ogg, m4a, wma, " +
                       "mp4, webm, mov, txt, json";
            var cap = CapFor(kind, imageCap, mediaCap, textCap);
            if (sizeBytes > cap)
                return fileName + " is " +
                       (sizeBytes / (1024 * 1024)) +
                       "mb — cap for " +
                       kind.ToString().ToLowerInvariant() +
                       " is " + (cap / (1024 * 1024)) + "mb";
            return "";
        }

        public static string ContentTypeFor(string fileName)
        {
            var ext = System.IO.Path.GetExtension(
                fileName ?? "").ToLowerInvariant();
            return ext switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".webp" => "image/webp",
                ".gif" => "image/gif",
                ".heic" => "image/heic",
                ".mp3" => "audio/mpeg",
                ".wav" => "audio/wav",
                ".ogg" => "audio/ogg",
                ".m4a" => "audio/mp4",
                ".flac" => "audio/flac",
                ".mp4" => "video/mp4",
                ".webm" => "video/webm",
                ".mov" => "video/quicktime",
                ".txt" => "text/plain",
                ".json" => "application/json",
                _ => "application/octet-stream",
            };
        }
    }
}
