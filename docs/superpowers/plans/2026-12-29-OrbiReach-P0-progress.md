# OrbiReach P0 refactoring progress

Date: 2026-12-29 · development branch · v0.4.0-dev
Plan baseline: 62b3613; design documents: 2f9ba32.

## Delivered this iteration

- P0-A: existing Go tests and vet passed before changes; v0.3.2 remains runnable and its build directory/launcher are unchanged.
- P0-B: Go application facade now separates device registration/lists, session use cases, and lifecycle/event cleanup. Domain ViewPolicy owns the view-only state transitions. HTTP depends on a narrow HubService interface. Existing HTTP contract is unchanged.
- New terminal-state regression: pending request, acceptance and SDP events for a closed session are removed before emitting closure; the closed snapshot remains authoritative. This prevents queued obsolete events from being delivered after local termination.
- P0-C foundation only: public DeviceIdentity and TrustRelationship models, versioned IdentitySnapshot, IdentityStore port, IdentityRegistry and bounded single-writer file adapter. Device IDs derive from public metadata and are independent of display names. Tests verify restart persistence, explicit approval/revocation, corrupt/unsupported catalog rejection, distinct simulated profile stores and failed writes. In-process trust is denied after a storage failure until recovery. This is not a device-authentication protocol, a credential store, or permission to start a session.

## Verification

- 13 Go test functions passed, plus go vet.
- HTTP smoke: 17 checks against the new isolated executable.
- Windows client: v0.4.0-dev build succeeded; 8 native WebRTC checks passed using synthetic canvas only. No user screen was captured.
- Existing native UI probe: 8 checks passed (online state, list/search, selection and window layouts). Paint probe: 40 states on the currently available 168 DPI display, 0 uncleared-corner failures. Other DPI displays were not available in this run.
- Existing v0.3.2 client and launch script preserved.
- No public endpoint, automatic discovery, unattended sharing, input capability, external network configuration, or production deployment was added.

## Build and run locally (development preview)

Build with `desktop/build-v0.4.0-dev.ps1` after restoring the same pinned official WebView2 SDK. New output: `desktop/dist-v0.4.0-dev/RemoteLink.exe`; existing UI still carries its v0.3.2 branding because this iteration only changes the backend foundation. The legacy launcher continues to open v0.3.2.

## Remaining P0-C / P1 gates

1. Select and verify a standard authenticated device enrollment design and OS-backed private-key custody. Persist public keys and trust only after verified possession and explicit approval. The new registry is NOT wired to the legacy enrollment, API, or session authorization; the legacy temporary group remains unchanged. Do not treat supplied public bytes as proof.
2. Add verified identity binding, scope separation, and current-session consent via a versioned API, with an independent security review. Private keys, bearer tokens and SessionGrant are not part of the catalog. Confirm persisted revocation before reconnecting; failed durable revocation requires remediation, since a disk failure cannot guarantee the old file changed.
3. Test same Windows profile across restart/update; copy the application distribution to a different clean profile or PC and require new independent enrollment. The current separate-directory test is a storage unit test, not a real device test. Store profile data outside build/release folders. Verify clean archive excludes secrets, pairings, sessions, WebView user data, logs and local traces.
4. Perform an explicit-deny/approve/stop test between two physical endpoints on a trusted private network. Do not conflate successful same-machine synthetic media with physical-device or WAN validation.
5. Start Flutter/Rust migration only after toolchains and the first real end-to-end connection are available; Rust and Flutter were not found on the present Windows PATH.

No third-party source from CrossHost was copied. No root license or GitHub release was created.
