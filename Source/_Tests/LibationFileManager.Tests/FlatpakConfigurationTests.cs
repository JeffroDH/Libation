using LibationFileManager;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LibationFileManager.Tests;

[TestClass]
public class FlatpakConfigurationTests
{
	private const string AppId = "com.getlibation.Libation";

	[TestMethod]
	public void flatpak_is_detected_from_the_flatpak_id_environment_variable()
		=> Assert.IsTrue(Configuration.IsFlatpakSandbox(
			varName => varName == Configuration.FLATPAK_ID_ENV ? AppId : null,
			_ => false));

	[TestMethod]
	public void flatpak_is_detected_from_the_sandbox_marker_file()
		=> Assert.IsTrue(Configuration.IsFlatpakSandbox(
			_ => null,
			path => path == Configuration.FLATPAK_INFO_FILE));

	[TestMethod]
	public void flatpak_is_not_detected_outside_a_sandbox()
		=> Assert.IsFalse(Configuration.IsFlatpakSandbox(_ => null, _ => false));

	[TestMethod]
	public void empty_flatpak_id_does_not_count_as_flatpak()
		=> Assert.IsFalse(Configuration.IsFlatpakSandbox(
			varName => varName == Configuration.FLATPAK_ID_ENV ? "" : null,
			_ => false));

	[TestMethod]
	public void unreadable_marker_file_does_not_throw()
		=> Assert.IsFalse(Configuration.IsFlatpakSandbox(
			_ => null,
			_ => throw new IOException("Permission denied")));

	[TestMethod]
	public void all_known_directories_are_offered_outside_flatpak()
	{
		var all = Enum.GetValues<Configuration.KnownDirectories>();
		var expected = new List<Configuration.KnownDirectories>(all);
		expected.Remove(Configuration.KnownDirectories.None);

		var selectable = Configuration.SelectableKnownDirectories(all, isFlatpak: false);

		CollectionAssert.AreEqual(expected, selectable);
	}

	[TestMethod]
	public void app_dir_is_the_only_directory_hidden_under_flatpak()
	{
		// The application directory lives in the read-only Flatpak image (/app), so it can't hold
		// Libation Files or Books. Everything else is backed by a directory the Flatpak manifest
		// exposes to the host (~/Libation, xdg-music, xdg-documents) or by the app's own data dir.
		var selectable = Configuration.SelectableKnownDirectories(
		[
			Configuration.KnownDirectories.LibationFiles,
			Configuration.KnownDirectories.MyMusic,
			Configuration.KnownDirectories.MyDocs,
			Configuration.KnownDirectories.AppDir,
			Configuration.KnownDirectories.UserProfile
		], isFlatpak: true);

		CollectionAssert.AreEqual(new[]
		{
			Configuration.KnownDirectories.LibationFiles,
			Configuration.KnownDirectories.MyMusic,
			Configuration.KnownDirectories.MyDocs,
			Configuration.KnownDirectories.UserProfile
		}, selectable);
	}

	[TestMethod]
	public void selectable_directories_drops_none()
		=> CollectionAssert.AreEqual(
			new[] { Configuration.KnownDirectories.UserProfile },
			Configuration.SelectableKnownDirectories([Configuration.KnownDirectories.None, Configuration.KnownDirectories.UserProfile], isFlatpak: false));

	[TestMethod]
	public void xdg_cache_home_is_used_when_absolute()
		=> Assert.AreEqual("/var/cache/user",
			Configuration.GetXdgCacheHome(varName => varName == "XDG_CACHE_HOME" ? "/var/cache/user" : null, "/home/user"));

	[TestMethod]
	[DataRow(null)]
	[DataRow("")]
	[DataRow("relative/cache")]
	public void xdg_cache_home_falls_back_to_dot_cache(string? configuredCacheHome)
		=> Assert.AreEqual(Path.Combine("/home/user", ".cache"),
			Configuration.GetXdgCacheHome(varName => varName == "XDG_CACHE_HOME" ? configuredCacheHome : null, "/home/user"));

	private static readonly string FlatpakHome = Path.Combine(Path.GetTempPath(), "flatpak-home");

	private static string FlatpakFolder(Environment.SpecialFolder folder)
		=> folder switch
		{
			Environment.SpecialFolder.MyMusic => Path.Combine(FlatpakHome, "Music"),
			Environment.SpecialFolder.MyDocuments => Path.Combine(FlatpakHome, "Documents"),
			Environment.SpecialFolder.UserProfile => FlatpakHome,
			_ => "",
		};

	[TestMethod]
	public void flatpak_shared_directories_cover_the_mapped_folders_and_the_app_data_tree()
	{
		var dirs = Configuration.GetFlatpakSharedDirectories(FlatpakFolder, FlatpakHome, AppId);

		Assert.IsTrue(Configuration.IsPathInDirectories(Path.Combine(FlatpakHome, "Music", "Libation", "Books"), dirs));
		Assert.IsTrue(Configuration.IsPathInDirectories(Path.Combine(FlatpakHome, "Documents", "Libation", "Books"), dirs));
		Assert.IsTrue(Configuration.IsPathInDirectories(Path.Combine(FlatpakHome, "Libation", "Books"), dirs));
		Assert.IsTrue(Configuration.IsPathInDirectories(Path.Combine(FlatpakHome, ".var", "app", AppId, "data", "Libation"), dirs));
	}

	[TestMethod]
	public void a_books_path_outside_the_shared_directories_would_be_lost_under_flatpak()
	{
		var dirs = Configuration.GetFlatpakSharedDirectories(FlatpakFolder, FlatpakHome);

		Assert.IsFalse(Configuration.IsPathInDirectories(Path.Combine(FlatpakHome, "Audiobooks"), dirs));
		Assert.IsFalse(Configuration.IsPathInDirectories(Path.Combine(FlatpakHome, "MusicOther", "Books"), dirs));
		Assert.IsFalse(Configuration.IsPathInDirectories(Path.Combine(Path.GetTempPath(), "Libation", "Books"), dirs));
		Assert.IsFalse(Configuration.IsPathInDirectories("relative/Audiobooks", dirs));
		Assert.IsFalse(Configuration.IsPathPersistentInFlatpak(Path.Combine(FlatpakHome, "Audiobooks"), isFlatpak: true, FlatpakFolder, FlatpakHome));
		Assert.IsTrue(Configuration.IsPathPersistentInFlatpak(Path.Combine(FlatpakHome, "Libation", "Books"), isFlatpak: true, FlatpakFolder, FlatpakHome));
	}

	[TestMethod]
	public void music_and_documents_are_not_shared_when_the_host_has_no_xdg_user_dir()
	{
		var dirs = Configuration.GetFlatpakSharedDirectories(_ => "", FlatpakHome, AppId);

		CollectionAssert.AreEqual(new[]
		{
			Path.GetFullPath(Path.Combine(FlatpakHome, "Libation")),
			Path.GetFullPath(Path.Combine(FlatpakHome, ".var", "app", AppId))
		}, dirs.ToList());
		Assert.IsFalse(Configuration.IsPathInDirectories(Path.Combine(FlatpakHome, "Music", "Libation", "Books"), dirs));
	}

	[TestMethod]
	public void missing_xdg_music_dir_falls_back_to_libation_under_flatpak()
		=> Assert.AreEqual(FlatpakHome,
			Configuration.GetUserFolderPath("Libation", Environment.SpecialFolder.MyMusic, isFlatpak: true, _ => "", FlatpakHome));

	[TestMethod]
	public void configured_xdg_music_dir_is_used_under_flatpak()
		=> Assert.AreEqual(Path.Combine(FlatpakHome, "Music", "Libation"),
			Configuration.GetUserFolderPath("Libation", Environment.SpecialFolder.MyMusic, isFlatpak: true, FlatpakFolder, FlatpakHome));

	[TestMethod]
	public void outside_flatpak_an_empty_xdg_dir_is_left_as_before()
		=> Assert.AreEqual(Path.GetFullPath("Libation"),
			Configuration.GetUserFolderPath("Libation", Environment.SpecialFolder.MyMusic, isFlatpak: false, _ => "", FlatpakHome));

	[TestMethod]
	public void desktop_portal_documents_are_persistent_under_flatpak()
	{
		var runtimeDir = Path.Combine(Path.GetTempPath(), "run-user-1000");
		string? GetEnv(string name) => name == Configuration.XDG_RUNTIME_DIR_ENV ? runtimeDir : null;

		Assert.IsTrue(Configuration.IsPathPersistentInFlatpak(Path.Combine(runtimeDir, "doc", "abc123", "Audiobooks"), true, FlatpakFolder, FlatpakHome, GetEnv));
		Assert.IsTrue(Configuration.IsPathPersistentInFlatpak("/run/flatpak/doc/abc123/Audiobooks", true, FlatpakFolder, FlatpakHome, GetEnv));
		Assert.IsFalse(Configuration.IsPathPersistentInFlatpak(Path.Combine(runtimeDir, "docOther", "Audiobooks"), true, FlatpakFolder, FlatpakHome, GetEnv));
		Assert.IsFalse(Configuration.IsPathPersistentInFlatpak(Path.Combine(runtimeDir, "documents", "Audiobooks"), true, FlatpakFolder, FlatpakHome, GetEnv));
	}

	[TestMethod]
	[DataRow("/mnt/audiobooks/Author", true)]
	[DataRow("/mnt/my books/Author", true)]
	[DataRow("/home/user/Downloads/Books", true)]
	[DataRow("/mnt/other", false)]
	[DataRow("/mnt/audiobooks2", false)]
	[DataRow("/home/user/Audiobooks", false)]
	[DataRow("/mnt/audiobooks/ram/Author", false)]
	[DataRow("relative/Audiobooks", false)]
	public void folders_shared_with_the_sandbox_are_recognised_by_their_mount(string path, bool expected)
	{
		string[] mountInfo =
		[
			"600 500 0:60 /newroot / rw,nosuid,nodev,relatime - tmpfs tmpfs rw,uid=1000",
			"601 600 0:61 / /home/user rw,nosuid,nodev,relatime - tmpfs tmpfs rw,uid=1000",
			"602 601 259:2 /home/user/Downloads /home/user/Downloads rw,relatime master:1 - ext4 /dev/nvme0n1p2 rw",
			"603 600 0:70 / /mnt/audiobooks rw,relatime master:2 - nfs4 nas:/audiobooks rw",
			@"604 600 8:1 / /mnt/my\040books rw,relatime - btrfs /dev/sda1 rw",
			"605 603 0:71 / /mnt/audiobooks/ram rw - tmpfs tmpfs rw",
		];

		Assert.AreEqual(expected, Configuration.IsOnPersistentMount(path, mountInfo));
	}

	[TestMethod]
	[DataRow(null)]
	[DataRow("")]
	[DataRow("relative/runtime")]
	public void desktop_portal_paths_are_not_assumed_without_an_absolute_xdg_runtime_dir(string? runtimeDir)
	{
		var portalDoc = Path.Combine(Path.GetTempPath(), "run-user-1000", "doc", "abc123", "Audiobooks");

		Assert.IsFalse(Configuration.IsPathPersistentInFlatpak(portalDoc, true, FlatpakFolder, FlatpakHome, name => name == Configuration.XDG_RUNTIME_DIR_ENV ? runtimeDir : null));
	}

	[TestMethod]
	public void music_and_documents_presets_are_hidden_under_flatpak_without_xdg_dirs()
	{
		var selectable = Configuration.SelectableKnownDirectories(
		[
			Configuration.KnownDirectories.LibationFiles,
			Configuration.KnownDirectories.MyMusic,
			Configuration.KnownDirectories.MyDocs,
			Configuration.KnownDirectories.AppDir,
			Configuration.KnownDirectories.UserProfile
		], isFlatpak: true, isAvailable: directory => Configuration.IsFlatpakKnownDirectoryAvailable(directory, _ => ""));

		CollectionAssert.AreEqual(new[]
		{
			Configuration.KnownDirectories.LibationFiles,
			Configuration.KnownDirectories.UserProfile
		}, selectable);
	}
}
