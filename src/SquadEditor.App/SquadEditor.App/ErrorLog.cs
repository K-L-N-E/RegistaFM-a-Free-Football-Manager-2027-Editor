using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

namespace SquadEditor.App;

/// <summary>Text log of the errors the editor carries on after: %APPDATA%\SquadEditor\errors.log.</summary>
public static class ErrorLog
{
	private static readonly HashSet<string> Seen = new();

	public static string FilePath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SquadEditor", "errors.log");

	/// <summary>Never throws. Each place and error type is written once per run, as some sit in loops over every player.</summary>
	public static void Write(Exception ex, [CallerMemberName] string where = "", [CallerLineNumber] int line = 0)
	{
		lock (Seen)
		{
			if (!Seen.Add($"{where}:{line}:{ex.GetType()}"))
			{
				return;
			}
			try
			{
				var file = new FileInfo(FilePath);
				file.Directory!.Create();
				string entry = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {where}:{line}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}";
				if (file.Exists && file.Length > 1_000_000)
				{
					File.WriteAllText(FilePath, entry);
				}
				else
				{
					File.AppendAllText(FilePath, entry);
				}
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException)
			{
			}
		}
	}
}
