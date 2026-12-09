using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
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
            _playheadSec += 0.033;
            if (_playheadSec >= _session.DurationSeconds) _playheadSec = 0.0;
            TimelineScrub.Value = _playheadSec;
            RenderPreview();
        };
        _timer.Start();

        BtnPlayPause.Click += (_, _) =>
        {
            _playing = !_playing;
            BtnPlayPause.Content = _playing ? "⏸ Pause" : "▶ Play";
        };
        BtnRewind.Click += (_, _) => { _playheadSec = 0; TimelineScrub.Value = 0; RenderPreview(); };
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
        BtnMuteAudio.IsCheckedChanged += (_, _) => _session.SetAudioMuted(BtnMuteAudio.IsChecked == true);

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
                RenderPreview();
            }
        };

        BtnExportJson.Click += (_, _) =>
        {
            var json = _session.ExportJson();
            TxtStatus.Text = $"Exported composition ({json.Length} bytes JSON)";
        };

        Closed += (_, _) => { _timer.Stop(); _session.Dispose(); };

        OnGradeChanged();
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

    private void RebuildTimelineUi()
    {
        TimelineRows.Children.Clear();
        TimelineScrub.Maximum = _session.DurationSeconds;
        var lanes = new (string Label, TrackKind Kind, string Color)[]
        {
            ("V1 · Video", TrackKind.Video, "#FFC94A"),
            ("V2 · Motion/FX", TrackKind.Effect, "#A855F7"),
            ("T1 · Text", TrackKind.Text, "#5AC8D8"),
            ("A1 · Audio", TrackKind.Audio, "#34D399"),
        };

        foreach (var lane in lanes)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*"), Height = 40 };
            row.Children.Add(new Border
            {
                Background = SolidColorBrush.Parse("#14141D"),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 0),
                Child = new TextBlock { Text = lane.Label, FontSize = 12, Foreground = SolidColorBrush.Parse("#D0D0DF"), VerticalAlignment = VerticalAlignment.Center }
            });

            var trackPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(8, 0, 0, 0) };
            foreach (var clip in _session.Clips.Where(c => c.TrackKind == lane.Kind))
            {
                var width = Math.Max(90, clip.DurationSec * 72);
                trackPanel.Children.Add(new Border
                {
                    Width = width,
                    Height = 36,
                    CornerRadius = new CornerRadius(6),
                    Background = SolidColorBrush.Parse("#1E1E2C"),
                    BorderBrush = SolidColorBrush.Parse(lane.Color),
                    BorderThickness = new Thickness(1.5),
                    Padding = new Thickness(8, 0),
                    Child = new TextBlock
                    {
                        Text = $"{clip.Name} ({clip.DurationSec:0.0}s)",
                        FontSize = 11.5,
                        Foreground = SolidColorBrush.Parse("#F0F0F5"),
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    }
                });
            }
            Grid.SetColumn(trackPanel, 1);
            row.Children.Add(trackPanel);
            TimelineRows.Children.Add(row);
        }
    }

    private void RenderPreview()
    {
        _session.RenderFrame(_playheadSec, PreviewW, PreviewH, _rgba);
        using (var fb = _bitmap.Lock())
        {
            Marshal.Copy(_rgba, 0, fb.Address, _rgba.Length);
        }
        PreviewImage.InvalidateVisual();
        TxtTimecode.Text = $"{TimeSpan.FromSeconds(_playheadSec):mm\\:ss\\.ff} / {TimeSpan.FromSeconds(_session.DurationSeconds):mm\\:ss\\.ff}";
    }
}
