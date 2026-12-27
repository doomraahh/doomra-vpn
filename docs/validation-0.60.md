# Release 0.60 verification — 2026-11-09

Status: this visual iteration was rejected and its source changes reverted at the user's request. The current redesign is 0.61; the 0.60 artifacts remain only as historical releases.

Scope: approved light visual polish of the main dashboard and network settings. Keep the existing graphite palette, globe artwork, JetBrains Mono, features and section order. Direction: calm, technical, precise; network instrumentation; globe and selected-server flag as visual moments; connection state dot as the signature.

Audit and passes:

1. Spacing: consistent 24px dashboard card gap; settings use 16px insets, 36px control heights and 32px application rows. Selected-server protocol and subscription information are grouped more closely.
2. Color: existing neutral palette retained; selected-server captions use the shared muted role rather than a separate bright grey.
3. Icons: existing hand-drawn icon vocabulary retained, stroke unified at 1.5px.
4. Copy: shorter routing and protection hints; untested table results use an em dash, with full accessible check descriptions retained.
5. Type: regular-weight column and settings section headers; existing font and sizes retained.
6. Layout: compact auxiliary table columns below 560px row width preserve more room for server names. Section order and hit-testing layout stay shared with rendering.
7. Details: per-row separators removed; selection, hover and keyboard focus treatments retained.
8. Visuals: existing globe and country flags retained. No generated imagery needed or used.
9. Motion: existing connection-progress and data-driven updates retained; no decorative animation added.

Built and tested in new `dist-v0.60`, using unchanged pinned core binaries from 0.59. Full suite: 171 tests passed, zero failures. Preview renders use transient forms and synthetic profiles without starting a VPN or writing user settings. Main and settings screens inspected at default 1040x720 and minimum 900x640 sizes, in dark/light themes. Final compact-column change is checked by a further render and suite run.

Version references synchronized in file version, manifest, diagnostic header, installer, build/fetch/package scripts and README. Portable ZIP and installer produced in releases; previous releases retained. No live VPN, service, installed application or user settings changed. No GitHub publication performed as part of this polish.

Design process: unslop by Damir Sokolovsky (https://heydamir.design/unslop, https://x.com/heydamir), CC BY 4.0. This report records its application to the existing native Windows interface.
