using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Laplaya.Core.Midi;

namespace CasuDeck.LaMidi
{
    // system midi output via winmm (oz dec 21
    // 2026): enumerate midiOut devices, open
    // the selected one, short messages only.
    // honest virtual-port verdict: windows
    // has NO built-in virtual midi port
    // creation -- a daw sees us only through
    // a loopback driver port (loopMIDI /
    // teVirtualMIDI / loopbe...). core
    // MidiPorts.Select auto-picks a virtual-
    // style port and refuses to silently
    // play into hardware/synth; absent one,
    // the window shows named guidance. never
    // fake a port.
    public sealed class WinMmMidiOut :
        IMidiNoteSink, IDisposable
    {
        [StructLayout(LayoutKind.Sequential,
            CharSet = CharSet.Unicode)]
        private struct MidiOutCaps
        {
            public ushort Mid;
            public ushort Pid;
            public uint DriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr,
                SizeConst = 32)]
            public string Pname;
            public ushort Technology;
            public ushort Voices;
            public ushort Notes;
            public ushort ChannelMask;
            public uint Support;
        }

        [DllImport("winmm.dll")]
        private static extern uint
            midiOutGetNumDevs();
        [DllImport("winmm.dll",
            CharSet = CharSet.Unicode)]
        private static extern uint
            midiOutGetDevCapsW(uint deviceId,
                ref MidiOutCaps caps, uint size);
        [DllImport("winmm.dll")]
        private static extern uint midiOutOpen(
            out IntPtr handle, uint deviceId,
            IntPtr callback, IntPtr instance,
            uint flags);
        [DllImport("winmm.dll")]
        private static extern uint
            midiOutShortMsg(IntPtr handle,
                uint message);
        [DllImport("winmm.dll")]
        private static extern uint midiOutReset(
            IntPtr handle);
        [DllImport("winmm.dll")]
        private static extern uint midiOutClose(
            IntPtr handle);

        private IntPtr _handle = IntPtr.Zero;
        private int _channel = 1; // 1..16

        public string? OpenPortName
            { get; private set; }
        public bool IsOpen =>
            _handle != IntPtr.Zero;
        public int Channel => _channel;

        public static List<MidiPortInfo>
            Enumerate()
        {
            var ports = new List<MidiPortInfo>();
            try
            {
                var count = midiOutGetNumDevs();
                for (uint i = 0; i < count; i++)
                {
                    var caps = new MidiOutCaps();
                    var rc = midiOutGetDevCapsW(i,
                        ref caps,
                        (uint)Marshal.SizeOf<
                            MidiOutCaps>());
                    ports.Add(new MidiPortInfo
                    {
                        Index = (int)i,
                        Name = rc == 0 &&
                            !string.IsNullOrEmpty(
                                caps.Pname)
                            ? caps.Pname
                            : "midi out " + i,
                    });
                }
            }
            catch
            {
                // winmm unavailable (non-windows
                // test host): no ports, named by
                // the selection reason upstream
            }
            return ports;
        }

        // open by enumerated index; error text
        // is the winmm result code, named
        public string? Open(MidiPortInfo port,
            int channel)
        {
            Close();
            _channel = Math.Max(1,
                Math.Min(16, channel));
            try
            {
                var rc = midiOutOpen(out _handle,
                    (uint)port.Index, IntPtr.Zero,
                    IntPtr.Zero, 0);
                if (rc != 0)
                {
                    _handle = IntPtr.Zero;
                    return "midiOutOpen failed " +
                        "(winmm " + rc + ") for \"" +
                        port.Name + "\"";
                }
                OpenPortName = port.Name;
                return null;
            }
            catch (Exception ex)
            {
                _handle = IntPtr.Zero;
                return "midiOutOpen failed: " +
                    ex.Message;
            }
        }

        public void SetChannel(int channel) =>
            _channel = Math.Max(1,
                Math.Min(16, channel));

        private void Short(int status, int data1,
            int data2)
        {
            if (_handle == IntPtr.Zero) return;
            var msg = (uint)((status |
                    (_channel - 1)) |
                (data1 << 8) | (data2 << 16));
            try
            {
                midiOutShortMsg(_handle, msg);
            }
            catch { }
        }

        public void NoteOn(int midi,
            int velocity) =>
            Short(0x90, midi & 0x7F,
                velocity & 0x7F);

        public void NoteOff(int midi) =>
            Short(0x80, midi & 0x7F, 0);

        // panic: cc123 all-notes-off on the
        // channel (engine already sent the
        // individual note-offs it tracked)
        public void AllNotesOff() =>
            Short(0xB0, 123, 0);

        // drain/swap: reset kills anything
        // sounding at the driver, then close.
        // no stuck notes across generations.
        public void Close()
        {
            if (_handle == IntPtr.Zero) return;
            try
            {
                AllNotesOff();
                midiOutReset(_handle);
                midiOutClose(_handle);
            }
            catch { }
            _handle = IntPtr.Zero;
            OpenPortName = null;
        }

        public void Dispose() => Close();
    }

    // wpf key -> trackist e.code name, by
    // physical scan code first (layout-
    // independent position, like the
    // browser's e.code), wpf Key name as
    // fallback. us-layout scan table; other
    // layouts keep positions, labels may
    // differ -- documented in docs/la-midi.
    public static class MidiKeyCodes
    {
        private static readonly Dictionary<int,
            string> ByScan = new Dictionary<int,
                string>
            {
                [0x02] = "Digit1", [0x03] = "Digit2",
                [0x04] = "Digit3", [0x05] = "Digit4",
                [0x06] = "Digit5", [0x07] = "Digit6",
                [0x08] = "Digit7", [0x09] = "Digit8",
                [0x0A] = "Digit9", [0x0B] = "Digit0",
                [0x0C] = "Minus", [0x0D] = "Equal",
                [0x10] = "KeyQ", [0x11] = "KeyW",
                [0x12] = "KeyE", [0x13] = "KeyR",
                [0x14] = "KeyT", [0x15] = "KeyY",
                [0x16] = "KeyU", [0x17] = "KeyI",
                [0x18] = "KeyO", [0x19] = "KeyP",
                [0x1A] = "BracketLeft",
                [0x1B] = "BracketRight",
                [0x1E] = "KeyA", [0x1F] = "KeyS",
                [0x20] = "KeyD", [0x21] = "KeyF",
                [0x22] = "KeyG", [0x23] = "KeyH",
                [0x24] = "KeyJ", [0x25] = "KeyK",
                [0x26] = "KeyL",
                [0x27] = "Semicolon",
                [0x28] = "Quote",
                [0x2B] = "Backslash",
                [0x2C] = "KeyZ", [0x2D] = "KeyX",
                [0x2E] = "KeyC", [0x2F] = "KeyV",
                [0x30] = "KeyB", [0x31] = "KeyN",
                [0x32] = "KeyM", [0x33] = "Comma",
                [0x34] = "Period", [0x35] = "Slash",
                [0x47] = "Numpad7",
                [0x48] = "Numpad8",
                [0x49] = "Numpad9",
                [0x4B] = "Numpad4",
                [0x4C] = "Numpad5",
                [0x4D] = "Numpad6",
                [0x4F] = "Numpad1",
                [0x50] = "Numpad2",
                [0x51] = "Numpad3",
                [0x52] = "Numpad0",
            };

        internal static string? FromScanCode(
            int scan) =>
            ByScan.TryGetValue(scan, out var code)
                ? code
                : null;

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKey(
            uint code, uint mapType);

        // MAPVK_VK_TO_VSC = 0
        public static string? FromVirtualKey(
            int virtualKey)
        {
            try
            {
                var scan = MapVirtualKey(
                    (uint)virtualKey, 0);
                return FromScanCode((int)scan);
            }
            catch
            {
                return null;
            }
        }
    }
}
