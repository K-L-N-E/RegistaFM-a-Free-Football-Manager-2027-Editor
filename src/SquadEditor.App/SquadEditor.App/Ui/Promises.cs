using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

public enum PromiseState { Open, Kept, Broken }

/// <summary>Giver and Receiver are person blocks; Player or Staff is the one who is not the person asked about.</summary>
public sealed record Promise(ulong Address, ulong Giver, ulong Receiver, PlayerRow? Player, StaffRow? Staff, string About, DateTime? Until, PromiseState State)
{
	public string OtherName => Player?.Name ?? Staff?.Name ?? "?";
}

/// <summary>
/// Promises between a manager and his players. A person block points at +0xD8 to a list (begin, end) of pointers to
/// 0x60-byte records: giver +0x18, receiver +0x20, last day +0x3C, value +0x44 (a competition's row for some kinds),
/// kind +0x4E, settled +0x53, result +0x56 (1 kept). Offsets and kinds come from FMLibreEditor's published notes.
/// </summary>
public static class Promises
{
	public const ulong PlayerPerson = 0x288;
	private const ulong ListOffset = 0xD8, CompetitionRow = 0x08;
	private const int RecordSize = 0x60, MaxPromises = 1000;
	private const int GiverAt = 0x18, ReceiverAt = 0x20, UntilAt = 0x3C, ValueAt = 0x44, KindAt = 0x4E, SettledAt = 0x53, ResultAt = 0x56;

	/// <summary>Kinds the game shows; the others are its own notes. {0} is the competition.</summary>
	private static readonly (int[] Kinds, string Tr, string En)[] Topics =
	{
		(new[] { 1, 5, 43, 44, 69, 78, 120, 237, 242, 243, 247 }, "Oynama süresi", "Playing time"),
		(new[] { 11 }, "A takımda yer", "A place in the first team"),
		(new[] { 24, 121, 122, 124, 125, 208 }, "En iyi mevkisinde oynamak", "Playing in his best position"),
		(new[] { 2, 42, 60 }, "Yeni sözleşme", "A new contract"),
		(new[] { 3, 13, 41, 63, 64 }, "Transfer", "A transfer"),
		(new[] { 25, 51 }, "Kiralık gitmek", "A loan move"),
		(new[] { 57, 248 }, "Satılmamak", "Not being sold"),
		(new[] { 4, 48, 71, 213 }, "Yeni transferler", "New signings"),
		(new[] { 47, 100, 220 }, "Genç oyunculara şans", "Playing young players"),
		(new[] { 22, 72, 201 }, "Mevkisine rakip alınmaması", "No rival for his place"),
		(new[] { 40, 244 }, "Kaptanlık", "The captaincy"),
		(new[] { 68, 245 }, "İkinci kaptanlık", "The vice-captaincy"),
		(new[] { 200 }, "Forma numarası", "A squad number"),
		(new[] { 202 }, "Serbest vuruşlar", "Taking the free kicks"),
		(new[] { 203 }, "Penaltılar", "Taking the penalties"),
		(new[] { 74 }, "Kadro kaydı", "Being registered in the squad"),
		(new[] { 8, 17 }, "Dinlenme", "Rest between matches"),
		(new[] { 6, 80 }, "Ligde daha iyi bir sıra", "A better league position"),
		(new[] { 33, 34, 73 }, "Kazanmak: {0}", "Win: {0}"),
		(new[] { 45, 217 }, "Zirve mücadelesi: {0}", "Challenge for: {0}"),
		(new[] { 30, 31, 46 }, "Ulaşmak: {0}", "Reach: {0}"),
		(new[] { 36, 37, 215, 218, 219, 228, 229, 230, 231, 232, 234, 235 }, "İyi bir sonuç: {0}", "Good finish in: {0}"),
		(new[] { 35, 214 }, "Ulusal kupa", "A domestic cup"),
		(new[] { 32 }, "Kıta kupalarına katılmak", "Qualifying for continental football"),
		(new[] { 206 }, "Daha iyi antrenman tesisleri", "Better training facilities"),
		(new[] { 207 }, "Daha iyi teknik ekip", "Better coaching staff"),
		(new[] { 216 }, "Antrenörlük kursu", "A coaching course"),
		(new[] { 39 }, "Teknik ekipte görev", "A job on the staff"),
		(new[] { 15, 52, 54, 65, 66, 79, 91, 97 }, "Takım içi hava", "The mood in the squad"),
		(new[] { 59 }, "Başka bir diziliş", "Another formation"),
		(new[] { 18, 238, 239, 240 }, "Daha düşük maaş talebi", "Lower wage demands"),
		(new[] { 19, 23, 38, 212, 241 }, "Bir kararı kabul etmek", "Accepting a decision"),
		(new[] { 53 }, "Emekliliği ertelemek", "Putting off retirement"),
		(new[] { 62, 75, 76, 77, 81, 82, 83, 84, 85, 86, 87, 89, 90, 92, 93, 94, 96, 98, 99, 101, 102, 103, 105, 106, 107, 108, 109, 110, 111, 112, 113, 114 },
			"Yönetimin isteği", "A board request")
	};

	private static readonly Dictionary<int, (string Tr, string En)> TopicByKind =
		Topics.SelectMany(t => t.Kinds.Select(k => (k, t.Tr, t.En))).ToDictionary(t => t.k, t => (t.Tr, t.En));

	// Kept for as long as the lists of the save they index.
	private static readonly ConditionalWeakTable<object, Dictionary<ulong, PlayerRow>> PlayersByPerson = new();
	private static readonly ConditionalWeakTable<object, Dictionary<uint, string>> CompetitionNames = new();

	/// <summary>Promises given by or to a person, open ones first, then by last day; null when they cannot be read.</summary>
	public static IReadOnlyList<Promise>? Read(GameData data, ulong person)
	{
		IMemory m = data.Memory;
		try
		{
			ulong list = m.ReadPointer(person + ListOffset);
			if (list == 0)
			{
				return Array.Empty<Promise>();
			}
			ulong begin = m.ReadPointer(list), end = m.ReadPointer(list + 8);
			if (end < begin || end - begin > MaxPromises * 8 || (end - begin) % 8 != 0)
			{
				return null;
			}
			var found = new List<Promise>();
			for (ulong at = begin; at < end; at += 8)
			{
				ulong address = m.ReadPointer(at);
				if (Parse(data, person, address, m.ReadBytes(address, RecordSize)) is { } promise)
				{
					found.Add(promise);
				}
			}
			return found.OrderBy(p => p.State != PromiseState.Open).ThenBy(p => p.Until).ToList();
		}
		catch (MemoryAccessException)
		{
			return null;
		}
	}

	private static Promise? Parse(GameData data, ulong person, ulong address, byte[] raw)
	{
		ulong giver = BitConverter.ToUInt64(raw, GiverAt), receiver = BitConverter.ToUInt64(raw, ReceiverAt);
		if (giver != person && receiver != person || !TopicByKind.TryGetValue(BitConverter.ToUInt16(raw, KindAt), out var topic))
		{
			return null;
		}
		ulong other = giver == person ? receiver : giver;
		PlayerRow? player = PlayersByPerson.GetValue(data.Players, _ => data.Players.GroupBy(p => p.Address + PlayerPerson).ToDictionary(g => g.Key, g => g.First())).GetValueOrDefault(other);
		StaffRow? staff = player == null ? data.Staff.FirstOrDefault(s => s.Address == other) : null;
		string about = topic.En.Contains("{0}") ? Build.F(topic.Tr, topic.En, Competition(data, BitConverter.ToUInt32(raw, ValueAt))) : Build.T(topic.Tr, topic.En);
		int day = BitConverter.ToUInt16(raw, UntilAt) & 0x1FF, year = BitConverter.ToUInt16(raw, UntilAt + 2);
		DateTime? until = year is > 1900 and < 9999 && day is >= 1 and <= 366 ? new DateTime(year, 1, 1).AddDays(day - 1) : null;
		PromiseState state = raw[SettledAt] == 0 ? PromiseState.Open : raw[ResultAt] == 1 ? PromiseState.Kept : PromiseState.Broken;
		return new Promise(address, giver, receiver, player, staff, about, until, state);
	}

	private static string Competition(GameData data, uint row)
	{
		Dictionary<uint, string> names = CompetitionNames.GetValue(data.Competitions, _ =>
		{
			var map = new Dictionary<uint, string>();
			Span<byte> id = stackalloc byte[4];
			foreach (CompRow c in data.Competitions)
			{
				if (data.Memory.TryRead(c.Address + CompetitionRow, id))
				{
					map[BitConverter.ToUInt32(id)] = c.Name;
				}
			}
			return map;
		});
		return names.GetValueOrDefault(row) ?? Build.T("bilinmeyen turnuva", "unknown competition");
	}

	/// <summary>Moves the last day of an open promise one year on. Returns the new day.</summary>
	public static DateTime Extend(GameData data, Promise promise, string label)
	{
		byte[] raw = Fresh(data, promise);
		DateTime next = promise.Until!.Value.AddYears(1);
		GameWrite.Apply(data, label, new[] { UntilWrite(promise, raw, next) });
		return next;
	}

	/// <summary>Settles an open promise as kept. Its last day becomes today, as the game drops it some weeks after that day.</summary>
	public static void Keep(GameData data, Promise promise, DateTime today, string label)
	{
		byte[] raw = Fresh(data, promise);
		string field = Build.T("Söz", "Promise");
		var writes = new List<PlannedWrite>
		{
			new(promise.Address + SettledAt, new[] { raw[SettledAt] }, new byte[] { 1 }, field, StateText(PromiseState.Open), StateText(PromiseState.Kept)),
			new(promise.Address + ResultAt, new[] { raw[ResultAt] }, new byte[] { 1 }, field, StateText(PromiseState.Open), StateText(PromiseState.Kept))
		};
		if (promise.Until > today)
		{
			writes.Add(UntilWrite(promise, raw, today));
		}
		GameWrite.Apply(data, label, writes);
	}

	/// <summary>The record as it is now, once sure it is still the open promise that was shown.</summary>
	private static byte[] Fresh(GameData data, Promise promise)
	{
		if (promise.State != PromiseState.Open || promise.Until == null || Read(data, promise.Giver)?.Any(p =>
			p.Address == promise.Address && p.Receiver == promise.Receiver && p.About == promise.About && p.Until == promise.Until && p.State == PromiseState.Open) != true)
		{
			throw new InvalidOperationException(Build.T("Oyun bu arada veriyi değiştirdi; hiçbir şey yazılmadı. Tekrar dene.", "The game changed the data in the meantime; nothing was written. Try again."));
		}
		return data.Memory.ReadBytes(promise.Address, RecordSize);
	}

	private static PlannedWrite UntilWrite(Promise promise, byte[] raw, DateTime day)
	{
		// The bits above the day are the game's own marks.
		int marks = BitConverter.ToUInt16(raw, UntilAt) & ~0x1FF;
		byte[] bytes = BitConverter.GetBytes((ushort)(marks | day.DayOfYear)).Concat(BitConverter.GetBytes((ushort)day.Year)).ToArray();
		return new PlannedWrite(promise.Address + UntilAt, raw.AsSpan(UntilAt, 4).ToArray(), bytes, Build.T("Söz", "Promise"), DateText(promise.Until), DateText(day));
	}

	public static string DateText(DateTime? day) => day is { } d ? Dates.Show(d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)) : "—";

	public static string StateText(PromiseState state) => state switch
	{
		PromiseState.Open => Build.T("Sürüyor", "In progress"),
		PromiseState.Kept => Build.T("Tutuldu", "Kept"),
		_ => Build.T("Tutulmadı", "Broken")
	};

	/// <summary>Topic and last day, or topic and outcome once settled.</summary>
	public static string Summary(Promise p) => p.About + "  ·  " + (p.State == PromiseState.Open ? Build.F("{0} tarihine kadar", "until {0}", DateText(p.Until)) : StateText(p.State));

	/// <summary>2 within a month or broken, 1 within three months, else 0.</summary>
	public static int Urgency(Promise p, DateTime today) =>
		p.State == PromiseState.Broken || p.State == PromiseState.Open && p.Until <= today.AddMonths(1) ? 2 : p.State == PromiseState.Open && p.Until <= today.AddMonths(3) ? 1 : 0;
}
