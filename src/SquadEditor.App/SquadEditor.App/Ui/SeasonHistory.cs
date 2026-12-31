using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SquadEditor.Core;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>The best of a season in one figure: a player and his goals, assists or rating.</summary>
public sealed record SeasonBest(string Name, double Value, uint Uid);

public sealed record SeasonTrophy(string Name, uint Uid);

/// <summary>One season of one team, as kept by the editor. Place is 0 when the league's table is not known; Unsure when a trophy may be missing.</summary>
public sealed record SeasonRecord(string Save, uint Team, int Season, string Name, int Matches, int Place, int Teams, int Points, int Won, int Drawn, int Lost, int For, int Against,
	List<SeasonTrophy> Trophies, bool Unsure, SeasonBest? Scorer, SeasonBest? Assists, SeasonBest? Rating)
{
	public int Played => Won + Drawn + Lost;
}

/// <summary>
/// The seasons of the managed teams, kept in a file of the editor since the game forgets them. Every reading of the matches
/// updates the current season, and the past ones the game still remembers.
/// </summary>
public static class SeasonHistory
{
	private static readonly object Gate = new object();

	public static string FilePath { get; set; } = Path.Combine(Path.GetDirectoryName(ErrorLog.FilePath)!, "seasons.json");

	public static List<SeasonRecord> Load()
	{
		lock (Gate)
		{
			return File.Exists(FilePath) ? JsonSerializer.Deserialize<List<SeasonRecord>>(File.ReadAllText(FilePath)) ?? [] : [];
		}
	}

	/// <summary>Records the seasons of a team. Not on the UI thread.</summary>
	/// <param name="squad">The team's players, for the best ones of the current season.</param>
	public static void Update(GameData data, ulong team, IReadOnlyList<PlayerRow> squad, List<SeasonMatch> matches)
	{
		if (!data.SaveKey.StartsWith("save:", StringComparison.Ordinal))
		{
			return;
		}
		List<SeasonRecord> read = Read(data, team, squad, matches);
		if (read.Count == 0)
		{
			return;
		}
		lock (Gate)
		{
			// An unreadable file throws here, so it is never written over.
			List<SeasonRecord> all = Load(), before = all.ToList();
			int current = read.Max(r => r.Season);
			foreach (SeasonRecord r in read)
			{
				int at = all.FindIndex(o => (o.Save, o.Team, o.Season) == (r.Save, r.Team, r.Season));
				if (at >= 0)
				{
					all[at] = Merge(all[at], r, r.Season == current);
				}
				else if (r.Season == current || r.Place > 0)
				{
					all.Add(r);
				}
			}
			string text = JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true });
			if (text == JsonSerializer.Serialize(before, new JsonSerializerOptions { WriteIndented = true }))
			{
				return;
			}
			Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
			// Written aside first: a stop in the middle leaves the old file whole.
			File.WriteAllText(FilePath + ".tmp", text);
			File.Move(FilePath + ".tmp", FilePath, overwrite: true);
		}
	}

	/// <summary>The seasons the game still has the matches of, oldest first.</summary>
	private static List<SeasonRecord> Read(GameData data, ulong team, IReadOnlyList<PlayerRow> squad, List<SeasonMatch> matches)
	{
		List<SeasonMatch> own = matches.Where(m => m.Season > 0 && m.Has(team)).ToList();
		int current = SeasonReview.CurrentSeason(own);
		uint id = data.Memory.Read<uint>(team + 8);
		ulong currentLeague = SeasonReview.LeagueOf(data, team);
		var read = new List<SeasonRecord>();
		foreach (var season in own.Where(m => m.Season <= current).GroupBy(m => m.Season).OrderBy(s => s.Key))
		{
			bool now = season.Key == current;
			// A team can have changed league since: a past one is where it played most.
			ulong league = now ? currentLeague : season.GroupBy(m => m.Competition).OrderByDescending(c => c.Count()).First().Key;
			List<TableRow> table = SeasonReview.Table(matches.Where(m => m.Season == season.Key && m.Competition == league));
			int place = table.FindIndex(r => r.Team == team);
			bool whole = now || Whole(table);
			TableRow row = place >= 0 ? table[place] : SeasonReview.Table(season).First(r => r.Team == team);
			var best = now ? SeasonReview.Leaders(data, squad) : Records(data, team, season.Key);
			var won = season.Select(m => m.Competition).Distinct()
				.Select(c => (Competition: c, Won: now ? SeasonReview.Winner(data.Memory, c, season.Key) == team : Won(data.Memory, matches.Where(m => m.Season == season.Key && m.Competition == c).ToList(), team))).ToList();
			read.Add(new SeasonRecord(data.SaveKey, id, season.Key, SeasonReview.SeasonName(season.Key, season.Min(m => m.Date)), season.Count(),
				whole ? place + 1 : 0, whole && place >= 0 ? table.Count : 0, row.Points, row.Won, row.Drawn, row.Lost, row.For, row.Against,
				won.Where(w => w.Won == true).Select(w => data.Competitions.FirstOrDefault(r => r.Address == w.Competition)).OfType<CompRow>().Where(c => c.Name != "").Select(c => new SeasonTrophy(c.Name, c.Uid)).OrderBy(t => t.Name).ToList(),
				now || won.Any(w => w.Won == null),
				best.Goals, best.Assists, best.Rating));
		}
		return read;
	}

	/// <summary>
	/// Whether the team won a competition of a past season; null when it cannot be told. The game names only the latest winner:
	/// before it, the first of a whole league or the winner of a cup's final. A cup has about as many matches as teams, some being replayed;
	/// with many more, the last match may be a play-off.
	/// </summary>
	public static bool? Won(IMemory memory, List<SeasonMatch> competition, ulong team)
	{
		ulong winner = SeasonReview.Winner(memory, competition[0].Competition, competition[0].Season);
		if (winner != 0)
		{
			return winner == team;
		}
		List<TableRow> table = SeasonReview.Table(competition);
		if (Whole(table))
		{
			return table[0].Team == team;
		}
		DateTime end = competition.Max(m => m.Date);
		List<SeasonMatch> last = competition.Where(m => m.Date == end).ToList();
		return last.Count != 1 || competition.Count >= table.Count + table.Count / 10 ? null
			: !last[0].Has(team) ? false
			: last[0].HomeGoals == last[0].AwayGoals ? null : last[0].For(team) > last[0].Against(team);
	}

	/// <summary>A finished league: everyone played as often. One the game has only a part of would give a wrong table.</summary>
	private static bool Whole(List<TableRow> table) => table.Count > 1 && table[0].Played >= 10 && table.All(r => r.Played == table[0].Played);

	/// <summary>What is known of a season once it is read again. The game forgets: nothing known is lost to a poorer reading.</summary>
	private static SeasonRecord Merge(SeasonRecord old, SeasonRecord read, bool current)
	{
		// Fewer matches in the current season: an older save was loaded, and it is played again from there.
		if (current && read.Matches < old.Matches)
		{
			return read;
		}
		SeasonRecord figures = current || read.Place > 0 && read.Played >= old.Played ? read : old;
		// A best player who left, or figures the game has set back to zero.
		static SeasonBest? Best(SeasonBest? a, SeasonBest? b) => b == null || a != null && a.Value > b.Value ? a : b;
		return figures with
		{
			Matches = Math.Max(old.Matches, read.Matches),
			Trophies = old.Trophies.Union(read.Trophies).OrderBy(t => t.Name).ToList(),
			Unsure = old.Unsure && read.Unsure,
			Scorer = Best(old.Scorer, read.Scorer),
			Assists = Best(old.Assists, read.Assists),
			Rating = read.Rating ?? old.Rating
		};
	}

	/// <summary>
	/// The club's record scorer, assister and rating, when they date from the season: nobody did better that year.
	/// Club +0xB0, then +0x50, points at its records: person (+0x230, +0x2A8, +0x2D8; a player's person starts at +0x288),
	/// season and value.
	/// </summary>
	public static (SeasonBest? Goals, SeasonBest? Assists, SeasonBest? Rating) Records(GameData data, ulong team, int season)
	{
		var records = new byte[0x300];
		try
		{
			ulong at = data.Memory.ReadPointer(data.Memory.ReadPointer(data.Memory.ReadPointer(team + 0x30) + 0xB0) + 0x50);
			// The kinds of record, in case the game's layout changes.
			if (!data.Memory.TryRead(at, records) || records[0x229] != 0x1D || records[0x2A1] != 0x21 || records[0x2C9] != 0x23)
			{
				return default;
			}
		}
		catch (MemoryAccessException)
		{
			return default;
		}
		SeasonBest? Of(int person, int year, double value)
		{
			ulong player = BitConverter.ToUInt64(records, person) - 0x288;
			return BitConverter.ToUInt16(records, year) == season && data.Players.FirstOrDefault(p => p.Address == player) is { } p ? new SeasonBest(p.Name, value, p.Uid) : null;
		}
		return (Of(0x230, 0x248, records[0x24B]), Of(0x2A8, 0x2B8, records[0x2BA]), Of(0x2D8, 0x2E4, Math.Round(BitConverter.ToSingle(records, 0x2E0), 2)));
	}

	// ---------------------------------------------------------------- drawing

	/// <summary>A card for each season kept for a team, the latest first.</summary>
	/// <param name="matches">Null while they are read.</param>
	/// <param name="missing">The game's matches could not be found.</param>
	public static UIElement View(GameData data, INavigator nav, ulong club, ulong team, List<SeasonMatch>? matches, bool missing)
	{
		var page = new StackPanel { Margin = new Thickness(6, 10, 0, 0) };
		List<SeasonRecord> seasons = [];
		int current = SeasonReview.CurrentSeason(matches?.Where(m => m.Season > 0 && m.Has(team)).ToList() ?? []);
		if (matches != null)
		{
			try
			{
				uint id = data.Memory.Read<uint>(team + 8);
				// Later seasons are those of a newer save of the same career.
				seasons = Load().Where(r => r.Save == data.SaveKey && r.Team == id && r.Season <= current).OrderByDescending(r => r.Season).ToList();
			}
			catch (Exception ex) when (ex is MemoryAccessException or IOException or UnauthorizedAccessException or JsonException)
			{
				ErrorLog.Write(ex);
			}
		}
		foreach (SeasonRecord season in seasons)
		{
			page.Children.Add(Card(data, nav, club, season, season.Season < current));
		}
		if (seasons.Count == 0)
		{
			page.Children.Add(Build.Text(missing ? Build.T("Oyunun maçları bulunamadı.", "The game's matches could not be found.")
				: matches == null ? Build.T("Maçlar okunuyor…", "Reading the matches…") : Build.T("Bu sezon henüz maç yok.", "No match yet this season."), 13, Build.Res("Muted")));
		}
		return page;
	}

	internal static readonly Brush Gold = Solid(0xFF, 0xF5, 0xC4, 0x51), White = Solid(0xFF, 0xFF, 0xFF, 0xFF), SoftWhite = Solid(0xB8, 0xFF, 0xFF, 0xFF);

	private static SolidColorBrush Solid(byte a, byte r, byte g, byte b)
	{
		var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
		brush.Freeze();
		return brush;
	}

	/// <summary>The club's colour and a darker one, for the gradient of a panel; <see cref="ClubBand.Ink"/> makes its writing readable.</summary>
	internal static (Color Colour, Color Deep) Colours(GameData data, ulong club)
	{
		Color c = ClubBand.Panel(data.Memory, club);
		// Dark text needs the whole gradient light.
		double by = ClubBand.IsLight(c) ? 0.88 : 0.45;
		return (c, Color.FromRgb((byte)(c.R * by), (byte)(c.G * by), (byte)(c.B * by)));
	}

	/// <summary>The season on the club's colour, its trophies as in a cabinet, then its best players, the top scorer in front.</summary>
	private static Border Card(GameData data, INavigator nav, ulong club, SeasonRecord season, bool over)
	{
		(Color colour, Color deep) = Colours(data, club);
		var row = new Grid { MinHeight = 172 };
		foreach (GridLength width in new[] { new GridLength(255), new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
		{
			row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
		}
		void Put(UIElement e, int column)
		{
			Grid.SetColumn(e, column);
			row.Children.Add(e);
		}
		Put(Summary(data, club, season, over, new LinearGradientBrush(colour, deep, 35)), 0);
		Put(Cabinet(season, over && season.Unsure), 1);
		if (season.Scorer == null && season.Assists == null && season.Rating == null)
		{
			if (over)
			{
				TextBlock none = Build.Text(Build.T("Oyun bu sezonun en iyi oyuncularını artık bilmiyor.", "The game no longer knows the best players of this season."), 12, Build.Res("Muted"));
				none.TextWrapping = TextWrapping.Wrap;
				none.Width = 220;
				none.Margin = new Thickness(0, 0, 24, 0);
				Put(none, 2);
			}
		}
		else
		{
			var others = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Width = 230, Margin = new Thickness(0, 0, 16, 0) };
			void Add(string caption, SeasonBest? b, string format)
			{
				if (b != null)
				{
					others.Children.Add(Runner(data, nav, caption, b, format));
				}
			}
			Add(Build.T("Asist lideri", "Most assists"), season.Assists, "0");
			Add(Build.T("En iyi puan", "Best rating"), season.Rating, "0.00");
			Put(others, 2);
			if (season.Scorer != null)
			{
				Put(Star(data, nav, season.Scorer, new LinearGradientBrush(deep, colour, 35)), 3);
			}
		}
		return new Border { Style = Build.StyleOf("CardBorder"), CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 10, 12), Child = row };
	}

	private static Border Summary(GameData data, ulong club, SeasonRecord season, bool over, Brush background)
	{
		var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(22, 14, 14, 14) };
		TextBlock name = Build.Text(season.Name, 32, White, FontWeights.Bold);
		name.FontFamily = (FontFamily)Application.Current.Resources["DisplayFont"];
		texts.Children.Add(name);
		TextBlock place = Build.Text("", 14, White, FontWeights.SemiBold);
		if (season.Place > 0)
		{
			place.Inlines.Add(new System.Windows.Documents.Run($"{Build.T("Lig sırası", "League position")} {season.Place} / {season.Teams}") { Foreground = season.Place == 1 ? Gold : White });
		}
		if (!over)
		{
			place.Inlines.Add(new System.Windows.Documents.Run((season.Place > 0 ? "  ·  " : "") + Build.T("Sürüyor", "In progress")) { Foreground = SoftWhite });
		}
		// Longer in some languages: the line shrinks to the card instead of being cut.
		texts.Children.Add(new Viewbox { Child = place, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left });
		var figures = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
		void Add(string caption, string value)
		{
			var one = new StackPanel { Margin = new Thickness(0, 0, 20, 0) };
			one.Children.Add(Build.Text(value, 15, White, FontWeights.Bold));
			one.Children.Add(Build.Text(caption, 11, SoftWhite));
			figures.Children.Add(one);
		}
		Add(Build.T("Puan", "Points"), season.Points.ToString());
		Add(Build.T("G · B · M", "W · D · L"), $"{season.Won} · {season.Drawn} · {season.Lost}");
		Add(Build.T("Gol", "Goals"), $"{season.For} - {season.Against}");
		texts.Children.Add(figures);
		var panel = new Grid { ClipToBounds = true };
		if (data.ClubsByAddress.TryGetValue(club, out ClubRow? row) && ImageLookup.Graphics.Club(row.Uid) is { } crest)
		{
			panel.Children.Add(new Image { Source = crest, Height = 190, Opacity = 0.10, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, -24, -46, -24), IsHitTestVisible = false });
		}
		panel.Children.Add(texts);
		return ClubBand.Ink(new Border { Background = background, CornerRadius = new CornerRadius(9, 0, 0, 9), Child = panel });
	}

	/// <summary>The trophy in its glow when it is won, else the competition's logo.</summary>
	internal static Grid Shelf(uint uid, string name, bool won)
	{
		var shelf = new Grid { Height = 108 };
		if (won)
		{
			var glow = new RadialGradientBrush(Color.FromArgb(0x58, 0xF5, 0xC4, 0x51), Color.FromArgb(0, 0xF5, 0xC4, 0x51));
			glow.Freeze();
			shelf.Children.Add(new System.Windows.Shapes.Ellipse { Width = 106, Height = 108, Fill = glow });
		}
		// Without a pack of trophies, or this one in it: the competition's logo.
		FrameworkElement cup = won && ImageLookup.Graphics.Trophy(uid) is { } photo
			? new Image { Source = photo, Height = 104, MaxWidth = 98 }
			: Build.Avatar(ImageLookup.Graphics.Comp(uid), name, 70, round: false);
		cup.HorizontalAlignment = HorizontalAlignment.Center;
		shelf.Children.Add(cup);
		return shelf;
	}

	private static WrapPanel Cabinet(SeasonRecord season, bool unsure)
	{
		var trophies = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(8) };
		foreach (SeasonTrophy t in season.Trophies)
		{
			var one = new StackPanel { Width = 106, Margin = new Thickness(0, 4, 0, 0), ToolTip = t.Name };
			one.Children.Add(Shelf(t.Uid, t.Name, won: true));
			TextBlock label = Build.Text(t.Name, 11.5, null, FontWeights.SemiBold);
			label.TextAlignment = TextAlignment.Center;
			label.TextWrapping = TextWrapping.Wrap;
			label.Height = 32;
			label.Margin = new Thickness(0, 4, 0, 0);
			label.VerticalAlignment = VerticalAlignment.Top;
			one.Children.Add(label);
			trophies.Children.Add(one);
		}
		if (unsure || season.Trophies.Count == 0)
		{
			trophies.Children.Add(Build.Text(!unsure ? Build.T("Kupa yok", "No trophy") : season.Trophies.Count > 0 ? "?" : Build.T("Kupalar bilinmiyor", "Trophies unknown"), 13, Build.Res("Muted")));
		}
		return trophies;
	}

	internal static Button Link(GameData data, INavigator nav, SeasonBest best, Brush colour, double size)
	{
		PlayerRow? player = data.Players.FirstOrDefault(p => p.Uid == best.Uid);
		var link = new Button
		{
			Content = new TextBlock { Text = best.Name, TextTrimming = TextTrimming.CharacterEllipsis }, ToolTip = best.Name,
			Style = Build.StyleOf("LinkButton"), Foreground = colour, FontSize = size, FontWeight = FontWeights.SemiBold, IsEnabled = player != null, HorizontalAlignment = HorizontalAlignment.Left
		};
		link.Click += (_, _) => nav.OpenPlayer(player!.Address);
		return link;
	}

	private static DockPanel Runner(GameData data, INavigator nav, string caption, SeasonBest best, string format)
	{
		var line = new DockPanel { Margin = new Thickness(0, 8, 0, 8) };
		TextBlock value = Build.Text(best.Value.ToString(format, CoreText.Culture), 22, null, FontWeights.Bold);
		value.Margin = new Thickness(10, 0, 0, 0);
		DockPanel.SetDock(value, Dock.Right);
		line.Children.Add(value);
		FrameworkElement face = Build.Avatar(ImageLookup.Graphics.Person(best.Uid), best.Name, 52, round: true);
		face.Margin = new Thickness(0, 0, 12, 0);
		line.Children.Add(face);
		var who = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		who.Children.Add(Build.Text(caption, 11.5, Build.Res("Muted")));
		who.Children.Add(Link(data, nav, best, Build.Res("Text"), 13));
		line.Children.Add(who);
		return line;
	}

	/// <summary>The top scorer, standing on the bottom edge of the card.</summary>
	private static Border Star(GameData data, INavigator nav, SeasonBest best, Brush background)
	{
		var panel = new DockPanel { Width = 310 };
		if (ImageLookup.Graphics.Person(best.Uid) is { } photo)
		{
			panel.Children.Add(new Image { Source = photo, Height = 156, Width = 156, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6, 10, 0, 0) });
		}
		else
		{
			FrameworkElement initials = Build.Avatar(null, best.Name, 96, round: true);
			initials.Margin = new Thickness(24, 0, 24, 0);
			panel.Children.Add(initials);
		}
		var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 14, 0) };
		TextBlock value = Build.Text(best.Value.ToString("0", CoreText.Culture), 52, White, FontWeights.Bold);
		value.FontFamily = (FontFamily)Application.Current.Resources["DisplayFont"];
		value.LineHeight = 54;
		value.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
		texts.Children.Add(value);
		texts.Children.Add(Build.Text(Build.T("Gol kralı", "Top scorer"), 12, Gold, FontWeights.SemiBold));
		texts.Children.Add(Link(data, nav, best, White, 14));
		panel.Children.Add(texts);
		return ClubBand.Ink(new Border { Background = background, CornerRadius = new CornerRadius(0, 9, 9, 0), Child = panel });
	}
}
