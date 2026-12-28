using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>
/// The human manager's club at a glance: injured, suspended, contracts ending within a year, unhappy players.
/// Only reads the game. Who is in the squad comes from the last reading of the save, the rest is live.
/// </summary>
public sealed class MyClub : ContentControl
{
	private sealed record Entry(ulong Address, string Name, string Team, string Detail);

	private readonly GameData _data;
	private readonly INavigator _nav;
	private readonly IReadOnlyList<ClubRow> _clubs;
	private List<Entry[][]> _shown = new List<Entry[][]>();

	public MyClub(GameData data, INavigator nav)
	{
		_data = data;
		_nav = nav;
		_clubs = Clubs(data);
		Focusable = false;
		Refresh();
	}

	/// <summary>One club per human manager in work; empty when unemployed.</summary>
	public static IReadOnlyList<ClubRow> Clubs(GameData data) =>
		data.Staff.Where(s => s.IsHuman && data.ClubsByAddress.ContainsKey(s.ClubAddress)).Select(s => data.ClubsByAddress[s.ClubAddress]).Distinct().ToList();

	/// <summary>Reads again, and redraws only when something changed.</summary>
	public void Refresh()
	{
		List<Entry[][]> now = _clubs.Select(Read).ToList();
		if (Content != null && now.SelectMany(c => c).Zip(_shown.SelectMany(c => c)).All(p => p.First.SequenceEqual(p.Second)))
		{
			return;
		}
		_shown = now;
		var stack = new StackPanel { Margin = new Thickness(6) };
		for (int i = 0; i < _clubs.Count; i++)
		{
			ClubRow club = _clubs[i];
			var title = new Button { Content = Build.Text(club.Name, 16, Build.Res("Text"), FontWeights.SemiBold), Style = Build.StyleOf("GhostButton"), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = Build.T("Kulüp sayfasını aç", "Open the club page") };
			title.Click += (_, _) => _nav.OpenClub(club.Address);
			stack.Children.Add(title);
			var cards = new UniformGrid { Columns = 4 };
			string[] titles =
			{
				Build.T("Sakat oyuncular", "Injured players"), Build.T("Cezalı oyuncular", "Suspended players"),
				Build.T("Sözleşmesi 1 yıl içinde bitenler", "Contract expiring within 1 year"), Build.T("Mutsuz oyuncular", "Unhappy players")
			};
			for (int k = 0; k < titles.Length; k++)
			{
				cards.Children.Add(Card(titles[k], now[i][k]));
			}
			stack.Children.Add(cards);
		}
		Content = Build.Scroll(stack);
	}

	private Entry[][] Read(ClubRow club)
	{
		// Best players first where the order below is equal.
		List<PlayerRow> squad = _data.Squads[club.Address].OrderByDescending(p => p.CA).ToList();
		// The game may have moved on since the save was read.
		DateTime today = squad.Select(p => GameData.ParseDate(_data.Read(p.Address, _data.PlayerDef, "Last Update"))).Where(d => d != null).Select(d => d!.Value).Append(_data.GameDate).Max();
		var injured = new List<(int, Entry)>();
		var banned = new List<(int, Entry)>();
		var ending = new List<(DateTime, Entry)>();
		var unhappy = new List<(int, Entry)>();
		foreach (PlayerRow p in squad)
		{
			Entry Row(string detail) => new Entry(p.Address, p.Name, p.Team, detail);
			try
			{
				IReadOnlyList<Injury> injuries = Medical.Injuries(_data.Memory, p.Address);
				if (injuries.Count > 0)
				{
					injured.Add((-injuries.Max(i => i.LongestDays), Row(Medical.Status(_data.Memory, p.Address, today))));
				}
				IReadOnlyList<Ban> bans = Medical.Bans(_data.Memory, p.Address);
				if (bans.Count > 0)
				{
					int matches = bans.Sum(b => b.Matches);
					banned.Add((-matches, Row(Build.F("Cezalı · {0} maç", "Banned · {0} m", matches))));
				}
				if (GameData.ParseDate(_data.Read(p.Address, _data.PlayerDef, "Contract Expires")) is { } end && end <= today.AddYears(1))
				{
					ending.Add((end, Row($"{end:dd.MM.yyyy}")));
				}
				if (Unhappiness.Read(_data.Memory, p.Address) is { Current: > 0 } complaints)
				{
					unhappy.Add((-complaints.Current, Row(Build.F("Süren şikâyet: {0}", "Current complaints: {0}", complaints.Current))));
				}
			}
			catch (MemoryAccessException)
			{
				// The game moved this player while it was read: the next refresh shows them.
			}
		}
		static Entry[] Sorted<T>(List<(T Order, Entry Row)> rows) => rows.OrderBy(r => r.Order).Select(r => r.Row).ToArray();
		return new[] { Sorted(injured), Sorted(banned), Sorted(ending), Sorted(unhappy) };
	}

	private Border Card(string title, Entry[] entries)
	{
		var list = new StackPanel { Margin = new Thickness(6, 0, 6, 10) };
		if (entries.Length == 0)
		{
			TextBlock none = Build.Text(Build.T("Kimse yok.", "Nobody."), 13, Build.Res("Positive"));
			none.Margin = new Thickness(8, 0, 8, 0);
			list.Children.Add(none);
		}
		foreach (Entry e in entries)
		{
			var text = new StackPanel();
			text.Children.Add(Build.Text(e.Name, 13, Build.Res("Text"), FontWeights.SemiBold));
			text.Children.Add(Build.Text(e.Team.Length > 0 ? $"{e.Detail}  ·  {e.Team}" : e.Detail, 12, Build.Res("Muted")));
			var open = new Button { Content = text, Style = Build.StyleOf("GhostButton"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 4, 8, 4) };
			open.Click += (_, _) => _nav.OpenPlayer(e.Address);
			list.Children.Add(open);
		}
		Border card = Build.Card($"{title} ({entries.Length})", list);
		card.VerticalAlignment = VerticalAlignment.Top;
		return card;
	}
}
