using System.Collections.Generic;
using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SquadEditor.App;

public sealed class AppSettings
{
	public string? Language { get; set; }

	/// <summary>Graphics folder chosen by the user; empty means Documents\Sports Interactive\...\graphics.</summary>
	public string? GraphicsFolder { get; set; }

	/// <summary>"dark" or "light".</summary>
	public string UiTheme { get; set; } = "dark";

	/// <summary>GBP, EUR, USD or TRY.</summary>
	public string Currency { get; set; } = "EUR";

	/// <summary>Custom exchange rates per 1 GBP, by currency code.</summary>
	public Dictionary<string, double>? Rates { get; set; }

	/// <summary>"week", "month" or "year".</summary>
	public string WagePeriod { get; set; } = "year";

	/// <summary>Interface zoom, 0.9 to 1.3.</summary>
	public double UiScale { get; set; } = 1.0;

	/// <summary>Denser rows in lists and cards.</summary>
	public bool Compact { get; set; }

	/// <summary>Accent colour as #RRGGBB.</summary>
	public string Accent { get; set; } = "#4F8CFF";

	/// <summary>Show attributes on the game's internal 1-100 scale instead of 1-20.</summary>
	public bool Attributes100 { get; set; }

	/// <summary>"cm" or "ftin".</summary>
	public string HeightUnit { get; set; } = "cm";

	/// <summary>.NET date format used everywhere.</summary>
	public string DateFormat { get; set; } = "dd.MM.yyyy";

	/// <summary>Role rating weight profile: "classic" (FM role weights) or "meta" (Match Engine meta weights).</summary>
	public string RoleWeightMode { get; set; } = "classic";

	/// <summary>The user's own "look only" choice, saved under its original name.</summary>
	[JsonPropertyName("ReadOnlyMode")]
	public bool ReadOnlySetting { get; set; }

	/// <summary>The running game is not the version the layout was checked with. Never saved.</summary>
	[JsonIgnore]
	public bool GameVersionLocked { get; set; }

	/// <summary>Look only: nothing is written to the game.</summary>
	[JsonIgnore]
	public bool ReadOnlyMode => ReadOnlySetting || GameVersionLocked;

	public bool ConfirmBulkEdits { get; set; } = true;

	public bool LiveRefresh { get; set; } = true;

	public int LiveRefreshMs { get; set; } = 1500;

	public bool AutoConnect { get; set; } = true;

	public bool RestoreTabs { get; set; } = true;

	/// <summary>Tabs open at the last exit, by unique ID ("player:29179241").</summary>
	public List<string> LastTabs { get; set; } = new List<string>();

	public string? LastActiveTab { get; set; }

	/// <summary>Frozen entities ("player:29179241", "staff:1234") of files older than <see cref="FrozenBySave"/>; only read.</summary>
	public List<string> FrozenUids { get; set; } = new List<string>();

	/// <summary>When true, frozen attributes may increase organically but never drop.</summary>
	public bool FreezeAllowIncrease { get; set; } = true;

	/// <summary>Most recently opened club UID for 1-click access from Home.</summary>
	public uint LastClubUid { get; set; }

	/// <summary>Optional Genie Scout columns enabled in PlayerGrid.</summary>
	public List<string> ExtraColumns { get; set; } = new List<string> { "Growth", "Role" };

	/// <summary>Shortlisted player UIDs of files older than <see cref="ShortlistBySave"/>; only read.</summary>
	public List<uint> ShortlistUids { get; set; } = new List<uint>();

	/// <summary>Save-scoped frozen entities ("save:&lt;humanUid&gt;" -> ["player:123", ...]).</summary>
	public Dictionary<string, List<string>> FrozenBySave { get; set; } = new Dictionary<string, List<string>>();

	/// <summary>Save-scoped shortlisted player UIDs.</summary>
	public Dictionary<string, List<uint>> ShortlistBySave { get; set; } = new Dictionary<string, List<uint>>();

	/// <summary>User-saved custom scout filter presets.</summary>
	public List<SavedScoutPreset> CustomScoutPresets { get; set; } = new List<SavedScoutPreset>();

	// The same real player has the same UID in every save: the old list only counts until a first list is kept by save.
	public List<string> GetFrozen(string saveKey) => FrozenBySave.TryGetValue(saveKey, out var list) ? list : FrozenBySave.Count == 0 ? FrozenUids : [];

	public void SetFrozen(string saveKey, List<string> list)
	{
		FrozenBySave[saveKey] = list;
	}

	public List<uint> GetShortlist(string saveKey) => ShortlistBySave.TryGetValue(saveKey, out var list) ? list : ShortlistBySave.Count == 0 ? ShortlistUids : [];

	public void SetShortlist(string saveKey, List<uint> list)
	{
		ShortlistBySave[saveKey] = list;
	}

	// Before Current, which reads it.
	public static string FilePath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SquadEditor", "settings.json");

	public static AppSettings Current { get; } = Load();

	public string EffectiveLanguage
	{
		get
		{
			if (!string.IsNullOrEmpty(Language))
			{
				foreach (var l in Loc.Languages)
					if (l.Code == Language) return Language;
			}
			string sys = CultureInfo.InstalledUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
			foreach (var l in Loc.Languages)
				if (l.Code == sys) return sys;
			return "en";
		}
	}

	public void Save()
	{
		try
		{
			SafeFile.Write(FilePath, JsonSerializer.Serialize(this));
		}
		catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) ? true : false)
		{
			ErrorLog.Write(ex);
		}
	}

	public static AppSettings Load()
	{
		try
		{
			return File.Exists(FilePath) ? (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings()) : new AppSettings();
		}
		catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException) ? true : false)
		{
			ErrorLog.Write(ex);
			SafeFile.KeepUnreadable(FilePath);
			return new AppSettings();
		}
	}
}

public sealed class SavedScoutPreset
{
	public string Name { get; set; } = "";
	public string Pos { get; set; } = "";
	public string Region { get; set; } = "";
	public string Nation { get; set; } = "";
	public string AgeMin { get; set; } = "";
	public string AgeMax { get; set; } = "";
	public string CaMin { get; set; } = "";
	public string CaMax { get; set; } = "";
	public string PaMin { get; set; } = "";
	public string MaxValM { get; set; } = "";
	public string Query { get; set; } = "";
	public bool FreeOnly { get; set; }
	public bool ExpiringOnly { get; set; }
	public bool InjuredOnly { get; set; }
	public bool Wonderkid { get; set; }
	public bool RegenOnly { get; set; }
	public string? FilterNation { get; set; }
	public string? BestRole { get; set; }
	public int? MinGrowth { get; set; }
	public double? MinRating { get; set; }
	public double? MinPotentialRating { get; set; }
	public double? MaxWageDisplay { get; set; }
	public double? MaxAskingPriceM { get; set; }
	public bool BothFeetOnly { get; set; }
	public int? MinPro { get; set; }
	public int? MinCons { get; set; }
	public int? MinImp { get; set; }
	public int? MaxInj { get; set; }
	public int? MinDet { get; set; }
	public int? MinPace { get; set; }
	public int? MinFin { get; set; }
	public int? MinPas { get; set; }
}
