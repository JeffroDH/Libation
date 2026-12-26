using System;
using System.IO;

namespace LibationFileManager;

public partial class Configuration
{
	/// <summary>Environment variable Flatpak sets for every app it launches.</summary>
	public const string FLATPAK_ID_ENV = "FLATPAK_ID";

	/// <summary>Marker file Flatpak mounts at the root of every sandbox.</summary>
	public const string FLATPAK_INFO_FILE = "/.flatpak-info";

	/// <summary>Per-user runtime directory on Linux; the desktop document portal mounts shared documents under its <c>doc</c> subfolder.</summary>
	public const string XDG_RUNTIME_DIR_ENV = "XDG_RUNTIME_DIR";

	/// <summary>
	/// Flatpak runs every app inside a sandbox. It keeps <c>$HOME</c> at the user's real home path, but mounts a
	/// private tmpfs over it that exposes only the directories the manifest shares (plus <c>~/.var/app/&lt;app-id&gt;</c>).
	/// <c>/tmp</c> is a private tmpfs as well, while <c>/var/tmp</c> is <c>~/.var/app/&lt;app-id&gt;/cache/tmp</c>, which is on
	/// disk and survives exit. Flatpak announces the sandbox with the <c>FLATPAK_ID</c> environment variable and the
	/// <c>/.flatpak-info</c> file; check both so the detection also works when the app is started through a wrapper.
	/// </summary>
	internal static bool IsFlatpakSandbox(Func<string, string?>? getEnv = null, Func<string, bool>? fileExists = null)
	{
		getEnv ??= Environment.GetEnvironmentVariable;
		if (!string.IsNullOrEmpty(getEnv(FLATPAK_ID_ENV)))
			return true;

		fileExists ??= File.Exists;
		try
		{
			return fileExists(FLATPAK_INFO_FILE);
		}
		catch
		{
			return false;
		}
	}

	/// <summary>
	/// XDG cache directory: <c>$XDG_CACHE_HOME</c>, or <c>~/.cache</c> when that is unset. Under Flatpak both point
	/// inside <c>~/.var/app/&lt;app-id&gt;/cache</c>, which is writable, on disk and survives updates.
	/// </summary>
	internal static string GetXdgCacheHome(Func<string, string?>? getEnv = null, string? userHome = null)
	{
		getEnv ??= Environment.GetEnvironmentVariable;
		var cacheHome = getEnv("XDG_CACHE_HOME");
		if (!string.IsNullOrWhiteSpace(cacheHome) && Path.IsPathRooted(cacheHome))
			return cacheHome;

		userHome ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		return Path.Combine(userHome, ".cache");
	}

	/// <summary>Libation's per-user cache directory on Linux.</summary>
	public static string LocalCacheAppData => Path.GetFullPath(Path.Combine(GetXdgCacheHome(), "Libation"));

	/// <summary>
	/// The host directories the Flatpak manifest keeps for the sandbox: the user's music and documents folders
	/// (the manifest maps xdg-music and xdg-documents, so they only exist when the host configured those XDG user
	/// dirs), <c>~/Libation</c> and the app's own <c>~/.var/app/&lt;app-id&gt;</c> tree. Everything else under <c>$HOME</c>
	/// is a tmpfs inside the sandbox and is thrown away when Libation exits.
	/// </summary>
	internal static IReadOnlyList<string> GetFlatpakSharedDirectories(Func<Environment.SpecialFolder, string>? getFolder = null, string? userHome = null, string? appId = null)
	{
		getFolder ??= Environment.GetFolderPath;
		userHome ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		appId ??= Environment.GetEnvironmentVariable(FLATPAK_ID_ENV);

		var directories = new List<string>();
		void add(string? directory)
		{
			if (!string.IsNullOrWhiteSpace(directory) && Path.IsPathRooted(directory))
				directories.Add(Path.GetFullPath(directory));
		}

		add(getFolder(Environment.SpecialFolder.MyMusic));
		add(getFolder(Environment.SpecialFolder.MyDocuments));
		if (!string.IsNullOrWhiteSpace(userHome))
		{
			add(Path.Combine(userHome, "Libation"));
			add(string.IsNullOrWhiteSpace(appId)
				? Path.Combine(userHome, ".var", "app")
				: Path.Combine(userHome, ".var", "app", appId));
		}
		return directories;
	}

	/// <summary>True when <paramref name="path"/> is one of <paramref name="directories"/> or inside one of them.</summary>
	internal static bool IsPathInDirectories(string? path, IEnumerable<string> directories)
	{
		if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
			return false;

		string fullPath;
		try
		{
			fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
		}
		catch
		{
			return false;
		}

		foreach (var directory in directories)
		{
			var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
			if (fullPath.Equals(root, StringComparison.Ordinal))
				return true;

			var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
			if (fullPath.StartsWith(prefix, StringComparison.Ordinal))
				return true;
		}
		return false;
	}

	/// <summary>
	/// Paths exposed to the sandbox by the desktop document portal: <c>$XDG_RUNTIME_DIR/doc/&lt;document-id&gt;/...</c>,
	/// or <c>/run/flatpak/doc/&lt;document-id&gt;/...</c> since xdg-desktop-portal 1.22.2. Both are the same folder.
	/// They point at real host files and stay valid across sandbox restarts, so they are just as persistent as the
	/// shared directories even though they live outside them.
	/// </summary>
	internal static IReadOnlyList<string> GetFlatpakPortalDirectories(Func<string, string?>? getEnv = null)
	{
		getEnv ??= Environment.GetEnvironmentVariable;
		var directories = new List<string> { Path.GetFullPath("/run/flatpak/doc") };
		var runtimeDir = getEnv(XDG_RUNTIME_DIR_ENV);
		if (!string.IsNullOrWhiteSpace(runtimeDir) && Path.IsPathRooted(runtimeDir))
			directories.Add(Path.GetFullPath(Path.Combine(runtimeDir, "doc")));
		return directories;
	}

	/// <summary>
	/// Whether <paramref name="path"/> was opened up to the Flatpak sandbox by the document portal. A file picked in a save
	/// dialog can then only be written under the name that was picked.
	/// </summary>
	public static bool IsFlatpakPortalPath(string? path)
		=> IsRunningUnderFlatpak && IsPathInDirectories(path, GetFlatpakPortalDirectories());

	/// <summary>
	/// Whether <paramref name="path"/> is on a mount that is kept, according to <c>/proc/self/mountinfo</c>. Flatpak mounts
	/// every shared host folder on top of its tmpfs, so this covers folders shared with <c>flatpak override</c> or Flatseal,
	/// however they were named there.
	/// </summary>
	internal static bool IsOnPersistentMount(string? path, IEnumerable<string> mountInfoLines)
	{
		var longestMountPoint = 0;
		var fileSystemType = "";
		foreach (var line in mountInfoLines)
		{
			// 36 35 98:0 /root /mount/point rw,noatime master:1 - ext4 /dev/sda1 rw
			var halves = line.Split(" - ", 2);
			var mount = halves[0].Split(' ');
			if (halves.Length != 2 || mount.Length < 5)
				continue;

			var mountPoint = mount[4].Replace(@"\040", " ").Replace(@"\011", "\t").Replace(@"\012", "\n").Replace(@"\134", @"\");
			// A later mount on the same folder hides the earlier one.
			if (mountPoint.Length >= longestMountPoint && IsPathInDirectories(path, [mountPoint]))
			{
				longestMountPoint = mountPoint.Length;
				fileSystemType = halves[1].Split(' ')[0];
			}
		}
		return fileSystemType is not ("" or "tmpfs" or "ramfs" or "devtmpfs");
	}

	private static bool IsOnPersistentMount(string? path)
	{
		if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
			return false;

		// Whoever uses the folder next reports that. Following its links could block forever.
		if (FileManager.DirectoryCreator.IsNotResponding(path))
			return true;

		try
		{
			return IsOnPersistentMount(ResolveLinks(path), File.ReadAllLines("/proc/self/mountinfo"));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
		{
			return false;
		}
	}

	/// <summary>Follow links in every part of a path. On Fedora Atomic, for example, /home is a link to /var/home.</summary>
	private static string ResolveLinks(string path)
	{
		var resolved = "/";
		foreach (var name in Path.GetFullPath(path).Split('/', StringSplitOptions.RemoveEmptyEntries))
		{
			resolved = Path.Combine(resolved, name);
			// Directory.Exists is false for links that point at each other, so this ends.
			if (Directory.Exists(resolved) && Directory.ResolveLinkTarget(resolved, returnFinalTarget: true) is { } target)
				resolved = ResolveLinks(target.FullName);
		}
		return resolved;
	}

	/// <summary>
	/// Every directory under which files survive the Flatpak sandbox: the shared directories plus the desktop
	/// document portal.
	/// </summary>
	internal static IReadOnlyList<string> GetFlatpakPersistentDirectories(Func<Environment.SpecialFolder, string>? getFolder = null, string? userHome = null, string? appId = null, Func<string, string?>? getEnv = null)
	{
		var directories = new List<string>(GetFlatpakSharedDirectories(getFolder, userHome, appId));
		directories.AddRange(GetFlatpakPortalDirectories(getEnv));
		return directories;
	}

	/// <summary>
	/// Whether files written to <paramref name="path"/> are kept after Libation exits. Outside Flatpak every path
	/// is persistent; inside Flatpak anything outside the shared directories and the desktop document portal lives
	/// on the sandbox tmpfs.
	/// </summary>
	internal static bool IsPathPersistentInFlatpak(string? path, bool isFlatpak, Func<Environment.SpecialFolder, string>? getFolder = null, string? userHome = null, Func<string, string?>? getEnv = null)
		=> !isFlatpak || IsPathInDirectories(path, GetFlatpakPersistentDirectories(getFolder, userHome, getEnv: getEnv));

	/// <summary>
	/// Whether files written to <paramref name="path"/> are kept after Libation exits. Outside Flatpak every path
	/// is persistent; inside Flatpak anything outside the shared directories lives on the sandbox tmpfs.
	/// </summary>
	public static bool IsPathPersistentUnderFlatpak(string? path)
		=> IsPathPersistentInFlatpak(path, IsRunningUnderFlatpak)
		|| IsOnPersistentMount(path);

	/// <summary>
	/// Whether a known-directory preset points somewhere Flatpak actually keeps. The music and documents presets
	/// come from the host XDG user dirs, which the manifest only maps when the host has them configured.
	/// </summary>
	internal static bool IsFlatpakKnownDirectoryAvailable(KnownDirectories directory, Func<Environment.SpecialFolder, string>? getFolder = null)
	{
		getFolder ??= Environment.GetFolderPath;
		return directory switch
		{
			KnownDirectories.MyMusic => !string.IsNullOrWhiteSpace(getFolder(Environment.SpecialFolder.MyMusic)),
			KnownDirectories.MyDocs => !string.IsNullOrWhiteSpace(getFolder(Environment.SpecialFolder.MyDocuments)),
			_ => true,
		};
	}
}
