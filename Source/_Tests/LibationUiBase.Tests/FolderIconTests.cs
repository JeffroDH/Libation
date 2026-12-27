using SkiaSharp;
using System.Buffers.Binary;
using System.Text;

namespace LibationUiBase.Tests;

[TestClass]
public class FolderIconTests
{
	[TestMethod]
	public void set_icon_writes_ico_and_desktop_ini()
	{
		var dir = NewTempDirectory();
		try
		{
			var icon = MakeIcon();
			FolderIcon.SetIcon(dir, icon, "Music");

			var iconPath = Path.Combine(dir, "Icon.ico");
			var desktopIniPath = Path.Combine(dir, "desktop.ini");

			CollectionAssert.AreEqual(icon, File.ReadAllBytes(iconPath));

			var desktopIni = File.ReadAllLines(desktopIniPath);
			CollectionAssert.AreEqual(new[]
			{
				"[.ShellClassInfo]",
				"ConfirmFileOp=0",
				"IconResource=Icon.ico,0",
				"[ViewState]",
				"Mode=",
				"Vid=",
				"FolderType=Music",
			}, desktopIni);

			if (OperatingSystem.IsWindows())
			{
				Assert.AreEqual(FileAttributes.Hidden | FileAttributes.ReadOnly, File.GetAttributes(desktopIniPath) & (FileAttributes.Hidden | FileAttributes.ReadOnly));
				Assert.AreEqual(FileAttributes.Hidden | FileAttributes.ReadOnly, File.GetAttributes(iconPath) & (FileAttributes.Hidden | FileAttributes.ReadOnly));
				Assert.IsTrue(File.GetAttributes(dir).HasFlag(FileAttributes.System));
			}
			else if (OperatingSystem.IsLinux() && UserXAttrsAvailable(dir))
			{
				// Samba reads these back for Windows Explorer on an SMB share. Files are hidden + archive
				// (no read-only, so SMB clients can still delete the book folder); the folder is system.
				Assert.AreEqual(LinuxDosAttributes.Archive | LinuxDosAttributes.Hidden, GetDosAttributes(desktopIniPath));
				Assert.AreEqual(LinuxDosAttributes.Archive | LinuxDosAttributes.Hidden, GetDosAttributes(iconPath));
				Assert.AreEqual(LinuxDosAttributes.System, GetDosAttributes(dir));
			}
		}
		finally
		{
			DeleteTempDirectory(dir);
		}
	}

	[TestMethod]
	public void set_icon_replaces_previous_files_and_only_windows_deletes_stale_hidden_marker()
	{
		var dir = NewTempDirectory();
		try
		{
			FolderIcon.SetIcon(dir, MakeIcon(), "Music");
			var hiddenMarker = Path.Combine(dir, ".hidden");
			File.WriteAllText(hiddenMarker, "");

			var replacement = MakeIcon(SKColors.Blue);
			FolderIcon.SetIcon(dir, replacement, "Music");

			CollectionAssert.AreEqual(replacement, File.ReadAllBytes(Path.Combine(dir, "Icon.ico")));

			// .hidden is GNOME Files' "do not show" marker; Libation never creates it on Linux.
			Assert.AreEqual(!OperatingSystem.IsWindows(), File.Exists(hiddenMarker));
		}
		finally
		{
			DeleteTempDirectory(dir);
		}
	}

	[TestMethod]
	public void delete_icon_removes_icon_files_keeps_user_hidden_marker_and_is_idempotent()
	{
		var dir = NewTempDirectory();
		try
		{
			FolderIcon.SetIcon(dir, MakeIcon(), "Music");
			var hiddenMarker = Path.Combine(dir, ".hidden");
			File.WriteAllText(hiddenMarker, "");

			FolderIcon.DeleteIcon(dir);

			Assert.IsFalse(File.Exists(Path.Combine(dir, "Icon.ico")));
			Assert.IsFalse(File.Exists(Path.Combine(dir, "desktop.ini")));
			Assert.AreEqual(!OperatingSystem.IsWindows(), File.Exists(hiddenMarker));

			if (OperatingSystem.IsLinux() && UserXAttrsAvailable(dir))
				Assert.IsFalse(LinuxDosAttributes.TryGetAttributes(dir, out _), "DeleteIcon should clear the folder's DOS attributes it set");

			// A second call (or a folder that never had an icon) is a no-op.
			FolderIcon.DeleteIcon(dir);
		}
		finally
		{
			DeleteTempDirectory(dir);
		}
	}

	[TestMethod]
	public void set_icon_restores_previous_icon_when_writing_desktop_ini_fails()
	{
		var dir = NewTempDirectory();
		try
		{
			var iconPath = Path.Combine(dir, "Icon.ico");
			var originalIcon = new byte[] { 1, 2, 3, 4 };
			File.WriteAllBytes(iconPath, originalIcon);
			if (OperatingSystem.IsWindows())
				File.SetAttributes(iconPath, FileAttributes.Hidden | FileAttributes.ReadOnly);

			// A directory named desktop.ini makes File.WriteAllLines fail after Icon.ico was overwritten.
			Directory.CreateDirectory(Path.Combine(dir, "desktop.ini"));

			AssertSetIconFails(dir);
			CollectionAssert.AreEqual(originalIcon, File.ReadAllBytes(iconPath));
			if (OperatingSystem.IsWindows())
				Assert.AreEqual(FileAttributes.Hidden | FileAttributes.ReadOnly, File.GetAttributes(iconPath) & (FileAttributes.Hidden | FileAttributes.ReadOnly));
		}
		finally
		{
			DeleteTempDirectory(dir);
		}
	}

	[TestMethod]
	public void set_icon_removes_new_icon_file_when_writing_desktop_ini_fails()
	{
		var dir = NewTempDirectory();
		try
		{
			// A directory named desktop.ini makes File.WriteAllLines fail after Icon.ico was newly created.
			Directory.CreateDirectory(Path.Combine(dir, "desktop.ini"));

			AssertSetIconFails(dir);
			Assert.IsFalse(File.Exists(Path.Combine(dir, "Icon.ico")), "The Icon.ico created by the failed attempt should be removed");
		}
		finally
		{
			DeleteTempDirectory(dir);
		}
	}

	[TestMethod]
	public void to_icon_produces_a_valid_multi_size_ico()
	{
		var icon = MakeIcon();

		using var stream = new MemoryStream(icon);
		using var reader = new BinaryReader(stream);

		Assert.AreEqual((short)0, reader.ReadInt16()); // reserved
		Assert.AreEqual((short)1, reader.ReadInt16()); // 1 = icon
		var count = reader.ReadInt16();
		Assert.AreEqual(8, count);

		var dataStart = 6 + (16 * count);
		for (var i = 0; i < count; i++)
		{
			var width = reader.ReadByte();
			var height = reader.ReadByte();
			Assert.AreEqual(width, height);

			reader.ReadByte(); // palette size
			reader.ReadByte(); // reserved
			reader.ReadInt16(); // color planes
			reader.ReadInt16(); // bits per pixel
			var size = reader.ReadInt32();
			var offset = reader.ReadInt32();

			Assert.IsGreaterThanOrEqualTo(dataStart, offset);
			Assert.IsLessThanOrEqualTo(icon.Length, offset + size);

			var png = icon.AsSpan(offset, size).ToArray();
			CollectionAssert.AreEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png.Take(8).ToArray());

			using var decoded = SKBitmap.Decode(png);
			Assert.IsNotNull(decoded);
			Assert.AreEqual(decoded.Width, decoded.Height);
			if (width != 0)
				Assert.AreEqual((int)width, decoded.Width);
			else
				Assert.IsGreaterThanOrEqualTo(256, decoded.Width);
		}
	}

	[TestMethod]
	public void linux_dos_attributes_only_apply_on_linux()
	{
		var dir = NewTempDirectory();
		try
		{
			var file = Path.Combine(dir, "desktop.ini");
			File.WriteAllText(file, "");

			LinuxDosAttributes.TryMerge(file, setBits: LinuxDosAttributes.Hidden | LinuxDosAttributes.ReadOnly, clearBits: 0);

			if (!OperatingSystem.IsLinux())
			{
				Assert.IsFalse(LinuxDosAttributes.TryGetAttributes(file, out _));
				return;
			}

			if (!UserXAttrsAvailable(dir))
				Assert.Inconclusive("Filesystem under the temp directory does not support user extended attributes");

			Assert.AreEqual(LinuxDosAttributes.Hidden | LinuxDosAttributes.ReadOnly, GetDosAttributes(file));
		}
		finally
		{
			DeleteTempDirectory(dir);
		}
	}

	[TestMethod]
	public void setting_dos_attributes_is_best_effort_on_missing_paths()
	{
		var dir = NewTempDirectory();
		try
		{
			var missing = Path.Combine(dir, "missing-books-folder");
			LinuxDosAttributes.TryMerge(missing, setBits: LinuxDosAttributes.System, clearBits: 0);
			Assert.IsFalse(LinuxDosAttributes.TryGetAttributes(missing, out _));
			FolderIcon.DeleteIcon(missing);
		}
		finally
		{
			DeleteTempDirectory(dir);
		}
	}

	[TestMethod]
	public void set_icon_merges_existing_folder_dos_attributes_and_creation_time_on_linux()
	{
		var dir = NewTempDirectory();
		try
		{
			if (!OperatingSystem.IsLinux() || !UserXAttrsAvailable(dir))
				Assert.Inconclusive("Requires Linux with user extended attributes");

			// A folder Samba already knows as Hidden with a stored creation time.
			var original = BuildSambaV5Blob(attrib: LinuxDosAttributes.Hidden, validFlags: 0x11, createTime: 0x01DB_4A00_1122_3344);
			LinuxDosAttributes.TryRestoreRaw(dir, original);
			Assert.IsTrue(LinuxDosAttributes.TryReadRaw(dir, out var storedBefore));
			CollectionAssert.AreEqual(original, storedBefore);

			FolderIcon.SetIcon(dir, MakeIcon(), "Music");

			Assert.AreEqual(LinuxDosAttributes.Hidden | LinuxDosAttributes.System, GetDosAttributes(dir));
			Assert.IsTrue(LinuxDosAttributes.TryReadRaw(dir, out var afterSet));
			Assert.IsNotNull(afterSet);
			Assert.AreEqual(0x11u, BinaryPrimitives.ReadUInt32LittleEndian(afterSet.AsSpan(8, 4)));
			CollectionAssert.AreEqual(original[16..24], afterSet[16..24], "Samba's creation time must be preserved");

			FolderIcon.DeleteIcon(dir);

			Assert.IsTrue(LinuxDosAttributes.TryReadRaw(dir, out var afterDelete));
			CollectionAssert.AreEqual(original, afterDelete, "DeleteIcon should only clear the System bit and keep Hidden + creation time");
		}
		finally
		{
			DeleteTempDirectory(dir);
		}
	}

	[TestMethod]
	public void merge_new_file_uses_hidden_and_archive_without_readonly()
	{
		Assert.IsTrue(LinuxDosAttributes.TryMerge(
			existing: null,
			setBits: LinuxDosAttributes.Archive | LinuxDosAttributes.Hidden,
			clearBits: LinuxDosAttributes.ReadOnly,
			out var merged));

		Assert.IsNotNull(merged);
		CollectionAssert.AreEqual(Encoding.ASCII.GetBytes("0x22\0"), merged);
	}

	[TestMethod]
	public void merge_legacy_hex_keeps_unrelated_bits_and_clears_requested_ones()
	{
		// Old Libation wrote the string without a NUL terminator; Samba itself writes it with one.
		Assert.IsTrue(LinuxDosAttributes.TryMerge(Encoding.ASCII.GetBytes("0x22"), setBits: 0, clearBits: LinuxDosAttributes.ReadOnly, out var merged));
		CollectionAssert.AreEqual(Encoding.ASCII.GetBytes("0x22\0"), merged);

		Assert.IsTrue(LinuxDosAttributes.TryMerge(Encoding.ASCII.GetBytes("0x2\0"), setBits: LinuxDosAttributes.System, clearBits: 0, out merged));
		CollectionAssert.AreEqual(Encoding.ASCII.GetBytes("0x6\0"), merged);

		// Clearing the last remaining attribute removes the xattr instead of leaving a meaningless 0x0.
		Assert.IsTrue(LinuxDosAttributes.TryMerge(Encoding.ASCII.GetBytes("0x2\0"), setBits: 0, clearBits: LinuxDosAttributes.Hidden, out merged));
		Assert.IsNull(merged);
	}

	[TestMethod]
	public void merge_samba_v5_blob_preserves_hidden_attributes_and_creation_time()
	{
		var original = BuildSambaV5Blob(attrib: LinuxDosAttributes.Hidden, validFlags: 0x11, createTime: 0x01DB_4A00_1122_3344);

		Assert.IsTrue(LinuxDosAttributes.TryMerge(original, setBits: LinuxDosAttributes.System, clearBits: 0, out var merged));
		Assert.IsNotNull(merged);
		Assert.AreEqual(original.Length, merged.Length);
		Assert.AreEqual((uint)(LinuxDosAttributes.Hidden | LinuxDosAttributes.System), BinaryPrimitives.ReadUInt32LittleEndian(merged.AsSpan(12, 4)));
		CollectionAssert.AreEqual(original.AsSpan(16, 8).ToArray(), merged.AsSpan(16, 8).ToArray());
		CollectionAssert.AreEqual(original.AsSpan(0, 12).ToArray(), merged.AsSpan(0, 12).ToArray());

		Assert.IsTrue(LinuxDosAttributes.TryMerge(merged, setBits: 0, clearBits: LinuxDosAttributes.System, out var cleared));
		CollectionAssert.AreEqual(original, cleared);
	}

	[TestMethod]
	public void merge_samba_v1_blob_updates_only_the_attrib_field()
	{
		// Sample xattr_DOSATTRIB@xattr_DosInfo(1) from Samba's NDR ABI (librpc/ABI/xattr.ndrabi):
		// attrib_hex "0x5040302", version 1, attrib 0x05040302, followed by ea_size/size/times.
		var original = new byte[]
		{
			0x30, 0x78, 0x35, 0x30, 0x34, 0x30, 0x33, 0x30, 0x32, 0x00,
			0x01, 0x00,
			0x01, 0x00, 0x00, 0x00,
			0x02, 0x03, 0x04, 0x05,
			0x03, 0x04, 0x05, 0x06,
			0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0a, 0x0b,
			0x05, 0x06, 0x07, 0x08, 0x09, 0x0a, 0x0b, 0x0c,
			0x06, 0x07, 0x08, 0x09, 0x0a, 0x0b, 0x0c, 0x0d,
			0x07, 0x08, 0x09, 0x0a, 0x0b, 0x0c, 0x0d, 0x0e,
		};

		Assert.IsTrue(LinuxDosAttributes.TryMerge(original, setBits: LinuxDosAttributes.System, clearBits: 0, out var merged));

		var expected = (byte[])original.Clone();
		expected[8] = (byte)'6'; // "0x5040306": 0x05040302 | System(0x4)
		expected[16] = 0x06;
		CollectionAssert.AreEqual(expected, merged);
	}

	[TestMethod]
	public void merge_leaves_unknown_dosattrib_version_untouched()
	{
		var unknown = new byte[] { 0x00, 0x00, 0x06, 0x00, 0x06, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };

		Assert.IsFalse(LinuxDosAttributes.TryMerge(unknown, setBits: LinuxDosAttributes.System, clearBits: 0, out var merged));
		Assert.IsNull(merged);
	}

	private static void AssertSetIconFails(string dir)
	{
		try
		{
			FolderIcon.SetIcon(dir, MakeIcon(), "Music");
			Assert.Fail("SetIcon should have failed when desktop.ini is a directory");
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	private static int GetDosAttributes(string path)
	{
		Assert.IsTrue(LinuxDosAttributes.TryGetAttributes(path, out var attributes), $"Expected user.DOSATTRIB on {path}");
		return attributes;
	}

	private static bool UserXAttrsAvailable(string dir)
	{
		if (!OperatingSystem.IsLinux())
			return false;

		var probe = Path.Combine(dir, $".xattr-probe-{Guid.NewGuid():N}");
		File.WriteAllText(probe, "");
		try
		{
			LinuxDosAttributes.TryMerge(probe, setBits: LinuxDosAttributes.Hidden, clearBits: 0);
			return LinuxDosAttributes.TryReadRaw(probe, out var raw) && raw is not null;
		}
		finally
		{
			File.Delete(probe);
		}
	}

	/// <summary>
	/// Samba's current xattr_DOSATTRIB blob (version 5) with an empty compat string: a NUL string,
	/// uint16 version 5, the NDR union discriminator (also 5), valid_flags, attrib and an NTTIME create time.
	/// Layout cross-checked against librpc/ABI/xattr.ndrabi.
	/// </summary>
	private static byte[] BuildSambaV5Blob(int attrib, uint validFlags, ulong createTime)
	{
		var blob = new byte[24];
		blob[0] = 0; // empty attrib_hex NUL + padding
		BinaryPrimitives.WriteUInt16LittleEndian(blob.AsSpan(2, 2), 5);
		BinaryPrimitives.WriteUInt16LittleEndian(blob.AsSpan(4, 2), 5);
		BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(8, 4), validFlags);
		BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(12, 4), (uint)attrib);
		BinaryPrimitives.WriteUInt64LittleEndian(blob.AsSpan(16, 8), createTime);
		return blob;
	}

	private static byte[] MakeIcon(SKColor? color = null)
	{
		using var bitmap = new SKBitmap(64, 64);
		using (var canvas = new SKCanvas(bitmap))
			canvas.Clear(color ?? SKColors.Red);
		return bitmap.ToIcon();
	}

	private static string NewTempDirectory()
	{
		var dir = Path.Combine(Path.GetTempPath(), $"LibationFolderIconTests-{Guid.NewGuid():N}");
		Directory.CreateDirectory(dir);
		return dir;
	}

	private static void DeleteTempDirectory(string dir)
	{
		try
		{
			FolderIcon.DeleteIcon(dir);
			Directory.Delete(dir, recursive: true);
		}
		catch
		{
			// Best-effort cleanup of test temp directories.
		}
	}
}