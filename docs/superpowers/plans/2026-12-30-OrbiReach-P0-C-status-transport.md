# P0-C: connection lifecycle status transport (2026-12-30)

## Scope

The trusted adapter now owns the accepted TCP connection, performs the TLS handshake, derives a single verified proof, awaits client readiness, binds a status-only application lease, and closes that exact lease on every exit. The fixed byte exchange returns only status acknowledgement; no identity, token, device list, event, pairing, media, or input command is exposed. Both endpoints must be loopback addresses. No new service listener or production endpoint is started.

## Layer boundaries

- ports: narrow StatusConnection and StatusConnectionBinder interfaces.
- application: certificate-required admission; no sharing capability; each Check re-evaluates the certificate ledger, login lifetime, clock guard and exact handle under the service lock without consuming user-session events.
- identitytls: explicitly provided issuer roots, mutual TLS 1.2/1.3, no resumption, one proof per handshake, bounded protocol (C/O readiness, Q/P status), five-second maximum idle and handshake budgets, absolute 15-minute transport ceiling and certificate expiry, cancellation closes underlying socket.
- Existing Windows CNG native integration invokes the new adapter for its admitted certificate case, using disposable keys and ephemeral CA. The existing lab-only server pin callback is not a production trust mechanism; no trust store changes.

## Acceptance

Real concurrent TCP loopback using two distinct issued certificates; duplicate live identity and CA-signed but unadmitted certificate are refused; independent status and close; wrong readiness/unknown op; cancellation before admission and after login; idle timeout; persistent revocation denies next check; no legacy bearer emitted or event queue drained. Native CNG probe validates status over TLS 1.2 and exact lease retirement on EOF, then durable certificate revocation.

## Remaining

The executable's existing preview signaling path is unchanged. This is reusable local status transport, not complete authenticated client signaling or physical two-device validation. Production server trust distribution, native client connection flow, explicit pairing/session consent integration, and LAN/WAN/mobile validation remain separate milestones.
