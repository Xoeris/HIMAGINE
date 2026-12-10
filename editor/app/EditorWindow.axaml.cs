using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Controls.Shapes;
using Avalonia.Threading;
using HIMAGINE.Shared;
using HLIB.Imaging;

namespace HIMAGINE.Editor;

public sealed partial class EditorWindow : Window
{
    private const int PreviewW = 480;
    private const int PreviewH = 270;

    private readonly CompositionSession _session;
    private readonly WriteableBitmap _bitmap;
    private readonly byte[] _rgba = new byte[PreviewW * PreviewH * 4];
    private readonly DispatcherTimer _timer;
    private double _playheadSec;
    private bool _playing;

    public EditorWindow()
    {
        InitializeComponent();

        _session = new CompositionSession(Program.CompWidth, Program.CompHeight, Program.CompFps);
        _bitmap = new WriteableBitmap(new PixelSize(PreviewW, PreviewH), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
        PreviewImage.Source = _bitmap;

        Title = $"HIMAGINE Studio — {Program.ProjectName}";
        TxtProjectName.Text = Program.ProjectName;
        TxtResolution.Text = $"{Program.CompWidth}x{Program.CompHeight} · {Program.CompFps:0}fps";

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += (_, _) =>
        {
            if (!_playing) return;
            // Wall-clock playhead so picture and ffplay audio stay together.
            _playheadSec = _playStartSec + _playClock.Elapsed.TotalSeconds;
            if (_playheadSec >= _session.DurationSeconds) { _playheadSec = 0.0; StartPlayback(); }
            TimelineScrub.Value = _playheadSec;
            RenderPreview();
        };
        _timer.Start();

        BtnPlayPause.Click += (_, _) =>
        {
            _playing = !_playing;
            PlayLabel.Text = _playing ? "Pause" : "Play";
            PlayIcon.Icon = _playing ? "pause" : "play";
            if (_playing) StartPlayback(); else { _audio.Stop(); RenderPreview(); }
        };
        BtnRewind.Click += (_, _) => { _playheadSec = 0; TimelineScrub.Value = 0; if (_playing) StartPlayback(); RenderPreview(); };
        BtnSplit.Click += (_, _) =>
        {
            if (_session.SplitAt(_playheadSec))
            {
                TxtStatus.Text = $"Split clip at {_playheadSec:0.00}s";
                RebuildTimelineUi();
                RenderPreview();
            }
        };
        BtnAddKeyframe.Click += (_, _) =>
        {
            _session.AddScaleKeyframe(_playheadSec, (float)SliderScale.Value);
            TxtStatus.Text = $"Added scale keyframe ({SliderScale.Value:0.00}x) at {_playheadSec:0.00}s";
            RenderPreview();
        };
        BtnMuteAudio.IsCheckedChanged += (_, _) =>
        {
            _session.SetAudioMuted(BtnMuteAudio.IsChecked == true);
            if (_playing) StartPlayback();
        };

        BtnAddVideo.Click += (_, _) => AddClipAndRefresh(_session.VideoTrackId, TrackKind.Video, "New Clip", 0xFFFFC94Au);
        BtnAddOverlay.Click += (_, _) => AddClipAndRefresh(_session.OverlayTrackId, TrackKind.Effect, "Glow FX", 0xFFA855F7u);
        BtnAddText.Click += (_, _) => AddClipAndRefresh(_session.TextTrackId, TrackKind.Text, "Title Layer", 0xFF5AC8D8u);
        BtnAddAudio.Click += (_, _) => AddClipAndRefresh(_session.AudioTrackId, TrackKind.Audio, "SFX Stem", 0xFF34D399u);

        BtnPresetNeutral.Click += (_, _) => ApplyGradeSliders(0f, 1f, 1f, 0f, 0.1f);
        BtnPresetTealOrange.Click += (_, _) => ApplyGradeSliders(0.15f, 1.22f, 1.25f, 0.35f, 0.38f);
        BtnPresetNoir.Click += (_, _) => ApplyGradeSliders(-0.1f, 1.45f, 0.05f, -0.1f, 0.65f);

        SliderScale.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) LblScale.Text = $"Scale: {SliderScale.Value:0.00}x"; };
        SliderExposure.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) OnGradeChanged(); };
        SliderContrast.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) OnGradeChanged(); };
        SliderSaturation.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) OnGradeChanged(); };
        SliderTemp.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) OnGradeChanged(); };
        SliderVignette.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) OnGradeChanged(); };

        TimelineScrub.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty && Math.Abs(TimelineScrub.Value - _playheadSec) > 0.005)
            {
                _playheadSec = TimelineScrub.Value;
                if (_playing) StartPlayback();
                RenderPreview();
            }
        };

        BtnExportJson.Click += async (_, _) =>
        {
            if (_exporting) return;
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export video", SuggestedFileName = Program.ProjectName + ".mp4", DefaultExtension = "mp4",
                FileTypeChoices = new[] { new FilePickerFileType("MP4 video") { Patterns = new[] { "*.mp4" } } }
            });
            if (file?.TryGetLocalPath() is { } outPath) await ExportVideo(outPath);
        };

        BtnImportMedia.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = "Import media", AllowMultiple = true,
                FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("Video, audio and images")
                    { Patterns = new[] { "*.mp4", "*.mov", "*.mkv", "*.webm", "*.avi", "*.m4v", "*.wav", "*.mp3", "*.flac", "*.ogg", "*.m4a", "*.aac", "*.png", "*.jpg", "*.jpeg" } } }
            });
            foreach (var f in files) if (f.TryGetLocalPath() is { } p) ImportMedia(p);
        };
        foreach (var p in Program.ImportPaths) ImportMedia(p);

        TimelineSearch.TextChanged += (_, _) => RebuildTimelineUi();
        if (Program.SnapshotPath is { } snap)
            Opened += async (_, _) =>
            {
                // Development aid: --snapshot <png> saves the rendered window once thumbnails have decoded, then exits.
                await Task.Delay(4000);
                var size = new PixelSize((int)Bounds.Width, (int)Bounds.Height);
                using var rtb = new RenderTargetBitmap(size);
                rtb.Render(this);
                rtb.Save(snap);
                Close();
            };
        if (Program.ExportPath is { } autoExport)
            Opened += async (_, _) => { await ExportVideo(autoExport); Close(); };

        Closed += (_, _) => { _timer.Stop(); _audio.Dispose(); _session.Dispose(); };

        OnGradeChanged();
        RebuildTimelineUi();
        RenderPreview();
    }

    private readonly AudioPreview _audio = new();
    private readonly System.Diagnostics.Stopwatch _playClock = new();
    private double _playStartSec;
    private bool _exporting;

    private void StartPlayback()
    {
        _playStartSec = _playheadSec;
        _playClock.Restart();
        if (!_session.AudioMuted) _audio.Start(_session.Clips, _playheadSec); else _audio.Stop();
    }

    private async Task ExportVideo(string outPath)
    {
        _exporting = true;
        BtnExportJson.IsEnabled = false;
        try
        {
            var opt = new ExportOptions(Program.CompWidth, Program.CompHeight, Program.CompFps);
            var progress = new Progress<double>(p => TxtStatus.Text = $"Exporting… {p * 100:0}%");
            await Task.Run(() => VideoExporter.ExportAsync(_session, outPath, opt, progress));
            TxtStatus.Text = $"Exported {System.IO.Path.GetFileName(outPath)} ({_session.ExportDurationSeconds:0.0}s)";
        }
        catch (Exception ex) { TxtStatus.Text = "Export failed: " + ex.Message; }
        finally { _exporting = false; BtnExportJson.IsEnabled = true; }
    }

    private void ImportMedia(string path)
    {
        if (!MediaDecoder.IsAvailable) { TxtStatus.Text = "Import needs ffmpeg and ffprobe on PATH"; return; }
        var clip = _session.ImportMedia(path);
        TxtStatus.Text = clip is null ? $"Could not read {System.IO.Path.GetFileName(path)}" : $"Imported {clip.Name} ({clip.DurationSec:0.00}s)";
        if (clip is null) return;
        RebuildTimelineUi();
        RenderPreview();
    }

    private void AddClipAndRefresh(int trackId, TrackKind kind, string name, uint color)
    {
        _session.AddClip(trackId, kind, name, $"media/{name.ToLowerInvariant()}.dat", _playheadSec, 3.0, color);
        TimelineScrub.Maximum = _session.DurationSeconds;
        RebuildTimelineUi();
        RenderPreview();
    }

    private void ApplyGradeSliders(float exp, float con, float sat, float temp, float vig)
    {
        SliderExposure.Value = exp;
        SliderContrast.Value = con;
        SliderSaturation.Value = sat;
        SliderTemp.Value = temp;
        SliderVignette.Value = vig;
        OnGradeChanged();
    }

    private void OnGradeChanged()
    {
        LblExposure.Text = $"Exposure: {SliderExposure.Value:0.00}";
        LblContrast.Text = $"Contrast: {SliderContrast.Value:0.00}";
        LblSaturation.Text = $"Saturation: {SliderSaturation.Value:0.00}";
        LblTemp.Text = $"Temperature: {SliderTemp.Value:0.00}";
        LblVignette.Text = $"Vignette: {SliderVignette.Value:0.00}";

        var g = ColorGradeParams.Default;
        g.Exposure = (float)SliderExposure.Value;
        g.Contrast = (float)SliderContrast.Value;
        g.Saturation = (float)SliderSaturation.Value;
        g.Temperature = (float)SliderTemp.Value;
        g.Vignette = (float)SliderVignette.Value;
        _session.ApplyGradeToVideoClips(g);
        RenderPreview();
    }

    private const double PxPerSec = 70;
    private void RebuildTimelineUi()
    {
        TimelineRows.Children.Clear();
        TimelineScrub.Maximum = _session.DurationSeconds;
        var totalW = _session.DurationSeconds * PxPerSec;
        // ruler row
        var ruler = new Canvas { Width = totalW, Height = 22, HorizontalAlignment = HorizontalAlignment.Left };
        for (int sec = 0; sec <= (int)_session.DurationSeconds; sec++)
        {
            ruler.Children.Add(new Border { Width = 1, Height = sec % 1 == 0 ? 8 : 4, Background = SolidColorBrush.Parse("#5A5A62"), [Canvas.LeftProperty] = sec * PxPerSec, [Canvas.TopProperty] = 14.0 });
            var tl = new TextBlock { Text = $"{sec:00}:00f", FontSize = 10, Foreground = SolidColorBrush.Parse("#9A9AA2") };
            Canvas.SetLeft(tl, sec * PxPerSec + 4);
            ruler.Children.Add(tl);
        }
        var rulerRow = new Grid { ColumnDefinitions = new ColumnDefinitions("300,*"), Height = 22, Background = SolidColorBrush.Parse("#1A1A1A") };
        Grid.SetColumn(ruler, 1);
        rulerRow.Children.Add(ruler);
        TimelineRows.Children.Add(rulerRow);
        var layerIcons = new Dictionary<TrackKind, string>
        {
            [TrackKind.Video] = "film", [TrackKind.Effect] = "effects", [TrackKind.Text] = "text", [TrackKind.Audio] = "music"
        };
        int index = 0;
        var filter = TimelineSearch.Text?.Trim() ?? "";
        foreach (var clip in _session.Clips.OrderBy(c => c.TrackKind).ThenBy(c => c.StartSec)
                     .Where(c => filter.Length == 0 || c.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)))
        {
            index++;
            var accent = Color.FromUInt32(clip.AccentRgba);
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("300,*"),
                Height = 26,
                Background = SolidColorBrush.Parse(index % 2 == 0 ? "#222222" : "#1E1E1E")
            };
            var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(new SvgIcon { Icon = "eye", Width = 12, Height = 12, Foreground = SolidColorBrush.Parse("#9A9AA2"), VerticalAlignment = VerticalAlignment.Center });
            label.Children.Add(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(accent), VerticalAlignment = VerticalAlignment.Center });
            label.Children.Add(new TextBlock { Text = index.ToString(), FontSize = 11, Foreground = SolidColorBrush.Parse("#9A9AA2"), Width = 16, VerticalAlignment = VerticalAlignment.Center });
            label.Children.Add(new SvgIcon { Icon = layerIcons[clip.TrackKind], Width = 13, Height = 13, Foreground = SolidColorBrush.Parse("#B8B8C0"), VerticalAlignment = VerticalAlignment.Center });
            label.Children.Add(new TextBlock { Text = clip.Name, FontSize = 12, Foreground = SolidColorBrush.Parse("#E8E8EE"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 190 });
            row.Children.Add(label);
            var lane = new Canvas { Width = totalW, Height = 26, HorizontalAlignment = HorizontalAlignment.Left };
            var bar = new Border
            {
                Width = Math.Max(6, clip.DurationSec * PxPerSec),
                Height = 18,
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(accent, 0.75),
                BorderBrush = new SolidColorBrush(accent),
                BorderThickness = new Thickness(1)
            };
            if (clip.SourcePath is not null) bar.Child = BuildClipContent(clip, bar.Width, accent);
            Canvas.SetLeft(bar, clip.StartSec * PxPerSec);
            Canvas.SetTop(bar, 4);
            lane.Children.Add(bar);
            Grid.SetColumn(lane, 1);
            row.Children.Add(lane);
            TimelineRows.Children.Add(row);
        }
    }
    private const int ThumbW = 32, ThumbH = 18;
    private readonly Dictionary<string, float[]?> _peaks = new();

    /// <summary>Real content for a media clip bar: a decoded thumbnail for video, the waveform for audio.</summary>
    private Control BuildClipContent(ClipModel clip, double barW, Color accent)
    {
        var lane = new Canvas { Width = barW, Height = 16, ClipToBounds = true };
        if (clip.TrackKind == TrackKind.Video)
        {
            var thumb = new Image { Width = ThumbW, Height = 16, Stretch = Stretch.UniformToFill };
            lane.Children.Add(thumb);
            var path = clip.SourcePath!;
            var at = clip.SourceInSec;
            _ = Task.Run(() => MediaDecoder.DecodeFrame(path, at, ThumbW, ThumbH)).ContinueWith(t =>
            {
                if (t.Result is not { } px) return;
                var bmp = new WriteableBitmap(new PixelSize(ThumbW, ThumbH), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
                using (var fb = bmp.Lock()) Marshal.Copy(px, 0, fb.Address, px.Length);
                thumb.Source = bmp;
            }, TaskScheduler.FromCurrentSynchronizationContext());
            lane.Children.Add(new TextBlock { Text = clip.Name, FontSize = 10, Foreground = Brushes.White, [Canvas.LeftProperty] = ThumbW + 4.0, [Canvas.TopProperty] = 1.0 });
        }
        else
        {
            var poly = new Polyline { Stroke = new SolidColorBrush(Colors.White, 0.85), StrokeThickness = 1 };
            lane.Children.Add(poly);
            var path = clip.SourcePath!;
            var buckets = Math.Max(8, (int)barW / 2);
            void Draw(float[]? peaks)
            {
                if (peaks is null) return;
                // Only the part of the source the clip uses.
                var info = MediaDecoder.Probe(path);
                var total = info?.DurationSec ?? clip.DurationSec;
                var norm = Math.Max(0.05f, peaks.Max()); // quiet files still show their shape
                var pts = new Points();
                for (var x = 0; x < (int)barW; x += 2)
                {
                    var src = clip.SourceInSec + x / barW * clip.DurationSec;
                    var idx = Math.Clamp((int)(src / total * peaks.Length), 0, peaks.Length - 1);
                    var a = peaks[idx] / norm * 7;
                    pts.Add(new Point(x, 8 - a)); pts.Add(new Point(x + 1, 8 + a));
                }
                poly.Points = pts;
            }
            if (_peaks.TryGetValue(path, out var cachedPeaks)) Draw(cachedPeaks);
            else _ = Task.Run(() => MediaDecoder.AudioPeaks(path, 2048)).ContinueWith(t =>
            {
                _peaks[path] = t.Result;
                Draw(t.Result);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        return lane;
    }

    private bool _decoding;

    private void RenderPreview()
    {
        // While playing, frames decode in the background and the preview shows the last ready one.
        var t = _playheadSec;
        if (!_session.RenderFrame(t, PreviewW, PreviewH, _rgba, decode: !_playing) && !_decoding && _session.ActiveMediaAt(t) is { } active)
        {
            _decoding = true;
            var path = active.Clip.SourcePath!;
            _ = Task.Run(() =>
            {
                for (var k = 0; k < 6; k++) MediaDecoder.DecodeFrame(path, active.SourceSec + k / 30.0, PreviewW, PreviewH);
            }).ContinueWith(_ => { _decoding = false; }, TaskScheduler.FromCurrentSynchronizationContext());
            return;
        }
        using (var fb = _bitmap.Lock())
        {
            Marshal.Copy(_rgba, 0, fb.Address, _rgba.Length);
        }
        PreviewImage.InvalidateVisual();
        Canvas.SetLeft(Playhead, _playheadSec * PxPerSec);
        TxtTimecode.Text = $"{TimeSpan.FromSeconds(_playheadSec):mm\\:ss\\.ff} / {TimeSpan.FromSeconds(_session.DurationSeconds):mm\\:ss\\.ff}";
    }
}
