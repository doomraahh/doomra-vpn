# Release 0.64: connection diagnostics

User needs a diagnostics tab to investigate servers that check as available but fail to connect. Keep the existing Windows Forms application and network behavior. Add a second tab in Settings with a selectable, scrolling, read-only live session report, Copy and Clear. Use existing colors, fonts, keyboard navigation and accessibility nodes. Keep logs in memory; no raw core logs, credentials or endpoint names.

1. Add regression coverage for bounded/clearable reports, strict diagnostic IPC validation, secret-free core error classification and settings navigation during an active session. Run red before implementation.
2. Add DiagnosticsView.cs for the settings tab and native report control. Extend existing settings hit testing and accessibility nodes. Refresh only on report changes; preserve selection while reading.
3. Extend Worker/XrayBridge with fixed diagnostic codes at config, bridge, TUN and probe boundaries. Accept only known codes over existing framed IPC. Classify core lines into fixed categories and emit each category once per attempt. Record connection status and numbered server-check results in MainForm.
4. Synchronize all current release references to 0.64. Build and test in dist-v0.64, validate both pinned cores, render the new tab at minimum/default sizes and light/dark themes. Package portable and installer; preserve previous releases. Record limitations honestly: remote check results alone do not prove the user's TUN problem fixed.
