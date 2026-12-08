using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace TransLinguaWindows;

public partial class SettingsWindow : Window
{
	private AppSettings _current;

	private readonly Func<ShortcutBinding, ShortcutBinding, string?> _activateShortcuts;

	private readonly Action<AppSettings> _persistSettings;

	private readonly Func<AppSettings> _reloadSettings;

	private readonly Action? _suspendShortcuts;

	private readonly Func<AppSettings, string?>? _activateAll;

	private ShortcutBinding _readShortcut;

	private ShortcutBinding _writeShortcut;

	private Button? _captureButton;

	private bool _loading = true;

	private bool _connectionDirty;

	private readonly PasswordBox _sonioxKey = new();
	private readonly PasswordBox _googleKey = new();
	private readonly TextBlock _sonioxStatus = new();
	private readonly TextBlock _googleStatus = new();
	private readonly Button _removeSoniox = new();
	private readonly Button _removeGoogle = new();
	private readonly Button _checkSoniox = new();
	private readonly Button _checkGoogle = new();
	private readonly Border _conversationKeys = new();
	private bool _clearSoniox;
	private bool _clearGoogle;

	/// <summary>The last key tried for each service and what the service said: shown while that key is still the one in question.</summary>
	private (string Key, Conversation.KeyCheck.Result Result)? _sonioxChecked;
	private (string Key, Conversation.KeyCheck.Result Result)? _googleChecked;
	private readonly CancellationTokenSource _keyChecks = new();

	private CancellationTokenSource? _connectionTest;

	public AppSettings? SavedSettings { get; private set; }

	public SettingsWindow(AppSettings settings, Func<ShortcutBinding, ShortcutBinding, string?> activateShortcuts, Action<AppSettings>? persistSettings = null, Func<AppSettings>? reloadSettings = null, Action? suspendShortcuts = null, Func<AppSettings, string?>? activateAll = null)
	{
		InitializeComponent();
		_current = settings.Clone();
		_current.Normalize();
		settings = _current;
		_activateShortcuts = activateShortcuts;
		_persistSettings = persistSettings ?? new Action<AppSettings>(SettingsStore.Save);
		_reloadSettings = reloadSettings ?? new Func<AppSettings>(SettingsStore.Load);
		_suspendShortcuts = suspendShortcuts;
		_activateAll = activateAll;
		_readShortcut = settings.ReadShortcut.Clone();
		_writeShortcut = settings.WriteShortcut.Clone();
		_loading = true;
		OpenAiKeyBox.Password = settings.OpenAiKey;
		SetCheckboxes(_readShortcut, ReadCtrl, ReadAlt, ReadShift, ReadWin);
		SetCheckboxes(_writeShortcut, WriteCtrl, WriteAlt, WriteShift, WriteWin);
		QuickReadTargetCombo.ItemsSource = LanguageCatalog.All;
		QuickWriteTargetCombo.ItemsSource = new Language[1] { LanguageCatalog.Partner }.Concat(LanguageCatalog.All).ToList();
		QuickReadTargetCombo.SelectedValue = settings.ReadTarget;
		QuickWriteTargetCombo.SelectedValue = settings.WriteTarget;
		ToneSettingCombo.ItemsSource = MainWindow.Tones.Select(((string Code, string Name) x) => new Choice(x.Code, x.Name)).ToArray();
		ToneSettingCombo.SelectedValue = settings.Tone;
		GenderCombo.ItemsSource = new Choice[3]
		{
			new Choice("0", "Không nêu"),
			new Choice("1", "Nam"),
			new Choice("2", "Nữ")
		};
		GenderCombo.SelectedValue = settings.Gender.ToString(System.Globalization.CultureInfo.InvariantCulture);
		AddressingBox.Text = settings.Addressing;
		ProfileBox.Text = settings.Profile;
		MeaningCheck.IsChecked = settings.MeaningCheckEnabled;
		ModelCombo.ItemsSource = new Choice[2]
		{
			new Choice(AppSettings.SolModel, AssistantClient.ModelLabel(AppSettings.SolModel)),
			new Choice(AppSettings.LunaModel, AssistantClient.ModelLabel(AppSettings.LunaModel))
		};
		ModelCombo.SelectedValue = settings.Model;
		SelectionButtonCheck.IsChecked = settings.SelectionButtonEnabled;
		DraftCheck.IsChecked = settings.DraftTranslateEnabled;
		FastReplaceCheck.IsChecked = settings.FastReplaceOutgoing;
		AutoCopyQuickCheck.IsChecked = settings.AutoCopyQuickResult;
		NumberCheck.IsChecked = settings.NumberCheckEnabled;
		ContextEnabledCheck.IsChecked = settings.ContextEnabled;
		ContextMessageLimitCombo.ItemsSource = new int[9] { 3, 5, 8, 10, 12, 15, 20, 30, 40 };
		ContextMessageLimitCombo.SelectedItem = settings.ContextMessageLimit;
		if (ContextMessageLimitCombo.SelectedItem == null)
		{
			ContextMessageLimitCombo.SelectedItem = 12;
		}
		BackgroundCheck.IsChecked = settings.BackgroundContextEnabled;
		TradeTermsCheck.IsChecked = settings.TradeTermsEnabled;
		GlossaryBox.Text = settings.GlossaryText;
		AddConversationCredentials();
		_loading = false;
		UpdateExperienceFields();
		RefreshCredentialState();
		RefreshShortcutPreview();
		SelectTab(AssistantClient.HasKey(settings));
	}

	private sealed record Choice(string Code, string Name);

	public void OpenConversationConnection()
	{
		SelectTab(shortcuts: false);
		Loaded += (_, _) => _conversationKeys.BringIntoView();
	}

	private void AddConversationCredentials()
	{
		_conversationKeys.Style = (Style)FindResource("Card");
		_conversationKeys.Padding = new Thickness(17);
		_conversationKeys.Margin = new Thickness(0, 0, 0, 12);
		var content = new StackPanel();
		content.Children.Add(new TextBlock { Text = "Kết nối Hội thoại", FontSize = 15, FontWeight = FontWeights.SemiBold });
		var help = CredentialNote("Windows mã hoá các key riêng trên tài khoản này. Bạn có thể dùng key do chủ ứng dụng cấp nếu đã có quyền.");
		help.Margin = new Thickness(0, 5, 0, 0);
		content.Children.Add(help);
		AddProvider(content, "Soniox API key", _sonioxKey, _sonioxStatus, _checkSoniox, _removeSoniox, () => _clearSoniox = true);
		AddProvider(content, "Google Cloud Text-to-Speech API key", _googleKey, _googleStatus, _checkGoogle, _removeGoogle, () => _clearGoogle = true);
		var micPrivacy = new Button
		{
			Content = "Quyền micrô trong Windows…", HorizontalAlignment = HorizontalAlignment.Left,
			Margin = new Thickness(0, 12, 0, 0), FontSize = 11
		};
		micPrivacy.Click += (_, _) =>
		{
			if (!OpenMicrophonePrivacy())
				ErrorText.Text = "Trong Cài đặt Windows, mở Quyền riêng tư → Micrô và bật quyền cho ứng dụng máy tính.";
		};
		content.Children.Add(micPrivacy);
		_conversationKeys.Child = content;
		ConnectionPanel.Children.Insert(ConnectionPanel.Children.IndexOf((UIElement)ConnectionSaveButton.Parent), _conversationKeys);
	}

	private void AddProvider(StackPanel panel, string label, PasswordBox key, TextBlock status, Button check, Button remove, Action markRemoval)
	{
		panel.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 13, 0, 6) });
		key.ToolTip = "Nhập key mới khi cần thay đổi. Key đã lưu vẫn được giữ nếu để trống.";
		System.Windows.Automation.AutomationProperties.SetName(key, label);
		key.PasswordChanged += (_, _) =>
		{
			if (_loading)
				return;
			if (key == _sonioxKey)
				_clearSoniox = false;
			else
				_clearGoogle = false;
			Credential_Changed(key, new RoutedEventArgs());
			RefreshConversationCredentials();
		};
		panel.Children.Add(key);
		status.Foreground = (Brush)FindResource("MutedBrush");
		status.FontSize = 11;
		status.Margin = new Thickness(0, 6, 0, 0);
		status.TextWrapping = TextWrapping.Wrap;
		// What a check found is read out by a screen reader as it changes.
		System.Windows.Automation.AutomationProperties.SetLiveSetting(status, System.Windows.Automation.AutomationLiveSetting.Polite);
		panel.Children.Add(status);
		var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
		check.Content = "Kiểm tra key";
		check.ToolTip = "Thử key này với dịch vụ ngay bây giờ, chưa cần lưu.";
		check.FontSize = 11;
		check.Padding = new Thickness(8, 5, 8, 5);
		check.MinHeight = 28;
		check.Margin = new Thickness(0, 0, 8, 0);
		System.Windows.Automation.AutomationProperties.SetName(check, "Kiểm tra " + label);
		check.Click += (_, _) => CheckProviderKey(soniox: key == _sonioxKey);
		actions.Children.Add(check);
		remove.Content = "Xóa key riêng";
		remove.Style = (Style)FindResource("DangerButton");
		remove.FontSize = 11;
		remove.Padding = new Thickness(8, 5, 8, 5);
		remove.MinHeight = 28;
		remove.Click += (_, _) =>
		{
			_loading = true;
			key.Clear();
			_loading = false;
			markRemoval();
			Credential_Changed(remove, new RoutedEventArgs());
			RefreshConversationCredentials();
		};
		actions.Children.Add(remove);
		panel.Children.Add(actions);
	}

	/// <summary>The key a meeting would use if the connection were saved now: the one typed, else the one kept, else the owner's.</summary>
	private string CandidateKey(bool soniox)
	{
		string typed = (soniox ? _sonioxKey : _googleKey).Password.Trim();
		if (typed.Length > 0)
			return typed;
		string own = (soniox ? _clearSoniox : _clearGoogle) ? "" : soniox ? _current.SonioxKey : _current.GoogleKey;
		if (own.Length > 0)
			return own;
		return (soniox ? AccessService.Shared.OwnerSonioxKey : AccessService.Shared.OwnerGoogleKey)?.Trim() ?? "";
	}

	/// <summary>Tries the key with the service itself, without saving it: the answer stays under the box.</summary>
	private async void CheckProviderKey(bool soniox)
	{
		TextBlock status = soniox ? _sonioxStatus : _googleStatus;
		Button check = soniox ? _checkSoniox : _checkGoogle;
		string key = CandidateKey(soniox);
		if (key.Length == 0)
		{
			status.Foreground = (Brush)FindResource("DangerBrush");
			status.Text = "Chưa có key để kiểm tra. Dán key vào ô phía trên trước.";
			return;
		}
		check.IsEnabled = false;
		status.Foreground = (Brush)FindResource("MutedBrush");
		status.Text = "Đang kiểm tra key…";
		Conversation.KeyCheck.Result result;
		try
		{
			result = soniox
				? await Conversation.KeyCheck.SonioxAsync(key, _keyChecks.Token)
				: await Conversation.KeyCheck.GoogleAsync(key, _keyChecks.Token);
		}
		catch (OperationCanceledException)
		{
			return;
		}
		catch (Exception error)
		{
			DiagnosticLog.Error("settings.key_check.failed", error, soniox ? "provider=soniox" : "provider=google");
			result = new Conversation.KeyCheck.Result(Conversation.KeyCheck.Outcomes.Network, "Không kiểm tra được lúc này. Thử lại sau ít phút.");
		}
		finally
		{
			check.IsEnabled = true;
		}
		DiagnosticLog.Info("settings.key_check", $"provider={(soniox ? "soniox" : "google")} outcome={result.Outcome} detail={result.Detail}");
		if (soniox)
			_sonioxChecked = (key, result);
		else
			_googleChecked = (key, result);
		RefreshConversationCredentials();
	}

	private TextBlock CredentialNote(string text) => new()
	{
		Text = text, Foreground = (Brush)FindResource("MutedBrush"), FontSize = 11
	};

	internal static bool OpenMicrophonePrivacy()
	{
		try
		{
			using Process? settings = Process.Start(new ProcessStartInfo("ms-settings:privacy-microphone") { UseShellExecute = true });
			return true;
		}
		catch (Exception error) when (error is Win32Exception or InvalidOperationException)
		{
			return false;
		}
	}

	private void RefreshConversationCredentials()
	{
		ProviderState(_sonioxStatus, _removeSoniox, _current.ProtectedSonioxKey, _current.SonioxKey, AccessService.Shared.OwnerSonioxKey, _clearSoniox,
			_sonioxKey.Password.Trim().Length > 0, CandidateKey(soniox: true), _sonioxChecked);
		ProviderState(_googleStatus, _removeGoogle, _current.ProtectedGoogleKey, _current.GoogleKey, AccessService.Shared.OwnerGoogleKey, _clearGoogle,
			_googleKey.Password.Trim().Length > 0, CandidateKey(soniox: false), _googleChecked);
	}

	private void ProviderState(TextBlock state, Button remove, string encrypted, string ownKey, string? ownerKey, bool pendingRemoval,
		bool typed, string candidate, (string Key, Conversation.KeyCheck.Result Result)? tried)
	{
		remove.IsEnabled = encrypted.Length > 0 && !pendingRemoval;
		(string text, string brush) = ProviderStateText(encrypted, ownKey, ownerKey, pendingRemoval, typed, candidate, tried);
		state.Text = text;
		state.Foreground = (Brush)FindResource(brush);
	}

	/// <summary>
	/// The line under a key's box and its colour. What a check found is shown for as long as the key it
	/// tried is still the one a meeting would use; a key typed since is new, and says so.
	/// </summary>
	internal static (string Text, string Brush) ProviderStateText(string encrypted, string ownKey, string? ownerKey, bool pendingRemoval,
		bool typed, string candidate, (string Key, Conversation.KeyCheck.Result Result)? tried)
	{
		if (tried is { } found && candidate.Length > 0 && found.Key == candidate)
		{
			if (!found.Result.Works)
				return (found.Result.Message, "DangerBrush");
			string next = typed ? " Bấm Lưu cài đặt để dùng key này."
				: pendingRemoval || ownKey.Length == 0 ? " Đây là key do chủ ứng dụng cấp."
				: "";
			return (found.Result.Message + next, "AccentBrush");
		}
		string text = typed ? "Key mới, chưa lưu. Bấm Kiểm tra key để thử, rồi bấm Lưu cài đặt."
			: pendingRemoval ? "Sẽ xóa key riêng khi lưu kết nối."
			: ownKey.Length > 0 ? "Đã lưu key riêng trên máy. Bấm Kiểm tra key để biết key còn dùng được không."
			: encrypted.Length > 0 ? "Windows không mở được key đã lưu. Hãy nhập lại trên tài khoản này."
			: !string.IsNullOrWhiteSpace(ownerKey) ? "Đang dùng key do chủ ứng dụng cấp."
			: "Chưa có key.";
		return (text, "MutedBrush");
	}

	private string SelectedModel()
	{
		return (ModelCombo.SelectedValue as string) ?? _current.Model;
	}

	private static void SetCheckboxes(ShortcutBinding binding, CheckBox ctrl, CheckBox alt, CheckBox shift, CheckBox win)
	{
		ctrl.IsChecked = binding.Ctrl;
		alt.IsChecked = binding.Alt;
		shift.IsChecked = binding.Shift;
		win.IsChecked = binding.Win;
	}

	private void Window_SourceInitialized(object? sender, EventArgs e)
	{
		WindowLook.Paper(new WindowInteropHelper(this).Handle);
	}

	private void Window_Loaded(object sender, RoutedEventArgs e)
	{
		ChatWindows.FitWindow(this, 510.0, 570.0);
	}

	private void ShortcutTab_Click(object sender, RoutedEventArgs e)
	{
		SelectTab(shortcuts: true);
	}

	private void ConnectionTab_Click(object sender, RoutedEventArgs e)
	{
		SelectTab(shortcuts: false);
	}

	private void SelectTab(bool shortcuts)
	{
		ShortcutPanel.Visibility = ((!shortcuts) ? Visibility.Collapsed : Visibility.Visible);
		ConnectionPanel.Visibility = (shortcuts ? Visibility.Collapsed : Visibility.Visible);
		// SegmentButton (App.xaml): the chosen tab is raised in white.
		ShortcutTabButton.Tag = (shortcuts ? "on" : null);
		ConnectionTabButton.Tag = (shortcuts ? null : "on");
		DefaultsButton.Visibility = ((!shortcuts) ? Visibility.Hidden : Visibility.Visible);
		ErrorText.Text = "";
	}

	private void Credential_Changed(object sender, RoutedEventArgs e)
	{
		if (!_loading && ConnectionStatusText != null)
		{
			_connectionDirty = true;
			ConnectionStatusText.Text = "Có thay đổi chưa lưu. Bấm Lưu kết nối AI.";
		}
	}

	private void RefreshCredentialState()
	{
		bool flag = !string.IsNullOrWhiteSpace(_current.OpenAiKey);
		// The owner's key (handed out with approved access) is used but never shown or put in the box.
		bool owner = !flag && AssistantClient.HasKey(_current);
		SavedKeyText.Text = (flag ? "API key đã lưu trên máy. MSTrans tự dùng lại mỗi lần mở." : (owner ? "Đang dùng key do chủ app cấp kèm quyền dùng (không hiển thị). Muốn dùng key riêng thì nhập vào ô trên rồi bấm Lưu kết nối AI." : ((!string.IsNullOrWhiteSpace(_current.ProtectedOpenAiKey)) ? "Windows không mở được key đã lưu. Hãy nhập lại trên tài khoản Windows này." : "Chưa có API key. Nhập một lần rồi bấm Lưu kết nối AI.")));
		RemoveKeyButton.IsEnabled = !string.IsNullOrEmpty(_current.ProtectedOpenAiKey);
		RefreshConversationCredentials();
	}

	private void Experience_Changed(object sender, RoutedEventArgs e)
	{
		if (!_loading)
		{
			UpdateExperienceFields();
		}
	}

	private void UpdateExperienceFields()
	{
		if (ContextMessageLimitCombo != null && BackgroundCheck != null)
		{
			bool context = ContextEnabledCheck.IsChecked == true;
			ContextMessageLimitCombo.IsEnabled = context;
			BackgroundCheck.IsEnabled = context;
		}
	}

	private void ShortcutModifierChanged(object sender, RoutedEventArgs e)
	{
		if (!_loading && ReadCtrl != null && WriteCtrl != null)
		{
			ReadModifiers(_readShortcut, ReadCtrl, ReadAlt, ReadShift, ReadWin);
			ReadModifiers(_writeShortcut, WriteCtrl, WriteAlt, WriteShift, WriteWin);
			RefreshShortcutPreview();
			ErrorText.Text = "";
		}
	}

	private static void ReadModifiers(ShortcutBinding binding, CheckBox ctrl, CheckBox alt, CheckBox shift, CheckBox win)
	{
		binding.Ctrl = ctrl.IsChecked == true;
		binding.Alt = alt.IsChecked == true;
		binding.Shift = shift.IsChecked == true;
		binding.Win = win.IsChecked == true;
	}

	private void RefreshShortcutPreview()
	{
		ReadShortcutPreview.Text = _readShortcut.Display;
		WriteShortcutPreview.Text = _writeShortcut.Display;
		if (_captureButton != ReadKeyButton)
		{
			ReadKeyButton.Content = (Enum.TryParse<Key>(_readShortcut.MainKey, out var result) ? ShortcutBinding.KeyLabel(result) : "Chọn phím");
		}
		if (_captureButton != WriteKeyButton)
		{
			WriteKeyButton.Content = (Enum.TryParse<Key>(_writeShortcut.MainKey, out var result2) ? ShortcutBinding.KeyLabel(result2) : "Chọn phím");
		}
	}

	private void ReadKeyButton_Click(object sender, RoutedEventArgs e)
	{
		BeginCapture(ReadKeyButton);
	}

	private void WriteKeyButton_Click(object sender, RoutedEventArgs e)
	{
		BeginCapture(WriteKeyButton);
	}

	private void BeginCapture(Button button)
	{
		_captureButton = button;
		RefreshShortcutPreview();
		button.Content = "Nhấn phím…";
		button.Focus();
		ErrorText.Text = "";
	}

	private void KeyButton_PreviewKeyDown(object sender, KeyEventArgs e)
	{
		if (_captureButton != sender)
		{
			return;
		}
		Key key = ((e.Key == Key.System) ? e.SystemKey : e.Key);
		e.Handled = true;
		switch (key)
		{
		case Key.Escape:
			_captureButton = null;
			RefreshShortcutPreview();
			return;
		case Key.LWin:
		case Key.RWin:
		case Key.LeftShift:
		case Key.RightShift:
		case Key.LeftCtrl:
		case Key.RightCtrl:
		case Key.LeftAlt:
		case Key.RightAlt:
			return;
		}
		if (!ShortcutBinding.IsAllowedKey(key))
		{
			ErrorText.Text = "Phím này không phù hợp. Hãy chọn chữ, số, F1–F11 hoặc dấu.";
			return;
		}
		if (sender == ReadKeyButton)
		{
			_readShortcut.MainKey = key.ToString();
		}
		else
		{
			_writeShortcut.MainKey = key.ToString();
		}
		_captureButton = null;
		RefreshShortcutPreview();
		ErrorText.Text = "";
	}

	private void KeyButton_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
	{
		if (_captureButton == sender)
		{
			_captureButton = null;
			RefreshShortcutPreview();
		}
	}

	private void Defaults_Click(object sender, RoutedEventArgs e)
	{
		UseShortcuts(ShortcutBinding.ReadDefault(), ShortcutBinding.WriteDefault());
	}

	private void FunctionKeys_Click(object sender, RoutedEventArgs e)
	{
		UseShortcuts(new ShortcutBinding
		{
			Ctrl = false,
			Alt = false,
			MainKey = "F1"
		}, new ShortcutBinding
		{
			Ctrl = false,
			Alt = false,
			MainKey = "F2"
		});
	}

	private void UseShortcuts(ShortcutBinding read, ShortcutBinding write)
	{
		_readShortcut = read;
		_writeShortcut = write;
		_loading = true;
		SetCheckboxes(_readShortcut, ReadCtrl, ReadAlt, ReadShift, ReadWin);
		SetCheckboxes(_writeShortcut, WriteCtrl, WriteAlt, WriteShift, WriteWin);
		_loading = false;
		_captureButton = null;
		RefreshShortcutPreview();
		ErrorText.Text = "";
	}

	private void Save_Click(object sender, RoutedEventArgs e)
	{
		ErrorText.Text = "";
		if (_connectionDirty && !SaveConnection(requireKey: false))
		{
			return;
		}
		if (!_readShortcut.TryGetNative(out uint modifiers, out uint virtualKey, out string error))
		{
			SelectTab(shortcuts: true);
			ErrorText.Text = "Đọc tin: " + error;
			return;
		}
		if (!_writeShortcut.TryGetNative(out uint modifiers2, out uint virtualKey2, out string error2))
		{
			SelectTab(shortcuts: true);
			ErrorText.Text = "Soạn tin: " + error2;
			return;
		}
		if (modifiers == modifiers2 && virtualKey == virtualKey2)
		{
			SelectTab(shortcuts: true);
			ErrorText.Text = "Phím Đọc tin và Soạn tin cần khác nhau.";
			return;
		}
		AppSettings appSettings = _current.Clone();
		try
		{
			appSettings.ReadShortcut = _readShortcut.Clone();
			appSettings.WriteShortcut = _writeShortcut.Clone();
			appSettings.ReadTarget = (QuickReadTargetCombo.SelectedItem as Language)?.Code ?? "vi";
			appSettings.WriteTarget = (QuickWriteTargetCombo.SelectedItem as Language)?.Code ?? "auto";
			appSettings.Tone = (ToneSettingCombo.SelectedValue as string) ?? "polite";
			appSettings.Model = SelectedModel();
			appSettings.MeaningCheckEnabled = MeaningCheck.IsChecked == true;
			appSettings.Gender = int.TryParse(GenderCombo.SelectedValue as string, out int gender) ? gender : 0;
			appSettings.Addressing = AddressingBox.Text.Trim();
			appSettings.Profile = ProfileBox.Text.Trim();
			appSettings.SelectionButtonEnabled = SelectionButtonCheck.IsChecked == true;
			appSettings.DraftTranslateEnabled = DraftCheck.IsChecked == true;
			appSettings.FastReplaceOutgoing = FastReplaceCheck.IsChecked == true;
			appSettings.AutoCopyQuickResult = AutoCopyQuickCheck.IsChecked == true;
			appSettings.NumberCheckEnabled = NumberCheck.IsChecked == true;
			appSettings.ContextEnabled = ContextEnabledCheck.IsChecked == true;
			appSettings.ContextMessageLimit = ((ContextMessageLimitCombo.SelectedItem is int num) ? num : 12);
			appSettings.BackgroundContextEnabled = BackgroundCheck.IsChecked == true;
			appSettings.TradeTermsEnabled = TradeTermsCheck.IsChecked == true;
			appSettings.GlossaryText = GlossaryBox.Text.Trim();
			appSettings.Normalize();
			string text = ((_activateAll != null) ? _activateAll(appSettings) : _activateShortcuts(appSettings.ReadShortcut, appSettings.WriteShortcut));
			if (text != null)
			{
				_suspendShortcuts?.Invoke();
				SelectTab(shortcuts: true);
				ErrorText.Text = text + (AssistantClient.HasKey(_current) ? " Kết nối AI đã lưu vẫn được giữ." : "");
				return;
			}
			try
			{
				_persistSettings(appSettings);
			}
			catch
			{
				_suspendShortcuts?.Invoke();
				throw;
			}
			SavedSettings = appSettings;
			base.DialogResult = true;
		}
		catch
		{
			ErrorText.Text = "Không lưu được cài đặt. Kiểm tra quyền ghi trên máy.";
		}
	}

	public bool SaveConnection(bool requireKey = true)
	{
		ErrorText.Text = "";
		AppSettings appSettings = _current.Clone();
		if (requireKey && string.IsNullOrWhiteSpace(OpenAiKeyBox.Password) && !AssistantClient.HasKey(appSettings))
		{
			SelectTab(shortcuts: false);
			ErrorText.Text = "Nhập API key trước khi lưu kết nối.";
			return false;
		}
		try
		{
			string text = OpenAiKeyBox.Password.Trim();
			if (text.Length > 0 && text != appSettings.OpenAiKey)
			{
				appSettings.ProtectedOpenAiKey = TransLinguaWindows.SecretProtector.Protect(text);
			}
			appSettings.ProtectedSonioxKey = SaveProviderKey(_sonioxKey, _clearSoniox, appSettings.ProtectedSonioxKey);
			appSettings.ProtectedGoogleKey = SaveProviderKey(_googleKey, _clearGoogle, appSettings.ProtectedGoogleKey);
			appSettings.Model = SelectedModel();
			_persistSettings(appSettings);
			AppSettings appSettings2 = _reloadSettings();
			if (appSettings2.ProtectedOpenAiKey != appSettings.ProtectedOpenAiKey || appSettings2.OpenAiKey != appSettings.OpenAiKey ||
				appSettings2.ProtectedSonioxKey != appSettings.ProtectedSonioxKey || appSettings2.SonioxKey != appSettings.SonioxKey ||
				appSettings2.ProtectedGoogleKey != appSettings.ProtectedGoogleKey || appSettings2.GoogleKey != appSettings.GoogleKey)
			{
				throw new InvalidOperationException("Không xác minh được key đã lưu.");
			}
			_current = appSettings;
			SavedSettings = appSettings;
			_loading = true;
			_sonioxKey.Clear();
			_googleKey.Clear();
			_loading = false;
			_clearSoniox = false;
			_clearGoogle = false;
			_connectionDirty = false;
			RefreshCredentialState();
			ConnectionStatusText.Text = "Đã lưu kết nối. Lần sau mở ứng dụng, các key đã lưu sẽ được dùng lại.";
			return true;
		}
		catch
		{
			ErrorText.Text = "Không lưu được kết nối. Kiểm tra quyền ghi vào thư mục MSTrans của tài khoản Windows.";
			return false;
		}
	}

	private void SaveConnection_Click(object sender, RoutedEventArgs e)
	{
		SaveConnection(requireKey: false);
	}

	private static string SaveProviderKey(PasswordBox box, bool remove, string current)
	{
		if (remove)
			return "";
		string entered = box.Password.Trim();
		return entered.Length > 0 ? SecretProtector.Protect(entered) : current;
	}

	private void RemoveKey_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			AppSettings appSettings = _current.Clone();
			appSettings.ProtectedOpenAiKey = "";
			_persistSettings(appSettings);
			_current = appSettings;
			SavedSettings = appSettings;
			_loading = true;
			OpenAiKeyBox.Clear();
			_loading = false;
			_connectionDirty = _clearSoniox || _clearGoogle || _sonioxKey.Password.Length > 0 || _googleKey.Password.Length > 0;
			RefreshCredentialState();
			ConnectionStatusText.Text = "Đã xóa API key theo yêu cầu.";
		}
		catch
		{
			ErrorText.Text = "Không xóa được key đã lưu.";
		}
	}

	private async void TestConnection_Click(object sender, RoutedEventArgs e)
	{
		if (_connectionTest != null || !SaveConnection())
		{
			return;
		}
		_connectionTest = new CancellationTokenSource();
		TestConnectionButton.IsEnabled = false;
		ConnectionSaveButton.IsEnabled = false;
		SaveAllSettingsButton.IsEnabled = false;
		ConnectionPanel.IsEnabled = false;
		ConnectionStatusText.Text = "Đang kiểm tra kết nối bằng một câu mẫu ngắn…";
		try
		{
			await AssistantClient.SendAsync(_current, new AssistantRequest("translate", "Hello.", "en", "vi", "auto", "natural"), _connectionTest.Token);
			ConnectionStatusText.Text = "Kết nối thành công. Key đã lưu và dịch vụ trả lời bình thường.";
		}
		catch (OperationCanceledException)
		{
			ConnectionStatusText.Text = "Đã dừng kiểm tra hoặc kết nối hết thời gian chờ.";
		}
		catch (Exception ex2)
		{
			ErrorText.Text = ((ex2 is HttpRequestException) ? "Không kết nối được. Kiểm tra Internet rồi thử lại." : ex2.Message);
			ConnectionStatusText.Text = "Key vẫn được lưu trên máy.";
		}
		finally
		{
			_connectionTest.Dispose();
			_connectionTest = null;
			TestConnectionButton.IsEnabled = true;
			ConnectionSaveButton.IsEnabled = true;
			SaveAllSettingsButton.IsEnabled = true;
			ConnectionPanel.IsEnabled = true;
		}
	}

	private void Window_Closing(object? sender, CancelEventArgs e)
	{
		_connectionTest?.Cancel();
		_keyChecks.Cancel();
	}

	private void Cancel_Click(object sender, RoutedEventArgs e)
	{
		base.DialogResult = false;
	}
}
