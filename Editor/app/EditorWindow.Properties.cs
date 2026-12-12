using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HIMAGINE.Shared;

namespace HIMAGINE.Editor;

/// <summary>The Properties panel: everything about the selected item, or the composition's colour when nothing is.</summary>
public sealed partial class EditorWindow
{
    private static readonly float[] Speeds = { 0.25f, 0.5f, 0.75f, 1f, 1.5f, 2f, 3f, 4f };
    private static readonly uint[] TextColors = { 0xFFFFFFFF, 0xFF38BDF8, 0xFFFF5252, 0xFF40C4FF, 0xFF69F0AE, 0xFFE040FB, 0xFF000000 };

    private readonly StackPanel _properties = new() { Margin = new Thickness(14, 0, 14, 14), Spacing = 6 };
    private readonly TextBlock _propertiesTitle = Ui.Label("Properties", bold: true);
    /// <summary>Text typed but not yet made into an edit.</summary>
    private Action? _pending;

    private void CommitPending()
    {
        var pending = _pending;
        _pending = null;
        pending?.Invoke();
    }

    private void BuildProperties()
    {
        _pending = null;
        _properties.Children.Clear();
        var clip = SelectedClip;
        var layer = SelectedLayer;
        var sound = SelectedAudio;
        var name = clip?.Name ?? sound?.Name ?? (layer is { Kind: LayerKind.TEXT } ? layer.Text.Replace('\n', ' ') : layer?.Name);
        _propertiesTitle.Text = name is null ? "Properties: Composition" : $"Properties: {name}";
        _propertiesTitle.MaxWidth = 270;
        if (clip is not null) { TransformSection(clip.Id); EffectsSection(clip.Id, clip.Fx, _timeline.Clips[0].Id != clip.Id); SpeedSection(clip); AudioSection(clip.Id, clip.Volume, clip.Muted); }
        else if (layer is not null)
        {
            if (layer.Kind == LayerKind.TEXT) TextSection(layer);
            TransformSection(layer.Id);
            EffectsSection(layer.Id, layer.Fx, _timeline.Layers.Any(o => o.Id != layer.Id && Math.Abs(o.StartMs + o.DurationMs - layer.StartMs) <= 100));
            TimingSection(layer.Id, layer.StartMs, layer.DurationMs,
                layer.Kind == LayerKind.VIDEO ? layer.SourceDurationMs - layer.SourceInMs : long.MaxValue);
            if (layer.Kind == LayerKind.VIDEO) AudioSection(layer.Id, layer.Volume, layer.Muted);
        }
        else if (sound is not null)
        {
            TimingSection(sound.Id, sound.StartMs, sound.DurationMs, sound.SourceDurationMs - sound.SourceInMs);
            AudioSection(sound.Id, sound.Volume, sound.Muted);
        }
        else GradeSection();
    }

    private void Heading(string text, string? link = null, Action? click = null)
    {
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 2) };
        if (link is not null)
        {
            var b = new Button { Content = link, FontSize = 12, Foreground = Ui.Hot, Background = Brushes.Transparent, Padding = default, MinHeight = 0 };
            b.Click += (_, _) => click!();
            DockPanel.SetDock(b, Dock.Right);
            row.Children.Add(b);
        }
        row.Children.Add(Ui.Label(text, 12, Ui.Bright, bold: true));
        _properties.Children.Add(row);
    }

    private void Field(string name, params Control[] values)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*"), MinHeight = 20 };
        row.Children.Add(Ui.Label(name));
        var stack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        foreach (var v in values) stack.Children.Add(v);
        Grid.SetColumn(stack, 1);
        row.Children.Add(stack);
        _properties.Children.Add(row);
    }

    /// <summary>The selected item's placement as it is at the playhead.</summary>
    private Xform? PlacementOf(long id)
    {
        if (_timeline.Layers.FirstOrDefault(l => l.Id == id) is { } layer) return layer.Transform;
        if (_timeline.Clips.FirstOrDefault(c => c.Id == id) is not { } clip) return null;
        return clip.TransformAt(Math.Clamp(_position - _timeline.StartOf(id), 0, clip.DurationMs));
    }

    /// <summary>A change of placement. On a clip with size keyframes, a new size becomes a keyframe at the playhead.</summary>
    private void ApplyTransform(long id, Xform next)
    {
        if (_timeline.Clips.FirstOrDefault(c => c.Id == id) is not { Keys.Count: > 0 } clip)
        {
            Edit(Edits.SetTransform(_timeline, id, next), id);
            return;
        }
        var offset = Math.Clamp(_position - _timeline.StartOf(id), 0, clip.DurationMs);
        var changed = _timeline;
        if (Math.Abs(next.Scale - clip.TransformAt(offset).Scale) > 1e-4f) changed = Edits.AddScaleKey(changed, id, offset, next.Scale);
        Edit(Edits.SetTransform(changed, id, next with { Scale = clip.Transform.Scale }), id);
    }

    private void TransformSection(long id)
    {
        if (PlacementOf(id) is not { } now) return;
        var (cw, ch) = Compositor.CanvasSize(_portrait);
        Heading("Layer Transform", "Reset", () => Edit(Edits.SetTransform(_timeline, id, new Xform()), id));
        ScrubValue Value(double value, double min, double max, double step, string suffix, Func<Xform, double, Xform> write,
            bool move = false, bool turn = false, bool resize = false)
        {
            var scrub = new ScrubValue(value, min, max, step, suffix);
            Xform Next(double v, bool dragged)
            {
                var t = write(PlacementOf(id)!, v);
                // Only dragging snaps: a typed number is meant exactly.
                return dragged && (move || turn || resize) ? _stage.Snapped(id, t, move, turn, resize) : t;
            }
            scrub.Preview = v => { _preview = (id, Next(v, true)); Draw(); };
            scrub.Commit = (v, dragged) =>
            {
                var t = Next(v, dragged);
                _stage.ClearGuides();
                ApplyTransform(id, t);
            };
            return scrub;
        }
        Field("Position",
            Value(cw * (0.5 + now.X), -cw, cw * 2, 2, "", (t, v) => t with { X = (float)(v / cw - 0.5) }, move: true),
            Value(ch * (0.5 + now.Y), -ch, ch * 2, 2, "", (t, v) => t with { Y = (float)(v / ch - 0.5) }, move: true));
        Field("Scale", Value(now.Scale * 100, 5, 800, 0.5, "%", (t, v) => t with { Scale = (float)(v / 100) }, resize: true));
        Field("Rotation", Value(now.Rotation, -360, 360, 0.5, "°", (t, v) => t with { Rotation = (float)v }, turn: true));
        Field("Opacity", Value(now.Opacity * 100, 0, 100, 0.5, "%", (t, v) => t with { Opacity = (float)(v / 100) }));
        if (SelectedClip is { } clip)
        {
            var keys = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            keys.Children.Add(Ui.Pill("◆ Add size keyframe", AddKeyframe));
            if (clip.Keys is { Count: > 0 }) keys.Children.Add(Ui.Pill($"Remove all ({clip.Keys.Count})", ClearKeyframes));
            _properties.Children.Add(keys);
        }
    }

    private void AddKeyframe()
    {
        if (SelectedClip is not { } clip) { Say("Select a main video clip first"); return; }
        var offset = _position - _timeline.StartOf(clip.Id);
        if (offset < 0 || offset > clip.DurationMs) { Say("Move the playhead inside the clip"); return; }
        Edit(Edits.AddScaleKey(_timeline, clip.Id, offset, clip.TransformAt(offset).Scale), clip.Id);
    }

    private void ClearKeyframes()
    {
        if (SelectedClip is not { Keys.Count: > 0 } clip) return;
        Edit(_timeline with { Clips = _timeline.Clips.Select(c => c.Id == clip.Id ? c with { Keys = null } : c).ToList() }, clip.Id);
    }

    /// <summary>In HLIB.Imaging.Transition's order.</summary>
    private static readonly string[] EffectNames = { "None", "Fade", "Slide", "Blur", "Zoom", "Blackhole", "Slicer" };

    /// <summary>The menu behind a transition button on the timeline: the transition into the item after the cut.</summary>
    private void ShowTransitions(long id)
    {
        var current = _timeline.Clips.FirstOrDefault(c => c.Id == id)?.Fx ?? _timeline.Layers.FirstOrDefault(l => l.Id == id)?.Fx;
        var fx = current is { Length: 3 } ? current : new[] { 0, 0, 0 };
        var menu = new MenuFlyout();
        for (var i = 0; i < EffectNames.Length; i++)
        {
            var effect = i;
            var item = new MenuItem { Header = EffectNames[i] + (fx[0] == i ? "  ●" : ""), Icon = i == 0 ? null : new TransitionIcon(i) };
            item.Click += (_, _) => Edit(Edits.SetEffects(_timeline, id, new[] { effect, fx[1], fx[2] }), id);
            menu.Items.Add(item);
        }
        menu.ShowAt(_lanes, true);
    }

    private void EffectsSection(long id, int[]? current, bool follows)
    {
        var fx = current is { Length: 3 } ? current : new[] { 0, 0, 0 };
        Heading("Effects");
        void Choice(string label, int slot)
        {
            var box = new ComboBox { ItemsSource = EffectNames, SelectedIndex = Math.Clamp(fx[slot], 0, 5), FontSize = 12, MinWidth = 120 };
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedIndex < 0 || box.SelectedIndex == fx[slot]) return;
                var next = (int[])fx.Clone();
                next[slot] = box.SelectedIndex;
                Edit(Edits.SetEffects(_timeline, id, next), id);
            };
            Field(label, box);
        }
        if (follows) Choice("Transition", 0);
        Choice("In", 1);
        Choice("Out", 2);
    }

    private void SpeedSection(VideoClip clip)
    {
        Heading("Speed");
        var speed = new ComboBox
        {
            ItemsSource = Speeds.Select(TimelineView.SpeedLabel).ToList(), SelectedIndex = Array.IndexOf(Speeds, clip.Speed),
            FontSize = 12, MinWidth = 90,
        };
        speed.SelectionChanged += (_, _) =>
        {
            if (speed.SelectedIndex >= 0 && Speeds[speed.SelectedIndex] != clip.Speed)
                Edit(Edits.SetSpeed(_timeline, clip.Id, Speeds[speed.SelectedIndex], clip.Smooth), clip.Id);
        };
        Field("Playback", speed);
        var smooth = new CheckBox { Content = "Smooth slow motion", FontSize = 12, IsChecked = clip.Smooth, IsEnabled = clip.Speed < 1 };
        smooth.IsCheckedChanged += (_, _) => Edit(Edits.SetSpeed(_timeline, clip.Id, clip.Speed, smooth.IsChecked == true), clip.Id);
        _properties.Children.Add(smooth);
    }

    private void AudioSection(long id, float volume, bool muted)
    {
        Heading("Audio");
        var level = new ScrubValue(volume * 100, 0, 100, 0.5, "%");
        level.Commit = (v, _) => Edit(Edits.SetVolume(_timeline, id, (float)(v / 100)), id);
        Field("Volume", level);
        var mute = new CheckBox { Content = "Mute", FontSize = 12, IsChecked = muted };
        mute.IsCheckedChanged += (_, _) => Edit(Edits.ToggleMute(_timeline, id), id);
        _properties.Children.Add(mute);
    }

    private void TimingSection(long id, long startMs, long durationMs, long maxMs)
    {
        Heading("Timing");
        var total = Math.Max(0, _timeline.TotalMs - 100) / 1000.0;
        var start = new ScrubValue(startMs / 1000.0, 0, Math.Max(total, startMs / 1000.0), 0.02, " s");
        start.Commit = (v, _) => Edit(Edits.Retime(_timeline, id, (long)(v * 1000), durationMs), id);
        Field("Start", start);
        var length = new ScrubValue(durationMs / 1000.0, 0.2, Math.Min(maxMs, 36_000_000) / 1000.0, 0.02, " s");
        length.Commit = (v, _) => Edit(Edits.Retime(_timeline, id, startMs, (long)(v * 1000)), id);
        Field("Duration", length);
    }

    private void TextSection(Layer layer)
    {
        Heading("Text");
        var input = new TextBox { Text = layer.Text, AcceptsReturn = true, MinHeight = 48, FontSize = 12 };
        Timeline With(Func<Layer, Layer> change) =>
            _timeline with { Layers = _timeline.Layers.Select(l => l.Id == layer.Id ? change(l) : l).ToList() };
        void CommitText()
        {
            var text = (input.Text ?? "").Trim();
            var current = _timeline.Layers.FirstOrDefault(l => l.Id == layer.Id);
            _pending = null;
            if (current is not null && text.Length > 0 && text != current.Text) Edit(With(l => l with { Text = text }), _selected);
        }
        input.TextChanged += (_, _) =>
        {
            var text = (input.Text ?? "").Trim();
            if (text.Length == 0 || text == layer.Text) return;
            _pending = CommitText;
            _renderer.Show(new PreviewRenderer.Request(With(l => l with { Text = text }), _position, _portrait, null));
        };
        input.LostFocus += (_, _) => { if (_pending is not null) CommitPending(); };
        _properties.Children.Add(input);
        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var c in TextColors)
        {
            var argb = unchecked((int)c);
            var on = argb == layer.Color;
            var b = new Button
            {
                Width = 22, Height = 22, MinHeight = 0, Padding = default, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(c),
                BorderBrush = on ? Ui.Accent : Ui.Line, BorderThickness = new Thickness(on ? 3 : 1),
            };
            b.Click += (_, _) => { CommitPending(); Edit(With(l => l with { Color = argb }), layer.Id); };
            swatches.Children.Add(b);
        }
        _properties.Children.Add(swatches);
    }

    private void GradeSection()
    {
        var grade = _timeline.Grade ?? new Grade();
        void Set(Grade next) => Edit(_timeline with { Grade = next.IsNeutral ? null : next }, null);
        Heading("Colour", "Reset", () => Set(new Grade()));
        void Value(string name, double value, double min, double max, Func<Grade, float, Grade> write)
        {
            var scrub = new ScrubValue(Math.Round(value * 100), min, max, 0.5);
            scrub.Preview = v => _renderer.Show(new PreviewRenderer.Request(
                _timeline with { Grade = write(grade, (float)v / 100) }, _position, _portrait, null));
            scrub.Commit = (v, _) => Set(write(grade, (float)v / 100));
            Field(name, scrub);
        }
        Value("Exposure", grade.Exposure, -100, 100, (g, v) => g with { Exposure = v });
        Value("Contrast", grade.Contrast, 50, 150, (g, v) => g with { Contrast = v });
        Value("Saturation", grade.Saturation, 0, 200, (g, v) => g with { Saturation = v });
        Value("Temperature", grade.Temperature, -100, 100, (g, v) => g with { Temperature = v });
        Value("Vignette", grade.Vignette, 0, 100, (g, v) => g with { Vignette = v });
        var hint = Ui.Label("Select a layer in the timeline or the viewer to see its properties.", 11, Ui.Muted);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(0, 12, 0, 0);
        _properties.Children.Add(hint);
    }
}
