using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace TransLinguaWindows;

// The translation beside the message. An incoming message shows its translation alone; the user's own message
// shows two columns, the translation that will be sent and, beside it, that translation back in Vietnamese
// ("Dịch ngược"), so the two can be compared line against line before anything is sent.
public sealed class QuickResultWindow : PassiveWindow
{
	// Room left around the panel, inside the window, for its shadow (device-independent pixels).
	public const double ShadowMargin = 14.0;

	// Two columns side by side from this panel width on; narrower, the back-translation goes under the translation.
	public const double ParallelMinWidth = 500.0;

	// What the panel asks for at least: one column, two columns.
	public const double SingleWidth = 360.0;

	public const double ParallelWidth = 600.0;

	// Without a message to stand beside (no bounds known): a readable line, not the screen's width.
	public const double SingleWideWidth = 640.0;

	public const double ParallelWideWidth = 820.0;

	private const string PendingMeaning = "Đang dịch ngược…";

	private readonly Grid _frame;

	private readonly Border _root;

	private ChatWindowInfo? _placeChat;

	private (int X, int Y) _placeCursor;

	private PixelRect? _placeAnchor;

	// "Soạn tin → Tiếng Trung": which way, in words. The translation under it is what matters.
	private readonly TextBlock _heading = new TextBlock
	{
		FontWeight = FontWeights.SemiBold,
		FontSize = 12.0,
		TextWrapping = TextWrapping.NoWrap,
		TextTrimming = TextTrimming.CharacterEllipsis
	};

	private readonly TextBlock _meta = new TextBlock
	{
		FontSize = 11.0,
		Margin = new Thickness(0.0, 2.0, 0.0, 0.0),
		TextWrapping = TextWrapping.NoWrap,
		TextTrimming = TextTrimming.CharacterEllipsis
	};

	// What the user wrote, once it is no longer in the chat box to compare with (a line or two, never the whole).
	private readonly TextBlock _original = new TextBlock
	{
		FontSize = 12.0,
		LineHeight = 17.0,
		MaxHeight = 34.0,
		TextWrapping = TextWrapping.Wrap,
		TextTrimming = TextTrimming.CharacterEllipsis,
		Margin = new Thickness(0.0, 0.0, 0.0, 8.0),
		Visibility = Visibility.Collapsed
	};

	private readonly TextBlock _translationLabel = new TextBlock
	{
		FontSize = 11.0,
		FontWeight = FontWeights.SemiBold,
		Margin = new Thickness(0.0, 0.0, 0.0, 4.0),
		TextWrapping = TextWrapping.NoWrap,
		TextTrimming = TextTrimming.CharacterEllipsis,
		Visibility = Visibility.Collapsed
	};

	private readonly TextBlock _text = new TextBlock
	{
		FontSize = 14.5,
		LineHeight = 21.5,
		TextWrapping = TextWrapping.Wrap
	};

	private readonly TextBlock _meaningLabel = new TextBlock
	{
		Text = "Dịch ngược · Tiếng Việt",
		FontSize = 11.0,
		FontWeight = FontWeights.SemiBold,
		Margin = new Thickness(0.0, 0.0, 0.0, 4.0),
		TextWrapping = TextWrapping.NoWrap,
		TextTrimming = TextTrimming.CharacterEllipsis
	};

	// "Dịch ngược": the outgoing translation back in Vietnamese, beside it.
	private readonly TextBlock _meaning = new TextBlock
	{
		FontSize = 14.0,
		LineHeight = 21.5,
		TextWrapping = TextWrapping.Wrap
	};

	private readonly StackPanel _translationPane;

	private readonly Border _meaningPane;

	private readonly Grid _columns;

	private bool _parallel;

	private bool _sideBySide = true;

	private readonly TextBlock _note = new TextBlock
	{
		FontSize = 12.0,
		LineHeight = 17.0,
		TextWrapping = TextWrapping.Wrap
	};

	private readonly Border _noteBox;

	// When there is no translation (error, nothing selected, cancelled) the explanation is the content,
	// so it is shown at reading size instead of the small muted status line.
	private readonly TextBlock _message = new TextBlock
	{
		FontSize = 13.5,
		LineHeight = 20.0,
		TextWrapping = TextWrapping.Wrap,
		Margin = new Thickness(0.0, 10.0, 0.0, 4.0),
		Visibility = Visibility.Collapsed
	};

	private readonly Button _settings;

	private readonly TextBlock _status = new TextBlock
	{
		FontSize = 11.0,
		TextWrapping = TextWrapping.Wrap,
		Margin = new Thickness(0.0, 8.0, 0.0, 0.0)
	};

	private readonly Button _copy;

	private readonly Button _apply;

	// Puts the user's own message back in the chat box after a replacement.
	private readonly Button _undo;

	public Action? UndoAction { get; set; }

	public Action? ResetInputAction { get; set; }

	private readonly Button _edit;

	private readonly Button _retry;

	private readonly Button _cancel;

	private readonly ScrollViewer _scroll;

	private readonly ProgressBar _progress;

	private readonly WrapPanel _actions;

	private readonly DockPanel _actionRow;

	// The language the translation shown is in (SetState's), for the words that still stream in.
	private string _target = "";

	public Action? OpenSettings { get; set; }

	// The shadow's own layer: everything of it under the sheet is cut away, only the shadow around the sheet is
	// left (under a see-through sheet it would grey the chat that shows through). Cut at every layout, so the
	// shadow follows the popup as it grows.
	private sealed class ShadowLayer : Decorator
	{
		protected override Geometry GetLayoutClip(Size layoutSlotSize)
		{
			double width = layoutSlotSize.Width;
			double height = layoutSlotSize.Height;
			if (width <= ShadowMargin * 2.0 || height <= ShadowMargin * 2.0)
			{
				return new RectangleGeometry(Rect.Empty);
			}
			return new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0.0, 0.0, width, height)), new RectangleGeometry(new Rect(ShadowMargin, ShadowMargin, width - ShadowMargin * 2.0, height - ShadowMargin * 2.0), 12.0, 12.0));
		}
	}

	// On the see-through sheet a quiet button's words are the second ink (the muted one is too faint when a dark
	// chat shows through); the style under it still darkens them under the pointer.
	private void OnSheet(Button button)
	{
		Style style = new Style(typeof(Button), button.Style);
		style.Setters.Add(new Setter(Control.ForegroundProperty, FindResource("Ink2Brush")));
		button.Style = style;
	}

	public QuickResultWindow(Action copy, Action apply, Action edit, Action retry, Action cancel, Action dismiss)
	{
		base.Title = "Bản dịch nhanh";
		base.Width = SingleWidth + ShadowMargin * 2.0;
		base.Height = 196.0;
		base.AllowsTransparency = true;
		base.Background = Brushes.Transparent;
		// A sheer nude sheet: the chat under the popup still shows through it.
		Brush sheet = (Brush)FindResource("PopupBrush");
		// The shadow belongs to a panel of its own behind the content: an effect on the content's panel would
		// soften every letter in it. Only what falls outside the sheet is shown (ShadowLayer).
		Border shadow = new Border
		{
			Background = Brushes.White,
			CornerRadius = new CornerRadius(12.0),
			Margin = new Thickness(ShadowMargin),
			IsHitTestVisible = false,
			Effect = new DropShadowEffect
			{
				BlurRadius = 22.0,
				ShadowDepth = 5.0,
				Direction = 270.0,
				Opacity = 0.18,
				Color = Color.FromRgb(0x12, 0x22, 0x1A)
			}
		};
		Border border = new Border
		{
			Background = sheet,
			BorderBrush = (Brush)FindResource("PopupLineBrush"),
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(12.0),
			Margin = new Thickness(ShadowMargin),
			Padding = new Thickness(14.0, 10.0, 14.0, 12.0)
		};
		Grid grid = new Grid
		{
			RowDefinitions =
			{
				new RowDefinition { Height = GridLength.Auto },
				new RowDefinition { Height = GridLength.Auto },
				new RowDefinition { Height = new GridLength(1.0, GridUnitType.Star) },
				new RowDefinition { Height = GridLength.Auto },
				new RowDefinition { Height = GridLength.Auto },
				new RowDefinition { Height = GridLength.Auto }
			}
		};
		Grid header = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(),
				new ColumnDefinition { Width = GridLength.Auto },
				new ColumnDefinition { Width = GridLength.Auto }
			}
		};
		_heading.Foreground = (Brush)FindResource("Ink2Brush");
		_meta.Foreground = (Brush)FindResource("Ink2Brush");
		header.Children.Add(new StackPanel
		{
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(0.0, 0.0, 8.0, 0.0),
			Children = { (UIElement)_heading, (UIElement)_meta }
		});
		_edit = MakeIconButton("\uE70F", edit, "Mở để sửa bản dịch", "Mở để sửa");
		Grid.SetColumn(_edit, 1);
		header.Children.Add(_edit);
		Button close = MakeIconButton("\uE8BB", dismiss, "Ẩn bản dịch", "Ẩn bản dịch nhanh");
		// Its hit area reaches into the panel's corner.
		close.Margin = new Thickness(2.0, 0.0, -6.0, 0.0);
		Grid.SetColumn(close, 2);
		header.Children.Add(close);
		grid.Children.Add(header);
		_progress = new ProgressBar
		{
			Height = 2.0,
			IsIndeterminate = true,
			Foreground = (Brush)FindResource("AccentBrush"),
			Margin = new Thickness(0.0, 8.0, 0.0, 2.0),
			Visibility = Visibility.Collapsed
		};
		Grid.SetRow(_progress, 1);
		grid.Children.Add(_progress);

		_original.Foreground = (Brush)FindResource("Ink2Brush");
		_translationLabel.Foreground = (Brush)FindResource("Ink2Brush");
		_text.Foreground = (Brush)FindResource("InkBrush");
		_meaningLabel.Foreground = (Brush)FindResource("AccentBrush");
		_meaning.Foreground = (Brush)FindResource("InkBrush");
		_translationPane = new StackPanel
		{
			Children = { (UIElement)_translationLabel, (UIElement)_text }
		};
		// The side to check sits on a lighter cell, so the eye knows which column is sent and which is read.
		_meaningPane = new Border
		{
			Background = (Brush)FindResource("PopupCellBrush"),
			CornerRadius = new CornerRadius(8.0),
			Padding = new Thickness(11.0, 8.0, 11.0, 9.0),
			Visibility = Visibility.Collapsed,
			Child = new StackPanel
			{
				Children = { (UIElement)_meaningLabel, (UIElement)_meaning }
			}
		};
		_columns = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() },
			RowDefinitions =
			{
				new RowDefinition { Height = GridLength.Auto },
				new RowDefinition { Height = GridLength.Auto }
			},
			Children = { (UIElement)_translationPane, (UIElement)_meaningPane }
		};
		_scroll = new ScrollViewer
		{
			Content = new StackPanel
			{
				Margin = new Thickness(0.0, 8.0, 0.0, 10.0),
				Children = { (UIElement)_original, (UIElement)_columns }
			},
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
		};
		Grid.SetRow(_scroll, 2);
		grid.Children.Add(_scroll);
		_message.Foreground = (Brush)FindResource("InkBrush");
		Grid.SetRow(_message, 2);
		grid.Children.Add(_message);

		// Something to read again before sending (a number that changed): on its soft color, with words.
		_note.Foreground = (Brush)FindResource("WarningBrush");
		_noteBox = new Border
		{
			Background = (Brush)FindResource("WarningSoftBrush"),
			CornerRadius = new CornerRadius(6.0),
			Padding = new Thickness(10.0, 6.0, 10.0, 7.0),
			Margin = new Thickness(0.0, 0.0, 0.0, 10.0),
			Visibility = Visibility.Collapsed,
			Child = _note
		};
		Grid.SetRow(_noteBox, 3);
		grid.Children.Add(_noteBox);

		_actions = new WrapPanel
		{
			Orientation = Orientation.Horizontal
		};
		_apply = MakeButton("Thay vào ô chat", apply, accent: true);
		_copy = MakeButton("Sao chép", copy, accent: true);
		_retry = MakeButton("Thử lại", retry, accent: true);
		_cancel = MakeButton("Hủy", cancel);
		_settings = MakeButton("Mở cài đặt", delegate
		{
			OpenSettings?.Invoke();
		}, accent: true);
		_settings.Visibility = Visibility.Collapsed;
		AutomationProperties.SetName(_settings, "Mở cài đặt MSTrans để sửa kết nối AI");
		_undo = MakeButton("Hoàn tác", delegate
		{
			UndoAction?.Invoke();
		});
		_undo.Visibility = Visibility.Collapsed;
		_undo.ToolTip = "Trả lại tin bạn viết vào ô chat";
		AutomationProperties.SetName(_undo, "Hoàn tác: trả lại tin gốc vào ô chat");
		Button[] array = new Button[6] { _apply, _undo, _copy, _settings, _retry, _cancel };
		foreach (Button button2 in array)
		{
			button2.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
			_actions.Children.Add(button2);
		}
		// A way out when a translation key seems stuck: always there, never in the way of the main actions.
		Button resetInput = MakeButton("Reset gõ", () => ResetInputAction?.Invoke(), accent: false, quiet: true);
		OnSheet(resetInput);
		resetInput.ToolTip = "Hủy thao tác dịch đang kẹt và khôi phục phím dịch; giữ nguyên nội dung ô chat";
		AutomationProperties.SetName(resetInput, "Reset nhập liệu và phím dịch");
		DockPanel.SetDock(resetInput, Dock.Right);
		resetInput.VerticalAlignment = VerticalAlignment.Top;
		resetInput.Margin = new Thickness(8.0, 0.0, -6.0, 0.0);
		_actionRow = new DockPanel
		{
			LastChildFill = true,
			Children = { (UIElement)resetInput, (UIElement)_actions }
		};
		Grid.SetRow(_actionRow, 4);
		grid.Children.Add(_actionRow);
		_status.Foreground = (Brush)FindResource("Ink2Brush");
		Grid.SetRow(_status, 5);
		grid.Children.Add(_status);
		border.Child = grid;
		_root = border;
		_frame = new Grid
		{
			Children = { (UIElement)new ShadowLayer { IsHitTestVisible = false, Child = shadow }, (UIElement)border }
		};
		base.Content = _frame;
		Arrange(sideBySide: true);
	}

	private Button MakeIconButton(string glyph, Action action, string tip, string name)
	{
		Button button = MakeButton(glyph, action, accent: false, quiet: true);
		button.Style = (Style)FindResource("IconButton");
		button.FontSize = 11.0;
		button.Padding = new Thickness(0.0);
		button.MinHeight = 30.0;
		button.VerticalAlignment = VerticalAlignment.Top;
		button.ToolTip = tip;
		AutomationProperties.SetName(button, name);
		OnSheet(button);
		return button;
	}

	private static bool CopiedStatus(string? status)
	{
		return status?.Contains("Đã sao chép", StringComparison.Ordinal) ?? false;
	}

	// expectMeaning: the back-translation was asked for with this translation, so its column is there from the
	// first word (waiting) and the panel does not jump when it comes.
	public void SetState(string target, string text, string status, bool busy, bool canEdit = true, bool canApply = false, string contextLabel = "", bool showRetry = false, bool outgoing = false, bool expectMeaning = false)
	{
		string name = LanguageCatalog.TargetName(target);
		_heading.Text = (outgoing ? "Soạn tin → " : "Tin đến → ") + name;
		_translationLabel.Text = "Bản dịch · " + name;
		_meta.Text = contextLabel;
		_meta.Visibility = (string.IsNullOrWhiteSpace(contextLabel) ? Visibility.Collapsed : Visibility.Visible);
		_text.Text = text;
		_target = target;
		TextLanguage.Apply(_text, text, target);
		bool notice = !busy && string.IsNullOrWhiteSpace(text) && !string.IsNullOrWhiteSpace(status);
		_message.Text = notice ? status : "";
		_message.Visibility = notice ? Visibility.Visible : Visibility.Collapsed;
		_status.Text = notice ? "" : status;
		_status.Visibility = string.IsNullOrWhiteSpace(_status.Text) ? Visibility.Collapsed : Visibility.Visible;
		_settings.Visibility = Visibility.Collapsed;
		_note.Text = "";
		_noteBox.Visibility = Visibility.Collapsed;
		_original.Text = "";
		_original.Visibility = Visibility.Collapsed;
		_undo.Visibility = Visibility.Collapsed;
		_progress.Visibility = ((!busy) ? Visibility.Collapsed : Visibility.Visible);
		_scroll.Visibility = (string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible);
		ShowMeaningPane(expectMeaning && outgoing && !notice);
		if (_parallel)
		{
			SetPending();
		}
		_apply.IsEnabled = true;
		_apply.Visibility = ((!(!busy && canApply) || string.IsNullOrWhiteSpace(text)) ? Visibility.Collapsed : Visibility.Visible);
		_copy.Visibility = ((busy || string.IsNullOrWhiteSpace(text) || CopiedStatus(status)) ? Visibility.Collapsed : Visibility.Visible);
		_edit.Visibility = ((!(!busy && canEdit) || string.IsNullOrWhiteSpace(text)) ? Visibility.Collapsed : Visibility.Visible);
		_retry.Visibility = ((!(!busy && showRetry)) ? Visibility.Collapsed : Visibility.Visible);
		_cancel.Visibility = ((!busy) ? Visibility.Collapsed : Visibility.Visible);
		_copy.Style = (canApply ? ((Style)FindResource(typeof(Button))) : ((Style)FindResource("AccentButton")));
		UpdateActions();
		_scroll.ScrollToTop();
		Relayout(growOnly: false);
	}

	public void SetPartial(string text, string status)
	{
		_text.Text = text;
		TextLanguage.Apply(_text, text, _target);
		_message.Visibility = Visibility.Collapsed;
		_status.Text = status;
		_status.Visibility = string.IsNullOrWhiteSpace(status) ? Visibility.Collapsed : Visibility.Visible;
		bool flag = !string.IsNullOrWhiteSpace(text);
		_scroll.Visibility = ((!flag) ? Visibility.Collapsed : Visibility.Visible);
		if (flag)
		{
			Relayout(growOnly: true);
			if (!_parallel)
			{
				_scroll.ScrollToEnd();
			}
		}
	}

	public void SetNote(string? note, bool warning)
	{
		if (string.IsNullOrWhiteSpace(note))
		{
			_note.Text = "";
			_noteBox.Visibility = Visibility.Collapsed;
		}
		else
		{
			_note.Text = note;
			_note.Foreground = (Brush)FindResource(warning ? "WarningBrush" : "Ink2Brush");
			_noteBox.Background = (Brush)FindResource(warning ? "WarningSoftBrush" : "PopupCellBrush");
			_noteBox.Visibility = Visibility.Visible;
		}
		Relayout(growOnly: false);
	}

	// What the user wrote, shown above the two columns once the chat box no longer holds it (the translation was
	// put in its place). Null or empty hides the line.
	public void SetOriginal(string? original)
	{
		string text = (original ?? "").Trim();
		if (text.Length == 0)
		{
			_original.Text = "";
			_original.Visibility = Visibility.Collapsed;
		}
		else
		{
			_original.Inlines.Clear();
			_original.Inlines.Add(new Run("Bạn viết  ") { FontWeight = FontWeights.SemiBold });
			_original.Inlines.Add(new Run(text.Replace("\r\n", "\n").Replace('\n', ' ')));
			TextLanguage.Apply(_original, text);
			_original.Visibility = Visibility.Visible;
		}
		Relayout(growOnly: false);
	}

	// pending: the back-translation is still on its way. Null or empty text with pending false takes its column away.
	public void SetMeaning(string? meaning, bool pending)
	{
		if (pending)
		{
			ShowMeaningPane(true);
			if (_meaning.Tag as string != "live")
			{
				SetPending();
			}
		}
		else if (string.IsNullOrWhiteSpace(meaning))
		{
			_meaning.Text = "";
			_meaning.Tag = null;
			ShowMeaningPane(false);
		}
		else
		{
			ShowMeaningPane(true);
			_meaning.Text = meaning.Trim();
			_meaning.Tag = null;
			_meaning.FontStyle = FontStyles.Normal;
			_meaning.Foreground = (Brush)FindResource("InkBrush");
		}
		Relayout(growOnly: false);
	}

	// The back-translation as it is being written, a few words at a time.
	public void SetMeaningPartial(string text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return;
		}
		ShowMeaningPane(true);
		_meaning.Text = text.TrimStart();
		_meaning.Tag = "live";
		_meaning.FontStyle = FontStyles.Normal;
		_meaning.Foreground = (Brush)FindResource("Ink2Brush");
		Relayout(growOnly: true);
	}

	private void SetPending()
	{
		_meaning.Text = PendingMeaning;
		_meaning.Tag = null;
		_meaning.FontStyle = FontStyles.Italic;
		_meaning.Foreground = (Brush)FindResource("Ink2Brush");
	}

	private void ShowMeaningPane(bool show)
	{
		_parallel = show;
		_meaningPane.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
		_translationLabel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
		Arrange(_sideBySide);
	}

	// Side by side when the panel is wide enough, else one under the other; alone, the translation takes the row.
	private void Arrange(bool sideBySide)
	{
		_sideBySide = sideBySide;
		bool two = _parallel && sideBySide;
		Grid.SetRow(_translationPane, 0);
		Grid.SetColumn(_translationPane, 0);
		Grid.SetColumnSpan(_translationPane, two ? 1 : 2);
		_translationPane.Margin = two ? new Thickness(0.0, 8.0, 14.0, 0.0) : new Thickness(0.0);
		Grid.SetRow(_meaningPane, two ? 0 : 1);
		Grid.SetColumn(_meaningPane, two ? 1 : 0);
		Grid.SetColumnSpan(_meaningPane, two ? 1 : 2);
		_meaningPane.Margin = two ? new Thickness(0.0) : new Thickness(0.0, 10.0, 0.0, 0.0);
		_meaningPane.VerticalAlignment = VerticalAlignment.Top;
	}

	public void ShowUndo(bool show)
	{
		_undo.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
		_undo.IsEnabled = true;
		UpdateActions();
		Relayout(growOnly: false);
	}

	// After an undo the chat box holds the user's message again, so the translation can be put back in.
	public void ShowApply()
	{
		_apply.IsEnabled = true;
		_apply.Visibility = Visibility.Visible;
		UpdateActions();
		Relayout(growOnly: false);
	}

	public void SetStatus(string status)
	{
		_status.Text = status;
		_status.Visibility = string.IsNullOrWhiteSpace(status) ? Visibility.Collapsed : Visibility.Visible;
		if (CopiedStatus(status) && _copy.Visibility == Visibility.Visible)
		{
			_copy.Visibility = Visibility.Collapsed;
			UpdateActions();
		}
		Relayout(growOnly: false);
	}

	public void ShowSettingsAction()
	{
		_settings.Visibility = Visibility.Visible;
		_retry.Visibility = Visibility.Collapsed;
		UpdateActions();
		Relayout(growOnly: false);
	}

	private void UpdateActions()
	{
		_actions.Visibility = ((!_actions.Children.OfType<Button>().Any((Button x) => x.Visibility == Visibility.Visible)) ? Visibility.Hidden : Visibility.Visible);
	}

	public void SetApplyBusy(bool busy, string status = "")
	{
		_apply.IsEnabled = !busy;
		_undo.IsEnabled = !busy;
		if (!string.IsNullOrWhiteSpace(status))
		{
			_status.Text = status;
			_status.Visibility = Visibility.Visible;
		}
	}

	public void SetApplyStatus(string status, bool keepAvailable)
	{
		_status.Text = status;
		_status.Visibility = string.IsNullOrWhiteSpace(status) ? Visibility.Collapsed : Visibility.Visible;
		_apply.IsEnabled = true;
		if (!keepAvailable)
		{
			_apply.Visibility = Visibility.Collapsed;
			UpdateActions();
		}
		Relayout(growOnly: false);
	}

	public void ShowAt(ChatWindowInfo chat, (int X, int Y) cursor, PixelRect? anchor = null)
	{
		_placeChat = chat;
		_placeCursor = cursor;
		_placeAnchor = PopupLayout199Patch.Resolve(chat, cursor, anchor);
		if (!base.IsVisible)
		{
			Show();
		}
		Relayout(growOnly: false);
	}

	private void Relayout(bool growOnly)
	{
		PopupLayout199Patch.Layout(this, _frame, _placeChat, _placeCursor, _placeAnchor, growOnly, ShadowMargin,
			_parallel ? ParallelWidth : SingleWidth, _parallel ? ParallelWideWidth : SingleWideWidth,
			width => Arrange(width >= ParallelMinWidth));
	}

	// For pictures of the panel without a chat window to stand beside (tools/preview): the columns follow `width`.
	public void ArrangeForWidth(double width)
	{
		Arrange(width >= ParallelMinWidth);
	}
}
