using ApplicationServices;
using DataLayer;
using FileManager;
using LibationFileManager;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FileLiberator;

/// <summary>
/// Runs the optional user script configured in <see cref="Configuration.PostProcessingScript"/>
/// after a book has finished downloading. Failures are logged and never thrown, so a bad script
/// cannot change liberation status or stop the download queue.
/// </summary>
public static class PostProcessingScriptRunner
{
	public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(5);

	public const string BookDirVariable = "LIBATION_BOOK_DIR";
	public const string AudioFileVariable = "LIBATION_AUDIO_FILE";
	public const string MetadataFileVariable = "LIBATION_METADATA_FILE";
	public const string AsinVariable = "LIBATION_ASIN";
	public const string TitleVariable = "LIBATION_TITLE";

	/// <summary>
	/// Runs the configured script for <paramref name="libraryBook"/> when the book is liberated and a
	/// script path is set. Always completes without throwing.
	/// </summary>
	public static Task TryRunAsync(LibraryBook libraryBook, Configuration configuration, TimeSpan? timeout = null)
		=> TryRunAsync(libraryBook, configuration, timeout ?? DefaultTimeout, CancellationToken.None);

	internal static async Task TryRunAsync(LibraryBook libraryBook, Configuration configuration, TimeSpan timeout, CancellationToken cancellationToken)
	{
		try
		{
			var scriptPath = configuration.PostProcessingScript?.Trim().Trim('"');
			if (string.IsNullOrWhiteSpace(scriptPath))
				return;

			if (libraryBook.Book.UserDefinedItem.BookStatus != LiberatedStatus.Liberated)
			{
				Serilog.Log.Logger.Debug(
					"Skipping post-processing script for {Book}: book is not liberated.",
					libraryBook.LogFriendly());
				return;
			}

			if (!File.Exists(scriptPath))
			{
				Serilog.Log.Logger.Warning(
					"Post-processing script was not found: {ScriptPath}. Liberation of {Book} is unchanged.",
					scriptPath,
					libraryBook.LogFriendly());
				return;
			}

			var context = ResolveBookContext(libraryBook, configuration);
			await RunScriptAsync(scriptPath, context, libraryBook, timeout, cancellationToken);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Error(
				ex,
				"Post-processing script failed for {Book}. Liberation status is unchanged.",
				libraryBook.LogFriendly());
		}
	}

	internal static BookScriptContext ResolveBookContext(LibraryBook libraryBook, Configuration configuration)
	{
		string bookDir;
		try
		{
			// Newly liberated files are already in FilePathCache (OnFileCreated) and in the book's
			// destination folder. DownloadDecryptBook also refreshes the Books listing after moving
			// audio into place. A full Refresh() here would rescan the entire library once per book.
			var destinationDir = AudibleFileStorage.Audio.GetDestinationDirectory(libraryBook, configuration);
			var audioPaths = CollectAudioPaths(libraryBook.Book.AudibleProductId, destinationDir);

			bookDir = audioPaths.Count > 0
				? Path.GetDirectoryName(audioPaths[0]) ?? destinationDir
				: destinationDir;

			var audioFile = audioPaths.FirstOrDefault() ?? FindFirstAudioFile(bookDir) ?? "";
			var metadataFile = FindMetadataFile(bookDir) ?? "";

			return new BookScriptContext(
				bookDir,
				audioFile,
				metadataFile,
				libraryBook.Book.AudibleProductId,
				libraryBook.Book.TitleWithSubtitle);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Warning(
				ex,
				"Could not resolve output files for post-processing of {Book}. The script will still run with the best available paths.",
				libraryBook.LogFriendly());

			try
			{
				bookDir = AudibleFileStorage.Audio.GetDestinationDirectory(libraryBook, configuration);
			}
			catch
			{
				bookDir = configuration.Books?.PathWithoutPrefix ?? "";
			}

			return new BookScriptContext(
				bookDir,
				FindFirstAudioFile(bookDir) ?? "",
				FindMetadataFile(bookDir) ?? "",
				libraryBook.Book.AudibleProductId,
				libraryBook.Book.TitleWithSubtitle);
		}
	}

	private static async Task RunScriptAsync(
		string scriptPath,
		BookScriptContext context,
		LibraryBook libraryBook,
		TimeSpan timeout,
		CancellationToken cancellationToken)
	{
		var startInfo = CreateStartInfo(scriptPath, context);
		Serilog.Log.Logger.Information(
			"Running post-processing script {ScriptPath} for {Book} in {BookDir}",
			scriptPath,
			libraryBook.LogFriendly(),
			context.BookDir);

		using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };

		try
		{
			if (!process.Start())
			{
				Serilog.Log.Logger.Error(
					"Post-processing script failed to start: {ScriptPath}. Liberation of {Book} is unchanged.",
					scriptPath,
					libraryBook.LogFriendly());
				return;
			}
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Error(
				ex,
				"Post-processing script failed to start: {ScriptPath}. Liberation of {Book} is unchanged.",
				scriptPath,
				libraryBook.LogFriendly());
			return;
		}

		var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
		var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

		using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeoutCts.CancelAfter(timeout);

		try
		{
			await process.WaitForExitAsync(timeoutCts.Token);
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			TryKill(process);
			try { await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)); }
			catch { }
			await DrainOutputAsync(stdoutTask, stderrTask, libraryBook);
			Serilog.Log.Logger.Error(
				"Post-processing script timed out after {Timeout} for {Book}: {ScriptPath}. Liberation status is unchanged.",
				timeout,
				libraryBook.LogFriendly(),
				scriptPath);
			return;
		}
		catch (OperationCanceledException)
		{
			TryKill(process);
			throw;
		}

		var stdout = await SafeReadAsync(stdoutTask);
		var stderr = await SafeReadAsync(stderrTask);
		LogOutput(stdout, stderr, libraryBook);

		if (process.ExitCode == 0)
		{
			Serilog.Log.Logger.Information(
				"Post-processing script finished successfully for {Book}",
				libraryBook.LogFriendly());
		}
		else
		{
			Serilog.Log.Logger.Warning(
				"Post-processing script exited with code {ExitCode} for {Book}: {ScriptPath}. Liberation status is unchanged.",
				process.ExitCode,
				libraryBook.LogFriendly(),
				scriptPath);
		}
	}

	internal static ProcessStartInfo CreateStartInfo(string scriptPath, BookScriptContext context)
		=> CreateStartInfo(scriptPath, context, OperatingSystem.IsWindows());

	internal static ProcessStartInfo CreateStartInfo(string scriptPath, BookScriptContext context, bool isWindows)
	{
		var startInfo = new ProcessStartInfo
		{
			UseShellExecute = false,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			CreateNoWindow = true,
			WorkingDirectory = Directory.Exists(context.BookDir)
				? context.BookDir
				: Path.GetDirectoryName(Path.GetFullPath(scriptPath)) ?? Environment.CurrentDirectory
		};

		ConfigureExecutable(startInfo, scriptPath, isWindows);
		startInfo.ArgumentList.Add(context.BookDir);

		startInfo.Environment[BookDirVariable] = context.BookDir ?? "";
		startInfo.Environment[AudioFileVariable] = context.AudioFile ?? "";
		startInfo.Environment[MetadataFileVariable] = context.MetadataFile ?? "";
		startInfo.Environment[AsinVariable] = context.Asin ?? "";
		startInfo.Environment[TitleVariable] = context.Title ?? "";

		return startInfo;
	}

	internal static void ConfigureExecutable(ProcessStartInfo startInfo, string scriptPath, bool isWindows)
	{
		var extension = Path.GetExtension(scriptPath);

		if (isWindows)
		{
			if (extension.Equals(".bat", StringComparison.OrdinalIgnoreCase)
				|| extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase))
			{
				startInfo.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
				startInfo.ArgumentList.Add("/d");
				startInfo.ArgumentList.Add("/c");
				startInfo.ArgumentList.Add(scriptPath);
				return;
			}

			if (extension.Equals(".ps1", StringComparison.OrdinalIgnoreCase))
			{
				startInfo.FileName = "powershell.exe";
				startInfo.ArgumentList.Add("-NoProfile");
				startInfo.ArgumentList.Add("-NonInteractive");
				startInfo.ArgumentList.Add("-ExecutionPolicy");
				startInfo.ArgumentList.Add("Bypass");
				startInfo.ArgumentList.Add("-File");
				startInfo.ArgumentList.Add(scriptPath);
				return;
			}

			if (extension.Equals(".py", StringComparison.OrdinalIgnoreCase))
			{
				ConfigureWindowsPython(startInfo, scriptPath);
				return;
			}

			startInfo.FileName = scriptPath;
			return;
		}

		if (IsUnixExecutable(scriptPath))
		{
			startInfo.FileName = scriptPath;
			return;
		}

		if (TryGetShebangInterpreter(scriptPath, out var interpreter, out var interpreterArgs))
		{
			startInfo.FileName = interpreter;
			foreach (var arg in interpreterArgs)
				startInfo.ArgumentList.Add(arg);
			startInfo.ArgumentList.Add(scriptPath);
			return;
		}

		if (extension.Equals(".sh", StringComparison.OrdinalIgnoreCase))
		{
			startInfo.FileName = "/bin/sh";
			startInfo.ArgumentList.Add(scriptPath);
			return;
		}

		if (extension.Equals(".py", StringComparison.OrdinalIgnoreCase))
		{
			startInfo.FileName = ResolveUnixPython();
			startInfo.ArgumentList.Add(scriptPath);
			return;
		}

		startInfo.FileName = scriptPath;
	}

	/// <summary>
	/// Windows Python installers register the <c>py</c> launcher. Prefer <c>py -3</c>, then
	/// <c>python</c> / <c>python3</c> on PATH. Names are left unresolved when nothing is found so
	/// process start fails and is logged instead of throwing here.
	/// </summary>
	internal static void ConfigureWindowsPython(ProcessStartInfo startInfo, string scriptPath)
	{
		if (FindExecutableOnPath("py") is string pyLauncher)
		{
			startInfo.FileName = pyLauncher;
			startInfo.ArgumentList.Add("-3");
			startInfo.ArgumentList.Add(scriptPath);
			return;
		}

		if (FindExecutableOnPath("python") is string python)
		{
			startInfo.FileName = python;
			startInfo.ArgumentList.Add(scriptPath);
			return;
		}

		if (FindExecutableOnPath("python3") is string python3)
		{
			startInfo.FileName = python3;
			startInfo.ArgumentList.Add(scriptPath);
			return;
		}

		startInfo.FileName = "py";
		startInfo.ArgumentList.Add("-3");
		startInfo.ArgumentList.Add(scriptPath);
	}

	internal static string ResolveUnixPython()
		=> FindExecutableOnPath("python3")
		?? FindExecutableOnPath("python")
		?? "python3";

	internal static string? FindExecutableOnPath(string commandName)
	{
		if (string.IsNullOrWhiteSpace(commandName))
			return null;

		if (Path.IsPathRooted(commandName))
			return File.Exists(commandName) ? commandName : null;

		var pathEnv = Environment.GetEnvironmentVariable("PATH");
		if (string.IsNullOrWhiteSpace(pathEnv))
			return null;

		var extensions = GetPathExtensions(commandName);
		foreach (var directory in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			foreach (var extension in extensions)
			{
				var candidate = Path.Combine(directory, commandName + extension);
				if (File.Exists(candidate))
					return candidate;
			}
		}

		return null;
	}

	private static string[] GetPathExtensions(string commandName)
	{
		if (!OperatingSystem.IsWindows() || Path.HasExtension(commandName))
			return [""];

		var pathExt = Environment.GetEnvironmentVariable("PATHEXT");
		if (string.IsNullOrWhiteSpace(pathExt))
			return [".exe", ".cmd", ".bat", ".com"];

		return pathExt
			.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			.Select(ext => ext.StartsWith('.') ? ext : "." + ext)
			.Prepend("")
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.ToArray();
	}

	private static bool IsUnixExecutable(string path)
	{
		if (OperatingSystem.IsWindows())
			return false;

		try
		{
			var mode = File.GetUnixFileMode(path);
			return mode.HasFlag(UnixFileMode.UserExecute)
				|| mode.HasFlag(UnixFileMode.GroupExecute)
				|| mode.HasFlag(UnixFileMode.OtherExecute);
		}
		catch
		{
			return false;
		}
	}

	private static bool TryGetShebangInterpreter(string scriptPath, out string interpreter, out string[] interpreterArgs)
	{
		interpreter = "";
		interpreterArgs = [];

		try
		{
			using var reader = new StreamReader(scriptPath);
			var firstLine = reader.ReadLine();
			if (firstLine is null || !firstLine.StartsWith("#!", StringComparison.Ordinal))
				return false;

			var command = firstLine[2..].Trim();
			if (string.IsNullOrWhiteSpace(command))
				return false;

			var parts = SplitCommandLine(command);
			if (parts.Count == 0)
				return false;

			interpreter = parts[0];
			interpreterArgs = parts.Skip(1).ToArray();
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static List<string> SplitCommandLine(string command)
	{
		return command
			.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			.ToList();
	}

	/// <summary>
	/// Finds this book's audio without rescanning the whole library. FilePathCache is updated as
	/// each liberated file is written; GetPaths also consults that cache and the existing Books
	/// listing; the destination folder scan covers files that landed on disk this run even if
	/// those caches have not caught up yet.
	/// </summary>
	private static List<string> CollectAudioPaths(string productId, string destinationDir)
	{
		var audioPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		foreach (var cached in FilePathCache.GetFiles(productId))
		{
			if (cached.fileType == FileType.Audio && File.Exists(cached.path))
				audioPaths.Add(cached.path);
		}

		foreach (var path in AudibleFileStorage.Audio.GetPaths(productId))
		{
			if (File.Exists(path))
				audioPaths.Add(path);
		}

		var destinationAudio = EnumerateAudioFiles(destinationDir).ToList();
		var matchingDestinationAudio = destinationAudio
			.Where(p => Path.GetFileName(p).Contains(productId, StringComparison.OrdinalIgnoreCase))
			.ToList();
		foreach (var path in matchingDestinationAudio.Count > 0 ? matchingDestinationAudio : destinationAudio)
			audioPaths.Add(path);

		return audioPaths
			.OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
			.ToList();
	}

	private static string? FindFirstAudioFile(string bookDir)
		=> EnumerateAudioFiles(bookDir).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault();

	private static IEnumerable<string> EnumerateAudioFiles(string bookDir)
	{
		if (string.IsNullOrWhiteSpace(bookDir) || !Directory.Exists(bookDir))
			return [];

		return Directory.EnumerateFiles(bookDir, "*.*", SearchOption.TopDirectoryOnly)
			.Where(p => FileTypes.GetFileTypeFromPath(p) == FileType.Audio);
	}

	private static string? FindMetadataFile(string bookDir)
	{
		if (string.IsNullOrWhiteSpace(bookDir) || !Directory.Exists(bookDir))
			return null;

		return Directory.EnumerateFiles(bookDir, "*.metadata.json", SearchOption.TopDirectoryOnly)
			.OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
			.FirstOrDefault();
	}

	private static void TryKill(Process process)
	{
		try
		{
			if (!process.HasExited)
				process.Kill(entireProcessTree: true);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Debug(ex, "Could not kill timed-out post-processing script process");
		}
	}

	private static async Task DrainOutputAsync(Task<string> stdoutTask, Task<string> stderrTask, LibraryBook libraryBook)
	{
		var stdout = await SafeReadAsync(stdoutTask);
		var stderr = await SafeReadAsync(stderrTask);
		LogOutput(stdout, stderr, libraryBook);
	}

	private static async Task<string> SafeReadAsync(Task<string> readTask)
	{
		try
		{
			return await readTask.WaitAsync(TimeSpan.FromSeconds(5));
		}
		catch
		{
			return "";
		}
	}

	private static void LogOutput(string stdout, string stderr, LibraryBook libraryBook)
	{
		if (!string.IsNullOrWhiteSpace(stdout))
			Serilog.Log.Logger.Information("Post-processing script stdout for {Book}:{NewLine}{Output}", libraryBook.LogFriendly(), Environment.NewLine, stdout.TrimEnd());

		if (!string.IsNullOrWhiteSpace(stderr))
			Serilog.Log.Logger.Warning("Post-processing script stderr for {Book}:{NewLine}{Output}", libraryBook.LogFriendly(), Environment.NewLine, stderr.TrimEnd());
	}

	internal sealed record BookScriptContext(string BookDir, string AudioFile, string MetadataFile, string Asin, string Title);
}
