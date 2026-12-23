using System.Runtime.InteropServices;
using System.Windows.Media;

namespace TransLinguaWindows;

// The title bar of MSTrans's own windows in the page's own quiet neutral, ink text and a hairline border, as the
// Mac app's windows (App.xaml's brushes, so the colors live in one place). Windows 11 only; Windows 10 ignores the
// colors and keeps its own light title bar.
internal static class WindowLook
{
	private const int UseDarkMode = 20;

	private const int BorderColor = 34;

	private const int CaptionColor = 35;

	private const int TextColor = 36;

	[DllImport("dwmapi.dll")]
	private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

	public static void Paper(nint handle)
	{
		int light = 0;
		DwmSetWindowAttribute(handle, UseDarkMode, ref light, 4);
		Set(handle, CaptionColor, "PageBrush");
		Set(handle, TextColor, "InkBrush");
		Set(handle, BorderColor, "LineBrush");
	}

	private static void Set(nint handle, int attribute, string key)
	{
		if (System.Windows.Application.Current?.TryFindResource(key) is SolidColorBrush brush)
		{
			Color color = brush.Color;
			int colorRef = color.R | (color.G << 8) | (color.B << 16);
			DwmSetWindowAttribute(handle, attribute, ref colorRef, 4);
		}
	}
}
