using AaxDecrypter;
using ApplicationServices;
using AudibleUtilities;
using DataLayer;
using Dinah.Core;
using Dinah.Core.Net.Http;
using LibationFileManager;
using LibationUiBase.ProcessQueue;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace LibationUiBase;

public record MarkBooksResult(
	int MarkedCount,
	bool WidevineEnabled,
	bool XHeAacRequested,
	bool AccountsMarkedForReRegistration)
{
	public string? GetSummaryMessage()
	{
		if (MarkedCount == 0)
			return null;

		var message = MarkedCount == 1
			? "Marked 1 book as Download Pending."
			: $"Marked {MarkedCount} books as Download Pending.";

		if (WidevineEnabled || AccountsMarkedForReRegistration)
		{
			message += "\r\n\r\nLibation has automatically configured your download settings for higher-quality audio and marked your accounts for a fresh sign-in on your next scan or download so that the higher-quality audio can be acquired.";
		}
		else if (XHeAacRequested)
		{
			message += "\r\n\r\nLibation has automatically enabled xHE-AAC audio requests in your settings.";
		}

		return message;
	}
}

public class FindBetterQualityBooksViewModel : ReactiveObject
{
	public const string StartScanBtnText = "Scan Audible for Higher Quality Audio";
	public const string StopScanBtnText = "Stop Scanning";
	public const string UseWidevineSboxText = "Use Widevine?";
	public const string InitialMessage = """
		This tool will scan your liberated audiobooks to see if Audible
		has a higher quality version available.

		For each liberated audiobook in your library, it will try to read the existing audio file to determine its codec and bitrate. If a matching '.metadata.json' file is saved next to the audiobook, the scan uses that file's Audible content size and runtime so the local and available bitrates are measured the same way. If no local file is found, it will use the 'Last Downloaded' format information stored in the database.
		
		It will then query Audible's API to get the highest quality format currently available for that audiobook.
		
		If you check the 'Use Widevine' option, it will query for Widevine-protected formats, which may or may not be xHE-AAC. If unchecked, it will query for Audible DRM-protected formats, which are typically AAC-LC.

		Click 'Scan Audible for Higher Quality Audio' to begin.

		When done, click 'Mark X books as Download Pending' to allow Libation to re-download those books in the higher quality format.

		Marking books will automatically configure Widevine and xHE-AAC settings and prompt for a fresh account sign-in if needed, ensuring the upgraded audio streams are downloaded.

		Note: If you have a large library, downloading many higher-quality audiobooks in quick succession may trigger Audible's daily download limits. You can configure a daily download limit or download delay in Settings > Network if needed.

		Display this help message again in the future?
		""";

	public event EventHandler<BookDataViewModel>? BookScanned;
	public IList<BookDataViewModel>? Books { get => field; set => RaiseAndSetIfChanged(ref field, value); }
	public bool ShowFindBetterQualityBooksHelp { get => Configuration.Instance.GetNonString(defaultValue: true); set => Configuration.Instance.SetNonString(value); }
	public bool ScanWidevine { get; set; }
	public int SignificantCount
	{
		get => field;
		set
		{
			RaiseAndSetIfChanged(ref field, value);
			MarkBooksButtonText = value == 0 ? null
				: value == 1 ? "Mark 1 book as 'Download Pending'"
				: $"Mark {value} books as 'Download Pending'";
		}
	}
	public bool IsScanning { get => field; set { RaiseAndSetIfChanged(ref field, value); ScanButtonText = field ? StopScanBtnText : StartScanBtnText; } }
	public string? MarkBooksButtonText { get => field; set => RaiseAndSetIfChanged(ref field, value); }
	public string? ScanCount { get => field; set => RaiseAndSetIfChanged(ref field, value); }
	public string ScanButtonText { get => field; set => RaiseAndSetIfChanged(ref field, value); } = StartScanBtnText;

	private readonly HttpMessageHandler? httpMessageHandler;
	private CancellationTokenSource? cts;

	public FindBetterQualityBooksViewModel() : this(null) { }

	internal FindBetterQualityBooksViewModel(HttpMessageHandler? httpMessageHandler)
	{
		this.httpMessageHandler = httpMessageHandler;
		ScanWidevine = Configuration.Instance.UseWidevine;
	}

	public static bool ShouldScan(LibraryBook lb)
		=> lb.Book.ContentType is ContentType.Product //only scan books, not podcasts
		&& !lb.Book.IsSpatial //skip spatial audio books. When querying the /metadata endpoint, it will only show ac-4 data for spatial audiobooks.
		&& lb.Book.UserDefinedItem.BookStatus is LiberatedStatus.Liberated;

	public void StopScan()
	{
		cts?.Cancel();
	}

	public async Task<MarkBooksResult> MarkBooksAsync()
	{
		var significant = Books?.Where(b => b.IsSignificant).ToArray() ?? [];
		if (significant.Length == 0)
			return new MarkBooksResult(0, false, false, false);

		await significant.Select(b => b.LibraryBook).UpdateBookStatusAsync(LiberatedStatus.NotLiberated);
		Array.ForEach(significant, b => Books?.Remove(b));

		SignificantCount = Books?.Count(b => b.IsSignificant) ?? 0;

		bool widevineNewlyEnabled = false;
		bool xHeAacNewlyRequested = false;
		bool accountsMarked = false;

		bool requiresWidevine = ScanWidevine || significant.Any(b => b.AvailableCodec is "xHE-AAC" or "EC-3" or "AC-4");
		if (File.Exists(AudibleApiStorage.AccountsSettingsFile))
		{
			using var persister = AudibleApiStorage.GetAccountsSettingsPersister();
			if (requiresWidevine)
			{
				var recovery = ThrottledDeviceRecovery.ApplyRecovery(persister.AccountsSettings, Configuration.Instance);
				widevineNewlyEnabled = recovery.WidevineEnabled;
				accountsMarked = recovery.MarkedAccounts.Count > 0;
			}
			else
			{
				accountsMarked = ThrottledDeviceRecovery.MarkObsoleteAccounts(persister.AccountsSettings) > 0;
			}
		}
		else if (requiresWidevine)
		{
			widevineNewlyEnabled = !Configuration.Instance.UseWidevine;
			Configuration.Instance.UseWidevine = true;
			Configuration.Instance.DeviceRegistrationKind = AudibleApi.DeviceRegistrationKind.CurrentAndroid;
		}

		if (requiresWidevine && significant.Any(b => b.AvailableCodec == "xHE-AAC") && !Configuration.Instance.Request_xHE_AAC)
		{
			Configuration.Instance.Request_xHE_AAC = true;
			xHeAacNewlyRequested = true;
		}

		return new MarkBooksResult(significant.Length, widevineNewlyEnabled, xHeAacNewlyRequested, accountsMarked);
	}

	public async Task ScanAsync()
	{
		if (cts?.IsCancellationRequested is true || Books is null)
			return;
		IsScanning = true;

		foreach (var b in Books)
		{
			b.AvailableBitrate = 0;
			b.AvailableCodec = null;
			b.ScanStatus = ProcessBookStatus.Queued;
		}
		ScanCount = $"0 of {Books.Count:N0} scanned";

		try
		{
			using var cli = httpMessageHandler is null
				? new HttpClient()
				: new HttpClient(httpMessageHandler, disposeHandler: false);
			cts = new CancellationTokenSource();
			for (int i = 0; i < Books.Count; i++)
			{
				var b = Books[i];
				try
				{
					cts.Token.ThrowIfCancellationRequested();
					var url = GetUrl(b.LibraryBook);
					//Don't re-scan a file if we have already loaded existing audio codec and bitrate.
					if (b.Bitrate == 0 && b.Codec == null)
					{
						if (!TrySetLocalAudioQuality(b))
						{
							b.FoundFile = "File not found and no 'Last Downloaded' format found.";
							b.ScanStatus = ProcessBookStatus.Failed;
							continue;
						}
					}

					var resp = await cli.GetAsync(url, cts.Token);
					var (codecString, bitrate) = await ReadAudioInfoAsync(resp.EnsureSuccessStatusCode());

					b.AvailableCodec = codecString;
					b.AvailableBitrate = bitrate;
					b.ScanStatus = ProcessBookStatus.Completed;
				}
				catch (OperationCanceledException)
				{
					b.ScanStatus = ProcessBookStatus.Cancelled;
					break;
				}
				catch (Exception ex)
				{
					Serilog.Log.Logger.Error(ex, "Error checking for better quality for {@Asin}", new { b.Asin });
					b.FoundFile = $"Error: {ex.Message}";
					b.ScanStatus = ProcessBookStatus.Failed;
				}
				finally
				{
					SignificantCount = Books.Count(b => b.IsSignificant);
					ScanCount = $"{i + 1:N0} of {Books.Count:N0} scanned";
					BookScanned?.Invoke(this, b);
				}
			}
		}
		finally
		{
			cts?.Dispose();
			cts = null;
			IsScanning = false;
		}
	}

	/// <summary>
	/// Fill <paramref name="book"/> with the local codec and bitrate used for the quality comparison.
	/// Prefers a matching <c>.metadata.json</c> so the local estimate uses the same size/runtime formula
	/// as Audible's live metadata. Falls back to the <c>.m4b</c> header, then Last Downloaded.
	/// </summary>
	internal static bool TrySetLocalAudioQuality(BookDataViewModel book)
	{
		var libraryBook = book.LibraryBook;
		var file = FindHighestExistingAudioFile(libraryBook);

		if (file is not null)
		{
			book.FoundFile = Configuration.Instance.Books?.Path is string booksDir ? Path.GetRelativePath(booksDir, file) : file;

			if (TryReadSavedDownloadQuality(file, libraryBook.Book.AudibleProductId, out var savedBitrate, out var savedCodec))
			{
				book.Bitrate = savedBitrate;
				book.Codec = savedCodec
					?? TryReadHeaderFormat(file)?.CodecString
					?? libraryBook.Book.UserDefinedItem.LastDownloadedFormat?.CodecString;
				return book.Bitrate > 0;
			}

			if (TryReadHeaderFormat(file) is AudioFormat headerFormat)
			{
				book.Bitrate = headerFormat.BitRate;
				book.Codec = headerFormat.CodecString;
				return true;
			}
		}

		if (libraryBook.Book.UserDefinedItem.LastDownloadedFormat is not null)
		{
			book.FoundFile = file is null
				? "File not found. Using 'Last Downloaded' format."
				: book.FoundFile ?? "File not found. Using 'Last Downloaded' format.";
			book.Bitrate = libraryBook.Book.UserDefinedItem.LastDownloadedFormat.BitRate;
			book.Codec = libraryBook.Book.UserDefinedItem.LastDownloadedFormat.CodecString;
			return true;
		}

		return false;
	}

	private static string? FindHighestExistingAudioFile(LibraryBook libraryBook)
		=> AudibleFileStorage.Audio
			.GetPaths(libraryBook.Book.AudibleProductId)
			.Select(p => new FileInfo(p))
			.Where(f => f.Exists && f.Extension.EqualsInsensitive(".m4b"))
			.OrderByDescending(f => f.Length)
			.FirstOrDefault()
			?.FullName;

	private static AudioFormat? TryReadHeaderFormat(string file)
	{
		try
		{
			return AudioFormatDecoder.FromMpeg4(file);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Debug(ex, "Could not read audio format from {File}", file);
			return null;
		}
	}

	/// <summary>
	/// Locate a <c>.metadata.json</c> saved next to <paramref name="audioFilePath"/>.
	/// Single-file downloads share the audio file's stem. Split/multi-part downloads keep one
	/// metadata file named from the book template, so a same-directory search is also used.
	/// Unrelated metadata files in the same folder are ignored.
	/// </summary>
	internal static string? FindAdjacentMetadataFile(string audioFilePath, string asin)
	{
		var directory = Path.GetDirectoryName(audioFilePath);
		if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
			return null;

		var sameStem = Path.ChangeExtension(audioFilePath, ".metadata.json");
		if (File.Exists(sameStem))
			return sameStem;

		string[] candidates;
		try
		{
			candidates = Directory.GetFiles(directory, "*.metadata.json");
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Debug(ex, "Could not list metadata files in {Directory}", directory);
			return null;
		}

		if (candidates.Length == 0)
			return null;

		var audioStem = Path.GetFileNameWithoutExtension(audioFilePath);
		var ranked = candidates
			.Select(path => (path, score: ScoreMetadataCandidate(path, audioStem, asin)))
			.Where(c => c.score > 0)
			.OrderByDescending(c => c.score)
			.ThenBy(c => c.path, StringComparer.OrdinalIgnoreCase)
			.ToArray();

		return ranked.Length == 0 ? null : ranked[0].path;
	}

	private static int ScoreMetadataCandidate(string metadataPath, string audioStem, string asin)
	{
		var fileName = Path.GetFileName(metadataPath);
		if (!fileName.EndsWith(".metadata.json", StringComparison.OrdinalIgnoreCase))
			return 0;

		var metadataStem = fileName[..^".metadata.json".Length];
		var score = 0;

		if (!string.IsNullOrEmpty(asin) && fileName.Contains(asin, StringComparison.OrdinalIgnoreCase))
			score += 100;

		if (!string.IsNullOrEmpty(metadataStem)
			&& audioStem.StartsWith(metadataStem, StringComparison.OrdinalIgnoreCase))
			score += 50 + metadataStem.Length;

		return score;
	}

	/// <summary>
	/// Read the bitrate (and codec, when present) that Audible reported when the local file was downloaded.
	/// Returns false when the sidecar is missing, unreadable, or lacks a usable size and runtime.
	/// </summary>
	internal static bool TryReadSavedDownloadQuality(string audioFilePath, string asin, out int bitrate, out string? codec)
	{
		bitrate = 0;
		codec = null;

		var metadataPath = FindAdjacentMetadataFile(audioFilePath, asin);
		if (metadataPath is null)
			return false;

		try
		{
			var json = JObject.Parse(File.ReadAllText(metadataPath));
			var contentReference = json["ContentReference"] as JObject ?? json["content_reference"] as JObject;
			var chapterInfo = json["ChapterInfo"] as JObject ?? json["chapter_info"] as JObject;
			if (contentReference is null || chapterInfo is null)
				return false;

			if (!TryGetPositiveInt64(contentReference["content_size_in_bytes"] ?? contentReference["ContentSizeInBytes"], out var totalSize)
				|| !TryGetPositiveInt64(chapterInfo["runtime_length_ms"] ?? chapterInfo["RuntimeLengthMs"], out var totalLengthMs))
				return false;

			bitrate = EstimateBitrateKbps(totalSize, totalLengthMs);
			if (bitrate <= 0)
				return false;

			var codecName = (contentReference["codec"] ?? contentReference["Codec"])?.Value<string>();
			if (!string.IsNullOrWhiteSpace(codecName))
				codec = MapCodecString(codecName);

			return true;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			Serilog.Log.Logger.Debug(ex, "Could not read saved download quality from {MetadataFile}", metadataPath);
			return false;
		}
	}

	internal static int EstimateBitrateKbps(long totalSizeBytes, long totalLengthMs)
		=> (int)(totalSizeBytes / 1024d * 1000 / totalLengthMs * 8); // in kbps

	private static bool TryGetPositiveInt64(JToken? token, out long value)
	{
		value = 0;
		if (token is null || token.Type is JTokenType.Null or JTokenType.Undefined)
			return false;

		try
		{
			value = token.Value<long>();
		}
		catch (Exception ex) when (ex is FormatException or InvalidCastException or ArgumentException or OverflowException)
		{
			return false;
		}

		return value > 0;
	}

	private static async Task<(string codec, int bitrate)> ReadAudioInfoAsync(HttpResponseMessage response)
	{
		var data = await response.Content.ReadAsJObjectAsync();
		var totalLengthMs = data["content_metadata"]?["chapter_info"]?.Value<long>("runtime_length_ms") ?? throw new InvalidDataException("Missing runtime length");
		var contentReference = data["content_metadata"]?["content_reference"];
		var totalSize = contentReference?.Value<long>("content_size_in_bytes") ?? throw new InvalidDataException("Missing content size");
		var codec = contentReference?.Value<string>("codec") ?? throw new InvalidDataException("Missing codec name");

		if (totalLengthMs <= 0 || totalSize <= 0)
			throw new InvalidDataException("Invalid content size or runtime length");

		var bitrate = EstimateBitrateKbps(totalSize, totalLengthMs);
		return (MapCodecString(codec), bitrate);
	}

	internal static string MapCodecString(string codec) => codec switch
	{
		AudibleApi.Codecs.AAC_LC => "AAC-LC",
		AudibleApi.Codecs.xHE_AAC => "xHE-AAC",
		AudibleApi.Codecs.EC_3 => "EC-3",
		AudibleApi.Codecs.AC_4 => "AC-4",
		_ => codec,
	};

	private string GetUrl(LibraryBook libraryBook)
	{
		var drm_type = ScanWidevine ? "Widevine" : "Adrm";
		var locale = AudibleApi.Localization.Get(libraryBook.Book.Locale);
		return string.Format(BaseUrl, locale.TopDomain, libraryBook.Book.AudibleProductId, drm_type);
	}

	private const string BaseUrl = "ht" + "tps://api.audible.{0}/1.0/content/{1}/metadata?response_groups=chapter_info,content_reference&quality=High&drm_type={2}";
}
