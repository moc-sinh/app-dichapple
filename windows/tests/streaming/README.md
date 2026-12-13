# Kiểm thử WebSocket Hội thoại Windows

Chạy từ thư mục gốc của repo.

```powershell
dotnet run --project windows/tests/streaming/streaming.csproj
```

Bộ kiểm thử dùng WebSocket giả lập và máy chủ chạy trên loopback. Nó kiểm tra cấu hình ngôn ngữ (kèm bật chữ gốc `gpt-realtime-whisper`, OpenAI chỉ gửi chữ gốc khi bật), mẫu Soniox `stt-rt-v6`, xác thực Bearer ở handshake và từ chối dự phòng xuống v5 đã ngừng hỗ trợ, PCM, phụ đề UTF-8 bị chia thành nhiều frame, giới hạn bộ đệm, xử lý lỗi, hủy khi mở hoặc dừng, và nhận kết quả cuối trước khi đóng WebSocket. Bài kiểm thử loopback trì hoãn xác nhận đóng để bắt lỗi client ngắt kết nối quá sớm. Các bài kiểm thử không dùng API key thật hoặc kết nối tới dịch vụ bên ngoài.

Tài liệu giao thức đã đối chiếu ngày 14/12/2026 (Soniox: `stt-rt-v5` bị bỏ ngày 15/12/2026).

- OpenAI dùng endpoint Realtime Translations, PCM16 mono 24 kHz và `session.update` để bật phụ đề gốc bằng `gpt-realtime-whisper`. Client nhận các đoạn phụ đề và âm thanh cuối cho tới `session.closed`. [Hướng dẫn Realtime Translation](https://developers.openai.com/api/docs/guides/realtime-translation), [sự kiện client](https://developers.openai.com/api/reference/resources/realtime/translation-client-events), [sự kiện server](https://developers.openai.com/api/reference/resources/realtime/translation-server-events).
- Soniox dùng Bearer trên yêu cầu nâng cấp WebSocket, gửi PCM dạng binary và kết thúc bằng frame text rỗng rồi chờ `finished`. Bản Windows dùng `stt-rt-v6`, theo danh sách model hiện hành. [Giao thức WebSocket của Soniox](https://docs.soniox.com/api-reference/stt/websocket-api), [model Soniox](https://docs.soniox.com/stt/models), [keepalive](https://docs.soniox.com/stt/rt/connection-keepalive).
