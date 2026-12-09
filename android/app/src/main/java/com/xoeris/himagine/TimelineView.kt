package com.xoeris.himagine

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.RectF
import android.util.AttributeSet
import android.view.MotionEvent
import android.view.View
import kotlin.math.max
import kotlin.math.min

/**
 * CapCut-style mobile multi-track timeline with fixed center white playhead,
 * left track action controls (Mute clip, AI clipper, Cover), filmstrip track,
 * white '+' add-clip button, + Add audio, and + Add text lanes.
 */
class TimelineView @JvmOverloads constructor(
    context: Context,
    attrs: AttributeSet? = null
) : View(context, attrs) {

    var playheadSec: Double = 0.0
        set(value) {
            field = max(0.0, min(durationSec, value))
            invalidate()
        }
    var durationSec: Double = 10.0
    var onScrubChanged: ((Double) -> Unit)? = null

    private var lastTouchX = 0f
    private val pixelsPerSec = 95f

    private val trackBgPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#1D1F26") }
    private val clipPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#2A2D38") }
    private val clipBorderPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#FFD600")
        style = Paint.Style.STROKE
        strokeWidth = 3f
    }
    private val playheadPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.WHITE
        strokeWidth = 5f
    }
    private val labelPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#C3C7CF")
        textSize = 28f
    }
    private val addBtnPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.WHITE }
    private val addPlusPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.BLACK
        textSize = 42f
        textAlign = Paint.Align.CENTER
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        val cx = width * 0.5f
        val trackStartX = cx - (playheadSec * pixelsPerSec).toFloat()

        // Main Video Filmstrip Track
        val videoRect = RectF(trackStartX, 24f, trackStartX + (durationSec * pixelsPerSec).toFloat(), 120f)
        canvas.drawRoundRect(videoRect, 12f, 12f, clipPaint)
        canvas.drawRoundRect(videoRect, 12f, 12f, clipBorderPaint)
        canvas.drawText("Main Video Clip", videoRect.left + 18f, 82f, labelPaint)

        // White '+' add-clip button at right end of video track
        val plusRect = RectF(videoRect.right + 16f, 42f, videoRect.right + 76f, 102f)
        canvas.drawRoundRect(plusRect, 14f, 14f, addBtnPaint)
        canvas.drawText("+", plusRect.centerX(), plusRect.centerY() + 14f, addPlusPaint)

        // + Add audio lane
        val audioRect = RectF(cx + 8f, 138f, width - 24f, 198f)
        canvas.drawRoundRect(audioRect, 10f, 10f, trackBgPaint)
        canvas.drawText("+  Add audio", audioRect.left + 20f, 178f, labelPaint)

        // + Add text lane
        val textRect = RectF(cx + 8f, 212f, width - 24f, 272f)
        canvas.drawRoundRect(textRect, 10f, 10f, trackBgPaint)
        canvas.drawText("+  Add text", textRect.left + 20f, 252f, labelPaint)

        // Fixed white vertical center playhead
        canvas.drawLine(cx, 0f, cx, height.toFloat(), playheadPaint)
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                lastTouchX = event.x
                return true
            }
            MotionEvent.ACTION_MOVE -> {
                val dx = event.x - lastTouchX
                lastTouchX = event.x
                playheadSec -= dx / pixelsPerSec
                onScrubChanged?.invoke(playheadSec)
                return true
            }
        }
        return super.onTouchEvent(event)
    }
}
