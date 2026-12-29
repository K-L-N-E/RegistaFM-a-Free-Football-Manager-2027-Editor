using System;
using System.Collections.Generic;

namespace SquadEditor.Core.Memory;

public interface IMemory
{
	bool TryRead(ulong address, Span<byte> buffer);

	bool TryWrite(ulong address, ReadOnlySpan<byte> data);

	IReadOnlyList<MemoryRegion> GetRegions();

	bool TryGetModule(string name, out MemoryRegion module);

	/// <summary>Reserves zeroed memory in the game, outside its own heap; 0 when that is not possible. Never given back: the game may hold a pointer to it.</summary>
	ulong Allocate(int size) => 0;
}
