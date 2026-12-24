using ApplicationServices;
using AudibleApi.Common;
using FileLiberator;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace FileLiberator.Tests;

[TestClass]
public class BookRecordsFetcherTests
{
	private static readonly DateTimeOffset When = DateTimeOffset.FromUnixTimeMilliseconds(1798141673513);

	[TestMethod]
	public async Task merges_webplayer_clips_with_sidecar_last_heard()
	{
		var sidecar = new List<IRecord> { new LastHeard(When, TimeSpan.FromSeconds(30)) };
		var webPlayer = new List<IRecord>
		{
			new Clip(When, TimeSpan.FromMilliseconds(48320396), "clip-1", When, TimeSpan.FromMilliseconds(48350396), null, null),
		};

		var records = await BookRecordsFetcher.GetAsync(
			() => Task.FromResult(sidecar),
			() => Task.FromResult(webPlayer),
			"B0BRBRVZ59");

		Assert.AreEqual(1, records.OfType<LastHeard>().Count());
		Assert.AreEqual(1, records.OfType<Clip>().Count());
	}

	[TestMethod]
	public async Task falls_back_to_sidecar_when_webplayer_fails()
	{
		var sidecar = new List<IRecord>
		{
			new Bookmark(When, TimeSpan.FromSeconds(5), "legacy", When),
			new LastHeard(When, TimeSpan.FromSeconds(9)),
		};

		var records = await BookRecordsFetcher.GetAsync(
			() => Task.FromResult(sidecar),
			() => throw new FormatException("annotationsajax failed"),
			"B0BRBRVZ59");

		CollectionAssert.AreEqual(sidecar, records);
	}

	[TestMethod]
	public async Task returns_webplayer_records_when_sidecar_fails()
	{
		var webPlayer = new List<IRecord>
		{
			new Bookmark(When, TimeSpan.FromSeconds(5), "bm-1", When),
		};

		var records = await BookRecordsFetcher.GetAsync(
			() => throw new HttpRequestExceptionLike(),
			() => Task.FromResult(webPlayer),
			"B0BRBRVZ59");

		Assert.AreEqual(1, records.Count);
		Assert.IsInstanceOfType<Bookmark>(records[0]);
	}

	[TestMethod]
	public async Task throws_when_both_sources_fail()
	{
		await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => BookRecordsFetcher.GetAsync(
			() => throw new InvalidOperationException("sidecar"),
			() => throw new FormatException("webplayer"),
			"B0BRBRVZ59"));
	}

	private sealed class HttpRequestExceptionLike : Exception;
}
