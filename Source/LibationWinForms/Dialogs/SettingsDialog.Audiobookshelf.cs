using ApplicationServices;
using AudibleApi.Authorization;
using AudibleUtilities;
using LibationFileManager;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LibationWinForms.Dialogs;

public partial class SettingsDialog
{
	private const string AbsNoneLabel = "(None)";
	private List<AudiobookshelfApiService.Library> _absLibraries = [];
	private List<AudiobookshelfApiService.Library> _absBookLibraries = [];
	private List<AudiobookshelfApiService.Library> _absPodcastLibraries = [];
	private bool _absLibrariesLoaded;

	private void Load_Audiobookshelf(Configuration config)
	{
		absEnabledCb.Text = desc(nameof(config.AudiobookshelfEnabled));
		absIncludePdfsCb.Text = desc(nameof(config.AudiobookshelfIncludePdfs));
		absUrlLbl.Text = desc(nameof(config.AudiobookshelfServerUrl));
		absTokenLbl.Text = desc(nameof(config.AudiobookshelfApiToken));
		absLibraryLbl.Text = desc(nameof(config.AudiobookshelfLibraryId));
		absFolderLbl.Text = desc(nameof(config.AudiobookshelfFolderId));
		absPodcastLibraryLbl.Text = desc(nameof(config.AudiobookshelfPodcastLibraryId));
		absPodcastFolderLbl.Text = desc(nameof(config.AudiobookshelfPodcastFolderId));
		absConnectBtn.Text = "Connect / Refresh";
		absStatusLbl.Text = "";

		absEnabledCb.Checked = config.AudiobookshelfEnabled;
		absIncludePdfsCb.Checked = config.AudiobookshelfIncludePdfs;
		absUrlTb.Text = config.AudiobookshelfServerUrl ?? "";
		absTokenTb.Text = AudiobookshelfTokenStorage.DecryptToken(config.AudiobookshelfApiToken) ?? "";
		absTokenTb.PasswordChar = '*';

		var osSecretStoreAvailable = IdentityTokenStorageWiring.IsOsSecretStoreAvailable(out _);
		bool encryptingButNoProtector = config.TokenStorageMethod == TokenStorageMethod.Encrypted && IdentityTokenStorage.Protector is null;
		absPlaintextWarningLbl.Visible = (osSecretStoreAvailable && config.TokenStorageMethod == TokenStorageMethod.Plaintext) || encryptingButNoProtector;

		ResetPodcastDropdowns();
		ToggleAudiobookshelfControls(absEnabledCb.Checked);

		// Try to restore saved selections if we have them
		if (!string.IsNullOrWhiteSpace(config.AudiobookshelfLibraryId)
			|| !string.IsNullOrWhiteSpace(config.AudiobookshelfPodcastLibraryId)
			|| (!string.IsNullOrWhiteSpace(config.AudiobookshelfServerUrl) && !string.IsNullOrWhiteSpace(config.AudiobookshelfApiToken)))
			_ = RestoreLibraryAndFolderAsync(config);
	}

	private void ToggleAudiobookshelfControls(bool enabled)
	{
		absIncludePdfsCb.Enabled = enabled;
		absUrlTb.Enabled = enabled;
		absTokenTb.Enabled = enabled;
		absConnectBtn.Enabled = enabled;
		absLibraryCb.Enabled = enabled && _absBookLibraries.Count > 0;
		absFolderCb.Enabled = enabled && absLibraryCb.SelectedIndex >= 0;
		absPodcastLibraryCb.Enabled = enabled && _absLibrariesLoaded;
		absPodcastFolderCb.Enabled = enabled && _absLibrariesLoaded && absPodcastLibraryCb.SelectedIndex > 0;
	}

	private void absEnabledCb_CheckedChanged(object? sender, EventArgs e)
		=> ToggleAudiobookshelfControls(absEnabledCb.Checked);

	private async void absConnectBtn_Click(object? sender, EventArgs e)
	{
		absConnectBtn.Enabled = false;
		absStatusLbl.Text = "Connecting...";
		absStatusLbl.ForeColor = System.Drawing.SystemColors.ControlText;

		try
		{
			var result = await AudiobookshelfApiService.ConnectAsync(absUrlTb.Text, absTokenTb.Text);

			if (!string.IsNullOrEmpty(result.NormalizedServerUrl))
				absUrlTb.Text = result.NormalizedServerUrl;

			absStatusLbl.Text = result.StatusMessage;
			absStatusLbl.ForeColor = result.Success
				? System.Drawing.Color.DarkGreen
				: System.Drawing.Color.DarkRed;

			if (!result.Success)
				return;

			ApplyLibraries(result.Libraries, config);
			if (_absBookLibraries.Count > 0)
				absLibraryCb.SelectedIndex = 0;
		}
		finally
		{
			ToggleAudiobookshelfControls(absEnabledCb.Checked);
		}
	}

	private void absLibraryCb_SelectedIndexChanged(object? sender, EventArgs e)
	{
		absFolderCb.Items.Clear();
		absFolderCb.SelectedIndex = -1;

		if (absLibraryCb.SelectedIndex < 0 || _absBookLibraries.Count == 0)
			return;

		var library = _absBookLibraries[absLibraryCb.SelectedIndex];
		foreach (var folder in library.Folders)
		{
			absFolderCb.Items.Add($"{folder.FullPath} ({folder.Id})");
		}

		if (library.Folders.Count > 0)
			absFolderCb.SelectedIndex = 0;
	}

	private void absPodcastLibraryCb_SelectedIndexChanged(object? sender, EventArgs e)
	{
		PopulatePodcastFolders();
		ToggleAudiobookshelfControls(absEnabledCb.Checked);
	}

	private async Task RestoreLibraryAndFolderAsync(Configuration config)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(config.AudiobookshelfServerUrl) || string.IsNullOrWhiteSpace(config.AudiobookshelfApiToken))
				return;

			var libraries = await AudiobookshelfApiService.GetLibrariesAsync(config.AudiobookshelfServerUrl, config.AudiobookshelfApiToken);
			ApplyLibraries(libraries, config);

			var savedLibIndex = _absBookLibraries.FindIndex(l => l.Id == config.AudiobookshelfLibraryId);
			if (savedLibIndex >= 0)
			{
				absLibraryCb.SelectedIndex = savedLibIndex;
				var library = _absBookLibraries[savedLibIndex];
				var savedFolderIndex = library.Folders.FindIndex(f => f.Id == config.AudiobookshelfFolderId);
				if (savedFolderIndex >= 0)
					absFolderCb.SelectedIndex = savedFolderIndex;
			}
			ToggleAudiobookshelfControls(absEnabledCb.Checked);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Warning(ex, "Failed to restore Audiobookshelf library and folder selections");
		}
	}

	private void ApplyLibraries(IReadOnlyList<AudiobookshelfApiService.Library> libraries, Configuration config)
	{
		_absLibraries = libraries.ToList();
		_absBookLibraries = _absLibraries.Where(AudiobookshelfApiService.IsBookLibrary).ToList();
		_absPodcastLibraries = _absLibraries.Where(AudiobookshelfApiService.IsPodcastLibrary).ToList();
		_absLibrariesLoaded = true;

		absLibraryCb.Items.Clear();
		absLibraryCb.Items.AddRange(_absBookLibraries.Select(l => $"{l.Name} ({l.Id})").ToArray());
		absFolderCb.Items.Clear();
		absFolderCb.SelectedIndex = -1;
		absLibraryCb.SelectedIndex = -1;

		ResetPodcastDropdowns();
		RestorePodcastSelection(config.AudiobookshelfPodcastLibraryId, config.AudiobookshelfPodcastFolderId);
	}

	private void ResetPodcastDropdowns()
	{
		absPodcastLibraryCb.Items.Clear();
		absPodcastLibraryCb.Items.Add(AbsNoneLabel);
		foreach (var library in _absPodcastLibraries)
			absPodcastLibraryCb.Items.Add($"{library.Name} ({library.Id})");
		absPodcastLibraryCb.SelectedIndex = 0;
		PopulatePodcastFolders();
	}

	private void PopulatePodcastFolders()
	{
		absPodcastFolderCb.Items.Clear();
		absPodcastFolderCb.Items.Add(AbsNoneLabel);
		absPodcastFolderCb.SelectedIndex = 0;

		var library = SelectedPodcastLibrary();
		if (library is null)
			return;

		foreach (var folder in library.Folders)
			absPodcastFolderCb.Items.Add($"{folder.FullPath} ({folder.Id})");
	}

	private AudiobookshelfApiService.Library? SelectedPodcastLibrary()
	{
		var libraryIndex = absPodcastLibraryCb.SelectedIndex - 1;
		if (libraryIndex < 0 || libraryIndex >= _absPodcastLibraries.Count)
			return null;
		return _absPodcastLibraries[libraryIndex];
	}

	private void RestorePodcastSelection(string? libraryId, string? folderId)
	{
		if (string.IsNullOrWhiteSpace(libraryId))
		{
			absPodcastLibraryCb.SelectedIndex = 0;
			return;
		}

		var savedLibIndex = _absPodcastLibraries.FindIndex(l => l.Id == libraryId);
		if (savedLibIndex < 0)
		{
			absPodcastLibraryCb.SelectedIndex = 0;
			return;
		}

		absPodcastLibraryCb.SelectedIndex = savedLibIndex + 1;
		if (string.IsNullOrWhiteSpace(folderId))
			return;

		var library = _absPodcastLibraries[savedLibIndex];
		var savedFolderIndex = library.Folders.FindIndex(f => f.Id == folderId);
		if (savedFolderIndex >= 0)
			absPodcastFolderCb.SelectedIndex = savedFolderIndex + 1;
	}

	private void Save_Audiobookshelf(Configuration config)
	{
		config.AudiobookshelfEnabled = absEnabledCb.Checked;
		config.AudiobookshelfIncludePdfs = absIncludePdfsCb.Checked;
		config.AudiobookshelfServerUrl = AudiobookshelfApiService.TryNormalizeServerUrlForSave(absUrlTb.Text);
		absUrlTb.Text = config.AudiobookshelfServerUrl ?? "";
		config.AudiobookshelfApiToken = AudiobookshelfTokenStorage.EncryptToken(absTokenTb.Text.Trim());

		if (absLibraryCb.SelectedIndex >= 0 && _absBookLibraries.Count > absLibraryCb.SelectedIndex)
			config.AudiobookshelfLibraryId = _absBookLibraries[absLibraryCb.SelectedIndex].Id;
		else
			config.AudiobookshelfLibraryId = null;

		if (absFolderCb.SelectedIndex >= 0 && absLibraryCb.SelectedIndex >= 0)
		{
			var library = _absBookLibraries[absLibraryCb.SelectedIndex];
			if (library.Folders.Count > absFolderCb.SelectedIndex)
				config.AudiobookshelfFolderId = library.Folders[absFolderCb.SelectedIndex].Id;
			else
				config.AudiobookshelfFolderId = null;
		}
		else
			config.AudiobookshelfFolderId = null;

		if (!_absLibrariesLoaded)
			return;

		var podcastLibrary = SelectedPodcastLibrary();
		config.AudiobookshelfPodcastLibraryId = podcastLibrary?.Id;

		var podcastFolderIndex = absPodcastFolderCb.SelectedIndex - 1;
		if (podcastLibrary is not null && podcastFolderIndex >= 0 && podcastLibrary.Folders.Count > podcastFolderIndex)
			config.AudiobookshelfPodcastFolderId = podcastLibrary.Folders[podcastFolderIndex].Id;
		else
			config.AudiobookshelfPodcastFolderId = null;
	}
}
