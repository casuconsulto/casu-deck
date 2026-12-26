using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace LaplayaWpf.Services
{
    // text insertion at the cursor in whatever app has
    // focus (oz dec 26 2026, now-playing insert):
    // clipboard paste with save/restore, unicode key
    // injection as fallback -- same shape la.logos
    // uses for dictation takes. failure is named by
    // the caller, never silent.
    public static class TextInserter
    {
        public sealed record Result(bool Ok, string How);

        public static async Task<Result> InsertAsync(string text)
        {
            if (string.IsNullOrEmpty(text))
                return new Result(false, "nothing to insert");
            string? saved = null;
            var clipboardUsable = true;
            try
            {
                if (Clipboard.ContainsText())
                    saved = Clipboard.GetText();
            }
            catch { clipboardUsable = false; }

            if (clipboardUsable && await TryPasteAsync(text, saved))
                return new Result(true, "clipboard paste");
            return TryType(text)
                ? new Result(true, "key injection")
                : new Result(false, "sendinput refused the keystrokes");
        }

        private static async Task<bool> TryPasteAsync(
            string text, string? saved)
        {
            try { Clipboard.SetText(text); }
            catch { return false; }
            await Task.Delay(30);
            var ok = SendKey(0x11, up: false)      // ctrl
                && SendKey(0x56, up: false)        // v
                && SendKey(0x56, up: true)
                && SendKey(0x11, up: true);
            await Task.Delay(200); // target app consumes paste
            try
            {
                var current = Clipboard.ContainsText()
                    ? Clipboard.GetText() : null;
                if (saved != null && current == text)
                    Clipboard.SetText(saved);
            }
            catch { /* restore best-effort; paste happened */ }
            return ok;
        }

        private static bool TryType(string text)
        {
            foreach (var c in text)
            {
                if (!SendUnicodeChar(c, up: false)) return false;
                if (!SendUnicodeChar(c, up: true)) return false;
                Thread.Sleep(1);
            }
            return true;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public INPUTUNION u;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct INPUTUNION
        {
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(
            uint nInputs, INPUT[] pInputs, int cbSize);

        private static bool SendKey(ushort vk, bool up)
        {
            var input = new INPUT
            {
                type = 1, // INPUT_KEYBOARD
                u = new INPUTUNION
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = vk,
                        dwFlags = up ? 0x0002u : 0u, // KEYUP
                    },
                },
            };
            return SendInput(1, new[] { input },
                Marshal.SizeOf<INPUT>()) == 1;
        }

        private static bool SendUnicodeChar(char c, bool up)
        {
            var input = new INPUT
            {
                type = 1,
                u = new INPUTUNION
                {
                    ki = new KEYBDINPUT
                    {
                        wScan = c,
                        dwFlags = 0x0004u | (up ? 0x0002u : 0u),
                    },
                },
            };
            return SendInput(1, new[] { input },
                Marshal.SizeOf<INPUT>()) == 1;
        }
    }
}
