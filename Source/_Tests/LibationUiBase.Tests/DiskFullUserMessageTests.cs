using LibationFileManager;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LibationUiBase.Tests;

[TestClass]
public class DiskFullUserMessageTests
{
	[TestMethod]
	public void queue_stopped_message_shows_which_drive_is_full()
	{
		var body = DiskFullUserMessage.BuildQueueStoppedBody(
		[
			new(@"C:\", [@"C:\Temp\Libation-dom"], 12L * 1024 * 1024, DiskSpaceHelper.EstimatedBytesPerAudiobookBackup, DiskSpaceHelper.BackupDriveUsage.InProgress),
			new(@"E:\", [@"E:\Books"], 500L * 1024 * 1024 * 1024, DiskSpaceHelper.EstimatedBytesPerAudiobookBackup, DiskSpaceHelper.BackupDriveUsage.Books),
		]);

		StringAssert.Contains(body, @"C:\  (In progress)  Free: 12 MB");
		StringAssert.Contains(body, @"C:\Temp\Libation-dom");
		Assert.DoesNotContain("Estimated needed", body);
		StringAssert.Contains(body, $"E:\\  (Books)  Free: {500.0:F1} GB");
	}
}
