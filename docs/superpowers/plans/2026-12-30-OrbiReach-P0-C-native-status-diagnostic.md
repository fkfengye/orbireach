# P0-C Windows native authentication diagnostic (2026-12-30)

## User-visible entry

Windows client sidebar: 认证自检. It starts only after the operator explicitly checks consent and clicks Start. It verifies a temporary CNG P-256 identity, mutual TLS 1.2, the authenticated status byte and the server's exact-connection retirement receipt. It reports success only after the helper exits and the temporary CNG key is confirmed deleted. Cancellation clears any previous success and cannot grant access.

## Boundaries and layers

- Native WinForms dialog: consent, progress, cancellation, final result. All final control updates are marshalled to the UI thread.
- Native LocalStatusDiagnostic: owns a random-name temporary CNG key and the fixed bundled enrollment-lab.exe process. Connection address is fixed IPv4 loopback. It never reads or creates the real application identity or changes Windows trust.
- Go enrollment-lab --status-diagnostic: one strict stdin message then EOF, one ephemeral CA, one admitted disposable certificate, one short-lived loopback listener, one accepted TLS connection. The existing enrollment and status-connection use cases are reused, no new media/remote-operation endpoint.
- Reply requires readiness, authenticated status and lease retirement. A handshake-only connection, malformed readiness, cancellation or failure cannot emit success.
- Lab server certificate is delivered via the owned process pipe and pinned only for this disposable diagnostic; do not reuse the callback for production server trust.
- Normal completion deletes temporary public catalog metadata; a forcibly interrupted process can leave public-only temp metadata. No production CA private key file or system trust-store modification.

## Acceptance

Real Go TLS diagnostic tests include success, no status and wrong readiness. Native UI probe checks explicit consent, Windows CNG actual TLS, verified close receipt, cancellation and missing helper. The main sidebar opens the consent-gated dialog. The existing native media preview remains unchanged.

## Remaining

This is a real native diagnostic of the authentication stack, not production remote login, pairing, physical-device media, WAN traversal or mobile support. Normal authenticated client transport and approved remote viewing remain separate integration work.
