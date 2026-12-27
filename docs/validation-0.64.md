# Release 0.64 verification — 2026-11-12

User reported that many servers pass availability checks but cannot connect, and requested a diagnostics tab. This release adds the instrumentation needed to investigate that report; it does not claim to fix the underlying remote/TUN connectivity issue.

Settings now has Network settings and Diagnostics tabs. Diagnostics contains a selectable, read-only, scrolling report with Copy report and Clear. It updates during connection and remains accessible while busy. The report retains 200 entries in memory and is cleared on restart. It records numbered check results, routing mode, Kill Switch setting, connection statuses/exit codes, configuration validation, Xray startup, TUN readiness, HTTPS probe failures, cleanup and retries. Raw core output is converted into fixed DNS, timeout, refused/reset, TLS, REALITY, permissions and TUN/WFP categories; no raw line is sent over IPC. Known diagnostic codes are accepted separately from state transitions. Repeated categories are limited per attempt.

Regression coverage: strict IPC allowlist and secret-free classification, bounded/clearable journal, navigation while busy, live text refresh, and minimum-size layout. The initial red build failed because the new APIs were absent (test-output/0.64-red.log). Final build in new dist-v0.64: **177 passed, 0 failures** (test-output/0.64-final.log). Tests were run outside the restricted sandbox because its network isolation prevents synthetic loopback servers from starting. Both pinned core hashes are unchanged. Real loopback transfer tests cover Xray gRPC gun/multi and HTTPUpgrade, plus native TUIC/AnyTLS/Hysteria2 with verified temporary certificates.

Rendered and visually inspected the diagnostics screen in dark/minimum and light/default layouts. Additional renders cover dark/default and 150% scale. Images: test-output/0.64-diagnostics-{small,light,dark,dpi150}.png. Preview data is synthetic, without user endpoint information.

Read-only local investigation used existing DPAPI-protected settings and six numbered availability probes, without subscription refresh, HWID changes, TUN, route changes or service installation. Outside the sandbox one Hysteria2 probe passed while the other five probes failed at this time; this does not reproduce the reported available-then-TUN-fails condition. Raw endpoints and credentials were not printed. No live TUN test was performed, and the user's actual failing connection still needs a report from the new Diagnostics tab.

File version, manifest, diagnostic header, installer, build/fetch/package/import script defaults and current README instructions are synchronized to 0.64. Portable ZIP and installer are built in releases/. Previous releases are preserved and checked against test-output/0.64-previous-releases.json. Pre-existing uncommitted work is retained.

Review caught selection drift when the 200-entry queue rolls over. The visible snapshot now pauses while text is selected; collection continues and the view catches up when selection is cleared. Regression test covers rollover and resume.

Final visual adjustment: log font uses the same explicit pixel scaling as existing text inputs. Rebuilt the application and probe, reran all four diagnostics regressions successfully (test-output/0.64-smoke.log), and regenerated all four previews.
