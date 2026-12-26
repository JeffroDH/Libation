using LibationFileManager;
using LibationUiBase;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Threading.Tasks;

namespace LibationUiBase.Tests;

[TestClass]
[DoNotParallelize]
public class RemoveToTrashNoticeTests
{
	[TestCleanup]
	public void Cleanup() => Configuration.RestoreSingletonInstance();

	[TestMethod]
	public void ShouldShow_only_after_a_successful_removal_when_notice_is_enabled()
	{
		Assert.IsFalse(RemoveToTrashNoticeUi.ShouldShow(0, showNoticeSetting: true));
		Assert.IsFalse(RemoveToTrashNoticeUi.ShouldShow(-1, showNoticeSetting: true));
		Assert.IsFalse(RemoveToTrashNoticeUi.ShouldShow(1, showNoticeSetting: false));
		Assert.IsFalse(RemoveToTrashNoticeUi.ShouldShow(5, showNoticeSetting: false));
		Assert.IsTrue(RemoveToTrashNoticeUi.ShouldShow(1, showNoticeSetting: true));
		Assert.IsTrue(RemoveToTrashNoticeUi.ShouldShow(5, showNoticeSetting: true));
	}

	[TestMethod]
	public void Message_singular_explains_trash_bin_and_how_to_restore()
	{
		string message = RemoveToTrashNoticeUi.Message(1);

		StringAssert.Contains(message, "Removed 1 book from your library.");
		StringAssert.Contains(message, "It was moved to the Trash Bin");
		StringAssert.Contains(message, "not permanently deleted");
		StringAssert.Contains(message, "Settings > Trash Bin");
		StringAssert.Contains(message, "tick the book, and click Restore");
		Assert.IsFalse(message.Contains("1 books"));
		Assert.IsFalse(message.Contains("They were"));
	}

	[TestMethod]
	public void Message_plural_agrees_with_the_batch_size()
	{
		string message = RemoveToTrashNoticeUi.Message(3);

		StringAssert.Contains(message, "Removed 3 books from your library.");
		StringAssert.Contains(message, "They were moved to the Trash Bin");
		StringAssert.Contains(message, "tick the books, and click Restore");
		StringAssert.Contains(message, "To get them back");
		Assert.IsFalse(message.Contains("3 book "));
		Assert.IsFalse(message.Contains("It was"));
	}

	[TestMethod]
	public void Message_rejects_empty_batches()
		=> Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => RemoveToTrashNoticeUi.Message(0));

	[TestMethod]
	public async Task Notice_is_not_shown_when_removal_changed_nothing()
	{
		var config = Configuration.CreateMockInstance();
		bool dialogCalled = false;

		bool shown = await RemoveToTrashNoticeUi.ShowIfNeededAsync(0, config,
			(_, _, _, _) => { dialogCalled = true; return Task.FromResult(true); });

		Assert.IsFalse(shown);
		Assert.IsFalse(dialogCalled);
		Assert.IsTrue(config.ShowRemoveToTrashNotice);
	}

	[TestMethod]
	public async Task Notice_is_not_shown_when_user_turned_it_off()
	{
		var config = Configuration.CreateMockInstance();
		config.ShowRemoveToTrashNotice = false;
		bool dialogCalled = false;

		bool shown = await RemoveToTrashNoticeUi.ShowIfNeededAsync(2, config,
			(_, _, _, _) => { dialogCalled = true; return Task.FromResult(true); });

		Assert.IsFalse(shown);
		Assert.IsFalse(dialogCalled);
		Assert.IsFalse(config.ShowRemoveToTrashNotice);
	}

	[TestMethod]
	public async Task Unchecking_show_every_time_persists_and_suppresses_future_notices()
	{
		var config = Configuration.CreateMockInstance();
		int dialogCalls = 0;
		bool? initialChecked = null;

		bool shown = await RemoveToTrashNoticeUi.ShowIfNeededAsync(2, config, (title, message, checkboxText, initial) =>
		{
			dialogCalls++;
			initialChecked = initial;
			Assert.AreEqual(RemoveToTrashNoticeUi.DialogTitle, title);
			Assert.AreEqual(RemoveToTrashNoticeUi.Message(2), message);
			Assert.AreEqual(RemoveToTrashNoticeUi.ShowEveryTimeText, checkboxText);
			return Task.FromResult(false);
		});

		Assert.IsTrue(shown);
		Assert.AreEqual(1, dialogCalls);
		Assert.IsTrue(initialChecked);
		Assert.IsFalse(config.ShowRemoveToTrashNotice);

		bool shownAgain = await RemoveToTrashNoticeUi.ShowIfNeededAsync(1, config,
			(_, _, _, _) => { dialogCalls++; return Task.FromResult(true); });

		Assert.IsFalse(shownAgain);
		Assert.AreEqual(1, dialogCalls);
	}

	[TestMethod]
	public async Task Leaving_show_every_time_checked_keeps_notice_enabled()
	{
		var config = Configuration.CreateMockInstance();
		int dialogCalls = 0;

		bool shown = await RemoveToTrashNoticeUi.ShowIfNeededAsync(1, config,
			(_, _, _, _) => { dialogCalls++; return Task.FromResult(true); });
		bool shownAgain = await RemoveToTrashNoticeUi.ShowIfNeededAsync(1, config,
			(_, _, _, _) => { dialogCalls++; return Task.FromResult(true); });

		Assert.IsTrue(shown);
		Assert.IsTrue(shownAgain);
		Assert.AreEqual(2, dialogCalls);
		Assert.IsTrue(config.ShowRemoveToTrashNotice);
	}
}