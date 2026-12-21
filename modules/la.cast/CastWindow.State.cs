using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Laplaya.Core.Cast;

namespace CasuDeck.LaCast
{
    // cast window state handoff (swap snapshot +
    // ini [cast] restore.json restart restore,
    // same shape): query/caret, ip text + reveal,
    // type-on-tv text, browsed channel, results
    // (capped; thumbnails lazy by url), lazy-load
    // continuation, results scroll, focus
    // section, status line. association/mode
    // ride the module snapshot beside this (the
    // daemon feed re-serves them either way);
    // geometry/pinned ride the module snapshot.
    // restoring never searches, pairs, or casts:
    // results repaint from the handoff, the next
    // explicit click/enter acts.
    public sealed class CastWindowState
    {
        public string Query { get; set; } = "";
        public int QueryCaret { get; set; }
        public string IpText { get; set; } = "";
        public bool IpOpen { get; set; }
        public string TypeText { get; set; } = "";
        public string ChannelId { get; set; } = "";
        public string ChannelTitle { get; set; } = "";
        public List<CastResultState> Results
            { get; set; } = new List<CastResultState>();
        public string Continuation { get; set; } = "";
        // youtube web client key scraped from the
        // search page (public page data, not a
        // credential); rides only so lazy load
        // survives a generation swap
        public string ApiKey { get; set; } = "";
        public double ScrollOffset { get; set; }
        public string FocusSection { get; set; } =
            "remote";
        public string StatusText { get; set; } = "";
    }

    public sealed class CastResultState
    {
        public string Kind { get; set; } = "video";
        public string VideoId { get; set; } = "";
        public string ChannelId { get; set; } = "";
        public string Title { get; set; } = "";
        public string Channel { get; set; } = "";
        public string Length { get; set; } = "";
        public string Thumb { get; set; } = "";
    }

    public sealed partial class CastWindow
    {
        private const int MaxHandoffResults = 200;

        public CastWindowState CaptureState() =>
            new CastWindowState
            {
                Query = _search.Text,
                QueryCaret = _search.CaretIndex,
                IpText = _ip.Text,
                IpOpen = _ipRow.Visibility ==
                    Visibility.Visible,
                TypeText = _typeBox.Text,
                ChannelId = _channelId,
                ChannelTitle = _channelTitle,
                Results = _found
                    .Take(MaxHandoffResults)
                    .Select(r => new CastResultState
                    {
                        Kind = r.Kind,
                        VideoId = r.VideoId,
                        ChannelId = r.ChannelId,
                        Title = r.Title,
                        Channel = r.Channel,
                        Length = r.Length,
                        Thumb = r.Thumb,
                    }).ToList(),
                Continuation = _continuation,
                ApiKey = _apiKey,
                ScrollOffset = ResultsScrollOffset(),
                FocusSection = _focusSection,
                StatusText = _status.Text,
            };

        public void RestoreState(CastWindowState state)
        {
            _suppressChanged = true;
            try
            {
                _search.Text = state.Query;
                _search.CaretIndex = Math.Min(
                    Math.Max(state.QueryCaret, 0),
                    _search.Text.Length);
                _ip.Text = state.IpText;
                _ipRow.Visibility = state.IpOpen
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                _ipToggle.Content = state.IpOpen
                    ? "ip \u25be" : "ip \u25b8";
                _typeBox.Text = state.TypeText;
                _channelId = state.ChannelId;
                _channelTitle = state.ChannelTitle;
                _found = state.Results
                    .Select(r => new YouTubeResult
                    {
                        Kind = r.Kind,
                        VideoId = r.VideoId,
                        ChannelId = r.ChannelId,
                        Title = r.Title,
                        Channel = r.Channel,
                        Length = r.Length,
                        Thumb = r.Thumb,
                    }).ToList();
                _continuation = state.Continuation;
                _apiKey = state.ApiKey;
                _results.ItemsSource = _found;
                _results.Visibility = _found.Count > 0
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                _focusSection = state.FocusSection;
                if (state.StatusText != "")
                    _status.Text = state.StatusText;
            }
            finally { _suppressChanged = false; }
            // scroll after layout: the listbox has
            // no extent until it measures
            if (state.ScrollOffset > 0)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    ResultsScroller()?.ScrollToVerticalOffset(
                        state.ScrollOffset);
                }), DispatcherPriority.Loaded);
        }

        private ScrollViewer? ResultsScroller()
        {
            for (int i = 0; i < VisualTreeHelper
                     .GetChildrenCount(_results); i++)
            {
                var child = VisualTreeHelper
                    .GetChild(_results, i);
                if (child is ScrollViewer sv)
                    return sv;
                var found = FindScroller(child);
                if (found != null) return found;
            }
            return null;
        }

        private static ScrollViewer? FindScroller(
            DependencyObject root)
        {
            for (int i = 0; i < VisualTreeHelper
                     .GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper
                    .GetChild(root, i);
                if (child is ScrollViewer sv)
                    return sv;
                var found = FindScroller(child);
                if (found != null) return found;
            }
            return null;
        }

        private double ResultsScrollOffset() =>
            ResultsScroller()?.VerticalOffset ?? 0;
    }
}
