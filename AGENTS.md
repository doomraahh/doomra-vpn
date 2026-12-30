# Project context

- doomraVPN is a Windows 10/11 x64 VPN client built with C# 5, WinForms and .NET Framework 4.8. Build with the system compiler through `tools/build.ps1`; no SDK or NuGet is required.
- Start with `README.md`. The current application release is 1.06, based on 1.05. The built-in updater from the separate 0.76 working copy and its VPS are deferred. `src/` contains the application, `tests/` the regression suite, `tools/` build and diagnostics scripts, `installer/` the Inno Setup project, and `assets/` the shipping artwork.
- The pinned network cores are sing-box 1.14.4 and Xray 26.10.31. The latest release staging directory is `dist-v1.06/`. Preserve `dist-v1.05/`, `dist-v1.04/`, `dist-v1.03/`, `dist-v1.02/`, `dist-v1.01/`, `dist-v1.00/`, `dist-v0.99/`, `dist-v0.98/`, `dist-v0.97/`, `dist-v0.96/`, `dist-v0.95/`, `dist-v0.94/`, `dist-v0.93/`, `dist-v0.92/`, `dist-v0.91/`, `dist-v0.90/`, `dist-v0.89/`, `dist-v0.88/`, `dist-v0.87/`, `dist-v0.86/`, `dist-v0.85/`, `dist-v0.84/`, `dist-v0.83/`, `dist-v0.82/`, `dist-v0.81/`, `dist-v0.80/`, `dist-v0.79/`, `dist-v0.78/`, `dist-v0.77/`, `dist-v0.75/`, `dist-v0.74/`, `dist-v0.73/`, `dist-v0.72/`, `dist-v0.71/`, `dist-v0.70/` and previous releases in `releases/`.
- `docs/validation-*.md` contains release evidence. `docs/archive/` contains historical plans and the former long README; read it only when relevant. Archived plans are reference material, not current work orders. `.ignore` excludes that archive from default ripgrep searches; pass its paths explicitly when needed.
- `cache/` contains local tools and protected private profile packages. User settings live in `%LOCALAPPDATA%/LunaVPN`. Keep those data and any existing uncommitted source changes intact during housekeeping.

# Network validation

- Keep recovery serialized in the worker. Event callbacks invalidate stale observations. Only a fresh HTTPS result from the live tunnel can restore the online indicator.
- Treat persistent WFP filters as user-owned protection. Never clear them on service stop, worker failure or application startup. Preserve the active snapshot until the worker acknowledges a new policy.
- Keep process automation opt-in and bound to its own session. Run Cloudflare speed measurements only on explicit request.
- Use synthetic profiles, loopback and simulated WFP for local regression. Run real route, service, sleep, adapter and WFP trials only in isolated guests per `docs/network-lab-0.98.md`. A timeout or matching exit address alone does not establish leak protection.

# Profiles and privacy

- Keep per-profile HWID consent independent of auto-reconnect. Inherit the old global preference only for legacy subscriptions missing this setting. New subscriptions default to off. Save an installation ID durably before transmitting it, never rotate an existing ID automatically, and omit all device headers without consent.
- Keep the single settings writer and validate the DPAPI CurrentUser candidate before publishing the latest encrypted mirror and primary. Never back up cleartext. A successful deletion must purge the profile from both files. Ask before restoring and disable writes on refusal.
- Keep the 16 MiB per-file limit and the 10,000-server regression. Keep at most five proxy results and five VPN outcomes per server. Never infer live tunnel latency from a proxy result, test through an active VPN, or switch to a recommendation without explicit confirmation. Exclude provider auto-selection entries.
- Record evidence and test scope in `docs/validation-1.06.md`. Use synthetic subscriptions for UI previews and settings migration tests.
- Check the selected HTTPS subscription at most once per application launch, after checking for leftover protection. Respect `CheckOnLaunch` and per-profile HWID consent. Never create an installation ID during this check. Do not wait for the provider before starting the saved tunnel. Cancel or ignore stale requests and keep the last working profile if the server identity disappears. Test with an injected provider.

- Keep quick profile choices limited to three other profiles. Use session-only IDs for recent choices and preserve profile order. Keep the full list and edit targets accessible. Ask before disconnecting a live session to switch profiles. Test `--profiles`, `--many-profiles --recent`, `--all-profiles --max-profiles`, `--one-profile`, `--long-profile` and `--no-profile` in both themes.

# Settings interface

- Keep all nine sections in the main window. The same layout drives drawing, hit testing, keyboard focus and accessibility. Run the minimum-size and standard-size regression tests and preview synthetic data with `tools/RenderPreview.cs --page 0` through `--page 8` after layout changes. Check both opaque themes, compact mode and pending rules.
- Keep list browsing independent of the selected routing mode. Revert to a copy of the acknowledged policy. Compare and confirm changes before disabling live protection. Never trigger a speed test or a subscription request by navigating to a page.
- Keep subscription refreshes sequential. Updating an inactive profile must preserve the live profile, server and session. Verify backup files read-only, without applying settings.
- Preview dialogs in both themes with `tools/RenderLocalImport.cs` using `--small`, `--active`, `--compare`, `--domains`, `--confirm`, `--timer`, `--hwid` and `--license` as appropriate. Confirmations must open focused on Cancel and keep Escape safe. Use `--no-profile`, `--no-results` and `--empty` for dashboard and settings previews.

# Appearance

- Keep the dark and light choices in a single row with one selected radio button. Check keyboard navigation, hit testing and accessibility in both themes.
- Read legacy `GlassTheme` and `LiveGlassTheme` preferences as dark. Otherwise migrate `AppleTheme` from 1.05 to light and preserve an existing dark or light preference. Omit all retired appearance fields from the saved settings and their encrypted mirror. Test upgrades using synthetic DPAPI files.
- Use `--light` in both preview tools for light, and no theme flag for dark. Keep JetBrains Mono and neutral accents in both.
- Keep the dashboard and mini window opaque. Do not capture the desktop, read wallpaper or project contents of other windows.
- Size the tunnel and its widest success pulse to `DashboardLayout.ConnectionLogo`. Keep clear space above and below for the Kill Switch label and connection status. Check `--starting`, `--connecting`, `--retrying` and `--motion` in both themes.

# Releases

For every change to the application, increment the release version and keep the application file version, manifest, diagnostic report, installer, packaging scripts, and README in sync.

Keep both digits in the public version string (for example `1.00`) when naming release files. Numeric .NET versions drop leading zeroes in the minor number.

Build and test in a new versioned staging directory, then produce the versioned portable ZIP and Windows installer in `releases/`. Run `tools/release-checksums.ps1` after building both packages. Preserve previous releases.
