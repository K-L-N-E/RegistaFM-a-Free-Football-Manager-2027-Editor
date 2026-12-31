using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace SquadEditor.App.Ui;

/// <summary>
/// The human manager's club at a glance: key figures, the tactic, wages, best players and prospects, pending transfers, open promises, registered squads, and injured, suspended, unhappy players and contracts of
/// players and staff ending within a year, each with its quick fix. Who is in the squad comes from the last reading of the save, the rest is
/// live. The fixes are the ones of the player page and go through the edit history (Ctrl+Z).
/// </summary>
public sealed class MyClub : ContentControl
{
	private const int FoldedRows = 5, FoldedTiles = 14, ProspectAge = 21;

	private enum Kind { Injured, Suspended, Unhappy, Promise, Deal, PlayerContract, StaffContract, Registered, NotRegistered }

	/// <summary>Urgency: 2 red, 1 orange, 0 grey.</summary>
	private sealed record Entry(Kind Kind, PlayerRow? Player, StaffRow? Staff, string Detail, string Tip, int Urgency, long Order, Promise? Promise = null, SquadList? List = null, PendingDeal? Deal = null)
	{
		public ulong Address => Player?.Address ?? Staff!.Address;
		public uint Uid => Player?.Uid ?? Staff!.Uid;
		public string Name => Player?.Name ?? Staff!.Name;
		/// <summary>The first team goes without saying.</summary>
		public string Group => Deal != null || Player?.Team == Build.T("A Takım", "First team") ? "" : Player?.Team ?? Staff!.JobDisplay;
	}

	/// <summary>Squad: what the lists of best players and prospects show, to see a change.</summary>
	private sealed record State(string Balance, string Budget, string WageBudget, string Squad, TacticPlace[]? Tactic, string? NoDeals, Entry[] Entries)
	{
		public bool Same(State o) => Balance == o.Balance && Budget == o.Budget && WageBudget == o.WageBudget && Squad == o.Squad && NoDeals == o.NoDeals
			&& (Tactic ?? []).SequenceEqual(o.Tactic ?? []) && Entries.SequenceEqual(o.Entries);
	}

	private readonly GameData _data;
	private readonly INavigator _nav;
	private readonly IReadOnlyList<ClubRow> _clubs;
	private readonly Dictionary<ClubRow, string?> _team = new Dictionary<ClubRow, string?>();
	/// <summary>The tab open below the best players, and the tabs shown whole.</summary>
	private string _tab = "";
	private readonly HashSet<string> _unfolded = new HashSet<string>();
	/// <summary>Kinds of list shown by who is not on them.</summary>
	private readonly HashSet<byte> _showOff = new HashSet<byte>();
	private readonly ScrollViewer _scroll;
	private List<State> _shown = new List<State>();
	private DateTime _lastFix;
	private readonly Dictionary<ClubRow, ulong> _tactics = new Dictionary<ClubRow, ulong>();
	private Dictionary<uint, PlayerRow> _people = new Dictionary<uint, PlayerRow>();
	private bool _withBall = true, _searching;
	/// <summary>Null until chosen: players first, unless only staff contracts are ending.</summary>
	private bool? _staffContracts;
	private DateTime _nextSearch, _nextDeals;
	/// <summary>Null until read, or when the game's list was not found.</summary>
	private List<PendingDeal>? _deals;
	private bool _readingDeals;
	private enum Page { Overview, Review, History }
	private Page _page;
	private List<SeasonMatch>? _matches;
	private bool _readingMatches, _noMatches;
	private DateTime _nextMatches;
	private string _seasonFigures = "";
	private ulong _seasonKind = SeasonReview.Total;

	public MyClub(GameData data, INavigator nav)
	{
		_data = data;
		_nav = nav;
		_clubs = Clubs(data);
		Focusable = false;
		// Kept while the content is redrawn, so the scroll position stays.
		Content = _scroll = Build.Scroll(new StackPanel());
		Refresh();
	}

	/// <summary>One club per human manager in work; empty when unemployed.</summary>
	public static IReadOnlyList<ClubRow> Clubs(GameData data) =>
		data.Staff.Where(s => s.IsHuman && data.ClubsByAddress.ContainsKey(s.ClubAddress)).Select(s => data.ClubsByAddress[s.ClubAddress]).Distinct().ToList();

	/// <summary>Reads again, and redraws only when something changed.</summary>
	public void Refresh()
	{
		List<State> now = _clubs.Select(Read).ToList();
		if (now.Any(s => s.Tactic == null))
		{
			_ = FindTactics();
		}
		_ = FindDeals();
		if (_page != Page.Overview)
		{
			string figures = SeasonFigures();
			if (figures != _seasonFigures)
			{
				// A match was played.
				_seasonFigures = figures;
				_nextMatches = default;
				_shown = now;
				Draw();
			}
		}
		// Read once without the review too: the season is kept in the history each time the editor is opened.
		if (_page != Page.Overview || _matches == null)
		{
			_ = FindMatches();
		}
		if (now.Count == _shown.Count && now.Zip(_shown).All(p => p.First.Same(p.Second)))
		{
			return;
		}
		_shown = now;
		Draw();
	}

	/// <summary>The game may have moved on since the save was read.</summary>
	public static DateTime Today(GameData data, IEnumerable<PlayerRow> squad) =>
		squad.Select(p => GameData.ParseDate(data.Read(p.Address, data.PlayerDef, "Last Update"))).Where(d => d != null).Select(d => d!.Value).Append(data.GameDate).Max();

	private State Read(ClubRow club)
	{
		// Best players first where the order below is equal.
		List<PlayerRow> squad = _data.Squads[club.Address].OrderByDescending(p => p.CA).ToList();
		DateTime today = Today(_data, squad);
		var entries = new List<Entry>();
		void AddContract(Kind kind, PlayerRow? player, StaffRow? staff)
		{
			if (ContractEnd(player, staff) is { } end && end <= today.AddYears(1))
			{
				// In the last six months other clubs can sign a player for free.
				entries.Add(new Entry(kind, player, staff, Dates.Show(GameText(end)), "", end <= today.AddMonths(6) ? 2 : end <= today.AddMonths(9) ? 1 : 0, end.Ticks));
			}
		}
		foreach (PlayerRow p in squad)
		{
			try
			{
				IReadOnlyList<Injury> injuries = Medical.Injuries(_data.Memory, p.Address);
				if (injuries.Count > 0)
				{
					int days = injuries.Max(i => i.BackBy is { } back ? (int)Math.Ceiling((back - today).TotalDays) : i.LongestDays);
					entries.Add(new Entry(Kind.Injured, p, null, Medical.InjuryStatus(_data.Memory, p.Address, today), string.Join(", ", injuries.Select(i => i.Name)), days >= 30 ? 2 : days >= 7 ? 1 : 0, -days));
				}
				IReadOnlyList<Ban> bans = Medical.Bans(_data.Memory, p.Address);
				if (bans.Count > 0)
				{
					int matches = bans.Sum(b => b.Matches);
					entries.Add(new Entry(Kind.Suspended, p, null, Build.F("Cezalı · {0} maç", "Banned · {0} m", matches), "", matches >= 3 ? 2 : 1, -matches));
				}
				if (Unhappiness.Read(_data.Memory, p.Address) is { Current: > 0 } complaints)
				{
					entries.Add(new Entry(Kind.Unhappy, p, null, Build.F("Süren şikâyet: {0}", "Current complaints: {0}", complaints.Current), "", 2, -complaints.Current));
				}
				AddContract(Kind.PlayerContract, p, null);
			}
			catch (SquadEditor.Core.Memory.MemoryAccessException)
			{
				// The game moved this player while it was read: the next refresh shows them.
			}
		}
		foreach (StaffRow s in _data.StaffByClub[club.Address].OrderByDescending(s => s.CA))
		{
			AddContract(Kind.StaffContract, null, s);
		}
		foreach (StaffRow manager in _data.StaffByClub[club.Address].Where(s => s.IsHuman))
		{
			// Someone who left football has no page to open, so no row.
			foreach (Promise p in (Promises.Read(_data, manager.Address) ?? []).Where(p => p.Player != null || p.Staff != null))
			{
				string tip = p.Giver == manager.Address ? Build.F("{0} adlı kişiye verdiğin söz", "Your promise to {0}", p.OtherName) : Build.F("{0} adlı kişinin sana verdiği söz", "{0}'s promise to you", p.OtherName);
				entries.Add(new Entry(Kind.Promise, p.Player, p.Staff, Promises.Summary(p), tip, Promises.Urgency(p, today), p.State == PromiseState.Open ? p.Until?.Ticks ?? 0 : long.MaxValue, p));
			}
		}
		foreach (PendingDeal seen in (_deals ?? []).Where(d => d.FromClub == club.Address || d.ToClub == club.Address))
		{
			if (PendingDeals.Reread(_data, seen) is { } deal)
			{
				string when = !deal.IsSigned ? deal.Stage : deal.Day is { } day ? Build.F("geliş {0}", "arrives {0}", Dates.Show(GameText(day))) : "?";
				entries.Add(new Entry(Kind.Deal, deal.Player, null, $"{deal.From} → {deal.To}  ·  {Money.Format(deal.Fee, false)}  ·  {when}", "", deal.IsSigned ? 0 : 1, deal.Day?.Ticks ?? 0, Deal: deal));
			}
		}
		foreach (var (list, players) in Registration.Lists(_data, club, FirstTeam(club), squad))
		{
			foreach (PlayerRow p in squad)
			{
				entries.Add(new Entry(players.Contains(p) ? Kind.Registered : Kind.NotRegistered, p, null, Build.F("{0} yaşında", "{0} years old", p.Age) + $"  ·  CA {p.CA}", "", 0, -p.CA, null, list));
			}
		}
		return new State(_data.Read(club.Address, _data.ClubDef, "Balance"), _data.Read(club.Address, _data.ClubDef, "Transfer Budget"), _data.Read(club.Address, _data.ClubDef, "Wage Budget"),
			string.Join(' ', squad.Select(p => $"{p.CA}/{p.PA}")), ReadTactic(club),
			_deals != null ? null : _nextDeals == default ? Build.T("Transferler aranıyor…", "Looking for the transfers…") : Build.T("Oyunun transfer listesi bulunamadı.", "The game's list of transfers was not found."), entries.OrderBy(e => e.Order).ToArray());
	}

	/// <summary>The club's strongest team.</summary>
	private ulong FirstTeam(ClubRow club) =>
		_data.Squads[club.Address].Where(p => p.TeamAddress != 0).GroupBy(p => p.TeamAddress).OrderByDescending(g => g.Average(p => p.CA)).Select(g => g.Key).FirstOrDefault();

	private TacticPlace[]? ReadTactic(ClubRow club) =>
		_tactics.TryGetValue(club, out ulong tactics) ? ClubTactic.Read(_data.Memory, tactics, FirstTeam(club), _withBall) : null;

	/// <summary>Looks for the tactics away from the UI thread; not again before five minutes, as it reads all the game's memory.</summary>
	private async Task FindTactics()
	{
		if (_searching || DateTime.UtcNow < _nextSearch)
		{
			return;
		}
		_searching = true;
		try
		{
			var teams = _clubs.Select(c => (Club: c, Team: FirstTeam(c))).Where(c => c.Team != 0).ToList();
			PlayerRow[] players = _data.Players.ToArray();
			var (found, people) = await Task.Run(() =>
			{
				var ids = new Dictionary<uint, PlayerRow>();
				Span<byte> id = stackalloc byte[4];
				foreach (PlayerRow p in players)
				{
					if (_data.Memory.TryRead(p.Address + Transfers.PersonId, id))
					{
						ids[BitConverter.ToUInt32(id)] = p;
					}
				}
				return (teams.Select(t => (t.Club, Tactics: ClubTactic.Find(_data.Memory, t.Team))).ToList(), ids);
			});
			_people = people;
			foreach (var (club, tactics) in found)
			{
				_tactics[club] = tactics;
			}
		}
		catch (SquadEditor.Core.Memory.MemoryAccessException)
		{
			// The game is closing or loading: the next search will tell.
		}
		_nextSearch = DateTime.UtcNow.AddMinutes(5);
		_searching = false;
		_shown = _clubs.Select(Read).ToList();
		Draw();
	}

	/// <summary>Looks for new deals away from the UI thread, as the save holds tens of thousands of offers. Known ones are read again at each refresh.</summary>
	private async Task FindDeals()
	{
		if (_readingDeals || DateTime.UtcNow < _nextDeals)
		{
			return;
		}
		_readingDeals = true;
		try
		{
			ulong[] clubs = _clubs.Select(c => c.Address).ToArray();
			_deals = await Task.Run(() => PendingDeals.Find(_data, clubs));
		}
		catch (SquadEditor.Core.Memory.MemoryAccessException)
		{
			// The game is moving on: the next search will tell.
		}
		// Not finding the list means reading all the game's memory again.
		_nextDeals = DateTime.UtcNow + (_deals != null ? TimeSpan.FromSeconds(10) : TimeSpan.FromMinutes(5));
		_readingDeals = false;
		Refresh();
	}

	/// <summary>The players of a club who are in one of its teams.</summary>
	private static List<PlayerRow> Real(IEnumerable<PlayerRow> all) =>
		all.Where(p => p.Team.Length > 0 && p.Team != Build.T("Altyapı / Gri Oyuncular", "Youth / Virtual")).ToList();

	private static List<PlayerRow> FirstTeam(List<PlayerRow> real) =>
		real.GroupBy(p => p.Team).OrderByDescending(g => g.Average(p => p.CA)).FirstOrDefault()?.ToList() ?? [];

	private string SeasonFigures() =>
		string.Join("|", _clubs.SelectMany(c => _data.Squads[c.Address]).Select(p => SeasonReview.Read(_data.Memory, p.Address, SeasonReview.Total)));

	/// <summary>Reads the matches away from the UI thread, as it goes through all the game's memory; again after a match of the club, or five minutes.</summary>
	private async Task FindMatches()
	{
		if (_readingMatches || DateTime.UtcNow < _nextMatches)
		{
			return;
		}
		_readingMatches = true;
		int before = _matches?.Count ?? -1;
		_nextMatches = DateTime.UtcNow.AddMinutes(5);
		try
		{
			var teams = _clubs.Select(c => FirstTeam(Real(_data.Squads[c.Address]))).Where(t => t.Count > 0).ToList();
			List<SeasonMatch>? found = await Task.Run(() =>
			{
				List<SeasonMatch>? read = SeasonReview.Matches(_data.Memory);
				try
				{
					foreach (List<PlayerRow> team in read == null ? [] : teams)
					{
						SeasonHistory.Update(_data, team[0].TeamAddress, team, read!);
					}
				}
				catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
				{
					// The review works without its history.
					ErrorLog.Write(ex);
				}
				return read;
			});
			_noMatches = found == null;
			_matches = found ?? _matches;
		}
		catch (SquadEditor.Core.Memory.MemoryAccessException)
		{
			// The game is moving on: the next search will tell.
		}
		_readingMatches = false;
		// Drawing again would undo the sorting of the table.
		if (_page != Page.Overview && (_noMatches || _matches?.Count != before))
		{
			Draw();
		}
	}

	private SquadEditor.Core.Layout.EntityDef Def(StaffRow? staff) => staff == null ? _data.PlayerDef : staff.IsHuman ? _data.HumanDef : _data.StaffDef;

	private DateTime? ContractEnd(PlayerRow? player, StaffRow? staff) => GameData.ParseDate(_data.Read(player?.Address ?? staff!.Address, Def(staff), "Contract Expires"));

	private static string GameText(DateTime date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

	// ---------------------------------------------------------------- drawing

	private void Draw()
	{
		var stack = new StackPanel { Margin = new Thickness(6) };
		for (int i = 0; i < _clubs.Count; i++)
		{
			ClubRow club = _clubs[i];
			string? team = _team.GetValueOrDefault(club);
			List<PlayerRow> all = _data.Squads[club.Address].ToList();
			List<PlayerRow> squad = team == null ? all : all.Where(p => p.Team == team).ToList();
			Entry[] entries = _shown[i].Entries.Where(e => team == null || e.Player == null || e.Kind == Kind.Deal || e.Player.Team == team).ToArray();
			var part = new StackPanel();
			ClubBand.Tint(part, _data.Memory, club.Address);
			stack.Children.Add(part);
			part.Children.Add(Header(club, _shown[i], squad));
			part.Children.Add(Views());
			if (_page == Page.History)
			{
				// The seasons kept are those of the first team.
				if (FirstTeam(Real(all)) is { Count: > 0 } first)
				{
					part.Children.Add(SeasonHistory.View(_data, _nav, club.Address, first[0].TeamAddress, _matches, _noMatches));
				}
				continue;
			}
			if (_page == Page.Review)
			{
				List<PlayerRow> real = Real(all);
				if (real.Count > 0)
				{
					// A season is that of one team: the first one until another is picked.
					string shown = real.Any(p => p.Team == team) ? team! : FirstTeam(real)[0].Team;
					part.Children.Add(Teams(club, real, shown));
					List<PlayerRow> players = real.Where(p => p.Team == shown).ToList();
					part.Children.Add(SeasonReview.View(_data, _nav, players[0].TeamAddress, players, _matches, _noMatches, _seasonKind, k => _seasonKind = k));
				}
				continue;
			}
			part.Children.Add(Teams(club, all));

			// The right column holds a pending transfer on one line.
			var top = new Grid();
			top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4, GridUnitType.Star) });
			top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
			top.Children.Add(TacticCard(club, _shown[i].Tactic));
			var right = new DockPanel();
			Border finances = Finances(club, _shown[i], all);
			DockPanel.SetDock(finances, Dock.Top);
			right.Children.Add(finances);
			right.Children.Add(DealsCard(entries, _shown[i].NoDeals));
			Grid.SetColumn(right, 1);
			top.Children.Add(right);
			part.Children.Add(top);
			part.Children.Add(TwoColumns(
			[
				PlayersCard(club, Build.T("En iyi oyuncular", "Best players"), squad.OrderByDescending(p => p.CA), "CA", p => p.CA, p => $"PA {p.PA}"),
				PlayersCard(club, Build.F("Genç yetenekler (en fazla {0} yaş)", "Prospects ({0} or younger)", ProspectAge),
					squad.Where(p => p.Age > 0 && p.Age <= ProspectAge).OrderByDescending(p => p.PA).ThenByDescending(p => p.CA),
					"PA", p => p.PA, p => $"CA {p.CA}  ·  " + Build.F("{0} yaşında", "{0} years old", p.Age)),
			]));

			part.Children.Add(Tabs(club, entries, _shown[i].Entries, team));
		}
		_scroll.Content = stack;
	}

	/// <summary>Cards side by side; those of a row share its height.</summary>
	private static Grid TwoColumns(IEnumerable<Border> cards)
	{
		var grid = new Grid();
		grid.ColumnDefinitions.Add(new ColumnDefinition());
		grid.ColumnDefinitions.Add(new ColumnDefinition());
		int cell = 0;
		foreach (Border card in cards)
		{
			if (cell % 2 == 0)
			{
				grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			}
			Grid.SetRow(card, cell / 2);
			Grid.SetColumn(card, cell % 2);
			card.VerticalAlignment = VerticalAlignment.Stretch;
			grid.Children.Add(card);
			cell += Grid.GetColumnSpan(card);
		}
		return grid;
	}

	private Border Header(ClubRow club, State state, List<PlayerRow> squad)
	{
		TextBlock where = ClubPage.NationLine(_data, _nav, "", club.Nation, _data.NationOf(club.Address, 0xD8));
		if (club.League.Length > 0)
		{
			System.Windows.Documents.Hyperlink league = ClubPage.LeagueLink(_data, _nav, club.League, club.LeagueAddress);
			if (where.Inlines.FirstInline is { } nation)
			{
				where.Inlines.InsertBefore(nation, league);
				where.Inlines.InsertBefore(nation, new System.Windows.Documents.Run("  ·  "));
			}
			else where.Inlines.Add(league);
		}
		where.Margin = new Thickness(0, 4, 0, 0);
		var open = new Button { Content = Build.T("Kulüp sayfasını aç", "Open the club page"), Style = Build.StyleOf("LinkButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
		open.Click += (_, _) => _nav.OpenClub(club.Address);

		var pills = new List<UIElement>();
		void MoneyPill(string text, string caption)
		{
			if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double amount))
			{
				pills.Add(Build.Pill(Money.Format(amount, false), caption, amount < 0 ? Build.Res("Danger") : null));
			}
		}
		MoneyPill(state.Balance, Build.T("Bakiye", "Balance"));
		MoneyPill(state.Budget, Build.T("Transfer bütçesi", "Transfer budget"));
		pills.Add(Build.Pill(squad.Count.ToString(), Build.T("Oyuncu", "Players")));
		if (squad.Count > 0)
		{
			double ca = squad.Average(p => p.CA);
			pills.Add(Build.Pill(ca.ToString("0"), Build.T("Ortalama CA", "Average CA"), Colors.Attribute((int)Math.Round(ca / 10.0))));
			pills.Add(Build.Pill(squad.Where(p => p.Age > 0).Select(p => p.Age).DefaultIfEmpty().Average().ToString("0.0", SquadEditor.Core.CoreText.Culture), Build.T("Ortalama yaş", "Average age")));
		}
		Border header = Build.Header(Build.Avatar(ImageLookup.Graphics.Club(club.Uid), club.Name, 74, round: false), club.Name, where, open, pills, band: ClubBand.Of(_data.Memory, club.Address), kits: ImageLookup.Graphics.Kits(club.Uid));
		header.CornerRadius = new CornerRadius(6);
		return header;
	}

	private UIElement Views()
	{
		var bar = new WrapPanel { Margin = new Thickness(6, 10, 0, 0) };
		void Add(Page page, string label)
		{
			var b = new RadioButton { Content = label, Style = Build.StyleOf("Segment"), IsChecked = _page == page };
			b.Checked += (_, _) =>
			{
				_page = page;
				if (page != Page.Overview)
				{
					_seasonFigures = SeasonFigures();
					_ = FindMatches();
				}
				Draw();
			};
			bar.Children.Add(b);
		}
		Add(Page.Overview, Build.T("Genel bakış", "Overview"));
		Add(Page.Review, Build.T("Sezon özeti", "Season review"));
		Add(Page.History, Build.T("Sezon geçmişi", "Season history"));
		return bar;
	}

	/// <param name="only">The team shown when there is no view of all of them.</param>
	private UIElement Teams(ClubRow club, List<PlayerRow> all, string? only = null)
	{
		var bar = new WrapPanel { Margin = new Thickness(6, 10, 0, 6) };
		void Add(string? team, string label)
		{
			var b = new RadioButton { Content = label, Style = Build.StyleOf("Segment"), IsChecked = (only ?? _team.GetValueOrDefault(club)) == team };
			b.Checked += (_, _) => { _team[club] = team; Draw(); };
			bar.Children.Add(b);
		}
		if (only == null)
		{
			Add(null, Build.F("Tümü ({0})", "All ({0})", all.Count));
		}
		foreach (var g in all.Where(p => p.Team.Length > 0).GroupBy(p => p.Team).OrderByDescending(g => g.Average(p => p.CA)))
		{
			Add(g.Key, $"{g.Key} ({g.Count()})");
		}
		return bar;
	}

	private Border TacticCard(ClubRow club, TacticPlace[]? places)
	{
		var phases = new StackPanel { Orientation = Orientation.Horizontal };
		void Phase(string label, bool withBall)
		{
			var b = new RadioButton { Content = label, Style = Build.StyleOf("Segment"), IsChecked = _withBall == withBall };
			b.Checked += (_, _) => { _withBall = withBall; Refresh(); };
			phases.Children.Add(b);
		}
		Phase(Build.T("Topla", "With the ball"), true);
		Phase(Build.T("Topsuz", "Without the ball"), false);

		const double length = 900, width = 620, badgeWidth = 124, badgeHeight = 96;
		// The shared pitch is upright: turned right, our goal is on the left and the left flank on top.
		Canvas grass = PlayerVisuals.CreatePitchCanvas(width, length);
		grass.LayoutTransform = new RotateTransform(90);
		var pitch = new Canvas { Width = length, Height = width };
		pitch.Children.Add(grass);
		// Darker towards the edges, with the crest on the centre circle.
		var shade = new RadialGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0x78, 0, 0, 0)) { RadiusX = 0.75, RadiusY = 0.85 };
		shade.Freeze();
		pitch.Children.Add(new System.Windows.Shapes.Rectangle { Width = length, Height = width, RadiusX = 8, RadiusY = 8, Fill = shade, IsHitTestVisible = false });
		if (ImageLookup.Graphics.Club(club.Uid) is { } crest)
		{
			var mark = new Image { Source = crest, Width = 150, Height = 150, Opacity = 0.16, IsHitTestVisible = false };
			Canvas.SetLeft(mark, (length - 150) / 2);
			Canvas.SetTop(mark, (width - 150) / 2);
			pitch.Children.Add(mark);
		}
		foreach (TacticPlace place in places ?? [])
		{
			PlayerRow? p = _people.GetValueOrDefault(place.PersonId);
			var sp = new StackPanel();
			FrameworkElement photo = Build.Avatar(p == null ? null : ImageLookup.Graphics.Person(p.Uid), p?.Name ?? "?", 54, round: true);
			photo.HorizontalAlignment = HorizontalAlignment.Center;
			sp.Children.Add(photo);
			TextBlock name = Build.Text(p == null ? "—" : ClubBestXi.PitchShortName(p.Name), 13, Brushes.White, FontWeights.SemiBold);
			string position = _data.Layout.Text(Loc.Instance.Language, place.Position), roleName = place.Role.Length > 0 ? Loc.Instance["RoleName." + place.Role] : "";
			// Some languages only have full position names: too long here, so they stay in the tooltip.
			string label = string.Join(" · ", new[] { position.Length <= 4 || place.Role.Length == 0 ? position : "", place.Role.Length > 0 ? Loc.Instance["Role." + place.Role] : "" }.Where(s => s.Length > 0));
			TextBlock role = Build.Text(label, 11, new SolidColorBrush(Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF)));
			name.HorizontalAlignment = role.HorizontalAlignment = HorizontalAlignment.Center;
			sp.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0xB4, 0x08, 0x0D, 0x18)), CornerRadius = new CornerRadius(4), Padding = new Thickness(7, 0, 7, 1), HorizontalAlignment = HorizontalAlignment.Center, Child = name });
			sp.Children.Add(role);
			var badge = new Button { Content = sp, Style = Build.StyleOf("GhostButton"), Width = badgeWidth, Height = badgeHeight, Padding = new Thickness(0), ToolTip = string.Join("\n", new[] { p?.Name ?? "", position, roleName }.Where(s => s.Length > 0)) };
			badge.Resources["CardHover"] = Colors.OnDark(Build.Res("CardHover"));
			badge.Click += (_, _) =>
			{
				if (p != null) _nav.OpenPlayer(p.Address);
			};
			Canvas.SetLeft(badge, Math.Clamp((1 - place.Y) * length - badgeWidth / 2, 0, length - badgeWidth));
			Canvas.SetTop(badge, Math.Clamp(place.X * width - badgeHeight / 2, 2, width - badgeHeight - 2));
			pitch.Children.Add(badge);
		}
		if (places == null)
		{
			TextBlock wait = Build.Text(_searching ? Build.T("Taktik aranıyor…", "Looking for the tactic…") : Build.T("Taktik bulunamadı.", "Tactic not found."), 15, Brushes.White, FontWeights.SemiBold);
			Canvas.SetLeft(wait, 24);
			Canvas.SetTop(wait, 20);
			pitch.Children.Add(wait);
		}
		return Build.Card(Build.T("Taktik", "Tactic"), new Viewbox { Child = pitch, Margin = new Thickness(10, 4, 10, 10) }, phases);
	}

	/// <summary>A thin bar filled up to this part (0 to 1), in the club's colour unless another is given.</summary>
	private static Border Bar(double part, Brush? fill = null, Brush? track = null)
	{
		part = Math.Clamp(part, 0, 1);
		var grid = new Grid();
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(part, GridUnitType.Star) });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - part, GridUnitType.Star) });
		var full = new Border { CornerRadius = new CornerRadius(2.5), Background = fill };
		if (fill == null)
		{
			full.SetResourceReference(Border.BackgroundProperty, "Accent");
		}
		grid.Children.Add(full);
		return new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Background = track ?? Build.Res("Stroke"), Child = grid };
	}

	/// <summary>The wage bill on the club's colour, then the highest wages compared with each other.</summary>
	private Border Finances(ClubRow club, State state, List<PlayerRow> all)
	{
		long wages = all.Sum(p => p.Wage);
		(Color colour, Color deep) = SeasonHistory.Colours(_data, club.Address);
		var bill = new StackPanel { Margin = new Thickness(18, 12, 18, 14) };
		var figures = new DockPanel();
		var left = new StackPanel();
		left.Children.Add(SeasonReview.Big(Money.Format(wages, true), 26));
		left.Children.Add(Build.Text(Build.T("Mevcut Kadro Maaş Yükü", "Current Squad Wage Bill"), 12, SeasonHistory.SoftWhite));
		if (long.TryParse(state.WageBudget, NumberStyles.Integer, CultureInfo.InvariantCulture, out long budget) && budget > 0)
		{
			var right = new StackPanel();
			Brush used = wages > budget ? Colors.OnDark(Build.Res("Danger")) : Colors.OnDark(Build.Res("Positive"));
			foreach (TextBlock t in new[] { SeasonReview.Big($"{100.0 * wages / budget:0.0} %", 26, used), Build.Text(Build.T("Maaş Bütçesi Kullanımı", "Wage Budget Usage"), 12, SeasonHistory.SoftWhite) })
			{
				t.HorizontalAlignment = HorizontalAlignment.Right;
				right.Children.Add(t);
			}
			DockPanel.SetDock(right, Dock.Right);
			figures.Children.Add(right);
			figures.Children.Add(left);
			bill.Children.Add(figures);
			Border bar = Bar((double)wages / budget, used, new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)));
			bar.Margin = new Thickness(0, 10, 0, 6);
			bill.Children.Add(bar);
			bill.Children.Add(Build.Text($"{Build.T("Maaş bütçesi", "Wage budget")} :  {Money.Format(budget, true)}", 12, SeasonHistory.White, FontWeights.SemiBold));
		}
		else
		{
			figures.Children.Add(left);
			bill.Children.Add(figures);
		}
		var stack = new StackPanel { Margin = new Thickness(10, 2, 10, 8) };
		stack.Children.Add(ClubBand.Ink(new Border { Background = new LinearGradientBrush(colour, deep, 20), CornerRadius = new CornerRadius(8), Child = bill }));
		TextBlock caption = Build.Text(Build.T("En yüksek maaşlar", "Highest wages"), 12.5, Build.Res("Muted"), FontWeights.SemiBold);
		caption.Margin = new Thickness(6, 10, 6, 2);
		stack.Children.Add(caption);
		List<PlayerRow> top = all.OrderByDescending(p => p.Wage).Take(FoldedRows).ToList();
		foreach (PlayerRow p in top)
		{
			var line = new DockPanel();
			FrameworkElement photo = Build.Avatar(ImageLookup.Graphics.Person(p.Uid), p.Name, 34, round: true);
			photo.Margin = new Thickness(0, 0, 10, 0);
			line.Children.Add(photo);
			var texts = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
			TextBlock wage = Build.Text(Money.Format(p.Wage, true), 13, null, FontWeights.SemiBold);
			DockPanel.SetDock(wage, Dock.Right);
			texts.Children.Add(wage);
			TextBlock name = Build.Text(p.Name, 13, null, FontWeights.SemiBold);
			if (OtherTeam(p) is { Length: > 0 } team)
			{
				name.Inlines.Add(new System.Windows.Documents.Run("  ·  " + team) { Foreground = Build.Res("Muted"), FontWeight = FontWeights.Normal });
			}
			texts.Children.Add(name);
			var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
			right.Children.Add(texts);
			right.Children.Add(Bar(top[0].Wage > 0 ? (double)p.Wage / top[0].Wage : 0));
			line.Children.Add(right);
			var row = new Border { Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 3, 8, 3), Child = line };
			Button open = SeasonReview.Clickable(row, p.Name, p.Name, () => _nav.OpenPlayer(p.Address));
			open.Margin = new Thickness(0);
			stack.Children.Add(open);
		}
		Border card = Build.Card(Build.T("Finans", "Finances"), stack);
		card.VerticalAlignment = VerticalAlignment.Top;
		return card;
	}

	/// <summary>The first team goes without saying.</summary>
	private static string OtherTeam(PlayerRow p) => p.Team == Build.T("A Takım", "First team") ? "" : p.Team;

	/// <summary>The first players side by side, on the club's colour, with the figure that ranks them.</summary>
	private Border PlayersCard(ClubRow club, string title, IEnumerable<PlayerRow> players, string rank, Func<PlayerRow, int> value, Func<PlayerRow, string> detail)
	{
		(Color colour, Color deep) = SeasonHistory.Colours(_data, club.Address);
		var cards = new UniformGrid { Rows = 1, Columns = FoldedRows, Margin = new Thickness(10, 2, 2, 4) };
		foreach (PlayerRow p in players.Take(FoldedRows))
		{
			var top = new Grid { Height = 108 };
			ImageSource? photo = ImageLookup.Graphics.Person(p.Uid);
			FrameworkElement face = photo != null ? new Image { Source = photo, Width = 92, Height = 92 } : Build.Avatar(null, p.Name, 58, round: true);
			face.VerticalAlignment = VerticalAlignment.Bottom;
			face.HorizontalAlignment = HorizontalAlignment.Right;
			face.Margin = photo != null ? new Thickness(0) : new Thickness(0, 0, 10, 14);
			top.Children.Add(face);
			var corner = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(9, 5, 0, 0) };
			corner.Children.Add(SeasonReview.Big(value(p).ToString(), 22, Colors.OnDark(Colors.Attribute((int)Math.Round(value(p) / 10.0)))));
			corner.Children.Add(Build.Text(rank, 11, SeasonHistory.White, FontWeights.SemiBold));
			top.Children.Add(corner);
			var all = new StackPanel();
			all.Children.Add(ClubBand.Ink(new Border { Background = new LinearGradientBrush(colour, deep, 60), CornerRadius = new CornerRadius(9, 9, 0, 0), Child = top }));
			var texts = new StackPanel { Margin = new Thickness(6, 7, 6, 8) };
			foreach (TextBlock t in new[] { Build.Text(p.Name, 12.5, null, FontWeights.SemiBold), Build.Text(detail(p), 11.5, Build.Res("Muted")), Build.Text(OtherTeam(p), 10.5, Build.Res("Muted")) })
			{
				t.HorizontalAlignment = HorizontalAlignment.Center;
				texts.Children.Add(t);
			}
			all.Children.Add(texts);
			var card = new Border { Style = Build.StyleOf("CardBorder"), CornerRadius = new CornerRadius(10), Margin = new Thickness(0), Child = all };
			cards.Children.Add(SeasonReview.Clickable(card, p.Name, string.Join("  ·  ", new[] { p.Name, p.PositionsText, OtherTeam(p) }.Where(s => s.Length > 0)), () => _nav.OpenPlayer(p.Address)));
		}
		return Build.Card(title, cards);
	}

	/// <summary>What needs a decision, one subject at a time: the tabs hold the counts, the people are cards.</summary>
	private UIElement Tabs(ClubRow club, Entry[] entries, Entry[] whole, string? team)
	{
		int Count(params Kind[] kinds) => entries.Count(e => kinds.Contains(e.Kind));
		var tabs = new List<(string Key, string Label, Func<UIElement> Body)>
		{
			("fix", Build.T("Düzeltilecekler", "To fix") + $" ({Count(Kind.Injured, Kind.Suspended, Kind.Unhappy)})", () => ToFix(club, entries)),
			("contracts", Build.T("1 yıl içinde biten sözleşmeler", "Contracts ending within 1 year") + $" ({Count(Kind.PlayerContract, Kind.StaffContract)})", () => Contracts(club, entries)),
			("promises", Build.T("Sözler", "Promises") + $" ({Count(Kind.Promise)})", () => Tiles(club, entries.Where(e => e.Kind == Kind.Promise).ToArray(), "promises", Build.T("Söz yok.", "No promises.")))
		};
		foreach (var list in whole.Where(e => e.List != null).GroupBy(e => e.List!))
		{
			// The count is the club's, the cards follow the team chosen above.
			int count = list.Count(e => e.Kind == Kind.Registered);
			tabs.Add(("list" + list.Key.Kind, Build.F("Kayıt: {0}", "Registration: {0}", list.Key.Name) + (list.Key.Max is { } max ? $" ({count}/{max})" : $" ({count})"),
				() => Registrations(club, list.Key, list.ToArray(), count, team)));
		}
		var open = tabs.FirstOrDefault(t => t.Key == _tab, tabs[0]);
		var bar = new WrapPanel { Margin = new Thickness(8, 8, 8, 4) };
		foreach (var t in tabs)
		{
			var b = new RadioButton { Content = t.Label, Style = Build.StyleOf("Segment"), IsChecked = t.Key == open.Key };
			b.Checked += (_, _) => { _tab = t.Key; Draw(); };
			bar.Children.Add(b);
		}
		var inside = new StackPanel();
		inside.Children.Add(bar);
		inside.Children.Add(open.Body());
		// The height is held so that the page does not jump under the mouse when a shorter tab opens.
		return new Border { MinHeight = 480, Child = new Border { Style = Build.StyleOf("CardBorder"), VerticalAlignment = VerticalAlignment.Top, Child = inside } };
	}

	/// <summary>Injured, suspended and unhappy players; a line says which of them there are none of.</summary>
	private UIElement ToFix(ClubRow club, Entry[] all)
	{
		var kinds = new[] { (Kind.Injured, Build.T("Sakat yok", "Nobody injured")), (Kind.Suspended, Build.T("Cezalı yok", "Nobody suspended")), (Kind.Unhappy, Build.T("Mutsuz yok", "Nobody unhappy")) };
		var list = new StackPanel();
		string none = string.Join("  ·  ", kinds.Where(k => all.All(e => e.Kind != k.Item1)).Select(k => k.Item2));
		if (none.Length > 0)
		{
			list.Children.Add(Note("✓  " + none, "Positive"));
		}
		Entry[] entries = kinds.SelectMany(k => all.Where(e => e.Kind == k.Item1)).ToArray();
		if (entries.Length > 0)
		{
			list.Children.Add(Tiles(club, entries, "fix", ""));
		}
		return list;
	}

	private static TextBlock Note(string text, string brush)
	{
		TextBlock note = Build.Text(text, 13, Build.Res(brush), brush == "Positive" ? FontWeights.SemiBold : null);
		note.Margin = new Thickness(14, 4, 14, 8);
		note.TextWrapping = TextWrapping.Wrap;
		return note;
	}

	/// <summary>Two choices inside a tab.</summary>
	private UIElement Sides(string first, string second, bool onSecond, Action<bool> choose)
	{
		var sides = new WrapPanel { Margin = new Thickness(8, 0, 8, 6) };
		foreach (var (label, isSecond) in new[] { (first, false), (second, true) })
		{
			var b = new RadioButton { Content = label, Style = Build.StyleOf("Segment"), IsChecked = onSecond == isSecond };
			b.Checked += (_, _) => { choose(isSecond); Draw(); };
			sides.Children.Add(b);
		}
		return sides;
	}

	private UIElement Contracts(ClubRow club, Entry[] all)
	{
		int players = all.Count(e => e.Kind == Kind.PlayerContract), staff = all.Count(e => e.Kind == Kind.StaffContract);
		bool showStaff = _staffContracts ?? (players == 0 && staff > 0);
		var list = new StackPanel();
		list.Children.Add(Sides(Build.T("Oyuncular", "Players") + $" ({players})", Build.T("Personel", "Staff") + $" ({staff})", showStaff, ofStaff => _staffContracts = ofStaff));
		list.Children.Add(Tiles(club, all.Where(e => e.Kind == (showStaff ? Kind.StaffContract : Kind.PlayerContract)).ToArray(), showStaff ? "staff" : "players", Build.T("Kimse yok.", "Nobody.")));
		return list;
	}

	private UIElement Registrations(ClubRow club, SquadList list, Entry[] all, int count, string? team)
	{
		bool off = _showOff.Contains(list.Kind);
		var rows = new StackPanel();
		rows.Children.Add(Sides(Build.T("Kayıtlı", "Registered"), Build.T("Kayıtlı değil", "Not registered"), off, showOff =>
		{
			if (showOff) _showOff.Add(list.Kind); else _showOff.Remove(list.Kind);
		}));
		if (list.Max is > 0 and var places)
		{
			Border bar = Bar((double)count / places);
			bar.Margin = new Thickness(14, 2, 14, 10);
			rows.Children.Add(bar);
		}
		if (off)
		{
			rows.Children.Add(Note(Build.T("Genç oyuncular çoğu zaman kayıt olmadan oynayabilir.", "Young players can often play without being registered."), "Muted"));
		}
		Entry[] entries = all.Where(e => e.Kind == (off ? Kind.NotRegistered : Kind.Registered) && (team == null || e.Player!.Team == team)).ToArray();
		rows.Children.Add(Tiles(club, entries, $"list{list.Kind}{off}", Build.T("Kimse yok.", "Nobody."), nobody: "Muted"));
		return rows;
	}

	private UIElement Tiles(ClubRow club, Entry[] entries, string key, string nothing, string nobody = "Positive")
	{
		if (entries.Length == 0)
		{
			return Note(nothing, nobody);
		}
		(Color colour, Color deep) = SeasonHistory.Colours(_data, club.Address);
		bool open = _unfolded.Contains(key);
		var grid = new UniformGrid { Columns = 7, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10, 2, 2, 4) };
		grid.SizeChanged += (_, e) => grid.Columns = Math.Max(2, (int)(e.NewSize.Width / 185));
		foreach (Entry e in open ? entries : entries.Take(FoldedTiles))
		{
			grid.Children.Add(Tile(e, new LinearGradientBrush(colour, deep, 60)));
		}
		var all = new StackPanel();
		all.Children.Add(grid);
		if (entries.Length > FoldedTiles)
		{
			all.Children.Add(FoldButton(open, entries.Length, key));
		}
		return all;
	}

	/// <summary>One person: the photo and the figure that matters on the club's colour, then what can be done.</summary>
	private Border Tile(Entry e, Brush back)
	{
		Brush edge = e.Urgency == 2 ? Build.Res("Danger") : e.Urgency == 1 ? Colors.Attribute(8) : Build.Res("Stroke");
		// "Injured · 12 d" and "Banned · 2 m": the length goes in the corner, the word above it.
		string[] parts = e.Detail.Split('·', StringSplitOptions.TrimEntries);
		(string figure, string label, string detail) = e.Kind switch
		{
			Kind.Injured or Kind.Suspended when parts.Length == 2 => (parts[1], parts[0], ""),
			Kind.Registered or Kind.NotRegistered => (e.Player!.CA.ToString(), "CA", Build.F("{0} yaşında", "{0} years old", e.Player.Age)),
			_ => ("", "", e.Detail)
		};
		var top = new Grid { Height = 84 };
		ImageSource? photo = ImageLookup.Graphics.Person(e.Uid);
		FrameworkElement face = photo != null ? new Image { Source = photo, Width = 74, Height = 74 } : Build.Avatar(null, e.Name, 48, round: true);
		face.VerticalAlignment = VerticalAlignment.Bottom;
		face.HorizontalAlignment = figure.Length > 0 ? HorizontalAlignment.Right : HorizontalAlignment.Center;
		face.Margin = photo != null ? new Thickness(4, 0, 4, 0) : new Thickness(10, 0, 10, 12);
		top.Children.Add(face);
		if (figure.Length > 0)
		{
			var corner = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10, 6, 0, 0) };
			Brush colour = e.Kind is Kind.Registered or Kind.NotRegistered ? Colors.Attribute((int)Math.Round(e.Player!.CA / 10.0)) : edge;
			corner.Children.Add(SeasonReview.Big(figure, 20, e.Urgency == 0 && e.Kind == Kind.Injured ? SeasonHistory.White : Colors.OnDark(colour)));
			corner.Children.Add(Build.Text(label, 11, SeasonHistory.White, FontWeights.SemiBold));
			top.Children.Add(corner);
		}
		var person = new StackPanel();
		person.Children.Add(ClubBand.Ink(new Border { Background = back, CornerRadius = new CornerRadius(8, 8, 0, 0), Child = top }));
		// A coloured line marks what cannot wait.
		person.Children.Add(new Border { Background = edge, Height = e.Urgency > 0 ? 3 : 1 });
		var texts = new StackPanel { Margin = new Thickness(6, 7, 6, 2) };
		foreach (TextBlock t in new[]
		{
			Build.Text(e.Name, 12.5, Build.Res("Text"), FontWeights.SemiBold),
			Build.Text(detail, 11.5, e.Urgency > 0 ? edge : Build.Res("Muted")),
			Build.Text(e.Group, 11, Build.Res("Muted"))
		}.Where(t => t.Text.Length > 0))
		{
			t.HorizontalAlignment = HorizontalAlignment.Center;
			t.TextAlignment = TextAlignment.Center;
			t.TextWrapping = TextWrapping.Wrap;
			texts.Children.Add(t);
		}
		person.Children.Add(texts);
		Button open = SeasonReview.Clickable(new Border { Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Child = person },
			e.Name, e.Tip.Length > 0 ? e.Tip : e.Name, () => Open(e));
		open.Margin = new Thickness(0);
		open.VerticalContentAlignment = VerticalAlignment.Top;

		var all = new DockPanel();
		WrapPanel fixes = Fixes(e);
		if (e.Kind == Kind.Promise)
		{
			// Its two buttons do not fit side by side.
			fixes.Orientation = Orientation.Vertical;
		}
		fixes.HorizontalAlignment = HorizontalAlignment.Center;
		fixes.Margin = new Thickness(4, 2, 8, 8);
		DockPanel.SetDock(fixes, Dock.Bottom);
		all.Children.Add(fixes);
		all.Children.Add(open);
		return new Border { Style = Build.StyleOf("CardBorder"), CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 8, 8), Child = all };
	}

	private void Open(Entry e)
	{
		if (e.Staff == null) _nav.OpenPlayer(e.Address); else _nav.OpenStaff(e.Address);
	}

	private Border DealsCard(Entry[] all, string? nothing)
	{
		Entry[] entries = all.Where(e => e.Kind == Kind.Deal).ToArray();
		var list = new StackPanel { Margin = new Thickness(6, 0, 6, 10) };
		if (entries.Length == 0)
		{
			TextBlock none = Build.Text(nothing ?? Build.T("Kimse yok.", "Nobody."), 13, Build.Res(nothing == null ? "Positive" : "Muted"));
			none.Margin = new Thickness(8, 0, 8, 0);
			list.Children.Add(none);
		}
		bool open = _unfolded.Contains("deals");
		foreach (Entry e in open ? entries : entries.Take(FoldedRows))
		{
			list.Children.Add(Row(e));
		}
		if (entries.Length > FoldedRows)
		{
			list.Children.Add(FoldButton(open, entries.Length, "deals"));
		}
		return Build.Card(Build.T("Bekleyen transferler", "Pending transfers") + $" ({entries.Length})", list);
	}

	private Button FoldButton(bool open, int count, string key)
	{
		var more = new Button { Content = open ? Build.T("Daralt ▴", "Show less ▴") : Build.F("Tümünü göster ({0}) ▾", "Show all ({0}) ▾", count), Style = Build.StyleOf("GhostButton"), Margin = new Thickness(0, 4, 0, 0) };
		more.Click += (_, _) =>
		{
			if (!_unfolded.Remove(key))
			{
				_unfolded.Add(key);
			}
			Draw();
		};
		return more;
	}

	private WrapPanel Fixes(Entry e)
	{
		var fixes = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
		void Fix(string label, string tip, Func<string> action)
		{
			// A long label takes two lines on a narrow card.
			var text = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
			var b = new Button { Content = text, ToolTip = tip, FontSize = 11.5, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(4, 2, 0, 2), IsEnabled = !AppSettings.Current.ReadOnlyMode };
			System.Windows.Automation.AutomationProperties.SetName(b, label);
			b.Click += (_, _) => Run(action);
			fixes.Children.Add(b);
		}
		switch (e.Kind)
		{
		case Kind.Injured:
			Fix(Build.T("İyileştir", "Heal"), e.Tip, () => Heal(e.Player!));
			break;
		case Kind.Suspended:
			Fix(Build.T("Cezayı kaldır", "Lift bans"), "", () => LiftBans(e.Player!));
			break;
		case Kind.Unhappy:
			Fix(Build.T("Mutsuzluğu kaldır", "Remove unhappiness"), Build.T("Biten eski şikâyetler de silinir.", "Past complaints are removed too."), () =>
				Build.F("✓ {0}: {1} şikâyet kaldırıldı. Ctrl+Z geri alır.", "✓ {0}: {1} complaints removed. Ctrl+Z undoes it.", e.Name, Unhappiness.Clear(_data, e.Address, e.Name)));
			break;
		case Kind.Promise when e.Promise is { State: PromiseState.Open, Until: not null } promise:
			Fix(Build.T("+1 yıl", "+1 year"), Build.T("Son günü bir yıl ertele", "Move the last day one year on"), () => ExtendPromise(_data, promise, e.Name));
			Fix(Build.T("Tutuldu say", "Mark as kept"), Build.T("Söz tutulmuş sayılır", "The promise counts as kept"), () => KeepPromise(_data, promise, e.Name));
			break;
		case Kind.Deal:
			Fix(Build.T("Bedeli değiştir", "Change the price"), Build.T("Oyun, oyuncu geldiğinde bu bedeli kullanır.", "The game uses this price when the player joins."), () => ChangeFee(e.Deal!));
			break;
		case Kind.Registered:
			Fix(Build.T("Listeden çıkar", "Take off the list"), "", () => Unregister(e.Player!, e.List!));
			break;
		case Kind.NotRegistered:
			Fix(Build.T("Kaydet", "Register"), Build.T("Kayıt dönemi dışında da çalışır. Oyun bir gün sonra gösterir.", "Works outside the registration period too. The game shows it a day later."), () => Register(e.Player!, e.List!));
			break;
		case Kind.PlayerContract:
		case Kind.StaffContract:
			foreach (int years in new[] { 1, 3 })
			{
				Fix(Build.F("📝 +{0} Yıl", "📝 +{0}y", years), Build.F("Sözleşme bitişini {0} yıl uzat", "Extend contract expiry by {0} year(s)", years), () => Extend(e, years));
			}
			break;
		}
		return fixes;
	}

	/// <summary>A pending transfer on one line.</summary>
	private UIElement Row(Entry e)
	{
		var row = new DockPanel { Margin = new Thickness(0, 2, 8, 2) };
		WrapPanel fixes = Fixes(e);
		DockPanel.SetDock(fixes, Dock.Right);
		row.Children.Add(fixes);
		if (e.Deal is { } deal)
		{
			var clubs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0) };
			clubs.Children.Add(Build.Avatar(SeasonReview.Crest(_data, deal.FromClub), deal.From, 30, round: false));
			TextBlock arrow = Build.Text("→", 15, Build.Res("Muted"));
			arrow.Margin = new Thickness(7, 0, 7, 0);
			clubs.Children.Add(arrow);
			clubs.Children.Add(Build.Avatar(SeasonReview.Crest(_data, deal.ToClub), deal.To, 30, round: false));
			DockPanel.SetDock(clubs, Dock.Right);
			row.Children.Add(clubs);
		}

		var person = new DockPanel();
		FrameworkElement photo = Build.Avatar(ImageLookup.Graphics.Person(e.Uid), e.Name, 38, round: true);
		photo.Margin = new Thickness(0, 0, 10, 0);
		person.Children.Add(photo);
		var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		text.Children.Add(Build.Text(e.Name, 13, Build.Res("Text"), FontWeights.SemiBold));
		var detail = Build.Text(e.Detail, 12, e.Urgency == 2 ? Build.Res("Danger") : e.Urgency == 1 ? Colors.Attribute(8) : Build.Res("Muted"));
		detail.TextWrapping = TextWrapping.Wrap;
		if (e.Group.Length > 0)
		{
			detail.Inlines.Add(new System.Windows.Documents.Run("  ·  " + e.Group) { Foreground = Build.Res("Muted") });
		}
		text.Children.Add(detail);
		person.Children.Add(text);
		var open = new Button { Content = person, Style = Build.StyleOf("GhostButton"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(6, 3, 6, 3), ToolTip = e.Tip.Length > 0 ? e.Tip : null };
		open.Click += (_, _) => Open(e);
		row.Children.Add(open);
		// A coloured edge marks what cannot wait.
		return new Border
		{
			Background = Build.Res("Panel"), CornerRadius = new CornerRadius(6), Margin = new Thickness(4, 0, 4, 5), Child = row,
			BorderThickness = new Thickness(3, 0, 0, 0), BorderBrush = e.Urgency == 2 ? Build.Res("Danger") : e.Urgency == 1 ? Colors.Attribute(8) : Build.Res("Stroke")
		};
	}

	// ---------------------------------------------------------------- quick fixes

	private void Run(Func<string> action)
	{
		// The next player moves up under the mouse: a double click must not change them too.
		if (DateTime.UtcNow - _lastFix < TimeSpan.FromMilliseconds(500))
		{
			return;
		}
		string status;
		try
		{
			status = AppSettings.Current.ReadOnlyMode ? Build.T("Salt okunur mod açık.", "Read-only mode is on.") : action();
		}
		catch (Exception ex)
		{
			status = ex.Message;
		}
		Refresh();
		_nav.SetStatus(status);
		_lastFix = DateTime.UtcNow;
	}

	private string ChangeFee(PendingDeal deal)
	{
		var window = new DealFeeWindow(_data, deal) { Owner = Window.GetWindow(this) };
		return window.ShowDialog() == true ? window.Done!.Summary + Build.T(" Ctrl+Z geri alır.", " Ctrl+Z undoes it.") : Build.T("Hiçbir şey değiştirilmedi.", "Nothing was changed.");
	}

	private string Heal(PlayerRow p)
	{
		Medical.Heal(_data, p.Address, p.Name);
		Medical.ReadStatus(_data.Memory, p, _data.GameDate);
		return Build.F("{0} iyileşti. Ctrl+Z geri alır.", "{0} healed. Ctrl+Z undoes it.", p.Name);
	}

	public static string ExtendPromise(GameData data, Promise promise, string name) =>
		Build.F("✓ {0}: söz {1} tarihine uzatıldı. Ctrl+Z geri alır.", "✓ {0}: promise extended to {1}. Ctrl+Z undoes it.", name, Promises.DateText(Promises.Extend(data, promise, name)));

	public static string KeepPromise(GameData data, Promise promise, string name)
	{
		Promises.Keep(data, promise, Today(data, Clubs(data).SelectMany(c => data.Squads[c.Address])), name);
		return Build.F("✓ {0}: söz tutuldu sayıldı. Ctrl+Z geri alır.", "✓ {0}: promise marked as kept. Ctrl+Z undoes it.", name);
	}

	private string Register(PlayerRow p, SquadList list)
	{
		var warnings = new List<string>();
		int count = _shown.SelectMany(s => s.Entries).Count(e => e.Kind == Kind.Registered && e.List == list);
		if (count >= list.Max)
		{
			warnings.Add(Build.F("Liste dolu ({0}/{1}): oyuncu sınırın üzerinde kaydedilecek.", "The list is full ({0}/{1}): he will be registered over the limit.", count, list.Max));
		}
		if (Registration.TakesFriendlyPlace(_data.Memory, p.Address))
		{
			warnings.Add(Build.T("Bu oyuncunun belleğinde boş yer yok: hazırlık maçları kaydının yerine yazılacak. Bunun oyundaki etkisi bilinmiyor.", "This player has no free place in memory: his registration for friendlies will be replaced. What that does in the game is not known."));
		}
		if (warnings.Count > 0 && MessageBox.Show(string.Join("\n\n", warnings) + "\n\n" + Build.F("{0} yine de kaydedilsin mi?", "Register {0} anyway?", p.Name), "SquadEditor", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
		{
			return Build.T("Hiçbir şey değiştirilmedi.", "Nothing was changed.");
		}
		Registration.Register(_data, p, list);
		return Build.F("✓ {0} kaydedildi: {1}. Ctrl+Z geri alır.", "✓ {0} registered: {1}. Ctrl+Z undoes it.", p.Name, list.Name);
	}

	private string Unregister(PlayerRow p, SquadList list)
	{
		Registration.Unregister(_data, p, list);
		return Build.F("✓ {0} listeden çıkarıldı: {1}. Ctrl+Z geri alır.", "✓ {0} taken off the list: {1}. Ctrl+Z undoes it.", p.Name, list.Name);
	}

	private string LiftBans(PlayerRow p)
	{
		Medical.LiftBans(_data, p.Address, p.Name);
		Medical.ReadStatus(_data.Memory, p, _data.GameDate);
		return Build.F("{0} için ceza kaldırıldı.", "Bans lifted for {0}.", p.Name);
	}

	private string Extend(Entry e, int years)
	{
		if (ContractEnd(e.Player, e.Staff) is not { } end)
		{
			return Build.T("Okunamadı.", "Could not be read.");
		}
		DateTime next = end.AddYears(years);
		string text = GameText(next);
		_data.Session.WriteField(e.Address, _data.Field(Def(e.Staff), "Contract Expires"), text, e.Name);
		if (e.Player is { } p)
		{
			p.ContractDate = next;
			p.ContractEnd = Dates.Show(text);
		}
		else
		{
			e.Staff!.ContractEnd = text;
		}
		return Build.F("✓ {0} sözleşmesi {1} tarihine uzatıldı. Ctrl+Z geri alır.", "✓ {0}'s contract extended to {1}. Ctrl+Z undoes it.", e.Name, Dates.Show(text));
	}
}
