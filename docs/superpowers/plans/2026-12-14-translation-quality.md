# MSTrans Translation Quality Implementation Plan

> **For agentic workers:** Use the platform ownership assignments in this plan. The owner has requested implementation and release; do not introduce another permission gate for reversible development work.

**Goal:** Deliver improved translation, native mention preservation, four-speaker Soniox handling and recoverable Vietnamese typing on iPhone, Android and Windows.

**Architecture:** Retain each native app and its existing streaming pipeline. Improve request settings and narrowly scoped state/transport/editing policies; no second translation model or quality menu. Develop platform changes independently, review together and publish verified native builds.

**Tech Stack:** Swift/UIKit/SwiftUI, Kotlin/Android, C#/.NET 8/WPF, Responses API, Soniox WebSocket API, existing GitHub Actions builds.

**Spec:** `docs/superpowers/specs/2026-12-14-translation-quality-design.md`

## Global Constraints

- Source baseline `90341111ad3e5e801f7cbf3d08633d7ec9770e6e`; retain Android delta `53bf470c9fde2c4b1491d3b34a982a1a82a7c71b`.
- GPT-6 Luna high for text/keyboard; one normal translation request; no new quality menu.
- Native mention object, draft contents, user settings and credentials survive translation/reset.
- Latest Soniox v6/header authentication; correct finalized/provisional state; conservative speaker assignment.
- iPhone 1.19.0, Android 1.9.0, Windows 1.16.0; preserve IDs and signing.
- No live API quality/latency claim without measurements.

## Review Focus

- Multiword Unicode display names: never treat the first word alone as the complete mention.
- Reset or cursor movement while a translation is in flight: stale completion must not overwrite the new draft.
- Delayed host callbacks and empty/truncated editor context: composition must recover without losing Vietnamese accents.
- Four alternating speakers with revised provisional tokens: preserve chronological turns and replace, not append, provisional tails.
- Partial final responses, end-of-stream translation and translation without source timestamps: preserve remaining words and avoid false speaker attribution.

### Task 1: Android

**Files:** `android/core/src/main/kotlin/vn/mocsinh/mstrans/core/Translator.kt`, `Basics.kt`, `telex/Composer.kt`, `conversation/Soniox.kt`, `conversation/ConversationModel.kt`; `android/app/src/main/kotlin/vn/mocsinh/mstrans/keyboard/MSTransKeyboard.kt`; corresponding `android/core/src/test` tests.

**Interfaces:** Keep public translation/composer/conversation APIs unless a small internal request/edit policy is needed. Native InputConnection changes stay in the Android app.

- [ ] Read current implementation and retain Android model-branch fixes.
- [ ] Add regressions exposing observed mention/reset/composition/Soniox failures.
- [ ] Implement text reasoning/prompt, native suffix edit policy, reset cancellation and Soniox changes.
- [ ] Run `android/gradlew :core:test` and app compilation; report actual outcomes.

### Task 2: iPhone

**Files:** `Shared/Config.swift`, `Shared/Translator.swift`, `Keyboard/KeyboardViewController.swift`, `Keyboard/Composer.swift`, `Keyboard/FieldEraser.swift`, `App/Conversation/SonioxTranslation.swift`, related conversation state and Swift test entry points.

**Interfaces:** Preserve existing translation/schema contracts and native textDocumentProxy integration. Keep Mac consumers of shared Swift sources compiling.

- [ ] Read field synchronization, reset, mention and conversation handling to establish causes.
- [ ] Add regression cases in existing typing/field/stream/conversation suites.
- [ ] Implement high-quality text request and safe suffix edits, recoverable composition and Soniox v6/header/stream handling.
- [ ] Run available Swift pure-logic suites; CI builds iPhone and runs keyboard simulator checks.

### Task 3: Windows

**Files:** `windows/src/TransLinguaWindows/AssistantClient.cs`, `TranslationRules.cs`, `MentionText.cs`, `DraftKeys.cs`, `QuickInsertService.cs`, relevant toolbar/focus code, `Conversation/Soniox.cs` and conversation model partials; `windows/tests`.

**Interfaces:** Preserve existing UIA/native edit-around contracts, external system IME, microphone/loopback sources and streaming result API.

- [ ] Audit mention boundaries and input-focus transitions; identify actual faulty state paths.
- [ ] Add regressions for partial display-name matches, reset and four-speaker streamed outputs.
- [ ] Implement Luna high and fidelity prompt, safer native suffix replacement, reset recovery and Soniox transport/state changes.
- [ ] Run `dotnet run --project windows/tests/{core,streaming,conversation}/... -c Release`; Windows CI runs audio suite, self-check and publish.

### Task 4: Integration and release

**Files:** `project.yml`, `android/app/build.gradle.kts`, `windows/src/MSTrans.csproj`, `.github/workflows/{ios,android,windows}.yml`, release notes.

**Interfaces:** Platform agents edit disjoint source trees without committing. Root reviews changes and owns git, workflow and version mutations.

- [ ] Review diffs against the design and actual official API contracts; resolve integration issues.
- [ ] Bump versions and retain signing/access configuration; record compatibility and validation limits.
- [ ] Run development CI at an exact commit. Fix concrete failures and repeat only affected gates.
- [ ] Publish from the verified release branch/commit through existing authenticated GitHub workflow permissions.
- [ ] Verify run SHA, success status, release assets and checksums; deliver installer URLs and accurate test results.
