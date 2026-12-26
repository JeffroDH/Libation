using DataLayer;
using LibationFileManager;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace FileLiberator.Tests;

/// <summary>
/// The post-processing script is optional and must never change liberation status. These tests
/// drive <see cref="PostProcessingScriptRunner"/> against real files and a real process.
/// </summary>
[TestClass]
[DoNotParallelize]
public class PostProcessingScriptRunnerTests
{
	private string tempLibationFiles = string.Empty;
	private string booksDir = string.Empty;
	private string scriptsDir = string.Empty;

	[TestInitialize]
	public void Initialize()
	{
		tempLibationFiles = Path.Combine(Path.GetTempPath(), $"libation-post-process-tests-{Guid.NewGuid():N}");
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
	public async Task Empty_script_setting_does_nothing()
	{
		var libraryBook = LiberatedBook("Empty Setting");
		var marker = Path.Combine(scriptsDir, "should-not-exist.txt");
		Configuration.Instance.PostProcessingScript = "   ";

		await PostProcessingScriptRunner.TryRunAsync(libraryBook, Configuration.Instance);

		Assert.IsFalse(File.Exists(marker));
		Assert.AreEqual(LiberatedStatus.Liberated, libraryBook.Book.UserDefinedItem.BookStatus);
	}

	[TestMethod]
	public async Task Null_script_setting_does_nothing()
	{
		var libraryBook = LiberatedBook("Null Setting");
		Configuration.Instance.PostProcessingScript = null;

		await PostProcessingScriptRunner.TryRunAsync(libraryBook, Configuration.Instance);

		Assert.AreEqual(LiberatedStatus.Liberated, libraryBook.Book.UserDefinedItem.BookStatus);
	}

	[TestMethod]
	public async Task Configured_script_receives_book_directory_and_environment()
	{
		var libraryBook = LiberatedBook("Script Context");
		var bookDir = WriteBookFiles(libraryBook, writeMetadata: true);
		var outputFile = Path.Combine(scriptsDir, "context.txt");
		var script = WriteDumpScript(outputFile);
		Configuration.Instance.PostProcessingScript = script;

		await PostProcessingScriptRunner.TryRunAsync(libraryBook, Configuration.Instance);

		Assert.IsTrue(File.Exists(outputFile), "the configured script did not run");
		var output = File.ReadAllText(outputFile);
		StringAssert.Contains(output, $"ARG={bookDir}");
		StringAssert.Contains(output, $"LIBATION_BOOK_DIR={bookDir}");
		StringAssert.Contains(output, $"LIBATION_ASIN={libraryBook.Book.AudibleProductId}");
		StringAssert.Contains(output, $"LIBATION_TITLE={libraryBook.Book.TitleWithSubtitle}");
		StringAssert.Contains(output, "LIBATION_AUDIO_FILE=");
		StringAssert.Contains(output, ".m4b");
		StringAssert.Contains(output, "LIBATION_METADATA_FILE=");
		StringAssert.Contains(output, ".metadata.json");
		Assert.AreEqual(LiberatedStatus.Liberated, libraryBook.Book.UserDefinedItem.BookStatus);
	}

	[TestMethod]
	public async Task Missing_metadata_file_is_passed_as_empty()
	{
		var libraryBook = LiberatedBook("No Metadata");
		WriteBookFiles(libraryBook, writeMetadata: false);
		var outputFile = Path.Combine(scriptsDir, "no-metadata.txt");
		Configuration.Instance.PostProcessingScript = WriteDumpScript(outputFile);

		await PostProcessingScriptRunner.TryRunAsync(libraryBook, Configuration.Instance);

		var output = File.ReadAllText(outputFile).Replace("\r\n", "\n");
		StringAssert.Contains(output, "LIBATION_METADATA_FILE=\n");
	}

	[TestMethod]
	public async Task Missing_script_does_not_throw_or_change_status()
	{
		var libraryBook = LiberatedBook("Missing Script");
		Configuration.Instance.PostProcessingScript = Path.Combine(scriptsDir, "does-not-exist.sh");

		await PostProcessingScriptRunner.TryRunAsync(libraryBook, Configuration.Instance);

		Assert.AreEqual(LiberatedStatus.Liberated, libraryBook.Book.UserDefinedItem.BookStatus);
	}

	[TestMethod]
	public async Task Nonzero_exit_does_not_throw_or_change_status()
	{
		var libraryBook = LiberatedBook("Failing Script");
		WriteBookFiles(libraryBook, writeMetadata: false);
		Configuration.Instance.PostProcessingScript = WriteExitScript(2);

		await PostProcessingScriptRunner.TryRunAsync(libraryBook, Configuration.Instance);

		Assert.AreEqual(LiberatedStatus.Liberated, libraryBook.Book.UserDefinedItem.BookStatus);
	}

	[TestMethod]
	public async Task Timeout_does_not_throw_or_change_status()
	{
		var libraryBook = LiberatedBook("Slow Script");
		WriteBookFiles(libraryBook, writeMetadata: false);
		Configuration.Instance.PostProcessingScript = WriteSleepScript();

		await PostProcessingScriptRunner.TryRunAsync(libraryBook, Configuration.Instance, TimeSpan.FromSeconds(1));

		Assert.AreEqual(LiberatedStatus.Liberated, libraryBook.Book.UserDefinedItem.BookStatus);
	}

	[TestMethod]
	public async Task Unix_py_without_shebang_or_executable_bit_runs_with_python()
	{
		if (OperatingSystem.IsWindows())
		{
			Assert.Inconclusive("This test covers the Unix python3 fallback.");
			return;
		}

		var libraryBook = LiberatedBook("Python Fallback");
		var bookDir = WriteBookFiles(libraryBook, writeMetadata: false);
		var outputFile = Path.Combine(scriptsDir, "python-fallback.txt");
		var script = Path.Combine(scriptsDir, "fallback.py");
		File.WriteAllText(script,
			"import pathlib, sys\n" +
			"pathlib.Path(r'''" + outputFile + "''').write_text('ARG=' + sys.argv[1] + '\\n', encoding='utf-8')\n");
		ClearUnixExecutableBit(script);
		Configuration.Instance.PostProcessingScript = script;

		await PostProcessingScriptRunner.TryRunAsync(libraryBook, Configuration.Instance);

		Assert.IsTrue(File.Exists(outputFile), "the .py fallback did not run");
		StringAssert.Contains(File.ReadAllText(outputFile), $"ARG={bookDir}");
		Assert.AreEqual(LiberatedStatus.Liberated, libraryBook.Book.UserDefinedItem.BookStatus);
	}

	[TestMethod]
	public void Unix_py_shebang_takes_precedence_over_python_fallback()
	{
		if (OperatingSystem.IsWindows())
		{
			Assert.Inconclusive("This test covers Unix shebang handling.");
			return;
		}

		var script = Path.Combine(scriptsDir, "venv.py");
		File.WriteAllText(script, "#!/path/to/venv/bin/python3\nprint('ok')\n");
		ClearUnixExecutableBit(script);

		var startInfo = PostProcessingScriptRunner.CreateStartInfo(
			script,
			new PostProcessingScriptRunner.BookScriptContext("/books/Example", "/books/Example/book.m4b", "", "B00TEST", "Example"),
			isWindows: false);

		Assert.AreEqual("/path/to/venv/bin/python3", startInfo.FileName);
		Assert.AreEqual(script, startInfo.ArgumentList[0]);
		Assert.AreEqual("/books/Example", startInfo.ArgumentList[1]);
	}

	[TestMethod]
	public void Unix_py_without_shebang_uses_python3_in_start_info()
	{
		if (OperatingSystem.IsWindows())
		{
			Assert.Inconclusive("This test covers the Unix python3 fallback.");
			return;
		}

		var script = Path.Combine(scriptsDir, "noshebang.py");
		File.WriteAllText(script, "print('ok')\n");
		ClearUnixExecutableBit(script);

		var startInfo = PostProcessingScriptRunner.CreateStartInfo(
			script,
			new PostProcessingScriptRunner.BookScriptContext("/books/Example", "", "", "B00TEST", "Example"),
			isWindows: false);

		var python = Path.GetFileName(startInfo.FileName);
		Assert.IsTrue(python is "python3" or "python", $"unexpected interpreter '{startInfo.FileName}'");
		Assert.AreEqual(script, startInfo.ArgumentList[0]);
		Assert.AreEqual("/books/Example", startInfo.ArgumentList[1]);
	}

	[TestMethod]
	public void Windows_py_start_info_invokes_python_with_script_and_book_dir()
	{
		var script = Path.Combine(scriptsDir, "windows-hook.py");
		File.WriteAllText(script, "print('ok')\n");

		var startInfo = PostProcessingScriptRunner.CreateStartInfo(
			script,
			new PostProcessingScriptRunner.BookScriptContext(@"C:\Books\Example", @"C:\Books\Example\book.m4b", "", "B00TEST", "Example"),
			isWindows: true);

		Assert.IsFalse(startInfo.UseShellExecute);
		var interpreter = Path.GetFileNameWithoutExtension(startInfo.FileName);
		Assert.IsTrue(
			interpreter.Equals("py", StringComparison.OrdinalIgnoreCase)
			|| interpreter.Equals("python", StringComparison.OrdinalIgnoreCase)
			|| interpreter.Equals("python3", StringComparison.OrdinalIgnoreCase),
			$"unexpected Windows Python launcher '{startInfo.FileName}'");

		if (interpreter.Equals("py", StringComparison.OrdinalIgnoreCase))
		{
			Assert.AreEqual("-3", startInfo.ArgumentList[0]);
			Assert.AreEqual(script, startInfo.ArgumentList[1]);
			Assert.AreEqual(@"C:\Books\Example", startInfo.ArgumentList[2]);
		}
		else
		{
			Assert.AreEqual(script, startInfo.ArgumentList[0]);
			Assert.AreEqual(@"C:\Books\Example", startInfo.ArgumentList[1]);
		}
	}

	[TestMethod]
	public void ResolveBookContext_finds_newly_written_files_without_a_library_refresh()
	{
		var libraryBook = LiberatedBook("Fresh Files");
		var bookDir = WriteBookFiles(libraryBook, writeMetadata: true, refreshListing: false, cacheFiles: false);

		var context = PostProcessingScriptRunner.ResolveBookContext(libraryBook, Configuration.Instance);

		Assert.AreEqual(bookDir, context.BookDir);
		StringAssert.Contains(context.AudioFile, ".m4b");
		Assert.IsTrue(File.Exists(context.AudioFile), "audio file should resolve from the destination folder");
		StringAssert.Contains(context.MetadataFile, ".metadata.json");
		Assert.IsTrue(File.Exists(context.MetadataFile), "metadata file should resolve from the destination folder");
		Assert.AreEqual(libraryBook.Book.AudibleProductId, context.Asin);
	}

	[TestMethod]
	public void ResolveBookContext_finds_files_recorded_in_the_path_cache_without_a_library_refresh()
	{
		var libraryBook = LiberatedBook("Cached Files");
		var bookDir = WriteBookFiles(libraryBook, writeMetadata: true, refreshListing: false, cacheFiles: true);

		var context = PostProcessingScriptRunner.ResolveBookContext(libraryBook, Configuration.Instance);

		Assert.AreEqual(bookDir, context.BookDir);
		Assert.IsTrue(File.Exists(context.AudioFile));
		Assert.IsTrue(File.Exists(context.MetadataFile));
	}

	[TestMethod]
	public async Task Script_is_not_run_when_the_book_is_not_liberated()
	{
		var libraryBook = MockLibraryBook.CreateBook(title: "Not Liberated", subtitle: "", bookStatus: LiberatedStatus.NotLiberated);
		var outputFile = Path.Combine(scriptsDir, "not-liberated.txt");
		Configuration.Instance.PostProcessingScript = WriteDumpScript(outputFile);

		await PostProcessingScriptRunner.TryRunAsync(libraryBook, Configuration.Instance);

		Assert.IsFalse(File.Exists(outputFile));
		Assert.AreEqual(LiberatedStatus.NotLiberated, libraryBook.Book.UserDefinedItem.BookStatus);
	}

	private static LibraryBook LiberatedBook(string title)
		=> MockLibraryBook.CreateBook(title: title, subtitle: "", bookStatus: LiberatedStatus.Liberated);

	private string WriteBookFiles(LibraryBook libraryBook, bool writeMetadata, bool refreshListing = true, bool cacheFiles = false)
	{
		var bookDir = AudibleFileStorage.Audio.GetDestinationDirectory(libraryBook, Configuration.Instance);
		Directory.CreateDirectory(bookDir);
		var audioPath = Path.Combine(bookDir, $"book [{libraryBook.Book.AudibleProductId}].m4b");
		File.WriteAllText(audioPath, "audio");
		if (writeMetadata)
			File.WriteAllText(Path.Combine(bookDir, $"book [{libraryBook.Book.AudibleProductId}].metadata.json"), "{}");
		if (cacheFiles)
			FilePathCache.Insert(libraryBook.Book.AudibleProductId, audioPath);
		if (refreshListing)
			AudibleFileStorage.Audio.Refresh();
		return bookDir;
	}

	private string WriteDumpScript(string outputFile)
	{
		if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
		{
			var path = Path.Combine(scriptsDir, "dump.cmd");
			File.WriteAllText(path, $"""
				@echo off
				> "{outputFile}" (
				echo ARG=%~1
				echo LIBATION_BOOK_DIR=%LIBATION_BOOK_DIR%
				echo LIBATION_AUDIO_FILE=%LIBATION_AUDIO_FILE%
				echo LIBATION_METADATA_FILE=%LIBATION_METADATA_FILE%
				echo LIBATION_ASIN=%LIBATION_ASIN%
				echo LIBATION_TITLE=%LIBATION_TITLE%
				)
				""");
			return path;
		}

		var script = Path.Combine(scriptsDir, "dump.sh");
		File.WriteAllText(script,
			"#!/bin/sh\n" +
			"{\n" +
			"  printf 'ARG=%s\\n' \"$1\"\n" +
			"  printf 'LIBATION_BOOK_DIR=%s\\n' \"$LIBATION_BOOK_DIR\"\n" +
			"  printf 'LIBATION_AUDIO_FILE=%s\\n' \"$LIBATION_AUDIO_FILE\"\n" +
			"  printf 'LIBATION_METADATA_FILE=%s\\n' \"$LIBATION_METADATA_FILE\"\n" +
			"  printf 'LIBATION_ASIN=%s\\n' \"$LIBATION_ASIN\"\n" +
			"  printf 'LIBATION_TITLE=%s\\n' \"$LIBATION_TITLE\"\n" +
			"} > \"" + outputFile + "\"\n");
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

	private string WriteSleepScript()
	{
		if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
		{
			var path = Path.Combine(scriptsDir, "sleep.cmd");
			File.WriteAllText(path, "@echo off\r\nping -n 20 127.0.0.1 >nul\r\n");
			return path;
		}

		var script = Path.Combine(scriptsDir, "sleep.sh");
		File.WriteAllText(script, "#!/bin/sh\nsleep 20\n");
		MakeExecutable(script);
		return script;
	}

	private static void MakeExecutable(string path)
	{
		if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
			return;

		if (OperatingSystem.IsWindows())
			return;

		File.SetUnixFileMode(path,
			UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
			UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
			UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
	}

	private static void ClearUnixExecutableBit(string path)
	{
		if (OperatingSystem.IsWindows())
			return;

		File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
	}
}
