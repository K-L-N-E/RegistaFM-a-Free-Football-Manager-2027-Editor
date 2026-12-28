using System;
using System.Collections.Generic;
using System.Linq;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>
/// Lending a player: he keeps his contract and his place in his club's lists, and gets a second
/// contract (LOAN_CONTRACT, 0x100 bytes) with the other club's senior team, held by the record at
/// player +0x338 (0x20 bytes). Both come from the game's own pools. The game sends him back itself.
/// </summary>
public static partial class Transfers
{
	private const int LoanContractSize = 0x100, LoanRecordSize = 0x20;
	private static (IMemory? Memory, ulong? Vtable) _loanVtable;

	/// <summary>The last day of the player's own contract, null when it has none.</summary>
	public static DateTime? ContractEnd(IMemory m, ulong player)
	{
		ulong contract = m.ReadPointer(player + PlayerContract);
		return contract == 0 ? null : ReadDate(m.ReadBytes(contract + LoanUntil, 4));
	}

	/// <summary>
	/// Works out lending the player to <paramref name="club"/> until <paramref name="until"/>, that club
	/// paying <paramref name="share"/> % of his wage, with an option to buy when the fee is above 0.
	/// </summary>
	public static MovePlan PlanLoan(GameData data, ulong player, ulong club, DateTime until, int share, long optionGbp)
	{
		IMemory m = data.Memory;
		string name = data.Read(player, data.PlayerDef, "Name");
		ulong team = m.ReadPointer(player + PlayerTeam), contract = m.ReadPointer(player + PlayerContract), block = player + PersonBlock;
		if (team == 0 || contract == 0)
		{
			throw Refuse("Serbest oyuncu kiralanamaz.", "A free agent cannot be loaned out.");
		}
		ulong record = m.ReadPointer(player + LoanRecord);
		if (record != 0 && m.ReadPointer(record) != 0)
		{
			throw Refuse("Oyuncu zaten kiralık.", "The player is on loan already.");
		}
		ulong employer = m.ReadPointer(contract + ContractTeam);
		if (m.ReadPointer(contract + ContractOwner) != block || m.Read<byte>(contract + ContractJob) != 1 || m.ReadPointer(contract + ContractSenior) != employer)
		{
			throw Refuse("Sözleşme beklenen yapıda değil.", "The contract is not as expected.");
		}
		ulong oldClub = m.ReadPointer(team + TeamClub);
		if (oldClub == 0 || m.ReadPointer(employer + TeamClub) != oldClub)
		{
			throw Refuse("Oyuncu, kulübünden ayrı tutulan bir B takımında; kiralanamaz.", "The player is in a B team the game keeps as a club of its own; he cannot be loaned out.");
		}
		if (club == oldClub)
		{
			throw Refuse("Oyuncu zaten bu kulüpte.", "The player is at this club already.");
		}
		if (m.Read<byte>(club + ClubWomen) != m.Read<byte>(oldClub + ClubWomen))
		{
			throw Refuse("Erkek ve kadın kulüpleri arasında taşıma yapılmaz.", "Players do not move between men's and women's clubs.");
		}
		if (until <= data.GameDate || ContractEnd(m, player) is { } end && until > end)
		{
			throw Refuse("Kiralık bugünden sonra ve oyuncunun sözleşmesinden önce bitmeli.", "The loan must end after today and no later than his contract.");
		}
		if (share is < 0 or > 100 || optionGbp is < 0 or > int.MaxValue)
		{
			throw Refuse("Maaş payı ya da opsiyon geçersiz.", "The wage share or the option is not valid.");
		}
		List<ulong> newTeams = Teams(m, club);
		if (newTeams.Count == 0)
		{
			throw Refuse("Kulübün A takımı bulunamadı.", "The club's senior team was not found.");
		}
		ulong senior = newTeams[0];
		PlayerList target = ReadList(m, senior);
		if (target.Items.Contains(player))
		{
			throw Refuse("Oyuncu zaten o takımın listesinde.", "The player is in that team's list already.");
		}

		string oldName = ClubName(data, oldClub), newName = ClubName(data, club);
		string field = Build.T("Kulüp", "Club"), loanField = Build.T("Kiralık", "Loan");
		var writes = new List<PlannedWrite>();
		var steps = new List<string>();
		(ulong modelLoan, ulong modelRecord) = LoanModel(data);

		(ulong slot, PlannedWrite header) = GamePool.Find(m, LoanContractSize, modelLoan).Take(m);
		writes.Add(header);
		byte[] own = m.ReadBytes(contract, ContractSize);
		int wage = (int)(BitConverter.ToInt32(own, 0x20) * (long)share / 100);
		writes.Add(new PlannedWrite(slot, m.ReadBytes(slot, LoanContractSize),
			LoanBytes(m.ReadBytes(modelLoan, LoanContractSize), block, senior, data.GameDate, until, wage, LoanStatus(m, player, own[0x54]), (int)optionGbp), loanField));
		if (record == 0)
		{
			(ulong recordSlot, PlannedWrite recordHeader) = GamePool.Find(m, LoanRecordSize, modelRecord).Take(m);
			writes.Add(recordHeader);
			byte[] bytes = new byte[LoanRecordSize];
			GameWrite.U64(slot).CopyTo(bytes, 0);
			writes.Add(new PlannedWrite(recordSlot, m.ReadBytes(recordSlot, LoanRecordSize), bytes, loanField));
			writes.Add(new PlannedWrite(player + LoanRecord, GameWrite.U64(0), GameWrite.U64(recordSlot), loanField));
		}
		else
		{
			writes.Add(new PlannedWrite(record, GameWrite.U64(0), GameWrite.U64(slot), loanField));
		}

		List<ulong> oldTeams = Teams(m, oldClub);
		foreach (ulong t in oldTeams)
		{
			foreach (long post in new[] { TeamCaptain, TeamVice })
			{
				if (m.ReadPointer(t + (ulong)post) == block)
				{
					writes.Add(new PlannedWrite(t + (ulong)post, GameWrite.U64(block), GameWrite.U64(0), Build.T("Kaptanlık", "Captaincy")));
					steps.Add(post == TeamCaptain ? Build.T("Kaptanlığı boşalır.", "His captaincy is left empty.") : Build.T("Kaptan yardımcılığı boşalır.", "His vice-captaincy is left empty."));
				}
			}
		}
		int emptied = SelectionWrites(m, player, oldTeams, writes);
		if (emptied > 0)
		{
			steps.Add(Build.F("Maç kadrosu seçimlerinden çıkar ({0} kopya).", "Taken out of the match selections ({0} copies).", emptied));
		}
		writes.Add(new PlannedWrite(contract + ContractListing, new[] { own[ContractListing] }, new[] { (byte)(own[ContractListing] & ~3) }, Build.T("Transfer listesi", "Transfer list")));

		Append(data, m, target, player, newName, writes, field);
		writes.Add(new PlannedWrite(player + PlayerTeam, GameWrite.U64(team), GameWrite.U64(senior), field, oldName, newName));

		steps.Add(Build.F("Kiralık {0:dd.MM.yyyy} günü biter; oyun onu {1} kulübüne döndürür.", "The loan ends on {0:dd.MM.yyyy}; the game then sends him back to {1}.", until, oldName));
		steps.Add(Build.F("{0} maaşın %{1} kadarını öder: {2}.", "{0} pays {1}% of his wage: {2}.", newName, share, Money.Format(wage, true)));
		steps.Add(optionGbp > 0 ? Build.F("Satın alma opsiyonu: {0}.", "Option to buy: {0}.", Money.Format(optionGbp, false)) : Build.T("Satın alma opsiyonu yok.", "No option to buy."));
		return new MovePlan(Build.F("{0}: {1} → {2} (kiralık).", "{0}: {1} → {2} (loan).", name, oldName, newName),
			steps, writes.Where(w => !w.Expected.AsSpan().SequenceEqual(w.Bytes)).ToList(), club, senior);
	}

	/// <summary>A running loan of the save and its record: they show which pools the game uses.</summary>
	private static (ulong Loan, ulong Record) LoanModel(GameData data)
	{
		IMemory m = data.Memory;
		if (_loanVtable.Memory != m && m.TryGetModule("game_plugin.dll", out MemoryRegion module))
		{
			_loanVtable = (m, Rtti.FindVtable(m, module, ".?AVLOAN_CONTRACT@db@@"));
		}
		if (_loanVtable.Vtable is { } vtable)
		{
			foreach (PlayerRow p in data.Players)
			{
				ulong loan = LoanContract(m, p.Address);
				if (loan != 0 && m.ReadPointer(loan) == vtable)
				{
					return (loan, m.ReadPointer(p.Address + LoanRecord));
				}
			}
		}
		throw Refuse("Oyunda örnek alınacak kiralık sözleşmesi yok.", "The game has no loan contract to model a new one on.");
	}

	/// <summary>His own squad status, or a first-team one when his is a youth or reserve status.</summary>
	private static byte LoanStatus(IMemory m, ulong player, byte own)
	{
		bool goalkeeper = m.Read<byte>(player + 0x150) >= 15;
		byte[] fits = goalkeeper ? new byte[] { 15, 16, 17, 20, 21 } : new byte[] { 1, 2, 3, 4, 5, 7, 9 };
		return fits.Contains(own) ? own : goalkeeper ? (byte)20 : (byte)4;
	}

	/// <summary>A loan contract as the game leaves one on its first day (read on the save), with our terms.</summary>
	private static byte[] LoanBytes(byte[] bytes, ulong block, ulong senior, DateTime today, DateTime until, int wage, byte status, int option)
	{
		void Put(int offset, params int[] values)
		{
			foreach (int value in values)
			{
				BitConverter.GetBytes(value).CopyTo(bytes, offset);
				offset += 4;
			}
		}
		GameWrite.U64(block).CopyTo(bytes, (int)ContractOwner);
		GameWrite.U64(senior).CopyTo(bytes, (int)ContractTeam);
		GameWrite.U64(senior).CopyTo(bytes, (int)ContractSenior);
		Put(0x20, wage);
		Put(0x28, 0, 0, 0, 0, 0, -1, -1);
		Date(bytes, 0x44, today).CopyTo(bytes, 0x44);
		Date(bytes, LoanUntil, until).CopyTo(bytes, (int)LoanUntil);
		Date(bytes, ContractJoined, today).CopyTo(bytes, (int)ContractJoined);
		Put(0x54, status | status << 16, 0x2D640000, 0xFF14, 0, 0, 0, 0);
		Put(0x90, -1, -1, -1, 0xFF, 0xCB0, 0);
		// Terms: may play in cups, may be recalled; the option to buy; no monthly fees; no matches yet.
		Put(0xB0, 0x106, 0, 0, 0, option > 0 ? option : -1, -1, -1, 0, 0, wage, -1, -1, -1, 0, 0x1000);
		Put(0xF4, unchecked((int)(option > 0 ? 0xFEFF0000 : 0xFFFF0000)), 0, 0xFFFF);
		return bytes;
	}

	/// <summary>
	/// Adds to a full list without releasing anyone: the team trades its list's memory with a team
	/// whose list has room to spare and whose players fit in the smaller one. Both keep their players.
	/// </summary>
	private static void AppendBySwap(GameData data, IMemory m, PlayerList list, ulong item, string owner, List<PlannedWrite> writes, string field)
	{
		int count = list.Items.Length, room = (int)((list.Capacity - list.Begin) / 8);
		foreach (ulong t in data.Clubs.SelectMany(c => Teams(m, c.Address)))
		{
			ulong begin = m.ReadPointer(t + TeamPlayers), end = m.ReadPointer(t + TeamPlayers + 8), capacity = m.ReadPointer(t + TeamPlayers + 16);
			if (t == list.Team || begin == 0 || end < begin || capacity < end || capacity - begin < (ulong)(count + 1) * 8 || end - begin > (ulong)room * 8)
			{
				continue;
			}
			PlayerList other = ReadList(m, t);
			if (other.Items.Contains(item))
			{
				continue; // a transfer takes him out of this list in the same plan
			}
			byte[] Bytes(IEnumerable<ulong> items, int length) => items.Concat(Enumerable.Repeat(0UL, length)).Take(length).SelectMany(BitConverter.GetBytes).ToArray();
			byte[] Header(ulong start, int used, ulong cap) => GameWrite.U64(start).Concat(Concat(start + (ulong)used * 8, cap)).ToArray();
			writes.Add(new PlannedWrite(other.Begin, m.ReadBytes(other.Begin, (count + 1) * 8), Bytes(list.Items.Append(item), count + 1), field));
			writes.Add(new PlannedWrite(list.Begin, m.ReadBytes(list.Begin, room * 8), Bytes(other.Items, room), field));
			writes.Add(new PlannedWrite(list.Header, m.ReadBytes(list.Header, 24), Header(other.Begin, count + 1, other.Capacity), field));
			writes.Add(new PlannedWrite(other.Header, m.ReadBytes(other.Header, 24), Header(list.Begin, other.Items.Length, list.Capacity), field));
			return;
		}
		throw Refuse($"{owner} listesi dolu ({count}) ve yer açılamadı.", $"{owner}'s list is full ({count}) and no slot could be freed.");
	}
}
