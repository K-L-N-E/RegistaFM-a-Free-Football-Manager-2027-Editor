using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace SquadEditor.Core.Memory;

[SupportedOSPlatform("windows")]
public sealed class ProcessMemory : IMemory, IDisposable
{
	private readonly Process _process;

	private readonly SafeProcessHandle _handle;

	/// <summary>Modules already found: listing them takes Windows a third of a second, and a loaded one does not move.</summary>
	private readonly Dictionary<string, MemoryRegion> _modules = new(StringComparer.OrdinalIgnoreCase);

	public int ProcessId => _process.Id;

	public string ProcessName => _process.ProcessName;

	public bool HasExited => _process.HasExited;

	/// <summary>Refuses every write, whatever asks for it.</summary>
	public bool WritesBlocked { get; set; }

	/// <summary>Asked before every write; once it answers false, writes stay blocked.</summary>
	public Func<bool>? WriteGuard { get; set; }

	private ProcessMemory(Process process, SafeProcessHandle handle)
	{
		_process = process;
		_handle = handle;
	}

	public static ProcessMemory Attach(string processName)
	{
		if (!Environment.Is64BitProcess)
		{
			throw new PlatformNotSupportedException(CoreText.Get("Need64Bit"));
		}
		string text;
		if (!processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			text = processName;
		}
		else
		{
			text = processName.Substring(0, processName.Length - 4);
		}
		string text2 = text;
		Process[] processesByName = Process.GetProcessesByName(text2);
		if (processesByName.Length == 0)
		{
			throw new InvalidOperationException(CoreText.Get("ProcessNotFound", text2));
		}
		Process process = processesByName.FirstOrDefault((Process p) => p.MainWindowHandle != 0) ?? processesByName[0];
		Process[] array = processesByName;
		foreach (Process process2 in array)
		{
			if (process2 != process)
			{
				process2.Dispose();
			}
		}
		return Open(process);
	}

	public static ProcessMemory AttachToCurrentProcess()
	{
		return Open(Process.GetCurrentProcess());
	}

	private static ProcessMemory Open(Process process)
	{
		SafeProcessHandle safeProcessHandle = Native.OpenProcess(1080u, inheritHandle: false, process.Id);
		if (safeProcessHandle.IsInvalid)
		{
			Win32Exception ex = new Win32Exception(Marshal.GetLastWin32Error());
			string processName = process.ProcessName;
			process.Dispose();
			throw new InvalidOperationException(CoreText.Get("AttachFailed", processName, ex.Message));
		}
		return new ProcessMemory(process, safeProcessHandle);
	}

	public bool TryRead(ulong address, Span<byte> buffer)
	{
		if (buffer.IsEmpty)
		{
			return true;
		}
		if (Native.ReadProcessMemory(_handle, (nint)address, ref MemoryMarshal.GetReference(buffer), (nuint)buffer.Length, out var bytesRead))
		{
			return bytesRead == (nuint)buffer.Length;
		}
		return false;
	}

	private bool MayWrite()
	{
		if (!WritesBlocked && WriteGuard?.Invoke() == false)
		{
			WritesBlocked = true;
		}
		return !WritesBlocked;
	}

	public ulong Allocate(int size)
	{
		// commit and reserve, readable and writable
		return MayWrite() ? (ulong)Native.VirtualAllocEx(_handle, 0, (nuint)size, 0x3000, 4) : 0;
	}

	public bool TryWrite(ulong address, ReadOnlySpan<byte> data)
	{
		if (!MayWrite())
		{
			return false;
		}
		if (data.IsEmpty)
		{
			return true;
		}
		if (Native.WriteProcessMemory(_handle, (nint)address, ref MemoryMarshal.GetReference(data), (nuint)data.Length, out var bytesWritten))
		{
			return bytesWritten == (nuint)data.Length;
		}
		return false;
	}

	public IReadOnlyList<MemoryRegion> GetRegions()
	{
		List<MemoryRegion> list = new List<MemoryRegion>();
		nuint length = (nuint)Marshal.SizeOf<Native.MEMORY_BASIC_INFORMATION64>();
		ulong num = 0uL;
		Native.MEMORY_BASIC_INFORMATION64 buffer;
		while (Native.VirtualQueryEx(_handle, (nint)num, out buffer, length) != 0)
		{
			if (buffer.State == 4096 && (buffer.Protect & 0x100) == 0 && (buffer.Protect & 1) == 0 && buffer.Protect != 0)
			{
				bool isWritable = (buffer.Protect & 0xCC) != 0;
				list.Add(new MemoryRegion(buffer.BaseAddress, buffer.RegionSize, isWritable));
			}
			ulong num2 = buffer.BaseAddress + buffer.RegionSize;
			if (num2 <= num)
			{
				break;
			}
			num = num2;
		}
		return list;
	}

	public bool TryGetModule(string name, out MemoryRegion module)
	{
		lock (_modules)
		{
			if (_modules.TryGetValue(name, out module))
			{
				return true;
			}
			_process.Refresh();
			foreach (ProcessModule module2 in _process.Modules)
			{
				if (string.Equals(module2.ModuleName, name, StringComparison.OrdinalIgnoreCase))
				{
					module = new MemoryRegion((ulong)module2.BaseAddress, (ulong)module2.ModuleMemorySize, IsWritable: false);
					_modules[name] = module;
					return true;
				}
			}
			return false;
		}
	}


	/// <summary>File version of a loaded module ("27.2.1"); null when it cannot be read.</summary>
	public string? ModuleVersion(string name)
	{
		try
		{
			_process.Refresh();
			ProcessModule? module = _process.Modules.Cast<ProcessModule>().FirstOrDefault(m => string.Equals(m.ModuleName, name, StringComparison.OrdinalIgnoreCase));
			return module?.FileVersionInfo.FileVersion?.Trim();
		}
		catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or System.IO.IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	public void Dispose()
	{
		_handle.Dispose();
		_process.Dispose();
	}
}
