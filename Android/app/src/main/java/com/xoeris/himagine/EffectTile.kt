package com.xoeris.himagine

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.graphics.Shader
import android.view.View

/**
 * One square preview in the effect picker, like a CapCut effect tile: the clip's own frame with the effect's look drawn
 * on it, and the name underneath. [effect] follows HLIB.Imaging.Transition's order.
 */
class EffectTile(context: Context, private val effect: Int, private val label: String) : View(context) {
    var frame: Bitmap? = null
        set(value) { field = value; blurred = null; invalidate() }
    var on = false
        set(value) { field = value; invalidate() }
    private var blurred: Bitmap? = null
    private val d = resources.displayMetrics.density
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
    private val text = Paint(Paint.ANTI_ALIAS_FLAG).apply { textSize = 12 * d; textAlign = Paint.Align.CENTER }
    private val side = (72 * d)

    override fun onMeasure(w: Int, h: Int) = setMeasuredDimension((side + 8 * d).toInt(), (side + 26 * d).toInt())

    private fun blur(src: Bitmap): Bitmap {
        // A cheap blur: shrink and enlarge twice.
        val small = Bitmap.createScaledBitmap(src, 8, 8, true)
        return Bitmap.createScaledBitmap(small, src.width, src.height, true)
    }

    override fun onDraw(canvas: Canvas) {
        val box = RectF(4 * d, 0f, 4 * d + side, side)
        val r = 14 * d
        val clip = Path().apply { addRoundRect(box, r, r, Path.Direction.CW) }
        canvas.save()
        canvas.clipPath(clip)
        canvas.drawColor(0xFF1C1C1E.toInt())
        val bmp = frame
        fun draw(dx: Float = 0f, dy: Float = 0f, zoom: Float = 1f, p: Paint = paint, src: Bitmap? = bmp) {
            if (src == null) return
            val w = box.width() * zoom
            val h = box.height() * zoom
            canvas.drawBitmap(src, null, RectF(box.centerX() - w / 2 + dx, box.centerY() - h / 2 + dy,
                box.centerX() + w / 2 + dx, box.centerY() + h / 2 + dy), p)
        }
        when (effect) {
            0 -> { draw(); canvas.drawColor(0x66000000) }
            1 -> {
                draw()
                paint.shader = LinearGradient(box.left, 0f, box.right, 0f, Color.BLACK, Color.TRANSPARENT, Shader.TileMode.CLAMP)
                canvas.drawRect(box, paint); paint.shader = null
            }
            2 -> { draw(dx = -box.width() * 0.32f) }
            3 -> if (bmp != null) { if (blurred == null) blurred = blur(bmp); draw(src = blurred, zoom = 1.1f) }
            4 -> draw(zoom = 1.55f)
            5 -> {
                draw()
                val hole = Path().apply {
                    addRect(box, Path.Direction.CW)
                    addCircle(box.centerX(), box.centerY(), box.width() * 0.2f, Path.Direction.CCW)
                }
                paint.color = Color.BLACK; canvas.drawPath(hole, paint)
            }
            6 -> {
                val strips = 5
                for (i in 0 until strips) {
                    canvas.save()
                    canvas.clipRect(box.left, box.top + i * box.height() / strips, box.right, box.top + (i + 1) * box.height() / strips)
                    draw(dx = if (i % 2 == 0) box.width() * 0.2f else -box.width() * 0.2f)
                    canvas.restore()
                }
            }
        }
        canvas.restore()
        if (effect == 0) {
            paint.color = Color.WHITE; paint.style = Paint.Style.STROKE; paint.strokeWidth = 2.5f * d
            canvas.drawCircle(box.centerX(), box.centerY(), 14 * d, paint)
            canvas.drawLine(box.centerX() - 10 * d, box.centerY() + 10 * d, box.centerX() + 10 * d, box.centerY() - 10 * d, paint)
            paint.style = Paint.Style.FILL
        }
        if (on) {
            paint.style = Paint.Style.STROKE; paint.strokeWidth = 2.5f * d; paint.color = 0xFFFFD600.toInt()
            canvas.drawRoundRect(box, r, r, paint); paint.style = Paint.Style.FILL
        }
        text.color = if (on) 0xFFFFD600.toInt() else Color.WHITE
        canvas.drawText(label, box.centerX(), side + 18 * d, text)
    }
}
