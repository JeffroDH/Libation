using AudibleApi;
using AudibleUtilities;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace AudibleUtilities.Tests;

[TestClass]
public class WebsiteCookieExchangeTests
{
	private const string SampleResponse = """
		{
		  "response": {
		    "tokens": {
		      "ttl": 3600,
		      "cookies": {
		        ".amazon.com": [
		          { "Name": "session-id", "Value": "\"sid-1\"", "Path": "/" },
		          { "Name": "ubid-main", "Value": "ubid-1" },
		          { "Name": "x-main", "Value": "x-1" },
		          { "Name": "at-main", "Value": "at-1" },
		          { "Name": "sess-at-main", "Value": "sess-1" }
		        ]
		      }
		    }
		  }
		}
		""";

	[TestMethod]
	public void exchange_uri_uses_amazon_api_host_for_the_identity_locale()
	{
		Assert.AreEqual("https://api.amazon.com/ap/exchangetoken/cookies", WebsiteCookieExchange.ExchangeUri(Localization.Get("us")).ToString());
		Assert.AreEqual("https://api.amazon.co.uk/ap/exchangetoken/cookies", WebsiteCookieExchange.ExchangeUri(Localization.Get("uk")).ToString());
		Assert.AreEqual("https://api.amazon.de/ap/exchangetoken/cookies", WebsiteCookieExchange.ExchangeUri(Localization.Get("germany")).ToString());
		Assert.AreEqual("https://api.amazon.com.au/ap/exchangetoken/cookies", WebsiteCookieExchange.ExchangeUri(Localization.Get("australia")).ToString());
		Assert.AreEqual("https://api.amazon.co.jp/ap/exchangetoken/cookies", WebsiteCookieExchange.ExchangeUri(Localization.Get("japan")).ToString());
	}

	[TestMethod]
	public void pre_amazon_locales_exchange_against_the_audible_api_host()
		=> Assert.AreEqual(
			"https://api.audible.com/ap/exchangetoken/cookies",
			WebsiteCookieExchange.ExchangeUri(Localization.Get("pre-amazon - us")).ToString());

	[TestMethod]
	public async Task request_form_contains_the_verified_fields_without_logging_the_token()
	{
		using var content = WebsiteCookieExchange.CreateRequestContent("Atnr|secret-token", Localization.Get("uk"));
		var body = await content.ReadAsStringAsync();
		StringAssert.Contains(body, "source_token_type=refresh_token");
		StringAssert.Contains(body, "requested_token_type=auth_cookies");
		StringAssert.Contains(body, "app_name=Audible");
		StringAssert.Contains(body, "domain=www.audible.co.uk");
		StringAssert.Contains(body, "source_token=");
		Assert.IsFalse(body.Contains("Atnr|secret-token") && body.Contains("password"));
	}

	[TestMethod]
	public void parses_quoted_cookie_values_and_ttl()
	{
		var result = WebsiteCookieExchange.ParseResponse(SampleResponse, Localization.Get("us"), Localization.Get("us"));
		Assert.AreEqual(TimeSpan.FromHours(1), result.Ttl);
		Assert.AreEqual("sid-1", result.Cookies.First(c => c.Name == "session-id" && c.Domain == ".amazon.com").Value);
		CollectionAssert.AreEquivalent(
			WebsiteCookieExchange.ExpectedCookieNames,
			result.Cookies.Where(c => c.Domain == ".amazon.com").Select(c => c.Name).ToArray());
	}

	[TestMethod]
	public void rescopes_amazon_cookies_onto_the_matching_audible_domain()
	{
		var us = WebsiteCookieExchange.ParseResponse(SampleResponse, Localization.Get("us"), Localization.Get("us"));
		Assert.IsTrue(us.Cookies.Any(c => c.Name == "at-main" && c.Domain == ".audible.com"));

		var ukJson = SampleResponse.Replace(".amazon.com", ".amazon.co.uk");
		var uk = WebsiteCookieExchange.ParseResponse(ukJson, Localization.Get("uk"), Localization.Get("uk"));
		Assert.IsTrue(uk.Cookies.Any(c => c.Name == "session-id" && c.Domain == ".audible.co.uk"));
		Assert.AreEqual(".audible.co.uk", WebsiteCookieExchange.AudibleCookieDomain(Localization.Get("uk")));
		Assert.AreEqual(".amazon.co.uk", WebsiteCookieExchange.AmazonCookieDomain(Localization.Get("uk")));
	}

	[TestMethod]
	public void extra_marketplace_reads_also_copy_cookies_onto_the_store_audible_domain()
	{
		var result = WebsiteCookieExchange.ParseResponse(SampleResponse, Localization.Get("us"), Localization.Get("uk"));
		Assert.IsTrue(result.Cookies.Any(c => c.Name == "ubid-main" && c.Domain == ".audible.com"));
		Assert.IsTrue(result.Cookies.Any(c => c.Name == "ubid-main" && c.Domain == ".audible.co.uk"));
		StringAssert.Contains(WebsiteCookieExchange.ToCookieHeader(result.Cookies, Localization.Get("uk")), "ubid-main=ubid-1");
	}

	[TestMethod]
	[DataRow("")]
	[DataRow("not-json")]
	[DataRow("""{"response":{"tokens":{}}}""")]
	[DataRow("""{"response":{"tokens":{"cookies":{}}}}""")]
	public void malformed_exchange_responses_throw(string json)
		=> Assert.ThrowsExactly<FormatException>(() => WebsiteCookieExchange.ParseResponse(json, Localization.Get("us"), Localization.Get("us")));
}
