using System;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace SquadEditor.App.Ui;

/// <summary>Asks GitHub, only when the user clicks, whether a newer version is published. Downloads nothing.</summary>
public static class UpdateCheck
{
	// The whole list: ".../releases/latest" leaves out the versions marked as pre-release.
	private const string Api = "https://api.github.com/repos/K-L-N-E/RegistaFM-a-Free-Football-Manager-2027-Editor/releases";

	/// <summary>The tag of the newest version when it is above this one, otherwise null.</summary>
	public static async Task<string?> NewerTagAsync()
	{
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 4_000_000 };
		// GitHub refuses requests without a program name.
		http.DefaultRequestHeaders.UserAgent.ParseAdd("RegistaFM");
		return NewerTag(await http.GetStringAsync(Api), SettingsWindow.AppVersion);
	}

	public static string? NewerTag(string releasesJson, string current)
	{
		using JsonDocument releases = JsonDocument.Parse(releasesJson);
		if (releases.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException("Not a list of releases.");
		var newest = releases.RootElement.EnumerateArray()
			.Select(r => r.GetProperty("tag_name").GetString() ?? "")
			.Select(tag => (Tag: tag, Rank: Rank(tag)))
			.Where(t => t.Rank != null)
			.OrderByDescending(t => t.Rank)
			.FirstOrDefault();
		return newest.Rank != null && newest.Rank.Value.CompareTo(Rank(current)!.Value) > 0 ? newest.Tag : null;
	}

	/// <summary>Built from our own address: nothing in GitHub's answer chooses the site that opens.</summary>
	public static string PageUrl(string tag) => $"{SettingsWindow.RepositoryUrl}/releases/tag/{Uri.EscapeDataString(tag)}";

	/// <summary>"v1.0-beta" and "1.0 beta" are the same version, below "1.0"; null for a tag that is not a version.</summary>
	private static (Version Number, int Beta)? Rank(string text)
	{
		Match m = Regex.Match(text, @"^v?(\d{1,6})\.(\d{1,6})(?:\.(\d{1,6}))?(?<beta>[ .-]?beta(?:[ .-]?(?<n>\d{1,6}))?)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
		if (!m.Success) return null;
		int Part(string group, int missing) => m.Groups[group].Success ? int.Parse(m.Groups[group].ValueSpan) : missing;
		return (new Version(Part("1", 0), Part("2", 0), Part("3", 0)), m.Groups["beta"].Success ? Part("n", 1) : int.MaxValue);
	}
}
