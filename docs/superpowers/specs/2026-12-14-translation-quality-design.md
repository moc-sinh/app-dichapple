# MSTrans translation, conversation and typing upgrade

## Intent and authorization

The owner requested implementation, installable builds and GitHub releases for iPhone, Android and Windows on 14 December 2026. The preceding discussion selected a lightweight, single-request translation design using GPT-6 Luna with `reasoning.effort: high`; no new quality-mode menu or extra evaluator call is required. This document records implementation choices, not an additional approval request.

## Source baseline

All current products are in `moc-sinh/app-dichapple`. Use `claude/desktop-hoithoai` at `90341111ad3e5e801f7cbf3d08633d7ec9770e6e`, which includes iPhone 1.18.0, Android 1.8.0 and Windows 1.15.0. Incorporate the Android-only fixes on `claude/android-soniox-v6-whisper` (`53bf470c9fde2c4b1491d3b34a982a1a82a7c71b`). The default branch and separate `mstrans-windows` repository are older; do not overwrite recent product work with them. Work in an isolated development branch.

## Goals and constraints

- Improve keyboard/text fidelity: preserve intent, speaker, negation, uncertainty, commitments, quantities and register. Use context only to resolve justified references, never invent absent facts.
- Use Luna `high` for keyboard/text requests. Preserve other provider choices and the low-latency speech paths. Keep supported structured streaming and cancellation. Allow enough output budget for reasoning plus the final translation; incomplete responses must never be inserted as complete results.
- Keep native chat mentions intact. A mention is an attributed object in many editors, not merely its visible `@name` string. Preserve the existing leading mention span and edit only the translatable suffix whenever the platform supplies a reliable boundary. For unsupported/ambiguous ranges, avoid destructive whole-field replacement and provide the existing safe copy/manual-insert route. Protect literal mention spelling in translation as a separate concern.
- Improve the existing Soniox pipeline for four turn-taking speakers, especially English/Chinese/Vietnamese, without an extra LLM stage. Use `stt-rt-v6`, authenticate with a WebSocket Authorization header, maintain truthful sample-rate/channel metadata, and keep relevant existing terminology context.
- Continuous multi-speaker meetings use diarization without aggressive endpointing. Render provisional text quickly, replace provisional tails, and keep finalized text stable. Handle delayed translations conservatively; never silently assign a different speaker's speech. Preserve order and session-local anonymous speaker labels.
- Preserve supported individual dictation/two-way modes. Mixed-language listening must not restrict recognition to a single pair. On explicit stop, drain queued audio and send an empty text frame, then accept the final server response before closing.
- Reset must recover input state, cancel stale translations and allow Vietnamese typing without deleting the draft, credentials, history or user settings. Investigate cursor/proxy/composition desynchronization and fix identifiable causes.
- Preserve package identifiers, signing identities, access controls, and existing unrelated features. Do not add frameworks or change authentication/business authorization to make builds easier.
- Version targets: iPhone 1.19.0, Android 1.9.0, Windows 1.16.0. Reuse the existing Android signing configuration and Windows portable self-contained distribution. iPhone IPA remains suitable for the existing re-signing installation process unless configured production signing succeeds.

## Approaches considered

1. Prompt-only changes are small but cannot preserve rich mention attachments or fix input/stream state bugs.
2. Multiple translation/evaluation calls can add quality control but conflict with the owner's lightweight, one-call preference and introduce more latency.
3. Selected: improve the existing request settings, prompts and native editing/stream handling, backed by targeted regression tests. Keep runtime architecture and familiar controls.

## Work boundaries

- iPhone: `Shared`, `Keyboard`, `App`, Swift tests. Shared Swift code must remain compatible with the existing Mac consumers even though no Mac feature update was requested.
- Android: `android/core`, Android keyboard/audio/UI, Kotlin tests. Preserve the additional Android branch's model fixes.
- Windows: `windows/src`, existing platform-neutral and Windows-specific tests. Preserve microphone and loopback support. Windows relies on the system Vietnamese IME; recover focus/composition state rather than inventing a competing IME.
- Integration: release versions, source documentation, existing CI and release packaging, exact-commit validation and artifact verification.

## Validation and delivery

Run meaningful current tests plus regressions for multiword/Unicode mentions, stale translation results after reset, Vietnamese typing after external field edits, four-speaker turn changes, provisional replacements, delayed translations and graceful shutdown. Build the APK, iPhone app/keyboard and Windows executable on their supported toolchains. Publish only artifacts from the verified release commit, with SHA-256 checksums and explicit installation instructions.

Synthetic tests validate application behavior. They do not establish live API latency, translation quality or accurate separation of simultaneous overlapping voices. Report any unavailable paid-API/device validation plainly instead of claiming measured improvements.

## Official references checked

- OpenAI Luna model: https://developers.openai.com/api/docs/models/gpt-6-luna
- OpenAI reasoning: https://developers.openai.com/api/docs/guides/reasoning
- Soniox current models: https://docs.soniox.com/stt/models
- Soniox speaker diarization: https://docs.soniox.com/stt/concepts/speaker-diarization
- Soniox WebSocket API: https://docs.soniox.com/api-reference/stt/websocket-api
- Soniox authentication migration: https://docs.soniox.com/authentication/migrate-websocket-authentication
- Soniox realtime translation: https://docs.soniox.com/translation/stt-translation/rt-translation
