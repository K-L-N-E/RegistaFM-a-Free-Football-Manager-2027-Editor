using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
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

/// <summary>League prize money of one competition (FM27 sicomps::LEAGUE_STAGE → LEAGUE_SETTINGS).</summary>
public sealed class StagePrizeInfo
{
	public ulong SettingsAddress { get; init; }
	public uint Win { get; init; }
	public uint Win2 { get; init; }
	public uint Draw { get; init; }
	public uint Loss { get; init; }
	public ulong PositionsAddress { get; init; }
	public IReadOnlyList<uint> Positions { get; init; } = Array.Empty<uint>();
	public bool HasData => Win > 0 || Draw > 0 || Loss > 0 || Positions.Count > 0;
}

/// <summary>
/// Extra competition data found by RTTI class (sicomps objects), read-only:
/// - squad rules: db::COMP+0xB0 → sicomps::ACTUAL_COMP → record 'fxri' → nation's fixture rule set → rules list;
/// - league prize money: sicomps::LEAGUE_STAGE objects (+0x70 competition, +0xF0 settings), values in pounds.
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

	private static string CondText(uint key)
	{
		if (key == 0) return "";
		byte[] b = BitConverter.GetBytes(key);
		Array.Reverse(b);
		return b.All(x => x >= 0x20 && x < 0x7F) ? Encoding.ASCII.GetString(b) : "";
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
			string needle = "all_foreign_players_in_squad";
			byte[] pat = Encoding.ASCII.GetBytes(needle + "\0");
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
		catch (Exception) { }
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

	/// <summary>Reads the squad rules of the competition at <paramref name="compAddress"/>; empty when none found.</summary>
	public static List<SquadRuleInfo> ReadRules(IMemory m, ulong compAddress, Func<uint, string>? compName)
	{
		var result = new List<SquadRuleInfo>();
		try
		{
			ulong actual = m.ReadPointer(compAddress + 0xB0);
			if (!IsUserPointer(actual)) return result;
			// Its competition must point back at it (leftover objects from an old season are skipped).
			if (m.ReadPointer(actual + 0x120) != compAddress) return result;

			uint fxKey = KeyOf("fxri");
			ulong valuePtr = 0;
			foreach (var (key, vp) in RecordEntries(m, actual + 0x38))
			{
				if (key == fxKey) { valuePtr = vp; break; }
			}
			if (!IsUserPointer(valuePtr)) return result;
			int index = (int)(m.ReadPointer(valuePtr + 8) & 0xFFFFFFFF);
			if (index < 0 || index > 1000) return result;

			ulong group = m.ReadPointer(actual + 0x370);
			if (!IsUserPointer(group)) return result;
			ulong nationRules = m.ReadPointer(group + 0x1E0);
			if (!IsUserPointer(nationRules)) return result;
			ulong fb = m.ReadPointer(nationRules + 0x60), fe = m.ReadPointer(nationRules + 0x68);
			if (!IsUserPointer(fb) || fe <= fb || fe - fb > 0x2000 || (fe - fb) % 8 != 0) return result;
			int setCount = (int)((fe - fb) / 8);
			if (index >= setCount) return result;
			ulong set = m.ReadPointer(fb + (ulong)(index * 8));
			if (!IsUserPointer(set)) return result;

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
				if (cond == tfrd && compName != null && condComp != compUid)
				{
					// Rule for another competition of the same set: skip it here.
					continue;
				}
				string limit = cmp >= 0
					? Build.F("au moins {0}", "at least {0}", value)
					: Build.F("au plus {0}", "at most {0}", value);
				string condText = cond == tfrd ? Build.F("équipes de compétition #{0}", "teams of competition #{0}", condComp) : "";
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

	// ---------------------------------------------------------------- prize money

	private static readonly object PrizeGate = new();
	private static IMemory? _prizeMemory;
	private static Task<Dictionary<ulong, StagePrizeInfo>>? _prizeTask;

	/// <summary>All competitions' league prize settings, scanned once (by class sicomps::LEAGUE_STAGE, about 2 s).</summary>
	public static Task<Dictionary<ulong, StagePrizeInfo>> Prizes(IMemory m)
	{
		lock (PrizeGate)
		{
			if (ReferenceEquals(_prizeMemory, m) && _prizeTask != null) return _prizeTask;
			_prizeMemory = m;
			_prizeTask = Task.Run(() => ScanPrizes(m));
			return _prizeTask;
		}
	}

	private static Dictionary<ulong, StagePrizeInfo> ScanPrizes(IMemory m)
	{
		var map = new Dictionary<ulong, StagePrizeInfo>();
		try
		{
			if (!m.TryGetModule("game_plugin.dll", out MemoryRegion module)) return map;
			ulong? vtable = Rtti.FindVtable(m, module, ".?AVLEAGUE_STAGE@sicomps@@", 0);
			if (vtable == null) return map;
			IReadOnlyList<ulong> stages = ObjectScanner.FindObjects(m, vtable.Value, 20000);
			foreach (ulong stage in stages)
			{
				try
				{
					ulong comp = m.ReadPointer(stage + 0x70);
					ulong settings = m.ReadPointer(stage + 0xF0);
					if (!IsUserPointer(comp) || !IsUserPointer(settings)) continue;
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
					// Prefer the settings that carry a by-position table; otherwise keep the first with money.
					if (!map.TryGetValue(comp, out StagePrizeInfo? old) || (positions.Count > 0 && old.Positions.Count == 0))
					{
						map[comp] = info;
					}
				}
				catch (MemoryAccessException) { }
			}
		}
		catch (MemoryAccessException) { }
		catch (Exception) { }
		return map;
	}
}
