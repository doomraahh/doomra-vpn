# Release 0.63 verification — 2026-11-09

User report: on Windows 10, release 0.59 application include mode disconnects selected and unrelated applications. The exact affected Windows 10 environment was not available for reproduction. No live TUN, user settings, active VPN or installed service was changed during verification.

Code investigation confirmed a shared failure path: application include still used global proxy DNS, sing-tun strict_route blocked physical-adapter DNS, and our Kill Switch independently blocked DNS/DoT globally plus shared svchost HTTPS. Thus unrelated applications were not independent of VPN/DNS failures. Windows DNS Client cannot reliably attribute shared queries to the original application.

Application include now uses the existing direct Cloudflare DoH bootstrap resolver as DNS final and disables TUN strict_route. DNS hijacking and application routing remain enabled. Kill Switch omits global DNS/DoT/shared-host HTTPS blocks only in application include mode; exact selected-application blocks, core exceptions, loopback and verified tunnel LUID exceptions remain. Selecting svchost itself still intentionally protects that process. Shared Windows DNS, including selected apps' shared requests, is resolved outside VPN in this mode. Full, exclude and domain policies retain their existing DNS protection.

Two new regression tests failed on the old code with assertions (test-output/0.63-red.log). After the fix, all **173 tests passed, zero failures** (test-output/0.63-green.log). Tests cover shared host and unrelated app access, selected app blocks, TCP/UDP DNS/DoT/HTTPS, all four WFP layers, tunnel present/absent and include/all/exclude configurations with Kill Switch on/off. Generated configs are accepted by pinned sing-box 1.14.4. Filter tests evaluate the production rule plan; they do not install native WFP filters.

Built and tested in new dist-v0.63 using unchanged pinned sing-box and Xray binaries copied from dist-v0.62. Release metadata, manifest, diagnostic version, installer and script defaults are synchronized to 0.63. Portable ZIP and Windows installer are generated in releases/; previous releases are preserved. Existing uncommitted interface work was retained.

Limit: actual Windows 10 connectivity, selected/direct egress addresses and native WFP behavior still require testing on the affected machine. This release addresses verified configuration defects, not a confirmed end-to-end reproduction of the user's outage.

Reference: https://sing-box.sagernet.org/configuration/inbound/tun/ documents Windows strict_route DNS filtering and native DNS behavior.
