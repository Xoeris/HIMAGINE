package com.xoeris.himagine

import android.graphics.Canvas
import android.graphics.ColorFilter
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PixelFormat
import android.graphics.drawable.Drawable
import androidx.core.graphics.PathParser
import hlib.imaging.Transition

/** The icon of a transition effect, from HLIB.Imaging.Transition's paths on a 24 x 24 grid. */
class TransitionIcon(private val effect: Int) : Drawable() {
    private fun path(filled: Boolean): Path {
        val data = Transition.icon(effect, filled)
        return if (data.isEmpty()) Path() else PathParser.createPathFromPathData(data)
    }

    private val stroked = path(false)
    private val solid = path(true)
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        strokeWidth = 2f; strokeCap = Paint.Cap.ROUND; strokeJoin = Paint.Join.ROUND
    }

    var color: Int
        get() = paint.color
        set(value) { paint.color = value; invalidateSelf() }

    override fun draw(canvas: Canvas) {
        canvas.save()
        canvas.translate(bounds.left.toFloat(), bounds.top.toFloat())
        canvas.scale(bounds.width() / 24f, bounds.height() / 24f)
        paint.style = Paint.Style.STROKE
        canvas.drawPath(stroked, paint)
        paint.style = Paint.Style.FILL
        canvas.drawPath(solid, paint)
        canvas.restore()
    }

    override fun setAlpha(alpha: Int) { paint.alpha = alpha }
    override fun setColorFilter(filter: ColorFilter?) { paint.colorFilter = filter }
    @Deprecated("Deprecated in Java")
    override fun getOpacity() = PixelFormat.TRANSLUCENT
}
