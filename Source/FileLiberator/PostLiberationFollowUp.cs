using DataLayer;
using LibationFileManager;
using System;
using System.Threading.Tasks;

namespace FileLiberator;

/// <summary>
/// Follow-up steps after a book is liberated. The optional post-processing script runs before
/// Audiobookshelf upload so the upload can see files the script added or changed in place.
/// Script failures are logged by <see cref="PostProcessingScriptRunner"/> and never thrown.
/// </summary>
public static class PostLiberationFollowUp
{
	public static Task RunScriptAsync(LibraryBook libraryBook, Configuration configuration)
		=> PostProcessingScriptRunner.TryRunAsync(libraryBook, configuration);

	public static async Task RunScriptThenUploadAsync(
		LibraryBook libraryBook,
		Configuration configuration,
		Func<Task> uploadAsync)
	{
		ArgumentNullException.ThrowIfNull(uploadAsync);

		await RunScriptAsync(libraryBook, configuration);
		await uploadAsync();
	}
}
