using AudibleApi;
using LibationFileManager;
using LibationUiBase;
using System.Linq;

namespace LibationWinForms.Dialogs;

public partial class SettingsDialog
{
	private void Load_ImportLibrary(Configuration config)
	{
		this.autoScanCb.Text = desc(nameof(config.AutoScan));
		this.showImportedStatsCb.Text = desc(nameof(config.ShowImportedStats));
		this.showRemoveToTrashNoticeCb.Text = desc(nameof(config.ShowRemoveToTrashNotice));
		toolTip.SetToolTip(showRemoveToTrashNoticeCb, Configuration.GetHelpText(nameof(config.ShowRemoveToTrashNotice)));
		this.useWebViewCb.Text = desc(nameof(config.UseWebView));
		this.importEpisodesCb.Text = desc(nameof(config.ImportEpisodes));
		this.importPlusTitlesCb.Text = desc(nameof(config.ImportPlusTitles));
		toolTip.SetToolTip(importPlusTitlesCb, Configuration.ImportPlusTitlesToolTip);
		this.scanWishlistCb.Text = desc(nameof(config.ScanWishlist));
		this.autoAddPlusWishlistBooksCb.Text = desc(nameof(config.AutoAddPlusWishlistBooks));
		this.wishlistPreviewFolderLbl.Text = desc(nameof(config.WishlistPreviewFolder));
		this.downloadEpisodesCb.Text = desc(nameof(config.DownloadEpisodes));
		this.autoDownloadEpisodesCb.Text = desc(nameof(config.AutoDownloadEpisodes));

		autoScanCb.Checked = config.AutoScan;
		showImportedStatsCb.Checked = config.ShowImportedStats;
		showRemoveToTrashNoticeCb.Checked = config.ShowRemoveToTrashNotice;
		useWebViewCb.Checked = config.UseWebView;
		importEpisodesCb.Checked = config.ImportEpisodes;
		importPlusTitlesCb.Checked = config.ImportPlusTitles;
		scanWishlistCb.Checked = config.ScanWishlist;
		autoAddPlusWishlistBooksCb.Checked = config.AutoAddPlusWishlistBooks;
		wishlistPreviewFolderTb.Text = config.WishlistPreviewFolder ?? "";
		downloadEpisodesCb.Checked = config.DownloadEpisodes;
		autoDownloadEpisodesCb.Checked = config.AutoDownloadEpisodes;
	}
	private void Save_ImportLibrary(Configuration config)
	{
		config.AutoScan = autoScanCb.Checked;
		config.ShowImportedStats = showImportedStatsCb.Checked;
		config.ShowRemoveToTrashNotice = showRemoveToTrashNoticeCb.Checked;
		config.ImportEpisodes = importEpisodesCb.Checked;
		config.ImportPlusTitles = importPlusTitlesCb.Checked;
		config.ScanWishlist = scanWishlistCb.Checked;
		config.AutoAddPlusWishlistBooks = autoAddPlusWishlistBooksCb.Checked;
		config.WishlistPreviewFolder = wishlistPreviewFolderTb.Text;
		config.DownloadEpisodes = downloadEpisodesCb.Checked;
		config.AutoDownloadEpisodes = autoDownloadEpisodesCb.Checked;
		config.UseWebView = useWebViewCb.Checked;
	}

	private void wishlistPreviewFolderBrowseBtn_Click(object sender, System.EventArgs e)
	{
		using var dialog = new System.Windows.Forms.FolderBrowserDialog
		{
			Description = "Save preview info to this folder",
			UseDescriptionForTitle = true,
			SelectedPath = string.IsNullOrWhiteSpace(wishlistPreviewFolderTb.Text)
				? config.Books?.PathWithoutPrefix ?? ""
				: wishlistPreviewFolderTb.Text
		};

		if (dialog.ShowDialog(this) == System.Windows.Forms.DialogResult.OK)
			wishlistPreviewFolderTb.Text = dialog.SelectedPath;
	}
}
