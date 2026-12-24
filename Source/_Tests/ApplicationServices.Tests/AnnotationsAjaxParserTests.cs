using ApplicationServices;
using AudibleApi.Common;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace ApplicationServices.Tests;

[TestClass]
public class AnnotationsAjaxParserTests
{
	private const string SampleJson = """
		{
		  "bookmarks": {
		    "48357274": {
		      "annotationId": "a22844X4X61K5K",
		      "annotationType": "BOOKMARK",
		      "modificationDate": 1798141673513
		    }
		  },
		  "notes": {},
		  "clips": {
		    "48320396": {
		      "annotationId": "a2PMPER435P33K",
		      "annotationType": "CLIP",
		      "end": 48350396,
		      "fSN": "JLpqI0MTzpxrUQn5hMOhbqmohCcXqMWunAsrDLTo",
		      "modificationDate": 1798141999093
		    }
		  },
		  "positions": [48357274, 48320396]
		}
		""";

	[TestMethod]
	public void parses_bookmarks_and_clips_from_verified_webplayer_payload()
	{
		var records = AnnotationsAjaxParser.Parse(SampleJson);

		Assert.AreEqual(2, records.Count);

		var bookmark = records.OfType<Bookmark>().Single();
		Assert.AreEqual("a22844X4X61K5K", bookmark.AnnotationId);
		Assert.AreEqual(TimeSpan.FromMilliseconds(48357274), bookmark.Start);
		Assert.AreEqual(DateTimeOffset.FromUnixTimeMilliseconds(1798141673513), bookmark.LastModified);
		Assert.AreEqual(bookmark.LastModified, bookmark.Created);

		var clip = records.OfType<Clip>().Single();
		Assert.AreEqual("a2PMPER435P33K", clip.AnnotationId);
		Assert.AreEqual(TimeSpan.FromMilliseconds(48320396), clip.Start);
		Assert.AreEqual(TimeSpan.FromMilliseconds(48350396), clip.End);
		Assert.AreEqual(DateTimeOffset.FromUnixTimeMilliseconds(1798141999093), clip.LastModified);
	}

	[TestMethod]
	public void parses_notes_with_text_title_and_end_position()
	{
		const string json = """
			{
			  "bookmarks": {},
			  "notes": {
			    "12000": {
			      "annotationId": "note-1",
			      "annotationType": "NOTE",
			      "end": 15000,
			      "text": "A note on George",
			      "modificationDate": 1798141673513
			    }
			  },
			  "clips": {
			    "20000": {
			      "annotationId": "clip-1",
			      "end": 50000,
			      "title": "Clip title",
			      "note": "Clip note",
			      "modificationDate": 1798141999093
			    }
			  }
			}
			""";

		var records = AnnotationsAjaxParser.Parse(json);
		var note = records.OfType<Note>().Single();
		Assert.AreEqual("note-1", note.AnnotationId);
		Assert.AreEqual(TimeSpan.FromMilliseconds(12000), note.Start);
		Assert.AreEqual(TimeSpan.FromMilliseconds(15000), note.End);
		Assert.AreEqual("A note on George", note.Text);

		var clip = records.OfType<Clip>().Single();
		Assert.AreEqual("Clip title", clip.Title);
		Assert.AreEqual("Clip note", clip.Text);
		Assert.AreEqual(TimeSpan.FromMilliseconds(50000), clip.End);
	}

	[TestMethod]
	public void empty_groups_return_no_records()
	{
		var records = AnnotationsAjaxParser.Parse("""{"bookmarks":{},"notes":{},"clips":{},"positions":[]}""");
		Assert.AreEqual(0, records.Count);
	}

	[TestMethod]
	public void missing_clip_end_defaults_to_thirty_seconds()
	{
		var records = AnnotationsAjaxParser.Parse("""
			{"clips":{"1000":{"annotationId":"c1","modificationDate":1798141999093}}}
			""");
		var clip = records.OfType<Clip>().Single();
		Assert.AreEqual(TimeSpan.FromMilliseconds(31000), clip.End);
	}

	[TestMethod]
	[DataRow("")]
	[DataRow("not-json")]
	[DataRow("[]")]
	[DataRow("""{"error":"nope"}""")]
	public void malformed_or_error_responses_throw(string json)
		=> Assert.ThrowsExactly<FormatException>(() => AnnotationsAjaxParser.Parse(json));
}
