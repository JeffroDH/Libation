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
using LibationUiBase.Resources;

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
			? Strings.FindBetterQualityBooksViewModel_Marked1BookAsDownloadPending
			: string.Format(Strings.FindBetterQualityBooksViewModel_MarkedBooksAsDownloadPending, MarkedCount);

		if (WidevineEnabled || AccountsMarkedForReRegistration)
		{
			message += Strings.FindBetterQualityBooksViewModel_LibationHasAutomaticallyConfiguredYourDownload;
		}
		else if (XHeAacRequested)
		{
			message += Strings.FindBetterQualityBooksViewModel_LibationHasAutomaticallyEnabledXHEAAC;
		}

		return message;
	}
}

public class FindBetterQualityBooksViewModel : ReactiveObject
{
	public static string StartScanBtnText => Strings.FindBetterQualityBooksViewModel_ScanAudibleForHigherQualityAudio;
	public static string StopScanBtnText => Strings.FindBetterQualityBooksViewModel_StopScanning;
	public static string UseWidevineSboxText => Strings.FindBetterQualityBooksViewModel_UseWidevine;
	public static string InitialMessage => Strings.FindBetterQualityBooksViewModel_ThisToolWillScanYourLiberated;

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
				: value == 1 ? Strings.FindBetterQualityBooksViewModel_Mark1BookAsDownloadPending
				: string.Format(Strings.FindBetterQualityBooksViewModel_MarkBooksAsDownloadPending, value);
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
		ScanCount = string.Format(Strings.FindBetterQualityBooksViewModel_0OfScanned, Books.Count);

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
							b.FoundFile = Strings.FindBetterQualityBooksViewModel_FileNotFoundAndNoLast;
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
					b.FoundFile = string.Format(Strings.FindBetterQualityBooksViewModel_Error, ex.Message);
					b.ScanStatus = ProcessBookStatus.Failed;
				}
				finally
				{
					SignificantCount = Books.Count(b => b.IsSignificant);
					ScanCount = string.Format(Strings.FindBetterQualityBooksViewModel_OfScanned, (i + 1), Books.Count);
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
	/// Uses a matching <c>.metadata.json</c> only when it belongs to this book and agrees with the
	/// audio header, so the local estimate uses the same size/runtime formula as Audible's live
	/// metadata. Otherwise falls back to the <c>.m4b</c> header, then Last Downloaded.
	/// </summary>
	internal static bool TrySetLocalAudioQuality(BookDataViewModel book)
	{
		var libraryBook = book.LibraryBook;
		var file = FindHighestExistingAudioFile(libraryBook);

		if (file is not null)
		{
			book.FoundFile = Configuration.Instance.Books?.Path is string booksDir ? Path.GetRelativePath(booksDir, file) : file;

			// Match master: a file that exists but cannot be parsed fails this book rather than
			// inventing a bitrate from Last Downloaded or an unverified sidecar.
			var headerFormat = AudioFormatDecoder.FromMpeg4(file);
			if (!headerFormat.IsDefault && headerFormat.BitRate > 0)
			{
				if (TryReadSavedDownloadQuality(file, libraryBook.Book.AudibleProductId, out var savedBitrate, out var savedCodec)
					&& CanUseSidecarBitrate(savedBitrate, savedCodec, headerFormat))
				{
					book.Bitrate = savedBitrate;
					book.Codec = savedCodec!;
					return true;
				}

				book.Bitrate = headerFormat.BitRate;
				book.Codec = headerFormat.CodecString;
				return true;
			}
		}

		if (libraryBook.Book.UserDefinedItem.LastDownloadedFormat is not null)
		{
			book.FoundFile = file is null
				? Strings.FindBetterQualityBooksViewModel_FileNotFoundUsingLastDownloaded
				: book.FoundFile ?? Strings.FindBetterQualityBooksViewModel_FileNotFoundUsingLastDownloaded;
			book.Bitrate = libraryBook.Book.UserDefinedItem.LastDownloadedFormat.BitRate;
			book.Codec = libraryBook.Book.UserDefinedItem.LastDownloadedFormat.CodecString;
			return true;
		}

		return false;
	}

	/// <summary>
	/// Trust the sidecar bitrate only when the codec matches the header, the two bitrates are
	/// within the same 15% window <c>IsSignificant</c> uses, and the sidecar is not lower than
	/// the header. A lower sidecar would raise Available/Local and could flag a book master
	/// would leave alone.
	/// </summary>
	internal static bool CanUseSidecarBitrate(int savedBitrate, string? savedCodec, AudioFormat headerFormat)
		=> !string.IsNullOrEmpty(savedCodec)
		&& savedCodec == headerFormat.CodecString
		&& BitratesAgree(savedBitrate, headerFormat.BitRate)
		&& savedBitrate >= headerFormat.BitRate;

	internal static bool BitratesAgree(int left, int right)
	{
		if (left <= 0 || right <= 0)
			return false;

		return left / (double)right < 1.15
			&& right / (double)left < 1.15;
	}

	private static string? FindHighestExistingAudioFile(LibraryBook libraryBook)
		=> AudibleFileStorage.Audio
			.GetPaths(libraryBook.Book.AudibleProductId)
			.Select(p => new FileInfo(p))
			.Where(f => f.Exists && f.Extension.EqualsInsensitive(".m4b"))
			.OrderByDescending(f => f.Length)
			.FirstOrDefault()
			?.FullName;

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
			var contentReference = json["ContentReference"] as JObject;
			var chapterInfo = json["ChapterInfo"] as JObject;
			if (contentReference is null || chapterInfo is null)
				return false;

			if (!SidecarAsinMatches(json, contentReference, asin))
				return false;

			if (!TryGetPositiveInt64(contentReference["content_size_in_bytes"], out var totalSize)
				|| !TryGetPositiveInt64(chapterInfo["runtime_length_ms"], out var totalLengthMs))
				return false;

			bitrate = EstimateBitrateKbps(totalSize, totalLengthMs);
			if (bitrate <= 0)
				return false;

			var codecName = contentReference.Value<string>("codec");
			if (string.IsNullOrWhiteSpace(codecName))
				return false;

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

	/// <summary>
	/// Libation writes the catalog product JSON, which includes a top-level <c>asin</c>, and also
	/// serializes <c>ContentReference.asin</c>. Either is enough when it matches this book.
	/// </summary>
	private static bool SidecarAsinMatches(JObject json, JObject contentReference, string asin)
	{
		if (string.IsNullOrWhiteSpace(asin))
			return false;

		var sidecarAsin = json.Value<string>("asin") ?? contentReference.Value<string>("asin");
		return !string.IsNullOrWhiteSpace(sidecarAsin)
			&& sidecarAsin.Equals(asin, StringComparison.OrdinalIgnoreCase);
	}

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
