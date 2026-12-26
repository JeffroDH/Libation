using LibationFileManager;
using SkiaSharp;
using System;
using System.IO;

namespace LibationUiBase;

/// <summary>
/// Writes the Windows Explorer folder artwork (<c>Icon.ico</c> + <c>desktop.ini</c>) for an audiobook folder.
/// Windows uses it directly. On Linux the same files are written so a library shared over SMB shows folder
/// icons in Windows Explorer; the Windows hidden/system flags are exported through Samba's
/// <c>user.DOSATTRIB</c> extended attribute because .NET's <see cref="FileAttributes"/> are Windows-only.
/// Existing attributes and Samba's creation time are merged, not overwritten.
/// </summary>
public static class FolderIcon
{
	static readonly IcoEncoder IcoEncoder = new();

	static readonly string[] WindowsIconFileNames = ["Icon.ico", "desktop.ini", ".hidden"];
	static readonly string[] NonWindowsIconFileNames = ["Icon.ico", "desktop.ini"];

	public static byte[] ToIcon(this SKBitmap img)
	{
		using var ms = new MemoryStream();
		IcoEncoder.Encode(img, ms);
		return ms.ToArray();
	}

	public static void DeleteIcon(this DirectoryInfo directoryInfo) => DeleteIcon(directoryInfo.FullName);
	public static void DeleteIcon(string dir)
	{
		// ".hidden" is a GNOME Files marker that Libation never creates, so only Windows removes it
		// (keeping the historical Windows cleanup). On Linux the user's ".hidden" is left alone.
		var fileNames = OperatingSystem.IsWindows() ? WindowsIconFileNames : NonWindowsIconFileNames;

		foreach (var fileName in fileNames)
		{
			var path = Path.Combine(dir, fileName);
			if (!File.Exists(path))
				continue;

			if (OperatingSystem.IsWindows())
				File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
			File.Delete(path);
		}

		if (OperatingSystem.IsLinux())
		{
			// Remove only the System bit Libation set for the folder icon. Other DOS attributes the user
			// or Samba stored (for example Hidden) and the creation time are preserved.
			LinuxDosAttributes.TryMerge(dir, setBits: 0, clearBits: LinuxDosAttributes.System);
		}
	}

	// https://github.com/dimuththarindu/FIC-Folder-Icon-Changer/blob/master/project/FIC/Classes/IconCustomizer.cs

	public static void SetIcon(this DirectoryInfo directoryInfo, byte[] icon, string folderType)
		=> SetIcon(directoryInfo.FullName, icon, folderType);

	public static void SetIcon(string dir, byte[] icon, string folderType)
	{
		var desktop_ini = Path.Combine(dir, "desktop.ini");
		var Icon_ico = Path.Combine(dir, "Icon.ico");

		// Snapshot any existing files and folder attributes before touching them so a failure part way
		// through restores the previous icon instead of leaving broken or missing files behind.
		var fileBackup = FolderIconFileBackup.Capture(dir);
		var directoryState = DirectoryState.Capture(dir);

		try
		{
			if (OperatingSystem.IsWindows())
			{
				// .hidden is a GNOME Files marker; only Windows cleanup removes it.
				var hiddenMarker = Path.Combine(dir, ".hidden");
				if (File.Exists(hiddenMarker))
				{
					MakeWritable(hiddenMarker);
					File.Delete(hiddenMarker);
				}

				// An existing desktop.ini/Icon.ico may be hidden + read-only; clear read-only so it can be overwritten.
				MakeWritable(desktop_ini);
				MakeWritable(Icon_ico);
			}

			//copying Icon file //overwriting
			File.WriteAllBytes(Icon_ico, icon);

			//writing configuration file
			string[] desktopLines = { "[.ShellClassInfo]", "ConfirmFileOp=0", "IconResource=Icon.ico,0", "[ViewState]", "Mode=", "Vid=", $"FolderType={folderType}" };
			File.WriteAllLines(desktop_ini, desktopLines);

			if (OperatingSystem.IsWindows())
			{
				File.SetAttributes(desktop_ini, File.GetAttributes(desktop_ini) | FileAttributes.Hidden | FileAttributes.ReadOnly);
				File.SetAttributes(Icon_ico, File.GetAttributes(Icon_ico) | FileAttributes.Hidden | FileAttributes.ReadOnly);

				//https://learn.microsoft.com/en-us/windows/win32/shell/how-to-customize-folders-with-desktop-ini
				File.SetAttributes(dir, File.GetAttributes(dir) | FileAttributes.System);
			}
			else if (OperatingSystem.IsLinux())
			{
				// Samba (store dos attributes = yes by default) serves these to Windows clients as the same
				// attributes Windows sets above, so Explorer accepts desktop.ini on an SMB share. Merge into
				// any attributes Samba already stored. Files are hidden + archive (no read-only, so SMB clients
				// can still delete the book folder); existing hidden/system bits and creation times are kept.
				const int FileDosAttributes = LinuxDosAttributes.Archive | LinuxDosAttributes.Hidden;
				LinuxDosAttributes.TryMerge(desktop_ini, setBits: FileDosAttributes, clearBits: LinuxDosAttributes.ReadOnly);
				LinuxDosAttributes.TryMerge(Icon_ico, setBits: FileDosAttributes, clearBits: LinuxDosAttributes.ReadOnly);
				LinuxDosAttributes.TryMerge(dir, setBits: LinuxDosAttributes.System, clearBits: 0);
			}
		}
		catch
		{
			fileBackup.Restore();
			directoryState.Restore();
			throw;
		}
	}

	static void MakeWritable(string path)
	{
		if (!OperatingSystem.IsWindows() || !File.Exists(path))
			return;

		// Windows refuses to overwrite an existing hidden or read-only file, so clear both
		// (and any other attributes) before writing. The backup holds the original attributes.
		File.SetAttributes(path, FileAttributes.Normal);
	}

	private sealed class DirectoryState
	{
		private readonly string _directory;
		private readonly FileAttributes? _windowsAttributes;
		private readonly bool _linuxAttributesCaptured;
		private readonly byte[]? _linuxAttributes;

		private DirectoryState(string directory, FileAttributes? windowsAttributes, bool linuxAttributesCaptured, byte[]? linuxAttributes)
		{
			_directory = directory;
			_windowsAttributes = windowsAttributes;
			_linuxAttributesCaptured = linuxAttributesCaptured;
			_linuxAttributes = linuxAttributes;
		}

		public static DirectoryState Capture(string directory)
		{
			if (OperatingSystem.IsWindows())
				return new(directory, File.GetAttributes(directory), linuxAttributesCaptured: false, linuxAttributes: null);

			if (OperatingSystem.IsLinux() && LinuxDosAttributes.TryReadRaw(directory, out var linuxAttributes))
				return new(directory, windowsAttributes: null, linuxAttributesCaptured: true, linuxAttributes);

			return new(directory, windowsAttributes: null, linuxAttributesCaptured: false, linuxAttributes: null);
		}

		public void Restore()
		{
			try
			{
				if (_windowsAttributes is FileAttributes attributes && OperatingSystem.IsWindows())
					File.SetAttributes(_directory, attributes);
				else if (_linuxAttributesCaptured && OperatingSystem.IsLinux())
					LinuxDosAttributes.TryRestoreRaw(_directory, _linuxAttributes);
			}
			catch (Exception ex)
			{
				Serilog.Log.Logger.Warning(ex, "Folder icon rollback: could not restore directory attributes for {Directory}.", _directory);
			}
		}
	}
}