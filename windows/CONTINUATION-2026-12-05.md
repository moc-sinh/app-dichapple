# MSTrans Windows Hội thoại — continuation 05/12/2026

Authority: windows/CHECKPOINT.md at 15bf8c8; existing Android conversation and macOS ConversationWindow behavior. Windows first. No mobile changes, public release, production server writes, or automatic listening.

## Tasks
1. Streaming protocols: port LiveSession and Soniox to C#, cancellation-safe websocket adapters, fragmented text handling, bounded buffers, protocol parsing tests. Own Conversation/LiveSession.cs, Soniox.cs, StreamingSpeech.cs, tests/streaming new project.
2. Conversation model: accurate recognition -> translation, live/Soniox orchestration, turn-taking, cancellation/access loss, filtering/echo, bounded queue, meeting save/load, summary/cost. Own Conversation/ConversationModel.cs, ConversationTranslation.cs, ConversationAudio.cs (interface only), AppSettings.cs, tests/conversation new project. Provide UI contract promptly. Tests with fake audio/services, no paid API calls.
3. Windows UI/audio: winmm microphone/playback and Windows SAPI; quiet-luxury ConversationWindow, press/hold/tap and Space, listen/new/copy/export/saved/summary/large text, key settings. Own WindowsConversationAudio.cs, ConversationWindow.cs, SettingsWindow.cs, MainWindow.cs. No edits to core model/settings; coordinate interfaces.
4. Root integration: core regressions, RuntimeSelfCheck and workflow count, preview, docs/checkpoint, package self-contained EXE ZIP+SHA on D. Read-only inspect access build configuration, never expose keys. Final independent review before packaging. Retain local branch for user; no merge/publication.

## Shared interfaces and preflight
| Tasks | Interface | Ruling |
| 1/2 | IStreamingSpeech session events and Start/Send/Stop | Define shared interface before models wire it; agent 1 announces signature. |
| 2/3 | ConversationModel and IConversationAudio | Agent 2 announces signature promptly; audio interface stays platform-free for tests. |
| 2/3 | AppSettings fields | Agent 2 owns settings, agent 3 consumes names. |
| 3/4 | WPF preview/window | Root consumes public constructor and sample model hook only with fake data. |
| 1 | Protocol tests | Separate project avoids editing shared Program.cs. |
| 2 | Model tests | Separate project avoids editing shared Program.cs. |
| 3 | Native devices | Never open actual microphone except explicit user action; preview uses fake audio. |
| 4 | Packaging | Build and self-check in isolated test data; no real settings mutation. |

Ruling: use a new D:/Claude/worktrees/mstrans-windows-conversation worktree at 15bf8c8; checkpoint worktree stays intact. Cost if wrong: user must use linked new source path.
Ruling: existing checkpoint has no detailed Windows implementation spec; use the existing mobile model/Mac UI as provisional behavior reference, preserving Windows design. Cost if wrong: further UX adjustments after user testing.

## Progress
- Initial checkout clean at 15bf8c8059428f87a6b1f861bc40de3ca75e6916; original branch has no remote branch. PR #4 remains draft on separate branch.

- Root existing-core regression: 105/105 PASS (includes 15 new conversation-parts checks); server mock:126 PASS.
- RED->GREEN: oversized WAV data length overflow fixed; malformed meeting ids now cannot escape Meetings folder via save/delete, invalid saved ids ignored.
- CI now runs core, streaming, conversation, audio; self-check expanded to25 with PCM, segmentation, filtering, meeting round-trip, language support and Google voice request shape. All runtime checks remain offline and device-free.

- Root runtime self-check caught startup VAD swallowing speech present immediately on capture. Added RED regression (105 pass/1fail), fixed initial floor learning and freezing upward floor during speech; core now106/106.
- Ruling: stream separate speech turns and queue output after each turn (no native acoustic echo cancellation); live captions arrive during speech but output isn't simultaneous duplex. Cost if wrong: user needing continuous duplex must wait for AEC work.
- Ruling: Soniox labels are scoped per capture turn, not persistent identities; do not infer participant identity across provider reconnections. Cost if wrong: real meeting needs manual participant attribution.
- Ruling: keep baseline cost numbers and explain unverified extra source-caption/Google costs; no invented exact provider bill. Source: https://developers.openai.com/api/docs/guides/voice-latency-cost and https://developers.openai.com/api/docs/pricing inspected05/12/2026. Cost if wrong: displayed estimate may understate bill; compare provider billing.

- Final offline matrix: core109/109, streaming13/13, conversation12/12; WPF/audio contract suite green. Preview23 PNG rendered; visual review of conversation+settings passed.
- Independent review findings fixed: unsupported outgoing PTT microphone start, STT retry affordance, incomplete streaming translation actions, source-order playback, per-turn Soniox identity, local disk errors, cold-start speech and stationary noise. Each behavioral fix covered by regression.
- Local publish limitation: SDK8.0.428 installed but runtime8.0.34/crossgen NuGet packages not available from configured feed (NU1102); plain WPF build works. Canonical hosted workflow will determine distributable build; no runtime downgrade committed.
