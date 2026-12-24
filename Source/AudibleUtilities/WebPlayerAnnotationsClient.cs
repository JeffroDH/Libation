using AudibleApi;
using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace AudibleUtilities;

/// <summary>
/// Fetches bookmarks, notes, and clips from Audible's website player after exchanging the
/// account refresh token for website cookies. Cookies are cached in memory per account/locale.
/// </summary>
public sealed class WebPlayerAnnotationsClient
{
	internal const string BrowserUserAgent =
		"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

	private static readonly TimeSpan DefaultCacheLifetime = TimeSpan.FromHours(6);
	private static readonly TimeSpan MaxCacheLifetime = TimeSpan.FromHours(24);

	private readonly HttpMessageHandler? _handler;
	private readonly ConcurrentDictionary<string, CachedSession> _cache = new(StringComparer.Ordinal);
	private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new(StringComparer.Ordinal);

	public static WebPlayerAnnotationsClient Shared { get; } = new();

	public WebPlayerAnnotationsClient(HttpMessageHandler? handler = null)
	{
		_handler = handler;
	}

	public async Task<string> GetAnnotationsJsonAsync(
		Account account,
		Locale storeLocale,
		string asin,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(account);
		ArgumentNullException.ThrowIfNull(storeLocale);
		ArgumentException.ThrowIfNullOrWhiteSpace(asin);

		try
		{
			return await FetchAsync(account, storeLocale, asin, forceRefresh: false, cancellationToken);
		}
		catch (WebPlayerAuthException)
		{
			Invalidate(account, storeLocale);
			return await FetchAsync(account, storeLocale, asin, forceRefresh: true, cancellationToken);
		}
	}

	internal void Invalidate(Account account, Locale storeLocale)
		=> _cache.TryRemove(CacheKey(account, storeLocale), out _);

	private async Task<string> FetchAsync(
		Account account,
		Locale storeLocale,
		string asin,
		bool forceRefresh,
		CancellationToken cancellationToken)
	{
		var session = await GetSessionAsync(account, storeLocale, forceRefresh, cancellationToken);
		var host = WebsiteCookieExchange.AudibleWebsiteHost(storeLocale);
		var requestUri = $"https://{host}/webplayer/annotationsajax?asin={Uri.EscapeDataString(asin)}";

		using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
		request.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
		request.Headers.TryAddWithoutValidation("Accept", "application/json, text/javascript, */*; q=0.01");
		request.Headers.TryAddWithoutValidation("Referer", $"https://{host}/webplayer?asin={Uri.EscapeDataString(asin)}");
		request.Headers.TryAddWithoutValidation("Cookie", session.CookieHeader);
		request.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");

		using var response = await session.Client.SendAsync(request, cancellationToken);
		var body = await response.Content.ReadAsStringAsync(cancellationToken);

		if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
			|| LooksLikeLoginPage(body))
		{
			Serilog.Log.Logger.Information(
				"Audible web-player annotations request was not authenticated for {Asin} on {Host}. Status {StatusCode}.",
				asin,
				host,
				(int)response.StatusCode);
			throw new WebPlayerAuthException();
		}

		if (!response.IsSuccessStatusCode)
		{
			Serilog.Log.Logger.Information(
				"Audible web-player annotations request failed for {Asin} on {Host}. Status {StatusCode}.",
				asin,
				host,
				(int)response.StatusCode);
			throw new HttpRequestException($"annotationsajax returned {(int)response.StatusCode}.");
		}

		return body;
	}

	private async Task<CachedSession> GetSessionAsync(
		Account account,
		Locale storeLocale,
		bool forceRefresh,
		CancellationToken cancellationToken)
	{
		var key = CacheKey(account, storeLocale);
		if (!forceRefresh && _cache.TryGetValue(key, out var cached) && cached.ExpiresUtc > DateTimeOffset.UtcNow)
			return cached;

		var gate = _gates.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
		await gate.WaitAsync(cancellationToken);
		try
		{
			if (!forceRefresh && _cache.TryGetValue(key, out cached) && cached.ExpiresUtc > DateTimeOffset.UtcNow)
				return cached;

			var identityLocale = account.IdentityTokens?.Locale ?? account.Locale
				?? throw new InvalidOperationException("Account locale is missing.");
			var refreshToken = account.IdentityTokens?.RefreshToken?.Reveal()
				?? throw new InvalidOperationException("Account refresh token is missing.");

			var client = CreateClient();
			using var request = new HttpRequestMessage(HttpMethod.Post, WebsiteCookieExchange.ExchangeUri(identityLocale))
			{
				Content = WebsiteCookieExchange.CreateRequestContent(refreshToken, storeLocale),
			};
			request.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);

			using var response = await client.SendAsync(request, cancellationToken);
			var body = await response.Content.ReadAsStringAsync(cancellationToken);
			if (!response.IsSuccessStatusCode)
			{
				Serilog.Log.Logger.Information(
					"Website cookie exchange failed for locale {Locale}. Status {StatusCode}.",
					identityLocale.Name,
					(int)response.StatusCode);
				client.Dispose();
				throw new HttpRequestException($"Cookie exchange returned {(int)response.StatusCode}.");
			}

			WebsiteCookieExchangeResult parsed;
			try
			{
				parsed = WebsiteCookieExchange.ParseResponse(body, identityLocale, storeLocale);
			}
			catch
			{
				client.Dispose();
				throw;
			}

			var lifetime = parsed.Ttl is TimeSpan ttl && ttl > TimeSpan.Zero
				? (ttl < MaxCacheLifetime ? ttl : MaxCacheLifetime)
				: DefaultCacheLifetime;

			var session = new CachedSession(
				client,
				WebsiteCookieExchange.ToCookieHeader(parsed.Cookies, storeLocale),
				DateTimeOffset.UtcNow.Add(lifetime));

			if (_cache.TryGetValue(key, out var previous))
				previous.Client.Dispose();
			_cache[key] = session;
			Serilog.Log.Logger.Debug(
				"Cached website cookies for account locale {IdentityLocale} and store {StoreLocale}. Cookie count {CookieCount}.",
				identityLocale.Name,
				storeLocale.Name,
				parsed.Cookies.Count);
			return session;
		}
		finally
		{
			gate.Release();
		}
	}

	private HttpClient CreateClient()
		=> _handler is null
			? new HttpClient()
			: new HttpClient(_handler, disposeHandler: false);

	private static string CacheKey(Account account, Locale storeLocale)
		=> $"{account.AccountId}|{account.Locale?.Name}|{storeLocale.Name}";

	private static bool LooksLikeLoginPage(string body)
	{
		if (string.IsNullOrWhiteSpace(body))
			return false;

		var trimmed = body.TrimStart();
		if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
			return false;

		return trimmed.Contains("ap/signin", StringComparison.OrdinalIgnoreCase)
			|| trimmed.Contains("openid.pape", StringComparison.OrdinalIgnoreCase);
	}

	private sealed class CachedSession
	{
		public HttpClient Client { get; }
		public string CookieHeader { get; }
		public DateTimeOffset ExpiresUtc { get; }

		public CachedSession(HttpClient client, string cookieHeader, DateTimeOffset expiresUtc)
		{
			Client = client;
			CookieHeader = cookieHeader;
			ExpiresUtc = expiresUtc;
		}
	}

	private sealed class WebPlayerAuthException : Exception;
}
