using AudibleApi;
using AudibleApi.Authorization;
using AudibleApi.Common;
using AudibleUtilities;
using DataLayer;
using DtoImporterService;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace ApplicationServices.Tests;

/// <summary>
/// One account coming back empty while another returns books must not tick every book of the empty one for removal.
/// </summary>
[TestClass]
public class SetAsideEmptyMarketplacesTests
{
	private static readonly Account Alice = Account("alice@example.com", "us", "uk");
	private static readonly Account Bob = Account("bob@example.com", "us");

	private static Account Account(string id, string locale, params string[] additionalLocales)
	{
		var account = new Account(id) { IdentityTokens = new Identity(Localization.Get(locale)) };
		foreach (var additional in additionalLocales)
			account.AddMarketplace(additional);
		return account;
	}

	private static LibraryBook Book(string asin, string account, string locale)
		=> new(
			new Book(new AudibleProductId(asin), asin, "", "", 1, DataLayer.ContentType.Product, [new Contributor("Author")], [new Contributor("Narrator")], locale),
			DateTime.UtcNow,
			account);

	private static ImportItem Scanned(string account, string locale) => new(new Item { Asin = "B0STILLOWN" }, account, locale);

	private static LibraryCommands.InactiveBooks SetAside(LibraryBook[] inactive, params ImportItem[] scanned)
		=> LibraryCommands.SetAsideEmptyMarketplaces(inactive, [Alice, Bob], scanned);

	private static string[] Asins(LibraryCommands.InactiveBooks result) => [.. result.Books.Select(b => b.Book.AudibleProductId)];

	[TestMethod]
	public void Books_of_an_empty_account_are_set_aside()
	{
		var result = SetAside(
			[Book("ALICE_1", "alice@example.com", "us"), Book("BOB_1", "Bob@example.com", "us"), Book("BOB_2", "bob@example.com", "us")],
			Scanned("alice@example.com", "us"));

		CollectionAssert.AreEqual(new[] { "ALICE_1" }, Asins(result));
		StringAssert.Contains(result.Warning, "'bob@example.com', us: 2 books");
		Assert.IsFalse(result.Warning!.Contains("alice"));
	}

	[TestMethod]
	public void Books_of_an_empty_marketplace_are_set_aside()
	{
		var result = SetAside(
			[Book("ALICE_US", "alice@example.com", "us"), Book("ALICE_UK", "alice@example.com", "uk")],
			Scanned("alice@example.com", "us"));

		CollectionAssert.AreEqual(new[] { "ALICE_US" }, Asins(result));
	}

	[TestMethod]
	public void Books_of_a_deleted_account_can_still_be_removed()
	{
		var result = SetAside([Book("CAROL_1", "carol@example.com", "us")], Scanned("alice@example.com", "us"));

		CollectionAssert.AreEqual(new[] { "CAROL_1" }, Asins(result));
		Assert.IsNull(result.Warning);
	}
}
