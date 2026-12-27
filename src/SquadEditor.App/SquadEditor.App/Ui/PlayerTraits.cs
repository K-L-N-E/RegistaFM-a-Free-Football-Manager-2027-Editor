using System;
using System.Collections.Generic;
using SquadEditor.Core.Editing;
using SquadEditor.Core.Memory;

namespace SquadEditor.App.Ui;

/// <summary>
/// Player preferred moves (traits) bitmask at ACTUAL_PLAYER +0x348 (u64).
/// Verified on Messi (bits 7 10 16 17 19 20 49 51). Every toggle goes through guarded EditHistory so Ctrl+Z undoes it.
/// </summary>
public static class PlayerTraits
{
	private const long TraitsOffset = 0x348;

	/// <summary>In the game's bit order; the game shows no trait for bits 61 and 62.</summary>
	public static readonly (int Bit, string Tr, string En)[] All =
	{
		(0, "Topu sol kanattan sürer", "Runs with ball down left"),
		(1, "Topu sağ kanattan sürer", "Runs with ball down right"),
		(2, "Topu merkezden sürer", "Runs with ball through centre"),
		(3, "Rakip ceza sahasına girer", "Gets into opposition area"),
		(4, "Boş alanlara koşu yapar", "Moves into channels"),
		(5, "Her fırsatta ileri çıkar", "Gets forward whenever possible"),
		(6, "Kısa ve basit paslar oynar", "Plays short simple passes"),
		(7, "Öldürücü ara pas dener", "Tries killer balls often"),
		(8, "Uzaktan şut çeker", "Shoots from distance"),
		(9, "Sert şut çeker", "Shoots with power"),
		(10, "Plase vuruş yapar", "Places shots"),
		(11, "Topa falso verir", "Curls ball"),
		(12, "Kaleciyi çalımlamaya çalışır", "Likes to round keeper"),
		(13, "Ofsayt tuzağını bozmaya çalışır", "Likes to try to beat offside trap"),
		(14, "Ayağının dışını kullanır", "Uses outside of foot"),
		(15, "Rakibini yakın markaja alır", "Marks opponent tightly"),
		(16, "Rakipleri kızdırır", "Winds up opponents"),
		(17, "Hakemlerle tartışır", "Argues with officials"),
		(18, "Sırtı dönük oynar", "Plays with back to goal"),
		(19, "Topu almak için geriye gelir", "Comes deep to get ball"),
		(20, "Verkaç yapar", "Plays one-twos"),
		(21, "Aşırtma vuruş sever", "Likes to lob keeper"),
		(22, "Oyunun temposunu belirler", "Dictates tempo"),
		(23, "Röveşata dener", "Attempts overhead kicks"),
		(24, "Gol denemek yerine pas arar", "Looks for pass rather than attempting to score"),
		(25, "Ara pası oynamaz", "Plays no through balls"),
		(26, "Oyunu durdurur", "Stops play"),
		(27, "Topu rakibin yanından atıp koşar", "Knocks ball past opponent"),
		(28, "Çalımdan önce topu sağ ayağına alır", "Moves ball to right foot before dribble attempt"),
		(29, "Çalımdan önce topu sol ayağına alır", "Moves ball to left foot before dribble attempt"),
		(30, "Topu ayağında tutar", "Dwells on ball"),
		(31, "Ceza sahasına geç girer", "Arrives late in opponent's area"),
		(32, "Zor durumdan oynayarak çıkmaya çalışır", "Tries to play way out of trouble"),
		(33, "Her zaman geride kalır", "Stays back at all times"),
		(34, "Zayıf ayağını kullanmaktan kaçınır", "Avoids using weaker foot"),
		(35, "Çalım hareketleri dener", "Tries tricks"),
		(36, "Uzak mesafeden frikik dener", "Tries long range free kicks"),
		(37, "Kayarak müdahale yapar", "Dives into tackles"),
		(38, "Kayarak müdahale yapmaz", "Does not dive into tackles"),
		(39, "İçeri kat eder", "Cuts inside"),
		(40, "Çizgiye yakın oynar", "Hugs line"),
		(41, "Seyirciyi coşturur", "Gets crowd going"),
		(42, "Gelişine şut dener", "Tries first time shots"),
		(43, "Uzun pas dener", "Tries long range passes"),
		(44, "Topu ayağına ister", "Likes ball played into feet"),
		(45, "Frikikleri sert vurur", "Hits free kicks with power"),
		(46, "Rakibini tekrar tekrar çalımlamayı sever", "Likes to beat man repeatedly"),
		(47, "Oyunun yönünü değiştirir", "Likes to switch ball to other flank"),
		(48, "Zirvede futbolu bırakır", "Will retire at top"),
		(49, "Olabildiğince uzun süre futbol oynar", "Will play football as long as possible"),
		(50, "Uzun ve sert taç atar", "Possesses long flat throw"),
		(51, "Topu sık sık sürer", "Runs with ball often"),
		(52, "Topu nadiren sürer", "Runs with ball rarely"),
		(53, "Zayıf ayağını geliştirmeye çalışır", "Attempts to develop weaker foot"),
		(54, "Sabit pivot santrfor", "Static target man"),
		(55, "Uzun el atışıyla kontra başlatır", "Uses long throw to start counter attacks"),
		(56, "Uzaktan şut çekmekten kaçınır", "Refrains from taking long shots"),
		(57, "Sol kanattan içeri kat eder", "Cuts inside from left wing"),
		(58, "Sağ kanattan içeri kat eder", "Cuts inside from right wing"),
		(59, "Erken orta yapar", "Crosses early"),
		(60, "Topu savunmadan çıkarır", "Brings ball out of defence"),
		(63, "Topla ayaklarıyla oynar", "Plays ball with feet")
	};

	public static ulong ReadMask(IMemory m, ulong player)
	{
		try
		{
			return m.Read<ulong>(player + TraitsOffset);
		}
		catch (MemoryAccessException)
		{
			return 0;
		}
	}

	public static void Toggle(GameData data, ulong player, int bit, string traitName, string entityLabel)
	{
		if (AppSettings.Current.ReadOnlyMode)
		{
			throw new InvalidOperationException(Build.T("Salt okunur mod açık.", "Read-only mode is on."));
		}
		ulong cur = ReadMask(data.Memory, player);
		ulong next = cur ^ (1UL << bit);
		bool added = (next & (1UL << bit)) != 0;
		data.Session.History.Apply(data.Memory, player + TraitsOffset, BitConverter.GetBytes(next),
			new EditInfo(entityLabel, traitName, added ? "—" : "✓", added ? "✓" : "—"), guarded: true);
	}
}
