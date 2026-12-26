using Avalonia.Controls;
using FileManager;
using LibationAvalonia.ViewModels.Settings;
using LibationFileManager;
using LibationUiBase;
using LibationUiBase.Forms;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace LibationAvalonia.Dialogs;

public partial class SettingsDialog : DialogWindow
{
	private readonly SettingsVM settingsDisp;

	private readonly Configuration config = Design.IsDesignMode ? Configuration.CreateMockInstance() : Configuration.Instance;
	public SettingsDialog()
	{
		InitializeComponent();

		DataContext = settingsDisp = new(config);
	}

	/// <summary>
	/// Conversion settings were imported directly into <see cref="Configuration"/> from the
	/// Important settings tab. Refresh the conversion-related page view models so saving this
	/// dialog does not overwrite the imported values with stale page state.
	/// </summary>
	public void ReloadConversionSettings()
		=> settingsDisp.ReloadConversionSettings(config);

	private async Task<bool> ValidateBooksLocationAsync()
	{
		if (string.IsNullOrWhiteSpace(settingsDisp.ImportantSettings.BooksDirectory))
		{
			await MessageBox.Show(this.GetParentWindow(), "Cannot set Books Location to blank", "Location is blank", MessageBoxButtons.OK, MessageBoxIcon.Error);
			return false;
		}

		// Inside Flatpak only a few folders are shared with the host; the rest of $HOME is a tmpfs that
		// is wiped when Libation exits, so accepting a Books path there would silently lose books.
		if (!Configuration.IsPathPersistentUnderFlatpak(settingsDisp.ImportantSettings.GetBooksDirectory()))
		{
			await MessageBox.Show(
				this.GetParentWindow(),
				$"""
				Flatpak only lets Libation keep files in your Music folder, your Documents folder, ~/Libation or a folder you shared with it.
				Any other folder inside the sandbox is temporary, and books saved there are deleted when Libation closes.

				Choose a Books location inside one of those folders:

				{string.Join(Environment.NewLine, new[] { Configuration.MyMusic, Configuration.MyDocs, Configuration.UserProfile }.Distinct())}
				""",
				"Books location is not kept by Flatpak",
				MessageBoxButtons.OK,
				MessageBoxIcon.Error);
			return false;
		}

		return true;
	}

	protected override async Task SaveAndCloseAsync()
	{
		#region validation

		if (!await ValidateBooksLocationAsync())
			return;

		#endregion

		var tokenDecision = await settingsDisp.ImportantSettings.PromptOnSaveAsync(this);
		if (tokenDecision == TokenStorageSaveDecision.Abort)
			return;

		settingsDisp.SaveSettings(config);

		if (tokenDecision == TokenStorageSaveDecision.SavePreferenceAndConvert)
		{
			var converted = await settingsDisp.ImportantSettings.ConvertAfterSaveAsync(this);
			if (!converted)
				return;
		}

		await MessageBox.VerboseLoggingWarning_ShowIfTrue();
		await base.SaveAndCloseAsync();
	}

	public async void SaveButton_Clicked(object sender, Avalonia.Interactivity.RoutedEventArgs e)
	{
		if (!await ValidateBooksLocationAsync())
			return;

		LongPath lonNewBooks = settingsDisp.ImportantSettings.GetBooksDirectory();
		IsEnabled = false;
		try
		{
			await Task.Run(() => DirectoryCreator.Create(lonNewBooks));
		}
		catch (Exception ex)
		{
			await MessageBox.Show(this, $"Error creating Books Location:\n\n{ex.Message}", "Error creating directory", MessageBoxButtons.OK, MessageBoxIcon.Error);
			return;
		}
		finally
		{
			IsEnabled = true;
		}

		// Closed while waiting for the folder
		if (!IsVisible)
			return;

		await SaveAndCloseAsync();
	}
}
