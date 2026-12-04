# Mac continuation — 05/12/2026

User expanded scope: finish macOS build too and optimize both desktop apps. Continue same D worktree/new codex branch. Windows build7 already green/ZIP SHA verified; do not alter other worktrees or release publicly.

## Execution
- Protocol task: App/Conversation/LiveTranslation.swift,SonioxTranslation.swift,Tests/MacStreaming; actual service contracts, serialized bounded sends, safe cancellation and graceful close.
- Access task: Shared/Access.swift,MacAccessView,TestsAccess,MacSelfCheck; invite code parity keeping email fallback and preventing stale replies replacing redemption.
- Lifecycle task: SharedConversationModel/MacConversationWindow/newConversationChecks; close during permission, revoke late-callback invalidation, graceful session tail retention; no actual microphone tests.
- Root: MeetingStore errors + disk tests, AppDelegate teardown/title, CI integration, performance benchmarks, dual architecture package/screens/review/evidence.

## Constraints and decisions
- Shared Swift changes must compile and regress on iPhone too, without new phone UI or TestFlight publication.
- macOS12+ supports text translation; conversation requires14+. Universal arm64+x86_64, ad-hoc signature checked; Developer ID notarization requires owner's signing setup.
- Run offline tests and previews on hosted Mac: current Windows environment has no Swift/AppKit toolchain. Never describe static inspection as executed test.
- Performance work is bounded queues and avoiding redundant/unsafe work, with loopback/benchmark evidence; no promise of perfect AI output or unmeasured real-world latency.
- No changes to owner's live Google server, no paid API calls. True mic/speaker/chat apps need physical acceptance.

## Progress
- Windows0cf1a39: core109/streaming13/model12/audioWPF/selfcheck25 PASS; remoteconfigured EXE verified by CI; ZIP checksum matched after download. Local downloadedEXE execution blocked by automatic review, no specific reason provided.

- Windows followup6049311: ambiguous Soniox assignments now require explicit retry, overlong live PCM never silently clipped; all4Release suites freshgreen (core109, streaming13, model14, audio/WPF), CI Windows8 PASS.
- SharedMac invitation, bounded serialized transport, disk error notification and offline benchmark added in3429b7f. Native Mac6/iOS99 tests launched, followup lifecycle fixes add generation/access checks and end-of-session retention.
- New cancellation/permission checks are fake-only and run inside Mac self-check, with isolated defaults. Owner's real Apps Script and provider keys remain untouched.

- Native build6 evidence: universal x86_64+arm64, ad-hoc verification, access built in, selfcheck54/54, Conversation252, Access116, Stream1320, transport5 allPASS. Offline180s audio processed0.074s,20k packets0.204s. No API/device-latency claim.
- Final followup: permission generation, hard access abort, live tail/save fixture, guarded synthetic copy/paste, saved-summary cancellation and compare-with-original snapshot before disk update. Production text window cancels on edits/close/revocation. Phone conversation caller only receives same access guard/hardabort wiring (no new phone UI).
