using AudibleApi.Common;
using DataLayer;
using LibationFileManager;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;

namespace FileLiberator.Tests;

[TestClass]
[DoNotParallelize]
public class MaximumFileDurationTests
{
	private string root = string.Empty;

	[TestInitialize]
	public void Initialize()
	{
		root = Directory.CreateTempSubdirectory(nameof(MaximumFileDurationTests)).FullName;
		File.WriteAllText(Path.Combine(root, "AccountsSettings.json"), """{"Accounts":[]}""");
		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, root);

		var config = Configuration.CreateMockInstance();
		config.SplitFilesByChapter = true;
		config.MaximumFileDuration = 100;
	}

	[TestCleanup]
	public void Cleanup()
	{
		Configuration.RestoreSingletonInstance();
		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, null);
		Directory.Delete(root, recursive: true);
	}

	/// <summary>The options for a book whose chapters have these lengths, in seconds.</summary>
	private static DownloadOptions OptionsFor(params int[] chapterSeconds)
	{
		var chapters = chapterSeconds
			.Select((seconds, i) => new Chapter
			{
				Title = $"Chapter {i + 1}",
				StartOffsetMs = chapterSeconds.Take(i).Sum() * 1000L,
				StartOffsetSec = chapterSeconds.Take(i).Sum(),
				LengthMs = seconds * 1000L
			})
			.ToArray();

		var license = DownloadOptions.LicenseInfo.Create(new ContentLicense
		{
			DrmType = DrmType.Adrm,
			ContentMetadata = new ContentMetadata
			{
				ContentReference = new ContentReference { Acr = "", Asin = "", Codec = "", ContentFormat = "", Marketplace = "", Sku = "", Tempo = "", Version = "" },
				ContentUrl = new ContentUrl { OfflineUrl = "https://example.com/book.aaxc" },
				ChapterInfo = new ChapterInfo { Chapters = chapters, RuntimeLengthMs = chapterSeconds.Sum() * 1000L }
			}
		});

		var book = new Book(new AudibleProductId("B0MAXDUR01"), "Title", "", "", 1, DataLayer.ContentType.Product, [new Contributor("Author")], [new Contributor("Narrator")], "us");
		return DownloadOptions.BuildDownloadOptions(new LibraryBook(book, DateTime.Now, "account"), Configuration.Instance, license);
	}

	[TestMethod]
	public void only_chapters_over_the_limit_are_split_and_into_equal_parts()
	{
		var options = OptionsFor(100, 201, 30);

		DownloadDecryptBook.FitChaptersToAudio(options, TimeSpan.FromSeconds(331), options.SplitIntoFiles);

		CollectionAssert.AreEqual(
			new[]
			{
				("Chapter 1", 0d, 100d),
				("Chapter 2 (Part 1 of 3)", 100d, 67d),
				("Chapter 2 (Part 2 of 3)", 167d, 67d),
				("Chapter 2 (Part 3 of 3)", 234d, 67d),
				("Chapter 3", 301d, 30d)
			},
			options.ChapterInfo.Select(c => (c.Title, c.StartOffset.TotalSeconds, c.Duration.TotalSeconds)).ToArray());
	}

	/// <summary>Audible's chapters can end before the audio does, and the last one is then made longer.</summary>
	[TestMethod]
	public void the_last_file_stays_within_the_limit_when_the_audio_outlasts_the_chapters()
	{
		var options = OptionsFor(90, 90);

		DownloadDecryptBook.FitChaptersToAudio(options, TimeSpan.FromSeconds(400), options.SplitIntoFiles);

		Assert.AreEqual(TimeSpan.FromSeconds(400), options.ChapterInfo.EndOffset);
		Assert.IsTrue(options.ChapterInfo.All(c => c.Duration <= TimeSpan.FromSeconds(100)));
	}

	[TestMethod]
	public void chapters_are_untouched_without_a_limit_and_fixups()
	{
		Configuration.Instance.MaximumFileDuration = 0;
		Configuration.Instance.AllowLibationFixup = false;
		var options = OptionsFor(90, 250);
		var before = options.ChapterInfo.ToArray();

		DownloadDecryptBook.FitChaptersToAudio(options, TimeSpan.FromSeconds(400), options.SplitIntoFiles);

		CollectionAssert.AreEqual(before, options.ChapterInfo.ToArray());
	}

	[TestMethod]
	[DataRow(100, 101, true)]
	[DataRow(100, 100, false)]
	[DataRow(0, 101, false)]
	public void a_book_with_one_chapter_is_only_split_when_it_is_over_the_limit(int limit, int chapterSeconds, bool expected)
	{
		Configuration.Instance.MaximumFileDuration = limit;

		var options = OptionsFor(chapterSeconds);

		Assert.AreEqual(expected, options.SplitIntoFiles);
		Assert.AreEqual(1, options.ChapterInfo.Count);
	}
}
