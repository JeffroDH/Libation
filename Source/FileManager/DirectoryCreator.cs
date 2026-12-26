using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FileManager;

/// <summary>
/// Creates and checks directories without waiting forever on a file system that has stopped answering, such as a dead
/// network mount or a macOS folder whose permission request is never shown (issue #2322). Those calls neither return
/// nor throw, and nothing can cancel them.
/// </summary>
public static class DirectoryCreator
{
	/// <summary>How long a folder gets to answer. Enough for a sleeping disk to spin up.</summary>
	public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

	/// <summary>A folder that answered this recently is used without asking again.</summary>
	private static readonly TimeSpan AnswerIsValidFor = TimeSpan.FromSeconds(1);

	private sealed class Attempt(string folder)
	{
		private readonly long startedAt = Stopwatch.GetTimestamp();

		/// <summary>The folder it is waiting for. Everything inside is assumed not to answer either.</summary>
		public string Folder { get; set; } = folder;
		public required Task<string> Task { get; init; }

		/// <summary>
		/// Waits until <paramref name="timeout"/> after it started. False if there still is no answer. Also true as soon as it turns out
		/// that <paramref name="path"/> isn't in the folder that doesn't answer.
		/// </summary>
		public bool IsDoneWith(string path, TimeSpan timeout)
		{
			while (!Task.IsCompleted)
			{
				lock (locker)
				{
					if (!IsSameOrInside(path, Folder))
						return true;
				}
				var remaining = timeout - Stopwatch.GetElapsedTime(startedAt);
				if (remaining <= TimeSpan.Zero)
					return false;
				// In short steps, because Folder can change
				System.Threading.Tasks.Task.WaitAny([Task], Math.Min(50, (int)remaining.TotalMilliseconds + 1));
			}
			return true;
		}
	}

	private static readonly Lock locker = new();
	private static readonly List<Attempt> pending = [];
	/// <summary>When the folders that were passed to <see cref="Create(string)"/> last answered.</summary>
	private static readonly Dictionary<string, long> lastAnswers = [];

	/// <summary>
	/// Same as <see cref="Directory.CreateDirectory(string)"/>, but it also tries to read the folder, and throws
	/// <see cref="TimeoutException"/> when the folder doesn't answer within <see cref="DefaultTimeout"/>. Until it does
	/// answer, later calls throw without waiting again.
	/// </summary>
	/// <returns>The full path of the directory</returns>
	public static string Create(string path)
		=> Create(path, DefaultTimeout, p => Directory.CreateDirectory(p).FullName);

	internal static string Create(string path, TimeSpan timeout, Func<string, string> create)
	{
		while (true)
		{
			Attempt? attempt;
			var isMine = false;
			lock (locker)
			{
				attempt = FindPending(path);
				if (attempt is null && !AnsweredRecently(path))
				{
					isMine = true;
					attempt = Start(path, _ =>
					{
						var fullPath = create(path);
						// Creating a folder that already exists can succeed while listing it blocks. Failing to read is
						// still an answer. Callers that need a readable folder check that themselves.
						FileUtility.CanEnumerate(fullPath);
						return fullPath;
					}, remember: true);
				}
			}

			if (attempt is null)
				return create(path);
			if (!attempt.IsDoneWith(path, timeout))
				throw new TimeoutException($"The folder is not responding: {path}");
			if (isMine)
				return attempt.Task.GetAwaiter().GetResult();
		}
	}

	/// <summary>
	/// True when <paramref name="path"/> can't be reached because it, or a folder it is in, doesn't answer. Any access to
	/// it could block forever. Waits up to <paramref name="timeout"/>, or <see cref="DefaultTimeout"/>, to find out, but
	/// only once per folder.
	/// </summary>
	public static bool IsNotResponding(string path, TimeSpan? timeout = null)
		=> IsNotResponding(path, timeout ?? DefaultTimeout, p => FileUtility.CanEnumerate(p), p => Directory.Exists(p));

	internal static bool IsNotResponding(string path, TimeSpan timeout, Action<string> read, Action<string> find)
	{
		if (string.IsNullOrWhiteSpace(path))
			return false;

		while (true)
		{
			Attempt? attempt;
			var isMine = false;
			lock (locker)
			{
				attempt = FindPending(path);
				if (attempt is null)
				{
					var folder = lastAnswers.Keys.Where(f => IsSameOrInside(path, f)).MaxBy(f => f.Length);
					if (folder is not null && AnsweredRecently(folder))
						return false;

					isMine = true;
					attempt = folder is not null
						? Start(folder, _ => { read(folder); return folder; }, remember: true)
						: Start(path, waitingFor => { FindEachFolder(path, find, waitingFor); return path; }, remember: false);
				}
			}

			if (!attempt.IsDoneWith(path, timeout))
				return true;
			if (isMine)
				return false;
		}
	}

	/// <summary>Goes down to <paramref name="path"/> from the root, to learn which folder is the one that doesn't answer.</summary>
	private static void FindEachFolder(string path, Action<string> find, Action<string> waitingFor)
	{
		var folders = new Stack<string>();
		for (var folder = path; !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
			folders.Push(folder);

		foreach (var folder in folders)
		{
			waitingFor(folder);
			find(folder);
		}
	}

	private static Attempt Start(string path, Func<Action<string>, string> access, bool remember)
	{
		Attempt attempt = null!;
		attempt = new Attempt(path)
		{
			// Its own thread, so that a busy thread pool can't be mistaken for a folder that doesn't answer.
			Task = Task.Factory.StartNew(() =>
			{
				try
				{
					return access(folder => { lock (locker) attempt.Folder = folder; });
				}
				finally
				{
					// Failing is an answer too
					lock (locker)
					{
						pending.Remove(attempt);
						if (remember)
							lastAnswers[path] = Stopwatch.GetTimestamp();
					}
				}
			}, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)
		};
		pending.Add(attempt);
		return attempt;
	}

	private static Attempt? FindPending(string path) => pending.Find(a => IsSameOrInside(path, a.Folder));

	private static bool AnsweredRecently(string path)
		=> lastAnswers.TryGetValue(path, out var answeredAt) && Stopwatch.GetElapsedTime(answeredAt) < AnswerIsValidFor;

	internal static bool IsSameOrInside(string path, string directory)
	{
		static string normalize(string p)
		{
			p = ((LongPath)p).PathWithoutPrefix;
			if (LongPath.IsWindows && p.StartsWith(@"UNC\"))
				p = @"\\" + p[4..];
			var fullPath = Path.GetFullPath(p);
			return Path.EndsInDirectorySeparator(fullPath) ? fullPath : fullPath + Path.DirectorySeparatorChar;
		}
		return normalize(path).StartsWith(normalize(directory), LongPath.IsLinux ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>Completes when a folder that didn't respond has answered. Never fails.</summary>
	public static Task WhenAnswered(string path)
	{
		lock (locker)
			return FindPending(path) is { } attempt ? Task.WhenAny(attempt.Task) : Task.CompletedTask;
	}
}
