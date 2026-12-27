# Monochrome desktop redesign implementation plan

Goal: implement the user's approved full redesign with the original black/grey palette, white primary controls, globe and semantic green connection state. Replace the previous 0.60 light polish, which the user rejected.

Architecture: retain native C# 5 WinForms and the shared canvas layout/hit-testing/accessibility model. Add a persistent 192px sidebar; arrange connection and selected-server cards above a wider table. Use Segoe UI for interface text and bundled JetBrains Mono for session figures. Do not change networking, settings format or provider behavior.

Execution: inline in the existing checkout, following writing-plans and executing-plans. The user explicitly requested proceeding with unslop and retained the original palette. No new worktree or publication required. Release 0.61 preserves prior artifacts.

1. Add a failing regression for sidebar geometry, hit-testing and navigation from settings. Run the suite in new dist-v0.61.
2. Redesign DashboardLayout and rendering together, keeping partial repaints equivalent to full repaints. Update typography and shared native text drawing.
3. Fit settings sections to the new content area; preserve focus and accessibility. Keep all original fields and actions.
4. Apply unslop passes in order: spacing, original neutral color roles, consistent icons, concise copy, typography, composition, details, existing globe/flags, purposeful motion. No generated imagery.
5. Run tests and inspect transient synthetic previews at default/minimum dimensions and 150% scale, dark/light. At most three visual review rounds. Correct failures before packaging.
6. Synchronize 0.61 versions, README and validation report. Build portable ZIP and installer, verify package entries. Keep prior releases. Report artifacts and preview.

Review focus: minimum-size names and settings containment; sidebar on settings page; modal editor and profile selection; keyboard/accessibility; partial-paint artifacts during resize and metric updates.

Execution record: all implementation and validation steps completed. Sidebar geometry failed before implementation; navigation case failed before its modal-route correction. 173 tests now pass, including full/partial paint equivalence and 150% device clipping. A fresh source reviewer found a stale editor-delete rectangle; its Y mismatch was reproduced, corrected relative to Popup and covered by regression. Preview inspection used three rounds. Continue in existing checkout per the desktop task's preference; preserve untracked design images. No push/publish or live network actions.

Attribution: unslop by Damir Sokolovsky (https://heydamir.design/unslop, https://x.com/heydamir), CC BY 4.0.
