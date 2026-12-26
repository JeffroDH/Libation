using System;
using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace LibationUiBase;

/// <summary>
/// Best-effort access to Samba's <c>user.DOSATTRIB</c> extended attribute, which stores the Windows
/// file attributes read by Samba when serving a share to Windows clients.
/// <para>
/// Samba 3.5+ stores an NDR-encoded <c>xattr_DOSATTRIB</c> blob that also carries the creation time;
/// older versions and hand-written tools use a plain hex string such as <c>"0x22"</c>. Both forms are
/// read and merged in place, so existing attributes (for example Hidden on a user's folder) and the
/// stored creation time are preserved instead of being overwritten.
/// </para>
/// <para>
/// This only works when Libation runs on the machine that hosts the Samba share, on a filesystem with
/// user extended attributes. SMB clients writing through an SMB mount are denied by the server.
/// Failures are logged at Debug level and ignored: the icon files themselves are still written.
/// </para>
/// </summary>
internal static class LinuxDosAttributes
{
	public const int ReadOnly = 0x01;
	public const int Hidden = 0x02;
	public const int System = 0x04;
	public const int Archive = 0x20;

	const string DosAttributesXattr = "user.DOSATTRIB";
	const int ErrnoNoData = 61; // ENODATA on Linux
	const int ErrnoRange = 34;
	const int MaxXattrBytes = 64 * 1024;
	const uint XattrDosInfoAttrib = 0x1;

	/// <summary>
	/// Reads the existing DOS attributes for <paramref name="path"/> (legacy hex string or Samba's
	/// NDR blob), sets <paramref name="setBits"/> and clears <paramref name="clearBits"/>, and writes the
	/// merged value back. Other attribute bits and any timestamp fields are left untouched.
	/// </summary>
	public static void TryMerge(string path, int setBits, int clearBits)
	{
		if (!OperatingSystem.IsLinux())
			return;

		try
		{
			if (!TryReadRawCore(path, out var existing, out var readErrno))
			{
				LogReadFailure(path, readErrno);
				return;
			}

			if (!TryMerge(existing, setBits, clearBits, out var merged))
			{
				Serilog.Log.Logger.Debug(
					"Folder icon: could not merge {XAttr} on {Path}; unsupported or malformed value. Leaving existing attributes unchanged.",
					DosAttributesXattr, path);
				return;
			}

			TryWrite(path, merged);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Debug(ex, "Folder icon: could not update {XAttr} on {Path}.", DosAttributesXattr, path);
		}
	}

	/// <summary>
	/// Reads the raw <c>user.DOSATTRIB</c> bytes for <paramref name="path"/>. Returns <c>true</c> with a
	/// <c>null</c> <paramref name="value"/> when the attribute does not exist; returns <c>false</c> when
	/// the attribute could not be read (for example the filesystem does not support user xattrs).
	/// </summary>
	internal static bool TryReadRaw(string path, out byte[]? value)
	{
		value = null;
		if (!OperatingSystem.IsLinux())
			return false;

		try
		{
			return TryReadRawCore(path, out value, out _);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Debug(ex, "Folder icon: could not read {XAttr} on {Path}.", DosAttributesXattr, path);
			return false;
		}
	}

	/// <summary>
	/// Restores <paramref name="path"/> to a previously captured raw <c>user.DOSATTRIB</c> value.
	/// A <c>null</c> value removes the attribute. Best effort; failures are logged at Debug level.
	/// </summary>
	internal static void TryRestoreRaw(string path, byte[]? value)
	{
		if (!OperatingSystem.IsLinux())
			return;

		try
		{
			TryWrite(path, value);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Debug(ex, "Folder icon: could not restore {XAttr} on {Path}.", DosAttributesXattr, path);
		}
	}

	/// <summary>
	/// Parses the effective DOS attribute bits from <paramref name="path"/>'s <c>user.DOSATTRIB</c>
	/// value. Returns <c>false</c> when the attribute is missing or not a recognized format.
	/// </summary>
	internal static bool TryGetAttributes(string path, out int attributes)
	{
		attributes = 0;
		if (!TryReadRaw(path, out var raw) || raw is null || raw.Length == 0)
			return false;

		if (!TryReadLayout(raw, out var layout))
			return false;

		uint attrib;
		if (!layout.IsVersioned)
		{
			if (!TryParseHex(layout.HexText, out attrib))
				return false;
		}
		else
		{
			attrib = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(layout.AttribOffset, 4));
		}

		attributes = unchecked((int)attrib);
		return true;
	}

	/// <summary>
	/// Merges DOS attribute bits into an existing <c>user.DOSATTRIB</c> value. Returns <c>false</c> when
	/// <paramref name="existing"/> is not a format this parser understands, so the caller can avoid
	/// overwriting data it would not preserve. <paramref name="merged"/> is <c>null</c> when the result
	/// should remove the attribute (legacy hex value that became <c>0x0</c>).
	/// </summary>
	internal static bool TryMerge(byte[]? existing, int setBits, int clearBits, out byte[]? merged)
	{
		merged = null;
		var set = unchecked((uint)setBits);
		var clear = unchecked((uint)clearBits);

		if (existing is null || existing.Length == 0)
		{
			merged = CreateLegacy(set & ~clear);
			return true;
		}

		if (!TryReadLayout(existing, out var layout))
			return false;

		if (!layout.IsVersioned)
		{
			if (!TryParseHex(layout.HexText, out var legacyAttributes))
				return false;

			merged = CreateLegacy((legacyAttributes | set) & ~clear);
			return true;
		}

		var copy = (byte[])existing.Clone();
		var current = BinaryPrimitives.ReadUInt32LittleEndian(existing.AsSpan(layout.AttribOffset, 4));
		var updated = (current | set) & ~clear;
		BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(layout.AttribOffset, 4), updated);

		if (layout.Version >= 3)
		{
			// xattr_DosInfo3+ stores the attributes in .attrib, but Samba derives attrib_hex from it
			// only when XATTR_DOSINFO_ATTRIB is set. Keep the bit set so later readers see the merged value.
			var validFlags = BinaryPrimitives.ReadUInt32LittleEndian(existing.AsSpan(layout.BaseOffset, 4));
			BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(layout.BaseOffset, 4), validFlags | XattrDosInfoAttrib);
		}

		// The leading compat hex string is ignored by Samba for versioned blobs (it reads .attrib), but
		// keep it in sync when the new text has the same byte length so the layout stays byte-identical.
		var newHex = FormatHexAttribute(updated);
		if (newHex.Length == layout.HexTextLength)
			Encoding.ASCII.GetBytes(newHex, 0, newHex.Length, copy, 0);

		merged = copy;
		return true;
	}

	static byte[]? CreateLegacy(uint attributes)
		=> attributes == 0
			? null
			: Encoding.ASCII.GetBytes(FormatHexAttribute(attributes) + "\0");

	static string FormatHexAttribute(uint attributes)
		=> $"0x{attributes:x}";

	static bool TryParseHex(string text, out uint attributes)
	{
		attributes = 0;
		if (text.Length < 3 || text[0] != '0' || (text[1] != 'x' && text[1] != 'X'))
			return false;

		return uint.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out attributes);
	}

	private struct DosAttribLayout
	{
		public string HexText;
		public int HexTextLength;
		public bool IsVersioned;
		public ushort Version;
		public int BaseOffset;
		public int AttribOffset;
	}

	static bool TryReadLayout(byte[] existing, out DosAttribLayout layout)
	{
		layout = default;
		if (existing.Length == 0)
			return false;

		var nul = Array.IndexOf(existing, (byte)0);
		var textLength = nul >= 0 ? nul : existing.Length;
		var hexText = Encoding.ASCII.GetString(existing, 0, textLength);
		var versionOffset = Align(textLength + 1, 2);

		if (nul < 0 || versionOffset + 2 > existing.Length)
		{
			// Legacy value: a plain "0x.." string, optionally NUL-terminated.
			layout = new DosAttribLayout { HexText = hexText, HexTextLength = textLength, IsVersioned = false };
			return true;
		}

		var version = BinaryPrimitives.ReadUInt16LittleEndian(existing.AsSpan(versionOffset, 2));
		if (version is < 1 or > 5)
			return false;

		// xattr_DOSATTRIB: after the compat string and version, the NDR union stores its discriminator
		// (the same uint16 version, aligned to 4) before the xattr_DosInfo* struct.
		var discriminatorOffset = versionOffset + 2;
		if (discriminatorOffset + 2 > existing.Length)
			return false;

		var discriminator = BinaryPrimitives.ReadUInt16LittleEndian(existing.AsSpan(discriminatorOffset, 2));
		if (discriminator != version)
			return false;

		var baseOffset = Align(discriminatorOffset + 2, 4);
		int attribOffset;
		int minimumLength;
		switch (version)
		{
			case 1:
				// xattr_DosInfo1: attrib, ea_size, size, alloc_size, create_time, change_time
				attribOffset = baseOffset;
				minimumLength = baseOffset + 40;
				break;
			case 2:
				// xattr_DosInfo2Old: flags, attrib, ea_size, size, alloc_size, create_time, change_time, write_time, name
				attribOffset = baseOffset + 4;
				minimumLength = baseOffset + 52;
				break;
			case 3:
				// xattr_DosInfo3: valid_flags, attrib, ea_size, size, alloc_size, create_time, change_time
				attribOffset = baseOffset + 4;
				minimumLength = baseOffset + 44;
				break;
			case 4:
				// xattr_DosInfo4: valid_flags, attrib, itime, create_time
				attribOffset = baseOffset + 4;
				minimumLength = baseOffset + 24;
				break;
			default:
				// xattr_DosInfo5: valid_flags, attrib, create_time
				attribOffset = baseOffset + 4;
				minimumLength = baseOffset + 16;
				break;
		}

		if (attribOffset + 4 > existing.Length || existing.Length < minimumLength)
			return false;

		layout = new DosAttribLayout
		{
			HexText = hexText,
			HexTextLength = textLength,
			IsVersioned = true,
			Version = version,
			BaseOffset = baseOffset,
			AttribOffset = attribOffset,
		};
		return true;
	}

	static int Align(int offset, int alignment)
		=> (offset + alignment - 1) & ~(alignment - 1);

	static bool TryReadRawCore(string path, out byte[]? value, out int errno)
	{
		value = null;
		errno = 0;

		var size = GetXAttr(path, DosAttributesXattr, null, 0);
		if (size < 0)
		{
			errno = Marshal.GetLastPInvokeError();
			if (errno == ErrnoNoData)
			{
				errno = 0;
				return true;
			}
			return false;
		}

		if (size == 0)
		{
			value = [];
			return true;
		}

		if (size > MaxXattrBytes)
		{
			errno = ErrnoRange;
			return false;
		}

		var buffer = new byte[(int)size];
		var read = GetXAttr(path, DosAttributesXattr, buffer, (nuint)buffer.Length);
		if (read < 0)
		{
			errno = Marshal.GetLastPInvokeError();
			if (errno == ErrnoNoData)
			{
				errno = 0;
				return true;
			}
			return false;
		}

		value = read == buffer.Length ? buffer : buffer[..(int)read];
		return true;
	}

	static void TryWrite(string path, byte[]? value)
	{
		if (value is null)
		{
			if (RemoveXAttr(path, DosAttributesXattr) != 0)
			{
				var errno = Marshal.GetLastPInvokeError();
				if (errno != ErrnoNoData)
					LogWriteFailure(path, errno, "remove");
			}
			return;
		}

		if (SetXAttr(path, DosAttributesXattr, value, (nuint)value.Length, 0) != 0)
			LogWriteFailure(path, Marshal.GetLastPInvokeError(), "set");
	}

	static void LogReadFailure(string path, int errno)
		=> Serilog.Log.Logger.Debug(
			"Folder icon: could not read {XAttr} on {Path} (errno {Errno}: {Message}). Leaving existing attributes unchanged.",
			DosAttributesXattr, path, errno, Marshal.GetPInvokeErrorMessage(errno));

	static void LogWriteFailure(string path, int errno, string operation)
		=> Serilog.Log.Logger.Debug(
			"Folder icon: could not {Operation} {XAttr} on {Path} (errno {Errno}: {Message}). Icon.ico/desktop.ini were written, but Windows Explorer may not show the folder icon unless Libation runs on the Samba server itself on a filesystem with user xattrs.",
			operation, DosAttributesXattr, path, errno, Marshal.GetPInvokeErrorMessage(errno));

	[DllImport("libc", EntryPoint = "setxattr", SetLastError = true)]
	private static extern int SetXAttr(
		[MarshalAs(UnmanagedType.LPUTF8Str)] string path,
		[MarshalAs(UnmanagedType.LPUTF8Str)] string name,
		byte[] value,
		nuint size,
		int flags);

	[DllImport("libc", EntryPoint = "getxattr", SetLastError = true)]
	private static extern nint GetXAttr(
		[MarshalAs(UnmanagedType.LPUTF8Str)] string path,
		[MarshalAs(UnmanagedType.LPUTF8Str)] string name,
		[Out] byte[]? value,
		nuint size);

	[DllImport("libc", EntryPoint = "removexattr", SetLastError = true)]
	private static extern int RemoveXAttr(
		[MarshalAs(UnmanagedType.LPUTF8Str)] string path,
		[MarshalAs(UnmanagedType.LPUTF8Str)] string name);
}