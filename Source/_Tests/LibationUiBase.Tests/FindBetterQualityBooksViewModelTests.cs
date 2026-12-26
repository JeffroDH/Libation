using AudibleApi;
using AudibleApi.Authorization;
using AudibleApi.Common;
using AudibleApi.Cryptography;
using AudibleUtilities;
using ApplicationServices;
using DataLayer;
using Dinah.Core.Security;
using LibationFileManager;
using LibationUiBase.ProcessQueue;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LibationUiBase.Tests;

[TestClass]
[DoNotParallelize]
public class FindBetterQualityBooksViewModelTests
{
	private const string SamplePrivateKey = @"
-----BEGIN RSA PRIVATE KEY-----
MIIEpgIBAAKCAQEA5nPbGSVDmlEH2tJa6kz/P2HI8IeirhfPHdmi+X/nsb9i3WNf
tmEdZxfK26IValQDXvBH17a1gr0HD6pYse1XsV2w0HxiW1RW+ZnjL8/fzPdkSOb+
4xKlqRopCueBSdDGgAF06spZ3IeHLfEFOJX4dO1Y73pFBUkA0k53LT12L2Tjay/r
buZHJqIzxmwja7/nkiWL0Xo7UySHtQACYsKEatu6yHBS+cPTlGR/qeUpeJTHwDLP
7ZQ7kWzJGY1mfInYekjlZLsMsWswso3pg1vPyHgxzM2BWhY8m6mlXQ9G/USxBTib
MNuMtpR73XsgamneFCc+Uv1cxw7ofZ41YOOAbQIDAQABAoIBAQDIre8HkKm0Aggj
B7df/TjxCsgenR6PF/Cmf9UqC7XJ1W3UeCrq+NrP4aonZJfdhdeBnyAQuuyJMu6p
N6ARISuSKpJEm2xTN7idluJ9yjmLlYtg6LbhKmXUQhGniz3M999DrQERTLDAF80h
tpbjVcWMnPsrX4AnQBFVEjs5zCHU1hD+X463EmUHBWyT975jbZ8Fy7/fTzkdzLnn
qE5lROALr2MCAAwQRFbRE6dd52vnXaBrVcAtRzjATts3WG3+SNi2Fm/OrYqQcY9e
lBexNviT8VcldOAMrO10E2u0d+tvxFzwB3ABMvaVamrEZky4XSfB6aLzpD0JJj1s
UHnIiVwJAoGBAPl8nLll/J9rud/N2HiAX2YkP0MC0HW4yM3KxLtXKyXrP5qBpaci
wTDUmSWEEE3GUJMM1Z4d9tl9Lz2MhU2KqkEvLI3kQ7aUu33PYUBGMVcUzhFQ49lU
Nzz8YB183iqo31o/DKk2Cr5gI7SykQZ0gn/urZkEJeErLzlhPXcyeY5jAoGBAOx4
CGucVdv5MbdXZP8jVzxuvUlSp7BIQJ2phQXDFBNApFKnZn7yBYBx7dqzleymGm+R
INZAurg3SNw4nvbQc3Z2dJ8I+n5ErjFCKp1IedVxx1eMEfecTwrQZuUwLISIyjqF
czSJNwcNqzCx67z397/Cg5K/0pu6uIe0r7xozcbvAoGBAOOvZ9CDVPOg+rdXQvFm
Jqou9lUPonNtOkUlgjl+qfAnK5q0KxvHSgxoWYO1bLOuAybQlbuBmSCPcKd5MMa9
f/eRN9YetfVQ83Mz6YshBDJ22EFRUz+p7eeIY6dFp/PCvmO8Gq/qlA996dglBtmf
RuG+T0vQT0mZgbWaGuBHfkwFAoGBAMOLg1MRxgKRMKavk6pU3EfyP3+J5XemWCDI
1WLtbgV5uClNmzmxBBGypQHs7jbzKPtHpULn5kB+HzdVb0clG8ZDsK7u6s5OF0pO
sBS+oVl7rF/eSeFcFhUYP26ZhsbWo3z/bERuj926VO2AxDPRTsP5o3pQPGZhY0V9
irGgbUJrAoGBAOseS3J4BqYM4R3Hr7cRAhvzSjIkeTcDF1zTOa4FZDHBxZ6g2PNq
8ekhtfn1zPczsPTF1vNuqEISKLxaPkVPiw0mtaZQjVwpF/IOxMNjWVLp6oJf8Mm2
BxlXqPnQ4mG66oqSFQgDEmFdMhRb2of6xL1gYYL62C80G2T7QtmPfSab
-----END RSA PRIVATE KEY-----
";

	private const string SampleAccessToken = "Atna|_CHAR_ACCESS_";
	private const string SampleRefreshToken = "Atnr|_CHAR_REFRESH_";
	private const string SampleAdpToken = "{enc:abcdefg}{key:1234}{iv:56789}{name:QURQVG9rZW5FbmNyeXB0aW9uS2V5}{serial:Mg==}";

	private string tempDir = string.Empty;
	private string booksDir = string.Empty;

	[TestInitialize]
	public void Initialize()
	{
		SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
		tempDir = Path.Combine(Path.GetTempPath(), $"libation-vm-test-{Guid.NewGuid():N}");
		booksDir = Path.Combine(tempDir, "Books");
		Directory.CreateDirectory(booksDir);
		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, tempDir);
		var config = Configuration.CreateMockInstance();
		config.Books = booksDir;
		config.InProgress = Path.Combine(tempDir, "InProgress");
		AudibleFileStorage.Audio.Refresh();
	}

	[TestCleanup]
	public void Cleanup()
	{
		Configuration.RestoreSingletonInstance();
		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, null);
		SynchronizationContext.SetSynchronizationContext(null);
		try
		{
			Directory.Delete(tempDir, recursive: true);
		}
		catch
		{
		}
	}

	private static Identity CreateIdentity(string deviceType, string? serialNumber)
	{
		var identity = new Identity(Localization.Get("us"));
		identity.Update(
			new PrivateKey(SamplePrivateKey),
			new AdpToken(SampleAdpToken),
			new AccessToken(SampleAccessToken, DateTime.UtcNow.AddHours(1)),
			new RefreshToken(SampleRefreshToken),
			new List<KeyValuePair<string, SecretString>> { new("session-id", new SecretString("cookie-val")) },
			deviceSerialNumber: serialNumber,
			deviceType: deviceType,
			amazonAccountId: "amzn-123",
			deviceName: "dev-name",
			storeAuthenticationCookie: new SecretString("store-cookie"));
		return identity;
	}

	private static Account CreateAccount(string email, string serialNumber, string? deviceType = null)
	{
		return new Account(email)
		{
			IdentityTokens = CreateIdentity(deviceType ?? AudibleApi.Resources.DeviceType, serialNumber)
		};
	}

	private static LibraryBook InsertBook(string title, LiberatedStatus bookStatus = LiberatedStatus.Liberated)
	{
		var libraryBook = MockLibraryBook.CreateBook(title: title, bookStatus: bookStatus);

		using (var context = DbContexts.GetContext())
		{
			context.LibraryBooks.Add(new LibraryBook(libraryBook.Book, libraryBook.DateAdded, libraryBook.Account));
			context.SaveChanges();
		}

		return DbContexts.GetLibraryBook_Flat_NoTracking(libraryBook.Book.AudibleProductId)!;
	}

	[TestMethod]
	public async Task MarkBooksAsync_NoSignificantBooks_ReturnsZeroAndDoesNotModifyConfig()
	{
		Configuration.Instance.UseWidevine = false;
		Configuration.Instance.Request_xHE_AAC = false;

		var vm = new FindBetterQualityBooksViewModel
		{
			Books = new List<BookDataViewModel>()
		};

		var result = await vm.MarkBooksAsync();

		Assert.AreEqual(0, result.MarkedCount);
		Assert.IsFalse(result.WidevineEnabled);
		Assert.IsFalse(result.XHeAacRequested);
		Assert.IsFalse(result.AccountsMarkedForReRegistration);
		Assert.IsNull(result.GetSummaryMessage());

		Assert.IsFalse(Configuration.Instance.UseWidevine);
		Assert.IsFalse(Configuration.Instance.Request_xHE_AAC);
	}

	[TestMethod]
	public async Task MarkBooksAsync_SignificantWidevineBooks_EnablesWidevineAndMarksAccounts()
	{
		Configuration.Instance.UseWidevine = false;
		Configuration.Instance.Request_xHE_AAC = false;
		AudibleApiStorage.EnsureAccountsSettingsFileExists();

		var obsoleteAccount = CreateAccount("test@example.com", "0123456789abcdef"); // 16 hex: obsolete
		var modernAccount = CreateAccount("modern@example.com", "0123456789abcdef0123"); // 20 hex: compliant
		using (var persister = AudibleApiStorage.GetAccountsSettingsPersister())
		{
			persister.AccountsSettings.Add(obsoleteAccount);
			persister.AccountsSettings.Add(modernAccount);
		}

		var book = InsertBook("High Quality Book");
		var bookVm = new BookDataViewModel(book)
		{
			Bitrate = 64,
			AvailableBitrate = 128,
			AvailableCodec = "xHE-AAC"
		};
		Assert.IsTrue(bookVm.IsSignificant);

		var vm = new FindBetterQualityBooksViewModel
		{
			Books = new List<BookDataViewModel> { bookVm },
			ScanWidevine = true
		};

		var result = await vm.MarkBooksAsync();

		Assert.AreEqual(1, result.MarkedCount);
		Assert.IsTrue(result.WidevineEnabled);
		Assert.IsTrue(result.XHeAacRequested);
		Assert.IsTrue(result.AccountsMarkedForReRegistration);
		Assert.IsNotNull(result.GetSummaryMessage());
		StringAssert.Contains(result.GetSummaryMessage()!, "Marked 1 book as Download Pending.");
		StringAssert.Contains(result.GetSummaryMessage()!, "Libation has automatically configured your download settings");

		Assert.IsTrue(Configuration.Instance.UseWidevine);
		Assert.IsTrue(Configuration.Instance.Request_xHE_AAC);
		Assert.AreEqual(DeviceRegistrationKind.CurrentAndroid, Configuration.Instance.DeviceRegistrationKind);
		Assert.AreEqual(0, vm.Books.Count);

		using (var persister = AudibleApiStorage.GetAccountsSettingsPersister())
		{
			Assert.IsTrue(persister.AccountsSettings.Accounts[0].RequiresReRegistration);
			Assert.IsFalse(persister.AccountsSettings.Accounts[1].RequiresReRegistration);
		}
	}

	[TestMethod]
	public async Task MarkBooksAsync_AlreadyWidevine_OnlyMarksObsoleteAccounts()
	{
		Configuration.Instance.UseWidevine = true;
		Configuration.Instance.Request_xHE_AAC = true;
		AudibleApiStorage.EnsureAccountsSettingsFileExists();

		var obsoleteAccount = CreateAccount("legacy@example.com", "0123456789abcdef"); // 16 hex: obsolete
		var modernAccount = CreateAccount("modern@example.com", "0123456789abcdef0123"); // 20 hex: modern
		using (var persister = AudibleApiStorage.GetAccountsSettingsPersister())
		{
			persister.AccountsSettings.Add(obsoleteAccount);
			persister.AccountsSettings.Add(modernAccount);
		}

		var book = InsertBook("Another High Quality Book");
		var bookVm = new BookDataViewModel(book)
		{
			Bitrate = 64,
			AvailableBitrate = 128,
			AvailableCodec = "xHE-AAC"
		};

		var vm = new FindBetterQualityBooksViewModel
		{
			Books = new List<BookDataViewModel> { bookVm },
			ScanWidevine = true
		};

		var result = await vm.MarkBooksAsync();

		Assert.AreEqual(1, result.MarkedCount);
		Assert.IsFalse(result.WidevineEnabled); // was already true
		Assert.IsFalse(result.XHeAacRequested); // was already true
		Assert.IsTrue(result.AccountsMarkedForReRegistration);

		using (var persister = AudibleApiStorage.GetAccountsSettingsPersister())
		{
			Assert.IsTrue(persister.AccountsSettings.Accounts[0].RequiresReRegistration);
			Assert.IsFalse(persister.AccountsSettings.Accounts[1].RequiresReRegistration);
		}
	}

	private const long SampleRuntimeMs = 3_600_000;
	private const long SampleContentSize = 32_000_000;
	private const string AacLcCodec = "mp4a.40.2";
	private const string XheAacCodec = "mp4a.40.42";

	[TestMethod]
	public async Task ScanAsync_IdenticalSavedMetadata_DoesNotReportPhantomBitrateIncrease()
	{
		var book = InsertBook("Unchanged Quality Book");
		WriteLocalBook(book, SampleContentSize, SampleRuntimeMs, AacLcCodec);

		var bookVm = await ScanBookAsync(book, SampleContentSize, SampleRuntimeMs, AacLcCodec);

		var expected = FindBetterQualityBooksViewModel.EstimateBitrateKbps(SampleContentSize, SampleRuntimeMs);
		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(expected, bookVm.Bitrate);
		Assert.AreEqual(expected, bookVm.AvailableBitrate);
		Assert.AreEqual("AAC-LC", bookVm.Codec);
		Assert.AreEqual("AAC-LC", bookVm.AvailableCodec);
		Assert.IsFalse(bookVm.IsSignificant);
	}

	[TestMethod]
	public async Task ScanAsync_SavedMetadataWithHigherAvailableSize_ReportsSignificantUpgrade()
	{
		var book = InsertBook("Upgraded Size Book");
		WriteLocalBook(book, SampleContentSize, SampleRuntimeMs, AacLcCodec);

		var upgradedSize = (long)(SampleContentSize * 1.25);
		var bookVm = await ScanBookAsync(book, upgradedSize, SampleRuntimeMs, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(FindBetterQualityBooksViewModel.EstimateBitrateKbps(SampleContentSize, SampleRuntimeMs), bookVm.Bitrate);
		Assert.AreEqual(FindBetterQualityBooksViewModel.EstimateBitrateKbps(upgradedSize, SampleRuntimeMs), bookVm.AvailableBitrate);
		Assert.IsTrue(bookVm.AvailableBitrate > bookVm.Bitrate);
		Assert.IsTrue(bookVm.IsSignificant);
	}

	[TestMethod]
	public async Task ScanAsync_SavedMetadataWithCodecUpgrade_UsesMappedCodecsAndDetectsUpgrade()
	{
		var book = InsertBook("Codec Upgrade Book");
		WriteLocalBook(book, SampleContentSize, SampleRuntimeMs, AacLcCodec);

		var upgradedSize = (long)(SampleContentSize * 1.4);
		var bookVm = await ScanBookAsync(book, upgradedSize, SampleRuntimeMs, XheAacCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual("AAC-LC", bookVm.Codec);
		Assert.AreEqual("xHE-AAC", bookVm.AvailableCodec);
		Assert.IsTrue(bookVm.AvailableBitrate > bookVm.Bitrate);
		Assert.IsTrue(bookVm.IsSignificant);
	}

	[TestMethod]
	public async Task ScanAsync_MissingMetadata_FallsBackToLastDownloadedFormat()
	{
		var book = InsertBook("No Metadata Book");
		var bookVm = await ScanBookAsync(book, SampleContentSize, SampleRuntimeMs, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(book.Book.UserDefinedItem.LastDownloadedFormat!.BitRate, bookVm.Bitrate);
		Assert.AreEqual("AAC-LC", bookVm.Codec);
		StringAssert.Contains(bookVm.FoundFile, "Last Downloaded");
	}

	[TestMethod]
	public async Task ScanAsync_MalformedMetadata_FallsBackWithoutError()
	{
		var book = InsertBook("Malformed Metadata Book");
		var audioPath = WriteDummyAudio(book);
		File.WriteAllText(Path.ChangeExtension(audioPath, ".metadata.json"), "{ this is not json");
		AudibleFileStorage.Audio.Refresh();

		var bookVm = await ScanBookAsync(book, SampleContentSize, SampleRuntimeMs, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(book.Book.UserDefinedItem.LastDownloadedFormat!.BitRate, bookVm.Bitrate);
		Assert.AreEqual("AAC-LC", bookVm.Codec);
	}

	[TestMethod]
	[DataRow("""{ "title": "No quality fields" }""")]
	[DataRow("""{ "ContentReference": { "content_size_in_bytes": 32000000, "codec": "mp4a.40.2" } }""")]
	[DataRow("""{ "ChapterInfo": { "runtime_length_ms": 3600000 } }""")]
	[DataRow("""{ "ContentReference": { "codec": "mp4a.40.2" }, "ChapterInfo": { "runtime_length_ms": 3600000 } }""")]
	[DataRow("""{ "ContentReference": { "content_size_in_bytes": 32000000, "codec": "mp4a.40.2" }, "ChapterInfo": { } }""")]
	public async Task ScanAsync_IncompleteMetadata_FallsBackWithoutError(string metadataJson)
	{
		var book = InsertBook("Incomplete Metadata " + metadataJson.GetHashCode());
		var audioPath = WriteDummyAudio(book);
		File.WriteAllText(Path.ChangeExtension(audioPath, ".metadata.json"), metadataJson);
		AudibleFileStorage.Audio.Refresh();

		var bookVm = await ScanBookAsync(book, SampleContentSize, SampleRuntimeMs, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(book.Book.UserDefinedItem.LastDownloadedFormat!.BitRate, bookVm.Bitrate);
	}

	[TestMethod]
	[DataRow(0L, 3600000L)]
	[DataRow(-10L, 3600000L)]
	[DataRow(32000000L, 0L)]
	[DataRow(32000000L, -5L)]
	public async Task ScanAsync_NonPositiveMetadataValues_FallsBackWithoutError(long size, long runtimeMs)
	{
		var book = InsertBook($"NonPositive {size} {runtimeMs}");
		WriteLocalBook(book, size, runtimeMs, AacLcCodec);

		var bookVm = await ScanBookAsync(book, SampleContentSize, SampleRuntimeMs, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(book.Book.UserDefinedItem.LastDownloadedFormat!.BitRate, bookVm.Bitrate);
		Assert.AreNotEqual(FindBetterQualityBooksViewModel.EstimateBitrateKbps(SampleContentSize, SampleRuntimeMs), bookVm.Bitrate);
	}

	[TestMethod]
	public async Task ScanAsync_MultiPartFiles_UsesBookLevelMetadataBesideTheParts()
	{
		var book = InsertBook("Split Chapter Book");
		var asin = book.Book.AudibleProductId;
		var folder = Path.Combine(booksDir, $"Split Chapter Book [{asin}]");
		Directory.CreateDirectory(folder);

		File.WriteAllBytes(Path.Combine(folder, $"Split Chapter Book [{asin}] - 01 - Opening.m4b"), new byte[100]);
		File.WriteAllBytes(Path.Combine(folder, $"Split Chapter Book [{asin}] - 02 - Chapter.m4b"), new byte[250]);
		File.WriteAllText(
			Path.Combine(folder, $"Split Chapter Book [{asin}].metadata.json"),
			SavedMetadataJson(SampleContentSize, SampleRuntimeMs, AacLcCodec));
		AudibleFileStorage.Audio.Refresh();

		var bookVm = await ScanBookAsync(book, SampleContentSize, SampleRuntimeMs, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(FindBetterQualityBooksViewModel.EstimateBitrateKbps(SampleContentSize, SampleRuntimeMs), bookVm.Bitrate);
		Assert.AreEqual(bookVm.Bitrate, bookVm.AvailableBitrate);
		Assert.IsFalse(bookVm.IsSignificant);
		StringAssert.Contains(bookVm.FoundFile, "02 - Chapter.m4b");
	}

	[TestMethod]
	public void FindAdjacentMetadataFile_IgnoresUnrelatedMetadataInTheSameDirectory()
	{
		var folder = Path.Combine(booksDir, "Shared Folder");
		Directory.CreateDirectory(folder);
		var audioPath = Path.Combine(folder, "Target Book [B00TARGET1].m4b");
		File.WriteAllBytes(audioPath, [0]);
		File.WriteAllText(Path.Combine(folder, "Other Book [B00OTHER99].metadata.json"), SavedMetadataJson(1, 1, AacLcCodec));
		File.WriteAllText(Path.Combine(folder, "notes.metadata.json"), SavedMetadataJson(1, 1, AacLcCodec));

		Assert.IsNull(FindBetterQualityBooksViewModel.FindAdjacentMetadataFile(audioPath, "B00TARGET1"));
	}

	[TestMethod]
	public void FindAdjacentMetadataFile_PrefersSameStemThenAsinMatch()
	{
		var folder = Path.Combine(booksDir, "Named Folder");
		Directory.CreateDirectory(folder);
		var audioPath = Path.Combine(folder, "Custom Name [B00TARGET1].m4b");
		File.WriteAllBytes(audioPath, [0]);
		var sameStem = Path.Combine(folder, "Custom Name [B00TARGET1].metadata.json");
		File.WriteAllText(sameStem, SavedMetadataJson(SampleContentSize, SampleRuntimeMs, AacLcCodec));
		File.WriteAllText(Path.Combine(folder, "Other [B00TARGET1] extra.metadata.json"), SavedMetadataJson(1, 1, AacLcCodec));

		Assert.AreEqual(sameStem, FindBetterQualityBooksViewModel.FindAdjacentMetadataFile(audioPath, "B00TARGET1"));
	}

	[TestMethod]
	public void TryReadSavedDownloadQuality_ReadsLibationMetadataShape()
	{
		var audioPath = Path.Combine(booksDir, "Shape [B00SHAPE01].m4b");
		File.WriteAllBytes(audioPath, [0]);
		File.WriteAllText(Path.ChangeExtension(audioPath, ".metadata.json"), SavedMetadataJson(SampleContentSize, SampleRuntimeMs, XheAacCodec));

		Assert.IsTrue(FindBetterQualityBooksViewModel.TryReadSavedDownloadQuality(audioPath, "B00SHAPE01", out var bitrate, out var codec));
		Assert.AreEqual(FindBetterQualityBooksViewModel.EstimateBitrateKbps(SampleContentSize, SampleRuntimeMs), bitrate);
		Assert.AreEqual("xHE-AAC", codec);
	}

	[TestMethod]
	public void EstimateBitrateKbps_MatchesLiveMetadataFormula()
	{
		Assert.AreEqual(
			(int)(SampleContentSize / 1024d * 1000 / SampleRuntimeMs * 8),
			FindBetterQualityBooksViewModel.EstimateBitrateKbps(SampleContentSize, SampleRuntimeMs));
	}

	private async Task<BookDataViewModel> ScanBookAsync(LibraryBook book, long availableSize, long availableRuntimeMs, string availableCodec)
	{
		var bookVm = new BookDataViewModel(book);
		using var handler = new StubMetadataHandler(LiveMetadataJson(availableSize, availableRuntimeMs, availableCodec));
		var vm = new FindBetterQualityBooksViewModel(handler)
		{
			Books = new List<BookDataViewModel> { bookVm }
		};

		await vm.ScanAsync();
		return bookVm;
	}

	private string WriteDummyAudio(LibraryBook book)
	{
		var path = Path.Combine(booksDir, $"{book.Book.Title} [{book.Book.AudibleProductId}].m4b");
		File.WriteAllBytes(path, [0, 1, 2, 3]);
		return path;
	}

	private void WriteLocalBook(LibraryBook book, long size, long runtimeMs, string codec)
	{
		var audioPath = WriteDummyAudio(book);
		File.WriteAllText(Path.ChangeExtension(audioPath, ".metadata.json"), SavedMetadataJson(size, runtimeMs, codec));
		AudibleFileStorage.Audio.Refresh();
	}

	private static string SavedMetadataJson(long size, long runtimeMs, string codec)
		=> $$"""
			{
				"asin": "B00TEST",
				"title": "Saved Book",
				"ChapterInfo": { "runtime_length_ms": {{runtimeMs}} },
				"ContentReference": {
					"content_size_in_bytes": {{size}},
					"codec": "{{codec}}",
					"content_format": "MPEG4_44_64",
					"version": "1"
				}
			}
			""";

	private static string LiveMetadataJson(long size, long runtimeMs, string codec)
		=> $$"""
			{
				"content_metadata": {
					"chapter_info": { "runtime_length_ms": {{runtimeMs}} },
					"content_reference": {
						"content_size_in_bytes": {{size}},
						"codec": "{{codec}}"
					}
				}
			}
			""";

	private sealed class StubMetadataHandler(string json) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
			=> Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new StringContent(json, Encoding.UTF8, "application/json")
			});
	}
}
