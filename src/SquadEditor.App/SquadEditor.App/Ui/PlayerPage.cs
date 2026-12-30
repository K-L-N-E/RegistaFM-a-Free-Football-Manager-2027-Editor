using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using SquadEditor.Core.Editing;
using SquadEditor.Core.Memory;
using SquadEditor.Core.Layout;

namespace SquadEditor.App.Ui;

public interface IPage
{
	string Key { get; }
	string Title { get; }
	ImageSource? Icon { get; }
	void RefreshValues();
}

public interface INavigator
{
	void OpenPlayer(ulong address);
	void OpenClub(ulong address);
	void OpenStaff(ulong address);
	void OpenNation(ulong address);
	void OpenComp(ulong address);
	void NavigatePlayer(int direction); // -1 = previous, +1 = next
	void SetStatus(string text);
}

public sealed class PlayerPage : UserControl, IPage
{
	private static readonly (string Code, double X, double Y)[] Pitch =
	{
		("ST", 0.5, 0.09), ("AML", 0.21, 0.24), ("AMC", 0.5, 0.24), ("AMR", 0.79, 0.24),
		("ML", 0.21, 0.40), ("MC", 0.5, 0.40), ("MR", 0.79, 0.40),
		("WBL", 0.21, 0.555), ("DM", 0.5, 0.555), ("WBR", 0.79, 0.555),
		("DL", 0.21, 0.71), ("DC", 0.5, 0.71), ("DR", 0.79, 0.71),
		("SW", 0.5, 0.83), ("GK", 0.5, 0.94)
	};

	public static readonly HashSet<string> FreezeGroups = new HashSet<string>
	{
		"Technical", "Goalkeeping", "Mental", "Physical", "Feet", "Positions", "Hidden", "Personality"
	};

	private readonly GameData _data;
	private readonly INavigator _nav;
	private readonly Dictionary<string, EditField> _f;
	private readonly DockPanel _root = new DockPanel();
	private Border? _header;
	private bool _showGoalkeeping;
	private string _highlightRole = "";
	private bool _paPreview;
	private ContentControl? _contentHost;
	private bool _onOverview = true;
	private UIElement? _similar;
	private Action<string> _setSimilarRole = _ => { };

	public PlayerPage(GameData data, ulong address, INavigator nav)
	{
		_data = data;
		_nav = nav;
		Address = address;
		string lang = Loc.Instance.Language;
		_f = data.PlayerDef.Fields
			.Where(f => f.GroupKey != "Internal" && f.Concat.Count == 0)
			.ToDictionary(f => f.Name, f => new EditField(data, address, f, data.Layout.Text(lang, f.Name)));
		Name = data.Read(address, data.PlayerDef, "Name");
		Uid = (uint)_f["Unique ID"].Number;
		_showGoalkeeping = _f["GK"].Number >= 15;
		byte[] initRaw = new byte[69];
		if (data.Memory.TryRead(address + 0x150, initRaw))
		{
			_highlightRole = ScoutRating.Evaluate(initRaw).Role;
		}
		EditField.Written += OnWritten;
		Unloaded += (_, _) => EditField.Written -= OnWritten;
		Loaded += (_, _) => { EditField.Written -= OnWritten; EditField.Written += OnWritten; FieldBox.EntityLabel = Name; };

		_header = BuildHeader();
		DockPanel.SetDock(_header, Dock.Top);
		_root.Children.Add(_header);
		Border ribbon = new Border
		{
			Background = Build.Res("Chrome"),
			BorderBrush = Build.Res("StrokeSoft"),
			BorderThickness = new Thickness(0, 0, 0, 1),
			Padding = new Thickness(16, 6, 16, 6),
			Child = ActionsPanel()
		};
		DockPanel.SetDock(ribbon, Dock.Top);
		_root.Children.Add(ribbon);
		Grid body = Build.PageBody(out StackPanel menu, out ContentControl content);
		_contentHost = content;
		Build.NavItem(menu, Build.T("Genel Bakış", "Overview"), () => { _onOverview = true; content.Content = Overview(); }, isChecked: true);
		Build.NavItem(menu, Build.T("Sözleşme", "Contract"), () => { _onOverview = false; _refreshFuture = null; content.Content = ContractTab(); });
		Build.NavItem(menu, Build.T("Kişisel bilgiler", "Personal details"), () => { _onOverview = false; content.Content = Personal(); });
		Build.NavItem(menu, Build.T("Mevkiler", "Positions"), () => { _onOverview = false; content.Content = Positions(); });
		Build.NavItem(menu, Build.T("Benzer oyuncular", "Similar players"), () => { _onOverview = false; content.Content = _similar = SimilarPlayers.Tab(_data, Address, _highlightRole, _nav, out _setSimilarRole); });
		_root.Children.Add(body);
		Content = _root;
		Background = Build.Res("Bg");
	}

	public ulong Address { get; }
	public new string Name { get; private set; }
	public new uint Uid { get; }
	public string Key => "player:" + Address;
	public string Title => Name;
	public ImageSource? Icon => ImageLookup.Graphics.Person(Uid);

	public void RefreshValues()
	{
		foreach (EditField f in _f.Values)
		{
			f.Refresh();
		}
		_refreshFuture?.Invoke();
		_refreshUnhappiness?.Invoke();
		_refreshPromises?.Invoke();
		_refreshClauses?.Invoke();
		_refreshCompetitionBonuses?.Invoke();
		_refreshMedical?.Invoke();
	}

	private Action? _refreshMedical;

	private Action? _refreshClauses;

	private Action? _refreshUnhappiness;

	/// <summary>Current reasons to be unhappy, with a button that removes them.</summary>
	private UIElement UnhappinessPanel()
	{
		var host = new ContentControl();
		(int Current, int Past)? shown = null;
		void Fill()
		{
			shown = Unhappiness.Read(_data.Memory, Address);
			var stack = new StackPanel { Margin = new Thickness(14, 0, 14, 12) };
			int current = shown?.Current ?? 0;
			stack.Children.Add(Build.Text(
				shown == null ? Build.T("Okunamadı.", "Could not be read.")
				: current == 0 ? Build.T("Şu an şikâyeti yok.", "No current complaint.")
				: Build.F("Süren şikâyet: {0}", "Current complaints: {0}", current),
				13, Build.Res(shown == null ? "Muted" : current == 0 ? "Positive" : "Danger")));
			if (current > 0)
			{
				var clear = new Button
				{
					Content = Build.T("Mutsuzluğu kaldır", "Remove unhappiness"),
					ToolTip = Build.T("Biten eski şikâyetler de silinir.", "Past complaints are removed too."),
					Margin = new Thickness(0, 6, 0, 0),
					HorizontalAlignment = HorizontalAlignment.Left,
					IsEnabled = !AppSettings.Current.ReadOnlyMode
				};
				clear.Click += (_, _) =>
				{
					try
					{
						int removed = Unhappiness.Clear(_data, Address, Name);
						_nav.SetStatus(Build.F("✓ {0}: {1} şikâyet kaldırıldı. Ctrl+Z geri alır.", "✓ {0}: {1} complaints removed. Ctrl+Z undoes it.", Name, removed));
					}
					catch (Exception ex)
					{
						_nav.SetStatus(ex.Message);
					}
					Fill();
				};
				stack.Children.Add(clear);
			}
			host.Content = stack;
		}
		Fill();
		_refreshUnhappiness = () =>
		{
			if (Unhappiness.Read(_data.Memory, Address) != shown)
			{
				Fill();
			}
		};
		return host;
	}

	private Action? _refreshPromises;

	/// <summary>Promises he was given or gave, with buttons on the open ones.</summary>
	private UIElement PromisesPanel()
	{
		var host = new ContentControl();
		IReadOnlyList<Promise>? shown = null;
		void Fill()
		{
			shown = Promises.Read(_data, Address + Promises.PlayerPerson);
			var stack = new StackPanel { Margin = new Thickness(14, 0, 14, 12) };
			if (shown == null || shown.Count == 0)
			{
				stack.Children.Add(Build.Text(shown == null ? Build.T("Okunamadı.", "Could not be read.") : Build.T("Söz yok.", "No promises."), 13, Build.Res("Muted")));
			}
			foreach (Promise p in shown ?? [])
			{
				TextBlock text = Build.Text(Promises.Summary(p), 13, Build.Res(p.State == PromiseState.Kept ? "Positive" : p.State == PromiseState.Broken ? "Danger" : "Text"), FontWeights.SemiBold);
				text.TextWrapping = TextWrapping.Wrap;
				stack.Children.Add(text);
				bool given = p.Giver == Address + Promises.PlayerPerson;
				TextBlock who = Build.Text(given ? Build.F("{0} adlı kişiye verdi", "Given to {0}", p.OtherName) : Build.F("{0} söz verdi", "Promised by {0}", p.OtherName), 12, Build.Res("Muted"));
				who.TextWrapping = TextWrapping.Wrap;
				stack.Children.Add(who);
				var buttons = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
				void Add(string label, string tip, Func<string> action)
				{
					var b = new Button { Content = label, ToolTip = tip, Margin = new Thickness(0, 0, 6, 4), IsEnabled = !AppSettings.Current.ReadOnlyMode };
					b.Click += (_, _) =>
					{
						try
						{
							_nav.SetStatus(action());
						}
						catch (Exception ex)
						{
							_nav.SetStatus(ex.Message);
						}
						Fill();
					};
					buttons.Children.Add(b);
				}
				if (p is { State: PromiseState.Open, Until: not null })
				{
					Add(Build.T("+1 yıl", "+1 year"), Build.T("Son günü bir yıl ertele", "Move the last day one year on"), () => MyClub.ExtendPromise(_data, p, Name));
					Add(Build.T("Tutuldu say", "Mark as kept"), Build.T("Söz tutulmuş sayılır", "The promise counts as kept"), () => MyClub.KeepPromise(_data, p, Name));
				}
				stack.Children.Add(buttons);
			}
			host.Content = stack;
		}
		Fill();
		_refreshPromises = () =>
		{
			IReadOnlyList<Promise>? now = Promises.Read(_data, Address + Promises.PlayerPerson);
			if (!(now ?? []).SequenceEqual(shown ?? []) || now == null != (shown == null))
			{
				Fill();
			}
		};
		return host;
	}

	private void OnWritten(object? sender, EditField field)
	{
		if (field.Entity != Address)
		{
			return;
		}
		if (field.Key is "CA" or "PA" or "First Name" or "Last Name" or "Wage" or "Value" or "Date of Birth" or "Contract Expires" || _f.ContainsKey(field.Key) && field.Def.GroupKey == "Positions")
		{
			Name = _data.Read(Address, _data.PlayerDef, "Name");
			Border fresh = BuildHeader();
			DockPanel.SetDock(fresh, Dock.Top);
			_root.Children.Remove(_header);
			_root.Children.Insert(0, fresh);
			_header = fresh;
		}
	}

	private Border BuildHeader()
	{
		string positions = Build.Positions(_data.ReadPositions(Address));
		string nation = _f["Nation"].Value;
		string dob = _f["Date of Birth"].Value;
		int age = _data.AgeOn(GameData.ParseDate(dob));
		string ageText = age > 0 ? Build.F("{0} yaşında ({1})", "{0} years old ({1})", age, Dates.Show(dob)) : "";
		var line1 = Build.Text(string.Join("  ·  ", new[] { positions, nation, ageText }.Where(s => s.Length > 0)), 13, new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)));
		line1.Margin = new Thickness(0, 4, 0, 0);

		var line2 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
		ulong clubAddress = ulong.TryParse(_data.Read(Address, _data.PlayerDef, "Club Ref"), out ulong c) ? c : 0;
		if (_data.ClubsByAddress.TryGetValue(clubAddress, out ClubRow? club))
		{
			var logo = ImageLookup.Graphics.Club(club.Uid);
			if (logo != null)
			{
				line2.Children.Add(new Image { Source = logo, Width = 20, Height = 20, Margin = new Thickness(0, 0, 8, 0) });
			}
			var link = new Button { Content = club.Name, Style = Build.StyleOf("LinkButton"), FontSize = 14, FontWeight = FontWeights.SemiBold };
			link.Click += (_, _) => _nav.OpenClub(club.Address);
			line2.Children.Add(link);
			string league = _f["League"].Value;
			if (league.Length > 0)
			{
				var soft = new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF));
				TextBlock where = Build.Text("   ·   ", 13, soft);
				System.Windows.Documents.Hyperlink open = ClubPage.LeagueLink(_data, _nav, league, _data.LeagueOf(Address));
				open.Foreground = soft;
				where.Inlines.Add(open);
				line2.Children.Add(where);
			}
		}
		else
		{
			line2.Children.Add(Build.Text(Build.T("Kulüpsüz", "No club"), 13, Build.Res("Muted")));
		}

		int ca = _f["CA"].Number, pa = _f["PA"].Number;
		var pills = new List<UIElement>
		{
			Build.Pill($"{ca} / {pa}", "CA / PA", Colors.Attribute((int)Math.Round(ca / 10.0))),
		};
		if (_f["Value"].Number > 0)
		{
			pills.Add(Build.Pill(Money.Format(_f["Value"].Number, false), Build.T("Değer", "Value")));
		}
		if (_f["Wage"].Value.Length > 0)
		{
			pills.Add(Build.Pill(Money.Format(_f["Wage"].Number, true), Build.T("Maaş", "Wage")));
		}
		if (_f["Contract Expires"].Value.Length > 0)
		{
			pills.Add(Build.Pill(Dates.Show(_f["Contract Expires"].Value), Build.T("Sözleşme bitişi", "Contract ends")));
		}
		ClubBand.Tint(this, _data.Memory, clubAddress);
		return Build.Header(Build.Avatar(Icon, Name, 74, round: true), Name, line1, line2, pills, avatarLeft: NavArrows(), band: ClubBand.Of(_data.Memory, clubAddress));
	}

	/// <summary>Up/down arrows next to the photo to move to the previous / next player.</summary>
	private UIElement NavArrows()
	{
		Button Arrow(string glyph, string tip, int direction)
		{
			var b = new Button
			{
				Content = glyph,
				Style = Build.StyleOf("GhostButton"),
				Width = 28,
				Height = 27,
				Padding = new Thickness(0),
				FontSize = 10,
				Foreground = Colors.OnDark(Build.Res("Text")),
				ToolTip = tip
			};
			b.Resources["CardHover"] = Colors.OnDark(Build.Res("CardHover"));
			b.Click += (_, _) => _nav.NavigatePlayer(direction);
			return b;
		}
		var panel = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
		panel.Children.Add(Arrow("▲", Build.T("Önceki oyuncu", "Previous player"), -1));
		var down = Arrow("▼", Build.T("Sonraki oyuncu", "Next player"), 1);
		down.Margin = new Thickness(0, 3, 0, 0);
		panel.Children.Add(down);
		return panel;
	}

	/// <summary>Attributes are listed alphabetically in the user's language, like the game.</summary>
	private IEnumerable<EditField> Group(string group)
	{
		var fields = _f.Values.Where(f => f.Def.GroupKey == group);
		return group == "Positions" ? fields : fields.OrderBy(f => f.Label, StringComparer.Create(SquadEditor.Core.CoreText.Culture, true));
	}

	/// <summary>Current injuries and bans with Heal / Lift buttons.</summary>
	private UIElement MedicalPanel()
	{
		var host = new ContentControl();
		string shown = "";
		string State() => string.Join("|", Medical.Injuries(_data.Memory, Address)) + "#" + string.Join("|", Medical.Bans(_data.Memory, Address));
		void Fill()
		{
			var stack = new StackPanel { Margin = new Thickness(14, 0, 14, 12) };
			var injuries = Medical.Injuries(_data.Memory, Address);
			var bans = Medical.Bans(_data.Memory, Address);
			shown = State();
			if (injuries.Count == 0 && bans.Count == 0)
			{
				stack.Children.Add(Build.Text(Build.T("Sağlıklı, cezası yok.", "Fit, no bans."), 13, Build.Res("Positive")));
			}
			bool canEdit = !AppSettings.Current.ReadOnlyMode;
			TextBox DaysBox(int value, string tip, Thickness margin) => new TextBox { Text = value.ToString(), Width = 44, Height = 24, FontSize = 12, VerticalContentAlignment = VerticalAlignment.Center, Margin = margin, IsEnabled = canEdit, ToolTip = tip };
			foreach (Injury i in injuries)
			{
				var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
				var t = Build.Text($"{i.Name}  ·  {i.ShortestDays}-{i.LongestDays} {Build.T("gün", "days")}" + (i.BackBy is { } back ? $"  ·  {Build.T("dönüş", "back")} {Dates.Show(back.ToString("dd.MM.yyyy"))}" : ""), 13, Build.Res("Danger"));
				t.VerticalAlignment = VerticalAlignment.Center;
				t.Margin = new Thickness(0, 0, 8, 0);
				row.Children.Add(t);
				if (i.Address != 0)
				{
					var minBox = DaysBox(i.ShortestDays, Build.T("En erken dönüş (gün)", "Soonest back (days)"), new Thickness(0));
					var maxBox = DaysBox(i.LongestDays, Build.T("En geç dönüş (gün)", "Latest back (days)"), new Thickness(4, 0, 4, 0));
					var apply = new Button { Content = Build.T("Uygula", "Apply"), FontSize = 11, Padding = new Thickness(8, 1, 8, 1), IsEnabled = canEdit, ToolTip = Build.T("Sakatlık süresini değiştir (Ctrl+Z geri alır)", "Change the injury length (Ctrl+Z undoes)") };
					apply.Click += (_, _) =>
					{
						if (!int.TryParse(minBox.Text.Trim(), out int mn) || !int.TryParse(maxBox.Text.Trim(), out int mx) || mn < 0 || mx < mn || mx > 3650)
						{
							_nav.SetStatus(Build.T("Gün sayısı geçersiz (en erken ≤ en geç, max 3650).", "Invalid days (soonest ≤ latest, max 3650)."));
							return;
						}
						if (Medical.SetInjuryDays(_data, i.Address, mn, mx, Name))
						{
							_nav.SetStatus(Build.F("{0}: sakatlık süresi {1}-{2} gün olarak değişti. Ctrl+Z geri alır.", "{0}: injury length set to {1}-{2} days. Ctrl+Z undoes it.", Name, mn, mx));
						}
						Fill();
					};
					row.Children.Add(minBox);
					row.Children.Add(maxBox);
					row.Children.Add(apply);
				}
				stack.Children.Add(row);
			}
			foreach (Ban b in bans)
			{
				var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
				var t = Build.Text(Build.F("Ceza: {0} maç", "Ban: {0} matches", b.Matches), 13, Build.Res("Danger"));
				t.VerticalAlignment = VerticalAlignment.Center;
				t.Margin = new Thickness(0, 0, 8, 0);
				row.Children.Add(t);
				if (b.Address != 0)
				{
					var box = DaysBox(b.Matches, Build.T("Kalan maç sayısı", "Matches still to miss"), new Thickness(0, 0, 4, 0));
					var apply = new Button { Content = Build.T("Uygula", "Apply"), FontSize = 11, Padding = new Thickness(8, 1, 8, 1), IsEnabled = canEdit, ToolTip = Build.T("Ceza maç sayısını değiştir (Ctrl+Z geri alır)", "Change the ban length (Ctrl+Z undoes)") };
					apply.Click += (_, _) =>
					{
						if (!int.TryParse(box.Text.Trim(), out int m) || m < 1 || m > 255)
						{
							_nav.SetStatus(Build.T("Geçersiz maç sayısı (1-255).", "Invalid matches (1 to 255)."));
							return;
						}
						if (Medical.SetBanMatches(_data, b.Address, m, Name))
						{
							_nav.SetStatus(Build.F("{0}: ceza {1} maç olarak değişti. Ctrl+Z geri alır.", "{0}: ban set to {1} matches. Ctrl+Z undoes it.", Name, m));
						}
						Fill();
					};
					row.Children.Add(box);
					row.Children.Add(apply);
				}
				stack.Children.Add(row);
			}
			var buttons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
			if (injuries.Count > 0)
			{
				var heal = new Button { Content = Build.T("İyileştir", "Heal"), Margin = new Thickness(0, 0, 6, 0), IsEnabled = !AppSettings.Current.ReadOnlyMode };
				heal.Click += (_, _) => { Medical.Heal(_data, Address, Name); _nav.SetStatus(Build.F("{0} iyileşti. Ctrl+Z geri alır.", "{0} healed. Ctrl+Z undoes it.", Name)); Fill(); };
				buttons.Children.Add(heal);
			}
			if (bans.Count > 0)
			{
				var lift = new Button { Content = Build.T("Cezayı kaldır", "Lift bans"), IsEnabled = !AppSettings.Current.ReadOnlyMode };
				lift.Click += (_, _) => { Medical.LiftBans(_data, Address, Name); _nav.SetStatus(Build.F("{0} için ceza kaldırıldı.", "Bans lifted for {0}.", Name)); Fill(); };
				buttons.Children.Add(lift);
			}
			if (buttons.Children.Count > 0)
			{
				stack.Children.Add(buttons);
			}
			host.Content = stack;
		}
		Fill();
		_refreshMedical = () => { if (State() != shown) Fill(); };
		return host;
	}

	/// <summary>Top action ribbon: the most used actions as buttons, the others in the "More" menu.</summary>
	private UIElement ActionsPanel()
	{
		var host = new ContentControl();
		void Fill()
		{
			var panel = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
			bool canWrite = !AppSettings.Current.ReadOnlyMode;
			bool frozen = _data.Session.Freezer.IsFrozen(Address);
			var freeze = new Button
			{
				Content = frozen ? Build.T("❄ Donduruldu", "❄ Frozen") : Build.T("❄ Dondur", "❄ Freeze"),
				ToolTip = Build.T("Oyuncunun özelliklerini oyun değiştiremesin diye kilitle", "Lock player attributes so the game cannot lower them"),
				Padding = new Thickness(10, 4, 10, 4),
				Margin = new Thickness(0, 0, 6, 0),
				IsEnabled = canWrite || frozen
			};
			if (frozen)
			{
				freeze.Style = Build.StyleOf("AccentButton");
			}
			freeze.Click += (_, _) =>
			{
				if (_data.Session.Freezer.IsFrozen(Address))
				{
					_data.Session.Freezer.Unfreeze(Address);
					_nav.SetStatus(Build.F("{0} artık dondurulmuş değil.", "{0} unfrozen.", Name));
				}
				else
				{
					int count = _data.Session.FreezeEntity(Address, Name, _data.PlayerDef, FreezeGroups);
					_nav.SetStatus(Build.F("{0} donduruldu ({1} alan kilitlendi).", "{0} frozen ({1} fields locked).", Name, count));
				}
				Fill();
			};
			var healMax = new Button
			{
				Content = Build.T("⚡ Kondisyon, Moral & Mutluluk Fulle", "⚡ Max Fitness, Morale & Happiness"),
				ToolTip = Build.T("Sakatlık/cezayı kaldırır; kondisyon, maç formu, moral ve sözleşme mutluluğunu %100 yapar (yetenek özelliklerine dokunmaz)", "Heals injuries/bans and maxes condition, sharpness, morale & contract happiness (does not touch attributes)"),
				Padding = new Thickness(10, 4, 10, 4),
				Margin = new Thickness(0, 0, 6, 0),
				IsEnabled = canWrite
			};
			healMax.Click += (_, _) =>
			{
				using (_data.Session.History.BeginBatch(Build.F("{0}: İyileştir & Fulle", "{0}: Heal & Max", Name)))
				{
					Medical.Heal(_data, Address, Name);
					Medical.LiftBans(_data, Address, Name);
					foreach (string fn in new[] { "Condition", "Match Sharpness", "Morale", "Contract Happiness" })
					{
						if (_f.TryGetValue(fn, out EditField? ef) && ef.Def.Max.HasValue)
						{
							try { _data.Session.WriteField(Address, ef.Def, ef.Def.Max.Value.ToString(CultureInfo.InvariantCulture), Name); } catch (Exception ex) { ErrorLog.Write(ex); }
						}
					}
					if (_f.TryGetValue("Jadedness", out EditField? jad))
					{
						try { _data.Session.WriteField(Address, jad.Def, "-500", Name); } catch (Exception ex) { ErrorLog.Write(ex); }
					}
				}
				RefreshValues();
				_nav.SetStatus(Build.F("✓ {0} iyileştirildi; kondisyon, moral ve mutluluk fullendi. Ctrl+Z geri alır.", "✓ {0} healed; fitness, morale & happiness maxed. Ctrl+Z undoes it.", Name));
			};
			Button ExtendBtn(int years)
			{
				var btn = new Button
				{
					Content = Build.F("📝 +{0} Yıl", "📝 +{0}y", years),
					ToolTip = Build.F("Sözleşme bitişini {0} yıl uzat", "Extend contract expiry by {0} year(s)", years),
					Padding = new Thickness(9, 4, 9, 4),
					Margin = new Thickness(0, 0, 6, 0),
					IsEnabled = canWrite && _f.TryGetValue("Contract Expires", out EditField? ce) && GameData.ParseDate(ce.Value) != null
				};
				btn.Click += (_, _) =>
				{
					if (_f.TryGetValue("Contract Expires", out EditField? ce) && GameData.ParseDate(ce.Value) is { } cur)
					{
						DateTime next = cur.AddYears(years);
						_data.Session.WriteField(Address, ce.Def, next.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture), Name);
						RefreshValues();
						RebuildHeader();
						_nav.SetStatus(Build.F("✓ {0} sözleşmesi {1} tarihine uzatıldı. Ctrl+Z geri alır.", "✓ {0}'s contract extended to {1}. Ctrl+Z undoes it.", Name, Dates.Show(next.ToString("dd.MM.yyyy"))));
					}
				};
				return btn;
			}
			var rename = new Button { Content = Build.T("Adı değiştir", "Rename"), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0), IsEnabled = canWrite };
			rename.Click += (_, _) =>
			{
				var dialog = new RenameWindow(_data, Address + 0x288, Name) { Owner = Window.GetWindow(this) };
				if (dialog.ShowDialog() == true)
				{
					string old = Name;
					RefreshValues();
					RebuildHeader();
					_data.Renamed(Address, Name);
					_nav.SetStatus(Build.F("{0} → {1}. Ctrl+Z geri alır. Oyunda görmek için profili yeniden aç.", "{0} → {1}. Ctrl+Z undoes it. Reopen the profile in the game to see it.", old, Name));
				}
			};
			var move = new Button { Content = Build.T("Kulübe taşı", "Move to club"), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0), IsEnabled = canWrite };
			move.Click += (_, _) =>
			{
				bool freeAgent = _data.Memory.Read<ulong>(Address + 0x130) == 0 && _data.Memory.Read<ulong>(Address + 0x330) == 0;
				ShowMove(MoveWindow.ForPlayer(_data, Address, Name, freeAgent));
			};
			var lend = new Button
			{
				Content = Build.T("Kirala", "Loan out"),
				Padding = new Thickness(10, 4, 10, 4),
				Margin = new Thickness(0, 0, 6, 0),
				IsEnabled = canWrite && _data.Memory.Read<ulong>(Address + 0x330) != 0 && Transfers.LoanContract(_data.Memory, Address) == 0
			};
			lend.Click += (_, _) => ShowMove(MoveWindow.ForLoan(_data, Address, Name));
			void ShowMove(MoveWindow dialog)
			{
				dialog.Owner = Window.GetWindow(this);
				if (dialog.ShowDialog() == true && dialog.Done is { } done)
				{
					_data.PlayerMoved(Address, done.NewClub, done.NewTeam);
					RefreshValues();
					RebuildHeader();
					Fill();
					_nav.SetStatus(done.Summary + Build.T(" Ctrl+Z geri alır.", " Ctrl+Z undoes it."));
				}
			}
			var cohBtn = new Button
			{
				Content = Build.T("🤝 Uyum %100", "🤝 Max Cohesion"),
				ToolTip = Build.T("Oyuncunun kulüp uyumunu ve tüm taktik yatkınlıklarını %100 yapar (Ctrl+Z geri alır)",
					"Maxes player's club cohesion and tactical familiarity to 100% (Ctrl+Z undoes)"),
				Padding = new Thickness(9, 4, 9, 4),
				Margin = new Thickness(0, 0, 6, 0),
				IsEnabled = canWrite
			};
			cohBtn.Click += (_, _) =>
			{
				ulong clubAddr = ulong.TryParse(_data.Read(Address, _data.PlayerDef, "Club Ref"), out ulong ca) ? ca : 0;
				bool coh;
				int tac;
				using (_data.Session.History.BeginBatch(Build.F("{0}: Uyum & Taktik %100", "{0}: Max Cohesion & Tactics", Name)))
				{
					coh = TeamCohesion.MaxPlayerCohesion(_data, Address, clubAddr, Name);
					tac = TeamCohesion.MaxPlayerTacticalFamiliarity(_data, Address, Name);
				}
				_nav.SetStatus(coh || tac > 0
					? Build.F("✓ {0}: Takım uyumu ve taktik yatkınlığı ({1} alan) %100 yapıldı. Ctrl+Z geri alır.", "✓ {0}: Team cohesion & tactical familiarity ({1} entries) maxed to 100%. Ctrl+Z undoes it.", Name, tac)
					: Build.F("✓ {0} zaten %100 uyum ve taktik yatkınlığında.", "✓ {0} is already at 100% cohesion & tactical familiarity.", Name));
			};
			var inMenu = new List<Button>();
			panel.Children.Add(freeze);
			panel.Children.Add(healMax);
			panel.Children.Add(cohBtn);
			panel.Children.Add(ExtendBtn(1));
			panel.Children.Add(ExtendBtn(3));
			panel.Children.Add(move);
			inMenu.Add(lend);
			inMenu.Add(rename);
			if (WorkPermit.IsAsked(_data.Memory, Address))
			{
				var permit = new Button
				{
					Content = Build.T("🛂 Çalışma izni ver", "🛂 Give a work permit"),
					ToolTip = Build.T("Kulübünün ülkesi için süresiz çalışma izni (Ctrl+Z geri alır)", "A work permit for his club's country, without an end date (Ctrl+Z undoes)"),
					Padding = new Thickness(9, 4, 9, 4),
					Margin = new Thickness(0, 0, 6, 0),
					IsEnabled = canWrite
				};
				permit.Click += (_, _) => PlanConfirm.Run(Window.GetWindow(this), _data, () => WorkPermit.Plan(_data, Address), _nav);
				inMenu.Add(permit);
			}

			// Role highlight picker (FM-style key/secondary attribute highlighting)
			var rolePicker = new ComboBox
			{
				MinWidth = 178,
				Height = 26,
				FontSize = 11.5,
				Margin = new Thickness(4, 0, 6, 0),
				ToolTip = Build.T("Seçili rolün kritik (yeşil) ve ikincil (mavi) özelliklerini vurgular", "Highlights key (green) and secondary (blue) attributes for the chosen role")
			};
			Build.FillRoles(rolePicker, _highlightRole, Build.T("Rol vurgusu: Kapalı", "Role highlight: Off"));
			rolePicker.SelectionChanged += (_, _) =>
			{
				_highlightRole = rolePicker.SelectedValue as string ?? "";
				if (_onOverview && _contentHost != null) _contentHost.Content = Overview();
				else if (_similar != null && _contentHost?.Content == _similar) _setSimilarRole(_highlightRole);
			};
			var compare = new Button
			{
				Content = Build.T("⚖ Karşılaştır", "⚖ Compare"),
				ToolTip = Build.T("Başka bir oyuncuyla radar ve özellik farklarını yan yana kıyasla", "Compare radar & attribute deltas side-by-side with another player"),
				Padding = new Thickness(9, 4, 9, 4),
				Margin = new Thickness(0, 0, 6, 0)
			};
			compare.Click += (_, _) => OpenComparePicker();
			inMenu.Add(compare);

			int curCa = _f["CA"].Number, curPa = _f["PA"].Number;
			if (curPa > curCa)
			{
				var paPrevBtn = new Button
				{
					Content = _paPreview ? Build.T("🔮 PA Önizleme: AÇIK", "🔮 PA Preview: ON") : Build.T("🔮 PA Önizleme", "🔮 PA Preview"),
					ToolTip = Build.T("Oyuncunun PA zirvesine ulaştığında özelliklerinin nasıl görüneceğini salt okunur önizle (belleğe yazmaz)", "Read-only preview of projected 1–20 attributes at peak PA (never writes to memory)"),
					Padding = new Thickness(9, 4, 9, 4),
					Margin = new Thickness(0, 0, 6, 0)
				};
				if (_paPreview) paPrevBtn.Style = Build.StyleOf("AccentButton");
				paPrevBtn.Click += (_, _) =>
				{
					_paPreview = !_paPreview;
					Fill();
					if (_onOverview && _contentHost != null) _contentHost.Content = Overview();
				};
				// On, it stays in sight; off, it goes in the menu.
				if (_paPreview) panel.Children.Add(paPrevBtn);
				else inMenu.Add(paPrevBtn);
			}

			var pngBtn = new Button
			{
				Content = Build.T("📸 Kart PNG", "📸 Card PNG"),
				ToolTip = Build.T("Paylaşılabilir FM oyuncu kartını PNG olarak kaydet ve panoya kopyala", "Save shareable FM player card as PNG and copy to clipboard"),
				Padding = new Thickness(9, 4, 9, 4),
				Margin = new Thickness(0, 0, 6, 0)
			};
			pngBtn.Click += (_, _) => PlayerCardExport.Export(_data, Address, Name, Uid, _nav);
			inMenu.Add(pngBtn);

			// Export Profile button
			var exportBtn = new Button
			{
				Content = Build.T("📤 Dışa aktar", "📤 Export"),
				ToolTip = Build.T("Oyuncunun tüm profilini JSON olarak dışa aktar (özellikler, kişisel bilgiler, sözleşme, oyun tarzı, mevkiler...)", "Export full player profile (attributes, personal, contract, traits, positions...) to JSON"),
				Padding = new Thickness(9, 4, 9, 4),
				Margin = new Thickness(0, 0, 6, 0),
				IsEnabled = canWrite
			};
			exportBtn.Click += (_, _) => ExportProfile();
			inMenu.Add(exportBtn);

			// Import Profile button
			var importBtn = new Button
			{
				Content = Build.T("📥 İçe aktar", "📥 Import"),
				ToolTip = Build.T("JSON dosyasından oyuncu profili içe aktar (Ctrl+Z geri alır)", "Import player profile from JSON file (Ctrl+Z to undo)"),
				Padding = new Thickness(9, 4, 9, 4),
				Margin = new Thickness(0, 0, 6, 0),
				IsEnabled = canWrite
			};
			importBtn.Click += (_, _) => ImportProfile();
			inMenu.Add(importBtn);

			var more = new Button { Content = Build.T("Daha fazla ▾", "More ▾"), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0) };
			more.Click += (_, _) =>
			{
				var menu = new ContextMenu { PlacementTarget = more, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
				foreach (Button button in inMenu)
				{
					var item = new MenuItem { Header = button.Content, ToolTip = button.ToolTip, IsEnabled = button.IsEnabled, Opacity = button.IsEnabled ? 1 : 0.45 };
					item.Click += (_, _) => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
					menu.Items.Add(item);
				}
				menu.IsOpen = true;
			};
			panel.Children.Add(more);
			panel.Children.Add(rolePicker);

			if (Transfers.Loan(_data.Memory, Address) is { } loan)
			{
				string from = _data.ClubsByAddress.TryGetValue(loan.FromClub, out ClubRow? f) ? f.Name : "?";
				string to = _data.ClubsByAddress.TryGetValue(loan.ToClub, out ClubRow? t) ? t.Name : "?";
				var info = Build.Text(Build.F("  ·  Kiralık: {0} → {1}", "  ·  Loan: {0} → {1}", from, to) + (loan.Until is { } u ? $" ({u:dd.MM.yyyy})" : ""), 12, Build.Res("Muted"));
				info.Margin = new Thickness(6, 0, 8, 0);
				panel.Children.Add(info);
				var recall = new Button { Content = Build.T("Kiradan geri çağır", "Recall"), Padding = new Thickness(9, 4, 9, 4), Margin = new Thickness(0, 0, 6, 0), IsEnabled = canWrite };
				recall.Click += (_, _) => { if (PlanConfirm.Run(Window.GetWindow(this), _data, () => Transfers.PlanRecall(_data, Address), _nav)) { RefreshValues(); Fill(); } };
				var permanent = new Button { Content = Build.T("Kalıcı yap", "Make permanent"), Padding = new Thickness(9, 4, 9, 4), Margin = new Thickness(0, 0, 6, 0), IsEnabled = canWrite };
				permanent.Click += (_, _) =>
				{
					if (PlanConfirm.Run(Window.GetWindow(this), _data, () => Transfers.PlanPermanent(_data, Address), _nav))
					{
						_data.PlayerMoved(Address, loan.ToClub, _data.Memory.Read<ulong>(Address + 0x130));
						RefreshValues();
						RebuildHeader();
						Fill();
					}
				};
				panel.Children.Add(recall);
				panel.Children.Add(permanent);
			}
			host.Content = panel;
		}
		Fill();
		return host;
	}

	private void RebuildHeader()
	{
		Name = _data.Read(Address, _data.PlayerDef, "Name");
		Border fresh = BuildHeader();
		DockPanel.SetDock(fresh, Dock.Top);
		_root.Children.Remove(_header);
		_root.Children.Insert(0, fresh);
		_header = fresh;
	}

	private IEnumerable<EditField> Named(params string[] names) => names.Where(_f.ContainsKey).Select(n => _f[n]);

	private void OpenComparePicker()
	{
		PlayerRow? self = _data.Players.FirstOrDefault(p => p.Address == Address);
		if (self == null) return;
		var dlg = new Window
		{
			Title = Build.F("{0} ile karşılaştırılacak oyuncuyu seç", "Pick player to compare with {0}", Name),
			Width = 460,
			Height = 460,
			WindowStartupLocation = WindowStartupLocation.CenterOwner,
			Owner = Window.GetWindow(this),
			Background = Build.Res("Bg"),
			Foreground = Build.Res("Text")
		};
		var dock = new DockPanel { Margin = new Thickness(14) };
		var search = new TextBox { Height = 30, Margin = new Thickness(0, 0, 0, 8), ToolTip = Build.T("Oyuncu adı yaz…", "Type player name…") };
		DockPanel.SetDock(search, Dock.Top);
		var list = new ListBox { Background = Build.Res("Panel"), BorderBrush = Build.Res("StrokeSoft") };
		void RefreshList()
		{
			string q = GameData.Normalize(search.Text.Trim());
			list.ItemsSource = _data.Players
				.Where(p => p.Address != Address && (q.Length == 0 || p.Search.Contains(q)))
				.OrderByDescending(p => p.CA)
				.Take(80)
				.Select(p => new KeyValuePair<PlayerRow, string>(p, $"{p.Name}  ·  {p.PositionsText}  ·  CA {p.CA}  ({p.Club})"))
				.ToList();
			list.DisplayMemberPath = "Value";
		}
		search.TextChanged += (_, _) => RefreshList();
		list.MouseDoubleClick += (_, _) =>
		{
			if (list.SelectedItem is KeyValuePair<PlayerRow, string> kv)
			{
				dlg.Close();
				new PlayerCompareWindow(_data, self, kv.Key, _nav) { Owner = Window.GetWindow(this) }.ShowDialog();
			}
		};
		RefreshList();
		dock.Children.Add(search);
		dock.Children.Add(list);
		dlg.Content = dock;
		dlg.ShowDialog();
	}

	private UIElement Overview()
	{
		var grid = new Grid();
		for (int i = 0; i < 4; i++)
		{
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 230 });
		}
		Func<string, int> hl = key => ScoutRating.HighlightLevel(_highlightRole, key);
		int ca = _f["CA"].Number, pa = _f["PA"].Number;
		bool showProj = _paPreview && pa > ca;

		StackPanel AttrRows(IEnumerable<EditField> fields)
		{
			if (!showProj) return Build.Rows(fields, hl);
			var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
			foreach (EditField f in fields)
			{
				int cur = f.Number;
				int proj = ScoutRating.ProjectAttribute1to20(cur, ca, pa, f.Key);
				int diff = proj - cur;
				int h = hl(f.Key);
				var row = new Grid { Height = AppSettings.Current.Compact ? 24 : 28 };
				row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
				row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
				var lbl = Build.Text(f.Label, 12.5, h == 2 ? Build.Res("Positive") : (h == 1 ? Build.Res("Accent") : Build.Res("Muted")), h > 0 ? FontWeights.SemiBold : FontWeights.Normal);
				lbl.Margin = new Thickness(8, 0, 8, 0);
				row.Children.Add(lbl);
				var valPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
				if (diff > 0)
				{
					valPanel.Children.Add(Build.Text($"{cur} → ", 11, Build.Res("Faint")));
					valPanel.Children.Add(Build.Text(proj.ToString(), 13, Colors.Attribute(proj), FontWeights.Bold));
					var d = Build.Text($" (+{diff})", 11, Build.Res("Positive"), FontWeights.SemiBold);
					valPanel.Children.Add(d);
				}
				else
				{
					valPanel.Children.Add(Build.Text(cur.ToString(), 13, Colors.Attribute(cur), FontWeights.Bold));
				}
				Grid.SetColumn(valPanel, 1);
				row.Children.Add(valPanel);
				panel.Children.Add(new Border
				{
					Margin = new Thickness(6, 0, 6, 0),
					CornerRadius = new CornerRadius(3),
					BorderBrush = h == 2 ? Build.Res("Positive") : (h == 1 ? Build.Res("Accent") : Brushes.Transparent),
					BorderThickness = h > 0 ? new Thickness(2, 0, 0, 0) : new Thickness(0),
					Child = row
				});
			}
			return panel;
		}

		// Technical / Goalkeeping toggle, like the game.
		var host = new ContentControl();
		var toggle = new StackPanel { Orientation = Orientation.Horizontal };
		var tech = new RadioButton { Content = Build.T("Teknik", "Technical"), Style = Build.StyleOf("Segment"), GroupName = "tg" + Address, IsChecked = !_showGoalkeeping };
		var gk = new RadioButton { Content = Build.T("Kalecilik", "Goalkeeping"), Style = Build.StyleOf("Segment"), GroupName = "tg" + Address, IsChecked = _showGoalkeeping };
		tech.Checked += (_, _) => { _showGoalkeeping = false; host.Content = AttrRows(Group("Technical")); };
		gk.Checked += (_, _) => { _showGoalkeeping = true; host.Content = AttrRows(Group("Goalkeeping")); };
		toggle.Children.Add(tech);
		toggle.Children.Add(gk);
		host.Content = AttrRows(Group(_showGoalkeeping ? "Goalkeeping" : "Technical"));

		// Ability card with dual-layer CA/PA progress bar
		var abilityStack = Build.Rows(Named("CA", "PA"));
		abilityStack.Children.Add(PlayerVisuals.AbilityBar(ca, pa));
		// Personality label under CA/PA bar
		var personalityName = ComputePersonalityName();
		var personalityLabel = Build.Text(personalityName, 13, Build.Res("Accent"), FontWeights.SemiBold);
		personalityLabel.Margin = new Thickness(8, 8, 8, 0);
		personalityLabel.HorizontalAlignment = HorizontalAlignment.Center;
		var personalityCard = new Border
		{
			Background = Build.Res("Panel"),
			BorderBrush = Build.Res("Accent"),
			BorderThickness = new Thickness(1),
			CornerRadius = new CornerRadius(6),
			Padding = new Thickness(12, 8, 12, 8),
			Margin = new Thickness(6, 8, 6, 0),
			Child = personalityLabel
		};
		abilityStack.Children.Add(personalityCard);

		// 8-axis Attribute Radar Polygon (with emerald Peak PA ghost overlay when PA > CA + 3)
		byte[] raw69 = new byte[69];
		UIElement? radarCard = null;
		if (_data.Memory.TryRead(Address + 0x150, raw69))
		{
			double[] curRad = PlayerVisuals.ComputeRadar8(raw69);
			double[]? peakRad = pa > ca + 3 ? PlayerVisuals.ComputeRadar8(ScoutRating.ProjectAttributes(raw69, ca, pa)) : null;
			var radarBody = new StackPanel { Margin = new Thickness(4, 2, 4, 8) };
			radarBody.Children.Add(PlayerVisuals.RadarChart(214, curRad, peakRad));
			if (peakRad != null)
			{
				var leg = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
				leg.Children.Add(Build.Text("● " + Build.T("Mevcut", "Current"), 10.5, Build.Res("Accent"), FontWeights.SemiBold));
				var pLeg = Build.Text("   ● " + Build.F("PA Zirve ({0})", "Peak PA ({0})", pa), 10.5, Build.Res("Positive"), FontWeights.SemiBold);
				leg.Children.Add(pLeg);
				radarBody.Children.Add(leg);
			}
			radarCard = Build.Card(Build.T("Özellik Radarı", "Attribute Radar"), radarBody);
		}

		AddColumn(grid, 0, Build.Card(Build.T("Teknik", "Technical"), host, toggle),
			Build.PresetsCard(_data, "Player", () => new[] { new SquadEditor.Core.Editing.BulkTarget(Address, Name) }, () => { RefreshValues(); RebuildHeader(); if (_onOverview && _contentHost != null) _contentHost.Content = Overview(); }, _nav));
		AddColumn(grid, 1, Build.Card(Build.T("Zihinsel", "Mental"), AttrRows(Group("Mental"))),
			Build.Card(Build.T("Gizli", "Hidden"), Build.Rows(Group("Hidden"))));

		AddColumn(grid, 2, Build.Card(Build.T("Fiziksel", "Physical"), AttrRows(Group("Physical"))),
			Build.Card(Build.T("Ayaklar", "Feet"), Build.Rows(Group("Feet"))),
			Build.Rows(Group("Personality")));
		var col3 = new List<UIElement>
		{
			Build.Card(Build.T("Yetenek", "Ability"), abilityStack),
			Build.Card(Build.T("Sağlık ve disiplin", "Fitness & discipline"), new ContentControl { Content = MedicalPanel() }),
			Build.Card(Build.T("Mutsuzluk", "Unhappiness"), UnhappinessPanel()),
			Build.Card(Build.T("Sözler", "Promises"), PromisesPanel()),
			Build.Card(Build.T("Durum", "Status"), Build.Rows(Named("Condition", "Match Sharpness", "Jadedness", "Morale", "Value", "Asking Price")))
		};
		if (radarCard != null) col3.Add(radarCard);
		AddColumn(grid, 3, col3.ToArray());

		if (showProj)
		{
			var wrap = new StackPanel();
			var banner = new Border
			{
				Background = new SolidColorBrush(Color.FromArgb(0x22, 0x3D, 0xD6, 0x8C)),
				BorderBrush = Build.Res("Positive"),
				BorderThickness = new Thickness(1),
				CornerRadius = new CornerRadius(6),
				Padding = new Thickness(12, 7, 12, 7),
				Margin = new Thickness(6, 0, 6, 8),
				Child = Build.Text(Build.F("🔮 PA Önizleme (Salt Okunur) — {0} CA → {1} PA zirvesindeki tahmini 1–20 özellikleri gösteriliyor. Gerçek belleğe yazılmaz.", "🔮 PA Preview (Read-Only) — Showing projected 1–20 attributes at peak {1} PA (from {0} CA). Never writes to memory.", ca, pa), 12, Build.Res("Positive"), FontWeights.SemiBold)
			};
			wrap.Children.Add(banner);
			wrap.Children.Add(grid);
			return Build.Scroll(wrap);
		}
		return Build.Scroll(grid);
	}

	private UIElement Personal()
	{
		var grid = new Grid();
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 340 });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star), MinWidth = 360 });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star), MinWidth = 360 });
		var personalRows = Build.Rows(Named("First Name", "Last Name", "Common Name", "Full Name", "Unique ID", "Date of Birth", "City of Birth", "Height"));
		personalRows.Children.Insert(6, NationPickerRow());
		AddColumn(grid, 0,
			Build.Card(Build.T("Kişisel bilgiler", "Personal details"), personalRows),
			Build.Card(Build.T("🌍 İkinci Uyruklar", "🌍 Second Nationalities"), SecondNationsPanel()),
			Build.Card(Build.T("Konuştuğu Diller (1-10)", "Spoken Languages (1-10)"), LanguagesPanel()));
		AddColumn(grid, 1,
			Build.Card(Build.T("Milli takım", "International"), Build.Rows(Group("International"))),
			Build.Card(Build.T("İtibar (0-10000)", "Reputation (0-10000)"), Build.Rows(Named("Current Reputation", "Home Reputation", "World Reputation"))));
		AddColumn(grid, 2,
			Build.Card(Build.T("Tercih Ettiği Hareketler", "Player Traits"), TraitsPanel()),
			Build.Card(Build.T("⭐ Favori Kulüpler & Kişiler", "⭐ Favoured Clubs & Personnel"), PlayerRelationsPanel()));
		return Build.Scroll(grid);
	}

	/// <summary>The contract, with a choice above it when the player has another one waiting for his transfer.</summary>
	private UIElement ContractTab()
	{
		var root = new DockPanel();
		var host = new ContentControl { Content = CurrentContract() };
		root.Children.Add(host);
		_ = OfferFutureContract(root, host);
		return root;
	}

	private async Task OfferFutureContract(DockPanel root, ContentControl host)
	{
		Task<FutureContract?> search = Task.Run(() => PendingDeals.Future(_data, Address));
		// Only the first search since the editor started is slow.
		TextBlock wait = Build.Text(Build.T("Gelecek sözleşme aranıyor…", "Looking for a future contract…"), 12, Build.Res("Muted"));
		wait.Margin = new Thickness(16, 12, 12, 0);
		DockPanel.SetDock(wait, Dock.Top);
		if (await Task.WhenAny(search, Task.Delay(400)) != search)
		{
			root.Children.Insert(0, wait);
		}
		FutureContract? found = await search;
		root.Children.Remove(wait);
		if (found is not { } future)
		{
			return;
		}
		var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 12, 12, 0) };
		RadioButton Choice(string text, Func<UIElement> content, bool isChecked = false)
		{
			var b = new RadioButton { Content = text, Style = Build.StyleOf("Segment"), GroupName = "contract" + Address, IsChecked = isChecked };
			b.Checked += (_, _) => { _refreshFuture = null; host.Content = content(); };
			bar.Children.Add(b);
			return b;
		}
		RadioButton current = Choice(Build.T("Şimdiki sözleşme", "Current contract"), CurrentContract, isChecked: true);
		Choice(Build.F("Gelecek sözleşme ({0})", "Future contract ({0})", future.Deal.To), () => ContractToCome(future, () =>
		{
			root.Children.Remove(bar);
			current.IsChecked = true;
		}));
		DockPanel.SetDock(bar, Dock.Top);
		root.Children.Insert(0, bar);
	}

	private Action? _refreshFuture;

	/// <summary>Where to write: the player, or his contract to come, checked again.</summary>
	private ulong Checked(FutureContract? future) => future == null ? Address : PendingDeals.Still(_data, future).Holder;

	private UIElement ContractToCome(FutureContract future, Action gone)
	{
		string lang = Loc.Instance.Language;
		// The contract's type, player and club: Ctrl+Z is refused once the game has put something else there.
		PlannedWrite Check()
		{
			byte[] head = _data.Memory.ReadBytes(PendingDeals.Still(_data, future).Contract, 0x18);
			return new PlannedWrite(future.Contract, head, head, Build.T("Sözleşme", "Contract"), Watch: true);
		}
		var fields = new[] { "Contract Type", "Contract Expires", "Wage", "Loyalty Bonus", "Squad Status" }
			.Select(n => new EditField(_data, future.Holder, _f[n].Original, _f[n].Label) { Check = Check }).ToList();
		var grid = new Grid();
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 360 });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star), MinWidth = 460 });
		var rows = new StackPanel();
		rows.Children.Add(Build.InfoRows(
			(_f["Club"].Label, future.Deal.To),
			(Build.T("Geliş", "Arrival"), !future.Deal.IsSigned ? future.Deal.Stage : future.Deal.Day is { } day ? Dates.Show(day.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture)) : "?")));
		rows.Children.Add(Build.Rows(fields));
		AddColumn(grid, 0, Build.Card(Build.T("Gelecek sözleşme", "Future contract"), rows));
		AddColumn(grid, 1,
			Build.Card(Build.T("Sözleşme Maddeleri ve Bonuslar", "Contract Clauses & Bonuses"), ClausesPanel(future)),
			Build.Card(Build.T("Turnuva bonusları", "Competition bonuses"), CompetitionBonusesPanel(future)));
		_refreshFuture = () =>
		{
			if (PendingDeals.Future(_data, Address) is { } now && now.Contract == future.Contract)
			{
				fields.ForEach(f => f.Refresh());
			}
			else
			{
				gone();
			}
		};
		return Build.Scroll(grid);
	}

	private UIElement CurrentContract()
	{
		var grid = new Grid();
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 360 });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star), MinWidth = 460 });
		AddColumn(grid, 0,
			Build.Card(Build.T("Sözleşme", "Contract"), Build.Rows(Named("Club", "League", "Contract Type", "Contract Signed", "Contract Expires", "Joined Club", "Wage", "Loyalty Bonus", "Squad Number", "Value", "Asking Price"))),
			Build.Card(Build.T("Oynama süresi ve memnuniyet", "Playing time & happiness"), Build.Rows(Named("Squad Status", "Previous Squad Status", "Playing Time Happiness", "Contract Happiness"))),
			Build.Card(Build.T("Mutsuzluk", "Unhappiness"), UnhappinessPanel()));
		AddColumn(grid, 1,
			Build.Card(Build.T("Sözleşme Maddeleri ve Bonuslar", "Contract Clauses & Bonuses"), ClausesPanel()),
			Build.Card(Build.T("Turnuva bonusları", "Competition bonuses"), CompetitionBonusesPanel()));
		return Build.Scroll(grid);
	}

	/// <summary>Runs a write, says what happened, and shows the value the game now holds. A refusal turns the box red.</summary>
	private void Write(string label, TextBox box, Action write, Action refill)
	{
		try
		{
			write();
			_nav.SetStatus(Build.F("✓ {0} · {1} güncellendi. Ctrl+Z geri alır.", "✓ {0} · {1} updated. Ctrl+Z undoes it.", Name, label));
			refill();
		}
		catch (Exception ex)
		{
			_nav.SetStatus(ex.Message);
			box.BorderBrush = Build.Res("Danger");
			box.ToolTip = ex.Message;
		}
	}

	/// <summary>A value that is written when Enter is pressed, or also when the box is left.</summary>
	private TextBox ValueBox(string text, string label, bool readOnly, Action<string> write, Action refill, bool commitOnLeave = false)
	{
		var box = new TextBox { Text = text, Width = 128, Height = 26, FontSize = 12, Padding = new Thickness(6, 1, 6, 1), VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Right, IsReadOnly = readOnly };
		System.Windows.Automation.AutomationProperties.SetName(box, label);
		string last = text;
		void Commit()
		{
			if (readOnly || box.Text == last) return;
			last = box.Text; // a refused text is not tried again until it changes
			Write(label, box, () => write(box.Text), refill);
		}
		box.KeyDown += (_, e) =>
		{
			if (e.Key == System.Windows.Input.Key.Enter) Commit();
		};
		if (commitOnLeave)
		{
			box.LostKeyboardFocus += (_, _) => Commit();
		}
		return box;
	}

	private Action? _refreshCompetitionBonuses;

	private UIElement CompetitionBonusesPanel(FutureContract? future = null)
	{
		ulong holder = future?.Holder ?? Address;
		var host = new ContentControl();
		IReadOnlyList<CompetitionBonus> shown = Array.Empty<CompetitionBonus>();
		void Fill()
		{
			shown = ContractClauses.CompetitionBonuses(_data, holder);
			var stack = new StackPanel { Margin = new Thickness(12, 0, 12, 10) };
			if (shown.Count == 0)
			{
				stack.Children.Add(Build.Text(Build.T("Bu sözleşmede turnuva bonusu yok.", "No competition bonus in this contract."), 12.5, Build.Res("Muted")));
			}
			foreach (CompetitionBonus bonus in shown)
			{
				var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
				TextBox box = ValueBox(Money.Format(bonus.AmountGbp, false), bonus.Competition, AppSettings.Current.ReadOnlyMode, text => ContractClauses.UpdateCompetitionBonus(_data, Checked(future), bonus, text, Name), Fill);
				DockPanel.SetDock(box, Dock.Right);
				row.Children.Add(box);
				TextBlock label = Build.Text(bonus.Competition, 12.5, Build.Res("Muted"));
				label.TextWrapping = TextWrapping.Wrap;
				label.VerticalAlignment = VerticalAlignment.Center;
				row.Children.Add(label);
				stack.Children.Add(row);
			}
			host.Content = stack;
		}
		Fill();
		_refreshCompetitionBonuses = () =>
		{
			if (shown.Count > 0 && !ContractClauses.CompetitionBonuses(_data, holder).SequenceEqual(shown))
			{
				Fill();
			}
		};
		return host;
	}

	private UIElement NationPickerRow()
	{
		var grid = new Grid { Margin = new Thickness(6, 0, 6, 0), Height = AppSettings.Current.Compact ? 25 : 30 };
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		var label = Build.Text(Build.T("Uyruk", "Nation"), 13, Build.Res("Muted"));
		label.Margin = new Thickness(8, 0, 8, 0);
		grid.Children.Add(label);

		ulong curAddr = PlayerIdentity.ReadPrimaryNation(_data.Memory, Address);
		var allNations = _data.Nations.OrderBy(n => n.Name).ToList();
		var combo = new ComboBox
		{
			Width = 180,
			Height = 26,
			FontSize = 12.5,
			IsEditable = true,
			IsTextSearchEnabled = true,
			StaysOpenOnEdit = true,
			IsEnabled = !AppSettings.Current.ReadOnlyMode && allNations.Count > 0,
			ItemsSource = allNations,
			DisplayMemberPath = nameof(NationRow.Name),
			SelectedValuePath = nameof(NationRow.Address),
			SelectedValue = curAddr,
			ToolTip = Build.T("Ülke adı yazarak ara veya listeden seç (Ctrl+Z geri alır)", "Type to search or pick a nation (Ctrl+Z undoes)")
		};
		combo.SelectionChanged += (_, _) =>
		{
			if (combo.SelectedItem is NationRow nr && nr.Address != PlayerIdentity.ReadPrimaryNation(_data.Memory, Address))
			{
				string oldName = _f["Nation"].Value;
				try
				{
					PlayerIdentity.SetPrimaryNation(_data, Address, nr.Address, oldName, nr.Name, Name);
					_f["Nation"].Refresh();
					RebuildHeader();
					_nav.SetStatus(Build.F("✓ {0} uyruğu {1} olarak değiştirildi. Ctrl+Z geri alır.", "✓ {0}'s nation changed to {1}. Ctrl+Z undoes it.", Name, nr.Name));
				}
				catch (Exception ex)
				{
					_nav.SetStatus(ex.Message);
				}
			}
		};
		Grid.SetColumn(combo, 1);
		grid.Children.Add(combo);
		return grid;
	}

	private UIElement SecondNationsPanel()
	{
		var host = new ContentControl();
		void Fill()
		{
			var stack = new StackPanel { Margin = new Thickness(12, 2, 12, 10) };
			var sec = PlayerIdentity.ReadRelations(_data, Address).Where(r => r.IsSecondNation).ToList();
			if (sec.Count == 0)
			{
				stack.Children.Add(Build.Text(Build.T("Kayıtlı ikinci uyruk yok.", "No second nationalities recorded."), 12, Build.Res("Muted")));
			}
			bool canWrite = !AppSettings.Current.ReadOnlyMode;
			foreach (PlayerRelation rel in sec)
			{
				PlayerRelation current = rel;
				var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
				var del = new Button { Content = "✕", Style = Build.StyleOf("GhostButton"), Padding = new Thickness(6, 1, 6, 1), FontSize = 11, IsEnabled = canWrite, ToolTip = Build.T("İkinci uyruğu sil (Ctrl+Z geri alır)", "Remove second nationality (Ctrl+Z undoes)") };
				del.Click += (_, _) =>
				{
					PlayerIdentity.RemoveRelation(_data, Address, current.Index, current.TargetName, Name);
					_nav.SetStatus(Build.F("✓ {0}: {1} ikinci uyruğu silindi. Ctrl+Z geri alır.", "✓ {0}: removed {1}. Ctrl+Z undoes it.", Name, current.TargetName));
					Fill();
				};
				DockPanel.SetDock(del, Dock.Right);
				row.Children.Add(del);
				row.Children.Add(Build.Text("🌍 " + current.TargetName, 12.5, Build.Res("Text"), FontWeights.SemiBold));
				stack.Children.Add(row);
			}
			if (canWrite && _data.Nations.Count > 0)
			{
				var addRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
				var picker = new ComboBox
				{
					Height = 26,
					FontSize = 12,
					IsEditable = true,
					IsTextSearchEnabled = true,
					ItemsSource = _data.Nations.OrderBy(n => n.Name).ToList(),
					DisplayMemberPath = nameof(NationRow.Name),
					SelectedValuePath = nameof(NationRow.Address),
					Margin = new Thickness(0, 0, 6, 0)
				};
				var addBtn = new Button { Content = Build.T("+ Uyruk Ekle", "+ Add Nation"), Height = 26, Padding = new Thickness(10, 2, 10, 2), FontSize = 11.5 };
				addBtn.Click += (_, _) =>
				{
					if (picker.SelectedItem is not NationRow nr) return;
					try
					{
						PlayerIdentity.AddSecondNation(_data, Address, nr.Address, nr.Name, Name);
						_nav.SetStatus(Build.F("✓ {1} için {0} ikinci uyruk eklendi. Ctrl+Z geri alır.", "✓ Added {0} as second nationality for {1}. Ctrl+Z undoes it.", nr.Name, Name));
						Fill();
					}
					catch (Exception ex) { _nav.SetStatus(ex.Message); }
				};
				DockPanel.SetDock(addBtn, Dock.Right);
				addRow.Children.Add(addBtn);
				addRow.Children.Add(picker);
				stack.Children.Add(addRow);
			}
			host.Content = stack;
		}
		Fill();
		return host;
	}

	private UIElement PlayerRelationsPanel()
	{
		var host = new ContentControl();
		void Fill()
		{
			var stack = new StackPanel { Margin = new Thickness(12, 2, 12, 10) };
			var rels = PlayerIdentity.ReadRelations(_data, Address).Where(r => !r.IsSecondNation).ToList();
			if (rels.Count == 0)
			{
				stack.Children.Add(Build.Text(Build.T("Kayıtlı favori kulüp veya kişi yok.", "No favoured clubs or personnel recorded."), 12, Build.Res("Muted")));
			}
			bool canWrite = !AppSettings.Current.ReadOnlyMode;
			foreach (PlayerRelation rel in rels)
			{
				PlayerRelation current = rel;
				var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
				var del = new Button { Content = "✕", Style = Build.StyleOf("GhostButton"), Padding = new Thickness(6, 1, 6, 1), FontSize = 11, Margin = new Thickness(6, 0, 0, 0), IsEnabled = canWrite };
				del.Click += (_, _) =>
				{
					PlayerIdentity.RemoveRelation(_data, Address, current.Index, current.TargetName, Name);
					_nav.SetStatus(Build.F("✓ {0}: {1} ilişkisi silindi. Ctrl+Z geri alır.", "✓ {0}: removed relation with {1}. Ctrl+Z undoes it.", Name, current.TargetName));
					Fill();
				};
				var strBox = new TextBox { Text = current.Strength.ToString(), Width = 50, Height = 26, FontSize = 12, Padding = new Thickness(4, 0, 4, 0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, IsReadOnly = !canWrite };
				strBox.KeyDown += (_, e) =>
				{
					if (e.Key == System.Windows.Input.Key.Enter && byte.TryParse(strBox.Text.Trim(), out byte v))
					{
						PlayerIdentity.SetRelationStrength(_data, current, v, Name);
						_nav.SetStatus(Build.F("✓ {0} · {1} gücü {2} yapıldı.", "✓ {0} · {1} strength set to {2}.", Name, current.TargetName, Math.Clamp(v, (byte)1, (byte)100)));
						Fill();
					}
				};
				DockPanel.SetDock(del, Dock.Right);
				DockPanel.SetDock(strBox, Dock.Right);
				row.Children.Add(del);
				row.Children.Add(strBox);
				row.Children.Add(Build.Text($"{current.Badge} · {current.TargetName}", 12, Build.Res("Text")));
				stack.Children.Add(row);
			}
			if (canWrite && _data.Clubs.Count > 0)
			{
				var addRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
				var clubPick = new ComboBox
				{
					Height = 26,
					FontSize = 11.5,
					IsEditable = true,
					IsTextSearchEnabled = true,
					ItemsSource = _data.Clubs.Where(c => c.SquadSize > 0).OrderBy(c => c.Name).ToList(),
					DisplayMemberPath = nameof(ClubRow.Name),
					SelectedValuePath = nameof(ClubRow.Address),
					Margin = new Thickness(0, 0, 6, 0)
				};
				var addBtn = new Button { Content = Build.T("+ Favori Kulüp", "+ Fav Club"), Height = 26, Padding = new Thickness(9, 2, 9, 2), FontSize = 11.5 };
				addBtn.Click += (_, _) =>
				{
					if (clubPick.SelectedItem is not ClubRow cr) return;
					try
					{
						PlayerIdentity.AddFavClub(_data, Address, cr.Address, cr.Name, 100, Name);
						_nav.SetStatus(Build.F("✓ {1} için {0} favori kulüp eklendi. Ctrl+Z geri alır.", "✓ Added {0} as favoured club for {1}. Ctrl+Z undoes it.", cr.Name, Name));
						Fill();
					}
					catch (Exception ex) { _nav.SetStatus(ex.Message); }
				};
				DockPanel.SetDock(addBtn, Dock.Right);
				addRow.Children.Add(addBtn);
				addRow.Children.Add(clubPick);
				stack.Children.Add(addRow);
			}
			host.Content = stack;
		}
		Fill();
		return host;
	}

	private UIElement LanguagesPanel()
	{
		var host = new ContentControl();
		void Fill()
		{
			var stack = new StackPanel { Margin = new Thickness(12, 2, 12, 10) };
			var langs = PlayerIdentity.ReadLanguages(_data.Memory, Address);
			if (langs.Count == 0)
			{
				stack.Children.Add(Build.Text(Build.T("Kayıtlı ekstra dil yok (ana dili uyruğundan gelir).", "No extra languages recorded (native language comes from nation)."), 12, Build.Res("Muted")));
			}
			bool canWrite = !AppSettings.Current.ReadOnlyMode;
			foreach (SpokenLanguage lang in langs)
			{
				SpokenLanguage current = lang;
				var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
				var del = new Button { Content = "✕", Style = Build.StyleOf("GhostButton"), Padding = new Thickness(6, 1, 6, 1), FontSize = 11, Margin = new Thickness(6, 0, 0, 0), IsEnabled = canWrite, ToolTip = Build.T("Dili sil (Ctrl+Z geri alır)", "Remove language (Ctrl+Z undoes)") };
				del.Click += (_, _) =>
				{
					PlayerIdentity.RemoveLanguage(_data, Address, current.Index, current.Name, Name);
					_nav.SetStatus(Build.F("✓ {0}: {1} dili silindi. Ctrl+Z geri alır.", "✓ {0}: removed {1}. Ctrl+Z undoes it.", Name, current.Name));
					Fill();
				};
				var fluencyBox = new ComboBox
				{
					Width = 110,
					Height = 25,
					FontSize = 11.5,
					IsEnabled = canWrite,
					ItemsSource = Enumerable.Range(1, 10).Select(v => new KeyValuePair<int, string>(v, v == 10 ? Build.T("10 (Akıcı)", "10 (Fluent)") : v >= 7 ? Build.F("{0} (İyi)", "{0} (Good)", v) : Build.F("{0} (Temel)", "{0} (Basic)", v))).ToList(),
					DisplayMemberPath = "Value",
					SelectedValuePath = "Key",
					SelectedValue = current.Fluency
				};
				fluencyBox.SelectionChanged += (_, _) =>
				{
					if (fluencyBox.SelectedValue is int v && v != current.Fluency)
					{
						PlayerIdentity.SetFluency(_data, current, v, Name);
						_nav.SetStatus(Build.F("✓ {0} · {1} akıcılığı {2}/10 yapıldı. Ctrl+Z geri alır.", "✓ {0} · {1} fluency set to {2}/10. Ctrl+Z undoes it.", Name, current.Name, v));
						Fill();
					}
				};
				DockPanel.SetDock(del, Dock.Right);
				DockPanel.SetDock(fluencyBox, Dock.Right);
				row.Children.Add(del);
				row.Children.Add(fluencyBox);
				row.Children.Add(Build.Text(current.Name, 12.5, Build.Res("Text")));
				stack.Children.Add(row);
			}
			host.Content = stack;
		}
		Fill();
		return host;
	}

	private UIElement TraitsPanel()
	{
		var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(12, 4, 12, 10) };
		ulong mask = PlayerTraits.ReadMask(_data.Memory, Address);
		bool canWrite = !AppSettings.Current.ReadOnlyMode;
		foreach (var (bit, tr, en) in PlayerTraits.All)
		{
			int b = bit;
			string label = Build.T(tr, en);
			var cb = new CheckBox
			{
				Content = label,
				ToolTip = label,
				Style = Build.StyleOf("FilterChip"),
				IsChecked = (mask & (1UL << b)) != 0,
				IsEnabled = canWrite,
				HorizontalAlignment = HorizontalAlignment.Stretch,
				HorizontalContentAlignment = HorizontalAlignment.Left,
				Margin = new Thickness(3)
			};
			cb.Click += (_, _) =>
			{
				try
				{
					PlayerTraits.Toggle(_data, Address, b, label, Name);
					_nav.SetStatus(Build.F("✓ {0} · {1} güncellendi. Ctrl+Z geri alır.", "✓ {0} · {1} updated. Ctrl+Z undoes it.", Name, label));
				}
				catch (Exception ex)
				{
					_nav.SetStatus(ex.Message);
				}
			};
			grid.Children.Add(cb);
		}
		return grid;
	}

	private UIElement ClausesPanel(FutureContract? future = null)
	{
		ulong holder = future?.Holder ?? Address;
		var host = new ContentControl();
		IReadOnlyList<ContractClause> shown = Array.Empty<ContractClause>();
		DateTime? start = null;
		// These two write by place: the clause must still be there.
		ulong Unchanged(ContractClause clause) => ContractClauses.Read(_data.Memory, Checked(future)).Contains(clause) ? holder
			: throw new InvalidOperationException(Build.T("Bu madde bu arada değişti; hiçbir şey yazılmadı.", "This clause has changed in the meantime; nothing was written."));
		void Fill()
		{
			var stack = new StackPanel { Margin = new Thickness(12, 0, 12, 10) };
			var clauses = shown = ContractClauses.Read(_data.Memory, holder);
			start = ContractClauses.Start(_data.Memory, holder);
			if (clauses.Count == 0)
			{
				stack.Children.Add(Build.Text(Build.T("Aktif sözleşme maddesi veya bonus yok.", "No active contract clauses or bonuses."), 12.5, Build.Res("Muted")));
			}
			bool canWrite = !AppSettings.Current.ReadOnlyMode;
			// What to add, chosen under the list: "Replace" puts it in the place of a clause.
			var typeBox = new ComboBox
			{
				Height = 26,
				FontSize = 11.5,
				ItemsSource = ContractClauses.Presets.Select(p => new KeyValuePair<byte, string>(p.TypeId, Build.T(p.Tr, p.En))).ToList(),
				DisplayMemberPath = "Value",
				SelectedValuePath = "Key",
				SelectedIndex = 0,
				Margin = new Thickness(0, 0, 6, 0)
			};
			var valBox = new TextBox
			{
				Width = 92,
				Height = 26,
				FontSize = 12,
				Padding = new Thickness(6, 1, 6, 1),
				VerticalContentAlignment = VerticalAlignment.Center,
				HorizontalContentAlignment = HorizontalAlignment.Right,
				Margin = new Thickness(0, 0, 6, 0),
				ToolTip = Build.F("Tutar ({0}) veya yüzde (örn. 15)", "Amount ({0}) or percent (e.g. 15)", Money.Current.Code)
			};
			bool? group = null;
			foreach (ContractClause clause in clauses.OrderBy(c => c.IsBonus ? 0 : 1))
			{
				ContractClause current = clause;
				if (group != current.IsBonus)
				{
					group = current.IsBonus;
					TextBlock title = Build.Text(current.IsBonus ? Build.T("Bonuslar", "Bonuses") : Build.T("Maddeler", "Clauses"), 12.5, Build.Res("Accent"), FontWeights.SemiBold);
					title.Margin = new Thickness(0, stack.Children.Count == 0 ? 0 : 10, 0, 2);
					stack.Children.Add(title);
				}
				var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
				var del = new Button { Content = "✕", Style = Build.StyleOf("GhostButton"), Padding = new Thickness(6, 1, 6, 1), FontSize = 11, Margin = new Thickness(6, 0, 0, 0), IsEnabled = canWrite, ToolTip = Build.T("Maddeyi sil (Ctrl+Z geri alır)", "Remove clause (Ctrl+Z undoes)") };
				del.Click += (_, _) =>
				{
					try
					{
						ContractClauses.Remove(_data, Unchanged(current), current.Index, Name);
						_nav.SetStatus(Build.F("✓ {0}: \"{1}\" silindi. Ctrl+Z geri alır.", "✓ {0}: removed \"{1}\". Ctrl+Z undoes it.", Name, current.Label));
						Fill();
					}
					catch (Exception ex)
					{
						_nav.SetStatus(ex.Message);
					}
				};
				var replace = new Button { Content = Build.T("Yerine koy", "Replace"), Padding = new Thickness(8, 1, 8, 1), FontSize = 11, Margin = new Thickness(6, 0, 0, 0), IsEnabled = canWrite, ToolTip = Build.T("Bu maddenin yerine aşağıda seçileni koy (Ctrl+Z geri alır)", "Put the clause chosen below in the place of this one (Ctrl+Z undoes)") };
				replace.Click += (_, _) =>
				{
					var preset = ContractClauses.Presets.First(p => p.TypeId == (byte)typeBox.SelectedValue);
					try
					{
						ContractClauses.Replace(_data, Checked(future), current, preset.TypeId, preset.IsMoney, valBox.Text, Name);
						_nav.SetStatus(Build.F("✓ {0}: \"{1}\" yerine \"{2}\" kondu. Ctrl+Z geri alır.", "✓ {0}: \"{1}\" replaced by \"{2}\". Ctrl+Z undoes it.", Name, current.Label, Build.T(preset.Tr, preset.En)));
						Fill();
					}
					catch (Exception ex)
					{
						_nav.SetStatus(ex.Message);
					}
				};
				TextBox box = ValueBox(current.ValueDisplay, current.Label, !canWrite || !current.HasValue, text => { Unchanged(current); ContractClauses.UpdateValue(_data, current, text, Name); }, Fill);
				DockPanel.SetDock(del, Dock.Right);
				DockPanel.SetDock(replace, Dock.Right);
				DockPanel.SetDock(box, Dock.Right);
				row.Children.Add(del);
				row.Children.Add(replace);
				row.Children.Add(box);
				TextBlock label = Build.Text(current.Label, 12.5, Build.Res("Muted"));
				label.TextWrapping = TextWrapping.Wrap;
				label.VerticalAlignment = VerticalAlignment.Center;
				row.Children.Add(label);
				stack.Children.Add(row);
				if (current.IsRelease)
				{
					string expires = Build.T("Bitiş tarihi", "End date");
					string shownDate = current.Expiry(start) is { } day ? Dates.Show(day.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture)) : "—";
					void SetUntil(string text) => ContractClauses.UpdateExpiry(_data, Checked(future), current, Dates.ToGame(text.Trim()) ?? text, Name);
					TextBox until = ValueBox(shownDate, expires, !canWrite, SetUntil, Fill, commitOnLeave: true);
					until.Width = 104;
					until.ToolTip = Build.T("GG.AA.YYYY; boş = süresiz", "DD.MM.YYYY; empty = never ends");
					Button calendar = Build.CalendarButton(() => current.Expiry(start) ?? _data.GameDate, text => Write(expires, until, () => SetUntil(text), Fill), Build.T("Süresiz", "Never ends"));
					calendar.IsEnabled = canWrite;
					var untilRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 0, 5) };
					TextBlock untilLabel = Build.Text(expires, 12, Build.Res("Faint"));
					untilLabel.Margin = new Thickness(0, 0, 8, 0);
					untilLabel.VerticalAlignment = VerticalAlignment.Center;
					untilRow.Children.Add(untilLabel);
					untilRow.Children.Add(until);
					untilRow.Children.Add(calendar);
					stack.Children.Add(untilRow);
				}
			}
			if (canWrite)
			{
				bool hasRoom = ContractClauses.HasRoom(_data.Memory, holder);
				var addRow = new DockPanel { Margin = new Thickness(0, 8, 0, 2) };
				var addBtn = new Button
				{
					Content = Build.T("+ Ekle", "+ Add"),
					Padding = new Thickness(10, 2, 10, 2),
					Height = 26,
					FontSize = 11.5,
					ToolTip = Build.T("Yeni sözleşme maddesi veya bonus ekle (Ctrl+Z geri alır)", "Add a new contract clause or bonus (Ctrl+Z undoes)")
				};
				addBtn.Click += (_, _) =>
				{
					if (typeBox.SelectedValue is not byte tid) return;
					var preset = ContractClauses.Presets.First(p => p.TypeId == tid);
					try
					{
						bool moved = ContractClauses.Add(_data, Checked(future), preset.TypeId, preset.IsMoney, valBox.Text, Name);
						string added = Build.T(preset.Tr, preset.En);
						_nav.SetStatus(moved
							? Build.F("✓ {0} · {1} eklendi. Şimdi oyunu kaydet ve yeniden yükle.", "✓ {0} · {1} added. Now save your game and load it again.", Name, added)
							: Build.F("✓ {0} · {1} eklendi. Ctrl+Z geri alır.", "✓ {0} · {1} added. Ctrl+Z undoes it.", Name, added));
						Fill();
					}
					catch (Exception ex)
					{
						_nav.SetStatus(ex.Message);
					}
				};
				DockPanel.SetDock(addBtn, Dock.Right);
				DockPanel.SetDock(valBox, Dock.Right);
				addRow.Children.Add(addBtn);
				addRow.Children.Add(valBox);
				addRow.Children.Add(typeBox);
				if (!hasRoom)
				{
					TextBlock hint = Build.Text(Build.T("Bu sözleşmede boş yer yok. \"Yerine koy\" risksizdir. \"+ Ekle\" oyunda yer ayırır: ekledikten hemen sonra oyunu kaydet ve yeniden yükle, yoksa oyun çökebilir.", "No free place in this contract. \"Replace\" carries no risk. \"+ Add\" reserves room in the game: right after adding, save your game and load it again, or the game could crash."), 12, Build.Res("Muted"));
					hint.TextWrapping = TextWrapping.Wrap;
					hint.Margin = new Thickness(0, 8, 0, 0);
					stack.Children.Add(hint);
				}
				stack.Children.Add(addRow);
			}
			host.Content = stack;
		}
		Fill();
		_refreshClauses = () =>
		{
			if (!ContractClauses.Read(_data.Memory, holder).SequenceEqual(shown) || ContractClauses.Start(_data.Memory, holder) != start)
			{
				Fill();
			}
		};
		return host;
	}

	private UIElement Positions()
	{
		var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });
		Border pitchCard = Build.Card(Build.T("Saha", "Pitch"), MiniPitch(360));
		pitchCard.VerticalAlignment = VerticalAlignment.Stretch;
		Border ratingsCard = Build.Card(Build.T("Mevki puanları (1-20)", "Position ratings (1-20)"), Build.Rows(Group("Positions")));
		ratingsCard.VerticalAlignment = VerticalAlignment.Stretch;
		Grid.SetColumn(pitchCard, 0);
		Grid.SetColumn(ratingsCard, 1);
		grid.Children.Add(pitchCard);
		grid.Children.Add(ratingsCard);
		return Build.Scroll(grid);
	}

	/// <summary>Real football pitch with penalty boxes, center circle, grass stripes and crisp square position badges.</summary>
	private FrameworkElement MiniPitch(double width)
	{
		double w = width, h = width * 1.32;
		var canvas = PlayerVisuals.CreatePitchCanvas(w, h);

		bool large = width >= 320;
		double bw = large ? 82 : 66, bh = large ? 28 : 24;
		foreach (var (code, x, y) in Pitch)
		{
			EditField f = _f[code];
			var cell = new DockPanel { LastChildFill = true };
			var label = Build.Text(Build.Position(code), large ? 11.5 : 10, Brushes.White, FontWeights.SemiBold);
			label.Margin = new Thickness(6, 0, 2, 0);
			label.TextTrimming = TextTrimming.None;
			var box = new TextBox
			{
				Width = large ? 30 : 26,
				Height = bh - 4,
				FontSize = large ? 12.5 : 11.5,
				FontWeight = FontWeights.Bold,
				HorizontalContentAlignment = HorizontalAlignment.Center,
				VerticalContentAlignment = VerticalAlignment.Center,
				Padding = new Thickness(0),
				Margin = new Thickness(0, 0, 2, 0),
				Background = new SolidColorBrush(Color.FromArgb(0x78, 0, 0, 0)),
				BorderThickness = new Thickness(0)
			};
			FieldBox.SetField(box, f);
			DockPanel.SetDock(box, Dock.Right);
			cell.Children.Add(box);
			cell.Children.Add(label);
			var chip = new Border
			{
				Width = bw,
				Height = bh,
				CornerRadius = new CornerRadius(5),
				Background = PositionBrush(f.Number),
				BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
				BorderThickness = new Thickness(1),
				Child = cell
			};
			f.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(EditField.Value)) chip.Background = PositionBrush(f.Number); };
			Canvas.SetLeft(chip, x * w - bw / 2);
			Canvas.SetTop(chip, y * h - bh / 2);
			canvas.Children.Add(chip);
		}
		return new Border { Padding = new Thickness(10, 4, 10, 12), HorizontalAlignment = HorizontalAlignment.Center, Child = canvas };
	}

	private static Brush PositionBrush(int rating) => new SolidColorBrush(rating switch
	{
		>= 20 => Color.FromArgb(0xE0, 0x2F, 0xA8, 0x5A),
		>= 15 => Color.FromArgb(0xD0, 0x7C, 0xB8, 0x3A),
		>= 12 => Color.FromArgb(0xD0, 0xC9, 0xA2, 0x27),
		>= 9 => Color.FromArgb(0xC0, 0xD0, 0x76, 0x2C),
		>= 2 => Color.FromArgb(0xB0, 0xA8, 0x3E, 0x3E),
		_ => Color.FromArgb(0x50, 0x10, 0x18, 0x24)
	});

	private static void AddColumn(Grid grid, int column, params UIElement[] cards)
	{
		var stack = new StackPanel();
		foreach (UIElement c in cards)
		{
			stack.Children.Add(c);
		}
		Grid.SetColumn(stack, column);
		grid.Children.Add(stack);
	}

		/// <summary>Exports the current player's profile to a JSON file.</summary>
		private void ExportProfile()
		{
			if (AppSettings.Current.ReadOnlyMode)
			{
				_nav.SetStatus(Build.T("Salt okunur mod: dışa aktarılamaz.", "Read-only mode: export not available."));
				return;
			}

			var profile = new PlayerProfile
			{
				Version = 1,
				ExportedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
				PlayerName = Name,
				UniqueId = Uid,
				Fields = new Dictionary<string, string>()
			};

			foreach (var kvp in _f)
			{
				if (kvp.Value.Def.IsWritable && kvp.Value.Def.Concat.Count == 0)
				{
					// Store the raw value as the game sees it (not the display format)
					profile.Fields[kvp.Key] = kvp.Value.Value;
				}
			}

			var options = new JsonSerializerOptions
			{
				WriteIndented = true,
				Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
			};

			var dialog = new SaveFileDialog
			{
				Title = Build.T("Oyuncu Profilini Dışa Aktar", "Export Player Profile"),
				Filter = Build.T("JSON Dosyaları (*.json)|*.json|Tüm Dosyalar (*.*)|*.*", "JSON Files (*.json)|*.json|All Files (*.*)|*.*"),
				FileName = $"{Name.Replace(" ", "_")}_profile.json",
				InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
			};

			if (dialog.ShowDialog(Window.GetWindow(this)) == true)
			{
				try
				{
					string json = JsonSerializer.Serialize(profile, options);
					File.WriteAllText(dialog.FileName, json);
					_nav.SetStatus(Build.F("✓ {0} profili dışa aktarıldı: {1}", "✓ {0}'s profile exported to {1}", Name, dialog.FileName));
				}
				catch (Exception ex)
				{
					_nav.SetStatus(Build.F("Dışa aktarma hatası: {0}", "Export error: {0}", ex.Message));
				}
			}
		}

		/// <summary>Imports a player profile from a JSON file and writes to memory.</summary>
		private void ImportProfile()
		{
			if (AppSettings.Current.ReadOnlyMode)
			{
				_nav.SetStatus(Build.T("Salt okunur mod: içe aktarılamaz.", "Read-only mode: import not available."));
				return;
			}

			var dialog = new OpenFileDialog
			{
				Title = Build.T("Oyuncu Profilini İçe Aktar", "Import Player Profile"),
				Filter = Build.T("JSON Dosyaları (*.json)|*.json|Tüm Dosyalar (*.*)|*.*", "JSON Files (*.json)|*.json|All Files (*.*)|*.*"),
				InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
			};

			if (dialog.ShowDialog(Window.GetWindow(this)) == true)
			{
				try
				{
					string json = File.ReadAllText(dialog.FileName);
					var profile = JsonSerializer.Deserialize<PlayerProfile>(json);

					if (profile == null || profile.Fields == null || profile.Fields.Count == 0)
					{
						_nav.SetStatus(Build.T("Profil dosyası geçersiz veya boş.", "Invalid or empty profile file."));
						return;
					}

					// Verify it's for a compatible player (optional - could match by UID)
					if (profile.UniqueId != 0 && profile.UniqueId != Uid)
					{
						var result = MessageBox.Show(
							Build.F("Bu profil başka bir oyuncuya ait (UID: {0}). Yine de içe aktarılsın mı?", "This profile belongs to another player (UID: {0}). Import anyway?", profile.UniqueId),
							Build.T("Farklı UID", "Different UID"),
							MessageBoxButton.YesNo,
							MessageBoxImage.Warning);
						if (result != MessageBoxResult.Yes)
						{
							return;
						}
					}

					int written = 0;
					var errors = new List<string>();

					using (_data.Session.History.BeginBatch(Build.F("{0}: Profil içe aktarma", "{0}: Import profile", Name)))
					{
						foreach (var kvp in profile.Fields)
						{
							if (_f.TryGetValue(kvp.Key, out EditField? field) && field.Def.IsWritable && field.Def.Concat.Count == 0)
							{
								try
								{
									_data.Session.WriteField(Address, field.Def, kvp.Value, Name);
									written++;
								}
								catch (Exception ex)
								{
									errors.Add($"{kvp.Key}: {ex.Message}");
								}
							}
						}
					}

					RefreshValues();
					RebuildHeader();

					if (errors.Count > 0)
					{
						_nav.SetStatus(Build.F("✓ {0} alan içe aktarıldı, {1} hata. Ayrıntılar geçmişte.", "✓ {0} fields imported, {1} errors. See history for details.", written, errors.Count));
					}
					else
					{
						_nav.SetStatus(Build.F("✓ Profil içe aktarıldı: {0} alan güncellendi. Ctrl+Z geri alır.", "✓ Profile imported: {0} fields updated. Ctrl+Z to undo.", written));
					}
				}
				catch (JsonException ex)
				{
					_nav.SetStatus(Build.F("Geçersiz JSON dosyası: {0}", "Invalid JSON file: {0}", ex.Message));
				}
				catch (Exception ex)
				{
					_nav.SetStatus(Build.F("İçe aktarma hatası: {0}", "Import error: {0}", ex.Message));
				}
			}
		}

/// <summary>Computes FM personality name from 8 hidden attributes (1-20 scale).</summary>
	private string ComputePersonalityName()
	{
		int Pro = _f.TryGetValue("Professionalism", out var fPro) ? fPro.Number : 10;
		int Det = _f.TryGetValue("Determination", out var fDet) ? fDet.Number : 10;
		int Spo = _f.TryGetValue("Sportsmanship", out var fSpo) ? fSpo.Number : 10;
		int Tem = _f.TryGetValue("Temperament", out var fTem) ? fTem.Number : 10;
		int Con = _f.TryGetValue("Controversy", out var fCon) ? fCon.Number : 10;
		int Loy = _f.TryGetValue("Loyalty", out var fLoy) ? fLoy.Number : 10;
		int Amb = _f.TryGetValue("Ambition", out var fAmb) ? fAmb.Number : 10;
		int Pre = _f.TryGetValue("Pressure", out var fPre) ? fPre.Number : 10;

		// FM personality logic (simplified from game research)
		if (Pro >= 17 && Det >= 17 && Amb >= 15) return Build.T("Model Professional", "Model Professional");
		if (Pro >= 15 && Det >= 15 && Amb >= 17) return Build.T("Perfectionist", "Perfectionist");
		if (Pro >= 17 && Det >= 15 && Amb >= 13) return Build.T("Model Citizen", "Model Citizen");
		if (Pro >= 15 && Det >= 17) return Build.T("Resolute", "Resolute");
		if (Pro >= 17 && Det >= 13) return Build.T("Driven", "Driven");
		if (Pro >= 15 && Det >= 13 && Amb >= 15) return Build.T("Ambitious", "Ambitious");
		if (Pro >= 13 && Det >= 15 && Amb >= 13) return Build.T("Professional", "Professional");
		if (Pro >= 13 && Det >= 13 && Amb >= 13) return Build.T("Fairly Professional", "Fairly Professional");
		if (Pro >= 11 && Det >= 11) return Build.T("Spirited", "Spirited");
		if (Pro <= 8 || Det <= 8) return Build.T("Unambitious", "Unambitious");
		if (Tem >= 15 && Con >= 15) return Build.T("Volatile", "Volatile");
		if (Spo <= 8 && Tem >= 13) return Build.T("Unsporting", "Unsporting");
		if (Loy <= 8 && Amb >= 15) return Build.T("Mercenary", "Mercenary");
		if (Pre <= 8 && Det <= 10) return Build.T("Low Pressure", "Low Pressure");
		if (Pro >= 13 && Det >= 11) return Build.T("Fairly Professional", "Fairly Professional");
		return Build.T("Balanced", "Balanced");
	}
}

/// <summary>Serializable player profile for import/export.</summary>
internal sealed class PlayerProfile
{
	[JsonPropertyName("version")]
	public int Version { get; set; }

	[JsonPropertyName("exportedAt")]
	public string ExportedAt { get; set; } = "";

	[JsonPropertyName("playerName")]
	public string PlayerName { get; set; } = "";

	[JsonPropertyName("uniqueId")]
	public uint UniqueId { get; set; }

	[JsonPropertyName("fields")]
	public Dictionary<string, string> Fields { get; set; } = new();
}
