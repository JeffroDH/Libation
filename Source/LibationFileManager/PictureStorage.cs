using FileManager;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace LibationFileManager;

public enum PictureSize { Native, _80x80 = 80, _300x300 = 300, _500x500 = 500 }
public class PictureCachedEventArgs : EventArgs
{
	public PictureDefinition Definition { get; }
	public byte[] Picture { get; }

	internal PictureCachedEventArgs(PictureDefinition definition, byte[] picture)
	{
		Definition = definition;
		Picture = picture;
	}
}
public struct PictureDefinition : IEquatable<PictureDefinition>
{
	public string PictureId { get; init; }
	public PictureSize Size { get; init; }

	public PictureDefinition(string pictureId, PictureSize pictureSize)
	{
		PictureId = pictureId;
		Size = pictureSize;
	}

	public bool Equals(PictureDefinition other)
	{
		return PictureId == other.PictureId && Size == other.Size;
	}
}
public static class PictureStorage
{
	// not customizable. don't move to config
	private static string ImagesDirectory { get; }
		= new DirectoryInfo(Configuration.Instance.LibationFiles.Location).CreateSubdirectoryEx("Images").FullName;

	private static string getPath(PictureDefinition def)
		=> Path.Combine(ImagesDirectory, $"{def.PictureId}{def.Size}.jpg");

	static PictureStorage()
	{
		new Task(BackgroundDownloader, TaskCreationOptions.LongRunning)
		.Start();
	}

	public static event EventHandler<PictureCachedEventArgs>? PictureCached;

	private static BlockingCollection<PictureDefinition> DownloadQueue { get; } = new BlockingCollection<PictureDefinition>();
	private static Dictionary<PictureSize, byte[]> defaultImages { get; } = new Dictionary<PictureSize, byte[]>();

	/// <summary>Whether the picture is on disk, so <see cref="GetPicture"/> would not have to download it.</summary>
	public static bool IsDownloaded(PictureDefinition def) => File.Exists(getPath(def));

	/// <summary>
	/// Reads the picture from disk. If it is not there yet, queues a download, which ends with <see cref="PictureCached"/>.
	/// Pictures are not kept in memory: the 80x80 ones take microseconds to read, and the native ones are large.
	/// </summary>
	public static (bool isDefault, byte[] bytes) GetPicture(PictureDefinition def)
	{
		if (readFromDisk(def) is { } bytes)
			return (false, bytes);

		DownloadQueue.Add(def);
		return (true, GetDefaultImage(def.Size));
	}

	/// <summary>Reads the picture from disk, or gives null if that is not possible. Never downloads.</summary>
	public static byte[]? ReadPicture(PictureDefinition def) => readFromDisk(def);

	private static byte[]? readFromDisk(PictureDefinition def)
	{
		var path = getPath(def);
		try
		{
			return File.Exists(path) ? File.ReadAllBytes(path) : null;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	public static string GetPicturePathSynchronously(PictureDefinition def, CancellationToken cancellationToken = default)
	{
		GetPictureSynchronously(def, cancellationToken);
		return getPath(def);
	}

	public static byte[] GetPictureSynchronously(PictureDefinition def, CancellationToken cancellationToken = default)
		=> readFromDisk(def) ?? downloadBytes(def, cancellationToken);

	public static void SetDefaultImage(PictureSize pictureSize, byte[] bytes)
		=> defaultImages[pictureSize] = bytes;
	public static byte[] GetDefaultImage(PictureSize size)
		=> defaultImages.TryGetValue(size, out byte[]? value) ? value : [];

	static void BackgroundDownloader()
	{
		while (!DownloadQueue.IsCompleted)
		{
			if (!DownloadQueue.TryTake(out var def, System.Threading.Timeout.InfiniteTimeSpan))
				continue;

			// It can be queued more than once before the first download is done.
			var bytes = readFromDisk(def) ?? downloadBytes(def);
			PictureCached?.Invoke(nameof(PictureStorage), new PictureCachedEventArgs(def, bytes));
		}
	}

	private static HttpClient imageDownloadClient { get; } = new HttpClient();

	/// <summary>Nothing locks these files, so a reader must never find one which is only partly written.</summary>
	private static void trySave(string path, byte[] bytes)
	{
		var tempFile = $"{path}.{Guid.NewGuid():N}.tmp";
		try
		{
			File.WriteAllBytes(tempFile, bytes);
			File.Move(tempFile, path, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// The caller still has the picture. It is downloaded again when it is needed next.
			FileUtility.TrySaferDelete(tempFile);
		}
	}

	private const long MaxPictureDownloadBytes = 25 * 1024 * 1024;

	private static byte[] downloadBytes(PictureDefinition def, CancellationToken cancellationToken = default)
	{
		if (def.PictureId is null)
			return GetDefaultImage(def.Size);

		try
		{
			var sizeStr = def.Size == PictureSize.Native ? "" : $"._SL{(int)def.Size}_";

			using var requestMessage = new HttpRequestMessage(HttpMethod.Get, "ht" + $"tps://images-na.ssl-images-amazon.com/images/I/{def.PictureId}{sizeStr}.jpg");
			using var response = imageDownloadClient.Send(requestMessage, HttpCompletionOption.ResponseHeadersRead, cancellationToken).EnsureSuccessStatusCode();

			byte[] bytes;
			if (response.Content.Headers.ContentLength is long knownSize && knownSize >= 0)
			{
				if (knownSize == 0 || knownSize > MaxPictureDownloadBytes)
					return GetDefaultImage(def.Size);

				bytes = new byte[knownSize];
				using (var respStream = response.Content.ReadAsStream(cancellationToken))
					respStream.ReadExactly(bytes);
			}
			else
			{
				// Chunked responses often omit Content-Length; the previous implementation treated that as failure,
				// left no file on disk, and callers that opened the expected path then broke (e.g. folder icons).
				using var respStream = response.Content.ReadAsStream(cancellationToken);
				using var ms = new MemoryStream();
				var buffer = new byte[81920];
				int read;
				while ((read = respStream.Read(buffer, 0, buffer.Length)) > 0)
				{
					if (ms.Length + read > MaxPictureDownloadBytes)
						return GetDefaultImage(def.Size);
					ms.Write(buffer, 0, read);
				}

				bytes = ms.ToArray();
				if (bytes.Length == 0)
					return GetDefaultImage(def.Size);
			}

			trySave(getPath(def), bytes);
			return bytes;
		}
		catch
		{
			return GetDefaultImage(def.Size);
		}
	}
}