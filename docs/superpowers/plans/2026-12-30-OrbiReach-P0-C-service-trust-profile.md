# P0-C: configured TLS service identity and route (2026-12-30)

## Normal-client configuration

Device group/settings -> Trusted service configuration separates the actual private IP and port from the operator-configured TLS reference DNS name (or explicitly provisioned IP SAN). Select the independently authenticated CA public DER and verify. Apply is enabled only after a successful handshake for that exact profile. Editing any field or changing the root invalidates the result. The current main window keeps only the public configuration in memory; it is not a logged-in service. The existing temporary preview group does not consume this profile or act as fallback.

## Verification boundary

- Windows native UI owns bounded one-shot service-trust.exe stdin/stdout interaction. No device private key, credential, session or group secret is passed.
- Go identitytls adapter uses standard TLS name and chain checks with one exclusively configured, self-signed, valid CA certificate. TLS >=1.2, no session resumption; explicit leaf serverAuth EKU. Name, issuer or certificate validity mismatch fails closed. Unreachable route is distinct from certificate rejection.
- The preflight accepts only operator-entered numeric private or loopback IP routes; no DNS address discovery, public network path, ambient trust-store import or application payload. The expected DNS name is used for TLS verification, not routing. IP reference identity requires IP SAN.
- This connection performs server-only verification and closes immediately. It is not a reusable authenticated login, and Go's standard certificate verification has no online CRL/OCSP query. A later authenticated client connection must independently revalidate the server on its own transport before any application operation, not rely on this result.
- Schema 2 bundles add service-trust.exe as the fourteenth runtime file. Exact schema 1 manifests remain supported without adding files to archived builds.

## Acceptance for first physical-device trial

Configured service identity | actual address/port | explicit root fingerprint | cert identity match | authenticated status | fresh host approval | real media/stop.

Controlled local tests cover matching DNS name across independent listener ports, name mismatch, DNS certificate vs literal IP, valid literal IP SAN, foreign root, expired leaf, unreachable route and invalid/private-only profiles. Windows UI exercises actual TLS 1.3 matching and mismatching services with no application bytes or client certificates observed at the peer. Two physical devices, production client-auth transport, real media and WAN/VPN acceptance remain unverified.
