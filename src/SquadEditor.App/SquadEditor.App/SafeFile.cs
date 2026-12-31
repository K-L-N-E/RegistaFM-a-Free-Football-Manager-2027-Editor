using System;
using System.IO;
using System.Text;

namespace SquadEditor.App;

/// <summary>Writes the files that hold the user's own choices without ever leaving half a file.</summary>
public static class SafeFile
{
	/// <summary>Written aside and pushed to the disk first: a power cut in the middle leaves the old file whole.</summary>
	public static void Write(string path, string text)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		using (FileStream file = File.Create(path + ".tmp"))
		{
			file.Write(Encoding.UTF8.GetBytes(text));
			file.Flush(flushToDisk: true);
		}
		File.Move(path + ".tmp", path, overwrite: true);
	}

	/// <summary>Copies an unreadable file to ".bad", as the next save writes over it.</summary>
	public static void KeepUnreadable(string path)
	{
		try
		{
			File.Copy(path, path + ".bad", overwrite: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			ErrorLog.Write(ex);
		}
	}
}
