using LibationFileManager;
using LibationUiBase.Forms;
using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace LibationUiBase;

/// <summary>
/// Shared copy and file workflows for exporting/importing the portable file-conversion settings.
/// </summary>
public static class ConversionSettingsUi
{
	public const string SectionLabel = "File conversion settings";

	public const string SectionDescription
		= "Share naming templates, replacement characters, audio quality and fix-up options as a JSON file. "
		+ "Paths, accounts, tokens, Audiobookshelf credentials and window layout are never included. "
		+ "Export uses saved settings, so save this dialog before exporting.";

	public const string ExportButtonText = "Export conversion settings...";
	public const string ImportButtonText = "Import conversion settings...";

	public const string ExportButtonToolTip
		= "Save this settings dialog first, then save the file conversion settings to a JSON file that can be imported by another Libation user or computer.";

	public const string ImportButtonToolTip
		= "Load file conversion settings from a JSON file exported by another Libation user or computer. Save this settings dialog first so unsaved changes are not overwritten.";

	public const string ExportCaption = "Export conversion settings";
	public const string ExportSucceededCaption = "Conversion settings exported";
	public const string ExportFailedCaption = "Export failed";

	public const string ImportCaption = "Import conversion settings";
	public const string ImportSucceededCaption = "Conversion settings imported";
	public const string ImportFailedCaption = "Import failed";

	public const string ImportConfirmBody
		= "Import conversion settings from this file?\r\n\r\n"
		+ "This updates your naming templates, replacement characters, audio quality and fix-up options. "
		+ "Settings not in the file and all other settings are left unchanged.";

	public static string ExportSucceededMessage(string filePath)
		=> $"Wrote conversion settings to:\r\n{filePath}\r\n\r\n"
		+ "Share this file with your group, or import it on another computer.";

	public static string ImportSucceededMessage(string filePath, ConversionSettingsImportResult result)
	{
		var message = new StringBuilder()
			.Append($"Imported conversion settings from:\r\n{filePath}\r\n\r\n")
			.Append("The imported settings are already saved and apply to the next book you liberate.");

		if (result.Notes.Count > 0)
		{
			message.Append("\r\n\r\nNotes:");
			foreach (var note in result.Notes)
				message.Append("\r\n- ").Append(note);
		}
		if (result.Warnings.Count > 0)
		{
			message.Append("\r\n\r\nWarnings:");
			foreach (var warning in result.Warnings)
				message.Append("\r\n- ").Append(warning);
		}
		return message.ToString();
	}

	/// <summary>Ask the user to confirm replacing their conversion settings. Returns true when they choose Yes.</summary>
	public static async Task<bool> ConfirmImportAsync(object? owner)
	{
		var confirm = await MessageBoxBase.Show(
			owner,
			ImportConfirmBody,
			ImportCaption,
			MessageBoxButtons.YesNo,
			MessageBoxIcon.Warning,
			defaultButton: MessageBoxDefaultButton.Button2);

		return confirm == DialogResult.Yes;
	}

	/// <summary>
	/// Export the conversion settings from <paramref name="config"/> to <paramref name="filePath"/>.
	/// Shows success/error. Caller obtains <paramref name="filePath"/> via a save-file dialog.
	/// </summary>
	public static async Task<bool> ExportToFileAsync(object? owner, Configuration config, string filePath)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

		try
		{
			var json = ConversionSettingsTransfer.ExportToJson(config);
			File.WriteAllText(filePath, json);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Warning(ex, "Conversion settings export failed");
			await MessageBoxBase.Show(
				owner,
				$"Could not export conversion settings:\r\n{ex.Message}",
				ExportFailedCaption,
				MessageBoxButtons.OK,
				MessageBoxIcon.Error);
			return false;
		}

		await MessageBoxBase.Show(
			owner,
			ExportSucceededMessage(filePath),
			ExportSucceededCaption,
			MessageBoxButtons.OK,
			MessageBoxIcon.Information);
		return true;
	}

	/// <summary>
	/// Import conversion settings from <paramref name="filePath"/> into <paramref name="config"/>.
	/// The file is fully validated before anything is written; on failure the configuration is unchanged.
	/// Shows success/error. Returns true when the import applied, so the caller can refresh its UI.
	/// </summary>
	public static async Task<bool> ImportFromFileAsync(object? owner, Configuration config, string filePath)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

		ConversionSettingsImportResult result;
		try
		{
			var json = File.ReadAllText(filePath);
			result = ConversionSettingsTransfer.ImportFromJson(config, json);
		}
		catch (InvalidConversionSettingsException ex)
		{
			Serilog.Log.Logger.Warning(ex, "Conversion settings import rejected");
			await MessageBoxBase.Show(
				owner,
				$"Could not import conversion settings. Nothing was changed.\r\n\r\n{ex.Message}",
				ImportFailedCaption,
				MessageBoxButtons.OK,
				MessageBoxIcon.Error);
			return false;
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Warning(ex, "Conversion settings import failed");
			await MessageBoxBase.Show(
				owner,
				$"Could not read the conversion settings file. Nothing was changed.\r\n\r\n{ex.Message}",
				ImportFailedCaption,
				MessageBoxButtons.OK,
				MessageBoxIcon.Error);
			return false;
		}

		await MessageBoxBase.Show(
			owner,
			ImportSucceededMessage(filePath, result),
			ImportSucceededCaption,
			MessageBoxButtons.OK,
			result.HasWarnings ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
		return true;
	}
}