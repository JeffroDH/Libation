using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using FileManager;
using LibationAvalonia.ViewModels.Settings;
using LibationFileManager;
using System.Linq;
using System.Threading.Tasks;

using LibationAvalonia;

namespace LibationAvalonia.Controls.Settings;

public partial class Import : UserControl
{
	public Import()
	{
		InitializeComponent();

		if (Design.IsDesignMode)
		{
			DataContext = new ImportSettingsVM(Configuration.CreateMockInstance());
		}
	}

	public async void BrowsePreviewFolder_Click(object? sender, RoutedEventArgs e)
	{
		if (DataContext is not ImportSettingsVM vm)
			return;

		var window = this.GetParentWindow();
		if (window is null)
			return;

		var options = new FolderPickerOpenOptions { AllowMultiple = false };
		var start = await Task.Run(() => FolderPickerInitialPath.GetExistingDirectoryOrNull(vm.WishlistPreviewFolder)
			?? FolderPickerInitialPath.GetExistingDirectoryOrNull(Configuration.Instance.Books?.Path));
		if (start is not null)
		{
			var loc = await window.StorageProvider.TryGetFolderFromPathAsync(start);
			if (loc is not null)
				options.SuggestedStartLocation = loc;
		}

		var selectedFolders = await window.StorageProvider.OpenFolderPickerAsync(options);
		if (selectedFolders.SingleOrDefault()?.TryGetLocalPath() is string picked)
		{
			vm.WishlistPreviewFolder = picked;
			previewFolderTb.Text = picked;
		}
	}
}
