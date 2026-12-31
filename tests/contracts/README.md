# Directory contract v1

UTF-8 TSV, no runtime dependency. The literal ~ represents an empty field and avoids invisible trailing tabs. All IDs, fingerprints and SDP prefixes are synthetic. These fixtures exercise validation only, never actual signaling.

- device: kind, case, expected, code. All four implementations must apply exact ASCII digit rules without display normalization.
- command: kind, case, wire expected, desktop queue expected, Android factory expected, op, peer, fingerprint, proposal, session, kind, sdp. 1 = accept, 0 = deny. Android '-' is N/A (cannot express command or extra fields through its public pairing factories); intentionally no viewing/control capability.
- SDP `@ascii:N` / `@han:N` expands to `v=0` plus N copies of ASCII x / 中. This checks UTF-8 byte caps, not real SDP.
- 16 device rows, 38 command rows; 13 Android factory rows and 25 N/A.

Rust covers both wire and queue; Go wire; C# queue; Java actual directory snapshot and factory serialization. Read each fixture directly and assert total row counts. Run the root `scripts/test-shared-contract.ps1` using an installed Java home and the pinned Android JSON jar; optionally include the pinned Conscrypt jar.

## Session lease contract v1
`session-lease-v1.tsv` contains 33 synthetic scenarios and 101 ordered steps. Each row supplies an action, wall/monotonic offsets, original request start, optional snapshot and absolute expiry, expected accepted state, usable milliseconds, first failure reason and observe result. The '-' marker denotes not applicable or no failure. Rust and C# independently read the same fixture; the current C# probe executes the Rust budget and observation ABIs. Run `scripts/test-session-contract.ps1` (optionally `-OutputName <Windows build label>` to test a verified packaged DLL). No actual device or network is involved.
