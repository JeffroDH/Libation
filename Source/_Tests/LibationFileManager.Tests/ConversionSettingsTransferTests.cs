using AAXClean;
using AaxDecrypter;
using AssertionHelper;
using FileManager;
using LibationFileManager;
using LibationFileManager.Templates;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ConversionSettingsTransferTests;

[TestClass]
[DoNotParallelize]
public class ConversionSettingsTransferTests
{
	private char[] _savedAdditionalInvalidFilenameCharacters = [];

	[TestInitialize]
	public void Initialize()
		=> _savedAdditionalInvalidFilenameCharacters = ReplacementCharacters.AdditionalInvalidFilenameCharacters;

	[TestCleanup]
	public void Cleanup()
	{
		ReplacementCharacters.AdditionalInvalidFilenameCharacters = _savedAdditionalInvalidFilenameCharacters;
		Configuration.RestoreSingletonInstance();
	}

	private static ReplacementCharacters CreateReplacements()
	{
		var entries = ReplacementCharacters.Default(ntfs: OperatingSystem.IsWindows()).Replacements
			.Select(r => new Replacement(r.CharacterToReplace, r.ReplacementString, r.Description) { Mandatory = r.Mandatory })
			.ToList();
		entries.Add(new Replacement('%', "pct", "Percent"));
		return new ReplacementCharacters { Replacements = entries };
	}

	private static void SetDistinctValues(Configuration config)
	{
		config.FolderTemplate = "<author>/<title> [<id>]";
		config.FileTemplate = "<title> - <author> [<id>]";
		config.ChapterFileTemplate = "<title> [<id>] - <ch# 0> - <ch title>";
		config.ChapterTitleTemplate = "<ch#>: <ch title>";
		config.ReplacementCharacters = CreateReplacements();
		config.FileDownloadQuality = Configuration.DownloadQuality.Normal;
		config.AllowLibationFixup = true;
		config.CreateCueSheet = true;
		config.RetainAaxFile = true;
		config.SplitFilesByChapter = true;
		config.MinimumFileDuration = 17;
		config.MaximumFileDuration = 95;
		config.MergeOpeningAndEndCredits = true;
		config.StripUnabridged = true;
		config.UseBookDescriptionAsComment = true;
		config.StripAudibleBrandAudio = true;
		config.UseWidevine = true;
		config.Request_xHE_AAC = true;
		config.DecryptToLossy = true;
		config.MoveMoovToBeginning = true;
		config.MaxSampleRate = SampleRate.Hz_22050;
		config.LameTargetBitrate = true;
		config.LameEncoderQuality = NAudio.Lame.EncoderQuality.Fast;
		config.LameDownsampleMono = false;
		config.LameBitrate = 128;
		config.LameConstantBitrate = true;
		config.LameMatchSourceBR = false;
		config.LameVBRQuality = 7;
		config.DownloadCoverArt = true;
		config.CombineNestedChapterTitles = true;
		config.DownloadClipsBookmarks = true;
		config.ClipsBookmarksFileFormat = Configuration.ClipBookmarkFormat.Json;
		config.CreationTime = Configuration.DateTimeSource.Published;
		config.LastWriteTime = Configuration.DateTimeSource.Added;
		config.SaveMetadataToFile = true;
		config.UseCoverAsFolderIcon = true;
	}

	private static Configuration CreateConfigWithSettings()
	{
		var config = Configuration.CreateMockInstance();
		SetDistinctValues(config);
		return config;
	}

	private static JObject ExportJObject(Configuration config)
		=> JObject.Parse(ConversionSettingsTransfer.ExportToJson(config));

	private static JObject CreateRootWithSettings(JObject settings)
		=> new()
		{
			["format"] = ConversionSettingsTransfer.FormatName,
			["version"] = ConversionSettingsTransfer.FormatVersion,
			["settings"] = settings
		};

	private static void SimulateNtfsInvalidFilenameCharacters()
		=> ReplacementCharacters.AdditionalInvalidFilenameCharacters = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

	private static void AssertAllValues(Configuration expected, Configuration actual)
	{
		Assert.AreEqual(expected.FolderTemplate, actual.FolderTemplate);
		Assert.AreEqual(expected.FileTemplate, actual.FileTemplate);
		Assert.AreEqual(expected.ChapterFileTemplate, actual.ChapterFileTemplate);
		Assert.AreEqual(expected.ChapterTitleTemplate, actual.ChapterTitleTemplate);
		Assert.AreEqual(expected.ReplacementCharacters, actual.ReplacementCharacters);
		Assert.AreEqual(expected.FileDownloadQuality, actual.FileDownloadQuality);
		Assert.AreEqual(expected.AllowLibationFixup, actual.AllowLibationFixup);
		Assert.AreEqual(expected.CreateCueSheet, actual.CreateCueSheet);
		Assert.AreEqual(expected.RetainAaxFile, actual.RetainAaxFile);
		Assert.AreEqual(expected.SplitFilesByChapter, actual.SplitFilesByChapter);
		Assert.AreEqual(expected.MinimumFileDuration, actual.MinimumFileDuration);
		Assert.AreEqual(expected.MaximumFileDuration, actual.MaximumFileDuration);
		Assert.AreEqual(expected.MergeOpeningAndEndCredits, actual.MergeOpeningAndEndCredits);
		Assert.AreEqual(expected.StripUnabridged, actual.StripUnabridged);
		Assert.AreEqual(expected.UseBookDescriptionAsComment, actual.UseBookDescriptionAsComment);
		Assert.AreEqual(expected.StripAudibleBrandAudio, actual.StripAudibleBrandAudio);
		Assert.AreEqual(expected.UseWidevine, actual.UseWidevine);
		Assert.AreEqual(expected.Request_xHE_AAC, actual.Request_xHE_AAC);
		Assert.AreEqual(expected.DecryptToLossy, actual.DecryptToLossy);
		Assert.AreEqual(expected.MoveMoovToBeginning, actual.MoveMoovToBeginning);
		Assert.AreEqual(expected.MaxSampleRate, actual.MaxSampleRate);
		Assert.AreEqual(expected.LameTargetBitrate, actual.LameTargetBitrate);
		Assert.AreEqual(expected.LameEncoderQuality, actual.LameEncoderQuality);
		Assert.AreEqual(expected.LameDownsampleMono, actual.LameDownsampleMono);
		Assert.AreEqual(expected.LameBitrate, actual.LameBitrate);
		Assert.AreEqual(expected.LameConstantBitrate, actual.LameConstantBitrate);
		Assert.AreEqual(expected.LameMatchSourceBR, actual.LameMatchSourceBR);
		Assert.AreEqual(expected.LameVBRQuality, actual.LameVBRQuality);
		Assert.AreEqual(expected.DownloadCoverArt, actual.DownloadCoverArt);
		Assert.AreEqual(expected.CombineNestedChapterTitles, actual.CombineNestedChapterTitles);
		Assert.AreEqual(expected.DownloadClipsBookmarks, actual.DownloadClipsBookmarks);
		Assert.AreEqual(expected.ClipsBookmarksFileFormat, actual.ClipsBookmarksFileFormat);
		Assert.AreEqual(expected.CreationTime, actual.CreationTime);
		Assert.AreEqual(expected.LastWriteTime, actual.LastWriteTime);
		Assert.AreEqual(expected.SaveMetadataToFile, actual.SaveMetadataToFile);
		Assert.AreEqual(expected.UseCoverAsFolderIcon, actual.UseCoverAsFolderIcon);
	}

	private static void AssertImportRejected(string expectedMessagePart, Action<JObject> tamper)
	{
		var source = CreateConfigWithSettings();
		var root = ExportJObject(source);
		tamper(root);

		var target = CreateConfigWithSettings();
		var before = ConversionSettingsTransfer.ExportToJson(target);

		var ex = Assert.ThrowsExactly<InvalidConversionSettingsException>(
			() => ConversionSettingsTransfer.ImportFromJson(target, root.ToString()));

		StringAssert.Contains(ex.Message, expectedMessagePart);
		Assert.AreEqual(before, ConversionSettingsTransfer.ExportToJson(target), "Invalid import must not modify any setting.");
	}

	[TestMethod]
	public void Export_WritesVersionedFormat()
	{
		var root = ExportJObject(CreateConfigWithSettings());

		Assert.AreEqual(ConversionSettingsTransfer.FormatName, (string?)root["format"]);
		Assert.AreEqual(ConversionSettingsTransfer.FormatVersion, (int?)root["version"]);
		Assert.IsNotNull(root["settings"] as JObject);
	}

	[TestMethod]
	public void RoundTrip_AllSettings()
	{
		var source = CreateConfigWithSettings();
		var json = ConversionSettingsTransfer.ExportToJson(source);

		var target = Configuration.CreateMockInstance();
		ConversionSettingsTransfer.ImportFromJson(target, json);

		AssertAllValues(source, target);
	}

	[TestMethod]
	public void RoundTrip_Defaults()
	{
		var source = Configuration.CreateMockInstance();
		var json = ConversionSettingsTransfer.ExportToJson(source);

		var target = Configuration.CreateMockInstance();
		ConversionSettingsTransfer.ImportFromJson(target, json);

		AssertAllValues(source, target);
	}

	[TestMethod]
	public void Export_NormalizesFolderSeparatorsOutsideTags()
	{
		var config = Configuration.CreateMockInstance();
		config.FolderTemplate = @"<author>\<title> [<minutes[D\-M]>]";

		var root = ExportJObject(config);

		Assert.AreEqual(@"<author>/<title> [<minutes[D\-M]>]",
			(string?)((JObject)root["settings"]!)["FolderTemplate"]);
		Assert.AreEqual(@"<author>\<title> [<minutes[D\-M]>]", config.FolderTemplate,
			"Export must not mutate the saved configuration.");
	}

	[TestMethod]
	public void Import_NormalizesLegacyWindowsFolderTemplate()
	{
		var source = CreateConfigWithSettings();
		var root = ExportJObject(source);
		((JObject)root["settings"]!)["FolderTemplate"] = @"<author>\<title> [<minutes[D\-M]>]";

		var target = Configuration.CreateMockInstance();
		var result = ConversionSettingsTransfer.ImportFromJson(target, root.ToString());

		Assert.AreEqual(@"<author>/<title> [<minutes[D\-M]>]", target.FolderTemplate,
			"Only separators outside <...> tags may be normalized.");
		Assert.IsTrue(result.Notes.Any(n => n.Contains("FolderTemplate", StringComparison.Ordinal)
			&& n.Contains("Normalized folder separators", StringComparison.Ordinal)));
	}

	[TestMethod]
	public void Import_NormalizedFolderTemplateCreatesSubfolderPath()
	{
		var source = CreateConfigWithSettings();
		var root = ExportJObject(source);
		((JObject)root["settings"]!)["FolderTemplate"] = @"<author>\<title>";

		var target = Configuration.CreateMockInstance();
		var result = ConversionSettingsTransfer.ImportFromJson(target, root.ToString());

		Assert.AreEqual(@"<author>/<title>", target.FolderTemplate);
		Assert.IsTrue(result.Notes.Any(n => n.Contains("Normalized folder separators", StringComparison.Ordinal)));

		// The imported template must evaluate to a real subfolder on this platform, not "Jane DoeMy Book".
		Assert.IsTrue(Templates.TryGetTemplate<Templates.FolderTemplate>(target.FolderTemplate, out var folderTemplate));
		var dto = new LibraryBookDto
		{
			AudibleProductId = "asin",
			Title = "My Book",
			TitleWithSubtitle = "My Book",
			Authors = [new ContributorDto("Jane Doe", "B0000000001")],
			Locale = new LocaleDto("us"),
			Language = new CultureInfoDto("English")
		};
		var booksDir = Path.Combine(Path.GetTempPath(), "libation-conversion-settings-test");
		var path = folderTemplate.GetFilename(dto, booksDir, ".m4b", replacements: target.ReplacementCharacters);
		Assert.AreEqual(
			Path.Combine(booksDir, "Jane Doe", "My Book.m4b"),
			path.PathWithoutPrefix,
			"Folder separators must survive a Windows-to-cross-platform import.");
	}

	[TestMethod]
	public void Export_DoesNotContainMachineOrPrivateSettings()
	{
		var config = CreateConfigWithSettings();
		config.Books = "C:\\SecretBooksPath";
		config.InProgress = "C:\\SecretTempPath";
		config.AudiobookshelfEnabled = true;
		config.AudiobookshelfServerUrl = "https://secret-abs.invalid";
		config.AudiobookshelfApiToken = "secret-abs-token";
		config.AudiobookshelfLibraryId = "secret-library-id";
		config.AudiobookshelfFolderId = "secret-folder-id";
		config.AudiobookshelfPodcastLibraryId = "secret-podcast-library-id";
		config.AudiobookshelfPodcastFolderId = "secret-podcast-folder-id";
		config.ThemeVariant = Configuration.Theme.Dark;
		config.GridScaleFactor = 1.5f;
		config.GridFontScaleFactor = 1.25f;
		config.LogLevel = Serilog.Events.LogEventLevel.Verbose;
		config.OverwriteExisting = true;
		config.MaxConcurrentDownloads = 7;
		config.DownloadSpeedLimit = 12345;

		var json = ConversionSettingsTransfer.ExportToJson(config);
		var settings = (JObject)JObject.Parse(json)["settings"]!;

		foreach (var privateValue in new[]
		{
			"SecretBooksPath", "SecretTempPath", "secret-abs.invalid", "secret-abs-token",
			"secret-library-id", "secret-folder-id", "secret-podcast-library-id", "secret-podcast-folder-id",
			"Audiobookshelf", "ThemeVariant", "GridScaleFactor",
			"GridFontScaleFactor", "LogLevel", "OverwriteExisting", "MaxConcurrentDownloads", "DownloadSpeedLimit",
			"Books", "InProgress", "Account", "Token"
		})
		{
			Assert.IsFalse(json.Contains(privateValue, StringComparison.Ordinal), $"'{privateValue}' must not be present in exported JSON.");
		}

		foreach (var settingName in new[]
		{
			"Books", "InProgress", "OverwriteExisting", "ThemeVariant", "GridScaleFactor", "GridFontScaleFactor",
			"LogLevel", "AudiobookshelfEnabled", "AudiobookshelfServerUrl", "AudiobookshelfApiToken",
			"AudiobookshelfLibraryId", "AudiobookshelfFolderId",
			"AudiobookshelfPodcastLibraryId", "AudiobookshelfPodcastFolderId",
			"MaxConcurrentDownloads", "DownloadSpeedLimit"
		})
		{
			Assert.IsNull(settings[settingName], $"'{settingName}' must not be exported.");
		}

		Assert.IsNotNull(settings[nameof(Configuration.UseWidevine)]);
		Assert.IsNotNull(settings[nameof(Configuration.Request_xHE_AAC)]);
		Assert.IsNotNull(settings[nameof(Configuration.MaximumFileDuration)]);
	}

	[TestMethod]
	public void Import_IgnoresMachineSettingsInTargetConfig()
	{
		var source = CreateConfigWithSettings();
		var json = ConversionSettingsTransfer.ExportToJson(source);

		var target = Configuration.CreateMockInstance();
		target.Books = "C:\\TargetBooks";
		target.InProgress = "C:\\TargetTemp";
		target.AudiobookshelfApiToken = "target-token";
		target.ThemeVariant = Configuration.Theme.Dark;
		target.OverwriteExisting = true;
		target.DownloadSpeedLimit = 131072;

		ConversionSettingsTransfer.ImportFromJson(target, json);

		AssertAllValues(source, target);
		Assert.AreEqual("C:\\TargetBooks", target.Books?.PathWithoutPrefix);
		Assert.AreEqual("C:\\TargetTemp", target.InProgress);
		Assert.AreEqual("target-token", target.AudiobookshelfApiToken);
		Assert.AreEqual(Configuration.Theme.Dark, target.ThemeVariant);
		Assert.IsTrue(target.OverwriteExisting);
		Assert.AreEqual(131072L, target.DownloadSpeedLimit);
	}

	[TestMethod]
	[DataRow("Settings.json", "not valid JSON")]
	[DataRow("", "empty")]
	[DataRow("[]", "not a Libation conversion settings file")]
	public void Import_RejectsMalformedJson(string json, string expectedMessagePart)
	{
		var config = CreateConfigWithSettings();
		var before = ConversionSettingsTransfer.ExportToJson(config);

		var ex = Assert.ThrowsExactly<InvalidConversionSettingsException>(
			() => ConversionSettingsTransfer.ImportFromJson(config, json));

		StringAssert.Contains(ex.Message, expectedMessagePart);
		Assert.AreEqual(before, ConversionSettingsTransfer.ExportToJson(config));
	}

	[TestMethod]
	public void Import_RejectsWrongFormatName()
		=> AssertImportRejected("not a Libation conversion settings file", root => root["format"] = "SomethingElse");

	[TestMethod]
	public void Import_RejectsUnknownTopLevelProperty()
		=> AssertImportRejected("Unknown top-level property 'Books'", root => root["Books"] = "C:\\Secret");

	[TestMethod]
	public void Import_RejectsNewerFormatVersion()
		=> AssertImportRejected("newer version of Libation", root => root["version"] = ConversionSettingsTransfer.FormatVersion + 1);

	[TestMethod]
	[DataRow(0)]
	[DataRow(-1)]
	public void Import_RejectsUnsupportedFormatVersion(int version)
		=> AssertImportRejected("Unsupported settings format version", root => root["version"] = version);

	[TestMethod]
	public void Import_RejectsNonIntegerVersion()
		=> AssertImportRejected("missing a valid", root => root["version"] = "1");

	[TestMethod]
	public void Import_SkipsUnknownSettingAndReportsNote()
	{
		var source = CreateConfigWithSettings();
		var root = ExportJObject(source);
		((JObject)root["settings"]!)["FutureSetting"] = "future value";

		var target = Configuration.CreateMockInstance();
		var result = ConversionSettingsTransfer.ImportFromJson(target, root.ToString());

		Assert.IsFalse(result.HasWarnings);
		Assert.IsTrue(result.Notes.Any(n => n.Contains("Skipped unknown setting", StringComparison.Ordinal)
			&& n.Contains("FutureSetting", StringComparison.Ordinal)));
		AssertAllValues(source, target);
	}

	[TestMethod]
	public void Import_KeepsCurrentValuesForMissingSettings()
	{
		var source = CreateConfigWithSettings();
		var root = ExportJObject(source);
		((JObject)root["settings"]!).Remove(nameof(Configuration.LameBitrate));

		var target = Configuration.CreateMockInstance();
		target.LameBitrate = 77;

		var result = ConversionSettingsTransfer.ImportFromJson(target, root.ToString());

		Assert.AreEqual(77, target.LameBitrate, "Missing settings must keep their current value.");
		Assert.AreEqual(source.FolderTemplate, target.FolderTemplate);
		Assert.AreEqual(source.AllowLibationFixup, target.AllowLibationFixup);
		Assert.IsTrue(result.Notes.Any(n => n.Contains("not in the file", StringComparison.Ordinal)
			&& n.Contains(nameof(Configuration.LameBitrate), StringComparison.Ordinal)));
	}

	[TestMethod]
	public void Import_AllowsPartialFileWithOnlyNamingTemplates()
	{
		var source = CreateConfigWithSettings();
		var root = ExportJObject(source);
		var settings = (JObject)root["settings"]!;
		string[] templateNames =
		[
			nameof(Configuration.FolderTemplate),
			nameof(Configuration.FileTemplate),
			nameof(Configuration.ChapterFileTemplate),
			nameof(Configuration.ChapterTitleTemplate)
		];
		foreach (var name in settings.Properties().Select(p => p.Name).Where(n => !templateNames.Contains(n)).ToList())
			settings.Remove(name);

		var target = Configuration.CreateMockInstance();
		target.FolderTemplate = "OLD FOLDER";
		target.FileTemplate = "OLD FILE";
		target.LameBitrate = 77;
		target.UseWidevine = false;
		target.Request_xHE_AAC = false;

		var result = ConversionSettingsTransfer.ImportFromJson(target, root.ToString());

		Assert.AreEqual(source.FolderTemplate, target.FolderTemplate);
		Assert.AreEqual(source.FileTemplate, target.FileTemplate);
		Assert.AreEqual(source.ChapterFileTemplate, target.ChapterFileTemplate);
		Assert.AreEqual(source.ChapterTitleTemplate, target.ChapterTitleTemplate);
		Assert.AreEqual(77, target.LameBitrate);
		Assert.IsFalse(target.UseWidevine);
		Assert.IsFalse(target.Request_xHE_AAC);
		Assert.IsTrue(result.Notes.Any(n => n.Contains("not in the file", StringComparison.Ordinal)
			&& n.Contains(nameof(Configuration.LameBitrate), StringComparison.Ordinal)));
	}

	[TestMethod]
	[DataRow("CreateCueSheet", "true")]
	[DataRow("CreateCueSheet", 1)]
	[DataRow("UseWidevine", "true")]
	[DataRow("Request_xHE_AAC", 1)]
	[DataRow("LameBitrate", "128")]
	[DataRow("LameBitrate", 128.5)]
	[DataRow("FileDownloadQuality", 0)]
	[DataRow("FileDownloadQuality", "Ultra")]
	[DataRow("FileDownloadQuality", "0")]
	[DataRow("CreationTime", "None")]
	[DataRow("ClipsBookmarksFileFormat", "Xml")]
	[DataRow("LameEncoderQuality", "Medium")]
	[DataRow("MaxSampleRate", "Hz_96000")]
	[DataRow("MaxSampleRate", "Hz_7350")]
	[DataRow("MaxSampleRate", 44100)]
	[DataRow("FolderTemplate", 42)]
	public void Import_RejectsWrongTypesAndUnsupportedEnumValues(string settingName, object value)
		=> AssertImportRejected(settingName, root => ((JObject)root["settings"]!)[settingName] = JToken.FromObject(value));

	[TestMethod]
	[DataRow("LameBitrate", 15)]
	[DataRow("LameBitrate", 321)]
	[DataRow("LameVBRQuality", -1)]
	[DataRow("LameVBRQuality", 10)]
	[DataRow("MinimumFileDuration", -1)]
	[DataRow("MinimumFileDuration", 121)]
	[DataRow("MaximumFileDuration", -1)]
	[DataRow("MaximumFileDuration", 7201)]
	public void Import_RejectsOutOfRangeNumbers(string settingName, int value)
		=> AssertImportRejected($"Setting '{settingName}' must be between", root => ((JObject)root["settings"]!)[settingName] = value);

	[TestMethod]
	public void Import_RejectsFolderTemplateWithFullPath()
		=> AssertImportRejected("Setting 'FolderTemplate' is not a valid template",
			root => ((JObject)root["settings"]!)["FolderTemplate"] = Path.Combine(Path.GetTempPath(), "<author>", "<title>"));

	[TestMethod]
	public void Import_RejectsReplacementCharactersWithTooFewEntries()
		=> AssertImportRejected("between 6 and 100",
			root => ((JObject)root["settings"]!)["ReplacementCharacters"] = JObject.Parse("""{"Replacement":[]}"""));

	[TestMethod]
	public void Import_RejectsReplacementCharactersWithTooManyEntries()
	{
		var replacements = new JArray();
		var fixedChars = ReplacementCharacters.Default(ntfs: false).Replacements;
		foreach (var r in fixedChars)
			replacements.Add(new JObject { ["CharacterToReplace"] = r.CharacterToReplace.ToString(), ["ReplacementString"] = r.ReplacementString, ["Description"] = r.Description });
		for (var i = 0; i < ConversionSettingsTransfer.MaxReplacementEntries - fixedChars.Count + 1; i++)
			replacements.Add(new JObject { ["CharacterToReplace"] = ((char)('a' + i % 20)).ToString() + "", ["ReplacementString"] = "_", ["Description"] = "extra" });

		AssertImportRejected("between 6 and 100",
			root => ((JObject)root["settings"]!)["ReplacementCharacters"] = new JObject { ["Replacement"] = replacements });
	}

	[TestMethod]
	public void Import_RejectsReplacementCharactersWithAlteredMandatoryEntry()
		=> AssertImportRejected("must be the required",
			root =>
			{
				var first = (JObject)((JObject)root["settings"]!)["ReplacementCharacters"]!["Replacement"]![0]!;
				first["Description"] = "Renamed";
			});

	[TestMethod]
	public void Import_RejectsReplacementCharactersWithUnknownProperty()
		=> AssertImportRejected("contains unknown property 'Extra'",
			root =>
			{
				var first = (JObject)((JObject)root["settings"]!)["ReplacementCharacters"]!["Replacement"]![0]!;
				first["Extra"] = true;
			});

	[TestMethod]
	public void Import_RejectsReplacementCharactersWithUnknownRootProperty()
		=> AssertImportRejected("contains unknown property 'Extra'",
			root => ((JObject)root["settings"]!)["ReplacementCharacters"]!["Extra"] = true);

	[TestMethod]
	public void Import_RejectsReplacementCharactersWithDuplicateCharacter()
		=> AssertImportRejected("listed more than once",
			root =>
			{
				var replacements = (JArray)((JObject)root["settings"]!)["ReplacementCharacters"]!["Replacement"]!;
				replacements.Add(new JObject { ["CharacterToReplace"] = "%", ["ReplacementString"] = "pct", ["Description"] = "Percent" });
				replacements.Add(new JObject { ["CharacterToReplace"] = "%", ["ReplacementString"] = "percent", ["Description"] = "Percent again" });
			});

	[TestMethod]
	public void Import_RejectsReplacementCharactersWithInvalidCharacter()
		=> AssertImportRejected("must be a single character",
			root =>
			{
				var replacements = (JArray)((JObject)root["settings"]!)["ReplacementCharacters"]!["Replacement"]!;
				replacements[0]!["CharacterToReplace"] = "ab";
			});

	[TestMethod]
	public void Import_RejectsReplacementCharactersWithControlCharacter()
		=> AssertImportRejected("printable character",
			root =>
			{
				var replacements = (JArray)((JObject)root["settings"]!)["ReplacementCharacters"]!["Replacement"]!;
				replacements.Add(new JObject { ["CharacterToReplace"] = "\u0001", ["ReplacementString"] = "_", ["Description"] = "Control" });
			});

	[TestMethod]
	public void Import_RejectsReplacementCharactersWithNullReplacementString()
		=> AssertImportRejected("must be a string",
			root =>
			{
				var replacements = (JArray)((JObject)root["settings"]!)["ReplacementCharacters"]!["Replacement"]!;
				var extra = new JObject { ["CharacterToReplace"] = "%", ["ReplacementString"] = JValue.CreateNull(), ["Description"] = "Percent" };
				replacements.Add(extra);
			});

	[TestMethod]
	public void Import_AcceptsCustomReplacementCharacter()
	{
		var source = CreateConfigWithSettings();
		var root = ExportJObject(source);
		var replacements = (JArray)((JObject)root["settings"]!)["ReplacementCharacters"]!["Replacement"]!;
		replacements.Add(new JObject { ["CharacterToReplace"] = "#", ["ReplacementString"] = "num", ["Description"] = "Hash" });

		var target = Configuration.CreateMockInstance();
		ConversionSettingsTransfer.ImportFromJson(target, root.ToString());

		var imported = target.ReplacementCharacters.Replacements.Single(r => r.CharacterToReplace == '#');
		Assert.AreEqual("num", imported.ReplacementString);
		Assert.AreEqual("Hash", imported.Description);
		Assert.IsFalse(imported.Mandatory);
	}

	[TestMethod]
	public void Import_ReplacesNtfsIllegalReplacementStringsWithSafeDefaults()
	{
		SimulateNtfsInvalidFilenameCharacters();
		var root = CreateRootWithSettings(new JObject
		{
			["ReplacementCharacters"] = JToken.FromObject(ReplacementCharacters.Default(ntfs: false))
		});

		var target = Configuration.CreateMockInstance();
		var result = ConversionSettingsTransfer.ImportFromJson(target, root.ToString());
		var imported = target.ReplacementCharacters;

		foreach (var entry in imported.Replacements)
		{
			Assert.IsFalse(ReplacementCharacters.ContainsInvalidFilenameChar(entry.ReplacementString),
				$"Imported replacement for '{entry.CharacterToReplace}' ({entry.Description}) is not a legal filename: '{entry.ReplacementString}'");
		}

		// HiFi_Other's Back Slash "\" and Other Quote "\"" are illegal under NTFS rules.
		Assert.AreEqual(string.Empty, imported.Replacements[2].ReplacementString);
		Assert.AreEqual("＂", imported.Replacements[5].ReplacementString);
		Assert.IsTrue(result.Warnings.Any(w => w.Contains("Back Slash", StringComparison.Ordinal)
			&& w.Contains("cannot be used in filenames", StringComparison.Ordinal)));
		Assert.IsTrue(result.Warnings.Any(w => w.Contains("Other Quote", StringComparison.Ordinal)
			&& w.Contains("cannot be used in filenames", StringComparison.Ordinal)));

		var replaced = imported.ReplaceFilenameChars("Rock\"n\"Roll");
		Assert.AreEqual("Rock＂n＂Roll", replaced);
		Assert.IsFalse(ReplacementCharacters.ContainsInvalidFilenameChar(replaced));
		Assert.AreEqual("JaneDoe", imported.ReplaceFilenameChars("Jane\\Doe"));
	}

	[TestMethod]
	public void Import_UsesPlatformRulesForReplacementStrings()
	{
		ReplacementCharacters.AdditionalInvalidFilenameCharacters = [];
		var root = CreateRootWithSettings(new JObject
		{
			["ReplacementCharacters"] = JToken.FromObject(ReplacementCharacters.Default(ntfs: false))
		});

		var target = Configuration.CreateMockInstance();
		var result = ConversionSettingsTransfer.ImportFromJson(target, root.ToString());
		var imported = target.ReplacementCharacters;

		if (OperatingSystem.IsWindows())
		{
			Assert.IsTrue(result.HasWarnings);
			Assert.AreEqual(string.Empty, imported.Replacements[2].ReplacementString);
			Assert.AreEqual("＂", imported.Replacements[5].ReplacementString);
			foreach (var entry in imported.Replacements)
				Assert.IsFalse(ReplacementCharacters.ContainsInvalidFilenameChar(entry.ReplacementString));
		}
		else
		{
			Assert.IsFalse(result.HasWarnings, string.Join("; ", result.Warnings));
			Assert.AreEqual("\\", imported.Replacements[2].ReplacementString);
			Assert.AreEqual("\"", imported.Replacements[5].ReplacementString);
			Assert.AreEqual("Rock\"n\"Roll", imported.ReplaceFilenameChars("Rock\"n\"Roll"));
		}
	}

	[TestMethod]
	public void Import_ReplacesOrSkipsExtraReplacementStringsWithIllegalCharacters()
	{
		SimulateNtfsInvalidFilenameCharacters();
		var entries = ReplacementCharacters.Default(ntfs: false).Replacements
			.Select(r => new Replacement(r.CharacterToReplace, r.ReplacementString, r.Description) { Mandatory = r.Mandatory })
			.ToList();
		entries.Add(new Replacement('?', "x\"y", "Custom Question"));
		entries.Add(new Replacement('~', "a/b", "Custom Tilde"));
		var root = CreateRootWithSettings(new JObject
		{
			["ReplacementCharacters"] = JToken.FromObject(new ReplacementCharacters { Replacements = entries })
		});

		var target = Configuration.CreateMockInstance();
		var result = ConversionSettingsTransfer.ImportFromJson(target, root.ToString());

		var question = target.ReplacementCharacters.Replacements.Single(r => r.CharacterToReplace == '?');
		Assert.AreEqual("？", question.ReplacementString);
		Assert.IsFalse(target.ReplacementCharacters.Replacements.Any(r => r.CharacterToReplace == '~'));
		Assert.IsTrue(result.Warnings.Any(w => w.Contains("Custom Question", StringComparison.Ordinal)
			&& w.Contains("using '？' instead", StringComparison.Ordinal)));
		Assert.IsTrue(result.Warnings.Any(w => w.Contains("Custom Tilde", StringComparison.Ordinal)
			&& w.Contains("was skipped", StringComparison.Ordinal)));
	}

	[TestMethod]
	public void Export_DeduplicatesReplacementRowsAndRoundTrips()
	{
		var source = CreateConfigWithSettings();
		var entries = source.ReplacementCharacters.Replacements
			.Select(r => new Replacement(r.CharacterToReplace, r.ReplacementString, r.Description) { Mandatory = r.Mandatory })
			.ToList();
		var expectedCount = entries.Count;
		entries.Add(new Replacement('%', "duplicate", "Duplicate Percent"));
		entries.Add(new Replacement('"', "dupquote", "Duplicate Quote"));
		entries.Add(new Replacement('\u0001', "ctrl", "Control"));
		source.ReplacementCharacters = new ReplacementCharacters { Replacements = entries };

		var root = ExportJObject(source);
		var exported = (JArray)((JObject)root["settings"]!)["ReplacementCharacters"]!["Replacement"]!;
		Assert.AreEqual(expectedCount, exported.Count);

		var exportedPercent = exported
			.OfType<JObject>()
			.Where(o => (string?)o["CharacterToReplace"] == "%")
			.ToList();
		Assert.AreEqual(1, exportedPercent.Count);
		Assert.AreEqual("pct", (string?)exportedPercent[0][nameof(Replacement.ReplacementString)]);
		Assert.AreEqual("Percent", (string?)exportedPercent[0][nameof(Replacement.Description)]);

		var extraChars = new List<string?>();
		for (var i = Replacement.FIXED_COUNT; i < exported.Count; i++)
			extraChars.Add((string?)exported[i]![nameof(Replacement.CharacterToReplace)]);
		CollectionAssert.AreEqual(extraChars.Distinct().ToList(), extraChars);

		var target = Configuration.CreateMockInstance();
		var result = ConversionSettingsTransfer.ImportFromJson(target, root.ToString());
		Assert.IsFalse(result.HasWarnings, string.Join("; ", result.Warnings));
		Assert.AreEqual(expectedCount, target.ReplacementCharacters.Replacements.Count);
		Assert.AreEqual(ConversionSettingsTransfer.ExportToJson(source), ConversionSettingsTransfer.ExportToJson(target));
	}

	[TestMethod]
	public void Import_RejectsInvalidLastSettingWithoutPartialWrites()
	{
		var source = CreateConfigWithSettings();
		var root = ExportJObject(source);
		((JObject)root["settings"]!)["LameBitrate"] = 999;
		((JObject)root["settings"]!)["FolderTemplate"] = "<author> [<id>]";

		var target = Configuration.CreateMockInstance();
		target.FolderTemplate = "ORIGINAL FOLDER";
		target.FileTemplate = "ORIGINAL FILE";
		target.MinimumFileDuration = 9;

		var ex = Assert.ThrowsExactly<InvalidConversionSettingsException>(
			() => ConversionSettingsTransfer.ImportFromJson(target, root.ToString()));

		StringAssert.Contains(ex.Message, "LameBitrate");
		Assert.AreEqual("ORIGINAL FOLDER", target.FolderTemplate);
		Assert.AreEqual("ORIGINAL FILE", target.FileTemplate);
		Assert.AreEqual(9, target.MinimumFileDuration);
		Assert.AreEqual(false, target.CreateCueSheet);
	}

	[TestMethod]
	public void Export_ClampsMinimumFileDurationToUiRange()
	{
		var config = Configuration.CreateMockInstance();
		config.MinimumFileDuration = 500;

		var root = ExportJObject(config);

		Assert.AreEqual(120, (int?)((JObject)root["settings"]!)["MinimumFileDuration"]);
	}

	[TestMethod]
	public void Export_ClampsMaximumFileDurationToUiRange()
	{
		var config = Configuration.CreateMockInstance();
		config.MaximumFileDuration = 100_000;

		var root = ExportJObject(config);

		Assert.AreEqual(7200, (int?)((JObject)root["settings"]!)["MaximumFileDuration"]);
	}
}
