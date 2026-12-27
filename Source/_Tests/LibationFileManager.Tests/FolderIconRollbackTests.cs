using Microsoft.VisualStudio.TestTools.UnitTesting;
using NuGet.Versioning;
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace LibationFileManager.Tests;

/// <summary>
/// Regression tests for the folder icon failure path in <see cref="WindowsDirectory"/>. Previously a failed
/// attempt called the interop DeleteFolderIcon unconditionally, which deleted the user's own desktop.ini /
/// Icon.ico (and .hidden) even though they existed before Libation ran.
/// </summary>
[TestClass]
[DoNotParallelize]
public class FolderIconRollbackTests
{
	private const string PictureId = "LIBATIONTESTCOVER";

	private static string? _originalLibationFilesDir;
	private static string _libationFilesRoot = null!;

	private Configuration _config = null!;
	private string _directory = null!;
	private IInteropFunctions? _previousInterop;

	[ClassInitialize]
	public static void ClassInitialize(TestContext context)
	{
		_originalLibationFilesDir = Environment.GetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR);
		_libationFilesRoot = Path.Combine(Path.GetTempPath(), $"LibationFolderIconRollbackTests-{Guid.NewGuid():N}");
		Directory.CreateDirectory(_libationFilesRoot);
		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, _libationFilesRoot);

		// Pre-create empty cached images for both sizes so PictureStorage never tries to download a cover.
		var imagesDir = Path.Combine(_libationFilesRoot, "Images");
		Directory.CreateDirectory(imagesDir);
		File.WriteAllBytes(Path.Combine(imagesDir, $"{PictureId}{PictureSize._300x300}.jpg"), []);
		File.WriteAllBytes(Path.Combine(imagesDir, $"{PictureId}{PictureSize.Native}.jpg"), []);
	}

	[ClassCleanup]
	public static void ClassCleanup()
	{
		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, _originalLibationFilesDir);
		try
		{
			Directory.Delete(_libationFilesRoot, recursive: true);
		}
		catch
		{
			// Best-effort cleanup.
		}
	}

	[TestInitialize]
	public void Initialize()
	{
		_config = Configuration.CreateMockInstance();
		_config.UseCoverAsFolderIcon = true;

		_directory = Path.Combine(Path.GetTempPath(), $"LibationFolderIconRollbackTests-dir-{Guid.NewGuid():N}");
		Directory.CreateDirectory(_directory);

		_previousInterop = GetInjectedInterop();
	}

	[TestCleanup]
	public void Cleanup()
	{
		SetInjectedInterop(_previousInterop);
		Configuration.RestoreSingletonInstance();
		try
		{
			Directory.Delete(_directory, recursive: true);
		}
		catch
		{
			// Best-effort cleanup.
		}
	}

	[TestMethod]
	public void cover_unavailable_preserves_existing_user_icon_files()
	{
		var fake = new FakeInterop { DeleteFolderIconAction = DeleteAllIconFiles };
		SetInjectedInterop(fake);

		var desktopIniPath = Path.Combine(_directory, "desktop.ini");
		var iconPath = Path.Combine(_directory, "Icon.ico");
		var hiddenPath = Path.Combine(_directory, ".hidden");
		File.WriteAllText(desktopIniPath, "user desktop.ini");
		File.WriteAllBytes(iconPath, [9, 8, 7]);
		File.WriteAllText(hiddenPath, "user's GNOME Files marker");

		// Both cached images are empty, so no 300x300 or Native cover is ever usable.
		WindowsDirectory.SetCoverAsFolderIcon(PictureId, _directory, CancellationToken.None);

		Assert.AreEqual("user desktop.ini", File.ReadAllText(desktopIniPath));
		CollectionAssert.AreEqual(new byte[] { 9, 8, 7 }, File.ReadAllBytes(iconPath));
		Assert.AreEqual("user's GNOME Files marker", File.ReadAllText(hiddenPath));
		Assert.IsFalse(fake.DeleteFolderIconCalled, "Rollback must not call the destructive DeleteFolderIcon on existing user files");
	}

	[TestMethod]
	public void cover_unavailable_restores_existing_icon_files_modified_by_failed_set()
	{
		var fake = new FakeInterop
		{
			SetFolderIconAction = (_, dir) =>
			{
				File.WriteAllText(Path.Combine(dir, "desktop.ini"), "partial write");
				File.WriteAllBytes(Path.Combine(dir, "Icon.ico"), [1, 1]);
				throw new InvalidOperationException("simulated folder icon write failure");
			},
			DeleteFolderIconAction = DeleteAllIconFiles,
		};
		SetInjectedInterop(fake);

		var desktopIniPath = Path.Combine(_directory, "desktop.ini");
		var iconPath = Path.Combine(_directory, "Icon.ico");
		File.WriteAllText(desktopIniPath, "original desktop.ini");
		File.WriteAllBytes(iconPath, [9, 8, 7]);

		WindowsDirectory.SetCoverAsFolderIcon(PictureId, _directory, CancellationToken.None);

		Assert.AreEqual("original desktop.ini", File.ReadAllText(desktopIniPath));
		CollectionAssert.AreEqual(new byte[] { 9, 8, 7 }, File.ReadAllBytes(iconPath));
		Assert.IsFalse(fake.DeleteFolderIconCalled);
	}

	[TestMethod]
	public void cover_unavailable_removes_only_icon_files_created_by_this_attempt()
	{
		var fake = new FakeInterop
		{
			SetFolderIconAction = (_, dir) =>
			{
				File.WriteAllText(Path.Combine(dir, "desktop.ini"), "partial write");
				File.WriteAllBytes(Path.Combine(dir, "Icon.ico"), [1, 1]);
				throw new InvalidOperationException("simulated folder icon write failure");
			},
			DeleteFolderIconAction = DeleteAllIconFiles,
		};
		SetInjectedInterop(fake);

		var hiddenPath = Path.Combine(_directory, ".hidden");
		File.WriteAllText(hiddenPath, "user's GNOME Files marker");

		WindowsDirectory.SetCoverAsFolderIcon(PictureId, _directory, CancellationToken.None);

		Assert.IsFalse(File.Exists(Path.Combine(_directory, "desktop.ini")), "desktop.ini created by the failed attempt should be removed");
		Assert.IsFalse(File.Exists(Path.Combine(_directory, "Icon.ico")), "Icon.ico created by the failed attempt should be removed");
		Assert.AreEqual("user's GNOME Files marker", File.ReadAllText(hiddenPath));
		Assert.IsFalse(fake.DeleteFolderIconCalled);
	}

	private static void DeleteAllIconFiles(string directory)
	{
		// What the old rollback did via the OS interop DeleteFolderIcon.
		foreach (var name in new[] { "desktop.ini", "Icon.ico", ".hidden" })
		{
			var path = Path.Combine(directory, name);
			if (File.Exists(path))
				File.Delete(path);
		}
	}

	private static IInteropFunctions? GetInjectedInterop()
		=> (IInteropFunctions?)typeof(InteropFactory)
			.GetProperty("instance", BindingFlags.Static | BindingFlags.NonPublic)!
			.GetValue(null);

	private static void SetInjectedInterop(IInteropFunctions? interop)
		=> typeof(InteropFactory)
			.GetProperty("instance", BindingFlags.Static | BindingFlags.NonPublic)!
			.SetValue(null, interop);

	private sealed class FakeInterop : IInteropFunctions
	{
		public Action<byte[], string>? SetFolderIconAction { get; init; }
		public Action<string>? DeleteFolderIconAction { get; init; }
		public bool DeleteFolderIconCalled { get; private set; }

		public void SetFolderIcon(string image, string directory)
			=> SetFolderIcon([], directory);

		public void SetFolderIcon(byte[] imageJpegBytes, string directory)
		{
			if (SetFolderIconAction is null)
				throw new InvalidOperationException("SetFolderIcon should not have been called");
			SetFolderIconAction(imageJpegBytes, directory);
		}

		public void DeleteFolderIcon(string directory)
		{
			DeleteFolderIconCalled = true;
			DeleteFolderIconAction?.Invoke(directory);
		}

		public Process? RunAsRoot(string exe, string args) => null;
		public Task InstallUpgradeAsync(string upgradeBundle, NuGetVersion targetVersion) => Task.CompletedTask;
		public void TrySyncInstallMetadata() { }
		public bool CanUpgrade => false;
		public string ReleaseIdString => "test";
	}
}