using Microsoft.Win32.SafeHandles;
using Serilog;
using System;
using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace FileManager;

public class MoveFileProgressEventArgs : EventArgs
{
	public long TotalFileSize { get; }
	public long TotalBytesTransferred { get; }
	public long BytesMoved { get; }
	public bool Continue { get; set; } = true;

	internal MoveFileProgressEventArgs(long bytesMoved, long totalBytesTransferred, long totalFileSize)
	{
		BytesMoved = bytesMoved;
		TotalBytesTransferred = totalBytesTransferred;
		TotalFileSize = totalFileSize;
	}
}

public class MoveWithProgress
{
	public event EventHandler<MoveFileProgressEventArgs>? MoveProgress;

	public async Task<bool> MoveAsync(LongPath source, LongPath destination, bool overwrite = false, CancellationToken cancellation = default)
	{
		ArgumentException.ThrowIfNullOrEmpty(source, nameof(source));
		ArgumentException.ThrowIfNullOrEmpty(destination, nameof(destination));
		var sourceFileInfo = new FileInfo(source);

		if (!sourceFileInfo.Exists)
			throw new FileNotFoundException($"Source file '{source}' does not exist.", source);

		var destinationFile = new FileInfo(destination);
		var sourceDevice = GetDeviceId(sourceFileInfo);
		var destinationDevice = GetDeviceId(destinationFile.Directory);

		if (sourceDevice == destinationDevice)
		{
			if (await MoveSameDeviceOrCopyAsync(sourceFileInfo, destinationFile, overwrite, cancellation, TryAtomicRename))
				return true;
			return false;
		}

		return await MoveByCopyAsync(sourceFileInfo, destinationFile, overwrite, cancellation);
	}

	internal async Task<bool> MoveSameDeviceOrCopyAsync(
		FileInfo sourceFileInfo,
		FileInfo destinationFile,
		bool overwrite,
		CancellationToken cancellation,
		Func<FileInfo, FileInfo, bool, bool> tryAtomicRename)
	{
		if (tryAtomicRename(sourceFileInfo, destinationFile, overwrite))
		{
			destinationFile.Refresh();
			MoveProgress?.Invoke(this, new MoveFileProgressEventArgs(destinationFile.Length, destinationFile.Length, sourceFileInfo.Length));
			return true;
		}

		return await MoveByCopyAsync(sourceFileInfo, destinationFile, overwrite, cancellation);
	}

	/// <summary>
	/// Attempts an atomic rename without allowing .NET's Unix <c>File.Move</c> to fall back to a
	/// non-atomic copy straight to the destination filename on <c>EXDEV</c> (e.g. separate bind mounts
	/// sharing a device ID under Flatpak). Returns <see langword="false"/> on cross-device errors so
	/// the caller uses <see cref="MoveByCopyAsync"/> instead.
	/// </summary>
	private static bool TryAtomicRename(FileInfo sourceFileInfo, FileInfo destinationFile, bool overwrite)
	{
		if (LongPath.IsWindows)
		{
			File.Move(sourceFileInfo.FullName, destinationFile.FullName, overwrite);
			return true;
		}

		if (!overwrite && destinationFile.Exists)
			throw new IOException("The file exists.");

		if (PosixRename(sourceFileInfo.FullName, destinationFile.FullName) == 0)
			return true;

		var errno = Marshal.GetLastPInvokeError();
		const int EXDEV = 18; // Linux and macOS
		if (errno == EXDEV)
			return false;

		throw new IOException($"Failed to move '{sourceFileInfo.FullName}' to '{destinationFile.FullName}' (errno {errno}).");
	}

	[DllImport("libc", EntryPoint = "rename", SetLastError = true)]
	private static extern int PosixRename(
		[MarshalAs(UnmanagedType.LPUTF8Str)] string oldPath,
		[MarshalAs(UnmanagedType.LPUTF8Str)] string newPath);

	/// <summary>
	/// Cross-device move. Copies to a dot-prefixed partial file next to <paramref name="destinationFile"/> and only
	/// renames it into place once the copy is complete, so a crash, cancellation or error mid-copy can never leave
	/// a truncated file under the real name (where, for audio, it would be matched by product id and taken for a
	/// finished book). The partial file is deleted on failure, an existing destination is left untouched, and the
	/// source is only deleted once the destination is in place.
	/// </summary>
	internal async Task<bool> MoveByCopyAsync(FileInfo sourceFileInfo, FileInfo destinationFile, bool overwrite, CancellationToken cancellation)
	{
		if (destinationFile.Exists && !overwrite)
			throw new IOException("The file exists.");

		var partialFile = new FileInfo(FileUtility.GetSiblingPartialPath(destinationFile.FullName));
		bool moved = false;
		try
		{
			if (await CopyWithProgressAsync(sourceFileInfo, partialFile, cancellation))
			{
				File.Move(partialFile.FullName, destinationFile.FullName, overwrite);
				moved = true;
			}
		}
		finally
		{
			if (moved)
				FileUtility.SaferDelete(sourceFileInfo.FullName);
			else if (File.Exists(partialFile.FullName) && FileUtility.TrySaferDelete(partialFile.FullName))
				try { Log.Logger.Information("Removed incomplete cross-device move file {File}", partialFile.FullName); } catch { }
		}
		return moved;
	}

	//%d is the device number in BSD stat's -f format and in GNU stat's -c format.
	//GNU's -f flag would report on the file system instead, where %d is the free inode count.
	private static string? GetDeviceId(FileSystemInfo? fsEntry)
		=> fsEntry?.FullName is not string path ? null
		: LongPath.IsWindows ? GetDriveSerialNumber(path)
		: LongPath.IsOSX ? RunStat("-L", "-f", "%d", path)
		: RunStat("-L", "-c", "%d", path);

	private async Task<bool> CopyWithProgressAsync(FileInfo sourceFileInfo, FileInfo destinationFile, CancellationToken cancellation)
	{
		const int BlockSizeMb = 8;
		const int BlockSizeBytes = BlockSizeMb * (1 << 20);
		using FileStream sourceStream = sourceFileInfo.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
		using FileStream destinationStream = destinationFile.Open(FileMode.CreateNew, FileAccess.Write, FileShare.None);

		using IMemoryOwner<byte> pool = MemoryPool<byte>.Shared.Rent(2 * BlockSizeBytes);
		Memory<byte> readBuff = pool.Memory.Slice(0, BlockSizeBytes);
		Memory<byte> writeBuff = pool.Memory.Slice(BlockSizeBytes, BlockSizeBytes);

		long totalCopied = 0, bytesMovedSinceLastReport = 0;
		DateTime nextReport = default;
		int bytesRead = await sourceStream.ReadAsync(writeBuff, cancellation);
		while (bytesRead > 0)
		{
			totalCopied += bytesRead;
			bytesMovedSinceLastReport += bytesRead;

			var readTask = sourceStream.ReadAsync(readBuff, cancellation);
			await destinationStream.WriteAsync(writeBuff[..bytesRead], cancellation);

			if (DateTime.UtcNow >= nextReport)
			{
				var args = new MoveFileProgressEventArgs(bytesMovedSinceLastReport, totalCopied, sourceFileInfo.Length);
				bytesMovedSinceLastReport = 0;
				MoveProgress?.Invoke(this, args);
				if (!args.Continue)
					break;
				nextReport = DateTime.UtcNow.AddMilliseconds(200.0);
			}
			bytesRead = await readTask;
			(readBuff, writeBuff) = (writeBuff, readBuff);
		}

		destinationStream.SetLength(totalCopied);
		MoveProgress?.Invoke(this, new MoveFileProgressEventArgs(bytesMovedSinceLastReport, totalCopied, sourceFileInfo.Length));
		return totalCopied == sourceFileInfo.Length;
	}

	//The path comes from book metadata, so it is passed as an argument and never through a shell.
	private static string? RunStat(params string[] arguments)
	{
		var psi = new ProcessStartInfo
		{
			FileName = "stat",
			RedirectStandardOutput = true,
			UseShellExecute = false,
			CreateNoWindow = true
		};
		foreach (var argument in arguments)
			psi.ArgumentList.Add(argument);
		try
		{
			using var proc = Process.Start(psi);
			if (proc is null)
				return null;
			var output = proc.StandardOutput.ReadToEnd().Trim();
			proc.WaitForExit();
			return proc.ExitCode == 0 ? output : null;
		}
		catch (Exception e)
		{
			Log.Logger.Error(e, "Failed to run stat. {@Arguments}", psi.ArgumentList);
			return null;
		}
	}

	private static string? GetDriveSerialNumber(string path)
	{
		const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
		const uint OPEN_EXISTING = 3;
		var handle = CreateFile(path, FileAccess.Read, FileShare.Read, 0, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, 0);
		if (handle.IsInvalid)
			return null;

		try
		{
			BY_HANDLE_FILE_INFORMATION info = default;
			if (!GetFileInformationByHandle(handle, ref info))
			{
				return null;
			}
			return info.dwVolumeSerialNumber.ToString("x8");
		}
		finally
		{
			handle.Close();
		}
	}

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetFileInformationByHandle(SafeFileHandle hFile, ref BY_HANDLE_FILE_INFORMATION lpFileInformation);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern SafeFileHandle CreateFile(string fileName, FileAccess fileAccess, FileShare fileShare, nint lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, nint hTemplateFile);

	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	private struct BY_HANDLE_FILE_INFORMATION
	{
		private readonly uint dwFileAttributes;
		private readonly long ftCreationTime;
		private readonly long ftLastAccessTime;
		private readonly long ftLastWriteTime;
		public uint dwVolumeSerialNumber;
		private readonly uint nFileSizeHigh;
		private readonly uint nFileSizeLow;
		private readonly uint nNumberOfLinks;
		private readonly uint nFileIndexHigh;
		private readonly uint nFileIndexLow;
	}
}