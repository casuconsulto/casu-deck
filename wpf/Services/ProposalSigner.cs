using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using Laplaya.Core.Hub;

namespace LaplayaWpf.Services
{
    // native yes/no signing for local-agent proposals (oz
    // 2026-12-17 01:30 cst): fetch relay payload, verify in
    // core, windows hello / passkey assertion via native
    // webauthn.dll (rp approve origin, user verification
    // required), post signed answer to the same relay page
    // route the approve page uses. no plain yes exists:
    // every answer carries an assertion the agent verifies
    // against the enrolled credential. credential must be
    // enrolled for the approve rp (hello passkey enrolled
    // via approve page on this machine, or phone hybrid);
    // failure surfaces honestly with browser-link fallback.
    public sealed class ProposalSigner
    {
        private static readonly HttpClient Http = new HttpClient
        { Timeout = TimeSpan.FromSeconds(15) };
        private readonly string _relayUrl;

        public ProposalSigner(string relayUrl)
        {
            _relayUrl = string.IsNullOrWhiteSpace(relayUrl)
                ? ProposalSigning.DefaultRelayUrl
                : relayUrl.TrimEnd('/');
        }

        public async Task<ProposalPayload> FetchAsync(
            string requestId, string expectedKind)
        {
            var json = await Http.GetStringAsync(_relayUrl +
                "/page/proposals/" +
                Uri.EscapeDataString(requestId));
            return ProposalSigning.Parse(json, expectedKind);
        }

        public async Task<string> AnswerAsync(
            ProposalPayload p, bool approve, IntPtr hwnd)
        {
            if (!p.Ok)
                throw new InvalidOperationException(
                    "refusing to sign: " +
                    string.Join("; ", p.Problems));
            var challenge = approve
                ? p.Challenge() : p.DenialChallenge("");
            var clientData = ProposalSigning.ClientDataJson(
                challenge);
            var assertion = await NativeWebAuthn
                .GetAssertionAsync(hwnd,
                    ProposalSigning.RpId, clientData);
            var body = p.AnswerBody(approve, "",
                assertion.CredentialId,
                assertion.AuthenticatorData,
                ProposalSigning.B64Url(
                    Encoding.UTF8.GetBytes(clientData)),
                assertion.Signature);
            using var content = new StringContent(body,
                Encoding.UTF8, "application/json");
            using var resp = await Http.PostAsync(_relayUrl +
                "/page/proposals/" +
                Uri.EscapeDataString(p.RequestId) + "/response",
                content);
            if (!resp.IsSuccessStatusCode)
                throw new InvalidOperationException(
                    "relay refused answer: " +
                    (int)resp.StatusCode);
            return approve
                ? "signed approval sent — agent verifies"
                : "signed denial sent";
        }
    }

    internal sealed class AssertionResult
    {
        public string CredentialId = "";
        public string AuthenticatorData = "";
        public string Signature = "";
    }

    // webauthn.dll assertion (windows hello / passkey).
    // struct layouts per webauthn.h v1 options; platform
    // fills authenticator data + signature over
    // authData || sha256(clientDataJSON).
    internal static class NativeWebAuthn
    {
        [StructLayout(LayoutKind.Sequential, CharSet =
            CharSet.Unicode)]
        private struct ClientData
        {
            public uint Version;
            public uint CbClientDataJson;
            public IntPtr PbClientDataJson;
            public string HashAlgId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Credentials
        {
            public uint Count;
            public IntPtr PpCredentials;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Extensions
        {
            public uint Count;
            public IntPtr PExtensions;
        }

        // webauthn.h GET_ASSERTION_OPTIONS v7 layout
        // (audit dec 18 2026: prior struct had a bogus
        // RequireUserVerification + Hwnd field shifting
        // uv/flags, and version=1 -- third-party passkey
        // providers like bitwarden never offered).
        // attachment ANY(0) so platform + plugin provider
        // + cross-platform all eligible; uv REQUIRED(1).
        [StructLayout(LayoutKind.Sequential, CharSet =
            CharSet.Unicode)]
        private struct GetAssertionOptions
        {
            public uint Version;
            public uint TimeoutMs;
            public Credentials CredentialList;
            public Extensions Extensions;
            public uint AuthenticatorAttachment;
            public uint UserVerificationRequirement;
            public uint Flags;
            public string? U2fAppId;          // v2
            public IntPtr PbU2fAppId;
            public IntPtr CancellationId;      // v3
            public IntPtr AllowCredentialList; // v4
            public uint CredLargeBlobOperation;// v5
            public uint CbCredLargeBlob;
            public IntPtr PbCredLargeBlob;
            public IntPtr HmacSecretSaltValues;// v6
            public int BrowserInPrivateMode;
            public IntPtr LinkedDevice;        // v7
            public int AutoFill;
            public uint CbJsonExt;
            public IntPtr PbJsonExt;
        }

        [StructLayout(LayoutKind.Sequential, CharSet =
            CharSet.Unicode)]
        private struct CredentialEx
        {
            public uint Version;
            public uint CbId;
            public IntPtr PbId;
            public string CredentialType;
            public uint Transports;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CredentialList
        {
            public uint Count;
            public IntPtr PpCredentials;
        }

        [StructLayout(LayoutKind.Sequential, CharSet =
            CharSet.Unicode)]
        private struct Credential
        {
            public uint Version;
            public uint CbId;
            public IntPtr PbId;
            public string CredentialType;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Assertion
        {
            public uint Version;
            public uint CbAuthenticatorData;
            public IntPtr PbAuthenticatorData;
            public uint CbSignature;
            public IntPtr PbSignature;
            public Credential Credential;
            public uint CbUserId;
            public IntPtr PbUserId;
        }

        [DllImport("webauthn.dll")]
        private static extern uint
            WebAuthNGetApiVersionNumber();

        // for shell-heartbeat passkey diagnostics: which
        // webauthn api the os actually offers (plugin
        // providers ride the newer apis).
        public static uint ApiVersion() =>
            WebAuthNGetApiVersionNumber();

        [DllImport("webauthn.dll", CharSet = CharSet.Unicode)]
        private static extern int
            WebAuthNAuthenticatorGetAssertion(
                IntPtr hwnd, string rpId,
                ref ClientData clientData,
                ref GetAssertionOptions options,
                out IntPtr assertion);

        [DllImport("webauthn.dll")]
        private static extern void WebAuthNFreeAssertion(
            IntPtr assertion);

        [DllImport("webauthn.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr WebAuthNGetErrorName(
            int hr);

        // ceremony wrapper (oz dec 18 2026 13:00 cst):
        // topmost deck windows bury the windows passkey
        // picker and the blocking call froze the ui --
        // looked like a hang. drop Topmost on every deck
        // window for the ceremony, run the blocking
        // webauthn call off the ui thread, restore pins
        // exactly after (even on failure/cancel).
        public static async Task<AssertionResult>
            GetAssertionAsync(IntPtr hwnd, string rpId,
                string clientDataJson,
                IReadOnlyList<byte[]>? allowCredentialIds =
                    null)
        {
            var dropped = new List<Window>();
            var app = Application.Current;
            if (app != null)
                foreach (Window w in app.Windows)
                    if (w.Topmost)
                    {
                        w.Topmost = false;
                        dropped.Add(w);
                    }
            try
            {
                return await Task.Run(() => GetAssertion(
                    hwnd, rpId, clientDataJson,
                    allowCredentialIds));
            }
            finally
            {
                foreach (var w in dropped)
                    w.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (w.IsLoaded) w.Topmost = true;
                    }));
            }
        }

        public static AssertionResult GetAssertion(
            IntPtr hwnd, string rpId, string clientDataJson,
            IReadOnlyList<byte[]>? allowCredentialIds = null)
        {
            var cdBytes = Encoding.UTF8.GetBytes(clientDataJson);
            var cdPtr = Marshal.AllocHGlobal(cdBytes.Length);
            try
            {
                Marshal.Copy(cdBytes, 0, cdPtr, cdBytes.Length);
                var cd = new ClientData
                {
                    Version = 1,
                    CbClientDataJson = (uint)cdBytes.Length,
                    PbClientDataJson = cdPtr,
                    HashAlgId = "SHA-256",
                };
                // options version gated on api version:
                // api1->4, api3->5, api4->6, api7->7
                uint api = 1;
                try { api = WebAuthNGetApiVersionNumber(); }
                catch { /* old dll: v4 options */ }
                var options = new GetAssertionOptions
                {
                    Version = api >= 7 ? 7u :
                        api >= 4 ? 6u : api >= 3 ? 5u : 4u,
                    TimeoutMs = 120000,
                    AuthenticatorAttachment = 0, // any:
                    // hello + plugin providers (bitwarden)
                    // + security key + hybrid phone
                    UserVerificationRequirement = 1, // required
                };
                // allow list: name the enrolled credentials
                // so non-discoverable ones are offered too
                // (resident key is only "preferred" at
                // enrollment). empty = discoverable picker.
                var credPtrs = new List<IntPtr>();
                var idPtrs = new List<IntPtr>();
                try
                {
                    if (allowCredentialIds != null)
                        foreach (var id in allowCredentialIds)
                        {
                            if (id.Length == 0) continue;
                            var idPtr = Marshal.AllocHGlobal(
                                id.Length);
                            Marshal.Copy(id, 0, idPtr, id.Length);
                            idPtrs.Add(idPtr);
                            var cred = new CredentialEx
                            {
                                Version = 1,
                                CbId = (uint)id.Length,
                                PbId = idPtr,
                                CredentialType = "public-key",
                                // 0 = no transport
                                // restrictions (webauthn.h):
                                // never filter out plugin
                                // provider / phone credentials
                                Transports = 0,
                            };
                            var credPtr = Marshal.AllocHGlobal(
                                Marshal.SizeOf<CredentialEx>());
                            Marshal.StructureToPtr(
                                cred, credPtr, false);
                            credPtrs.Add(credPtr);
                        }
                    IntPtr ppCreds = IntPtr.Zero;
                    IntPtr listPtr = IntPtr.Zero;
                    if (credPtrs.Count > 0)
                    {
                        ppCreds = Marshal.AllocHGlobal(
                            IntPtr.Size * credPtrs.Count);
                        Marshal.Copy(credPtrs.ToArray(), 0,
                            ppCreds, credPtrs.Count);
                        var list = new CredentialList
                        {
                            Count = (uint)credPtrs.Count,
                            PpCredentials = ppCreds,
                        };
                        listPtr = Marshal.AllocHGlobal(
                            Marshal.SizeOf<CredentialList>());
                        Marshal.StructureToPtr(
                            list, listPtr, false);
                        // v4+ pAllowCredentialList wins
                        // over legacy CredentialList
                        options.AllowCredentialList = listPtr;
                    }
                    try
                    {
                int hr = WebAuthNAuthenticatorGetAssertion(
                    hwnd, rpId, ref cd, ref options,
                    out var assertionPtr);
                if (hr != 0 || assertionPtr == IntPtr.Zero)
                {
                    var name = Marshal.PtrToStringUni(
                        WebAuthNGetErrorName(hr)) ?? "";
                    throw new InvalidOperationException(
                        "passkey assertion failed (" + name +
                        " 0x" + hr.ToString("x8") + ") — is a " +
                        "hello/passkey credential enrolled for " +
                        rpId + " on this machine? a plugin " +
                        "provider (bitwarden) only appears for " +
                        "assertion once a credential for this " +
                        "rp is enrolled into it and it is " +
                        "enabled in settings > accounts > " +
                        "passkeys > advanced options");
                }
                try
                {
                    var a = Marshal.PtrToStructure<Assertion>(
                        assertionPtr);
                    return new AssertionResult
                    {
                        CredentialId = ProposalSigning.B64Url(
                            Read(a.Credential.PbId,
                                a.Credential.CbId)),
                        AuthenticatorData =
                            ProposalSigning.B64Url(Read(
                                a.PbAuthenticatorData,
                                a.CbAuthenticatorData)),
                        Signature = ProposalSigning.B64Url(
                            Read(a.PbSignature, a.CbSignature)),
                    };
                }
                finally { WebAuthNFreeAssertion(assertionPtr); }
                    }
                    finally
                    {
                        if (ppCreds != IntPtr.Zero)
                            Marshal.FreeHGlobal(ppCreds);
                        if (listPtr != IntPtr.Zero)
                            Marshal.FreeHGlobal(listPtr);
                    }
                }
                finally
                {
                    foreach (var p in credPtrs)
                    {
                        Marshal.DestroyStructure<CredentialEx>(p);
                        Marshal.FreeHGlobal(p);
                    }
                    foreach (var p in idPtrs)
                        Marshal.FreeHGlobal(p);
                }
            }
            finally { Marshal.FreeHGlobal(cdPtr); }
        }

        private static byte[] Read(IntPtr ptr, uint len)
        {
            var bytes = new byte[len];
            if (len > 0) Marshal.Copy(ptr, bytes, 0, (int)len);
            return bytes;
        }
    }
}
