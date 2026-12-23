using System;
using System.Collections.Generic;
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
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Win32;
using TransLinguaWindows.Conversation;

namespace TransLinguaWindows;

/// <summary>
/// Hội thoại, the third tab of the main window, laid out like the phone's screen: the microphone's state and two menus,
/// the partner's language and the way of translating, the transcript, then Nghe and Tôi nói at the bottom.
/// It owns one model until MSTrans ends. Another tab keeps the meeting and the microphone; the window hidden stops the
/// microphone (the host calls <see cref="Stop"/>) and keeps the meeting.
/// </summary>
public sealed class ConversationView : UserControl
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
    private static readonly Choice<ConversationSource>[] Sources =
    {
        new(ConversationSource.Microphone, "Micrô"),
        new(ConversationSource.Computer, "Máy tính")
    };
    private const string SourceHint = "Micrô: nghe người ngồi quanh máy.\nMáy tính: nghe thẳng tiếng Windows đang phát (cuộc gọi Zalo, Zoom, video), đeo tai nghe vẫn dịch được. " +
        "Lượt của bạn vẫn giữ Tôi nói rồi nói vào micrô.\nĐổi được khi chưa bấm Nghe.";
    private static readonly Choice<ConversationVoice>[] Voices =
    {
        new(ConversationVoice.Windows, "Windows (miễn phí)"),
        new(ConversationVoice.OpenAi, "Marin (nữ, OpenAI)"),
        new(ConversationVoice.OpenAiMale, "Cedar (nam, OpenAI)"),
        new(ConversationVoice.GoogleFemale, "Aoede (nữ, Google)"),
        new(ConversationVoice.GoogleMale, "Charon (nam, Google)")
    };
    private static readonly Choice<ConversationQuality>[] Qualities =
    {
        new(ConversationQuality.Economy, "Tiết kiệm · GPT-6 Luna"),
        new(ConversationQuality.Best, "Chuẩn nhất · GPT-6.1 Sol")
    };

    private readonly ConversationModel _model;
    private readonly Action? _openSettings;
    private readonly Action<ConversationOptions>? _saveOptions;
    private readonly ScrollViewer _transcript = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = true };
    private readonly StackPanel _entries = new() { MaxWidth = 930 };
    private readonly Dictionary<string, TranscriptCard> _cards = new();
    private readonly TextBlock _state = new();
    private Border? _stateChip;
    private readonly TextBlock _title = new();
    private readonly TextBlock _cost = new();
    private readonly TextBlock _notice = new();
    private readonly TextBlock _pending = new();
    private readonly ProgressBar _meter = new() { Height = 3, Minimum = 0, Maximum = 1, Width = 90 };
    private readonly ComboBox _partner = new();
    private readonly ComboBox _engine = new();
    private readonly ComboBox _source = new();
    private readonly CheckBox _readAloud = new() { Content = "Đọc to" };
    private readonly Button _listen = new();
    private readonly Button _talk = new();
    private readonly Button _privacy = new();
    private readonly Button _newLines = new();
    private readonly ContextMenu _meeting = new();
    private readonly MenuItem _new = new() { Header = "Cuộc họp mới" };
    private readonly MenuItem _saved = new() { Header = "Cuộc họp đã lưu…" };
    private readonly MenuItem _topic = new() { Header = "Chủ đề cuộc họp…" };
    private readonly MenuItem _summary = new() { Header = "Tóm tắt cuộc họp…" };
    private readonly MenuItem _copy = new() { Header = "Chép biên bản" };
    private readonly MenuItem _export = new() { Header = "Xuất tệp…" };
    private readonly ContextMenu _extras = new();
    private readonly MenuItem _voice = new() { Header = "Giọng đọc" };
    private readonly MenuItem _trade = new() { Header = "Thuật ngữ đông lạnh, hoa quả", IsCheckable = true };
    private readonly List<MenuItem> _voiceChoices = new();
    private readonly List<MenuItem> _silenceChoices = new();
    private readonly List<MenuItem> _qualityChoices = new();
    private readonly DispatcherTimer _refresh;
    private ConversationOptions? _costFor;
    private Border? _empty;
    private ConversationEntry[] _rendered = Array.Empty<ConversationEntry>();
    private string _meetingId = "";
    // The names the user gave the room's voices, by their number, as the transcript now shows them.
    private IReadOnlyDictionary<string, string> _names = new Dictionary<string, string>();
    private string _namesShown = "";
    private Popup? _namePopup;
    private static readonly Brush[] VoiceBrushes = VoicePalette.Inks.Select(hex =>
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return (Brush)brush;
    }).ToArray();
    private string _localNotice = "";
    private int _dirty = 1;
    private bool _syncing;
    private bool _closed;
    private bool _following = true;
    private bool _latched;
    private PressSource? _press;
    private long _pressedAt;

    public ConversationView(ConversationModel model, Action? openSettings = null, Action<ConversationOptions>? saveOptions = null)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _openSettings = openSettings;
        _saveOptions = saveOptions;
        Content = BuildLayout();
        IsVisibleChanged += (_, _) =>
        {
            if (_closed)
                return;
            if (IsVisible)
            {
                _model.CheckAccess();
                Refresh();
            }
            else
                // Out of sight (another tab, the window hidden): a held or latched Tôi nói is translated as it stands.
                EndPressAndTurn();
        };
        // Also while another tab is shown, so the tab's label can say the microphone is on.
        _refresh = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(100) };
        _refresh.Tick += (_, _) =>
        {
            if (Interlocked.Exchange(ref _dirty, 0) == 0)
                return;
            Refresh();
            Updated?.Invoke();
        };
        _model.Changed += ModelChanged;
        _refresh.Start();
        Refresh();
    }

    /// <summary>Raised on the window's thread after the meeting or the microphone changed.</summary>
    public event Action? Updated;

    public bool MicrophoneOn
    {
        get
        {
            ConversationViewState state = _model.Snapshot;
            return state.Running || state.Starting;
        }
    }

    public void UpdateSettings(AppSettings settings)
    {
        _model.UpdateSettings(settings);
        // A key added or taken away changes what an hour costs.
        _costFor = null;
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
        Refresh();
    }

    /// <summary>MSTrans ends: the microphone stops, the meeting is written, the model is let go of.</summary>
    public void Close()
    {
        if (_closed)
            return;
        Stop();
        _closed = true;
        _model.Changed -= ModelChanged;
        _refresh.Stop();
        _model.Dispose();
    }

    /// <summary>The window came to the front: access may have changed meanwhile.</summary>
    public void HostActivated()
    {
        if (!_closed)
            _model.CheckAccess();
    }

    /// <summary>The window lost the keyboard: a held Tôi nói cannot be released here any more.</summary>
    public void HostDeactivated() => EndPressAndTurn();

    /// <summary>The window's keys while this tab is shown: Space is Tôi nói.</summary>
    public void HostKeyDown(KeyEventArgs args) => SpaceDown(args);

    public void HostKeyUp(KeyEventArgs args) => SpaceUp(args);

    /// <summary>The tab was opened: the keyboard goes to the transcript (arrows scroll it, Space is Tôi nói).</summary>
    public void TakeFocus() => _transcript.Focus();

    private UIElement BuildLayout()
    {
        var layout = new DockPanel();
        var header = new StackPanel();
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);

        // The microphone's state on the left; the meeting's and the options' menus on the right.
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        BuildOptionsMenu();
        BuildMeetingMenu();
        Button options = MenuButton("Tuỳ chọn", _extras);
        DockPanel.SetDock(options, Dock.Right);
        top.Children.Add(options);
        Button meeting = MenuButton("Cuộc họp", _meeting);
        meeting.Margin = new Thickness(0, 0, 6, 0);
        DockPanel.SetDock(meeting, Dock.Right);
        top.Children.Add(meeting);
        _state.Foreground = BrushFor("MutedBrush");
        _state.FontSize = 12;
        _state.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetLiveSetting(_state, AutomationLiveSetting.Polite);
        _stateChip = new Border
        {
            Background = BrushFor("Surface2Brush"), CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 5, 9, 5),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Child = _state
        };
        top.Children.Add(_stateChip);
        header.Children.Add(top);

        // Chosen before a meeting: who is spoken with and how; the voice and the rest are in Tuỳ chọn.
        // The three lists share the width; in a wide window they stop growing and the rest of the row stays empty.
        var preferences = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        preferences.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star), MaxWidth = 300 });
        preferences.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        preferences.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 230 });
        preferences.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        preferences.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star), MaxWidth = 230 });
        preferences.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        preferences.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        preferences.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.001, GridUnitType.Star) });
        preferences.Children.Add(Selector(_partner, "Tiếng đối tác", Languages, 0));
        preferences.Children.Add(Selector(_engine, "Cách dịch", Engines, 2));
        // Where the others are heard from: people around the computer, or a call or a video it plays.
        preferences.Children.Add(Selector(_source, "Nguồn nghe", Sources, 4));
        _source.ToolTip = SourceHint;
        ToolTipService.SetShowOnDisabled(_source, true);
        _readAloud.VerticalAlignment = VerticalAlignment.Bottom;
        _readAloud.Margin = new Thickness(0, 0, 0, 9);
        _readAloud.Checked += (_, _) => ApplyOptions();
        _readAloud.Unchecked += (_, _) => ApplyOptions();
        Grid.SetColumn(_readAloud, 6);
        preferences.Children.Add(_readAloud);
        header.Children.Add(preferences);

        var footer = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        _notice.FontSize = 12;
        _notice.TextWrapping = TextWrapping.Wrap;
        _notice.Margin = new Thickness(0, 0, 0, 6);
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
        _listen.MinWidth = 100;
        _listen.MinHeight = 52;
        _listen.FontSize = 14;
        _listen.Margin = new Thickness(0, 0, 8, 0);
        _listen.Click += async (_, _) => await ToggleListeningAsync();
        actions.Children.Add(_listen);
        _talk.MinHeight = 52;
        _talk.FontSize = 14;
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

        // Under the buttons, as on the phone: the meeting, what it has cost, and the microphone's level while it is on.
        var status = new DockPanel { Margin = new Thickness(2, 7, 0, 0) };
        _meter.VerticalAlignment = VerticalAlignment.Center;
        _meter.Margin = new Thickness(10, 0, 0, 0);
        AutomationProperties.SetName(_meter, "Mức âm thanh đang nghe");
        DockPanel.SetDock(_meter, Dock.Right);
        status.Children.Add(_meter);
        _title.FontSize = 11.5;
        _title.FontWeight = FontWeights.SemiBold;
        _title.Foreground = BrushFor("Ink2Brush");
        _title.Margin = new Thickness(0, 0, 10, 0);
        _cost.FontSize = 11;
        _cost.Foreground = BrushFor("MutedBrush");
        _cost.ToolTip = "Ước tính tham khảo, chưa đối chiếu hóa đơn. Phụ đề Dịch liền và giọng Google có thể có phí riêng.";
        var words = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(_title);
        words.Children.Add(_cost);
        status.Children.Add(words);
        footer.Children.Add(status);

        var transcriptArea = new Grid();
        _entries.Margin = new Thickness(10, 10, 10, 9);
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

    private FrameworkElement Selector<T>(ComboBox selector, string label, Choice<T>[] items, int column)
    {
        var field = new StackPanel();
        field.Children.Add(Small(label));
        selector.DisplayMemberPath = "Name";
        selector.SelectedValuePath = "Value";
        selector.ItemsSource = items;
        selector.Margin = new Thickness(0, 4, 0, 0);
        AutomationProperties.SetName(selector, label);
        selector.SelectionChanged += (_, _) => ApplyOptions();
        field.Children.Add(selector);
        Grid.SetColumn(field, column);
        return field;
    }

    private Button MenuButton(string text, ContextMenu menu)
    {
        var button = new Button
        {
            Content = text + "  ▾", FontSize = 12, MinHeight = 32, Padding = new Thickness(11, 5, 10, 5),
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(button, text);
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        button.Click += (_, _) => menu.IsOpen = true;
        return button;
    }

    private void BuildMeetingMenu()
    {
        _new.Click += (_, _) => { _localNotice = ""; _model.NewMeeting(); Refresh(); };
        _saved.Click += (_, _) => ShowSavedMeetings();
        _topic.Click += (_, _) => EditTopic();
        _summary.Click += (_, _) => ShowSummary();
        _copy.Click += (_, _) => Copy(_model.Snapshot.Meeting.Transcript);
        _export.Click += (_, _) => Export();
        _meeting.Items.Add(_new);
        _meeting.Items.Add(_saved);
        _meeting.Items.Add(_topic);
        _meeting.Items.Add(new Separator());
        _meeting.Items.Add(_summary);
        _meeting.Items.Add(_copy);
        _meeting.Items.Add(_export);
    }

    private void BuildOptionsMenu()
    {
        foreach (Choice<ConversationVoice> choice in Voices)
        {
            var item = new MenuItem { Header = choice.Name, IsCheckable = true, Tag = choice.Value };
            item.Click += (_, _) => ApplyOptions(voice: choice.Value);
            _voiceChoices.Add(item);
            _voice.Items.Add(item);
        }
        _extras.Items.Add(_voice);
        var quality = new MenuItem { Header = "Dịch lời đối phương" };
        foreach (Choice<ConversationQuality> choice in Qualities)
        {
            var item = new MenuItem { Header = choice.Name, IsCheckable = true, Tag = choice.Value };
            item.Click += (_, _) => ApplyOptions(quality: choice.Value);
            _qualityChoices.Add(item);
            quality.Items.Add(item);
        }
        _extras.Items.Add(quality);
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
        _extras.Items.Add(new Separator());
        var speedLog = new MenuItem { Header = "Sao chép nhật ký tốc độ" };
        speedLog.Click += (_, _) => Copy(_model.SpeedLogText, "Đã chép nhật ký tốc độ.");
        _extras.Items.Add(speedLog);
        if (_openSettings != null)
        {
            var settings = new MenuItem { Header = "Cài đặt Hội thoại…" };
            settings.Click += (_, _) => _openSettings();
            _extras.Items.Add(settings);
        }
    }

    private void ApplyOptions(double? silence = null, ConversationQuality? quality = null, ConversationVoice? voice = null)
    {
        if (_syncing || _partner.SelectedValue is not string partner || _engine.SelectedValue is not ConversationEngine engine
            || _source.SelectedValue is not ConversationSource source)
            return;
        ConversationOptions previous = _model.Snapshot.Options;
        var options = new ConversationOptions(engine, partner, _readAloud.IsChecked == true, voice ?? previous.Voice, _trade.IsChecked,
            silence ?? previous.Silence, quality ?? previous.Quality, source);
        if (options == previous)
        {
            // A ticked choice clicked again stays ticked.
            Refresh();
            return;
        }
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
        Refresh();
    }

    private void SpaceDown(KeyEventArgs args)
    {
        if (_closed || args.Key != Key.Space || (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0 ||
            ExcludesSpace(args.OriginalSource as IInputElement) || ExcludesSpace(Keyboard.FocusedElement))
            return;
        // Space is reserved for the turn. A focused Nghe button must not start room capture if Tôi nói is unavailable.
        args.Handled = true;
        if (!args.IsRepeat)
            BeginPress(PressSource.Space);
    }

    private void SpaceUp(KeyEventArgs args)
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
        if (_closed)
            return;
        ConversationViewState state = _model.Snapshot;
        _syncing = true;
        _partner.SelectedValue = state.Options.PartnerCode;
        _engine.SelectedValue = state.Options.Engine;
        _source.SelectedValue = state.Options.Source;
        _readAloud.IsChecked = state.Options.ReadAloud;
        _trade.IsChecked = state.Options.Trade;
        foreach (MenuItem item in _voiceChoices)
            item.IsChecked = (ConversationVoice)item.Tag == state.Options.Voice;
        foreach (MenuItem item in _silenceChoices)
            item.IsChecked = Math.Abs((double)item.Tag - state.Options.Silence) < 0.01;
        foreach (MenuItem item in _qualityChoices)
            item.IsChecked = (ConversationQuality)item.Tag == state.Options.Quality;
        _syncing = false;

        bool capturing = state.Running || state.Starting;
        bool idle = !capturing && !state.Settling;
        bool computer = state.Options.Source == ConversationSource.Computer;
        _state.Text = !state.AccessActive ? "Chưa cấp quyền" : state.Starting ? (computer ? "Đang mở tiếng máy tính" : "Đang mở micrô")
            : state.Talking ? "Đang nghe bạn" : state.Speaking ? "Đang đọc bản dịch"
            : state.Listening ? (computer ? "Đang nghe máy tính" : "Đang nghe phòng")
            : state.Running ? (computer ? "Đang nghe máy tính" : "Micrô đang bật")
            : state.Settling ? "Đang xử lý" : computer ? "Nghe máy tính đang tắt" : "Micrô đang tắt";
        // The chip's colour goes with its words: quiet while nothing is heard, the brand's green while the room is
        // heard or a translation read, red while the user's own turn is recorded.
        bool live = state.AccessActive && (state.Starting || state.Speaking || state.Listening || state.Running);
        bool recording = state.AccessActive && !state.Starting && state.Talking;
        _state.Foreground = BrushFor(recording ? "DangerBrush" : live ? "AccentBrush" : "MutedBrush");
        if (_stateChip != null)
            _stateChip.Background = BrushFor(recording ? "DangerSoftBrush" : live ? "AccentSoftBrush" : "Surface2Brush");
        // As on the phones: the partners' language can be changed while listening (a wrong guess of
        // "Tự động" is put right without stopping the meeting). Only the engine stays for a session.
        _partner.IsEnabled = !state.Settling && state.AccessActive;
        _engine.IsEnabled = idle && state.AccessActive;
        _source.IsEnabled = idle && state.AccessActive;
        _readAloud.ToolTip = computer
            ? "Đọc to bản dịch lời đối tác. Nên đeo tai nghe: chỉ bạn nghe bản dịch, micrô của cuộc gọi không thu lại tiếng đọc."
            : "Đọc to bản dịch lời đối tác. Máy đọc lúc phòng ngừng nói, để micrô không nghe lại tiếng loa.";
        _voice.IsEnabled = state.AccessActive;
        _voice.ToolTip = state.Options.Engine == ConversationEngine.Live
            ? "Dịch liền đọc lời bạn bằng giọng của dịch vụ. Lời đối tác được đọc bằng giọng chọn ở đây, lúc phòng ngừng nói."
            : "Windows dùng giọng đã cài trên máy (miễn phí). Marin, Cedar cần API key OpenAI; Aoede, Charon cần key Google.";
        _trade.IsEnabled = state.AccessActive;
        foreach (MenuItem item in _silenceChoices)
            item.IsEnabled = state.AccessActive;
        foreach (MenuItem item in _qualityChoices)
            item.IsEnabled = state.AccessActive;
        if (_costFor != state.Options)
        {
            _costFor = state.Options;
            (double hourly, bool withOpenAi) = _model.HourlyCost;
            _cost.ToolTip = (state.Options.Engine == ConversationEngine.Soniox
                    ? $"Chi phí {(withOpenAi ? "Soniox và OpenAI" : "Soniox")} với lựa chọn hiện tại: {CostMeter.Text(hourly)} mỗi giờ họp."
                    : $"Chi phí OpenAI với lựa chọn hiện tại: {CostMeter.Text(hourly)} mỗi giờ có người nói. Khoảng lặng không tính tiền.")
                + "\nƯớc tính tham khảo, chưa đối chiếu hóa đơn. Giọng Google có thể có phí riêng.";
        }
        _readAloud.IsEnabled = state.AccessActive;
        _listen.IsEnabled = state.AccessActive && (capturing || !state.Settling);
        _listen.Content = capturing ? "Dừng" : "Nghe";
        _listen.ToolTip = computer
            ? capturing ? "Dừng nghe tiếng máy tính" : "Bắt đầu nghe tiếng máy tính đang phát (cuộc gọi, video)"
            : capturing ? "Dừng dùng micrô" : "Bắt đầu nghe qua micrô mặc định";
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
        _topic.IsEnabled = state.AccessActive;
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
            CloseNameForm();
        }
        // A voice was named (or its name taken back): every sentence of it is written again.
        string names = state.Meeting.SpeakerNames == null ? "" :
            string.Join("\n", state.Meeting.SpeakerNames.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "=" + pair.Value));
        bool unchanged = state.Entries.SequenceEqual(_rendered);
        bool renamed = names != _namesShown;
        if (renamed)
        {
            _namesShown = names;
            _names = state.Meeting.SpeakerNames ?? new Dictionary<string, string>();
            foreach (TranscriptCard card in _cards.Values) _entries.Children.Remove(card.Root);
            _cards.Clear();
            _rendered = Array.Empty<ConversationEntry>();
            if (_empty != null && state.Entries.Count == 0) return;
        }
        else if (_empty != null && unchanged)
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
        else if (!(renamed && unchanged))
            // Only a name changed: the user stays where they were reading, and nothing new is announced.
            _newLines.Visibility = Visibility.Visible;
    }

    // The phone's "Cách dùng", short: what to press, and where the choices that are not on screen went.
    private Border BuildEmptyState()
    {
        var content = new StackPanel();
        content.Children.Add(new TextBlock { Text = "Bắt đầu hội thoại", FontFamily = (FontFamily)FindResource("TitleFont"), FontSize = 18, FontWeight = FontWeights.SemiBold });
        content.Children.Add(Step("Nghe", ": bấm rồi để máy gần người nói. Lời đối tác hiện ở đây bằng tiếng Việt."));
        content.Children.Add(Step("Tôi nói", ": giữ nút hoặc phím Space trong lúc nói, thả ra để dịch. Hoặc bấm nhanh một lần, nói xong bấm lại."));
        content.Children.Add(Step("Nguồn nghe", ": Micrô để nghe người ngồi quanh máy. Máy tính để dịch cuộc gọi Zalo, Zoom hay video đang phát, đeo tai nghe vẫn được."));
        content.Children.Add(Step("Cuộc họp", ": cuộc họp mới, đã lưu, tóm tắt, chép biên bản. Tuỳ chọn: giọng đọc, khoảng ngừng cuối câu."));
        return new Border { Padding = new Thickness(8, 12, 8, 12), Child = content };
    }

    private TextBlock Step(string lead, string rest)
    {
        TextBlock step = Small("");
        step.Inlines.Clear();
        step.Inlines.Add(new Run(lead) { FontWeight = FontWeights.SemiBold, Foreground = BrushFor("InkBrush") });
        step.Inlines.Add(new Run(rest));
        step.FontSize = 13;
        step.LineHeight = 19;
        step.Margin = new Thickness(0, 8, 0, 0);
        step.MaxWidth = 520;
        step.HorizontalAlignment = HorizontalAlignment.Left;
        return step;
    }

    private Border BuildEntry(ConversationEntry entry)
    {
        var content = new StackPanel();
        var meta = new DockPanel();
        TextBlock time = Small(Meeting.Local(entry.At).ToString("HH:mm", CultureInfo.InvariantCulture));
        DockPanel.SetDock(time, Dock.Right);
        meta.Children.Add(time);
        string language = ConversationLanguage.DisplayName(entry.Language);
        // A voice Soniox told apart: the name the user gave it, or its number in this meeting.
        bool told = !entry.Mine && !string.IsNullOrEmpty(entry.Speaker);
        string? name = told && _names.TryGetValue(entry.Speaker!, out string? given) ? given : null;
        string who = entry.Mine ? "Tôi" : !told ? language : $"{name ?? "Người " + entry.Speaker} · {language}";
        // Still being said: shown as it is heard, lighter, until the sentence ends and its translation is made.
        bool hearing = entry.State == ConversationEntryState.Preview;
        if (hearing)
            who += " · đang nghe";
        // Who speaks, in their colour and in words: the user in the brand's green; a voice told apart in its own
        // colour, the same wherever it speaks, and a click on it names it; any other partner in terracotta.
        Brush ink = entry.Mine ? BrushFor("AccentBrush")
            : VoicePalette.Index(entry.Speaker, _names) is int voice ? VoiceBrushes[voice] : BrushFor("PartnerBrush");
        if (told)
        {
            string number = entry.Speaker!;
            var label = new Button
            {
                Style = (Style)FindResource("QuietButton"), Content = who, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = ink,
                MinHeight = 0, Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(-6, -2, 0, -2),
                HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "Bấm để đặt tên cho người nói này"
            };
            AutomationProperties.SetHelpText(label, "Đặt tên cho người nói này");
            label.Click += (_, _) => OpenNameForm(label, number);
            meta.Children.Add(label);
        }
        else
            meta.Children.Add(new TextBlock { Text = who, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = ink });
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
            Text = line, FontSize = translation.Length > 0 ? 20 : 15, FontWeight = FontWeights.Medium, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 5, 0, 0),
            Foreground = BrushFor(entry.State == ConversationEntryState.Failed ? "DangerBrush" : hearing ? "Ink2Brush" : "InkBrush")
        };
        // Each line in its own language: the translation in the one it was made into, the words heard in theirs.
        TextLanguage.Apply(result, line, translation.Length > 0 ? entry.Target : entry.Language);
        content.Children.Add(result);
        if (entry.Text.Length > 0 && entry.Text != line)
        {
            TextBlock original = Small(entry.Text);
            TextLanguage.Apply(original, entry.Text, entry.Language);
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

        // On the transcript's white sheet: the user's own turns on the soft green, the others' with no box of their
        // own (a card inside a card says nothing more).
        var item = new Border
        {
            Padding = new Thickness(12, 10, 12, 10), CornerRadius = new CornerRadius(10), Child = content,
            Background = entry.Mine ? BrushFor("AccentSoftBrush") : Brushes.Transparent,
            Margin = new Thickness(0, 0, 0, 6)
        };
        if (menu.Items.Count > 0)
            item.ContextMenu = menu;
        return item;
    }

    // Who a voice is, asked beside its name: typed, or a name already given (the same person heard again under a
    // new number), or the name taken back. Enter saves, Esc and a click elsewhere leave it as it was.
    private void OpenNameForm(FrameworkElement anchor, string number)
    {
        CloseNameForm();
        string? current = _names.TryGetValue(number, out string? given) ? given : null;
        string[] others = _names.Values.Where(name => name != current).Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.CurrentCulture).ToArray();
        var popup = new Popup
        {
            AllowsTransparency = true, StaysOpen = false, PopupAnimation = PopupAnimation.Fade,
            // Beside the name, but held by the transcript: the sentence's own card is built again as it changes.
            PlacementTarget = _transcript, Placement = PlacementMode.Relative
        };
        // The sheet's edge under the first letter of the name (the sheet has a margin of 10 for its shadow).
        Point at = anchor.TranslatePoint(new Point(-4, anchor.ActualHeight + 2), _transcript);
        popup.HorizontalOffset = at.X;
        popup.VerticalOffset = at.Y;
        Border form = BuildNameForm(number, current, others, name =>
        {
            popup.IsOpen = false;
            _model.NameSpeaker(number, name);
        });
        // Room for the shadow around the sheet.
        form.Margin = new Thickness(10, 4, 10, 14);
        form.Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Direction = 270, Opacity = 0.16, Color = Colors.Black };
        popup.Child = form;
        popup.PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape) return;
            args.Handled = true;
            popup.IsOpen = false;
        };
        popup.Opened += (_, _) =>
        {
            if (form.Tag is TextBox box)
            {
                box.Focus();
                box.SelectAll();
            }
        };
        popup.Closed += (_, _) => { if (ReferenceEquals(_namePopup, popup)) _namePopup = null; };
        _namePopup = popup;
        popup.IsOpen = true;
    }

    private void CloseNameForm()
    {
        if (_namePopup != null) _namePopup.IsOpen = false;
        _namePopup = null;
    }

    // The form itself (its Tag is the name box, to put the caret in).
    internal Border BuildNameForm(string number, string? current, IReadOnlyList<string> others, Action<string> save)
    {
        var content = new StackPanel { Width = 264 };
        content.Children.Add(new TextBlock { Text = $"Người {number} là ai?", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = BrushFor("InkBrush") });
        var box = new TextBox { Text = current ?? "", MaxLength = 24, FontSize = 14, Margin = new Thickness(0, 10, 0, 0) };
        AutomationProperties.SetName(box, $"Tên của Người {number}");
        box.KeyDown += (_, args) =>
        {
            if (args.Key != Key.Enter) return;
            args.Handled = true;
            save(box.Text);
        };
        content.Children.Add(box);
        if (others.Count > 0)
        {
            TextBlock again = Small("Hoặc là người đã có tên");
            again.Margin = new Thickness(0, 10, 0, 4);
            content.Children.Add(again);
            var known = new WrapPanel();
            foreach (string other in others)
            {
                var pick = new Button { Content = other, FontSize = 12, MinHeight = 28, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 6) };
                pick.Click += (_, _) => save(other);
                known.Children.Add(pick);
            }
            content.Children.Add(known);
        }
        var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        var keep = new Button { Style = (Style)FindResource("AccentButton"), Content = "Lưu", MinWidth = 76, MinHeight = 32, Padding = new Thickness(14, 4, 14, 4) };
        keep.Click += (_, _) => save(box.Text);
        DockPanel.SetDock(keep, Dock.Right);
        row.Children.Add(keep);
        if (current != null)
        {
            var remove = new Button { Style = (Style)FindResource("QuietButton"), Content = "Bỏ tên", MinHeight = 32, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(-8, 0, 0, 0) };
            remove.Click += (_, _) => save("");
            DockPanel.SetDock(remove, Dock.Left);
            row.Children.Add(remove);
        }
        content.Children.Add(row);
        TextBlock note = Small($"Ví dụ: Anh Vương. Tên hiện thay cho “Người {number}” trên màn hình, trong biên bản và giúp bản dịch xưng hô đúng.");
        note.TextWrapping = TextWrapping.Wrap;
        note.Margin = new Thickness(0, 10, 0, 0);
        content.Children.Add(note);
        return new Border
        {
            Background = BrushFor("CardBrush"), BorderBrush = BrushFor("LineBrush"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(14), Child = content, Tag = box
        };
    }

    private void EntryAction(Panel buttons, ContextMenu menu, string text, Action action)
    {
        var button = new Button
        {
            Style = (Style)FindResource("QuietButton"), Content = text, FontSize = 12,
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
        TextLanguage.Apply(text, entry.Translation, entry.Target);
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
        Window? owner = Window.GetWindow(this);
        var dialog = new Window
        {
            Owner = owner, Title = title, Width = width, Height = height, MinWidth = 320, MinHeight = 190, ShowInTaskbar = false,
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen, Content = root,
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

    private void Copy(string text, string done = "Đã chép vào bộ nhớ tạm.")
    {
        if (text.Length == 0)
            return;
        try
        {
            Clipboard.SetText(text);
            Notice(done);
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
        Window? owner = Window.GetWindow(this);
        if ((owner != null ? dialog.ShowDialog(owner) : dialog.ShowDialog()) != true)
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
