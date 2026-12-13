using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using TransLinguaWindows;
using TransLinguaWindows.Conversation;

internal static class WindowChecks
{
    public static void Run()
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                Environment.SetEnvironmentVariable("MSTRANS_TEST_MODE", "1");
                // WPF queues the app's own start (single instance, main window, access) when an App is made:
                // dropped here, so the checks never open the real app nor end when MSTrans is already running.
                DispatcherHookEventHandler skipStartup = (_, posted) =>
                {
                    if (Environment.StackTrace.Contains("System.Windows.Application..ctor", StringComparison.Ordinal))
                        posted.Operation.Abort();
                };
                Dispatcher.CurrentDispatcher.Hooks.OperationPosted += skipStartup;
                var app = new App();
                Dispatcher.CurrentDispatcher.Hooks.OperationPosted -= skipStartup;
                app.InitializeComponent();
                // Windows are closed and opened here one after another: the test ends the app itself.
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                CheckCredentials();
                CheckConversation();
                app.Shutdown();
            }
            catch (Exception error)
            {
                failure = ExceptionDispatchInfo.Capture(error);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }

    private static void CheckConversation()
    {
        using var audio = new FakeAudio();
        bool access = true;
        int transcriptions = 0;
        var store = new MeetingStore(Path.Combine(AppDataPaths.RootDirectory, Guid.NewGuid().ToString("N")));
        using var model = new ConversationModel(new AppSettings(), audio, store, new ConversationDependencies
        {
            HasAccess = () => Volatile.Read(ref access),
            Keys = _ => new ConversationKeys("fake-key", "", ""),
            WarmUp = () => { },
            KeepAwake = _ => { },
            Translate = (_, _, _, _, _, _, _, _) => throw new InvalidOperationException("No translation call is expected."),
            Transcribe = (_, _, _, _) =>
            {
                Interlocked.Increment(ref transcriptions);
                throw SpeechError.Server("Lỗi nhận giọng giả lập.");
            },
            Connect = (_, _, _) => Task.FromResult<System.Net.WebSockets.WebSocket>(new RefusingSocket()),
        });
        // The real main window (safe mode: no tray, no shortcuts, no chat apps), its Hội thoại tab on the fake model.
        var window = new MainWindow(new AppSettings(), _ => { }, (_, _, _) => Task.FromResult(new AssistantResult("", "und", Array.Empty<string>())),
            createTray: false, safeMode: true, createConversation: _ => model);
        var host = HwndSource.FromHwnd(new WindowInteropHelper(window).EnsureHandle());
        // Shown, without taking the keyboard, then moved out of sight: hiding it (Escape, the tray) is then real.
        window.ShowActivated = false;
        window.Show();
        Until(() => window.IsLoaded, 2000);
        window.Left = -32000;
        window.Top = -32000;
        T Named<T>(string name) where T : DependencyObject => (T)LogicalTreeHelper.FindLogicalNode(window, name);
        var input = Named<TextBox>("InputBox");
        const string vietnamese = "Tôi chưa chốt giá, anh gửi giúp 12 thùng nhé.";
        input.Text = vietnamese;
        InputMethod.SetIsInputMethodEnabled(input, false);
        var originalLanguage = InputLanguageManager.Current.CurrentInputLanguage;
        Click(Named<Button>("ResetInputButton"));
        Require(input.Text == vietnamese && InputMethod.GetIsInputMethodEnabled(input), "Reset gõ restores input without deleting Vietnamese text.");
        Require(InputLanguageManager.Current.CurrentInputLanguage.Equals(originalLanguage), "Reset gõ preserves the user's Windows keyboard layout.");
        var composition = new TextComposition(InputManager.Current, input, "a");
        input.RaiseEvent(new TextCompositionEventArgs(InputManager.Current.PrimaryKeyboardDevice, composition)
        {
            RoutedEvent = TextCompositionManager.PreviewTextInputStartEvent
        });
        input.Text = new string('a', 4001);
        Require(input.Text.Length == 4001, "A live IME composition is not rewritten at the text limit.");
        input.RaiseEvent(new TextCompositionEventArgs(InputManager.Current.PrimaryKeyboardDevice, composition)
        {
            RoutedEvent = TextCompositionManager.PreviewTextInputEvent
        });
        Until(() => input.Text.Length == 4000, 2000);
        Require(input.Text.Length == 4000, "The text limit applies after composition finishes.");
        input.Text = vietnamese;
        Require(!Children(window).OfType<ConversationView>().Any(), "Hội thoại is made only when its tab is first opened.");
        Click(Named<Button>("ConversationTabButton"));
        ConversationView view = Children(window).OfType<ConversationView>().Single();
        Require(Named<FrameworkElement>("BodyScroll").Visibility == Visibility.Collapsed && Named<FrameworkElement>("FooterPanel").Visibility == Visibility.Collapsed
            && Named<FrameworkElement>("ConversationHost").Visibility == Visibility.Visible && Equals(Named<Button>("ConversationTabButton").Tag, "on"),
            "The Hội thoại tab takes the place of the message boxes and is shown as chosen.");
        Button listen = Children(view).OfType<Button>().Single(button => Equals(button.Content, "Nghe"));
        var editor = Named<TextBox>("InputBox");
        // Reset gõ focused InputBox. A synthetic Click raises only the routed event; unlike a
        // physical tab click, it does not transfer focus. Let ShowConversationTab's queued
        // Input-priority focus change run before synthesizing the next keyboard event.
        window.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ContextIdle);
        Require(!editor.IsKeyboardFocusWithin,
            "The Hội thoại tab should leave the hidden editor before Space; focused: " + Keyboard.FocusedElement?.GetType().Name);

        KeyEventArgs Press(Key key, bool down = true)
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, host, Environment.TickCount, key)
            {
                RoutedEvent = down ? Keyboard.PreviewKeyDownEvent : Keyboard.PreviewKeyUpEvent
            };
            window.RaiseEvent(args);
            return args;
        }

        void Space(bool down) => Require(Press(Key.Space, down).Handled, "Space should control Tôi nói on the Hội thoại tab.");

        Require(!audio.Capturing, "Opening the Hội thoại tab must not start the mic.");
        var spaceInEditor = new KeyEventArgs(Keyboard.PrimaryDevice, host, Environment.TickCount, Key.Space)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        editor.RaiseEvent(spaceInEditor);
        Require(!spaceInEditor.Handled && !model.Snapshot.Starting && !audio.Capturing, "Space in a text field must remain available for typing.");
        Space(true);
        Space(false);
        Require(Until(() => model.Snapshot.Running && audio.Capturing, 2000), "A Space tap should start capture: " + model.Snapshot.Problem);
        Require(model.Snapshot.Talking, "A short press should latch the user's turn.");
        Space(true);
        Space(false);
        Require(!model.Snapshot.Talking, "A second tap should end the user's turn.");

        Space(true);
        Until(() => false, 400);
        Require(model.Snapshot.Talking, "Holding Space should start the user's turn.");
        Space(false);
        Require(!model.Snapshot.Talking, "Releasing a held key should end the user's turn.");

        Button talk = Children(view).OfType<Button>().Single(button => button.ToolTip?.ToString()?.Contains("Giữ nút", StringComparison.Ordinal) == true);
        Click(talk);
        Require(model.Snapshot.Talking, "An accessibility click should toggle the user's turn on.");
        Click(talk);
        Require(!model.Snapshot.Talking, "An accessibility click should toggle the user's turn off.");
        Space(true);
        audio.SendSyntheticVoice();
        Space(false);
        Space(true);
        Space(false);
        Require(Until(() => model.Snapshot.Entries.Any(entry => entry.Retryable && entry.Text.Length == 0), 3000),
            "A failed transcription should preserve its retryable audio even without source text: " +
            string.Join(" | ", model.Snapshot.Entries.Select(e => $"{e.State} '{e.Text}' {e.Retryable}")));
        view.AccessChanged();
        Button retry = Children(view).OfType<Button>().First(button => Equals(button.Content, "Thử dịch lại"));
        Click(retry);
        Require(Until(() => Volatile.Read(ref transcriptions) == 2 && !model.Snapshot.Settling, 3000),
            "The transcript action should retry the existing recording.");

        view.Stop();
        view.UpdateSettings(new AppSettings { ConversationEngine = "Live", ConversationPartner = "lo" });
        Require(!talk.IsEnabled && listen.IsEnabled, "Unsupported Live output should disable Tôi nói and keep Nghe available.");
        Click(talk);
        Space(true);
        Until(() => false, 200);
        Require(!audio.Capturing && !model.Snapshot.Starting, "Unsupported outgoing language must not open the mic through Tôi nói or Space.");

        model.NewMeeting();
        view.UpdateSettings(new AppSettings { ConversationEngine = "Live", ConversationPartner = "en" });
        Click(listen);
        Require(Until(() => !model.Snapshot.Running && (model.Snapshot.Problem ?? "").Contains("API key", StringComparison.Ordinal), 3000),
            "A key Dịch liền refuses stops listening and says so: " + model.Snapshot.Problem);
        view.AccessChanged();
        Require(!Children(view).OfType<Button>().Any(button => Equals(button.Content, "Thử dịch lại")),
            "A streaming entry with no replayable audio must not offer a Retry button.");

        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var sample = new Meeting { Lines = { new Meeting.Line(now, false, "en", "Sample", "Câu mẫu", "vi") } };
        window.Close();
        Require(!audio.Capturing && !model.Snapshot.Running, "Closing the window (to the tray) should stop capture.");
        view.UpdateSettings(new AppSettings());
        model.OpenMeeting(sample);
        audio.BlockStart = true;
        Click(listen);
        Require(audio.StartEntered.Wait(2000), "Clicking Nghe should request capture.");
        Task unblock = Task.Run(() =>
        {
            Thread.Sleep(75);
            audio.AllowStart.Set();
        });
        window.Close();
        unblock.GetAwaiter().GetResult();
        Until(() => false, 300);
        Require(!audio.Capturing && !model.Snapshot.Running && !model.Snapshot.Starting, "Closing during capture startup should leave no late listening.");
        Require(model.Snapshot.Meeting.Id == sample.Id && model.Snapshot.Meeting.Lines.Count == 1, "Closing should keep the meeting available.");

        audio.BlockStart = false;
        Click(listen);
        Require(Until(() => model.Snapshot.Running && audio.Capturing, 2000), "Opening a saved meeting should allow a new explicit start.");

        // Another tab keeps the meeting listening, and the Hội thoại tab says the microphone is on.
        window.Show();
        Click(Named<Button>("ReadTabButton"));
        Require(Named<FrameworkElement>("ConversationHost").Visibility == Visibility.Collapsed && Named<FrameworkElement>("BodyScroll").Visibility == Visibility.Visible,
            "Đọc tin brings the message boxes back.");
        Require(model.Snapshot.Running && audio.Capturing, "Đọc tin keeps the meeting's microphone on.");
        Require(Until(() => Named<Button>("ConversationTabButton").Content is TextBlock, 1000), "The Hội thoại tab shows a red dot while its microphone is on.");
        KeyEventArgs typing = Press(Key.Space);
        Require(!typing.Handled && !model.Snapshot.Talking, "On Đọc tin, Space is for typing, not Tôi nói.");
        Click(Named<Button>("ConversationTabButton"));
        KeyEventArgs escape = Press(Key.Escape);
        Require(escape.Handled && window.IsVisible && model.Snapshot.Running && audio.Capturing, "Escape must not hide the window and stop the microphone in a meeting.");
        window.Hide();
        Require(Until(() => !audio.Capturing && !model.Snapshot.Running, 2000), "Hiding the window (Sao chép & thu gọn, the tray) stops the microphone.");
        window.Show();
        Click(listen);
        Require(Until(() => model.Snapshot.Running && audio.Capturing, 2000), "Nghe starts again once the window is back.");

        Volatile.Write(ref access, false);
        view.AccessChanged();
        Require(Until(() => !audio.Capturing && !model.Snapshot.AccessActive && !listen.IsEnabled, 2000), "Revoking access should stop capture and disable Nghe.");
        Require(Until(() => Equals(Named<Button>("ConversationTabButton").Content, "Hội thoại"), 1000), "The red dot goes when the microphone stops.");
        Require(Press(Key.Escape).Handled && !window.IsVisible, "With the microphone off, Escape hides the window as on the other tabs.");
        view.Close();
    }

    /// <summary>Waits for `condition` while the window's thread goes on with its work (the model runs on it).</summary>
    private static bool Until(Func<bool> condition, int milliseconds)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > milliseconds)
                return false;
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new DispatcherOperationCallback(_ =>
            {
                frame.Continue = false;
                return null;
            }), null);
            Dispatcher.PushFrame(frame);
            Thread.Sleep(10);
        }
        return true;
    }

    private static void CheckCredentials()
    {
        var persisted = new AppSettings();
        var window = new SettingsWindow(persisted, (_, _) => null, value => persisted = value.Clone(), () => persisted.Clone());
        PasswordBox Provider(string name) => Children(window).OfType<PasswordBox>().Single(box => AutomationProperties.GetName(box) == name);
        Provider("Soniox API key").Password = "fake-soniox-value";
        Provider("Google Cloud Text-to-Speech API key").Password = "fake-google-value";
        Require(window.SaveConnection(requireKey: false), "Conversation key settings should save without an OpenAI key.");
        Require(persisted.SonioxKey == "fake-soniox-value" && persisted.GoogleKey == "fake-google-value", "Both encrypted keys should round-trip.");
        Require(persisted.ProtectedSonioxKey != persisted.SonioxKey && persisted.ProtectedGoogleKey != persisted.GoogleKey, "Persisted conversation credentials must be DPAPI ciphertext.");
        Require(Provider("Soniox API key").Password.Length == 0 && Provider("Google Cloud Text-to-Speech API key").Password.Length == 0, "The conversation key fields should clear after save.");
        Button removeSoniox = Children(window).OfType<Button>().First(button => Equals(button.Content, "Xóa key riêng"));
        Click(removeSoniox);
        Require(window.SaveConnection(requireKey: false), "Removing a key should save successfully.");
        Require(persisted.ProtectedSonioxKey.Length == 0 && persisted.GoogleKey == "fake-google-value", "Removing Soniox should preserve the Google key.");
        window.Close();
    }

    private static IEnumerable<DependencyObject> Children(DependencyObject root)
    {
        foreach (DependencyObject node in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return node;
            foreach (DependencyObject child in Children(node))
                yield return child;
        }
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed class FakeAudio : IConversationAudio
    {
        private bool _capturing;
        public bool Capturing => Volatile.Read(ref _capturing);
        public bool BlockStart { get; set; }
        public ManualResetEventSlim StartEntered { get; } = new();
        public ManualResetEventSlim AllowStart { get; } = new();
        public Action<short[]>? OnSamples { get; set; }
        public Action<string>? OnFailure { get; set; }
        public bool CancelsEcho => false;

        public void Start(bool echoCancelling)
        {
            if (BlockStart)
            {
                StartEntered.Set();
                if (!AllowStart.Wait(2000))
                    throw new TimeoutException("Test did not release the pending start.");
            }
            Volatile.Write(ref _capturing, true);
        }

        public void SetEchoCancelling(bool on) { }
        public void Stop() => Volatile.Write(ref _capturing, false);
        public void OnAudioThread(Action block) => block();

        public void SendSyntheticVoice()
        {
            var sound = new short[Pcm.Rate / 50];
            for (int i = 0; i < 40; i++)
            {
                for (int j = 0; j < sound.Length; j++)
                    sound[j] = (short)(7000 * Math.Sin(2 * Math.PI * 180 * (i * sound.Length + j) / Pcm.Rate));
                OnSamples?.Invoke(sound.ToArray());
            }
        }

        public void Play(byte[] pcm, Action done) => done();
        public double Backlog => 0;
        public void SetRate(float rate) { }
        public void StopPlayback() { }
        public void PlayAlone(byte[] pcm, Action done) => done();
        public void StopAlone() { }
        public void Dispose() => Stop();
    }

    /// <summary>Dịch liền's server refusing the key at once.</summary>
    private sealed class RefusingSocket : System.Net.WebSockets.WebSocket
    {
        private int _said;
        public override System.Net.WebSockets.WebSocketState State => System.Net.WebSockets.WebSocketState.Open;
        public override System.Net.WebSockets.WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override string? SubProtocol => null;

        public override async Task<System.Net.WebSockets.WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancel)
        {
            if (Interlocked.Exchange(ref _said, 1) == 0)
            {
                byte[] error = System.Text.Encoding.UTF8.GetBytes("{\"type\":\"error\",\"error\":{\"code\":\"invalid_api_key\",\"message\":\"Lỗi dịch vụ giả lập.\"}}");
                error.CopyTo(buffer.Array!, buffer.Offset);
                return new System.Net.WebSockets.WebSocketReceiveResult(error.Length, System.Net.WebSockets.WebSocketMessageType.Text, true);
            }
            await Task.Delay(Timeout.Infinite, cancel);
            throw new OperationCanceledException(cancel);
        }

        public override Task SendAsync(ArraySegment<byte> buffer, System.Net.WebSockets.WebSocketMessageType type, bool end, CancellationToken cancel) => Task.CompletedTask;
        public override Task CloseOutputAsync(System.Net.WebSockets.WebSocketCloseStatus status, string? description, CancellationToken cancel) => Task.CompletedTask;
        public override Task CloseAsync(System.Net.WebSockets.WebSocketCloseStatus status, string? description, CancellationToken cancel) => Task.CompletedTask;
        public override void Abort() { }
        public override void Dispose() { }
    }
}
