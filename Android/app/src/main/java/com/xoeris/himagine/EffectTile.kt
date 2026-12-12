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
import android.animation.ValueAnimator
import android.graphics.BitmapShader
import android.graphics.Matrix
import android.graphics.RuntimeShader
import android.os.Build
import android.view.View
import hlib.imaging.Transition
import android.view.animation.LinearInterpolator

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
    private var side = 72 * d
    /** 0..1 progress of the looping preview: the effect brings the picture in, then it rests. */
    private var progress = 1f
    private var animator: ValueAnimator? = null

    override fun onMeasure(w: Int, h: Int) {
        val width = MeasureSpec.getSize(w).takeIf { it > 0 } ?: (80 * d).toInt()
        side = width - 8 * d
        setMeasuredDimension(width, (side + 26 * d).toInt())
    }

    override fun onAttachedToWindow() {
        super.onAttachedToWindow()
        if (effect == 0) return
        animator = ValueAnimator.ofFloat(0f, 1f).apply {
            duration = 2200; repeatCount = ValueAnimator.INFINITE; interpolator = LinearInterpolator()
            addUpdateListener {
                val t = it.animatedFraction
                progress = if (t < 0.65f) { val x = t / 0.65f; x * x * (3 - 2 * x) } else 1f
                invalidate()
            }
            start()
        }
    }

    override fun onDetachedFromWindow() {
        animator?.cancel(); animator = null
        super.onDetachedFromWindow()
    }

    private fun blur(src: Bitmap): Bitmap {
        // A cheap blur: shrink and enlarge twice.
        val small = Bitmap.createScaledBitmap(src, 8, 8, true)
        return Bitmap.createScaledBitmap(small, src.width, src.height, true)
    }

    private var runtime: Any? = null
    private var empty: Bitmap? = null

    @android.annotation.SuppressLint("NewApi")
    private fun realShader(bmp: Bitmap, p: Float): Shader? = runCatching {
        val size = side
        val shader = (runtime as? RuntimeShader) ?: RuntimeShader(Transition.agsl()).also { runtime = it }
        val fit = Matrix().apply { setScale(size / bmp.width, size / bmp.height) }
        val blank = empty ?: Bitmap.createBitmap(2, 2, Bitmap.Config.ARGB_8888).also { empty = it }
        val to = BitmapShader(bmp, Shader.TileMode.CLAMP, Shader.TileMode.CLAMP).apply { setLocalMatrix(fit) }
        val from = BitmapShader(blank, Shader.TileMode.CLAMP, Shader.TileMode.CLAMP)
            .apply { setLocalMatrix(Matrix().apply { setScale(size / 2, size / 2) }) }
        val v = FloatArray(Transition.UNIFORMS)
        Transition.uniforms(effect, p, size, size, v)
        shader.setFloatUniform("uSize", size, size)
        shader.setFloatUniform("uEffect", v[0])
        shader.setFloatUniform("uProgress", v[1])
        shader.setFloatUniform("uHole", v[2], v[3], v[4], v[5])
        shader.setFloatUniform("uTime", v[6])
        shader.setFloatUniform("uTint", v[7], v[8], v[9])
        shader.setInputShader("uFrom", from)
        shader.setInputShader("uTo", to)
        shader
    }.getOrNull()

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
        val p = progress
        val real = if (Build.VERSION.SDK_INT >= 33 && effect != 0 && bmp != null) realShader(bmp, p) else null
        if (real != null) {
            // HLIB.Imaging.Transition's own shader, the one the preview and the export run: identical pictures.
            canvas.translate(box.left, 0f)
            val shaderPaint = Paint().apply { shader = real }
            canvas.drawRect(0f, 0f, box.width(), box.height(), shaderPaint)
            canvas.translate(-box.left, 0f)
        } else when (effect) {
            0 -> { draw(); canvas.drawColor(0x66000000) }
            1 -> draw(p = Paint(paint).apply { alpha = (p * 255).toInt() })
            2 -> draw(dx = -box.width() * (1 - p))
            3 -> if (bmp != null) {
                if (blurred == null) blurred = blur(bmp)
                draw(zoom = 1.1f); draw(src = blurred, zoom = 1.1f, p = Paint(paint).apply { alpha = ((1 - p) * 255).toInt() })
            }
            4 -> draw(zoom = 1f + 0.9f * (1 - p), p = Paint(paint).apply { alpha = (minOf(1f, p * 2) * 255).toInt() })
            5 -> {
                val reveal = Path().apply { addCircle(box.centerX(), box.centerY(), box.width() * 0.75f * p, Path.Direction.CW) }
                canvas.save(); canvas.clipPath(reveal); draw(); canvas.restore()
            }
            6 -> {
                val strips = 5
                for (i in 0 until strips) {
                    canvas.save()
                    canvas.clipRect(box.left, box.top + i * box.height() / strips, box.right, box.top + (i + 1) * box.height() / strips)
                    draw(dx = (if (i % 2 == 0) 1 else -1) * box.width() * (1 - p))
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
            paint.style = Paint.Style.STROKE; paint.strokeWidth = 2.5f * d; paint.color = 0xFF38BDF8.toInt()
            canvas.drawRoundRect(box, r, r, paint); paint.style = Paint.Style.FILL
        }
        text.color = if (on) 0xFF38BDF8.toInt() else Color.WHITE
        canvas.drawText(label, box.centerX(), side + 18 * d, text)
    }
}
