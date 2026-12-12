# FluxGet 2.0 — Engineering recovery

Baseline: main at 4d696ca9a49e38b0c4f174e8eff5786d857213b3 (v0.1.31). This recovery branch is not a public release. No existing features, download history, settings, or supported platforms may be removed without explicit approval and a migration plan.

## Work order and exit gates

| Gate | Required work | Acceptance evidence |
| --- | --- | --- |
| 0 Baseline | Inventory existing Windows, browser, cross-platform, VPS, Android and prototype branches; measure current size, startup, whole-process-tree RAM and CPU on Windows | Recorded reproducible measurements and feature compatibility matrix |
| 1 Security | Own only engine processes; authenticated local IPC; exact extension identity; least privilege permissions; scoped credential storage and cleanup; bounded request parser; URL/redirect safety; signed releases and third-party notices | Unrelated processes survive; unauthorized callers denied; Unicode and oversized requests tested; no residual plaintext secrets; signature failure rejected |
| 2 Reliability | Explicit transfer state machine; validated resume; atomic persistent tasks and history; deduplication and ownership handoff; disk-space handling; crash recovery; accurate progress; expired link refresh | Deterministic fixture tests for changed resources, disconnects, retries, pause/resume, Unicode, disk full, 50 GB transfers, and unexpected shutdown |
| 3 Architecture | Benchmark a minimal Rust/Tauri prototype against browser-free WPF and legacy application; choose using evidence; define common engine interface; SQLite migrations; event-driven UI; modular boundaries | A working prototype and recorded tradeoffs; no required Electron runtime or external browser; tested reversible import of legacy data |
| 4 Optimization | Optional media engines, lazy loading, virtualization, no busy polling; incremental updates with verification and rollback | Core installer <=10 MB target (exclude optional engines; disclose prerequisites and full install footprint); entire process tree <=50 MB idle RAM target; <=0.5% idle CPU; <=2 seconds startup; 100,000 records responsive. Targets not yet verified |
| 5 Release | Windows clean-install and upgrade tests; rollback; code signing; extension distribution; legal notice; cross-platform regression checks; independent review | Zero known critical defects; CI green; artifact checksum/signature verified; real Windows smoke tests and beta feedback before any stable release |

## Branch reconciliation

- PR #32: legal notice, review and validate separately; maintain MIT rights.
- PR #31: branding-only work; integrate after checking overlap and behavior.
- PR #25: browser-free WPF prototype; compare against Tauri, not automatically merge.
- PR #10: Android foundation; keep independent until shared-core contracts are stable.
- Preserve cross-platform and VPS functionality; reconcile shared HTTP behavior and resource limits before changing distribution.
- The user's local Windows checkout is not yet verified; no assumption that main represents unpublished work.

## Initial recovery changes

- Windows engine lifecycle: remove process-name-wide termination; manage the owned child only, serialize setup/start/stop, log failures. Port conflicts now fail safely rather than terminate another app; dynamic port allocation and orphan recovery remain open.
- Cross-platform HTTP engine: resume only with a matching strong ETag, final URL and validated range; restart when identity is unknown or changed. This can cost bandwidth on servers without validators, intentionally favoring correctness. Verify shared VPS behavior.
- Regression fixture tests: strong-validator resume, legacy partial restart, changed-ETag restart, source-level guard against process-name termination.
- Existing legal and branding changes are deliberately not merged here.

## Permanent engineering rules

Every behavior change needs a failing regression case where practical, then passing tests and independent review. Do not publish from an unreviewed branch. Do not store tokens/cookies in diagnostics. Avoid broad process termination, new dependencies without justification, duplicate state owners, or silent errors. Measure real performance rather than promise arbitrary numbers. Preserve the stable version until migration and rollback are demonstrated. Never claim a gate is passed without evidence.

## Recovery checkpoint — 2026-12-10

- Previous revision `3481a0dbc1b8962344d1a28c3eef2e4b010abb1d`: all four workflows passed (Windows release assets, download regression, cross-platform preview, VPS checks).
- Windows bridge now decodes exact UTF-8 byte lengths, rejects invalid/truncated bodies, duplicate critical headers, unsupported transfer encoding and excessive payloads (8 MiB body, 32 KiB aggregate headers); socket read/write inactivity timeouts are 10 seconds.
- Browser-origin filtering now allows only the official extension ID and dashboard origins on port 6801. Requests with no Origin remain compatible with native clients; browser-origin filtering is not local-process authentication. A cross-site request without a trusted origin is rejected.
- Added source checks and Windows-only executable helper tests for Unicode, malformed input and origin filtering. Latest full CI and real browser/installer smoke tests still required.
- Remaining security gate: authenticated IPC for native clients, narrower extension permissions, safe cookie lifecycle, absolute request deadlines/concurrency limits, safe URL destinations, update authenticity. Do not claim this gate is complete.

## Security checkpoint — video cookie lifecycle

- Previous revision `2283984d9bb385749da87a407e03d04f47c15ad9` passed all four automated workflows.
- Video downloads and metadata probes use unique per-run cookie files in a current-user ACL-protected directory, rather than persistent installation-folder files or raw cookie values in extractor command lines. Files are removed after process exit and in finally blocks; startup attempts cleanup of recognized legacy files and abandoned directories. Cleanup is best effort, not secure erasure.
- Browser cookie queries use the actual HTTPS destination. Video URL rewrites discard cookies on cross-host changes; flattened cookies are represented without broadening their declared domain to sibling hosts. Actual extractor redirect behavior still needs integration testing.
- Queued/paused/retriable video tasks retain their session information in memory only. Completed/removed tasks release their reference. The extractor still needs a plaintext file while running; this is access restriction and lifecycle control, not encryption. Authenticated video error logs omit raw diagnostics.
- Three added regression tests cover browser scope, source guards and executable Windows cookie-helper behavior. Full current-revision CI and authenticated real-world smoke tests are pending.
- Compatibility trade-off: HTTP authentication cookies and cross-host social-site cookie substitution are no longer handed off by the extension; users may need to initiate downloads from the original authorized HTTPS page.
- Remaining: authenticated IPC, full browser cookie metadata (domain/path/expiry), direct-file engine cookie/redirect safety, encryption or secret-store design where necessary, least-privilege extension permissions, signed releases. Do not mark the security gate complete.

## Extension privilege checkpoint — 2026-12-11

- Revision `67fc9f83a21769c9be61ade5835fb5f27b3d31bc`: cross-platform preview and VPS checks passed; Windows asset build and download regression checks failed on the same obsolete source assertion in smart_updater.test.cjs (it expected the deleted legacy cookie writer). Updated that assertion to require the new BOM-free private cookie helper, fresh paths and cleanup; did not remove the encoding requirement.
- Content scripts, host permissions and web-accessible resources now cover HTTP/HTTPS only rather than all URL schemes. Removed the public inject.js resource; manifest-declared MAIN-world injection is retained. Local file page capture is intentionally not supported by the new scope.
- Settings reads/writes and reload messages require the extension's own popup URL and extension ID. Only the boolean autoIntercept setting can be written by that message. Tests cover unauthorized senders, invalid settings, whitelisted writes and manifest scope.
- Broad HTTP/HTTPS access and existing cookies/downloads/nativeMessaging permissions remain necessary for current automatic interception; per-site optional access requires a separately tested UX redesign. This change does not authenticate the desktop HTTP bridge or fully protect direct-download cookies. Full CI and real browser smoke tests are pending.

## Native handoff checkpoint — 2026-12-12

- Revision `7ce3accc51d8166f74da97ba204d65545a3def06` passed all four workflows (Windows assets, download regression, cross-platform preview, VPS).
- Browser download interception now routes through the native host to a current-Windows-user named pipe. The pipe denies network logons, uses bounded framed UTF-8 messages and read/write timeouts. The old HTTP interception endpoint rejects requests.
- Extension download and probe fallback no longer sends cookie-bearing requests to an unauthenticated TCP listener. Failed native handoff preserves the browser's download; users with broken native messaging must repair it. This is an intentional compatibility tradeoff, and requires mixed-version/upgrade testing.
- Dashboard pending responses exclude raw cookie and header values. The dashboard still exposes necessary task metadata and the other HTTP endpoints remain outside this gate.
- Windows pipe round-trip and malformed-frame tests added, plus updated interception regression coverage. Current-revision CI and real browser integration are pending.
- This is OS account-level isolation, not proof of the exact executable or protection against a malicious process running as the same Windows user. Native host/server identity verification, authenticated dashboard commands, direct-file credentials/redirect safety, release signatures, and real-world update migration remain open. Do not claim the full security gate is complete.

## Candidate checkpoint — 2026-12-12

- [x] Released baseline v0.1.32: main `470f41b5617f197929ee76c09d99be03ce85f9f9`; draft PR #34 reconciles legal PR #32, including bilingual local acknowledgment and installer wording. MIT rights preserved; legal review remains pending.
- [x] Candidate `8dd8c46ef7f635d65f18f08b141f6906d17e7e69`: download regression run 48905367067 passed. Windows run 48905367078 failed at the real updater rehearsal because the unauthenticated GitHub release API returned a rate-limit error. No full Windows pass claimed.
- [x] Revision `1d993db64a45f56dd08330e1376128355d341a47` removes that metadata dependency from the legacy rehearsal by pinning the published v0.1.31 executable SHA-256 (98622600dd3c67556ccf0f05b88dfebbf1f33721abb1002ea0c493bf84c9c6e1), verified against release metadata on 2026-12-12. The real executable download and digest check remain mandatory; no test skipped. This is a CI fixture pin, not production release signing.
- [ ] Verify exact latest candidate CI, including legacy upgrade, rollback, Windows build, cross-platform and VPS checks; real PC smoke test still unavailable.
- [ ] Reconcile branding PR #31; authenticated dashboard, direct-file credentials/redirects, signed updates, persistent queue/history, reliability and migration gates remain open.
- [ ] Benchmark native prototypes and legacy Windows process tree; size, RAM, CPU and startup targets remain unverified.
- [ ] No merge or publication until acceptance gates are met.

## Branding reconciliation checkpoint — 2026-12-12

- [x] Exact candidate `a70a61dc94b2da598ec354221a86b38e05920f08`: download regression 48918792832 and Windows release assets 48918792772 both completed successfully after the legacy fixture fix. Cross-platform/VPS and real-PC smoke evidence for this revision remains outstanding.
- [x] PR #31 palette-only patch reconciled into PR #34 at `6161b0610fe7aa50e3d314d7c80ec16cfd3d03b7`; original 68 added CSS lines retained, no layout or handler replacement. Existing legal acknowledgment retained. Added regression guard at `350dda1ff77490232efff6d0fdd5ae71d77ecf77` for palette-only declarations, light/dark selectors and semantic success/error colors.
- [ ] New candidate CI and actual Windows light/dark visual review; icon, native host branding and performance are not addressed by this CSS patch.
- [ ] Next security milestone: authenticated dashboard commands and direct-file credential/redirect safety. No merge or release; all previous outstanding gates remain.

## Direct metadata redirect checkpoint — 2026-12-12

- [x] Exact branding candidate `b91e9b812c64ac64d3636349098f94b23e72e7e2`: download regression 48925249340 and Windows assets 48925249375 passed. No cross-platform/VPS or real-PC result established for that head.
- [x] Direct metadata HEAD probes now manually follow at most five redirects; caller headers are sent only on the original HTTPS origin, never restored after a host, port or scheme change. Reject non-HTTP(S) and userinfo destinations before sending requests. HTTP-only authenticated metadata may now fall back to filename-only results; this is an intentional security tradeoff.
- [x] Added compiled helper policy cases and source guards at `84fa2159cf195dee6ee19fb776d74b706c4ec960`; execution and live redirect fixture remain pending.
- [ ] Actual aria2 transfers and refresh still need credential/redirect handling, authenticated dashboard commands, and integration tests. This is not full direct-download security or SSRF protection; no release or merge. Real Windows smoke tests remain outstanding.

## Direct handoff validation checkpoint — 2026-12-12

- [x] Exact metadata candidate `df542d9c555c7caf6186d7c0f93901f10aa05884`: download regression 48930478405 and Windows release assets 48930478419 passed. Cross-platform/VPS and real-PC evidence still outstanding.
- [x] Direct aria2 add and refresh entrypoints reject malformed/non-HTTP(S) URLs, embedded userinfo, control characters in URL/cookie/user-agent/referer, and cookies on plaintext HTTP before engine RPC. Public HTTP downloads remain supported. HTTP authenticated downloads and non-HTTP schemes are intentionally rejected by this entrypoint; compatibility review remains required.
- [x] Compiled helper regression cases added at `f440f63fba35b5b59f3c2ea6e637b6bb6d12f6f7`; new candidate execution pending.
- [ ] This is input validation only: aria2 redirect forwarding, stale refresh headers, refresh RPC error handling and authenticated dashboard remain unresolved. Do not claim full credential isolation. No merge/release; real Windows smoke tests pending.

## Refresh acknowledgment checkpoint — 2026-12-12

- [x] Exact direct handoff candidate `4678df662493ccbcd2016429c9897a950b3fc0db`: download regression 48936057774 and Windows assets 48936057775 passed.
- [x] Refresh RPC now uses correlated response IDs, rejects explicit errors and missing results, requires confirmed pause state before changing the URI, verifies one URI was added and checks option/unpause acknowledgments. Requests have bounded inactivity timeouts and no automatic redirects. Failed refresh returns an explicit failure instead of falling through to enqueue a new task. Changes at `8d5d99fafc4a9d2d97497eabae561d247d954336`.
- [x] Eight compiled helper cases added at `b3597d51aa670a3b49f89f03019e069b9a502f36`; latest CI pending.
- [ ] Partial refresh failure may leave the original task paused or its URI changed; no transactional rollback yet. Existing stale headers, actual aria2 redirect forwarding, concurrent refresh ownership and authenticated dashboard remain unresolved. Live engine fixture and real Windows smoke tests pending. No merge or release.

## Framework runtime test checkpoint — 2026-12-12

- [x] Exact candidate `c312bde38f4a59d9274a1ce92efb9dd173288bd0`: download regression 48941515972 passed; Windows assets 48941515970 failed in compiled refresh JSON-RPC tests because PowerShell CoreCLR could not load System.Web.Util.Utf16StringValidator. Subsequent updater and packaging checks were skipped, not passed.
- [x] Revision `73d25d4084cd3ff87d93fa719766e08becd99b22` runs the existing compiled recovery tests in Windows PowerShell Desktop, matching the shipped .NET Framework executable. Child failure propagates; missing host fails closed. No test assertions removed, no production behavior changed.
- [ ] Verify new exact-head Windows CI, including all eight refresh cases and previously skipped updater checks. Real Windows PC smoke tests, transactional refresh rollback, stale credentials, redirect isolation and all remaining gates are still pending. No merge or release.

## Exact-head CI evidence and refresh audit — 2026-12-12

- [x] Candidate `9fb4e71c4be650da4f3dc58606457bed56d92b0c` against main `470f41b5617f197929ee76c09d99be03ce85f9f9`: [download regression](https://github.com/ZaxMil/fast-downloader/actions/runs/48946368311) and [Windows assets](https://github.com/ZaxMil/fast-downloader/actions/runs/48946368277) completed successfully. Windows job step results confirm updater handoff/rollback safety, real updater restart/API identity/companion assets, native confirmation filename/theme, and packaging checks passed. Publication job was skipped. This is CI evidence, not real-PC acceptance.
- [x] Rechecked PR #31 and #32 metadata; both remain open separately, with their reconciled changes already tracked above. PR #34 remains draft and unmerged.
- [ ] Cross-platform and VPS runs were not returned for this exact head. Do not infer their success from older revisions.
- [ ] Source audit of ChangeAriaUri (src/Program.cs): URI mutation precedes option update; an empty replacement header list skips changeOption, potentially retaining old credentials. Failure after mutation has no compensating rollback. Next implementation must verify actual aria2 header replacement/clearing semantics using a local fixture, serialize refresh ownership, snapshot URI/options/state before mutation, and test failed mutation, failed option update, failed unpause and rollback failure. Do not blindly resume a partially modified task or log secrets. No production behavior changed in this checkpoint.
- [ ] Real Windows PC smoke tests, mixed-version upgrade, remaining security/reliability gates and performance measurements remain outstanding. No merge or release.
