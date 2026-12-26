using LibationFileManager;
using LibationUiBase;
using LibationUiBase.Forms;
using System.Collections.Generic;
using System.IO;

namespace LibationAvalonia.Dialogs;

public partial class LibationFilesDialog : DialogWindow, ILibationInstallLocation
{
	public class DirSelectOptions
	{
		public List<Configuration.KnownDirectories> KnownDirectories { get; } = Configuration.SelectableKnownDirectories(
		[
			Configuration.KnownDirectories.UserProfile,
			Configuration.KnownDirectories.AppDir,
			Configuration.KnownDirectories.MyDocs
		]);

		public string? Directory { get; set; }
	}

	private readonly DirSelectOptions dirSelectOptions;
	public string? SelectedDirectory => dirSelectOptions.Directory;

	public LibationFilesDialog() : base(saveAndRestorePosition: false)
	{
		InitializeComponent();

		DataContext = dirSelectOptions = new();
	}

	public LibationFilesDialog(string initialDir)
	{
		dirSelectOptions = new();
		dirSelectOptions.Directory = Directory.Exists(initialDir) ? initialDir : Configuration.GetKnownDirectoryPath(Configuration.KnownDirectories.UserProfile);
		InitializeComponent();

		DataContext = dirSelectOptions;
	}

	public async void Save_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
	{
		if (SelectedDirectory is not null && !Configuration.IsPathPersistentUnderFlatpak(SelectedDirectory))
		{
			await MessageBox.Show(
				$"""
				Flatpak does not keep files in this folder. Libation's settings and library would be deleted when Libation closes:
				{SelectedDirectory}

				Choose a folder inside one of these:

				{string.Join(Environment.NewLine, new[] { Configuration.MyMusic, Configuration.MyDocs, Configuration.UserProfile }.Distinct())}
				""",
				"Folder is not kept by Flatpak", MessageBoxButtons.OK, MessageBoxIcon.Error, saveAndRestorePosition: false);
			return;
		}

		if (SelectedDirectory is not null && !Directory.Exists(SelectedDirectory))
		{
			try
			{
				Directory.CreateDirectory(SelectedDirectory);
			}
			catch
			{
				await MessageBox.Show("Not saving change to Libation Files location. This folder does not exist:\r\n" + SelectedDirectory, "Folder does not exist", MessageBoxButtons.OK, MessageBoxIcon.Error, saveAndRestorePosition: false);
				return;
			}
		}

		await SaveAndCloseAsync();
	}
}
