using ApplicationServices;
using AudibleApi.Common;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace ApplicationServices.Tests;

[TestClass]
public class RecordMergerTests
{
	private static readonly DateTimeOffset When = DateTimeOffset.FromUnixTimeMilliseconds(1798141673513);

	[TestMethod]
	public void keeps_sidecar_last_heard_and_adds_webplayer_clips()
	{
		var sidecar = new IRecord[]
		{
			new LastHeard(When, TimeSpan.FromMilliseconds(4484248)),
			new Note(When, TimeSpan.FromMilliseconds(3638671), "note-legacy", When, TimeSpan.FromMilliseconds(3638671), "A note on George"),
		};
		var webPlayer = AnnotationsAjaxParser.Parse("""
			{
			  "bookmarks": { "48357274": { "annotationId": "bm-1", "modificationDate": 1798141673513 } },
			  "notes": {},
			  "clips": { "48320396": { "annotationId": "clip-1", "end": 48350396, "modificationDate": 1798141999093 } }
			}
			""");

		var merged = RecordMerger.Merge(sidecar, webPlayer);

		Assert.AreEqual(1, merged.OfType<LastHeard>().Count());
		Assert.AreEqual(1, merged.OfType<Note>().Count());
		Assert.AreEqual(1, merged.OfType<Bookmark>().Count());
		Assert.AreEqual(1, merged.OfType<Clip>().Count());
	}

	[TestMethod]
	public void deduplicates_the_same_annotation_id_preferring_webplayer()
	{
		var sidecar = new IRecord[]
		{
			new Bookmark(When.AddDays(-2), TimeSpan.FromMilliseconds(1000), "bm-1", When.AddDays(-2)),
		};
		var webPlayer = new IRecord[]
		{
			new Bookmark(When, TimeSpan.FromMilliseconds(1000), "bm-1", When),
		};

		var merged = RecordMerger.Merge(sidecar, webPlayer);
		var bookmark = merged.OfType<Bookmark>().Single();
		Assert.AreEqual(When, bookmark.LastModified);
	}

	[TestMethod]
	public void keeps_legacy_sidecar_bookmarks_that_webplayer_did_not_return()
	{
		var sidecar = new IRecord[]
		{
			new Bookmark(When, TimeSpan.FromMilliseconds(500), "legacy", When),
		};
		var webPlayer = new IRecord[]
		{
			new Clip(When, TimeSpan.FromMilliseconds(9000), "clip-1", When, TimeSpan.FromMilliseconds(39000), null, null),
		};

		var merged = RecordMerger.Merge(sidecar, webPlayer);
		Assert.AreEqual(1, merged.OfType<Bookmark>().Count());
		Assert.AreEqual(1, merged.OfType<Clip>().Count());
	}

	[TestMethod]
	public void empty_webplayer_returns_sidecar_unchanged()
	{
		var sidecar = new IRecord[] { new LastHeard(When, TimeSpan.FromSeconds(12)) };
		var merged = RecordMerger.Merge(sidecar, []);
		Assert.AreSame(sidecar[0], merged[0]);
	}
}
