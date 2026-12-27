using LibationFileManager;

namespace LibationAvalonia.ViewModels.Settings;

public class ImportSettingsVM
{
	public ImportSettingsVM(Configuration config)
	{
		AutoScan = config.AutoScan;
		ShowImportedStats = config.ShowImportedStats;
		ShowRemoveToTrashNotice = config.ShowRemoveToTrashNotice;
		ImportEpisodes = config.ImportEpisodes;
		ImportPlusTitles = config.ImportPlusTitles;
		ScanWishlist = config.ScanWishlist;
		AutoAddPlusWishlistBooks = config.AutoAddPlusWishlistBooks;
		WishlistPreviewFolder = config.WishlistPreviewFolder ?? "";
		DownloadEpisodes = config.DownloadEpisodes;
		AutoDownloadEpisodes = config.AutoDownloadEpisodes;
	}

	public void SaveSettings(Configuration config)
	{
		config.AutoScan = AutoScan;
		config.ShowImportedStats = ShowImportedStats;
		config.ShowRemoveToTrashNotice = ShowRemoveToTrashNotice;
		config.ImportEpisodes = ImportEpisodes;
		config.ImportPlusTitles = ImportPlusTitles;
		config.ScanWishlist = ScanWishlist;
		config.AutoAddPlusWishlistBooks = AutoAddPlusWishlistBooks;
		config.WishlistPreviewFolder = WishlistPreviewFolder;
		config.DownloadEpisodes = DownloadEpisodes;
		config.AutoDownloadEpisodes = AutoDownloadEpisodes;
	}

	public string AutoScanText { get; } = Configuration.GetDescription(nameof(Configuration.AutoScan));
	public string ShowImportedStatsText { get; } = Configuration.GetDescription(nameof(Configuration.ShowImportedStats));
	public string ShowRemoveToTrashNoticeText { get; } = Configuration.GetDescription(nameof(Configuration.ShowRemoveToTrashNotice));
	public string ShowRemoveToTrashNoticeTip { get; } = Configuration.GetHelpText(nameof(Configuration.ShowRemoveToTrashNotice));
	public string ImportEpisodesText { get; } = Configuration.GetDescription(nameof(Configuration.ImportEpisodes));
	public string ImportPlusTitlesText { get; } = Configuration.GetDescription(nameof(Configuration.ImportPlusTitles));
	public string ImportPlusTitlesTip => Configuration.ImportPlusTitlesToolTip;
	public string ScanWishlistText { get; } = Configuration.GetDescription(nameof(Configuration.ScanWishlist));
	public string AutoAddPlusWishlistBooksText { get; } = Configuration.GetDescription(nameof(Configuration.AutoAddPlusWishlistBooks));
	public string WishlistPreviewFolderText { get; } = Configuration.GetDescription(nameof(Configuration.WishlistPreviewFolder));
	public string DownloadEpisodesText { get; } = Configuration.GetDescription(nameof(Configuration.DownloadEpisodes));
	public string AutoDownloadEpisodesText { get; } = Configuration.GetDescription(nameof(Configuration.AutoDownloadEpisodes));

	public bool AutoScan { get; set; }
	public bool ShowImportedStats { get; set; }
	public bool ShowRemoveToTrashNotice { get; set; }
	public bool ImportEpisodes { get; set; }
	public bool ImportPlusTitles { get; set; }
	public bool ScanWishlist { get; set; }
	public bool AutoAddPlusWishlistBooks { get; set; }
	public string WishlistPreviewFolder { get; set; } = "";
	public bool DownloadEpisodes { get; set; }
	public bool AutoDownloadEpisodes { get; set; }
}
