using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>
/// The page header in the colour of the club, the competition or the nation. The club (+0xB0) points to its colours, each stored as B, G, R, 0xFF:
/// the text colour at +0xA0 and the background colour at +0xA8.
/// </summary>
public sealed class ClubBand
{
	private readonly Color _main, _second;

	private ClubBand(Color main, Color second) => (_main, _second) = (main, second);

	/// <summary>The band of this club, or null (the usual header) when there is no club or no readable colour.</summary>
	public static ClubBand? Of(IMemory memory, ulong club) => Of(Stored(memory, club));

	/// <summary>The band of this nation, or null (the usual header): its men's team (+0x108) keeps its colours like a club.</summary>
	public static ClubBand? OfNation(IMemory memory, ulong nation)
	{
		Span<byte> team = stackalloc byte[8];
		if (nation == 0 || !memory.TryRead(nation + 0x108, team) || Of(memory, BitConverter.ToUInt64(team)) is not { } band)
		{
			return null;
		}
		// England (unique ID 765): the game gives its team white and blue; the red of its flag is wanted instead.
		return memory.Read<uint>(nation + 0xC) == 765 ? new ClubBand(band._main, Color.FromRgb(0xCF, 0x1C, 0x2C)) : band;
	}

	/// <summary>The band of this competition, or null (the usual header) when the game has no colour for it.</summary>
	public static ClubBand? OfComp(IMemory memory, ulong comp) => Of(CompColours(memory, comp));

	private static ClubBand? Of((Color Text, Color Background)? stored) =>
		Main(stored) is { } main ? new ClubBand(main, Second(stored) ?? main) : null;

	/// <summary>The club's other colour, as it is: its text colour, or its background when the band already took the text's.</summary>
	public static Color? Second(IMemory memory, ulong club) => Second(Stored(memory, club));

	private static Color? Second((Color Text, Color Background)? stored) =>
		stored is var (text, background) ? IsGrey(background) && !IsWhite(background) && Theme.Luminance(background) >= 0.2 ? background : text : null;

	public void Paint(Border header, FrameworkElement texts, StackPanel pills, UIElement? arrows)
	{
		bool white = IsWhite(_main);
		// On the dark themes the white is softened: a pure one dazzles.
		Color Soft(Color c) => IsWhite(c) && !Colors.IsLight ? Darker(c, 0.94) : c;
		header.Background = Frozen(Soft(_main));
		// The second colour starts after the texts, so that they stay on the main one.
		header.SizeChanged += (_, _) =>
		{
			double used = Math.Clamp((texts.TranslatePoint(new Point(texts.ActualWidth, 0), header).X + 12) / header.ActualWidth, 0, 1);
			var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
			brush.GradientStops.Add(new GradientStop(Soft(_main), used));
			brush.GradientStops.Add(new GradientStop(Soft(_second), used + (1 - used) * 0.75));
			brush.Freeze();
			header.Background = brush;
		};
		// The figures sit on the second colour, whatever it is: dark boxes keep them readable.
		foreach (Border pill in pills.Children.OfType<Border>())
		{
			pill.Background = Frozen(Color.FromArgb(0xE0, 0x0B, 0x10, 0x1A));
		}
		if (white)
		{
			Recolour(texts, Colors.OnLight);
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

	/// <summary>
	/// A colour of the club for a panel: its main one, or the other when that is white. The usual header's blue without one.
	/// A light one (yellow, sky blue) stays as it is and needs <see cref="Ink"/>; any other is dark enough for white text.
	/// </summary>
	public static Color Panel(IMemory memory, ulong club)
	{
		(Color Text, Color Background)? stored = Stored(memory, club);
		Color c = Chosen(stored) is { } main && !IsWhite(main) ? main : Second(stored) ?? Color.FromRgb(0x1C, 0x3F, 0x86);
		if (IsLight(c))
		{
			return c;
		}
		while (Theme.Luminance(c) > 0.11)
		{
			c = Darker(c, 0.97);
		}
		return c;
	}

	/// <summary>Too light for white text, light enough for dark text.</summary>
	public static bool IsLight(Color c) => !IsGrey(c) && Theme.Luminance(c) >= 0.3;

	/// <summary>Turns the white writing of a panel dark when its gradient is made of a light colour.</summary>
	internal static Border Ink(Border panel)
	{
		if (panel.Background is LinearGradientBrush brush && brush.GradientStops.Any(s => IsLight(s.Color)))
		{
			Darken(panel.Child);
		}
		return panel;
	}

	private static void Darken(DependencyObject element)
	{
		static Brush? Dark(Brush? brush, byte least) => brush is SolidColorBrush { Color: var c } ? Frozen(Color.FromArgb(Math.Max(c.A, least), 0x11, 0x18, 0x27)) : brush;
		switch (element)
		{
			case Border { Background: SolidColorBrush { Color.A: 0xFF }, Child: not null }: return; // initials keep their own background
			case Border b: b.Background = Dark(b.Background, 0); break;
			case TextBlock t: t.Foreground = Dark(t.Foreground, 0xE0); break;
			case TextElement t: t.Foreground = Dark(t.Foreground, 0xE0); break;
			case Control c: c.Foreground = Dark(c.Foreground, 0xE0); break;
		}
		foreach (DependencyObject child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>())
		{
			Darken(child);
		}
	}

	/// <summary>The club's main colour: white as it is, any other dark enough for the white text on it.</summary>
	public static Color? Read(IMemory memory, ulong club) => Main(Stored(memory, club));

	/// <summary>The main colour as the game has it. A grey background says nothing about the club: its text colour does.</summary>
	private static Color? Chosen((Color Text, Color Background)? stored) =>
		stored is var (text, c) ? IsGrey(c) && !IsWhite(c) && Theme.Luminance(c) >= 0.2 ? text : c : null;

	private static Color? Main((Color Text, Color Background)? stored)
	{
		if (Chosen(stored) is not { } c || IsWhite(c) && c == stored!.Value.Background)
		{
			return Chosen(stored);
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

	/// <summary>A competition keeps its colours in itself: the text's at +0x130, the background's at +0x134. Both black: none was chosen.</summary>
	public static (Color Text, Color Background)? CompColours(IMemory memory, ulong comp)
	{
		Span<byte> b = stackalloc byte[8];
		if (comp == 0 || !memory.TryRead(comp + 0x130, b) || b[3] != 0xFF || b[7] != 0xFF || (b[0] | b[1] | b[2] | b[4] | b[5] | b[6]) == 0)
		{
			return null;
		}
		return (Color.FromRgb(b[2], b[1], b[0]), Color.FromRgb(b[6], b[5], b[4]));
	}

	private static Color Darker(Color c, double by) => Color.FromRgb((byte)(c.R * by), (byte)(c.G * by), (byte)(c.B * by));

	private static bool IsGrey(Color c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) < 38;

	private static bool IsWhite(Color c) => IsGrey(c) && Theme.Luminance(c) >= 0.7;
}
