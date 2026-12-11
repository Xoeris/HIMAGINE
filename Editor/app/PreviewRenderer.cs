using HIMAGINE.Shared;
using SkiaSharp;

namespace HIMAGINE.Editor;

/// <summary>
/// Renders preview frames on its own thread, so decoding never stalls the window. Only the newest request is drawn:
/// while one frame is being made, older requests are dropped.
/// </summary>
internal sealed class PreviewRenderer : IDisposable
{
    public sealed record Request(Timeline Timeline, long Ms, bool Portrait, (long Id, Xform Transform)? Preview);

    private readonly object _gate = new();
    private readonly Thread _thread;
    private Request? _pending;
    private bool _stopped;

    /// <summary>Called on the render thread with a finished frame, as BGRA pixels.</summary>
    public event Action<byte[], int, int>? Rendered;

    public PreviewRenderer()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "preview" };
        _thread.Start();
    }

    public void Show(Request request)
    {
        lock (_gate) { _pending = request; Monitor.Pulse(_gate); }
    }

    private void Run()
    {
        Compositor? compositor = null;
        SKBitmap? bitmap = null;
        while (true)
        {
            Request request;
            lock (_gate)
            {
                while (_pending is null && !_stopped) Monitor.Wait(_gate);
                if (_stopped) break;
                request = _pending!;
                _pending = null;
            }
            var (w, h) = Compositor.CanvasSize(request.Portrait);
            w /= 2;
            h /= 2;
            try
            {
                if (compositor is null || compositor.Width != w)
                {
                    compositor?.Dispose();
                    bitmap?.Dispose();
                    compositor = new Compositor(w, h) { Draft = true };
                    bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
                }
                using var canvas = new SKCanvas(bitmap);
                // Placements are fractions of the canvas and text scales with it, so half size matches the export.
                compositor.Render(canvas, request.Timeline, request.Ms, request.Preview);
                canvas.Flush();
                Rendered?.Invoke(bitmap!.Bytes, w, h);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("preview: " + e);
            }
        }
        compositor?.Dispose();
        bitmap?.Dispose();
    }

    public void Dispose()
    {
        lock (_gate) { _stopped = true; Monitor.Pulse(_gate); }
        _thread.Join(2000);
    }
}
