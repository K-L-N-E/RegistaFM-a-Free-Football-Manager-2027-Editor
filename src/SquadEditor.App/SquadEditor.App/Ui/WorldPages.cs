using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SquadEditor.App.Ui;

/// <summary>Nation editor page: Youth Rating, State of Development, Game Importance, Economic Factor + quick presets.</summary>
public sealed class NationPage : UserControl, IPage
{
	private readonly GameData _data;
	private readonly NationRow _row;
	private readonly INavigator _nav;
	private readonly List<EditField> _fields;
	private readonly DockPanel _root = new DockPanel();
	private Border _header;

	public NationPage(GameData data, NationRow row, INavigator nav)
	{
		_data = data;
		_row = row;
		_nav = nav;
		string lang = Loc.Instance.Language;
		_fields = data.NationDef!.Fields.Select(f => new EditField(data, row.Address, f, data.Layout.Text(lang, f.Name))).ToList();
		Loaded += (_, _) => FieldBox.EntityLabel = row.Name;
		EditField.Written += OnWritten;
		Unloaded += (_, _) => EditField.Written -= OnWritten;

		_header = BuildHeader();
		DockPanel.SetDock(_header, Dock.Top);
		_root.Children.Add(_header);

		var grid = new Grid { Margin = new Thickness(16, 14, 16, 14) };
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 360 });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 340 });

		var left = new StackPanel();
		left.Children.Add(Build.Card(Build.T("Gelişim ve Altyapı", "Development & Youth"), Build.Rows(_fields.Where(f => f.Def.GroupKey == "Development"))));
		left.Children.Add(Build.Card(Build.T("Genel Bilgiler", "General Info"), Build.Rows(_fields.Where(f => f.Def.GroupKey == "General"))));
		left.Children.Add(Build.Card(Build.T("Coğrafya ve federasyon", "Geography & federation"), Build.InfoRows(
			(Build.T("Kıta", "Continent"), _row.Continent),
			(Build.T("Başkent", "Capital"), _row.Capital),
			(Build.T("Para birimi", "Currency"), _row.Currency),
			(Build.T("Nüfus", "Population"), _row.Population > 0 ? _row.Population.ToString("N0") : ""),
			(Build.T("Federasyonun kuruluşu", "Federation founded"), _row.Founded > 0 ? _row.Founded.ToString() : ""),
			(Build.T("Dünya sıralaması", "World ranking"), _row.WorldRank > 0 ? $"#{_row.WorldRank}" + (_row.RankPoints > 0 ? $"  ·  {_row.RankPoints:0.00}" : "") : "")
		)));

		var right = new StackPanel();
		var quick = new WrapPanel { Margin = new Thickness(10, 0, 10, 12) };
		bool canWrite = !AppSettings.Current.ReadOnlyMode;
		void QBtn(string label, Action act)
		{
			var b = new Button { Content = label, Margin = new Thickness(4), Padding = new Thickness(10, 5, 10, 5), FontSize = 12, IsEnabled = canWrite };
			b.Click += (_, _) => { act(); RefreshValues(); RebuildHeader(); };
			quick.Children.Add(b);
		}
		QBtn(Build.T("🌟 Altın Jenerasyon (Gençlik 200)", "🌟 Golden Generation (Youth 200)"), () =>
		{
			using (_data.Session.History.BeginBatch($"{_row.Name}: Youth 200"))
			{
				_data.Session.WriteField(_row.Address, F("Youth Rating").Def, "200", _row.Name);
				_data.Session.WriteField(_row.Address, F("State of Development").Def, "1", _row.Name);
				_data.Session.WriteField(_row.Address, F("Game Importance").Def, "5", _row.Name);
				_data.Session.WriteField(_row.Address, F("Economic Factor").Def, "20", _row.Name);
			}
			_nav.SetStatus(Build.F("✓ {0}: Gençlik Reytingi 200, Gelişmiş, Hayati, Ekonomi 20 yapıldı. Ctrl+Z geri alır.", "✓ {0}: Youth Rating 200, Developed, Crucial, Economy 20. Ctrl+Z undoes it.", _row.Name));
		});
		QBtn(Build.T("Gençlik +20", "Youth +20"), () =>
		{
			int next = Math.Min(200, F("Youth Rating").Number + 20);
			_data.Session.WriteField(_row.Address, F("Youth Rating").Def, next.ToString(), _row.Name);
			_nav.SetStatus(Build.F("✓ {0} Gençlik Reytingi → {1}", "✓ {0} Youth Rating → {1}", _row.Name, next));
		});
		right.Children.Add(Build.Card(Build.T("Hızlı İşlemler", "Quick Actions"), quick));

		var nationClubs = _data.Clubs
			.Where(c => c.SquadSize > 0 && c.Nation == _row.Name)
			.OrderByDescending(c => c.AverageCA)
			.Take(25)
			.ToList();
		if (nationClubs.Count > 0)
		{
			var clubGrid = ClubPage.ClubGrid(nationClubs, _nav);
			clubGrid.MaxHeight = 440;
			right.Children.Add(Build.Card(Build.F("Ülkedeki En İyi Kulüpler ({0})", "Top Clubs in Nation ({0})", nationClubs.Count), clubGrid));
		}

		System.Windows.Controls.Grid.SetColumn(right, 1);
		grid.Children.Add(left);
		grid.Children.Add(right);
		_root.Children.Add(Build.Scroll(grid));
		Content = _root;
		Background = Build.Res("Bg");
	}

	public string Key => "nation:" + _row.Address;
	public string Title => _row.Name;
	public ImageSource? Icon => null;

	public void RefreshValues()
	{
		foreach (EditField f in _fields) f.Refresh();
	}

	private EditField F(string name) => _fields.First(f => f.Key == name);

	private void OnWritten(object? sender, EditField field)
	{
		if (field.Entity == _row.Address) RebuildHeader();
	}

	private Border BuildHeader()
	{
		var line1 = Build.Text(string.Join("  ·  ", new[] { _row.Code, _row.Continent, $"UID {_row.Uid}" }.Where(s => s.Length > 0)), 13, new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)));
		int yr = F("Youth Rating").Number;
		var pills = new List<UIElement>
		{
			Build.Pill(yr.ToString(), Build.T("Gençlik Reytingi", "Youth Rating"), Colors.Attribute((int)Math.Round(yr / 10.0))),
			Build.Pill(F("Economic Factor").Number.ToString(), Build.T("Ekonomi", "Economy")),
			Build.Pill(F("State of Development").Display, Build.T("Gelişmişlik", "Development"))
		};
		return Build.Header(Build.Avatar(null, _row.Code.Length > 0 ? _row.Code : _row.Name, 68, round: false), _row.Name, line1, null, pills);
	}

	private void RebuildHeader()
	{
		Border fresh = BuildHeader();
		DockPanel.SetDock(fresh, Dock.Top);
		_root.Children.Remove(_header);
		_root.Children.Insert(0, fresh);
		_header = fresh;
	}

	public static DataGrid Grid(IEnumerable<NationRow> nations, INavigator nav)
	{
		var grid = new DataGrid { ItemsSource = nations.ToList(), RowHeight = AppSettings.Current.Compact ? 27 : 32 };
		grid.Columns.Add(Build.TextColumn(Build.T("Ülke", "Nation"), "Name", 220));
		grid.Columns.Add(Build.TextColumn(Build.T("Kod", "Code"), "Code", 68));
		grid.Columns.Add(Build.TextColumn(Build.T("Kıta", "Continent"), "Continent", 130));
		grid.Columns.Add(Build.TextColumn(Build.T("Gençlik (1-200)", "Youth (1-200)"), "YouthRating", 115));
		grid.Columns.Add(Build.TextColumn(Build.T("Gelişmişlik", "Development"), "Development", 130));
		grid.Columns.Add(Build.TextColumn(Build.T("Futbolun Önemi", "Importance"), "Importance", 130));
		grid.Columns.Add(Build.TextColumn(Build.T("Ekonomi (1-20)", "Economy (1-20)"), "EconomicFactor", 115));
		grid.Columns.Add(Build.TextColumn(Build.T("Dünya sıralaması", "World ranking"), "WorldRankText", 115));
		grid.MouseDoubleClick += (_, _) => { if (grid.SelectedItem is NationRow r) nav.OpenNation(r.Address); };
		grid.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter && grid.SelectedItem is NationRow r) { nav.OpenNation(r.Address); e.Handled = true; } };
		return grid;
	}
}

/// <summary>Competition editor page: Reputation (1-200 & 1-10000) + quick boost.</summary>
public sealed class CompPage : UserControl, IPage
{
	private readonly GameData _data;
	private readonly CompRow _row;
	private readonly INavigator _nav;
	private readonly List<EditField> _fields;
	private readonly DockPanel _root = new DockPanel();
	private Border _header;

	public CompPage(GameData data, CompRow row, INavigator nav)
	{
		_data = data;
		_row = row;
		_nav = nav;
		string lang = Loc.Instance.Language;
		_fields = data.CompDef!.Fields.Select(f => new EditField(data, row.Address, f, data.Layout.Text(lang, f.Name))).ToList();
		Loaded += (_, _) => FieldBox.EntityLabel = row.Name;
		EditField.Written += OnWritten;
		Unloaded += (_, _) => EditField.Written -= OnWritten;

		_header = BuildHeader();
		DockPanel.SetDock(_header, Dock.Top);
		_root.Children.Add(_header);

		var grid = new Grid { Margin = new Thickness(16, 14, 16, 14) };
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 360 });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 340 });

		var left = new StackPanel();
		left.Children.Add(Build.Card(Build.T("Bilgiler", "Info"), Build.InfoRows((Build.T("Ülke", "Country"), _row.Nation))));
		left.Children.Add(Build.Card(Build.T("Yarışma Bilgileri ve İtibar", "Competition Details & Reputation"), Build.Rows(_fields)));
		left.Children.Add(Build.Card(Build.T("Kadro kuralları", "Squad rules"), RulesCard()));
		var prizeBody = new StackPanel();
		left.Children.Add(Build.Card(Build.T("Lig primleri", "League prize money"), prizeBody));
		prizeBody.Children.Add(Build.Text(Build.T("Primler aranıyor…", "Looking for prize money…"), 12.5, Build.Res("Muted")));
		var subsBody = new StackPanel();
		left.Children.Add(Build.Card(Build.T("Değişiklik kuralı", "Substitutions"), subsBody));
		subsBody.Children.Add(Build.Text(Build.T("Değişiklik kuralı aranıyor…", "Looking for the substitution rule…"), 12.5, Build.Res("Muted")));
		_ = LoadPrizesAsync(prizeBody, subsBody);

		var right = new StackPanel();
		var quick = new WrapPanel { Margin = new Thickness(10, 0, 10, 12) };
		bool canWrite = !AppSettings.Current.ReadOnlyMode;
		void QBtn(string label, Action act)
		{
			var b = new Button { Content = label, Margin = new Thickness(4), Padding = new Thickness(10, 5, 10, 5), FontSize = 12, IsEnabled = canWrite };
			b.Click += (_, _) => { act(); RefreshValues(); RebuildHeader(); };
			quick.Children.Add(b);
		}
		QBtn(Build.T("🏆 Dünya 1 Numarası (İtibar 200)", "🏆 World #1 League (Rep 200)"), () =>
		{
			using (_data.Session.History.BeginBatch($"{_row.Name}: Rep 200"))
			{
				_data.Session.WriteField(_row.Address, F("Reputation").Def, "200", _row.Name);
				_data.Session.WriteField(_row.Address, F("Reputation (10000)").Def, "10000", _row.Name);
			}
			_nav.SetStatus(Build.F("✓ {0} itibarı maksimum (200 / 10000) yapıldı. Ctrl+Z geri alır.", "✓ {0} reputation maxed (200 / 10000). Ctrl+Z undoes it.", _row.Name));
		});
		QBtn(Build.T("İtibar +20", "Reputation +20"), () =>
		{
			int next = Math.Min(200, F("Reputation").Number + 20);
			int next10k = Math.Min(10000, F("Reputation (10000)").Number + 1000);
			using (_data.Session.History.BeginBatch($"{_row.Name}: Rep +20"))
			{
				_data.Session.WriteField(_row.Address, F("Reputation").Def, next.ToString(), _row.Name);
				_data.Session.WriteField(_row.Address, F("Reputation (10000)").Def, next10k.ToString(), _row.Name);
			}
			_nav.SetStatus(Build.F("✓ {0} itibarı → {1} / {2}", "✓ {0} reputation → {1} / {2}", _row.Name, next, next10k));
		});
		QBtn(Build.T("🌟 Lig Altın Çağı (İtibar 200 + Tüm Tesisler 20)", "🌟 League Golden Age (Rep 200 + All Facilities 20)"), () =>
		{
			var leagueClubs = _data.Clubs.Where(c => c.SquadSize > 0 && (c.League == _row.Name || (_row.ShortName.Length > 0 && c.League == _row.ShortName))).ToList();
			string[] facFields = { "Training Facilities", "Youth Facilities", "Youth Coaching", "Youth Recruitment", "Corporate Facilities" };
			using (_data.Session.History.BeginBatch($"{_row.Name}: Golden Age"))
			{
				_data.Session.WriteField(_row.Address, F("Reputation").Def, "200", _row.Name);
				_data.Session.WriteField(_row.Address, F("Reputation (10000)").Def, "10000", _row.Name);
				foreach (ClubRow c in leagueClubs)
				{
					foreach (string fn in facFields)
					{
						var fd = _data.ClubDef.Fields.FirstOrDefault(x => x.Name == fn);
						if (fd != null)
						{
							try { _data.Session.WriteField(c.Address, fd, "20", c.Name); } catch (Exception ex) { ErrorLog.Write(ex); }
						}
					}
				}
			}
			_nav.SetStatus(Build.F("✓ {0}: İtibar 200 ve {1} kulübün tüm tesisleri 20 yapıldı. Ctrl+Z geri alır.", "✓ {0}: Rep 200 and all facilities maxed for {1} clubs. Ctrl+Z undoes it.", _row.Name, leagueClubs.Count));
		});
		QBtn(Build.T("Ligdeki Tüm Sakatlıkları İyileştir", "Heal All Injuries in League"), () =>
		{
			var leagueClubs = _data.Clubs
				.Where(c => c.SquadSize > 0 && (c.League == _row.Name || (_row.ShortName.Length > 0 && c.League == _row.ShortName)))
				.Select(c => c.Address)
				.ToHashSet();
			var leaguePlayers = _data.Players.Where(p => leagueClubs.Contains(p.ClubAddress)).ToList();
			int healed = 0;
			using (_data.Session.History.BeginBatch($"{_row.Name}: Heal League"))
			{
				foreach (PlayerRow p in leaguePlayers)
				{
					try { if (Medical.Heal(_data, p.Address, p.Name)) healed++; } catch (Exception ex) { ErrorLog.Write(ex); }
				}
			}
			_nav.SetStatus(healed == 0
				? Build.T("Bu ligde sakat oyuncu bulunamadı.", "No injured players found in this league.")
				: Build.F("✓ {0}: {1} sakat oyuncu iyileştirildi. Ctrl+Z geri alır.", "✓ {0}: Healed {1} injured players. Ctrl+Z undoes it.", _row.Name, healed));
		});
		QBtn(Build.T("Ligdeki Kulüpleri Toplu Düzenle…", "Mass Edit League Clubs…"), () =>
		{
			var targets = _data.Clubs
				.Where(c => c.SquadSize > 0 && (c.League == _row.Name || (_row.ShortName.Length > 0 && c.League == _row.ShortName)))
				.Select(c => new SquadEditor.Core.Editing.BulkTarget(c.Address, c.Name))
				.ToList();
			if (targets.Count == 0) return;
			new MassEditWindow(_data, _data.ClubDef, targets, _nav) { Owner = Window.GetWindow(this) }.ShowDialog();
		});
		QBtn(Build.T("Ligdeki Oyuncuları Toplu Düzenle…", "Mass Edit League Players…"), () =>
		{
			var leagueClubs = _data.Clubs
				.Where(c => c.SquadSize > 0 && (c.League == _row.Name || (_row.ShortName.Length > 0 && c.League == _row.ShortName)))
				.Select(c => c.Address)
				.ToHashSet();
			var targets = _data.Players
				.Where(p => leagueClubs.Contains(p.ClubAddress))
				.Select(p => new SquadEditor.Core.Editing.BulkTarget(p.Address, p.Name))
				.ToList();
			if (targets.Count == 0) return;
			new MassEditWindow(_data, _data.PlayerDef, targets, _nav) { Owner = Window.GetWindow(this) }.ShowDialog();
		});
		right.Children.Add(Build.Card(Build.T("Hızlı İşlemler", "Quick Actions"), quick));

		var clubsInLeague = _data.Clubs
			.Where(c => c.SquadSize > 0 && (c.League == _row.Name || (_row.ShortName.Length > 0 && c.League == _row.ShortName)))
			.OrderByDescending(c => c.AverageCA)
			.ToList();
		if (clubsInLeague.Count > 0)
		{
			var clubGrid = ClubPage.ClubGrid(clubsInLeague, _nav);
			clubGrid.MaxHeight = 440;
			right.Children.Add(Build.Card(Build.F("Ligdeki Kulüpler ({0})", "Clubs in League ({0})", clubsInLeague.Count), clubGrid));
		}

		System.Windows.Controls.Grid.SetColumn(right, 1);
		grid.Children.Add(left);
		grid.Children.Add(right);
		_root.Children.Add(Build.Scroll(grid));
		Content = _root;
		Background = Build.Res("Bg");
	}

	public string Key => "comp:" + _row.Address;
	public string Title => _row.ShortName.Length > 0 ? _row.ShortName : _row.Name;
	public ImageSource? Icon => null;

	public void RefreshValues()
	{
		foreach (EditField f in _fields) f.Refresh();
	}

	private UIElement RulesCard()
	{
		var rules = CompExtras.ReadRules(_data.Memory, _row.Address, uid => _data.Competitions.FirstOrDefault(c => c.Uid == uid)?.Name);
		if (rules.Count == 0)
		{
			var empty = new StackPanel { Margin = new Thickness(12, 4, 12, 10) };
			empty.Children.Add(Build.Text(Build.T("Bu yarışma için kadro kuralı bulunamadı.", "No squad rules found for this competition."), 12.5, Build.Res("Muted")));
			return empty;
		}
		return Build.InfoRows(rules.Select(r => (r.Label, r.ValueText)).ToArray());
	}

	private async Task LoadPrizesAsync(StackPanel body, StackPanel subsBody)
	{
		Dictionary<ulong, StagePrizeInfo> prizes;
		try { prizes = await CompExtras.Prizes(_data.Memory); }
		catch { prizes = new Dictionary<ulong, StagePrizeInfo>(); }
		prizes.TryGetValue(_row.Address, out StagePrizeInfo? p);
		FillSubs(subsBody, p);
		FillPrizes(body, p);
	}

	private void FillPrizes(StackPanel body, StagePrizeInfo? p)
	{
		body.Children.Clear();
		if (p == null || !p.HasData)
		{
			body.Children.Add(Build.Text(Build.T("Bu yarışma için lig primi bulunamadı (kupalar ve bazı ligler prim tutmaz).", "No league prize money found for this competition (cups and some leagues keep none)."), 12.5, Build.Res("Muted")));
			return;
		}
		bool canWrite = !AppSettings.Current.ReadOnlyMode;
		string code = Money.Current.Code;
		var wrap = new StackPanel { Margin = new Thickness(12, 6, 12, 10) };
		var grid = new System.Windows.Controls.Grid();
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
		int row = 0;
		TextBox AddField(System.Windows.Controls.Grid g, string label, uint gbp)
		{
			g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
			TextBlock lbl = Build.Text(label, 12.5, Build.Res("Text"));
			System.Windows.Controls.Grid.SetRow(lbl, row);
			g.Children.Add(lbl);
			var tb = new TextBox
			{
				Text = Math.Round(Money.ToDisplay(gbp, false)).ToString("0", CultureInfo.InvariantCulture),
				Height = 26,
				FontSize = 12.5,
				HorizontalContentAlignment = HorizontalAlignment.Right,
				IsEnabled = canWrite,
				Margin = new Thickness(0, 3, 0, 3)
			};
			System.Windows.Controls.Grid.SetRow(tb, row);
			System.Windows.Controls.Grid.SetColumn(tb, 1);
			g.Children.Add(tb);
			row++;
			return tb;
		}
		TextBox winBox = AddField(grid, Build.F("Galibiyet başına ({0})", "Per win ({0})", code), p.Win);
		TextBox drawBox = AddField(grid, Build.F("Beraberlik başına ({0})", "Per draw ({0})", code), p.Draw);
		TextBox lossBox = AddField(grid, Build.F("Mağlubiyet başına ({0})", "Per loss ({0})", code), p.Loss);
		wrap.Children.Add(grid);

		var posBoxes = new List<TextBox>();
		if (p.Positions.Count > 0)
		{
			var posTitle = Build.Text(Build.F("Sıralama primi — {0} basamak ({1})", "By final position — {0} places ({1})", p.Positions.Count, code), 12.5, Build.Res("Text"));
			posTitle.Margin = new Thickness(0, 8, 0, 4);
			wrap.Children.Add(posTitle);
			var posGrid = new System.Windows.Controls.Grid();
			posGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			posGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
			row = 0;
			for (int i = 0; i < p.Positions.Count; i++)
			{
				posBoxes.Add(AddField(posGrid, $"{i + 1}.", p.Positions[i]));
			}
			var scroll = new ScrollViewer { Content = posGrid, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
			wrap.Children.Add(scroll);
		}

		bool TryAmount(TextBox tb, uint old, out uint value)
		{
			string s = tb.Text.Trim().Replace(" ", "").Replace(",", ".");
			foreach (string sym in new[] { "£", "€", "$", "₺" }) s = s.Replace(sym, "");
			value = old;
			if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double shown) || shown < 0) return false;
			if (Math.Abs(shown - Math.Round(Money.ToDisplay(old, false))) < 0.5) { value = old; return true; }
			double gbp = Math.Round(Money.FromDisplay(shown, false));
			if (gbp < 0 || gbp > 200_000_000) return false;
			value = (uint)gbp;
			return true;
		}

		var save = new Button
		{
			Content = Build.T("Kaydet", "Save"),
			Padding = new Thickness(12, 5, 12, 5),
			HorizontalAlignment = HorizontalAlignment.Left,
			Margin = new Thickness(0, 10, 0, 0),
			IsEnabled = canWrite
		};
		wrap.Children.Add(save);
		var status = Build.Text("", 12.5, Build.Res("Muted"));
		status.TextWrapping = TextWrapping.Wrap;
		status.Margin = new Thickness(0, 6, 0, 0);
		wrap.Children.Add(status);
		var hint = Build.Text(Build.T("Primler anında değişir. Oyun kendi primlerini gelecek sezon yeniden uygular.", "Prizes change at once. The game puts its own prizes back next season."), 11.5, Build.Res("Muted"));
		hint.TextWrapping = TextWrapping.Wrap;
		hint.Margin = new Thickness(0, 6, 0, 0);
		wrap.Children.Add(hint);

		save.Click += (_, _) =>
		{
			try { p = CompExtras.RereadPrizes(_data.Memory, p); }
			catch (Exception ex)
			{
				status.Text = Build.F("Échec : {0}", "Failed: {0}", ex.Message);
				return;
			}
			if (!TryAmount(winBox, p.Win, out uint nw) || !TryAmount(drawBox, p.Draw, out uint nd) || !TryAmount(lossBox, p.Loss, out uint nl))
			{
				status.Text = Build.F("Montant invalide (0 à 200M, en {0}).", "Invalid amount (0 to 200M, in {0}).", code);
				return;
			}
			var changed = new List<(int Index, uint Value)>();
			for (int i = 0; i < posBoxes.Count; i++)
			{
				if (!TryAmount(posBoxes[i], p.Positions[i], out uint v))
				{
					status.Text = Build.F("Montant invalide pour la place {0}. Utilise un nombre entre 0 et 200 000 000 ({1}).", "Invalid amount for place {0}. Use a number from 0 to 200,000,000 ({1}).", i + 1, code);
					return;
				}
				if (v != p.Positions[i]) changed.Add((i, v));
			}
			if (nw == p.Win && nd == p.Draw && nl == p.Loss && changed.Count == 0)
			{
				status.Text = Build.T("Aucun changement.", "Nothing changes.");
				return;
			}
			try
			{
				var (fields, places, failed) = CompExtras.ApplyPrizes(_data.Memory, _data.Session.History, p, nw == p.Win ? null : nw, nd == p.Draw ? null : nd, nl == p.Loss ? null : nl, changed, _row.Name);
				status.Text = failed > 0
					? Build.F("⚠ {0}: {1} tutar yazılamadı ({2} alan, {3} sıra yazıldı). Yarışmayı yeniden aç ve kontrol et.", "⚠ {0}: {1} amount(s) could not be written ({2} field(s) and {3} place(s) were). Reopen the competition to check.", _row.Name, failed, fields, places)
					: Build.F("✓ {0} : primes mises à jour ({1} champ(s), {2} place(s)). Ctrl+Z annule.", "✓ {0}: prize money updated ({1} field(s), {2} place(s)). Ctrl+Z undoes it.", _row.Name, fields, places);
				_nav.SetStatus(status.Text);
			}
			catch (Exception ex)
			{
				status.Text = Build.F("Échec : {0}", "Failed: {0}", ex.Message);
			}
		};
		body.Children.Add(wrap);
	}

	private void FillSubs(StackPanel body, StagePrizeInfo? p)
	{
		body.Children.Clear();
		if (p == null || p.AllSettings.Count == 0 || p.SubsRule == -2)
		{
			body.Children.Add(Build.Text(Build.T("Bu yarışma için değişiklik kuralı bulunamadı (kupalar ve lig aşaması olmayan yarışmalar).", "No substitution rule found for this competition (cups and competitions without a league stage)."), 12.5, Build.Res("Muted")));
			return;
		}
		int current = p.SubsRule;
		var wrap = new StackPanel { Margin = new Thickness(12, 6, 12, 10) };
		string CurrentText() => current >= 0
			? Build.F("Şu anki kural : #{0} — {1}", "Current rule: #{0} — {1}", current, CompExtras.SubRuleText(current))
			: Build.T("Bu yarışmanın aşamaları aynı kuralı kullanmıyor.", "The stages of this competition do not share one rule.");
		var currentText = Build.Text(CurrentText(), 12.5, Build.Res("Muted"));
		currentText.TextWrapping = TextWrapping.Wrap;
		wrap.Children.Add(currentText);
		bool canWrite = !AppSettings.Current.ReadOnlyMode;
		var items = new List<KeyValuePair<byte, string>>();
		for (int i = 0; i < CompExtras.SubsTable.Length; i++)
		{
			if (!CompExtras.SubRuleOffered(i)) continue;
			items.Add(new KeyValuePair<byte, string>((byte)i, $"#{i} — {CompExtras.SubRuleText(i)}"));
		}
		var combo = new ComboBox
		{
			ItemsSource = items,
			DisplayMemberPath = "Value",
			SelectedValuePath = "Key",
			Margin = new Thickness(0, 8, 0, 8),
			MaxWidth = 560,
			HorizontalAlignment = HorizontalAlignment.Left,
			IsEnabled = canWrite
		};
		if (current >= 0 && CompExtras.SubRuleOffered(current)) combo.SelectedValue = (byte)current;
		wrap.Children.Add(combo);
		var apply = new Button
		{
			Content = Build.T("Uygula", "Apply"),
			Padding = new Thickness(12, 5, 12, 5),
			HorizontalAlignment = HorizontalAlignment.Left,
			IsEnabled = canWrite && combo.SelectedItem != null
		};
		combo.SelectionChanged += (_, _) => { apply.IsEnabled = canWrite && combo.SelectedItem != null; };
		wrap.Children.Add(apply);
		var status = Build.Text("", 12.5, Build.Res("Muted"));
		status.TextWrapping = TextWrapping.Wrap;
		status.Margin = new Thickness(0, 6, 0, 0);
		wrap.Children.Add(status);
		var hint = Build.Text(Build.T("Bu sezonun maçları için geçerlidir. Oyun kendi kurallarını gelecek sezon yeniden uygular.", "Applies to this season's matches. The game puts its own rules back next season."), 11.5, Build.Res("Muted"));
		hint.TextWrapping = TextWrapping.Wrap;
		hint.Margin = new Thickness(0, 8, 0, 0);
		wrap.Children.Add(hint);
		apply.Click += async (_, _) =>
		{
			if (combo.SelectedItem is not KeyValuePair<byte, string> picked) return;
			byte rule = picked.Key;
			apply.IsEnabled = false;
			combo.IsEnabled = false;
			status.Text = Build.T("Maçlar aranıyor…", "Looking for matches…");
			try
			{
				List<ulong> matches = await CompExtras.FindMatchesAsync(_data.Memory, _row.Address);
				var (s, m, failed) = CompExtras.ApplySubs(_data.Memory, _data.Session.History, p.AllSettings, matches, rule, _row.Name);
				if (failed == 0)
				{
					current = rule;
					currentText.Text = CurrentText();
				}
				status.Text = failed > 0
					? Build.F("⚠ {0}: #{1} kuralı tamamen uygulanamadı: {2} yazma başarısız ({3} ayar, {4} maç yazıldı). Yarışmayı yeniden aç ve kontrol et.", "⚠ {0}: rule #{1} was not fully applied: {2} write(s) failed ({3} setting(s) and {4} match(es) written). Reopen the competition to check.", _row.Name, rule, failed, s, m)
					: Build.F("✓ {0} : règle #{1} appliquée ({2} réglage(s), {3} match(s)). Ctrl+Z annule.", "✓ {0}: rule #{1} applied ({2} setting(s), {3} match(es)). Ctrl+Z undoes it.", _row.Name, rule, s, m);
				_nav.SetStatus(status.Text);
			}
			catch (Exception ex)
			{
				status.Text = Build.F("Échec : {0}", "Failed: {0}", ex.Message);
			}
			finally
			{
				apply.IsEnabled = canWrite;
				combo.IsEnabled = canWrite;
			}
		};
		body.Children.Add(wrap);
	}

	private EditField F(string name) => _fields.First(f => f.Key == name);

	private void OnWritten(object? sender, EditField field)
	{
		if (field.Entity == _row.Address) RebuildHeader();
	}

	private Border BuildHeader()
	{
		var line1 = Build.Text(string.Join("  ·  ", new[] { _row.ShortName, _row.Nation, $"UID {_row.Uid}" }.Where(s => s.Length > 0)), 13, new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)));
		int rep = F("Reputation").Number;
		var pills = new List<UIElement>
		{
			Build.Pill(rep.ToString(), Build.T("İtibar (1-200)", "Rep (1-200)"), Colors.Attribute((int)Math.Round(rep / 10.0))),
			Build.Pill(F("Reputation (10000)").Number.ToString("N0"), Build.T("İtibar (10000)", "Rep (10000)"))
		};
		return Build.Header(Build.Avatar(null, _row.Code.Length > 0 ? _row.Code : _row.Name, 68, round: false), _row.Name, line1, null, pills);
	}

	private void RebuildHeader()
	{
		Border fresh = BuildHeader();
		DockPanel.SetDock(fresh, Dock.Top);
		_root.Children.Remove(_header);
		_root.Children.Insert(0, fresh);
		_header = fresh;
	}

	public static DataGrid Grid(IEnumerable<CompRow> comps, INavigator nav)
	{
		var grid = new DataGrid { ItemsSource = comps.ToList(), RowHeight = AppSettings.Current.Compact ? 27 : 32 };
		grid.Columns.Add(Build.TextColumn(Build.T("Yarışma / Lig", "Competition"), "Name", 300));
		grid.Columns.Add(Build.TextColumn(Build.T("Kısa Ad", "Short Name"), "ShortName", 200));
		grid.Columns.Add(Build.TextColumn(Build.T("Ülke", "Country"), "Nation", 140));
		grid.Columns.Add(Build.TextColumn(Build.T("Kod", "Code"), "Code", 70));
		grid.Columns.Add(Build.TextColumn(Build.T("İtibar (1-200)", "Rep (1-200)"), "Reputation", 110));
		grid.Columns.Add(Build.TextColumn(Build.T("İtibar (10000)", "Rep (10000)"), "Reputation10000", 110));
		grid.MouseDoubleClick += (_, _) => { if (grid.SelectedItem is CompRow r) nav.OpenComp(r.Address); };
		grid.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter && grid.SelectedItem is CompRow r) { nav.OpenComp(r.Address); e.Handled = true; } };
		return grid;
	}
}
