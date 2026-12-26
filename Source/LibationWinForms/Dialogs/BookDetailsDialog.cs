using ApplicationServices;
using DataLayer;
using Dinah.Core;
using LibationFileManager;
using LibationUiBase.GridView;
using System;
using System.Linq;
using System.Windows.Forms;

namespace LibationWinForms.Dialogs;

public partial class BookDetailsDialog : Form
{
	public class liberatedComboBoxItem
	{
		public LiberatedStatus Status { get; set; }
		public string? Text { get; set; }
		public override string? ToString() => Text;
	}

	// Null when the user left the value alone. A download can finish while this dialog is open, and saving the
	// values it opened with would undo that.
	public string? NewTags { get; private set; }
	public LiberatedStatus? BookLiberatedStatus { get; private set; }
	public LiberatedStatus? PdfLiberatedStatus { get; private set; }

	private string? originalTags;
	private object? originalBookItem;
	private object? originalPdfItem;

	private Book? Book => LibraryBook?.Book;

	public BookDetailsDialog()
	{
		InitializeComponent();
		this.SetLibationIcon();
		audibleLink.SetLinkLabelColors();
	}

	/// <summary>The grid row being edited. Its <see cref="GridEntry.LibraryBook"/> can be replaced while this window is open.</summary>
	public LibraryBookEntry? Entry
	{
		get => field;
		set
		{
			field = value;
			LibraryBook = field?.LibraryBook;
		}
	}

	private LibraryBook? LibraryBook
	{
		get => field;
		set
		{
			field = value;
			initDetails();
			initTags();
			initLiberated();
		}
	}

	// 1st draft: lazily cribbed from GridEntry.ctor()
	private void initDetails()
	{
		if (Book is null)
			return;
		audibleLink.LinkVisited = false;
		this.Text = Book.TitleWithSubtitle;
		dolbyAtmosPb.Visible = Book.IsSpatial;
		dolbyAtmosPb.Image = Application.IsDarkModeEnabled ? Properties.Resources.Dolby_Atmos_Vertical_80_dark : Properties.Resources.Dolby_Atmos_Vertical_80;

		var picture = (Book.PictureId ?? Book.PictureLarge) is not string picId ? null
			: PictureStorage.GetPicture(new(picId, PictureSize._80x80)).bytes;
		this.coverPb.Image = WinFormsUtil.TryLoadImageOrDefault(picture, PictureSize._80x80);

		var title = string.IsNullOrEmpty(Book.Subtitle) ? Book.Title : $"{Book.Title}\r\n        {Book.Subtitle}";
		var t = $"""
		Title: {title}
		Author(s): {Book.AuthorNames}
		Narrator(s): {Book.NarratorNames}
		Length: {(Book.LengthInMinutes == 0 ? "" : $"{Book.LengthInMinutes / 60} hr {Book.LengthInMinutes % 60} min")}
		Category: {string.Join(", ", Book.LowestCategoryNames())}
		Purchase Date: {LibraryBook!.DateAdded:d}
		Language: {Book.Language}
		Audible ID: {Book.AudibleProductId}
		""";

		var seriesNames = Book.SeriesNames();
		if (!string.IsNullOrWhiteSpace(seriesNames))
			t += $"\r\nSeries: {seriesNames}";

		var bookRating = Book.Rating?.ToStarString();
		if (!string.IsNullOrWhiteSpace(bookRating))
			t += $"\r\nBook Rating:\r\n{bookRating}";

		var myRating = Book.UserDefinedItem.Rating?.ToStarString();
		if (!string.IsNullOrWhiteSpace(myRating))
			t += $"\r\nMy Rating:\r\n{myRating}";

		this.detailsTb.Text = t;
	}
	private void initTags() => this.newTagsTb.Text = originalTags = Book?.UserDefinedItem.Tags ?? "";
	private void initLiberated()
	{
		if (Book is null)
			return;
		{
			var status = Book.UserDefinedItem.BookStatus;
			this.bookLiberatedCb.Items.Clear();
			this.bookLiberatedCb.Items.Add(new liberatedComboBoxItem { Status = LiberatedStatus.Liberated, Text = "Downloaded" });
			this.bookLiberatedCb.Items.Add(new liberatedComboBoxItem { Status = LiberatedStatus.NotLiberated, Text = "Download Pending" });

			// this should only appear if is already an error. User should not be able to set status to error, only away from error
			if (status == LiberatedStatus.Error)
				this.bookLiberatedCb.Items.Add(new liberatedComboBoxItem { Status = LiberatedStatus.Error, Text = "Error" });

			setDefaultComboBox(this.bookLiberatedCb, status);
			originalBookItem = this.bookLiberatedCb.SelectedItem;
		}

		{
			var status = Book.UserDefinedItem.PdfStatus;
			this.pdfLiberatedCb.Items.Clear();
			this.pdfLiberatedCb.Enabled = status is not null;
			if (status is not null)
			{
				this.pdfLiberatedCb.Items.Add(new liberatedComboBoxItem { Status = LiberatedStatus.Liberated, Text = "Downloaded" });
				this.pdfLiberatedCb.Items.Add(new liberatedComboBoxItem { Status = LiberatedStatus.NotLiberated, Text = "Download Pending" });

				setDefaultComboBox(this.pdfLiberatedCb, status);
				originalPdfItem = this.pdfLiberatedCb.SelectedItem;
			}
		}
	}
	private static void setDefaultComboBox(ComboBox comboBox, LiberatedStatus? status)
	{
		if (!status.HasValue)
		{
			comboBox.SelectedIndex = 0;
			return;
		}

		var item = comboBox.Items.Cast<liberatedComboBoxItem>().SingleOrDefault(item => item.Status == status.Value);
		if (item is not null)
			comboBox.SelectedItem = item;
		else
			comboBox.SelectedIndex = 0;
	}

	private async void saveBtn_Click(object sender, EventArgs e)
	{
		NewTags = this.newTagsTb.Text != originalTags ? this.newTagsTb.Text : null;
		BookLiberatedStatus = bookLiberatedCb.SelectedItem is liberatedComboBoxItem bStatus && bStatus != originalBookItem ? bStatus.Status : null;
		PdfLiberatedStatus = pdfLiberatedCb.Enabled && pdfLiberatedCb.SelectedItem is liberatedComboBoxItem pStatus && pStatus != originalPdfItem ? pStatus.Status : null;

		if (Entry is not { } entry)
			return;

		var (savedTags, savedBookItem, savedPdfItem) = (this.newTagsTb.Text, bookLiberatedCb.SelectedItem, pdfLiberatedCb.SelectedItem);

		Invoke(() => saveBtn.Enabled = cancelBtn.Enabled = false);
		await entry.LibraryBook.UpdateUserDefinedItemAsync(NewTags, BookLiberatedStatus, PdfLiberatedStatus);
		// This window stays open after saving, so the next save compares against these.
		// Unless another book was opened in it meanwhile, which has its own.
		if (Entry == entry)
			(originalTags, originalBookItem, originalPdfItem) = (savedTags, savedBookItem, savedPdfItem);
		Invoke(() => saveBtn.Enabled = cancelBtn.Enabled = true);
	}

	private void cancelBtn_Click(object sender, EventArgs e)
	{
		this.DialogResult = DialogResult.Cancel;
		this.Close();
	}

	private void audibleLink_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
	{
		if (Book is null)
			return;
		var locale = AudibleApi.Localization.Get(Book.Locale);
		var link = $"https://www.audible.{locale.TopDomain}/pd/{Book.AudibleProductId}";
		Go.To.Url(link);
		e.Link?.Visited = true;
	}
}
