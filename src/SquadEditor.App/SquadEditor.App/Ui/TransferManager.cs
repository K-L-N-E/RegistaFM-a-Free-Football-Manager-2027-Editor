using System;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>Finds the game's TRANSFER_MANAGER (offers, moves due, work permits). The first search reads all its memory.</summary>
internal static class TransferManager
{
	private static readonly object Gate = new object();
	private static (IMemory? Memory, ulong Vtable, ulong Address) _known;

	/// <summary>What <paramref name="read"/> makes of the manager; it returns null for an object that does not hold up. Null when none does.</summary>
	internal static T? Read<T>(IMemory m, Func<ulong, T?> read) where T : struct
	{
		T? Try(ulong at)
		{
			try
			{
				return m.ReadPointer(at) == _known.Vtable ? read(at) : null;
			}
			catch (MemoryAccessException)
			{
				return null;
			}
		}
		lock (Gate)
		{
			if (_known.Memory != m)
			{
				_known = (m, m.TryGetModule("game_plugin.dll", out MemoryRegion module) ? Rtti.FindVtable(m, module, ".?AVTRANSFER_MANAGER@@") ?? 0 : 0, 0);
			}
			if (_known.Vtable == 0)
			{
				return null;
			}
			if (_known.Address != 0 && Try(_known.Address) is { } known)
			{
				return known;
			}
			foreach (ulong at in ObjectScanner.FindObjects(m, _known.Vtable, 64))
			{
				if (Try(at) is { } found)
				{
					_known.Address = at;
					return found;
				}
			}
			return null;
		}
	}
}
