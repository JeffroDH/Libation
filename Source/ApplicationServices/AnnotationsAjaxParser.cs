using AudibleApi.Common;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace ApplicationServices;

/// <summary>
/// Parses Audible web-player <c>annotationsajax</c> JSON into the same <see cref="IRecord"/> types
/// that <see cref="RecordExporter"/> and the book-records dialogs already consume.
/// Object keys under <c>bookmarks</c>, <c>notes</c>, and <c>clips</c> are start positions in milliseconds.
/// </summary>
public static class AnnotationsAjaxParser
{
	public static List<IRecord> Parse(string json)
	{
		if (string.IsNullOrWhiteSpace(json))
			throw new FormatException("annotationsajax response was empty.");

		JToken token;
		try
		{
			token = JToken.Parse(json);
		}
		catch (Exception ex)
		{
			throw new FormatException("annotationsajax response was not JSON.", ex);
		}

		if (token is not JObject root)
			throw new FormatException("annotationsajax response was not a JSON object.");

		if (root["bookmarks"] is null && root["notes"] is null && root["clips"] is null)
			throw new FormatException("annotationsajax response did not contain bookmarks, notes, or clips.");

		var records = new List<IRecord>();
		AddAnnotations(records, root["bookmarks"] as JObject, AnnotationKind.Bookmark);
		AddAnnotations(records, root["notes"] as JObject, AnnotationKind.Note);
		AddAnnotations(records, root["clips"] as JObject, AnnotationKind.Clip);
		return records;
	}

	private enum AnnotationKind { Bookmark, Note, Clip }

	private static void AddAnnotations(List<IRecord> records, JObject? group, AnnotationKind kind)
	{
		if (group is null)
			return;

		foreach (var property in group.Properties())
		{
			if (!TryParseMilliseconds(property.Name, out var startMs))
				continue;
			if (property.Value is not JObject item)
				continue;

			var start = TimeSpan.FromMilliseconds(startMs);
			var modified = ReadTimestamp(item, "modificationDate", "lastModificationTime", "modified");
			var created = ReadTimestamp(item, "creationDate", "creationTime", "created") ?? modified ?? DateTimeOffset.UnixEpoch;
			modified ??= created;
			var annotationId = ReadString(item, "annotationId", "id");

			switch (kind)
			{
				case AnnotationKind.Bookmark:
					records.Add(new Bookmark(created, start, annotationId, modified.Value));
					break;
				case AnnotationKind.Note:
				{
					var end = ReadEnd(item, start);
					var text = ReadString(item, "text", "note", "annotation", "content");
					records.Add(new Note(created, start, annotationId, modified.Value, end, text));
					break;
				}
				case AnnotationKind.Clip:
				{
					var end = ReadEnd(item, start + TimeSpan.FromSeconds(30));
					var text = ReadString(item, "text", "note", "annotation", "content");
					var title = ReadString(item, "title", "clipTitle", "name");
					records.Add(new Clip(created, start, annotationId, modified.Value, end, text, title));
					break;
				}
			}
		}
	}

	private static TimeSpan ReadEnd(JObject item, TimeSpan fallback)
	{
		if (TryReadMilliseconds(item, out var endMs, "end", "endPosition", "endTime"))
			return TimeSpan.FromMilliseconds(endMs);
		return fallback;
	}

	private static DateTimeOffset? ReadTimestamp(JObject item, params string[] names)
	{
		foreach (var name in names)
		{
			var value = item[name];
			if (value is null || value.Type == JTokenType.Null)
				continue;

			if (value.Type is JTokenType.Integer or JTokenType.Float)
			{
				var raw = value.Value<long>();
				// Web-player timestamps are Unix epoch milliseconds; tolerate seconds just in case.
				if (raw > 0 && raw < 10_000_000_000)
					raw *= 1000;
				return DateTimeOffset.FromUnixTimeMilliseconds(raw);
			}

			if (value.Type == JTokenType.String
				&& DateTimeOffset.TryParse(value.Value<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
				return parsed;
		}

		return null;
	}

	private static string? ReadString(JObject item, params string[] names)
	{
		foreach (var name in names)
		{
			var value = item.Value<string>(name);
			if (!string.IsNullOrWhiteSpace(value))
				return value;
		}

		return null;
	}

	private static bool TryReadMilliseconds(JObject item, out long milliseconds, params string[] names)
	{
		foreach (var name in names)
		{
			var value = item[name];
			if (value is null || value.Type == JTokenType.Null)
				continue;

			if (value.Type is JTokenType.Integer or JTokenType.Float)
			{
				milliseconds = value.Value<long>();
				return true;
			}

			if (value.Type == JTokenType.String && TryParseMilliseconds(value.Value<string>(), out milliseconds))
				return true;
		}

		milliseconds = 0;
		return false;
	}

	private static bool TryParseMilliseconds(string? value, out long milliseconds)
		=> long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out milliseconds);
}
