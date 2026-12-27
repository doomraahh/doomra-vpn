# Project context

- doomraVPN is a Windows 10/11 x64 VPN client built with C# 5, WinForms and .NET Framework 4.8. Build with the system compiler through `tools/build.ps1`; no SDK or NuGet is required.
- Start with `README.md`. The current application release is 0.75. `src/` contains the application, `tests/` the regression suite, `tools/` build and diagnostics scripts, `installer/` the Inno Setup project, and `assets/` the shipping artwork.
- The pinned network cores are sing-box 1.14.4 and Xray 26.10.31. The latest release staging directory is `dist-v0.75/`. Preserve `dist-v0.74/`, `dist-v0.73/`, `dist-v0.72/`, `dist-v0.71/`, `dist-v0.70/` and previous releases in `releases/`.
- `docs/validation-*.md` contains release evidence. `docs/archive/` contains historical plans and the former long README; read it only when relevant. Archived plans are reference material, not current work orders. `.ignore` excludes that archive from default ripgrep searches; pass its paths explicitly when needed.
- `cache/` contains local tools and protected private profile packages. User settings live in `%LOCALAPPDATA%/LunaVPN`. Keep those data and any existing uncommitted source changes intact during housekeeping.

# Releases

For every change to the application, increment the release version and keep the application file version, manifest, diagnostic report, installer, packaging scripts, and README in sync.

Build and test in a new versioned staging directory, then produce the versioned portable ZIP and Windows installer in releases/. Preserve previous releases.
