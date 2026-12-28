using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using SquadEditor.Core.Layout;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>
/// Tells whether the game still has the save the lists were read from. After another load the same addresses hold
/// other clubs and people. The game's GAME_UI object counts the saves loaded at +0x100, but a new career does not
/// count, so the unique IDs of some clubs, players and the human managers are checked too.
/// </summary>
public sealed class SaveMark
{
	private const ulong LoadsOffset = 0x100;
	private const int SampleSize = 16;

	private readonly IMemory _memory;
	private readonly ulong _counter;
	private readonly ulong _loads;
	private (ulong Address, uint Uid)[] _clubs = [], _players = [], _humans = [];

	/// <summary>Take it before the lists are read, so a load during the reading shows.</summary>
	public SaveMark(IMemory memory, string module)
	{
		_memory = memory;
		_counter = FindCounter(memory, module);
		_loads = _counter == 0 ? 0 : memory.Read<ulong>(_counter);
	}

	public bool HasCounter => _counter != 0;

	public void Watch(GameData data)
	{
		_clubs = Sample(data.Clubs.Select(c => (c.Address, c.Uid)), data.ClubDef);
		_players = Sample(data.Players.Select(p => (p.Address, p.Uid)), data.PlayerDef);
		_humans = Sample(data.Staff.Where(s => s.IsHuman).Select(s => (s.Address, s.Uid)), data.HumanDef);
	}

	public bool Changed()
	{
		try
		{
			return _counter != 0 && _memory.Read<ulong>(_counter) != _loads
				|| MostlyGone(_clubs) || MostlyGone(_players)
				|| _humans.Length > 0 && !_humans.Any(Same);
		}
		catch (MemoryAccessException)
		{
			return true;
		}
	}

	private static (ulong, uint)[] Sample(IEnumerable<(ulong Address, uint Uid)> rows, EntityDef def)
	{
		ulong offset = (ulong)def.Fields.First(f => f.Name == "Unique ID").Path[0];
		var known = rows.Where(r => r.Uid > 0).ToList();
		int step = Math.Max(1, known.Count / SampleSize);
		return known.Where((_, i) => i % step == 0).Take(SampleSize).Select(r => (r.Address + offset, r.Uid)).ToArray();
	}

	private bool MostlyGone((ulong, uint)[] sample) => sample.Length > 0 && sample.Count(Same) * 2 < sample.Length;

	private bool Same((ulong Address, uint Uid) row)
	{
		Span<byte> now = stackalloc byte[4];
		return _memory.TryRead(row.Address, now) && BitConverter.ToUInt32(now) == row.Uid;
	}

	/// <summary>Address of the count, through the module's static pointer to the one GAME_UI object; 0 when not found.</summary>
	private static ulong FindCounter(IMemory memory, string moduleName)
	{
		if (!memory.TryGetModule(moduleName, out MemoryRegion module)
			|| Rtti.FindVtable(memory, module, ".?AVGAME_UI@game_plugin@@") is not { } vtable)
		{
			return 0;
		}
		Span<byte> head = stackalloc byte[8];
		foreach (MemoryRegion region in PatternScanner.Clip(memory.GetRegions(), module).Where(r => r.IsWritable))
		{
			byte[] bytes = new byte[region.Size];
			if (!memory.TryRead(region.Start, bytes))
			{
				continue;
			}
			foreach (ulong pointer in MemoryMarshal.Cast<byte, ulong>(bytes.AsSpan()))
			{
				if (pointer > 0x10000 && (pointer & 7) == 0 && pointer < 0x7FFF_0000_0000 && memory.TryRead(pointer, head) && BitConverter.ToUInt64(head) == vtable)
				{
					return pointer + LoadsOffset;
				}
			}
		}
		return 0;
	}
}
