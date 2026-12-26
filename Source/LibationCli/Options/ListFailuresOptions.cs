using ApplicationServices;
using CommandLine;
using DataLayer;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace LibationCli;

[Verb("list-failures", HelpText = "List titles whose last download attempt failed, with the ASIN, title, failure, reason, and when each will be tried again.")]
internal class ListFailuresOptions : OptionsBase
{
	[Option('b', "bare", HelpText = "Print tab-separated values without table borders (ASIN, title, failure, reason, last failed, retry after, account).")]
	public bool Bare { get; set; }

	private const int MaxTableReasonLength = 80;

	protected override Task ProcessAsync()
	{
		FailureRow[] rows;
		try
		{
			var failures = DownloadAttemptFailureStore.GetAll();
			var titles = failures.Count == 0 ? [] : GetLibraryTitles();
			// Leave out titles that are deleted or in the Trash Bin. They are not downloaded, and liberate can't find them.
			rows = failures
				.Where(f => titles.ContainsKey((f.Account, f.AudibleProductId)))
				.OrderBy(f => f.RetryAfter)
				.ThenBy(f => f.AudibleProductId, StringComparer.OrdinalIgnoreCase)
				.ThenBy(f => f.Account, StringComparer.OrdinalIgnoreCase)
				.Select(f => new FailureRow(f, titles[(f.Account, f.AudibleProductId)]))
				.ToArray();
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Error(ex, "Failed to read recorded download failures");
			Console.Error.WriteLine($"Could not read download failures: {ex.Message}");
			Environment.ExitCode = (int)ExitCode.RunTimeError;
			return Task.CompletedTask;
		}

		if (rows.Length == 0)
		{
			// A script reading --bare should see no rows rather than a sentence it has to filter out.
			if (!Bare)
				Console.WriteLine("No failed downloads.");
			return Task.CompletedTask;
		}

		if (Bare)
		{
			foreach (var row in rows)
				Console.WriteLine(row.ToBareLine());
		}
		else
		{
			ColumnDef<FailureRow>[] columns =
			[
				new("ASIN", r => r.ASIN),
				new("Title", r => r.CleanTitle),
				new("Failure", r => r.FailureLabel),
				new("Reason", r => r.TableReason),
				new("Last failed", r => r.TableLastFailed),
				new("Retry after", r => r.TableRetryAfter),
				new("Account", r => r.Account),
			];
			Console.Out.DrawTable(rows, new TextTableOptions(), columns);
		}

		return Task.CompletedTask;
	}

	/// <summary>Titles come from the library, matched on the same account and ASIN the failure was recorded under.</summary>
	private static Dictionary<(string Account, string AudibleProductId), string> GetLibraryTitles()
	{
		var titles = new Dictionary<(string Account, string AudibleProductId), string>();
		foreach (var libraryBook in DbContexts.GetLibrary_Flat_NoTracking())
			titles.TryAdd((libraryBook.Account, libraryBook.Book.AudibleProductId), libraryBook.Book.TitleWithSubtitle);
		return titles;
	}

	private sealed record FailureRow(DeferredDownload Failure, string Title)
	{
		public string ASIN => Failure.AudibleProductId;
		public string Account => SingleLine(Failure.Account);
		public string CleanTitle => SingleLine(Title);
		public string FailureLabel => Failure.KindLabel;
		public string BareFailure => Failure.Kind.ToString();
		public string CleanReason => SingleLine(Failure.Reason);
		public string TableReason => TruncateForTable(CleanReason);
		public string TableLastFailed => FormatTableTime(Failure.LastFailedAt);
		public string TableRetryAfter => FormatTableTime(Failure.RetryAfter);
		public string BareLastFailed => FormatBareTime(Failure.LastFailedAt);
		public string BareRetryAfter => FormatBareTime(Failure.RetryAfter);

		public string ToBareLine()
			=> string.Join('\t', ASIN, CleanTitle, BareFailure, CleanReason, BareLastFailed, BareRetryAfter, Account);
	}

	private static string FormatTableTime(DateTimeOffset value)
		=> value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

	private static string FormatBareTime(DateTimeOffset value)
		=> value.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

	/// <summary>Keeps one failure on one tab-separated or table row when Audible's message contains tabs or line breaks.</summary>
	private static string SingleLine(string? value)
		=> string.IsNullOrEmpty(value)
			? ""
			: new string(value.Select(c => c is '\t' or '\r' or '\n' ? ' ' : c).ToArray());

	/// <summary>The table stays readable; --bare prints the whole reason.</summary>
	private static string TruncateForTable(string value)
		=> value.Length <= MaxTableReasonLength
			? value
			: value[..(MaxTableReasonLength - 3)] + "...";
}