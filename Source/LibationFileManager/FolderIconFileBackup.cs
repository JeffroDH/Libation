using System;
using System.IO;

namespace LibationFileManager;

/// <summary>
/// Captures the Explorer folder icon files (<c>desktop.ini</c>, <c>Icon.ico</c>) before they are changed,
/// so a failed folder icon update can restore what was there before. Pre-existing files get their original
/// bytes (and Windows attributes) back; files created during the attempt are removed. Files that could not
/// be read are left untouched rather than deleted.
/// </summary>
internal sealed class FolderIconFileBackup
{
	private readonly FileState[] _files;

	private FolderIconFileBackup(FileState[] files) => _files = files;

	public static FolderIconFileBackup Capture(string directory)
		=> new([
			FileState.Capture(Path.Combine(directory, "desktop.ini")),
			FileState.Capture(Path.Combine(directory, "Icon.ico")),
		]);

	public void Restore()
	{
		foreach (var file in _files)
			file.Restore();
	}

	private sealed class FileState
	{
		private readonly string _path;
		private readonly bool _existed;
		private readonly byte[]? _contents;
		private readonly FileAttributes? _windowsAttributes;

		private FileState(string path, bool existed, byte[]? contents, FileAttributes? windowsAttributes)
		{
			_path = path;
			_existed = existed;
			_contents = contents;
			_windowsAttributes = windowsAttributes;
		}

		public static FileState Capture(string path)
		{
			if (!File.Exists(path))
				return new(path, existed: false, contents: null, windowsAttributes: null);

			FileAttributes? attributes = OperatingSystem.IsWindows() ? File.GetAttributes(path) : null;
			byte[]? contents = null;
			try
			{
				contents = File.ReadAllBytes(path);
			}
			catch (Exception ex)
			{
				Serilog.Log.Logger.Debug(ex, "Folder icon: could not snapshot existing {Path}; it will be left untouched on rollback.", path);
			}

			return new(path, existed: true, contents, attributes);
		}

		public void Restore()
		{
			try
			{
				if (_existed)
				{
					if (_contents is null)
						return;

					var unchanged = File.Exists(_path) && File.ReadAllBytes(_path).AsSpan().SequenceEqual(_contents);
					if (!unchanged)
					{
						if (File.Exists(_path))
							MakeWritable(_path);
						File.WriteAllBytes(_path, _contents);
					}

					if (_windowsAttributes is FileAttributes attributes && OperatingSystem.IsWindows() && File.Exists(_path))
						File.SetAttributes(_path, attributes);
				}
				else if (File.Exists(_path))
				{
					if (OperatingSystem.IsWindows())
						File.SetAttributes(_path, FileAttributes.Normal);
					File.Delete(_path);
				}
			}
			catch (Exception ex)
			{
				Serilog.Log.Logger.Warning(ex, "Folder icon rollback: could not restore {Path}.", _path);
			}
		}

		private static void MakeWritable(string path)
		{
			if (!OperatingSystem.IsWindows())
				return;

			// Windows refuses to overwrite an existing hidden or read-only file.
			File.SetAttributes(path, FileAttributes.Normal);
		}
	}
}