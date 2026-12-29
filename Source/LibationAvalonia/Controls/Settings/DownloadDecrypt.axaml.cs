using Avalonia.Controls;
using Avalonia.Platform.Storage;
using FileManager;
using LibationAvalonia.Dialogs;
using LibationAvalonia.ViewModels.Settings;
using LibationFileManager;
using LibationFileManager.Templates;
using LibationUiBase.Forms;
using LibationUiBase.Resources;
using System.Linq;
using System.Threading.Tasks;

namespace LibationAvalonia.Controls.Settings;

public partial class DownloadDecrypt : UserControl
{
	private DownloadDecryptSettingsVM? _viewModel => DataContext as DownloadDecryptSettingsVM;
	public DownloadDecrypt()
	{
		InitializeComponent();
		if (Design.IsDesignMode)
		{
			DataContext = new DownloadDecryptSettingsVM(Configuration.CreateMockInstance());
		}
	}

	public async void EditFolderTemplateButton_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
	{
		if (_viewModel is null || _viewModel.Config.Books is not LongPath books) return;
		var newTemplate = await editTemplate(TemplateEditor<Templates.FolderTemplate>.CreateFilenameEditor(books, _viewModel.FolderTemplate));
		if (newTemplate is not null)
			_viewModel.FolderTemplate = newTemplate;
	}

	public async void EditFileTemplateButton_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
	{
		if (_viewModel is null || _viewModel.Config.Books is not LongPath books) return;
		var newTemplate = await editTemplate(TemplateEditor<Templates.FileTemplate>.CreateFilenameEditor(books, _viewModel.FileTemplate));
		if (newTemplate is not null)
			_viewModel.FileTemplate = newTemplate;
	}

	public async void EditChapterFileTemplateButton_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
	{
		if (_viewModel is null || _viewModel.Config.Books is not LongPath books) return;
		var newTemplate = await editTemplate(TemplateEditor<Templates.ChapterFileTemplate>.CreateFilenameEditor(books, _viewModel.ChapterFileTemplate));
		if (newTemplate is not null)
			_viewModel.ChapterFileTemplate = newTemplate;
	}

	public async void EditCharReplacementButton_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
	{
		if (_viewModel is null) return;
		var form = new EditReplacementChars(_viewModel.Config);
		await form.ShowDialog<DialogResult>(this.GetParentWindow());
	}

	public async void BrowsePostProcessingScriptButton_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
	{
		if (_viewModel is null || this.GetParentWindow() is not Window window)
			return;

		var options = new FilePickerOpenOptions
		{
			Title = Strings.DownloadDecrypt_SelectPostProcessingScript,
			AllowMultiple = false,
			FileTypeFilter =
			[
				new FilePickerFileType(Strings.DownloadDecrypt_ScriptsAndPrograms) { Patterns = ["*.bat", "*.cmd", "*.ps1", "*.exe", "*.sh", "*.py", "*"] },
				new FilePickerFileType(Strings.DownloadDecrypt_AllFiles) { Patterns = ["*"] }
			]
		};

		if (!string.IsNullOrWhiteSpace(_viewModel.PostProcessingScript))
		{
			try
			{
				var directory = System.IO.Path.GetDirectoryName(_viewModel.PostProcessingScript);
				if (!string.IsNullOrWhiteSpace(directory))
					options.SuggestedStartLocation = await window.StorageProvider.TryGetFolderFromPathAsync(directory);
			}
			catch (System.Exception)
			{
				// A hand-typed path that is not a valid filesystem path should not block browsing.
			}
		}

		var selectedFiles = await window.StorageProvider.OpenFilePickerAsync(options);
		var selectedFile = selectedFiles.SingleOrDefault()?.TryGetLocalPath();
		if (selectedFile is not null)
			_viewModel.PostProcessingScript = selectedFile;
	}

	public void ClearPostProcessingScriptButton_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
	{
		if (_viewModel is not null)
			_viewModel.PostProcessingScript = "";
	}


	private async Task<string?> editTemplate(ITemplateEditor template)
	{
		var form = new EditTemplateDialog(template);
		if (await form.ShowDialog<DialogResult>(this.GetParentWindow()) == DialogResult.OK)
			return template.EditingTemplate.TemplateText;
		else return null;
	}
}
