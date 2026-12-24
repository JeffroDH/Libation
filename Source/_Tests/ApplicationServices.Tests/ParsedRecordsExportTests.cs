using ApplicationServices;
using AudibleApi.Common;
using DataLayer;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using ContentType = DataLayer.ContentType;

namespace ApplicationServices.Tests;

[TestClass]
public class ParsedRecordsExportTests
{
	[TestMethod]
	public void parsed_webplayer_records_export_to_csv_json_and_xlsx()
	{
		var records = AnnotationsAjaxParser.Parse("""
			{
			  "bookmarks": {
			    "48357274": {
			      "annotationId": "a22844X4X61K5K",
			      "annotationType": "BOOKMARK",
			      "modificationDate": 1798141673513
			    }
			  },
			  "notes": {
			    "1000": {
			      "annotationId": "note-1",
			      "end": 2000,
			      "text": "hello",
			      "modificationDate": 1798141673513
			    }
			  },
			  "clips": {
			    "48320396": {
			      "annotationId": "a2PMPER435P33K",
			      "annotationType": "CLIP",
			      "end": 48350396,
			      "modificationDate": 1798141999093
			    }
			  }
			}
			""");

		var csvPath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".csv");
		var jsonPath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".json");
		var xlsxPath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".xlsx");
		var originalCulture = CultureInfo.CurrentCulture;
		try
		{
			CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
			RecordExporter.ToCsv(csvPath, records);
			RecordExporter.ToJson(jsonPath, SampleBook(), records);
			RecordExporter.ToXlsx(xlsxPath, records);

			var csv = File.ReadAllText(csvPath);
			StringAssert.Contains(csv, "Clip");
			StringAssert.Contains(csv, "Bookmark");
			StringAssert.Contains(csv, "Note");
			StringAssert.Contains(csv, "a2PMPER435P33K");
			StringAssert.Contains(csv, "a22844X4X61K5K");

			var json = JObject.Parse(File.ReadAllText(jsonPath));
			var exported = (JArray)json["records"]!;
			Assert.AreEqual(3, exported.Count);
			CollectionAssert.AreEquivalent(
				new[] { "Clip", "Bookmark", "Note" },
				exported.Select(r => r!.Value<string>("Type")).ToArray());

			Assert.IsTrue(new FileInfo(xlsxPath).Length > 0);
		}
		finally
		{
			CultureInfo.CurrentCulture = originalCulture;
			File.Delete(csvPath);
			File.Delete(jsonPath);
			File.Delete(xlsxPath);
		}
	}

	private static LibraryBook SampleBook()
	{
		var contributor = Contributor.GetEmpty();
		var book = new Book(new AudibleProductId("B0BRBRVZ59"), "Sample", null, null, 10, ContentType.Product, [contributor], [contributor], "us");
		return new LibraryBook(book, DateTime.UtcNow, "account@example.com");
	}
}
