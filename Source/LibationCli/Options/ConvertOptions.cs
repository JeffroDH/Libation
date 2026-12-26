using CommandLine;
using LibationFileManager;
using System;
using System.Threading.Tasks;

namespace LibationCli;

[Verb("convert", HelpText = "Convert mp4 to mp3.")]
public class ConvertOptions : ProcessableOptionsBase
{
	protected override Task ProcessAsync()
	{
		if (!IsBooksDirectoryUsable())
			return Task.CompletedTask;

		return RunAsync(CreateProcessable<FileLiberator.ConvertToMp3>());
	}
}
