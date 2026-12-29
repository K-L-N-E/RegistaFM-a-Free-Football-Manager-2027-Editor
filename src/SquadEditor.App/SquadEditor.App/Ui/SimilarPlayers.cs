using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>Players of other clubs of the same sex who fill a player's role on his side of the pitch, at his level or better. Reads only.</summary>
public static class SimilarPlayers
{
	private const int Shown = 20;
	private const double Below = 3;
	// Out of 20: below it a player only fills in there, such as a right back on the left.
	private const int AtHome = 15;
	// Bit 0x10 of the player's +0x2A1: a woman. Checked in FM27 on every named player with a club, against the women's flag of the club.
	private const ulong SexFlags = 0x2A1;

	private static bool? IsWoman(IMemory memory, ulong player)
	{
		byte[] flags = new byte[1];
		return memory.TryRead(player + SexFlags, flags) ? (flags[0] & 0x10) != 0 : null;
	}

	public static long Price(PlayerRow p) => p.AskingPrice > 0 ? p.AskingPrice : p.Value;

	/// <summary>The best first: the rating in the role, plus up to 3 points for a youngster with room to grow.</summary>
	public static List<(PlayerRow Player, double Rating)> Find(IEnumerable<PlayerRow> players, IMemory memory, PlayerRow self, byte[] raw, string role, double? maxPrice, int? maxAge)
	{
		double wanted = ScoutRating.RateIn(raw, role) - Below;
		IReadOnlyList<int> spots = ScoutRating.BestSpots(raw, role);
		bool? woman = IsWoman(memory, self.Address);
		var found = new List<(PlayerRow Player, double Rating)>();
		foreach (PlayerRow p in players)
		{
			if (p.Address == self.Address || (self.ClubAddress != 0 && p.ClubAddress == self.ClubAddress)
				|| (maxPrice is { } price && Price(p) > price) || (maxAge is { } age && (p.Age <= 0 || p.Age > age)))
			{
				continue;
			}
			byte[] his = new byte[69];
			if (memory.TryRead(p.Address + 0x150, his) && spots.Any(i => his[i] >= AtHome) && ScoutRating.RateIn(his, role) is var rating && rating >= wanted
				&& IsWoman(memory, p.Address) == woman)
			{
				found.Add((p, rating));
			}
		}
		return found.OrderByDescending(f => f.Rating + (f.Player.Age is > 0 and <= 23 ? Math.Min(3, f.Player.Growth * 0.1) : 0)).Take(Shown).ToList();
	}

	/// <summary>The tab, for the given role or the player's best one when it is empty; setRole changes it and keeps the limits typed.</summary>
	public static UIElement Tab(GameData data, ulong address, string chosen, INavigator nav, out Action<string> setRole)
	{
		PlayerRow? self = data.Players.FirstOrDefault(p => p.Address == address);
		byte[] raw = new byte[69];
		string best = data.Memory.TryRead(address + 0x150, raw) ? ScoutRating.Evaluate(raw).Role : "";
		string role = chosen.Length > 0 ? chosen : best;
		if (self == null || best.Length == 0)
		{
			setRole = _ => { };
			return Note(Build.T("Bu oyuncunun rolü okunamadı.", "This player's role could not be read."));
		}

		var root = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
		var top = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
		TextBox Box(string label, string text, string tip)
		{
			var caption = Build.Text(label, 12.5, Build.Res("Muted"));
			caption.Margin = new Thickness(0, 0, 6, 0);
			var box = new TextBox { Text = text, Width = 64, Height = 28, ToolTip = tip, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
			System.Windows.Automation.AutomationProperties.SetName(box, label);
			top.Children.Add(caption);
			top.Children.Add(box);
			return box;
		}
		long budget = self.ClubAddress != 0 && long.TryParse(data.Read(self.ClubAddress, data.ClubDef, "Transfer Budget"), out long b) ? b : 0;
		TextBox price = Box(Build.F("En fazla fiyat (M{0})", "Max price (M{0})", Money.Current.Symbol),
			budget > 0 ? (Money.ToDisplay(budget, false) / 1e6).ToString("0.##", SquadEditor.Core.CoreText.Culture) : "",
			Build.T("Başlangıçta kulübün transfer bütçesi. Boş: sınır yok.", "Starts at the club's transfer budget. Empty: no limit."));
		TextBox age = Box(Build.T("En fazla yaş", "Max age"), "", Build.T("Boş: sınır yok.", "Empty: no limit."));
		var compare = new Button { Content = Build.T("⚖ Karşılaştır", "⚖ Compare"), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 16, 0) };
		top.Children.Add(compare);
		TextBlock info = Build.Text("", 12.5, Build.Res("Muted"));
		info.ToolTip = Build.T("Başka bir rol için sayfanın üstündeki rol listesini kullan.", "For another role, use the role list at the top of the page.");
		top.Children.Add(info);
		DockPanel.SetDock(top, Dock.Top);
		root.Children.Add(top);
		var host = new ContentControl();
		root.Children.Add(host);

		DataGrid? grid = null;
		compare.Click += (_, _) =>
		{
			if (grid?.SelectedItem is PlayerRow other)
			{
				new PlayerCompareWindow(data, self, other, nav) { Owner = Window.GetWindow(root) }.ShowDialog();
			}
		};

		int search = 0;
		async void Refresh()
		{
			int mine = ++search;
			string wanted = role;
			info.Text = Build.F("Rol: {0}  ·  Notu: {1}", "Role: {0}  ·  Rating: {1}", ScoutRating.Label(wanted), Percent(ScoutRating.RateIn(raw, wanted)));
			double? maxPrice = double.TryParse(price.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double m) ? Money.FromDisplay(m * 1e6, false) : null;
			int? maxAge = int.TryParse(age.Text.Trim(), out int a) ? a : null;
			grid = null;
			host.Content = Note(Build.T("Aranıyor…", "Searching…"));
			List<(PlayerRow Player, double Rating)> found;
			try
			{
				found = await Task.Run(() => Find(data.Players, data.Memory, self, raw, wanted, maxPrice, maxAge));
			}
			catch (Exception ex)
			{
				ErrorLog.Write(ex);
				if (mine == search) host.Content = Note(ex.Message);
				return;
			}
			if (mine != search)
			{
				return;
			}
			if (found.Count == 0)
			{
				host.Content = Note(Build.T("Uyan oyuncu yok. Fiyat veya yaş sınırını yükselt.", "No player matches. Raise the max price or age."));
				return;
			}
			grid = Table(data, found, wanted, nav);
			host.Content = new Border { Style = Build.StyleOf("CardBorder"), Padding = new Thickness(4), Child = grid };
		}
		var typed = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
		typed.Tick += (_, _) => { typed.Stop(); Refresh(); };
		price.TextChanged += (_, _) => { typed.Stop(); typed.Start(); };
		age.TextChanged += (_, _) => { typed.Stop(); typed.Start(); };
		Refresh();
		setRole = code => { role = code.Length > 0 ? code : best; Refresh(); };
		return root;
	}

	/// <summary>The usual player table with the rating in the role; a click on that header brings the ranking back.</summary>
	private static DataGrid Table(GameData data, List<(PlayerRow Player, double Rating)> found, string role, INavigator nav)
	{
		DataGrid grid = ClubPage.PlayerGrid(data, found.Select(f => f.Player), nav, showClub: true);
		var kept = new HashSet<string> { "IsShortlisted", "Name", "PositionOrder", "Age", "Club", "CA", "PA", "Value", "Wage", "ContractEnd" };
		foreach (DataGridColumn extra in grid.Columns.Where(c => !kept.Contains(c.SortMemberPath)).ToList())
		{
			grid.Columns.Remove(extra);
		}
		var ratings = found.ToDictionary(f => f.Player, f => Percent(f.Rating));
		var rating = new DataGridTextColumn
		{
			Header = ScoutRating.Short(role) + " %",
			Binding = new Binding { Mode = BindingMode.OneWay, Converter = new RatingText(ratings) },
			SortMemberPath = "BestRating",
			Width = 70
		};
		grid.Columns.Insert(2, rating);
		grid.Sorting += (_, e) =>
		{
			if (e.Column == rating)
			{
				e.Handled = true;
				grid.Items.SortDescriptions.Clear();
				foreach (DataGridColumn c in grid.Columns) c.SortDirection = null;
			}
		};
		grid.SelectedIndex = 0;
		return grid;
	}

	private static string Percent(double rating) => Build.Percent(rating, "0.0");

	private static TextBlock Note(string text)
	{
		TextBlock note = Build.Text(text, 13, Build.Res("Muted"));
		note.VerticalAlignment = VerticalAlignment.Top;
		return note;
	}

	private sealed class RatingText(Dictionary<PlayerRow, string> ratings) : IValueConverter
	{
		public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is PlayerRow p && ratings.TryGetValue(p, out string? text) ? text : "";

		public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
	}
}
