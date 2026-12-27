using DataLayer;
using LibationSearchEngine;
using Serilog;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace ApplicationServices;

public static class SearchEngineCommands
{
	/// <summary>Serializes all search index access so only one reader/writer is active at a time, avoiding write.lock contention.</summary>
	private static readonly object IndexLock = new();

	#region Search
	public static SearchResultSet Search(string searchString) => performSafeQuery(e =>
		e.Search(searchString)
	);

	/// <summary>
	/// The first search of a session checks the whole index and repairs it if needed. Doing that before the user
	/// searches spares them the wait.
	/// </summary>
	public static Task PrepareAsync() => Task.Run(() =>
	{
		try
		{
			Search($"{SearchEngine._ID_}:none");
		}
		catch (Exception ex)
		{
			Log.Warning(ex, "Could not prepare the search index.");
		}
	});

	private static T performSafeQuery<T>(Func<SearchEngine, T> func)
	{
		lock (IndexLock)
		{
			var engine = new SearchEngine();
			repairShortIndex(engine);
			try
			{
				return func(engine);
			}
			catch (FileNotFoundException)
			{
				fullReIndex(engine);
				return func(engine);
			}
			catch (Exception ex) when (SearchEngine.IsRecoverableCorruptIndexException(ex))
			{
				Log.Warning(ex, "Search index unreadable or corrupt; rebuilding and retrying query.");
				fullReIndex(engine);
				return func(engine);
			}
		}
	}

	/// <summary>
	/// Set once the index has been measured against the library, so the check costs one query per run. Cleared when
	/// an update fails.
	/// </summary>
	private static bool indexCounted;

	/// <summary>
	/// Rebuilds an index that holds fewer books than the library does.
	/// <para>
	/// A book the index never received is not merely unsearchable. Filtering intersects the grid with the
	/// query's hits, so a positive term such as <c>Absent</c> cannot return it, while the negated <c>-Absent</c>
	/// resolves to "every document in the index" and therefore drops it from the grid - which looks exactly
	/// like the negated filter working correctly. Reported as issue #1989.
	/// </para>
	/// <para>
	/// Nothing else notices: an edit only writes the edited books, and <see cref="tryUpdate"/> deliberately
	/// swallows a rebuild that fails so a bad index cannot fail a good scan. It has the next search check again.
	/// </para>
	/// </summary>
	private static void repairShortIndex(SearchEngine engine)
	{
		if (indexCounted)
			return;

		// before the work, not after: a check that throws must not run on every query for the rest of the session
		indexCounted = true;

		try
		{
			var indexed = engine.GetIndexedBookCount();

			// no index yet, or one too damaged to read. Both already have their own recovery.
			if (indexed < 0)
				return;

			if (!engine.IsIndexSchemaCurrent())
			{
				Log.Information("Search index was built with older field rules; rebuilding.");
				var schemaFailures = fullReIndex(engine);
				if (schemaFailures > 0)
					Log.Error("{Failures} book(s) could not be added to the search index. Search cannot find them, and a negated filter hides them.", schemaFailures);
				return;
			}

			var expected = DbContexts.GetIndexableBookCount();

			// more documents than books is stale rather than harmful: an extra document matches no grid row.
			if (indexed >= expected)
				return;

			Log.Warning("The search index holds {Indexed} of {Expected} books. Rebuilding it: search cannot find the rest, and a negated filter hides them.", indexed, expected);

			var failures = fullReIndex(engine);

			if (failures > 0)
				Log.Error("{Failures} book(s) could not be added to the search index. Search cannot find them, and a negated filter hides them.", failures);
		}
		catch (Exception ex)
		{
			// Searching with a short index still beats not searching at all.
			Log.Error(ex, "Could not check the search index against the library.");
		}
	}
	#endregion

	public static event EventHandler? SearchEngineUpdated;

	/// <summary>
	/// Occurs when the index could not be updated even after automatic repair, so it needs the user's help.
	/// </summary>
	public static event EventHandler<Exception>? UpdateFailed;

	#region Update
	private static bool isUpdating;

	/// <summary>Rebuilds the index after a scan, which can change any book.</summary>
	public static void OnLibrarySizeChanged(List<LibraryBook> libraryBooks)
		=> tryUpdate(() => FullReIndex(libraryBooks));

	/// <summary>Updates the index after these books, and no others, were added to or removed from the library.</summary>
	public static void OnBooksMoved(IEnumerable<LibraryBook> books)
		=> tryUpdate(() => UpdateBooks(books));

	/// <summary>Updates the index after book details, tags or statuses were committed.</summary>
	public static void OnBookUserDefinedItemCommitted(IEnumerable<LibraryBook> books)
		=> tryUpdate(() => UpdateBooks(books));

	/// <summary>
	/// The database change that triggers an update is committed before the update runs, and this index is derived
	/// from that database, so a failure here is reported instead of propagated. Letting it escape reported a
	/// successful scan as "Error importing library", and, since this is the first subscriber to those events,
	/// stopped the handlers that refresh the grid and the backup counts from running at all.
	/// </summary>
	private static void tryUpdate(Action update)
	{
		try
		{
			update();
		}
		catch (Exception ex)
		{
			indexCounted = false;
			Log.Error(ex, "Failed to update the search index. Library changes are saved; search and filter results may be stale until the next update succeeds.");
			UpdateFailed?.Invoke(null, ex);
		}
	}

	/// <summary>Makes the entries of these books match the database. A book that is no longer in the library loses its entry.</summary>
	public static void UpdateBooks(IEnumerable<LibraryBook> books)
		=> performSafeCommand(e =>
		{
			var saved = DbContexts.GetSavedBooks(books).WithoutParents().ToList();
			var savedIds = saved.Select(lb => lb.Book.AudibleProductId).ToHashSet();
			var ids = books.Select(lb => lb.Book.AudibleProductId).ToHashSet();

			// An update replaces every entry with the same product id, so it loses the other copy of a book that is
			// in the library twice.
			if (DbContexts.GetBackupStates().Count(b => ids.Contains(b.AudibleProductId)) != savedIds.Count)
				fullReIndex(e);
			else
				e.UpdateBooks(saved, ids.Except(savedIds));
		});

	public static void FullReIndex() => performSafeCommand(e => fullReIndex(e));
	public static void FullReIndex(List<LibraryBook> libraryBooks)
		=> performSafeCommand(se => fullReIndex(se, libraryBooks.WithoutParents()));

	private static void performSafeCommand(Action<SearchEngine> action)
	{
		try
		{
			update(action);
		}
		catch (FileNotFoundException)
		{
			fullReIndex(new SearchEngine());
			update(action);
		}
		catch (Exception ex) when (SearchEngine.IsRecoverableCorruptIndexException(ex))
		{
			Log.Warning(ex, "Search index unreadable or corrupt; rebuilding and retrying.");
			fullReIndex(new SearchEngine());
			update(action);
		}
	}

	private static void update(Action<SearchEngine> action)
	{
		if (action is null)
			return;

		lock (IndexLock)
		{
			// support nesting incl recursion
			var prevIsUpdating = isUpdating;
			try
			{
				isUpdating = true;

				action(new SearchEngine());
				if (!prevIsUpdating)
					SearchEngineUpdated?.Invoke(null, EventArgs.Empty);
			}
			finally
			{
				isUpdating = prevIsUpdating;
			}
		}
	}

	/// <returns>How many books could not be indexed.</returns>
	private static int fullReIndex(SearchEngine engine)
	{
		var library = DbContexts.GetLibrary_Flat_NoTracking();
		return fullReIndex(engine, library);
	}

	/// <returns>How many books could not be indexed.</returns>
	private static int fullReIndex(SearchEngine engine, IEnumerable<LibraryBook> libraryBooks)
	=> engine.CreateNewIndex(libraryBooks);
	#endregion
}
