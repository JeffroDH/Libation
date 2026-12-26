using ApplicationServices;
using DataLayer;
using LibationFileManager;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LibationUiBase;

public class FoundAudiobook
{
	public string ID => Entry.Id;
	public string FileName { get; }
	public FilePathCache.CacheEntry Entry { get; }
	public FoundAudiobook(FilePathCache.CacheEntry entry)
	{
		Entry = entry;
		FileName = Path.GetFileName(entry.Path);
	}
}
public class LocatedAudiobooksViewModel : ReactiveObject
{
	public IList<FoundAudiobook> FoundFiles { get; }
	public int FoundAsinCount { get => field; private set => RaiseAndSetIfChanged(ref field, value); }
	private readonly HashSet<string> foundAsinsSet = [];
	public LocatedAudiobooksViewModel(IList<FoundAudiobook> fileList)
	{
		FoundFiles = fileList;
	}

	public void AddFoundFile(FilePathCache.CacheEntry entry)
	{
		FoundAudiobook foundFile = new(entry);
		Invoke(() => FoundFiles?.Add(foundFile));
		if (!foundAsinsSet.Contains(entry.Id))
		{
			foundAsinsSet.Add(entry.Id);
			FoundAsinCount = foundAsinsSet.Count;
		}
	}

	public async Task FindAndAddBooksAsync(string searchdir, CancellationToken cancellation)
	{
		await Task.Run(() => FindAndAddBooksInternal(searchdir, cancellation), cancellation).ConfigureAwait(false);
	}

	/// <summary>
	/// Saving one book costs as much as saving hundreds: it writes the file locations and the search index, and
	/// refreshes the grid. So save what was found once in a while.
	/// </summary>
	private static readonly TimeSpan saveInterval = TimeSpan.FromSeconds(1);

	private async Task FindAndAddBooksInternal(string searchdir, CancellationToken cancellation)
	{
		List<FilePathCache.CacheEntry> unsaved = [];
		var sinceSave = Stopwatch.StartNew();

		try
		{
			await foreach (var book in AudioFileStorage.FindAudiobooksAsync(searchdir, cancellation))
			{
				unsaved.Add(book);
				show(book);

				if (sinceSave.Elapsed >= saveInterval)
				{
					await save();
					sinceSave.Restart();
				}
			}
		}
		finally
		{
			await save();
		}

		// A file that cannot be shown, because the window is closing for example, is still saved.
		void show(FilePathCache.CacheEntry book)
		{
			try
			{
				if (!cancellation.IsCancellationRequested)
					AddFoundFile(book);
			}
			catch (Exception ex)
			{
				Serilog.Log.Error(ex, "Error showing found audiobook file. {@audioFile}", book);
			}
		}

		async Task save()
		{
			if (unsaved.Count == 0)
				return;

			try
			{
				FilePathCache.Insert(unsaved);

				// Read again each time, because scans and downloads go on during the search.
				var ids = unsaved.Select(f => f.Id).ToHashSet();
				var books = DbContexts.GetLibrary_Flat_NoTracking(includeParents: true)
					.Where(lb => ids.Contains(lb.Book.AudibleProductId))
					.DistinctBy(lb => lb.Book.AudibleProductId)
					.Where(lb => lb.Book.UserDefinedItem.BookStatus is not LiberatedStatus.Liberated)
					.ToList();
				if (books.Count > 0)
					await books.UpdateBookStatusAsync(LiberatedStatus.Liberated);
			}
			catch (Exception ex)
			{
				Serilog.Log.Error(ex, "Error adding found audiobook files to Libation. {@audioFiles}", unsaved);
			}
			unsaved = [];
		}
	}
}
