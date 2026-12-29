using System;
using System.Collections.Generic;
using System.Linq;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>
/// Giving a player the work permit he needs to play in his club's nation.
///
/// The game's TRANSFER_MANAGER keeps the permits as a list (begin, end, capacity) of pointers at
/// +0x718, sorted by the person's row (+0x290 in the player). A permit is 0x18 bytes: nation, u32 row,
/// matches played and missed, u16 year given, the day it was given when it holds for a year only (day 1
/// of 1900 otherwise), and 1 at +0x16 for those. Bit 0x04 of the player's +0x2A0 says he has one.
/// Read on FM27 27.2.1 while FMRTE gave a permit to a player.
///
/// The editor allocates no memory in the game, so it makes out anew a permit nobody needs any more: the
/// player's own for another nation, or that of a player who now plays where none is asked for.
/// </summary>
public static class WorkPermit
{
	private const string Manager = ".?AVTRANSFER_MANAGER@@";
	private const long ManagerPermits = 0x718, PlayerFlags = 0x2A0, PlayerNation = 0x2F0, PlayerRelations = 0x300, ClubNation = 0xE8, NationUid = 0x0C;
	private const int PermitSize = 0x18, RelationSize = 16;
	private const byte HasPermit = 0x04;
	private const byte NationTarget = 8, SecondNationality = 9, NoPermitNeeded = 109;

	/// <summary>Day 1 of 1900: how the game writes a date that is not set.</summary>
	private static readonly byte[] ForGood = { 0x01, 0x00, 0x6C, 0x07 };

	/// <summary>England, Northern Ireland, Scotland, Wales: a permit for one is good in all.</summary>
	private static readonly uint[] UnitedKingdom = { 765, 785, 793, 801 };
	private const uint Ireland = 789;

	/// <summary>Austria, Denmark, Norway, Switzerland, Ireland: Europeans play there without a permit.</summary>
	private static readonly uint[] EuropeansFree = { 755, 764, 786, 798, Ireland };

	/// <summary>The nations that ask foreigners for a permit: those above, South Africa and Australia.</summary>
	private static readonly HashSet<uint> Asking = new(UnitedKingdom.Concat(EuropeansFree).Concat(new uint[] { 45, 1435 }));

	private static (IMemory? Memory, ulong Vtable, ulong Address) _manager;

	private sealed record Permit(ulong Address, byte[] Bytes)
	{
		public ulong Nation => BitConverter.ToUInt64(Bytes, 0);
		public uint Row => BitConverter.ToUInt32(Bytes, 8);
		public bool Endless => Bytes[0x16] == 0 && Bytes.AsSpan(0x12, 4).SequenceEqual(ForGood);
		public DateTime LastDay => new DateTime(BitConverter.ToUInt16(Bytes, 0x14), 1, 1).AddDays((BitConverter.ToUInt16(Bytes, 0x12) & 0x1FF) - 1 + 364);
	}

	/// <summary>Whether he plays in a nation that asks for permits, is not from there, and has no exemption.</summary>
	public static bool IsAsked(IMemory m, ulong player)
	{
		try
		{
			ulong nation = NationOf(m, player);
			if (nation == 0)
			{
				return false;
			}
			uint uid = Uid(m, nation);
			ulong own = m.ReadPointer(player + PlayerNation);
			return Asking.Contains(uid) && !(own != 0 && AtHome(Uid(m, own), uid)) && !Relations(m, player).Any(r =>
				r.Kind == SecondNationality && AtHome(Uid(m, r.Nation), uid) || r.Kind == NoPermitNeeded && SameArea(Uid(m, r.Nation), uid));
		}
		catch (MemoryAccessException)
		{
			return false;
		}
	}

	/// <summary>Works out giving him a permit without an end for his club's nation. Nothing is written.</summary>
	public static MovePlan Plan(GameData data, ulong player)
	{
		IMemory m = data.Memory;
		string name = data.Read(player, data.PlayerDef, "Name");
		if (!IsAsked(m, player))
		{
			throw Refuse("Bu oyuncunun kulübünde çalışma iznine ihtiyacı yok.", "This player needs no work permit at his club.");
		}
		ulong nation = NationOf(m, player);
		uint uid = Uid(m, nation), row = m.Read<uint>(player + Transfers.PersonId);
		string nationName = data.Nations.FirstOrDefault(n => n.Address == nation)?.Name ?? "?";
		(ulong header, byte[] headerBytes, List<Permit> permits) = ReadPermits(data);

		List<Permit> own = permits.Where(p => p.Row == row).ToList();
		if (own.Any(p => SameArea(Uid(m, p.Nation), uid) && (p.Endless || p.LastDay >= data.GameDate)))
		{
			throw Refuse("Oyuncunun bu ülke için zaten çalışma izni var.", "The player already has a work permit for this country.");
		}

		string field = Build.T("Çalışma izni", "Work permit");
		var steps = new List<string> { Build.F("{0} için süresiz çalışma izni.", "A work permit for {0}, without an end date.", nationName) };
		var writes = new List<PlannedWrite> { new(header, headerBytes, headerBytes, field, Watch: true) };
		Permit? old = own.FirstOrDefault(p => p.Endless);
		if (old != null)
		{
			steps.Add(Build.T("Başka bir ülke için olan eski izninin yerini alır.", "It replaces the one he had for another country."));
		}
		else
		{
			(old, PlayerRow donor) = Unneeded(data, permits);
			steps.Add(Build.F("{0} ({1}) oyuncusunun artık gerekmeyen izni kullanılır; geri dönerse yenisi gerekir.",
				"It uses the permit {0} ({1}) no longer needs; he would need a new one to come back.", donor.Name, donor.Club));
			FlagWrite(m, donor.Address, false, writes, field, donor.Name);
			Move(m, headerBytes, permits, old, row, writes, field);
		}
		if (EuropeansFree.Contains(uid))
		{
			steps.Add(Build.F("Avrupalıların {0} için izne ihtiyacı yoktur.", "Europeans need none in {0}.", nationName));
		}
		byte[] bytes = new byte[PermitSize];
		GameWrite.U64(nation).CopyTo(bytes, 0);
		GameWrite.U32(row).CopyTo(bytes, 8);
		BitConverter.GetBytes((ushort)data.GameDate.Year).CopyTo(bytes, 0x10);
		ForGood.CopyTo(bytes, 0x12);
		writes.Add(new PlannedWrite(old.Address, old.Bytes, bytes, field, "—", nationName));
		FlagWrite(m, player, true, writes, field, name);
		return new MovePlan(Build.F("{0}: çalışma izni ({1}).", "{0}: work permit ({1}).", name, nationName), steps, writes, 0, 0);
	}

	/// <summary>A permit without an end whose player has no other, is not on loan, and plays where none is asked for; the weakest player's.</summary>
	private static (Permit Permit, PlayerRow Player) Unneeded(GameData data, List<Permit> permits)
	{
		IMemory m = data.Memory;
		Dictionary<uint, Permit> single = permits.GroupBy(p => p.Row).Where(g => g.Count() == 1).Select(g => g.First()).Where(p => p.Endless).ToDictionary(p => p.Row);
		foreach (PlayerRow p in data.Players.Where(p => p.ClubAddress != 0).OrderBy(p => p.CA))
		{
			try
			{
				if ((m.Read<byte>(p.Address + PlayerFlags) & HasPermit) == 0 || !single.TryGetValue(m.Read<uint>(p.Address + Transfers.PersonId), out Permit? permit)
					|| Transfers.LoanContract(m, p.Address) != 0)
				{
					continue;
				}
				ulong nation = NationOf(m, p.Address);
				if (nation != 0 && nation != permit.Nation && !Asking.Contains(Uid(m, nation)))
				{
					return (permit, p);
				}
			}
			catch (MemoryAccessException)
			{
			}
		}
		throw Refuse("Oyunda yeniden kullanılabilecek gereksiz izin yok.", "The game has no unneeded permit to use; nothing was written.");
	}

	/// <summary>Takes a permit from its place in the sorted list to the one of its new row; the ones between move by one.</summary>
	private static void Move(IMemory m, byte[] header, List<Permit> permits, Permit permit, uint row, List<PlannedWrite> writes, string field)
	{
		List<Permit> after = permits.ToList();
		int from = after.IndexOf(permit);
		after.RemoveAt(from);
		int to = after.FindIndex(p => (int)p.Row > (int)row);
		to = to < 0 ? after.Count : to;
		after.Insert(to, permit);
		int first = Math.Min(from, to), count = Math.Abs(from - to) + 1;
		if (count > 1)
		{
			byte[] Pointers(List<Permit> list) => list.Skip(first).Take(count).SelectMany(p => GameWrite.U64(p.Address)).ToArray();
			writes.Add(new PlannedWrite(BitConverter.ToUInt64(header, 0) + (ulong)first * 8, Pointers(permits), Pointers(after), field));
		}
	}

	private static void FlagWrite(IMemory m, ulong player, bool has, List<PlannedWrite> writes, string field, string name)
	{
		byte flags = m.Read<byte>(player + PlayerFlags), after = (byte)(has ? flags | HasPermit : flags & ~HasPermit);
		if (after != flags)
		{
			writes.Add(new PlannedWrite(player + PlayerFlags, new[] { flags }, new[] { after }, $"{field} ({name})"));
		}
	}

	private static (ulong Header, byte[] Bytes, List<Permit> Permits) ReadPermits(GameData data)
	{
		IMemory m = data.Memory;
		if (_manager.Memory != m)
		{
			ulong vtable = m.TryGetModule("game_plugin.dll", out MemoryRegion module) ? Rtti.FindVtable(m, module, Manager) ?? 0 : 0;
			_manager = (m, vtable, 0);
		}
		if (_manager.Vtable != 0)
		{
			if (_manager.Address != 0 && ReadPermits(data, _manager.Address) is { } known)
			{
				return known;
			}
			foreach (ulong at in ObjectScanner.FindObjects(m, _manager.Vtable, 64))
			{
				if (ReadPermits(data, at) is { } found)
				{
					_manager.Address = at;
					return found;
				}
			}
		}
		throw Refuse("Oyunun çalışma izni listesi bulunamadı; hiçbir şey yazılmadı.", "The game's list of work permits was not found; nothing was written.");
	}

	/// <summary>The list of the manager at <paramref name="at"/>; null unless every permit in it is as expected and in order.</summary>
	private static (ulong Header, byte[] Bytes, List<Permit> Permits)? ReadPermits(GameData data, ulong at)
	{
		IMemory m = data.Memory;
		try
		{
			if (m.ReadPointer(at) != _manager.Vtable)
			{
				return null;
			}
			byte[] header = m.ReadBytes(at + ManagerPermits, 24);
			ulong begin = BitConverter.ToUInt64(header, 0), end = BitConverter.ToUInt64(header, 8), capacity = BitConverter.ToUInt64(header, 16);
			if (begin == 0 || end <= begin || capacity < end || end - begin > 65536 * 8 || (end - begin) % 8 != 0)
			{
				return null;
			}
			HashSet<ulong> nations = data.Nations.Select(n => n.Address).ToHashSet();
			byte[] raw = m.ReadBytes(begin, (int)(end - begin));
			var permits = new List<Permit>();
			for (int o = 0; o < raw.Length; o += 8)
			{
				ulong address = BitConverter.ToUInt64(raw, o);
				var permit = new Permit(address, m.ReadBytes(address, PermitSize));
				if (!nations.Contains(permit.Nation) || permits.Count > 0 && (int)permits[^1].Row > (int)permit.Row)
				{
					return null;
				}
				permits.Add(permit);
			}
			return (at + ManagerPermits, header, permits);
		}
		catch (MemoryAccessException)
		{
			return null;
		}
	}

	private static List<(ulong Nation, byte Kind)> Relations(IMemory m, ulong player)
	{
		var found = new List<(ulong, byte)>();
		ulong header = m.ReadPointer(player + PlayerRelations);
		if (header == 0)
		{
			return found;
		}
		ulong begin = m.ReadPointer(header), end = m.ReadPointer(header + 8);
		if (begin == 0 || end <= begin || end - begin > 512 * RelationSize)
		{
			return found;
		}
		byte[] raw = m.ReadBytes(begin, (int)(end - begin));
		for (int o = 0; o + RelationSize <= raw.Length; o += RelationSize)
		{
			if (raw[o + 10] == NationTarget && raw[o + 11] is SecondNationality or NoPermitNeeded && BitConverter.ToUInt64(raw, o) is var nation and not 0)
			{
				found.Add((nation, raw[o + 11]));
			}
		}
		return found;
	}

	/// <summary>The nation of the club he plays for, 0 without one.</summary>
	private static ulong NationOf(IMemory m, ulong player)
	{
		ulong team = m.ReadPointer(player + 0x130), club = team == 0 ? 0 : m.ReadPointer(team + 0x30);
		return club == 0 ? 0 : m.ReadPointer(club + ClubNation);
	}

	private static uint Uid(IMemory m, ulong nation) => m.Read<uint>(nation + NationUid);

	private static bool SameArea(uint a, uint b) => a == b || UnitedKingdom.Contains(a) && UnitedKingdom.Contains(b);

	/// <summary>The British are at home in Ireland and the Irish in the United Kingdom.</summary>
	private static bool AtHome(uint own, uint club) => SameArea(own == Ireland ? UnitedKingdom[0] : own, club == Ireland ? UnitedKingdom[0] : club);

	private static Exception Refuse(string tr, string en) => new InvalidOperationException(Build.T(tr, en));
}
