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
import androidx.core.view.NestedScrollingChildHelper
import androidx.core.view.ViewCompat
import hlib.imaging.Editing
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min

/**
 * Mobile multi-lane timeline: a fixed centre playhead, a time ruler, the main video track drawn as a filmstrip of real
 * decoded frames, one lane per text or overlay layer (topmost first) and as many audio lanes as the sounds need. Drag
 * or fling to scrub, pinch to zoom, tap to select; drag a selected layer or sound to move it, and drag either end of
 * a selected clip, layer or sound to trim or extend it. Scrolling past either end is handed to the surrounding ReflectLayout.
 */
class TimelineView @JvmOverloads constructor(context: Context, attrs: AttributeSet? = null) : View(context, attrs) {

    var timeline = Timeline()
        set(value) {
            field = value
            positionMs = positionMs.coerceIn(0, totalMs)
            arrange()
            requestLayout()
            invalidate()
        }
    /** Filmstrip frames per source uri, one per [thumbStepMs] of source time. */
    val thumbs = HashMap<android.net.Uri, List<Bitmap>>()
    var thumbStepMs = 1000L

    var selectedId: Long? = null
        set(value) {
            if (field == value) return
            field = value
            invalidate()
            onSelectionChanged?.invoke(value)
        }
    var onScrub: ((Long) -> Unit)? = null
    var onSelectionChanged: ((Long?) -> Unit)? = null
    private val fade = android.graphics.Paint()

    /** Left edge of the floating "+" button: pinned near the right edge of the view. */
    private fun plusLeft() = width - 36f * d - 10f * d

    var onAddClip: (() -> Unit)? = null
    var onAddAudio: (() -> Unit)? = null
    var onAddText: (() -> Unit)? = null
    /** The transition button between two clips or layers was tapped: the id of the one after it. */
    var onAddTransition: ((Long) -> Unit)? = null
    /** A bar was moved or trimmed: its id, new start, length and place in its media. */
    var onItemChanged: ((Long, Long, Long, Long) -> Unit)? = null
    /** An end of a main clip is being dragged: the clip as it would be, and the source time at that end. */
    var onTrimming: ((TimelineClip, Long) -> Unit)? = null

    val totalMs: Long get() = timeline.totalMs
    var positionMs: Long = 0
        private set

    /** A movable bar in a lane: a layer or a sound. */
    private class Item(
        val id: Long, val startMs: Long, val durationMs: Long, val lane: Int,
        val label: String, val paint: Paint, val sourceInMs: Long, val sourceMs: Long,
    )

    private val d = resources.displayMetrics.density
    private var pxPerSec = 64f * d

    private val rulerTop = 6f * d
    private val rulerH = 22f * d
    private val videoTop = rulerTop + rulerH + 10f * d
    private val videoH = 56f * d
    private val laneH = 34f * d
    private val laneGap = 8f * d
    private val lanesTop = videoTop + videoH + 14f * d
    private val handleW = 14f * d

    private var items = listOf<Item>()
    private var lanes = 0

    private fun laneTop(lane: Int) = lanesTop + lane * (laneH + laneGap)
    private val addAudioTop get() = laneTop(lanes)
    private val addTextTop get() = laneTop(lanes + 1)

    private val tickPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0x66FFFFFF; strokeWidth = d }
    private val rulerText = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0x99FFFFFF.toInt(); textSize = 10f * d; textAlign = Paint.Align.CENTER }
    private val clipBg = fill("#26262B")
    private val sepPaint = Paint().apply { color = Color.parseColor("#0F0F10"); strokeWidth = 2f * d }
    private val selPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#38BDF8"); style = Paint.Style.STROKE; strokeWidth = 2.5f * d }
    private val selHandle = fill("#38BDF8")
    private val labelPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.WHITE; textSize = 10f * d; setShadowLayer(3f, 0f, 1f, Color.BLACK) }
    private val lanePaint = fill("#1C1C20")
    private val laneText = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xCCFFFFFF.toInt(); textSize = 12f * d }
    private val plusBg = fill("#FFFFFF")
    private val plusFg = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.BLACK; strokeWidth = 2.5f * d; strokeCap = Paint.Cap.ROUND }
    private val playheadPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.WHITE; strokeWidth = 2f * d }
    private val mutePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#38BDF8"); textSize = 10f * d }
    private val musicPaint = fill("#1F6F5C")
    private val voicePaint = fill("#6A3FA0")
    private val textPaint = fill("#9A5B16")
    private val overlayPaint = fill("#235A8C")
    private val rect = RectF()
    private val clipPath = Path()

    private fun fill(color: String) = Paint(Paint.ANTI_ALIAS_FLAG).apply { this.color = Color.parseColor(color) }

    /** Gives layers their own lanes and packs sounds into the fewest lanes where none overlap. */
    private fun arrange() {
        val list = ArrayList<Item>()
        var lane = 0
        for (l in timeline.layers.asReversed()) {
            val label = when (l.kind) {
                LayerKind.TEXT -> "T  ${l.text.replace('\n', ' ')}"
                LayerKind.IMAGE -> "▣  ${l.name}"
                LayerKind.VIDEO -> "▶  ${l.name}"
            }
            list += Item(l.id, l.startMs, l.durationMs, lane++, label,
                if (l.kind == LayerKind.TEXT) textPaint else overlayPaint,
                l.sourceInMs, if (l.kind == LayerKind.VIDEO) l.sourceDurationMs else 0)
        }
        val ends = ArrayList<Long>()
        for (a in timeline.audio.sortedBy { it.startMs }) {
            var slot = ends.indexOfFirst { it <= a.startMs }
            if (slot < 0) { slot = ends.size; ends.add(0) }
            ends[slot] = a.startMs + a.durationMs
            val level = if (a.muted) "  muted" else if (a.volume < 0.995f) "  ${(a.volume * 100).toInt()}%" else ""
            list += Item(a.id, a.startMs, a.durationMs, lane + slot,
                "♪  ${a.name}$level", if (a.voice) voicePaint else musicPaint, a.sourceInMs, a.sourceDurationMs)
        }
        items = list
        lanes = lane + ends.size
    }

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        val content = (addTextTop + laneH + 12f * d).toInt()
        val given = MeasureSpec.getSize(heightMeasureSpec)
        val height = if (MeasureSpec.getMode(heightMeasureSpec) == MeasureSpec.EXACTLY) max(given, content) else content
        setMeasuredDimension(MeasureSpec.getSize(widthMeasureSpec), max(height, suggestedMinimumHeight))
    }

    private val scroller = OverScroller(context)
    private var userScrubbing = false

    private fun xOf(ms: Long): Float = width / 2f + (ms - positionMs + trimShiftMs) / 1000f * pxPerSec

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

    // ---- drawing -----------------------------------------------------------------------------------------------------

    private enum class Drag { MOVE, TRIM_LEFT, TRIM_RIGHT }

    private var dragId: Long? = null
    private var drag = Drag.MOVE
    private var dragged = 0f
    private var dragStart = 0L
    private var dragDuration = 0L
    private var dragSourceIn = 0L
    /** Keeps the right end of a main clip still while its left end is dragged. */
    private var trimShiftMs = 0L

    private fun startOf(i: Item) = if (i.id == dragId) dragStart else i.startMs
    private fun durationOf(i: Item) = if (i.id == dragId) dragDuration else i.durationMs

    /** The clip as the drag has it so far. */
    private fun live(c: TimelineClip) =
        if (c.id == dragId) c.copy(durationMs = dragDuration, sourceInMs = dragSourceIn) else c

    private fun beginDrag(id: Long, mode: Drag, start: Long, duration: Long, sourceIn: Long) {
        dragId = id
        drag = mode
        dragged = 0f
        dragStart = start
        dragDuration = duration
        dragSourceIn = sourceIn
        parent?.requestDisallowInterceptTouchEvent(true)
    }

    /** Which end of a bar from [l] to [r] a touch at [x] takes hold of, if either. */
    private fun endAt(x: Float, l: Float, r: Float): Drag? {
        val reach = min(handleW, (r - l) / 3)
        return when {
            x >= l - handleW * 1.8f && x <= l + reach -> Drag.TRIM_LEFT
            x >= r - reach && x <= r + handleW * 1.8f -> Drag.TRIM_RIGHT
            else -> null
        }
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        drawRuler(canvas)

        var start = 0L
        var chosen: Pair<Float, Float>? = null
        for (original in timeline.clips) {
            val c = live(original)
            val l = xOf(start); val r = xOf(start + c.durationMs)
            start += c.durationMs
            if (c.id == selectedId) chosen = l to r
            if (r < 0 || l > width) continue
            rect.set(l, videoTop, r, videoTop + videoH)
            canvas.save()
            clipPath.reset(); clipPath.addRoundRect(rect, 6f * d, 6f * d, Path.Direction.CW)
            canvas.clipPath(clipPath)
            canvas.drawRect(rect, clipBg)
            drawFilmstrip(canvas, c, l, r)
            canvas.restore()
            canvas.drawLine(r, videoTop, r, videoTop + videoH, sepPaint)
            val speed = if (c.speed == 1f) "" else "  ${speedLabel(c.speed)}"
            canvas.drawText(formatMs(c.durationMs) + speed, l + 6f * d, videoTop + 14f * d, labelPaint)
            if (c.muted) canvas.drawText("muted", l + 6f * d, videoTop + videoH - 6f * d, mutePaint)
            if (c.id == selectedId) {
                rect.set(l, videoTop, r, videoTop + videoH)   // drawFilmstrip reuses rect per frame
                canvas.drawRoundRect(rect, 6f * d, 6f * d, selPaint)
            }
        }

        // "+" floats at the right edge of the video track, wherever the timeline is scrolled, like CapCut's.
        val s = 36f * d
        val endX = plusLeft()
        fade.shader = android.graphics.LinearGradient(endX - 28f * d, 0f, endX - 6f * d, 0f, 0x00111111, 0xE6111111.toInt(),
            android.graphics.Shader.TileMode.CLAMP)
        canvas.drawRect(endX - 28f * d, videoTop, width.toFloat(), videoTop + videoH, fade)
        rect.set(endX, videoTop + (videoH - s) / 2, endX + s, videoTop + (videoH + s) / 2)
        canvas.drawRoundRect(rect, 8f * d, 8f * d, plusBg)
        canvas.drawLine(rect.centerX() - 8f * d, rect.centerY(), rect.centerX() + 8f * d, rect.centerY(), plusFg)
        canvas.drawLine(rect.centerX(), rect.centerY() - 8f * d, rect.centerX(), rect.centerY() + 8f * d, plusFg)

        for (i in items) drawItem(canvas, i)
        for (j in joins()) drawJoin(canvas, j)
        chosen?.let { (l, r) -> drawHandles(canvas, l, r, videoTop, videoH) }
        drawAddLane(canvas, addAudioTop, "♪  Add audio")
        drawAddLane(canvas, addTextTop, "T  Add text")

        canvas.drawLine(width / 2f, rulerTop, width / 2f, height.toFloat() - 4f * d, playheadPaint)
        canvas.drawCircle(width / 2f, rulerTop + 2f * d, 4f * d, playheadPaint)
    }

    /** Where one clip or layer hands over to the next. */
    private class Join(val id: Long, val x: Float, val y: Float, val effect: Int)

    private fun joins(): List<Join> {
        val list = ArrayList<Join>()
        var start = 0L
        // The cuts beside the selected clip make room for its handles.
        val selected = timeline.clips.indexOfFirst { it.id == selectedId }
        timeline.clips.forEachIndexed { i, original ->
            val c = live(original)
            if (i > 0 && (selected < 0 || (i != selected && i != selected + 1))) {
                list += Join(c.id, xOf(start), videoTop + videoH / 2, c.fx.between)
            }
            start += c.durationMs
        }
        for (l in timeline.layers) {
            if (timeline.layers.none { it.id != l.id && abs(it.startMs + it.durationMs - l.startMs) <= 100 }) continue
            val item = items.firstOrNull { it.id == l.id } ?: continue
            list += Join(l.id, xOf(l.startMs), laneTop(item.lane) + laneH / 2, l.fx.between)
        }
        return list
    }

    private val joinIcons = HashMap<Int, TransitionIcon>()

    /** The transition button on a cut: white until one is set, then gold with that effect's icon. */
    private fun drawJoin(canvas: Canvas, j: Join) {
        val h = 13f * d
        rect.set(j.x - h, j.y - h, j.x + h, j.y + h)
        canvas.drawRoundRect(rect, 7f * d, 7f * d, if (j.effect != 0) selHandle else plusBg)
        val icon = joinIcons.getOrPut(j.effect) { TransitionIcon(j.effect).apply { color = Color.BLACK } }
        val r = 9f * d
        icon.setBounds((j.x - r).toInt(), (j.y - r).toInt(), (j.x + r).toInt(), (j.y + r).toInt())
        icon.draw(canvas)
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
            val srcMs = c.sourceAt(((x - l) / pxPerSec * 1000f).toLong())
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

    private fun drawItem(canvas: Canvas, i: Item) {
        val top = laneTop(i.lane)
        val l = xOf(startOf(i)); val r = xOf(startOf(i) + durationOf(i))
        if (r < 0 || l > width) return
        rect.set(l, top, r, top + laneH)
        canvas.drawRoundRect(rect, 6f * d, 6f * d, i.paint)
        canvas.save()
        canvas.clipRect(rect)
        canvas.drawText(i.label, max(l, 0f) + 8f * d, top + laneH / 2 + 4f * d, labelPaint)
        canvas.restore()
        if (i.id == selectedId) {
            canvas.drawRoundRect(rect, 6f * d, 6f * d, selPaint)
            drawHandles(canvas, l, r, top, laneH)
        }
    }

    private val grip = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.BLACK; strokeWidth = 2f * d; strokeCap = Paint.Cap.ROUND }

    /** The two tabs outside the ends of the selected bar, to drag it shorter or longer. */
    private fun drawHandles(canvas: Canvas, l: Float, r: Float, top: Float, height: Float) {
        for (left in listOf(l - handleW, r)) {
            canvas.drawRoundRect(left, top, left + handleW, top + height, 4f * d, 4f * d, selHandle)
            val x = left + handleW / 2
            canvas.drawLine(x, top + height * 0.35f, x, top + height * 0.65f, grip)
        }
    }

    private fun drawAddLane(canvas: Canvas, top: Float, label: String) {
        val l = max(xOf(0), 12f * d)
        rect.set(l, top, width - 12f * d, top + laneH)
        canvas.drawRoundRect(rect, 6f * d, 6f * d, lanePaint)
        canvas.drawText(label, rect.left + 12f * d, top + laneH / 2 + 4f * d, laneText)
    }

    // ---- input -------------------------------------------------------------------------------------------------------

    private val nested = NestedScrollingChildHelper(this).apply { isNestedScrollingEnabled = true }

    private fun itemAt(x: Float, y: Float): Item? = items.lastOrNull {
        val top = laneTop(it.lane)
        y in top..(top + laneH) && x >= xOf(it.startMs) && x <= xOf(it.startMs + it.durationMs)
    }

    /** Scrolls by finger movement; what goes past an end is offered to the ReflectLayout around us. */
    private fun scrollBy(dx: Float) {
        var delta = dx.toInt()
        val used = IntArray(2)
        if (nested.dispatchNestedPreScroll(delta, 0, used, null, ViewCompat.TYPE_TOUCH)) delta -= used[0]
        val range = (totalMs / 1000f * pxPerSec).toInt()
        val at = (positionMs / 1000f * pxPerSec).toInt()
        val beyond = xime.ui.layout.FlowRow.beyondEnd(at, delta, range)
        if (beyond != 0) nested.dispatchNestedScroll(delta - beyond, 0, beyond, 0, null, ViewCompat.TYPE_TOUCH)
        scrubTo(positionMs + ((delta - beyond) / pxPerSec * 1000f).toLong())
    }

    private fun Timeline.startOf(id: Long) = clips.takeWhile { it.id != id }.sumOf { it.durationMs }

    /** Applies a drag of [ms] from where the finger went down. */
    private fun dragBy(ms: Long) {
        val clip = timeline.clips.firstOrNull { it.id == dragId }
        val item = items.firstOrNull { it.id == dragId }
        if (clip == null && item == null) return
        if (drag == Drag.MOVE) {
            dragStart = (item!!.startMs + ms).coerceIn(0, max(0, totalMs - 100))
        } else {
            val left = drag == Drag.TRIM_LEFT
            // HLIB.Imaging.Editing keeps the ends inside the media.
            val io = longArrayOf(clip?.let { timeline.startOf(it.id) } ?: item!!.startMs,
                clip?.durationMs ?: item!!.durationMs, clip?.sourceInMs ?: item!!.sourceInMs)
            Editing.trim(left, ms, clip?.sourceDurationMs ?: item!!.sourceMs, (clip?.speed ?: 1f).toDouble(), clip != null, io)
            dragStart = io[0]
            dragDuration = io[1]
            dragSourceIn = io[2]
            if (clip != null) {
                trimShiftMs = if (left) dragDuration - clip.durationMs else 0
                val now = live(clip)
                onTrimming?.invoke(now, now.sourceAt(if (left) 0 else now.durationMs - 40))
            }
        }
        invalidate()
    }

    private val gestures = GestureDetector(context, object : GestureDetector.SimpleOnGestureListener() {
        override fun onDown(e: MotionEvent): Boolean {
            scroller.forceFinished(true)
            var start = 0L
            for (c in timeline.clips) {
                if (c.id == selectedId) {
                    if (e.y in videoTop..(videoTop + videoH)) {
                        endAt(e.x, xOf(start), xOf(start + c.durationMs))?.let {
                            beginDrag(c.id, it, start, c.durationMs, c.sourceInMs)
                        }
                    }
                    return true
                }
                start += c.durationMs
            }
            val selected = items.firstOrNull { it.id == selectedId } ?: return true
            val top = laneTop(selected.lane)
            if (e.y !in top..(top + laneH)) return true
            val l = xOf(selected.startMs)
            val r = xOf(selected.startMs + selected.durationMs)
            val mode = endAt(e.x, l, r) ?: if (e.x in l..r) Drag.MOVE else return true
            beginDrag(selected.id, mode, selected.startMs, selected.durationMs, selected.sourceInMs)
            return true
        }

        override fun onScroll(e1: MotionEvent?, e2: MotionEvent, dx: Float, dy: Float): Boolean {
            if (dragId != null) {
                dragged -= dx / pxPerSec * 1000f
                dragBy(dragged.toLong())
                return true
            }
            if (!userScrubbing) {
                // A mostly vertical drag belongs to the lane list around us.
                if (abs(dy) > abs(dx)) return true
                userScrubbing = true
                parent?.requestDisallowInterceptTouchEvent(true)
            }
            scrollBy(dx)
            return true
        }

        override fun onFling(e1: MotionEvent?, e2: MotionEvent, vx: Float, vy: Float): Boolean {
            if (dragId != null || !userScrubbing) return true
            val pxPos = (positionMs / 1000f * pxPerSec).toInt()
            scroller.fling(pxPos, 0, -vx.toInt(), 0, 0, (totalMs / 1000f * pxPerSec).toInt(), 0, 0)
            postInvalidateOnAnimation()
            return true
        }

        override fun onSingleTapUp(e: MotionEvent): Boolean {
            val endX = plusLeft()
            val onVideo = e.y in videoTop..(videoTop + videoH)
            if (onVideo && e.x in endX..(endX + 36f * d)) { onAddClip?.invoke(); return true }
            val reach = 18f * d
            joins().firstOrNull { abs(e.x - it.x) <= reach && abs(e.y - it.y) <= reach }?.let {
                onAddTransition?.invoke(it.id)
                return true
            }
            itemAt(e.x, e.y)?.let { selectedId = if (selectedId == it.id) null else it.id; return true }
            if (e.y in addAudioTop..(addAudioTop + laneH)) { onAddAudio?.invoke(); return true }
            if (e.y in addTextTop..(addTextTop + laneH)) { onAddText?.invoke(); return true }
            if (onVideo) {
                var start = 0L
                for (c in timeline.clips) {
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

    private val pinch = ScaleGestureDetector(context, object : ScaleGestureDetector.SimpleOnScaleGestureListener() {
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

    /** Screen x of our left edge when the finger went down; the ReflectLayout moves it while stretching. */
    private var restingLeft = 0f

    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (event.actionMasked == MotionEvent.ACTION_DOWN) {
            restingLeft = event.rawX - event.x
            userScrubbing = false
            nested.startNestedScroll(ViewCompat.SCROLL_AXIS_HORIZONTAL, ViewCompat.TYPE_TOUCH)
        }
        // Measure the finger against the resting position, or the stretch would eat its own movement.
        val steady = MotionEvent.obtain(event)
        steady.offsetLocation(event.rawX - restingLeft - event.x, 0f)
        if (event.pointerCount > 1) parent?.requestDisallowInterceptTouchEvent(true)
        pinch.onTouchEvent(steady)
        if (!pinch.isInProgress) gestures.onTouchEvent(steady)
        steady.recycle()
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> isPressed = true
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                isPressed = false
                if (scroller.isFinished) userScrubbing = false
                nested.stopNestedScroll(ViewCompat.TYPE_TOUCH)
                val id = dragId
                if (id != null) {
                    val clip = timeline.clips.firstOrNull { it.id == id }
                    val item = items.firstOrNull { it.id == id }
                    val start = dragStart
                    val length = dragDuration
                    val sourceIn = dragSourceIn
                    val mode = drag
                    dragId = null
                    trimShiftMs = 0
                    val changed = when {
                        clip != null -> length != clip.durationMs || sourceIn != clip.sourceInMs
                        item != null -> start != item.startMs || length != item.durationMs || sourceIn != item.sourceInMs
                        else -> false
                    }
                    if (event.actionMasked == MotionEvent.ACTION_UP && changed) {
                        // The playhead goes to the end that was trimmed, so the preview stays on it.
                        if (clip != null) {
                            val from = timeline.startOf(id)
                            positionMs = if (mode == Drag.TRIM_LEFT) from else from + length - 1
                            onScrub?.invoke(positionMs)
                        }
                        onItemChanged?.invoke(id, start, length, sourceIn)
                    } else if (clip != null) {
                        onScrub?.invoke(positionMs)
                    }
                    invalidate()
                }
            }
        }
        return true
    }

    companion object {
        /** "0.5×", "2×". */
        fun speedLabel(speed: Float): String =
            (if (speed % 1f == 0f) speed.toInt().toString() else speed.toString()) + "×"

        fun formatMs(ms: Long): String {
            val s = ms / 1000
            return String.format("%02d:%02d", s / 60, s % 60)
        }
    }
}
