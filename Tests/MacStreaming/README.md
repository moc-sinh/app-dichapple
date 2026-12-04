# Kiểm thử WebSocket Hội thoại trên Mac

Chạy từ thư mục gốc của repo trên máy có Xcode.

```bash
swiftc -O Shared/Config.swift Shared/SharedStore.swift Shared/History.swift Shared/LanguageDetector.swift \
  Shared/Translator.swift App/Conversation/PCM.swift App/Conversation/SpeechSegmenter.swift \
  App/Conversation/TranscriptFilter.swift App/Conversation/LiveTranslation.swift App/Conversation/SonioxTranslation.swift \
  App/Conversation/SpeechServices.swift App/Conversation/GoogleVoice.swift App/Conversation/ConversationCost.swift \
  App/Conversation/Trade.swift Tests/MacStreaming/main.swift -o /tmp/mstrans-mac-streaming-tests
/tmp/mstrans-mac-streaming-tests
```

Kỳ vọng năm bài đạt với dòng cuối `Mac streaming checks passed (5).` Socket giả lập kiểm tra thứ tự gửi và nhận, xác thực Bearer, nhận phụ đề cuối, hủy phiên cũ, giới hạn hàng đợi khi mạng chậm và dung lượng gửi lại 15 giây âm thanh của Soniox. Bộ thử không kết nối dịch vụ ngoài hoặc dùng API key thật.

- [Sự kiện client OpenAI Realtime Translation](https://developers.openai.com/api/reference/resources/realtime/translation-client-events), [sự kiện server OpenAI](https://developers.openai.com/api/reference/resources/realtime/translation-server-events).
- [Soniox WebSocket API](https://docs.soniox.com/api-reference/stt/websocket-api), [danh sách model Soniox](https://docs.soniox.com/stt/models), [Soniox keepalive](https://docs.soniox.com/stt/rt/connection-keepalive).
- [Giới hạn dữ liệu WebSocket của URLSession](https://developer.apple.com/documentation/foundation/urlsessionwebsockettask/maximummessagesize).
