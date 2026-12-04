using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace TransLinguaWindows;

// "Mở khoá MSTrans", as on the phones (AccessScreen.kt): first an invite code the owner sent (unlocked at once); behind
// a quiet link, the request by email: name and email, the 6-digit code from that email, then waiting for the owner
// (asked again every 15 seconds); or checking again when the approval was not confirmed for too long. Closes itself
// once MSTrans may be used.
public sealed class AccessWindow : Window
{
	private readonly AccessService _access;

	private readonly StackPanel _body = new StackPanel();

	private readonly TextBlock _message = new TextBlock
	{
		FontSize = 12.5,
		Margin = new Thickness(0.0, 10.0, 0.0, 0.0),
		TextWrapping = TextWrapping.Wrap,
		Visibility = Visibility.Collapsed
	};

	private readonly DispatcherTimer _poll = new DispatcherTimer
	{
		Interval = TimeSpan.FromSeconds(15.0)
	};

	private bool _busy;

	// "Đổi email": the request form again, though a request is under way.
	private bool _changing;

	// "Chưa có mã? Xin quyền bằng email": the request by email instead of the invite code.
	private bool _byEmail;

	// "Có mã mời?" while a request by email is under way: the invite code form, with a way back.
	private bool _inviting;

	public AccessWindow(AccessService access)
	{
		_access = access;
		Title = "Mở khoá MSTrans";
		Width = 440.0;
		SizeToContent = SizeToContent.Height;
		ResizeMode = ResizeMode.NoResize;
		WindowStartupLocation = WindowStartupLocation.CenterScreen;
		Background = (Brush)FindResource("PageBrush");
		Foreground = (Brush)FindResource("InkBrush");
		FontFamily = new FontFamily("Segoe UI");
		UseLayoutRounding = true;
		SourceInitialized += delegate
		{
			WindowLook.Paper(new WindowInteropHelper(this).Handle);
		};
		try
		{
			Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/mstrans.ico"));
		}
		catch
		{
		}
		_message.Foreground = (Brush)FindResource("DangerBrush");
		Content = new Border
		{
			Padding = new Thickness(22.0),
			Child = new StackPanel
			{
				Children =
				{
					(UIElement)_body,
					(UIElement)_message
				}
			}
		};
		_poll.Tick += async delegate
		{
			if (_busy || _access.Current != AccessService.State.Pending)
			{
				_poll.Stop();
				return;
			}
			AccessService.State before = _access.Current;
			AccessService.Answer answer = await _access.RefreshAsync(AccessService.AppName());
			After(answer, quietly: before == _access.Current);
		};
		Closed += delegate
		{
			_poll.Stop();
		};
		Draw();
	}

	private void Draw(string? note = null)
	{
		_body.Children.Clear();
		Say(null);
		AccessService.State state = _access.Current;
		bool asking = state == AccessService.State.None || state == AccessService.State.Rejected || state == AccessService.State.Revoked;
		if (_inviting || (asking && !_byEmail && !_changing))
		{
			InviteForm(state);
		}
		else if (_changing || asking)
		{
			AskForm(state);
		}
		else if (state == AccessService.State.Verify)
		{
			CodeForm();
		}
		else if (state == AccessService.State.Pending)
		{
			Waiting();
		}
		else
		{
			Recheck();
		}
		if (note != null)
		{
			Note(note);
		}
	}

	private void InviteForm(AccessService.State state)
	{
		Heading("Mở khoá MSTrans");
		if (!_inviting && state == AccessService.State.Revoked)
		{
			Box("Chủ app đã thu hồi quyền dùng MSTrans trên máy này. Muốn dùng lại, nhờ chủ app gửi mã mời mới.");
		}
		else if (!_inviting && state == AccessService.State.Rejected)
		{
			Box("Chủ app chưa đồng ý cho máy này dùng MSTrans. Có mã mời thì dán vào đây.");
		}
		Detail("Dán mã mời chủ app gửi cho bạn (qua Zalo hay tin nhắn). Mã có dạng MS-7K3P-Q9XD.");
		TextBox code = Field("Mã mời", "", 400);
		code.FontSize = 18.0;
		code.FontFamily = new FontFamily("Cascadia Mono, Consolas");
		code.HorizontalContentAlignment = HorizontalAlignment.Center;
		Button open = null!;
		open = AddButton("Mở khoá", accent: true, async delegate
		{
			if (code.Text.Trim().Length > 0)
			{
				await Run(open, "Đang mở khoá…", null, () => _access.RedeemAsync(code.Text, AccessService.Platform(), AccessService.AppName()));
			}
		});
		open.IsEnabled = false;
		code.TextChanged += delegate
		{
			// A whole message pasted: only the code stays in the box.
			string found = AccessService.InviteCode(code.Text);
			if (found.Length > 0 && code.Text.Trim().Length > found.Length + 2)
			{
				code.Text = found;
				code.CaretIndex = found.Length;
			}
			open.IsEnabled = !_busy && code.Text.Trim().Length > 0;
		};
		code.KeyDown += delegate(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Return)
			{
				open.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
			}
		};
		if (_inviting)
		{
			Link("Quay lại", delegate
			{
				_inviting = false;
				Draw();
			});
		}
		else
		{
			Link("Chưa có mã? Xin quyền bằng email", delegate
			{
				_byEmail = true;
				Draw();
			});
		}
		Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate
		{
			code.Focus();
		});
	}

	private void AskForm(AccessService.State state)
	{
		Heading("Xin quyền dùng MSTrans");
		if (!_changing && state == AccessService.State.Revoked)
		{
			Box("Chủ app đã thu hồi quyền dùng MSTrans trên máy này. Muốn dùng lại, gửi yêu cầu mới.");
		}
		else if (!_changing && state == AccessService.State.Rejected)
		{
			Box("Chủ app chưa đồng ý cho máy này dùng MSTrans. Có thể gửi lại yêu cầu.");
		}
		Detail("MSTrans chỉ chạy khi chủ app (Mộc Sinh) đồng ý. Nhập tên và email của bạn: một mã 6 số sẽ gửi tới email đó để xác minh, rồi yêu cầu được gửi cho chủ app duyệt.");
		TextBox name = Field("Tên của bạn", _access.Name, 60);
		TextBox email = Field("Email (Gmail)", _access.Email, 120);
		Button send = null!;
		send = AddButton("Gửi mã xác minh", accent: true, async delegate
		{
			string n = name.Text.Trim();
			string e = email.Text.Trim();
			if (n.Length == 0)
			{
				Say("Nhập tên của bạn.");
			}
			else if (!AccessService.EmailPattern.IsMatch(e))
			{
				Say("Email chưa đúng. Kiểm tra lại.");
			}
			else
			{
				await Run(send, "Đang gửi…", null, () => _access.RequestAsync(n, e, AccessService.Platform(), AccessService.AppName()));
			}
		});
		email.KeyDown += delegate(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Return)
			{
				send.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
			}
		};
		if (_changing)
		{
			AddButton("Huỷ", accent: false, delegate
			{
				_changing = false;
				Draw();
				return Task.CompletedTask;
			});
		}
		else
		{
			Link("Đã có mã mời?", delegate
			{
				_byEmail = false;
				Draw();
			});
		}
		Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate
		{
			(name.Text.Length == 0 ? name : email).Focus();
		});
	}

	private void CodeForm()
	{
		Heading("Nhập mã xác minh");
		Detail("Mã 6 số đã gửi tới " + _access.Email + ". Mở email (xem cả mục Thư rác, Quảng cáo), rồi nhập mã vào đây. Mã dùng được 15 phút.");
		TextBox code = Field("Mã 6 số", "", 7);
		code.FontSize = 22.0;
		code.FontFamily = new FontFamily("Cascadia Mono, Consolas");
		code.HorizontalContentAlignment = HorizontalAlignment.Center;
		Button confirm = null!;
		confirm = AddButton("Xác nhận", accent: true, async delegate
		{
			string digits = new string(code.Text.Where(char.IsDigit).ToArray());
			if (digits.Length != 6)
			{
				Say("Nhập đủ 6 số.");
			}
			else
			{
				await Run(confirm, "Đang kiểm tra…", null, () => _access.VerifyAsync(digits));
			}
		});
		code.KeyDown += delegate(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Return)
			{
				confirm.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
			}
		};
		Button again = null!;
		again = AddButton("Gửi lại mã", accent: false, () => Run(again, "Đang gửi…", "Đã gửi mã mới tới " + _access.Email + ".", () => _access.RequestAsync(_access.Name, _access.Email, AccessService.Platform(), AccessService.AppName())));
		AddButton("Đổi email", accent: false, delegate
		{
			_changing = true;
			Draw();
			return Task.CompletedTask;
		});
		Link("Có mã mời?", delegate
		{
			_inviting = true;
			Draw();
		});
		Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate
		{
			code.Focus();
		});
	}

	private void Waiting()
	{
		Heading("Đang chờ chủ app duyệt");
		Detail("Email " + _access.Email + " đã được xác minh và yêu cầu đã gửi cho chủ app. Khi chủ app đồng ý, MSTrans tự mở khoá; không cần làm gì thêm.");
		_body.Children.Add(new ProgressBar
		{
			Height = 3.0,
			IsIndeterminate = true,
			Foreground = (Brush)FindResource("AccentBrush"),
			Margin = new Thickness(0.0, 4.0, 0.0, 14.0)
		});
		Button check = null!;
		check = AddButton("Kiểm tra lại", accent: false, () => Run(check, "Đang kiểm tra…", null, () => _access.RefreshAsync(AccessService.AppName())));
		AddButton("Đổi email", accent: false, delegate
		{
			_changing = true;
			Draw();
			return Task.CompletedTask;
		});
		Link("Có mã mời?", delegate
		{
			_inviting = true;
			Draw();
		});
		_poll.Start();
	}

	private void Recheck()
	{
		Heading("Cần kiểm tra lại quyền dùng");
		Detail("Đã lâu MSTrans chưa kiểm tra được quyền dùng với chủ app. Bật mạng rồi bấm Kiểm tra lại.");
		Button check = null!;
		check = AddButton("Kiểm tra lại", accent: true, () => Run(check, "Đang kiểm tra…", null, () => _access.RefreshAsync(AccessService.AppName())));
	}

	// One request with the button showing it is under way; then the screen for what was answered.
	private async Task Run(Button button, string working, string? success, Func<Task<AccessService.Answer>> ask)
	{
		if (_busy)
		{
			return;
		}
		_busy = true;
		object text = button.Content;
		button.Content = working;
		button.IsEnabled = false;
		AccessService.Answer answer;
		try
		{
			answer = await ask();
		}
		catch (Exception error)
		{
			DiagnosticLog.Error("access.window", error);
			answer = AccessService.Answer.Error("Máy chủ cấp quyền đang lỗi. Thử lại sau.");
		}
		finally
		{
			_busy = false;
		}
		button.Content = text;
		button.IsEnabled = true;
		if (answer.Ok.HasValue)
		{
			_changing = false;
			_inviting = false;
		}
		After(answer, quietly: false, success);
	}

	private void After(AccessService.Answer answer, bool quietly, string? note = null)
	{
		if (_access.Active)
		{
			DiagnosticLog.Info("access.granted");
			Granted();
			return;
		}
		if (answer.Failed != null)
		{
			if (!quietly)
			{
				Say(answer.Failed);
			}
		}
		else if (!quietly)
		{
			Draw(note);
		}
		if (_access.Current != AccessService.State.Pending)
		{
			_poll.Stop();
		}
	}

	private void Granted()
	{
		_poll.Stop();
		Close();
	}

	private void Heading(string text)
	{
		// Serif, as the access screen of the Mac app and the brand's login screens.
		_body.Children.Add(new TextBlock
		{
			Text = text,
			FontFamily = (FontFamily)FindResource("TitleFont"),
			FontSize = 22.0,
			FontWeight = FontWeights.Normal,
			Margin = new Thickness(0.0, 0.0, 0.0, 8.0)
		});
	}

	private void Detail(string text)
	{
		_body.Children.Add(new TextBlock
		{
			Text = text,
			FontSize = 12.5,
			LineHeight = 19.0,
			TextWrapping = TextWrapping.Wrap,
			Foreground = (Brush)FindResource("MutedBrush"),
			Margin = new Thickness(0.0, 0.0, 0.0, 14.0)
		});
	}

	private void Box(string text)
	{
		// A status note: soft red with dark red words (the color is never the only sign; the words say it).
		_body.Children.Add(new Border
		{
			Background = (Brush)FindResource("DangerSoftBrush"),
			CornerRadius = new CornerRadius(8.0),
			Padding = new Thickness(12.0, 9.0, 12.0, 9.0),
			Margin = new Thickness(0.0, 0.0, 0.0, 12.0),
			Child = new TextBlock
			{
				Text = text,
				FontSize = 12.5,
				Foreground = (Brush)FindResource("DangerBrush"),
				TextWrapping = TextWrapping.Wrap
			}
		});
	}

	private void Note(string text)
	{
		_message.Text = text;
		_message.Foreground = (Brush)FindResource("AccentBrush");
		_message.Visibility = Visibility.Visible;
	}

	private void Say(string? text)
	{
		_message.Text = text ?? "";
		_message.Foreground = (Brush)FindResource("DangerBrush");
		_message.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
	}

	private TextBox Field(string label, string value, int maxLength)
	{
		_body.Children.Add(new TextBlock
		{
			Text = label,
			FontSize = 11.0,
			Foreground = (Brush)FindResource("MutedBrush"),
			Margin = new Thickness(0.0, 0.0, 0.0, 5.0)
		});
		TextBox box = new TextBox
		{
			Text = value,
			MaxLength = maxLength,
			Margin = new Thickness(0.0, 0.0, 0.0, 12.0)
		};
		_body.Children.Add(box);
		return box;
	}

	// A quiet way to another form: muted words, no frame.
	private void Link(string text, Action click)
	{
		Button link = new Button
		{
			Content = text,
			Style = (Style)FindResource("QuietButton"),
			HorizontalAlignment = HorizontalAlignment.Center,
			Margin = new Thickness(0.0, 2.0, 0.0, 0.0)
		};
		link.Click += delegate
		{
			click();
		};
		_body.Children.Add(link);
	}

	private Button AddButton(string text, bool accent, Func<Task> click)
	{
		Button button = new Button
		{
			Content = text,
			Margin = new Thickness(0.0, 0.0, 0.0, 8.0),
			HorizontalAlignment = HorizontalAlignment.Stretch
		};
		if (accent)
		{
			button.Style = (Style)FindResource("AccentButton");
		}
		button.Click += async delegate
		{
			await click();
		};
		_body.Children.Add(button);
		return button;
	}
}
