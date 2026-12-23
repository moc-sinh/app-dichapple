using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TransLinguaWindows;
using TransLinguaWindows.Conversation;

// Rendering Hội thoại must never open the real microphone or speakers.
sealed class PreviewAudio : IConversationAudio
{
    public Action<short[]>? OnSamples { get; set; }
    public Action<string>? OnFailure { get; set; }
    public bool CancelsEcho => false;
    public void Start(bool echoCancelling) => throw new ConversationAudioException("Preview does not capture audio.");
    public void SetEchoCancelling(bool on) { }
    public void Stop() { }
    public void OnAudioThread(Action block) => block();
    public void Play(byte[] pcm, Action done) => done();
    public double Backlog => 0;
    public void SetRate(float rate) { }
    public void StopPlayback() { }
    public void PlayAlone(byte[] pcm, Action done) => done();
    public void StopAlone() { }
    public void Dispose() { }
}

// Answers the access window's requests in place of the owner's server (nothing leaves the machine).
sealed class FakeAccessServer : HttpMessageHandler
{
    public string Status = "verify";
    public string? Error;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Error != null ? "{\"ok\":false,\"error\":\"" + Error + "\",\"devices\":1}" : "{\"ok\":true,\"status\":\"" + Status + "\"}", Encoding.UTF8, "application/json") });
}

// Renders MSTrans surfaces with fake text to PNG for visual review. No API, no settings, no chat access.
static class Preview
{
    static System.Windows.Controls.ScrollViewer? FindScroll(DependencyObject d)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is System.Windows.Controls.ScrollViewer s && s.ScrollableHeight > 0) return s;
            var r = FindScroll(c); if (r != null) return r;
        }
        return null;
    }

    static System.Windows.Controls.TextBox? FindText(DependencyObject d)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is System.Windows.Controls.TextBox t) return t;
            var r = FindText(c); if (r != null) return r;
        }
        return null;
    }

    [STAThread]
    static void Main(string[] args)
    {
        string outDir = args.Length > 0 ? args[0] : "preview-out";
        Directory.CreateDirectory(outDir);
        // WPF queues the app's own start (single instance, main window, access) when an App is made: dropped here,
        // so the preview never opens the real app nor ends when MSTrans is already running.
        System.Windows.Threading.DispatcherHookEventHandler skipStartup = (_, posted) =>
        {
            if (Environment.StackTrace.Contains("System.Windows.Application..ctor", StringComparison.Ordinal))
                posted.Operation.Abort();
        };
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Hooks.OperationPosted += skipStartup;
        var app = new App();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Hooks.OperationPosted -= skipStartup;
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        // What the popup floats over: a chat (light, or a dark-mode one), so its see-through sheet is judged as used.
        void Chat(DrawingContext dc, double width, double height, bool dark)
        {
            Brush B(byte r, byte g, byte b) => new SolidColorBrush(Color.FromRgb(r, g, b));
            dc.DrawRectangle(dark ? B(0x1E, 0x1F, 0x22) : Brushes.White, null, new Rect(0, 0, width, height));
            Brush theirs = dark ? B(0x2C, 0x2E, 0x33) : B(0xEE, 0xF0, 0xF3), own = dark ? B(0x1D, 0x4E, 0x89) : B(0xD9, 0xEC, 0xFF), ink = dark ? B(0xE8, 0xE8, 0xE8) : B(0x1B, 0x1B, 0x1B);
            string[] lines =
            {
                "老板，这批榴莲下周三能到凭祥吗？", "价格还是按上次的，每公斤四十二块。",
                "Thứ Tư bên em giao được, nhưng anh giữ giá 40 tệ giúp em nhé.",
                "四十块的话，数量要到两个柜。", "船期确认后我们再安排。", "Để em báo lại sếp rồi chốt với anh trong chiều nay."
            };
            double y = 8;
            for (int i = 0; y < height; i++)
            {
                bool mine = i % 3 == 2;
                var text = new FormattedText(lines[i % lines.Length], System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 13, ink, 1.0) { MaxTextWidth = Math.Min(width * 0.6, 380) };
                double w = text.Width + 22, h = text.Height + 14, x = mine ? width - w - 16 : 16;
                dc.DrawRoundedRectangle(mine ? own : theirs, null, new Rect(x, y, w, h), 12, 12);
                dc.DrawText(text, new Point(x + 11, y + 7));
                y += h + 8;
            }
        }
        void Shot(Window w, string name, bool darkChat = false)
        {
            w.Left = -32000; w.Top = -32000; w.ShowActivated = false;
            w.Show();
            w.UpdateLayout();
            var root = (FrameworkElement)w.Content;
            root.Measure(new Size(w.Width, double.PositiveInfinity));
            root.Arrange(new Rect(new Size(w.Width, root.DesiredSize.Height)));
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(w.Width * 1.5), (int)Math.Ceiling(root.DesiredSize.Height * 1.5), 144, 144, PixelFormats.Pbgra32);
            var bg = new DrawingVisual();
            using (var dc = bg.RenderOpen()) Chat(dc, w.Width, root.DesiredSize.Height, darkChat);
            bmp.Render(bg);
            bmp.Render(root);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(Path.Combine(outDir, name + ".png")); enc.Save(fs);
            w.Hide();
            Console.WriteLine("saved " + name + " " + w.Width + "x" + root.DesiredSize.Height);
        }
        // The popup at a panel width (its window is wider by the shadow's room): one column, or two from 500 on.
        QuickResultWindow Q(double panel = 420)
        {
            var w = new QuickResultWindow(() => { }, () => { }, () => { }, () => { }, () => { }, () => { }) { Width = panel + QuickResultWindow.ShadowMargin * 2 };
            w.ArrangeForWidth(panel);
            return w;
        }
        const string vi = "Anh ơi, bên em gửi lại bảng báo giá đã cập nhật trước 4 giờ chiều nay nhé. Giá FOB giữ nguyên 12,5 USD/kg, đơn tối thiểu 2 container.";
        var q = Q(); q.SetState("vi", "", "Đang dịch với ngữ cảnh hội thoại…", busy: true, canEdit: false, canApply: false, "15 tin ngữ cảnh · tin cậy cao · đọc ngầm", showRetry: false, outgoing: false); Shot(q, "popup-1-loading");
        q = Q(); q.SetState("vi", vi, "Đã sao chép · Ctrl+V để dán", busy: false, canEdit: true, canApply: false, "15 tin ngữ cảnh · tin cậy cao · đọc ngầm", false, false); Shot(q, "popup-2-incoming");
        q = Q(); q.SetState("vi", "", "OpenAI API key không đúng hoặc đã hết hiệu lực.", false, false, false, "", showRetry: true, outgoing: false); q.ShowSettingsAction(); Shot(q, "popup-4-error-key");
        q = Q(); q.SetState("vi", "", "Không kết nối được. Kiểm tra Internet rồi bấm Thử lại.", false, false, false, "15 tin ngữ cảnh · tin cậy cao", showRetry: true, outgoing: false); Shot(q, "popup-6-error-network");
        q = Q(); q.SetState("vi", vi, "Đã sao chép · Ctrl+V để dán", false, true, false, "15 tin ngữ cảnh · tin cậy cao", false, false); q.SetNote("Số trong bản dịch khác bản gốc: 12,5 → 12.5", true); Shot(q, "popup-5-number-warning");
        // The user's own message: the translation and, beside it, the same translation back in Vietnamese.
        const string mine = "Sếp ơi, chiều nay trước 4 giờ bên em gửi anh bảng báo giá đã cập nhật nhé. Giá FOB giữ nguyên 12,5 USD/kg, đơn tối thiểu 2 container.";
        const string zh = "老板，我们今天下午4点前把更新后的报价单发给您。FOB价格保持12.5美元/公斤，最小订单2个集装箱。";
        const string back = "Sếp ơi, trước 4 giờ chiều nay bên em sẽ gửi anh bảng báo giá đã cập nhật. Giá FOB giữ nguyên 12,5 USD/kg, đơn hàng tối thiểu 2 container.";
        q = Q(660); q.SetState("zh-Hans", "", "Đang dịch với ngữ cảnh hội thoại…", busy: true, canEdit: false, canApply: false, "12 tin ngữ cảnh · tin cậy cao", showRetry: false, outgoing: true, expectMeaning: true); q.SetPartial("老板，我们今天下午4点前把更新后的报价单", "Đang dịch với ngữ cảnh hội thoại…"); Shot(q, "popup-3-outgoing-streaming");
        q = Q(660); q.SetState("zh-Hans", zh, "Đã thay bản dịch vào ô chat · chưa gửi", false, true, false, "12 tin ngữ cảnh · tin cậy cao", false, true, true); q.SetMeaningPartial("Sếp ơi, trước 4 giờ chiều nay bên em sẽ gửi anh"); q.ShowUndo(true); q.SetOriginal(mine); Shot(q, "popup-7-back-translation-coming");
        q = Q(660); q.SetState("zh-Hans", zh, "Đã thay bản dịch vào ô chat · chưa gửi", false, true, false, "12 tin ngữ cảnh · tin cậy cao", false, true, true); q.SetMeaning(back, pending: false); q.ShowUndo(true); q.SetOriginal(mine); Shot(q, "popup-8-side-by-side");
        q = Q(660); q.SetState("zh-Hans", zh, "Đã thay bản dịch vào ô chat · chưa gửi", false, true, false, "12 tin ngữ cảnh · tin cậy cao", false, true, true); q.SetMeaning(back, pending: false); q.ShowUndo(true); q.SetOriginal(mine); Shot(q, "popup-12-over-dark-chat", darkChat: true);
        q = Q(660); q.SetState("en", "@Olga Kashparova I'll double-check the quotation and get back to you this afternoon.", "Đã sao chép · bấm Thay vào ô chat để giữ nguyên @tag", false, true, true, "12 tin ngữ cảnh · tin cậy cao", false, true, true); q.SetMeaning("@Olga Kashparova Tôi sẽ kiểm tra lại bảng báo giá và trả lời bạn chiều nay.", pending: false); Shot(q, "popup-9-side-by-side-apply");
        q = Q(660); q.SetState("zh-Hans", zh.Replace("12.5", "15.2"), "Đã dịch · có thể thay trực tiếp vào ô chat hoặc sao chép.", false, true, true, "12 tin ngữ cảnh · tin cậy cao", false, true, true); q.SetMeaning(back.Replace("12,5", "15,2"), pending: false); q.SetNote("Số trong bản dịch khác bản gốc: 12,5 → 15.2", true); Shot(q, "popup-10-side-by-side-warning");
        // A narrow chat window: the back-translation goes under the translation.
        q = Q(400); q.SetState("zh-Hans", zh, "Đã thay bản dịch vào ô chat · chưa gửi", false, true, false, "12 tin ngữ cảnh · tin cậy cao", false, true, true); q.SetMeaning(back, pending: false); q.ShowUndo(true); Shot(q, "popup-11-stacked");
        void ShotWindow(Window w, string name)
        {
            w.Left = -32000; w.Top = -32000; w.ShowActivated = false;
            if (!w.IsVisible)
            {
                // A window that closed itself (the access window once its request is answered) is skipped.
                try { w.Show(); }
                catch (InvalidOperationException) { Console.WriteLine("skipped " + name + " (closed)"); return; }
            }
            w.UpdateLayout();
            var root = (FrameworkElement)w.Content;
            double width = w.ActualWidth - 16, height = w.ActualHeight - 39;
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(width * 1.5), (int)Math.Ceiling(height * 1.5), 144, 144, PixelFormats.Pbgra32);
            var bg = new DrawingVisual();
            using (var dc = bg.RenderOpen()) dc.DrawRectangle((Brush)Application.Current.FindResource("PageBrush"), null, new Rect(0, 0, width, height));
            bmp.Render(bg); bmp.Render(root);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(Path.Combine(outDir, name + ".png"))) enc.Save(fs);
            Console.WriteLine("saved " + name + " " + width + "x" + height);
        }
        void ClickButton(DependencyObject d, string text)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (c is System.Windows.Controls.Button b && (b.Content?.ToString() ?? "").Contains(text)) { b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); return; }
                ClickButton(c, text);
            }
        }
        var settings = new AppSettings();
        var sw = new SettingsWindow(settings, (a, b) => null);
        ShotWindow(sw, "settings-0-connection");
        var connectionScroll = FindScroll(sw);
        if (connectionScroll != null) { connectionScroll.ScrollToBottom(); sw.UpdateLayout(); ShotWindow(sw, "settings-0-conversation-keys"); connectionScroll.ScrollToTop(); }
        ClickButton(sw, "Dịch"); sw.UpdateLayout();
        ShotWindow(sw, "settings-1");
        var sv = FindScroll(sw);
        if (sv != null) { for (int i = 2; i <= 5; i++) { sv.ScrollToVerticalOffset((i - 1) * sv.ViewportHeight * 0.9); sw.UpdateLayout(); ShotWindow(sw, "settings-" + i); } }
        sw.Close();
        // Mở khoá: the invite code (empty, then refused), the request by email, its code, waiting; against the fake server.
        string accessFile = Path.Combine(Path.GetTempPath(), "mstrans-preview-access-" + Guid.NewGuid().ToString("N") + ".json");
        var server = new FakeAccessServer();
        var access = new AccessService(accessFile, "https://script.google.com/macros/s/PREVIEW/exec", null, new HttpClient(server), x => x, x => x);
        var aw = new AccessWindow(access);
        ShotWindow(aw, "access-0-invite");
        var inviteBox = FindText(aw);
        if (inviteBox != null) inviteBox.Text = "Chào Lan, đây là mã mở khoá MSTrans của bạn: MS-7K3P-Q9XD";
        server.Error = "invite_used_up";
        ClickButton(aw, "Mở khoá");
        for (int i = 0; i < 20; i++) { System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background); Thread.Sleep(25); }
        aw.UpdateLayout();
        ShotWindow(aw, "access-0-invite-used-up");
        server.Error = null;
        ClickButton(aw, "Xin quyền bằng email"); aw.UpdateLayout();
        ShotWindow(aw, "access-1-ask");
        aw.Close();
        Task.Run(() => access.RequestAsync("Lan", "lan.muahang@gmail.com", "Windows", "Windows 1.12.0")).GetAwaiter().GetResult();
        aw = new AccessWindow(access);
        ShotWindow(aw, "access-2-code");
        aw.Close();
        server.Status = "pending";
        Task.Run(() => access.VerifyAsync("123456")).GetAwaiter().GetResult();
        aw = new AccessWindow(access);
        ShotWindow(aw, "access-3-waiting");
        aw.Close();
        File.Delete(accessFile);
        // Main window in safe mode: no hotkeys, no tray, no chat-app access.
        // Hội thoại, the main window's third tab, on a model whose sound is silence (never the real microphone).
        using var conversation = new ConversationModel(new AppSettings(), new PreviewAudio(),
            new MeetingStore(Path.Combine(Path.GetTempPath(), "mstrans-preview-meetings-" + Guid.NewGuid().ToString("N"))),
            new ConversationDependencies { HasAccess = () => true });
        var main = new MainWindow(new AppSettings(), _ => { }, (s, r, t) => System.Threading.Tasks.Task.FromResult(new AssistantResult("", "und", Array.Empty<string>())), createTray: false, safeMode: true, createConversation: _ => conversation);
        ShotWindow(main, "main-window");
        void Pump() { for (int i = 0; i < 12; i++) { System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background); Thread.Sleep(30); } }
        ((System.Windows.Controls.Button)LogicalTreeHelper.FindLogicalNode(main, "ConversationTabButton")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Pump();
        ShotWindow(main, "conversation-0-empty");
        var sampleMeeting = new Meeting { Topic = "Báo giá lô hàng tháng 12", Summary = "Đã xác nhận giá FOB 12,5 USD/kg. Bên mua cần kiểm tra lịch tàu trước khi chốt 2 container." };
        sampleMeeting.Lines.Add(new Meeting.Line(sampleMeeting.Started, false, "zh", "这个价格是每公斤12.5美元，最少两柜。船期确认后我们再安排。", "Giá này là 12,5 USD/kg, tối thiểu 2 container. Xác nhận lịch tàu xong thì chúng tôi sắp xếp.", "vi", "1"));
        sampleMeeting.Lines.Add(new Meeting.Line(sampleMeeting.Started + 25000, true, "vi", "Anh gửi giúp em bảng báo giá và lịch tàu trước 4 giờ chiều nay nhé.", "请您今天下午四点前把报价单和船期发给我。", "zh"));
        // Two partners told apart, the second one named by the user: each in their own colour.
        sampleMeeting.Lines[0] = sampleMeeting.Lines[0] with { Speaker = "1" };
        sampleMeeting.Lines.Add(new Meeting.Line(sampleMeeting.Started + 41000, false, "zh", "四十块的话，数量要到两个柜。", "Nếu 40 tệ thì số lượng phải đủ hai container.", "vi", "2"));
        sampleMeeting.SpeakerNames = new System.Collections.Generic.Dictionary<string, string> { ["2"] = "Chị Lý" };
        conversation.OpenMeeting(sampleMeeting);
        Pump();
        ShotWindow(main, "conversation-1-meeting");
        // Naming a voice: the form that opens beside its name (a popup of its own, shown here on the page).
        {
            ConversationView? Find(DependencyObject d)
            {
                if (d is ConversationView view) return view;
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) { var found = Find(VisualTreeHelper.GetChild(d, i)); if (found != null) return found; }
                return null;
            }
            var build = typeof(ConversationView).GetMethod("BuildNameForm", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (Find(main) is { } view && build != null)
            {
                var form = (System.Windows.Controls.Border)build.Invoke(view, new object?[] { "1", null, new[] { "Chị Lý" }, new Action<string>(_ => { }) })!;
                var host = new Window
                {
                    Width = 346, SizeToContent = SizeToContent.Height,
                    Background = (Brush)app.FindResource("PageBrush"), Content = new System.Windows.Controls.Border { Padding = new Thickness(18), Child = form }
                };
                ShotWindow(host, "conversation-name-a-voice");
                host.Close();
            }
            else Console.WriteLine("skipped conversation-name-a-voice (view not found)");
        }
        // The two menus, opened: what moved off the screen is still one click away.
        System.Windows.Controls.ContextMenu? OpenMenu(DependencyObject d)
        {
            if (d is System.Windows.Controls.ContextMenu menu && menu.IsOpen) return menu;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) { var found = OpenMenu(VisualTreeHelper.GetChild(d, i)); if (found != null) return found; }
            return null;
        }
        void ShotMenu(string button, string name)
        {
            ClickButton(main, button);
            Pump();
            foreach (PresentationSource source in PresentationSource.CurrentSources)
            {
                if (source.RootVisual is not FrameworkElement root || root is Window || OpenMenu(root) is not { } menu) continue;
                double width = root.ActualWidth, height = root.ActualHeight;
                var bmp = new RenderTargetBitmap((int)Math.Ceiling(width * 1.5), (int)Math.Ceiling(height * 1.5), 144, 144, PixelFormats.Pbgra32);
                bmp.Render(root);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
                using (var fs = File.Create(Path.Combine(outDir, name + ".png"))) enc.Save(fs);
                Console.WriteLine("saved " + name + " " + width + "x" + height);
                menu.IsOpen = false;
                Pump();
                return;
            }
            Console.WriteLine("skipped " + name + " (no menu open)");
        }
        ShotMenu("Cuộc họp  ▾", "conversation-menu-meeting");
        ShotMenu("Tuỳ chọn  ▾", "conversation-menu-options");
        // Made larger by hand (or maximised): the transcript takes the room.
        main.Width = 1000; main.Height = 760; main.UpdateLayout(); Pump();
        ShotWindow(main, "conversation-2-wide");
        main.Width = 470; main.Height = 680; main.UpdateLayout();
        // The others heard from the computer's own sound (a call, a video): the state and the hints say so.
        conversation.SetOptions(conversation.Snapshot.Options with { Source = ConversationSource.Computer });
        Pump();
        ShotWindow(main, "conversation-3-computer-sound");
        conversation.NewMeeting();
        Pump();
        ShotWindow(main, "conversation-4-computer-sound-empty");
        conversation.SetOptions(conversation.Snapshot.Options with { Source = ConversationSource.Microphone });
        ((System.Windows.Controls.Button)LogicalTreeHelper.FindLogicalNode(main, "WriteTabButton")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Pump();
        ShotWindow(main, "main-window-write");
        // Soạn tin đi with its result: the back-translation under the translation in the small window, beside it in
        // the larger one; the two boxes take the height a tall window has to spare.
        T Named<T>(string name) where T : class => (T)(object)LogicalTreeHelper.FindLogicalNode(main, name);
        void ShowMeaning(string? text) => typeof(MainWindow).GetMethod("ShowMeaning", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(main, new object?[] { text });
        Named<System.Windows.Controls.TextBox>("InputBox").Text = "Sếp ơi, chiều nay trước 4 giờ bên em gửi anh bảng báo giá đã cập nhật nhé. Giá FOB giữ nguyên 12,5 USD/kg, đơn tối thiểu 2 container.";
        Named<System.Windows.Controls.TextBox>("ResultBox").Text = "老板，我们今天下午4点前把更新后的报价单发给您。FOB价格保持12.5美元/公斤，最小订单2个集装箱。";
        Named<System.Windows.Controls.TextBlock>("ResultLabel").Text = "Bản dịch · Tiếng Trung (Giản thể)";
        Named<System.Windows.Controls.TextBlock>("DetectedText").Text = "Nguồn: Tiếng Việt";
        ShowMeaning("Sếp ơi, trước 4 giờ chiều nay bên em sẽ gửi anh bảng báo giá đã cập nhật. Giá FOB giữ nguyên 12,5 USD/kg, đơn hàng tối thiểu 2 container.");
        main.UpdateLayout(); Pump();
        ShotWindow(main, "main-window-write-result");
        main.Width = 450; main.Height = 500; main.UpdateLayout(); Pump();
        ShotWindow(main, "main-window-write-result-smallest");
        ClickButton(main, "Mở rộng");
        main.Width = 760; main.Height = 720; main.UpdateLayout(); Pump();
        ShotWindow(main, "main-window-wide-result");
        ShowMeaning(null);
        main.UpdateLayout(); Pump();
        ShotWindow(main, "main-window-wide");
        app.Shutdown();
    }
}
