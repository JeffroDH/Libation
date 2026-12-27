using AudibleApi;
using AudibleApi.Authorization;
using AudibleUtilities;
using DataLayer;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace ApplicationServices.Tests;

/// <summary>
/// "Remove Books from Some Accounts" ticks the books a scan did not find. It must leave alone the books of
/// accounts it did not scan.
/// </summary>
[TestClass]
public class GetBooksCoveredByScanTests
{
	private static readonly Account AliceUk = Account("alice@example.com", "uk");
	private static readonly Account AliceUs = Account("alice@example.com", "us");
	private static readonly Account Bob = Account("bob@example.com", "us", "germany");
	private static readonly Account[] AllAccounts = [AliceUk, AliceUs, Bob];

	private static readonly LibraryBook[] Library =
	[
		Book("ALICE_UK", "alice@example.com", "uk"),
		Book("ALICE_US", "alice@example.com", "us"),
		Book("BOB_US", "Bob@example.com", "us"),
		Book("BOB_GERMANY", "bob@example.com", "germany"),
		Book("DELETED_ACCOUNT", "carol@example.com", "us"),
	];

	private static Account Account(string id, string locale, params string[] additionalLocales)
	{
		var account = new Account(id) { IdentityTokens = new Identity(Localization.Get(locale)) };
		foreach (var additional in additionalLocales)
			account.AddMarketplace(additional);
		return account;
	}

	private static LibraryBook Book(string asin, string account, string locale)
		=> new(
			new Book(new AudibleProductId(asin), asin, "", "", 1, ContentType.Product, [new Contributor("Author")], [new Contributor("Narrator")], locale),
			DateTime.UtcNow,
			account);

	private static string[] CoveredBy(Account[] scanned, Account[] allAccounts)
		=> LibraryCommands.GetBooksCoveredByScan(Library, scanned, allAccounts).Select(b => b.Book.AudibleProductId).ToArray();

	[TestMethod]
	public void Only_the_scanned_accounts_books_are_covered()
		=> CollectionAssert.AreEqual(new[] { "BOB_US", "BOB_GERMANY" }, CoveredBy([Bob], AllAccounts));

	[TestMethod]
	public void The_same_login_in_another_marketplace_is_not_covered()
		=> CollectionAssert.AreEqual(new[] { "ALICE_UK" }, CoveredBy([AliceUk], [AliceUk, AliceUs]));

	[TestMethod]
	public void Scanning_every_account_covers_books_of_deleted_accounts_too()
		=> CollectionAssert.AreEqual(Library.Select(b => b.Book.AudibleProductId).ToArray(), CoveredBy(AllAccounts, AllAccounts));

	[TestMethod]
	public void Unreadable_account_settings_do_not_count_as_scanning_every_account()
		=> CollectionAssert.AreEqual(new[] { "ALICE_UK" }, CoveredBy([AliceUk], []));
}
