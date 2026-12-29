using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using SquadEditor.Core;
using SquadEditor.Core.Layout;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>
/// What a value looks like over a few thousand people or clubs: the share that reads as it should, and the average of the
/// older and of the newer half (they differ, which tells how far another save may be).
/// </summary>
public sealed record LayoutSample(string Group, string Name, double Valid, double Low, double High, bool IsMoney)
{
	public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Group};{Name};{Valid:0.####};{Low:0.##};{High:0.##};{(IsMoney ? 1 : 0)}");

	public static LayoutSample Parse(string line)
	{
		string[] p = line.Split(';');
		double Number(int i) => double.Parse(p[i], CultureInfo.InvariantCulture);
		return new LayoutSample(p[0], p[1], Number(2), Number(3), Number(4), p[5] == "1");
	}

	/// <summary>Whether <paramref name="now"/> is too far from this one, taken on the version the editor was checked with.</summary>
	public bool HasMoved(LayoutSample now)
	{
		if (now.Valid < (Valid >= 0.8 ? Valid - 0.2 : Valid / (IsShare ? 10 : 3)))
		{
			return true;
		}
		if (IsShare || now.Valid < 0.02)
		{
			return false;
		}
		double low = Math.Min(Low, High), high = Math.Max(Low, High), mean = (now.Low + now.High) / 2, size = Math.Max(Math.Abs(low), Math.Abs(high));
		// Prices and wages differ far more between two saves than anything else.
		return IsMoney ? mean > high + 2 * size + 1 || low > 10 && mean < low / 4 : mean < low - size / 2 - 1 || mean > high + size / 2 + 1;
	}

	/// <summary>No average: only how many have the thing at all, which changes with the season.</summary>
	private bool IsShare => Name.Length == 0;
}

/// <summary>
/// Tells after a game update which data the editor still reads in the right place: samples the save and compares it with
/// layouts/checks/fm27.csv, the lines of Measure on the checked version. Only reads.
/// shortcut: a value moved alone at the end of its record can go unseen (35 of the 1010 shifts tried), so a clean result never opens the lock.
/// </summary>
public static class LayoutCheck
{
	private const int SampleSize = 3000;

	/// <summary>By group, the names of the values that moved; empty when none did, null when it cannot be told as no player was read.</summary>
	public static List<(string Group, List<string>? Moved)> Compare(IEnumerable<LayoutSample> reference, IEnumerable<LayoutSample> now)
	{
		Dictionary<(string, string), LayoutSample> found = now.ToDictionary(s => (s.Group, s.Name));
		HashSet<string> read = now.Select(s => s.Group).ToHashSet();
		return reference.GroupBy(r => r.Group).Select(g => (g.Key, !read.Contains(g.Key) && g.Key is not ("Players" or "Staff" or "Nations" or "Competitions") ? null : g.Where(r => !found.TryGetValue((r.Group, r.Name), out LayoutSample? s) || r.HasMoved(s)).Select(r => r.Name).ToList())).ToList();
	}

	public static List<LayoutSample> Reference()
	{
		using Stream stream = typeof(LayoutCheck).Assembly.GetManifestResourceStream("SquadEditor.App.Checks.fm27.csv")!;
		return new StreamReader(stream).ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(LayoutSample.Parse).ToList();
	}

	/// <summary>Reads the samples: a few seconds, and more the first time as the transfers have to be found.</summary>
	public static List<LayoutSample> Measure(GameData data)
	{
		IMemory m = data.Memory;
		var cached = new GameSession(new PageCacheMemory(m), data.Layout);
		var samples = new List<LayoutSample>();
		ulong[] players = Pick(data.Players.Where(p => p.TeamAddress != 0).OrderBy(p => p.Uid).Select(p => p.Address));
		// Few players have these: a sample could hold none.
		ulong[] everyone = data.Players.Where(p => p.TeamAddress != 0).Select(p => p.Address).ToArray();
		ulong[] clubs = Pick(data.Clubs.Where(c => c.SquadSize > 15).OrderBy(c => c.Uid).Select(c => c.Address));

		void Fields(string group, EntityDef? def, ulong[] sample)
		{
			foreach (FieldDef field in sample.Length == 0 ? [] : def?.Fields.Where(IsChecked) ?? [])
			{
				FieldDef stored = field.Unscaled();
				double?[] values = new double?[sample.Length];
				Parallel.For(0, sample.Length, i => values[i] = Value(cached, sample[i], stored, data.GameDate));
				int half = sample.Length / 2;
				samples.Add(new LayoutSample(group == "Players" && field.GroupKey == "Contract" ? "Contracts" : group, field.Name,
					Share(values.Count(v => v != null), values.Length), Mean(values.Take(half)), Mean(values.Skip(half)), field.Format == FieldFormat.Money || field.Max >= 500000));
			}
		}
		void Have(string group, IReadOnlyCollection<ulong> sample, Func<ulong, bool> has)
		{
			if (sample.Count == 0)
			{
				return;
			}
			int count = 0;
			Parallel.ForEach(sample, a =>
			{
				try
				{
					if (has(a))
					{
						Interlocked.Increment(ref count);
					}
				}
				catch (MemoryAccessException)
				{
				}
			});
			samples.Add(new LayoutSample(group, "", Share(count, sample.Count), 0, 0, false));
		}

		Fields("Players", data.PlayerDef, players);
		Fields("Staff", data.StaffDef, Pick(data.Staff.Where(s => !s.IsHuman && s.ClubAddress != 0).OrderBy(s => s.Uid).Select(s => s.Address)));
		Fields("Clubs", data.ClubDef, clubs);
		Fields("Nations", data.NationDef, Pick(data.Nations.OrderBy(n => n.Uid).Select(n => n.Address)));
		Fields("Competitions", data.CompDef, Pick(data.Competitions.OrderBy(c => c.Uid).Select(c => c.Address)));

		bool IsHis(ulong contract, ulong player) => contract != 0 && m.ReadPointer(contract + 8) == player + Promises.PlayerPerson;
		Have("Contracts", players, p => IsHis(m.ReadPointer(p + 0x330), p));
		Have("Clauses", players, p => ContractClauses.Read(m, p) is { Count: > 0 } clauses && clauses.All(c => c.IsKnown));
		Have("Loans", everyone, p => IsHis(Transfers.LoanContract(m, p), p));
		Have("Injuries", everyone, p => Medical.Injuries(m, p).Any(i => i.Name.Length > 1 && i.Started is { } day && Math.Abs((day - data.GameDate).TotalDays) < 1000));
		Have("Unhappiness", everyone, p => Unhappiness.Read(m, p) is { Current: > 0 });
		Have("Promises", everyone, p => Promises.Read(data, p + Promises.PlayerPerson) is { Count: > 0 });
		Have("Player relations", players, p => PlayerIdentity.ReadRelations(data, p).Any(r => r.IsFavClub || r.IsSecondNation));
		Have("Languages", players, p => PlayerIdentity.ReadLanguages(m, p).Count > 0);
		Have("Club relations", clubs, c => ClubRelationships.Read(data, c).Count > 0);
		Have("Sponsors", clubs, c => ClubSponsors.ReadAll(data, c).Count > 0);
		// One answer each, found or not; both need the players.
		ulong[] once = players.Length == 0 ? [] : [0];
		Have("Transfers", once, _ => PendingDeals.Find(data, data.Clubs.Select(c => c.Address).ToHashSet()) is { Count: > 0 });
		Have("Work permits", once, _ => WorkPermit.IsListFound(data));
		return samples;
	}

	/// <summary>Not the numbers that name something and addresses, which have no usual size; the birth year is read with the date of birth.</summary>
	public static bool IsChecked(FieldDef field) => field.Concat.Count == 0 && field.Type != FieldType.U64 && field.Name is not ("Unique ID" or "Birth Year");

	private static double? Value(GameSession session, ulong entity, FieldDef field, DateTime today)
	{
		string text;
		try
		{
			text = session.ReadField(entity, field);
		}
		catch (MemoryAccessException)
		{
			return null;
		}
		if (field.IsString)
		{
			return text.Length > 1 && !text.Any(c => char.IsControl(c) || c == '\uFFFD') ? text.Length : null;
		}
		if (field.Type == FieldType.DayYear)
		{
			return GameData.ParseDate(text) is { } day && Math.Abs(day.Year - today.Year) < 90 ? day.Year - today.Year : null;
		}
		return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && value >= (field.Min ?? double.MinValue) && value <= (field.Max ?? double.MaxValue) ? value : null;
	}

	private static ulong[] Pick(IEnumerable<ulong> all)
	{
		ulong[] list = all.ToArray();
		int step = Math.Max(1, list.Length / SampleSize);
		return list.Where((_, i) => i % step == 0).ToArray();
	}

	private static double Share(int count, int of) => (double)count / of;

	private static double Mean(IEnumerable<double?> values) => values.Average() ?? 0;

	public static string GroupName(string group) => group switch
	{
		"Players" => Build.T("Oyuncular", "Players"),
		"Contracts" => Build.T("Sözleşmeler", "Contracts"),
		"Staff" => Build.T("Teknik ekip", "Staff"),
		"Clubs" => Build.T("Kulüpler", "Clubs"),
		"Nations" => Build.T("Ülkeler", "Nations"),
		"Competitions" => Build.T("Turnuvalar", "Competitions"),
		"Clauses" => Build.T("Maddeler ve bonuslar", "Clauses and bonuses"),
		"Loans" => Build.T("Kiralıklar", "Loans"),
		"Injuries" => Build.T("Sakatlıklar", "Injuries"),
		"Unhappiness" => Build.T("Mutsuzluklar", "Unhappiness"),
		"Promises" => Build.T("Sözler", "Promises"),
		"Player relations" => Build.T("Favori kulüpler ve ikinci uyruklar", "Favourite clubs and second nations"),
		"Languages" => Build.T("Diller", "Languages"),
		"Club relations" => Build.T("Rakip kulüpler ve efsaneler", "Rival clubs and legends"),
		"Sponsors" => Build.T("Sponsorlar", "Sponsors"),
		"Transfers" => Build.T("Bekleyen transferler", "Pending transfers"),
		_ => Build.T("Çalışma izinleri", "Work permits")
	};
}

/// <summary>The result of <see cref="LayoutCheck"/>, a line for each group.</summary>
public sealed class LayoutCheckWindow : Window
{
	private const int NamesShown = 6;

	public LayoutCheckWindow(string gameVersion, string checkedVersion, IReadOnlyList<(string Group, List<string>? Moved)> groups)
	{
		Title = Build.T("Oyun okuma kontrolü", "Check of the game's data");
		Width = 640;
		SizeToContent = SizeToContent.Height;
		ResizeMode = ResizeMode.NoResize;
		WindowStartupLocation = WindowStartupLocation.CenterOwner;
		Background = Build.Res("Bg");
		Foreground = Build.Res("Text");
		FontFamily = (System.Windows.Media.FontFamily)Application.Current.Resources["UiFont"];

		var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
		int moved = groups.Count(g => g.Moved?.Count > 0);
		root.Children.Add(Build.Text(moved == 0 ? Build.T("Hiçbir şey yer değiştirmemiş görünüyor", "Nothing seems to have moved") : Build.F("{1} gruptan {0} tanesi kontrol edilmeli", "{0} of {1} groups to look at", moved, groups.Count), 17, Build.Res("Text"), FontWeights.SemiBold));
		root.Children.Add(Wrapped(Build.F("Oyun sürümü {0}, editör {1} ile doğrulandı.", "The game is version {0}, the editor was checked with {1}.", gameVersion, checkedVersion), "Muted", new Thickness(0, 4, 0, 14)));
		foreach (var (group, names) in groups.OrderByDescending(g => g.Moved?.Count > 0))
		{
			if (names == null)
			{
				root.Children.Add(Wrapped($"?  {LayoutCheck.GroupName(group)} : {Build.T("oyuncular okunmadan söylenemez", "cannot be told until the players are read")}", "Muted", new Thickness(0, 3, 0, 3)));
				continue;
			}
			List<string> shown = names.Where(n => n.Length > 0).Select(n => Build.FieldName(n, club: group == "Clubs")).ToList();
			string detail = names.Count == 0 ? Build.T("yerinde", "in place")
				: shown.Count == 0 ? Build.T("düzeltilmeli", "to be fixed")
				: string.Join(", ", shown.Take(NamesShown)) + (shown.Count > NamesShown ? Build.F(" ve {0} tane daha", " and {0} more", shown.Count - NamesShown) : "");
			root.Children.Add(Wrapped($"{(names.Count == 0 ? "✓" : "✗")}  {LayoutCheck.GroupName(group)} : {detail}", names.Count == 0 ? "Positive" : "Danger", new Thickness(0, 3, 0, 3)));
		}
		root.Children.Add(Wrapped(gameVersion != checkedVersion
			? Build.T("Kilit kapalı kalır: temiz bir sonuç riski azaltır ama yok etmez. Bu pencerenin görüntüsünü al, düzeltmeye yarar.", "The lock stays closed: a clean result lowers the risk without removing it. Take a screenshot of this window, it helps to fix the editor.")
			: Build.T("Bu kontrol yalnızca okur, hiçbir şey yazmaz.", "This check only reads, it writes nothing."), "Faint", new Thickness(0, 14, 0, 0)));
		root.Children.Add(new Button { Content = Build.T("Kapat", "Close"), IsCancel = true, MinWidth = 100, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) });
		Content = root;
	}

	private static TextBlock Wrapped(string text, string brush, Thickness margin)
	{
		TextBlock block = Build.Text(text, 13, Build.Res(brush));
		block.TextWrapping = TextWrapping.Wrap;
		block.Margin = margin;
		return block;
	}
}
