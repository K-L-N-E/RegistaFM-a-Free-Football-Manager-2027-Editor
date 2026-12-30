using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;

namespace SquadEditor.App.Ui;

/// <summary>
/// Finds logos and faces from the graphics packs FM itself uses (Documents\Sports Interactive\...\graphics).
/// Packs map image files to records through config.xml: from="file" to="graphics/pictures/club/1870/logo".
/// </summary>
public sealed class GraphicsIndex
{
	private static readonly Regex Target = new Regex(@"graphics/pictures/(?<kind>[a-z_]+)/(?:r-)?(?<id>\d+)/(?<type>[a-z_ ]+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly string[] Extensions = { ".png", ".jpg", ".jpeg" };

	/// <summary>One file a pack offers for a record, and the one offered before it.</summary>
	private sealed record Offer(string Folder, string From, bool Primary, Offer? Previous);

	private readonly Dictionary<string, Offer> _offers = new Dictionary<string, Offer>(StringComparer.Ordinal);

	private readonly ConcurrentDictionary<string, ImageSource?> _images = new ConcurrentDictionary<string, ImageSource?>();

	public string? Root { get; private set; }

	public int ClubLogos { get; private set; }

	public int Faces { get; private set; }

	/// <summary>Documents\Sports Interactive\Football Manager 27\graphics (or the newest FM folder that has one).</summary>
	public static string? FindDefaultRoot()
	{
		string si = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Sports Interactive");
		if (!Directory.Exists(si))
		{
			return null;
		}
		return Directory.GetDirectories(si, "Football Manager*")
			.OrderByDescending(d => d.Contains("27") ? 1 : 0).ThenByDescending(d => d)
			.Select(d => Path.Combine(d, "graphics"))
			.FirstOrDefault(Directory.Exists);
	}

	/// <summary>
	/// Every config.xml under the packs. Listing them reads the names of all images (half a minute for a million), so the
	/// folders are kept in <paramref name="memo"/> and searched again only when one changed: Windows dates a folder when
	/// something is added to it or taken away.
	/// </summary>
	public static List<string> Configs(string root, string? memo)
	{
		try
		{
			if (memo != null && File.Exists(memo) && File.ReadAllLines(memo) is [var known, .. var lines] && known == root)
			{
				var folders = lines.Select(l => l.Split('\t', 3)).ToList();
				if (folders.AsParallel().All(f => Directory.GetLastWriteTimeUtc(f[2]).Ticks == long.Parse(f[0])))
				{
					return folders.Where(f => f[1] == "1").Select(f => Path.Combine(f[2], "config.xml")).ToList();
				}
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or IndexOutOfRangeException or AggregateException)
		{
			// Unreadable list: search again.
		}
		var found = Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).Prepend(root)
			.Select(d => (Path: d, Date: Directory.GetLastWriteTimeUtc(d).Ticks, HasConfig: File.Exists(Path.Combine(d, "config.xml")))).ToList();
		try
		{
			// Other disk formats do not date folders, and a link keeps its own date, not its target's.
			if (memo != null && new DriveInfo(root).DriveFormat == "NTFS" && !found.Any(f => new DirectoryInfo(f.Path).LinkTarget != null))
			{
				Directory.CreateDirectory(Path.GetDirectoryName(memo)!);
				File.WriteAllLines(memo, found.Select(f => $"{f.Date}\t{(f.HasConfig ? 1 : 0)}\t{f.Path}").Prepend(root));
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
		{
			// Not kept: the next start searches again.
		}
		return found.Where(f => f.HasConfig).Select(f => Path.Combine(f.Path, "config.xml")).ToList();
	}

	public static GraphicsIndex Build(string? root, string? memo = null)
	{
		var index = new GraphicsIndex { Root = root };
		if (root == null || !Directory.Exists(root))
		{
			return index;
		}
		IEnumerable<string> configs;
		try
		{
			configs = Configs(root, memo);
		}
		catch (Exception)
		{
			return index;
		}
		foreach (string config in configs)
		{
			index.ReadConfig(config);
		}
		index.ClubLogos = index._offers.Keys.Count(k => k.StartsWith("club:", StringComparison.Ordinal));
		index.Faces = index._offers.Keys.Count(k => k.StartsWith("person:", StringComparison.Ordinal));
		return index;
	}

	private void ReadConfig(string config)
	{
		string dir = Path.GetDirectoryName(config)!;
		try
		{
			using XmlReader reader = XmlReader.Create(config, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, IgnoreComments = true });
			while (reader.Read())
			{
				if (reader.NodeType != XmlNodeType.Element || reader.Name != "record")
				{
					continue;
				}
				string? from = reader.GetAttribute("from");
				string? to = reader.GetAttribute("to");
				if (from == null || to == null)
				{
					continue;
				}
				Match m = Target.Match(to);
				if (!m.Success)
				{
					continue;
				}
				string kind = m.Groups["kind"].Value.ToLowerInvariant();
				string type = m.Groups["type"].Value.ToLowerInvariant();
				// Prefer the full-size logo / portrait over icons and small variants.
				bool primary = type is "logo" or "portrait" or "flag";
				string key = $"{kind}:{m.Groups["id"].Value}";
				// Whether the file is there is only looked at when it is shown: packs have hundreds of thousands of them.
				_offers[key] = new Offer(dir, from, primary, _offers.GetValueOrDefault(key));
			}
		}
		catch (Exception ex)
		{
			// A broken config.xml in one pack should not stop the others.
			ErrorLog.Write(ex);
		}
	}

	public ImageSource? Club(uint id) => Get("club:" + id, 96);

	public ImageSource? Comp(uint id) => Get("comp:" + id, 96);

	public ImageSource? Nation(uint id) => Get("nation:" + id, 96);

	public ImageSource? Person(uint id) => Get("person:" + id, 160);

	/// <summary>The image file of a record: the last full-size one that exists, else the first of the others.</summary>
	public string? FileOf(string key)
	{
		string? other = null;
		for (Offer? o = _offers.GetValueOrDefault(key); o != null; o = o.Previous)
		{
			string? file = Extensions.Select(e => Path.Combine(o.Folder, o.From.Replace('/', Path.DirectorySeparatorChar) + e)).FirstOrDefault(File.Exists);
			if (file != null && o.Primary)
			{
				return file;
			}
			other = file ?? other;
		}
		return other;
	}

	private ImageSource? Get(string key, int size)
	{
		if (!_offers.ContainsKey(key))
		{
			return null;
		}
		return _images.GetOrAdd(key, _ =>
		{
			if (FileOf(key) is not { } file)
			{
				return null;
			}
			try
			{
				var image = new BitmapImage();
				image.BeginInit();
				image.UriSource = new Uri(file);
				image.CacheOption = BitmapCacheOption.OnLoad;
				image.DecodePixelHeight = size;
				image.EndInit();
				image.Freeze();
				return image;
			}
			catch (Exception)
			{
				return null;
			}
		});
	}
}
