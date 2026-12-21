# la.trackist

oz dec 21 2026 01:04 cst embed ask, 02:57 cst palette search
"trackist" matched only pet-preview/themes. embed
https://trackist.casuconsulto.click/ in a slide-out window.
embed, don't rebuild: trackist stays its own app, the deck
lends it a window.

## shape

- own hotswappable module (`modules/la.trackist`), own
  artifact/channel/version (0.1 epoch), contracts v15 pinned.
- slide-out from the right work-area edge (~720 wide, full
  work-area height, resizable with grip, min 480x420), slide
  animation ~220ms ease-out. toggle (`trackist.open`, title
  exactly "trackist" so palette search tops it) hides without
  closing: the webview and whatever song state the page holds
  survive toggle cycles. esc / close button hide. drain
  disposes the webview and closes.
- `trackist.reload` reloads the embed (opens the slide-out
  first when closed). `trackist.browser` opens the url in the
  system browser.
- settings: `[trackist] url` override (default
  https://trackist.casuconsulto.click/, env
  `LAPLAYA_TRACKIST_URL`, validated absolute http(s) or
  warn + default), live-applied: changing it navigates the
  embed. rows ride the options registry, group `trackist`.
- navigation stays on the configured host (about/data/blob
  page-internal allowed); external links and new-window
  requests go to the system browser, named in the status line.
- webview2 user data under the host-lent cache dir
  (`webview2-trackist`), context menus/devtools/statusbar off,
  same shape as the visualizer embed.

## webview2 ownership

the shell already carries Microsoft.Web.WebView2 1.0.2903.40
in its single-file bundle (managed assemblies + self-extracted
native loader). la.trackist references the same package version
compile-only (`Private=false`, runtime/native/content assets
excluded) and a publish strip target deletes the copies the
package targets force into the publish dir. the artifact is
dll + pdb + module.json only, verified locally and gated in ci
packaging validation. at runtime the collectible load context
finds no `Microsoft.Web.WebView2.*.dll` in the module dir and
falls through to the default context, i.e. the shell's copies.
shipping a private copy would load a second webview2 into the
collectible context and pin the generation against hot-swap.

webview2 runtime missing on the machine = named fallback
panel in the slide-out ("webview2 embed unavailable (runtime
missing?)") + open-in-browser button. never a blank window.

## proof level

embed proof = navigation completes + document title, shown in
the status line and logged (`la.trackist navigation completed
title=...`). playback is NOT claimed: trackist's demo.xrms
module loading is broken elsewhere (known, separate bug); the
embed neither hides nor fixes that.

## snapshot / restore

snapshot v1: open, pinned, width/height/top. swap reopens and
re-navigates in the new generation (webview state is not
snapshot state); restoring never plays anything. restart
restore: ini `[trackist] restore.json`, same shape, honouring
`[hub] restore_state`.

## open design question (captured, not solved)

slide-out logistics, tabbed design: how the slide-out should
share the edge with the queue slideout / bar strip / other
slide-outs, and whether trackist wants tabs (embed + local
files + ...). oz's call; this module deliberately ships the
plain single-embed slide-out and does not solve tabbed
logistics unilaterally.

## device checks owed (oz, lenovo)

- palette search "trackist" tops with the trackist command;
  slide-out slides, navigation completes, title in status.
- webview2 runtime present (fallback panel absent).
- toggle preserves page state; reload works; external link
  opens browser.
- playback explicitly not claimed (demo.xrms known broken).
