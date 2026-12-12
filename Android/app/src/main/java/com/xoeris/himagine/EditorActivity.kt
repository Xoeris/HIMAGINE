package com.xoeris.himagine

import android.Manifest
import android.content.ContentValues
import android.content.Intent
import android.content.pm.PackageManager
import android.content.res.ColorStateList
import android.graphics.Bitmap
import android.graphics.Color
import android.graphics.SurfaceTexture
import android.graphics.drawable.GradientDrawable
import android.media.PlaybackParams
import android.media.MediaMetadataRetriever
import android.media.MediaPlayer
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Environment
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.provider.MediaStore
import android.provider.OpenableColumns
import android.text.InputType
import android.util.Log
import android.view.Gravity
import android.view.Surface
import android.view.TextureView
import android.view.View
import android.view.WindowManager
import android.widget.Button
import android.widget.CheckBox
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.ImageButton
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import android.widget.Toast
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AppCompatActivity
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.updatePadding
import androidx.activity.addCallback
import androidx.core.view.doOnPreDraw
import xime.animation.CardMorpher
import androidx.activity.OnBackPressedCallback
import hlib.imaging.Editing
import xime.ui.bar.LinearProgressBar
import xime.ui.menu.FooterMenu
import xime.ui.menu.HeaderMenu
import android.widget.RelativeLayout
import xime.studio.AudioSegment
import xime.studio.MixPlayer
import xime.studio.Placement
import xime.studio.ProjectStore
import xime.studio.TextBitmap
import xime.studio.TimelineExporter
import xime.studio.VideoSegment
import xime.studio.VisualLayer
import xime.studio.VoiceRecorder
import xime.ui.layout.FlowLayout
import xime.ui.layout.FlowRow
import xime.ui.layout.ReflectLayout
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.concurrent.CancellationException
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.math.roundToInt

/**
 * Mobile video editor: a main video track with text, picture and video layers over it and any number of sounds under
 * it, previewed live and exported to MP4. Every change is saved at once; a project is a draft until saved by name.
 * Compositing, export, audio and storage come from XIME.Studio.
 */
class EditorActivity : AppCompatActivity() {

    private lateinit var stage: StageView
    private lateinit var previewFrame: FrameLayout
    private lateinit var emptyState: View
    private lateinit var timeline: TimelineView
    private lateinit var txtTimecode: TextView
    private lateinit var header: HeaderMenu
    private lateinit var btnPlay: ImageButton
    private lateinit var dock: FooterMenu
    private val toolActions = mutableListOf<() -> Unit>()
    private var dockFor: String? = null

    private lateinit var store: ProjectStore
    private lateinit var projectId: String
    private var name = "New project"
    private var saved = false
    private var portrait = false
    private var ratio = 0f

    /** Width / height of the canvas. */
    private fun canvasRatio() = if (ratio > 0f) ratio else if (portrait) 9f / 16f else 16f / 9f

    private var state = Timeline()
    private val undo = ArrayDeque<Timeline>()
    private val redo = ArrayDeque<Timeline>()
    private var nextId = 1L

    private var player: MediaPlayer? = null
    private var playerUri: Uri? = null
    private var surface: Surface? = null
    private var playing = false
    private var playingClipIndex = -1

    private val mixPlayer by lazy { MixPlayer(this) }
    /** The added audio starts together with the first video frame, not while the player is still preparing. */
    private var mixPending = false
    private val recorder = VoiceRecorder()
    private var recordingFile: File? = null
    private var recordingStartMs = 0L
    private var exportCancel: AtomicBoolean? = null

    private val main = Handler(Looper.getMainLooper())
    private val worker = Executors.newSingleThreadExecutor()
    private val gold = Color.parseColor("#38BDF8")
    private val textColors = intArrayOf(-1, 0xFF000000.toInt(), 0xFF38BDF8.toInt(), 0xFFFF5252.toInt(),
        0xFF40C4FF.toInt(), 0xFF69F0AE.toInt(), 0xFFFF80AB.toInt(), 0xFFB388FF.toInt(), 0xFFFF9100.toInt())

    private val pickVideos = registerForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
        if (uris.isNullOrEmpty()) return@registerForActivityResult
        uris.forEach(::keepAccess)
        importVideos(uris)
    }

    private var replacingId: Long? = null
    private val pickReplacement = registerForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) replaceClip(uri)
    }

    private val pickMusic = registerForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri == null) return@registerForActivityResult
        keepAccess(uri)
        importMusic(uri)
    }

    private val pickOverlay = registerForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri == null) return@registerForActivityResult
        keepAccess(uri)
        importOverlay(uri)
    }

    private val askMicrophone = registerForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted) startVoiceover() else toast("Allow the microphone to record a voiceover")
    }

    /** Lets the project open the file again after the app restarts. */
    private fun keepAccess(uri: Uri) {
        runCatching { contentResolver.takePersistableUriPermission(uri, Intent.FLAG_GRANT_READ_URI_PERMISSION) }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        CardMorpher.prepareEnter(this)
        WindowCompat.setDecorFitsSystemWindows(window, false)
        setContentView(R.layout.activity_editor)
        // Grows out of the card that was tapped on Home, and shrinks back into it.
        findViewById<View>(R.id.editorRoot).let { it.doOnPreDraw { _ -> CardMorpher.startEnter(this, it) } }
        onBackPressedDispatcher.addCallback(this) { close() }

        stage = findViewById(R.id.stage)
        previewFrame = findViewById(R.id.previewFrame)
        emptyState = findViewById(R.id.emptyState)
        timeline = findViewById(R.id.timelineView)
        txtTimecode = findViewById(R.id.txtTimecode)
        header = findViewById(R.id.headerAction)
        setUpHeader()
        btnPlay = findViewById(R.id.btnPlay)
        dock = findViewById(R.id.toolDock)
        dock.setOnItemSelectedListener { item ->
            toolActions.getOrNull(item.itemId - 1)?.invoke()
            false
        }

        val root = findViewById<View>(R.id.editorRoot)
        ViewCompat.setOnApplyWindowInsetsListener(root) { v, insets ->
            val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars())
            // The header covers the status bar and the footer the navigation bar themselves.
            v.updatePadding(left = bars.left, right = bars.right)
            insets
        }

        findViewById<View>(R.id.btnSave).setOnClickListener { saveAsProject() }
        findViewById<View>(R.id.btnExport).setOnClickListener { exportPanel?.dismiss(); export() }
        onBackPressedDispatcher.addCallback(this, object : OnBackPressedCallback(true) {
            override fun handleOnBackPressed() {
                val open = exportPanel?.takeIf { it.isOpen }
                if (open != null) { open.dismiss(); return }
                isEnabled = false
                onBackPressedDispatcher.onBackPressed()
                isEnabled = true
            }
        })
        exportSettings = ExportSettings(this)
        val resolution = findViewById<TextView>(R.id.btnResolution)
        fun showResolution(open: Boolean) { resolution.text = exportSettings.label + if (open) " ▴" else " ▾" }
        showResolution(false)
        resolution.setOnClickListener {
            exportPanel?.takeIf { it.isOpen }?.let { it.dismiss(); return@setOnClickListener }
            pause()
            exportPanel = ExportPanel(this, exportSettings, state.totalMs,
                onChange = { showResolution(true) }, onClose = { showResolution(false) })
                .also { it.show(findViewById(R.id.headerAction)) }
        }
        findViewById<View>(R.id.btnFullscreen).setOnClickListener { toast("Fullscreen preview is coming soon") }
        val magnet = findViewById<ImageButton>(R.id.btnSnap)
        val prefs = getSharedPreferences("editor", MODE_PRIVATE)
        fun showMagnet() {
            magnet.imageTintList = ColorStateList.valueOf(if (stage.snapping) gold else 0x80FFFFFF.toInt())
            magnet.contentDescription = if (stage.snapping) "Snapping on" else "Snapping off"
        }
        stage.snapping = prefs.getBoolean("snapping", true)
        showMagnet()
        magnet.setOnClickListener {
            stage.snapping = !stage.snapping
            prefs.edit().putBoolean("snapping", stage.snapping).apply()
            showMagnet()
            toast(if (stage.snapping) "Snapping on" else "Snapping off")
        }
        findViewById<View>(R.id.btnUndo).setOnClickListener { undoRedo(undo, redo) }
        findViewById<View>(R.id.btnRedo).setOnClickListener { undoRedo(redo, undo) }
        emptyState.setOnClickListener { pickVideos.launch(arrayOf("video/*")) }
        btnPlay.setOnClickListener {
            if (recorder.isRecording) stopVoiceover() else if (playing) pause() else play()
        }
        previewFrame.addOnLayoutChangeListener { _, _, _, _, _, _, _, _, _ -> fitStage() }

        stage.mainSurface.surfaceTextureListener = object : TextureView.SurfaceTextureListener {
            override fun onSurfaceTextureAvailable(st: SurfaceTexture, w: Int, h: Int) {
                surface = Surface(st); player?.setSurface(surface)
                if (!playing) showFrameAt(timeline.positionMs)
            }
            override fun onSurfaceTextureSizeChanged(st: SurfaceTexture, w: Int, h: Int) = Unit
            override fun onSurfaceTextureDestroyed(st: SurfaceTexture): Boolean { surface?.release(); surface = null; return true }
            override fun onSurfaceTextureUpdated(st: SurfaceTexture) = stage.onMainFrame()
        }
        stage.onSelect = { id -> timeline.selectedId = id }
        stage.onTransform = { id, t -> setTransform(id, t) }

        timeline.onScrub = { ms -> if (playing) pause(); showFrameAt(ms); updateTimecode(ms) }
        timeline.onAddClip = { pickVideos.launch(arrayOf("video/*")) }
        timeline.onAddAudio = { addMusic() }
        timeline.onAddText = { addText() }
        timeline.onAddTransition = { transitionDialog(it) }
        timeline.onSelectionChanged = { id -> stage.selectedId = id; buildDock() }
        timeline.onItemChanged = { id, start, length, sourceIn ->
            edit(state.copy(
                clips = state.clips.map { if (it.id == id) it.copy(durationMs = length, sourceInMs = sourceIn) else it },
                audio = state.audio.map {
                    if (it.id == id) it.copy(startMs = start, durationMs = length, sourceInMs = sourceIn) else it
                },
                layers = state.layers.map {
                    if (it.id == id) it.copy(startMs = start, durationMs = length, sourceInMs = sourceIn) else it
                },
            ))
        }
        // While an end of a clip is dragged, the preview shows the frame at that end.
        timeline.onTrimming = { clip, sourceMs ->
            if (playing) pause()
            preparePlayer(clip) { p ->
                playerReady = true
                p.seekTo(sourceMs, MediaPlayer.SEEK_CLOSEST)
            }
        }

        store = ProjectStore(File(filesDir, "projects"))
        val existing = savedInstanceState?.getString("project_id") ?: intent.getStringExtra("project_id")
        projectId = existing ?: store.newId()
        val project = existing?.let { store.load(it) }?.let { Project.fromJson(it) }
        if (project != null) {
            open(project)
        } else {
            name = "Draft " + SimpleDateFormat("d MMM HH:mm", Locale.getDefault()).format(Date())
            apply(Timeline())
            if (savedInstanceState == null) pickVideos.launch(arrayOf("video/*"))
        }
        header.setTitle(name)
    }

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        outState.putString("project_id", projectId)
    }

    private fun open(project: Project) {
        name = project.name
        saved = project.saved
        portrait = project.portrait
        ratio = project.ratio
        val t = project.timeline
        // A file that was moved or deleted since the last visit is left out instead of breaking the project.
        fun readable(uri: Uri) = runCatching { contentResolver.openAssetFileDescriptor(uri, "r")!!.close() }.isSuccess
        val loaded = Timeline(
            t.clips.filter { readable(it.uri) },
            t.audio.filter { readable(it.uri) },
            t.layers.filter { it.uri == null || readable(it.uri) },
        )
        if (loaded != t) toast("Some files are missing and were left out")
        nextId = t.maxId + 1
        apply(loaded)
        loaded.clips.map { it.uri }.distinct().forEach(::loadThumbs)
    }

    // ---- saving -----------------------------------------------------------------------------------------------------

    private val saveLater = Runnable { saveNow() }

    private fun saveNow() {
        main.removeCallbacks(saveLater)
        // An untouched new draft leaves nothing behind.
        if (!saved && state.isEmpty) { store.delete(projectId); return }
        runCatching {
            store.save(projectId, Project(name, saved, portrait, state, ratio).toJson())
            val first = state.clips.firstOrNull() ?: return
            val frames = timeline.thumbs[first.uri].orEmpty()
            frames.getOrNull((first.sourceInMs / timeline.thumbStepMs).toInt().coerceAtMost(frames.size - 1))?.let { frame ->
                store.thumbnail(projectId).outputStream().use { frame.compress(Bitmap.CompressFormat.JPEG, 85, it) }
            }
        }.onFailure { Log.e("HIMAGINE", "Could not save the project", it); toast("Couldn't save the project") }
    }

    private fun saveAsProject() {
        if (state.isEmpty) { toast("Add a video first"); return }
        val input = EditText(this).apply {
            setText(name); setSelectAllOnFocus(true); inputType = InputType.TYPE_CLASS_TEXT
        }
        Sheet(this, "Save project")
            .content(input)
            .button("Cancel")
            .button("Save", primary = true) {
                name = input.text.toString().trim().ifEmpty { name }
                saved = true
                header.setTitle(name)
                saveNow()
                toast("Saved to Projects")
            }
            .show()
    }

    // ---- import -----------------------------------------------------------------------------------------------------

    private fun importVideos(uris: List<Uri>) {
        worker.execute {
            val found = uris.mapNotNull { uri ->
                durationOf(uri)?.let { Triple(uri, displayName(uri), it) }
            }
            val firstPortrait = found.firstOrNull()?.let { runCatching { isPortrait(it.first) }.getOrDefault(false) }
            main.post {
                if (found.isEmpty()) { toast("Couldn't read that video"); return@post }
                if (state.clips.isEmpty()) { portrait = firstPortrait == true; fitStage() }
                val added = found.map { (uri, title, length) -> TimelineClip(nextId++, uri, title, 0, length, length) }
                edit(state.copy(clips = state.clips + added))
                added.map { it.uri }.distinct().forEach(::loadThumbs)
                saveNow()
            }
        }
    }

    private fun durationOf(uri: Uri): Long? = runCatching {
        val r = MediaMetadataRetriever()
        try {
            r.setDataSource(this, uri)
            r.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLongOrNull()?.takeIf { it > 0 }
        } finally {
            r.release()
        }
    }.getOrNull()

    private fun displayName(uri: Uri): String =
        contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { c ->
            if (c.moveToFirst()) c.getString(0) else null
        } ?: "Video"

    private fun loadThumbs(uri: Uri) {
        if (timeline.thumbs.containsKey(uri)) return
        timeline.thumbs[uri] = emptyList()
        worker.execute {
            val frames = ArrayList<Bitmap>()
            runCatching {
                MediaMetadataRetriever().use { r ->
                    r.setDataSource(this, uri)
                    val dur = r.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLongOrNull() ?: 0L
                    var t = 0L
                    while (t <= dur && frames.size < 240) {
                        r.getScaledFrameAtTime(t * 1000, MediaMetadataRetriever.OPTION_CLOSEST_SYNC, 160, 160)?.let { frames += it }
                        t += timeline.thumbStepMs
                        if (frames.size % 8 == 0) { val snap = ArrayList(frames); main.post { timeline.thumbs[uri] = snap; timeline.invalidate() } }
                    }
                }
            }
            main.post { timeline.thumbs[uri] = frames; timeline.invalidate(); saveNow() }
        }
    }

    // ---- editing ----------------------------------------------------------------------------------------------------

    private fun edit(next: Timeline) {
        undo.addLast(state); if (undo.size > 50) undo.removeFirst()
        redo.clear()
        apply(next)
        main.removeCallbacks(saveLater)
        main.postDelayed(saveLater, 500)
    }

    private fun undoRedo(from: ArrayDeque<Timeline>, to: ArrayDeque<Timeline>) {
        if (recorder.isRecording) return
        val previous = from.removeLastOrNull() ?: return
        to.addLast(state)
        apply(previous)
        main.postDelayed(saveLater, 500)
    }

    private fun apply(next: Timeline) {
        pause()
        state = next
        timeline.timeline = next
        stage.setContent(next)
        val sel = timeline.selectedId
        if (sel != null && selectedClip() == null && selectedAudio() == null && selectedLayer() == null) {
            timeline.selectedId = null
        }
        emptyState.visibility = if (next.clips.isEmpty()) View.VISIBLE else View.GONE
        fitStage()
        buildDock()
        showFrameAt(timeline.positionMs)
        updateTimecode(timeline.positionMs)
    }

    private fun selectedClip() = state.clips.firstOrNull { it.id == timeline.selectedId }
    private fun selectedAudio() = state.audio.firstOrNull { it.id == timeline.selectedId }
    private fun selectedLayer() = state.layers.firstOrNull { it.id == timeline.selectedId }

    private fun splitAtPlayhead() {
        val at = timeline.positionMs
        fun inside(offset: Long, length: Long) = (offset >= 100 && length - offset >= 100).also {
            if (!it) toast("Move the playhead inside the clip to split")
        }
        selectedAudio()?.let { a ->
            val offset = at - a.startMs
            if (!inside(offset, a.durationMs)) return
            val right = a.copy(id = nextId++, startMs = at, sourceInMs = a.sourceInMs + offset, durationMs = a.durationMs - offset)
            edit(state.copy(audio = state.audio.flatMap { if (it.id == a.id) listOf(a.copy(durationMs = offset), right) else listOf(it) }))
            timeline.selectedId = right.id
            return
        }
        selectedLayer()?.let { l ->
            val offset = at - l.startMs
            if (!inside(offset, l.durationMs)) return
            val right = l.copy(id = nextId++, startMs = at, durationMs = l.durationMs - offset,
                sourceInMs = if (l.kind == LayerKind.VIDEO) l.sourceInMs + offset else 0)
            edit(state.copy(layers = state.layers.flatMap { if (it.id == l.id) listOf(l.copy(durationMs = offset, fx = l.fx.copy(exit = 0)), right.copy(fx = l.fx.copy(between = 0, enter = 0))) else listOf(it) }))
            timeline.selectedId = right.id
            return
        }
        val (i, offset) = clipAt(at) ?: return
        val c = state.clips[i]
        if (!inside(offset, c.durationMs)) return
        val right = c.copy(id = nextId++, sourceInMs = c.sourceAt(offset), durationMs = c.durationMs - offset)
        edit(state.copy(clips = state.clips.toMutableList().apply { set(i, c.copy(durationMs = offset, fx = c.fx.copy(exit = 0))); add(i + 1, right.copy(fx = c.fx.copy(between = 0, enter = 0))) }))
        timeline.selectedId = right.id
    }

    /** Holds the frame under the playhead for two seconds, as a clip that barely moves through the source. */
    private val lookDefaults = floatArrayOf(0f, 0.3f, 0f, 0.5f, 0.5f, 0.5f, 0f, 0f, 0f, 0f)

    /** Mask and the picture-quality sliders edit the same HLIB look; [maskPanel] picks which half the sheet shows. */
    private fun lookPanel(title: String, withMask: Boolean) {
        val clip = selectedClip() ?: run { toast("Select a video clip first"); return }
        val v = if (clip.look.size == LOOK_SIZE) clip.look.toFloatArray() else lookDefaults.copyOf()
        val density = resources.displayMetrics.density
        val rows = ArrayList<View>()
        fun live() = stage.previewLook(clip.id, v.toList())
        fun slider(label: String, index: Int, max: Int, format: (Int) -> String) {
            rows.add(TextView(this).apply { text = label; textSize = 13f; setTextColor(0xCCFFFFFF.toInt()) })
            rows.add(progressBar(this, max, (v[index] * max).roundToInt(), format, onChange = { v[index] = it / max.toFloat(); live() }))
        }
        if (withMask) {
            val chips = ArrayList<TextView>()
            fun mark() = chips.forEachIndexed { i, c ->
                c.setTextColor(if (i == v[0].toInt()) Color.BLACK else Color.WHITE)
                c.background = GradientDrawable().apply { cornerRadius = 18 * density; setColor(if (i == v[0].toInt()) 0xFF38BDF8.toInt() else 0x22FFFFFF) }
            }
            val row = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
            for (i in 0 until Editing.maskCount()) chips.add(TextView(this).apply {
                text = Editing.maskName(i); textSize = 13f; gravity = Gravity.CENTER
                setPadding((16 * density).toInt(), 0, (16 * density).toInt(), 0)
                setOnClickListener { v[0] = i.toFloat(); mark(); live() }
                row.addView(this, LinearLayout.LayoutParams(-2, (36 * density).toInt()).apply { marginEnd = (8 * density).toInt() })
            })
            mark()
            rows.add(android.widget.HorizontalScrollView(this).apply { isHorizontalScrollBarEnabled = false; addView(row) })
            slider("Size", 3, 100) { "$it%" }
            slider("Feather", 1, 100) { "$it%" }
            slider("Position X", 4, 100) { "$it%" }
            slider("Position Y", 5, 100) { "$it%" }
            slider("Turn", 6, 100) { "${it * 360 / 100}°" }
            rows.add(CheckBox(this).apply {
                text = "Invert"; isChecked = v[2] > 0.5; setTextColor(Color.WHITE)
                setOnCheckedChangeListener { _, on -> v[2] = if (on) 1f else 0f; live() }
            })
        } else {
            slider("Sharpen", 7, 100) { "$it%" }
            slider("Denoise", 8, 100) { "$it%" }
            slider("Motion blur", 9, 100) { "$it%" }
        }
        live()
        val scroll = ScrollView(this).apply { addView(dialogColumn(*rows.toTypedArray())) }
        Sheet(this, title)
            .content(scroll)
            .button("Cancel", onClick = { stage.previewLook(null, null) })
            .button("OK", primary = true) {
                stage.previewLook(null, null)
                val none = v[0] == 0f && v[7] == 0f && v[8] == 0f && v[9] == 0f
                setColour(clip.id) { it.copy(look = if (none) emptyList() else v.toList()) }
            }
            .show(dim = false, onCancel = { stage.previewLook(null, null) })
    }

    private fun voicePanel() {
        val clip = selectedClip()
        val sound = selectedAudio()
        if (clip == null && sound == null) { toast("Select a clip or an audio track first"); return }
        var chosen = clip?.clean ?: sound!!.clean
        val density = resources.displayMetrics.density
        val chips = ArrayList<TextView>()
        fun mark() = chips.forEachIndexed { i, c ->
            c.setTextColor(if (i == chosen) Color.BLACK else Color.WHITE)
            c.background = GradientDrawable().apply { cornerRadius = 18 * density; setColor(if (i == chosen) 0xFF38BDF8.toInt() else 0x22FFFFFF) }
        }
        val row = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        for (i in 0 until hlib.audio.HlibAudio.voiceCount()) chips.add(TextView(this).apply {
            text = hlib.audio.HlibAudio.voiceName(i); textSize = 13f; gravity = Gravity.CENTER
            setPadding((16 * density).toInt(), 0, (16 * density).toInt(), 0)
            setOnClickListener {
                chosen = i; mark()
                if (clip != null) setColour(clip.id) { it.copy(clean = i) }
                else edit(state.copy(audio = state.audio.map { a -> if (a.id == sound!!.id) a.copy(clean = i) else a }))
            }
            row.addView(this, LinearLayout.LayoutParams(-2, (36 * density).toInt()).apply { marginEnd = (8 * density).toInt() })
        })
        mark()
        Sheet(this, "Voice tools")
            .content(android.widget.HorizontalScrollView(this).apply { isHorizontalScrollBarEnabled = false; addView(row) })
            .button("Done", primary = true)
            .show(dim = false)
    }

    private fun comboPanel() {
        val clip = selectedClip() ?: run { toast("Select a video clip first"); return }
        var chosen = clip.combo
        val density = resources.displayMetrics.density
        val chips = ArrayList<TextView>()
        fun mark() = chips.forEachIndexed { i, c ->
            c.setTextColor(if (i == chosen) Color.BLACK else Color.WHITE)
            c.background = GradientDrawable().apply { cornerRadius = 18 * density; setColor(if (i == chosen) 0xFF38BDF8.toInt() else 0x22FFFFFF) }
        }
        val row = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        for (i in 0 until Editing.comboCount()) chips.add(TextView(this).apply {
            text = Editing.comboName(i); textSize = 13f; gravity = Gravity.CENTER
            setPadding((16 * density).toInt(), 0, (16 * density).toInt(), 0)
            setOnClickListener {
                chosen = i; mark()
                setColour(clip.id) { it.copy(combo = i) }
                if (!playing) play()
            }
            row.addView(this, LinearLayout.LayoutParams(-2, (36 * density).toInt()).apply { marginEnd = (8 * density).toInt() })
        })
        mark()
        Sheet(this, "Combo animation")
            .content(android.widget.HorizontalScrollView(this).apply { isHorizontalScrollBarEnabled = false; addView(row) })
            .button("Done", primary = true)
            .show(dim = false)
    }

    private fun cropPanel() {
        val clip = selectedClip() ?: run { toast("Select a video clip first"); return }
        val k = FloatArray(4) { clip.crop.getOrElse(it) { 0f } }
        val names = listOf("Left", "Top", "Right", "Bottom")
        val rows = ArrayList<View>()
        for (i in 0 until 4) {
            rows.add(TextView(this).apply { text = names[i]; textSize = 13f; setTextColor(0xCCFFFFFF.toInt()) })
            rows.add(progressBar(this, 80, (k[i] * 100).roundToInt(), { "$it%" }, onChange = {
                k[i] = it / 100f
                // Never cut both sides so far that nothing is left.
                val opposite = (i + 2) % 4
                if (k[i] + k[opposite] > 0.9f) k[opposite] = 0.9f - k[i]
                stage.previewCrop(clip.id, k.toList())
            }))
        }
        Sheet(this, "Crop")
            .content(dialogColumn(*rows.toTypedArray()))
            .button("Cancel", onClick = { stage.previewCrop(null, null) })
            .button("Reset", closes = false) { k.fill(0f); stage.previewCrop(clip.id, k.toList()); toast("Cleared; press OK") }
            .button("OK", primary = true) {
                stage.previewCrop(null, null)
                setColour(clip.id) { it.copy(crop = if (k.all { v -> v == 0f }) emptyList() else k.toList()) }
            }
            .show(dim = false, onCancel = { stage.previewCrop(null, null) })
    }

    private fun replaceClip(uri: Uri) {
        val id = replacingId ?: return
        worker.execute {
            val duration = durationOf(uri)
            val title = runCatching { displayName(uri) }.getOrDefault("Video")
            main.post {
                if (duration == null) { toast("Couldn't read that video"); return@post }
                setColour(id) {
                    it.copy(uri = uri, name = title, sourceInMs = 0, sourceDurationMs = duration,
                        durationMs = minOf(it.durationMs, (duration / it.speed).toLong()))
                }
                toast("Clip replaced")
            }
        }
    }

    /** Cuts the selected clip into pieces that play at different speeds, so it eases like a CapCut speed curve. */
    private fun speedCurve() {
        val clip = selectedClip() ?: return
        pause()
        // Each curve is a list of speeds; the source is shared out evenly among them.
        val curves = listOf(
            "Montage" to listOf(0.5f, 1f, 2f, 4f, 2f, 1f, 0.5f),
            "Hero" to listOf(1f, 0.5f, 0.25f, 0.5f, 1f, 2f),
            "Bullet" to listOf(2f, 1f, 0.3f, 0.1f, 0.3f, 1f, 2f),
            "Jump" to listOf(1f, 3f, 1f, 3f, 1f),
            "Flash in" to listOf(0.3f, 0.5f, 1f, 2f, 4f),
            "Flash out" to listOf(4f, 2f, 1f, 0.5f, 0.3f),
        )
        val density = resources.displayMetrics.density
        val row = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        val sheetRef = arrayOfNulls<android.app.Dialog>(1)
        for ((label, speeds) in curves) {
            row.addView(TextView(this).apply {
                text = label
                textSize = 13f
                gravity = Gravity.CENTER
                setTextColor(Color.WHITE)
                setPadding((16 * density).toInt(), 0, (16 * density).toInt(), 0)
                background = GradientDrawable().apply { cornerRadius = 18 * density; setColor(0x22FFFFFF) }
                setOnClickListener { sheetRef[0]?.dismiss(); applyCurve(clip, speeds) }
            }, LinearLayout.LayoutParams(-2, (36 * density).toInt()).apply { marginEnd = (8 * density).toInt() })
        }
        val sheet = Sheet(this, "Speed curve")
            .content(android.widget.HorizontalScrollView(this).apply { isHorizontalScrollBarEnabled = false; addView(row) })
            .button("Cancel")
        sheetRef[0] = sheet.show()
    }

    private fun applyCurve(clip: TimelineClip, speeds: List<Float>) {
        // The source this clip covers, shared out evenly among the pieces.
        val sourceSpan = (clip.durationMs * clip.speed.toDouble()).toLong()
        val piece = sourceSpan / speeds.size
        if (piece < 120) { toast("This clip is too short for a curve"); return }
        var at = clip.sourceInMs
        val parts = speeds.mapIndexed { i, s ->
            val take = if (i == speeds.lastIndex) clip.sourceInMs + sourceSpan - at else piece
            val part = clip.copy(id = if (i == 0) clip.id else nextId++, sourceInMs = at, speed = s, smooth = s < 1f,
                durationMs = (take / s).toLong().coerceAtLeast(100),
                fx = Fx(between = if (i == 0) clip.fx.between else 0, enter = if (i == 0) clip.fx.enter else 0,
                    exit = if (i == speeds.lastIndex) clip.fx.exit else 0))
            at += take
            part
        }
        edit(state.copy(clips = state.clips.flatMap { if (it.id == clip.id) parts else listOf(it) }))
        timeline.selectedId = clip.id
    }

    /** Bakes the selected clip with HLIB-driven repairs (reverse, steady, de-flicker) into a new file and swaps it in. */
    private fun repairClip(reverse: Boolean, stabilize: Boolean, deflicker: Boolean) {
        val clip = selectedClip() ?: run { toast("Select a video clip first"); return }
        pause()
        val label = if (reverse) "Reversing" else if (stabilize) "Stabilizing" else "Removing flicker from"
        toast("$label the clip, this takes a moment")
        val folder = java.io.File(filesDir, "repaired").apply { mkdirs() }
        val file = java.io.File(folder, "clip-${System.currentTimeMillis()}.mp4")
        worker.execute {
            try {
                val span = (clip.durationMs * clip.speed).toLong()
                xime.studio.ClipRepair.run(this, clip.uri, clip.sourceInMs, span, reverse, stabilize, deflicker, file, null)
                val length = durationOf(Uri.fromFile(file))
                main.post {
                    if (length == null) { toast("Couldn't finish that"); return@post }
                    setColour(clip.id) {
                        it.copy(uri = Uri.fromFile(file), sourceInMs = 0, sourceDurationMs = length,
                            durationMs = minOf(it.durationMs, (length / it.speed).toLong()))
                    }
                    toast("Done")
                }
            } catch (e: Exception) {
                android.util.Log.e("ClipRepair", "repair failed", e)
                main.post { toast("Couldn't process that clip") }
            }
        }
    }

    private fun freezeFrame() {
        val (i, offset) = clipAt(timeline.positionMs) ?: run { toast("Add a video first"); return }
        val c = state.clips[i]
        val still = c.copy(id = nextId++, sourceInMs = c.sourceAt(offset), durationMs = 2000, speed = 0.001f,
            smooth = false, muted = true, fx = Fx())
        val clips = state.clips.toMutableList()
        if (offset >= 100 && c.durationMs - offset >= 100) {
            val right = c.copy(id = nextId++, sourceInMs = c.sourceAt(offset), durationMs = c.durationMs - offset,
                fx = c.fx.copy(between = 0, enter = 0))
            clips[i] = c.copy(durationMs = offset, fx = c.fx.copy(exit = 0))
            clips.add(i + 1, still)
            clips.add(i + 2, right)
        } else clips.add(if (offset < 100) i else i + 1, still)
        edit(state.copy(clips = clips))
        timeline.selectedId = still.id
    }

    /** Copies the clip's sound onto the audio track and silences the clip. */
    private fun extractAudio() {
        val c = selectedClip() ?: return
        if (c.speed != 1f) { toast("Set the speed to 1x first"); return }
        val start = state.clips.takeWhile { it.id != c.id }.sumOf { it.durationMs }
        val sound = AudioClip(nextId++, c.uri, c.name, start, c.sourceInMs, c.durationMs, c.sourceDurationMs, c.volume)
        edit(state.copy(clips = state.clips.map { if (it.id == c.id) it.copy(muted = true) else it },
            audio = state.audio + sound))
        timeline.selectedId = sound.id
    }

    private fun ratioPanel() {
        var chosen = Editing.aspectCount().let { n -> (0 until n).firstOrNull { Editing.aspectRatio(it) == ratio } ?: 0 }
        val density = resources.displayMetrics.density
        val chips = ArrayList<TextView>()
        fun mark() = chips.forEachIndexed { i, c ->
            c.setTextColor(if (i == chosen) Color.BLACK else Color.WHITE)
            c.background = GradientDrawable().apply { cornerRadius = 18 * density; setColor(if (i == chosen) 0xFF38BDF8.toInt() else 0x22FFFFFF) }
        }
        val flow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        for (i in 0 until Editing.aspectCount()) {
            chips.add(TextView(this).apply {
                text = Editing.aspectName(i)
                textSize = 13f
                gravity = Gravity.CENTER
                setPadding((16 * density).toInt(), 0, (16 * density).toInt(), 0)
                setOnClickListener { chosen = i; mark() }
                flow.addView(this, LinearLayout.LayoutParams(-2, (36 * density).toInt()).apply { marginEnd = (8 * density).toInt() })
            })
        }
        mark()
        Sheet(this, "Aspect ratio")
            .content(android.widget.HorizontalScrollView(this).apply { isHorizontalScrollBarEnabled = false; addView(flow) })
            .button("Cancel")
            .button("OK", primary = true) {
                ratio = Editing.aspectRatio(chosen)
                fitStage()
                stage.place()
                edit(state)
            }
            .show()
    }

    private fun deleteSelected() {
        val id = timeline.selectedId ?: return
        edit(Timeline(state.clips.filter { it.id != id }, state.audio.filter { it.id != id }, state.layers.filter { it.id != id }))
    }

    private fun duplicateSelected() {
        val copyId = nextId++
        selectedAudio()?.let { a ->
            edit(state.copy(audio = state.audio + a.copy(id = copyId, startMs = a.startMs + a.durationMs)))
        } ?: selectedLayer()?.let { l ->
            val moved = l.transform.copy(x = (l.transform.x + 0.06f).coerceAtMost(1f), y = (l.transform.y + 0.06f).coerceAtMost(1f))
            edit(state.copy(layers = state.layers + l.copy(id = copyId, transform = moved)))
        } ?: selectedClip()?.let { c ->
            edit(state.copy(clips = state.clips.toMutableList().apply { add(indexOf(c) + 1, c.copy(id = copyId)) }))
        } ?: return
        timeline.selectedId = copyId
    }

    private fun toggleMuteSelected() {
        val id = timeline.selectedId ?: return
        edit(Timeline(
            state.clips.map { if (it.id == id) it.copy(muted = !it.muted) else it },
            state.audio.map { if (it.id == id) it.copy(muted = !it.muted) else it },
            state.layers.map { if (it.id == id) it.copy(muted = !it.muted) else it },
        ))
    }

    private fun setTransform(id: Long, t: Xform) {
        edit(state.copy(
            clips = state.clips.map { if (it.id == id) it.copy(transform = t) else it },
            layers = state.layers.map { if (it.id == id) it.copy(transform = t) else it },
        ))
    }

    /** Moves the selected layer one step up or down the stack. */
    private fun restack(step: Int) {
        val layer = selectedLayer() ?: return
        val from = state.layers.indexOf(layer)
        val to = (from + step).coerceIn(0, state.layers.size - 1)
        if (to == from) { toast(if (step > 0) "Already on top" else "Already at the back"); return }
        edit(state.copy(layers = state.layers.toMutableList().apply { removeAt(from); add(to, layer) }))
    }

    /** Sliders for the selected item's placement, shown low so the preview stays visible. */
    private fun transformPanel() {
        val id = timeline.selectedId ?: return
        val before = selectedLayer()?.transform ?: selectedClip()?.transform ?: return
        pause()
        var now = before
        val column = dialogColumn()
        val bars = ArrayList<() -> Unit>()
        fun slider(title: String, min: Int, max: Int, value: () -> Float, set: (Float) -> Unit,
                   move: Boolean = false, turn: Boolean = false, resize: Boolean = false) {
            val label = TextView(this).apply { text = title; setTextColor(Color.WHITE) }
            fun current() = value().roundToInt().coerceIn(min, max) - min
            lateinit var bar: LinearProgressBar
            fun refresh() { bar.setProgress(current()) }
            bar = progressBar(this, max - min, current(), text = { "${it + min}" }, onChange = { p ->
                set((p + min).toFloat())
                if (move || turn || resize) now = stage.snapped(id, now, move, turn, resize)
                stage.preview(id, now)
            }, onRelease = {
                stage.clearGuides()
                // The bar lets go of its drag after this call, so a snapped value is put on it next.
                bar.post { refresh() }
            })
            bars += ::refresh
            column.addView(label)
            column.addView(bar, LinearLayout.LayoutParams(-1, -2).apply {
                bottomMargin = (6 * resources.displayMetrics.density).toInt()
            })
        }
        slider("Size %", 10, 400, { now.scale * 100 }, { now = now.copy(scale = it / 100) }, resize = true)
        slider("Rotate °", -180, 180, { now.rotation }, { now = now.copy(rotation = it) }, turn = true)
        slider("Opacity %", 0, 100, { now.opacity * 100 }, { now = now.copy(opacity = it / 100) })
        slider("Left / right", -100, 100, { now.x * 100 }, { now = now.copy(x = it / 100) }, move = true)
        slider("Up / down", -100, 100, { now.y * 100 }, { now = now.copy(y = it / 100) }, move = true)
        Sheet(this, "Transform")
            .content(column)
            .button("Reset", closes = false) {
                now = Xform()
                bars.forEach { it() }
                stage.preview(id, now)
            }
            .button("Cancel") { stage.preview(id, null) }
            .button("OK", primary = true) { stage.preview(id, null); if (now != before) setTransform(id, now) }
            // The preview above stays bright, so the change can be seen while dragging.
            .show(dim = false, onCancel = { stage.preview(id, null) })
            .behavior.isDraggable = false
    }

    /** The transition into the selected clip or layer, and how it comes in and goes out. */
    private fun effectsDialog() {
        val clip = selectedClip()
        val layer = selectedLayer()
        var fx = clip?.fx ?: layer?.fx ?: return
        pause()
        val follows = if (clip != null) state.clips.indexOfFirst { it.id == clip.id } > 0
        else state.layers.any { it.id != layer!!.id && kotlin.math.abs(it.startMs + it.durationMs - layer.startMs) <= 100 }
        val rows = ArrayList<View>()
        fun heading(text: String) = TextView(this).apply {
            this.text = text
            textSize = 13f
            setTextColor(0xCCFFFFFF.toInt())
        }
        if (follows) {
            rows.add(heading("Transition from the one before"))
            rows.add(effectRow(fx.between, clip?.id ?: layer?.id) { fx = fx.copy(between = it) })
        }
        rows.add(heading(if (follows) "In (not used while a transition is set)" else "In, at the start"))
        rows.add(effectRow(fx.enter, clip?.id ?: layer?.id) { fx = fx.copy(enter = it) })
        rows.add(heading("Out, at the end"))
        rows.add(effectRow(fx.exit, clip?.id ?: layer?.id) { fx = fx.copy(exit = it) })
        Sheet(this, "Effects")
            .content(dialogColumn(*rows.toTypedArray()))
            .button("Cancel")
            .button("OK", primary = true) {
                if (clip != null) edit(state.copy(clips = state.clips.map { if (it.id == clip.id) it.copy(fx = fx) else it }))
                else edit(state.copy(layers = state.layers.map { if (it.id == layer!!.id) it.copy(fx = fx) else it }))
            }
            .show()
    }

    /** Picks the transition into the clip or layer after a cut. */
    private fun transitionDialog(id: Long) {
        val clip = state.clips.firstOrNull { it.id == id }
        val layer = state.layers.firstOrNull { it.id == id }
        var fx = clip?.fx ?: layer?.fx ?: return
        pause()
        Sheet(this, "Transition")
            .content(effectRow(fx.between, id) { fx = fx.copy(between = it) })
            .button("Cancel")
            .button("OK", primary = true) {
                if (clip != null) edit(state.copy(clips = state.clips.map { if (it.id == id) it.copy(fx = fx) else it }))
                else edit(state.copy(layers = state.layers.map { if (it.id == id) it.copy(fx = fx) else it }))
            }
            .show()
    }

    /** A grid of square effect previews that play on a loop, each on the clip's own frame. */
    private fun effectRow(selected: Int, id: Long?, onPick: (Int) -> Unit): View {
        val d = resources.displayMetrics.density
        val grid = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        var chosen = selected
        val tiles = ArrayList<EffectTile>()
        val columns = 4
        // In HLIB.Imaging.Transition's order.
        val names = listOf("None", "Fade", "Slide", "Blur", "Zoom", "Blackhole", "Slicer")
        for (start in names.indices step columns) {
            val line = LinearLayout(this)
            for (c in 0 until columns) {
                val i = start + c
                if (i >= names.size) { line.addView(View(this), LinearLayout.LayoutParams(0, 1, 1f)); continue }
                val tile = EffectTile(this, i, names[i]).apply {
                    on = i == chosen
                    setOnClickListener { chosen = i; onPick(i); tiles.forEachIndexed { k, t -> t.on = k == chosen } }
                }
                tiles.add(tile)
                line.addView(tile, LinearLayout.LayoutParams(0, -2, 1f))
            }
            grid.addView(line, LinearLayout.LayoutParams(-1, -2))
        }
        val source = state.clips.firstOrNull { it.id == id }?.let { it.uri to it.sourceInMs }
            ?: state.layers.firstOrNull { it.id == id && it.uri != null }?.let { it.uri!! to it.sourceInMs }
        if (source != null) worker.execute {
            val bitmap = runCatching {
                android.media.MediaMetadataRetriever().use { r ->
                    r.setDataSource(this, source.first)
                    r.getFrameAtTime(source.second * 1000, android.media.MediaMetadataRetriever.OPTION_CLOSEST_SYNC)
                        ?.let { f ->
                            val side = minOf(f.width, f.height)
                            Bitmap.createScaledBitmap(Bitmap.createBitmap(f, (f.width - side) / 2, (f.height - side) / 2, side, side), 200, 200, true)
                        }
                }
            }.getOrNull()
            if (bitmap != null) main.post { tiles.forEach { it.frame = bitmap } }
        }
        grid.setPadding(0, (8 * d).toInt(), 0, (8 * d).toInt())
        return grid
    }

    /** Speed of the selected video clip: its length on the timeline changes to match. */
    private fun speedDialog() {
        val clip = selectedClip() ?: return
        pause()
        var chosen = clip.speed
        val d = resources.displayMetrics.density
        val row = LinearLayout(this)
        fun mark() {
            for (i in 0 until row.childCount) {
                val v = row.getChildAt(i) as TextView
                val on = v.tag == chosen
                v.setTextColor(if (on) Color.BLACK else Color.WHITE)
                v.background = GradientDrawable().apply {
                    cornerRadius = 18 * d
                    setColor(if (on) gold else 0x33FFFFFF)
                }
            }
        }
        val smooth = CheckBox(this).apply { text = "Smooth slow motion"; isChecked = clip.smooth }
        for (speed in SPEEDS) {
            row.addView(TextView(this).apply {
                text = TimelineView.speedLabel(speed)
                tag = speed
                gravity = Gravity.CENTER
                setOnClickListener { chosen = speed; smooth.isEnabled = speed < 1f; mark() }
            }, LinearLayout.LayoutParams((60 * d).toInt(), (36 * d).toInt()).apply { marginEnd = (8 * d).toInt() })
        }
        mark()
        smooth.isEnabled = chosen < 1f
        row.setPadding(0, (8 * d).toInt(), 0, (12 * d).toInt())
        val speeds = ReflectLayout(this).apply {
            setOrientation(ReflectLayout.ORIENTATION_HORIZONTAL)
            addView(FlowRow(this@EditorActivity).apply {
                isHorizontalScrollBarEnabled = false
                addView(row)
            }, FrameLayout.LayoutParams(-1, -2))
        }
        Sheet(this, "Speed")
            .content(dialogColumn(speeds, smooth))
            .button("Cancel")
            .button("OK", primary = true) { setSpeed(clip, chosen, smooth.isChecked) }
            .show()
    }

    private fun setSpeed(clip: TimelineClip, speed: Float, smooth: Boolean) {
        if (speed == clip.speed && smooth == clip.smooth) return
        // The same stretch of the source, played faster or slower.
        val length = (clip.durationMs * clip.speed.toDouble() / speed).toLong().coerceAtLeast(100)
        val changed = clip.copy(speed = speed, smooth = smooth, durationMs = length)
        edit(state.copy(clips = state.clips.map { if (it.id == clip.id) changed else it }))
    }

    /** Asks for the selected item's volume; setting one also unmutes it. */
    private fun changeVolume() {
        val id = timeline.selectedId ?: return
        val current = selectedClip()?.volume ?: selectedAudio()?.volume ?: selectedLayer()?.volume ?: return
        var percent = (current * 100).roundToInt()
        Sheet(this, "Volume")
            .content(progressBar(this, 100, percent, onChange = { percent = it }))
            .button("Cancel")
            .button("OK", primary = true) {
                val v = percent / 100f
                edit(Timeline(
                    state.clips.map { if (it.id == id) it.copy(volume = v, muted = false) else it },
                    state.audio.map { if (it.id == id) it.copy(volume = v, muted = false) else it },
                    state.layers.map { if (it.id == id) it.copy(volume = v, muted = false) else it },
                ))
            }
            .show()
    }

    // ---- colour: filters and adjust ---------------------------------------------------------------------------------

    private fun colourClip(): TimelineClip? {
        selectedClip()?.let { return it }
        val at = clipAt(timeline.positionMs) ?: run { toast("Add a video first"); return null }
        return state.clips[at.first]
    }

    private fun setColour(id: Long, change: (TimelineClip) -> TimelineClip) =
        edit(state.copy(clips = state.clips.map { if (it.id == id) change(it) else it }))

    private fun filtersPanel() {
        val clip = colourClip() ?: return
        var filter = clip.filter
        var strength = (clip.filterStrength * 100).roundToInt()
        val density = resources.displayMetrics.density
        val chips = ArrayList<TextView>()
        fun live() = stage.previewGrade(clip.id, Grade.values(filter, strength / 100f, clip.adjust).let { Editing.adjustMatrix(it) }
            .takeIf { filter != 0 || clip.adjust.any { v -> v != 0f } })
        fun mark() = chips.forEachIndexed { i, c ->
            c.setTextColor(if (i == filter) Color.BLACK else Color.WHITE)
            c.background = GradientDrawable().apply {
                cornerRadius = 18 * density
                setColor(if (i == filter) 0xFF38BDF8.toInt() else 0x22FFFFFF)
            }
        }
        val row = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        for (i in 0 until Editing.filterCount()) {
            chips.add(TextView(this).apply {
                text = Editing.filterName(i)
                textSize = 13f
                gravity = Gravity.CENTER
                setPadding((16 * density).toInt(), 0, (16 * density).toInt(), 0)
                setOnClickListener { filter = i; mark(); live() }
                row.addView(this, LinearLayout.LayoutParams(-2, (36 * density).toInt()).apply { marginEnd = (8 * density).toInt() })
            })
        }
        mark()
        val scroller = android.widget.HorizontalScrollView(this).apply { isHorizontalScrollBarEnabled = false; addView(row) }
        val bar = progressBar(this, 100, strength, { "$it%" }, onChange = { strength = it; live() })
        val label = TextView(this).apply { text = "Strength"; textSize = 13f; setTextColor(0xCCFFFFFF.toInt()) }
        live()
        Sheet(this, "Filters")
            .content(dialogColumn(scroller, label, bar))
            .button("Cancel", onClick = { stage.previewGrade(null, null) })
            .button("OK", primary = true) {
                stage.previewGrade(null, null)
                setColour(clip.id) { it.copy(filter = filter, filterStrength = strength / 100f) }
            }
            .show(dim = false, onCancel = { stage.previewGrade(null, null) })
    }

    private fun adjustPanel() {
        val clip = colourClip() ?: return
        val values = FloatArray(Editing.ADJUSTMENTS) { clip.adjust.getOrElse(it) { 0f } }
        fun live() = stage.previewGrade(clip.id, Editing.adjustMatrix(Grade.values(clip.filter, clip.filterStrength, values.toList())))
        val rows = ArrayList<View>()
        for (i in 0 until Editing.ADJUSTMENTS) {
            val range = Editing.adjustRange(i)
            val low = range[0]
            val span = range[1] - range[0]
            rows.add(TextView(this).apply { text = Editing.adjustName(i); textSize = 13f; setTextColor(0xCCFFFFFF.toInt()) })
            rows.add(progressBar(this, 200, (((values[i] - low) / span) * 200).roundToInt(),
                { "${((low + it / 200f * span) * 100).roundToInt()}" },
                onChange = { values[i] = low + it / 200f * span; live() }))
        }
        val column = dialogColumn(*rows.toTypedArray())
        val scroll = ScrollView(this).apply { addView(column) }
        Sheet(this, "Adjust")
            .content(scroll)
            .button("Reset", closes = false) { for (i in values.indices) values[i] = 0f; live(); toast("Moved back to zero; press OK") }
            .button("Cancel", onClick = { stage.previewGrade(null, null) })
            .button("OK", primary = true) {
                stage.previewGrade(null, null)
                setColour(clip.id) { it.copy(adjust = if (values.all { v -> v == 0f }) emptyList() else values.toList()) }
            }
            .show(dim = false, onCancel = { stage.previewGrade(null, null) })
    }

    private fun dialogColumn(vararg views: View) = LinearLayout(this).apply {
        orientation = LinearLayout.VERTICAL
        views.forEach { addView(it, LinearLayout.LayoutParams(-1, -2)) }
    }

    // ---- text and overlays ------------------------------------------------------------------------------------------

    /** Where a new item starts and how long it can be: from the playhead, without passing the end of the video. */
    private fun room(wanted: Long): Pair<Long, Long> {
        val start = timeline.positionMs.coerceAtMost((state.totalMs - 500).coerceAtLeast(0))
        return start to minOf(wanted, (state.totalMs - start).coerceAtLeast(100))
    }

    private fun addText() {
        if (state.clips.isEmpty()) { toast("Add a video first"); return }
        pause()
        textDialog("", -1) { text, color ->
            val (start, length) = room(3000)
            val layer = Layer(nextId++, LayerKind.TEXT, "Text", start, length, text = text, color = color)
            edit(state.copy(layers = state.layers + layer))
            timeline.selectedId = layer.id
        }
    }

    private fun editText() {
        val layer = selectedLayer() ?: return
        textDialog(layer.text, layer.color) { text, color ->
            edit(state.copy(layers = state.layers.map { if (it.id == layer.id) it.copy(text = text, color = color) else it }))
        }
    }

    private fun textDialog(initial: String, initialColor: Int, done: (String, Int) -> Unit) {
        var color = initialColor
        val input = EditText(this).apply {
            setText(initial); hint = "Type your text"
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_MULTI_LINE
        }
        val d = resources.displayMetrics.density
        val row = LinearLayout(this)
        val swatches = textColors.map { c ->
            View(this).apply {
                setOnClickListener { color = c; markSwatches(row, color) }
                row.addView(this, LinearLayout.LayoutParams((36 * d).toInt(), (36 * d).toInt()).apply { marginEnd = (12 * d).toInt() })
            }
        }
        swatches.forEachIndexed { i, v -> v.tag = textColors[i] }
        markSwatches(row, color)
        row.setPadding(0, (12 * d).toInt(), 0, (8 * d).toInt())
        val colors = ReflectLayout(this).apply {
            setOrientation(ReflectLayout.ORIENTATION_HORIZONTAL)
            addView(FlowRow(this@EditorActivity).apply {
                isHorizontalScrollBarEnabled = false
                addView(row)
            }, FrameLayout.LayoutParams(-1, -2))
        }
        Sheet(this, "Text")
            .content(dialogColumn(input, colors))
            .button("Cancel")
            .button("OK", primary = true) {
                val text = input.text.toString().trim()
                if (text.isNotEmpty()) done(text, color)
            }
            .show()
    }

    private fun markSwatches(row: LinearLayout, chosen: Int) {
        val d = resources.displayMetrics.density
        for (i in 0 until row.childCount) {
            val v = row.getChildAt(i)
            val c = v.tag as Int
            v.background = GradientDrawable().apply {
                shape = GradientDrawable.OVAL
                setColor(c)
                setStroke(((if (c == chosen) 3 else 1) * d).toInt(), if (c == chosen) gold else 0x66FFFFFF)
            }
        }
    }

    private fun addOverlay() {
        if (state.clips.isEmpty()) { toast("Add a video first"); return }
        pause()
        pickOverlay.launch(arrayOf("image/*", "video/*"))
    }

    private fun importOverlay(uri: Uri) {
        worker.execute {
            val video = contentResolver.getType(uri)?.startsWith("video/") == true
            val duration = if (video) durationOf(uri) else null
            val title = runCatching { displayName(uri) }.getOrDefault("Overlay")
            main.post {
                if (video && duration == null || !video && stage.picture(uri) == null) {
                    toast("Couldn't read that file"); return@post
                }
                val (start, length) = room(duration ?: 3000)
                val layer = Layer(nextId++, if (video) LayerKind.VIDEO else LayerKind.IMAGE, title, start, length, uri,
                    sourceDurationMs = duration ?: 0, transform = Xform(scale = 0.5f))
                edit(state.copy(layers = state.layers + layer))
                timeline.selectedId = layer.id
            }
        }
    }

    // ---- music and voiceover ----------------------------------------------------------------------------------------

    private fun addMusic() {
        if (state.clips.isEmpty()) { toast("Add a video first"); return }
        pause()
        pickMusic.launch(arrayOf("audio/*"))
    }

    private fun importMusic(uri: Uri) {
        worker.execute {
            val duration = durationOf(uri)
            val title = runCatching { displayName(uri) }.getOrDefault("Audio")
            main.post {
                if (duration == null) { toast("Couldn't read that audio file"); return@post }
                val (start, length) = room(duration)
                val clip = AudioClip(nextId++, uri, title, start, 0, length, duration)
                edit(state.copy(audio = state.audio + clip))
                timeline.selectedId = clip.id
            }
        }
    }

    private fun toggleVoiceover() {
        if (recorder.isRecording) { stopVoiceover(); return }
        if (state.clips.isEmpty()) { toast("Add a video first"); return }
        if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED) startVoiceover()
        else xime.ui.dialog.PopupDialog.showChoice(this,
            "Allow the microphone", "HIMAGINE uses the microphone only while you record a voiceover.",
            "Continue", { askMicrophone.launch(Manifest.permission.RECORD_AUDIO) },
            "Not now", {})
    }

    /** Records from the playhead while the video plays silently, so the microphone only hears the voice. */
    private fun startVoiceover() {
        pause()
        val file = File(store.folder(projectId), "voiceover-${System.currentTimeMillis()}.m4a")
        try {
            recorder.start(file)
        } catch (e: Exception) {
            Log.e("HIMAGINE", "Recording did not start", e)
            toast("Couldn't start recording")
            return
        }
        recordingFile = file
        recordingStartMs = if (timeline.positionMs >= state.totalMs - 50) 0 else timeline.positionMs
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        timeline.selectedId = null
        buildDock()
        play()
    }

    private fun stopVoiceover() {
        if (!recorder.isRecording) return
        val length = recorder.stop()
        window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        pause()
        val file = recordingFile ?: return
        recordingFile = null
        if (length == 0L) { toast("Nothing was recorded"); buildDock(); return }
        val number = state.audio.count { it.voice } + 1
        edit(state.copy(audio = state.audio + AudioClip(nextId++, Uri.fromFile(file), "Voiceover $number",
            recordingStartMs, 0, length, length, voice = true)))
    }

    /** Every sound besides the main video's own: music, voiceovers and the sound of video layers. */
    private fun addedAudio() =
        state.audio.filter { !it.muted }.map { a -> AudioSegment(a.uri, a.startMs, a.sourceInMs, a.durationMs, a.volume).also { s -> s.voiceTool = a.clean } } +
            state.layers.filter { it.kind == LayerKind.VIDEO && !it.muted }
                .map { AudioSegment(it.uri!!, it.startMs, it.sourceInMs, it.durationMs, it.volume) }

    private lateinit var exportSettings: ExportSettings
    private var exportPanel: ExportPanel? = null

    // ---- export -----------------------------------------------------------------------------------------------------

    private fun export() {
        if (recorder.isRecording) stopVoiceover()
        if (state.clips.isEmpty()) { toast("Add a video first"); return }
        if (exportCancel != null) return
        pause()
        // Frees the preview's video decoder for the export.
        player?.release(); player = null; playerUri = null
        stage.releasePlayers()

        val video = state.clips.map {
            VideoSegment(it.uri, it.sourceInMs, it.durationMs, if (it.muted) 0f else it.volume, it.transform.toStudio(Grade.matrix(it), it.crop.takeIf { c -> c.size == 4 }?.toFloatArray(),
                it.look.takeIf { l -> l.size == LOOK_SIZE }?.toFloatArray()),
                it.speed, it.smooth).also { segment -> segment.effects = it.fx.toStudio(); segment.combo = it.combo; segment.voiceTool = it.clean }
        }
        val layers = state.layers.mapNotNull { l ->
            val t = l.transform.toStudio()
            val visual = when (l.kind) {
                LayerKind.TEXT -> VisualLayer.picture(TextBitmap.render(l.text, l.color), Placement.Sizing.PIXELS, l.startMs, l.durationMs, t)
                LayerKind.IMAGE -> stage.picture(l.uri!!)?.let { VisualLayer.picture(it, Placement.Sizing.FIT, l.startMs, l.durationMs, t) }
                LayerKind.VIDEO -> VisualLayer.video(l.uri!!, l.sourceInMs, l.startMs, l.durationMs, t)
            }
            visual?.also { it.effects = l.fx.toStudio() }
        }
        val added = addedAudio()
        val canvas = canvasRatio()
        val shortSide = exportSettings.shortSide
        val frameRate = exportSettings.frameRate
        val mbps = exportSettings.mbps
        val opticalFlow = exportSettings.opticalFlow
        val cancel = AtomicBoolean(false)
        exportCancel = cancel
        val bar = progressBar(this, 1000, 0)
        val dialog = Sheet(this, "Exporting video")
            .content(bar)
            .button("Cancel") { cancel.set(true) }
            .show(cancelable = false)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        // Holds the chip at a speed it can keep up for the whole export, instead of boosting and throttling.
        runCatching { window.setSustainedPerformanceMode(true) }

        val app = applicationContext
        val fileName = "HIMAGINE_${SimpleDateFormat("yyyyMMdd_HHmmss", Locale.US).format(Date())}.mp4"
        val startedAt = SystemClock.elapsedRealtime()
        val totalFrames = state.totalMs * frameRate / 1000
        Thread {
            val temp = File(cacheDir, fileName)
            val result = runCatching {
                val options = TimelineExporter.Options()
                val (width, height) = Editing.sizeFor(shortSide, canvas)
                options.width = width
                options.height = height
                options.frameRate = frameRate
                options.videoBitRate = mbps * 1_000_000
                options.opticalFlow = opticalFlow
                var shown = -1
                TimelineExporter(app).export(video, layers, added, temp, options, { f ->
                    val step = (f * 1000).toInt()
                    if (step != shown) {
                        shown = step
                        main.post { bar.setProgress(step) }
                    }
                }, cancel)
                publish(temp, fileName)
            }
            temp.delete()
            main.post {
                exportCancel = null
                if (isDestroyed) return@post
                window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                runCatching { window.setSustainedPerformanceMode(false) }
                dialog.dismiss()
                stage.restorePlayers()
                showFrameAt(timeline.positionMs)
                result.onSuccess { exported(it, SystemClock.elapsedRealtime() - startedAt, totalFrames) }.onFailure { e ->
                    if (e is CancellationException) toast("Export cancelled")
                    else {
                        Log.e("HIMAGINE", "Export failed", e)
                        Sheet(this, "Export failed").message(e.message ?: e.toString())
                            .button("OK", primary = true).show()
                    }
                }
            }
        }.start()
    }

    private fun isPortrait(uri: Uri): Boolean {
        val r = MediaMetadataRetriever()
        return try {
            r.setDataSource(this, uri)
            fun number(key: Int) = r.extractMetadata(key)?.toIntOrNull() ?: 0
            val w = number(MediaMetadataRetriever.METADATA_KEY_VIDEO_WIDTH)
            val h = number(MediaMetadataRetriever.METADATA_KEY_VIDEO_HEIGHT)
            val sideways = number(MediaMetadataRetriever.METADATA_KEY_VIDEO_ROTATION) % 180 != 0
            if (sideways) w > h else h > w
        } finally {
            r.release()
        }
    }

    /** Copies the finished file into the gallery (Movies/HIMAGINE); before Android 10, into the app's Movies folder. */
    private fun publish(file: File, name: String): Pair<Uri?, String> {
        if (Build.VERSION.SDK_INT < 29) {
            val target = File(getExternalFilesDir(Environment.DIRECTORY_MOVIES), name)
            file.copyTo(target, overwrite = true)
            return null to target.absolutePath
        }
        val values = ContentValues().apply {
            put(MediaStore.Video.Media.DISPLAY_NAME, name)
            put(MediaStore.Video.Media.MIME_TYPE, "video/mp4")
            put(MediaStore.Video.Media.RELATIVE_PATH, "${Environment.DIRECTORY_MOVIES}/HIMAGINE")
            put(MediaStore.Video.Media.IS_PENDING, 1)
        }
        val uri = contentResolver.insert(MediaStore.Video.Media.EXTERNAL_CONTENT_URI, values)
            ?: error("Couldn't create the video in the gallery")
        try {
            contentResolver.openOutputStream(uri)!!.use { out -> file.inputStream().use { it.copyTo(out) } }
            contentResolver.update(uri, ContentValues().apply { put(MediaStore.Video.Media.IS_PENDING, 0) }, null, null)
        } catch (e: Exception) {
            contentResolver.delete(uri, null, null)
            throw e
        }
        return uri to "Movies/HIMAGINE/$name"
    }

    private fun exported(result: Pair<Uri?, String>, tookMs: Long, frames: Long) {
        val (uri, where) = result
        val speed = if (tookMs > 0) "%.0f fps".format(frames * 1000.0 / tookMs) else "-"
        val sheet = Sheet(this, "Video saved").message("$where\nExported in ${tookMs / 1000.0} s ($speed)")
        if (uri != null) sheet.button("Share") {
            val send = Intent(Intent.ACTION_SEND).setType("video/mp4").putExtra(Intent.EXTRA_STREAM, uri)
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            startActivity(Intent.createChooser(send, "Share video"))
        }
        sheet.button("Done", primary = true).show()
    }

    /** The clip index under a timeline position and the offset into it. */
    private fun clipAt(ms: Long): Pair<Int, Long>? {
        var start = 0L
        state.clips.forEachIndexed { i, c ->
            if (ms < start + c.durationMs || i == state.clips.lastIndex) return i to (ms - start).coerceIn(0, c.durationMs)
            start += c.durationMs
        }
        return null
    }

    private fun startOf(index: Int) = state.clips.take(index).sumOf { it.durationMs }

    // ---- playback ---------------------------------------------------------------------------------------------------

    /** Sizes the preview canvas to the shape of the video that will be exported. */
    private fun fitStage() {
        val w = previewFrame.width
        val h = previewFrame.height
        if (w == 0 || h == 0) return
        val aspect = canvasRatio()
        val stageW = minOf(w.toFloat(), h * aspect).roundToInt()
        val stageH = (stageW / aspect).roundToInt()
        val current = stage.layoutParams
        if (current.width != stageW || current.height != stageH) {
            stage.post { stage.layoutParams = FrameLayout.LayoutParams(stageW, stageH, Gravity.CENTER) }
        }
    }

    private fun preparePlayer(c: TimelineClip, onReady: (MediaPlayer) -> Unit) {
        val p = player
        if (p != null && playerUri == c.uri) {
            // Still preparing: the new request replaces the old one.
            p.setOnPreparedListener { onReady(it) }
            if (playerReady) onReady(p)
            return
        }
        player?.release()
        playerUri = c.uri
        playerReady = false
        player = MediaPlayer().apply {
            setDataSource(this@EditorActivity, c.uri)
            surface?.let { setSurface(it) }
            setOnVideoSizeChangedListener { _, w, h -> stage.setMainVideoSize(w, h) }
            setOnPreparedListener { playerReady = true; onReady(it) }
            setOnErrorListener { _, _, _ -> toast("Can't play this video"); true }
            prepareAsync()
        }
    }

    private var playerReady = false

    private fun showFrameAt(ms: Long) {
        stage.setTime(ms, false)
        val (i, offset) = clipAt(ms) ?: run { player?.release(); player = null; playerUri = null; return }
        val c = state.clips[i]
        preparePlayer(c) { p ->
            playerReady = true
            if (playing) return@preparePlayer
            stage.setMainVideoSize(p.videoWidth, p.videoHeight)
            p.seekTo(c.sourceAt(offset), MediaPlayer.SEEK_CLOSEST)
        }
    }

    private fun play() {
        if (state.clips.isEmpty()) return
        var pos = timeline.positionMs
        if (pos >= state.totalMs - 50) pos = 0
        val (i, offset) = clipAt(pos) ?: return
        playing = true
        mixPending = !recorder.isRecording
        btnPlay.setImageResource(R.drawable.xoeris_pause)
        playClip(i, offset)
    }

    private fun playClip(index: Int, offset: Long) {
        if (!playing) return
        if (index > state.clips.lastIndex) { pause(); return }
        val c = state.clips[index]
        playingClipIndex = index
        preparePlayer(c) { p ->
            playerReady = true
            if (!playing) return@preparePlayer
            val volume = if (c.muted || recorder.isRecording) 0f else c.volume
            p.setVolume(volume, volume)
            p.seekTo(c.sourceAt(offset), MediaPlayer.SEEK_CLOSEST)
            // The pitch stays when the speed changes, as it does in the export.
            runCatching { p.playbackParams = PlaybackParams().setSpeed(c.speed).setPitch(1f) }
                .onFailure { Log.w("HIMAGINE", "This player cannot play at ${c.speed}x", it) }
            p.start()
            stage.setMainVideoSize(p.videoWidth, p.videoHeight)
            stage.setSlowMotion(c.speed < 1f && c.smooth)
            if (mixPending) {
                mixPending = false
                mixPlayer.play(addedAudio(), startOf(index) + offset, state.totalMs)
            }
            main.removeCallbacks(tick)
            main.post(tick)
        }
    }

    private val tick = object : Runnable {
        override fun run() {
            val p = player ?: return
            if (!playing || playingClipIndex !in state.clips.indices) return
            val c = state.clips[playingClipIndex]
            val inClip = ((p.currentPosition - c.sourceInMs).coerceAtLeast(0) / c.speed.toDouble()).toLong()
            if (inClip >= c.durationMs || !p.isPlaying && inClip > 0) {
                p.pause()
                playClip(playingClipIndex + 1, 0)
                return
            }
            val pos = startOf(playingClipIndex) + inClip
            timeline.setPosition(pos)
            stage.setTime(pos, true)
            updateTimecode(pos)
            main.postDelayed(this, 16)
        }
    }

    private fun pause() {
        val wasPlaying = playing
        playing = false
        mixPending = false
        mixPlayer.stop()
        main.removeCallbacks(tick)
        if (playerReady) player?.takeIf { it.isPlaying }?.pause()
        stage.setSlowMotion(false)
        if (wasPlaying) stage.setTime(timeline.positionMs, false)
        btnPlay.setImageResource(R.drawable.xoeris_play_arrow)
    }

    // ---- UI ---------------------------------------------------------------------------------------------------------

    private fun updateTimecode(ms: Long) {
        txtTimecode.text = "${TimelineView.formatMs(ms)} / ${TimelineView.formatMs(state.totalMs)}"
    }

    private fun setUpHeader() {
        header.setFixedCollapsed(true)
        header.setTitleBetweenSides(true)
        header.setTitleColor(Color.WHITE)
        header.smallTitle.textSize = 15f
        val d = resources.displayMetrics.density
        val back = ImageButton(this).apply {
            id = R.id.btnClose
            setImageResource(R.drawable.xoeris_arrow_back)
            imageTintList = ColorStateList.valueOf(Color.WHITE)
            setBackgroundResource(0)
            scaleType = ImageView.ScaleType.FIT_CENTER
            val pad = (10 * d).toInt()
            setPadding(pad, pad, pad, pad)
            contentDescription = "Close"
            setOnClickListener { close() }
        }
        header.addView(back, RelativeLayout.LayoutParams((44 * d).toInt(), (44 * d).toInt()).apply {
            addRule(RelativeLayout.ALIGN_PARENT_START)
            marginStart = (8 * d).toInt()
        })
        val actions = layoutInflater.inflate(R.layout.header_editor_actions, null)
        header.addView(actions, RelativeLayout.LayoutParams(-2, -2).apply {
            addRule(RelativeLayout.ALIGN_PARENT_END)
            marginEnd = (12 * d).toInt()
        })
    }

    private fun buildDock() {
        // A different set of tools starts on its first page; the same set keeps the page it is on.
        val showing = if (recorder.isRecording) "recording" else timeline.selectedId.toString()
        if (showing != dockFor) dock.setMenu(0) else dock.menu.clear()
        dockFor = showing
        toolActions.clear()
        addTools()
        // These are actions rather than destinations, so none of them stays highlighted.
        dock.setSelectedItemId(-2)
        dock.refresh()
    }

    private fun addTools() {
        if (recorder.isRecording) {
            tool("Stop", R.drawable.xoeris_stop_circle) { stopVoiceover() }
            return
        }
        val clip = selectedClip()
        val sound = selectedAudio()
        val layer = selectedLayer()
        if (clip == null && sound == null && layer == null) {
            tool("Edit", R.drawable.ic_cut) {
                clipAt(timeline.positionMs)?.let { timeline.selectedId = state.clips[it.first].id } ?: toast("Add a video first")
            }
            tool("Audio", R.drawable.xoeris_music) { addMusic() }
            tool("Voiceover", R.drawable.xoeris_mic) { toggleVoiceover() }
            tool("Text", R.drawable.ic_text) { addText() }
            tool("Overlay", R.drawable.ic_layers) { addOverlay() }
            tool("Effects", R.drawable.xoeris_ai_sparkle) { toast("Effects are coming soon") }
            tool("Captions", R.drawable.ic_caption) { toast("Captions are coming soon") }
            tool("Filters", R.drawable.xoeris_filter) { filtersPanel() }
            tool("Adjust", R.drawable.xoeris_tune) { adjustPanel() }
            tool("Ratio", xime.R.drawable.xoeris_fullscreen) { ratioPanel() }
            return
        }
        tool("Back", R.drawable.xoeris_arrow_back) { timeline.selectedId = null }
        if (layer?.kind == LayerKind.TEXT) tool("Edit text", R.drawable.ic_text) { editText() }
        if (sound == null) tool("Transform", xime.R.drawable.xoeris_fullscreen) { transformPanel() }
        if (sound == null) tool("Effects", R.drawable.ic_layers) { effectsDialog() }
        if (layer == null) tool("Voice", R.drawable.xoeris_mic) { voicePanel() }
        tool("Split", R.drawable.ic_split) { splitAtPlayhead() }
        tool("Delete", R.drawable.xoeris_delete) { deleteSelected() }
        tool("Duplicate", R.drawable.xoeris_content_copy) { duplicateSelected() }
        if (layer != null) {
            tool("Forward", R.drawable.ic_layers) { restack(1) }
            tool("Backward", R.drawable.ic_layers) { restack(-1) }
        }
        if (layer == null || layer.kind == LayerKind.VIDEO) {
            val muted = clip?.muted ?: sound?.muted ?: layer!!.muted
            tool(if (muted) "Unmute" else "Mute", if (muted) R.drawable.xoeris_volume_up else R.drawable.xoeris_volume_off) { toggleMuteSelected() }
            tool("Volume", R.drawable.xoeris_volume_down) { changeVolume() }
        }
        if (clip != null) {
            tool("Speed", R.drawable.xoeris_speed_1_00) { speedDialog() }
            tool("Filters", R.drawable.xoeris_filter) { filtersPanel() }
            tool("Adjust", R.drawable.xoeris_tune) { adjustPanel() }
            tool("Crop", xime.R.drawable.xoeris_fullscreen) { cropPanel() }
            tool("Combo", R.drawable.xoeris_ai_sparkle) { comboPanel() }
            tool("Reverse", R.drawable.ic_split) { repairClip(true, false, false) }
            tool("Stabilize", xime.R.drawable.xoeris_fullscreen) { repairClip(false, true, false) }
            tool("Deflicker", R.drawable.xoeris_tune) { repairClip(false, false, true) }
            tool("Mask", R.drawable.ic_layers) { lookPanel("Mask", true) }
            tool("Quality", R.drawable.xoeris_filter) { lookPanel("Video quality", false) }
            tool("Curve", R.drawable.xoeris_speed_1_00) { speedCurve() }
            tool("Replace", R.drawable.ic_layers) { replacingId = clip.id; pickReplacement.launch(arrayOf("video/*")) }
            tool("Freeze", R.drawable.ic_split) { freezeFrame() }
            tool("Extract audio", R.drawable.xoeris_music) { extractAudio() }
        }
    }

    private fun tool(label: String, icon: Int, onClick: () -> Unit) {
        toolActions.add(onClick)
        dock.menu.add(0, toolActions.size, toolActions.size, label).setIcon(icon)
    }

    private fun toast(msg: String) = Toast.makeText(this, msg, Toast.LENGTH_SHORT).show()

    override fun onPause() {
        super.onPause()
        stopVoiceover()
        pause()
        saveNow()
    }

    private fun close() {
        pause()
        saveNow()
        if (!CardMorpher.finish(this)) finish()
    }

    override fun onDestroy() {
        CardMorpher.release(this)
        exportCancel?.set(true)
        mixPlayer.stop()
        main.removeCallbacksAndMessages(null)
        player?.release()
        player = null
        stage.releasePlayers()
        worker.shutdownNow()
        super.onDestroy()
    }

    private companion object {
        val SPEEDS = floatArrayOf(0.25f, 0.5f, 0.75f, 1f, 1.5f, 2f, 3f, 4f)
    }
}
