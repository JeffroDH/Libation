using AudibleApi;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;

namespace AudibleUtilities;

public sealed record WebsiteCookie(string Name, string Value, string Domain, string Path = "/");

public sealed class WebsiteCookieExchangeResult
{
	public required IReadOnlyList<WebsiteCookie> Cookies { get; init; }
	public TimeSpan? Ttl { get; init; }
}

/// <summary>
/// Builds and parses Amazon <c>/ap/exchangetoken/cookies</c> requests used to call Audible's website.
/// Cookie values are credentials: never log them.
/// </summary>
public static class WebsiteCookieExchange
{
	public static readonly string[] ExpectedCookieNames =
	[
		"session-id",
		"ubid-main",
		"x-main",
		"at-main",
		"sess-at-main",
	];

	public static Uri ExchangeUri(Locale identityLocale)
	{
		ArgumentNullException.ThrowIfNull(identityLocale);
		var host = identityLocale.WithUsername ? "api.audible" : "api.amazon";
		return new Uri($"https://{host}.{identityLocale.TopDomain}/ap/exchangetoken/cookies");
	}

	public static string AudibleWebsiteHost(Locale storeLocale)
	{
		ArgumentNullException.ThrowIfNull(storeLocale);
		return $"www.audible.{storeLocale.TopDomain}";
	}

	public static string AmazonCookieDomain(Locale locale)
	{
		ArgumentNullException.ThrowIfNull(locale);
		return $".amazon.{locale.TopDomain}";
	}

	public static string AudibleCookieDomain(Locale locale)
	{
		ArgumentNullException.ThrowIfNull(locale);
		return $".audible.{locale.TopDomain}";
	}

	public static FormUrlEncodedContent CreateRequestContent(string refreshToken, Locale storeLocale)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);
		ArgumentNullException.ThrowIfNull(storeLocale);

		return new FormUrlEncodedContent(new Dictionary<string, string>
		{
			["source_token"] = refreshToken,
			["source_token_type"] = "refresh_token",
			["requested_token_type"] = "auth_cookies",
			["app_name"] = "Audible",
			["domain"] = AudibleWebsiteHost(storeLocale),
		});
	}

	public static WebsiteCookieExchangeResult ParseResponse(string json, Locale identityLocale, Locale storeLocale)
	{
		ArgumentNullException.ThrowIfNull(identityLocale);
		ArgumentNullException.ThrowIfNull(storeLocale);

		if (string.IsNullOrWhiteSpace(json))
			throw new FormatException("Cookie exchange response was empty.");

		JObject root;
		try
		{
			root = JObject.Parse(json);
		}
		catch (Exception ex)
		{
			throw new FormatException("Cookie exchange response was not JSON.", ex);
		}

		var cookiesToken = root["response"]?["tokens"]?["cookies"] as JObject
			?? throw new FormatException("Cookie exchange response did not contain cookies.");

		var parsed = new List<WebsiteCookie>();
		foreach (var domainProperty in cookiesToken.Properties())
		{
			if (domainProperty.Value is not JArray array)
				continue;

			foreach (var entry in array.OfType<JObject>())
			{
				var name = entry.Value<string>("Name") ?? entry.Value<string>("name");
				var value = entry.Value<string>("Value") ?? entry.Value<string>("value");
				if (string.IsNullOrWhiteSpace(name) || value is null)
					continue;

				var path = entry.Value<string>("Path") ?? entry.Value<string>("path") ?? "/";
				parsed.Add(new WebsiteCookie(name, UnwrapCookieValue(value), domainProperty.Name, path));
			}
		}

		if (parsed.Count == 0)
			throw new FormatException("Cookie exchange response contained no usable cookies.");

		var rescoped = RescopeToAudible(parsed, identityLocale, storeLocale);
		return new WebsiteCookieExchangeResult
		{
			Cookies = rescoped,
			Ttl = ReadTtl(root),
		};
	}

	/// <summary>
	/// Amazon issues auth cookies for <c>.amazon.&lt;tld&gt;</c>. Audible's website needs the same
	/// values scoped to <c>.audible.&lt;tld&gt;</c>. Extra-marketplace reads also copy them onto the
	/// store locale's Audible domain.
	/// </summary>
	public static IReadOnlyList<WebsiteCookie> RescopeToAudible(
		IEnumerable<WebsiteCookie> cookies,
		Locale identityLocale,
		Locale storeLocale)
	{
		ArgumentNullException.ThrowIfNull(cookies);
		ArgumentNullException.ThrowIfNull(identityLocale);
		ArgumentNullException.ThrowIfNull(storeLocale);

		var result = new List<WebsiteCookie>();
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		void add(WebsiteCookie cookie)
		{
			var key = cookie.Name + "|" + cookie.Domain;
			if (seen.Add(key))
				result.Add(cookie);
		}

		foreach (var cookie in cookies)
		{
			add(cookie);

			var amazonIdentity = AmazonCookieDomain(identityLocale);
			var audibleIdentity = AudibleCookieDomain(identityLocale);
			var audibleStore = AudibleCookieDomain(storeLocale);

			if (DomainMatches(cookie.Domain, amazonIdentity) || DomainMatches(cookie.Domain, identityLocale.TopDomain, "amazon"))
				add(cookie with { Domain = audibleIdentity });

			if (!string.Equals(audibleIdentity, audibleStore, StringComparison.OrdinalIgnoreCase))
				add(cookie with { Domain = audibleStore });
			else if (!DomainMatches(cookie.Domain, audibleIdentity))
				add(cookie with { Domain = audibleStore });
		}

		return result;
	}

	public static string ToCookieHeader(IEnumerable<WebsiteCookie> cookies, Locale storeLocale)
	{
		ArgumentNullException.ThrowIfNull(cookies);
		ArgumentNullException.ThrowIfNull(storeLocale);

		var audibleDomain = AudibleCookieDomain(storeLocale);
		var selected = cookies
			.Where(c => DomainMatches(c.Domain, audibleDomain) || DomainMatches(c.Domain, storeLocale.TopDomain, "audible"))
			.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
			.Select(g => g.First())
			.ToList();

		if (selected.Count == 0)
			selected = cookies.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();

		return string.Join("; ", selected.Select(c => $"{c.Name}={c.Value}"));
	}

	internal static string UnwrapCookieValue(string value)
	{
		var trimmed = value.Trim();
		if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
			return trimmed[1..^1];
		return trimmed;
	}

	private static TimeSpan? ReadTtl(JObject root)
	{
		var ttl = root["response"]?["tokens"]?["ttl"];
		if (ttl is null || ttl.Type == JTokenType.Null)
			return null;

		if (ttl.Type is JTokenType.Integer or JTokenType.Float)
			return TimeSpan.FromSeconds(ttl.Value<long>());

		if (ttl.Type == JTokenType.String
			&& long.TryParse(ttl.Value<string>(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
			return TimeSpan.FromSeconds(seconds);

		return null;
	}

	private static bool DomainMatches(string cookieDomain, string expectedDomain)
		=> string.Equals(NormalizeDomain(cookieDomain), NormalizeDomain(expectedDomain), StringComparison.OrdinalIgnoreCase);

	private static bool DomainMatches(string cookieDomain, string topDomain, string family)
	{
		var normalized = NormalizeDomain(cookieDomain);
		return normalized.Equals($"{family}.{topDomain}", StringComparison.OrdinalIgnoreCase);
	}

	private static string NormalizeDomain(string domain)
		=> domain.Trim().TrimStart('.');
}
