using ApplicationServices;
using Avalonia.Threading;
using DataLayer;
using FileLiberator;
using LibationFileManager;
using LibationUiBase.Forms;
using ReactiveUI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace LibationAvalonia.ViewModels;

partial class MainVM
{
	public void Configure_Liberate() { }

	/// <summary> This gets called by the "Begin Book and PDF Backups" menu item. </summary>
	public async Task BackupAllBooks()
	{
		var books = await Task.Run(DbContexts.GetUnliberated_Flat_NoTracking);
		await BackupAllBooksAsync(books);
	}

	/// <param name="notifyIfNothingQueued">False for the automatic post-scan download, which runs unattended.</param>
	private async Task BackupAllBooksAsync(IEnumerable<LibraryBook> books, bool notifyIfNothingQueued = true)
	{
		try
		{
			var unliberated = books.UnLiberated().ToArray();

			if (await ProcessQueue.QueueDownloadDecryptAsync(unliberated, notifyIfNothingQueued: notifyIfNothingQueued))
				setQueueCollapseState(false);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Error(ex, "An error occurred while backing up all library books");
		}
	}

	/// <summary> This gets called by the "Begin PDF Only Backups" menu item. </summary>
	public async Task BackupAllPdfs()
	{
		var books = await Task.Run(() => DbContexts.GetLibrary_Flat_NoTracking());
		if (await ProcessQueue.QueueDownloadPdfAsync(books))
			setQueueCollapseState(false);
	}

	public string WishlistSaveToolStripText { get; private set; } = "Save all wishlist info: 0";
	public bool AnyUnsavedWishlistBooks { get; private set; }

	public async Task SaveAllWishlistMetadataAsync()
	{
		try
		{
			var library = await Task.Run(() => DbContexts.GetLibrary_Flat_NoTracking());
			var unsaved = WishlistBookSaver.GetUnsavedWishlistBooks(library);
			if (unsaved.Count == 0)
			{
				await MessageBox.Show("All wishlist titles already have their info saved.", "Wishlist");
				RefreshWishlistSaveMenu(library);
				return;
			}

			var saved = await WishlistBookSaver.SaveAllUnsavedAsync(unsaved);
			foreach (var book in unsaved)
				RefreshWishlistEntry(book);

			RefreshWishlistSaveMenu(await Task.Run(() => DbContexts.GetLibrary_Flat_NoTracking()));
			await MessageBox.Show($"Saved wishlist info for {saved} of {unsaved.Count} titles.", "Wishlist");
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Error(ex, "Could not save wishlist info for the library");
			await MessageBox.Show($"Could not save wishlist info.\r\n{ex.Message}", "Wishlist", MessageBoxButtons.OK, MessageBoxIcon.Error);
		}
	}

	internal void RefreshWishlistSaveMenu(IEnumerable<LibraryBook>? libraryBooks = null)
	{
		var books = libraryBooks ?? DbContexts.GetLibrary_Flat_NoTracking();
		var remaining = WishlistBookSaver.GetUnsavedWishlistBooks(books).Count;
		AnyUnsavedWishlistBooks = remaining > 0;
		WishlistSaveToolStripText = remaining > 0
			? $"Save all wishlist info: {remaining} remaining"
			: "All wishlist info has been saved";
		this.RaisePropertyChanged(nameof(AnyUnsavedWishlistBooks));
		this.RaisePropertyChanged(nameof(WishlistSaveToolStripText));
	}

	public async Task ConvertAllToMp3Async()
	{
		var result = await MessageBox.Show(MainWindow,
			"This converts all m4b titles in your library to mp3 files. Original files are not deleted."
			+ "\r\nFor large libraries this will take a long time and will take up more disk space."
			+ "\r\n\r\nContinue?"
			+ "\r\n\r\n(To always download titles as mp3 instead of m4b, go to Settings: Download my books as .MP3 files)",
			"Convert all M4b => Mp3?",
			MessageBoxButtons.YesNo,
			MessageBoxIcon.Warning);
		if (result == DialogResult.Yes && await ProcessQueue.QueueConvertToMp3Async(await Task.Run(() => DbContexts.GetLibrary_Flat_NoTracking())))
			setQueueCollapseState(false);
	}

	private void setQueueCollapseState(bool collapsed)
	{
		QueueOpen = !collapsed;
		Configuration.Instance.SetNonString(!collapsed, nameof(QueueOpen));
	}
}
