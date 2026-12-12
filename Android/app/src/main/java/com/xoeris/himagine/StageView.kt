package com.xoeris.himagine

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.ImageDecoder
import android.graphics.Paint
import android.graphics.SurfaceTexture
import android.media.MediaPlayer
import android.net.Uri
import android.os.Build
import android.util.AttributeSet
import android.view.HapticFeedbackConstants
import android.view.MotionEvent
import android.view.Surface
import android.view.TextureView
import android.view.View
import android.view.ViewGroup
import android.widget.FrameLayout
import android.widget.ImageView
import hlib.imaging.Transition
import xime.studio.Placement
import xime.studio.SlowMotionView
import xime.studio.TextBitmap
import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.roundToInt
import kotlin.math.sin

/**
 * The preview canvas: the main video with every layer over it, placed by the same rule the exporter uses. Tap an item
 * to select it, drag to move it, pinch to resize and twist to rotate.
 */
@SuppressLint("ViewConstructor", "ClickableViewAccessibility")
class StageView @JvmOverloads constructor(context: Context, attrs: AttributeSet? = null) : FrameLayout(context, attrs) {

    val mainSurface = TextureView(context)
    /** In-between frames over the main video while it plays slowed down. */
    private val slowMotion = SlowMotionView(context, mainSurface)
    private var mainSize = 0 to 0
    /** Canvas-sized parents, so a transition can move an item anywhere on the canvas. */
    private val mainHolder = FrameLayout(context)
    private val effects = StageEffects(this)

    /** One layer on screen. */
    private inner class Shown(var layer: Layer) {
        var view: View? = null
        val holder = FrameLayout(context)
        var contentW = 0
        var contentH = 0
        var player: MediaPlayer? = null
        var ready = false
        var surface: Surface? = null

        fun release() {
            player?.release(); player = null; ready = false
            surface?.release(); surface = null
        }
    }

    private val shown = LinkedHashMap<Long, Shown>()
    private val pictures = HashMap<Uri, Bitmap>()
    private var timeline = Timeline()
    private var timeMs = 0L
    private var playing = false

    var selectedId: Long? = null
        set(value) { field = value; outline.invalidate() }
    var onSelect: ((Long?) -> Unit)? = null
    /** A gesture finished: the item (a layer or main clip) and its new placement. */
    var onTransform: ((Long, Xform) -> Unit)? = null
    /** The magnet: gestures catch on the centre, the edges, every 45 degrees and the fitted size. */
    var snapping = true
    private var guides: Snap.Result? = null

    private val outlinePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#38BDF8"); style = Paint.Style.STROKE
        strokeWidth = 2f * resources.displayMetrics.density
    }
    private val guidePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#40E0FF"); strokeWidth = 1.5f * resources.displayMetrics.density
    }
    private val outline = object : View(context) {
        override fun onDraw(canvas: Canvas) {
            guides?.let { g ->
                g.guideX?.let { val x = (it * width).coerceIn(1f, width - 1f); canvas.drawLine(x, 0f, x, height.toFloat(), guidePaint) }
                g.guideY?.let { val y = (it * height).coerceIn(1f, height - 1f); canvas.drawLine(0f, y, width.toFloat(), y, guidePaint) }
            }
            val id = selectedId ?: return
            val box = boxOf(id) ?: return
            canvas.save()
            canvas.translate(box.cx, box.cy)
            canvas.rotate(box.rotation)
            canvas.drawRect(-box.w / 2, -box.h / 2, box.w / 2, box.h / 2, outlinePaint)
            canvas.restore()
        }
    }

    init {
        setBackgroundColor(Color.BLACK)
        clipChildren = true
        clipToPadding = true
        mainHolder.addView(mainSurface, LayoutParams(1, 1))
        mainHolder.addView(slowMotion, LayoutParams(1, 1))
        addView(mainHolder, LayoutParams(-1, -1))
        addView(outline, LayoutParams(-1, -1))
    }

    /** Size of the picture inside the main video, as the player reports it (already upright). */
    fun setMainVideoSize(w: Int, h: Int) {
        mainSize = w to h
        place()
    }

    fun setSlowMotion(on: Boolean) = slowMotion.setActive(on)

    /** The main video showed a new frame. */
    fun onMainFrame() = slowMotion.onFrame(mainSize.first, mainSize.second)

    fun setContent(value: Timeline) {
        timeline = value
        val wanted = value.layers.associateBy { it.id }
        shown.keys.filter { it !in wanted }.forEach { id ->
            val old = shown.remove(id)!!
            old.release()
            removeView(old.holder)
        }
        for (layer in value.layers) {
            val current = shown[layer.id]
            if (current == null) {
                shown[layer.id] = Shown(layer).also { build(it) }
            } else {
                val redraw = current.layer.text != layer.text || current.layer.color != layer.color
                current.layer = layer
                if (redraw) paintText(current)
            }
        }
        // Draw order follows the list; the selection outline stays on top.
        value.layers.forEach { shown[it.id]?.holder?.bringToFront() }
        outline.bringToFront()
        place()
        setTime(timeMs, playing)
    }

    private fun build(s: Shown) {
        val layer = s.layer
        when (layer.kind) {
            LayerKind.TEXT -> {
                s.view = ImageView(context).apply { scaleType = ImageView.ScaleType.FIT_XY }
                paintText(s)
            }
            LayerKind.IMAGE -> {
                val bitmap = picture(layer.uri!!)
                s.view = ImageView(context).apply { scaleType = ImageView.ScaleType.FIT_XY; setImageBitmap(bitmap) }
                s.contentW = bitmap?.width ?: 0
                s.contentH = bitmap?.height ?: 0
            }
            LayerKind.VIDEO -> {
                val texture = TextureView(context)
                s.view = texture
                texture.surfaceTextureListener = object : TextureView.SurfaceTextureListener {
                    override fun onSurfaceTextureAvailable(st: SurfaceTexture, w: Int, h: Int) {
                        s.surface = Surface(st)
                        openPlayer(s)
                    }
                    override fun onSurfaceTextureSizeChanged(st: SurfaceTexture, w: Int, h: Int) = Unit
                    override fun onSurfaceTextureDestroyed(st: SurfaceTexture): Boolean { s.release(); return true }
                    override fun onSurfaceTextureUpdated(st: SurfaceTexture) = Unit
                }
            }
        }
        s.holder.addView(s.view, LayoutParams(1, 1))
        addView(s.holder, LayoutParams(-1, -1))
    }

    private fun paintText(s: Shown) {
        val bitmap = TextBitmap.render(s.layer.text, s.layer.color)
        (s.view as? ImageView)?.setImageBitmap(bitmap)
        s.contentW = bitmap.width
        s.contentH = bitmap.height
    }

    /** Decodes a picture at a size the canvas can use, or null if it can no longer be read. */
    fun picture(uri: Uri): Bitmap? = pictures[uri] ?: runCatching {
        if (Build.VERSION.SDK_INT >= 28) {
            ImageDecoder.decodeBitmap(ImageDecoder.createSource(context.contentResolver, uri)) { decoder, info, _ ->
                decoder.allocator = ImageDecoder.ALLOCATOR_SOFTWARE
                val longest = max(info.size.width, info.size.height)
                if (longest > 2048) decoder.setTargetSampleSize((longest + 2047) / 2048)
            }
        } else {
            context.contentResolver.openInputStream(uri)!!.use {
                android.graphics.BitmapFactory.decodeStream(it, null,
                    android.graphics.BitmapFactory.Options().apply { inSampleSize = 2 })!!
            }
        }
    }.getOrNull()?.also { pictures[uri] = it }

    private fun openPlayer(s: Shown) {
        val uri = s.layer.uri ?: return
        val surface = s.surface ?: return
        runCatching {
            s.player = MediaPlayer().apply {
                setDataSource(context, uri)
                setSurface(surface)
                // The mixer plays every added sound, including this video's.
                setVolume(0f, 0f)
                setOnVideoSizeChangedListener { _, w, h -> s.contentW = w; s.contentH = h; place() }
                setOnPreparedListener { s.ready = true; sync(s, force = true) }
                prepareAsync()
            }
        }
    }

    /** Shows the layers that exist at this time and keeps video layers on the right frame. */
    fun setTime(ms: Long, isPlaying: Boolean) {
        val jumped = abs(ms - timeMs) > 500 || isPlaying != playing
        timeMs = ms
        playing = isPlaying
        for (s in shown.values) {
            s.view?.alpha = if (visible(s.layer)) s.layer.transform.opacity else 0f
            if (s.layer.kind == LayerKind.VIDEO) sync(s, force = jumped)
        }
        place()
    }

    private fun visible(l: Layer) = timeMs >= l.startMs && timeMs < l.startMs + l.durationMs

    private fun sync(s: Shown, force: Boolean) {
        val p = s.player ?: return
        if (!s.ready) return
        val on = visible(s.layer)
        val want = (s.layer.sourceInMs + (timeMs - s.layer.startMs)).coerceAtLeast(s.layer.sourceInMs)
        if (playing && on) {
            if (!p.isPlaying) { p.seekTo(want, MediaPlayer.SEEK_CLOSEST); p.start() }
        } else {
            if (p.isPlaying) p.pause()
            if (on || force) p.seekTo(want, MediaPlayer.SEEK_CLOSEST)
        }
    }

    fun releasePlayers() {
        slowMotion.release()
        shown.values.forEach { it.release() }
    }

    /** Re-opens video layers after [releasePlayers]. */
    fun restorePlayers() = shown.values.filter { it.layer.kind == LayerKind.VIDEO && it.player == null }.forEach { s ->
        val texture = s.view as TextureView
        texture.surfaceTexture?.let { if (s.surface == null) s.surface = Surface(it); openPlayer(s) }
    }

    // ---- placement ---------------------------------------------------------------------------------------------------

    private class Box(val cx: Float, val cy: Float, val w: Float, val h: Float, val rotation: Float)

    private fun box(sizing: Placement.Sizing, contentW: Int, contentH: Int, t: Xform): Box? {
        if (width == 0 || contentW == 0 || contentH == 0) return null
        val size = Placement.size(sizing, contentW.toFloat(), contentH.toFloat(), width.toFloat(), height.toFloat(), t.scale)
        return Box(width * (0.5f + t.x), height * (0.5f + t.y), size[0], size[1], t.rotation)
    }

    /** The main clip under the playhead. */
    private fun mainClip(): TimelineClip? {
        var start = 0L
        for (c in timeline.clips) {
            start += c.durationMs
            if (timeMs < start) return c
        }
        return timeline.clips.lastOrNull()
    }

    private fun cropOf(c: TimelineClip) = liveCrop?.takeIf { it.first == c.id }?.second ?: c.crop.takeIf { it.size == 4 }

    /** The size of the part of the video that shows. */
    private fun croppedSize(c: TimelineClip): Pair<Int, Int> {
        val k = cropOf(c) ?: return mainSize
        return max(1, (mainSize.first * max(0.05f, 1f - k[0] - k[2])).roundToInt()) to
            max(1, (mainSize.second * max(0.05f, 1f - k[1] - k[3])).roundToInt())
    }

    private var liveCrop: Pair<Long, List<Float>?>? = null

    /** Shows a crop while its sliders move; null stops that. */
    fun previewCrop(id: Long?, crop: List<Float>?) {
        liveCrop = id?.let { it to crop?.takeIf { c -> c.size == 4 } }
        place()
    }

    /** Stretches the video inside its view so that only the kept part fills it. */
    private fun applyCrop(c: TimelineClip) {
        val k = cropOf(c)
        val m = android.graphics.Matrix()
        if (k != null) {
            val sx = 1f / max(0.05f, 1f - k[0] - k[2])
            val sy = 1f / max(0.05f, 1f - k[1] - k[3])
            m.setScale(sx, sy)
            m.postTranslate(-k[0] * sx * mainSurface.width, -k[1] * sy * mainSurface.height)
        }
        mainSurface.setTransform(m)
    }

    private var live: Pair<Long, Xform>? = null

    private fun transformOf(id: Long): Xform? = live?.takeIf { it.first == id }?.second
        ?: timeline.layers.firstOrNull { it.id == id }?.transform
        ?: timeline.clips.firstOrNull { it.id == id }?.transform

    private fun boxOf(id: Long): Box? {
        val s = shown[id]
        if (s != null) {
            if (!visible(s.layer)) return null
            val sizing = if (s.layer.kind == LayerKind.TEXT) Placement.Sizing.PIXELS else Placement.Sizing.FIT
            return box(sizing, s.contentW, s.contentH, transformOf(id)!!)
        }
        val clip = mainClip()?.takeIf { it.id == id } ?: return null
        val (w, h) = croppedSize(clip)
        return box(Placement.Sizing.FIT, w, h, transformOf(clip.id)!!)
    }

    private fun apply(view: View, box: Box) {
        val w = max(1, box.w.roundToInt())
        val h = max(1, box.h.roundToInt())
        val params = view.layoutParams
        if (params.width != w || params.height != h) {
            params.width = w; params.height = h
            view.layoutParams = params
        }
        view.translationX = box.cx - w / 2f
        view.translationY = box.cy - h / 2f
        view.pivotX = w / 2f
        view.pivotY = h / 2f
        view.rotation = box.rotation
    }

    /** Puts every view where its transform says. */
    private var liveGrade: Pair<Long, FloatArray?>? = null
    private val gradePaint = android.graphics.Paint()

    /** Shows [matrix] (HLIB colour matrix, null for none) on a clip while a panel is being dragged; null stops that. */
    fun previewGrade(id: Long?, matrix: FloatArray?) {
        liveGrade = id?.let { it to matrix }
        place()
    }

    private val applied = HashMap<View, FloatArray?>()

    private fun paintGrade(view: View, matrix: FloatArray?) {
        val before = applied[view]
        if (applied.containsKey(view) && (if (before == null || matrix == null) before === matrix else before.contentEquals(matrix))) return
        applied[view] = matrix
        if (matrix == null) view.setLayerType(LAYER_TYPE_NONE, null)
        else {
            gradePaint.colorFilter = android.graphics.ColorMatrixColorFilter(Grade.forView(matrix))
            view.setLayerType(LAYER_TYPE_HARDWARE, gradePaint)
        }
    }

    private var liveLook: Pair<Long, List<Float>?>? = null

    /** Shows a look while its sliders move; null stops that. */
    fun previewLook(id: Long?, look: List<Float>?) {
        liveLook = id?.let { it to look?.takeIf { l -> l.size == com.xoeris.himagine.LOOK_SIZE } }
        place()
    }

    private fun lookOf(c: TimelineClip): FloatArray? =
        (liveLook?.takeIf { it.first == c.id }?.second ?: if (liveLook?.first == c.id) null else c.look.takeIf { it.size == LOOK_SIZE })
            ?.toFloatArray()

    /** Colour and look together: the shader when there is a look, else the cheap colour filter. */
    private fun paintLook(view: View, grade: FloatArray?, look: FloatArray?, w: Int, h: Int) {
        if (look != null && LookEffect.available) {
            paintGrade(view, null)
            LookEffect.apply(view, look, grade, w, h)
        } else {
            LookEffect.apply(view, null, null, w, h)
            paintGrade(view, grade)
        }
    }

    fun place() {
        val clip = mainClip()
        val grade = clip?.let { c -> liveGrade?.takeIf { it.first == c.id }?.second ?: if (liveGrade?.first == c.id) null else Grade.matrix(c) }
        val look = clip?.let { lookOf(it) }
        mainSurface.alpha = 0f
        slowMotion.alpha = 0f
        if (clip != null) {
            var t = transformOf(clip.id)!!
            if (clip.combo != 0) {
                val into = timeMs - timeline.clips.takeWhile { it.id != clip.id }.sumOf { it.durationMs }
                val step = hlib.imaging.Editing.comboAt(clip.combo, into.coerceAtLeast(0))
                t = t.copy(x = t.x + step[0], y = t.y + step[1], scale = t.scale * step[2],
                    rotation = t.rotation + step[3], opacity = t.opacity * step[4])
            }
            val (cw, ch) = croppedSize(clip)
            box(Placement.Sizing.FIT, cw, ch, t)?.let {
                applyCrop(clip)
                apply(mainSurface, it)
                apply(slowMotion, it)
                val pw = max(1, it.w.roundToInt())
                val ph = max(1, it.h.roundToInt())
                paintLook(mainSurface, grade, look, pw, ph)
                paintLook(slowMotion, grade, look, pw, ph)
                mainSurface.alpha = t.opacity
                slowMotion.alpha = t.opacity
            }
        }
        for ((id, s) in shown) {
            val view = s.view ?: continue
            boxOf(id)?.let { apply(view, it) }
            view.alpha = if (visible(s.layer)) transformOf(id)!!.opacity else 0f
        }
        applyEffects()
        outline.invalidate()
    }

    /** Runs the transition of whatever is on screen at this time. */
    private fun applyEffects() {
        var start = 0L
        var index = -1
        for ((i, c) in timeline.clips.withIndex()) {
            index = i
            if (timeMs < start + c.durationMs) break
            if (i < timeline.clips.lastIndex) start += c.durationMs
        }
        val clip = timeline.clips.getOrNull(index)
        val previousClip = timeline.clips.getOrNull(index - 1)
        val nextClip = timeline.clips.getOrNull(index + 1)
        val clipPhase = clip?.fx?.toStudio()?.at(timeMs - start, clip.durationMs, previousClip?.durationMs ?: 0,
            nextClip?.fx?.between ?: 0, nextClip?.durationMs ?: 0)
        effects.apply(mainHolder, clipPhase) {
            if (clipPhase?.role == Transition.ROLE_BETWEEN_NEXT) nextClip?.let {
                StageEffects.Source(it.uri, it.sourceInMs, null, Placement.Sizing.FIT, it.transform)
            } else previousClip?.let {
                StageEffects.Source(it.uri, it.sourceAt(it.durationMs - 1), null, Placement.Sizing.FIT, it.transform)
            }
        }
        for (s in shown.values) {
            val l = s.layer
            val previous = timeline.layers.firstOrNull { it.id != l.id && abs(it.startMs + it.durationMs - l.startMs) <= 100 }
            val next = timeline.layers.firstOrNull {
                it.id != l.id && it.fx.between != 0 && abs(l.startMs + l.durationMs - it.startMs) <= 100
            }
            val phase = if (!visible(l)) null else l.fx.toStudio().at(timeMs - l.startMs, l.durationMs,
                previous?.durationMs ?: 0, next?.fx?.between ?: 0, next?.durationMs ?: 0)
            effects.apply(s.holder, phase) {
                val ahead = phase?.role == Transition.ROLE_BETWEEN_NEXT
                (if (ahead) next else previous)?.let {
                    when (it.kind) {
                        LayerKind.TEXT -> StageEffects.Source(null, 0, TextBitmap.render(it.text, it.color),
                            Placement.Sizing.PIXELS, it.transform)
                        LayerKind.IMAGE -> StageEffects.Source(null, 0, it.uri?.let(::picture), Placement.Sizing.FIT,
                            it.transform)
                        LayerKind.VIDEO -> StageEffects.Source(it.uri,
                            if (ahead) it.sourceInMs else it.sourceInMs + it.durationMs - 1, null,
                            Placement.Sizing.FIT, it.transform)
                    }
                }
            }
        }
    }

    /** [t] pulled by the magnet, if it is on, with guide lines drawn where it caught. */
    fun snapped(id: Long, t: Xform, move: Boolean, turn: Boolean, resize: Boolean): Xform {
        if (!snapping) return t
        val s = shown[id]
        val sizing = if (s?.layer?.kind == LayerKind.TEXT) Placement.Sizing.PIXELS else Placement.Sizing.FIT
        val size = box(sizing, s?.contentW ?: mainSize.first, s?.contentH ?: mainSize.second, t) ?: return t
        val result = Snap.apply(t, size.w, size.h, width.toFloat(), height.toFloat(),
            8f * resources.displayMetrics.density, move, turn, resize)
        // A small tick each time something new catches.
        if (result.any && result.key != guides?.key) performHapticFeedback(HapticFeedbackConstants.CLOCK_TICK)
        guides = result
        outline.invalidate()
        return result.transform
    }

    fun clearGuides() {
        guides = null
        outline.invalidate()
    }

    /** Shows a placement without committing it, for sliders and gestures. */
    fun preview(id: Long, transform: Xform?) {
        live = transform?.let { id to it }
        place()
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        super.onSizeChanged(w, h, oldw, oldh)
        post { place() }
    }

    // ---- gestures ----------------------------------------------------------------------------------------------------

    private var gestureId: Long? = null
    private var start = Xform()
    private var downX = 0f
    private var downY = 0f
    private var spread = 0f
    private var angle = 0f
    private var moved = false

    private fun hits(box: Box, x: Float, y: Float): Boolean {
        val radians = Math.toRadians(-box.rotation.toDouble())
        val dx = x - box.cx
        val dy = y - box.cy
        val localX = dx * cos(radians) - dy * sin(radians)
        val localY = dx * sin(radians) + dy * cos(radians)
        return abs(localX) <= box.w / 2 && abs(localY) <= box.h / 2
    }

    private fun itemAt(x: Float, y: Float): Long? {
        for (layer in timeline.layers.asReversed()) {
            val box = boxOf(layer.id) ?: continue
            if (hits(box, x, y)) return layer.id
        }
        val clip = mainClip() ?: return null
        return clip.id.takeIf { boxOf(clip.id)?.let { hits(it, x, y) } == true }
    }

    override fun onInterceptTouchEvent(ev: MotionEvent) = true

    private fun anchor(event: MotionEvent, skip: Int = -1) {
        val points = (0 until event.pointerCount).filter { it != skip }
        val a = points.getOrNull(0) ?: return
        val b = points.getOrNull(1)
        downX = if (b == null) event.getX(a) else (event.getX(a) + event.getX(b)) / 2
        downY = if (b == null) event.getY(a) else (event.getY(a) + event.getY(b)) / 2
        spread = if (b == null) 0f else hypot(event.getX(b) - event.getX(a), event.getY(b) - event.getY(a))
        angle = if (b == null) 0f else atan2(event.getY(b) - event.getY(a), event.getX(b) - event.getX(a))
        gestureId?.let { id -> transformOf(id)?.let { start = it } }
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                parent?.requestDisallowInterceptTouchEvent(true)
                // A selected item keeps the gesture even when something else is on top of it.
                val selected = selectedId?.takeIf { id -> boxOf(id)?.let { hits(it, event.x, event.y) } == true }
                gestureId = selected ?: itemAt(event.x, event.y)
                moved = false
                anchor(event)
                downX = event.x; downY = event.y
            }
            MotionEvent.ACTION_POINTER_DOWN -> {
                if (gestureId == null) gestureId = selectedId
                anchor(event)
            }
            MotionEvent.ACTION_POINTER_UP -> anchor(event, skip = event.actionIndex)
            MotionEvent.ACTION_MOVE -> {
                val id = gestureId ?: return true
                val two = event.pointerCount > 1
                val x = if (two) (event.getX(0) + event.getX(1)) / 2 else event.x
                val y = if (two) (event.getY(0) + event.getY(1)) / 2 else event.y
                if (!moved && !two && hypot(x - downX, y - downY) < 12f) return true
                moved = true
                var t = start.copy(
                    x = (start.x + (x - downX) / width).coerceIn(-1f, 1f),
                    y = (start.y + (y - downY) / height).coerceIn(-1f, 1f),
                )
                if (two && spread > 0f) {
                    val now = hypot(event.getX(1) - event.getX(0), event.getY(1) - event.getY(0))
                    val turn = atan2(event.getY(1) - event.getY(0), event.getX(1) - event.getX(0)) - angle
                    var degrees = start.rotation + Math.toDegrees(turn.toDouble()).toFloat()
                    degrees = ((degrees + 540f) % 360f) - 180f
                    t = t.copy(scale = (start.scale * now / spread).coerceIn(0.1f, 6f), rotation = degrees)
                }
                preview(id, snapped(id, t, move = true, turn = two, resize = two))
            }
            MotionEvent.ACTION_UP -> {
                val id = gestureId
                gestureId = null
                val result = live
                live = null
                clearGuides()
                if (moved && id != null && result != null) {
                    onSelect?.invoke(id)
                    onTransform?.invoke(id, result.second)
                } else {
                    onSelect?.invoke(id)
                    place()
                }
            }
            MotionEvent.ACTION_CANCEL -> { gestureId = null; live = null; clearGuides(); place() }
        }
        return true
    }
}
