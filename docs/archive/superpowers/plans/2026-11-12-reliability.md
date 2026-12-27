# doomraVPN 0.65 reliability implementation plan

**Goal:** Complete the five reliability tasks in the user's attached specification and deliver isolated, verified portable and installer artifacts.
**Architecture:** Keep WinForms/C# 5/.NET 4.8 and the existing worker/service/IPC. Make WFP writes depend on committed state; audit separately. Use a per-operation locked verified core lease. Serialize independent settings snapshots on one writer. Keep retry state and health sampling explicit and deterministic.
**Spec:** User attachment `95fe78a4-1d6b-4c62-ac1f-7afc3f6ea1c0/Вставленный текст.txt`.

## Constraints and decisions

- Preserve all dirty work and previous releases; baseline snapshot is in test-output/0.65-baseline.
- Work in the requested existing checkout; build/test only in new dist-v0.65 or dedicated test-output subdirectories. No commits, installation or publication.
- No tests change live VPN, settings, WFP, TUN, service, system DNS or routes. Native WFP/TUN behavior remains explicitly unverified.
- Retain TLS, hashes, file locks, DPAPI, atomic replace, HWID, IPC checks and compatibility.
- Retry budget: three transient retries, cancellable 2/4/8 second delays, reset after 60 seconds of uninterrupted successful observations. Three consecutive failed probes are required; retain 40 second startup grace.
- Independent read-only WFP audit every five seconds, also during blocked waits; ownership/BFE errors stop the worker. No unsafe takeover of a different session.
- Diagnostics accept only fixed codes plus bounded numeric attempt/source/duration metadata; no raw core lines or endpoint data.

## Tasks

1. Capture baseline and run existing suite. Preserve source snapshot and prior release hashes; record sandbox limitations separately.
2. KillSwitch.cs/KillSwitchTests.cs: RED unchanged-state and transition regressions; implement committed LUID/core-set state and VerifyIntegrity; verify zero redundant writes and ownership-safe audit.
3. Configuration.cs/ServerCheck.cs/XrayBridge.cs/CoreCheckReliabilityTests.cs: RED file-lock/revalidation/cancellation tests; hold verified leases through check and launch, guard/reap processes, benchmark real hashes.
4. Storage.cs/MainForm.cs/SettingsWriter.cs/SettingsWriterTests.cs: RED isolation/ordering/coalescing/flush tests; direct independent snapshot, serial background writer, durability before HWID HTTP and shutdown; benchmark synthetic lists.
5. Worker.cs/ConnectionHealth.cs/ConnectionReliabilityTests.cs: RED transient/permanent retry, stable reset, isolated failed HTTPS, startup timeout and cancel tests; integrate policy into real worker loops and integrity audit scheduling.
6. DiagnosticEvents.cs/Worker.cs/DiagnosticsTests.cs: RED strict metadata frames; attempt-scoped source/duration/result/retry codes. Describe proxy/TUN differences and request the actual failing attempt report without claiming reproduction.
7. Sync all release metadata/defaults/README to 0.65. Run full suite and targeted new tests in dist-v0.65; inspect release contents and metadata, package ZIP/installer without running either, verify previous release hashes.

## Review focus

- Same-LUID observations must not mask missing/disabled WFP filters; ownership changes must never be overwritten.
- Retry budget must survive short recoveries and reset after sustained health; stop must interrupt retry waits.
- File substitution must remain blocked between verification, config check and process launch.
- Manual saves and check results must share one ordered writer; final pending snapshot must reach disk, failures must be visible.
- Diagnostic numeric metadata must not allow arbitrary strings or secrets over the IPC allowlist.

## Execution record

Baseline version 0.64. Existing dirty source backed up before edits. Sandbox baseline suite: 8 failures; unrestricted loopback baseline running. Independent subsystems delegated under dispatching-parallel-agents skill, root handles worker/diagnostics/release and integrated review. User explicitly requests autonomous implementation through release, so no intermediate approval gate is needed.
