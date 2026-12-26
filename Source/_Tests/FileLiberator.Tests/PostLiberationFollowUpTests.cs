using DataLayer;
using LibationFileManager;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace FileLiberator.Tests;

/// <summary>
/// The post-processing script must run after liberation and before Audiobookshelf upload, and a
/// failing script must not prevent the upload callback from running.
/// </summary>
[TestClass]
[DoNotParallelize]
public class PostLiberationFollowUpTests
{
	private string tempLibationFiles = string.Empty;
	private string booksDir = string.Empty;
	private string scriptsDir = string.Empty;

	[TestInitialize]
	public void Initialize()
	{
		tempLibationFiles = Path.Combine(Path.GetTempPath(), $"libation-follow-up-tests-{Guid.NewGuid():N}");
		booksDir = Path.Combine(tempLibationFiles, "Books");
		scriptsDir = Directory.CreateDirectory(Path.Combine(tempLibationFiles, "scripts")).FullName;
		Directory.CreateDirectory(booksDir);

		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, tempLibationFiles);
		var config = Configuration.CreateMockInstance();
		config.Books = booksDir;
		AudibleUtilities.AudibleApiStorage.EnsureAccountsSettingsFileExists();
		AudibleFileStorage.Audio.Refresh();
	}

	[TestCleanup]
	public void Cleanup()
	{
		Configuration.RestoreSingletonInstance();
		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, null);

		try { Directory.Delete(tempLibationFiles, recursive: true); }
		catch (IOException) { }
	}

	[TestMethod]
	public async Task Script_runs_before_the_upload_callback()
	{
		var libraryBook = LiberatedBook("Script Then Upload");
		WriteBookFiles(libraryBook);
		var orderFile = Path.Combine(scriptsDir, "order.txt");
		Configuration.Instance.PostProcessingScript = WriteOrderScript(orderFile, "script");

		var order = new List<string>();
		await PostLiberationFollowUp.RunScriptThenUploadAsync(
			libraryBook,
			Configuration.Instance,
			() =>
			{
				order.AddRange(File.Exists(orderFile) ? File.ReadAllLines(orderFile) : []);
				order.Add("upload");
				return Task.CompletedTask;
			});

		CollectionAssert.AreEqual(new[] { "script", "upload" }, order);
		Assert.AreEqual(LiberatedStatus.Liberated, libraryBook.Book.UserDefinedItem.BookStatus);
	}

	[TestMethod]
	public async Task Failing_script_still_runs_the_upload_callback_and_leaves_status_unchanged()
	{
		var libraryBook = LiberatedBook("Failing Script Then Upload");
		WriteBookFiles(libraryBook);
		Configuration.Instance.PostProcessingScript = WriteExitScript(2);

		var uploaded = false;
		await PostLiberationFollowUp.RunScriptThenUploadAsync(
			libraryBook,
			Configuration.Instance,
			() =>
			{
				uploaded = true;
				return Task.CompletedTask;
			});

		Assert.IsTrue(uploaded);
		Assert.AreEqual(LiberatedStatus.Liberated, libraryBook.Book.UserDefinedItem.BookStatus);
	}

	private static LibraryBook LiberatedBook(string title)
		=> MockLibraryBook.CreateBook(title: title, subtitle: "", bookStatus: LiberatedStatus.Liberated);

	private void WriteBookFiles(LibraryBook libraryBook)
	{
		var bookDir = AudibleFileStorage.Audio.GetDestinationDirectory(libraryBook, Configuration.Instance);
		Directory.CreateDirectory(bookDir);
		File.WriteAllText(Path.Combine(bookDir, $"book [{libraryBook.Book.AudibleProductId}].m4b"), "audio");
	}

	private string WriteOrderScript(string outputFile, string line)
	{
		if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
		{
			var path = Path.Combine(scriptsDir, "order.cmd");
			File.WriteAllText(path, $"@echo off\r\necho {line}> \"{outputFile}\"\r\n");
			return path;
		}

		var script = Path.Combine(scriptsDir, "order.sh");
		File.WriteAllText(script, $"#!/bin/sh\nprintf '%s\\n' '{line}' > \"{outputFile}\"\n");
		MakeExecutable(script);
		return script;
	}

	private string WriteExitScript(int exitCode)
	{
		if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
		{
			var path = Path.Combine(scriptsDir, "fail.cmd");
			File.WriteAllText(path, $"@echo off\r\nexit /b {exitCode}\r\n");
			return path;
		}

		var script = Path.Combine(scriptsDir, "fail.sh");
		File.WriteAllText(script, $"#!/bin/sh\nexit {exitCode}\n");
		MakeExecutable(script);
		return script;
	}

	private static void MakeExecutable(string path)
	{
		if (OperatingSystem.IsWindows())
			return;

		File.SetUnixFileMode(path,
			UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
			UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
			UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
	}
}
