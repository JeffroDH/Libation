using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;

namespace LibationFileManager.Tests;

[TestClass]
[DoNotParallelize]
[OSCondition(OperatingSystems.Linux)]
public class InProgressLocationTests
{
	private static readonly string UserFolder = $"Libation-{Environment.UserName}";
	private string? originalTmpDir;
	private Configuration config = null!;

	[TestInitialize]
	public void Initialize()
	{
		originalTmpDir = Environment.GetEnvironmentVariable("TMPDIR");
		Environment.SetEnvironmentVariable("TMPDIR", null);
		config = Configuration.CreateMockInstance();
	}

	[TestCleanup]
	public void Cleanup()
	{
		Environment.SetEnvironmentVariable("TMPDIR", originalTmpDir);
		Configuration.RestoreSingletonInstance();
	}

	[TestMethod]
	public void default_is_var_tmp()
		=> Assert.AreEqual(Path.Combine("/var/tmp", UserFolder), config.InProgress);

	[TestMethod]
	public void tmpdir_is_honored()
	{
		Environment.SetEnvironmentVariable("TMPDIR", "/mnt/scratch");

		Assert.AreEqual(Path.Combine("/mnt/scratch", UserFolder), config.InProgress);
	}
}
