# Security & anti-tamper notes

Honest baseline: any program running on a user's machine can eventually be
reverse engineered. The goal here is to raise the cost far beyond the value:

1. **Native core in Rust** — sensitive operations (secure deletion, file
   hashing, integrity) live in a compiled, stripped, LTO-optimized DLL
   instead of easily decompiled IL.
2. **Release hardening** — deterministic builds, no debug symbols in
   Release, single-file self-contained publish.
3. **No embedded secrets** — no API keys, tokens or license logic that
   matters lives in the client. Anything paid/licensed must be verified
   server-side.
4. **No shell injection surface** — system tools run directly from an
   allow-list with fixed argument lists; user input is validated
   (hostnames, ports, numbers) and never concatenated into commands.
5. **Least privilege** — admin rights are requested only by the tools that
   need them, and the app says so instead of failing silently.
6. **Destructive-action guardrails** — confirmation prompts, cleanup
   path allow-list with canonicalization, reparse points never followed,
   protected system processes cannot be killed.

## Updates

Releases ship a `SHA256SUMS` file next to the zip. When it is present,
the app checks the downloaded zip against it before extracting and
refuses the update on any mismatch. That catches corrupted or swapped
downloads, but it is not a signature: someone who controls the release
could replace both files. Signing the checksum file is the next step
and needs a private key held by the maintainer (offline or as a
protected CI secret); until that key exists, treat the checksum as an
integrity check, not proof of who published the release.

## Planned, not implemented

- Code signing with a real certificate (removes SmartScreen warnings and
  proves publisher identity).
- IL obfuscation step in the release pipeline for the managed layer.
- Signed update manifests (Ed25519): the app verifies the signature with
  an embedded public key before applying any update; the private key
  stays offline.
- Self-integrity check: verify the native core's hash against a signed
  manifest at startup.

## Release policy

Releases accumulate sequentially: every new version is published as its
own tag/release and previous releases are kept, never deleted or
rewritten. - Updates ship when they are ready and tested, not on a fixed date.
