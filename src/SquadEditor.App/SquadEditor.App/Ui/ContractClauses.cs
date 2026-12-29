using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SquadEditor.Core.Editing;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

public sealed record ContractClause(int Index, ulong Address, int AmountGbp, short Param, byte TypeId)
{
	/// <summary>The kinds of clause as the game names them; {0} is the clause's condition. 0x26 was read against the game's own screen on 27.2.1.</summary>
	private static readonly Dictionary<byte, (string Tr, string En)> Names = new()
	{
		[0x00] = ("Serbest Kalma Bedeli", "Minimum Fee Release Clause"),
		[0x01] = ("Küme Düşme Serbest Kalma", "Relegation Release Clause"),
		[0x02] = ("Üst Lige Çıkamama Serbest Kalma", "Non-Promotion Release Clause"),
		[0x03] = ("Yıllık Maaş Artışı (%)", "Yearly Wage Rise (%)"),
		[0x04] = ("Üst Lige Çıkma Maaş Artışı (%)", "Promotion Wage Rise (%)"),
		[0x05] = ("Küme Düşme Maaş Kesintisi (%)", "Relegation Wage Drop (%)"),
		[0x08] = ("Sonraki Satıştan Pay (%)", "Share of the Next Sale (%)"),
		[0x09] = ("Sonraki Satış Kârından Pay (%{0}), şu tutarın üstünde", "Share of the Next Sale's Profit ({0}%), above"),
		[0x0A] = ("Sezonda {0} Lig Golü Bonusu", "Bonus After {0} League Goals in the Season"),
		[0x0B] = ("Son Sezonda Lig Maçıyla 1 Yıl Uzatma (maç)", "One-Year Extension After League Games, Final Season (games)"),
		[0x0C] = ("En Yüksek Maaşa Eşitleme", "Match Highest Earner Clause"),
		[0x0D] = ("{0} Lig Maçından Sonra Yeni Maaş", "New Wage After {0} League Games"),
		[0x0E] = ("En Üst Lige Çıkma Maaş Artışı (%)", "Top Division Promotion Wage Rise (%)"),
		[0x0F] = ("En Üst Ligden Düşme Maaş Kesintisi (%)", "Top Division Relegation Wage Drop (%)"),
		[0x10] = ("Yabancı Kulüplere Serbest Kalma", "Release Clause (Foreign Clubs)"),
		[0x11] = ("Serbest Kalma Bedeli (Üst Ligdeki Yerli Kulüpler)", "Release Clause (Domestic Clubs in a Higher Division)"),
		[0x12] = ("Serbest Kalma Bedeli (Yurtiçi)", "Minimum Fee Release Clause (Domestic)"),
		[0x13] = ("{0} Milli Maçtan Sonra Yeni Maaş", "New Wage After {0} International Appearances"),
		[0x14] = ("Maaşın Sponsorca Ödenen Kısmı (%)", "Part of the Wage Paid by a Sponsor (%)"),
		[0x15] = ("Gişe Gelirinden Pay (%)", "Share of Gate Receipts (%)"),
		[0x16] = ("Kulübün Uzatma Hakkı (yıl)", "Optional Extension by the Club (years)"),
		[0x17] = ("Teknik Adamlık İçin Tazminattan Vazgeçme", "No Compensation for a Managerial Role"),
		[0x19] = ("Çıkılan Son Sezonda Lig Maçıyla 1 Yıl Uzatma (maç)", "One-Year Extension After League Games, Promoted in the Final Season (games)"),
		[0x1A] = ("Ligde Kalınan Son Sezonda Lig Maçıyla 1 Yıl Uzatma (maç)", "One-Year Extension After League Games, Relegation Avoided in the Final Season (games)"),
		[0x1B] = ("Şampiyonlar Ligi Serbest Kalma", "Release Clause (Champions League)"),
		[0x1C] = ("MLS Garantili Sözleşme", "MLS Guaranteed Contract"),
		[0x1D] = ("Üst Lige Çıkınca Uzatma (yıl)", "Extension After Promotion (years)"),
		[0x1E] = ("Sakatlıkta Serbest Kalma", "Injury Release Clause"),
		[0x1F] = ("Serbest Kalma Bedeli (Kıta Kupalarındaki Kulüpler)", "Release Clause (Clubs in a Continental Competition)"),
		[0x20] = ("Maç Başı Bonus", "Appearance Fee"),
		[0x21] = ("Gol Bonusu", "Goal Bonus"),
		[0x22] = ("Gol Yememe Bonusu", "Clean Sheet Bonus"),
		[0x25] = ("Milli Maç Bonusu", "International Cap Bonus"),
		[0x26] = ("Kullanılmayan Yedek Bonusu", "Unused Sub Fee"),
		[0x27] = ("Asist Bonusu", "Assist Bonus"),
		[0x28] = ("Sezonda {0} Lig Asisti Bonusu", "Bonus After {0} League Assists in the Season"),
		[0x29] = ("Sezonda {0} Lig Golü ve Asisti Bonusu", "Bonus After {0} League Goals and Assists in the Season"),
		[0x37] = ("Küme Düşme Serbest Kalma (etkin)", "Relegation Release Clause (Active)"),
		[0x38] = ("Üst Lige Çıkamama Serbest Kalma (etkin)", "Non-Promotion Release Clause (Active)"),
	};

	private static readonly HashSet<byte> Percents = new() { 0x03, 0x04, 0x05, 0x08, 0x0E, 0x0F, 0x14, 0x15 };

	public bool IsKnown => Names.ContainsKey(TypeId);

	public bool IsMoney => AmountGbp >= 0;

	/// <summary>The amount is a new wage, kept a week as every wage.</summary>
	public bool IsWage => TypeId is 0x0D or 0x13;

	public bool IsBonus => TypeId is 0x0A or (>= 0x20 and <= 0x29);

	/// <summary>Clauses whose condition is the days from the contract's start until they end.</summary>
	public bool IsRelease => TypeId is 0x00 or 0x01 or 0x02 or 0x10 or 0x11 or 0x12 or 0x1B or 0x1F or 0x37 or 0x38;

	/// <summary>The day a release clause ends; null when it never does (no condition, or a mark past 20 years).</summary>
	public DateTime? Expiry(DateTime? start) => IsRelease && Param is >= 0 and <= ContractClauses.LongestClause ? start?.AddDays(Param) : null;

	/// <summary>Some clauses are there or not, without a value.</summary>
	public bool HasValue => IsMoney || Param >= 0;

	public string Label => Names.TryGetValue(TypeId, out var name) ? Build.F(name.Tr, name.En, Param) : Build.F("Sözleşme Maddesi #{0}", "Contract Clause #{0}", TypeId);

	public string ValueDisplay => IsMoney ? Money.Format(AmountGbp, IsWage) : !HasValue ? "—" : Percents.Contains(TypeId) ? Build.Percent(Param) : Param.ToString();
}

public sealed record CompetitionBonus(ulong Address, string Competition, int CompetitionId, int AmountGbp);

/// <summary>
/// Reads, edits, and removes existing clauses/bonuses in FULL_CONTRACT +0x68 (std::vector of 8-byte entries:
/// +0x00 i32 amount GBP (-1 if none), +0x04 i16 condition (-1 if none: percent, matches, or the days until a release clause ends),
/// +0x06 u8 type, +0x07 u8 flags).
/// The player is his address, or <see cref="FutureContract.Holder"/> for the contract he will get.
/// </summary>
public static class ContractClauses
{
	private const long PlayerContract = 0x330;
	private const long ClausesVector = 0x68;
	private const long ContractStart = 0x44, CompetitionVector = 0x80;
	public const int MaxClauses = 32;
	private const int EntrySize = 8;

	public static readonly (byte TypeId, bool IsMoney, string Tr, string En)[] Presets =
	{
		(0x00, true, "Serbest Kalma Bedeli", "Minimum Fee Release Clause"),
		(0x20, true, "Maç Başı Bonus", "Appearance Fee"),
		(0x21, true, "Gol Bonusu", "Goal Bonus"),
		(0x22, true, "Gol Yememe Bonusu", "Clean Sheet Bonus"),
		(0x26, true, "Kullanılmayan Yedek Bonusu", "Unused Sub Fee"),
		(0x03, false, "Yıllık Maaş Artışı (%)", "Yearly Wage Rise (%)"),
		(0x05, false, "Küme Düşme Maaş Kesintisi (%)", "Relegation Wage Drop (%)"),
		(0x04, false, "Üst Lige Çıkma Maaş Artışı (%)", "Promotion Wage Rise (%)")
	};

	/// <summary>Whether the list has a free place; without one, Add moves it to memory of the editor's own.</summary>
	public static bool HasRoom(IMemory m, ulong player)
	{
		try
		{
			ulong contract = m.ReadPointer(player + PlayerContract);
			return contract != 0 && ReadList(m, contract) is { } list && list.Begin != 0 && list.Capacity - list.End >= EntrySize && list.End - list.Begin < EntrySize * MaxClauses;
		}
		catch (MemoryAccessException)
		{
			return false;
		}
	}

	/// <summary>Null when the three pointers do not read as a list, which is then never written.</summary>
	private static (ulong Begin, ulong End, ulong Capacity)? ReadList(IMemory m, ulong contract)
	{
		ulong begin = m.ReadPointer(contract + ClausesVector), end = m.ReadPointer(contract + ClausesVector + 8), capacity = m.ReadPointer(contract + ClausesVector + 16);
		bool sane = begin == 0 ? end == 0 && capacity == 0 : end >= begin && capacity >= end && (end - begin) % EntrySize == 0 && end - begin <= EntrySize * MaxClauses;
		return sane ? (begin, end, capacity) : null;
	}

	/// <summary>
	/// Adds a clause. The game's list almost never has a free place: it is then copied, with the new clause, to memory
	/// reserved for it, and the contract is pointed there in one write. The game did not make that memory, so it could
	/// crash when it frees the list; once the save is loaded again the game has built a list of its own.
	/// Returns true when the list was moved.
	/// </summary>
	public static bool Add(GameData data, ulong player, byte typeId, bool isMoney, string valueInput, string entityLabel)
	{
		if (AppSettings.Current.ReadOnlyMode)
		{
			throw new InvalidOperationException(Build.T("Salt okunur mod açık.", "Read-only mode is on."));
		}
		(byte[] entry, string display) = Entry(typeId, isMoney, valueInput);
		IMemory m = data.Memory;
		ulong contract = m.ReadPointer(player + PlayerContract);
		if (contract == 0)
		{
			throw new InvalidOperationException(Build.T("Oyuncunun aktif sözleşmesi yok.", "Player has no active contract."));
		}
		if (ReadList(m, contract) is not { } list)
		{
			throw new InvalidOperationException(Build.T("Madde listesi okunamadı; hiçbir şey yazılmadı.", "The clause list could not be read; nothing was written."));
		}
		int size = (int)(list.End - list.Begin);
		if (size >= EntrySize * MaxClauses)
		{
			throw new InvalidOperationException(Build.F("Bir sözleşmede en çok {0} madde olabilir.", "A contract can hold {0} clauses at most.", MaxClauses));
		}
		string label = new ContractClause(0, 0, isMoney ? 0 : -1, 0, typeId).Label;
		string batch = Build.F("{0}: Sözleşme maddesi ekle", "{0}: Add clause", entityLabel);
		byte[] pointers = m.ReadBytes(contract + ClausesVector, 24);
		if (list.Begin != 0 && list.Capacity - list.End >= EntrySize)
		{
			GameWrite.Apply(data, batch, new[]
			{
				new PlannedWrite(list.End, m.ReadBytes(list.End, EntrySize), entry, label, "—", display),
				new PlannedWrite(contract + ClausesVector, pointers, Pointers(list.Begin, list.End + EntrySize, list.Capacity), label)
			});
			return false;
		}
		byte[] moved = new byte[size + EntrySize];
		if (size > 0)
		{
			m.ReadBytes(list.Begin, size).CopyTo(moved, 0);
		}
		entry.CopyTo(moved, size);
		ulong place = m.Allocate(EntrySize * MaxClauses);
		if (place == 0)
		{
			throw new InvalidOperationException(Build.T("Oyunda yer ayrılamadı; hiçbir şey yazılmadı.", "No room could be reserved in the game; nothing was written."));
		}
		GameWrite.Apply(data, batch, new[]
		{
			new PlannedWrite(place, new byte[moved.Length], moved, label, "—", display),
			new PlannedWrite(contract + ClausesVector, pointers, Pointers(place, place + (ulong)moved.Length, place + EntrySize * MaxClauses), label)
		});
		return true;
	}

	private static byte[] Pointers(params ulong[] values) => values.SelectMany(BitConverter.GetBytes).ToArray();

	private static (byte[] Entry, string Display) Entry(byte typeId, bool isMoney, string valueInput)
	{
		string cleaned = valueInput.Trim().Replace(" ", "").Replace("£", "").Replace("€", "").Replace("$", "").Replace("₺", "").Replace("%", "").Replace(",", ".");
		if (!double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) || val < 0)
		{
			throw new FormatException(Build.T("Geçerli bir sayı gir.", "Enter a valid number."));
		}
		byte[] entry = new byte[EntrySize];
		string display;
		if (isMoney)
		{
			int gbp = (int)Math.Clamp(Math.Round(Money.FromDisplay(val, false)), 0, 2_000_000_000);
			BitConverter.GetBytes(gbp).CopyTo(entry, 0);
			// Without a condition a release clause never ends; 0 would end it the day it starts.
			BitConverter.GetBytes((short)-1).CopyTo(entry, 4);
			display = Money.Format(gbp, false);
		}
		else
		{
			BitConverter.GetBytes(-1).CopyTo(entry, 0);
			short p = (short)Math.Clamp(Math.Round(val), 0, 100);
			BitConverter.GetBytes(p).CopyTo(entry, 4);
			display = Build.Percent(p);
		}
		entry[6] = typeId;
		entry[7] = 0;
		return (entry, display);
	}

	/// <summary>Puts a new clause in the place of one: the only way to add when the contract has no room. Nothing else moves.</summary>
	public static void Replace(GameData data, ulong player, ContractClause old, byte typeId, bool isMoney, string valueInput, string entityLabel)
	{
		(byte[] entry, string display) = Entry(typeId, isMoney, valueInput);
		IMemory m = data.Memory;
		if (!Read(m, player).Contains(old))
		{
			throw new InvalidOperationException(Build.T("Bu madde bu arada değişti; hiçbir şey yazılmadı.", "This clause has changed in the meantime; nothing was written."));
		}
		ulong contract = m.ReadPointer(player + PlayerContract);
		byte[] list = m.ReadBytes(contract + ClausesVector, 24);
		string label = new ContractClause(0, 0, isMoney ? 0 : -1, 0, typeId).Label;
		GameWrite.Apply(data, Build.F("{0}: Sözleşme maddesi değiştir", "{0}: Replace clause", entityLabel), new[]
		{
			new PlannedWrite(contract + ClausesVector, list, list, label, Watch: true),
			new PlannedWrite(old.Address, m.ReadBytes(old.Address, EntrySize), entry, label, $"{old.Label} {old.ValueDisplay}", display)
		});
	}

	internal const int LongestClause = 7305;

	/// <summary>The day the contract starts.</summary>
	public static DateTime? Start(IMemory m, ulong player)
	{
		byte[] raw = new byte[4];
		ulong contract = m.ReadPointer(player + PlayerContract);
		if (contract == 0 || !m.TryRead(contract + ContractStart, raw))
		{
			return null;
		}
		int day = BitConverter.ToUInt16(raw, 0) & 0x1FF, year = BitConverter.ToUInt16(raw, 2);
		return day is > 0 and <= 366 && year is > 1900 and < 3000 ? new DateTime(year, 1, 1).AddDays(day - 1) : null;
	}

	/// <summary>Sets the day a release clause ends; an empty text means never.</summary>
	public static void UpdateExpiry(GameData data, ulong player, ContractClause clause, string input, string entityLabel)
	{
		IMemory m = data.Memory;
		short days = -1;
		string text = input.Trim();
		if (text.Length > 0 && text != "—")
		{
			if (!DateTime.TryParseExact(text, new[] { "d.M.yyyy", "d/M/yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime day))
			{
				throw new FormatException(Build.T("Tarihi GG.AA.YYYY olarak gir.", "Enter the date as DD.MM.YYYY."));
			}
			// The game deletes a release clause whose day has passed.
			if (Start(m, player) is not { } start || day <= data.GameDate || (day - start).TotalDays is < 1 or > LongestClause)
			{
				throw new InvalidOperationException(Build.T("Tarih bugünden sonra ve sözleşme başlangıcından en çok 20 yıl sonra olmalı.", "The date must be after today and within 20 years of the contract's start."));
			}
			days = (short)(day - start).TotalDays;
		}
		if (!clause.IsRelease || !Read(m, player).Contains(clause))
		{
			throw new InvalidOperationException(Build.T("Bu madde bu arada değişti; hiçbir şey yazılmadı.", "This clause has changed in the meantime; nothing was written."));
		}
		ulong contract = m.ReadPointer(player + PlayerContract);
		byte[] list = m.ReadBytes(contract + ClausesVector, 24), entry = m.ReadBytes(clause.Address, EntrySize), began = m.ReadBytes(contract + ContractStart, 4);
		byte[] changed = entry.ToArray();
		BitConverter.GetBytes(days).CopyTo(changed, 4);
		GameWrite.Apply(data, Build.F("{0}: Madde bitiş tarihi", "{0}: Clause end date", entityLabel), new[]
		{
			new PlannedWrite(contract + ClausesVector, list, list, clause.Label, Watch: true),
			new PlannedWrite(contract + ContractStart, began, began, clause.Label, Watch: true),
			new PlannedWrite(clause.Address, entry, changed, clause.Label, clause.Param.ToString(), days.ToString())
		});
	}

	/// <summary>What the contract pays for a competition: its number in the game at +0x14, the amount at +0x18 of each 32 bytes.</summary>
	public static IReadOnlyList<CompetitionBonus> CompetitionBonuses(GameData data, ulong player)
	{
		var list = new List<CompetitionBonus>();
		IMemory m = data.Memory;
		try
		{
			ulong contract = m.ReadPointer(player + PlayerContract);
			if (contract == 0) return list;
			ulong begin = m.ReadPointer(contract + CompetitionVector), end = m.ReadPointer(contract + CompetitionVector + 8);
			if (begin == 0 || end <= begin || end - begin > 32 * 32 || (end - begin) % 32 != 0) return list;
			var names = new Dictionary<int, string>();
			foreach (CompRow comp in data.Competitions)
			{
				names.TryAdd(m.Read<int>(comp.Address + 8), comp.Name);
			}
			for (ulong at = begin; at < end; at += 32)
			{
				int id = m.Read<int>(at + 0x14);
				list.Add(new CompetitionBonus(at, names.GetValueOrDefault(id) ?? $"#{id}", id, m.Read<int>(at + 0x18)));
			}
		}
		catch (MemoryAccessException)
		{
		}
		return list;
	}

	public static void UpdateCompetitionBonus(GameData data, ulong player, CompetitionBonus bonus, string input, string entityLabel)
	{
		int gbp = BitConverter.ToInt32(Entry(0x20, true, input).Entry, 0);
		IMemory m = data.Memory;
		if (!CompetitionBonuses(data, player).Contains(bonus))
		{
			throw new InvalidOperationException(Build.T("Bu madde bu arada değişti; hiçbir şey yazılmadı.", "This clause has changed in the meantime; nothing was written."));
		}
		ulong contract = m.ReadPointer(player + PlayerContract);
		byte[] list = m.ReadBytes(contract + CompetitionVector, 24);
		GameWrite.Apply(data, Build.F("{0}: Turnuva bonusu", "{0}: Competition bonus", entityLabel), new[]
		{
			new PlannedWrite(contract + CompetitionVector, list, list, bonus.Competition, Watch: true),
			new PlannedWrite(bonus.Address + 0x18, BitConverter.GetBytes(bonus.AmountGbp), BitConverter.GetBytes(gbp), bonus.Competition, Money.Format(bonus.AmountGbp, false), Money.Format(gbp, false))
		});
	}

	public static IReadOnlyList<ContractClause> Read(IMemory m, ulong player)
	{
		var list = new List<ContractClause>();
		try
		{
			ulong contract = m.ReadPointer(player + PlayerContract);
			if (contract == 0) return list;
			ulong begin = m.ReadPointer(contract + ClausesVector);
			ulong end = m.ReadPointer(contract + ClausesVector + 8);
			if (begin == 0 || end <= begin || end - begin > EntrySize * MaxClauses || (end - begin) % EntrySize != 0)
			{
				return list;
			}
			int count = (int)((end - begin) / EntrySize);
			byte[] raw = m.ReadBytes(begin, count * EntrySize);
			for (int i = 0; i < count; i++)
			{
				int o = i * EntrySize;
				int amt = BitConverter.ToInt32(raw, o);
				short param = BitConverter.ToInt16(raw, o + 4);
				byte type = raw[o + 6];
				list.Add(new ContractClause(i, begin + (ulong)o, amt, param, type));
			}
		}
		catch (MemoryAccessException)
		{
		}
		return list;
	}

	public static void UpdateValue(GameData data, ContractClause clause, string input, string entityLabel)
	{
		if (!clause.HasValue)
		{
			throw new InvalidOperationException(Build.T("Bu maddenin değiştirilecek bir değeri yok.", "This clause has no value to change."));
		}
		if (AppSettings.Current.ReadOnlyMode)
		{
			throw new InvalidOperationException(Build.T("Salt okunur mod açık.", "Read-only mode is on."));
		}
		string cleaned = input.Trim().Replace(" ", "").Replace("£", "").Replace("€", "").Replace("$", "").Replace("₺", "").Replace("%", "").Replace(",", ".");
		if (!double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) || val < 0)
		{
			throw new FormatException(Build.T("Geçerli bir sayı gir.", "Enter a valid number."));
		}
		if (clause.IsMoney)
		{
			int gbp = (int)Math.Clamp(Math.Round(Money.FromDisplay(val, clause.IsWage)), 0, 2_000_000_000);
			data.Session.History.Apply(data.Memory, clause.Address, BitConverter.GetBytes(gbp),
				new EditInfo(entityLabel, clause.Label, clause.ValueDisplay, Money.Format(gbp, clause.IsWage)), guarded: true);
		}
		else
		{
			short p = (short)Math.Clamp(Math.Round(val), 0, 100);
			data.Session.History.Apply(data.Memory, clause.Address + 4, BitConverter.GetBytes(p),
				new EditInfo(entityLabel, clause.Label, clause.ValueDisplay, (clause with { Param = p }).ValueDisplay), guarded: true);
		}
	}

	public static void Remove(GameData data, ulong player, int index, string entityLabel)
	{
		if (AppSettings.Current.ReadOnlyMode)
		{
			throw new InvalidOperationException(Build.T("Salt okunur mod açık.", "Read-only mode is on."));
		}
		IMemory m = data.Memory;
		ulong contract = m.ReadPointer(player + PlayerContract);
		if (contract == 0) return;
		ulong begin = m.ReadPointer(contract + ClausesVector);
		ulong end = m.ReadPointer(contract + ClausesVector + 8);
		int count = (int)((end - begin) / EntrySize);
		if (index < 0 || index >= count) return;
		byte[] raw = m.ReadBytes(begin, count * EntrySize);
		using (data.Session.History.BeginBatch(Build.F("{0}: Sözleşme maddesi sil", "{0}: Remove clause", entityLabel)))
		{
			for (int i = index; i < count - 1; i++)
			{
				byte[] next = raw.AsSpan((i + 1) * EntrySize, EntrySize).ToArray();
				data.Session.History.Apply(m, begin + (ulong)(i * EntrySize), next, new EditInfo(entityLabel, Build.T("Sözleşme maddesi", "Clause"), "", ""), guarded: true);
			}
			data.Session.History.Apply(m, contract + ClausesVector + 8, BitConverter.GetBytes(end - EntrySize),
				new EditInfo(entityLabel, Build.T("Sözleşme maddesi", "Clause"), $"{count}", $"{count - 1}"), guarded: true);
		}
	}
}
