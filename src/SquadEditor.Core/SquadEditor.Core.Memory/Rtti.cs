using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SquadEditor.Core.Memory;

/// <summary>Finds a class's primary vtable through MSVC x64 RTTI, so layouts survive ASLR and patches.</summary>
public static class Rtti
{
	/// <summary>Where the vtables found are kept between runs, as places in the module; null keeps nothing.</summary>
	public static string? MemoFile { get; set; }

	private static readonly object MemoGate = new object();

	public static ulong? FindVtable(IMemory memory, MemoryRegion module, string typeName, uint colOffset = 0)
	{
		if (OperatingSystem.IsMacOS())
		{
			return ItaniumRtti.FindVtable(memory, module, typeName, colOffset);
		}
		// Searching reads the whole module three times. A kept place is used only if the game still has that class there.
		string key = $"{typeName}\t{colOffset}\t";
		if (MemoFile is { } memo && Known(memo, key) is { } rva && IsVtable(memory, module, module.Start + rva, typeName, colOffset))
		{
			return module.Start + rva;
		}
		ulong? found = Search(memory, module, typeName, colOffset);
		if (found != null && MemoFile is { } file)
		{
			Keep(file, key, found.Value - module.Start);
		}
		return found;
	}

	private static ulong? Known(string memo, string key)
	{
		lock (MemoGate)
		{
			try
			{
				string? line = File.Exists(memo) ? File.ReadLines(memo).FirstOrDefault(l => l.StartsWith(key, StringComparison.Ordinal)) : null;
				return line != null && ulong.TryParse(line.AsSpan(key.Length), out ulong rva) ? rva : null;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				return null;
			}
		}
	}

	private static void Keep(string memo, string key, ulong rva)
	{
		lock (MemoGate)
		{
			try
			{
				Directory.CreateDirectory(Path.GetDirectoryName(memo)!);
				var others = File.Exists(memo) ? File.ReadAllLines(memo).Where(l => !l.StartsWith(key, StringComparison.Ordinal)) : [];
				File.WriteAllLines(memo, others.Append(key + rva));
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				// Not kept: the next run searches again.
			}
		}
	}

	/// <summary>Whether this is the vtable of that class: same checks as the search, read directly.</summary>
	private static bool IsVtable(IMemory memory, MemoryRegion module, ulong vtable, string typeName, uint colOffset)
	{
		try
		{
			ulong col = memory.Read<ulong>(vtable - 8);
			if (col < module.Start || col >= module.End || memory.Read<uint>(col) != 1 || memory.Read<uint>(col + 4) != colOffset
				|| memory.Read<uint>(col + 20) != (uint)(col - module.Start))
			{
				return false;
			}
			byte[] name = Encoding.ASCII.GetBytes(typeName + "\0");
			return memory.ReadBytes(module.Start + memory.Read<uint>(col + 12) + 16, name.Length).AsSpan().SequenceEqual(name);
		}
		catch (MemoryAccessException)
		{
			return false;
		}
	}

	private static ulong? Search(IMemory memory, MemoryRegion module, string typeName, uint colOffset)
	{
		List<MemoryRegion> regions = PatternScanner.Clip(memory.GetRegions(), module).ToList();
		byte[] name = Encoding.ASCII.GetBytes(typeName + "\0");
		foreach (ulong hit in PatternScanner.Scan(memory, regions, Pattern.Parse(Hex(name)), 16))
		{
			// TypeDescriptor: pVFTable (8), spare (8), name.
			uint tdRva = (uint)(hit - 16 - module.Start);
			// CompleteObjectLocator: signature 1, offset of this vtable in the object (0 = primary), cdOffset, pTypeDescriptor (RVA).
			Pattern col = Pattern.Parse("01 00 00 00 " + Hex(BitConverter.GetBytes(colOffset)) + " ?? ?? ?? ?? " + Hex(BitConverter.GetBytes(tdRva)));
			foreach (ulong colAddress in PatternScanner.Scan(memory, regions, col, 64))
			{
				uint self = memory.Read<uint>(colAddress + 20);
				if (self != (uint)(colAddress - module.Start))
				{
					continue;
				}
				List<ulong> meta = PatternScanner.Scan(memory, regions, Pattern.Parse(Hex(BitConverter.GetBytes(colAddress))), 1);
				if (meta.Count > 0)
				{
					return meta[0] + 8;
				}
			}
		}
		return null;
	}

	private static string Hex(byte[] bytes)
	{
		return string.Join(" ", bytes.Select((byte b) => b.ToString("X2")));
	}
}
