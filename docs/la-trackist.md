# la.trackist

la.trackist is the trackist web app, embedded in the deck as a
slide-out window. embed, do not rebuild: trackist stays its own
app at https://trackist.casuconsulto.click/, and the deck lends
it a window. search "trackist" in the palette to open it.

## shape

- own hotswappable module (`modules/la.trackist`), own
  artifact/channel/version (0.1 epoch), contracts v15 pinned.
- slide-out from the right work-area edge (~720 wide, full work-area
  height, resizable with grip, min 480x420), slide animation ~220ms
  ease-out. toggle (`trackist.open`, title exactly "trackist" so
  palette search tops it) hides without closing: the webview and
  whatever song state the page holds survive toggle cycles. esc /
  close button hide. drain disposes the webview and closes.
- `trackist.reload` reloads the embed (opens the slide-out first
  when closed). `trackist.browser` opens the url in the system
  browser.
- settings: `[trackist] url` override (default
  https://trackist.casuconsulto.click/, env `LAPLAYA_TRACKIST_URL`,
  validated absolute http(s) or warn + default), live-applied:
  changing it navigates the embed. rows ride the options registry,
  group `trackist`.
- navigation stays on the configured host (about/data/blob
  page-internal allowed); external links and new-window requests go
  to the system browser, named in the status line.
- webview2 user data under the host-lent cache dir
  (`webview2-trackist`), context menus/devtools/statusbar off, same
  shape as the visualizer embed.

## webview2 ownership

the shell already carries Microsoft.Web.WebView2 1.0.2903.40 in its
single-file bundle (managed assemblies + self-extracted native
loader). la.trackist references the same package version
compile-only (`Private=false`, runtime/native/content assets
excluded) and a publish strip target deletes the copies the package
targets force into the publish dir.

the artifact is dll + pdb + module.json only, verified locally and
gated in ci packaging validation. at runtime the collectible load
context finds no `Microsoft.Web.WebView2.*.dll` in the module dir
and falls through to the default context, i.e. the shell's copies.
shipping a private copy would load a second webview2 into the
collectible context and pin the generation against hot-swap.

webview2 runtime missing on the machine = named fallback panel in
the slide-out ("webview2 embed unavailable (runtime missing?)") +
open-in-browser button. never a blank window.

## what is proven, and what is not

what is proven is the embed itself: navigation completes and the
document title lands in the status line and the log
(`la.trackist navigation completed title=...`). playback is not
claimed. trackist's demo.xrms module loading is broken elsewhere,
a known separate bug; the embed neither hides nor fixes that.

## snapshot / restore

snapshot v1: open, pinned, width/height/top. swap reopens and
re-navigates in the new generation (webview state is not snapshot
state); restoring never plays anything. restart restore: ini
`[trackist] restore.json`, same shape, honouring
`[hub] restore_state`.

## open design question

slide-out logistics, tabbed design: how the slide-out should share
the edge with the queue slideout / bar strip / other slide-outs, and
whether trackist wants tabs (embed, local files, and so on). that
is an open question; the module ships the plain single-embed
slide-out and does not solve tabbed logistics unilaterally.

## checking it on hardware

- palette search "trackist" tops with the trackist command; the
  slide-out slides, navigation completes, and the title shows in
  the status line.
- the webview2 runtime is present, so the fallback panel stays
  absent.
- toggle preserves page state, reload works, and an external link
  opens in the browser.
- playback stays explicitly unclaimed while demo.xrms is broken.
