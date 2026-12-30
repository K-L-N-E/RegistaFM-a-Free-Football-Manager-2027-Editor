using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SquadEditor.Core.Editing;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

public sealed record Injury(string Name, DateTime? Started, int ShortestDays, int LongestDays)
{
	public DateTime? BackBy => Started?.AddDays(LongestDays);
	public ulong Address { get; init; }
}

public sealed record Ban(DateTime? Started, int Matches)
{
	public ulong Address { get; init; }
}

/// <summary>
/// A player's injuries and bans. ACTUAL_PLAYER +0xF8 points at a record holding two lists
/// (begin, end, capacity): +0x00 pointers to current injuries, +0x18 pointers to absences (a ban has
/// 0xFFFF at +0x16, its matches at +0x1C and those already served at +0x1D). Healing empties the injury list and lifting
/// takes the bans out of the absences, as the game does when they are over. Every write goes
/// through the edit history, so Ctrl+Z puts them back.
/// </summary>
public static class Medical
{
	private const long RecordOffset = 0xF8;

	public static IReadOnlyList<Injury> Injuries(IMemory memory, ulong player)
	{
		var list = new List<Injury>();
		try
		{
			ulong record = memory.ReadPointer(player + RecordOffset);
			if (record == 0)
			{
				return list;
			}
			ulong begin = memory.ReadPointer(record), end = memory.ReadPointer(record + 8);
			for (ulong at = begin; at < end && at - begin < 8 * 32; at += 8)
			{
				ulong injury = memory.ReadPointer(at);
				if (injury == 0)
				{
					continue;
				}
				ulong kind = memory.ReadPointer(injury + 0x08);
				string name = kind == 0 ? "" : Text(memory, memory.ReadPointer(kind + 0x18));
				list.Add(new Injury(name, Date(memory, injury + 0x20), memory.Read<ushort>(injury + 0x2A), memory.Read<ushort>(injury + 0x28)) { Address = injury });
			}
		}
		catch (MemoryAccessException)
		{
		}
		return list;
	}

	public static IReadOnlyList<Ban> Bans(IMemory memory, ulong player)
	{
		var list = new List<Ban>();
		foreach (ulong entry in Absences(memory, player, out _))
		{
			if (memory.Read<ushort>(entry + 0x16) == 0xFFFF)
			{
				list.Add(new Ban(Date(memory, entry + 0x10), Math.Max(0, memory.Read<byte>(entry + 0x1C) - memory.Read<byte>(entry + 0x1D))) { Address = entry });
			}
		}
		return list;
	}

	/// <summary>Empties the list of current injuries. Returns false when there was none.</summary>
	public static bool Heal(GameData data, ulong player, string label)
	{
		IMemory memory = data.Memory;
		ulong record = memory.ReadPointer(player + RecordOffset);
		if (record == 0)
		{
			return false;
		}
		ulong begin = memory.ReadPointer(record), end = memory.ReadPointer(record + 8);
		if (end <= begin)
		{
			return false;
		}
		Write(data, record + 8, BitConverter.GetBytes(begin), label, Build.T("Sakatlık", "Injury"),
			Build.F("{0} sakatlık", "{0} injuries", (end - begin) / 8), Build.T("iyileşti", "healed"));
		return true;
	}

	/// <summary>Changes how long an injury lasts: soonest at +0x2A, latest at +0x28.</summary>
	public static bool SetInjuryDays(GameData data, ulong injury, int shortest, int longest, string label)
	{
		if (shortest < 0 || longest < shortest || longest > 3650)
		{
			return false;
		}
		IMemory memory = data.Memory;
		int oldShort = memory.Read<ushort>(injury + 0x2A), oldLong = memory.Read<ushort>(injury + 0x28);
		string oldText = $"{oldShort}-{oldLong}", newText = $"{shortest}-{longest}";
		using (data.Session.History.InBatch ? null : data.Session.History.BeginBatch(label))
		{
			Write(data, injury + 0x28, BitConverter.GetBytes((ushort)longest), label, Build.T("Sakatlık süresi", "Injury length"), oldText, newText);
			Write(data, injury + 0x2A, BitConverter.GetBytes((ushort)shortest), label, Build.T("Sakatlık süresi", "Injury length"), oldText, newText);
		}
		return oldShort != shortest || oldLong != longest;
	}

	/// <summary>Changes how many matches a ban still covers.</summary>
	public static bool SetBanMatches(GameData data, ulong entry, int matches, string label)
	{
		IMemory memory = data.Memory;
		int served = memory.Read<byte>(entry + 0x1D), old = memory.Read<byte>(entry + 0x1C) - served;
		if (matches < 1 || served + matches > 255)
		{
			return false;
		}
		using (data.Session.History.InBatch ? null : data.Session.History.BeginBatch(label))
		{
			Write(data, entry + 0x1C, new[] { (byte)(served + matches) }, label, Build.T("Ceza", "Ban"), $"{old}", $"{matches}");
		}
		return old != matches;
	}

	/// <summary>Takes the bans out of the absences; other absences move to the front.</summary>
	public static bool LiftBans(GameData data, ulong player, string label)
	{
		IMemory memory = data.Memory;
		List<ulong> entries = Absences(memory, player, out ulong record);
		var keep = entries.Where(e => memory.Read<ushort>(e + 0x16) != 0xFFFF).ToList();
		if (record == 0 || keep.Count == entries.Count)
		{
			return false;
		}
		ulong begin = memory.ReadPointer(record + 0x18);
		using (data.Session.History.InBatch ? null : data.Session.History.BeginBatch(label))
		{
			for (int i = 0; i < keep.Count; i++)
			{
				Write(data, begin + (ulong)(i * 8), BitConverter.GetBytes(keep[i]), label, Build.T("Ceza", "Ban"), "", "");
			}
			Write(data, record + 0x20, BitConverter.GetBytes(begin + (ulong)(keep.Count * 8)), label, Build.T("Ceza", "Ban"),
				Build.F("{0} ceza", "{0} bans", entries.Count - keep.Count), Build.T("kaldırıldı", "lifted"));
		}
		return true;
	}

	/// <summary>Reads the badges of a list row again.</summary>
	public static void ReadStatus(IMemory memory, PlayerRow row, DateTime today) =>
		row.SetStatus(InjuryStatus(memory, row.Address, today), BanStatus(memory, row.Address),
			Unhappiness.Read(memory, row.Address) is { Current: > 0 } ? Build.T("Mutsuz", "Unhappy") : "");

	/// <summary>Short text for lists: "Sakat · 35 gün".</summary>
	public static string InjuryStatus(IMemory memory, ulong player, DateTime today)
	{
		var injuries = Injuries(memory, player);
		if (injuries.Count == 0)
		{
			return "";
		}
		int days = injuries.Max(i => i.BackBy is { } back ? (int)Math.Ceiling((back - today).TotalDays) : i.LongestDays);
		return days > 0 ? Build.F("Sakat · {0} gün", "Injured · {0} d", days) : Build.T("Sakat", "Injured");
	}

	/// <summary>Short text for lists: "Cezalı · 2 maç".</summary>
	public static string BanStatus(IMemory memory, ulong player)
	{
		var bans = Bans(memory, player);
		return bans.Count > 0 ? Build.F("Cezalı · {0} maç", "Banned · {0} m", bans.Sum(b => b.Matches)) : "";
	}

	private static List<ulong> Absences(IMemory memory, ulong player, out ulong record)
	{
		var list = new List<ulong>();
		record = 0;
		try
		{
			record = memory.ReadPointer(player + RecordOffset);
			if (record == 0)
			{
				return list;
			}
			ulong begin = memory.ReadPointer(record + 0x18), end = memory.ReadPointer(record + 0x20);
			for (ulong at = begin; at + 8 <= end && at - begin < 8 * 64; at += 8)
			{
				list.Add(memory.ReadPointer(at));
			}
		}
		catch (MemoryAccessException)
		{
		}
		return list;
	}

	private static void Write(GameData data, ulong address, byte[] bytes, string label, string field, string oldText, string newText)
	{
		if (AppSettings.Current.ReadOnlyMode)
		{
			throw new InvalidOperationException(Build.T("Salt okunur mod açık.", "Read-only mode is on."));
		}
		data.Session.History.Apply(data.Memory, address, bytes, new EditInfo(label, field, oldText, newText), guarded: true);
	}

	private static DateTime? Date(IMemory memory, ulong address)
	{
		int day = memory.Read<ushort>(address) & 0x1FF, year = memory.Read<ushort>(address + 2);
		return year > 1900 && year < 3000 && day >= 1 ? new DateTime(year, 1, 1).AddDays(day - 1) : null;
	}

	private static string Text(IMemory memory, ulong pointer)
	{
		if (pointer == 0)
		{
			return "";
		}
		int length = memory.Read<int>(pointer);
		return length is > 0 and < 256 ? Encoding.UTF8.GetString(memory.ReadBytes(pointer + 4, length)) : "";
	}
}
