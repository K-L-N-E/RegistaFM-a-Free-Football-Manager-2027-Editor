using System;
using System.Collections.Generic;
using System.Linq;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>A transfer not made yet. Day: when the player moves, known once the deal is signed.</summary>
public sealed record PendingDeal(ulong Address, PlayerRow Player, ulong FromClub, ulong ToClub, string From, string To, long Fee, byte State, DateTime? Day, bool HasExtras)
{
	public bool IsSigned => State == PendingDeals.Signed;

	/// <summary>What a deal not signed yet waits for.</summary>
	public string Stage => State switch
	{
		PendingDeals.InProgress => Build.T("sözleşme aşamasında", "at the contract stage"),
		PendingDeals.WorkPermit => Build.T("çalışma izni bekliyor", "waiting for a work permit"),
		_ => Build.T("onay bekliyor", "to be confirmed")
	};
}

/// <summary>
/// The contract a player gets once his transfer is made, kept apart until then.
/// Holder stands for the player's address wherever a contract is read through player +0x330 (layout fields, ContractClauses).
/// </summary>
public sealed record FutureContract(ulong Agreement, ulong Contract, PendingDeal Deal)
{
	public ulong Holder => Agreement + PendingDeals.AgreedContract - 0x330;
}

/// <summary>
/// The transfers agreed but not made yet, and their price.
///
/// The game's TRANSFER_MANAGER keeps every offer as a pointer in its list at +0x20, and the moves due on a day in the
/// one at +0x50 (person, day, number of the offer, which is its place in the first list). An offer holds the person at
/// +0x38, the two teams at +0x40 (buying) and +0x50 (selling), the price in pounds at +0x58 and its state at +0x8D:
/// 8 at the contract stage and 10 waiting for a work permit (both as the game shows them),
/// 18 agreed by all and waiting for the manager, 19 signed and waiting for its day, 20 made.
/// A person's agreements with clubs are listed at +0x328: the contract at +0x10, the number of the offer at +0x28.
/// Read on FM27 27.2.1: FMRTE changes the price alone, and the game then took the new one from the transfer budget.
/// </summary>
public static class PendingDeals
{
	private const long Offers = 0x20, Due = 0x50;
	private const int Person = 0x38, Buyer = 0x40, Seller = 0x50, Fee = 0x58, Number = 0x5C, StateAt = 0x8D, Extras = 0xA8, OfferSize = 0xD0, ExtrasSize = 0xD0;
	internal const byte InProgress = 8, WorkPermit = 10, ToConfirm = 18, Signed = 19;
	private const long PlayerAgreements = 0x328, AgreedOffer = 0x28;
	internal const ulong AgreedContract = 0x10;
	private const long PersonBlock = 0x288, MaxFee = 1_000_000_000;

	/// <summary>Reads every offer of the save, so away from the UI thread. Null when the game's list is not found.</summary>
	public static List<PendingDeal>? Find(GameData data, IReadOnlyCollection<ulong> clubs)
	{
		IMemory m = data.Memory;
		if (OfferType(m) is not { } offerType || TransferManager.Read(m, at => ReadLists(m, at, offerType)) is not { } lists)
		{
			return null;
		}
		Dictionary<uint, DateTime?> days = Days(m, lists.Due);
		var found = new List<PendingDeal>();
		byte[] offer = new byte[OfferSize];
		for (int i = 0; i < lists.Offers.Length; i++)
		{
			if (lists.Offers[i] != 0 && m.TryRead(lists.Offers[i], offer) && BitConverter.ToUInt64(offer, 0) == offerType && IsPending(offer[StateAt])
				&& (clubs.Contains(Club(m, BitConverter.ToUInt64(offer, Seller))) || clubs.Contains(Club(m, BitConverter.ToUInt64(offer, Buyer))))
				&& Read(data, lists.Offers[i], offer, offer[StateAt] == Signed ? days.GetValueOrDefault((uint)i) : null) is { } deal)
			{
				found.Add(deal);
			}
		}
		return found;
	}

	private static Dictionary<uint, DateTime?> Days(IMemory m, ulong[] moves)
	{
		var days = new Dictionary<uint, DateTime?>();
		foreach (ulong due in moves)
		{
			byte[] move = m.ReadBytes(due, 16);
			days[BitConverter.ToUInt32(move, 12)] = Date(move, 8);
		}
		return days;
	}

	private static bool IsPending(byte state) => state is InProgress or WorkPermit or ToConfirm or Signed;

	/// <summary>The contract agreed for a pending transfer of this player, the most advanced if several; null when there is none. The first call can be slow, as Find.</summary>
	public static FutureContract? Future(GameData data, ulong player)
	{
		IMemory m = data.Memory;
		try
		{
			ulong list = m.ReadPointer(player + PlayerAgreements);
			if (list == 0 || Pointers(m, list) is not { Length: > 0 } agreements || OfferType(m) is not { } offerType || TransferManager.Read(m, at => ReadLists(m, at, offerType)) is not { } lists)
			{
				return null;
			}
			byte[] offer = new byte[OfferSize];
			FutureContract? best = null;
			foreach (ulong agreement in agreements)
			{
				uint number = m.Read<uint>(agreement + AgreedOffer);
				if (number >= lists.Offers.Length || lists.Offers[number] == 0 || !m.TryRead(lists.Offers[number], offer) || BitConverter.ToUInt64(offer, 0) != offerType
					|| !IsPending(offer[StateAt]) || BitConverter.ToUInt32(offer, Number) != number || BitConverter.ToUInt64(offer, Person) != player + PersonBlock)
				{
					continue;
				}
				ulong contract = m.ReadPointer(agreement + AgreedContract);
				// The contract names its player and its club: both must be those of the offer.
				if (contract != 0 && m.ReadPointer(contract + 8) == player + PersonBlock && Read(data, lists.Offers[number], offer, offer[StateAt] == Signed ? Days(m, lists.Due).GetValueOrDefault(number) : null) is { } deal
					&& deal.ToClub != 0 && Club(m, m.ReadPointer(contract + 0x10)) == deal.ToClub && deal.State > (best?.Deal.State ?? 0))
				{
					best = new FutureContract(agreement, contract, deal);
				}
			}
			return best;
		}
		catch (MemoryAccessException)
		{
		}
		return null;
	}

	/// <summary>The same contract, still to come, read again just before a write; refuses once the transfer is made or called off.</summary>
	public static FutureContract Still(GameData data, FutureContract future)
	{
		return Future(data, future.Deal.Player.Address) is { } now && now.Agreement == future.Agreement && now.Contract == future.Contract ? now
			: throw Refuse(Build.T("Bu transfer artık beklemede değil; hiçbir şey yazılmadı.", "This transfer is no longer pending; nothing was written."));
	}

	/// <summary>The same deal as it is now; null once it is made, called off or replaced by another.</summary>
	public static PendingDeal? Reread(GameData data, PendingDeal deal)
	{
		byte[] offer = new byte[OfferSize];
		return data.Memory.TryRead(deal.Address, offer) && BitConverter.ToUInt64(offer, 0) == OfferType(data.Memory) && offer[StateAt] == deal.State
			&& Read(data, deal.Address, offer, deal.Day) is { } now && now == deal with { Fee = now.Fee, HasExtras = now.HasExtras } ? now : null;
	}

	/// <summary>Works out a new price, in pounds. Nothing is written.</summary>
	public static MovePlan PlanFee(GameData data, PendingDeal deal, long fee)
	{
		if (fee is < 0 or > MaxFee)
		{
			throw Refuse(Build.F("Bedel 0 ile {0} arasında olmalı.", "The price must be between 0 and {0}.", Money.Format(MaxFee, false)));
		}
		if (Reread(data, deal) is not { } now)
		{
			throw Refuse(Build.T("Bu transfer artık beklemede değil; hiçbir şey yazılmadı.", "This transfer is no longer pending; nothing was written."));
		}
		string field = Build.T("Transfer bedeli", "Transfer price"), old = Money.Format(now.Fee, false), next = Money.Format(fee, false);
		var steps = new List<string>();
		if (now.HasExtras)
		{
			steps.Add(Build.T("Bedelin yanında anlaşılan bonuslar ve sonraki satış payı değişmez.", "The bonuses and shares agreed besides the price stay as they are."));
		}
		byte[] rest = data.Memory.ReadBytes(deal.Address + Number, StateAt + 1 - Number);
		return new MovePlan(Build.F("{0}: transfer bedeli {1} → {2}.", "{0}: transfer price {1} → {2}.", now.Player.Name, old, next), steps, new[]
		{
			// Once the transfer is made the price is paid: undo must not touch it then.
			new PlannedWrite(deal.Address + Number, rest, rest, field, Watch: true),
			new PlannedWrite(deal.Address + Fee, GameWrite.U32((uint)now.Fee), GameWrite.U32((uint)fee), field, old, next)
		}, 0, 0);
	}

	private static PendingDeal? Read(GameData data, ulong address, byte[] offer, DateTime? day)
	{
		ulong player = BitConverter.ToUInt64(offer, Person) - PersonBlock;
		if (data.Players.FirstOrDefault(p => p.Address == player) is not { } row)
		{
			return null;
		}
		ulong from = Club(data.Memory, BitConverter.ToUInt64(offer, Seller)), to = Club(data.Memory, BitConverter.ToUInt64(offer, Buyer));
		string Name(ulong club) => data.ClubsByAddress.TryGetValue(club, out ClubRow? c) ? c.Name : "?";
		return new PendingDeal(address, row, from, to, Name(from), Name(to), BitConverter.ToUInt32(offer, Fee), offer[StateAt], day, HasExtras(data.Memory, BitConverter.ToUInt64(offer, Extras)));
	}

	/// <summary>Lists of instalments and bonuses up to +0xC0, then a part of his wage and two shares of the next sale.</summary>
	private static bool HasExtras(IMemory m, ulong address)
	{
		byte[] extras = new byte[ExtrasSize];
		return address != 0 && m.TryRead(address, extras)
			&& (Enumerable.Range(0, 8).Any(i => BitConverter.ToUInt64(extras, i * 24 + 8) > BitConverter.ToUInt64(extras, i * 24)) || extras.AsSpan(0xC0, 6).ContainsAnyExcept((byte)0));
	}

	private static ulong Club(IMemory m, ulong team) => team != 0 && m.TryReadPointer(team + 0x30) is { } club ? club : 0;

	private static ulong? TryReadPointer(this IMemory m, ulong address)
	{
		Span<byte> b = stackalloc byte[8];
		return m.TryRead(address, b) ? BitConverter.ToUInt64(b) : null;
	}

	private static (ulong[] Offers, ulong[] Due)? ReadLists(IMemory m, ulong manager, ulong offerType)
	{
		// A leftover copy of the manager would hold a list whose offers are gone.
		return Pointers(m, manager + Offers) is { } offers && offers.Any(o => o != 0 && m.TryReadPointer(o) == offerType) && Pointers(m, manager + Due) is { } due ? (offers, due) : null;
	}

	private static ulong[]? Pointers(IMemory m, ulong header)
	{
		ulong begin = m.ReadPointer(header), end = m.ReadPointer(header + 8), capacity = m.ReadPointer(header + 16);
		if (end < begin || capacity < end || end - begin > 1_000_000 * 8 || (end - begin) % 8 != 0)
		{
			return null;
		}
		return end == begin ? [] : System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ulong>(m.ReadBytes(begin, (int)(end - begin))).ToArray();
	}

	private static (IMemory? Memory, ulong? Vtable) _offerType;

	private static ulong? OfferType(IMemory m)
	{
		var known = _offerType;
		if (known.Memory != m)
		{
			_offerType = known = (m, m.TryGetModule("game_plugin.dll", out MemoryRegion module) ? Rtti.FindVtable(m, module, ".?AVFULL_TRANSFER_OFFER@@") ?? Rtti.FindVtable(m, module, ".?AVFULL_TRANSFER_OFFER@db@@") : null);
		}
		return known.Vtable;
	}

	private static DateTime? Date(byte[] raw, int at)
	{
		int day = BitConverter.ToUInt16(raw, at) & 0x1FF, year = BitConverter.ToUInt16(raw, at + 2);
		return day is > 0 and <= 366 && year is > 1900 and < 3000 ? new DateTime(year, 1, 1).AddDays(day - 1) : null;
	}

	private static Exception Refuse(string text) => new InvalidOperationException(text);
}
