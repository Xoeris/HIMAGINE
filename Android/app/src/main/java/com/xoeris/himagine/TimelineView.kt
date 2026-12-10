package com.xoeris.himagine

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.util.AttributeSet
import android.view.GestureDetector
import android.view.MotionEvent
import android.view.ScaleGestureDetector
import android.view.View
import android.widget.OverScroller
import kotlin.math.max
import kotlin.math.min

/** One clip on the main track: a range of a source video placed back to back with the others. */
data class TimelineClip(
    val id: Long,
    val uri: android.net.Uri,
    val name: String,
    val sourceInMs: Long,
    val durationMs: Long,
    val sourceDurationMs: Long,
    var muted: Boolean = false,
    val volume: Float = 1f,
)

/** Music or a voiceover, placed freely on the timeline under the video. */
data class AudioClip(
    val id: Long,
    val uri: android.net.Uri,
    val name: String,
    val startMs: Long,
    val sourceInMs: Long,
    val durationMs: Long,
    val sourceDurationMs: Long,
    val volume: Float = 1f,
    val muted: Boolean = false,
    val voice: Boolean = false,
)

/**
 * Mobile multi-lane timeline: a fixed centre playhead, a time ruler, the main video track drawn as a filmstrip of real
 * decoded frames, a "+" to add clips, and lanes for music, voiceover and text. Drag or fling to scrub, pinch to zoom,
 * tap a clip to select it, drag a selected audio clip to move it.
 */
class TimelineView @JvmOverloads constructor(context: Context, attrs: AttributeSet? = null) : View(context, attrs) {

    var clips: List<TimelineClip> = emptyList()
        set(value) { field = value; positionMs = positionMs.coerceIn(0, totalMs); invalidate() }
    var audioClips: List<AudioClip> = emptyList()
        set(value) { field = value; invalidate() }
    var onAudioMoved: ((Long, Long) -> Unit)? = null
    /** Filmstrip frames per source uri, one per [thumbStepMs] of source time. */
    val thumbs = HashMap<android.net.Uri, List<Bitmap>>()
    var thumbStepMs = 1000L

    var selectedId: Long? = null
        set(value) { field = value; invalidate(); onSelectionChanged?.invoke(value) }
    var onScrub: ((Long) -> Unit)? = null
    var onSelectionChanged: ((Long?) -> Unit)? = null
    var onAddClip: (() -> Unit)? = null
    var onAddLane: ((String) -> Unit)? = null

    val totalMs: Long get() = clips.sumOf { it.durationMs }
    var positionMs: Long = 0
        private set

    private val d = resources.displayMetrics.density
    private var pxPerSec = 64f * d
    private val gutter = 0f

    private val rulerTop = 6f * d
    private val rulerH = 22f * d
    private val videoTop get() = rulerTop + rulerH + 10f * d
    private val videoH = 56f * d
    private val laneH = 34f * d
    private val audioTop get() = videoTop + videoH + 14f * d
    private val voiceTop get() = audioTop + laneH + 8f * d
    private val textTop get() = if (audioClips.any { it.voice }) voiceTop + laneH + 8f * d else voiceTop

    private val tickPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0x66FFFFFF; strokeWidth = d }
    private val rulerText = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0x99FFFFFF.toInt(); textSize = 10f * d; textAlign = Paint.Align.CENTER }
    private val clipBg = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#26262B") }
    private val sepPaint = Paint().apply { color = Color.parseColor("#0F0F10"); strokeWidth = 2f * d }
    private val selPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#FFD600"); style = Paint.Style.STROKE; strokeWidth = 2.5f * d }
    private val selHandle = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#FFD600") }
    private val labelPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.WHITE; textSize = 10f * d; setShadowLayer(3f, 0f, 1f, Color.BLACK) }
    private val lanePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#1C1C20") }
    private val laneText = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xCCFFFFFF.toInt(); textSize = 12f * d }
    private val plusBg = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.WHITE }
    private val plusFg = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.BLACK; strokeWidth = 2.5f * d; strokeCap = Paint.Cap.ROUND }
    private val playheadPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.WHITE; strokeWidth = 2f * d }
    private val mutePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#FFD600"); textSize = 10f * d }
    private val musicPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#1F6F5C") }
    private val voicePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#6A3FA0") }
    private val rect = RectF()
    /** The audio clip being dragged and where it would start. */
    private var draggingId: Long? = null
    private var dragStartMs = 0f
    private val clipPath = Path()

    private val scroller = OverScroller(context)
    private var userScrubbing = false

    private fun xOf(ms: Long): Float = width / 2f + (ms - positionMs) / 1000f * pxPerSec

    /** Moves the playhead without reporting it back (used while the preview plays). */
    fun setPosition(ms: Long) {
        if (userScrubbing) return
        positionMs = ms.coerceIn(0, totalMs)
        invalidate()
    }

    private fun scrubTo(ms: Long) {
        positionMs = ms.coerceIn(0, totalMs)
        invalidate()
        onScrub?.invoke(positionMs)
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        drawRuler(canvas)

        var start = 0L
        for (c in clips) {
            val l = xOf(start); val r = xOf(start + c.durationMs)
            start += c.durationMs
            if (r < 0 || l > width) continue
            rect.set(l, videoTop, r, videoTop + videoH)
            canvas.save()
            clipPath.reset(); clipPath.addRoundRect(rect, 6f * d, 6f * d, Path.Direction.CW)
            canvas.clipPath(clipPath)
            canvas.drawRect(rect, clipBg)
            drawFilmstrip(canvas, c, l, r)
            canvas.restore()
            canvas.drawLine(r, videoTop, r, videoTop + videoH, sepPaint)
            canvas.drawText(formatMs(c.durationMs), l + 6f * d, videoTop + 14f * d, labelPaint)
            if (c.muted) canvas.drawText("muted", l + 6f * d, videoTop + videoH - 6f * d, mutePaint)
            if (c.id == selectedId) {
                rect.set(l, videoTop, r, videoTop + videoH)   // drawFilmstrip reuses rect per frame
                canvas.drawRoundRect(rect, 6f * d, 6f * d, selPaint)
                canvas.drawRoundRect(l - 10f * d, videoTop, l, videoTop + videoH, 4f * d, 4f * d, selHandle)
                canvas.drawRoundRect(r, videoTop, r + 10f * d, videoTop + videoH, 4f * d, 4f * d, selHandle)
            }
        }

        // "+" after the last clip.
        val endX = xOf(totalMs) + 14f * d
        val s = 36f * d
        rect.set(endX, videoTop + (videoH - s) / 2, endX + s, videoTop + (videoH + s) / 2)
        canvas.drawRoundRect(rect, 8f * d, 8f * d, plusBg)
        canvas.drawLine(rect.centerX() - 8f * d, rect.centerY(), rect.centerX() + 8f * d, rect.centerY(), plusFg)
        canvas.drawLine(rect.centerX(), rect.centerY() - 8f * d, rect.centerX(), rect.centerY() + 8f * d, plusFg)

        if (audioClips.none { !it.voice }) drawLane(canvas, audioTop, "♪  Add audio")
        for (a in audioClips) drawAudio(canvas, a)
        drawLane(canvas, textTop, "T  Add text")

        canvas.drawLine(width / 2f, rulerTop, width / 2f, height.toFloat() - 4f * d, playheadPaint)
        canvas.drawCircle(width / 2f, rulerTop + 2f * d, 4f * d, playheadPaint)
    }

    private fun drawRuler(canvas: Canvas) {
        // Label every 1, 2, 5 or 10 seconds depending on zoom.
        val step = listOf(1, 2, 5, 10, 30).first { it * pxPerSec >= 56f * d }
        val firstSec = max(0, ((positionMs / 1000f) - width / 2f / pxPerSec).toInt() - 1)
        val lastSec = ((positionMs / 1000f) + width / 2f / pxPerSec).toInt() + 1
        for (sec in firstSec..min(lastSec, (totalMs / 1000 + 1).toInt())) {
            val x = xOf(sec * 1000L)
            if (sec % step == 0) {
                canvas.drawText(String.format("%02d:%02d", sec / 60, sec % 60), x, rulerTop + 11f * d, rulerText)
            } else {
                canvas.drawCircle(x, rulerTop + 8f * d, 1.2f * d, tickPaint)
            }
        }
    }

    private fun drawFilmstrip(canvas: Canvas, c: TimelineClip, l: Float, r: Float) {
        val frames = thumbs[c.uri] ?: return
        if (frames.isEmpty()) return
        val tileW = videoH * 16f / 9f * 0.62f
        var x = max(l, -tileW)
        x = l + ((x - l) / tileW).toInt() * tileW
        while (x < min(r, width.toFloat())) {
            val srcMs = c.sourceInMs + ((x - l) / pxPerSec * 1000f).toLong()
            val idx = (srcMs / thumbStepMs).toInt().coerceIn(0, frames.size - 1)
            rect.set(x, videoTop, x + tileW, videoTop + videoH)
            val bmp = frames[idx]
            // centre-crop the frame into the tile
            val scale = max(tileW / bmp.width, videoH / bmp.height)
            val sw = tileW / scale; val sh = videoH / scale
            val sx = (bmp.width - sw) / 2; val sy = (bmp.height - sh) / 2
            canvas.drawBitmap(bmp, android.graphics.Rect(sx.toInt(), sy.toInt(), (sx + sw).toInt(), (sy + sh).toInt()), rect, null)
            x += tileW
        }
    }

    private fun laneTop(a: AudioClip) = if (a.voice) voiceTop else audioTop

    private fun startOf(a: AudioClip) = if (a.id == draggingId) dragStartMs.toLong() else a.startMs

    private fun audioAt(x: Float, y: Float): AudioClip? = audioClips.lastOrNull {
        val top = laneTop(it)
        y in top..(top + laneH) && x >= xOf(startOf(it)) && x <= xOf(startOf(it) + it.durationMs)
    }

    private fun drawAudio(canvas: Canvas, a: AudioClip) {
        val top = laneTop(a)
        val l = xOf(startOf(a)); val r = xOf(startOf(a) + a.durationMs)
        if (r < 0 || l > width) return
        rect.set(l, top, r, top + laneH)
        canvas.drawRoundRect(rect, 6f * d, 6f * d, if (a.voice) voicePaint else musicPaint)
        canvas.save()
        canvas.clipRect(rect)
        val level = if (a.muted) "muted" else if (a.volume < 0.995f) "${(a.volume * 100).toInt()}%" else ""
        canvas.drawText("${a.name}  $level", max(l, 0f) + 8f * d, top + laneH / 2 + 4f * d, labelPaint)
        canvas.restore()
        if (a.id == selectedId) canvas.drawRoundRect(rect, 6f * d, 6f * d, selPaint)
    }

    private fun drawLane(canvas: Canvas, top: Float, label: String) {
        val l = max(xOf(0), 12f * d)
        rect.set(l, top, width - 12f * d, top + laneH)
        canvas.drawRoundRect(rect, 6f * d, 6f * d, lanePaint)
        canvas.drawText(label, rect.left + 12f * d, top + laneH / 2 + 4f * d, laneText)
    }

    // ---- input -------------------------------------------------------------------------------------------------------

    private val gestures = GestureDetector(context, object : GestureDetector.SimpleOnGestureListener() {
        override fun onDown(e: MotionEvent): Boolean {
            scroller.forceFinished(true)
            val hit = audioAt(e.x, e.y)
            if (hit != null && hit.id == selectedId) {
                draggingId = hit.id
                dragStartMs = hit.startMs.toFloat()
            }
            return true
        }

        override fun onScroll(e1: MotionEvent?, e2: MotionEvent, dx: Float, dy: Float): Boolean {
            if (draggingId != null) {
                dragStartMs = (dragStartMs - dx / pxPerSec * 1000f).coerceIn(0f, max(0f, totalMs - 100f))
                invalidate()
                return true
            }
            userScrubbing = true
            scrubTo(positionMs + (dx / pxPerSec * 1000f).toLong())
            return true
        }

        override fun onFling(e1: MotionEvent?, e2: MotionEvent, vx: Float, vy: Float): Boolean {
            if (draggingId != null) return true
            val pxPos = (positionMs / 1000f * pxPerSec).toInt()
            scroller.fling(pxPos, 0, -vx.toInt(), 0, 0, (totalMs / 1000f * pxPerSec).toInt(), 0, 0)
            postInvalidateOnAnimation()
            return true
        }

        override fun onSingleTapUp(e: MotionEvent): Boolean {
            val endX = xOf(totalMs) + 14f * d
            if (e.y in videoTop..(videoTop + videoH) && e.x in endX..(endX + 36f * d)) { onAddClip?.invoke(); return true }
            audioAt(e.x, e.y)?.let { selectedId = if (selectedId == it.id) null else it.id; return true }
            if (e.y in audioTop..(audioTop + laneH)) { onAddLane?.invoke("audio"); return true }
            if (e.y in textTop..(textTop + laneH)) { onAddLane?.invoke("text"); return true }
            if (e.y in videoTop..(videoTop + videoH)) {
                var start = 0L
                for (c in clips) {
                    if (e.x >= xOf(start) && e.x <= xOf(start + c.durationMs)) {
                        selectedId = if (selectedId == c.id) null else c.id
                        return true
                    }
                    start += c.durationMs
                }
            }
            selectedId = null
            return true
        }
    })

    private val scale = ScaleGestureDetector(context, object : ScaleGestureDetector.SimpleOnScaleGestureListener() {
        override fun onScale(detector: ScaleGestureDetector): Boolean {
            pxPerSec = (pxPerSec * detector.scaleFactor).coerceIn(12f * d, 400f * d)
            invalidate()
            return true
        }
    })

    override fun computeScroll() {
        if (scroller.computeScrollOffset()) {
            userScrubbing = true
            scrubTo((scroller.currX / pxPerSec * 1000f).toLong())
            postInvalidateOnAnimation()
        } else if (userScrubbing && !isPressed) {
            userScrubbing = false
        }
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        parent?.requestDisallowInterceptTouchEvent(true)
        scale.onTouchEvent(event)
        if (!scale.isInProgress) gestures.onTouchEvent(event)
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> isPressed = true
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                isPressed = false
                if (scroller.isFinished) userScrubbing = false
                draggingId?.let { id ->
                    draggingId = null
                    onAudioMoved?.invoke(id, dragStartMs.toLong())
                    invalidate()
                }
            }
        }
        return true
    }

    companion object {
        fun formatMs(ms: Long): String {
            val s = ms / 1000
            return String.format("%02d:%02d", s / 60, s % 60)
        }
    }
}
