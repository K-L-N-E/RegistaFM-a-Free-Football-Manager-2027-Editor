using System;
using System.Collections.Generic;
using System.Linq;

namespace SquadEditor.App.Ui;

/// <summary>
/// Genie Scout-style best role, top-3 roles, role attribute highlighting and percentage rating (0-100%)
/// computed directly from a player's 15 position ratings (+0x150) and 54 attributes (+0x15F, 0..100 scale).
/// </summary>
public static class ScoutRating
{
	private sealed record RoleDef(string Code, string Tr, string En, int[] PosIndices, (int Attr, int Weight)[] Weights, string Like = "");

	// Attribute indices from player +0x15F (see docs/fm27-notes.md)
	private const int Cro = 0, Dri = 1, Fin = 2, Hea = 3, Lon = 4, Mar = 5, Otb = 6, Pas = 7, Tac = 9, Vis = 10;
	private const int Han = 11, Aer = 12, Cmd = 13, Com = 14, Kic = 15, Thr = 16;
	private const int Ant = 17, Dec = 18, Ooo = 19, Pos = 20, Ref = 21;
	private const int Fir = 22, Tec = 23, Fla = 26, Tea = 28, Wor = 29, Rus = 32;
	private const int Acc = 34, Str = 36, Sta = 37, Pac = 38, Jum = 39, Bal = 42, Bra = 43, Agg = 45, Agi = 46, Cmp = 52, Cnt = 53;

	private static readonly Dictionary<int, string> AttrToField = new()
	{
		[Cro] = "Crossing", [Dri] = "Dribbling", [Fin] = "Finishing", [Hea] = "Heading", [Lon] = "Long Shots",
		[Mar] = "Marking", [Otb] = "Off The Ball", [Pas] = "Passing", [Tac] = "Tackling", [Vis] = "Vision",
		[Han] = "Handling", [Aer] = "Aerial Reach", [Cmd] = "Command Of Area", [Com] = "Communication",
		[Kic] = "Kicking", [Thr] = "Throwing", [Ant] = "Anticipation", [Dec] = "Decisions", [Ooo] = "One On Ones",
		[Pos] = "Positioning", [Rus] = "Rushing Out", [Ref] = "Reflexes", [Fir] = "First Touch", [Tec] = "Technique", [Fla] = "Flair",
		[Tea] = "Teamwork", [Wor] = "Work Rate", [Acc] = "Acceleration", [Str] = "Strength", [Sta] = "Stamina",
		[Pac] = "Pace", [Jum] = "Jumping Reach", [Bal] = "Balance", [Bra] = "Bravery", [Agg] = "Aggression",
		[Agi] = "Agility", [Cmp] = "Composure", [Cnt] = "Concentration"
	};

	// Position indices from player +0x150: GK=0, SW=1, DL=2, DC=3, DR=4, DM=5, ML=6, MC=7, MR=8, AML=9, AMC=10, AMR=11, ST=12, WBL=13, WBR=14
	private static readonly RoleDef[] Roles =
	{
		new("GK", "Kaleci (GK)", "Goalkeeper (GK)", new[] { 0 }, new[] { (Ref, 5), (Han, 4), (Aer, 4), (Cmd, 3), (Ooo, 4), (Pos, 4), (Cnt, 3), (Agi, 3), (Dec, 3), (Kic, 2), (Com, 2), (Thr, 2) }),
		new("BPD", "Pasör Stoper (BPD)", "Ball-Playing Defender (BPD)", new[] { 3 }, new[] { (Mar, 5), (Tac, 5), (Pos, 5), (Hea, 4), (Jum, 4), (Str, 4), (Pas, 4), (Cmp, 4), (Dec, 4), (Ant, 3), (Cnt, 3), (Pac, 3) }),
		new("CD", "Stoper (CD)", "Central Defender (CD)", new[] { 3 }, new[] { (Mar, 5), (Tac, 5), (Pos, 5), (Hea, 5), (Jum, 5), (Str, 5), (Bra, 3), (Cnt, 4), (Dec, 4), (Ant, 3), (Pac, 3) }),
		new("WB", "Kanat Bek (WB)", "Wing-Back (WB)", new[] { 2, 4, 13, 14 }, new[] { (Pac, 5), (Acc, 5), (Sta, 5), (Cro, 4), (Tac, 4), (Wor, 4), (Otb, 3), (Dri, 3), (Pos, 3), (Mar, 3), (Tea, 3), (Dec, 3) }),
		new("DM", "Defansif Orta Saha (DM)", "Defensive Midfielder (DM)", new[] { 5 }, new[] { (Tac, 5), (Pos, 5), (Mar, 4), (Ant, 4), (Cnt, 4), (Dec, 4), (Wor, 4), (Tea, 4), (Sta, 4), (Str, 3), (Pas, 3) }),
		new("DLP", "Derin Oyun Kurucu (DLP)", "Deep-Lying Playmaker (DLP)", new[] { 5, 7 }, new[] { (Pas, 5), (Vis, 5), (Fir, 5), (Tec, 4), (Dec, 5), (Cmp, 4), (Tea, 4), (Ant, 3), (Pos, 3), (Bal, 3) }),
		new("BBM", "İki Yönlü Orta Saha (BBM)", "Box-to-Box Midfielder (BBM)", new[] { 7 }, new[] { (Sta, 5), (Wor, 5), (Pas, 4), (Tac, 4), (Otb, 4), (Dec, 4), (Tea, 4), (Ant, 3), (Fir, 3), (Pac, 3), (Str, 3), (Fin, 2) }),
		new("MEZ", "Mezzala (MEZ)", "Mezzala (MEZ)", new[] { 7 }, new[] { (Pas, 5), (Dri, 4), (Fir, 4), (Tec, 4), (Otb, 5), (Dec, 4), (Acc, 4), (Wor, 4), (Vis, 4), (Sta, 3), (Fin, 3) }),
		new("AP", "Ofansif Oyun Kurucu (AP)", "Advanced Playmaker (AP)", new[] { 7, 10 }, new[] { (Vis, 5), (Pas, 5), (Fir, 5), (Tec, 5), (Dec, 5), (Fla, 4), (Otb, 4), (Cmp, 4), (Agi, 3), (Dri, 3) }),
		new("AM", "Ofansif Orta Saha (AM)", "Attacking Midfielder (AM)", new[] { 10 }, new[] { (Fir, 5), (Tec, 5), (Otb, 5), (Pas, 4), (Vis, 4), (Dri, 4), (Lon, 4), (Dec, 4), (Cmp, 4), (Ant, 3), (Fin, 3), (Agi, 3) }),
		new("F9", "Sahte 9 (F9)", "False Nine (F9)", new[] { 10, 12 }, new[] { (Fir, 5), (Tec, 5), (Dri, 5), (Otb, 5), (Pas, 4), (Vis, 4), (Fin, 4), (Cmp, 4), (Dec, 4), (Acc, 4), (Agi, 3) }),
		new("W", "Kanat (W)", "Winger (W)", new[] { 6, 8, 9, 11 }, new[] { (Acc, 5), (Pac, 5), (Dri, 5), (Cro, 5), (Agi, 4), (Tec, 4), (Otb, 4), (Fir, 3), (Fla, 3), (Sta, 3) }),
		new("IW", "Ters Ayaklı Kanat (IW)", "Inverted Winger (IW)", new[] { 9, 11 }, new[] { (Acc, 5), (Pac, 5), (Dri, 5), (Fin, 4), (Otb, 5), (Fir, 4), (Tec, 4), (Pas, 4), (Agi, 4), (Cmp, 3), (Vis, 3) }),
		new("AF", "Yaratıcı Forvet (AF)", "Advanced Forward (AF)", new[] { 12 }, new[] { (Fin, 5), (Otb, 5), (Acc, 5), (Pac, 5), (Cmp, 5), (Fir, 4), (Dri, 4), (Ant, 4), (Tec, 3), (Dec, 3), (Agi, 3) }),
		new("PF", "Presçi Forvet (PF)", "Pressing Forward (PF)", new[] { 12 }, new[] { (Wor, 5), (Agg, 4), (Sta, 5), (Acc, 4), (Pac, 4), (Fin, 4), (Otb, 4), (Ant, 4), (Bra, 4), (Tea, 4), (Str, 4), (Cmp, 3) }),
		new("TF", "Hedef Forvet (TF)", "Target Forward (TF)", new[] { 12 }, new[] { (Hea, 5), (Jum, 5), (Str, 5), (Bal, 4), (Bra, 4), (Fin, 4), (Fir, 4), (Otb, 4), (Tea, 4), (Cmp, 3), (Ant, 3) })
	};

	// Match Engine Meta weights (FM-Arena / Evidence-Based FM reality: Pace, Acceleration, Jumping Reach, Agility, Balance, Anticipation, Concentration, Dribbling carry highest real ME impact)
	private static readonly RoleDef[] MetaRoles =
	{
		new("GK", "Kaleci (GK)", "Goalkeeper (GK)", new[] { 0 }, new[] { (Ref, 8), (Agi, 7), (Aer, 6), (Han, 5), (Ooo, 5), (Pos, 4), (Cnt, 4), (Ant, 4), (Cmd, 3), (Dec, 3) }),
		new("BPD", "Pasör Stoper (BPD)", "Ball-Playing Defender (BPD)", new[] { 3 }, new[] { (Pac, 8), (Acc, 8), (Jum, 7), (Ant, 5), (Cnt, 5), (Bal, 4), (Agi, 4), (Pos, 4), (Mar, 4), (Tac, 4), (Pas, 3), (Cmp, 3) }),
		new("CD", "Stoper (CD)", "Central Defender (CD)", new[] { 3 }, new[] { (Pac, 8), (Acc, 8), (Jum, 8), (Ant, 5), (Cnt, 5), (Str, 5), (Bal, 4), (Pos, 4), (Mar, 4), (Tac, 4), (Hea, 3) }),
		new("WB", "Kanat Bek (WB)", "Wing-Back (WB)", new[] { 2, 4, 13, 14 }, new[] { (Pac, 9), (Acc, 9), (Sta, 6), (Agi, 5), (Bal, 5), (Dri, 5), (Ant, 4), (Cnt, 4), (Cro, 4), (Tac, 4), (Wor, 4) }),
		new("DM", "Defansif Orta Saha (DM)", "Defensive Midfielder (DM)", new[] { 5 }, new[] { (Pac, 7), (Acc, 7), (Jum, 5), (Ant, 6), (Cnt, 5), (Bal, 5), (Agi, 5), (Sta, 5), (Pos, 4), (Tac, 4), (Wor, 4) }),
		new("DLP", "Derin Oyun Kurucu (DLP)", "Deep-Lying Playmaker (DLP)", new[] { 5, 7 }, new[] { (Pac, 7), (Acc, 7), (Agi, 6), (Bal, 6), (Ant, 5), (Dri, 5), (Pas, 5), (Vis, 4), (Cnt, 4), (Cmp, 4), (Dec, 4) }),
		new("BBM", "İki Yönlü Orta Saha (BBM)", "Box-to-Box Midfielder (BBM)", new[] { 7 }, new[] { (Pac, 8), (Acc, 8), (Sta, 6), (Agi, 5), (Bal, 5), (Dri, 5), (Ant, 5), (Wor, 5), (Jum, 4), (Cnt, 4), (Otb, 4) }),
		new("MEZ", "Mezzala (MEZ)", "Mezzala (MEZ)", new[] { 7 }, new[] { (Pac, 8), (Acc, 8), (Dri, 6), (Agi, 6), (Bal, 5), (Ant, 5), (Otb, 5), (Sta, 5), (Pas, 4), (Cmp, 4), (Fin, 3) }),
		new("AP", "Ofansif Oyun Kurucu (AP)", "Advanced Playmaker (AP)", new[] { 7, 10 }, new[] { (Pac, 8), (Acc, 8), (Dri, 6), (Agi, 6), (Bal, 6), (Ant, 5), (Pas, 5), (Vis, 4), (Cmp, 4), (Otb, 4), (Cnt, 4) }),
		new("AM", "Ofansif Orta Saha (AM)", "Attacking Midfielder (AM)", new[] { 10 }, new[] { (Pac, 8), (Acc, 8), (Dri, 6), (Agi, 6), (Bal, 6), (Ant, 5), (Otb, 5), (Pas, 4), (Cmp, 4), (Fin, 4), (Lon, 3) }),
		new("F9", "Sahte 9 (F9)", "False Nine (F9)", new[] { 10, 12 }, new[] { (Pac, 8), (Acc, 8), (Dri, 7), (Agi, 6), (Bal, 6), (Ant, 5), (Otb, 5), (Pas, 4), (Fin, 4), (Cmp, 4) }),
		new("W", "Kanat (W)", "Winger (W)", new[] { 6, 8, 9, 11 }, new[] { (Pac, 9), (Acc, 9), (Dri, 7), (Agi, 6), (Bal, 6), (Ant, 4), (Otb, 4), (Cro, 4), (Sta, 4), (Cnt, 3) }),
		new("IW", "Ters Ayaklı Kanat (IW)", "Inverted Winger (IW)", new[] { 9, 11 }, new[] { (Pac, 9), (Acc, 9), (Dri, 7), (Agi, 6), (Bal, 6), (Ant, 5), (Otb, 5), (Fin, 4), (Cmp, 4), (Sta, 4) }),
		new("AF", "Yaratıcı Forvet (AF)", "Advanced Forward (AF)", new[] { 12 }, new[] { (Pac, 9), (Acc, 9), (Dri, 6), (Agi, 6), (Bal, 6), (Jum, 5), (Ant, 5), (Otb, 5), (Fin, 4), (Cmp, 4), (Cnt, 4) }),
		new("PF", "Presçi Forvet (PF)", "Pressing Forward (PF)", new[] { 12 }, new[] { (Pac, 9), (Acc, 9), (Sta, 6), (Wor, 6), (Bal, 5), (Agi, 5), (Jum, 5), (Ant, 5), (Dri, 5), (Fin, 4), (Cmp, 4) }),
		new("TF", "Hedef Forvet (TF)", "Target Forward (TF)", new[] { 12 }, new[] { (Jum, 9), (Pac, 7), (Acc, 7), (Str, 6), (Bal, 6), (Ant, 5), (Hea, 5), (Otb, 4), (Fin, 4), (Cmp, 4) })
	};

	/// <summary>
	/// The game's other roles, attacking then defending ones; named in the language files as RoleName.X. The last word is the role above that is closest.
	/// They can be picked, but do not compete for a player's best role: too many are alike.
	/// </summary>
	private static readonly RoleDef[] MoreRoles =
	{
		new("BGK", "", "", new[] { 0 }, new[] { (Ref, 5), (Kic, 5), (Han, 4), (Pas, 4), (Cmp, 4), (Dec, 4), (Pos, 3), (Agi, 3), (Cnt, 3), (Vis, 3), (Fir, 3), (Thr, 3), (Com, 2) }, "GK"),
		new("NGK", "", "", new[] { 0 }, new[] { (Ref, 5), (Han, 5), (Aer, 5), (Cmd, 4), (Pos, 4), (Ooo, 4), (Cnt, 4), (Agi, 4), (Com, 3), (Bra, 3), (Dec, 3) }, "GK"),
		new("SK", "", "", new[] { 0 }, new[] { (Ref, 5), (Rus, 5), (Ooo, 5), (Acc, 4), (Ant, 4), (Dec, 4), (Cmd, 4), (Agi, 4), (Pac, 3), (Cnt, 3), (Cmp, 3), (Kic, 3), (Han, 3), (Aer, 3) }, "GK"),
		new("LHK", "", "", new[] { 0 }, new[] { (Ref, 5), (Han, 5), (Pos, 5), (Cnt, 5), (Aer, 4), (Cmd, 4), (Agi, 4), (Com, 3), (Ooo, 3), (Dec, 3) }, "GK"),
		new("NCB", "", "", new[] { 3 }, new[] { (Mar, 5), (Tac, 5), (Hea, 5), (Str, 5), (Jum, 5), (Pos, 5), (Bra, 4), (Cnt, 4), (Agg, 3), (Ant, 3) }, "CD"),
		new("ACB", "", "", new[] { 3 }, new[] { (Pas, 5), (Dec, 5), (Cmp, 5), (Fir, 4), (Tec, 4), (Pos, 4), (Tac, 4), (Ant, 4), (Pac, 4), (Mar, 3), (Dri, 3), (Acc, 3), (Sta, 3), (Vis, 3) }, "BPD"),
		new("WCB", "", "", new[] { 3 }, new[] { (Tac, 5), (Pos, 5), (Pac, 5), (Mar, 4), (Acc, 4), (Pas, 4), (Sta, 4), (Cro, 3), (Dri, 3), (Str, 3), (Jum, 3), (Dec, 3), (Hea, 3) }, "BPD"),
		new("OCB", "", "", new[] { 3 }, new[] { (Pac, 5), (Sta, 5), (Acc, 4), (Cro, 4), (Tac, 4), (Wor, 4), (Otb, 4), (Pos, 4), (Dri, 4), (Mar, 3), (Pas, 3), (Str, 3) }, "BPD"),
		new("SCB", "", "", new[] { 3 }, new[] { (Tac, 5), (Bra, 5), (Str, 5), (Hea, 5), (Jum, 5), (Agg, 4), (Ant, 4), (Mar, 4), (Pos, 4), (Dec, 3), (Cnt, 3) }, "CD"),
		new("CCB", "", "", new[] { 3 }, new[] { (Pos, 5), (Ant, 5), (Cnt, 5), (Dec, 5), (Pac, 5), (Acc, 4), (Mar, 4), (Tac, 4), (Cmp, 3), (Jum, 3) }, "CD"),
		new("SWCB", "", "", new[] { 3 }, new[] { (Tac, 5), (Mar, 5), (Agg, 4), (Bra, 4), (Pac, 4), (Acc, 4), (Str, 4), (Ant, 4), (Pos, 4), (Hea, 4), (Jum, 3) }, "CD"),
		new("CWCB", "", "", new[] { 3 }, new[] { (Pac, 5), (Acc, 5), (Pos, 5), (Ant, 5), (Cnt, 4), (Tac, 4), (Mar, 4), (Dec, 4), (Sta, 3), (Agi, 3) }, "CD"),
		new("FB", "", "", new[] { 2, 4 }, new[] { (Tac, 5), (Pos, 5), (Mar, 5), (Cnt, 4), (Pac, 4), (Acc, 4), (Sta, 4), (Ant, 4), (Wor, 4), (Tea, 3), (Cro, 3), (Dec, 3) }, "WB"),
		new("IFB", "", "", new[] { 2, 4 }, new[] { (Tac, 5), (Pos, 5), (Mar, 4), (Str, 4), (Pas, 4), (Cmp, 4), (Dec, 4), (Ant, 4), (Cnt, 4), (Hea, 3), (Jum, 3), (Pac, 3) }, "WB"),
		new("PFB", "", "", new[] { 2, 4 }, new[] { (Wor, 5), (Sta, 5), (Tac, 5), (Agg, 4), (Acc, 4), (Pac, 4), (Ant, 4), (Mar, 4), (Pos, 3), (Bra, 3), (Tea, 3) }, "WB"),
		new("HFB", "", "", new[] { 2, 4 }, new[] { (Pos, 5), (Mar, 5), (Cnt, 5), (Tac, 5), (Ant, 4), (Dec, 4), (Tea, 3), (Str, 3), (Hea, 3), (Pac, 3) }, "WB"),
		new("AWB", "", "", new[] { 2, 4, 13, 14 }, new[] { (Pac, 5), (Acc, 5), (Sta, 5), (Cro, 5), (Dri, 5), (Otb, 5), (Wor, 4), (Tec, 4), (Agi, 3), (Fla, 3), (Tac, 2) }, "WB"),
		new("IWB", "", "", new[] { 2, 4, 13, 14 }, new[] { (Pas, 5), (Dec, 5), (Fir, 4), (Tec, 4), (Cmp, 4), (Tac, 4), (Pos, 4), (Ant, 4), (Wor, 4), (Sta, 4), (Acc, 4), (Vis, 3), (Tea, 3) }, "WB"),
		new("PWB", "", "", new[] { 2, 4, 13, 14 }, new[] { (Pas, 5), (Vis, 5), (Tec, 5), (Fir, 4), (Dec, 4), (Cmp, 4), (Cro, 4), (Sta, 4), (Dri, 3), (Acc, 3), (Tac, 3), (Tea, 3) }, "WB"),
		new("PRWB", "", "", new[] { 2, 4, 13, 14 }, new[] { (Wor, 5), (Sta, 5), (Acc, 5), (Pac, 4), (Tac, 4), (Agg, 4), (Ant, 4), (Tea, 4), (Mar, 3), (Bra, 3) }, "WB"),
		new("HWB", "", "", new[] { 2, 4, 13, 14 }, new[] { (Pos, 5), (Tac, 5), (Mar, 4), (Cnt, 4), (Ant, 4), (Sta, 4), (Pac, 4), (Dec, 4), (Tea, 3), (Wor, 3) }, "WB"),
		new("HB", "", "", new[] { 5 }, new[] { (Pos, 5), (Tac, 5), (Cnt, 5), (Mar, 4), (Str, 4), (Jum, 4), (Dec, 4), (Cmp, 4), (Pas, 4), (Ant, 4), (Tea, 4), (Hea, 3) }, "DM"),
		new("DDM", "", "", new[] { 5 }, new[] { (Pos, 5), (Mar, 5), (Tac, 5), (Cnt, 4), (Hea, 4), (Jum, 4), (Str, 4), (Ant, 4), (Dec, 4), (Cmp, 3) }, "DM"),
		new("PDM", "", "", new[] { 5 }, new[] { (Wor, 5), (Sta, 5), (Tac, 5), (Agg, 4), (Ant, 4), (Acc, 4), (Tea, 4), (Bra, 3), (Pac, 3), (Dec, 3), (Str, 3) }, "DM"),
		new("SDM", "", "", new[] { 5 }, new[] { (Pos, 5), (Cnt, 5), (Ant, 5), (Dec, 4), (Tac, 4), (Mar, 4), (Tea, 4), (Str, 3), (Wor, 3) }, "DM"),
		new("WDM", "", "", new[] { 5 }, new[] { (Sta, 5), (Wor, 5), (Pos, 5), (Pac, 4), (Acc, 4), (Tac, 4), (Ant, 4), (Tea, 4), (Cnt, 3), (Mar, 3) }, "DM"),
		new("CM", "", "", new[] { 7 }, new[] { (Pas, 5), (Dec, 5), (Tea, 4), (Fir, 4), (Tac, 4), (Ant, 4), (Wor, 4), (Sta, 4), (Tec, 3), (Vis, 3), (Pos, 3), (Cmp, 3) }, "BBM"),
		new("BBP", "", "", new[] { 5, 7 }, new[] { (Pas, 5), (Vis, 5), (Sta, 5), (Wor, 4), (Fir, 4), (Tec, 4), (Dec, 4), (Otb, 4), (Dri, 4), (Cmp, 3), (Tea, 3) }, "BBM"),
		new("CHM", "", "", new[] { 7 }, new[] { (Otb, 5), (Sta, 4), (Wor, 4), (Pas, 4), (Acc, 4), (Fir, 4), (Tec, 4), (Dri, 4), (Dec, 4), (Vis, 3), (Lon, 3), (Fin, 3) }, "MEZ"),
		new("MP", "", "", new[] { 7 }, new[] { (Pas, 5), (Vis, 5), (Fir, 5), (Tec, 5), (Dec, 5), (Cmp, 5), (Tea, 4), (Ant, 3), (Agi, 3), (Bal, 3) }, "DLP"),
		new("WCM", "", "", new[] { 7 }, new[] { (Sta, 5), (Wor, 5), (Cro, 4), (Pas, 4), (Pac, 4), (Acc, 4), (Dri, 4), (Otb, 4), (Tec, 3), (Tea, 3), (Dec, 3) }, "MEZ"),
		new("PCM", "", "", new[] { 7 }, new[] { (Wor, 5), (Sta, 5), (Tea, 5), (Tac, 4), (Agg, 4), (Ant, 4), (Acc, 4), (Dec, 3), (Bra, 3), (Pac, 3), (Pas, 2) }, "BBM"),
		new("SCM", "", "", new[] { 7 }, new[] { (Pos, 5), (Cnt, 5), (Ant, 5), (Tac, 4), (Dec, 4), (Tea, 4), (Mar, 4), (Wor, 3), (Str, 3) }, "BBM"),
		new("WCCM", "", "", new[] { 7 }, new[] { (Sta, 5), (Wor, 5), (Tea, 5), (Pos, 4), (Tac, 4), (Pac, 4), (Acc, 4), (Ant, 4), (Cnt, 3) }, "BBM"),
		new("WM", "", "", new[] { 6, 8 }, new[] { (Wor, 5), (Sta, 5), (Tea, 4), (Cro, 4), (Pas, 4), (Dec, 4), (Tac, 3), (Fir, 3), (Tec, 3), (Pac, 3), (Pos, 3) }, "W"),
		new("TWM", "", "", new[] { 6, 8 }, new[] { (Wor, 5), (Sta, 5), (Tea, 5), (Pos, 4), (Tac, 4), (Mar, 4), (Ant, 4), (Cnt, 3), (Pac, 3) }, "W"),
		new("WOWM", "", "", new[] { 6, 8 }, new[] { (Pac, 5), (Acc, 5), (Otb, 5), (Dri, 4), (Cro, 4), (Ant, 4), (Agi, 3), (Fir, 3), (Sta, 3) }, "W"),
		new("IF", "", "", new[] { 9, 11 }, new[] { (Fin, 5), (Otb, 5), (Acc, 5), (Pac, 5), (Dri, 4), (Cmp, 4), (Fir, 4), (Tec, 4), (Ant, 4), (Agi, 3), (Bal, 3) }, "IW"),
		new("PW", "", "", new[] { 6, 8, 9, 11 }, new[] { (Pas, 5), (Vis, 5), (Tec, 5), (Fir, 5), (Dri, 4), (Dec, 4), (Cro, 4), (Fla, 4), (Cmp, 3), (Agi, 3), (Otb, 3) }, "W"),
		new("WFD", "", "", new[] { 9, 11 }, new[] { (Pac, 5), (Acc, 5), (Otb, 5), (Fin, 5), (Ant, 4), (Cmp, 4), (Str, 3), (Jum, 3), (Hea, 3), (Dri, 3), (Fir, 3) }, "IW"),
		new("TW", "", "", new[] { 9, 11 }, new[] { (Wor, 5), (Sta, 5), (Tea, 5), (Pos, 4), (Tac, 4), (Pac, 4), (Acc, 4), (Ant, 4), (Mar, 3), (Cnt, 3) }, "W"),
		new("IOW", "", "", new[] { 9, 11 }, new[] { (Acc, 5), (Pac, 5), (Otb, 5), (Ant, 5), (Fin, 4), (Dri, 4), (Fir, 4), (Cmp, 4), (Agi, 3) }, "IW"),
		new("WOW", "", "", new[] { 9, 11 }, new[] { (Pac, 5), (Acc, 5), (Otb, 5), (Dri, 5), (Ant, 4), (Cro, 4), (Agi, 4), (Fir, 3), (Bal, 3) }, "W"),
		new("FR", "", "", new[] { 10 }, new[] { (Fla, 5), (Tec, 5), (Fir, 5), (Dri, 5), (Vis, 5), (Pas, 4), (Otb, 4), (Cmp, 4), (Agi, 4), (Acc, 3), (Dec, 3), (Fin, 3) }, "AM"),
		new("SS", "", "", new[] { 10 }, new[] { (Otb, 5), (Fin, 5), (Ant, 5), (Acc, 4), (Pac, 4), (Cmp, 4), (Dri, 4), (Fir, 4), (Sta, 3), (Wor, 3), (Dec, 3) }, "AM"),
		new("TAM", "", "", new[] { 10 }, new[] { (Wor, 5), (Sta, 5), (Tea, 5), (Pos, 4), (Tac, 4), (Ant, 4), (Dec, 4), (Mar, 3), (Cnt, 3), (Pas, 3) }, "AM"),
		new("OAM", "", "", new[] { 10 }, new[] { (Otb, 5), (Ant, 5), (Acc, 5), (Pac, 4), (Fir, 4), (Cmp, 4), (Pas, 4), (Dri, 4), (Dec, 4), (Vis, 3) }, "AM"),
		new("CFD", "", "", new[] { 12 }, new[] { (Fin, 5), (Otb, 5), (Cmp, 4), (Fir, 4), (Ant, 4), (Str, 4), (Hea, 4), (Acc, 4), (Pac, 4), (Jum, 3), (Tec, 3), (Dec, 3) }, "AF"),
		new("DLF", "", "", new[] { 12 }, new[] { (Fir, 5), (Pas, 5), (Tec, 5), (Otb, 4), (Vis, 4), (Cmp, 4), (Dec, 4), (Tea, 4), (Fin, 4), (Str, 3), (Bal, 3) }, "F9"),
		new("P", "", "", new[] { 12 }, new[] { (Fin, 5), (Otb, 5), (Ant, 5), (Cmp, 5), (Acc, 4), (Fir, 3), (Hea, 3), (Pac, 3), (Dec, 3) }, "AF"),
		new("CHF", "", "", new[] { 12 }, new[] { (Pac, 5), (Acc, 5), (Otb, 5), (Sta, 4), (Wor, 4), (Dri, 4), (Fin, 4), (Cmp, 4), (Fir, 3), (Ant, 3), (Agi, 3), (Cro, 2) }, "AF"),
		new("TCF", "", "", new[] { 12 }, new[] { (Wor, 5), (Sta, 5), (Tea, 5), (Ant, 4), (Pos, 4), (Tac, 3), (Agg, 3), (Str, 3), (Acc, 3), (Dec, 3) }, "PF"),
		new("OCF", "", "", new[] { 12 }, new[] { (Pac, 5), (Acc, 5), (Otb, 5), (Ant, 5), (Fin, 4), (Cmp, 4), (Fir, 4), (Dri, 3), (Str, 3) }, "AF"),
		new("SOCF", "", "", new[] { 12 }, new[] { (Pac, 5), (Acc, 5), (Otb, 5), (Dri, 4), (Ant, 4), (Sta, 4), (Fin, 4), (Cro, 3), (Fir, 3), (Agi, 3) }, "AF")
	};

	// The closest role's meta weights, leaning towards what the role itself needs most.
	private static readonly RoleDef[] MoreMetaRoles = MoreRoles.Select(r =>
	{
		var weights = MetaRoles.First(m => m.Code == r.Like).Weights.ToDictionary(w => w.Attr, w => w.Weight);
		foreach (var (attr, weight) in r.Weights.Where(w => w.Weight >= 5)) weights[attr] = weights.GetValueOrDefault(attr, 2) + 2;
		return r with { Weights = weights.Select(w => (w.Key, w.Value)).ToArray() };
	}).ToArray();

	private static readonly (string Tr, string En, string Codes)[] Groups =
	{
		("Kaleciler", "Goalkeepers", "GK BGK NGK SK LHK"),
		("Stoperler", "Centre-backs", "CD BPD NCB ACB WCB OCB SCB CCB SWCB CWCB"),
		("Bekler", "Full-backs", "FB IFB WB AWB IWB PWB PFB HFB PRWB HWB"),
		("Defansif orta sahalar", "Defensive midfielders", "DM HB DLP DDM PDM SDM WDM"),
		("Merkez orta sahalar", "Central midfielders", "CM BBM BBP MP CHM WCM MEZ PCM SCM WCCM"),
		("Kanat oyuncuları", "Wide players", "WM W IW IF PW WFD TWM WOWM TW IOW WOW"),
		("Ofansif orta sahalar", "Attacking midfielders", "AM AP FR SS TAM OAM"),
		("Forvetler", "Forwards", "CFD DLF TF P CHF F9 AF PF TCF OCF SOCF")
	};

	private static bool Meta => string.Equals(AppSettings.Current.RoleWeightMode, "meta", StringComparison.OrdinalIgnoreCase);

	/// <summary>The roles a player's best one is chosen from.</summary>
	private static RoleDef[] ActiveRoles => Meta ? MetaRoles : Roles;

	private static RoleDef? Find(string? code) =>
		Array.Find(ActiveRoles, r => r.Code == code) ?? Array.Find(Meta ? MoreMetaRoles : MoreRoles, r => r.Code == code);

	/// <summary>The role to look for among the players' best ones: itself, or the closest that can be one.</summary>
	public static string Closest(string code) => Find(code) is { Like.Length: > 0 } role ? role.Like : code;

	/// <summary>A role's abbreviation in the user's language: the brackets that end its name, "Attaquant avancé (AtA)".</summary>
	public static string Short(string code)
	{
		RoleDef? role = Find(code);
		if (role == null) return code;
		if (role.Like.Length > 0) return Loc.Instance["Role." + code];
		string label = Build.T(role.Tr, role.En);
		return label[(label.LastIndexOf('(') + 1)..].TrimEnd(')');
	}

	/// <summary>The game's own name; the editor's for a false nine and for the three roles FM27 no longer has.</summary>
	public static string Label(string code) =>
		code is "F9" or "MEZ" or "AF" or "PF" && Find(code) is { } own
			? Build.T(own.Tr, own.En)
			: $"{Loc.Instance["RoleName." + (code switch { "CD" => "CB", "BPD" => "BCB", _ => code })]} ({Short(code)})";

	/// <summary>Every role, by part of the pitch.</summary>
	public static IReadOnlyList<(string Code, string Label, string Group)> AllRoles() =>
		Groups.SelectMany(g => g.Codes.Split(' ').Select(c => (c, Label(c), Build.T(g.Tr, g.En)))).ToList();

	/// <summary>The roles that can be a player's best one.</summary>
	public static IReadOnlyList<(string Code, string Label)> BestRoles() => ActiveRoles.Select(r => (r.Code, Label(r.Code))).ToList();

	/// <summary>Returns 2 for key role attributes, 1 for secondary attributes, 0 otherwise.</summary>
	public static int HighlightLevel(string? roleCode, string fieldName)
	{
		if (string.IsNullOrEmpty(roleCode)) return 0;
		RoleDef? role = Find(roleCode);
		if (role == null) return 0;
		int keyThreshold = Meta ? 7 : 5;
		foreach (var (attrIdx, w) in role.Weights)
		{
			if (AttrToField.TryGetValue(attrIdx, out string? name) && name == fieldName)
			{
				return w >= keyThreshold ? 2 : 1;
			}
		}
		return 0;
	}

	/// <summary>Computes the player's top 3 roles and ratings (0..100).</summary>
	public static List<(string Role, double Rating)> EvaluateTop3(ReadOnlySpan<byte> raw69)
	{
		var results = new List<(string Role, double Rating)>();
		if (raw69.Length < 69) return results;
		foreach (RoleDef role in ActiveRoles)
		{
			if (BestAt(raw69, role) >= 10) results.Add((role.Code, Rate(raw69, role)));
		}
		return results.OrderByDescending(r => r.Rating).Take(3).ToList();
	}

	private static int BestAt(ReadOnlySpan<byte> raw69, RoleDef role)
	{
		int best = 0;
		foreach (int pi in role.PosIndices)
		{
			if (raw69[pi] > best) best = raw69[pi];
		}
		return best;
	}

	private static double Rate(ReadOnlySpan<byte> raw69, RoleDef role)
	{
		ReadOnlySpan<byte> attr = raw69.Slice(15, 54);
		int bestPos = Math.Max(10, BestAt(raw69, role));
		double sum = 0, totalWeight = 0;
		foreach (var (a, w) in role.Weights)
		{
			sum += attr[a] * w;
			totalWeight += w;
		}
		double posFactor = bestPos >= 18 ? 1.0 : 0.88 + (bestPos - 10) * 0.015;
		return Math.Round((sum / totalWeight) * posFactor, 1);
	}

	/// <summary>The rating in one given role, even one the player does not usually fill.</summary>
	public static double RateIn(ReadOnlySpan<byte> raw69, string code) => Find(code) is { } role ? Rate(raw69, role) : 0;

	/// <summary>The positions of a role where the player is at his best: a left back's side, not both. All of them when he plays none.</summary>
	public static IReadOnlyList<int> BestSpots(byte[] raw69, string code)
	{
		int[] spots = Find(code)?.PosIndices ?? [];
		if (spots.Length == 0) return spots;
		int best = spots.Max(i => raw69[i]);
		return best < 10 ? spots : spots.Where(i => raw69[i] == best).ToList();
	}

	/// <summary>Computes the player's best role code and 0..100 rating from raw bytes [0..14] positions + [15..68] attributes.</summary>
	public static (string Role, double Rating) Evaluate(ReadOnlySpan<byte> raw69)
	{
		var top = EvaluateTop3(raw69);
		return top.Count > 0 ? top[0] : ("", 0);
	}

	/// <summary>
	/// Projects a player's 54 attributes (0..100 raw scale) to their peak Potential Ability (PA).
	/// Strictly pure / read-only calculation — never mutates memory.
	/// </summary>
	public static byte[] ProjectAttributes(ReadOnlySpan<byte> raw69, int ca, int pa)
	{
		byte[] projected = raw69.ToArray();
		if (projected.Length < 69) return projected;
		int gap = Math.Max(0, pa - ca);
		if (gap == 0) return projected;
		// Each +10 CA headroom adds ~4.2 raw points (~0.84 on 1-20 scale) across trainable attributes
		double baseGain = gap * 0.42;
		for (int i = 0; i < 54; i++)
		{
			int cur = projected[15 + i];
			// Flair(26), Aggression(45), Bravery(43), Determination(51) grow slower in FM
			double factor = i is 26 or 43 or 45 or 51 ? 0.35 : 1.0;
			int next = (int)Math.Round(cur + baseGain * factor);
			int min = Math.Min(cur, 100);
			int max = 100;
			if (min > max) min = max;
			projected[15 + i] = (byte)Math.Clamp(next, min, max);
		}
		return projected;
	}

	/// <summary>Computes Genie Scout-style Potential Rating (PR %) at peak PA.</summary>
	public static (string Role, double Rating) EvaluatePotential(ReadOnlySpan<byte> raw69, int ca, int pa)
	{
		if (raw69.Length < 69) return ("", 0);
		if (pa <= ca) return Evaluate(raw69);
		byte[] projected = ProjectAttributes(raw69, ca, pa);
		return Evaluate(projected);
	}

	/// <summary>Projects a single 1–20 attribute value to peak PA (read-only preview helper).</summary>
	public static int ProjectAttribute1to20(int current, int ca, int pa, string fieldName)
	{
		int gap = Math.Max(0, pa - ca);
		if (gap <= 0) return current;
		double factor = fieldName is "Flair" or "Aggression" or "Bravery" or "Determination" or "Natural Fitness" ? 0.35 : 1.0;
		int gain = (int)Math.Round((gap * 0.084) * factor);
		return Math.Clamp(current + gain, current, 20);
	}
}
