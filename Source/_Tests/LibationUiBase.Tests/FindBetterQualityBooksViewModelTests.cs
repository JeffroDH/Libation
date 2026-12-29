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
	private const string AacLcCodec = "mp4a.40.2";
	private const string XheAacCodec = "mp4a.40.42";
	private const string Ec3Codec = "ec+3";
	private const string Ac4Codec = "ac-4";
	private const string Fixture128 = "aac-lc-128k.m4b";
	private const string Fixture64 = "aac-lc-64k.m4b";
	private const string Fixture128Long = "aac-lc-128k-long.m4b";

	[TestMethod]
	public async Task ScanAsync_ValidSidecarMatchingHeader_UsesSidecarFormulaAndDoesNotFlagUnchangedBook()
	{
		var book = InsertBook("Unchanged Quality Book");
		var headerBitrate = await PlaceFixtureAndReadHeaderBitrateAsync(book, Fixture128);
		var sidecarBitrate = headerBitrate + 8; // xHE-AAC-style container overhead, still within 15%
		Assert.IsTrue(FindBetterQualityBooksViewModel.BitratesAgree(sidecarBitrate, headerBitrate));
		WriteSidecarBesideDefaultAudio(book, sidecarBitrate, AacLcCodec);

		var liveBitrate = sidecarBitrate;
		var bookVm = await ScanBookAtBitrateAsync(book, liveBitrate, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(sidecarBitrate, bookVm.Bitrate);
		Assert.AreEqual(liveBitrate, bookVm.AvailableBitrate);
		Assert.AreEqual("AAC-LC", bookVm.Codec);
		Assert.IsFalse(bookVm.IsSignificant);
		AssertMasterWouldNotNeedToDisagree(headerBitrate, liveBitrate, bookVm.IsSignificant);
	}

	[TestMethod]
	public async Task ScanAsync_HeaderLowerThanLiveByFifteenPercent_SidecarSuppressesMastersFalsePositive()
	{
		var book = InsertBook("False Positive Book");
		var headerBitrate = await PlaceFixtureAndReadHeaderBitrateAsync(book, Fixture128);
		var sidecarBitrate = (int)Math.Ceiling(headerBitrate * 1.08);
		var liveBitrate = (int)Math.Ceiling(headerBitrate * 1.16);
		Assert.IsTrue(liveBitrate / (double)headerBitrate >= 1.15, "master would flag this header/live pair");
		Assert.IsTrue(liveBitrate / (double)sidecarBitrate < 1.15, "sidecar comparison should not flag");
		WriteSidecarBesideDefaultAudio(book, sidecarBitrate, AacLcCodec);

		var bookVm = await ScanBookAtBitrateAsync(book, liveBitrate, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(sidecarBitrate, bookVm.Bitrate);
		Assert.IsFalse(bookVm.IsSignificant);
	}

	[TestMethod]
	public async Task ScanAsync_SavedMetadataWithHigherAvailableSize_ReportsSignificantUpgrade()
	{
		var book = InsertBook("Upgraded Size Book");
		var headerBitrate = await PlaceFixtureAndReadHeaderBitrateAsync(book, Fixture64);
		WriteSidecarBesideDefaultAudio(book, headerBitrate, AacLcCodec);

		var liveBitrate = headerBitrate * 2;
		var bookVm = await ScanBookAtBitrateAsync(book, liveBitrate, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(headerBitrate, bookVm.Bitrate);
		Assert.IsTrue(bookVm.IsSignificant);
		Assert.IsTrue(MasterWouldFlag(headerBitrate, liveBitrate));
	}

	[TestMethod]
	public async Task ScanAsync_SavedMetadataWithCodecUpgrade_UsesMappedCodecsAndDetectsUpgrade()
	{
		var book = InsertBook("Codec Upgrade Book");
		var headerBitrate = await PlaceFixtureAndReadHeaderBitrateAsync(book, Fixture64);
		WriteSidecarBesideDefaultAudio(book, headerBitrate, AacLcCodec);

		var liveBitrate = (int)Math.Ceiling(headerBitrate * 1.4);
		var bookVm = await ScanBookAtBitrateAsync(book, liveBitrate, XheAacCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual("AAC-LC", bookVm.Codec);
		Assert.AreEqual("xHE-AAC", bookVm.AvailableCodec);
		Assert.IsTrue(bookVm.IsSignificant);
	}

	[TestMethod]
	public async Task ScanAsync_StaleSidecarAfterUpgradeWithMetadataSavingOff_UsesHeaderAndDoesNotReflag()
	{
		var book = InsertBook("Metadata Saving Off Book");
		var headerBitrate = await PlaceFixtureAndReadHeaderBitrateAsync(book, Fixture128);
		WriteSidecarBesideDefaultAudio(book, 64, AacLcCodec);

		var liveBitrate = headerBitrate + 1;
		var bookVm = await ScanBookAtBitrateAsync(book, liveBitrate, AacLcCodec);

		AssertFinishedUpgradeIsNotReflagged(bookVm, headerBitrate, liveBitrate);
	}

	[TestMethod]
	public async Task ScanAsync_StaleSidecarWhenOverwriteExistingIsOff_UsesHeaderOfSuffixedFile()
	{
		var book = InsertBook("Overwrite Off Book");
		var asin = book.Book.AudibleProductId;
		var headerBitrate = await ReadFixtureHeaderBitrateAsync(book, Fixture128);
		var suffixed = Path.Combine(booksDir, $"{book.Book.Title} [{asin}] (1).m4b");
		CopyFixture(Fixture128, suffixed);
		File.WriteAllText(
			Path.Combine(booksDir, $"{book.Book.Title} [{asin}].metadata.json"),
			SavedMetadataJson(asin, SizeForBitrate(64, SampleRuntimeMs), SampleRuntimeMs, AacLcCodec));
		AudibleFileStorage.Audio.Refresh();

		var liveBitrate = headerBitrate + 1;
		var bookVm = await ScanBookAtBitrateAsync(book, liveBitrate, AacLcCodec);

		StringAssert.Contains(bookVm.FoundFile, "(1).m4b");
		AssertFinishedUpgradeIsNotReflagged(bookVm, headerBitrate, liveBitrate);
	}

	[TestMethod]
	public async Task ScanAsync_StaleExactSidecarWhenNewSidecarGotSuffix_UsesHeader()
	{
		var book = InsertBook("Deleted Old Audio Book");
		var asin = book.Book.AudibleProductId;
		var headerBitrate = await PlaceFixtureAndReadHeaderBitrateAsync(book, Fixture128);
		WriteSidecarBesideDefaultAudio(book, 64, AacLcCodec);
		File.WriteAllText(
			Path.Combine(booksDir, $"{book.Book.Title} [{asin}] (1).metadata.json"),
			SavedMetadataJson(asin, SizeForBitrate(headerBitrate, SampleRuntimeMs), SampleRuntimeMs, AacLcCodec));

		var liveBitrate = headerBitrate + 1;
		var bookVm = await ScanBookAtBitrateAsync(book, liveBitrate, AacLcCodec);

		AssertFinishedUpgradeIsNotReflagged(bookVm, headerBitrate, liveBitrate);
	}

	[TestMethod]
	public async Task ScanAsync_SidecarFromAnotherBookWithSharedTitlePrefix_IsIgnored()
	{
		var dune = InsertBook("Dune");
		var messiah = InsertBook("Dune Messiah");
		// Folder template still carries the ASIN so the scan can find the file; the file
		// template does not, which is the layout that made Dune.metadata.json look adjacent.
		var folder = Path.Combine(booksDir, $"Dune Messiah [{messiah.Book.AudibleProductId}]");
		Directory.CreateDirectory(folder);

		CopyFixture(Fixture128, Path.Combine(folder, "Dune Messiah.m4b"));
		File.WriteAllText(
			Path.Combine(folder, "Dune.metadata.json"),
			SavedMetadataJson(dune.Book.AudibleProductId, SizeForBitrate(64, SampleRuntimeMs), SampleRuntimeMs, AacLcCodec));
		AudibleFileStorage.Audio.Refresh();

		var headerBitrate = await ReadFixtureHeaderBitrateAsync(messiah, Fixture128);
		// Use a Dune sidecar that would otherwise agree with Messiah's header, so the ASIN
		// check is what keeps the scan from adopting another book's measurement.
		File.WriteAllText(
			Path.Combine(folder, "Dune.metadata.json"),
			SavedMetadataJson(dune.Book.AudibleProductId, SizeForBitrate(headerBitrate + 8, SampleRuntimeMs), SampleRuntimeMs, AacLcCodec));

		var liveBitrate = headerBitrate + 1;
		var bookVm = await ScanBookAtBitrateAsync(messiah, liveBitrate, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(headerBitrate, bookVm.Bitrate);
		Assert.AreNotEqual(headerBitrate + 8, bookVm.Bitrate);
		Assert.IsFalse(bookVm.IsSignificant);
		Assert.IsFalse(MasterWouldFlag(headerBitrate, liveBitrate));
	}

	[TestMethod]
	public async Task ScanAsync_ExactStemSidecarWinsOverAsinNamedNeighbor()
	{
		var book = InsertBook("Exact Stem Book");
		var asin = book.Book.AudibleProductId;
		var folder = Path.Combine(booksDir, $"Exact Stem Book [{asin}]");
		Directory.CreateDirectory(folder);
		CopyFixture(Fixture128, Path.Combine(folder, "Exact Stem Book.m4b"));
		AudibleFileStorage.Audio.Refresh();

		var headerBitrate = await ReadFixtureHeaderBitrateAsync(book, Fixture128);
		File.WriteAllText(
			Path.Combine(folder, "Exact Stem Book.metadata.json"),
			SavedMetadataJson(asin, SizeForBitrate(headerBitrate, SampleRuntimeMs), SampleRuntimeMs, AacLcCodec));
		File.WriteAllText(
			Path.Combine(folder, $"Neighbor [{asin}].metadata.json"),
			SavedMetadataJson(asin, SizeForBitrate(headerBitrate + 8, SampleRuntimeMs), SampleRuntimeMs, AacLcCodec));

		var bookVm = await ScanBookAtBitrateAsync(book, headerBitrate, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(headerBitrate, bookVm.Bitrate);
		Assert.AreNotEqual(headerBitrate + 8, bookVm.Bitrate);
		Assert.IsFalse(bookVm.IsSignificant);
	}

	[TestMethod]
	public async Task ScanAsync_MissingMetadataAndNoFile_FallsBackToLastDownloadedFormat()
	{
		var book = InsertBook("No Metadata Book");
		var bookVm = await ScanBookAtBitrateAsync(book, 128, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(book.Book.UserDefinedItem.LastDownloadedFormat!.BitRate, bookVm.Bitrate);
		Assert.AreEqual("AAC-LC", bookVm.Codec);
		StringAssert.Contains(bookVm.FoundFile, "Last Downloaded");
	}

	[TestMethod]
	public async Task ScanAsync_ReadableHeaderWithoutSidecar_UsesHeader()
	{
		var book = InsertBook("Header Only Book");
		var headerBitrate = await PlaceFixtureAndReadHeaderBitrateAsync(book, Fixture128);

		var bookVm = await ScanBookAtBitrateAsync(book, headerBitrate, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(headerBitrate, bookVm.Bitrate);
		Assert.AreEqual("AAC-LC", bookVm.Codec);
		Assert.IsFalse(bookVm.IsSignificant);
	}

	[TestMethod]
	public async Task ScanAsync_UnreadableHeader_FailsLikeMasterAndDoesNotFlag()
	{
		var book = InsertBook("Unreadable Header Book");
		var path = Path.Combine(booksDir, $"{book.Book.Title} [{book.Book.AudibleProductId}].m4b");
		File.WriteAllBytes(path, [0, 1, 2, 3]);
		File.WriteAllText(
			Path.ChangeExtension(path, ".metadata.json"),
			SavedMetadataJson(book.Book.AudibleProductId, SizeForBitrate(64, SampleRuntimeMs), SampleRuntimeMs, AacLcCodec));
		AudibleFileStorage.Audio.Refresh();

		var bookVm = await ScanBookAtBitrateAsync(book, 128, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Failed, bookVm.ScanStatus);
		Assert.IsFalse(bookVm.IsSignificant);
	}

	[TestMethod]
	public async Task ScanAsync_MalformedMetadata_FallsBackToHeader()
	{
		var book = InsertBook("Malformed Metadata Book");
		var headerBitrate = await PlaceFixtureAndReadHeaderBitrateAsync(book, Fixture128);
		File.WriteAllText(Path.ChangeExtension(DefaultAudioPath(book), ".metadata.json"), "{ this is not json");

		var bookVm = await ScanBookAtBitrateAsync(book, headerBitrate, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(headerBitrate, bookVm.Bitrate);
		Assert.AreEqual("AAC-LC", bookVm.Codec);
	}

	[TestMethod]
	[DataRow("""{ "title": "No quality fields" }""")]
	[DataRow("""{ "ContentReference": { "content_size_in_bytes": 32000000, "codec": "mp4a.40.2" } }""")]
	[DataRow("""{ "ChapterInfo": { "runtime_length_ms": 3600000 } }""")]
	[DataRow("""{ "ContentReference": { "codec": "mp4a.40.2" }, "ChapterInfo": { "runtime_length_ms": 3600000 } }""")]
	[DataRow("""{ "ContentReference": { "content_size_in_bytes": 32000000, "codec": "mp4a.40.2" }, "ChapterInfo": { } }""")]
	public async Task ScanAsync_IncompleteMetadata_FallsBackToHeader(string metadataJson)
	{
		var book = InsertBook("Incomplete Metadata " + metadataJson.GetHashCode());
		var headerBitrate = await PlaceFixtureAndReadHeaderBitrateAsync(book, Fixture128);
		File.WriteAllText(Path.ChangeExtension(DefaultAudioPath(book), ".metadata.json"), metadataJson);

		var bookVm = await ScanBookAtBitrateAsync(book, headerBitrate, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(headerBitrate, bookVm.Bitrate);
	}

	[TestMethod]
	[DataRow(0L, 3600000L)]
	[DataRow(-10L, 3600000L)]
	[DataRow(32000000L, 0L)]
	[DataRow(32000000L, -5L)]
	public async Task ScanAsync_NonPositiveSidecarValues_FallsBackToHeader(long size, long runtimeMs)
	{
		var book = InsertBook($"NonPositive {size} {runtimeMs}");
		var headerBitrate = await PlaceFixtureAndReadHeaderBitrateAsync(book, Fixture128);
		File.WriteAllText(
			Path.ChangeExtension(DefaultAudioPath(book), ".metadata.json"),
			SavedMetadataJson(book.Book.AudibleProductId, size, runtimeMs, AacLcCodec));

		var bookVm = await ScanBookAtBitrateAsync(book, headerBitrate, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(headerBitrate, bookVm.Bitrate);
	}

	[TestMethod]
	[DataRow(0L, 3600000L)]
	[DataRow(-10L, 3600000L)]
	[DataRow(32000000L, 0L)]
	[DataRow(32000000L, -5L)]
	public async Task ScanAsync_NonPositiveLiveSizeOrRuntime_FailsWithoutFlagging(long size, long runtimeMs)
	{
		var book = InsertBook($"Live NonPositive {size} {runtimeMs}");
		await PlaceFixtureAndReadHeaderBitrateAsync(book, Fixture128);

		var bookVm = await ScanBookAsync(book, size, runtimeMs, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Failed, bookVm.ScanStatus);
		Assert.IsFalse(bookVm.IsSignificant);
	}

	[TestMethod]
	public async Task ScanAsync_MultiPartFiles_UsesBookLevelMetadataBesideTheParts()
	{
		var book = InsertBook("Split Chapter Book");
		var asin = book.Book.AudibleProductId;
		var folder = Path.Combine(booksDir, $"Split Chapter Book [{asin}]");
		Directory.CreateDirectory(folder);

		CopyFixture(Fixture128, Path.Combine(folder, $"Split Chapter Book [{asin}] - 01 - Opening.m4b"));
		CopyFixture(Fixture128Long, Path.Combine(folder, $"Split Chapter Book [{asin}] - 02 - Chapter.m4b"));
		var headerBitrate = await ReadFixtureHeaderBitrateAsync(book, Fixture128Long);
		File.WriteAllText(
			Path.Combine(folder, $"Split Chapter Book [{asin}].metadata.json"),
			SavedMetadataJson(asin, SizeForBitrate(headerBitrate, SampleRuntimeMs), SampleRuntimeMs, AacLcCodec));
		AudibleFileStorage.Audio.Refresh();

		var bookVm = await ScanBookAtBitrateAsync(book, headerBitrate, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(headerBitrate, bookVm.Bitrate);
		Assert.AreEqual(bookVm.Bitrate, bookVm.AvailableBitrate);
		Assert.IsFalse(bookVm.IsSignificant);
		StringAssert.Contains(bookVm.FoundFile, "02 - Chapter.m4b");
	}

	[TestMethod]
	public async Task ScanAsync_SidecarMoreThanFifteenPercentAboveHeader_UsesHeaderAndStillFindsUpgrade()
	{
		var book = InsertBook("Wide Sidecar Gap Book");
		var headerBitrate = await PlaceFixtureAndReadHeaderBitrateAsync(book, Fixture64);
		var sidecarBitrate = headerBitrate * 2;
		Assert.IsFalse(FindBetterQualityBooksViewModel.BitratesAgree(sidecarBitrate, headerBitrate));
		WriteSidecarBesideDefaultAudio(book, sidecarBitrate, AacLcCodec);

		var liveBitrate = sidecarBitrate;
		var bookVm = await ScanBookAtBitrateAsync(book, liveBitrate, AacLcCodec);

		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(headerBitrate, bookVm.Bitrate);
		Assert.IsTrue(bookVm.IsSignificant);
		Assert.IsTrue(MasterWouldFlag(headerBitrate, liveBitrate));
	}

	[TestMethod]
	public async Task ScanAsync_CodecMismatchBetweenSidecarAndHeader_UsesHeader()
	{
		var book = InsertBook("Codec Mismatch Book");
		var headerBitrate = await PlaceFixtureAndReadHeaderBitrateAsync(book, Fixture128);
		WriteSidecarBesideDefaultAudio(book, headerBitrate, XheAacCodec);

		var bookVm = await ScanBookAtBitrateAsync(book, headerBitrate, AacLcCodec);

		Assert.AreEqual(headerBitrate, bookVm.Bitrate);
		Assert.AreEqual("AAC-LC", bookVm.Codec);
	}

	[TestMethod]
	public async Task ScanAsync_SidecarLowerThanHeaderWithinFifteenPercent_UsesHeaderSoMasterBoundaryIsPreserved()
	{
		var book = InsertBook("Lower Sidecar Book");
		var headerBitrate = await PlaceFixtureAndReadHeaderBitrateAsync(book, Fixture128);
		var sidecarBitrate = headerBitrate - 2; // AC-4-style understatement, still within 15%
		Assert.IsTrue(FindBetterQualityBooksViewModel.BitratesAgree(sidecarBitrate, headerBitrate));
		WriteSidecarBesideDefaultAudio(book, sidecarBitrate, AacLcCodec);

		var liveBitrate = (int)Math.Floor(headerBitrate * 1.14);
		Assert.IsFalse(MasterWouldFlag(headerBitrate, liveBitrate));
		Assert.IsTrue(liveBitrate / (double)sidecarBitrate >= 1.15, "using the lower sidecar would add a flag master would not");

		var bookVm = await ScanBookAtBitrateAsync(book, liveBitrate, AacLcCodec);

		Assert.AreEqual(headerBitrate, bookVm.Bitrate);
		Assert.IsFalse(bookVm.IsSignificant);
	}

	[TestMethod]
	public async Task ScanAsync_DoesNotFlagBooksMasterWouldNotFlag()
	{
		var cases = new (string title, string fixture, int sidecarDelta, double liveFactor)[]
		{
			("Boundary Unchanged", Fixture128, 0, 1.00),
			("Boundary Below", Fixture128, 8, 1.10),
			("Boundary Stale", Fixture128, -60, 1.01),
			("Boundary Lower Sidecar", Fixture128, -2, 1.14),
			("Boundary Real Upgrade", Fixture64, 0, 2.00),
		};

		foreach (var (title, fixture, sidecarDelta, liveFactor) in cases)
		{
			var book = InsertBook(title);
			var headerBitrate = await PlaceFixtureAndReadHeaderBitrateAsync(book, fixture);
			var sidecarBitrate = Math.Max(1, headerBitrate + sidecarDelta);
			WriteSidecarBesideDefaultAudio(book, sidecarBitrate, AacLcCodec);
			var liveBitrate = Math.Max(1, (int)Math.Round(headerBitrate * liveFactor));

			var bookVm = await ScanBookAtBitrateAsync(book, liveBitrate, AacLcCodec);

			Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus, title);
			if (bookVm.IsSignificant)
				Assert.IsTrue(MasterWouldFlag(headerBitrate, liveBitrate), $"{title}: flagged a book master would not");
		}
	}

	[TestMethod]
	public void FindAdjacentMetadataFile_IgnoresUnrelatedMetadataInTheSameDirectory()
	{
		var folder = Path.Combine(booksDir, "Shared Folder");
		Directory.CreateDirectory(folder);
		var audioPath = Path.Combine(folder, "Target Book [B00TARGET1].m4b");
		File.WriteAllBytes(audioPath, [0]);
		File.WriteAllText(Path.Combine(folder, "Other Book [B00OTHER99].metadata.json"), SavedMetadataJson("B00OTHER99", 1, 1, AacLcCodec));
		File.WriteAllText(Path.Combine(folder, "notes.metadata.json"), SavedMetadataJson("B00NOTES01", 1, 1, AacLcCodec));

		Assert.IsNull(FindBetterQualityBooksViewModel.FindAdjacentMetadataFile(audioPath, "B00TARGET1"));
	}

	[TestMethod]
	public void FindAdjacentMetadataFile_PrefersExactStemMatch()
	{
		var folder = Path.Combine(booksDir, "Named Folder");
		Directory.CreateDirectory(folder);
		var audioPath = Path.Combine(folder, "Custom Name [B00TARGET1].m4b");
		File.WriteAllBytes(audioPath, [0]);
		var sameStem = Path.Combine(folder, "Custom Name [B00TARGET1].metadata.json");
		File.WriteAllText(sameStem, SavedMetadataJson("B00TARGET1", SizeForBitrate(125, SampleRuntimeMs), SampleRuntimeMs, AacLcCodec));
		File.WriteAllText(Path.Combine(folder, "Other [B00TARGET1] extra.metadata.json"), SavedMetadataJson("B00TARGET1", 1, 1, AacLcCodec));

		Assert.AreEqual(sameStem, FindBetterQualityBooksViewModel.FindAdjacentMetadataFile(audioPath, "B00TARGET1"));

		var noAsinAudio = Path.Combine(folder, "Exact Stem Book.m4b");
		File.WriteAllBytes(noAsinAudio, [0]);
		var exact = Path.Combine(folder, "Exact Stem Book.metadata.json");
		File.WriteAllText(exact, SavedMetadataJson("B00TARGET1", SizeForBitrate(125, SampleRuntimeMs), SampleRuntimeMs, AacLcCodec));
		File.WriteAllText(Path.Combine(folder, "Neighbor [B00TARGET1].metadata.json"), SavedMetadataJson("B00TARGET1", 1, 1, AacLcCodec));
		Assert.AreEqual(exact, FindBetterQualityBooksViewModel.FindAdjacentMetadataFile(noAsinAudio, "B00TARGET1"));
	}

	[TestMethod]
	public void FindAdjacentMetadataFile_PrefixMatchAloneDoesNotProveOwnership()
	{
		var folder = Path.Combine(booksDir, "Prefix Folder");
		Directory.CreateDirectory(folder);
		var audioPath = Path.Combine(folder, "Dune Messiah.m4b");
		File.WriteAllBytes(audioPath, [0]);
		var duneSidecar = Path.Combine(folder, "Dune.metadata.json");
		File.WriteAllText(duneSidecar, SavedMetadataJson("B00DUNE001", SizeForBitrate(64, SampleRuntimeMs), SampleRuntimeMs, AacLcCodec));

		Assert.AreEqual(duneSidecar, FindBetterQualityBooksViewModel.FindAdjacentMetadataFile(audioPath, "B00MESSIAH"));
		Assert.IsFalse(FindBetterQualityBooksViewModel.TryReadSavedDownloadQuality(audioPath, "B00MESSIAH", out _, out _));
	}

	[TestMethod]
	public void TryReadSavedDownloadQuality_ReadsLibationMetadataShape()
	{
		var audioPath = Path.Combine(booksDir, "Shape [B00SHAPE01].m4b");
		File.WriteAllBytes(audioPath, [0]);
		File.WriteAllText(
			Path.ChangeExtension(audioPath, ".metadata.json"),
			SavedMetadataJson("B00SHAPE01", SizeForBitrate(69, SampleRuntimeMs), SampleRuntimeMs, XheAacCodec));

		Assert.IsTrue(FindBetterQualityBooksViewModel.TryReadSavedDownloadQuality(audioPath, "B00SHAPE01", out var bitrate, out var codec));
		Assert.AreEqual(69, bitrate);
		Assert.AreEqual("xHE-AAC", codec);
	}

	[TestMethod]
	public void TryReadSavedDownloadQuality_RejectsMismatchedAsin()
	{
		var audioPath = Path.Combine(booksDir, "Asin [B00SHAPE01].m4b");
		File.WriteAllBytes(audioPath, [0]);
		File.WriteAllText(
			Path.ChangeExtension(audioPath, ".metadata.json"),
			SavedMetadataJson("B00OTHER99", SizeForBitrate(69, SampleRuntimeMs), SampleRuntimeMs, AacLcCodec));

		Assert.IsFalse(FindBetterQualityBooksViewModel.TryReadSavedDownloadQuality(audioPath, "B00SHAPE01", out _, out _));
	}

	[TestMethod]
	public void TryReadSavedDownloadQuality_AcceptsContentReferenceAsinWhenTopLevelAsinIsMissing()
	{
		var audioPath = Path.Combine(booksDir, "CrAsin [B00SHAPE01].m4b");
		File.WriteAllBytes(audioPath, [0]);
		File.WriteAllText(Path.ChangeExtension(audioPath, ".metadata.json"), $$"""
			{
				"ChapterInfo": { "runtime_length_ms": {{SampleRuntimeMs}} },
				"ContentReference": {
					"asin": "B00SHAPE01",
					"content_size_in_bytes": {{SizeForBitrate(69, SampleRuntimeMs)}},
					"codec": "{{AacLcCodec}}"
				}
			}
			""");

		Assert.IsTrue(FindBetterQualityBooksViewModel.TryReadSavedDownloadQuality(audioPath, "B00SHAPE01", out var bitrate, out var codec));
		Assert.AreEqual(69, bitrate);
		Assert.AreEqual("AAC-LC", codec);
	}

	[TestMethod]
	[DataRow(AacLcCodec, "AAC-LC")]
	[DataRow(XheAacCodec, "xHE-AAC")]
	[DataRow(Ec3Codec, "EC-3")]
	[DataRow(Ac4Codec, "AC-4")]
	public void MapCodecString_MapsEveryCodecLibationWrites(string codec, string expected)
		=> Assert.AreEqual(expected, FindBetterQualityBooksViewModel.MapCodecString(codec));

	[TestMethod]
	public void EstimateBitrateKbps_MatchesLiveMetadataFormula()
	{
		const long size = 32_000_000;
		Assert.AreEqual(
			(int)(size / 1024d * 1000 / SampleRuntimeMs * 8),
			FindBetterQualityBooksViewModel.EstimateBitrateKbps(size, SampleRuntimeMs));
	}

	[TestMethod]
	public void CanUseSidecarBitrate_RequiresMatchingCodecAgreementAndSidecarNotBelowHeader()
	{
		var header = new AudioFormat(Codec.AAC_LC, 125, 44100, 2);
		Assert.IsTrue(FindBetterQualityBooksViewModel.CanUseSidecarBitrate(125, "AAC-LC", header));
		Assert.IsTrue(FindBetterQualityBooksViewModel.CanUseSidecarBitrate(133, "AAC-LC", header));
		Assert.IsFalse(FindBetterQualityBooksViewModel.CanUseSidecarBitrate(123, "AAC-LC", header));
		Assert.IsFalse(FindBetterQualityBooksViewModel.CanUseSidecarBitrate(64, "AAC-LC", header));
		Assert.IsFalse(FindBetterQualityBooksViewModel.CanUseSidecarBitrate(125, "xHE-AAC", header));
		Assert.IsFalse(FindBetterQualityBooksViewModel.CanUseSidecarBitrate(160, "AAC-LC", header));
	}

	private async Task<BookDataViewModel> ScanBookAtBitrateAsync(LibraryBook book, int availableBitrate, string availableCodec)
		=> await ScanBookAsync(book, SizeForBitrate(availableBitrate, SampleRuntimeMs), SampleRuntimeMs, availableCodec);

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

	private async Task<int> PlaceFixtureAndReadHeaderBitrateAsync(LibraryBook book, string fixtureName)
	{
		CopyFixture(fixtureName, DefaultAudioPath(book));
		AudibleFileStorage.Audio.Refresh();
		return await ReadHeaderBitrateFromScanAsync(book);
	}

	private async Task<int> ReadFixtureHeaderBitrateAsync(LibraryBook book, string fixtureName)
	{
		var probe = InsertBook("Header Probe " + fixtureName + Guid.NewGuid().ToString("N")[..8]);
		CopyFixture(fixtureName, DefaultAudioPath(probe));
		AudibleFileStorage.Audio.Refresh();
		return await ReadHeaderBitrateFromScanAsync(probe);
	}

	private async Task<int> ReadHeaderBitrateFromScanAsync(LibraryBook book)
	{
		var bookVm = await ScanBookAtBitrateAsync(book, 128, AacLcCodec);
		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.IsTrue(bookVm.Bitrate > 0);
		return bookVm.Bitrate;
	}

	private void WriteSidecarBesideDefaultAudio(LibraryBook book, int bitrate, string codec)
	{
		File.WriteAllText(
			Path.ChangeExtension(DefaultAudioPath(book), ".metadata.json"),
			SavedMetadataJson(book.Book.AudibleProductId, SizeForBitrate(bitrate, SampleRuntimeMs), SampleRuntimeMs, codec));
	}

	private string DefaultAudioPath(LibraryBook book)
		=> Path.Combine(booksDir, $"{book.Book.Title} [{book.Book.AudibleProductId}].m4b");

	private static void CopyFixture(string fixtureName, string destination)
		=> File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixtureName), destination, overwrite: true);

	private static void AssertFinishedUpgradeIsNotReflagged(BookDataViewModel bookVm, int headerBitrate, int liveBitrate)
	{
		Assert.AreEqual(ProcessBookStatus.Completed, bookVm.ScanStatus);
		Assert.AreEqual(headerBitrate, bookVm.Bitrate);
		Assert.AreNotEqual(64, bookVm.Bitrate);
		Assert.IsFalse(bookVm.IsSignificant);
		Assert.IsFalse(MasterWouldFlag(headerBitrate, liveBitrate));
	}

	private static void AssertMasterWouldNotNeedToDisagree(int headerBitrate, int liveBitrate, bool flagged)
	{
		if (flagged)
			Assert.IsTrue(MasterWouldFlag(headerBitrate, liveBitrate));
	}

	private static bool MasterWouldFlag(int headerBitrate, int liveBitrate)
		=> liveBitrate / (double)headerBitrate >= 1.15;

	private static long SizeForBitrate(int bitrateKbps, long runtimeMs)
	{
		var guess = Math.Max(1, (long)(bitrateKbps * 1024d * runtimeMs / 8000d));
		for (var delta = 0; delta < 16_384; delta++)
		{
			foreach (var size in new[] { guess + delta, guess - delta })
			{
				if (size > 0 && FindBetterQualityBooksViewModel.EstimateBitrateKbps(size, runtimeMs) == bitrateKbps)
					return size;
			}
		}

		Assert.Fail($"Could not find a content size that estimates to {bitrateKbps} kbps.");
		return 0;
	}

	private static string SavedMetadataJson(string asin, long size, long runtimeMs, string codec)
		=> $$"""
			{
				"asin": "{{asin}}",
				"title": "Saved Book",
				"ChapterInfo": { "runtime_length_ms": {{runtimeMs}} },
				"ContentReference": {
					"asin": "{{asin}}",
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
