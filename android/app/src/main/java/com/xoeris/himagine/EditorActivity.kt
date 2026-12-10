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

/**
 * Mobile video editor: imports videos, plays them back in sequence with sound on a TextureView, shows real filmstrips
 * on the timeline, and edits clips (split at playhead, delete, duplicate, mute) with undo and redo.
 */
class EditorActivity : AppCompatActivity() {

    private lateinit var surfaceView: TextureView
    private lateinit var still: ImageView
    private lateinit var emptyState: View
    private lateinit var timeline: TimelineView
    private lateinit var txtTimecode: TextView
    private lateinit var btnPlay: ImageButton
    private lateinit var dock: LinearLayout

    private var clips = listOf<TimelineClip>()
    private val undo = ArrayDeque<List<TimelineClip>>()
    private val redo = ArrayDeque<List<TimelineClip>>()
    private var nextId = 1L

    private var player: MediaPlayer? = null
    private var playerUri: Uri? = null
    private var surface: Surface? = null
    private var playing = false
    private var playingClipIndex = -1

    private val main = Handler(Looper.getMainLooper())
    private val worker = Executors.newSingleThreadExecutor()
    private val gold = Color.parseColor("#FFD600")

    private val pickVideos = registerForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
        if (uris.isNullOrEmpty()) return@registerForActivityResult
        uris.forEach { runCatching { contentResolver.takePersistableUriPermission(it, Intent.FLAG_GRANT_READ_URI_PERMISSION) } }
        importVideos(uris)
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
        findViewById<View>(R.id.btnExport).setOnClickListener { toast("Export on Android is the next step") }
        findViewById<View>(R.id.btnResolution).setOnClickListener { toast("1080P · 30fps") }
        findViewById<View>(R.id.btnFullscreen).setOnClickListener { toast("Fullscreen preview is coming soon") }
        findViewById<View>(R.id.btnUndo).setOnClickListener { undoRedo(undo, redo) }
        findViewById<View>(R.id.btnRedo).setOnClickListener { undoRedo(redo, undo) }
        emptyState.setOnClickListener { pickVideos.launch(arrayOf("video/*")) }
        btnPlay.setOnClickListener { if (playing) pause() else play() }

        surfaceView.surfaceTextureListener = object : TextureView.SurfaceTextureListener {
            override fun onSurfaceTextureAvailable(st: SurfaceTexture, w: Int, h: Int) {
                surface = Surface(st); player?.setSurface(surface)
            }
            override fun onSurfaceTextureSizeChanged(st: SurfaceTexture, w: Int, h: Int) = Unit
            override fun onSurfaceTextureDestroyed(st: SurfaceTexture): Boolean { surface?.release(); surface = null; return true }
            override fun onSurfaceTextureUpdated(st: SurfaceTexture) = Unit
        }

        timeline.onScrub = { ms -> if (playing) pause(); showFrameAt(ms); updateTimecode(ms) }
        timeline.onAddClip = { pickVideos.launch(arrayOf("video/*")) }
        timeline.onAddLane = { lane -> toast(if (lane == "audio") "Adding audio is coming soon" else "Adding text is coming soon") }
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

    private fun edit(newClips: List<TimelineClip>) {
        undo.addLast(clips); if (undo.size > 50) undo.removeFirst()
        redo.clear()
        apply(newClips)
    }

    private fun undoRedo(from: ArrayDeque<List<TimelineClip>>, to: ArrayDeque<List<TimelineClip>>) {
        val state = from.removeLastOrNull() ?: return
        to.addLast(clips)
        apply(state)
    }

    private fun apply(newClips: List<TimelineClip>) {
        pause()
        clips = newClips
        timeline.clips = newClips
        if (timeline.selectedId != null && newClips.none { it.id == timeline.selectedId }) timeline.selectedId = null
        refreshEmptyState()
        buildDock()
        showFrameAt(timeline.positionMs)
        updateTimecode(timeline.positionMs)
    }

    private fun selected() = clips.firstOrNull { it.id == timeline.selectedId }

    private fun splitAtPlayhead() {
        val (i, offset) = clipAt(timeline.positionMs) ?: return
        val c = clips[i]
        if (offset < 100 || c.durationMs - offset < 100) { toast("Move the playhead inside the clip to split"); return }
        val left = c.copy(durationMs = offset)
        val right = c.copy(id = nextId++, sourceInMs = c.sourceInMs + offset, durationMs = c.durationMs - offset)
        edit(clips.toMutableList().apply { set(i, left); add(i + 1, right) })
        timeline.selectedId = right.id
    }

    private fun deleteSelected() {
        val c = selected() ?: return
        edit(clips.filter { it.id != c.id })
    }

    private fun duplicateSelected() {
        val c = selected() ?: return
        val i = clips.indexOf(c)
        edit(clips.toMutableList().apply { add(i + 1, c.copy(id = nextId++)) })
    }

    private fun toggleMuteSelected() {
        val c = selected() ?: return
        edit(clips.map { if (it.id == c.id) it.copy(muted = !it.muted) else it })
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
            p.setVolume(if (c.muted) 0f else 1f, if (c.muted) 0f else 1f)
            p.seekTo(c.sourceInMs + offset, MediaPlayer.SEEK_CLOSEST)
            p.start()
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
        val sel = selected()
        if (sel == null) {
            tool("Edit", R.drawable.ic_cut) {
                clipAt(timeline.positionMs)?.let { timeline.selectedId = clips[it.first].id } ?: toast("Add a video first")
            }
            tool("Audio", R.drawable.xoeris_music) { toast("Audio is coming soon") }
            tool("Text", R.drawable.ic_text) { toast("Text is coming soon") }
            tool("Effects", R.drawable.xoeris_ai_sparkle) { toast("Effects are coming soon") }
            tool("Overlay", R.drawable.ic_layers) { toast("Overlay is coming soon") }
            tool("Captions", R.drawable.ic_caption) { toast("Captions are coming soon") }
            tool("Filters", R.drawable.xoeris_filter) { toast("Filters are coming soon") }
            tool("Adjust", R.drawable.xoeris_tune) { toast("Adjust is coming soon") }
        } else {
            tool("Back", R.drawable.xoeris_arrow_back, tint = Color.WHITE) { timeline.selectedId = null }
            tool("Split", R.drawable.ic_split) { splitAtPlayhead() }
            tool("Delete", R.drawable.xoeris_delete) { deleteSelected() }
            tool("Duplicate", R.drawable.xoeris_content_copy) { duplicateSelected() }
            tool(if (sel.muted) "Unmute" else "Mute", if (sel.muted) R.drawable.xoeris_volume_up else R.drawable.xoeris_volume_off) { toggleMuteSelected() }
            tool("Speed", R.drawable.xoeris_speed_1_00) { toast("Speed is coming soon") }
            tool("Volume", R.drawable.xoeris_volume_down) { toast("Volume is coming soon") }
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
        pause()
    }

    override fun onDestroy() {
        main.removeCallbacksAndMessages(null)
        player?.release()
        player = null
        worker.shutdownNow()
        super.onDestroy()
    }
}
