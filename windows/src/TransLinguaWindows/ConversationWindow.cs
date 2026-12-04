using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using TransLinguaWindows.Conversation;

namespace TransLinguaWindows;

/// <summary>The window owns one model for its lifetime. Hiding stops audio and keeps the meeting.</summary>
public sealed class ConversationWindow : Window
{
    private sealed record Choice<T>(T Value, string Name);
    private sealed record TranscriptCard(Border Root, ConversationEntry Entry);
    private enum PressSource { Mouse, Space }

    private static readonly TimeSpan TapLimit = TimeSpan.FromMilliseconds(350);
    private const string TalkHint = "Giữ nút hoặc phím Space để nói. Bấm nhanh một lần để nói, bấm lần nữa để dịch.";
    private static readonly Choice<string>[] Languages = new[] { new Choice<string>(ConversationLanguage.Auto, "Tự nhận diện") }
        .Concat(ConversationLanguage.All.Select(language => new Choice<string>(language.Code, Uppercase(language.Name))))
        .ToArray();
    private static readonly Choice<ConversationEngine>[] Engines =
    {
        new(ConversationEngine.Accurate, "Chính xác"),
        new(ConversationEngine.Live, "Dịch liền"),
        new(ConversationEngine.Soniox, "Soniox")
    };
    private static readonly Choice<ConversationVoice>[] Voices =
    {
        new(ConversationVoice.Windows, "Windows"),
        new(ConversationVoice.OpenAi, "OpenAI"),
        new(ConversationVoice.GoogleFemale, "Google nữ"),
        new(ConversationVoice.GoogleMale, "Google nam")
    };

    private readonly ConversationModel _model;
    private readonly Action? _openSettings;
    private readonly Action<ConversationOptions>? _saveOptions;
    private readonly ScrollViewer _transcript = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = true };
    private readonly StackPanel _entries = new() { MaxWidth = 930 };
    private readonly Dictionary<string, TranscriptCard> _cards = new();
    private readonly TextBlock _state = new();
    private readonly TextBlock _title = new();
    private readonly TextBlock _cost = new();
    private readonly TextBlock _notice = new();
    private readonly TextBlock _pending = new();
    private readonly ProgressBar _meter = new() { Height = 3, Minimum = 0, Maximum = 1, Width = 105 };
    private readonly ComboBox _partner = new();
    private readonly ComboBox _engine = new();
    private readonly ComboBox _voice = new();
    private readonly CheckBox _readAloud = new() { Content = "Đọc to" };
    private readonly Button _listen = new();
    private readonly Button _talk = new();
    private readonly Button _summary = new();
    private readonly Button _new = new();
    private readonly Button _copy = new();
    private readonly Button _export = new();
    private readonly Button _saved = new();
    private readonly Button _privacy = new();
    private readonly Button _newLines = new();
    private readonly ContextMenu _extras = new();
    private readonly MenuItem _trade = new() { Header = "Thuật ngữ đông lạnh, hoa quả", IsCheckable = true };
    private readonly List<MenuItem> _silenceChoices = new();
    private readonly DispatcherTimer _refresh;
    private Border? _empty;
    private ConversationEntry[] _rendered = Array.Empty<ConversationEntry>();
    private string _meetingId = "";
    private string _localNotice = "";
    private int _dirty = 1;
    private bool _syncing;
    private bool _closing;
    private bool _following = true;
    private bool _latched;
    private PressSource? _press;
    private long _pressedAt;

    public ConversationWindow(ConversationModel model, Action? openSettings = null, Action<ConversationOptions>? saveOptions = null)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _openSettings = openSettings;
        _saveOptions = saveOptions;
        Title = "Hội thoại · MSTrans";
        Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/MSTrans;component/Assets/mstrans.ico"));
        Width = 780;
        Height = 720;
        MinWidth = 620;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = BrushFor("PageBrush");
        Foreground = BrushFor("InkBrush");
        Content = BuildLayout();

        SourceInitialized += (_, _) => WindowLook.Paper(new WindowInteropHelper(this).Handle);
        Loaded += (_, _) => ChatWindows.FitWindow(this, 620, 560);
        Activated += (_, _) => _model.CheckAccess();
        Deactivated += (_, _) => EndPressAndTurn();
        PreviewKeyDown += SpaceDown;
        PreviewKeyUp += SpaceUp;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                _model.CheckAccess();
                Refresh();
                _refresh?.Start();
            }
            else
            {
                Stop();
                _refresh?.Stop();
            }
        };
        _refresh = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(100) };
        _refresh.Tick += (_, _) =>
        {
            if (Interlocked.Exchange(ref _dirty, 0) != 0)
                Refresh();
        };
        _model.Changed += ModelChanged;
        Refresh();
    }

    public void UpdateSettings(AppSettings settings)
    {
        _model.UpdateSettings(settings);
        Refresh();
    }

    public void AccessChanged()
    {
        _model.CheckAccess();
        if (!_model.Snapshot.AccessActive)
            ResetPress();
        Refresh();
    }

    public void Stop()
    {
        ResetPress();
        _model.Stop();
        if (IsVisible)
            Refresh();
    }

    public void ClosePermanently()
    {
        _closing = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_closing)
            Stop();
        else
        {
            e.Cancel = true;
            if (IsVisible)
                Hide();
            else
                Stop();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _closing = true;
        _model.Changed -= ModelChanged;
        _refresh.Stop();
        _model.Dispose();
        base.OnClosed(e);
    }

    private UIElement BuildLayout()
    {
        var layout = new DockPanel { Margin = new Thickness(22, 16, 22, 15) };
        var header = new StackPanel();
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);

        var top = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 11) };
        Button more = new() { Content = "Tuỳ chọn", Style = (Style)FindResource("QuietButton") };
        DockPanel.SetDock(more, Dock.Right);
        top.Children.Add(more);
        BuildOptionsMenu();
        _extras.PlacementTarget = more;
        _extras.Placement = PlacementMode.Bottom;
        more.Click += (_, _) => _extras.IsOpen = true;

        var heading = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = "Hội thoại", Style = (Style)FindResource("PageTitle") };
        AutomationProperties.SetHeadingLevel(name, AutomationHeadingLevel.Level1);
        heading.Children.Add(name);
        _state.Foreground = BrushFor("AccentBrush");
        _state.FontSize = 12;
        _state.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetLiveSetting(_state, AutomationLiveSetting.Polite);
        heading.Children.Add(new Border
        {
            Background = BrushFor("AccentSoftBrush"), CornerRadius = new CornerRadius(7), Padding = new Thickness(8, 4, 8, 4),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(13, 2, 0, 0), Child = _state
        });
        top.Children.Add(heading);
        header.Children.Add(top);

        var preferences = new WrapPanel { Margin = new Thickness(0, 0, 0, 11) };
        AddSelector(preferences, _partner, "Tiếng đối tác", Languages, 158);
        AddSelector(preferences, _engine, "Cách dịch", Engines, 126);
        AddSelector(preferences, _voice, "Giọng đọc", Voices, 114);
        _readAloud.Margin = new Thickness(2, 14, 0, 5);
        _readAloud.ToolTip = "Đọc to bản dịch lời đối tác khi nhận được.";
        _readAloud.Checked += (_, _) => ApplyOptions();
        _readAloud.Unchecked += (_, _) => ApplyOptions();
        preferences.Children.Add(_readAloud);
        header.Children.Add(preferences);

        var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        Tool(tools, _new, "Cuộc họp mới", () => { _localNotice = ""; _model.NewMeeting(); Refresh(); });
        Tool(tools, _saved, "Cuộc họp đã lưu…", ShowSavedMeetings);
        Tool(tools, _summary, "Tóm tắt", ShowSummary);
        Tool(tools, _copy, "Chép biên bản", () => Copy(_model.Snapshot.Meeting.Transcript));
        Tool(tools, _export, "Xuất tệp…", Export);
        header.Children.Add(tools);

        var footer = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        var statusLine = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _title.FontSize = 12;
        _title.FontWeight = FontWeights.SemiBold;
        _title.Margin = new Thickness(0, 0, 12, 0);
        _cost.FontSize = 11;
        _cost.Foreground = BrushFor("MutedBrush");
        _cost.ToolTip = "Ước tính tham khảo, chưa đối chiếu hóa đơn. Phụ đề Dịch liền và giọng Google có thể có phí riêng.";
        statusLine.Children.Add(_title);
        statusLine.Children.Add(_cost);
        footer.Children.Add(statusLine);
        _notice.FontSize = 12;
        _notice.TextWrapping = TextWrapping.Wrap;
        _notice.Margin = new Thickness(0, 0, 0, 5);
        AutomationProperties.SetLiveSetting(_notice, AutomationLiveSetting.Polite);
        footer.Children.Add(_notice);
        _privacy.Content = "Mở quyền micrô…";
        _privacy.Style = (Style)FindResource("QuietButton");
        _privacy.HorizontalAlignment = HorizontalAlignment.Left;
        _privacy.Margin = new Thickness(0, 0, 0, 7);
        _privacy.Click += (_, _) =>
        {
            if (!SettingsWindow.OpenMicrophonePrivacy())
                Notice("Trong Cài đặt Windows, mở Quyền riêng tư → Micrô và bật quyền cho ứng dụng máy tính.");
        };
        footer.Children.Add(_privacy);

        var actions = new Grid();
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _listen.MinWidth = 117;
        _listen.MinHeight = 49;
        _listen.Margin = new Thickness(0, 0, 10, 0);
        _listen.Click += async (_, _) => await ToggleListeningAsync();
        actions.Children.Add(_listen);
        _talk.MinHeight = 49;
        _talk.ToolTip = TalkHint;
        _talk.PreviewMouseLeftButtonDown += (_, args) =>
        {
            if (BeginPress(PressSource.Mouse))
            {
                _talk.Focus();
                if (!_talk.CaptureMouse())
                    EndPressAndTurn();
                args.Handled = true;
            }
        };
        _talk.PreviewMouseLeftButtonUp += (_, args) =>
        {
            if (_press != PressSource.Mouse)
                return;
            EndPress();
            _talk.ReleaseMouseCapture();
            args.Handled = true;
        };
        _talk.LostMouseCapture += (_, _) => { if (_press == PressSource.Mouse) EndPressAndTurn(); };
        _talk.Click += (_, _) =>
        {
            if (BeginPress(PressSource.Space))
                EndPress();
        };
        Grid.SetColumn(_talk, 1);
        actions.Children.Add(_talk);
        footer.Children.Add(actions);
        _meter.HorizontalAlignment = HorizontalAlignment.Left;
        _meter.Margin = new Thickness(5, 5, 0, 0);
        AutomationProperties.SetName(_meter, "Mức âm thanh micrô");
        footer.Children.Add(_meter);

        var transcriptArea = new Grid();
        _entries.Margin = new Thickness(13, 13, 13, 12);
        _transcript.Content = _entries;
        AutomationProperties.SetName(_transcript, "Bản ghi hội thoại");
        _transcript.ScrollChanged += (_, args) =>
        {
            if (args.ExtentHeightChange == 0 && args.ViewportHeightChange == 0)
            {
                _following = _transcript.ScrollableHeight - _transcript.VerticalOffset <= 28;
                if (_following)
                    _newLines.Visibility = Visibility.Collapsed;
            }
        };
        transcriptArea.Children.Add(Card(_transcript, 0));
        _newLines.Content = "Đến câu mới nhất";
        _newLines.Style = (Style)FindResource("AccentButton");
        _newLines.HorizontalAlignment = HorizontalAlignment.Center;
        _newLines.VerticalAlignment = VerticalAlignment.Bottom;
        _newLines.Margin = new Thickness(0, 0, 0, 9);
        _newLines.Visibility = Visibility.Collapsed;
        _newLines.Click += (_, _) => FollowLatest();
        transcriptArea.Children.Add(_newLines);
        layout.Children.Add(transcriptArea);
        return layout;
    }

    private void AddSelector<T>(Panel parent, ComboBox selector, string label, Choice<T>[] items, double width)
    {
        var field = new StackPanel { Width = width, Margin = new Thickness(0, 0, 12, 5) };
        field.Children.Add(Small(label));
        selector.DisplayMemberPath = "Name";
        selector.SelectedValuePath = "Value";
        selector.ItemsSource = items;
        selector.Margin = new Thickness(0, 4, 0, 0);
        AutomationProperties.SetName(selector, label);
        selector.SelectionChanged += (_, _) => ApplyOptions();
        field.Children.Add(selector);
        parent.Children.Add(field);
    }

    private void BuildOptionsMenu()
    {
        var topic = new MenuItem { Header = "Chủ đề cuộc họp…" };
        topic.Click += (_, _) => EditTopic();
        _extras.Items.Add(topic);
        _trade.Click += (_, _) => ApplyOptions();
        _extras.Items.Add(_trade);
        var silence = new MenuItem { Header = "Khoảng ngừng cuối câu" };
        foreach (double seconds in new[] { 0.4, 0.6, 0.8, 1.0, 1.2, 1.4 })
        {
            var item = new MenuItem { Header = $"{seconds.ToString("0.0", CultureInfo.GetCultureInfo("vi-VN"))} giây", IsCheckable = true, Tag = seconds };
            item.Click += (_, _) => ApplyOptions(seconds);
            _silenceChoices.Add(item);
            silence.Items.Add(item);
        }
        _extras.Items.Add(silence);
        if (_openSettings != null)
        {
            _extras.Items.Add(new Separator());
            var settings = new MenuItem { Header = "Cài đặt Hội thoại…" };
            settings.Click += (_, _) => _openSettings();
            _extras.Items.Add(settings);
        }
    }

    private void ApplyOptions(double? silence = null)
    {
        if (_syncing || _partner.SelectedValue is not string partner || _engine.SelectedValue is not ConversationEngine engine || _voice.SelectedValue is not ConversationVoice voice)
            return;
        ConversationOptions previous = _model.Snapshot.Options;
        var options = new ConversationOptions(engine, partner, _readAloud.IsChecked == true, voice, _trade.IsChecked, silence ?? previous.Silence);
        if (options == previous)
            return;
        _model.SetOptions(options);
        try
        {
            _saveOptions?.Invoke(_model.Snapshot.Options);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Notice("Không lưu được tuỳ chọn Hội thoại. Tuỳ chọn mới dùng trong phiên này.");
        }
        Refresh();
    }

    private async Task ToggleListeningAsync()
    {
        _localNotice = "";
        ConversationViewState current = _model.Snapshot;
        if (current.Running || current.Starting)
            Stop();
        else if (current.AccessActive && !current.Settling)
        {
            Task<bool> start = _model.StartAsync();
            Refresh();
            await start;
        }
        Refresh();
    }

    private bool BeginPress(PressSource source)
    {
        if (_press != null || !_talk.IsEnabled)
            return false;
        _localNotice = "";
        _press = source;
        _pressedAt = Stopwatch.GetTimestamp();
        if (!_latched || !_model.Snapshot.Talking)
        {
            _latched = false;
            _model.BeginTalk();
        }
        Refresh();
        return true;
    }

    private void EndPress()
    {
        _press = null;
        if (!_latched && _model.Snapshot.Talking && Stopwatch.GetElapsedTime(_pressedAt) < TapLimit)
            _latched = true;
        else
        {
            _latched = false;
            _model.EndTalk();
        }
        Refresh();
    }

    private void ResetPress()
    {
        _press = null;
        _latched = false;
        if (_talk.IsMouseCaptured)
            _talk.ReleaseMouseCapture();
    }

    private void EndPressAndTurn()
    {
        if (_press == null && !_latched)
            return;
        ResetPress();
        _model.EndTalk();
        if (IsVisible)
            Refresh();
    }

    private void SpaceDown(object sender, KeyEventArgs args)
    {
        if (args.Key != Key.Space || (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0 ||
            ExcludesSpace(args.OriginalSource as IInputElement) || ExcludesSpace(Keyboard.FocusedElement))
            return;
        // Space is reserved for the turn. A focused Nghe button must not start room capture if Tôi nói is unavailable.
        args.Handled = true;
        if (!args.IsRepeat)
            BeginPress(PressSource.Space);
    }

    private void SpaceUp(object sender, KeyEventArgs args)
    {
        if (args.Key != Key.Space || _press != PressSource.Space)
            return;
        EndPress();
        args.Handled = true;
    }

    private static bool ExcludesSpace(IInputElement? focused)
    {
        for (DependencyObject? current = focused as DependencyObject; current != null;)
        {
            if (current is TextBoxBase or PasswordBox or ComboBox or MenuItem or CheckBox)
                return true;
            current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
        }
        return false;
    }

    private void ModelChanged() => Interlocked.Exchange(ref _dirty, 1);

    private void Refresh()
    {
        if (_closing)
            return;
        ConversationViewState state = _model.Snapshot;
        _syncing = true;
        _partner.SelectedValue = state.Options.PartnerCode;
        _engine.SelectedValue = state.Options.Engine;
        _voice.SelectedValue = state.Options.Voice;
        _readAloud.IsChecked = state.Options.ReadAloud;
        _trade.IsChecked = state.Options.Trade;
        foreach (MenuItem item in _silenceChoices)
            item.IsChecked = Math.Abs((double)item.Tag - state.Options.Silence) < 0.01;
        _syncing = false;

        bool capturing = state.Running || state.Starting;
        bool idle = !capturing && !state.Settling;
        _state.Text = !state.AccessActive ? "Chưa cấp quyền" : state.Starting ? "Đang mở micrô" : state.Talking ? "Đang nghe bạn"
            : state.Speaking ? "Đang đọc bản dịch" : state.Listening ? "Đang nghe phòng"
            : state.Running ? "Micrô đang bật" : state.Settling ? "Đang xử lý" : "Micrô đang tắt";
        _partner.IsEnabled = idle && state.AccessActive;
        _engine.IsEnabled = idle && state.AccessActive;
        _voice.IsEnabled = state.AccessActive;
        _voice.ToolTip = state.Options.Engine == ConversationEngine.Live
            ? "Dịch liền dùng âm thanh từ dịch vụ nếu có. Giọng được chọn dùng khi bấm Đọc lại."
            : "Windows dùng giọng đã cài trên máy. OpenAI và Google cần API key.";
        _trade.IsEnabled = state.AccessActive;
        foreach (MenuItem item in _silenceChoices)
            item.IsEnabled = state.AccessActive;
        _readAloud.IsEnabled = state.AccessActive;
        _listen.IsEnabled = state.AccessActive && (capturing || !state.Settling);
        _listen.Content = capturing ? "Dừng" : "Nghe";
        _listen.ToolTip = capturing ? "Dừng dùng micrô" : "Bắt đầu nghe qua micrô mặc định";
        _listen.Style = (Style)FindResource(capturing ? "DangerButton" : "AccentButton");
        string? partnerCode = state.Options.PartnerCode == ConversationLanguage.Auto ? state.DetectedPartner : state.Options.PartnerCode;
        bool supported = partnerCode == null || state.Options.Engine switch
        {
            ConversationEngine.Live => LiveSession.OutputCode(partnerCode) != null,
            ConversationEngine.Soniox => SonioxSession.Hears(partnerCode),
            _ => true
        };
        _talk.IsEnabled = supported && state.AccessActive && (capturing || !state.Settling);
        _talk.ToolTip = supported ? TalkHint : "Cách dịch này chưa hỗ trợ ngôn ngữ đối tác. Chọn Chính xác để nói.";
        ToolTipService.SetShowOnDisabled(_talk, true);
        if (!state.Talking && !state.Starting && _press == null && _latched)
            ResetPress();
        string target = state.Options.PartnerCode == ConversationLanguage.Auto
            ? (state.DetectedPartner == null ? "Tự nhận diện" : ConversationLanguage.DisplayName(state.DetectedPartner))
            : ConversationLanguage.DisplayName(state.Options.PartnerCode);
        _talk.Content = state.Talking && state.Starting ? "Đang mở micrô…" : state.Talking
            ? _latched ? "Đang nghe bạn · Bấm lại để dịch" : "Đang nghe bạn · Thả để dịch"
            : $"Tôi nói  ·  {target}";
        _talk.Style = (Style)FindResource(state.Talking || state.Running ? "AccentButton" : typeof(Button));
        _talk.Background = state.Talking ? BrushFor("DangerBrush") : state.Running ? BrushFor("AccentBrush") : BrushFor("CardBrush");
        _talk.BorderBrush = _talk.Background;
        if (!state.Talking && !state.Running)
            _talk.BorderBrush = BrushFor("LineBrush");
        _meter.Value = Math.Clamp(state.Level, 0, 1);
        _meter.Visibility = capturing ? Visibility.Visible : Visibility.Hidden;
        _title.Text = string.IsNullOrWhiteSpace(state.Meeting.Topic) ? state.Meeting.Title : state.Meeting.Topic;
        _cost.Text = $"Chi phí ước tính {CostMeter.Text(state.Spent)}";
        _new.IsEnabled = state.AccessActive && state.CanStartNewMeeting;
        _saved.IsEnabled = state.AccessActive && idle && !state.Summarizing;
        bool hasLines = state.AccessActive && state.Meeting.Lines.Count > 0;
        _summary.IsEnabled = hasLines && !state.Summarizing && !state.Settling;
        _copy.IsEnabled = hasLines;
        _export.IsEnabled = hasLines;
        bool localNotice = _localNotice.Length > 0;
        _notice.Text = localNotice ? _localNotice : state.Problem ?? "";
        _notice.Foreground = BrushFor(localNotice || state.Problem == null ? "AccentBrush" : "DangerBrush");
        _notice.Visibility = _notice.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _privacy.Visibility = IsMicrophoneProblem(state.Problem) ? Visibility.Visible : Visibility.Collapsed;
        RenderEntries(state);
    }

    private void RenderEntries(ConversationViewState state)
    {
        if (state.Meeting.Id != _meetingId)
        {
            _meetingId = state.Meeting.Id;
            _following = true;
            _newLines.Visibility = Visibility.Collapsed;
        }
        if (_empty != null && state.Entries.SequenceEqual(_rendered))
            return;
        _rendered = state.Entries.ToArray();
        ConversationEntry[] visible = _rendered.Where(entry => entry.Mine || entry.State != ConversationEntryState.Recognizing).ToArray();
        var alive = new HashSet<string>(visible.Select(entry => entry.Id));
        foreach (string old in _cards.Keys.Where(id => !alive.Contains(id)).ToArray())
        {
            _entries.Children.Remove(_cards[old].Root);
            _cards.Remove(old);
        }

        _empty ??= BuildEmptyState();
        _entries.Children.Remove(_empty);
        _entries.Children.Remove(_pending);
        for (int index = 0; index < visible.Length; index++)
        {
            ConversationEntry entry = visible[index];
            if (!_cards.TryGetValue(entry.Id, out TranscriptCard? item) || item.Entry != entry)
            {
                if (item != null)
                    _entries.Children.Remove(item.Root);
                item = new TranscriptCard(BuildEntry(entry), entry);
                _cards[entry.Id] = item;
            }
            if (index >= _entries.Children.Count || !ReferenceEquals(_entries.Children[index], item.Root))
            {
                _entries.Children.Remove(item.Root);
                _entries.Children.Insert(index, item.Root);
            }
        }
        if (_rendered.Length == 0)
            _entries.Children.Add(_empty);
        else if (_rendered.Length > visible.Length)
        {
            _pending.Text = "Đang nhận câu vừa nói…";
            _pending.Foreground = BrushFor("MutedBrush");
            _pending.Margin = new Thickness(6, 4, 0, 0);
            _entries.Children.Add(_pending);
        }
        if (_following)
            _transcript.ScrollToEnd();
        else
            _newLines.Visibility = Visibility.Visible;
    }

    private Border BuildEmptyState()
    {
        var content = new StackPanel();
        content.Children.Add(new TextBlock { Text = "Bắt đầu hội thoại", FontFamily = (FontFamily)FindResource("TitleFont"), FontSize = 24 });
        TextBlock directions = Small("Bấm Nghe để dịch lời đối tác. Giữ Tôi nói hoặc phím Space để nói tiếng Việt rồi thả để dịch. Bạn cũng có thể bấm nhanh một lần để nói và bấm lại khi nói xong.");
        directions.FontSize = 13;
        directions.Margin = new Thickness(0, 9, 0, 0);
        directions.MaxWidth = 510;
        directions.HorizontalAlignment = HorizontalAlignment.Left;
        content.Children.Add(directions);
        return new Border { Padding = new Thickness(14, 17, 14, 17), Child = content };
    }

    private Border BuildEntry(ConversationEntry entry)
    {
        var content = new StackPanel();
        var meta = new DockPanel();
        TextBlock time = Small(Meeting.Local(entry.At).ToString("HH:mm", CultureInfo.InvariantCulture));
        DockPanel.SetDock(time, Dock.Right);
        meta.Children.Add(time);
        string language = ConversationLanguage.DisplayName(entry.Language);
        string who = entry.Mine ? "Tôi" : string.IsNullOrEmpty(entry.Speaker) ? language : $"Người {entry.Speaker} · {language}";
        meta.Children.Add(new TextBlock { Text = who, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = BrushFor(entry.Mine ? "AccentBrush" : "Ink2Brush") });
        content.Children.Add(meta);

        string translation = entry.Translation;
        string line = translation.Length > 0 ? translation : entry.State switch
        {
            ConversationEntryState.Recognizing => "Đang nhận lời nói…",
            ConversationEntryState.Translating => "Đang dịch…",
            ConversationEntryState.Failed => entry.Problem ?? "Không dịch được câu này.",
            _ => entry.Text
        };
        var result = new TextBlock
        {
            Text = line, FontSize = translation.Length > 0 ? 21 : 15, FontWeight = FontWeights.Medium, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 5, 0, 0), Foreground = BrushFor(entry.State == ConversationEntryState.Failed ? "DangerBrush" : "InkBrush")
        };
        content.Children.Add(result);
        if (entry.Text.Length > 0 && entry.Text != line)
        {
            TextBlock original = Small(entry.Text);
            original.FontSize = 13;
            original.Margin = new Thickness(0, 4, 0, 0);
            content.Children.Add(original);
        }

        var actions = new WrapPanel { Margin = new Thickness(0, 7, 0, 0) };
        var menu = new ContextMenu();
        if (entry.State == ConversationEntryState.Done && translation.Length > 0)
        {
            EntryAction(actions, menu, "Hiện to", () => ShowLarge(entry));
            EntryAction(actions, menu, "Đọc lại", () => _model.Repeat(entry.Id));
            EntryAction(actions, menu, "Chép", () => Copy(translation));
            result.MouseLeftButtonDown += (_, args) => { if (args.ClickCount == 2) ShowLarge(entry); };
        }
        else if (entry.State == ConversationEntryState.Failed && entry.Retryable)
            EntryAction(actions, menu, "Thử dịch lại", () => _model.Retry(entry.Id));
        if (actions.Children.Count > 0)
            content.Children.Add(actions);

        Border item = Card(content, 11);
        item.Background = BrushFor(entry.Mine ? "AccentSoftBrush" : "CardBrush");
        item.Margin = new Thickness(0, 0, 0, 7);
        if (menu.Items.Count > 0)
            item.ContextMenu = menu;
        return item;
    }

    private void EntryAction(Panel buttons, ContextMenu menu, string text, Action action)
    {
        var button = new Button
        {
            Style = (Style)FindResource("QuietButton"), Content = text, FontSize = 11,
            MinHeight = 24, Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 5, 0)
        };
        button.Click += (_, _) => action();
        buttons.Children.Add(button);
        var item = new MenuItem { Header = text };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    private void FollowLatest()
    {
        _following = true;
        _newLines.Visibility = Visibility.Collapsed;
        _transcript.ScrollToEnd();
    }

    private void ShowLarge(ConversationEntry entry)
    {
        var content = new DockPanel();
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 13, 0, 0) };
        DockPanel.SetDock(actions, Dock.Bottom);
        content.Children.Add(actions);
        Tool(actions, new Button(), "Chép bản dịch", () => Copy(entry.Translation));
        Tool(actions, new Button(), "Đọc lại", () => _model.Repeat(entry.Id));
        var text = new TextBlock { Text = entry.Translation, FontSize = 38, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
        content.Children.Add(new ScrollViewer { Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Dialog("Bản dịch", content, 650, 390).ShowDialog();
    }

    private void ShowSummary()
    {
        ConversationViewState current = _model.Snapshot;
        if (current.Meeting.Lines.Count == 0 || current.Settling)
            return;
        var content = new DockPanel();
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(actions, Dock.Bottom);
        content.Children.Add(actions);
        var summary = new TextBox
        {
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top
        };
        content.Children.Add(summary);
        Window dialog = Dialog("Tóm tắt cuộc họp", content, 650, 475);
        Button regenerate = new();
        Button copy = new();
        void DisplaySummary()
        {
            ConversationViewState view = _model.Snapshot;
            summary.Text = view.Summarizing ? "Đang tóm tắt cuộc họp…" : view.Meeting.Summary ?? view.Problem ?? "Chưa có tóm tắt.";
            copy.IsEnabled = !view.Summarizing && !string.IsNullOrWhiteSpace(view.Meeting.Summary);
            regenerate.IsEnabled = !view.Summarizing && !view.Settling && view.AccessActive;
        }
        async Task Generate()
        {
            Task work = _model.SummarizeAsync();
            DisplaySummary();
            await work;
            if (dialog.IsVisible)
                DisplaySummary();
        }
        regenerate.Content = "Tạo lại tóm tắt";
        regenerate.Margin = new Thickness(0, 0, 6, 0);
        regenerate.Click += async (_, _) => await Generate();
        actions.Children.Add(regenerate);
        Tool(actions, copy, "Chép tóm tắt", () => Copy(_model.Snapshot.Meeting.Summary ?? ""));
        dialog.Loaded += async (_, _) =>
        {
            DisplaySummary();
            if (string.IsNullOrWhiteSpace(current.Meeting.Summary))
                await Generate();
        };
        dialog.ShowDialog();
    }

    private void ShowSavedMeetings()
    {
        var content = new DockPanel();
        var list = new ListBox { DisplayMemberPath = "Label", BorderThickness = new Thickness(0), Background = BrushFor("CardBrush") };
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var hint = Small("");
        DockPanel.SetDock(hint, Dock.Top);
        content.Children.Add(hint);
        DockPanel.SetDock(actions, Dock.Bottom);
        content.Children.Add(actions);
        content.Children.Add(Card(list, 4));
        var dialog = Dialog("Cuộc họp đã lưu", content, 610, 420);
        void Populate()
        {
            SavedChoice[] choices;
            try
            {
                choices = _model.SavedMeetings().Select(meeting => new SavedChoice(meeting)).ToArray();
                hint.Text = choices.Length > 0 ? "Chọn cuộc họp để mở hoặc xóa." : "Chưa có cuộc họp nào được lưu trên máy.";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                choices = Array.Empty<SavedChoice>();
                hint.Text = "Không mở được thư mục cuộc họp. Kiểm tra quyền đọc trên máy.";
            }
            list.ItemsSource = choices;
            list.SelectedIndex = choices.Length > 0 ? 0 : -1;
            hint.Margin = new Thickness(0, 0, 0, 8);
        }
        void Open()
        {
            if (list.SelectedItem is not SavedChoice selected || !_model.Snapshot.AccessActive)
                return;
            _localNotice = "";
            _model.OpenMeeting(selected.Meeting);
            Refresh();
            dialog.Close();
        }
        var remove = new Button { Style = (Style)FindResource("DangerButton") };
        Tool(actions, remove, "Xóa…", () =>
        {
            if (list.SelectedItem is not SavedChoice selected || !_model.Snapshot.AccessActive)
                return;
            if (MessageBox.Show(dialog, $"Xóa cuộc họp {selected.Meeting.Title} khỏi máy?", "Xóa cuộc họp", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            {
                _model.DeleteMeeting(selected.Meeting);
                Populate();
            }
        });
        var open = new Button { Style = (Style)FindResource("AccentButton"), IsDefault = true };
        Tool(actions, open, "Mở cuộc họp", Open);
        list.SelectionChanged += (_, _) => open.IsEnabled = remove.IsEnabled = list.SelectedItem != null;
        list.MouseDoubleClick += (_, _) => Open();
        Populate();
        open.IsEnabled = remove.IsEnabled = list.SelectedItem != null;
        dialog.ShowDialog();
    }

    private sealed record SavedChoice(Meeting Meeting)
    {
        public string Label => string.IsNullOrWhiteSpace(Meeting.Topic)
            ? $"{Meeting.Title}  ·  {Meeting.Lines.Count} câu"
            : $"{Meeting.Topic}  ·  {Meeting.Title}  ·  {Meeting.Lines.Count} câu";
    }

    private void EditTopic()
    {
        var content = new DockPanel();
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(actions, Dock.Bottom);
        content.Children.Add(actions);
        var topic = new TextBox { Text = _model.Snapshot.Meeting.Topic ?? "", MaxLength = 180, VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(topic, "Chủ đề cuộc họp");
        content.Children.Add(topic);
        var dialog = Dialog("Chủ đề cuộc họp", content, 490, 215);
        Tool(actions, new Button(), "Hủy", dialog.Close);
        Tool(actions, new Button { Style = (Style)FindResource("AccentButton"), IsDefault = true }, "Lưu chủ đề", () =>
        {
            _model.SetTopic(topic.Text);
            Refresh();
            dialog.Close();
        });
        dialog.Loaded += (_, _) => { topic.Focus(); topic.SelectAll(); };
        dialog.ShowDialog();
    }

    private Window Dialog(string title, UIElement content, double width, double height)
    {
        var root = new DockPanel { Margin = new Thickness(20) };
        var heading = new TextBlock { Text = title, Style = (Style)FindResource("PageTitle"), Margin = new Thickness(0, 0, 0, 11) };
        DockPanel.SetDock(heading, Dock.Top);
        root.Children.Add(heading);
        root.Children.Add(content);
        var dialog = new Window
        {
            Owner = this, Title = title, Width = width, Height = height, MinWidth = 320, MinHeight = 190,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = root,
            Background = BrushFor("PageBrush"), Foreground = BrushFor("InkBrush")
        };
        dialog.SourceInitialized += (_, _) => WindowLook.Paper(new WindowInteropHelper(dialog).Handle);
        dialog.Loaded += (_, _) => ChatWindows.FitWindow(dialog, 320, 190);
        dialog.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
            {
                args.Handled = true;
                dialog.Close();
            }
        };
        return dialog;
    }

    private void Copy(string text)
    {
        if (text.Length == 0)
            return;
        try
        {
            Clipboard.SetText(text);
            Notice("Đã chép vào bộ nhớ tạm.");
        }
        catch (ExternalException)
        {
            Notice("Không chép được. Hãy thử lại.");
        }
    }

    private void Export()
    {
        Meeting meeting = _model.Snapshot.Meeting;
        if (meeting.Lines.Count == 0)
            return;
        var dialog = new SaveFileDialog { FileName = meeting.FileName, DefaultExt = ".txt", Filter = "Tệp văn bản (*.txt)|*.txt", AddExtension = true };
        if (dialog.ShowDialog(this) != true)
            return;
        try
        {
            File.WriteAllText(dialog.FileName, meeting.Transcript, new UTF8Encoding(false));
            Notice("Đã lưu biên bản.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Notice("Không lưu được biên bản. Kiểm tra quyền ghi của thư mục hoặc chọn nơi khác.");
        }
    }

    private void Notice(string notice)
    {
        _localNotice = notice;
        Refresh();
    }

    private static void Tool(Panel panel, Button button, string text, Action action)
    {
        button.Content = text;
        button.Margin = new Thickness(0, 0, 6, 5);
        button.Padding = new Thickness(10, 5, 10, 5);
        button.MinHeight = 30;
        button.Click += (_, _) => action();
        panel.Children.Add(button);
    }

    private Border Card(UIElement element, double padding) => new()
    {
        Style = (Style)FindResource("Card"), Padding = new Thickness(padding), Child = element
    };

    private TextBlock Small(string text) => new()
    {
        Text = text, FontSize = 11.5, Foreground = BrushFor("MutedBrush"), TextWrapping = TextWrapping.Wrap
    };

    private Brush BrushFor(string key) => (Brush)FindResource(key);

    private static bool IsMicrophoneProblem(string? problem) => problem != null &&
        (problem.Contains("micro", StringComparison.OrdinalIgnoreCase) || problem.Contains("micrô", StringComparison.OrdinalIgnoreCase));

    private static string Uppercase(string value) => char.ToUpper(value[0], CultureInfo.GetCultureInfo("vi-VN")) + value[1..];
}
