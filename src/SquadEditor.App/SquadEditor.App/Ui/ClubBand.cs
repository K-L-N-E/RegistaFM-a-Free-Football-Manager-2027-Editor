using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>
/// The page header in the club's colour. The club (+0xB0) points to its colours, each stored as B, G, R, 0xFF:
/// the text colour at +0xA0 and the background colour at +0xA8.
/// </summary>
public sealed class ClubBand
{
	private readonly Color _main, _second;

	private ClubBand(Color main, Color second) => (_main, _second) = (main, second);

	/// <summary>The band of this club, or null (the usual header) when there is no club or no readable colour.</summary>
	public static ClubBand? Of(IMemory memory, ulong club) =>
		Read(memory, club) is { } main ? new ClubBand(main, Second(memory, club) ?? main) : null;

	/// <summary>The club's other colour, as it is: its text colour, or its background when the band already took the text's.</summary>
	public static Color? Second(IMemory memory, ulong club) =>
		Stored(memory, club) is var (text, background) ? IsGrey(background) && !IsWhite(background) && Theme.Luminance(background) >= 0.2 ? background : text : null;

	public void Paint(Border header, UIElement texts, StackPanel pills, UIElement? arrows)
	{
		bool white = IsWhite(_main);
		// On the dark themes the white is softened: a pure one dazzles.
		Color Soft(Color c) => IsWhite(c) && !Colors.IsLight ? Darker(c, 0.94) : c;
		header.Background = Frozen(Soft(_main));
		// The second colour starts after the last figure, so that every text stays on the main one.
		header.SizeChanged += (_, _) =>
		{
			var last = pills.Children.OfType<FrameworkElement>().LastOrDefault();
			double used = last == null ? 0.5 : Math.Clamp((last.TranslatePoint(new Point(last.ActualWidth, 0), header).X + 12) / header.ActualWidth, 0, 1);
			var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
			brush.GradientStops.Add(new GradientStop(Soft(_main), used));
			brush.GradientStops.Add(new GradientStop(Soft(_second), used + (1 - used) * 0.75));
			brush.Freeze();
			header.Background = brush;
		};
		if (white)
		{
			Recolour(texts, Colors.OnLight);
			Recolour(pills, Colors.OnLight);
			if (arrows != null)
			{
				Recolour(arrows, Colors.OnLight);
			}
			if (Colors.IsLight)
			{
				// On the light theme the page is white too: the club's other colour outlines the band.
				header.BorderBrush = Theme.Luminance(_second) < 0.5 ? new SolidColorBrush(_second) : Build.Res("Muted");
				header.BorderThickness = new Thickness(2);
			}
		}
		else if (HidesRed(_main))
		{
			Recolour(pills, b => Colors.IsRed(b) ? Brushes.White : b);
		}
	}

	private static void Recolour(DependencyObject element, Func<Brush?, Brush?> change)
	{
		switch (element)
		{
			case TextBlock t: t.Foreground = change(t.Foreground); break;
			case TextElement t: t.Foreground = change(t.Foreground); break;
			case Control c: c.Foreground = change(c.Foreground); break;
			case Border b: (b.Background, b.BorderBrush) = (change(b.Background), change(b.BorderBrush)); break;
		}
		foreach (DependencyObject child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>())
		{
			Recolour(child, change);
		}
	}

	/// <summary>The club's main colour: white as it is, any other dark enough for the white text on it.</summary>
	public static Color? Read(IMemory memory, ulong club)
	{
		if (Stored(memory, club) is not var (text, c))
		{
			return null;
		}
		if (IsWhite(c))
		{
			return c;
		}
		// A grey background says nothing about the club: its text colour does.
		if (IsGrey(c) && Theme.Luminance(c) >= 0.2)
		{
			c = text;
		}
		while (Theme.Luminance(c) > 0.11)
		{
			c = Darker(c, 0.97);
		}
		return c;
	}

	/// <summary>
	/// Gives everything blue inside this element the club's colour: selected tab, buttons, title marks.
	/// Without a club or a readable colour, the theme's own accent comes back.
	/// </summary>
	public static void Tint(FrameworkElement element, IMemory memory, ulong club)
	{
		foreach (string key in new[] { "Accent", "AccentSoft", "Selection" })
		{
			element.Resources.Remove(key);
		}
		if (Stored(memory, club) is not var (text, background))
		{
			return;
		}
		Color accent = Accent(text, background, Colors.IsLight);
		Color soft = Colors.IsLight ? Mix(accent, System.Windows.Media.Colors.White, 0.78) : Mix(accent, System.Windows.Media.Colors.Black, 0.55);
		element.Resources["Accent"] = Frozen(accent);
		element.Resources["AccentSoft"] = element.Resources["Selection"] = Frozen(soft);
	}

	/// <summary>The first of the club's two colours that is not white, grey or black, made readable: white text on it, and it on the page.</summary>
	public static Color Accent(Color text, Color background, bool light)
	{
		Color c = !IsGrey(background) ? background : !IsGrey(text) ? text : Theme.Luminance(background) < Theme.Luminance(text) ? background : text;
		while (Theme.Luminance(c) > (light ? 0.155 : 0.18))
		{
			c = Darker(c, 0.97);
		}
		while (!light && Theme.Luminance(c) < 0.12)
		{
			c = Mix(c, System.Windows.Media.Colors.White, 0.04);
		}
		return c;
	}

	private static Color Mix(Color a, Color b, double part) =>
		Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * part), (byte)Math.Round(a.G + (b.G - a.G) * part), (byte)Math.Round(a.B + (b.B - a.B) * part));

	private static SolidColorBrush Frozen(Color c)
	{
		var brush = new SolidColorBrush(c);
		brush.Freeze();
		return brush;
	}

	private static (Color Text, Color Background)? Stored(IMemory memory, ulong club)
	{
		Span<byte> pointer = stackalloc byte[8], b = stackalloc byte[12];
		if (club == 0 || !memory.TryRead(club + 0xB0, pointer) || BitConverter.ToUInt64(pointer) is not (> 0 and var colours)
			|| !memory.TryRead(colours + 0xA0, b) || b[3] != 0xFF || b[11] != 0xFF)
		{
			return null;
		}
		return (Color.FromRgb(b[2], b[1], b[0]), Color.FromRgb(b[10], b[9], b[8]));
	}

	private static Color Darker(Color c, double by) => Color.FromRgb((byte)(c.R * by), (byte)(c.G * by), (byte)(c.B * by));

	private static bool IsGrey(Color c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) < 38;

	private static bool IsWhite(Color c) => IsGrey(c) && Theme.Luminance(c) >= 0.7;

	/// <summary>Red and purple bands, on which red figures cannot be read.</summary>
	public static bool HidesRed(Color c) => c.R > 2 * c.G && 2 * c.R > c.B;
}
