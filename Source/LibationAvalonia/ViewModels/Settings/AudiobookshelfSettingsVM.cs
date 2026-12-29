using ApplicationServices;
using AudibleApi.Authorization;
using AudibleUtilities;
using LibationFileManager;
using ReactiveUI;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using LibationUiBase.Resources;
using LibationUiBase;

namespace LibationAvalonia.ViewModels.Settings;

public class AudiobookshelfSettingsVM : ViewModelBase
{
	private static string NoneLabel => Strings.AudiobookshelfSettingsVM_None;

	private readonly Configuration config;
	private bool enabled;
	private bool includePdfs;
	private string serverUrl = "";
	private string apiToken = "";
	private string statusText = "";
	private bool statusIsError;
	private bool plaintextWarningVisible;
	private List<AudiobookshelfApiService.Library> libraries = [];
	private List<AudiobookshelfApiService.Library> bookLibraries = [];
	private List<AudiobookshelfApiService.Library> podcastLibraries = [];
	private int selectedLibraryIndex = -1;
	private int selectedFolderIndex = -1;
	private int selectedPodcastLibraryIndex;
	private int selectedPodcastFolderIndex;
	private bool isConnecting;
	private bool librariesLoaded;
	private ObservableCollection<string> libraryNames = new();
	private ObservableCollection<string> folderNames = new();
	private ObservableCollection<string> podcastLibraryNames = new();
	private ObservableCollection<string> podcastFolderNames = new();

	public AudiobookshelfSettingsVM(Configuration config)
	{
		this.config = config;
		enabled = config.AudiobookshelfEnabled;
		includePdfs = config.AudiobookshelfIncludePdfs;
		serverUrl = config.AudiobookshelfServerUrl ?? "";
		apiToken = AudiobookshelfTokenStorage.DecryptToken(config.AudiobookshelfApiToken) ?? "";

		var osSecretStoreAvailable = IdentityTokenStorageWiring.IsOsSecretStoreAvailable(out _);
		bool encryptingButNoProtector = config.TokenStorageMethod == TokenStorageMethod.Encrypted && IdentityTokenStorage.Protector is null;
		PlaintextWarningVisible = (osSecretStoreAvailable && config.TokenStorageMethod == TokenStorageMethod.Plaintext) || encryptingButNoProtector;

		ResetPodcastDropdowns();
		ConnectCommand = ReactiveCommand.CreateFromTask(ConnectAsync);
		_ = RestoreLibrariesAsync();
	}

	public bool Enabled
	{
		get => enabled;
		set
		{
			this.RaiseAndSetIfChanged(ref enabled, value);
			this.RaisePropertyChanged(nameof(CanConnect));
		}
	}

	public bool IncludePdfs
	{
		get => includePdfs;
		set => this.RaiseAndSetIfChanged(ref includePdfs, value);
	}

	public string ServerUrl
	{
		get => serverUrl;
		set => this.RaiseAndSetIfChanged(ref serverUrl, value);
	}

	public string ApiToken
	{
		get => apiToken;
		set => this.RaiseAndSetIfChanged(ref apiToken, value);
	}

	public string StatusText
	{
		get => statusText;
		set => this.RaiseAndSetIfChanged(ref statusText, value);
	}

	public bool StatusIsError
	{
		get => statusIsError;
		set => this.RaiseAndSetIfChanged(ref statusIsError, value);
	}

	public bool PlaintextWarningVisible
	{
		get => plaintextWarningVisible;
		private set => this.RaiseAndSetIfChanged(ref plaintextWarningVisible, value);
	}

	public List<AudiobookshelfApiService.Library> Libraries
	{
		get => libraries;
		set
		{
			this.RaiseAndSetIfChanged(ref libraries, value);
			bookLibraries = libraries.Where(AudiobookshelfApiService.IsBookLibrary).ToList();
			podcastLibraries = libraries.Where(AudiobookshelfApiService.IsPodcastLibrary).ToList();
			UpdateLibraryNames();
			UpdatePodcastLibraryNames();
		}
	}

	public ObservableCollection<string> LibraryNames
	{
		get => libraryNames;
		set => this.RaiseAndSetIfChanged(ref libraryNames, value);
	}

	public int SelectedLibraryIndex
	{
		get => selectedLibraryIndex;
		set
		{
			this.RaiseAndSetIfChanged(ref selectedLibraryIndex, value);
			UpdateFolders();
		}
	}

	public ObservableCollection<string> FolderNames
	{
		get => folderNames;
		set => this.RaiseAndSetIfChanged(ref folderNames, value);
	}

	public int SelectedFolderIndex
	{
		get => selectedFolderIndex;
		set => this.RaiseAndSetIfChanged(ref selectedFolderIndex, value);
	}

	public ObservableCollection<string> PodcastLibraryNames
	{
		get => podcastLibraryNames;
		set => this.RaiseAndSetIfChanged(ref podcastLibraryNames, value);
	}

	public int SelectedPodcastLibraryIndex
	{
		get => selectedPodcastLibraryIndex;
		set
		{
			this.RaiseAndSetIfChanged(ref selectedPodcastLibraryIndex, value);
			UpdatePodcastFolders();
		}
	}

	public ObservableCollection<string> PodcastFolderNames
	{
		get => podcastFolderNames;
		set => this.RaiseAndSetIfChanged(ref podcastFolderNames, value);
	}

	public int SelectedPodcastFolderIndex
	{
		get => selectedPodcastFolderIndex;
		set => this.RaiseAndSetIfChanged(ref selectedPodcastFolderIndex, value);
	}

	public bool IsConnecting
	{
		get => isConnecting;
		set
		{
			this.RaiseAndSetIfChanged(ref isConnecting, value);
			this.RaisePropertyChanged(nameof(CanConnect));
		}
	}

	public bool CanConnect => Enabled && !IsConnecting;

	public ICommand ConnectCommand { get; }

	// Labels from Configuration descriptions
	public string EnabledText { get; } = SettingsText.Label(nameof(Configuration.AudiobookshelfEnabled));
	public string IncludePdfsText { get; } = SettingsText.Label(nameof(Configuration.AudiobookshelfIncludePdfs));
	public string ServerUrlText { get; } = SettingsText.Label(nameof(Configuration.AudiobookshelfServerUrl));
	public string ApiTokenText { get; } = SettingsText.Label(nameof(Configuration.AudiobookshelfApiToken));
	public string LibraryText { get; } = SettingsText.Label(nameof(Configuration.AudiobookshelfLibraryId));
	public string FolderText { get; } = SettingsText.Label(nameof(Configuration.AudiobookshelfFolderId));
	public string PodcastLibraryText { get; } = SettingsText.Label(nameof(Configuration.AudiobookshelfPodcastLibraryId));
	public string PodcastFolderText { get; } = SettingsText.Label(nameof(Configuration.AudiobookshelfPodcastFolderId));
	public string PlaintextWarningText { get; } = Strings.AudiobookshelfSettingsVM_WarningTheAPITokenIsStored;
	public string ConnectButtonText { get; } = Strings.AudiobookshelfSettingsVM_ConnectRefresh;

	private void UpdateLibraryNames()
	{
		LibraryNames.Clear();
		foreach (var lib in bookLibraries)
			LibraryNames.Add($"{lib.Name} ({lib.Id})");
	}

	private void UpdateFolders()
	{
		FolderNames.Clear();
		SelectedFolderIndex = -1;

		if (SelectedLibraryIndex < 0 || SelectedLibraryIndex >= bookLibraries.Count)
			return;

		var library = bookLibraries[SelectedLibraryIndex];
		foreach (var folder in library.Folders)
			FolderNames.Add($"{folder.FullPath} ({folder.Id})");

		if (FolderNames.Count > 0)
			SelectedFolderIndex = 0;
	}

	private void UpdatePodcastLibraryNames()
	{
		PodcastLibraryNames.Clear();
		PodcastLibraryNames.Add(NoneLabel);
		foreach (var lib in podcastLibraries)
			PodcastLibraryNames.Add($"{lib.Name} ({lib.Id})");
	}

	private void UpdatePodcastFolders()
	{
		PodcastFolderNames.Clear();
		PodcastFolderNames.Add(NoneLabel);
		SelectedPodcastFolderIndex = 0;

		var podcastLibrary = SelectedPodcastLibrary();
		if (podcastLibrary is null)
			return;

		foreach (var folder in podcastLibrary.Folders)
			PodcastFolderNames.Add($"{folder.FullPath} ({folder.Id})");
	}

	private void ResetPodcastDropdowns()
	{
		UpdatePodcastLibraryNames();
		SelectedPodcastLibraryIndex = 0;
	}

	private AudiobookshelfApiService.Library? SelectedPodcastLibrary()
	{
		var libraryIndex = SelectedPodcastLibraryIndex - 1;
		if (libraryIndex < 0 || libraryIndex >= podcastLibraries.Count)
			return null;
		return podcastLibraries[libraryIndex];
	}

	private async Task ConnectAsync()
	{
		IsConnecting = true;
		StatusText = Strings.AudiobookshelfSettingsVM_Connecting;
		StatusIsError = false;

		try
		{
			var result = await AudiobookshelfApiService.ConnectAsync(ServerUrl, ApiToken);

			if (!string.IsNullOrEmpty(result.NormalizedServerUrl))
				ServerUrl = result.NormalizedServerUrl;

			StatusText = result.StatusMessage;
			StatusIsError = !result.Success;

			if (!result.Success)
				return;

			librariesLoaded = true;
			Libraries = result.Libraries.ToList();
			SelectedLibraryIndex = bookLibraries.Count > 0 ? 0 : -1;
			RestorePodcastSelection(config.AudiobookshelfPodcastLibraryId, config.AudiobookshelfPodcastFolderId);
		}
		finally
		{
			IsConnecting = false;
		}
	}

	private async Task RestoreLibrariesAsync()
	{
		try
		{
			if (string.IsNullOrWhiteSpace(config.AudiobookshelfServerUrl) || string.IsNullOrWhiteSpace(config.AudiobookshelfApiToken))
				return;

			var libs = await AudiobookshelfApiService.GetLibrariesAsync(config.AudiobookshelfServerUrl, config.AudiobookshelfApiToken);
			librariesLoaded = true;
			Libraries = libs;

			var savedLibIndex = bookLibraries.FindIndex(l => l.Id == config.AudiobookshelfLibraryId);
			if (savedLibIndex >= 0)
			{
				SelectedLibraryIndex = savedLibIndex;
				var library = bookLibraries[savedLibIndex];
				var savedFolderIndex = library.Folders.FindIndex(f => f.Id == config.AudiobookshelfFolderId);
				if (savedFolderIndex >= 0)
					SelectedFolderIndex = savedFolderIndex;
			}

			RestorePodcastSelection(config.AudiobookshelfPodcastLibraryId, config.AudiobookshelfPodcastFolderId);
		}
		catch
		{
			// Silently fail; user can manually reconnect. Saved podcast IDs stay until libraries load.
		}
	}

	private void RestorePodcastSelection(string? libraryId, string? folderId)
	{
		if (string.IsNullOrWhiteSpace(libraryId))
		{
			SelectedPodcastLibraryIndex = 0;
			return;
		}

		var savedLibIndex = podcastLibraries.FindIndex(l => l.Id == libraryId);
		if (savedLibIndex < 0)
		{
			SelectedPodcastLibraryIndex = 0;
			return;
		}

		SelectedPodcastLibraryIndex = savedLibIndex + 1;
		if (string.IsNullOrWhiteSpace(folderId))
			return;

		var library = podcastLibraries[savedLibIndex];
		var savedFolderIndex = library.Folders.FindIndex(f => f.Id == folderId);
		if (savedFolderIndex >= 0)
			SelectedPodcastFolderIndex = savedFolderIndex + 1;
	}

	public void SaveSettings(Configuration config)
	{
		config.AudiobookshelfEnabled = Enabled;
		config.AudiobookshelfIncludePdfs = IncludePdfs;
		config.AudiobookshelfServerUrl = AudiobookshelfApiService.TryNormalizeServerUrlForSave(ServerUrl);
		ServerUrl = config.AudiobookshelfServerUrl ?? "";
		config.AudiobookshelfApiToken = AudiobookshelfTokenStorage.EncryptToken(ApiToken.Trim());

		if (SelectedLibraryIndex >= 0 && bookLibraries.Count > SelectedLibraryIndex)
			config.AudiobookshelfLibraryId = bookLibraries[SelectedLibraryIndex].Id;
		else
			config.AudiobookshelfLibraryId = null;

		if (SelectedLibraryIndex >= 0 && SelectedFolderIndex >= 0)
		{
			var library = bookLibraries[SelectedLibraryIndex];
			if (library.Folders.Count > SelectedFolderIndex)
				config.AudiobookshelfFolderId = library.Folders[SelectedFolderIndex].Id;
			else
				config.AudiobookshelfFolderId = null;
		}
		else
			config.AudiobookshelfFolderId = null;

		if (!librariesLoaded)
			return;

		var podcastLibrary = SelectedPodcastLibrary();
		config.AudiobookshelfPodcastLibraryId = podcastLibrary?.Id;

		var podcastFolderIndex = SelectedPodcastFolderIndex - 1;
		if (podcastLibrary is not null && podcastFolderIndex >= 0 && podcastLibrary.Folders.Count > podcastFolderIndex)
			config.AudiobookshelfPodcastFolderId = podcastLibrary.Folders[podcastFolderIndex].Id;
		else
			config.AudiobookshelfPodcastFolderId = null;
	}
}
