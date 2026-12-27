using System;
using System.Collections.Generic;
using System.Linq;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>
/// A member of staff's "Preferred Jobs": 15 ratings (1-20), one per job family, read through the
/// pointer at person block +0xD0 (staff object +0x1D0). FM shows roles rated 10+ as green.
/// Index order checked against the contract job code of employed staff (FM27 layout notes).
/// </summary>
public static class StaffRoles
{
	private const long RolesPointer = 0xD0;
	private const int GreenFrom = 10;

	public static readonly (int Index, string Tr, string En)[] All =
	{
		(0, "Menajer", "Manager"),
		(1, "Asistan Menajer", "Assistant Manager"),
		(2, "Antrenör", "Coach"),
		(3, "Fizyoterapist", "Physio"),
		(4, "Gözlemci", "Scout"),
		(5, "Kaleci Antrenörü", "Goalkeeping Coach"),
		(6, "Kondisyon Antrenörü", "Fitness Coach"),
		(7, "Duran Top Antrenörü", "Set Piece Coach"),
		(8, "Başkan / Yönetim", "Chairman / Board"),
		(9, "Futbol Direktörü", "Director of Football"),
		(10, "Altyapı Sorumlusu", "Head of Youth Development"),
		(11, "Kiralama Sorumlusu", "Loan Manager"),
		(12, "Veri Analisti", "Data Analyst"),
		(13, "Spor Bilimcisi", "Sports Scientist"),
		(14, "Teknik Direktör", "Technical Director")
	};

	/// <summary>All role ratings of the person, strongest first.</summary>
	public static List<(string Label, int Rating)> Read(IMemory memory, ulong personBlock)
	{
		var list = new List<(string Label, int Rating)>();
		try
		{
			ulong pointer = memory.ReadPointer(personBlock + RolesPointer);
			if (pointer == 0)
			{
				return list;
			}
			byte[] raw = memory.ReadBytes(pointer, All.Length);
			foreach (var role in All)
			{
				int rating = raw[role.Index];
				if (rating is >= 1 and <= 20)
				{
					list.Add((Build.T(role.Tr, role.En), rating));
				}
			}
			list = list.OrderByDescending(r => r.Rating).ToList();
		}
		catch (MemoryAccessException)
		{
		}
		return list;
	}

	/// <summary>Roles FM shows green (10+), strongest first, e.g. "Coach 20 · Scout 18".</summary>
	public static string Display(IMemory memory, ulong personBlock)
	{
		return string.Join(" · ", Read(memory, personBlock).Where(r => r.Rating >= GreenFrom).Select(r => $"{r.Label} {r.Rating}"));
	}
}
