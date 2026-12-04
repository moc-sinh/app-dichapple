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
                var app = new App();
                app.InitializeComponent();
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
            Translate = (_, _, _) => throw new InvalidOperationException("No translation call is expected."),
            Transcribe = (_, _, _, _) =>
            {
                Interlocked.Increment(ref transcriptions);
                throw SpeechError.Server("Lỗi nhận giọng giả lập.");
            },
            OpenStream = _ => new FailingStream()
        });
        var window = new ConversationWindow(model);
        var host = HwndSource.FromHwnd(new WindowInteropHelper(window).EnsureHandle());
        Button listen = Children(window).OfType<Button>().Single(button => Equals(button.Content, "Nghe"));

        var editor = new TextBox();
        var layout = new Grid();
        var normalContent = (UIElement)window.Content;
        window.Content = null;
        layout.Children.Add(normalContent);
        layout.Children.Add(editor);
        window.Content = layout;

        void Space(bool down)
        {
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, host, Environment.TickCount, Key.Space)
            {
                RoutedEvent = down ? Keyboard.PreviewKeyDownEvent : Keyboard.PreviewKeyUpEvent
            };
            window.RaiseEvent(key);
            Require(key.Handled, "Space should control Tôi nói in the conversation window.");
        }

        Require(!audio.Capturing, "Constructing the conversation window must not start the mic.");
        var spaceInEditor = new KeyEventArgs(Keyboard.PrimaryDevice, host, Environment.TickCount, Key.Space)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        editor.RaiseEvent(spaceInEditor);
        Require(!spaceInEditor.Handled && !model.Snapshot.Starting && !audio.Capturing, "Space in a text field must remain available for typing.");
        Space(true);
        Space(false);
        Require(SpinWait.SpinUntil(() => model.Snapshot.Running && audio.Capturing, 2000), "A Space tap should start capture.");
        Require(model.Snapshot.Talking, "A short press should latch the user's turn.");
        Space(true);
        Space(false);
        Require(!model.Snapshot.Talking, "A second tap should end the user's turn.");

        Space(true);
        Thread.Sleep(400);
        Require(model.Snapshot.Talking, "Holding Space should start the user's turn.");
        Space(false);
        Require(!model.Snapshot.Talking, "Releasing a held key should end the user's turn.");

        Button talk = Children(window).OfType<Button>().Single(button => button.ToolTip?.ToString()?.Contains("Giữ nút", StringComparison.Ordinal) == true);
        Click(talk);
        Require(model.Snapshot.Talking, "An accessibility click should toggle the user's turn on.");
        Click(talk);
        Require(!model.Snapshot.Talking, "An accessibility click should toggle the user's turn off.");
        Space(true);
        audio.SendSyntheticVoice();
        Space(false);
        Space(true);
        Space(false);
        Require(SpinWait.SpinUntil(() => model.Snapshot.Entries.Any(entry => entry.Retryable && entry.Text.Length == 0), 2000),
            "A failed transcription should preserve its retryable audio even without source text.");
        window.AccessChanged();
        Button retry = Children(window).OfType<Button>().Single(button => Equals(button.Content, "Thử dịch lại"));
        Click(retry);
        Require(SpinWait.SpinUntil(() => Volatile.Read(ref transcriptions) == 2 && !model.Snapshot.Settling, 2000),
            "The transcript action should retry the existing recording.");

        window.Stop();
        window.UpdateSettings(new AppSettings { ConversationEngine = "Live", ConversationPartner = "lo" });
        Require(!talk.IsEnabled && listen.IsEnabled, "Unsupported Live output should disable Tôi nói and keep Nghe available.");
        Click(talk);
        Space(true);
        Require(!audio.Capturing && !model.Snapshot.Starting, "Unsupported outgoing language must not open the mic through Tôi nói or Space.");

        model.NewMeeting();
        window.UpdateSettings(new AppSettings { ConversationEngine = "Live", ConversationPartner = "en" });
        Space(true);
        Require(SpinWait.SpinUntil(() => model.Snapshot.Running && audio.Capturing, 2000), "Supported Live outgoing should start capture.");
        audio.SendSyntheticVoice();
        Require(SpinWait.SpinUntil(() => model.Snapshot.Entries.Any(entry => entry.State == ConversationEntryState.Failed && entry.Text.Length > 0), 2000),
            "The model should report a failed streaming entry even after a partial source caption.");
        Space(false);
        window.AccessChanged();
        Require(!Children(window).OfType<Button>().Any(button => Equals(button.Content, "Thử dịch lại")),
            "A streaming entry with no replayable audio must not offer a Retry button.");

        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var sample = new Meeting { Lines = { new Meeting.Line(now, false, "en", "Sample", "Câu mẫu", "vi") } };
        window.Close();
        Require(!audio.Capturing && !model.Snapshot.Running, "Closing the window should stop capture.");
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
        Require(!audio.Capturing && !model.Snapshot.Running && !model.Snapshot.Starting, "Closing during capture startup should leave no late listening.");
        Require(model.Snapshot.Meeting.Id == sample.Id && model.Snapshot.Meeting.Lines.Count == 1, "Closing should keep the meeting available.");

        Click(listen);
        Require(SpinWait.SpinUntil(() => model.Snapshot.Running && audio.Capturing, 2000), "Opening a saved meeting should allow a new explicit start.");
        Volatile.Write(ref access, false);
        window.AccessChanged();
        Require(!audio.Capturing && !model.Snapshot.AccessActive && !listen.IsEnabled, "Revoking access should stop capture and disable Nghe.");
        window.ClosePermanently();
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
        public event Action<short[]>? Samples;
        public event Action? CaptureFailed { add { } remove { } }

        public void StartCapture()
        {
            if (BlockStart)
            {
                StartEntered.Set();
                if (!AllowStart.Wait(2000))
                    throw new TimeoutException("Test did not release the pending start.");
            }
            Volatile.Write(ref _capturing, true);
        }

        public void StopCapture() => Volatile.Write(ref _capturing, false);

        public void SendSyntheticVoice()
        {
            for (int i = 0; i < 20; i++)
                Samples?.Invoke(Enumerable.Repeat((short)7000, Pcm.Rate / 50).ToArray());
        }
        public Task PlayAsync(byte[] pcm, CancellationToken token) => throw new InvalidOperationException("No audio output is expected.");
        public Task SpeakAsync(string text, string language, CancellationToken token) => throw new InvalidOperationException("No speech is expected.");
        public void StopPlayback() { }
        public void Dispose() => StopCapture();
    }

    private sealed class FailingStream : IStreamingSpeech
    {
        public event Action<StreamingSpeechEvent>? EventReceived;
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SendAsync(ReadOnlyMemory<byte> pcm, CancellationToken cancellationToken)
        {
            EventReceived?.Invoke(new StreamingSpeechEvent.Source("Đây là nguồn thử có chữ."));
            EventReceived?.Invoke(new StreamingSpeechEvent.Failed("invalid_api_key", "Lỗi dịch vụ giả lập."));
            return Task.FromException(new InvalidOperationException("Fake broken stream."));
        }

        public Task FinalizeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
