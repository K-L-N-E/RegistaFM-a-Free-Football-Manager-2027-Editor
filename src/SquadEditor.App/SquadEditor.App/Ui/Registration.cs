using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>A list a team registers its squad on. Max is null where the competition's rules give no number.</summary>
public sealed record SquadList(byte Kind, string Name, int? Max, ulong Team);

/// <summary>
/// Who is registered for the competitions of a team. A player on a list has a 16-byte entry in his relations
/// (+0x300, begin/end/capacity): the team, +0x0A 4 (a team), +0x0B 25 (registered), +0x0C the kind of list, +0x0F 0xFF.
/// The kind and the most players are bytes +0xF1 and +0xF0 of a competition's fixture rules.
/// Layout from FMLibreEditor's published notes, checked on our save.
/// </summary>
public static class Registration
{
	private const int EntrySize = 16, MaxEntries = 512;
	private const byte TeamTarget = 4, Registered = 25;
	private const byte European = 0, Friendlies = 19;

	/// <summary>Lists that are not a club's squad for a competition: national teams, friendlies, under-20 teams, none.</summary>
	private static readonly byte[] NotSquads = { 11, Friendlies, 21, 255 };

	private sealed record Relations(ulong Header, ulong Begin, ulong End, ulong Capacity, byte[] Raw)
	{
		public bool HasRoom => Capacity >= End + EntrySize;

		/// <summary>Place of each registration, with its team and kind of list.</summary>
		public IEnumerable<(int Offset, ulong Team, byte Kind)> Lists()
		{
			for (int o = 0; o < Raw.Length; o += EntrySize)
			{
				if (Raw[o + 10] == TeamTarget && Raw[o + 11] == Registered)
				{
					yield return (o, BitConverter.ToUInt64(Raw, o), Raw[o + 12]);
				}
			}
		}
	}

	// Kept for as long as the competition list of the save it was read from.
	private static readonly ConditionalWeakTable<object, List<(CompRow Comp, byte Kind, byte Max)>> KindsOfCompetitions = new();

	private static Relations? Read(IMemory m, ulong player)
	{
		try
		{
			ulong header = m.ReadPointer(player + 0x300);
			if (header == 0)
			{
				return null;
			}
			ulong begin = m.ReadPointer(header), end = m.ReadPointer(header + 8), capacity = m.ReadPointer(header + 16);
			if (begin == 0 || end < begin || capacity < end || end - begin > MaxEntries * EntrySize || (end - begin) % EntrySize != 0)
			{
				return null;
			}
			return new Relations(header, begin, end, capacity, end == begin ? Array.Empty<byte>() : m.ReadBytes(begin, (int)(end - begin)));
		}
		catch (MemoryAccessException)
		{
			return null;
		}
	}

	/// <summary>The lists of a team, its league's first, each with the players of the squad who are on it.</summary>
	public static List<(SquadList List, HashSet<PlayerRow> Players)> Lists(GameData data, ClubRow club, ulong team, IEnumerable<PlayerRow> squad)
	{
		var found = new Dictionary<byte, HashSet<PlayerRow>>();
		foreach (PlayerRow p in squad)
		{
			foreach (var entry in Read(data.Memory, p.Address)?.Lists() ?? [])
			{
				if (entry.Team == team && !NotSquads.Contains(entry.Kind))
				{
					(found.TryGetValue(entry.Kind, out var on) ? on : found[entry.Kind] = new HashSet<PlayerRow>()).Add(p);
				}
			}
		}
		var kinds = KindsOfCompetitions.GetValue(data.Competitions, _ => ReadKinds(data));
		var league = kinds.Where(k => club.League.Length > 0 && (k.Comp.Name == club.League || k.Comp.ShortName == club.League))
			.OrderByDescending(k => k.Comp.Nation == club.Nation).ThenByDescending(k => k.Comp.Reputation).FirstOrDefault();
		var lists = new List<(SquadList, HashSet<PlayerRow>)>();
		if (league.Comp != null)
		{
			// shortcut: only the byte is read; a league whose limit is a squad rule alone (99 here) shows no number
			lists.Add((new SquadList(league.Kind, club.League, Limit(league.Max), team), found.GetValueOrDefault(league.Kind) ?? new HashSet<PlayerRow>()));
		}
		// shortcut: a cup list nobody is on yet does not show, as nothing read here says the team plays it
		foreach (var (kind, players) in found.Where(f => league.Comp == null || f.Key != league.Kind).OrderBy(f => f.Key))
		{
			var comp = kinds.Where(k => k.Kind == kind).OrderByDescending(k => k.Comp.Reputation).FirstOrDefault();
			if (comp.Comp != null)
			{
				lists.Add((new SquadList(kind, kind == European ? Build.T("Avrupa kupaları", "European cups") : comp.Comp.Name, Limit(comp.Max), team), players));
			}
		}
		return lists;
	}

	private static int? Limit(byte max) => max is > 0 and < 99 ? max : null;

	private static List<(CompRow, byte, byte)> ReadKinds(GameData data)
	{
		var kinds = new List<(CompRow, byte, byte)>();
		foreach (CompRow c in data.Competitions)
		{
			try
			{
				if (CompExtras.FixtureRules(data.Memory, c.Address) is var set and not 0)
				{
					byte[] raw = data.Memory.ReadBytes(set + 0xF0, 2);
					if (!NotSquads.Contains(raw[1]))
					{
						kinds.Add((c, raw[1], raw[0]));
					}
				}
			}
			catch (MemoryAccessException)
			{
				// A competition not played in this save.
			}
		}
		return kinds;
	}

	/// <summary>Whether registering him has to take the place of his entry for friendlies, as his relations are full.</summary>
	public static bool TakesFriendlyPlace(IMemory m, ulong player) => Read(m, player) is { HasRoom: false };

	public static void Register(GameData data, PlayerRow player, SquadList list)
	{
		IMemory m = data.Memory;
		Relations relations = Read(m, player.Address) ?? throw new InvalidOperationException(Build.T("Okunamadı.", "Could not be read."));
		// The game may have moved him since the squad was read.
		if (m.ReadPointer(player.Address + 0x130) != player.TeamAddress || player.TeamAddress == 0)
		{
			throw Changed();
		}
		if (relations.Lists().Any(e => e.Team == list.Team && e.Kind == list.Kind))
		{
			throw Changed();
		}
		byte[] entry = new byte[EntrySize];
		BitConverter.GetBytes(list.Team).CopyTo(entry, 0);
		entry[10] = TeamTarget;
		entry[11] = Registered;
		entry[12] = list.Kind;
		entry[15] = 0xFF;
		string field = Field(list), off = Build.T("Kayıtlı değil", "Not registered"), on = Build.T("Kayıtlı", "Registered");
		var writes = new List<PlannedWrite>();
		if (relations.HasRoom)
		{
			writes.Add(new PlannedWrite(relations.End, m.ReadBytes(relations.End, EntrySize), entry, field, off, on));
			writes.Add(new PlannedWrite(relations.Header + 8, GameWrite.U64(relations.End), GameWrite.U64(relations.End + EntrySize), field));
		}
		else
		{
			var friendlies = relations.Lists().Where(e => e.Kind == Friendlies).OrderBy(e => e.Team == list.Team).ToList();
			if (friendlies.Count == 0)
			{
				throw new InvalidOperationException(Build.F("{0}: kaydı için oyunun belleğinde yer yok; hiçbir şey yazılmadı.", "{0}: the game has no room for his registration; nothing was written.", player.Name));
			}
			int at = friendlies[0].Offset;
			writes.Add(new PlannedWrite(relations.Begin + (ulong)at, relations.Raw.AsSpan(at, EntrySize).ToArray(), entry, field, off, on));
		}
		GameWrite.Apply(data, player.Name, writes);
	}

	public static void Unregister(GameData data, PlayerRow player, SquadList list)
	{
		Relations relations = Read(data.Memory, player.Address) ?? throw new InvalidOperationException(Build.T("Okunamadı.", "Could not be read."));
		var entry = relations.Lists().Where(e => e.Team == list.Team && e.Kind == list.Kind).Select(e => (int?)e.Offset).FirstOrDefault();
		if (entry is not { } at)
		{
			throw Changed();
		}
		string field = Field(list);
		var writes = new List<PlannedWrite>();
		byte[] after = relations.Raw.AsSpan(at + EntrySize).ToArray();
		if (after.Length > 0)
		{
			writes.Add(new PlannedWrite(relations.Begin + (ulong)at, relations.Raw.AsSpan(at, after.Length).ToArray(), after, field));
		}
		writes.Add(new PlannedWrite(relations.Header + 8, GameWrite.U64(relations.End), GameWrite.U64(relations.End - EntrySize), field,
			Build.T("Kayıtlı", "Registered"), Build.T("Kayıtlı değil", "Not registered")));
		GameWrite.Apply(data, player.Name, writes);
	}

	private static string Field(SquadList list) => Build.T("Kadro kaydı", "Squad registration") + " · " + list.Name;

	private static InvalidOperationException Changed() => new(Build.T("Oyun bu arada veriyi değiştirdi; hiçbir şey yazılmadı. Tekrar dene.", "The game changed the data in the meantime; nothing was written. Try again."));
}
