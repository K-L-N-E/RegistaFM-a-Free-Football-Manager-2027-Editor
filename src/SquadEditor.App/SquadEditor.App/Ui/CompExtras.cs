using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SquadEditor.Core.Editing;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>One squad rule of a competition, read from memory (FM27, offsets from FMLibreEditor).</summary>
public sealed class SquadRuleInfo
{
	public string Label { get; init; } = "";
	public string Limit { get; init; } = "";
	public string Condition { get; init; } = "";
	public string ValueText => Condition.Length > 0 ? $"{Limit}  ·  {Condition}" : Limit;
}

/// <summary>League data of one competition: started league-stage settings, prize money and substitution rule.</summary>
public sealed class StagePrizeInfo
{
	public ulong SettingsAddress { get; init; }
	public uint Win { get; init; }
	public uint Win2 { get; init; }
	public uint Draw { get; init; }
	public uint Loss { get; init; }
	public ulong PositionsAddress { get; init; }
	public IReadOnlyList<uint> Positions { get; init; } = Array.Empty<uint>();
	/// <summary>All started league-stage settings of the competition (placeholders excluded).</summary>
	public IReadOnlyList<ulong> AllSettings { get; init; } = Array.Empty<ulong>();
	/// <summary>The substitution rule number, -1 when the stages disagree, -2 when none found.</summary>
	public int SubsRule { get; init; } = -2;
	public bool HasData => Win > 0 || Draw > 0 || Loss > 0 || Positions.Count > 0;
}

/// <summary>One of the game's 92 substitution rules (table read from the game code by FMLibreEditor).</summary>
public readonly record struct SubRule(byte Named, byte Used, byte Windows, byte ExtraTime, bool Varies);

/// <summary>
/// Extra competition data found by RTTI class (sicomps objects):
/// - squad rules: db::COMP+0xB0 → sicomps::ACTUAL_COMP → record 'fxri' → nation's fixture rule set → rules list;
/// - league prize money and substitution rule: sicomps::LEAGUE_STAGE (+0x70 competition, +0xF0 settings);
/// - matches: sicomps::FIXTURE (+0x20 entry, entry+0x18 competition, +0x3E substitution rule byte).
/// Offsets: tozmoz/FMLibreEditor (profiles/fm27/layout.toml, docs/recon/fm27-*.md).
/// </summary>
public static class CompExtras
{
	private static bool IsUserPointer(ulong p) => p > 0x10000 && p < 0x00007FFF00000000UL;
	private const uint MaxAmount = 200_000_000;
	private static string Hex(byte[] bytes) => string.Join(" ", bytes.Select(b => b.ToString("X2")));

	// ---------------------------------------------------------------- squad rules

	private static readonly Dictionary<string, (string Tr, string En)> RuleLabels = new()
	{
		["max_squad_size"] = ("Kadro büyüklüğü üst sınırı", "Max squad size"),
		["all_foreign_players_in_squad"] = ("Yabancı oyuncu üst sınırı (kadro)", "Max foreign players in squad"),
		["foreign_over_24_players_in_squad"] = ("24 yaş üstü yabancı üst sınırı", "Max foreign players over 24"),
		["under_23_national_players_in_squad"] = ("23 yaş altı yerli alt sınırı", "Min national players under 23"),
		["goalkeepers_in_squad"] = ("Kaleci üst sınırı", "Max goalkeepers in squad"),
		["domestic_goalkeepers_in_squad"] = ("Yerli kaleci alt sınırı", "Min domestic goalkeepers"),
		["homegrown_players_0_21_from_nation"] = ("Ülkede yetişmiş (0-21) alt sınırı", "Min homegrown players (0-21)"),
		["over_23_players_in_match_squad"] = ("Maç kadrosunda 23 yaş üstü üst sınırı", "Max over-23 in match squad"),
		["over_23_players_in_squad"] = ("Kadroda 23 yaş üstü üst sınırı", "Max over-23 players in squad"),
		["over_22_players_in_match_squad"] = ("Maç kadrosunda 22 yaş üstü üst sınırı", "Max over-22 in match squad"),
		["players_aged_between_18_and_21_in_match_squad"] = ("Maç kadrosunda 18-21 yaş arası", "Players aged 18-21 in match squad"),
		["domestic_players_on_ft_contract_in_squad"] = ("Tam sözleşmeli yerli oyuncular", "Domestic players on full contract in squad"),
	};

	private static string RuleLabel(int kind, Dictionary<int, string> kinds)
	{
		if (!kinds.TryGetValue(kind, out string? name) || name.Length == 0)
		{
			return Build.T("Kural #", "Rule #") + kind;
		}
		if (RuleLabels.TryGetValue(name, out var t))
		{
			return Build.T(t.Tr, t.En);
		}
		string pretty = name.Replace('_', ' ');
		return pretty.Length > 0 ? char.ToUpperInvariant(pretty[0]) + pretty.Substring(1) : "Rule " + kind;
	}

	private static readonly object KindsGate = new();
	private static IMemory? _kindsMemory;
	private static Dictionary<int, string>? _kinds;

	/// <summary>The game's table of rule kinds (kind number → name like "max_squad_size"), cached per process memory.</summary>
	private static Dictionary<int, string> ReadKinds(IMemory m)
	{
		lock (KindsGate)
		{
			if (ReferenceEquals(_kindsMemory, m) && _kinds != null) return _kinds;
			_kinds = ScanKinds(m);
			_kindsMemory = m;
			return _kinds;
		}
	}

	private static Dictionary<int, string> ScanKinds(IMemory m)
	{
		var map = new Dictionary<int, string>();
		try
		{
			if (!m.TryGetModule("game_plugin.dll", out MemoryRegion module)) return map;
			var regions = PatternScanner.Clip(m.GetRegions(), module).ToList();
			byte[] pat = Encoding.ASCII.GetBytes("all_foreign_players_in_squad\0");
			foreach (ulong hit in PatternScanner.Scan(m, regions, Pattern.Parse(Hex(pat)), 8))
			{
				if (m.Read<byte>(hit - 1) != 0) continue;
				ulong nameAddr = hit;
				byte[] ptr = BitConverter.GetBytes(nameAddr);
				bool anchored = false;
				foreach (ulong at in PatternScanner.Scan(m, regions, Pattern.Parse(Hex(ptr)), 32))
				{
					anchored = true;
					// The table is a run of 16-byte entries {name pointer, number}; walk both ways.
					for (int dir = -1; dir <= 1; dir += 2)
					{
						for (int step = 0; step <= 600; step++)
						{
							long off = (long)at + (long)dir * step * 16;
							if (off < (long)module.Start) break;
							ulong e = (ulong)off;
							try
							{
								ulong bp = m.ReadPointer(e);
								if (bp < module.Start || bp >= module.Start + module.Size) break;
								ulong num = m.ReadPointer(e + 8);
								if (num > 65535) break;
								byte[] raw = m.ReadBytes(bp, 96);
								int end = Array.IndexOf(raw, (byte)0);
								if (end <= 0) break;
								bool ascii = true;
								for (int i = 0; i < end; i++) if (raw[i] < 0x20 || raw[i] > 0x7E) { ascii = false; break; }
								if (!ascii) break;
								map.TryAdd((int)num, Encoding.ASCII.GetString(raw, 0, end));
							}
							catch (MemoryAccessException) { break; }
						}
					}
					break;
				}
				if (anchored) break;
			}
		}
		catch (MemoryAccessException) { }
		catch (Exception ex) { ErrorLog.Write(ex); }
		return map;
	}

	private static List<(uint Key, ulong ValuePtr)> RecordEntries(IMemory m, ulong header)
	{
		var list = new List<(uint, ulong)>();
		ulong begin = m.ReadPointer(header), end = m.ReadPointer(header + 8);
		if (!IsUserPointer(begin) || end <= begin || end - begin > 0x4000 || (end - begin) % 16 != 0) return list;
		for (ulong p = begin; p < end; p += 16)
		{
			list.Add((m.Read<uint>(p), m.ReadPointer(p + 8)));
		}
		return list;
	}

	/// <summary>The fixture rules a competition is played by this season; 0 when not found.</summary>
	internal static ulong FixtureRules(IMemory m, ulong compAddress)
	{
		ulong actual = m.ReadPointer(compAddress + 0xB0);
		if (!IsUserPointer(actual)) return 0;
		if (m.ReadPointer(actual + 0x120) != compAddress) return 0;

		uint fxKey = KeyOf("fxri");
		ulong valuePtr = 0;
		foreach (var (key, vp) in RecordEntries(m, actual + 0x38))
		{
			if (key == fxKey) { valuePtr = vp; break; }
		}
		if (!IsUserPointer(valuePtr)) return 0;
		int index = (int)(m.ReadPointer(valuePtr + 8) & 0xFFFFFFFF);
		if (index < 0 || index > 1000) return 0;

		ulong group = m.ReadPointer(actual + 0x370);
		if (!IsUserPointer(group)) return 0;
		ulong nationRules = m.ReadPointer(group + 0x1E0);
		if (!IsUserPointer(nationRules)) return 0;
		ulong fb = m.ReadPointer(nationRules + 0x60), fe = m.ReadPointer(nationRules + 0x68);
		if (!IsUserPointer(fb) || fe <= fb || fe - fb > 0x2000 || (fe - fb) % 8 != 0) return 0;
		int setCount = (int)((fe - fb) / 8);
		if (index >= setCount) return 0;
		ulong set = m.ReadPointer(fb + (ulong)(index * 8));
		if (!IsUserPointer(set)) return 0;
		return set;
	}

	/// <summary>Reads the squad rules of the competition at <paramref name="compAddress"/>; empty when none found.</summary>
	public static List<SquadRuleInfo> ReadRules(IMemory m, ulong compAddress, Func<uint, string>? compName)
	{
		var result = new List<SquadRuleInfo>();
		try
		{
			ulong set = FixtureRules(m, compAddress);
			if (set == 0) return result;

			ulong listHeader = m.ReadPointer(set + 0x70);
			if (!IsUserPointer(listHeader)) return result;
			ulong rb = m.ReadPointer(listHeader), re = m.ReadPointer(listHeader + 8);
			if (!IsUserPointer(rb) || re <= rb || re - rb > 0x2000 || (re - rb) % 8 != 0) return result;
			int ruleCount = (int)((re - rb) / 8);
			var kinds = ReadKinds(m);
			uint compUid = m.Read<uint>(compAddress + 0x0C);
			uint tfrd = KeyOf("tfrd");
			for (int i = 0; i < ruleCount; i++)
			{
				ulong rulePtr = m.ReadPointer(rb + (ulong)(i * 8));
				if (!IsUserPointer(rulePtr)) continue;
				uint cond = m.Read<uint>(rulePtr);
				uint condComp = m.Read<uint>(rulePtr + 4);
				int value = m.Read<int>(rulePtr + 0x18);
				ushort kind = m.Read<ushort>(rulePtr + 0x1C);
				sbyte cmp = m.Read<sbyte>(rulePtr + 0x1E);
				if (value < 0 || value > 999) continue; // wages/fees are not player counts
				if (cond != 0 && cond != tfrd) continue;
				if (cond == tfrd && condComp != compUid) continue; // rule for another competition of the same set
				string limit = cmp >= 0
					? Build.F("en az {0}", "at least {0}", value)
					: Build.F("en fazla {0}", "at most {0}", value);
				string condText = cond == tfrd ? Build.F("#{0} turnuvasının takımları", "teams of competition #{0}", condComp) : "";
				result.Add(new SquadRuleInfo { Label = RuleLabel(kind, kinds), Limit = limit, Condition = condText });
			}
		}
		catch (MemoryAccessException) { }
		return result;
	}

	/// <summary>The key as the game holds it: the first character in the highest byte (matches a little-endian read).</summary>
	private static uint KeyOf(string fourcc)
	{
		return BinaryPrimitives.ReadUInt32BigEndian(Encoding.ASCII.GetBytes(fourcc));
	}

	// ---------------------------------------------------------------- substitution rules

	/// <summary>The game's substitution rule table (named, used, stoppages, extra time, varies).</summary>
	public static readonly SubRule[] SubsTable =
	{
		new(7, 3, 0, 0, false), new(5, 3, 0, 0, false), new(3, 3, 0, 0, false), new(5, 3, 0, 0, false),
		new(7, 3, 0, 0, false), new(4, 3, 0, 0, false), new(4, 3, 0, 0, false), new(6, 3, 0, 0, false),
		new(12, 3, 0, 0, false), new(7, 7, 0, 0, false), new(9, 3, 0, 0, false), new(5, 3, 0, 0, false),
		new(5, 3, 0, 0, false), new(5, 3, 0, 0, false), new(5, 3, 0, 0, false), new(6, 3, 0, 0, false),
		new(8, 5, 0, 0, false), new(9, 5, 0, 0, false), new(15, 15, 0, 0, false), new(0, 0, 0, 0, false),
		new(7, 5, 0, 0, false), new(7, 4, 0, 0, false), new(5, 3, 0, 0, true), new(5, 5, 0, 0, false),
		new(9, 6, 0, 0, false), new(11, 3, 0, 0, false), new(9, 4, 0, 0, false), new(6, 3, 0, 0, false),
		new(10, 10, 0, 0, true), new(4, 4, 0, 0, false), new(7, 6, 0, 0, false), new(5, 5, 0, 0, false),
		new(7, 5, 0, 0, false), new(12, 6, 0, 0, false), new(9, 3, 0, 0, false), new(12, 7, 0, 0, false),
		new(12, 8, 0, 0, false), new(12, 9, 0, 0, false), new(12, 10, 0, 0, false), new(12, 11, 0, 0, false),
		new(12, 12, 0, 0, false), new(10, 3, 0, 0, false), new(5, 5, 0, 0, false), new(9, 3, 0, 0, false),
		new(7, 3, 0, 0, false), new(12, 3, 0, 0, false), new(11, 6, 0, 0, false), new(9, 7, 0, 0, false),
		new(12, 5, 0, 0, false), new(9, 5, 0, 0, false), new(12, 4, 0, 0, false), new(7, 5, 0, 0, false),
		new(7, 3, 0, 0, false), new(5, 5, 0, 0, false), new(12, 4, 3, 0, false), new(9, 6, 0, 3, false),
		new(7, 5, 3, 0, false), new(12, 5, 0, 0, false), new(9, 5, 3, 0, false), new(10, 5, 3, 0, false),
		new(10, 5, 3, 0, false), new(12, 5, 3, 0, false), new(7, 5, 3, 0, false), new(9, 5, 3, 0, false),
		new(11, 5, 0, 0, false), new(11, 10, 0, 0, false), new(10, 5, 0, 0, false), new(12, 5, 3, 0, false),
		new(10, 5, 0, 0, false), new(11, 5, 3, 0, false), new(11, 5, 0, 0, false), new(6, 5, 3, 0, false),
		new(6, 5, 0, 0, false), new(15, 5, 3, 0, false), new(15, 5, 0, 0, false), new(15, 5, 3, 0, false),
		new(7, 3, 3, 0, false), new(7, 3, 3, 0, false), new(5, 5, 3, 0, false), new(11, 5, 3, 0, false),
		new(7, 4, 0, 0, false), new(12, 7, 3, 0, false), new(15, 6, 3, 0, false), new(12, 6, 3, 0, false),
		new(15, 6, 0, 0, false), new(9, 7, 3, 0, false), new(10, 10, 0, 0, false), new(9, 7, 3, 0, false),
		new(7, 7, 3, 0, false), new(9, 9, 0, 0, false), new(9, 9, 3, 0, false), new(5, 5, 0, 0, false),
	};

	public static bool SubRuleOffered(int number)
	{
		return number >= 0 && number < SubsTable.Length && SubsTable[number].Named > 0 && !SubsTable[number].Varies;
	}

	/// <summary>Readable text of a substitution rule, e.g. "5 remplacements (9 sur la feuille, en 3 arrêts)".</summary>
	public static string SubRuleText(int number)
	{
		if (number < 0 || number >= SubsTable.Length) return Build.T("Bilinmeyen kural", "Unknown rule") + $" #{number}";
		SubRule r = SubsTable[number];
		string s = Build.F("{0} adlı, {1} kullanılan", "{0} named, {1} used", r.Named, r.Used);
		if (r.Windows > 0) s += Build.F(", {0} duraklamada", ", in {0} stoppages", r.Windows);
		if (r.ExtraTime > 0) s += Build.F(", uzatmada +{0}", ", {0} more in extra time", r.ExtraTime);
		return s;
	}

	// ---------------------------------------------------------------- stage scan (prizes + subs)

	/// <summary>
	/// All competitions' started league-stage data (prizes, subs rule), scanned by class sicomps::LEAGUE_STAGE.
	/// Not cached: the page gets fresh values after an edit or an undo.
	/// </summary>
	public static Task<Dictionary<ulong, StagePrizeInfo>> Prizes(IMemory m) => Task.Run(() => ScanStages(m));

	private sealed class CompAccum
	{
		public List<ulong> Settings = new();
		public List<byte> Subs = new();
		public StagePrizeInfo? Best;
	}

	private static readonly object StagesGate = new();
	private static (IMemory? Memory, IReadOnlyList<ulong> Found, DateTime At) _stages;

	/// <summary>The league stages of the game. The search reads all its memory, so it serves the pages opened within a minute; those freed since are left out.</summary>
	private static IReadOnlyList<ulong> Stages(IMemory m, ulong vtable)
	{
		lock (StagesGate)
		{
			if (!ReferenceEquals(_stages.Memory, m) || DateTime.UtcNow - _stages.At > TimeSpan.FromMinutes(1))
			{
				_stages = (m, ObjectScanner.FindObjects(m, vtable, 20000), DateTime.UtcNow);
			}
			return _stages.Found.Where(s => { Span<byte> now = stackalloc byte[8]; return m.TryRead(s, now) && BitConverter.ToUInt64(now) == vtable; }).ToList();
		}
	}

	private static Dictionary<ulong, StagePrizeInfo> ScanStages(IMemory m)
	{
		var map = new Dictionary<ulong, StagePrizeInfo>();
		try
		{
			if (!m.TryGetModule("game_plugin.dll", out MemoryRegion module)) return map;
			ulong? vtable = Rtti.FindVtable(m, module, ".?AVLEAGUE_STAGE@sicomps@@", 0);
			if (vtable == null) return map;
			IReadOnlyList<ulong> stages = Stages(m, vtable.Value);
			uint nullId = KeyOf("NULL");
			var accums = new Dictionary<ulong, CompAccum>();
			foreach (ulong stage in stages)
			{
				try
				{
					// Placeholder stages ('NULL') keep the default rule 1 and must not count.
					if (m.Read<uint>(stage + 0x48) == nullId) continue;
					ulong comp = m.ReadPointer(stage + 0x70);
					ulong settings = m.ReadPointer(stage + 0xF0);
					if (!IsUserPointer(comp) || !IsUserPointer(settings)) continue;
					if (!accums.TryGetValue(comp, out CompAccum? acc))
					{
						acc = new CompAccum();
						accums[comp] = acc;
					}
					if (!acc.Settings.Contains(settings))
					{
						acc.Settings.Add(settings);
						byte subs = m.Read<byte>(settings + 0x146);
						if (subs < SubsTable.Length) acc.Subs.Add(subs);
					}
					uint win = m.Read<uint>(settings + 0x148);
					uint win2 = m.Read<uint>(settings + 0x14C);
					uint draw = m.Read<uint>(settings + 0x150);
					uint loss = m.Read<uint>(settings + 0x154);
					if (win > MaxAmount || win2 > MaxAmount || draw > MaxAmount || loss > MaxAmount) continue;
					var positions = new List<uint>();
					ulong b = m.ReadPointer(settings + 0x1E0), e = m.ReadPointer(settings + 0x1E8);
					ulong pb = 0;
					if (IsUserPointer(b) && e > b && e - b <= 60 * 4 && (e - b) % 4 == 0)
					{
						pb = b;
						for (ulong p = b; p < e; p += 4) positions.Add(m.Read<uint>(p));
					}
					var info = new StagePrizeInfo { SettingsAddress = settings, Win = win, Win2 = win2, Draw = draw, Loss = loss, PositionsAddress = pb, Positions = positions };
					if (!info.HasData) continue;
					if (acc.Best == null || (positions.Count > 0 && acc.Best.Positions.Count == 0))
					{
						acc.Best = info;
					}
				}
				catch (MemoryAccessException) { }
			}
			foreach (var (comp, acc) in accums)
			{
				int subs = acc.Subs.Count == 0 ? -2 : (acc.Subs.Distinct().Count() == 1 ? acc.Subs[0] : -1);
				StagePrizeInfo? best = acc.Best;
				map[comp] = new StagePrizeInfo
				{
					SettingsAddress = best?.SettingsAddress ?? acc.Settings[0],
					Win = best?.Win ?? 0,
					Win2 = best?.Win2 ?? 0,
					Draw = best?.Draw ?? 0,
					Loss = best?.Loss ?? 0,
					PositionsAddress = best?.PositionsAddress ?? 0,
					Positions = best?.Positions ?? Array.Empty<uint>(),
					AllSettings = acc.Settings,
					SubsRule = subs
				};
			}
		}
		catch (MemoryAccessException) { }
		catch (Exception ex) { ErrorLog.Write(ex); }
		return map;
	}

	// ---------------------------------------------------------------- prize money write

	/// <summary>The same prize amounts as the game holds them now (they move after a save or an undo).</summary>
	public static StagePrizeInfo RereadPrizes(IMemory m, StagePrizeInfo p) => new()
	{
		SettingsAddress = p.SettingsAddress,
		Win = m.Read<uint>(p.SettingsAddress + 0x148),
		Win2 = m.Read<uint>(p.SettingsAddress + 0x14C),
		Draw = m.Read<uint>(p.SettingsAddress + 0x150),
		Loss = m.Read<uint>(p.SettingsAddress + 0x154),
		PositionsAddress = p.PositionsAddress,
		Positions = p.Positions.Select((_, i) => m.Read<uint>(p.PositionsAddress + (ulong)(i * 4))).ToList(),
		AllSettings = p.AllSettings,
		SubsRule = p.SubsRule
	};

	/// <summary>
	/// Writes new league prize amounts (per win, per draw, per loss, by position) to every started league-stage
	/// settings of the competition. Null amounts are left unchanged. Each write goes through the undo history.
	/// Only real writes are counted; Failed is the number of amounts the game memory refused.
	/// </summary>
	public static (int Fields, int Places, int Failed) ApplyPrizes(IMemory m, EditHistory history, StagePrizeInfo info, uint? win, uint? draw, uint? loss, IReadOnlyList<(int Index, uint Value)> positions, string entityLabel)
	{
		int fields = 0, places = 0, failed = 0;
		using (history.BeginBatch($"{entityLabel}: {Build.T("Lig primleri", "League prize money")}"))
		{
			void PutU32(ulong addr, uint value, string fieldLabel, ref int counter)
			{
				try
				{
					uint old = m.Read<uint>(addr);
					if (old == value) return;
					history.Apply(m, addr, BitConverter.GetBytes(value), new EditInfo(entityLabel, fieldLabel, Money.Format(old, false), Money.Format(value, false)), guarded: true);
					counter++;
				}
				catch (MemoryAccessException) { failed++; }
			}
			foreach (ulong s in info.AllSettings)
			{
				if (win.HasValue)
				{
					int count = 0;
					PutU32(s + 0x148, win.Value, Build.T("Galibiyet primi", "Prize per win"), ref count);
					PutU32(s + 0x14C, win.Value, Build.T("Galibiyet primi", "Prize per win"), ref count);
					if (count > 0) fields++; // the two addresses are one field on screen
				}
				if (draw.HasValue)
				{
					PutU32(s + 0x150, draw.Value, Build.T("Beraberlik primi", "Prize per draw"), ref fields);
				}
				if (loss.HasValue)
				{
					PutU32(s + 0x154, loss.Value, Build.T("Mağlubiyet primi", "Prize per loss"), ref fields);
				}
				if (positions.Count > 0)
				{
					ulong b = m.ReadPointer(s + 0x1E0), e = m.ReadPointer(s + 0x1E8);
					if (!IsUserPointer(b) || e <= b || e - b > 60 * 4 || (e - b) % 4 != 0) continue;
					int count = (int)((e - b) / 4);
					foreach (var (index, value) in positions)
					{
						if (index < 0 || index >= count) continue;
						PutU32(b + (ulong)(index * 4), value, Build.F("{0}. sıra primi", "Prize for place {0}", index + 1), ref places);
					}
				}
			}
		}
		return (fields, places, failed);
	}

	// ---------------------------------------------------------------- matches (fixtures)

	private static readonly object FixtureGate = new();
	private static IMemory? _fixtureMemory;
	private static ulong _fixtureVtable;

	/// <summary>Finds every fixture object whose competition entry points at <paramref name="compAddress"/> (one heap pass). Throws when the search itself fails.</summary>
	public static Task<List<ulong>> FindMatchesAsync(IMemory m, ulong compAddress)
	{
		return Task.Run(() =>
		{
			var list = new List<ulong>();
			lock (FixtureGate)
			{
				if (!ReferenceEquals(_fixtureMemory, m) || _fixtureVtable == 0)
				{
					ulong? vt = m.TryGetModule("game_plugin.dll", out MemoryRegion module)
						? Rtti.FindVtable(m, module, ".?AVFIXTURE@sicomps@@", 0)
						: null;
					if (vt == null) throw new InvalidOperationException(Build.T("Oyunun maçları bulunamadı; hiçbir şey yazılmadı.", "The game's matches could not be found; nothing was written."));
					_fixtureMemory = m;
					_fixtureVtable = vt.Value;
				}
			}
			IReadOnlyList<ulong> fixtures = ObjectScanner.FindObjects(m, _fixtureVtable, 200000);
			foreach (ulong f in fixtures)
			{
				try
				{
					ulong entry = m.ReadPointer(f + 0x20);
					if (!IsUserPointer(entry)) continue;
					if (m.ReadPointer(entry + 0x18) != compAddress) continue;
					list.Add(f);
				}
				catch (MemoryAccessException) { }
			}
			return list;
		});
	}

	/// <summary>
	/// Writes a new substitution rule number to every started league-stage settings of the competition and to the
	/// rule byte of each unplayed match copy. Each write goes through the undo history.
	/// Failed is the number of settings and matches the game memory refused.
	/// </summary>
	public static (int Settings, int Matches, int Failed) ApplySubs(IMemory m, EditHistory history, IReadOnlyList<ulong> settings, IReadOnlyList<ulong> matches, byte newRule, string entityLabel)
	{
		int sCount = 0, mCount = 0, failed = 0;
		using (history.BeginBatch($"{entityLabel}: {Build.T("Değişiklik kuralı", "Substitution rule")} #{newRule}"))
		{
			foreach (ulong s in settings)
			{
				try
				{
					ulong addr = s + 0x146;
					byte old = m.Read<byte>(addr);
					if (old == newRule) continue;
					history.Apply(m, addr, new[] { newRule }, new EditInfo(entityLabel, Build.T("Değişiklik kuralı", "Substitution rule"), old.ToString(), newRule.ToString()));
					sCount++;
				}
				catch (MemoryAccessException) { failed++; }
			}
			foreach (ulong f in matches)
			{
				try
				{
					ulong addr = f + 0x3E;
					byte old = m.Read<byte>(addr);
					if (old == newRule) continue;
					history.Apply(m, addr, new[] { newRule }, new EditInfo(entityLabel, Build.T("Maç değişiklik kuralı", "Match substitution rule"), old.ToString(), newRule.ToString()), guarded: true);
					mCount++;
				}
				catch (MemoryAccessException) { failed++; }
			}
		}
		return (sCount, mCount, failed);
	}
}
