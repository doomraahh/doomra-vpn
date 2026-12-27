# Release 0.61 verification — 2026-11-09

Status: the user requested reverting this redesign. Release 0.62 restores the 0.59 interface and behavior. This report and 0.61 artifacts remain historical records.

Approved scope: full native Windows UI redesign using the existing black/grey palette, white primary actions, globe artwork and semantic connection-state colors. The rejected 0.60 polish was reverted before this work. No networking, provider, storage schema or protocol behavior changed.

Direction: a calm, precise network instrument. Persistent sidebar for connection, profiles and settings; connection and selected-server cards across the top; a wider server table below. Existing globe, flags and green connection status carry the product's visual identity. Segoe UI/Segoe UI Semibold serve interface text, bundled JetBrains Mono serves speed/time/session counters.

Unslop passes:

1. Spacing: 192px sidebar, 16/24px content gaps, 36px settings controls, consistent table rows and aligned text/icon columns.
2. Color: original neutral Palette preserved. Semantic state colors retained. Flat card surfaces replace neutral gradients; no new accent, glow or colored shadows.
3. Icons: existing line icons use 1.5px stroke; sidebar icons share alignment and text-role colors.
4. Copy: shorter routing hints, meaningful navigation labels and compact add actions. Full accessibility descriptions remain available.
5. Type: Segoe UI and Semibold for interface hierarchy; JetBrains Mono for real session figures. No generated image text or fake data in production.
6. Layout: horizontal connection/selected-server overview and wider table; settings reflow into narrower general/protection groups alongside routing. Every existing action remains available.
7. Details: quiet selected/hover/focus treatments; neutral modal backdrop; shared layout drives mouse hit-testing and accessibility. Editor trash target follows its rendered icon.
8. Visuals: original globe and flags retained. No image generation needed.
9. Motion: existing connection progress and data-driven updates retained, no decorative loops added.

Validation: built in new `dist-v0.61` with unchanged pinned sing-box/Xray copied from 0.59. Full suite: **173 tests passed, zero failures**. New sidebar geometry regression failed against 0.59, then passed. Navigation regression verifies settings → profiles → connection through accessibility and hit testing without starting a VPN. Tests retain partial-repaint equivalence, live resize, device clipping, editor import/deletion, protocol configuration and loopback transport checks.

Adapted legacy tests to the approved font split, additional navigation accessibility node and optional mono rendering. Native text device clipping continues to exercise actual drawing. The accessible default-action test pumps its queued UI callback before asserting navigation.

Independent source review identified one important issue: editor deletion hit target was still based on old coordinates. Reproduced Y=192 hit target vs Y=164 icon; fixed and covered at default/minimum sizes. No further actionable issue was reported.

Synthetic transient previews inspected in dark/light themes at 1040x720, minimum 900x640 and 150% scale; main, settings, installed startup options, profiles and editor covered. Three visual review rounds at most. No actual desktop VPN connection, service changes, installed-client launch, user settings modification or public-server Discord test was performed.

File version, manifest, diagnostic header, installer and build/fetch/package/import defaults use 0.61. README updated. Versioned portable ZIP and Windows installer produced in releases; previous releases preserved. No GitHub publication is included in this task.

Design workflow attribution: unslop by Damir Sokolovsky (https://heydamir.design/unslop, https://x.com/heydamir), CC BY 4.0.
