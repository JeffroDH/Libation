using LibationFileManager;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LibationFileManager.Tests;

[TestClass]
[DoNotParallelize]
public class PostProcessingScriptSettingTests
{
	[TestCleanup]
	public void Cleanup() => Configuration.RestoreSingletonInstance();

	[TestMethod]
	public void Default_when_missing_is_empty()
	{
		var config = Configuration.CreateMockInstance();

		Assert.IsFalse(config.Exists(nameof(Configuration.PostProcessingScript)));
		Assert.IsTrue(string.IsNullOrWhiteSpace(config.PostProcessingScript));
	}

	[TestMethod]
	public void Round_trips_a_script_path()
	{
		var config = Configuration.CreateMockInstance();

		config.PostProcessingScript = "/opt/libation/after-download.sh";
		Assert.AreEqual("/opt/libation/after-download.sh", config.PostProcessingScript);
		Assert.AreEqual("/opt/libation/after-download.sh", config.CreateEphemeralCopy().PostProcessingScript);

		config.PostProcessingScript = null;
		Assert.IsTrue(string.IsNullOrWhiteSpace(config.PostProcessingScript));
	}

	[TestMethod]
	public void Has_a_description_so_the_cli_can_see_it()
	{
		var description = Configuration.GetDescription(nameof(Configuration.PostProcessingScript));

		Assert.AreNotEqual($"[{nameof(Configuration.PostProcessingScript)}]", description);
		StringAssert.Contains(description, "script");
	}
}
