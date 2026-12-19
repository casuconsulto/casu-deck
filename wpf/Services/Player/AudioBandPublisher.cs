using System;
using System.Collections.Generic;
using CasuDeck.Contracts;
using Laplaya.Core.Player;

namespace LaplayaWpf.Services
{
    // host audio-band publisher (oz dec 19 16:16 cst):
    // one daemon analysis poller shared by module
    // subscribers, refcounted -- polling runs only
    // while a module listens. source today is the
    // la.playa daemon tap (post-eq actual output,
    // direct + stream both ride the mixer tap);
    // system-wide loopback later swaps the source
    // behind this same publisher/frame shape.
    // frames throttled to ~20fps, ui thread.
    public sealed class AudioBandPublisher
    {
        private readonly AppServices _services;
        private readonly List<Action<AudioBandsFrame>>
            _subs = new();
        private AnalysisPoller? _poller;
        private DateTime _lastDispatch =
            DateTime.MinValue;

        public AudioBandPublisher(AppServices services) =>
            _services = services;

        public IDisposable Subscribe(
            Action<AudioBandsFrame> onFrame)
        {
            lock (_subs)
            {
                _subs.Add(onFrame);
                if (_poller == null)
                {
                    _poller = new AnalysisPoller(
                        _services, Dispatch,
                        bands: 64, scopePoints: 128);
                    _poller.Start();
                }
            }
            return new Sub(this, onFrame);
        }

        private void Unsubscribe(
            Action<AudioBandsFrame> onFrame)
        {
            lock (_subs)
            {
                _subs.Remove(onFrame);
                if (_subs.Count == 0)
                {
                    _poller?.Dispose();
                    _poller = null;
                }
            }
        }

        private sealed class Sub : IDisposable
        {
            private AudioBandPublisher? _owner;
            private readonly Action<AudioBandsFrame> _cb;
            public Sub(AudioBandPublisher owner,
                Action<AudioBandsFrame> cb)
            {
                _owner = owner;
                _cb = cb;
            }
            public void Dispose()
            {
                _owner?.Unsubscribe(_cb);
                _owner = null;
            }
        }

        private void Dispatch(AnalysisFrame f)
        {
            var now = DateTime.UtcNow;
            if ((now - _lastDispatch)
                    .TotalMilliseconds < 50)
                return;
            _lastDispatch = now;
            var frame = Convert(f);
            Action<AudioBandsFrame>[] subs;
            lock (_subs) subs = _subs.ToArray();
            foreach (var cb in subs)
            {
                try { cb(frame); }
                catch (Exception ex)
                {
                    _services.Log.Write(
                        "audio subscriber: " +
                        ex.Message);
                }
            }
        }

        // band energies from log-freq spectrum:
        // bass <250hz, mids 250-4k, highs >4k,
        // mean ratio per range (post-eq).
        internal static AudioBandsFrame Convert(
            AnalysisFrame f)
        {
            double Range(double lo, double hi)
            {
                double sum = 0;
                int n = 0;
                for (int i = 0; i < f.PostDb.Length; i++)
                {
                    var freq = f.BandCenterFreq(i);
                    if (freq < lo || freq >= hi)
                        continue;
                    sum += f.DbToRatio(f.PostDb[i]);
                    n++;
                }
                return n == 0 ? 0 : sum / n;
            }
            var spectrum = new double[f.PostDb.Length];
            for (int i = 0; i < spectrum.Length; i++)
                spectrum[i] =
                    f.DbToRatio(f.PostDb[i]);
            var wave = new double[
                Math.Min(f.WaveMax.Length,
                    f.WaveMin.Length)];
            for (int i = 0; i < wave.Length; i++)
                wave[i] = Math.Min(1, Math.Max(
                    Math.Abs(f.WaveMax[i]),
                    Math.Abs(f.WaveMin[i])));
            return new AudioBandsFrame
            {
                Playing = f.Playing && !f.Muted,
                Source = "la.playa",
                Bass = Range(20, 250),
                Mids = Range(250, 4000),
                Highs = Range(4000, 20000),
                Level = Math.Min(1,
                    Math.Sqrt(f.RmsL * f.RmsL +
                        f.RmsR * f.RmsR) * 1.6),
                Spectrum = spectrum,
                Scope = f.ScopeL,
                Wave = wave,
            };
        }
    }
}
