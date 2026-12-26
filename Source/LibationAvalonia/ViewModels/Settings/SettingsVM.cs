using LibationFileManager;

namespace LibationAvalonia.ViewModels.Settings;

public class SettingsVM
{
	public SettingsVM(Configuration config)
	{
		ImportantSettings = new ImportantSettingsVM(config);
		ImportSettings = new ImportSettingsVM(config);
		DownloadDecryptSettings = new DownloadDecryptSettingsVM(config);
		AudioSettings = new AudioSettingsVM(config);
		AudiobookshelfSettings = new AudiobookshelfSettingsVM(config);

		// Keep the duplicated SaveMetadataToFile checkboxes in sync across tabs.
		DownloadDecryptSettings.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(DownloadDecryptSettingsVM.SaveMetadataToFile))
				AudioSettings.SaveMetadataToFile = DownloadDecryptSettings.SaveMetadataToFile;
		};
		AudioSettings.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(AudioSettingsVM.SaveMetadataToFile))
				DownloadDecryptSettings.SaveMetadataToFile = AudioSettings.SaveMetadataToFile;
		};
	}

	public ImportantSettingsVM ImportantSettings { get; private set; }
	public ImportSettingsVM ImportSettings { get; private set; }
	public DownloadDecryptSettingsVM DownloadDecryptSettings { get; private set; }
	public AudioSettingsVM AudioSettings { get; private set; }
	public AudiobookshelfSettingsVM AudiobookshelfSettings { get; private set; }

	/// <summary>
	/// Refresh the page view models after conversion settings were imported directly into
	/// <paramref name="config"/>, so saving this dialog does not overwrite the imported values
	/// with stale page state and unrelated unsaved edits are kept.
	/// </summary>
	public void ReloadConversionSettings(Configuration config)
	{
		ImportantSettings.ReloadConversionSettings(config);
		DownloadDecryptSettings.ReloadConversionSettings(config);
		AudioSettings.ReloadConversionSettings(config);
	}

	public void SaveSettings(Configuration config)
	{
		ImportantSettings.SaveSettings(config);
		ImportSettings.SaveSettings(config);
		DownloadDecryptSettings.SaveSettings(config);
		AudioSettings.SaveSettings(config);
		AudiobookshelfSettings.SaveSettings(config);
	}
}
