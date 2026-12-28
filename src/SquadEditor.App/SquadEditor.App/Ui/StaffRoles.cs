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

	/// <summary>
	/// Contract job code -> index in <see cref="All"/>. Checked on 31 789 employed staff of a live save: each code's
	/// people have that role as their strongest preferred one. Board jobs are left out: the game gives them no clear role.
	/// </summary>
	private static readonly Dictionary<byte, int> ByJob = new()
	{
		[2] = 2, [10] = 9, [12] = 3, [14] = 4, [16] = 0, [18] = 0, [20] = 1, [22] = 7, [26] = 6, [34] = 5, [38] = 3, [40] = 13,
		[44] = 4, [46] = 3, [48] = 13, [50] = 3, [58] = 12, [60] = 12, [62] = 12, [64] = 10, [86] = 11, [88] = 14
	};

	/// <summary>
	/// Attributes that matter for each role, in the order of <see cref="All"/>. The game has no such list for staff: these are
	/// the ones that stand out among the people doing the job in the game, completed with its attribute descriptions and FM27 guides.
	/// </summary>
	private static readonly (string[] Key, string[] Useful)[] Attributes =
	{
		(new[] { "Man Management", "Motivating" }, new[] { "Tactical", "Determination", "Authority" }),
		(new[] { "Man Management", "Motivating", "Tactical" }, new[] { "Attacking", "Defending", "Possession", "Technical" }),
		(new[] { "Attacking", "Defending", "Possession", "Tactical", "Technical" }, new[] { "Determination", "Authority", "Motivating" }),
		(new[] { "Physiotherapy" }, new[] { "Sports Science" }),
		(new[] { "Judging Player Ability", "Judging Player Potential" }, new[] { "Tactical Knowledge", "Adaptability" }),
		(new[] { "Goalkeeping" }, new[] { "Determination", "Authority", "Motivating" }),
		(new[] { "Fitness" }, new[] { "Determination", "Authority", "Motivating" }),
		(new[] { "Set Pieces" }, new[] { "Tactical Knowledge", "Determination", "Authority", "Motivating" }),
		(Array.Empty<string>(), Array.Empty<string>()),
		(new[] { "Judging Player Ability", "Judging Player Potential", "Negotiating" }, new[] { "Judging Staff Ability", "Man Management" }),
		(new[] { "Working with Youngsters", "Judging Player Potential" }, new[] { "Judging Player Ability", "Judging Staff Ability" }),
		(new[] { "Judging Player Ability", "Judging Player Potential", "Man Management" }, new[] { "Data Analysis", "Working with Youngsters" }),
		(new[] { "Data Analysis" }, new[] { "Judging Player Ability", "Tactical Knowledge" }),
		(new[] { "Sports Science" }, new[] { "Fitness", "Physiotherapy" }),
		(new[] { "Judging Staff Ability", "Man Management" }, new[] { "Negotiating", "Judging Player Ability", "Judging Player Potential" })
	};

	/// <summary>The role to highlight: the current job, else the strongest preferred role. Null when there is nothing to highlight.</summary>
	public static int? Main(IMemory memory, ulong personBlock, byte jobCode)
	{
		if (!ByJob.TryGetValue(jobCode, out int role))
		{
			string? best = Read(memory, personBlock).Where(r => r.Rating >= GreenFrom).Select(r => r.Label).FirstOrDefault();
			role = Array.FindIndex(All, r => Build.T(r.Tr, r.En) == best);
		}
		return role >= 0 && Attributes[role].Key.Length > 0 ? role : null;
	}

	/// <summary>2 = key attribute for the role, 1 = useful, 0 = neither (levels of <see cref="Build.Row"/>).</summary>
	public static int HighlightLevel(int? role, string attribute)
	{
		return role is not { } r ? 0 : Attributes[r].Key.Contains(attribute) ? 2 : Attributes[r].Useful.Contains(attribute) ? 1 : 0;
	}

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
