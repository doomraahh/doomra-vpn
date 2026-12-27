# Diagnostics design — 0.66

User request: redesign diagnostics. Keep the existing graphite/monochrome palette, JetBrains Mono and application shell. Preserve the 0.65 reliability work, journal retention, safe report and paused selection. User has delegated routine choices and authorized implementation in the existing project.

Direction: doomraVPN connection journal; precise, restrained, readable; a network instrument in graphite; detail belongs to actual event text, not decorative cards; signature is aligned time/source/event columns with attempt timing beneath each event. Only failures receive a muted red accent. No new data collection or networking.

Audit: default TextBox border/native bright scrollbars conflict with the shell; report header and metadata compete with messages; all text has identical hierarchy; long unwrapped lines require horizontal scrolling; toolbar lacks a page heading.

1. Preserve baseline and previous release hashes; use new dist-v0.66. Existing 0.65 full suite baseline: 217 pass.
2. Add RED regressions for safe presentation, source/time hierarchy, read-only wrapped selectable log, preserving scroll position and selection across new events.
3. Implement a presentation-only parser/RTF formatter, borderless RichTextBox and small themed scroll control. Use native Rich Edit line scrolling to preserve selection. Keep full copied report unchanged.
4. Compose heading/actions, column header, calm inset journal, count and privacy/version footer. Include an intentional empty state and preserve keyboard/accessibility behavior. Keep navigation/settings unchanged.
5. Render before and after, inspect dark/light/minimum/DPI cases; at most three visual passes. Use synthetic data only, no actual VPN/settings/service actions.
6. Review and run appropriate UI regressions plus full suite. Sync version/manifest/diagnostic/installer/script/README to0.66; create ZIP and installer and verify previous release hashes. No install or publication.

Process reference: unslop by Damir Sokolovsky (@heydamir), CC BY4.0, used for audit/order of visual passes; existing product identity takes precedence.
