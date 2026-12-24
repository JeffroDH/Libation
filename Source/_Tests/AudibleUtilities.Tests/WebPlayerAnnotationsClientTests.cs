using AudibleApi;
using AudibleApi.Authorization;
using AudibleApi.Cryptography;
using AudibleUtilities;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace AudibleUtilities.Tests;

[TestClass]
public class WebPlayerAnnotationsClientTests
{
	private const string CookieJson = """
		{
		  "response": {
		    "tokens": {
		      "cookies": {
		        ".amazon.com": [
		          { "Name": "session-id", "Value": "sid-1" },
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

	private const string AnnotationsJson = """
		{"bookmarks":{"1000":{"annotationId":"bm-1","modificationDate":1798141673513}},"notes":{},"clips":{}}
		""";

	[TestMethod]
	public async Task exchanges_cookies_once_and_reuses_them_across_books()
	{
		var handler = new ScriptedHandler();
		handler.Enqueue(HttpStatusCode.OK, CookieJson);
		handler.Enqueue(HttpStatusCode.OK, AnnotationsJson);
		handler.Enqueue(HttpStatusCode.OK, AnnotationsJson);

		var client = new WebPlayerAnnotationsClient(handler);
		var account = CreateAccount();
		var locale = Localization.Get("us");

		var first = await client.GetAnnotationsJsonAsync(account, locale, "B0BRBRVZ59");
		var second = await client.GetAnnotationsJsonAsync(account, locale, "B01N7Y3D6E");

		Assert.AreEqual(AnnotationsJson, first);
		Assert.AreEqual(AnnotationsJson, second);
		Assert.AreEqual(3, handler.Requests.Count);
		Assert.AreEqual(HttpMethod.Post, handler.Requests[0].Method);
		Assert.AreEqual("https://api.amazon.com/ap/exchangetoken/cookies", handler.Requests[0].Uri);
		Assert.AreEqual(HttpMethod.Get, handler.Requests[1].Method);
		StringAssert.Contains(handler.Requests[1].Uri, "annotationsajax?asin=B0BRBRVZ59");
		StringAssert.Contains(handler.Requests[1].Cookie, "session-id=sid-1");
		StringAssert.Contains(handler.Requests[1].Referer, "webplayer?asin=B0BRBRVZ59");
		Assert.AreEqual(HttpMethod.Get, handler.Requests[2].Method);
		Assert.IsFalse(handler.Requests[0].Body?.Contains("Atnr|") == true && handler.LoggedSecrets);
	}

	[TestMethod]
	public async Task refreshes_cookies_after_an_auth_failure()
	{
		var handler = new ScriptedHandler();
		handler.Enqueue(HttpStatusCode.OK, CookieJson);
		handler.Enqueue(HttpStatusCode.Unauthorized, "nope");
		handler.Enqueue(HttpStatusCode.OK, CookieJson);
		handler.Enqueue(HttpStatusCode.OK, AnnotationsJson);

		var client = new WebPlayerAnnotationsClient(handler);
		var json = await client.GetAnnotationsJsonAsync(CreateAccount(), Localization.Get("us"), "B0BRBRVZ59");

		Assert.AreEqual(AnnotationsJson, json);
		Assert.AreEqual(4, handler.Requests.Count);
		Assert.AreEqual(HttpMethod.Post, handler.Requests[0].Method);
		Assert.AreEqual(HttpMethod.Get, handler.Requests[1].Method);
		Assert.AreEqual(HttpMethod.Post, handler.Requests[2].Method);
		Assert.AreEqual(HttpMethod.Get, handler.Requests[3].Method);
	}

	[TestMethod]
	public async Task uk_store_requests_use_audible_co_uk()
	{
		var handler = new ScriptedHandler();
		handler.Enqueue(HttpStatusCode.OK, CookieJson.Replace(".amazon.com", ".amazon.co.uk"));
		handler.Enqueue(HttpStatusCode.OK, AnnotationsJson);

		var client = new WebPlayerAnnotationsClient(handler);
		var account = CreateAccount("uk");
		await client.GetAnnotationsJsonAsync(account, Localization.Get("uk"), "B00UKBOOK1");

		Assert.AreEqual("https://api.amazon.co.uk/ap/exchangetoken/cookies", handler.Requests[0].Uri);
		StringAssert.StartsWith(handler.Requests[1].Uri, "https://www.audible.co.uk/webplayer/annotationsajax");
	}

	private static Account CreateAccount(string localeName = "us")
	{
		var locale = Localization.Get(localeName);
		var identity = new Identity(locale);
		identity.Update(
			new PrivateKey(RSA.Create(2048).ExportRSAPrivateKeyPem()),
			new AdpToken("{enc:abcdefg}{key:1234}{iv:56789}{name:QURQVG9rZW5FbmNyeXB0aW9uS2V5}{serial:Mg==}"),
			new AccessToken("Atna|access", DateTime.UtcNow.AddHours(1)),
			new RefreshToken("Atnr|refresh-token"),
			cookies: null,
			deviceSerialNumber: "serial",
			deviceType: "device",
			amazonAccountId: "amzn1.account.test",
			deviceName: "test");

		return new Account("listener@example.com")
		{
			AccountName = "Listener",
			IdentityTokens = identity,
		};
	}

	private sealed class ScriptedHandler : HttpMessageHandler
	{
		private readonly Queue<(HttpStatusCode Status, string Body)> _responses = new();
		public List<CapturedRequest> Requests { get; } = [];
		public bool LoggedSecrets => false;

		public void Enqueue(HttpStatusCode status, string body) => _responses.Enqueue((status, body));

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
			Requests.Add(new CapturedRequest(
				request.Method,
				request.RequestUri!.ToString(),
				request.Headers.TryGetValues("Cookie", out var cookies) ? string.Join("; ", cookies) : "",
				request.Headers.Referrer?.ToString() ?? "",
				body));

			var (status, responseBody) = _responses.Dequeue();
			return new HttpResponseMessage(status)
			{
				Content = new StringContent(responseBody),
			};
		}
	}

	private sealed record CapturedRequest(HttpMethod Method, string Uri, string Cookie, string Referer, string? Body);
}
