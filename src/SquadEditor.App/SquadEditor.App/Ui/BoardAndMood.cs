using System;
using System.Linq;
using SquadEditor.Core.Editing;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>
/// The human manager's "No Sacking" switch: bit 1 of the byte at +0x3FC of HUMAN_NON_PLAYER. The editor's
/// address for a human is +0x440 in the object, hence -0x44. No other member of staff has this byte.
/// </summary>
public static class Unsackable
{
	private const ulong Back = 0x44;
	private const byte Bit = 2;

	public static bool Read(IMemory memory, ulong human) => (memory.Read<byte>(human - Back) & Bit) != 0;

	public static void Set(GameData data, ulong human, bool on, string label)
	{
		byte old = data.Memory.Read<byte>(human - Back);
		GameWrite.Apply(data, label, new[]
		{
			new PlannedWrite(human - Back, new[] { old }, new[] { (byte)(on ? old | Bit : old & ~Bit) },
				Build.T("Kovulamaz", "Unsackable"), on ? "—" : "✓", on ? "✓" : "—")
		});
	}
}

/// <summary>
/// A player's reasons to be unhappy. The contract (+0x330) points at +0x30 to a record: a u64 count, then that many
/// pointers to 28-byte entries (start date, end date at +0x04; the end year is 1900 while the reason still holds).
/// Clearing sets the count to 0, past reasons included.
/// </summary>
public static class Unhappiness
{
	private const int MaxReasons = 200;

	/// <summary>Current and past reasons; null when the record does not read as one, which is then never written.</summary>
	public static (int Current, int Past)? Read(IMemory memory, ulong player)
	{
		try
		{
			ulong record = Record(memory, player);
			ulong count = record == 0 ? 0 : memory.Read<ulong>(record);
			if (count > MaxReasons)
			{
				return null;
			}
			int current = 0;
			for (ulong i = 0; i < count; i++)
			{
				ulong entry = memory.ReadPointer(record + 8 + i * 8);
				int start = memory.Read<ushort>(entry + 2), end = memory.Read<ushort>(entry + 6);
				if (start is < 2000 or > 2200 || end != 1900 && end is < 2000 or > 2200)
				{
					return null;
				}
				if (end == 1900)
				{
					current++;
				}
			}
			return (current, (int)count - current);
		}
		catch (MemoryAccessException)
		{
			return null;
		}
	}

	/// <summary>Returns how many current reasons were removed.</summary>
	public static int Clear(GameData data, ulong player, string label)
	{
		if (Read(data.Memory, player) is not { Current: > 0 } reasons)
		{
			return 0;
		}
		ulong record = Record(data.Memory, player);
		GameWrite.Apply(data, label, new[]
		{
			new PlannedWrite(record, GameWrite.U64((ulong)(reasons.Current + reasons.Past)), GameWrite.U64(0),
				Build.T("Mutsuzluk", "Unhappiness"), reasons.Current.ToString(), "0")
		});
		foreach (PlayerRow row in data.Players.Where(p => p.Address == player))
		{
			Medical.ReadStatus(data.Memory, row, data.GameDate);
		}
		return reasons.Current;
	}

	private static ulong Record(IMemory memory, ulong player)
	{
		ulong contract = memory.ReadPointer(player + 0x330);
		return contract == 0 ? 0 : memory.ReadPointer(contract + 0x30);
	}
}
