using AssertionHelper;
using LibationFileManager.Templates;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;
using Template = LibationFileManager.Templates.Templates;

namespace LibationFileManager.Tests;

[TestClass]
public class TemplateEditorWarningsTests
{
	[TestMethod]
	public void folder_without_id_warns_when_file_also_lacks_id()
	{
		Template.TryGetTemplate<Template.FileTemplate>("<title>", out var fileTemplate).Should().BeTrue();
		var editor = TemplateEditor<Template.FolderTemplate>.CreateFilenameEditor("C:\\Books", "<title short>", fileTemplate);

		editor.HasWarnings.Should().BeTrue();
		CollectionAssert.Contains(editor.Warnings.ToList(), Template.WarningNoIdTag);
	}

	[TestMethod]
	public void folder_without_id_does_not_warn_when_file_has_id()
	{
		Template.TryGetTemplate<Template.FileTemplate>("<title> [<id>]", out var fileTemplate).Should().BeTrue();
		var editor = TemplateEditor<Template.FolderTemplate>.CreateFilenameEditor("C:\\Books", "<title short>", fileTemplate);

		CollectionAssert.DoesNotContain(editor.Warnings.ToList(), Template.WarningNoIdTag);
	}

	[TestMethod]
	public void file_without_id_does_not_warn_when_folder_has_id()
	{
		Template.TryGetTemplate<Template.FolderTemplate>("<title short> [<id>]", out var folderTemplate).Should().BeTrue();
		var editor = TemplateEditor<Template.FileTemplate>.CreateFilenameEditor("C:\\Books", "<title>", folderTemplate);

		CollectionAssert.DoesNotContain(editor.Warnings.ToList(), Template.WarningNoIdTag);
	}

	[TestMethod]
	public void file_without_id_warns_when_folder_also_lacks_id()
	{
		Template.TryGetTemplate<Template.FolderTemplate>("<title short>", out var folderTemplate).Should().BeTrue();
		var editor = TemplateEditor<Template.FileTemplate>.CreateFilenameEditor("C:\\Books", "<title>", folderTemplate);

		editor.HasWarnings.Should().BeTrue();
		CollectionAssert.Contains(editor.Warnings.ToList(), Template.WarningNoIdTag);
	}

	[TestMethod]
	public void updating_template_text_updates_id_warning()
	{
		Template.TryGetTemplate<Template.FileTemplate>("<title>", out var fileTemplate).Should().BeTrue();
		var editor = TemplateEditor<Template.FolderTemplate>.CreateFilenameEditor("C:\\Books", "<title short> [<id>]", fileTemplate);

		CollectionAssert.DoesNotContain(editor.Warnings.ToList(), Template.WarningNoIdTag);

		editor.SetTemplateText("<title short>").Should().BeTrue();
		CollectionAssert.Contains(editor.Warnings.ToList(), Template.WarningNoIdTag);

		editor.SetTemplateText("<title short> [<id>]").Should().BeTrue();
		CollectionAssert.DoesNotContain(editor.Warnings.ToList(), Template.WarningNoIdTag);
	}

	[TestMethod]
	public void chapter_file_without_id_warns_only_when_folder_also_lacks_id()
	{
		Template.TryGetTemplate<Template.FolderTemplate>("<title short>", out var folderWithoutId).Should().BeTrue();
		var editorWithoutId = TemplateEditor<Template.ChapterFileTemplate>.CreateFilenameEditor("C:\\Books", "<title> - <ch# 0>", folderWithoutId);
		CollectionAssert.Contains(editorWithoutId.Warnings.ToList(), Template.WarningNoIdTag);

		Template.TryGetTemplate<Template.FolderTemplate>("<title short> [<id>]", out var folderWithId).Should().BeTrue();
		var editorWithId = TemplateEditor<Template.ChapterFileTemplate>.CreateFilenameEditor("C:\\Books", "<title> - <ch# 0>", folderWithId);
		CollectionAssert.DoesNotContain(editorWithId.Warnings.ToList(), Template.WarningNoIdTag);
	}

	[TestMethod]
	public void chapter_title_without_id_does_not_warn()
	{
		var editor = TemplateEditor<Template.ChapterTitleTemplate>.CreateNameEditor("<ch#> - <ch title>");
		CollectionAssert.DoesNotContain(editor.Warnings.ToList(), Template.WarningNoIdTag);
	}
}
