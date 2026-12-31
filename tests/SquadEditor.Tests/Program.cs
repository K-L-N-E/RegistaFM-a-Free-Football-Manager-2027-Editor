using System.IO;
using System.Globalization;
using SquadEditor.App;
using SquadEditor.App.Ui;
using SquadEditor.Core.Editing;
using SquadEditor.Core.Layout;
using SquadEditor.Core.Memory;
using SquadEditor.Tests;

// Checks the editor on a made-up save, without the game: dotnet run --project tests/SquadEditor.Tests
Loc.Instance.SetLanguage("en"); // the refusals are recognised by their English text
AppSettings.Current.ReadOnlySetting = false; // for this run only: the settings are never saved here
int passed = 0, failed = 0;

void Test(string name, Action<FakeGame> body)
{
	try
	{
		body(new FakeGame());
		passed++;
		Console.WriteLine("  OK    " + name);
	}
	catch (Exception ex)
	{
		failed++;
		Console.WriteLine($"  RATÉ  {name}\n        {ex.Message.ReplaceLineEndings(" ")}");
	}
}

void Same<T>(T expected, T found, string what)
{
	if (!EqualityComparer<T>.Default.Equals(expected, found))
	{
		throw new Exception($"{what} : attendu « {expected} », trouvé « {found} »");
	}
}

void Refused(FakeGame g, string reason, Action action)
{
	byte[] before = g.Memory.Snapshot();
	try
	{
		action();
	}
	catch (Exception ex) when (ex is InvalidOperationException or FormatException)
	{
		Same(true, ex.Message.Contains(reason), $"raison du refus ({ex.Message})");
		Same(true, before.AsSpan().SequenceEqual(g.Memory.Snapshot()), "rien d'écrit après un refus");
		return;
	}
	throw new Exception("aurait dû être refusé : " + reason);
}

// Writes a plan, checks the result, then checks that one Ctrl+Z puts every byte back.
void Do(FakeGame g, Action write, Action check)
{
	byte[] before = g.Memory.Snapshot();
	write();
	check();
	g.Memory.CheckGuards();
	g.Contracts.CheckedFree();
	g.Loans.CheckedFree();
	g.Records.CheckedFree();
	g.Data.Session.History.UndoLast(g.Memory);
	Same(0, g.Data.Session.History.Entries.Count, "historique après Ctrl+Z");
	Same(true, before.AsSpan().SequenceEqual(g.Memory.Snapshot()), "tout revient comme avant après Ctrl+Z");
}

void Apply(FakeGame g, MovePlan plan) => GameWrite.Apply(g.Data, plan.Summary, plan.Writes);
MovePlan Move(FakeGame g, string player, string club, long fee = 0) => Transfers.Plan(g.Data, g.Players[player], club == "" ? 0 : g.Clubs[club], fee);
MovePlan Lend(FakeGame g, string player, string club, DateTime? until = null, int share = 60, long option = 0) =>
	Transfers.PlanLoan(g.Data, g.Players[player], g.Clubs[club], until ?? new DateTime(2028, 6, 30), share, option);
DateTime Day(FakeGame g, ulong at) => new DateTime(g.Memory.Read<ushort>(at + 2), 1, 1).AddDays((g.Memory.Read<ushort>(at) & 0x1FF) - 1);

Console.WriteLine("Lecture de la partie");
Test("joueurs, clubs, contrats et date du jeu", g =>
{
	Same(13, g.Data.Players.Count, "joueurs");
	Same(4, g.Data.Clubs.Count, "clubs");
	Same(FakeGame.Today, g.Data.GameDate, "date du jeu");
	PlayerRow eli = g.Row("Eli");
	Same("Eli Test, Alpha, 124/154, 10004, 30.06.2030, 27", $"{eli.Name}, {eli.Club}, {eli.CA}/{eli.PA}, {eli.Wage}, {eli.ContractEnd}, {eli.Age}", "fiche d'Eli");
	Same(0UL, g.Row("Max").ClubAddress, "club de Max, joueur libre");
	Same("Ada Ben Cal Dan Leo | Cal Eli | Fay Gus Hal | Ian Jon Leo | Kim", g.AllLists(), "listes de départ");
});

Console.WriteLine("Champs modifiables");
foreach (string entity in new[] { "Player", "Club" })
{
	Test($"chaque champ ({entity}) : écrire, relire, refuser hors limites, annuler", g =>
	{
		ulong target = entity == "Player" ? g.Players["Ada"] : g.Clubs["Alpha"];
		int count = 0;
		foreach (FieldDef f in g.Data.Layout.GetEntity(entity).Fields.Where(f => f.IsWritable && !f.IsString))
		{
			// Parts of the save the tests do not otherwise need are made empty.
			ulong at = target;
			foreach (long offset in f.Path.SkipLast(1))
			{
				ulong next = g.Memory.ReadPointer(at + (ulong)offset);
				if (next == 0)
				{
					g.Memory.Put(at + (ulong)offset, next = g.Memory.Alloc(0x200));
				}
				at = next;
			}
			string old = g.Data.Session.ReadField(target, f);
			string value = f.Type == FieldType.DayYear ? "15.03.2029"
				: (f.Options.Count > 0 ? f.Options.Keys.AsEnumerable() : new[] { f.Max ?? 1, f.Min ?? 2 }.Select(v => v.ToString(CultureInfo.InvariantCulture))).First(v => v != old);
			Do(g, () => g.Data.Session.WriteField(target, f, value, "essai"), () => Same(value, g.Data.Session.ReadField(target, f), f.Name));
			if (f.Max is { } max && f.Options.Count == 0)
			{
				Refused(g, "must be within", () => g.Data.Session.WriteField(target, f, (max + 1).ToString(CultureInfo.InvariantCulture)));
			}
			count++;
		}
		Same(true, count > 20, "nombre de champs essayés");
	});
}
Test("une date garde les réglages cachés à côté d'elle", g =>
{
	ulong at = g.Contract("Ada") + 0x48;
	g.Memory.Put(at, (ushort)(181 | 0x8200));
	g.Data.Session.WriteField(g.Players["Ada"], g.Data.Field(g.Data.PlayerDef, "Contract Expires"), "31.12.2028");
	Same((ushort)(366 | 0x8200), g.Memory.Read<ushort>(at), "jour et réglages");
});

Console.WriteLine("Ctrl+Z");
Test("annule dans l'ordre, une action entière à la fois", g =>
{
	EditHistory h = g.Data.Session.History;
	ulong at = g.Memory.Alloc(16);
	var info = new EditInfo("essai", "", "", "");
	h.Apply(g.Memory, at, new byte[] { 1 }, info);
	using (h.BeginBatch("groupe"))
	{
		h.Apply(g.Memory, at, new byte[] { 2 }, info);
		h.Apply(g.Memory, at + 1, new byte[] { 3 }, info);
	}
	Same(2, h.Batches.Count, "actions");
	int first = h.Batches[0].Id;
	Refused(g, "newer change", () => h.UndoBatch(g.Memory, first));
	h.UndoLast(g.Memory);
	Same("1 0", $"{g.Memory.Read<byte>(at)} {g.Memory.Read<byte>(at + 1)}", "après le premier Ctrl+Z");
	h.UndoLast(g.Memory);
	Same((byte)0, g.Memory.Read<byte>(at), "après le second Ctrl+Z");
	Same(true, h.UndoLast(g.Memory) == null, "plus rien à annuler");
});
Test("refuse d'annuler un transfert si le jeu a changé la liste depuis", g =>
{
	Apply(g, Move(g, "Dan", "Gamma"));
	g.Memory.Put(g.Teams["Gamma"] + 0x40, g.Memory.ReadPointer(g.Teams["Gamma"] + 0x40) - 8);
	Refused(g, "changed this data", () => g.Data.Session.History.UndoLast(g.Memory));
	Same(0, g.Data.Session.History.Entries.Count, "action retirée de l'historique");
});

Console.WriteLine("Sécurités d'écriture");
Test("un plan dépassé par le jeu n'écrit rien", g =>
{
	MovePlan plan = Move(g, "Dan", "Gamma");
	g.Memory.Put(g.Contract("Dan") + 0x5D, (byte)77);
	Refused(g, "in the meantime", () => Apply(g, plan));
});
Test("le mode lecture seule bloque tout", g =>
{
	MovePlan plan = Move(g, "Dan", "Gamma");
	AppSettings.Current.ReadOnlySetting = true;
	try
	{
		Refused(g, "Read-only", () => Apply(g, plan));
	}
	finally
	{
		AppSettings.Current.ReadOnlySetting = false;
	}
});

Console.WriteLine("Transferts");
Test("vers un club qui a de la place : contrat, numéro, date et argent", g => Do(g, () => Apply(g, Move(g, "Dan", "Gamma", 10_000_000)), () =>
{
	Same("Ada Ben Cal Leo | Cal Eli | Fay Gus Hal | Ian Jon Leo Dan | Kim", g.AllLists(), "listes");
	ulong c = g.Contract("Dan"), gamma = g.Teams["Gamma"];
	Same((gamma, gamma, gamma), (g.Memory.ReadPointer(g.Players["Dan"] + 0x130), g.Memory.ReadPointer(c + 0x10), g.Memory.ReadPointer(c + 0x18)), "équipe du joueur et du contrat");
	Same((10003, FakeGame.ContractEnds, FakeGame.Today), (g.Memory.Read<int>(c + 0x20), Day(g, c + 0x48), Day(g, c + 0x4C)), "salaire, fin et arrivée");
	Same((0xFF, 0), (g.Memory.Read<byte>(c + 0x5D), g.Memory.Read<byte>(c + 0x57)), "numéro et liste des transferts");
	(int, int, int, int) Money(string club)
	{
		ulong f = g.Memory.ReadPointer(g.Clubs[club] + 0x150);
		return (g.Memory.Read<int>(f + 0x0C), g.Memory.Read<int>(f + 0x7C4), g.Memory.Read<int>(f + 0x7C8), g.Memory.Read<int>(f + 0x7D4));
	}
	Same((40_000_000, 20_000_000, 20_000_000, 20_000_000), Money("Gamma"), "argent de l'acheteur");
	Same((60_000_000, 35_000_000, 35_000_000, 35_000_000), Money("Alpha"), "argent du vendeur");
	g.Data.PlayerMoved(g.Players["Dan"], g.Clubs["Gamma"], gamma);
	Same("Gamma", g.Row("Dan").Club, "club affiché");
}));
Test("vers un club plein : personne n'est libéré", g => Do(g, () => Apply(g, Move(g, "Dan", "Beta")), () =>
	Same("Ada Ben Cal Leo | Cal Eli | Fay Gus Hal Dan | Ian Jon Leo | Kim", g.AllLists(), "listes")));
Test("vers un club plein, depuis l'équipe qui aurait prêté sa place", g => Do(g, () => Apply(g, Move(g, "Eli", "Beta")), () =>
	Same("Ada Ben Cal Dan Leo | Cal | Fay Gus Hal Eli | Ian Jon Leo | Kim", g.AllLists(), "listes")));
Test("un joueur présent dans deux équipes quitte les deux", g => Do(g, () => Apply(g, Move(g, "Cal", "Gamma")), () =>
	Same("Ada Ben Dan Leo | Eli | Fay Gus Hal | Ian Jon Leo Cal | Kim", g.AllLists(), "listes")));
Test("le capitaine rend le brassard et quitte les feuilles de match de son club", g => Do(g, () => Apply(g, Move(g, "Ada", "Gamma")), () =>
{
	Same((0UL, g.Block("Ben")), (g.Memory.ReadPointer(g.Teams["Alpha"] + 0x88), g.Memory.ReadPointer(g.Teams["Alpha"] + 0x90)), "capitaine et vice-capitaine");
	Same((0xFFFFFFFF, 5001u), (g.Memory.Read<uint>(g.AlphaSelection + 0x28), g.Memory.Read<uint>(g.AlphaSelection + 0x2C)), "feuille d'Alpha");
	Same(5000u, g.Memory.Read<uint>(g.BetaSelection + 0x28), "feuille de Beta, pas touchée");
}));
Test("libérer un joueur", g => Do(g, () => Apply(g, Move(g, "Dan", "")), () =>
{
	Same("Ada Ben Cal Leo | Cal Eli | Fay Gus Hal | Ian Jon Leo | Kim", g.AllLists(), "listes");
	Same((0UL, 0UL), (g.Memory.ReadPointer(g.Players["Dan"] + 0x130), g.Contract("Dan")), "équipe et contrat");
}));
Test("signer un joueur libre dans un club plein", g =>
{
	uint free = g.Contracts.CheckedFree();
	Do(g, () => Apply(g, Move(g, "Max", "Beta")), () =>
	{
		Same("Ada Ben Cal Dan Leo | Cal Eli | Fay Gus Hal Max | Ian Jon Leo | Kim", g.AllLists(), "listes");
		ulong c = g.Contract("Max");
		Same((g.Block("Max"), g.Teams["Beta"], g.Teams["Beta"]), (g.Memory.ReadPointer(c + 8), g.Memory.ReadPointer(c + 0x10), g.Memory.ReadPointer(c + 0x18)), "contrat");
		Same((FakeGame.Today, new DateTime(2029, 6, 30)), (Day(g, c + 0x4C), Day(g, c + 0x48)), "dates");
		Same(free - 1, g.Contracts.CheckedFree(), "contrats libres dans le jeu");
	});
});
Test("refus : même club, club féminin, joueur prêté, joueur déjà libre", g =>
{
	Refused(g, "at this club already", () => Move(g, "Dan", "Alpha"));
	Refused(g, "women's", () => Move(g, "Dan", "Delta"));
	Refused(g, "on loan", () => Move(g, "Leo", "Beta"));
	Refused(g, "free agent already", () => Move(g, "Max", ""));
});

Console.WriteLine("Prêts");
Test("prêter : il reste dans son club et le contrat de prêt est juste", g =>
{
	uint loans = g.Loans.CheckedFree(), records = g.Records.CheckedFree();
	Do(g, () => Apply(g, Lend(g, "Ada", "Gamma", option: 5_000_000)), () =>
	{
		Same("Ada Ben Cal Dan Leo | Cal Eli | Fay Gus Hal | Ian Jon Leo Ada | Kim", g.AllLists(), "listes");
		ulong own = g.Contract("Ada"), loan = Transfers.LoanContract(g.Memory, g.Players["Ada"]), gamma = g.Teams["Gamma"];
		Same((g.Teams["Alpha"], gamma), (g.Memory.ReadPointer(own + 0x10), g.Memory.ReadPointer(g.Players["Ada"] + 0x130)), "contrat gardé, équipe où il joue");
		Same((g.Block("Ada"), gamma, gamma), (g.Memory.ReadPointer(loan + 8), g.Memory.ReadPointer(loan + 0x10), g.Memory.ReadPointer(loan + 0x18)), "contrat de prêt");
		Same((6000, 6000, 5_000_000), (g.Memory.Read<int>(loan + 0x20), g.Memory.Read<int>(loan + 0xD4), g.Memory.Read<int>(loan + 0xC0)), "60 % du salaire et option d'achat");
		Same((FakeGame.Today, new DateTime(2028, 6, 30), FakeGame.Today), (Day(g, loan + 0x44), Day(g, loan + 0x48), Day(g, loan + 0x4C)), "dates");
		Same(0UL, g.Memory.ReadPointer(g.Teams["Alpha"] + 0x88), "brassard");
		Same((loans - 1, records - 1), (g.Loans.CheckedFree(), g.Records.CheckedFree()), "places prises dans le jeu");
		LoanInfo info = Transfers.Loan(g.Memory, g.Players["Ada"])!;
		Same((g.Clubs["Alpha"], g.Clubs["Gamma"]), (info.FromClub, info.ToClub), "clubs du prêt");
	});
});
Test("prêter vers un club plein, sans option d'achat", g => Do(g, () => Apply(g, Lend(g, "Dan", "Beta")), () =>
{
	Same("Ada Ben Cal Dan Leo | Cal Eli | Fay Gus Hal Dan | Ian Jon Leo | Kim", g.AllLists(), "listes");
	Same(-1, g.Memory.Read<int>(Transfers.LoanContract(g.Memory, g.Players["Dan"]) + 0xC0), "option d'achat");
}));
Test("rappeler un joueur prêté", g => Do(g, () => Apply(g, Transfers.PlanRecall(g.Data, g.Players["Leo"])), () =>
{
	LoanInfo info = Transfers.Loan(g.Memory, g.Players["Leo"])!;
	Same((FakeGame.Today, -1), (info.Until!.Value, info.OptionFee), "fin du prêt et option");
}));
Test("rendre un prêt définitif", g => Do(g, () => Apply(g, Transfers.PlanPermanent(g.Data, g.Players["Leo"])), () =>
{
	Same("Ada Ben Cal Dan Leo | Cal Eli | Fay Gus Hal | Ian Jon | Kim", g.AllLists(), "listes");
	Same(0UL, Transfers.LoanContract(g.Memory, g.Players["Leo"]), "prêt terminé");
	Same((g.Teams["Alpha"], (byte)19), (g.Memory.ReadPointer(g.Contract("Leo") + 0x10), g.Memory.Read<byte>(g.Contract("Leo") + 0x5D)), "contrat et numéro");
}));
Test("refus : déjà prêté, libre, date après le contrat, date passée, club féminin", g =>
{
	Refused(g, "on loan already", () => Lend(g, "Leo", "Beta"));
	Refused(g, "free agent", () => Lend(g, "Max", "Beta"));
	Refused(g, "no later than his contract", () => Lend(g, "Dan", "Beta", FakeGame.ContractEnds.AddDays(1)));
	Refused(g, "must end after today", () => Lend(g, "Dan", "Beta", FakeGame.Today));
	Refused(g, "women's", () => Lend(g, "Dan", "Delta"));
	Refused(g, "not on loan", () => Transfers.PlanRecall(g.Data, g.Players["Dan"]));
});

Console.WriteLine("Inscriptions");
string Entries(FakeGame g, string player)
{
	ulong header = g.Memory.ReadPointer(g.Players[player] + 0x300), begin = g.Memory.ReadPointer(header), end = g.Memory.ReadPointer(header + 8);
	var teams = g.Teams.ToDictionary(t => t.Value, t => t.Key);
	return string.Join(" ", Enumerable.Range(0, (int)(end - begin) / 16).Select(i => begin + (ulong)i * 16)
		.Select(e => $"{teams[g.Memory.ReadPointer(e)]}:{g.Memory.Read<byte>(e + 10)}:{g.Memory.Read<byte>(e + 11)}:{g.Memory.Read<byte>(e + 12)}:{g.Memory.Read<byte>(e + 15)}"));
}
void Fill(FakeGame g, string player, params byte[] kinds)
{
	ulong header = g.Memory.ReadPointer(g.Players[player] + 0x300), begin = g.Memory.ReadPointer(header);
	for (int i = 0; i < kinds.Length; i++)
	{
		g.Memory.Put(begin + (ulong)i * 16, g.Teams["Alpha"], (ushort)0, (byte)4, (byte)25, kinds[i], (byte)0, (byte)0, (byte)255);
	}
	g.Memory.Put(header + 8, begin + (ulong)kinds.Length * 16);
}
SquadList Squad(FakeGame g, byte kind) => new(kind, "Championnat", 25, g.Teams["Alpha"]);
Test("inscrire un joueur", g =>
{
	Fill(g, "Dan", 3);
	Do(g, () => Registration.Register(g.Data, g.Row("Dan"), Squad(g, 5)), () => Same("Alpha:4:25:3:255 Alpha:4:25:5:255", Entries(g, "Dan"), "inscriptions"));
});
Test("sans place libre, prend celle des matchs amicaux", g =>
{
	Fill(g, "Dan", 3, 19, 7);
	Do(g, () => Registration.Register(g.Data, g.Row("Dan"), Squad(g, 5)), () => Same("Alpha:4:25:3:255 Alpha:4:25:5:255 Alpha:4:25:7:255", Entries(g, "Dan"), "inscriptions"));
});
Test("désinscrire garde les autres inscriptions", g =>
{
	Fill(g, "Dan", 3, 5, 7);
	Do(g, () => Registration.Unregister(g.Data, g.Row("Dan"), Squad(g, 5)), () => Same("Alpha:4:25:3:255 Alpha:4:25:7:255", Entries(g, "Dan"), "inscriptions"));
});
Test("refus : aucune place, déjà inscrit, pas inscrit, joueur parti entre-temps", g =>
{
	Fill(g, "Dan", 3, 5, 7);
	Refused(g, "no room", () => Registration.Register(g.Data, g.Row("Dan"), Squad(g, 9)));
	Refused(g, "in the meantime", () => Registration.Register(g.Data, g.Row("Dan"), Squad(g, 5)));
	Refused(g, "in the meantime", () => Registration.Unregister(g.Data, g.Row("Dan"), Squad(g, 9)));
	g.Memory.Put(g.Players["Ben"] + 0x130, g.Teams["Gamma"]);
	Refused(g, "in the meantime", () => Registration.Register(g.Data, g.Row("Ben"), Squad(g, 5)));
});

Console.WriteLine("Permis de travail");
MovePlan Permit(FakeGame g, string player) => WorkPermit.Plan(g.Data, g.Players[player]);
void Tie(FakeGame g, string player, string nation, byte kind)
{
	ulong header = g.Memory.ReadPointer(g.Players[player] + 0x300), begin = g.Memory.ReadPointer(header);
	g.Memory.Put(begin, g.Nations[nation], (ushort)500, (byte)8, kind, (byte)0, (byte)255, (byte)0, (byte)255);
	g.Memory.Put(header + 8, begin + 16);
}
Test("donner un permis réutilise celui, inutile, du joueur le plus faible", g => Do(g, () => Apply(g, Permit(g, "Ada")), () =>
{
	Same("Ada:England Cal:Denmark Dan:England Gus:England Hal:England*", g.PermitList(), "liste des permis");
	Same("Ada Cal Dan Gus Hal", g.PermitFlags(), "joueurs avec un permis");
	ulong permit = g.Memory.ReadPointer(g.Memory.ReadPointer(g.Permits));
	Same("8813000000000000EB0701006C070000", Convert.ToHexString(g.Memory.ReadBytes(permit + 8, 16)), "fiche du permis");
	Same((0x15, 0x11), (g.Memory.Read<byte>(g.Players["Ada"] + 0x2A0), g.Memory.Read<byte>(g.Players["Fay"] + 0x2A0)), "les autres réglages du joueur");
	Refused(g, "already has", () => Permit(g, "Ada"));
}));
Test("le permis change de place vers la fin de la liste", g => Do(g, () => Apply(g, Permit(g, "Ian")), () =>
	Same("Cal:Denmark Dan:England Gus:England Hal:England* Ian:Denmark", g.PermitList(), "liste des permis")));
Test("son permis pour un autre pays est refait, celui des autres reste", g => Do(g, () => Apply(g, Permit(g, "Cal")), () =>
{
	Same("Cal:England Dan:England Fay:England Gus:England Hal:England*", g.PermitList(), "liste des permis");
	Same("Cal Dan Fay Gus Hal", g.PermitFlags(), "joueurs avec un permis");
}));
Test("refus : déjà un permis, chez lui, dispensé, pays sans permis, joueur libre", g =>
{
	Refused(g, "already has", () => Permit(g, "Dan"));
	Refused(g, "needs no work permit", () => Permit(g, "Ben"));
	Refused(g, "needs no work permit", () => Permit(g, "Hal"));
	Refused(g, "needs no work permit", () => Permit(g, "Max"));
	Same(true, WorkPermit.IsAsked(g.Memory, g.Players["Eli"]), "Eli en a besoin");
	Tie(g, "Eli", "Scotland", 9);
	Refused(g, "needs no work permit", () => Permit(g, "Eli"));
	Tie(g, "Ada", "England", 109);
	Refused(g, "needs no work permit", () => Permit(g, "Ada"));
});
Test("refus : aucun permis inutile, ou liste du jeu abîmée", g =>
{
	g.Memory.Put(g.Players["Fay"] + 0x130, g.Teams["Alpha"]);
	g.Memory.Put(g.Players["Gus"] + 0x130, g.Teams["Gamma"]);
	Refused(g, "no unneeded permit", () => Permit(g, "Ada"));
	ulong first = g.Memory.ReadPointer(g.Memory.ReadPointer(g.Permits));
	g.Memory.Put(first + 8, 9999u);
	Refused(g, "was not found", () => Permit(g, "Ada"));
});
Test("si le jeu a déplacé sa liste, ni écriture ni annulation", g =>
{
	MovePlan plan = Permit(g, "Ada");
	ulong list = g.Memory.ReadPointer(g.Permits), copy = g.Memory.Alloc(56);
	g.Memory.Put(copy, g.Memory.ReadBytes(list, 40));
	g.Memory.Put(g.Permits, copy, copy + 40, copy + 56);
	Refused(g, "in the meantime", () => Apply(g, plan));
	Apply(g, Permit(g, "Ada"));
	g.Memory.Put(g.Permits, list, list + 40, list + 56);
	Refused(g, "changed this data", () => g.Data.Session.History.UndoLast(g.Memory));
});

Console.WriteLine("Contrôle après une mise à jour du jeu");
Test("la référence couvre tous les champs contrôlés de la carte", g =>
{
	List<LayoutSample> reference = LayoutCheck.Reference();
	Same(true, reference.All(r => LayoutSample.Parse(r.ToString()) == r), "relecture");
	var known = reference.Select(r => r.Name).ToHashSet();
	Same("", string.Join(", ", g.Data.Layout.Entities.SelectMany(e => e.Fields).Where(f => LayoutCheck.IsChecked(f) && !known.Contains(f.Name)).Select(f => f.Name)), "champs sans référence");
	Same(0, LayoutCheck.Compare(reference, reference).Sum(r => r.Moved!.Count), "la référence face à elle-même");
});
Test("une valeur est signalée si elle devient illisible ou change d'ordre de grandeur", g =>
{
	var note = new LayoutSample("Players", "Pace", 1, 50, 58, false);
	Same("False False True True True", string.Join(" ", new[] { note, note with { Low = 40, High = 45 }, note with { Low = 5, High = 6 }, note with { Low = 95, High = 99 }, note with { Valid = 0.7 } }.Select(note.HasMoved)), "note");
	var wage = new LayoutSample("Contracts", "Wage", 1, 4000, 300, true);
	Same("False True True", string.Join(" ", new[] { wage with { Low = 9000 }, wage with { Low = 90000 }, wage with { Low = 1, High = 1 } }.Select(wage.HasMoved)), "salaire");
	var promises = new LayoutSample("Promises", "", 0.003, 0, 0, false);
	Same("False True", string.Join(" ", new[] { promises with { Valid = 0.001 }, promises with { Valid = 0 } }.Select(promises.HasMoved)), "promesses");
});
Test("le contrôle voit les contrats cassés, et ne juge pas le reste sans joueurs", g =>
{
	List<LayoutSample> before = LayoutCheck.Measure(g.Data);
	Same(0, LayoutCheck.Compare(before, LayoutCheck.Measure(g.Data)).Sum(r => r.Moved?.Count ?? 0), "sans changement");
	foreach (ulong player in g.Players.Values)
	{
		g.Memory.Put(player + 0x330, 0ul);
	}
	Same(true, LayoutCheck.Compare(before, LayoutCheck.Measure(g.Data)).Single(r => r.Group == "Contracts").Moved!.Count > 0, "contrats");
	var none = LayoutCheck.Compare(before, before.Where(s => s.Group == "Nations"));
	Same((true, true), (none.Single(r => r.Group == "Contracts").Moved == null, none.Single(r => r.Group == "Players").Moved!.Count > 0), "sans joueurs");
	Same(0, g.Data.Session.History.Entries.Count, "écritures");
});

Console.WriteLine("Transferts à venir");
List<PendingDeal> Deals(FakeGame g, string club) => PendingDeals.Find(g.Data, new[] { g.Clubs[club] }) ?? throw new Exception("liste des transferts introuvable");
PendingDeal Deal(FakeGame g, string player) => Deals(g, "Alpha").Single(d => d.Player.Address == g.Players[player]);
Test("les transferts du club : signés et à finaliser, sans les faits ni les prêts", g =>
{
	string Show(string club) => string.Join(" | ", Deals(g, club).Select(d => $"{d.Player.Name} {d.From}>{d.To} {d.Fee} {d.Day:dd.MM.yyyy} {d.HasExtras}"));
	Same("Fay Test Beta>Alpha 5000000 23.11.2027 False | Ian Test Gamma>Alpha 8000000  True", Show("Alpha"), "transferts d'Alpha");
	Same("Fay Test Beta>Alpha 5000000 23.11.2027 False | Gus Test Beta>Gamma 1000000 25.11.2027 False", Show("Beta"), "transferts de Beta");
	Same("", Show("Delta"), "transferts de Delta");
});
foreach (string player in new[] { "Fay", "Ian" })
{
	Test($"changer le prix ne touche que le prix ({player})", g =>
	{
		PendingDeal deal = Deal(g, player);
		Do(g, () => Apply(g, PendingDeals.PlanFee(g.Data, deal, 68_722_552)), () =>
		{
			Same(68_722_552u, g.Memory.Read<uint>(g.Offers[player] + 0x58), "prix dans la fiche");
			Same(68_722_552L, PendingDeals.Reread(g.Data, deal)!.Fee, "prix relu");
			byte[] now = g.Memory.Snapshot(), old = new FakeGame().Memory.Snapshot();
			Same(true, Enumerable.Range(0, now.Length).Count(i => now[i] != old[i]) <= 4, "rien d'autre n'a changé");
		});
	});
}
foreach (var (state, stage) in new[] { (8, "at the contract stage"), (10, "waiting for a work permit"), (18, "to be confirmed") })
{
	Test($"avant la signature, étape {state} : affiché, prix et futur contrat modifiables", g =>
	{
		g.Memory.Put(g.Offers["Ian"] + 0x8D, (byte)state);
		PendingDeal deal = Deal(g, "Ian");
		Same((stage, false), (deal.Stage, deal.IsSigned), "étape");
		Do(g, () => Apply(g, PendingDeals.PlanFee(g.Data, deal, 7)), () => Same(7L, PendingDeals.Reread(g.Data, deal)!.Fee, "prix"));
		Same(g.Futures["Ian"].Contract, PendingDeals.Future(g.Data, g.Players["Ian"])!.Contract, "futur contrat");
		Apply(g, PendingDeals.PlanFee(g.Data, deal, 7));
		g.Memory.Put(g.Offers["Ian"] + 0x8D, (byte)19);
		Refused(g, "changed this data", () => g.Data.Session.History.UndoLast(g.Memory));
	});
}
Test("une offre refusée ou abandonnée n'est pas un transfert à venir", g =>
{
	foreach (byte state in new byte[] { 2, 3, 15, 16 })
	{
		g.Memory.Put(g.Offers["Ian"] + 0x8D, state);
		Same(1, Deals(g, "Alpha").Count, $"étape {state}");
		Same<FutureContract?>(null, PendingDeals.Future(g.Data, g.Players["Ian"]), $"futur contrat, étape {state}");
	}
});
Test("prix à 0 accepté, prix impossible refusé", g =>
{
	Do(g, () => Apply(g, PendingDeals.PlanFee(g.Data, Deal(g, "Fay"), 0)), () => Same(0u, g.Memory.Read<uint>(g.Offers["Fay"] + 0x58), "prix"));
	Apply(g, PendingDeals.PlanFee(g.Data, Deal(g, "Fay"), 1_000_000_000));
	Refused(g, "must be between", () => PendingDeals.PlanFee(g.Data, Deal(g, "Fay"), 1_000_000_001));
	Refused(g, "must be between", () => PendingDeals.PlanFee(g.Data, Deal(g, "Fay"), -1));
});
Test("refus : transfert fait, ou fiche reprise pour un autre joueur", g =>
{
	PendingDeal fay = Deal(g, "Fay"), ian = Deal(g, "Ian");
	g.Memory.Put(g.Offers["Fay"] + 0x8D, (byte)20);
	Refused(g, "no longer pending", () => PendingDeals.PlanFee(g.Data, fay, 1));
	g.Memory.Put(g.Offers["Ian"] + 0x38, g.Block("Gus"));
	Refused(g, "no longer pending", () => PendingDeals.PlanFee(g.Data, ian, 1));
});
Test("une fois le transfert fait, ni écriture ni annulation du prix", g =>
{
	MovePlan late = PendingDeals.PlanFee(g.Data, Deal(g, "Ian"), 7);
	Apply(g, PendingDeals.PlanFee(g.Data, Deal(g, "Fay"), 7));
	g.Memory.Put(g.Offers["Fay"] + 0x8D, (byte)20);
	g.Memory.Put(g.Offers["Ian"] + 0x8D, (byte)20);
	Refused(g, "in the meantime", () => Apply(g, late));
	Refused(g, "changed this data", () => g.Data.Session.History.UndoLast(g.Memory));
});

Console.WriteLine("Clauses du contrat");
AppSettings.Current.Currency = "GBP"; // amounts below are the game's own; for this run only
AppSettings.Current.WagePeriod = "week";
void Clauses(FakeGame g, int places, params (int Amount, int Condition, byte Kind)[] clauses)
{
	ulong list = g.Memory.Alloc(places * 8);
	g.Memory.Put(list, clauses.SelectMany(c => new object[] { c.Amount, (ushort)c.Condition, c.Kind, (byte)0 }).ToArray());
	g.Memory.Put(g.Contract("Ada") + 0x68, list, list + (ulong)clauses.Length * 8, list + (ulong)places * 8);
}
string ClauseList(FakeGame g)
{
	ulong begin = g.Memory.ReadPointer(g.Contract("Ada") + 0x68), end = g.Memory.ReadPointer(g.Contract("Ada") + 0x70);
	return string.Join(" ", Enumerable.Range(0, (int)(end - begin) / 8).Select(i => begin + (ulong)i * 8).Select(a => $"{g.Memory.Read<int>(a)}/{g.Memory.Read<short>(a + 4)}/{g.Memory.Read<ushort>(a + 6)}"));
}
Test("montants négatifs et présentation française", g =>
{
	Same("-£22.08m", Money.Format(-22_080_000, false), "anglais");
	try
	{
		Loc.Instance.SetLanguage("fr");
		AppSettings.Current.Currency = "EUR";
		string Euros(double shown) => Money.Format(Money.FromDisplay(shown, false), false);
		Same("-22,08 M€ | 1,15 Md€ | 68,7 k€ | 500 € | 0 €", string.Join(" | ", new[] { -22_080_000, 1_150_000_000, 68_700, 500, 0 }.Select(v => Euros(v))), "montants");
		Same("25 %", Build.Percent(25), "pourcentage");
		Clauses(g, 2, (500, -1, 0x01), (-1, 25, 0x04));
		Do(g, () => ContractClauses.UpdateValue(g.Data, Read(g)[0], "600 €", "Ada"), () => Same("600 €", Read(g)[0].ValueDisplay, "montant retapé"));
		Do(g, () => ContractClauses.UpdateValue(g.Data, Read(g)[1], "30 %", "Ada"), () => Same("30 %", Read(g)[1].ValueDisplay, "pourcentage retapé"));
	}
	finally
	{
		Loc.Instance.SetLanguage("en");
		AppSettings.Current.Currency = "GBP";
	}
});
Test("les postes sont courts dans chaque langue", g =>
{
	Func<string, string> before = Build.Translator;
	try
	{
		foreach (var (language, expected) in new[] { ("en", "AMC, ST"), ("tr", "AMC, ST"), ("nl", "AMC, ST"), ("fr", "MOC, BT"), ("es", "MPC, DLC"), ("de", "OMZ, ST") })
		{
			Build.Translator = s => g.Data.Layout.Text(language, s);
			Same(expected, Build.Positions("AMC, ST"), language);
		}
	}
	finally
	{
		Build.Translator = before;
	}
});
Test("l'équilibre du joueur n'est pas le solde du club", g =>
{
	Func<string, string> before = Build.Translator;
	string language = Loc.Instance.Language;
	try
	{
		foreach (var (code, attribute, money) in new[] { ("fr", "Équilibre", "Solde"), ("de", "Balance", "Kontostand"), ("es", "Equilibrio", "Balance"), ("tr", "Denge", "Bakiye"), ("en", "Balance", "Balance") })
		{
			Loc.Instance.SetLanguage(code);
			Build.Translator = s => g.Data.Layout.Text(code, s);
			Same(attribute, Build.FieldName("Balance", club: false), code + " joueur");
			Same(money, Build.FieldName("Balance", club: true), code + " club");
		}
	}
	finally
	{
		Build.Translator = before;
		Loc.Instance.SetLanguage(language);
	}
});
Test("chaque rôle a sa propre abréviation dans chaque langue", _ =>
{
	string language = Loc.Instance.Language;
	try
	{
		foreach (var (code, _) in Loc.Languages)
		{
			Loc.Instance.SetLanguage(code);
			var all = ScoutRating.BestRoles().Select(r => ScoutRating.Short(r.Code)).ToList();
			Same(all.Count, all.Distinct().Count(), code + " : " + string.Join(" ", all));
			Same(true, all.All(s => s.Length is >= 1 and <= 4), code + " : " + string.Join(" ", all));
			// The 67 roles of FM27 and three of the editor's, each once and named. In Dutch and in Russian two of them share a name.
			var labels = ScoutRating.AllRoles();
			Same("70 70 8", $"{labels.Count} {labels.Select(r => r.Code).Distinct().Count()} {labels.Select(r => r.Group).Distinct().Count()}", code + " : tous les rôles");
			Same("", string.Join(" ", labels.Where(r => r.Label.Contains("Role.") || r.Label.Contains("RoleName") || r.Label.Contains("()")).Select(r => r.Code)), code + " : rôles sans nom");
		}
		Loc.Instance.SetLanguage("fr");
		Same("AtA APr AtP GB inconnu", string.Join(" ", new[] { "AF", "PF", "TF", "GK", "inconnu" }.Select(ScoutRating.Short)), "français");
		Same("MO F9", string.Join(" ", new[] { "AM", "F9" }.Select(ScoutRating.Short)), "milieu offensif et faux 9");
		string mode = AppSettings.Current.RoleWeightMode;
		string Codes(string m) { AppSettings.Current.RoleWeightMode = m; byte[] full = Enumerable.Repeat((byte)20, 15).Concat(Enumerable.Repeat((byte)50, 54)).ToArray(); return string.Join(" ", ScoutRating.AllRoles().Select(r => $"{r.Code} {ScoutRating.RateIn(full, r.Code)} {ScoutRating.BestSpots(full, r.Code).Count > 0}")); }
		try { Same(Codes("classic"), Codes("meta"), "les mêmes rôles dans les deux modes de calcul"); }
		finally { AppSettings.Current.RoleWeightMode = mode; }
		foreach (var (code, expected) in new[] { ("es", "POR DFC DA"), ("it", "POR DC PAv"), ("pl", "BR OŚ WN"), ("ru", "ВР ЦЗ ВФ"), ("nl", "GK CD AF"), ("tr", "GK CD AF"), ("ja", "GK CD AF"), ("ko", "GK CD AF") })
		{
			// As the game does for positions: its own in the first four, English in the others.
			Loc.Instance.SetLanguage(code);
			Same(expected, string.Join(" ", new[] { "GK", "CD", "AF" }.Select(ScoutRating.Short)), code);
		}
	}
	finally
	{
		Loc.Instance.SetLanguage(language);
	}
});
Test("chaque langue a tous les textes, avec les mêmes emplacements", g =>
{
	Dictionary<string, string> Texts(string code)
	{
		using var stream = typeof(Loc).Assembly.GetManifestResourceStream($"SquadEditor.App.Lang.{code}.json")!;
		return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
	}
	string Places(string s) => string.Join(" ", System.Text.RegularExpressions.Regex.Matches(s, @"\{\d[^}]*\}").Select(m => m.Value).Order());
	// Only in the French file: the code no longer shows them.
	string[] unused = { "Per win", "Per draw", "Per loss", "By final position", "places" };
	var french = Texts("fr").Keys.Except(unused).ToList();
	foreach (var (code, _) in Loc.Languages.Where(l => l.Item1 is not ("fr" or "en" or "tr")))
	{
		var texts = Texts(code);
		Same("", string.Join(" | ", french.Where(k => !texts.ContainsKey(k))), code + " : textes manquants");
		Same("", string.Join(" | ", french.Where(k => k.Contains('{') && Places(k) != Places(texts[k]))), code + " : emplacements");
		foreach (string field in new[] { "B Team Regular", "Continental Cup Goalkeeper", "Domestic Cup Goalkeeper", "Playing Time Happiness", "Previous Squad Status" })
			Same(true, g.Data.Layout.Text(code, field) != field, code + " : " + field);
	}
});
Test("aucun texte français à la place du turc", _ =>
{
	static string Here([System.Runtime.CompilerServices.CallerFilePath] string file = "") => file;
	string ui = Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "src", "SquadEditor.App", "SquadEditor.App");
	var french = new System.Text.RegularExpressions.Regex(@"\b[TF]\(\s*\$?""(?=[^""]*(\b(le|les|des|du|une|pour|dans|avec|moins|plus|invalide|impossible|erreur|aucune?|exporter|importer)\b|échec|équipe| à ))[^""]*""", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
	var files = Directory.GetFiles(ui, "*.cs", SearchOption.AllDirectories);
	Same(true, files.Length > 40, "fichiers lus");
	Same("", string.Join(" | ", files.SelectMany(f => french.Matches(File.ReadAllText(f)).Select(m => Path.GetFileName(f) + " " + m.Value))), "textes français");
	Same(1, french.Matches("Build.F(\"au moins {0}\", \"at least {0}\", value)").Count, "le test reconnaît un texte français");
});
IReadOnlyList<ContractClause> Read(FakeGame g) => ContractClauses.Read(g.Memory, g.Players["Ada"]);
Test("les clauses portent leur vrai nom", g =>
{
	Clauses(g, 8, (16751, -1, 0x26), (25771, 25, 0x0D), (-1, 25, 0x04), (-1, 40, 0x05), (-1, 1, 0x16), (-1, -1, 0x1E), (500, -1, 0x01), (900, -1, 0x12));
	Same("Unused Sub Fee | New Wage After 25 League Games | Promotion Wage Rise (%) | Relegation Wage Drop (%) | Optional Extension by the Club (years) | Injury Release Clause | Relegation Release Clause | Minimum Fee Release Clause (Domestic)",
		string.Join(" | ", Read(g).Select(c => c.Label)), "noms");
	Same("£16.8k £25.8k/week 25% 40% 1 — £500 £900", string.Join(" ", Read(g).Select(c => c.ValueDisplay)), "valeurs");
	Refused(g, "no value", () => ContractClauses.UpdateValue(g.Data, Read(g)[5], "5", "Ada"));
	Do(g, () => ContractClauses.UpdateValue(g.Data, Read(g)[1], "30000", "Ada"), () => Same(30000, Read(g)[1].AmountGbp, "nouveau salaire"));
});
Test("une clause libératoire ajoutée n'expire pas", g =>
{
	Clauses(g, 2, (100, -1, 0x20));
	Do(g, () => ContractClauses.Add(g.Data, g.Players["Ada"], 0x00, true, "5000000", "Ada"), () => Same("100/-1/32 5000000/-1/0", ClauseList(g), "clauses"));
});
Test("remplacer une clause quand le contrat est plein", g =>
{
	Clauses(g, 3, (100, -1, 0x20), (200, -1, 0x26), (-1, 10, 0x03));
	Do(g, () => ContractClauses.Replace(g.Data, g.Players["Ada"], Read(g)[1], 0x00, true, "5000000", "Ada"), () => Same("100/-1/32 5000000/-1/0 -1/10/3", ClauseList(g), "clauses"));
	Do(g, () => ContractClauses.Replace(g.Data, g.Players["Ada"], Read(g)[0], 0x05, false, "25", "Ada"), () => Same("-1/25/5 200/-1/38 -1/10/3", ClauseList(g), "clauses"));
	Refused(g, "valid number", () => ContractClauses.Replace(g.Data, g.Players["Ada"], Read(g)[1], 0x00, true, "", "Ada"));
});
Test("refus : la clause a changé, ou le joueur a un nouveau contrat", g =>
{
	Clauses(g, 2, (100, -1, 0x20), (200, -1, 0x26));
	ContractClause old = Read(g)[1];
	ContractClauses.Replace(g.Data, g.Players["Ada"], old, 0x00, true, "5000000", "Ada");
	Refused(g, "changed in the meantime", () => ContractClauses.Replace(g.Data, g.Players["Ada"], old, 0x21, true, "1", "Ada"));
	Clauses(g, 1, (300, -1, 0x20));
	Refused(g, "changed this data", () => g.Data.Session.History.UndoLast(g.Memory));
});
Test("ajouter sans place libre : la liste est déplacée, puis Ctrl+Z la remet", g =>
{
	Clauses(g, 2, (100, -1, 0x20), (-1, 10, 0x03));
	ulong list = g.Contract("Ada") + 0x68, before = g.Memory.ReadPointer(list);
	Do(g, () => Same(true, ContractClauses.Add(g.Data, g.Players["Ada"], 0x00, true, "5000000", "Ada"), "déplacée"), () => Same("100/-1/32 -1/10/3 5000000/-1/0", ClauseList(g), "clauses"));
	Same(before, g.Memory.ReadPointer(list), "ancienne liste après Ctrl+Z");
	ContractClauses.Add(g.Data, g.Players["Ada"], 0x00, true, "5000000", "Ada");
	ulong moved = g.Memory.ReadPointer(list);
	Same(false, ContractClauses.Add(g.Data, g.Players["Ada"], 0x21, true, "7", "Ada"), "déplacée une 2e fois");
	Same(moved, g.Memory.ReadPointer(list), "même liste");
	Same("100/-1/32 -1/10/3 5000000/-1/0 7/-1/33", ClauseList(g), "clauses");
	for (int i = 4; i < ContractClauses.MaxClauses; i++) ContractClauses.Add(g.Data, g.Players["Ada"], 0x21, true, "7", "Ada");
	Same(ContractClauses.MaxClauses, Read(g).Count, "nombre de clauses");
	Refused(g, "at most", () => ContractClauses.Add(g.Data, g.Players["Ada"], 0x21, true, "7", "Ada"));
	while (g.Data.Session.History.Entries.Count > 0) g.Data.Session.History.UndoLast(g.Memory);
	Same("100/-1/32 -1/10/3", ClauseList(g), "après avoir tout annulé");
});
Test("la vraie réservation de mémoire, dans le programme de test lui-même", g =>
{
	using ProcessMemory own = ProcessMemory.AttachToCurrentProcess();
	ulong place = own.Allocate(256);
	Same(true, place != 0, "place réservée");
	Same(true, own.ReadBytes(place, 256).All(b => b == 0), "place vide");
	own.WriteBytes(place + 248, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
	Same(8, own.Read<byte>(place + 255), "relecture");
	own.WritesBlocked = true;
	Same(0UL, own.Allocate(256), "place refusée en lecture seule");
});
Test("ajouter à un joueur sans aucune clause", g =>
{
	g.Memory.Put(g.Contract("Ada") + 0x68, 0UL, 0UL, 0UL);
	Do(g, () => ContractClauses.Add(g.Data, g.Players["Ada"], 0x00, true, "5000000", "Ada"), () => Same("5000000/-1/0", ClauseList(g), "clauses"));
});
Test("ajout refusé : liste illisible, FM refuse la place, ou valeur invalide", g =>
{
	Clauses(g, 1, (100, -1, 0x20));
	Refused(g, "valid number", () => ContractClauses.Add(g.Data, g.Players["Ada"], 0x00, true, "", "Ada"));
	g.Memory.CanAllocate = false;
	Refused(g, "could be reserved", () => ContractClauses.Add(g.Data, g.Players["Ada"], 0x00, true, "5", "Ada"));
	g.Memory.Put(g.Contract("Ada") + 0x70, g.Memory.ReadPointer(g.Contract("Ada") + 0x68) + 5);
	Refused(g, "could not be read", () => ContractClauses.Add(g.Data, g.Players["Ada"], 0x00, true, "5", "Ada"));
});
FutureContract Future(FakeGame g, string player) => PendingDeals.Future(g.Data, g.Players[player]) ?? throw new Exception("pas de futur contrat");
EditField Wage(FakeGame g, FutureContract future) => new(g.Data, future.Holder, g.Data.PlayerDef.Fields.Single(f => f.Name == "Wage"), "Wage")
{
	Check = () => { byte[] head = g.Memory.ReadBytes(PendingDeals.Still(g.Data, future).Contract, 0x18); return new PlannedWrite(future.Contract, head, head, "Contract", Watch: true); }
};
Test("le futur contrat : seulement pour un transfert encore prévu", g =>
{
	Same((g.Futures["Fay"].Contract, "Alpha", true), (Future(g, "Fay").Contract, Future(g, "Fay").Deal.To, Future(g, "Fay").Deal.IsSigned), "signé");
	Same(false, Future(g, "Ian").Deal.IsSigned, "à confirmer");
	foreach (string none in new[] { "Ada", "Dan", "Jon" }) Same<FutureContract?>(null, PendingDeals.Future(g.Data, g.Players[none]), none);
	g.Memory.Put(g.Futures["Fay"].Contract + 0x10, g.Teams["Gamma"]);
	Same<FutureContract?>(null, PendingDeals.Future(g.Data, g.Players["Fay"]), "contrat d'un autre club");
	g.Memory.Put(g.Futures["Gus"].Contract + 8, g.Block("Fay"));
	Same<FutureContract?>(null, PendingDeals.Future(g.Data, g.Players["Gus"]), "contrat d'un autre joueur");
});
Test("changer le salaire et les clauses du futur contrat, pas ceux d'aujourd'hui", g =>
{
	FutureContract future = Future(g, "Fay");
	int today = g.Memory.Read<int>(g.Contract("Fay") + 0x20);
	Do(g, () => Same(true, Wage(g, future).Commit("900", "Fay"), "accepté"), () => Same(900, g.Memory.Read<int>(future.Contract + 0x20), "futur salaire"));
	Do(g, () => ContractClauses.Add(g.Data, future.Holder, 0x00, true, "5000000", "Fay"), () => Same(5000000, ContractClauses.Read(g.Memory, future.Holder).Single().AmountGbp, "clause"));
	Wage(g, future).Commit("900", "Fay");
	ContractClauses.Add(g.Data, future.Holder, 0x00, true, "5000000", "Fay");
	Same(today, g.Memory.Read<int>(g.Contract("Fay") + 0x20), "salaire actuel");
	Same(0, ContractClauses.Read(g.Memory, g.Players["Fay"]).Count, "clauses actuelles");
});
Test("le futur contrat une fois le joueur arrivé : ni écriture ni annulation", g =>
{
	FutureContract future = Future(g, "Fay");
	EditField wage = Wage(g, future);
	Same(true, wage.Commit("900", "Fay"), "accepté");
	Same(false, wage.Commit("abc", "Fay"), "texte refusé");
	Same(1, g.Data.Session.History.Batches.Count, "un seul changement noté");
	g.Memory.Put(g.Offers["Fay"] + 0x8D, (byte)20);
	Same(false, wage.Commit("901", "Fay"), "refusé");
	Same(900, g.Memory.Read<int>(future.Contract + 0x20), "salaire inchangé");
	Refused(g, "no longer pending", () => PendingDeals.Still(g.Data, future));
	g.Memory.Put(future.Contract, 0UL);
	Refused(g, "changed this data", () => g.Data.Session.History.UndoLast(g.Memory));
});
Test("la date d'expiration d'une clause libératoire", g =>
{
	Clauses(g, 3, (500, -1, 0x00), (600, unchecked((short)65505), 0x00), (100, -1, 0x20));
	DateTime start = g.Data.GameDate.AddDays(-30), end = g.Data.GameDate.AddDays(400);
	g.Memory.Put(g.Contract("Ada") + 0x44, (ushort)start.DayOfYear, (ushort)start.Year);
	void Set(int i, string text) => ContractClauses.UpdateExpiry(g.Data, g.Players["Ada"], Read(g)[i], text, "Ada");
	Same<DateTime?>(null, Read(g)[1].Expiry(start), "marque du jeu, sans fin");
	Do(g, () => Set(0, end.ToString("dd.MM.yyyy")), () => Same("500/430/0 600/-31/0 100/-1/32", ClauseList(g), "clauses"));
	Do(g, () => Set(1, ""), () => Same("500/-1/0 600/-1/0 100/-1/32", ClauseList(g), "clauses"));
	Set(0, end.ToString("dd.MM.yyyy"));
	Same<DateTime?>(end, Read(g)[0].Expiry(ContractClauses.Start(g.Memory, g.Players["Ada"])), "date relue");
	Refused(g, "after today", () => Set(0, g.Data.GameDate.ToString("dd.MM.yyyy")));
	Refused(g, "within 20 years", () => Set(0, start.AddDays(7306).ToString("dd.MM.yyyy")));
	Refused(g, "DD.MM.YYYY", () => Set(0, "bientôt"));
	Refused(g, "changed in the meantime", () => Set(2, ""));
});
Test("le montant d'une prime de compétition", g =>
{
	ulong list = g.Memory.Alloc(64);
	g.Memory.Put(list + 0x14, 637, 1000);
	g.Memory.Put(list + 0x34, 639, 2000);
	g.Memory.Put(g.Contract("Ada") + 0x80, list, list + 64, list + 64);
	IReadOnlyList<CompetitionBonus> Bonuses() => ContractClauses.CompetitionBonuses(g.Data, g.Players["Ada"]);
	CompetitionBonus old = Bonuses()[1];
	Do(g, () => ContractClauses.UpdateCompetitionBonus(g.Data, g.Players["Ada"], old, "5000", "Ada"), () => Same("637:1000 639:5000", string.Join(" ", Bonuses().Select(b => $"{b.CompetitionId}:{b.AmountGbp}")), "primes"));
	ContractClauses.UpdateCompetitionBonus(g.Data, g.Players["Ada"], old, "5000", "Ada");
	Refused(g, "changed in the meantime", () => ContractClauses.UpdateCompetitionBonus(g.Data, g.Players["Ada"], old, "1", "Ada"));
	Refused(g, "valid number", () => ContractClauses.UpdateCompetitionBonus(g.Data, g.Players["Ada"], Bonuses()[0], "", "Ada"));
});
Test("la couleur du club pour la barre du haut", g =>
{
	ulong club = g.Memory.Alloc(0x100), colours = g.Memory.Alloc(0x100);
	string Band(uint text, uint background)
	{
		g.Memory.Put(colours + 0xA0, text, 0u, background);
		return ClubBand.Read(g.Memory, club)?.ToString() ?? "bleu";
	}
	Same("bleu", Band(0xFFFAFAFA, 0xFF9E2530), "club sans couleurs");
	g.Memory.Put(club + 0xB0, colours);
	Same("#FF9E2530", Band(0xFFFAFAFA, 0xFF9E2530), "Lille : la couleur de fond");
	Same("#FFFFFFFF", Band(0xFF17285C, 0xFFFFFFFF), "Tottenham : le blanc est gardé");
	Same("#FF17285C", Band(0xFF17285C, 0xFFB0B0B0), "fond gris, donc la couleur du texte");
	Same("#FF1E2021", Band(0xFFFAFAFA, 0xFF1E2021), "Juventus : fond noir gardé");
	Same("#FF6B5A00", Band(0xFF000000, 0xFFFFD900), "Dortmund : jaune assombri");
	Same("bleu", Band(0xFFFAFAFA, 0x009E2530), "couleur illisible");
	Same("bleu", ClubBand.Read(g.Memory, 0)?.ToString() ?? "bleu", "sans club");
	string Second(uint text, uint background)
	{
		g.Memory.Put(colours + 0xA0, text, 0u, background);
		return ClubBand.Second(g.Memory, club)?.ToString() ?? "aucune";
	}
	Same("#FFFAFAFA", Second(0xFFFAFAFA, 0xFF9E2530), "Lille finit en blanc");
	Same("#FF17285C", Second(0xFF17285C, 0xFFFFFFFF), "Tottenham finit en bleu marine");
	Same("#FFB0B0B0", Second(0xFF17285C, 0xFFB0B0B0), "barre déjà à la couleur du texte : elle finit sur le fond");
	Same("aucune", ClubBand.Second(g.Memory, 0)?.ToString() ?? "aucune", "sans club, pas de deuxième couleur");
	string Panel(uint text, uint background)
	{
		g.Memory.Put(colours + 0xA0, text, 0u, background);
		return ClubBand.Panel(g.Memory, club).ToString();
	}
	Same("#FFFFD900", Panel(0xFF000000, 0xFFFFD900), "Dortmund : les cartes gardent le vrai jaune");
	Same("#FF6CABDD", Panel(0xFFFFFFFF, 0xFF6CABDD), "Manchester City : les cartes gardent le bleu ciel");
	Same("#FF9E2530", Panel(0xFFFAFAFA, 0xFF9E2530), "Lille : rouge, texte blanc");
	Same("#FF17285C", Panel(0xFF17285C, 0xFFFFFFFF), "Tottenham : deuxième couleur");
	Same("#FF1C3F86", ClubBand.Panel(g.Memory, 0).ToString(), "sans club");
});
Test("la barre d'une compétition prend ses couleurs, ou reste comme avant quand le jeu n'en a pas", g =>
{
	ulong comp = g.Memory.Alloc(0x200);
	Same(true, ClubBand.OfComp(g.Memory, comp) == null, "rien de lisible");
	g.Memory.Put(comp + 0x130, 0xFF000000, 0xFF000000);
	Same(true, ClubBand.OfComp(g.Memory, comp) == null, "tout en noir : pas de couleur choisie");
	g.Memory.Put(comp + 0x130, 0xFFF8F8F8, 0xFF300038);
	Same("(#FFF8F8F8, #FF300038)", ClubBand.CompColours(g.Memory, comp).ToString(), "Premier League : blanc sur violet");
	Same(true, ClubBand.OfComp(g.Memory, comp) != null, "barre colorée");
	g.Memory.Put(comp + 0x130, 0xFFF86800, 0xFF000000);
	Same(true, ClubBand.OfComp(g.Memory, comp) != null, "Ligue Europa : un fond noir avec une autre couleur est gardé");
	Same(true, ClubBand.OfComp(g.Memory, 0) == null, "sans compétition");
});
Test("la barre d'un pays prend les couleurs de son équipe nationale, ou reste comme avant", g =>
{
	ulong nation = g.Memory.Alloc(0x200), team = g.Memory.Alloc(0x100), colours = g.Memory.Alloc(0xB0);
	Same(true, ClubBand.OfNation(g.Memory, nation) == null, "pays sans équipe");
	g.Memory.Put(nation + 0x108, team);
	Same(true, ClubBand.OfNation(g.Memory, nation) == null, "équipe sans couleurs");
	g.Memory.Put(team + 0xB0, colours);
	g.Memory.Put(colours + 0xA0, 0xFFFAFAFA, 0u, 0xFF3862E0);
	string Colours() => string.Join(" ", new[] { "_main", "_second" }.Select(f => typeof(ClubBand).GetField(f, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(ClubBand.OfNation(g.Memory, nation))));
	Same(true, Colours().EndsWith(" #FFFAFAFA"), "France : bleu et blanc");
	g.Memory.Put(colours + 0xA0, 0xFF2F55B5, 0u, 0xFFFAFAFA);
	Same("#FFFAFAFA #FF2F55B5", Colours(), "un autre pays garde le bleu du jeu");
	g.Memory.Put(nation + 0xC, 765u);
	Same("#FFFAFAFA #FFCF1C2C", Colours(), "Angleterre : blanc et rouge");
	Same(true, ClubBand.OfNation(g.Memory, 0) == null, "sans pays");
});
Test("un pays montre les années pour la nationalité, et plus la fausse note de formation", g =>
{
	ulong nation = g.Nations["Spain"];
	var fields = g.Data.NationDef!.Fields;
	Same("", string.Join(" ", fields.Select(f => f.Name).Where(n => n is "Youth Rating" or "Game Importance")), "anciens champs");
	foreach (byte years in new byte[] { 0, 10, 255 })
	{
		g.Memory.Put(nation + 0x1ED, years);
		Same(years.ToString(), g.Data.Read(nation, g.Data.NationDef!, "Years for Nationality"), "années");
	}
	foreach (var (code, _) in Loc.Languages.Where(l => l.Item1 != "en"))
		Same(true, g.Data.Layout.Text(code, "Years for Nationality") != "Years for Nationality", code);
});
Test("les maillots d'un club sont trouvés, sans se mélanger avec son logo", _ =>
{
	string root = Directory.CreateTempSubdirectory("squadeditor-maillots").FullName;
	try
	{
		File.WriteAllText(Path.Combine(root, "config.xml"), """
			<record><list id="maps"><record from="logo" to="graphics/pictures/club/5/logo"/><record from="5_third" to="graphics/pictures/team/5/kits/third"/>
			<record from="5_home" to="graphics/pictures/team/5/kits/home"/><record from="5_3d" to="graphics/pictures/team/5/kit_textures/home"/></list></record>
			""");
		foreach (var (name, width) in new[] { ("logo", 1), ("5_home", 160), ("5_third", 80), ("5_3d", 40) })
		{
			var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
			png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(width, 160, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[width * 640], width * 4)));
			using var file = File.Create(Path.Combine(root, name + ".png"));
			png.Save(file);
		}
		GraphicsIndex index = GraphicsIndex.Build(root);
		Same("160 80", string.Join(" ", index.Kits(5).Select(k => ((System.Windows.Media.Imaging.BitmapSource)k).PixelWidth)), "domicile puis troisième");
		Same(0, index.Kits(6).Count, "club sans maillot");
		Same("logo.png", Path.GetFileName(index.FileOf("club:5")), "logo");
	}
	finally
	{
		Directory.Delete(root, true);
	}
});
Test("la photo d'un trophée est trouvée à part du logo de la compétition, et manque sans pack", _ =>
{
	string root = Directory.CreateTempSubdirectory("squadeditor-trophees").FullName;
	try
	{
		File.WriteAllText(Path.Combine(root, "config.xml"), """
			<record><list id="maps"><record from="logo" to="graphics/pictures/comp/11/logo"/><record from="coupe" to="graphics/pictures/wts-trophies/11/trophy"/>
			<record from="logo" to="graphics/pictures/comp/12/logo"/></list></record>
			""");
		File.WriteAllText(Path.Combine(root, "logo.png"), "");
		File.WriteAllText(Path.Combine(root, "coupe.png"), "");
		GraphicsIndex index = GraphicsIndex.Build(root);
		Same("coupe.png", Path.GetFileName(index.FileOf("trophy:11")), "trophée");
		Same("logo.png", Path.GetFileName(index.FileOf("comp:11")), "logo");
		Same(null, index.Trophy(12), "sans trophée : le logo servira");
	}
	finally
	{
		Directory.Delete(root, true);
	}
});
Test("le blason d'un pays est trouvé à part de son drapeau", _ =>
{
	string root = Directory.CreateTempSubdirectory("squadeditor-blasons").FullName;
	try
	{
		void Pack(string folder, string images, params int[] ids)
		{
			Directory.CreateDirectory(Path.Combine(root, folder));
			File.WriteAllText(Path.Combine(root, folder, "config.xml"), "<record><list id=\"maps\">" + string.Concat(ids.Select(i => $"<record from=\"T_{i}\" to=\"graphics/pictures/nation/{i}/logo\"/>")) + "</list></record>");
			foreach (int i in ids) File.WriteAllText(Path.Combine(root, images, $"T_{i}.png"), "");
		}
		Pack(Path.Combine("Federations", "Config"), "Federations", 765);
		Pack("Nations", "Nations", 765, 769);
		GraphicsIndex index = GraphicsIndex.Build(root);
		Same(Path.Combine(root, "Federations", "T_765.png"), index.FileOf("crest:765"), "blason");
		Same(Path.Combine(root, "Nations", "T_765.png"), index.FileOf("nation:765"), "drapeau");
		Same(null, index.FileOf("crest:769"), "pays sans blason");
		// A 10 x 20 crest in the middle of an empty 160 x 160 image.
		var pixels = new byte[160 * 160 * 4];
		for (int y = 70; y < 90; y++) for (int x = 75; x < 85; x++) pixels[(y * 160 + x) * 4 + 3] = 255;
		var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
		png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(160, 160, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, 640)));
		using (var file = File.Create(Path.Combine(root, "Federations", "T_765.png"))) png.Save(file);
		var crest = (System.Windows.Media.Imaging.BitmapSource)index.Nation(765)!;
		Same("10x20", $"{crest.PixelWidth}x{crest.PixelHeight}", "bords vides retirés");
	}
	finally
	{
		Directory.Delete(root, true);
	}
});
Test("la couleur du club pour les onglets et les boutons se lit toujours", _ =>
{
	System.Windows.Media.Color C(uint c) => System.Windows.Media.Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);
	uint[] colours = { 0xFAFAFA, 0x000000, 0x1E2021, 0x9E2530, 0xFFD900, 0x6CABDD, 0x001489, 0x17285C, 0x7427C2, 0x00843D, 0xB0B0B0 };
	foreach (bool light in new[] { false, true })
		foreach (uint text in colours)
			foreach (uint background in colours)
			{
				double l = Theme.Luminance(ClubBand.Accent(C(text), C(background), light));
				Same(true, 1.05 / (l + 0.05) >= 4.5, $"texte blanc sur {background:X6}/{text:X6}, clair : {light}");
				if (!light) Same(true, (l + 0.05) / (Theme.Luminance(C(0x182030)) + 0.05) >= 2.5, $"{background:X6}/{text:X6} sur le fond sombre");
			}
	Same("#FF9E2530", ClubBand.Accent(C(0xFAFAFA), C(0x9E2530), true).ToString(), "Lille : la couleur du club telle quelle");
	var navy = ClubBand.Accent(C(0x17285C), C(0xFFFFFF), false);
	Same(true, navy.B > navy.R && navy.B > navy.G, "Tottenham : le bleu, pas le blanc");
});
Test("les joueurs similaires : même sexe, même rôle, même côté, même niveau, prix et âge respectés", g =>
{
	PlayerRow Row(string name, int spot, int level, ulong club = 2, int age = 27, int growth = 0, long value = 10, long asking = 0, bool woman = false)
	{
		ulong at = g.Memory.Alloc(0x400);
		g.Memory.Put(at + 0x150 + (ulong)spot, (byte)20);
		g.Memory.Put(at + 0x15F, Enumerable.Repeat((byte)level, 54).ToArray());
		g.Memory.Put(at + 0x2A1, (byte)(woman ? 0x1C : 0x0C));
		return new PlayerRow { Address = at, Name = name, ClubAddress = club, Age = age, CA = 100, PA = 100 + growth, Value = value, AskingPrice = asking };
	}
	const int left = 2, right = 4, striker = 12;
	PlayerRow self = Row("lui", left, 70, club: 1);
	var all = new[]
	{
		self, Row("coéquipier", left, 90, club: 1), Row("à droite", right, 90), Row("attaquant", striker, 90), Row("trop faible", left, 66),
		Row("juste assez", left, 67), Row("jeune", left, 74, age: 19, growth: 30), Row("fort", left, 76), Row("cher", left, 80, value: 10, asking: 500),
		Row("sentinelle", 5, 60), Row("dépanne à gauche", right, 90),
		Row("femme", left, 90, club: 3, woman: true), Row("autre femme", left, 72, woman: true)
	};
	byte[] raw = new byte[69];
	g.Memory.TryRead(self.Address + 0x150, raw);
	Same("WB", ScoutRating.Evaluate(raw).Role, "rôle");
	g.Memory.Put(all.First(p => p.Name == "dépanne à gauche").Address + 0x150 + left, (byte)12);
	PlayerRow her = all[^1];
	Same("femme", string.Join(", ", SimilarPlayers.Find(all, g.Memory, her, raw, "WB", null, null).Select(f => f.Player.Name)), "pour une femme");
	string Names(double? price, int? age) => string.Join(", ", SimilarPlayers.Find(all, g.Memory, self, raw, "WB", price, age).Select(f => f.Player.Name));
	Same("cher, jeune, fort, juste assez", Names(null, null), "sans limite");
	Same("jeune, fort, juste assez", Names(100, null), "prix demandé trop haut");
	Same("jeune", Names(100, 21), "âge");
	Same("sentinelle", string.Join(", ", SimilarPlayers.Find(all, g.Memory, self, raw, "DM", null, null).Select(f => f.Player.Name)), "autre rôle choisi, où il ne joue pas");
});

Test("lever les suspensions : elles partent, les autres absences restent, Ctrl+Z les remet", g =>
{
	ulong ada = g.Players["Ada"], record = g.Memory.Alloc(0x40), list = g.Memory.Alloc(24);
	ulong Absence(ushort kind, byte matches, byte served)
	{
		ulong at = g.Memory.Alloc(0x20);
		g.Memory.Put(at + 0x16, kind);
		g.Memory.Put(at + 0x1C, matches, served);
		return at;
	}
	ulong other = Absence(7, 9, 0);
	g.Memory.Put(list, Absence(0xFFFF, 4, 1), other, Absence(0xFFFF, 1, 0));
	g.Memory.Put(record + 0x18, list, list + 24, list + 24);
	g.Memory.Put(ada + 0xF8, record);
	string State() => $"{string.Join("+", Medical.Bans(g.Memory, ada).Select(b => b.Matches))} | {(g.Memory.Read<ulong>(record + 0x20) - list) / 8} | {(g.Memory.Read<ulong>(list) == other ? "autre" : "suspension")}";
	Same("3+1 | 3 | suspension", State(), "avant");
	PlayerRow row = g.Data.Players.First(p => p.Address == ada);
	string suspended = Medical.BanStatus(g.Memory, ada);
	Same(true, suspended.Contains("4"), "statut suspendu 4 matchs");
	ulong first = g.Memory.Read<ulong>(list);
	Medical.SetBanMatches(g.Data, first, 2, row.Name);
	Same("2+1 | 3 | suspension", State(), "deux matchs restants au lieu de trois");
	Medical.SetBanMatches(g.Data, first, 3, row.Name);
	Same(true, Medical.LiftBans(g.Data, ada, row.Name), "levées");
	Same(" | 1 | autre", State(), "après");
	Same(false, Medical.LiftBans(g.Data, ada, row.Name), "plus rien à lever");
	Medical.ReadStatus(g.Memory, row, g.Data.GameDate);
	Same("", row.Status, "tableau après la levée");
	int told = 0;
	row.PropertyChanged += (_, _) => told++;
	g.Data.RefreshStatus(g.Data.Session.History.UndoLast(g.Memory)!.Entries);
	Same("3+1 | 3 | suspension", State(), "Ctrl+Z");
	Same(suspended, row.Status, "tableau après Ctrl+Z");
	Same(1, told, "le tableau est prévenu");
	// The game goes on: a new suspension, another ability and the next day appear without reading the save again.
	Medical.LiftBans(g.Data, ada, row.Name);
	g.Data.RefreshRows([row]);
	Same("", row.Status, "la liste voit la fin de la suspension");
	g.Data.Session.History.UndoLast(g.Memory);
	g.Data.Session.WriteField(ada, g.Data.PlayerDef.Fields.First(f => f.Name == "CA"), "123", row.Name);
	told = 0;
	g.Data.RefreshRows([row]);
	Same($"{suspended} 123", $"{row.Status} {row.CA}", "la liste suit la partie");
	Same(2, told, "prévenue une fois par changement");
	g.Data.RefreshRows([row]);
	Same(2, told, "rien de nouveau, rien à redessiner");
	row.SetStatus("blessé", "suspendu", "");
	Same("blessé + suspendu", row.Status, "les deux à la fois");
	row.SetStatus("blessé", "", "mécontent");
	Same("blessé + mécontent", row.Status, "blessé et mécontent");
});
Test("l'étiquette mécontent : seulement pour une plainte en cours, elle part et revient avec Ctrl+Z", g =>
{
	PlayerRow row = g.Data.Players.First(p => p.Address == g.Players["Ada"]);
	ulong record = g.Memory.Alloc(0x40), now = g.Memory.Alloc(28), past = g.Memory.Alloc(28);
	g.Memory.Put(now, (ushort)10, (ushort)2027, (ushort)1, (ushort)1900);
	g.Memory.Put(past, (ushort)10, (ushort)2026, (ushort)40, (ushort)2026);
	g.Memory.Put(g.Contract("Ada") + 0x30, record);
	string Shown()
	{
		Medical.ReadStatus(g.Memory, row, g.Data.GameDate);
		return row.Status;
	}
	Same("", Shown(), "aucune plainte");
	g.Memory.Put(record, 1UL, past);
	Same("", Shown(), "plainte terminée");
	g.Memory.Put(record, 2UL, past, now);
	string unhappy = Shown();
	Same(Build.T("Mutsuz", "Unhappy"), unhappy, "plainte en cours");
	Same(1, Unhappiness.Clear(g.Data, row.Address, row.Name), "plainte retirée");
	Same("", row.Status, "le tableau suit sans relecture");
	g.Data.RefreshStatus(g.Data.Session.History.UndoLast(g.Memory)!.Entries);
	Same(unhappy, row.Status, "tableau après Ctrl+Z");
});

Test("le bilan de saison lit les chiffres d'un joueur, écarte les copies de matchs et fait le classement", g =>
{
	ulong ada = g.Players["Ada"], record = g.Memory.Alloc(0x60), sums = g.Memory.Alloc(32);
	Same(new SeasonStats(0, 0, 0, 0, 0, 0), SeasonReview.Read(g.Memory, ada, SeasonReview.Total), "sans fiche");
	g.Memory.Put(sums + 8, (ushort)141, (ushort)200, (byte)2, (byte)1, (byte)2, (byte)3, (byte)4);
	g.Memory.Put(record + 0x48, sums);
	g.Memory.Put(ada + 0x108, record);
	SeasonStats stats = SeasonReview.Read(g.Memory, ada, SeasonReview.Total);
	Same(new SeasonStats(3, 200, 3, 4, 141, 2), stats, "matchs, minutes, buts, passes, notes");
	Same(7.05, stats.Rating, "note moyenne");
	Same(0, SeasonReview.Read(g.Memory, ada, SeasonReview.Cups).Games, "aucune coupe");

	ulong alpha = g.Teams["Alpha"], beta = g.Teams["Beta"], gamma = g.Teams["Gamma"], league = 0x5000;
	var day = new DateTime(2028, 8, 20);
	g.AddResult(alpha, beta, day, league, 2028, 0, 0); // a copy without its score
	g.AddResult(alpha, beta, day, league, 2028, 2, 1);
	g.AddResult(gamma, alpha, day.AddDays(7), league, 2028, 1, 1);
	g.AddResult(beta, gamma, day.AddDays(14), league, 2028, 255, 255);
	List<SeasonMatch> matches = SeasonReview.Matches(g.Memory)!;
	Same(2, matches.Count, "ni la copie ni le match sans score");
	Same(day, matches.Min(m => m.Date), "date");
	Same(2028, matches[0].Season, "saison sans les octets voisins");
	List<TableRow> table = SeasonReview.Table(matches);
	Same(new TableRow(alpha, 2, 1, 1, 0, 3, 2), table[0], "premier");
	Same("4,1,0", string.Join(",", table.Select(r => r.Points)), "points");
	Same(2028, SeasonReview.CurrentSeason([.. matches, matches[0] with { Season = 2029 }]), "une saison nommée d'après l'an prochain attend");
	Same("2028/29", SeasonReview.SeasonName(2028, day), "saison sur deux ans");
	Same("2028", SeasonReview.SeasonName(2028, new DateTime(2028, 3, 1)), "saison sur un an");

	ulong cup = g.Memory.Alloc(0x100), edition = g.Memory.Alloc(0x60);
	Same(0UL, SeasonReview.Winner(g.Memory, cup, 2028), "jamais jouée");
	g.Memory.Put(cup + 0xA8, edition);
	g.Memory.Put(edition, cup, alpha, beta);
	g.Memory.Put(edition + 0x56, (ushort)2027);
	Same(0UL, SeasonReview.Winner(g.Memory, cup, 2028), "le titre de l'an dernier ne compte pas");
	Same(alpha, SeasonReview.Winner(g.Memory, cup, 2027), "vainqueur");

	Same(0, SeasonReview.InCompetition(g.Memory, cup, alpha).Count, "compétition sans chiffres");
	ulong actual = g.Memory.Alloc(0x380), figures = g.Memory.Alloc(0x1290), list = g.Memory.Alloc(24);
	g.Memory.Put(cup + 0xB0, actual);
	g.Memory.Put(actual + 0x378, figures);
	g.Memory.Put(alpha + 8, 611u);
	g.Memory.Put(figures + 0x1278, list, list + 24, list + 24);
	for (uint i = 0; i < 3; i++)
	{
		ulong one = g.Memory.Alloc(0xAC);
		g.Memory.Put(one, i < 2 ? 7001u : 7002u, i == 0 ? 999u : 611u, (ushort)141, (byte)3, (byte)2, (byte)4);
		g.Memory.Put(one + 0x34, (ushort)200);
		g.Memory.Put(one + 0x9A, (byte)1);
		g.Memory.Put(list + i * 8, one);
	}
	Same(0, SeasonReview.InCompetition(g.Memory, cup, alpha).Count, "chiffres d'une autre compétition");
	g.Memory.Put(figures + 0x7B8, cup);
	Dictionary<uint, SeasonStats> inCup = SeasonReview.InCompetition(g.Memory, cup, alpha);
	Same(new SeasonStats(3, 200, 4, 1, 141, 2), inCup[7002], "chiffres dans une seule compétition");
	Same(new SeasonStats(3, 200, 4, 1, 141, 2), inCup[7001], "sans les matchs joués avec un autre club");
});

Test("l'historique garde les saisons, même quand le jeu les oublie ou qu'un joueur s'en va", g =>
{
	string folder = Directory.CreateTempSubdirectory("squadeditor-saisons").FullName, usual = SeasonHistory.FilePath;
	SeasonHistory.FilePath = Path.Combine(folder, "seasons.json");
	try
	{
		typeof(GameData).GetProperty("SaveKey")!.SetValue(g.Data, "save:1");
		ulong alpha = g.Teams["Alpha"], beta = g.Teams["Beta"], old = 0x6000, league = 0x5000;
		g.Memory.Put(alpha + 8, 611u);
		g.Memory.Put(alpha + 0x50, league);
		PlayerRow ada = g.Data.Players.First(p => p.Address == g.Players["Ada"]);
		ulong figures = g.Memory.Alloc(0x60), sums = g.Memory.Alloc(32);
		g.Memory.Put(ada.Address + 0x108, figures);
		g.Memory.Put(figures + 0x48, sums);
		void Goals(byte games, byte goals) => g.Memory.Put(sums + 8, (ushort)(games * 70), (ushort)(games * 90), games, (byte)0, games, goals, (byte)0);
		SeasonMatch Match(int season, int day, ulong competition, int goals) => new(alpha, beta, new DateTime(season, 8, 1).AddDays(day), competition, season, goals, 0);
		List<SeasonMatch> past = Enumerable.Range(0, 10).Select(i => Match(2027, i, old, 1)).ToList(), now = [Match(2028, 0, league, 2), Match(2028, 7, league, 0)];
		string Kept() => string.Join(" ; ", SeasonHistory.Load().OrderBy(r => r.Season).Select(r => $"{r.Name} {r.Place}/{r.Teams} {r.Points}pts {r.Scorer?.Value.ToString() ?? "-"}"));
		void Update(params SeasonMatch[] matches) => SeasonHistory.Update(g.Data, alpha, [ada], [.. matches]);

		SeasonMatch Cup(ulong home, ulong away, int day, int homeGoals) => new(home, away, new DateTime(2027, 9, 1).AddDays(day), 0x7000, 2027, homeGoals, 1);
		ulong gamma = g.Teams["Gamma"];
		Same(true, SeasonHistory.Won(g.Memory, [Cup(beta, gamma, 0, 2), Cup(alpha, beta, 7, 3)], alpha), "finale gagnée");
		Same(false, SeasonHistory.Won(g.Memory, [Cup(beta, gamma, 0, 2), Cup(alpha, beta, 7, 0)], alpha), "finale perdue");
		Same(null, SeasonHistory.Won(g.Memory, [Cup(beta, gamma, 0, 2), Cup(alpha, beta, 7, 1)], alpha), "finale aux tirs au but : inconnu");
		Same(false, SeasonHistory.Won(g.Memory, [Cup(alpha, gamma, 0, 0), Cup(beta, gamma, 7, 3)], alpha), "éliminé avant la finale");
		Same(null, SeasonHistory.Won(g.Memory, [Cup(alpha, beta, 0, 2), Cup(beta, alpha, 7, 0)], alpha), "pas une coupe à élimination directe : inconnu");
		Same(true, SeasonHistory.Won(g.Memory, past, alpha), "championnat entier");

		Goals(2, 3);
		Update([.. past, .. now]);
		Same("2027/28 1/2 30pts - ; 2028/29 1/2 4pts 3", Kept(), "saison passée retrouvée, saison en cours");
		Update([.. past.Take(4), .. now]);
		Same("2027/28 1/2 30pts - ; 2028/29 1/2 4pts 3", Kept(), "matchs passés à moitié oubliés");

		ulong club = g.Memory.ReadPointer(alpha + 0x30), info = g.Memory.Alloc(0x60), records = g.Memory.Alloc(0x300);
		g.Memory.Put(club + 0xB0, info);
		g.Memory.Put(info + 0x50, records);
		g.Memory.Put(records + 0x229, (byte)0x1D);
		g.Memory.Put(records + 0x2A1, (byte)0x21);
		g.Memory.Put(records + 0x230, ada.Address + 0x288);
		g.Memory.Put(records + 0x248, (ushort)2027, (byte)53, (byte)72);
		g.Memory.Put(records + 0x2A8, ada.Address + 0x288);
		g.Memory.Put(records + 0x2B8, (ushort)2026, (byte)22);
		Same(null, SeasonHistory.Records(g.Data, alpha, 2027).Goals, "autre disposition du jeu : rien");
		g.Memory.Put(records + 0x2C9, (byte)0x23);
		Same(new SeasonBest(ada.Name, 72, ada.Uid), SeasonHistory.Records(g.Data, alpha, 2027).Goals, "record de buts de cette saison");
		Same(null, SeasonHistory.Records(g.Data, alpha, 2027).Assists, "record de passes d'une autre saison");
		g.Memory.Put(records + 0x248, (ushort)1999);
		Goals(1, 1);
		Update([.. now, Match(2028, 14, league, 1)]);
		Same("2027/28 1/2 30pts - ; 2028/29 1/2 7pts 3", Kept(), "le meilleur buteur est parti, le reste avance");
		Update(now[0]);
		Same("2027/28 1/2 30pts - ; 2028/29 1/2 3pts 1", Kept(), "ancienne sauvegarde rechargée");
		Update(Match(2029, 0, league, 1));
		Same("2027/28 1/2 30pts - ; 2028/29 1/2 3pts 1 ; 2029/30 1/2 3pts 1", Kept(), "nouvelle saison");
		typeof(GameData).GetProperty("SaveKey")!.SetValue(g.Data, "save:2");
		Update([.. past.Take(4), .. now]);
		Same(1, SeasonHistory.Load().Count(r => r.Save == "save:2"), "autre partie à part, sans la saison incomplète");
		Same(3, SeasonHistory.Load().Count(r => r.Save == "save:1"), "la première partie reste");

		File.WriteAllText(SeasonHistory.FilePath, "abîmé");
		bool refused = false;
		try { Update([.. now]); } catch (System.Text.Json.JsonException) { refused = true; }
		Same(true, refused, "fichier illisible signalé");
		Same("abîmé", File.ReadAllText(SeasonHistory.FilePath), "un fichier illisible n'est jamais écrasé");
	}
	finally
	{
		SeasonHistory.FilePath = usual;
		Directory.Delete(folder, true);
	}
});
Test("les clubs d'un championnat ne se mélangent pas avec ceux d'un autre pays qui a le même nom", g =>
{
	g.Memory.Put(g.Teams["Alpha"] + 0x50, 0x5000UL);
	g.Memory.Put(g.Teams["Beta"] + 0x50, 0x5000UL);
	g.Memory.Put(g.Teams["Gamma"] + 0x50, 0x6000UL);
	g.Data.LoadAsync().GetAwaiter().GetResult();
	string Names(ulong league) => string.Join(",", g.Data.ClubsIn(new CompRow { Address = league, Name = "Premier League" }).Select(c => c.Name).Order());
	Same("Alpha,Beta", Names(0x5000), "premier pays");
	Same("Gamma", Names(0x6000), "deuxième pays");
	Same(0x6000UL, g.Data.LeagueOf(g.Players["Ian"]), "championnat ouvert depuis la fiche du joueur");
	Same(g.Nations["England"], PlayerIdentity.ReadPrimaryNation(g.Memory, g.Players["Ben"]), "pays ouvert depuis la fiche du joueur");
	g.Memory.Put(g.Teams["Alpha"] + 0xD8, g.Nations["Spain"]);
	Same(g.Nations["Spain"], g.Data.NationOf(g.Teams["Alpha"], 0xD8), "pays ouvert depuis une autre page");
	Same(0UL, g.Data.NationOf(0, 0xD8), "sans pays");
});

Test("un motif est trouvé partout où il est, même avec des octets libres ou à cheval sur deux morceaux", g =>
{
	const int Chunk = 1048576;
	ulong start = g.Memory.Alloc(Chunk * 2);
	var regions = new[] { new MemoryRegion(start, Chunk * 2, IsWritable: true) };
	byte[] wanted = [0, 0, 0x41, 0x99, 0x42, 0x43, 0];
	foreach (ulong at in new ulong[] { 0, 9, Chunk - 3, Chunk * 2 - 7 })
	{
		g.Memory.Put(start + at, wanted);
	}
	g.Memory.Put(start + 500, [0, 0, 0x40, 0x99, 0x42, 0x43, 0]);
	List<ulong> found = PatternScanner.Scan(g.Memory, regions, Pattern.Parse("00 00 41 ?? 42 43 00"), 10);
	Same($"0,9,{Chunk - 3},{Chunk * 2 - 7}", string.Join(",", found.Select(a => a - start)), "endroits trouvés");
	Same(4, PatternScanner.Scan(g.Memory, regions, Pattern.Parse("41 ??"), 10).Count, "octet libre à la fin");
});

Test("les repères du jeu sont retenus, et recherchés à nouveau s'ils ne sont plus bons", g =>
{
	const string Club = ".?AVCLUB@db@@", Nation = ".?AVNATION@db@@";
	string memo = Path.Combine(Directory.CreateTempSubdirectory("squadeditor-reperes").FullName, "classes.txt");
	g.Memory.TryGetModule("game_plugin.dll", out MemoryRegion module);
	ulong club = Rtti.FindVtable(g.Memory, module, Club)!.Value, nation = Rtti.FindVtable(g.Memory, module, Nation)!.Value;
	try
	{
		Rtti.MemoFile = memo;
		Same(club, Rtti.FindVtable(g.Memory, module, Club), "première recherche");
		Same($"{Club}\t0\t{club - module.Start}", File.ReadAllText(memo).Trim(), "repère retenu");
		// A second copy further on, that a search never gives: getting it shows that the kept place was used.
		ulong copy = FakeMemory.ModuleData + 0xF000;
		byte[] locator = g.Memory.ReadBytes(g.Memory.Read<ulong>(club - 8), 24);
		BitConverter.GetBytes((uint)(copy - module.Start)).CopyTo(locator, 20);
		g.Memory.WriteBytes(copy, locator);
		g.Memory.WriteBytes(copy + 0x20, BitConverter.GetBytes(copy));
		File.WriteAllText(memo, $"{Club}\t0\t{copy + 0x28 - module.Start}");
		Same(copy + 0x28, Rtti.FindVtable(g.Memory, module, Club), "repère réutilisé");
		foreach (string wrong in new[] { $"{nation - module.Start}", "8", "99999999999", "abc", "" })
		{
			File.WriteAllText(memo, $"{Club}\t0\t{wrong}");
			Same(club, Rtti.FindVtable(g.Memory, module, Club), "mauvais repère : " + wrong);
			Same($"{Club}\t0\t{club - module.Start}", File.ReadAllText(memo).Trim(), "repère corrigé");
		}
	}
	finally
	{
		Rtti.MemoFile = null;
		Directory.Delete(Path.GetDirectoryName(memo)!, true);
	}
});
Test("les images : la liste des dossiers est gardée, et refaite quand un dossier change", _ =>
{
	DirectoryInfo temp = Directory.CreateTempSubdirectory("SquadEditorTests");
	try
	{
		string root = Path.Combine(temp.FullName, "graphics"), memo = Path.Combine(temp.FullName, "dossiers.txt");
		void Pack(string name, string xml, params string[] files)
		{
			Directory.CreateDirectory(Path.Combine(root, name));
			File.WriteAllText(Path.Combine(root, name, "config.xml"), $"<record><list>{xml}</list></record>");
			foreach (string file in files) File.WriteAllText(Path.Combine(root, name, file), "");
		}
		string Line(string from, string type) => $"<record from=\"{from}\" to=\"graphics/pictures/club/5/{type}\"/>";
		Pack("a", Line("grand", "logo") + Line("petit", "icon"), "grand.png", "petit.png");
		string? Logo() => Path.GetFileName(GraphicsIndex.Build(root, memo).FileOf("club:5"));
		Same("grand.png", Logo(), "le grand logo passe avant l'icône");
		Same(true, File.Exists(memo), "liste gardée");
		Same("grand.png", Logo(), "avec la liste gardée");
		Pack("b", Line("absent", "logo") + Line("nouveau", "logo") + Line("absent2", "logo"), "nouveau.jpg");
		Same("nouveau.jpg", Logo(), "nouveau pack vu, images absentes ignorées");
		File.WriteAllText(memo, root + "\nabîmé");
		Same("nouveau.jpg", Logo(), "liste abîmée refaite");
		// A config.xml changed in place does not date its folder: what it offers must still be read again.
		string config = Path.Combine(root, "b", "config.xml"), cache = Path.ChangeExtension(memo, ".bin");
		Same(true, File.Exists(cache), "contenu des packs gardé");
		File.WriteAllText(config, File.ReadAllText(config).Replace("nouveau", "disparu"));
		Same("grand.png", Logo(), "config.xml modifié relu");
		File.WriteAllBytes(cache, File.ReadAllBytes(cache)[..^9]);
		Same("grand.png", Logo(), "contenu coupé relu");
	}
	finally
	{
		temp.Delete(recursive: true);
	}
});

Test("les joueurs figés et les favoris restent dans leur partie", _ =>
{
	var s = new AppSettings();
	s.SetFrozen("save:1", ["player:5"]);
	s.SetShortlist("save:1", [5]);
	Same("player:5", string.Join(",", s.GetFrozen("save:1")), "figés de la partie 1");
	Same("5", string.Join(",", s.GetShortlist("save:1")), "favoris de la partie 1");
	Same("", string.Join(",", s.GetFrozen("save:2")), "figés d'une partie jamais modifiée");
	Same("", string.Join(",", s.GetShortlist("save:2")), "favoris d'une partie jamais modifiée");
	// Files from before the lists were kept by save: nothing is lost.
	var old = new AppSettings { FrozenUids = ["player:7"], ShortlistUids = [7] };
	Same("player:7", string.Join(",", old.GetFrozen("save:1")), "figés d'un ancien fichier");
	Same("7", string.Join(",", old.GetShortlist("save:1")), "favoris d'un ancien fichier");
});

Test("les réglages : enregistrés en entier, et un fichier abîmé est gardé à part", _ =>
{
	string folder = Directory.CreateTempSubdirectory("squadeditor-reglages").FullName, usual = AppSettings.FilePath, usualLog = ErrorLog.FilePath;
	AppSettings.FilePath = Path.Combine(folder, "SquadEditor", "settings.json");
	ErrorLog.FilePath = Path.Combine(folder, "errors.log");
	try
	{
		var s = new AppSettings();
		s.SetShortlist("save:1", [5, 6]);
		s.Save(); // the folder does not exist yet
		s.SetShortlist("save:1", [5, 6, 7]);
		s.Save();
		Same("5,6,7", string.Join(",", AppSettings.Load().GetShortlist("save:1")), "favoris relus");
		Same("settings.json", string.Join(",", Directory.GetFiles(Path.GetDirectoryName(AppSettings.FilePath)!).Select(Path.GetFileName)), "aucun fichier provisoire laissé");
		// Half a file left by an editor stopped while it was writing.
		File.WriteAllText(AppSettings.FilePath + ".tmp", "{\"Lang");
		Same("5,6,7", string.Join(",", AppSettings.Load().GetShortlist("save:1")), "l'ancien fichier reste bon");
		File.WriteAllText(AppSettings.FilePath, "abîmé");
		AppSettings.Load().Save();
		Same("abîmé", File.ReadAllText(AppSettings.FilePath + ".bad"), "fichier abîmé gardé à part");
	}
	finally
	{
		AppSettings.FilePath = usual;
		ErrorLog.FilePath = usualLog;
		Directory.Delete(folder, true);
	}
});

Test("un export vers un fichier ouvert ailleurs le dit, sans erreur, et marche une fois fermé", _ =>
{
	string file = Path.GetTempFileName();
	INavigator nav = System.Reflection.DispatchProxy.Create<INavigator, StatusOnly>();
	try
	{
		using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
		{
			Same(false, Build.TryExport(nav, () => File.WriteAllText(file, "x")), "fichier ouvert ailleurs");
			Same(true, ((StatusOnly)(object)nav).Last.StartsWith("The file could not be written."), "message affiché");
		}
		Same(true, Build.TryExport(nav, () => File.WriteAllText(file, "x")), "fichier fermé");
		Same("x", File.ReadAllText(file), "fichier écrit");
	}
	finally
	{
		File.Delete(file);
	}
});

Test("la recherche de mise à jour ne signale qu'une version plus récente, et n'ouvre que notre page", _ =>
{
	string? Newer(string current, params string[] tags) => UpdateCheck.NewerTag("[" + string.Join(",", tags.Select(t => $"{{\"tag_name\":\"{t}\"}}")) + "]", current);
	Same(null, Newer("1.0 beta", "v1.0-beta"), "même version");
	Same("v1.0", Newer("1.0 beta", "v1.0-beta", "v1.0"), "version finale après la bêta");
	Same("v1.0-beta2", Newer("1.0 beta", "v1.0-beta2", "v1.0-beta"), "bêta suivante");
	Same("v1.10", Newer("1.9", "v1.9", "v1.10", "v1.2"), "1.10 après 1.9, quel que soit l'ordre");
	Same(null, Newer("1.0", "v1.0.0", "v1.0-beta"), "1.0.0 est 1.0, une bêta est avant");
	Same(null, Newer("1.1", "v1.0"), "version locale en avance");
	Same(null, Newer("1.0 beta", "nightly"), "étiquette qui n'est pas une version");
	Same(null, Newer("1.0 beta"), "aucune version publiée");
	Same(null, Newer(SettingsWindow.AppVersion, "v0.1"), "version de l'éditeur lisible");
	Same(SettingsWindow.RepositoryUrl + "/releases/tag/v1.0%2F..%2Fx", UpdateCheck.PageUrl("v1.0/../x"), "adresse construite par l'éditeur");
});

Console.WriteLine();
Console.WriteLine(failed == 0 ? $"Tout est bon : {passed} tests réussis." : $"ATTENTION : {failed} test(s) raté(s), {passed} réussi(s).");
return failed == 0 ? 0 : 1;

/// <summary>A navigator that only keeps the last message of the status bar.</summary>
class StatusOnly : System.Reflection.DispatchProxy
{
	public string Last = "";

	protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args)
	{
		if (method?.Name == "SetStatus") Last = (string)args![0]!;
		return null;
	}
}
