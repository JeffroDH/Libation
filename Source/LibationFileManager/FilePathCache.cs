using FileManager;
using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace LibationFileManager;

public static class FilePathCache
{
	public record CacheEntry(string Id, FileType FileType, LongPath Path);

	private const string FILENAME_V2 = "FileLocationsV2.json";

	public static event EventHandler<CacheEntry>? Inserted;
	public static event EventHandler<CacheEntry>? Removed;

	private static LongPath jsonFileV2 => Path.Combine(Configuration.Instance.LibationFiles.Location, FILENAME_V2);

	private static readonly FileCacheV2<CacheEntry> Cache = new();

	static FilePathCache()
	{
		// load json into memory. if file doesn't exist, nothing to do. save() will create if needed
		if (!File.Exists(jsonFileV2))
			return;

		try
		{
			Cache = JsonConvert.DeserializeObject<FileCacheV2<CacheEntry>>(File.ReadAllText(jsonFileV2))
				?? throw new NullReferenceException("File exists but deserialize is null. This will never happen when file is healthy.");

			//Once per startup, launch a task to validate existence of files in the cache.
			//This is fire-and-forget. Since it is never awaited, it will no exceptions will be thrown to the caller.
			Task.Run(ValidateAllFiles);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Error(ex, "Error deserializing file. Wrong format. Possibly corrupt. Deleting file. {@DebugInfo}", new { jsonFileV2 });
			lock (locker)
				File.Delete(jsonFileV2);
			return;
		}
	}

	private static void ValidateAllFiles()
	{
		bool cacheChanged = false;
		foreach (var id in Cache.GetIDs())
		{
			foreach (var entry in Cache.GetIdEntries(id))
			{
				if (!DirectoryCreator.IsNotResponding(entry.Path) && !File.Exists(entry.Path))
				{
					cacheChanged |= Remove(entry);
				}
			}
		}
		if (cacheChanged)
			save();
	}

	public static bool Exists(string id, FileType type) => GetFirstPath(id, type) is not null;

	public static List<(FileType fileType, LongPath path)> GetFiles(string id)
	{
		List<CacheEntry> matchingFiles;
		lock (locker)
			matchingFiles = Cache.GetIdEntries(id);
		RemoveUnknown(matchingFiles);

		bool cacheChanged = false;

		//Verify all entries exist
		for (int i = 0; i < matchingFiles.Count; i++)
		{
			if (!File.Exists(matchingFiles[i].Path))
			{
				var entryToRemove = matchingFiles[i];
				matchingFiles.RemoveAt(i);
				cacheChanged |= Remove(entryToRemove);
			}
		}
		if (cacheChanged)
			save();

		return matchingFiles.Select(e => (e.FileType, e.Path)).ToList();
	}

	/// <param name="timeout">How long a folder that doesn't answer may hold this up. See <see cref="DirectoryCreator.IsNotResponding"/></param>
	public static LongPath? GetFirstPath(string id, FileType type, TimeSpan? timeout = null)
	{
		List<CacheEntry> matchingFiles;
		lock (locker)
			matchingFiles = Cache.GetIdEntries(id).Where(e => e.FileType == type).ToList();
		RemoveUnknown(matchingFiles, timeout);

		bool cacheChanged = false;
		try
		{
			//Verify entries exist, but return first matching 'type'
			for (int i = 0; i < matchingFiles.Count; i++)
			{
				if (File.Exists(matchingFiles[i].Path))
					return matchingFiles[i].Path;
				else
				{
					var entryToRemove = matchingFiles[i];
					matchingFiles.RemoveAt(i);
					cacheChanged |= Remove(entryToRemove);
				}
			}
			return null;
		}
		finally
		{
			if (cacheChanged)
				save();
		}
	}

	/// <summary>True when a file of this book is in a folder that isn't responding, so nobody can tell whether it still exists.</summary>
	public static bool IsUnreachable(string id)
	{
		List<CacheEntry> entries;
		lock (locker)
			entries = Cache.GetIdEntries(id);
		return entries.Exists(e => DirectoryCreator.IsNotResponding(e.Path));
	}

	/// <summary>
	/// A folder that isn't responding says nothing about its files, and looking for them could block forever.
	/// They stay in the cache, but callers don't get them.
	/// </summary>
	private static void RemoveUnknown(List<CacheEntry> entries, TimeSpan? timeout = null)
		=> entries.RemoveAll(e => DirectoryCreator.IsNotResponding(e.Path, timeout));

	private static bool Remove(CacheEntry entry)
	{
		bool removed;
		lock (locker)
			removed = Cache.Remove(entry.Id, entry);
		if (removed)
		{
			Removed?.Invoke(null, entry);
			return true;
		}
		return false;
	}

	public static void Insert(string id, params string[] paths)
	{
		var newEntries
			= paths
			.Select(path => new CacheEntry(id, FileTypes.GetFileTypeFromPath(path), path))
			.ToList();

		lock (locker)
			Cache.AddRange(id, newEntries);

		if (Inserted is not null)
			newEntries.ForEach(e => Inserted?.Invoke(null, e));

		save();
	}

	/// <summary>Every insert writes the whole file, so insert many entries together.</summary>
	public static void Insert(IReadOnlyCollection<CacheEntry> entries)
	{
		lock (locker)
		{
			foreach (var entry in entries)
				Cache.Add(entry.Id, entry);
		}

		foreach (var entry in entries)
			Inserted?.Invoke(null, entry);

		save();
	}

	// cache is thread-safe and lock free. but file saving is not
	private static object locker { get; } = new object();
	private static void save()
	{
		// create json if not exists
		static void resave() => File.WriteAllText(jsonFileV2, JsonConvert.SerializeObject(Cache, Formatting.Indented));

		lock (locker)
		{
			try { resave(); }
			catch (IOException)
			{
				try { resave(); }
				catch (IOException ex)
				{
					Serilog.Log.Logger.Error(ex, $"Error saving {FILENAME_V2}");
					// Keep in-memory cache; rethrow other I/O errors (permissions, network drop). Disk full must not take down the UI.
					if (!DiskSpaceHelper.IsDiskFullException(ex))
						throw;
				}
			}
		}
	}

	private class FileCacheV2<TEntry>
	{
		[JsonProperty]
		private readonly ConcurrentDictionary<string, HashSet<TEntry>> Dictionary = new();
		private static readonly object lockObject = new();

		public List<string> GetIDs() => Dictionary.Keys.ToList();

		public List<TEntry> GetIdEntries(string id)
		{
			static List<TEntry> empty() => new();

			return Dictionary.TryGetValue(id, out var entries) ? entries.ToList() : empty();
		}

		public void Add(string id, TEntry entry)
		{
			Dictionary.AddOrUpdate<TEntry>(id,
				(_, e) => [e],                         //Add new Dictionary Value
				(id, existingEntries, newEntry) =>     //Update existing Dictionary Value
				{
					existingEntries.Add(entry);
					return existingEntries;
				},
				entry);
		}

		public void AddRange(string id, IEnumerable<TEntry> entries)
		{
			Dictionary.AddOrUpdate<IEnumerable<TEntry>>(id,
				(_, e) => e.ToHashSet(),               //Add new Dictionary Value
				(id, existingEntries, newEntries) =>   //Update existing Dictionary Value
				{
					foreach (var entry in newEntries)
						existingEntries.Add(entry);
					return existingEntries;
				},
				entries);
		}

		public bool Remove(string id, TEntry entry)
		{
			lock (lockObject)
			{
				if (Dictionary.TryGetValue(id, out HashSet<TEntry>? entries))
				{
					var removed = entries?.Remove(entry) ?? false;
					if (removed && entries?.Count == 0)
					{
						Dictionary.Remove(id, out _);
					}
					return removed;
				}
				else return false;
			}
		}
	}
}
