using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;

namespace LibationFileManager;

public partial class Configuration
{
	public static string ProcessDirectory { get; } = Path.GetDirectoryName(Environment.ProcessPath)!;
	public static string AppDir_Relative => $@".{Path.DirectorySeparatorChar}{LibationFiles.LIBATION_FILES_KEY}";
	public static string AppDir_Absolute => Path.GetFullPath(Path.Combine(ProcessDirectory, LibationFiles.LIBATION_FILES_KEY));
	public static string MyDocs => GetUserFolderPath("Libation", Environment.SpecialFolder.MyDocuments, IsRunningUnderFlatpak, GetUserDirectory, UserProfile);
	public static string MyMusic => GetUserFolderPath("Libation", Environment.SpecialFolder.MyMusic, IsRunningUnderFlatpak, GetUserDirectory, UserProfile);

	/// <summary>
	/// The user's music or documents folder. Unless told not to, .NET checks that the folder exists, and on macOS that
	/// check can block forever (issue #2322). Only Flatpak needs it: an empty result there means the folder isn't mapped.
	/// </summary>
	private static string GetUserDirectory(Environment.SpecialFolder folder)
		=> Environment.GetFolderPath(folder, IsRunningUnderFlatpak ? Environment.SpecialFolderOption.None : Environment.SpecialFolderOption.DoNotVerify);

	/// <summary>
	/// &lt;SpecialFolder&gt;/Libation for the XDG user dirs. Inside Flatpak .NET returns an empty path when the host has
	/// not configured that XDG dir (the manifest then doesn't map it either), and combining "" with a folder name
	/// would produce a path relative to the current directory - a tmpfs folder in the sandbox that is lost on exit.
	/// Fall back to <paramref name="flatpakFallback"/> (Libation's ~/Libation, which the manifest always shares).
	/// </summary>
	internal static string GetUserFolderPath(string subFolder, Environment.SpecialFolder folder, bool isFlatpak, Func<Environment.SpecialFolder, string> getFolder, string flatpakFallback)
	{
		var directory = getFolder(folder);
		if (isFlatpak && string.IsNullOrWhiteSpace(directory))
			return flatpakFallback;

		return Path.GetFullPath(Path.Combine(directory, subFolder));
	}
	// Use a per-user subdir so we don't collide with -- or get blocked by -- another local
	// user's leftover dir on shared-/tmp systems (Linux). On Windows and macOS, GetTempPath
	// already returns a per-user location, so this is just a harmless extra path segment.
	public static string WinTemp => Path.GetFullPath(Path.Combine(LargeFileTempPath, $"Libation-{Environment.UserName}"));

	/// <summary>
	/// Temp root for files the size of an audiobook. On Linux, file-hierarchy(7) keeps /tmp for small files, because it
	/// is usually in RAM and may have a per-user quota, and says to use /var/tmp for larger ones.
	/// TMPDIR still wins, and a snap can't be assumed to have access to /var/tmp.
	/// Inside a Flatpak sandbox /tmp is a private tmpfs (and /var/tmp is the app's ~/.var/app/&lt;app-id&gt;/cache/tmp),
	/// so large downloads go to Libation's own cache directory instead: ~/.var/app/&lt;app-id&gt;/cache/Libation/tmp,
	/// which is on disk and survives restarts.
	/// </summary>
	private static string LargeFileTempPath
		=> IsRunningUnderFlatpak ? Path.Combine(LocalCacheAppData, "tmp")
		: IsLinux && !IsRunningUnderSnap && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TMPDIR")) && Directory.Exists("/var/tmp")
		? "/var/tmp"
		: Path.GetTempPath();
	public static string UserProfile => Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Libation"));
	public static string LocalAppData => Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Libation"));

	public enum KnownDirectories
	{
		None = 0,

		[Description("My Users folder")]
		UserProfile = 1,

		[Description("The same folder that Libation is running from")]
		AppDir = 2,

		[Description("System temporary folder")]
		WinTemp = 3,

		[Description("My Documents")]
		MyDocs = 4,

		[Description("Your settings folder (aka: Libation Files)")]
		LibationFiles = 5,

		[Description("User Application Data Folder")]
		ApplicationData = 6,

		[Description("My Music")]
		MyMusic = 7,
	}
	// use func calls so we always get the latest value of LibationFiles
	private static List<(KnownDirectories directory, Func<string?> getPathFunc)> directoryOptionsPaths { get; } = new()
	{
		(KnownDirectories.None, () => null),
		(KnownDirectories.ApplicationData, () => LocalAppData),
		(KnownDirectories.MyMusic, () => MyMusic),
		(KnownDirectories.UserProfile, () => UserProfile),
		(KnownDirectories.AppDir, () => AppDir_Relative),
		(KnownDirectories.WinTemp, () => WinTemp),
		(KnownDirectories.MyDocs, () => MyDocs),
			// this is important to not let very early calls try to accidentally load LibationFiles too early.
			// also, keep this at bottom of this list
			(KnownDirectories.LibationFiles, () => Instance!.LibationFiles.Location)
	};
	public static string? GetKnownDirectoryPath(KnownDirectories directory)
	{
		var dirFunc = directoryOptionsPaths.SingleOrDefault(dirFunc => dirFunc.directory == directory);
		return dirFunc == default ? null : dirFunc.getPathFunc();
	}
	/// <summary>
	/// The known-directory presets that make sense in this environment, in their original order.
	/// Under Flatpak the folder Libation runs from is inside the read-only application image (/app), so
	/// "the same folder that Libation is running from" can hold neither settings nor books and is left out.
	/// The music and documents presets are left out too when the host has no XDG user dir for them,
	/// because Flatpak doesn't map them into the sandbox then.
	/// </summary>
	public static List<KnownDirectories> SelectableKnownDirectories(IEnumerable<KnownDirectories> directories)
		=> SelectableKnownDirectories(directories, IsRunningUnderFlatpak, directory => IsFlatpakKnownDirectoryAvailable(directory));

	internal static List<KnownDirectories> SelectableKnownDirectories(IEnumerable<KnownDirectories> directories, bool isFlatpak, Func<KnownDirectories, bool>? isAvailable = null)
	{
		var selectable = new List<KnownDirectories>();
		foreach (var directory in directories)
		{
			if (directory == KnownDirectories.None)
				continue;
			if (isFlatpak && directory == KnownDirectories.AppDir)
				continue;
			if (isFlatpak && isAvailable is not null && !isAvailable(directory))
				continue;
			selectable.Add(directory);
		}
		return selectable;
	}

	public static KnownDirectories GetKnownDirectory(string directory)
	{
		// especially important so a very early call doesn't match null => LibationFiles
		if (string.IsNullOrWhiteSpace(directory))
			return KnownDirectories.None;

		// 'First' instead of 'Single' because LibationFiles could match other directories. eg: default value of LibationFiles == UserProfile.
		// since it's a list, order matters and non-LibationFiles will be returned first
		var dirFunc = directoryOptionsPaths.FirstOrDefault(dirFunc => dirFunc.getPathFunc() == directory);
		return dirFunc == default ? KnownDirectories.None : dirFunc.directory;
	}
}
