using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using SquadEditor.Core;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>A played match; Season is the year the competition's season began, 0 for friendlies.</summary>
public sealed record SeasonMatch(ulong Home, ulong Away, DateTime Date, ulong Competition, int Season, int HomeGoals, int AwayGoals)
{
	public bool Has(ulong team) => Home == team || Away == team;
	public int For(ulong team) => Home == team ? HomeGoals : AwayGoals;
	public int Against(ulong team) => Home == team ? AwayGoals : HomeGoals;
}

/// <summary>What a player did this season in one kind of competition; RatingSum is ten times the sum of the match ratings.</summary>
public sealed record SeasonStats(int Games, int Minutes, int Goals, int Assists, int RatingSum, int Rated)
{
	public double Rating => Rated == 0 ? 0 : RatingSum / 10.0 / Rated;
}

public sealed record TableRow(ulong Team, int Played, int Won, int Drawn, int Lost, int For, int Against)
{
	public int Points => Won * 3 + Drawn;
}

/// <summary>
/// The season of a team, read only. Player +0x108 points at a record of pointers to 32-byte sums, one per kind of
/// competition (<see cref="Total"/> and the others). Matches are sicomps::FIXTURE_RESULT objects: +0x08 home team,
/// +0x10 away team, +0x20 match name (+0x18 competition), +0x30 season (two bytes, flags follow), +0x4C date, +0x64 and +0x69 goals.
/// </summary>
public static class SeasonReview
{
	public const ulong Friendlies = 0x20, League = 0x28, Cups = 0x30, Continental = 0x38, Total = 0x48;

	private const int NoScore = 255;

	private static readonly object Gate = new object();
	private static (IMemory? Memory, ulong Vtable) _type;

	// ---------------------------------------------------------------- reading

	public static SeasonStats Read(IMemory memory, ulong player, ulong kind)
	{
		Span<byte> pointer = stackalloc byte[8], sums = stackalloc byte[32];
		if (!memory.TryRead(player + 0x108, pointer) || BitConverter.ToUInt64(pointer) is var record && record == 0
			|| !memory.TryRead(record + kind, pointer) || BitConverter.ToUInt64(pointer) is var at && at == 0
			|| !memory.TryRead(at, sums))
		{
			return new SeasonStats(0, 0, 0, 0, 0, 0);
		}
		return new SeasonStats(sums[0x0C] + sums[0x0D], BitConverter.ToUInt16(sums[0x0A..]), sums[0x0F], sums[0x10], BitConverter.ToUInt16(sums[8..]), sums[0x0E]);
	}

	/// <summary>
	/// What each person did this season for one team in one competition, by person id. Competition +0xB0, then +0x378, points at its
	/// figures: +0x7B8 the competition again, +0x1278 a list of pointers, one per player and team: +0x00 person id, +0x04 team id (team +0x08), +0x08 ratings,
	/// +0x0A matches, +0x0B rated, +0x0C goals, +0x34 minutes, +0x9A assists.
	/// </summary>
	public static Dictionary<uint, SeasonStats> InCompetition(IMemory memory, ulong competition, ulong team)
	{
		var found = new Dictionary<uint, SeasonStats>();
		byte[] pointer = new byte[8], list = new byte[16], one = new byte[0xA0], teamId = new byte[4];
		ulong Pointer(ulong at) => memory.TryRead(at, pointer) ? BitConverter.ToUInt64(pointer) : 0;
		if (Pointer(competition + 0xB0) is var actual && actual == 0 || Pointer(actual + 0x378) is var figures && figures == 0
			|| Pointer(figures + 0x7B8) != competition || !memory.TryRead(figures + 0x1278, list) || !memory.TryRead(team + 8, teamId))
		{
			return found;
		}
		ulong start = BitConverter.ToUInt64(list), end = BitConverter.ToUInt64(list, 8);
		if (start == 0 || end <= start || end - start > 0x80000)
		{
			return found;
		}
		var players = new byte[(int)(end - start) & ~7];
		if (!memory.TryRead(start, players))
		{
			return found;
		}
		for (int i = 0; i < players.Length; i += 8)
		{
			// shortcut: a signing who already played this competition for another club this season may bring those figures along; split them if the game's matches ever give line-ups.
			if (memory.TryRead(BitConverter.ToUInt64(players, i), one) && BitConverter.ToUInt32(one, 4) == BitConverter.ToUInt32(teamId))
			{
				found[BitConverter.ToUInt32(one)] = new SeasonStats(one[0x0A], BitConverter.ToUInt16(one, 0x34), one[0x0C], one[0x9A], BitConverter.ToUInt16(one, 8), one[0x0B]);
			}
		}
		return found;
	}

	/// <summary>Every match the save remembers. Reads all the game's memory: not on the UI thread. Null when the game's matches cannot be found.</summary>
	public static List<SeasonMatch>? Matches(IMemory memory)
	{
		ulong vtable;
		lock (Gate)
		{
			if (!ReferenceEquals(_type.Memory, memory) || _type.Vtable == 0)
			{
				_type = (memory, memory.TryGetModule("game_plugin.dll", out MemoryRegion module) ? Rtti.FindVtable(memory, module, ".?AVFIXTURE_RESULT@sicomps@@") ?? 0 : 0);
			}
			vtable = _type.Vtable;
		}
		if (vtable == 0)
		{
			return null;
		}
		// The game keeps copies of a match, some still without its score (0-0).
		var found = new Dictionary<(ulong, ulong, DateTime, ulong), SeasonMatch>();
		byte[] match = new byte[0x70], competition = new byte[8];
		foreach (ulong address in ObjectScanner.FindObjects(memory, new[] { vtable })[vtable])
		{
			if (!memory.TryRead(address, match) || match[0x64] == NoScore || match[0x69] == NoScore)
			{
				continue;
			}
			int day = BitConverter.ToUInt16(match, 0x4C) & 0x1FF, year = BitConverter.ToUInt16(match, 0x4E);
			ulong name = BitConverter.ToUInt64(match, 0x20);
			if (day is < 1 or > 366 || year is < 1901 or > 2999 || name == 0 || !memory.TryRead(name + 0x18, competition))
			{
				continue;
			}
			var m = new SeasonMatch(BitConverter.ToUInt64(match, 8), BitConverter.ToUInt64(match, 0x10), new DateTime(year, 1, 1).AddDays(day - 1),
				BitConverter.ToUInt64(competition), BitConverter.ToUInt16(match, 0x30), match[0x64], match[0x69]);
			var key = (m.Home, m.Away, m.Date, m.Competition);
			if (!found.TryGetValue(key, out SeasonMatch? other) || m.HomeGoals + m.AwayGoals > other.HomeGoals + other.AwayGoals)
			{
				found[key] = m;
			}
		}
		return found.Values.ToList();
	}

	/// <summary>
	/// The team that won the competition in the season, 0 while it is not over. The competition's +0xA8 points at its
	/// latest edition over: +0x08 winner, +0x10 runner-up, +0x50 date, +0x56 season.
	/// </summary>
	public static ulong Winner(IMemory memory, ulong competition, int season)
	{
		Span<byte> pointer = stackalloc byte[8], edition = stackalloc byte[0x60];
		return memory.TryRead(competition + 0xA8, pointer) && BitConverter.ToUInt64(pointer) is var at && at != 0 && memory.TryRead(at, edition)
			&& BitConverter.ToUInt64(edition) == competition && BitConverter.ToUInt16(edition[0x56..]) == season ? BitConverter.ToUInt64(edition[8..]) : 0;
	}

	/// <summary>
	/// The table made from the results: points, goal difference, goals scored.
	/// shortcut: no head-to-head, points deduction or groups; read the game's own table if a league needs them.
	/// </summary>
	public static List<TableRow> Table(IEnumerable<SeasonMatch> league) =>
		league.SelectMany(m => new[] { (Team: m.Home, For: m.HomeGoals, Against: m.AwayGoals), (Team: m.Away, For: m.AwayGoals, Against: m.HomeGoals) })
			.GroupBy(r => r.Team)
			.Select(g => new TableRow(g.Key, g.Count(), g.Count(r => r.For > r.Against), g.Count(r => r.For == r.Against), g.Count(r => r.For < r.Against), g.Sum(r => r.For), g.Sum(r => r.Against)))
			.OrderByDescending(r => r.Points).ThenByDescending(r => r.For - r.Against).ThenByDescending(r => r.For).ToList();

	/// <summary>The latest season; one named after next year, as some competitions are, waits for that year.</summary>
	public static int CurrentSeason(List<SeasonMatch> own)
	{
		int year = own.Select(m => m.Date.Year).DefaultIfEmpty().Max();
		return own.Select(m => m.Season).Where(s => s <= year).DefaultIfEmpty().Max();
	}

	/// <summary>"2028/29", or "2028" for a season within one year.</summary>
	public static string SeasonName(int season, DateTime firstMatch) =>
		firstMatch.Month >= 6 ? $"{season}/{(season + 1) % 100:00}" : season.ToString();

	// ---------------------------------------------------------------- drawing

	private sealed record Line(PlayerRow Player, SeasonStats Stats)
	{
		public string Name => Player.Name;
		public string Position => Player.PositionsText;
		public int PositionOrder => Player.PositionOrder;
		public int Games => Stats.Games;
		public int Minutes => Stats.Minutes;
		public int Goals => Stats.Goals;
		public int Assists => Stats.Assists;
		public double Rating => Stats.Rating;
		public string RatingText => Stats.Rated == 0 ? "–" : Rating.ToString("0.00", CoreText.Culture);
	}

	/// <param name="matches">Null while they are read.</param>
	/// <param name="missing">The game's matches could not be found.</param>
	/// <param name="kind">What the players' table shows: a kind of competition, or the address of one.</param>
	public static UIElement View(GameData data, INavigator nav, ulong team, List<PlayerRow> squad, List<SeasonMatch>? matches, bool missing, ulong kind, Action<ulong> pickedKind)
	{
		var page = new StackPanel();
		List<SeasonMatch> own = matches?.Where(m => m.Season > 0 && m.Has(team)).ToList() ?? [];
		int season = CurrentSeason(own);
		own = own.Where(m => m.Season == season).OrderBy(m => m.Date).ToList();
		if (own.Count > 0)
		{
			page.Children.Add(Figures(data, team, matches!, season, own));
		}
		else
		{
			TextBlock wait = Build.Text(missing ? Build.T("Oyunun maçları bulunamadı.", "The game's matches could not be found.")
				: matches == null ? Build.T("Maçlar okunuyor…", "Reading the matches…") : Build.T("Bu sezon henüz maç yok.", "No match yet this season."), 13, Build.Res("Muted"));
			wait.Margin = new Thickness(12, 8, 12, 8);
			page.Children.Add(wait);
		}
		page.Children.Add(Best(data, nav, ClubOf(data, team), squad.Select(p => new Line(p, Read(data.Memory, p.Address, Total))).Where(l => l.Games > 0).ToList()));
		if (own.Count > 0)
		{
			page.Children.Add(Path(data, team, own));
		}
		page.Children.Add(Players(data, nav, team, squad, own, kind, pickedKind));
		return page;
	}

	internal static ulong LeagueOf(GameData data, ulong team)
	{
		try
		{
			return data.Memory.ReadPointer(team + 0x50);
		}
		catch (MemoryAccessException)
		{
			return 0;
		}
	}

	private static UIElement Figures(GameData data, ulong team, List<SeasonMatch> matches, int season, List<SeasonMatch> own)
	{
		ulong league = LeagueOf(data, team);
		List<TableRow> table = Table(matches.Where(m => m.Season == season && m.Competition == league));
		int place = table.FindIndex(r => r.Team == team);
		// Without a league match, the figures are those of all the matches.
		TableRow row = place >= 0 ? table[place] : Table(own).First(r => r.Team == team);
		ulong club = ClubOf(data, team);
		(Color colour, Color deep) = SeasonHistory.Colours(data, club);
		var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		texts.Children.Add(Big(SeasonName(season, own[0].Date), 38));
		if (place >= 0)
		{
			texts.Children.Add(Build.Text($"{Build.T("Lig sırası", "League position")} {place + 1} / {table.Count}", 15, place == 0 ? SeasonHistory.Gold : SeasonHistory.White, FontWeights.SemiBold));
		}
		var figures = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
		void Add(string caption, string value)
		{
			var one = new StackPanel { Margin = new Thickness(44, 0, 0, 0) };
			one.Children.Add(Big(value, 28));
			one.Children.Add(Build.Text(caption, 12, SeasonHistory.SoftWhite));
			figures.Children.Add(one);
		}
		if (place >= 0)
		{
			Add(Build.T("Puan", "Points"), row.Points.ToString());
		}
		Add(Build.T("G · B · M", "W · D · L"), $"{row.Won} · {row.Drawn} · {row.Lost}");
		Add(Build.T("Atılan gol", "Goals for"), row.For.ToString());
		Add(Build.T("Yenilen gol", "Goals against"), row.Against.ToString());
		var line = new DockPanel { Margin = new Thickness(24, 16, 32, 16), LastChildFill = false };
		DockPanel.SetDock(figures, Dock.Right);
		line.Children.Add(figures);
		line.Children.Add(texts);
		var panel = new Grid { ClipToBounds = true };
		if (Crest(data, club) is { } crest)
		{
			panel.Children.Add(new Image { Source = crest, Height = 210, Opacity = 0.10, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(250, -50, 0, -50), IsHitTestVisible = false });
		}
		panel.Children.Add(line);
		return ClubBand.Ink(new Border { Style = Build.StyleOf("CardBorder"), Background = new LinearGradientBrush(colour, deep, 0), CornerRadius = new CornerRadius(10), Child = panel });
	}

	internal static TextBlock Big(string text, double size, Brush? colour = null)
	{
		TextBlock t = Build.Text(text, size, colour ?? SeasonHistory.White, FontWeights.Bold);
		t.FontFamily = (FontFamily)Application.Current.Resources["DisplayFont"];
		return t;
	}

	internal static ImageSource? Crest(GameData data, ulong club) => data.ClubsByAddress.TryGetValue(club, out ClubRow? row) ? ImageLookup.Graphics.Club(row.Uid) : null;

	private static Line? Top(List<Line> played, Func<Line, double> by) => played.Where(l => by(l) > 0).OrderByDescending(by).ThenBy(l => l.Minutes).FirstOrDefault();

	/// <summary>One good match is not the best season: only those who played half as much as the most used.</summary>
	private static Line? BestRated(List<Line> played)
	{
		int most = played.Select(l => l.Minutes).DefaultIfEmpty().Max();
		return Top(played, l => l.Minutes * 2 >= most ? l.Rating : 0);
	}

	/// <summary>The players with the most goals, the most assists and the best rating of the season; null for none.</summary>
	public static (SeasonBest? Goals, SeasonBest? Assists, SeasonBest? Rating) Leaders(GameData data, IEnumerable<PlayerRow> squad)
	{
		List<Line> played = squad.Select(p => new Line(p, Read(data.Memory, p.Address, Total))).Where(l => l.Games > 0).ToList();
		static SeasonBest? Of(Line? l, Func<Line, double> value) => l == null ? null : new SeasonBest(l.Name, value(l), l.Player.Uid);
		return (Of(Top(played, l => l.Goals), l => l.Goals), Of(Top(played, l => l.Assists), l => l.Assists), Of(BestRated(played), l => Math.Round(l.Rating, 2)));
	}

	/// <summary>The best players side by side, each standing on the bottom edge of the card; the top scorer on the club's colour.</summary>
	private static UniformGrid Best(GameData data, INavigator nav, ulong club, List<Line> played)
	{
		(Color colour, Color deep) = SeasonHistory.Colours(data, club);
		var cards = new UniformGrid { Rows = 1 };
		void Add(string caption, Line? best, Func<Line, string> value)
		{
			bool first = cards.Children.Count == 0;
			var panel = new DockPanel { Height = 132 };
			if (best != null)
			{
				bool photo = ImageLookup.Graphics.Person(best.Player.Uid) != null;
				FrameworkElement face = photo ? new Image { Source = ImageLookup.Graphics.Person(best.Player.Uid), Width = 118, Height = 118 } : Build.Avatar(null, best.Name, 76, round: true);
				face.VerticalAlignment = photo ? VerticalAlignment.Bottom : VerticalAlignment.Center;
				face.Margin = photo ? new Thickness(4, 0, 0, 0) : new Thickness(18, 0, 12, 0);
				panel.Children.Add(face);
			}
			var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(best == null ? 18 : 8, 0, 10, 0) };
			texts.Children.Add(Big(best == null ? "–" : value(best), 34, first ? null : Build.Res("Text")));
			texts.Children.Add(Build.Text(caption, 12, first ? SeasonHistory.Gold : Build.Res("Muted"), FontWeights.SemiBold));
			if (best != null)
			{
				texts.Children.Add(SeasonHistory.Link(data, nav, new SeasonBest(best.Name, 0, best.Player.Uid), first ? SeasonHistory.White : Build.Res("Text"), 13));
			}
			panel.Children.Add(texts);
			var card = new Border { Style = Build.StyleOf("CardBorder"), CornerRadius = new CornerRadius(10), Child = panel };
			if (first)
			{
				card.Background = new LinearGradientBrush(deep, colour, 35);
				ClubBand.Ink(card);
			}
			cards.Children.Add(card);
		}
		Add(Build.T("Gol kralı", "Top scorer"), Top(played, l => l.Goals), l => l.Goals.ToString());
		Add(Build.T("Asist lideri", "Most assists"), Top(played, l => l.Assists), l => l.Assists.ToString());
		Add(Build.T("En iyi puan", "Best rating"), BestRated(played), l => l.RatingText);
		Add(Build.T("Dakika", "Minutes"), Top(played, l => l.Minutes), l => l.Minutes.ToString("N0", CoreText.Culture));
		return cards;
	}

	/// <summary>The competitions played, those won with their trophy, then the biggest win and the heaviest defeat.</summary>
	private static Border Path(GameData data, ulong team, List<SeasonMatch> own)
	{
		var cups = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 12) };
		foreach (var c in own.GroupBy(m => m.Competition).OrderByDescending(c => c.Count()))
		{
			CompRow? comp = data.Competitions.FirstOrDefault(r => r.Address == c.Key);
			bool won = Winner(data.Memory, c.Key, own[0].Season) == team;
			var one = new StackPanel { Width = 160, Margin = new Thickness(0, 0, 0, 6), ToolTip = comp?.Name };
			one.Children.Add(SeasonHistory.Shelf(comp?.Uid ?? 0, comp?.Name ?? "?", won));
			void Add(string text, double size, Brush? colour, FontWeight weight)
			{
				TextBlock t = Build.Text(text, size, colour, weight);
				t.HorizontalAlignment = HorizontalAlignment.Center;
				one.Children.Add(t);
			}
			Add(comp?.Name ?? "?", 12.5, null, FontWeights.SemiBold);
			Add($"{c.Sum(m => m.For(team))} - {c.Sum(m => m.Against(team))}", 17, null, FontWeights.Bold);
			Add(c.Count() == 1 ? Build.T("1 maç", "1 match") : Build.F("{0} maç", "{0} matches", c.Count()), 11.5, Build.Res("Muted"), FontWeights.Normal);
			if (won)
			{
				Add(Build.T("Şampiyon", "Winner"), 12, Build.Res("Positive"), FontWeights.SemiBold);
			}
			cups.Children.Add(one);
		}
		var extremes = new StackPanel { Width = 330, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 16, 12) };
		void Extreme(string caption, int sign, string colour)
		{
			SeasonMatch? m = own.Where(m => sign * (m.For(team) - m.Against(team)) > 0).OrderByDescending(m => sign * (m.For(team) - m.Against(team))).ThenByDescending(m => m.For(team) + m.Against(team)).FirstOrDefault();
			ulong club = m == null ? 0 : ClubOf(data, m.Home == team ? m.Away : m.Home);
			string name = m == null ? "–" : data.ClubsByAddress.TryGetValue(club, out ClubRow? row) ? row.Name : "?";
			var line = new DockPanel { Margin = new Thickness(0, 10, 0, 10) };
			if (m != null)
			{
				TextBlock score = Big($"{m.For(team)} - {m.Against(team)}", 26, Build.Res(colour));
				score.Margin = new Thickness(10, 0, 0, 0);
				DockPanel.SetDock(score, Dock.Right);
				line.Children.Add(score);
				FrameworkElement crest = Build.Avatar(Crest(data, club), name, 48, round: false);
				crest.Margin = new Thickness(0, 0, 12, 0);
				line.Children.Add(crest);
			}
			var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
			texts.Children.Add(Build.Text(caption, 11.5, Build.Res("Muted")));
			texts.Children.Add(Build.Text(name, 14, null, FontWeights.SemiBold));
			line.Children.Add(texts);
			extremes.Children.Add(line);
		}
		Extreme(Build.T("En farklı galibiyet", "Biggest win"), 1, "Positive");
		Extreme(Build.T("En ağır yenilgi", "Heaviest defeat"), -1, "Danger");
		var both = new DockPanel();
		DockPanel.SetDock(extremes, Dock.Right);
		both.Children.Add(extremes);
		both.Children.Add(cups);
		return Build.Card(Build.T("Kulvarlar", "Competitions played"), both);
	}

	/// <summary>The club of a team, 0 when it cannot be read.</summary>
	private static ulong ClubOf(GameData data, ulong team)
	{
		try
		{
			return data.Memory.ReadPointer(team + 0x30);
		}
		catch (MemoryAccessException)
		{
			return 0;
		}
	}

	/// <summary>How the players are sorted, kept while the page is redrawn.</summary>
	private static (int Index, bool Reversed) _order;

	private static Border Players(GameData data, INavigator nav, ulong team, List<PlayerRow> squad, List<SeasonMatch> own, ulong kind, Action<ulong> pickedKind)
	{
		var cards = new UniformGrid { Margin = new Thickness(8, 0, 0, 6) };
		cards.SizeChanged += (_, e) => cards.Columns = Math.Max(1, (int)(e.NewSize.Width / 215));
		(Color colour, Color deep) = SeasonHistory.Colours(data, ClubOf(data, team));
		List<Line> lines = [];
		(string Label, Func<Line, IComparable> By, bool HighFirst)[] orders =
		[
			(Build.T("Dakika", "Minutes"), l => l.Minutes, true),
			(Build.T("Maç", "Matches"), l => l.Games, true),
			(Build.T("Gol", "Goals"), l => l.Goals, true),
			(Build.T("Asist", "Assists"), l => l.Assists, true),
			(Build.T("Ortalama puan", "Average rating"), l => l.Rating, true),
			(Build.T("Mevki", "Position"), l => l.PositionOrder, false),
			(Build.T("Oyuncu", "Player"), l => l.Name, false)
		];
		void Show()
		{
			var by = orders[_order.Index];
			cards.Children.Clear();
			foreach (Line l in (by.HighFirst != _order.Reversed ? lines.OrderByDescending(by.By) : lines.OrderBy(by.By)).ThenByDescending(l => l.Minutes))
			{
				cards.Children.Add(PlayerCard(nav, l, colour, deep, _order.Index));
			}
			if (lines.Count == 0)
			{
				cards.Children.Add(Build.Text(Build.T("Bu sezon henüz maç yok.", "No match yet this season."), 13, Build.Res("Muted")));
			}
		}
		var sorts = new WrapPanel { Margin = new Thickness(8, 0, 8, 8) };
		void Labels()
		{
			for (int n = 0; n < orders.Length; n++)
			{
				((RadioButton)sorts.Children[n]).Content = orders[n].Label + (n != _order.Index ? "" : orders[n].HighFirst != _order.Reversed ? " ↓" : " ↑");
			}
		}
		for (int n = 0; n < orders.Length; n++)
		{
			int index = n;
			var b = new RadioButton { Style = Build.StyleOf("Segment"), IsChecked = n == _order.Index };
			bool picked = false;
			void Sort(bool reversed)
			{
				_order = (index, reversed);
				Labels();
				Show();
			}
			b.Checked += (_, _) =>
			{
				picked = true;
				Sort(false);
			};
			// A second click turns the order round.
			b.Click += (_, _) =>
			{
				if (!picked)
				{
					Sort(!_order.Reversed);
				}
				picked = false;
			};
			sorts.Children.Add(b);
		}
		Labels();
		ulong league = LeagueOf(data, team);
		// The league is already in the menu, alone in its kind; the competitions without a name are summer tournaments.
		var played = own.GroupBy(m => m.Competition).Where(c => c.Key != league).OrderByDescending(c => c.Count())
			.Select(c => KeyValuePair.Create(c.Key, data.Competitions.FirstOrDefault(r => r.Address == c.Key)?.Name ?? "")).Where(c => c.Value != "").ToList();
		void Fill(ulong shown)
		{
			Dictionary<uint, SeasonStats>? one = shown > Total ? InCompetition(data.Memory, shown, team) : null;
			SeasonStats Of(PlayerRow p)
			{
				var id = new byte[4];
				return one == null ? Read(data.Memory, p.Address, shown)
					: data.Memory.TryRead(p.Address + Transfers.PersonId, id) && one.TryGetValue(BitConverter.ToUInt32(id), out SeasonStats? s) ? s : new SeasonStats(0, 0, 0, 0, 0, 0);
			}
			lines = squad.Select(p => new Line(p, Of(p))).Where(l => l.Games > 0).ToList();
			Show();
		}
		// Another team does not play the same competitions.
		if (kind > Total && played.All(c => c.Key != kind))
		{
			kind = Total;
		}
		var kinds = new ComboBox
		{
			Width = 230,
			DisplayMemberPath = "Value",
			SelectedValuePath = "Key",
			ItemsSource = (KeyValuePair<ulong, string>[])
			[
				KeyValuePair.Create(Total, Build.T("Tüm resmî maçlar", "All competitive matches")),
				KeyValuePair.Create(League, Build.T("Lig", "League")),
				KeyValuePair.Create(Cups, Build.T("Kupalar", "Cups")),
				KeyValuePair.Create(Continental, Build.T("Kıta kupaları", "Continental cups")),
				.. played,
				KeyValuePair.Create(Friendlies, Build.T("Hazırlık maçları", "Friendlies"))
			],
			SelectedValue = kind
		};
		kinds.SelectionChanged += (_, _) =>
		{
			pickedKind((ulong)kinds.SelectedValue);
			Fill((ulong)kinds.SelectedValue);
		};
		Fill(kind);
		var content = new StackPanel();
		content.Children.Add(sorts);
		content.Children.Add(cards);
		return Build.Card(Build.T("Oyuncular", "Players"), content, kinds);
	}

	/// <summary>A player as a collector's card: the photo and the rating on the club's colour, the figures below, the one sorted by marked.</summary>
	private static Button PlayerCard(INavigator nav, Line line, Color colour, Color deep, int order)
	{
		var top = new Grid { Height = 122 };
		ImageSource? photo = ImageLookup.Graphics.Person(line.Player.Uid);
		FrameworkElement face = photo != null ? new Image { Source = photo, Width = 114, Height = 114 } : Build.Avatar(null, line.Name, 72, round: true);
		face.VerticalAlignment = photo != null ? VerticalAlignment.Bottom : VerticalAlignment.Center;
		face.HorizontalAlignment = HorizontalAlignment.Center;
		face.Margin = new Thickness(34, 0, 0, 0);
		top.Children.Add(face);
		var corner = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 8, 0, 0) };
		int level = line.Rating switch { < 6.5 => 1, < 6.9 => 6, < 7.2 => 11, < 7.6 => 15, _ => 18 };
		corner.Children.Add(Big(line.RatingText, 25, line.Stats.Rated == 0 ? SeasonHistory.SoftWhite : Colors.OnDark(Colors.Attribute(level))));
		corner.Children.Add(Build.Text(line.Position.Split(',')[0], 12, SeasonHistory.White, FontWeights.SemiBold));
		top.Children.Add(corner);

		var figures = new UniformGrid { Rows = 1, Margin = new Thickness(6, 8, 6, 8) };
		void Add(string caption, int value, int index)
		{
			var one = new StackPanel { Margin = new Thickness(1, 3, 1, 3) };
			foreach (TextBlock t in new[] { Build.Text(value.ToString("N0", CoreText.Culture), 15, null, FontWeights.Bold), Build.Text(caption, 10.5, Build.Res("Muted")) })
			{
				t.HorizontalAlignment = HorizontalAlignment.Center;
				one.Children.Add(t);
			}
			figures.Children.Add(new Border { CornerRadius = new CornerRadius(6), Background = index == order ? Build.Res("Stroke") : Brushes.Transparent, Child = one });
		}
		Add(Build.T("Maç", "Matches"), line.Games, 1);
		Add(Build.T("Dakika", "Minutes"), line.Minutes, 0);
		Add(Build.T("Gol", "Goals"), line.Goals, 2);
		Add(Build.T("Asist", "Ast."), line.Assists, 3);

		var name = Build.Text(line.Name, 14, null, FontWeights.SemiBold);
		var position = Build.Text(line.Position, 11, Build.Res("Muted"));
		name.HorizontalAlignment = position.HorizontalAlignment = HorizontalAlignment.Center;
		name.Margin = new Thickness(8, 8, 8, 0);
		position.Margin = new Thickness(8, 0, 8, 0);
		var all = new StackPanel();
		all.Children.Add(ClubBand.Ink(new Border { Background = new LinearGradientBrush(colour, deep, 60), CornerRadius = new CornerRadius(9, 9, 0, 0), Child = top }));
		all.Children.Add(name);
		all.Children.Add(position);
		all.Children.Add(figures);
		var card = new Border { Style = Build.StyleOf("CardBorder"), CornerRadius = new CornerRadius(10), Margin = new Thickness(0), Child = all };
		return Clickable(card, line.Name, $"{line.Name}  ·  {line.Position}", () => nav.OpenPlayer(line.Player.Address));
	}

	/// <summary>A whole card to click on, outlined in gold under the mouse.</summary>
	internal static Button Clickable(Border card, string name, string tip, Action click)
	{
		var button = new Button
		{
			Content = card, ToolTip = tip, Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand,
			HorizontalContentAlignment = HorizontalAlignment.Stretch,
			Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) }
		};
		System.Windows.Automation.AutomationProperties.SetName(button, name);
		Brush usual = card.BorderBrush;
		button.MouseEnter += (_, _) => card.BorderBrush = SeasonHistory.Gold;
		button.MouseLeave += (_, _) => card.BorderBrush = usual;
		button.Click += (_, _) => click();
		return button;
	}
}
