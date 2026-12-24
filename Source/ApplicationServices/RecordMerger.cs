using AudibleApi.Common;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ApplicationServices;

/// <summary>
/// Combines sidecar records from <c>GetRecordsAsync</c> with web-player annotations.
/// Sidecar remains the source of <see cref="LastHeard"/>; web-player wins for the same annotation.
/// </summary>
public static class RecordMerger
{
	public static List<IRecord> Merge(IEnumerable<IRecord>? sidecarRecords, IEnumerable<IRecord>? webPlayerRecords)
	{
		var sidecar = sidecarRecords?.ToList() ?? [];
		var webPlayer = webPlayerRecords?.ToList() ?? [];

		if (webPlayer.Count == 0)
			return sidecar;
		if (sidecar.Count == 0)
			return Sort(webPlayer);

		var merged = new List<IRecord>();
		var seen = new HashSet<string>(StringComparer.Ordinal);

		foreach (var record in webPlayer)
		{
			merged.Add(record);
			seen.Add(Key(record));
		}

		foreach (var record in sidecar)
		{
			if (record is LastHeard || seen.Add(Key(record)))
				merged.Add(record);
		}

		return Sort(merged);
	}

	private static List<IRecord> Sort(IEnumerable<IRecord> records)
		=> records
			.OrderBy(r => r.Start)
			.ThenBy(r => r.RecordType, StringComparer.Ordinal)
			.ToList();

	private static string Key(IRecord record)
	{
		if (record is IAnnotation annotation && !string.IsNullOrWhiteSpace(annotation.AnnotationId))
			return record.RecordType + "|id|" + annotation.AnnotationId;

		return record.RecordType + "|start|" + (long)record.Start.TotalMilliseconds;
	}
}
