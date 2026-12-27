# Release 0.62 verification — 2026-11-09

Scope: user-requested rollback of the 0.61 redesign to the published 0.59 interface. Dashboard, MainForm, network settings, text renderer, fonts, preview renderer and affected tests restored from commit c397836. The redesign-only DashboardShell source was removed. Existing network/protocol behavior and the Discord fix remain the same as 0.59.

Application source compared to c397836 differs only in release metadata: Program file version, manifest version and diagnostic report header. Release defaults, installer and README use 0.62 so historical 0.59/0.60/0.61 artifacts are preserved.

Built in new dist-v0.62 with unchanged pinned cores copied from dist-v0.59. Full suite: 171 tests passed, zero failures. Versioned portable ZIP and installer produced in releases. No running app, VPN connection, service or user settings changed; no GitHub publication performed.
