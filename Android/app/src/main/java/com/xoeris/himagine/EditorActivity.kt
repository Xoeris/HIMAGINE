package com.xoeris.himagine

import android.content.Intent
import android.content.res.ColorStateList
import android.graphics.Bitmap
import android.graphics.Color
import android.graphics.SurfaceTexture
import android.media.MediaMetadataRetriever
import android.media.MediaPlayer
import android.net.Uri
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.provider.OpenableColumns
import android.view.Gravity
import android.view.Surface
import android.view.TextureView
import android.view.View
import android.widget.FrameLayout
import android.widget.ImageButton
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AppCompatActivity
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.updatePadding
import java.util.concurrent.Executors
import android.Manifest
import android.content.ContentValues
import android.content.pm.PackageManager
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import android.util.Log
import android.view.WindowManager
import android.widget.ProgressBar
import android.widget.SeekBar
import androidx.appcompat.app.AlertDialog
import xime.studio.AudioSegment
import xime.studio.MixPlayer
import xime.studio.TimelineExporter
import xime.studio.VideoSegment
import xime.studio.VoiceRecorder
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.concurrent.CancellationException
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.math.roundToInt

/**
 * Mobile video editor: imports videos, plays them back in sequence with sound on a TextureView, shows real filmstrips
 * on the timeline, edits clips (split at playhead, delete, duplicate, mute, volume) with undo and redo, adds music and
 * voiceover, and exports an MP4. Export, the added audio and recording come from XIME.Studio.
 */
class EditorActivity : AppCompatActivity() {

    private lateinit var surfaceView: TextureView
    private lateinit var still: ImageView
    private lateinit var emptyState: View
    private lateinit var timeline: TimelineView
    private lateinit var txtTimecode: TextView
    private lateinit var btnPlay: ImageButton
    private lateinit var dock: LinearLayout

    private data class Project(val clips: List<TimelineClip>, val audio: List<AudioClip>)

    private var clips = listOf<TimelineClip>()
    private var audio = listOf<AudioClip>()
    private val undo = ArrayDeque<Project>()
    private val redo = ArrayDeque<Project>()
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
    private val gold = Color.parseColor("#FFD600")

    private val pickVideos = registerForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
        if (uris.isNullOrEmpty()) return@registerForActivityResult
        uris.forEach { runCatching { contentResolver.takePersistableUriPermission(it, Intent.FLAG_GRANT_READ_URI_PERMISSION) } }
        importVideos(uris)
    }

    private val pickMusic = registerForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri == null) return@registerForActivityResult
        runCatching { contentResolver.takePersistableUriPermission(uri, Intent.FLAG_GRANT_READ_URI_PERMISSION) }
        importMusic(uri)
    }

    private val askMicrophone = registerForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted) startVoiceover() else toast("Allow the microphone to record a voiceover")
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        WindowCompat.setDecorFitsSystemWindows(window, false)
        setContentView(R.layout.activity_editor)

        surfaceView = findViewById(R.id.previewSurface)
        still = findViewById(R.id.previewStill)
        emptyState = findViewById(R.id.emptyState)
        timeline = findViewById(R.id.timelineView)
        txtTimecode = findViewById(R.id.txtTimecode)
        btnPlay = findViewById(R.id.btnPlay)
        dock = findViewById(R.id.toolDock)

        val root = findViewById<View>(R.id.editorRoot)
        ViewCompat.setOnApplyWindowInsetsListener(root) { v, insets ->
            val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars())
            v.updatePadding(top = bars.top, bottom = bars.bottom)
            WindowInsetsCompat.CONSUMED
        }

        findViewById<TextView>(R.id.txtProjectName).text = intent.getStringExtra("project_name") ?: "New project"
        findViewById<View>(R.id.btnClose).setOnClickListener { finish() }
        findViewById<View>(R.id.btnExport).setOnClickListener { export() }
        findViewById<View>(R.id.btnResolution).setOnClickListener { toast("1080P · 30fps") }
        findViewById<View>(R.id.btnFullscreen).setOnClickListener { toast("Fullscreen preview is coming soon") }
        findViewById<View>(R.id.btnUndo).setOnClickListener { undoRedo(undo, redo) }
        findViewById<View>(R.id.btnRedo).setOnClickListener { undoRedo(redo, undo) }
        emptyState.setOnClickListener { pickVideos.launch(arrayOf("video/*")) }
        btnPlay.setOnClickListener {
            if (recorder.isRecording) stopVoiceover() else if (playing) pause() else play()
        }

        surfaceView.surfaceTextureListener = object : TextureView.SurfaceTextureListener {
            override fun onSurfaceTextureAvailable(st: SurfaceTexture, w: Int, h: Int) {
                surface = Surface(st); player?.setSurface(surface)
            }
            override fun onSurfaceTextureSizeChanged(st: SurfaceTexture, w: Int, h: Int) = Unit
            override fun onSurfaceTextureDestroyed(st: SurfaceTexture): Boolean { surface?.release(); surface = null; return true }
            override fun onSurfaceTextureUpdated(st: SurfaceTexture) = Unit
        }

        timeline.onScrub = { ms -> if (playing) pause(); showFrameAt(ms); updateTimecode(ms) }
        timeline.onAudioMoved = { id, start -> edit(newAudio = audio.map { if (it.id == id) it.copy(startMs = start) else it }) }
        timeline.onAddClip = { pickVideos.launch(arrayOf("video/*")) }
        timeline.onAddLane = { lane -> if (lane == "audio") addMusic() else toast("Adding text is coming soon") }
        timeline.onSelectionChanged = { buildDock() }

        buildDock()
        updateTimecode(0)
        refreshEmptyState()
        if (savedInstanceState == null) pickVideos.launch(arrayOf("video/*"))
    }

    // ---- import -----------------------------------------------------------------------------------------------------

    private fun importVideos(uris: List<Uri>) {
        worker.execute {
            val added = uris.mapNotNull { uri ->
                runCatching {
                    MediaMetadataRetriever().use { r ->
                        r.setDataSource(this, uri)
                        val dur = r.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLongOrNull() ?: return@mapNotNull null
                        TimelineClip(nextId++, uri, displayName(uri), 0, dur, dur)
                    }
                }.getOrNull()
            }
            main.post {
                if (added.isEmpty()) { toast("Couldn't read that video"); return@post }
                edit(clips + added)
                added.map { it.uri }.distinct().forEach { loadThumbs(it) }
                showFrameAt(timeline.positionMs)
            }
        }
    }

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
            main.post { timeline.thumbs[uri] = frames; timeline.invalidate() }
        }
    }

    // ---- editing ----------------------------------------------------------------------------------------------------

    private fun edit(newClips: List<TimelineClip> = clips, newAudio: List<AudioClip> = audio) {
        undo.addLast(Project(clips, audio)); if (undo.size > 50) undo.removeFirst()
        redo.clear()
        apply(Project(newClips, newAudio))
    }

    private fun undoRedo(from: ArrayDeque<Project>, to: ArrayDeque<Project>) {
        if (recorder.isRecording) return
        val state = from.removeLastOrNull() ?: return
        to.addLast(Project(clips, audio))
        apply(state)
    }

    private fun apply(project: Project) {
        pause()
        clips = project.clips
        audio = project.audio
        timeline.clips = clips
        timeline.audioClips = audio
        val sel = timeline.selectedId
        if (sel != null && clips.none { it.id == sel } && audio.none { it.id == sel }) timeline.selectedId = null
        refreshEmptyState()
        buildDock()
        showFrameAt(timeline.positionMs)
        updateTimecode(timeline.positionMs)
    }

    private fun selected() = clips.firstOrNull { it.id == timeline.selectedId }

    private fun selectedAudio() = audio.firstOrNull { it.id == timeline.selectedId }

    private fun splitAtPlayhead() {
        selectedAudio()?.let { a ->
            val offset = timeline.positionMs - a.startMs
            if (offset < 100 || a.durationMs - offset < 100) { toast("Move the playhead inside the clip to split"); return }
            val right = a.copy(id = nextId++, startMs = a.startMs + offset, sourceInMs = a.sourceInMs + offset,
                durationMs = a.durationMs - offset)
            edit(newAudio = audio.flatMap { if (it.id == a.id) listOf(a.copy(durationMs = offset), right) else listOf(it) })
            timeline.selectedId = right.id
            return
        }
        val (i, offset) = clipAt(timeline.positionMs) ?: return
        val c = clips[i]
        if (offset < 100 || c.durationMs - offset < 100) { toast("Move the playhead inside the clip to split"); return }
        val left = c.copy(durationMs = offset)
        val right = c.copy(id = nextId++, sourceInMs = c.sourceInMs + offset, durationMs = c.durationMs - offset)
        edit(clips.toMutableList().apply { set(i, left); add(i + 1, right) })
        timeline.selectedId = right.id
    }

    private fun deleteSelected() {
        val id = timeline.selectedId ?: return
        edit(clips.filter { it.id != id }, audio.filter { it.id != id })
    }

    private fun duplicateSelected() {
        selectedAudio()?.let { a ->
            edit(newAudio = audio + a.copy(id = nextId++, startMs = a.startMs + a.durationMs))
            return
        }
        val c = selected() ?: return
        val i = clips.indexOf(c)
        edit(clips.toMutableList().apply { add(i + 1, c.copy(id = nextId++)) })
    }

    private fun toggleMuteSelected() {
        val id = timeline.selectedId ?: return
        edit(clips.map { if (it.id == id) it.copy(muted = !it.muted) else it },
            audio.map { if (it.id == id) it.copy(muted = !it.muted) else it })
    }

    /** Asks for the selected clip's volume; setting one also unmutes it. */
    private fun changeVolume() {
        val id = timeline.selectedId ?: return
        val current = selected()?.volume ?: selectedAudio()?.volume ?: return
        val label = TextView(this).apply { gravity = Gravity.CENTER; textSize = 16f }
        val bar = SeekBar(this).apply { max = 100; progress = (current * 100).roundToInt() }
        label.text = "${bar.progress}%"
        bar.setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
            override fun onProgressChanged(s: SeekBar, p: Int, fromUser: Boolean) { label.text = "$p%" }
            override fun onStartTrackingTouch(s: SeekBar) = Unit
            override fun onStopTrackingTouch(s: SeekBar) = Unit
        })
        AlertDialog.Builder(this)
            .setTitle("Volume")
            .setView(dialogColumn(label, bar))
            .setNegativeButton("Cancel", null)
            .setPositiveButton("OK") { _, _ ->
                val v = bar.progress / 100f
                edit(clips.map { if (it.id == id) it.copy(volume = v, muted = false) else it },
                    audio.map { if (it.id == id) it.copy(volume = v, muted = false) else it })
            }
            .show()
    }

    private fun dialogColumn(vararg views: View) = LinearLayout(this).apply {
        orientation = LinearLayout.VERTICAL
        val pad = (24 * resources.displayMetrics.density).toInt()
        setPadding(pad, pad / 2, pad, 0)
        views.forEach { addView(it, LinearLayout.LayoutParams(-1, -2)) }
    }

    // ---- music and voiceover ----------------------------------------------------------------------------------------

    private fun addMusic() {
        if (clips.isEmpty()) { toast("Add a video first"); return }
        pause()
        pickMusic.launch(arrayOf("audio/*"))
    }

    private fun importMusic(uri: Uri) {
        worker.execute {
            val duration = runCatching {
                val r = MediaMetadataRetriever()
                try {
                    r.setDataSource(this, uri)
                    r.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLongOrNull()
                } finally {
                    r.release()
                }
            }.getOrNull()
            val name = runCatching { displayName(uri) }.getOrDefault("Audio")
            main.post {
                if (duration == null || duration <= 0) { toast("Couldn't read that audio file"); return@post }
                val start = timeline.positionMs.coerceAtMost((timeline.totalMs - 100).coerceAtLeast(0))
                // As long as the file, but not past the end of the video.
                val length = minOf(duration, (timeline.totalMs - start).coerceAtLeast(100))
                val clip = AudioClip(nextId++, uri, name, start, 0, length, duration)
                edit(newAudio = audio + clip)
                timeline.selectedId = clip.id
            }
        }
    }

    private fun toggleVoiceover() {
        if (recorder.isRecording) { stopVoiceover(); return }
        if (clips.isEmpty()) { toast("Add a video first"); return }
        if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED) startVoiceover()
        else askMicrophone.launch(Manifest.permission.RECORD_AUDIO)
    }

    /** Records from the playhead while the video plays silently, so the microphone only hears the voice. */
    private fun startVoiceover() {
        pause()
        val file = File(filesDir, "voiceover-${System.currentTimeMillis()}.m4a")
        try {
            recorder.start(file)
        } catch (e: Exception) {
            toast("Couldn't start recording")
            return
        }
        recordingFile = file
        recordingStartMs = if (timeline.positionMs >= timeline.totalMs - 50) 0 else timeline.positionMs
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
        val number = audio.count { it.voice } + 1
        edit(newAudio = audio + AudioClip(nextId++, Uri.fromFile(file), "Voiceover $number", recordingStartMs, 0,
            length, length, voice = true))
    }

    private fun addedAudio() = audio.filter { !it.muted }
        .map { AudioSegment(it.uri, it.startMs, it.sourceInMs, it.durationMs, it.volume) }

    // ---- export -----------------------------------------------------------------------------------------------------

    private fun export() {
        if (recorder.isRecording) stopVoiceover()
        if (clips.isEmpty()) { toast("Add a video first"); return }
        if (exportCancel != null) return
        pause()
        // Frees the preview's video decoder for the export.
        player?.release(); player = null; playerUri = null

        val video = clips.map { VideoSegment(it.uri, it.sourceInMs, it.durationMs, if (it.muted) 0f else it.volume) }
        val added = addedAudio()
        val cancel = AtomicBoolean(false)
        exportCancel = cancel
        val bar = ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal).apply { max = 1000 }
        val label = TextView(this).apply { text = "0%" }
        val dialog = AlertDialog.Builder(this)
            .setTitle("Exporting video")
            .setView(dialogColumn(bar, label))
            .setCancelable(false)
            .setNegativeButton("Cancel") { _, _ -> cancel.set(true) }
            .show()
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)

        val app = applicationContext
        val fileName = "HIMAGINE_${SimpleDateFormat("yyyyMMdd_HHmmss", Locale.US).format(Date())}.mp4"
        Thread {
            val temp = File(cacheDir, fileName)
            val result = runCatching {
                val options = TimelineExporter.Options()
                if (isPortrait(video.first().uri)) { options.width = 1080; options.height = 1920 }
                var shown = -1
                TimelineExporter(app).export(video, added, temp, options, { f ->
                    val step = (f * 1000).toInt()
                    if (step != shown) {
                        shown = step
                        main.post { bar.progress = step; label.text = "${step / 10}%" }
                    }
                }, cancel)
                publish(temp, fileName)
            }
            temp.delete()
            main.post {
                exportCancel = null
                if (isDestroyed) return@post
                window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                dialog.dismiss()
                showFrameAt(timeline.positionMs)
                result.onSuccess { exported(it) }.onFailure { e ->
                    if (e is CancellationException) toast("Export cancelled")
                    else {
                        Log.e("HIMAGINE", "Export failed", e)
                        AlertDialog.Builder(this).setTitle("Export failed").setMessage(e.message ?: e.toString())
                            .setPositiveButton("OK", null).show()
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

    private fun exported(result: Pair<Uri?, String>) {
        val (uri, where) = result
        val dialog = AlertDialog.Builder(this).setTitle("Video saved").setMessage(where).setPositiveButton("Done", null)
        if (uri != null) dialog.setNeutralButton("Share") { _, _ ->
            val send = Intent(Intent.ACTION_SEND).setType("video/mp4").putExtra(Intent.EXTRA_STREAM, uri)
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            startActivity(Intent.createChooser(send, "Share video"))
        }
        dialog.show()
    }

    /** The clip index under a timeline position and the offset into it. */
    private fun clipAt(ms: Long): Pair<Int, Long>? {
        var start = 0L
        clips.forEachIndexed { i, c ->
            if (ms < start + c.durationMs || i == clips.lastIndex) return i to (ms - start).coerceIn(0, c.durationMs)
            start += c.durationMs
        }
        return null
    }

    private fun startOf(index: Int) = clips.take(index).sumOf { it.durationMs }

    // ---- playback ---------------------------------------------------------------------------------------------------

    private fun preparePlayer(c: TimelineClip, onReady: (MediaPlayer) -> Unit) {
        val p = player
        if (p != null && playerUri == c.uri) { onReady(p); return }
        player?.release()
        playerUri = c.uri
        player = MediaPlayer().apply {
            setDataSource(this@EditorActivity, c.uri)
            surface?.let { setSurface(it) }
            setOnVideoSizeChangedListener { _, w, h -> fitSurface(w, h) }
            setOnPreparedListener { onReady(it) }
            setOnErrorListener { _, _, _ -> toast("Can't play this video"); true }
            prepareAsync()
        }
    }

    private fun fitSurface(w: Int, h: Int) {
        if (w == 0 || h == 0) return
        val frame = findViewById<FrameLayout>(R.id.previewFrame)
        val scale = minOf(frame.width / w.toFloat(), frame.height / h.toFloat())
        surfaceView.layoutParams = FrameLayout.LayoutParams((w * scale).toInt(), (h * scale).toInt(), Gravity.CENTER)
    }

    private fun showFrameAt(ms: Long) {
        val (i, offset) = clipAt(ms) ?: run { player?.release(); player = null; playerUri = null; return }
        val c = clips[i]
        preparePlayer(c) { p ->
            p.seekTo(c.sourceInMs + offset, MediaPlayer.SEEK_CLOSEST)
            still.visibility = View.GONE
        }
    }

    private fun play() {
        if (clips.isEmpty()) return
        var pos = timeline.positionMs
        if (pos >= timeline.totalMs - 50) pos = 0
        val (i, offset) = clipAt(pos) ?: return
        playing = true
        mixPending = !recorder.isRecording
        btnPlay.setImageResource(R.drawable.xoeris_pause)
        playClip(i, offset)
    }

    private fun playClip(index: Int, offset: Long) {
        if (!playing) return
        if (index > clips.lastIndex) { pause(); return }
        val c = clips[index]
        playingClipIndex = index
        preparePlayer(c) { p ->
            if (!playing) return@preparePlayer
            val volume = if (c.muted || recorder.isRecording) 0f else c.volume
            p.setVolume(volume, volume)
            p.seekTo(c.sourceInMs + offset, MediaPlayer.SEEK_CLOSEST)
            p.start()
            if (mixPending) {
                mixPending = false
                mixPlayer.play(addedAudio(), startOf(index) + offset, timeline.totalMs)
            }
            main.removeCallbacks(tick)
            main.post(tick)
        }
    }

    private val tick = object : Runnable {
        override fun run() {
            val p = player ?: return
            if (!playing || playingClipIndex !in clips.indices) return
            val c = clips[playingClipIndex]
            val inClip = (p.currentPosition - c.sourceInMs).coerceAtLeast(0)
            if (inClip >= c.durationMs || !p.isPlaying && inClip > 0) {
                p.pause()
                playClip(playingClipIndex + 1, 0)
                return
            }
            val pos = startOf(playingClipIndex) + inClip
            timeline.setPosition(pos)
            updateTimecode(pos)
            main.postDelayed(this, 16)
        }
    }

    private fun pause() {
        playing = false
        mixPending = false
        mixPlayer.stop()
        main.removeCallbacks(tick)
        player?.takeIf { it.isPlaying }?.pause()
        btnPlay.setImageResource(R.drawable.xoeris_play_arrow)
    }

    // ---- UI ---------------------------------------------------------------------------------------------------------

    private fun updateTimecode(ms: Long) {
        txtTimecode.text = "${TimelineView.formatMs(ms)} / ${TimelineView.formatMs(timeline.totalMs)}"
    }

    private fun refreshEmptyState() {
        emptyState.visibility = if (clips.isEmpty()) View.VISIBLE else View.GONE
    }

    private fun buildDock() {
        dock.removeAllViews()
        if (recorder.isRecording) {
            tool("Stop", R.drawable.xoeris_stop_circle, tint = Color.parseColor("#FF5252")) { stopVoiceover() }
            return
        }
        val video = selected()
        val sound = selectedAudio()
        if (video == null && sound == null) {
            tool("Edit", R.drawable.ic_cut) {
                clipAt(timeline.positionMs)?.let { timeline.selectedId = clips[it.first].id } ?: toast("Add a video first")
            }
            tool("Audio", R.drawable.xoeris_music) { addMusic() }
            tool("Voiceover", R.drawable.xoeris_mic) { toggleVoiceover() }
            tool("Text", R.drawable.ic_text) { toast("Text is coming soon") }
            tool("Effects", R.drawable.xoeris_ai_sparkle) { toast("Effects are coming soon") }
            tool("Overlay", R.drawable.ic_layers) { toast("Overlay is coming soon") }
            tool("Captions", R.drawable.ic_caption) { toast("Captions are coming soon") }
            tool("Filters", R.drawable.xoeris_filter) { toast("Filters are coming soon") }
            tool("Adjust", R.drawable.xoeris_tune) { toast("Adjust is coming soon") }
        } else {
            val muted = video?.muted ?: sound!!.muted
            tool("Back", R.drawable.xoeris_arrow_back, tint = Color.WHITE) { timeline.selectedId = null }
            tool("Split", R.drawable.ic_split) { splitAtPlayhead() }
            tool("Delete", R.drawable.xoeris_delete) { deleteSelected() }
            tool("Duplicate", R.drawable.xoeris_content_copy) { duplicateSelected() }
            tool(if (muted) "Unmute" else "Mute", if (muted) R.drawable.xoeris_volume_up else R.drawable.xoeris_volume_off) { toggleMuteSelected() }
            tool("Volume", R.drawable.xoeris_volume_down) { changeVolume() }
            if (video != null) tool("Speed", R.drawable.xoeris_speed_1_00) { toast("Speed is coming soon") }
        }
    }

    private fun tool(label: String, icon: Int, tint: Int = gold, onClick: () -> Unit) {
        val d = resources.displayMetrics.density
        val item = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.CENTER
            setPadding((6 * d).toInt(), (4 * d).toInt(), (6 * d).toInt(), (4 * d).toInt())
            setBackgroundResource(android.R.drawable.list_selector_background)
            background = null
            isClickable = true
            setOnClickListener { onClick() }
        }
        item.addView(ImageView(this).apply { setImageResource(icon); imageTintList = ColorStateList.valueOf(tint) },
            LinearLayout.LayoutParams((24 * d).toInt(), (24 * d).toInt()))
        item.addView(TextView(this).apply { text = label; textSize = 11f; setTextColor(0xE6FFFFFF.toInt()) },
            LinearLayout.LayoutParams(-2, -2).apply { topMargin = (4 * d).toInt() })
        dock.addView(item, LinearLayout.LayoutParams((68 * d).toInt(), -2))
    }

    private fun toast(msg: String) = Toast.makeText(this, msg, Toast.LENGTH_SHORT).show()

    override fun onPause() {
        super.onPause()
        stopVoiceover()
        pause()
    }

    override fun onDestroy() {
        exportCancel?.set(true)
        mixPlayer.stop()
        main.removeCallbacksAndMessages(null)
        player?.release()
        player = null
        worker.shutdownNow()
        super.onDestroy()
    }
}
