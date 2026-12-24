using ApplicationServices;
using AudibleApi;
using AudibleApi.Common;
using AudibleUtilities;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace FileLiberator;

/// <summary>
/// Loads clips, notes, and bookmarks from Audible's web player and merges them with the
/// legacy sidecar records returned by <see cref="Api.GetRecordsAsync"/>.
/// </summary>
public static class BookRecordsFetcher
{
	public static Task<List<IRecord>> GetAsync(
		Api api,
		Account? account,
		Locale storeLocale,
		string asin,
		CancellationToken cancellationToken = default)
		=> GetAsync(
			() => api.GetRecordsAsync(asin),
			account is null
				? null
				: () => FetchWebPlayerAsync(account, storeLocale, asin, cancellationToken),
			asin);

	internal static async Task<List<IRecord>> GetAsync(
		Func<Task<List<IRecord>>> getSidecarRecords,
		Func<Task<List<IRecord>>>? getWebPlayerRecords,
		string asin)
	{
		List<IRecord>? sidecar = null;
		Exception? sidecarError = null;
		try
		{
			sidecar = await getSidecarRecords();
		}
		catch (Exception ex)
		{
			sidecarError = ex;
			Serilog.Log.Logger.Information(ex, "Sidecar records request failed for {Asin}.", asin);
		}

		List<IRecord>? webPlayer = null;
		if (getWebPlayerRecords is not null)
		{
			try
			{
				webPlayer = await getWebPlayerRecords();
			}
			catch (Exception ex)
			{
				Serilog.Log.Logger.Information(ex, "Web-player annotations request failed for {Asin}; using sidecar records if available.", asin);
			}
		}

		if (webPlayer is not null)
			return RecordMerger.Merge(sidecar, webPlayer);

		if (sidecar is not null)
			return sidecar;

		throw sidecarError ?? new InvalidOperationException($"Unable to retrieve records for {asin}.");
	}

	private static async Task<List<IRecord>> FetchWebPlayerAsync(
		Account account,
		Locale storeLocale,
		string asin,
		CancellationToken cancellationToken)
	{
		var json = await WebPlayerAnnotationsClient.Shared.GetAnnotationsJsonAsync(account, storeLocale, asin, cancellationToken);
		return AnnotationsAjaxParser.Parse(json);
	}
}
