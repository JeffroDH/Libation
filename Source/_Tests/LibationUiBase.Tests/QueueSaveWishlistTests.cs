using DataLayer;
using LibationFileManager;
using LibationUiBase.Forms;
using LibationUiBase.ProcessQueue;

namespace LibationUiBase.Tests;

[TestClass]
[DoNotParallelize]
public class QueueSaveWishlistTests
{
	private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

	private string tempDir = "";
	private List<(string Message, string Caption)> Dialogs { get; } = [];

	private sealed class QueueSynchronizationContext : SynchronizationContext
	{
		public override void Post(SendOrPostCallback d, object? state)
			=> base.Post(s =>
			{
				SetSynchronizationContext(this);
				d(s);
			}, state);
	}

	[TestInitialize]
	public void Initialize()
	{
		SynchronizationContext.SetSynchronizationContext(new QueueSynchronizationContext());

		tempDir = Path.Combine(Path.GetTempPath(), "LibationQueueSaveWishlistTests", Path.GetRandomFileName());
		Directory.CreateDirectory(tempDir);

		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, tempDir);
		var config = Configuration.CreateMockInstance();
		config.Books = Path.Combine(tempDir, "Books");
		config.InProgress = Path.Combine(tempDir, "InProgress");
		config.ScanWishlist = true;
		AudibleUtilities.AudibleApiStorage.EnsureAccountsSettingsFileExists();
		AudibleFileStorage.Audio.Refresh();

		MessageBoxBase.ShowAsyncImpl = (_, message, caption, _, _, _, _) =>
		{
			Dialogs.Add((message, caption));
			return Task.FromResult(DialogResult.OK);
		};
	}

	[TestCleanup]
	public void Cleanup()
	{
		MessageBoxBase.ShowAsyncImpl = null!;
		Configuration.RestoreSingletonInstance();
		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, null);
		AudibleFileStorage.ReleaseDecryptScratchDirectories();

		if (Directory.Exists(tempDir))
			Directory.Delete(tempDir, recursive: true);
	}

	[TestMethod]
	public async Task unsaved_wishlist_and_former_plus_titles_are_queued_without_a_completion_dialog()
	{
		var queue = new ProcessQueueViewModel();
		var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var finish = new TaskCompletionSource<ProcessBookResult>(TaskCreationOptions.RunContinuationsAsynchronously);
		queue.ProcessBookHandler = async book =>
		{
			started.TrySetResult();
			var result = await finish.Task;
			book.Result = result;
			return result;
		};

		var queued = await queue.QueueSaveWishlistAsync([Wishlist("B0WISH0001"), FormerPlus("B0PLUS0001"), Owned("B0OWNED001")]);

		Assert.IsTrue(queued);
		Assert.AreEqual(2, queue.Queue.Count);
		Assert.AreEqual(0, Dialogs.Count);
		Assert.IsTrue(queue.Queue.All(book => book.IsWishlistSave));
		Assert.IsTrue(queue.Queue.All(book => !book.IncludesBookDownload));

		await started.Task.WaitAsync(Patience);
		finish.TrySetResult(ProcessBookResult.Success);
		await queue.QueueRunner!.WaitAsync(Patience);
	}

	[TestMethod]
	public async Task a_book_that_is_already_queued_is_not_added_again()
	{
		var queue = new ProcessQueueViewModel();
		var finish = new TaskCompletionSource<ProcessBookResult>(TaskCreationOptions.RunContinuationsAsynchronously);
		queue.ProcessBookHandler = async book =>
		{
			var result = await finish.Task;
			book.Result = result;
			return result;
		};

		var wish = Wishlist("B0WISH0001");
		Assert.IsTrue(await queue.QueueSaveWishlistAsync([wish]));
		Assert.AreEqual(1, queue.Queue.Count);

		Assert.IsFalse(await queue.QueueSaveWishlistAsync([wish]));
		Assert.AreEqual(1, queue.Queue.Count);
		Assert.AreEqual(0, Dialogs.Count);

		finish.TrySetResult(ProcessBookResult.Success);
		await queue.QueueRunner!.WaitAsync(Patience);
	}

	[TestMethod]
	public async Task already_saved_wishlist_titles_are_not_queued()
	{
		var wish = Wishlist("B0WISH0001");
		var directory = FileLiberator.WishlistBookSaver.GetSavedDirectory(wish)!;
		Directory.CreateDirectory(directory);
		File.WriteAllText(Path.Combine(directory, FileLiberator.WishlistBookSaver.SavedMarkerFileName), wish.Book.AudibleProductId);

		var queue = new ProcessQueueViewModel();
		var queued = await queue.QueueSaveWishlistAsync([wish]);

		Assert.IsFalse(queued);
		Assert.AreEqual(0, queue.Queue.Count);
		Assert.AreEqual(0, Dialogs.Count);
	}

	private static LibraryBook Wishlist(string asin)
	{
		var contributor = Contributor.GetEmpty();
		var book = new Book(new AudibleProductId(asin), asin, "", "", 60, ContentType.Product, [contributor], [contributor], "us");
		return new LibraryBook(book, new DateTime(2026, 8, 15), "account") { IsWishList = true };
	}

	private static LibraryBook FormerPlus(string asin)
	{
		var contributor = Contributor.GetEmpty();
		var book = new Book(new AudibleProductId(asin), asin, "", "", 60, ContentType.Product, [contributor], [contributor], "us");
		return new LibraryBook(book, new DateTime(2026, 8, 15), "account")
		{
			IsWishList = false,
			IsAudiblePlus = true,
			AbsentFromLastScan = true
		};
	}

	private static LibraryBook Owned(string asin)
	{
		var contributor = Contributor.GetEmpty();
		var book = new Book(new AudibleProductId(asin), asin, "", "", 60, ContentType.Product, [contributor], [contributor], "us");
		return new LibraryBook(book, new DateTime(2026, 8, 15), "account");
	}
}
