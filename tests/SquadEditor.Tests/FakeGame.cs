using System.IO;
using System.Text;
using SquadEditor.App.Ui;
using SquadEditor.Core;
using SquadEditor.Core.Layout;
using SquadEditor.Core.Memory;

namespace SquadEditor.Tests;

/// <summary>Plain byte arrays in place of the game's memory: a module (code, then data) and a heap.</summary>
public sealed class FakeMemory : IMemory
{
	public const ulong ModuleStart = 0x7FF6_0000_0000, ModuleData = ModuleStart + 0x10000, HeapStart = 0x200_0000_0000;
	private readonly (MemoryRegion Region, byte[] Bytes)[] _regions =
	{
		(new MemoryRegion(ModuleStart, 0x10000, false), new byte[0x10000]),
		(new MemoryRegion(ModuleData, 0x10000, true), new byte[0x10000]),
		(new MemoryRegion(HeapStart, 0x300000, true), new byte[0x300000])
	};
	private static readonly byte[] Guard = Enumerable.Repeat((byte)0xCD, 16).ToArray();
	private readonly List<ulong> _guards = new();
	private ulong _heap = HeapStart + 0x1000, _reserved = HeapStart + 0x2C0000;

	private Span<byte> At(ulong address, int length)
	{
		foreach (var (r, bytes) in _regions)
		{
			if (address >= r.Start && address + (ulong)length <= r.End)
			{
				return bytes.AsSpan((int)(address - r.Start), length);
			}
		}
		return default;
	}

	public bool TryRead(ulong address, Span<byte> buffer)
	{
		Span<byte> from = At(address, buffer.Length);
		from.CopyTo(buffer);
		return from.Length == buffer.Length;
	}

	public bool TryWrite(ulong address, ReadOnlySpan<byte> data)
	{
		Span<byte> to = At(address, data.Length);
		if (to.Length != data.Length)
		{
			return false;
		}
		data.CopyTo(to);
		return true;
	}

	public IReadOnlyList<MemoryRegion> GetRegions() => _regions.Select(r => r.Region).ToList();

	public bool TryGetModule(string name, out MemoryRegion module)
	{
		module = new MemoryRegion(ModuleStart, 0x20000, false);
		return name == "game_plugin.dll";
	}

	/// <summary>Memory the editor reserves; null makes the reservation fail.</summary>
	public bool CanAllocate { get; set; } = true;

	public ulong Allocate(int size)
	{
		ulong at = _reserved;
		_reserved += 0x1000;
		return CanAllocate ? at : 0;
	}

	public ulong Alloc(int size)
	{
		ulong at = _heap;
		_heap += (ulong)(size + 31) / 16 * 16;
		_guards.Add(at + (ulong)size);
		this.WriteBytes(at + (ulong)size, Guard);
		return at;
	}

	/// <summary>Fails when something was written past the end of a list or an object.</summary>
	public void CheckGuards()
	{
		if (_guards.Any(g => !this.ReadBytes(g, Guard.Length).AsSpan().SequenceEqual(Guard)))
		{
			throw new Exception("écriture en dehors d'une liste ou d'une fiche");
		}
	}

	public void Put(ulong address, params object[] values)
	{
		foreach (object v in values)
		{
			byte[] bytes = v switch
			{
				ulong x => BitConverter.GetBytes(x),
				uint x => BitConverter.GetBytes(x),
				int x => BitConverter.GetBytes(x),
				ushort x => BitConverter.GetBytes(x),
				byte x => new[] { x },
				byte[] x => x,
				DateTime x => BitConverter.GetBytes((ushort)x.DayOfYear).Concat(BitConverter.GetBytes((ushort)x.Year)).ToArray(),
				_ => throw new ArgumentException(v.GetType().Name)
			};
			this.WriteBytes(address, bytes);
			address += (ulong)bytes.Length;
		}
	}

	/// <summary>Everything the editor can change, to compare before and after.</summary>
	public byte[] Snapshot() => _regions.SelectMany(r => r.Bytes).ToArray();
}

/// <summary>
/// A tiny FM27 save. The offsets are written out here on purpose, not taken from the editor:
/// a wrong offset in the editor or in fm27.json then fails a test.
/// Alpha: first team Ada (captain), Ben (vice), Cal, Dan, Leo (on loan from Gamma), 5 of 6 places; reserves Cal, Eli, 2 of 4.
/// Beta: Fay, Gus, Hal, full. Gamma: Ian, Jon, Leo, 3 of 8. Delta, a women's club: Kim. Max is a free agent.
/// Alpha is in England, Gamma in Denmark, the others in Spain. Everyone is Spanish but Ben, who is English.
/// </summary>
public sealed class FakeGame
{
	public static readonly DateTime Today = new(2027, 8, 15), ContractEnds = new(2030, 6, 30);
	public FakeMemory Memory { get; } = new();
	public GameData Data { get; }
	public Dictionary<string, ulong> Players { get; } = new();
	public Dictionary<string, ulong> Clubs { get; } = new();
	public Dictionary<string, ulong> Teams { get; } = new();
	public Dictionary<string, ulong> Nations { get; } = new();
	public ulong Permits { get; }
	/// <summary>The offers, by player: signed (Fay, Gus), to be confirmed (Ian, with bonuses), made (Dan), a loan (Jon).</summary>
	public Dictionary<string, ulong> Offers { get; } = new();
	public ulong AlphaSelection { get; }
	public ulong BetaSelection { get; }
	public Pool Contracts { get; }
	public Pool Loans { get; }
	public Pool Records { get; }

	private readonly Dictionary<string, ulong> _vtables = new();
	private ulong _module = FakeMemory.ModuleStart + 0x100;

	/// <summary>One of the game's object pools: a header in the module, one chunk of slots, the free ones chained.</summary>
	public sealed class Pool(FakeMemory m, ulong header, uint slotSize, uint count)
	{
		private readonly ulong _chunk = m.Alloc((int)(slotSize * count));
		private uint _used;
		public ulong Header => header;

		public ulong Take() => _chunk + _used++ * slotSize;

		public void Close()
		{
			ulong chunks = m.Alloc(8);
			m.Put(chunks, _chunk);
			for (uint i = _used; i < count; i++)
			{
				m.Put(_chunk + i * slotSize, i + 1 < count ? _chunk + (i + 1) * slotSize : 0UL);
			}
			m.Put(header, chunks, chunks + 8, chunks + 8, _used < count ? _chunk + _used * slotSize : 0UL, count - _used, _used, slotSize, count, count);
		}

		/// <summary>Free slots the header announces; fails unless the chain really holds that many.</summary>
		public uint CheckedFree()
		{
			GamePool pool = GamePool.ReadAt(m, header) ?? throw new Exception("la réserve du jeu est abîmée");
			uint chained = 0;
			for (ulong at = pool.FirstFree; at != 0 && chained <= count; at = m.ReadPointer(at))
			{
				chained++;
			}
			return chained == pool.Free ? pool.Free : throw new Exception($"{chained} places libres trouvées, {pool.Free} annoncées");
		}
	}

	public FakeGame()
	{
		using Stream json = typeof(GameData).Assembly.GetManifestResourceStream("SquadEditor.App.Layouts.fm27.json")!;
		GameLayout layout = GameLayout.Parse(new StreamReader(json).ReadToEnd());
		foreach (AnchorDef a in layout.Anchors)
		{
			AddType(a.TypeName!, a.ColOffset);
		}
		AddType(".?AVLOAN_CONTRACT@db@@");
		AddType(".?AVPREPARED_TACTICS_CREATOR_ARRAY@simatch@@");
		AddType(".?AVTRANSFER_MANAGER@@");
		AddType(".?AVFULL_TRANSFER_OFFER@@");
		AddType(".?AVLOAN_OFFER@@");
		AddType(".?AVFIXTURE_RESULT@sicomps@@");
		Contracts = new Pool(Memory, FakeMemory.ModuleData + 0x100, 0xC8, 16);
		Loans = new Pool(Memory, FakeMemory.ModuleData + 0x200, 0x100, 4);
		Records = new Pool(Memory, FakeMemory.ModuleData + 0x300, 0x20, 4);

		foreach (var (name, uid) in new[] { ("England", 765u), ("Scotland", 793u), ("Denmark", 764u), ("Spain", 796u) })
		{
			ulong nation = Nations[name] = Memory.Alloc(0x300);
			Memory.Put(nation, _vtables[".?AVNATION@db@@"]);
			Memory.Put(nation + 0x0C, uid);
			Memory.Put(nation + 0x18, Text(name));
		}
		foreach (string club in new[] { "Alpha", "Beta", "Gamma", "Delta" })
		{
			AddClub(club);
		}
		string[] names = { "Ada", "Ben", "Cal", "Dan", "Eli", "Fay", "Gus", "Hal", "Ian", "Jon", "Leo", "Kim", "Max" };
		string[] teams = { "Alpha", "Alpha", "Alpha", "Alpha", "Alpha 2", "Beta", "Beta", "Beta", "Gamma", "Gamma", "Gamma", "Delta", "" };
		for (int i = 0; i < names.Length; i++)
		{
			AddPlayer(names[i], teams[i], (uint)i);
		}
		SetList("Alpha", 6, "Ada", "Ben", "Cal", "Dan", "Leo");
		SetList("Alpha 2", 4, "Cal", "Eli");
		SetList("Beta", 3, "Fay", "Gus", "Hal");
		SetList("Gamma", 8, "Ian", "Jon", "Leo");
		SetList("Delta", 4, "Kim");
		Memory.Put(Teams["Alpha"] + 0x88, Block("Ada"), Block("Ben"));

		ulong loan = Loans.Take(), record = Records.Take();
		Memory.Put(loan, _vtables[".?AVLOAN_CONTRACT@db@@"], Block("Leo"), Teams["Alpha"], Teams["Alpha"], 5000);
		Memory.Put(loan + 0x44, Today.AddDays(-30), new DateTime(2028, 5, 31), Today.AddDays(-30));
		Memory.Put(loan + 0x54, (byte)7);
		Memory.Put(loan + 0x5D, (byte)19);
		Memory.Put(loan + 0xC0, 2_000_000);
		Memory.Put(record, loan);
		Memory.Put(Players["Leo"] + 0x338, record);
		Memory.Put(Players["Leo"] + 0x130, Teams["Alpha"]);

		AlphaSelection = AddSelection("Ada", "Ben", "Cal", "Dan");
		BetaSelection = AddSelection("Ada", "Fay", "Gus", "Hal");
		Permits = Memory.Alloc(0x800) + 0x718;
		Memory.Put(Permits - 0x718, _vtables[".?AVTRANSFER_MANAGER@@"]);
		SetPermits(("Cal", "Denmark", false), ("Dan", "England", false), ("Fay", "England", false), ("Gus", "England", false), ("Hal", "England", true));
		SetOffers();
		Contracts.Close();
		Loans.Close();
		Records.Close();

		Data = new GameData(Memory, new GameSession(Memory, layout));
		Data.LoadAsync().GetAwaiter().GetResult();
	}

	public ulong Block(string player) => Players[player] + 0x288;

	/// <summary>The contracts of the transfers to come, and where the game holds each.</summary>
	public Dictionary<string, (ulong Agreement, ulong Contract)> Futures { get; } = new();

	public ulong Contract(string player) => Memory.ReadPointer(Players[player] + 0x330);

	public PlayerRow Row(string player) => Data.Players.Single(p => p.Address == Players[player]);

	/// <summary>The players of a team's list in game memory, checked: "Ada Ben Cal".</summary>
	public string List(string team)
	{
		ulong header = Teams[team] + 0x38, begin = Memory.ReadPointer(header), end = Memory.ReadPointer(header + 8), capacity = Memory.ReadPointer(header + 16);
		if (end < begin || capacity < end)
		{
			throw new Exception($"liste de {team} abîmée");
		}
		var names = Players.ToDictionary(p => p.Value, p => p.Key);
		return string.Join(" ", Enumerable.Range(0, (int)(end - begin) / 8).Select(i => names[Memory.ReadPointer(begin + (ulong)i * 8)]));
	}

	public string AllLists() => string.Join(" | ", Teams.Keys.Select(List));

	/// <summary>The game's list of permits, checked: "Cal:Denmark Dan:England", with * for those that hold for a year.</summary>
	public string PermitList()
	{
		ulong begin = Memory.ReadPointer(Permits), end = Memory.ReadPointer(Permits + 8);
		var rows = Players.ToDictionary(p => Memory.Read<uint>(p.Value + 0x290), p => p.Key);
		var found = Enumerable.Range(0, (int)(end - begin) / 8).Select(i => Memory.ReadPointer(begin + (ulong)i * 8)).Select(p => (At: p, Row: Memory.Read<uint>(p + 8))).ToList();
		if (!found.SequenceEqual(found.OrderBy(p => p.Row)) || found.Select(p => p.At).Distinct().Count() != found.Count)
		{
			throw new Exception("liste des permis abîmée");
		}
		return string.Join(" ", found.Select(p => $"{rows[p.Row]}:{Nations.Single(n => n.Value == Memory.ReadPointer(p.At)).Key}{(Memory.Read<byte>(p.At + 0x16) == 1 ? "*" : "")}"));
	}

	/// <summary>The players whose own flag says they have a permit.</summary>
	public string PermitFlags() => string.Join(" ", Players.Where(p => (Memory.Read<byte>(p.Value + 0x2A0) & 4) != 0).Select(p => p.Key));

	private void SetPermits(params (string Player, string Nation, bool Year)[] permits)
	{
		ulong list = Memory.Alloc((permits.Length + 2) * 8);
		for (int i = 0; i < permits.Length; i++)
		{
			var (player, nation, year) = permits[i];
			ulong at = Memory.Alloc(0x18);
			Memory.Put(at, Nations[nation], Memory.Read<uint>(Players[player] + 0x290), (ushort)12, (ushort)3, (ushort)2026, year ? Today.AddDays(-30) : new DateTime(1900, 1, 1), (byte)(year ? 1 : 0), (byte)0);
			Memory.Put(list + (ulong)i * 8, at);
			Memory.Put(Players[player] + 0x2A0, (byte)0x15);
		}
		Memory.Put(Permits, list, list + (ulong)permits.Length * 8, list + (ulong)(permits.Length + 2) * 8);
	}

	private void SetOffers()
	{
		var offers = new (string Player, string From, string To, uint Fee, byte State)[]
		{
			("Fay", "Beta", "Alpha", 5_000_000, 19), ("Ian", "Gamma", "Alpha 2", 8_000_000, 18), ("Gus", "Beta", "Gamma", 1_000_000, 19), ("Dan", "Alpha", "Beta", 2_000_000, 20), ("Jon", "Gamma", "Alpha", 3_000, 19)
		};
		// The first place of the list is empty, as in a career just started.
		ulong manager = Permits - 0x718, list = Memory.Alloc((offers.Length + 1) * 8), due = Memory.Alloc(offers.Length * 8), dues = 0;
		for (int i = 0; i < offers.Length; i++)
		{
			var (player, from, to, fee, state) = offers[i];
			ulong at = Offers[player] = Memory.Alloc(0xD0);
			uint number = (uint)i + 1;
			Memory.Put(at, _vtables[player == "Jon" ? ".?AVLOAN_OFFER@@" : ".?AVFULL_TRANSFER_OFFER@@"]);
			Memory.Put(at + 0x38, Block(player), Teams[to], Teams[to], Teams[from], fee, number);
			Memory.Put(at + 0x7C, Today);
			Memory.Put(at + 0x8D, state);
			Memory.Put(list + number * 8, at);
			// First an agreement for an offer that is over (number 0), then the one of this offer.
			ulong contract = Memory.Alloc(0xC8), old = Memory.Alloc(0x40), agreed = Memory.Alloc(0x40), agreements = Memory.Alloc(16), holder = Memory.Alloc(24);
			Memory.Put(contract, 0x1234UL, Block(player), Teams[to], Teams[to], 700);
			Memory.Put(contract + 0x44, Today, ContractEnds.AddYears(3));
			Memory.Put(agreed + 0x10, contract);
			Memory.Put(agreed + 0x28, number);
			Memory.Put(agreements, old, agreed);
			Memory.Put(holder, agreements, agreements + 16, agreements + 16);
			Memory.Put(Players[player] + 0x328, holder);
			Futures[player] = (agreed, contract);
			if (state == 19)
			{
				ulong move = Memory.Alloc(16);
				Memory.Put(move, Block(player), Today.AddDays(100 + i), number);
				Memory.Put(due + dues++ * 8, move);
			}
		}
		ulong extras = Memory.Alloc(0xD0), bonus = Memory.Alloc(8);
		Memory.Put(extras + 0x18, bonus, bonus + 8, bonus + 8);
		Memory.Put(Offers["Ian"] + 0xA8, extras);
		Memory.Put(manager + 0x20, list, list + (ulong)(offers.Length + 1) * 8, list + (ulong)(offers.Length + 1) * 8);
		Memory.Put(manager + 0x50, due, due + dues * 8, due + (ulong)offers.Length * 8);
	}

	private void AddType(string name, uint colOffset = 0)
	{
		// The MSVC type information Rtti.FindVtable looks for: descriptor, locator, then the vtable after a pointer to it.
		ulong descriptor = _module, locator = descriptor + 0x60, vtable = locator + 0x28;
		byte[] text = Encoding.ASCII.GetBytes(name + "\0");
		Raw(descriptor + 16, text);
		Raw(locator, new[] { 1u, colOffset, 0u, (uint)(descriptor - FakeMemory.ModuleStart), 0u, (uint)(locator - FakeMemory.ModuleStart) }.SelectMany(BitConverter.GetBytes).ToArray());
		Raw(vtable - 8, BitConverter.GetBytes(locator));
		_vtables[name] = vtable;
		_module += 0x100;
	}

	private void Raw(ulong address, byte[] bytes) => Memory.WriteBytes(address, bytes);

	private ulong Text(string text)
	{
		byte[] bytes = Encoding.UTF8.GetBytes(text);
		ulong at = Memory.Alloc(4 + bytes.Length);
		Memory.Put(at, bytes.Length, bytes);
		return at;
	}

	private void AddClub(string name)
	{
		ulong club = Clubs[name] = Memory.Alloc(0x200), finance = Memory.Alloc(0x900);
		string[] teams = name == "Alpha" ? new[] { name, name + " 2" } : new[] { name };
		ulong list = Memory.Alloc(teams.Length * 8);
		for (int i = 0; i < teams.Length; i++)
		{
			ulong team = Teams[teams[i]] = Memory.Alloc(0x200);
			Memory.Put(team + 0x30, club);
			Memory.Put(list + (ulong)i * 8, team);
		}
		Memory.Put(club, _vtables[".?AVCLUB@db@@"]);
		Memory.Put(club + 0x0C, (uint)(700 + Clubs.Count));
		Memory.Put(club + 0x18, list, list + (ulong)teams.Length * 8, list + (ulong)teams.Length * 8);
		Memory.Put(club + 0xB9, (byte)(name == "Delta" ? 1 : 0));
		Memory.Put(club + 0xC8, Text(name));
		Memory.Put(club + 0xE8, Nations[name == "Alpha" ? "England" : name == "Gamma" ? "Denmark" : "Spain"]);
		Memory.Put(club + 0x150, finance);
		Memory.Put(finance + 0x0C, 50_000_000);
		Memory.Put(finance + 0x7C4, 30_000_000, 30_000_000);
		Memory.Put(finance + 0x7D0, 50, 30_000_000);
	}

	private void AddPlayer(string name, string team, uint index)
	{
		ulong player = Players[name] = Memory.Alloc(0x400), first = Memory.Alloc(8), last = Memory.Alloc(8), relations = Memory.Alloc(24), entries = Memory.Alloc(48);
		Memory.Put(first, Text(name));
		Memory.Put(last, Text("Test"));
		Memory.Put(player, _vtables[".?AVACTUAL_PLAYER@db@@"]);
		Memory.Put(player + 0x150, (byte)(name == "Jon" ? 20 : 1));
		Memory.Put(player + 0x15C, (byte)(name == "Jon" ? 1 : 20));
		Memory.Put(player + 0x200, Today);
		Memory.Put(player + 0x264, (ushort)(120 + index), (ushort)(150 + index));
		Memory.Put(player + 0x290, 5000 + index, 90000 + index);
		Memory.Put(player + 0x2A0, (byte)0x11);
		Memory.Put(player + 0x2D8, first, last);
		Memory.Put(player + 0x2F0, Nations[name == "Ben" ? "England" : "Spain"]);
		Memory.Put(relations, entries, entries, entries + 48);
		Memory.Put(player + 0x300, relations);
		Memory.Put(player + 0x310, new DateTime(2000, 1, 1));
		if (team == "")
		{
			return;
		}
		ulong contract = Contracts.Take();
		Memory.Put(player + 0x130, Teams[team]);
		Memory.Put(player + 0x330, contract);
		Memory.Put(contract, 0x1234UL, player + 0x288, Teams[team], Teams[team], 10000 + (int)index);
		Memory.Put(contract + 0x26, (byte)1);
		Memory.Put(contract + 0x44, Today.AddYears(-1), ContractEnds, Today.AddYears(-1));
		Memory.Put(contract + 0x54, (byte)3);
		Memory.Put(contract + 0x57, (byte)3);
		Memory.Put(contract + 0x5D, (byte)(index + 1));
	}

	/// <summary>A match result as the game keeps it; 255 goals when there is no score.</summary>
	public void AddResult(ulong home, ulong away, DateTime date, ulong competition, int season, byte homeGoals, byte awayGoals)
	{
		ulong at = Memory.Alloc(0x80), name = Memory.Alloc(0x20);
		Memory.Put(name + 0x18, competition);
		Memory.Put(at, _vtables[".?AVFIXTURE_RESULT@sicomps@@"], home, away);
		Memory.Put(at + 0x20, name);
		Memory.Put(at + 0x30, (ushort)season, (byte)3); // the byte after the season is something else
		Memory.Put(at + 0x4C, date);
		Memory.Put(at + 0x64, homeGoals);
		Memory.Put(at + 0x69, awayGoals);
	}

	private void SetList(string team, int places, params string[] players)
	{
		ulong at = Memory.Alloc(places * 8);
		Memory.Put(at, players.Select(p => (object)Players[p]).ToArray());
		Memory.Put(Teams[team] + 0x38, at, at + (ulong)players.Length * 8, at + (ulong)places * 8);
	}

	private ulong AddSelection(params string[] players)
	{
		ulong at = Memory.Alloc(0x28 + 26 * 4), list = Memory.Alloc(16);
		Memory.Put(at, _vtables[".?AVPREPARED_TACTICS_CREATOR_ARRAY@simatch@@"], list, list + 16, list + 16);
		Memory.Put(at + 0x28, Enumerable.Range(0, 26).Select(i => (object)(i < players.Length ? Memory.Read<uint>(Players[players[i]] + 0x290) : 0xFFFFFFFF)).ToArray());
		return at;
	}
}
