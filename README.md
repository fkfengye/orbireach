# OrbiReach | 寰达

**Beyond distance. Within reach.**

An open-source initiative for cross-platform, consent-based remote access and device connectivity.

> **Development preview v0.3.2.** Windows x64 native desktop application and local Go signaling service. The product is not yet production-ready. Existing application binaries still use the original RemoteLink name.

## Current status / 当前状态

- Windows 原生客户端、Go 权威身份与配对/逐次观看授权，已有回环及合成媒体回归。
- Android 原生候选客户端已完成安装和 TLS 兼容层；真机 Wi-Fi 配对与手机观看尚未验收。
- Rust-first Monorepo 已建立共享核心与平台端口；Windows 29（C ABI）与 Android 30（JNI）已接入同一 Rust 设备码规则；四语言共享契约验收通过，Windows 2026-12-31 构建 02 已接入共享会话数值预算与状态转换纯规则；平台授权与资源管理保留。Android 30 已接入 JNI；2026-12-31 最新 Android 11 构建完成职责整改、四 ABI 签名 APK 验证，尚未在手机上运行。
- 功能冻结期间不增加远程输入、无人值守、公网穿透、TURN 或其他平台能力。

## Build on Windows x64

Requirements: Go 1.23+, Python 3.9+, .NET Framework 4.8 and WebView2 Runtime.
Restore the pinned WebView2 SDK according to [clients/desktop/vendor/README.md](clients/desktop/vendor/README.md).

```powershell
go -C server/signaling-server test ./...
go -C server/signaling-server vet ./...
powershell -ExecutionPolicy Bypass -File .\clients\desktop\build-v0.4.0-dev.ps1 -Feature dev-enrolllab2
```

Run the new dated build under `artifacts/windows/x64/dist-vY.MM.DD.NN-dev-feature/RemoteLink.exe` or double-click `打开开发客户端.cmd` (latest successful new build). The root desktop launcher also prefers this new build, falling back to the archived historical v0.3.2 only when no new pointer exists. Keep the complete distribution directory together. Historical `clients/desktop/dist-*` builds are preserved under `artifacts/windows/x64/archive/dist-*`, with legacy source paths supported when not yet archived. See [build output and versioning](docs/superpowers/specs/2026-12-30-OrbiReach-build-layout-and-versioning.md).
For an explicit local portable development ZIP (not a published release), run `powershell -NoProfile -File .\clients\desktop\package-windows.ps1`. The ZIP and its SHA-256 sidecar go under `releases/windows/x64/`.

See [desktop documentation](clients/desktop/README.md) for the consent-based test workflow. Only share a non-sensitive test window and only with a trusted, explicitly authorized device.

统一质量门禁（Windows 核心）：`powershell -NoProfile -File scripts/test-quality-gate.ps1`。完整宿主回归传入 JavaHome、AndroidJsonJar、ConscryptJar；Linux Rust 核心覆盖率使用匹配 llvm-tools-preview 后运行 `python3 tests/rust_core_coverage.py`。详见 [G1-06 质量门禁与验收](docs/superpowers/plans/archive/2026-12-31-OrbiReach-quality-gate-implementation.md)。

研发文档：[技术方案](docs/superpowers/specs/README.md) · [实时实施计划](docs/superpowers/plans/current-plan.md) · [历史验收记录](docs/superpowers/plans/archive/README.md)

## Architecture / 工程架构

| Directory | Purpose |
| --- | --- |
| core/ | Rust Workspace: protocol, session, transport, codec, capture, crypto, ffi |
| clients/desktop/ | Windows native shell and isolated media adapter |
| clients/android/ | Android native shell |
| clients/ios/ | iOS/iPadOS target boundary; not implemented |
| server/signaling-server/ | Existing Go service, independent go.mod and domain/application/ports/adapters |
| server/api-server/, server/relay-server/ | Planned service boundaries; not deployed |
| scripts/build/ | Shared date-sequence build allocation |
| artifacts/, releases/, .cache/ | Local generated artifacts and build state |
| docs/, tests/ | Architecture decisions and regression tests |

See [current Monorepo architecture](docs/architecture/README.md) and [Rust shared core](core/README.md). Run `powershell -NoProfile -File .\scripts\test-core.ps1` with a compatible Rust toolchain on Windows. Historical milestone documents below describe the earlier structure and may refer to previous directory names.

## v0.4.0-dev refactoring milestone (feature branch)

The Go session policy and HTTP/application boundary have been separated. A
public device identity/trust catalog and persistence port are implemented and
tested as an isolated foundation. The next internal trust-gated composition
connects verified identity binding, mutual pairing and per-session consent in
local application tests; a TLS 1.3 proof-of-possession experiment also passes.
Neither path is exposed by the legacy HTTP preview. Production platform key
custody, trusted enrollment, and native pairing approval remain pending. See
[the P0 progress record](docs/superpowers/plans/archive/2026-12-29-OrbiReach-P0-progress.md)
and [the P0-C trust-gate record](docs/superpowers/specs/2026-12-29-OrbiReach-P0-C-trust-gate.md).
Windows now has a local-only identity dialog with explicit creation of a
user-scoped, signing-only, non-exportable CNG P-256 key. Its public SPKI
fingerprint is interoperable with Go; it does not grant or authenticate any
remote session. See [Windows identity ADR and verification](docs/superpowers/specs/2026-12-29-OrbiReach-P0-C-Windows-identity.md).
Identity catalog V2 now preserves legacy device IDs and trust/revocation
timestamps while tagging the public-key algorithm. Migration retains the
original bytes in a backup marker, validates the new primary, and refuses
rollback or ambiguous JSON. See [catalog V2 design and verification](docs/superpowers/specs/2026-12-29-OrbiReach-P0-C-catalog-v2.md).
The local identity UI can explicitly export a standard PKCS#10 request;
Go validates its public signature/identity without treating it as login.
The isolated pairing flow now uses a unique expiring proposal with separate
confirmations and a native confirmation component. See [enrollment and
consent record](docs/superpowers/specs/2026-12-29-OrbiReach-P0-C-enrollment-consent.md).
For historical milestone commands below, old `dist-v0.4.0-dev-xxx` arguments are now accepted as feature hints and converted to today's next dated version; they no longer create output under `desktop`.

Build the separate development preview with
`clients/desktop/build-v0.4.0-dev.ps1` and run
the dated output emitted by the build script under `artifacts/windows/x64/`. Historical builds remain intact in `artifacts/windows/x64/archive/`. Use
`-OutputName dist-v0.4.0-dev-v2` to create a separate V2 preview without
overwriting an existing running development client. Use `-OutputName
dist-v0.4.0-dev-consent` for the subsequent local enrollment/consent preview.

Windows CNG and Go now complete a real mutual TLS 1.2 handshake in an
isolated loopback test, using disposable keys and an in-memory test CA.
The separate TLS identity adapter rejects invalid or unverified states;
the test hands its public identity to the existing consent gate. This is
not a production issuer, live remote authentication endpoint or physical
two-device proof. Run `clients/desktop/test-windows-tls.ps1`; see the [Windows TLS
verification and two-device acceptance card](docs/superpowers/plans/archive/2026-12-30-OrbiReach-P0-C-Windows-mTLS.md).
Use `-OutputName dist-v0.4.0-dev-authlab` for the separate development build.

The isolated authenticated lifecycle now bounds a login by the earliest
verified certificate-chain expiration and a 15-minute hard maximum. Pairing
and session deadlines are clamped to both login leases; heartbeat/rebind,
stale disconnect, and clock rollback tests prevent reuse of old grants.
The Windows loopback lab observes actual TLS peer closure and revokes its
test login. See [the login lifecycle record](docs/superpowers/specs/2026-12-30-OrbiReach-P0-C-login-lifecycle.md).
Use `-OutputName dist-v0.4.0-dev-lease` for the separate preview; this does
not enable production network authentication or remote input.

A restricted, locally composed certificate approval/issuance and admission
ledger now verifies exact certificate fingerprints with one-time approval,
bounded client-auth certificates, and irreversible revocation markers.
The real Windows CNG loopback test exercises approved issuance, authentication
and durable revocation using disposable keys. No production CA key provisioning,
enrollment/revocation endpoint, or remote authentication path is enabled.
See [certificate admission and revocation](docs/superpowers/specs/2026-12-30-OrbiReach-P0-C-certificate-policy.md).
Use `-OutputName dist-v0.4.0-dev-certpolicy` for the separate preview.

The native Windows sidebar now includes a Certificate Center. It explicitly
inspects selected public DER CSR and certificate files using the bundled
`certificate-inspect.exe` helper. It displays both complete fingerprints,
local public-key matching and certificate validity, without trusting, issuing
or installing any certificate. The separate enrollment approval view is
tested separately in that milestone; the local lab below now connects it to an ephemeral issuer. See [native Certificate Center](docs/superpowers/plans/archive/2026-12-30-OrbiReach-P0-C-native-certificate-center.md).
Use `-OutputName dist-v0.4.0-dev-certcenter` and keep the entire directory.

The native viewer/sharing windows now enforce a local fail-closed session
budget: fresh matching signaling snapshots are required within five seconds,
absolute accepted deadlines cannot be extended by later snapshots, and the
embedded media adapter independently releases resources when renewal stops.
The synthetic WebRTC self-test covers controlled loss at both boundaries.
See [session safety and silent-loss verification](docs/superpowers/plans/archive/2026-12-30-OrbiReach-P0-C-session-watchdog.md).
Use `-OutputName dist-v0.4.0-dev-watchdog2`; run `clients/desktop/test-session-safety.ps1`.
Physical-device capture and outages remain unverified.

The Certificate Center now offers an explicit local **enrollment lab**:
a checked CSR starts a one-shot subprocess, a native dialog binds the
approval to both public digests, and an ephemeral CA issues an actual
short-lived certificate only after the approval and ledger validation.
Saving its public DER is a separate action. No production trust root,
private-key file, network endpoint or login permission is created.
See [native local enrollment lab](docs/superpowers/plans/archive/2026-12-30-OrbiReach-P0-C-native-enrollment-lab.md).
Use `-OutputName dist-v0.4.0-dev-enrolllab2` for the separate preview.

The certificate-required application composition now opens a connection
directly from a one-time, independently verified TLS proof and exact
certificate admission, without a legacy bearer registration. Each
connection-scoped operation checks its private reference under the same
state lock. The Windows loopback lab exchanges a fixed encrypted read-only
status request and confirms close/replay denial. No production listener or
client network authentication path is enabled. See [connection-scoped
authorization](docs/superpowers/specs/2026-12-30-OrbiReach-P0-C-connection-gate.md).

## Roadmap

1. Two physical Windows devices on a trusted network, with explicit consent and immediate revocation.
2. Persistent device identity and authenticated sessions.
3. Native mobile viewers, then platform-permitted sharing and control.
4. Validated LAN/VPN/WAN networking and relay infrastructure.
5. Platform releases and reproducible builds.

## License

License selection is pending maintainer approval. No public distribution license is granted by this placeholder. Third-party dependencies retain their own licenses.
