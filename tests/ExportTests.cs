using HIMAGINE.Shared;
using HLIB.Imaging;
using Xunit;

namespace HIMAGINE.Tests;

public class ExportTests
{
    [Fact]
    public void TrimmingTheFrontOfAMainClipMovesIntoItsMedia()
    {
        var clip = new VideoClip(1, "a.mp4", "a", 2000, 4000, 10000, Speed: 2);
        var t = Timeline.Empty with { Clips = new[] { clip } };
        var (start, length, sourceIn) = Editing.Trim(true, 1000, clip.SourceDurationMs, clip.Speed, true, 0, clip.DurationMs, clip.SourceInMs);

        var trimmed = Edits.Retime(t, 1, start, length, sourceIn).Clips[0];

        Assert.Equal(3000, trimmed.DurationMs);
        Assert.Equal(4000, trimmed.SourceInMs);
    }

    [Fact]
    public async Task ExportUsesTheChosenSizeAndFrameRate()
    {
        var folder = Directory.CreateTempSubdirectory("himagine-export-").FullName;
        try
        {
            var source = Path.Combine(folder, "in.mp4");
            using (var make = Media.Start("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=30:d=1", "-pix_fmt", "yuv420p", source }))
            {
                await make.WaitForExitAsync();
                Assert.Equal(0, make.ExitCode);
            }
            var t = Timeline.Empty with { Clips = new[] { new VideoClip(1, source, "in", 0, 1000, 1000) } };
            var output = Path.Combine(folder, "out.mp4");

            // 720p at 60 fps with optical flow.
            await Exporter.ExportAsync(t, false, output, options: new ExportOptions(1, 4, -1, true));

            var info = Media.Probe(output)!;
            Assert.Equal(1280, info.Width);
            Assert.Equal(720, info.Height);
            Assert.Equal(60, info.Fps, 1);
        }
        finally { Directory.Delete(folder, true); }
    }
}
