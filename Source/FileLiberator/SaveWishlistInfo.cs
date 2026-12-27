using DataLayer;
using Dinah.Core;
using Dinah.Core.ErrorHandling;
using LibationFileManager;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace FileLiberator;

/// <summary>
/// Saves a wishlist or unavailable Plus title's folder, metadata, cover, and sample through the
/// process queue. This is not a full-book liberation and does not request a DRM license.
/// </summary>
public class SaveWishlistInfo : Processable, IProcessable<SaveWishlistInfo>
{
	public override string Name => "Save preview info";

	private CancellationTokenSource? cancellationTokenSource;

	/// <summary>
	/// Queueing uses the snapshot the user clicked. Eligibility is re-checked when the step starts,
	/// so a stale queue entry can still skip cleanly.
	/// </summary>
	public override bool Validate(LibraryBook libraryBook) => true;

	public override async Task<StatusHandler> ProcessAsync(LibraryBook libraryBook)
	{
		OnBegin(libraryBook);
		cancellationTokenSource = new CancellationTokenSource();
		var cancellationToken = cancellationTokenSource.Token;

		try
		{
			var current = WishlistBookSaver.RefreshLibraryBook(libraryBook);
			if (!WishlistBookSaver.ShouldSavePreviewNow(current))
			{
				OnStatusUpdate($"Skipped saving preview info for {current.Book.TitleWithSubtitle}: it is no longer eligible, already saved, or already has a full audiobook.");
				return new StatusHandler();
			}

			OnStatusUpdate($"Saving preview info for {current.Book.TitleWithSubtitle}");
			await WishlistBookSaver.SaveAsync(current, cancellationToken);
			return new StatusHandler();
		}
		catch (OperationCanceledException)
		{
			return new StatusHandler { "Cancelled" };
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Error(ex, "Could not save preview info for {@Book}.", libraryBook.LogFriendly());
			return new StatusHandler { ex.Message };
		}
		finally
		{
			OnCompleted(libraryBook);
			cancellationTokenSource.Dispose();
			cancellationTokenSource = null;
		}
	}

	public async Task CancelAsync()
	{
		if (cancellationTokenSource is not null)
			await cancellationTokenSource.CancelAsync();
	}

	public static SaveWishlistInfo Create(Configuration config)
		=> new() { Configuration = config };
}
