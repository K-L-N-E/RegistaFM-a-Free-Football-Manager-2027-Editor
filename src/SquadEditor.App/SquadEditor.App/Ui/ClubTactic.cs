using System;
using System.Collections.Generic;
using System.Linq;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>One place of the tactic. X goes from the left flank (0) to the right one (1), Y from the opponent's goal (0) to ours (1).</summary>
public sealed record TacticPlace(uint PersonId, string Position, string Role, double X, double Y);

/// <summary>
/// The tactic and starting eleven the human manager has set for a team. The game keeps, per team, an object with the
/// team's id at -0x1018, a list of tactics at +8, the index of the one in use at +0x20 and the person ids of the
/// selection at +0x28 (eleven starters first). Other copies of the class are old selections: only the team's id tells
/// the current one. Read only.
/// </summary>
public static class ClubTactic
{
	private const uint LeftOfPair = 1u << 20, RightOfPair = 1u << 21;

	private static readonly (string Code, double X, double Y)[] Positions =
	{
		("GK", 0.5, 0.93), ("SW", 0.5, 0.85), ("DR", 0.88, 0.74), ("DL", 0.12, 0.74), ("DC", 0.5, 0.78),
		("WBR", 0.88, 0.60), ("WBL", 0.12, 0.60), ("DM", 0.5, 0.61), ("MR", 0.88, 0.44), ("ML", 0.12, 0.44),
		("MC", 0.5, 0.44), ("AMR", 0.88, 0.26), ("AML", 0.12, 0.26), ("AMC", 0.5, 0.27), ("ST", 0.5, 0.10)
	};

	/// <summary>Role by the bit of its mask; the two phases are numbered apart. The game's own names are in the language files, as Role.X and RoleName.X.</summary>
	private static readonly Dictionary<int, string> WithBall = new Dictionary<int, string>
	{
		[0] = "GK", [1] = "CB", [2] = "FB", [3] = "WB", [4] = "DM", [5] = "CM", [6] = "WM", [7] = "W", [9] = "AM", [10] = "DLF",
		[11] = "CFD", [12] = "BGK", [14] = "ACB", [15] = "DLP", [16] = "BBM", [17] = "AP", [18] = "TF", [19] = "P", [24] = "BCB",
		[27] = "IF", [29] = "NCB", [31] = "CHF", [32] = "FR", [35] = "HB", [38] = "AWB", [40] = "FN", [41] = "SS", [43] = "PW",
		[44] = "IWB", [45] = "WFD", [46] = "BBP", [48] = "WCM", [49] = "IW", [51] = "WCB", [52] = "IFB", [53] = "NGK", [54] = "OCB",
		[55] = "PWB", [56] = "CHM", [57] = "MP"
	};

	private static readonly Dictionary<int, string> WithoutBall = new Dictionary<int, string>
	{
		[0] = "GK", [1] = "SK", [2] = "LHK", [3] = "CB", [4] = "SCB", [5] = "CCB", [6] = "WCB", [7] = "SWCB", [8] = "CWCB", [9] = "FB",
		[10] = "PFB", [11] = "HFB", [12] = "WB", [13] = "PRWB", [14] = "HWB", [15] = "DM", [16] = "DDM", [17] = "PDM", [18] = "SDM",
		[19] = "WDM", [20] = "CM", [27] = "PCM", [28] = "SCM", [29] = "WCCM", [30] = "AM", [31] = "TAM", [32] = "OAM", [35] = "WM",
		[36] = "TWM", [37] = "WOWM", [38] = "W", [39] = "TW", [40] = "IOW", [41] = "WOW", [42] = "CFD", [43] = "TCF", [44] = "OCF",
		[45] = "SOCF"
	};

	/// <summary>Address of the team's object, 0 when not found. Scans the game's memory: several seconds, off the UI thread.</summary>
	public static ulong Find(IMemory memory, ulong team)
	{
		uint teamId = memory.Read<uint>(team + 8);
		return Transfers.Selections(memory).FirstOrDefault(o => Places(memory, o, teamId, true) != null);
	}

	/// <summary>The eleven places, or null when the object is no longer the team's.</summary>
	public static TacticPlace[]? Read(IMemory memory, ulong tactics, ulong team, bool withBall)
	{
		try
		{
			return Places(memory, tactics, memory.Read<uint>(team + 8), withBall);
		}
		catch (MemoryAccessException)
		{
			return null;
		}
	}

	private static TacticPlace[]? Places(IMemory memory, ulong tactics, uint teamId, bool withBall)
	{
		try
		{
			if (memory.Read<uint>(tactics - 0x1018) != teamId)
			{
				return null;
			}
			ulong begin = memory.ReadPointer(tactics + 8), end = memory.ReadPointer(tactics + 16);
			int index = memory.Read<sbyte>(tactics + 0x20);
			if (begin == 0 || index < 0 || begin + (ulong)index * 8 >= end)
			{
				return null;
			}
			ulong tactic = memory.ReadPointer(begin + (ulong)index * 8);
			byte[] pairing = memory.ReadBytes(tactic + 0x79C, 11);
			var slots = new (uint Mask, ulong Role)[11];
			for (int i = 0; i < 11; i++)
			{
				int place = withBall ? i : pairing[i];
				if (place > 10)
				{
					return null;
				}
				ulong record = tactic + (withBall ? 0x118u : 0x438u) + (ulong)place * 0x48;
				slots[i] = (memory.Read<uint>(record), memory.Read<ulong>(record + 0x40));
			}
			var result = new TacticPlace[11];
			for (int i = 0; i < 11; i++)
			{
				(uint mask, ulong roleMask) = slots[i];
				uint position = mask & 0xFFFFF;
				int bit = System.Numerics.BitOperations.TrailingZeroCount(position);
				if (System.Numerics.BitOperations.PopCount(position) != 1 || bit >= Positions.Length)
				{
					return null;
				}
				var (code, x, y) = Positions[bit];
				// Two in the centre stand closer than the outer ones of three.
				double shift = slots.Count(s => (s.Mask & 0xFFFFF) == position) > 2 ? 0.25 : 0.15;
				x += (mask & LeftOfPair) != 0 ? -shift : (mask & RightOfPair) != 0 ? shift : 0;
				ulong named = roleMask & ~(7UL << 21);
				string role = (withBall ? WithBall : WithoutBall).GetValueOrDefault(System.Numerics.BitOperations.TrailingZeroCount(named), "");
				result[i] = new TacticPlace(memory.Read<uint>(tactics + 0x28 + (ulong)i * 4), code, role, x, y);
			}
			return result;
		}
		catch (MemoryAccessException)
		{
			return null;
		}
	}
}
