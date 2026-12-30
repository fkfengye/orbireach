# P0-C: authenticated status on the same trusted TLS connection (2026-12-30)

## Change

The existing Windows authentication self-check now uses the same standard Go TLS trust model as the service configuration, rather than the earlier SslStream laboratory server-leaf pin. No new UI or remote endpoint. The one-shot loopback client validates the operator-defined service identity and CA using standard TLS 1.3. TLS authenticates the server certificate, transcript signature and Finished before certificate selection. The client's private key is opened only at that point, not during preflight, and is closed before any status application bytes are sent.

- identitytls.AuthenticateLoopbackStatus uses the explicit ServiceTrustProfile, strict public P-256 client certificate, one-shot signer factory, standard name/chain verification, TLS 1.3 only, no resumption, no legacy fallback. The fixed readiness and status response must both be received; it owns and closes the same connection.
- windowscng.OpenDisposableStatusSigner adapts the Windows Software Key Storage Provider through NCryptOpenKey, NCryptGetProperty, NCryptExportKey (public ECC blob only) and NCryptSignHash. Existing user-scope non-exportable signing-only P-256 keys, exact public certificate key match, SHA-256 ECDSA signature verified against public key, one sign per handle. Only the disposable diagnostic key namespace is accepted; the real application key is not opened.
- The native UI creates its temporary key after explicit consent, receives a public client certificate and separate temporary service CA through the owned enrollment-lab helper, invokes service-trust.exe --authenticated-status-diagnostic with that exact profile, and verifies both the client status receipt and server-side lease retirement. The temporary key is deleted after both helper processes have finished. No system trust installation, exported private material, or new network listener outside loopback.
- The service trust preflight still does not authorize later connections; the new adapter independently verifies on the connection that carries the credential. Production CA revocation checks, secure production identity enrollment and real-device connection orchestration are not complete. Earlier SslStream TLS 1.2 probes remain test-only and are not the new authenticated client.

## Acceptance

Matching configured service and admitted certificate: one signer opening, one signature, exact server status admission and close. Wrong name or root: zero signer opens and zero signatures. Key mismatch: no signature. Unadmitted certificate: no status grant. TLS 1.2 downgrade and server not requesting a client certificate: no signer or status operation. Non-loopback routes and non-disposable key names denied. Windows native self-check performs actual TLS 1.3 using disposable non-exportable CNG identity, status and exact server close receipt; cancellation and failure never display success.

Physical LAN acceptance remains pending: configured name | actual route | issuer and certificate match | established authenticated status | fresh host approval | real media/stop. No physical-device or Android/WAN capability is claimed by the loopback validation.

## References

- Microsoft NCryptOpenKey: https://learn.microsoft.com/en-us/windows/win32/api/ncrypt/nf-ncrypt-ncryptopenkey
- Microsoft CNG key storage properties: https://learn.microsoft.com/en-us/windows/win32/seccng/key-storage-property-identifiers
- Microsoft NCryptSignHash: https://learn.microsoft.com/en-us/windows/win32/api/ncrypt/nf-ncrypt-ncryptsignhash
- Microsoft NCryptExportKey: https://learn.microsoft.com/en-us/windows/desktop/api/ncrypt/nf-ncrypt-ncryptexportkey

Go installed TLS implementation: handshake_client_tls13.go verifies server Finished before sending client certificate. Integration tests enforce this ordering for the supported toolchain.
