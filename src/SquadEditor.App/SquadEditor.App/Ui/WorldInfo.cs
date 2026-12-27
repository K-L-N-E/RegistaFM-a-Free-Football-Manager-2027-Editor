using System;
using System.Text;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>
/// Extra read-only facts for nations and competitions, read at FM27 offsets published by the
/// FMLibreEditor project (tozmoz/FMLibreEditor, profiles/fm27/layout.toml and docs/recon).
/// Every pointer is checked and every value range-checked, so a wrong offset gives an empty field.
/// </summary>
public static class WorldInfo
{
	/// <summary>Reads an FM string stored at a field address (pointer to length + UTF-8 bytes).</summary>
	private static string FmString(IMemory m, ulong fieldAddress)
	{
		ulong p = m.ReadPointer(fieldAddress);
		if (p == 0)
		{
			return "";
		}
		int len = m.Read<int>(p);
		if (len <= 0 || len > 512)
		{
			return "";
		}
		return Encoding.UTF8.GetString(m.ReadBytes(p + 4, len));
	}

	/// <summary>Follows <paramref name="ptrOffset"/> then reads the FM string at +<paramref name="strOffset"/>.</summary>
	private static string PointerString(IMemory m, ulong owner, long ptrOffset, long strOffset)
	{
		ulong p = m.ReadPointer(owner + (ulong)ptrOffset);
		return p == 0 ? "" : FmString(m, p + (ulong)strOffset);
	}

	/// <summary>Fills the read-only nation extras on <paramref name="row"/>.</summary>
	public static void FillNation(IMemory m, ulong address, NationRow row)
	{
		try
		{
			row.Capital = PointerString(m, address, 0xE8, 0x18);
			row.Continent = PointerString(m, address, 0xF0, 0x18);
			string currency = PointerString(m, address, 0x100, 0x20);
			row.Currency = currency.Length > 0 ? currency : PointerString(m, address, 0x100, 0x18);

			uint population = m.Read<uint>(address + 0x1E4);
			row.Population = population <= 2_000_000_000 ? population : 0;

			// Men's national-team container: founding year and world ranking.
			ulong container = m.ReadPointer(address + 0x108);
			if (container == 0)
			{
				return;
			}
			ushort founded = m.Read<ushort>(container + 0x868);
			row.Founded = founded is >= 1850 and <= 2030 ? founded : 0;
			float points = m.Read<float>(container + 0x274);
			ushort count = m.Read<ushort>(container + 0x278);
			if (count is >= 1 and <= 600 && !float.IsNaN(points) && points is >= 0 and < 100000)
			{
				ushort rank = m.Read<ushort>(container + 0x27A + (ulong)((count - 1) * 2));
				row.WorldRank = rank is >= 1 and <= 400 ? rank : 0;
				row.RankPoints = points;
			}
		}
		catch (MemoryAccessException)
		{
		}
	}

	/// <summary>The nation a competition belongs to (db::COMP +0x60, name at +0x18).</summary>
	public static string CompNation(IMemory m, ulong address)
	{
		try
		{
			return PointerString(m, address, 0x60, 0x18);
		}
		catch (MemoryAccessException)
		{
			return "";
		}
	}
}
