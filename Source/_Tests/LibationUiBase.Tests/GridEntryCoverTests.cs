using DataLayer;
using LibationFileManager;
using LibationUiBase.GridView;

namespace LibationUiBase.Tests;

[TestClass]
[DoNotParallelize]
public class GridEntryCoverTests
{
	private string? previousDirectory;
	private string directory = string.Empty;

	[TestInitialize]
	public void Initialize()
	{
		directory = Path.Combine(Path.GetTempPath(), $"libation-cover-test-{Guid.NewGuid():N}");
		Directory.CreateDirectory(directory);
		previousDirectory = Environment.GetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR);
		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, directory);
		Configuration.CreateMockInstance();
		SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
	}

	[TestCleanup]
	public void Cleanup()
	{
		Configuration.RestoreSingletonInstance();
		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, previousDirectory);
		Directory.Delete(directory, recursive: true);
	}

	[TestMethod]
	public void a_cover_that_could_not_be_read_is_read_again()
	{
		var defaultImage = new object();
		BaseUtil.SetLoadImageDelegate((bytes, _) => bytes is null ? defaultImage : bytes);

		const string pictureId = "cover";
		var images = Directory.CreateDirectory(Path.Combine(directory, "Images")).FullName;
		var picture = Path.Combine(images, $"{pictureId}{PictureSize._80x80}.jpg");
		File.WriteAllBytes(picture, [1, 2, 3]); // so that nothing is downloaded

		var contributor = Contributor.GetEmpty();
		var book = new Book(new AudibleProductId("BOOK"), "BOOK", null, null, 1, ContentType.Product, [contributor], [contributor], "us") { PictureId = pictureId };
		var entry = new LibraryBookEntry(new LibraryBook(book, new DateTime(2026, 8, 10), "account"));

		File.Move(picture, picture + ".away");
		Assert.AreSame(defaultImage, entry.Cover);

		File.Move(picture + ".away", picture);
		CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, entry.Cover as byte[]);
	}
}
