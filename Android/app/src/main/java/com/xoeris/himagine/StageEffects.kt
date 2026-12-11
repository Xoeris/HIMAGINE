package com.xoeris.himagine

import android.graphics.Bitmap
import android.graphics.BitmapShader
import android.graphics.Canvas
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.RenderEffect
import android.graphics.RuntimeShader
import android.graphics.Shader
import android.media.MediaMetadataRetriever
import android.net.Uri
import android.os.Build
import android.view.View
import androidx.annotation.RequiresApi
import hlib.imaging.Transition
import xime.studio.Effects
import xime.studio.Placement
import java.util.concurrent.Executors

/** Previews HLIB's transitions on the stage with the same shader the export uses. Needs Android 13; older ones fade. */
class StageEffects(private val stage: View) {

    /** The still picture on the other side of a cut: a video frame, or a bitmap. */
    data class Source(val video: Uri?, val atMs: Long, val bitmap: Bitmap?, val sizing: Placement.Sizing, val transform: Xform) {
        val key get() = listOf(video, atMs, bitmap?.generationId, transform)
    }

    private val active = HashSet<View>()
    private val frozen = HashMap<List<Any?>, Bitmap>()
    private val loading = HashSet<List<Any?>>()
    private val loader = Executors.newSingleThreadExecutor()
    private val empty = Bitmap.createBitmap(1, 1, Bitmap.Config.ARGB_8888)

    fun apply(view: View, phase: Effects.Phase?, source: () -> Source?) {
        if (phase == null || view.width == 0) {
            if (active.remove(view)) {
                if (Build.VERSION.SDK_INT >= 33) view.setRenderEffect(null)
                view.alpha = 1f
            }
            return
        }
        active.add(view)
        if (Build.VERSION.SDK_INT < 33) {
            view.alpha = if (phase.role == Transition.ROLE_OUT) 1f - phase.progress else phase.progress
            return
        }
        val between = phase.role == Transition.ROLE_BETWEEN || phase.role == Transition.ROLE_BETWEEN_NEXT
        render(view, phase, if (between) source()?.let(::picture) else null)
    }

    @RequiresApi(33)
    private fun render(view: View, phase: Effects.Phase, still: Bitmap?) {
        // A new shader each time: a RenderEffect keeps a reference to the one it was made from.
        val shader = RuntimeShader(source)
        val values = FloatArray(Transition.UNIFORMS)
        Transition.uniforms(phase.effect, phase.progress, view.width.toFloat(), view.height.toFloat(), values)
        shader.setFloatUniform("uSize", view.width.toFloat(), view.height.toFloat())
        shader.setFloatUniform("uEffect", values[0])
        shader.setFloatUniform("uProgress", values[1])
        shader.setFloatUniform("uHole", values[2], values[3], values[4], values[5])
        shader.setFloatUniform("uTime", values[6])
        shader.setFloatUniform("uTint", values[7], values[8], values[9])
        // The item on screen is the side being left when it goes out or hands over to the next one.
        val leaving = phase.role == Transition.ROLE_OUT || phase.role == Transition.ROLE_BETWEEN_NEXT
        val other = BitmapShader(still ?: empty, Shader.TileMode.CLAMP, Shader.TileMode.CLAMP)
        shader.setInputShader(if (leaving) "uTo" else "uFrom", other)
        view.setRenderEffect(RenderEffect.createRuntimeShaderEffect(shader, if (leaving) "uFrom" else "uTo"))
    }

    private val source by lazy { Transition.agsl() }

    /** The source drawn on a canvas the size of the stage, or null until its video frame has been read. */
    private fun picture(s: Source): Bitmap? {
        val key = s.key + listOf(stage.width, stage.height)
        frozen[key]?.let { return it }
        if (s.video == null) return s.bitmap?.let { compose(it, s).also { done -> frozen[key] = done } }
        if (loading.add(key)) {
            val context = stage.context.applicationContext
            loader.execute {
                val frame = runCatching {
                    val reader = MediaMetadataRetriever()
                    try {
                        reader.setDataSource(context, s.video)
                        reader.getFrameAtTime(s.atMs * 1000, MediaMetadataRetriever.OPTION_CLOSEST)
                    } finally {
                        reader.release()
                    }
                }.getOrNull()
                stage.post {
                    if (frame != null) {
                        if (frozen.size > 8) frozen.clear()
                        frozen[key] = compose(frame, s)
                    }
                }
            }
        }
        return null
    }

    private fun compose(content: Bitmap, s: Source): Bitmap {
        val out = Bitmap.createBitmap(stage.width, stage.height, Bitmap.Config.ARGB_8888)
        val size = Placement.size(s.sizing, content.width.toFloat(), content.height.toFloat(), out.width.toFloat(),
            out.height.toFloat(), s.transform.scale)
        val matrix = Matrix().apply {
            postScale(size[0] / content.width, size[1] / content.height)
            postTranslate(-size[0] / 2, -size[1] / 2)
            postRotate(s.transform.rotation)
            postTranslate(out.width * (0.5f + s.transform.x), out.height * (0.5f + s.transform.y))
        }
        Canvas(out).drawBitmap(content, matrix, Paint(Paint.FILTER_BITMAP_FLAG).apply {
            alpha = (s.transform.opacity * 255).toInt()
        })
        return out
    }
}
