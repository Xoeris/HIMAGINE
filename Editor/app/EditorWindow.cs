using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using HIMAGINE.Shared;

namespace HIMAGINE.Editor;

public sealed partial class EditorWindow : Window
{
    private readonly Library _library = new();
    private readonly string _id;
    private string _name;
    private bool _saved;
    private bool _portrait;
    private Timeline _timeline = Timeline.Empty;
    private long? _selected;
    private readonly Stack<Timeline> _undo = new();
    private readonly Stack<Timeline> _redo = new();

    private long _position;
    private bool _playing;
    private long _playFrom;
    private readonly Stopwatch _clock = new();
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly DispatcherTimer _autosave = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private bool _dirty;
    private (long Id, Xform Transform)? _preview;

    private readonly AudioPlayer _audio = new();
    private readonly VoiceRecorder _recorder = new();
    private long _recordingFrom;
    private readonly PreviewRenderer _renderer = new();
    private CancellationTokenSource? _export;

    public EditorWindow()
    {
        Width = 1440;
        Height = 900;
        MinWidth = 1000;
        MinHeight = 640;
        Background = Ui.Bg;
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://HIMAGINE/Assets/app-icon.png")));

        _id = Program.ProjectId ?? Library.NewId();
        var existing = _library.Load(_id);
        _name = existing?.Name ?? "Draft " + DateTime.Now.ToString("d MMM HH:mm");
        _saved = existing?.Saved ?? false;
        _portrait = existing?.Portrait ?? Program.Portrait ?? false;
        _timeline = existing?.Timeline ?? Timeline.Empty;

        BuildLayout();

        _stage.Selected += Select;
        _stage.Previewing += (id, t) => { _preview = (id, t); Draw(); };
        _stage.Committed += (id, t) => { _preview = null; ApplyTransform(id, t); };
        _lanes.EyeClicked += id => Edit(Edits.ToggleHidden(_timeline, id), _selected);
        _lanes.SpeakerClicked += ToggleRowMute;
        _lanes.Selected += Select;
        _lanes.TransitionClicked += ShowTransitions;
        _lanes.Seeked += ms => { Pause(); Seek(ms); };
        _lanes.Retimed += (id, start, length, sourceIn) => Edit(Edits.Retime(_timeline, id, start, length, sourceIn), id);
        // While an end is dragged, the viewer shows the frame at that end.
        _lanes.Trimming += (id, start, length, sourceIn, show) =>
        {
            Pause();
            _renderer.Show(new PreviewRenderer.Request(Edits.Retime(_timeline, id, start, length, sourceIn), show, _portrait, null));
        };
        _renderer.Rendered += (pixels, w, h) => Dispatcher.UIThread.Post(() => _stage.SetFrame(pixels, w, h));
        _tick.Tick += (_, _) => Tick();
        _autosave.Tick += (_, _) => { _autosave.Stop(); SaveNow(); };
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);

        Opened += async (_, _) =>
        {
            if (!Media.IsAvailable) Say("ffmpeg and ffprobe are needed on PATH");
            if (Program.ImportPaths.Count > 0) AddVideos(Program.ImportPaths);
            else if (Program.IsNew) await PickVideos();
            if (Program.Run is { } script) await script(this);
        };
        Closing += (_, _) =>
        {
            CommitPending();
            StopRecording();
            Pause();
            _export?.Cancel();
            SaveNow();
        };
        Closed += (_, _) => { _audio.Dispose(); _renderer.Dispose(); };

        Refresh();
    }

    // ---- state ------------------------------------------------------------------------------------------------------

    private VideoClip? SelectedClip => _timeline.Clips.FirstOrDefault(c => c.Id == _selected);
    private AudioClip? SelectedAudio => _timeline.Audio.FirstOrDefault(a => a.Id == _selected);
    private Layer? SelectedLayer => _timeline.Layers.FirstOrDefault(l => l.Id == _selected);

    private void Refresh()
    {
        Title = $"HIMAGINE — {_name}";
        _title.Text = $"Composition {_name}";
        _timelineTitle.Text = _name;
        var (cw, ch) = Compositor.CanvasSize(_portrait);
        _sizeLabel.Text = $"{cw} × {ch}";
        _position = Math.Clamp(_position, 0, _timeline.TotalMs);
        _stage.Timeline = _timeline;
        _stage.Portrait = _portrait;
        _stage.Position = _position;
        _stage.SelectedId = _selected;
        _lanes.Timeline = _timeline;
        _lanes.SelectedId = _selected;
        _lanes.SetPosition(_position);
        ShowTime();
        BuildSources();
        BuildProperties();
        _stage.InvalidateVisual();
        UpdateZoomLabel();
        Draw();
    }

    private void Draw() => _renderer.Show(new PreviewRenderer.Request(_timeline, _position, _portrait, _preview));

    private void Select(long? id)
    {
        if (id == _selected) return;
        CommitPending();
        _selected = id;
        _stage.SelectedId = id;
        _lanes.SelectedId = id;
        _stage.InvalidateVisual();
        _lanes.InvalidateVisual();
        BuildSources();
        BuildProperties();
    }

    /// <summary>Every change to the timeline goes through here, so it can be undone and is saved.</summary>
    private void Edit(Timeline next, long? select)
    {
        Pause();
        _undo.Push(_timeline);
        _redo.Clear();
        _timeline = next;
        _selected = select;
        Changed();
    }

    private void Changed()
    {
        _preview = null;
        _dirty = true;
        _autosave.Stop();
        _autosave.Start();
        Refresh();
    }

    private void Undo() => Step(_undo, _redo);
    private void Redo() => Step(_redo, _undo);

    private void Step(Stack<Timeline> from, Stack<Timeline> to)
    {
        if (from.Count == 0 || _recorder.IsRecording) return;
        Pause();
        to.Push(_timeline);
        _timeline = from.Pop();
        if (SelectedClip is null && SelectedAudio is null && SelectedLayer is null) _selected = null;
        Changed();
    }

    /// <summary>Writes the draft or project. An untouched empty draft leaves nothing behind.</summary>
    private void SaveNow()
    {
        if (!_dirty) return;
        _dirty = false;
        try
        {
            if (_timeline.IsEmpty && !_saved) { _library.Delete(_id); return; }
            _library.Save(_id, Project.From(_name, _saved, _portrait, _timeline));
            if (_timeline.Clips.Count > 0) Exporter.SaveThumbnail(_timeline, _portrait, _library.Thumbnail(_id));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _dirty = true;
            Say("Couldn't save: " + e.Message);
        }
    }

    private async void Say(string text)
    {
        _message.Text = text;
        await Task.Delay(3000);
        if (_message.Text == text) _message.Text = "";
    }

    private string NoSnapFile => Path.Combine(_library.Root, "..", "no-snap");

    private void SetSnapping(bool on)
    {
        _stage.Snapping = on;
        Light(_snapButton, on);
        Directory.CreateDirectory(_library.Root);
        if (on) File.Delete(NoSnapFile); else File.WriteAllText(NoSnapFile, "");
        Say(on ? "Snapping on" : "Snapping off");
    }

    private static void OpenHome()
    {
        var home = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "HIMAGINEHub.exe" : "HIMAGINEHub");
        if (File.Exists(home)) Process.Start(new ProcessStartInfo(home) { UseShellExecute = false });
    }

    // ---- playback ---------------------------------------------------------------------------------------------------

    private void TogglePlay()
    {
        if (_recorder.IsRecording) { StopRecording(); return; }
        if (_playing) { Pause(); return; }
        if (_timeline.Clips.Count == 0) { Say("Add a video first"); return; }
        if (_position >= _timeline.TotalMs - 50) Seek(0);
        Play(withSound: true);
    }

    private void Play(bool withSound)
    {
        _playing = true;
        _playIcon.Icon = "pause";
        _playFrom = _position;
        if (withSound) _audio.Play(_timeline, _position);
        _clock.Restart();
        _tick.Start();
    }

    private void Pause()
    {
        if (!_playing) return;
        _playing = false;
        _playIcon.Icon = "play";
        _tick.Stop();
        _audio.Stop();
    }

    private void Tick()
    {
        var at = _playFrom + _clock.ElapsedMilliseconds;
        var end = at >= _timeline.TotalMs;
        Seek(Math.Min(at, _timeline.TotalMs));
        if (!end) return;
        if (_loop.IsChecked == true && !_recorder.IsRecording)
        {
            Pause();
            Seek(0);
            Play(withSound: true);
            return;
        }
        if (_recorder.IsRecording) StopRecording(); else Pause();
    }

    private void Seek(long ms)
    {
        _position = Math.Clamp(ms, 0, _timeline.TotalMs);
        _stage.Position = _position;
        _lanes.SetPosition(_position);
        ShowTime();
        // A keyframed size changes with the playhead.
        if (!_playing && SelectedClip is { Keys.Count: > 0 }) BuildProperties();
        _stage.InvalidateVisual();
        Draw();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Sheet.Current is { } open) { open.Cancel(); e.Handled = true; return; }
        if (e.Key == Key.Escape && _exportPanel is { IsOpen: true }) { _exportPanel.Close(); e.Handled = true; return; }
        if (Sheet.Current is not null || e.Source is TextBox) return;
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (e.Key == Key.Space) TogglePlay();
        else if (ctrl && e.Key == Key.Z && !shift) Undo();
        else if (ctrl && (e.Key == Key.Y || e.Key == Key.Z)) Redo();
        else if (ctrl && e.Key == Key.S) AskSave();
        else if (ctrl && e.Key == Key.M) _ = AskExport();
        else if (ctrl && e.Key == Key.I) _ = PickVideos();
        else if (ctrl && e.Key == Key.T) AddText();
        else if (ctrl && e.Key == Key.D) Duplicate();
        else if (ctrl && e.Key == Key.W) Close();
        else if (ctrl && e.Key == Key.Up) Restack(1);
        else if (ctrl && e.Key == Key.Down) Restack(-1);
        else if (ctrl) return;
        else if (e.Key == Key.Delete && _selected is not null) Delete();
        else if (e.Key == Key.S) Split();
        else if (e.Key == Key.V) SetTool(StageView.ToolKind.Select);
        else if (e.Key == Key.H) SetTool(StageView.ToolKind.Hand);
        else if (e.Key == Key.Z) SetTool(StageView.ToolKind.Zoom);
        else if (e.Key == Key.W) SetTool(StageView.ToolKind.Rotate);
        else if (e.Key == Key.Left) { Pause(); Seek(_position - (shift ? 1000 : 33)); }
        else if (e.Key == Key.Right) { Pause(); Seek(_position + (shift ? 1000 : 33)); }
        else if (e.Key == Key.Home) { Pause(); Seek(0); }
        else if (e.Key == Key.End) { Pause(); Seek(_timeline.TotalMs); }
        else return;
        e.Handled = true;
    }

    // ---- importing --------------------------------------------------------------------------------------------------

    private async Task<IReadOnlyList<string>> Pick(string title, bool many, params string[] patterns)
    {
        Pause();
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = many,
            FileTypeFilter = new[] { new FilePickerFileType(title) { Patterns = patterns.SelectMany(p => new[] { p, p.ToUpperInvariant() }).ToArray() } },
        });
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }

    private static readonly string[] VideoTypes = { "*.mp4", "*.mov", "*.mkv", "*.webm", "*.avi", "*.m4v" };
    private static readonly string[] AudioTypes = { "*.mp3", "*.wav", "*.m4a", "*.aac", "*.flac", "*.ogg", "*.opus" };
    private static readonly string[] ImageTypes = { "*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp" };

    private async Task PickVideos() => AddVideos(await Pick("Add video", true, VideoTypes));
    private async Task PickMusic() => AddMusic(await Pick("Add audio", true, AudioTypes.Concat(VideoTypes).ToArray()));
    private async Task PickOverlay()
    {
        if (_timeline.Clips.Count == 0) { Say("Add a video first"); return; }
        foreach (var path in await Pick("Add overlay", false, ImageTypes.Concat(VideoTypes).ToArray())) AddOverlay(path);
    }

    internal void AddVideos(IEnumerable<string> paths)
    {
        var next = _timeline;
        long? last = null;
        foreach (var path in paths)
        {
            var info = Media.Probe(Path.GetFullPath(path));
            if (info is not { HasVideo: true, IsStill: false, DurationMs: > 0 }) { Say($"Couldn't read {Path.GetFileName(path)}"); continue; }
            // The first video sets the canvas upright or wide.
            if (next.Clips.Count == 0 && Program.Portrait is null) _portrait = info.Height > info.Width;
            last = next.MaxId + 1;
            next = next with { Clips = next.Clips.Append(new VideoClip(last.Value, info.Path, Path.GetFileName(path), 0, info.DurationMs, info.DurationMs)).ToList() };
        }
        if (last is not null) Edit(next, null);
    }

    internal void AddMusic(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            var info = Media.Probe(Path.GetFullPath(path));
            if (info is not { HasAudio: true, DurationMs: > 0 }) { Say($"No sound in {Path.GetFileName(path)}"); continue; }
            var id = _timeline.MaxId + 1;
            var (start, length) = Room(info.DurationMs);
            Edit(_timeline with { Audio = _timeline.Audio.Append(new AudioClip(id, info.Path, Path.GetFileName(path), start, 0, length, info.DurationMs)).ToList() }, id);
        }
    }

    /// <summary>Where a new item starts and how long it can be: from the playhead, without passing the end of the video.</summary>
    private (long Start, long Length) Room(long wanted)
    {
        var total = _timeline.TotalMs;
        if (total == 0) return (0, wanted);
        var start = Math.Min(_position, Math.Max(0, total - 500));
        return (start, Math.Min(wanted, Math.Max(100, total - start)));
    }

    internal void AddOverlay(string path)
    {
        var info = Media.Probe(Path.GetFullPath(path));
        if (info is not { HasVideo: true }) { Say("Couldn't read that file"); return; }
        var video = !info.IsStill && info.DurationMs > 0;
        var (start, length) = Room(video ? info.DurationMs : 3000);
        var id = _timeline.MaxId + 1;
        var layer = new Layer(id, video ? LayerKind.VIDEO : LayerKind.IMAGE, Path.GetFileName(path), start, length, info.Path,
            SourceDurationMs: video ? info.DurationMs : 0, Transform: new Xform(Scale: 0.5f));
        Edit(_timeline with { Layers = _timeline.Layers.Append(layer).ToList() }, id);
    }

    // ---- editing ----------------------------------------------------------------------------------------------------

    private void Split()
    {
        if (Edits.Split(_timeline, _selected, _position) is var (next, right)) Edit(next, right);
        else Say("Move the playhead inside the clip to split");
    }

    private void Delete()
    {
        if (_selected is { } id) Edit(Edits.Delete(_timeline, id), null);
    }

    private void Duplicate()
    {
        if (_selected is { } id && Edits.Duplicate(_timeline, id) is var (next, copy)) Edit(next, copy);
    }

    private void ToggleHidden()
    {
        if (SelectedLayer is { } layer) Edit(Edits.ToggleHidden(_timeline, layer.Id), layer.Id);
        else Say("Select a layer first");
    }

    private void ToggleMute()
    {
        if (_selected is { } id) Edit(Edits.ToggleMute(_timeline, id), id);
    }

    /// <summary>A speaker switch in the timeline; the main video's covers all of its clips.</summary>
    private void ToggleRowMute(long? id)
    {
        if (id is { } one) { Edit(Edits.ToggleMute(_timeline, one), _selected); return; }
        var mute = _timeline.Clips.Any(c => !c.Muted);
        Edit(_timeline with { Clips = _timeline.Clips.Select(c => c with { Muted = mute }).ToList() }, _selected);
    }

    private void Restack(int step)
    {
        if (SelectedLayer is null) { Say("Select a layer first"); return; }
        if (Edits.Restack(_timeline, _selected!.Value, step) is { } next) Edit(next, _selected);
        else Say(step > 0 ? "Already on top" : "Already at the back");
    }

    private void AddText()
    {
        if (_timeline.Clips.Count == 0) { Say("Add a video first"); return; }
        var (start, length) = Room(3000);
        var id = _timeline.MaxId + 1;
        Edit(_timeline with { Layers = _timeline.Layers.Append(new Layer(id, LayerKind.TEXT, "Text", start, length, Text: "Text", Color: -1)).ToList() }, id);
        // Ready to be typed over.
        Dispatcher.UIThread.Post(() =>
        {
            if (_properties.Children.OfType<TextBox>().FirstOrDefault() is { } box) { box.Focus(); box.SelectAll(); }
        });
    }

    // ---- voiceover --------------------------------------------------------------------------------------------------

    private void ToggleRecording()
    {
        if (_recorder.IsRecording) StopRecording(); else StartRecording();
    }

    private void ShowRecording()
    {
        var on = _recorder.IsRecording;
        _recordButton.Background = on ? Brush.Parse("#C0392B") : Brushes.Transparent;
        ((SvgIcon)_recordButton.Content!).Icon = on ? "stop" : "mic";
        ToolTip.SetTip(_recordButton, on ? "Stop recording" : "Record voiceover");
    }

    private void StartRecording()
    {
        if (_timeline.Clips.Count == 0) { Say("Add a video first"); return; }
        Pause();
        if (_position >= _timeline.TotalMs - 200) Seek(0);
        _recordingFrom = _position;
        _recorder.Start(Path.Combine(_library.Folder(_id), $"voice-{DateTime.Now:HHmmss}.m4a"));
        ShowRecording();
        Say("Recording… press the red button to stop");
        // The video plays without sound, so the microphone does not pick it up.
        Play(withSound: false);
    }

    private void StopRecording()
    {
        if (!_recorder.IsRecording) return;
        var result = _recorder.Stop();
        ShowRecording();
        Pause();
        if (result is not var (path, length)) { Say("Nothing was recorded. Check the microphone."); return; }
        var number = _timeline.Audio.Count(a => a.Voice) + 1;
        var id = _timeline.MaxId + 1;
        Edit(_timeline with { Audio = _timeline.Audio.Append(new AudioClip(id, path, $"Voiceover {number}", _recordingFrom, 0, length, length, Voice: true)).ToList() }, id);
    }

    // ---- saving and exporting ---------------------------------------------------------------------------------------

    private void AskSave()
    {
        CommitPending();
        if (_timeline.IsEmpty) { Say("Add a video first"); return; }
        var input = new TextBox { Text = _name };
        new Sheet(_overlay, "Save project")
            .Content(input)
            .Button("Cancel")
            .Button("Save", () =>
            {
                var name = (input.Text ?? "").Trim();
                if (name.Length > 0) _name = name;
                _saved = true;
                _dirty = true;
                SaveNow();
                Refresh();
                Say("Saved to Projects");
            }, primary: true)
            .Show();
        Dispatcher.UIThread.Post(() => { input.Focus(); input.SelectAll(); });
    }

    private ExportOptions _exportOptions = ExportOptions.Load();
    private ExportPanel? _exportPanel;
    private Button? _resolutionButton;

    private void ShowResolution(bool open)
    {
        if (_resolutionButton is not null)
            _resolutionButton.Content = ExportOptions.ResolutionName(_exportOptions.ResolutionStep).ToUpperInvariant() + (open ? " ▴" : " ▾");
    }

    internal void ToggleExportPanel()
    {
        if (_exportPanel is { IsOpen: true }) { _exportPanel.Close(); return; }
        if (_resolutionButton is null) return;
        Pause();
        _exportPanel = new ExportPanel(_overlay, _exportOptions, _timeline.TotalMs,
            changed: next => { _exportOptions = next; next.Save(); ShowResolution(true); },
            closed: () => ShowResolution(false));
        _exportPanel.Show(_resolutionButton);
        ShowResolution(true);
    }

    private async Task AskExport()
    {
        _exportPanel?.Close();
        CommitPending();
        StopRecording();
        if (_timeline.Clips.Count == 0) { Say("Add a video first"); return; }
        if (_export is not null) return;
        Pause();
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "HIMAGINE");
        Directory.CreateDirectory(folder);
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export video", SuggestedFileName = $"HIMAGINE_{DateTime.Now:yyyyMMdd_HHmmss}.mp4", DefaultExtension = "mp4",
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(folder),
            FileTypeChoices = new[] { new FilePickerFileType("MP4 video") { Patterns = new[] { "*.mp4" } } },
        });
        if (file?.TryGetLocalPath() is { } path) await ExportTo(path);
    }

    internal async Task ExportTo(string path)
    {
        var cancel = _export = new CancellationTokenSource();
        var bar = new XIME.UI.LinearProgressBar { Maximum = 1, IsSeekable = false };
        var percent = Ui.Label("0%", 12, bar.ProgressBrush);
        var sheet = new Sheet(_overlay, "Exporting video") { Cancelable = false }
            .Content(bar).Content(percent)
            .Button("Cancel", cancel.Cancel, closes: false)
            .Show();
        var progress = new Progress<double>(p => { bar.Value = p; percent.Text = $"{p * 100:0}%"; });
        var timeline = _timeline;
        var portrait = _portrait;
        var options = _exportOptions;
        try
        {
            await Task.Run(() => Exporter.ExportAsync(timeline, portrait, path, progress, cancel.Token, options));
            sheet.Close();
            new Sheet(_overlay, "Video saved")
                .Message(path)
                .Button("Open folder", () => Process.Start(new ProcessStartInfo(Path.GetDirectoryName(Path.GetFullPath(path))!) { UseShellExecute = true }))
                .Button("Done", primary: true)
                .Show();
        }
        catch (OperationCanceledException)
        {
            sheet.Close();
            Say("Export cancelled");
        }
        catch (Exception e)
        {
            sheet.Close();
            Console.Error.WriteLine(e);
            new Sheet(_overlay, "Export failed").Message(e.Message).Button("OK", primary: true).Show();
        }
        finally { _export = null; }
    }

    /// <summary>Saves what the window shows, for the development aid --snapshot.</summary>
    internal void Snapshot(string path)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height));
        bitmap.Render(_overlay);
#pragma warning disable CS0618 // the replacement needs encoder options we do not care about
        bitmap.Save(path);
#pragma warning restore CS0618
    }
}
