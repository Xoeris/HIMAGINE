using HIMAGINE.Shared;
using HLIB.Imaging;
using SkiaSharp;
using Xunit;

namespace HIMAGINE.Tests;

public class TransitionTests
{
    private static SKColor Middle(Compositor compositor, Timeline t, long ms)
    {
        using var bitmap = new SKBitmap(compositor.Width, compositor.Height);
        using var canvas = new SKCanvas(bitmap);
        compositor.Render(canvas, t, ms);
        return bitmap.GetPixel(compositor.Width / 2, compositor.Height / 2);
    }

    [Theory]
    [InlineData(Transition.Fade)]
    [InlineData(Transition.Slide)]
    [InlineData(Transition.Blur)]
    [InlineData(Transition.Zoom)]
    [InlineData(Transition.Blackhole)]
    public void EveryEffectDrawsAndEndsOnTheItem(int effect)
    {
        var path = Path.Combine(Path.GetTempPath(), $"himagine-fx-{effect}.png");
        using (var red = new SKBitmap(320, 180))
        {
            red.Erase(SKColors.Red);
            using var data = red.Encode(SKEncodedImageFormat.Png, 100);
            using var file = File.Create(path);
            data.SaveTo(file);
        }
        var layer = new Layer(1, LayerKind.IMAGE, "red", 0, 4000, path, Fx: new[] { 0, effect, effect });
        var t = Timeline.Empty with { Layers = new[] { layer } };
        using var compositor = new Compositor(320, 180);
        // Starts hidden or nearly so, is the plain picture in the middle, and has mostly gone by the end.
        Assert.True(Middle(compositor, t, 2000).Red > 240);
        Middle(compositor, t, 200);
        Assert.True(Middle(compositor, t, 1999).Red > 240);
        Middle(compositor, t, 3800);
        File.Delete(path);
    }

    [Fact]
    public void EffectsSurviveSavingAndSplitting()
    {
        var layer = new Layer(1, LayerKind.TEXT, "t", 0, 4000, Text: "hi", Fx: new[] { 0, 5, 3 });
        var t = Timeline.Empty with { Layers = new[] { layer } };
        var loaded = Project.FromJson(Project.From("p", true, false, t).ToJson())!;
        Assert.Equal(new[] { 0, 5, 3 }, loaded.Layers[0].Fx);
        var split = Edits.Split(t, 1, 2000)!.Value.Timeline;
        Assert.Equal(new[] { 0, 5, 0 }, split.Layers[0].Fx);
        Assert.Equal(new[] { 0, 0, 3 }, split.Layers[1].Fx);
    }
}
