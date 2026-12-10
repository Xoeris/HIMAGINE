package com.xoeris.himagine

import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.roundToInt
import kotlin.math.sin

/** The magnet: pulls a placement onto the canvas centre and edges, to every 45 degrees and to the fitted size. */
object Snap {
    private const val DEGREES = 4f
    private const val SIZE = 0.04f

    /** Where a guide line goes, as a fraction of the canvas, or null on an axis that did not snap. */
    data class Result(val transform: Xform, val guideX: Float?, val guideY: Float?, val turned: Boolean, val sized: Boolean) {
        /** What is snapped right now, to tell when something new catches. */
        val key: String get() = "$guideX $guideY ${if (turned) transform.rotation else ""} $sized"
        val any: Boolean get() = guideX != null || guideY != null || turned || sized
    }

    /**
     * [width] and [height] are the item's size on the canvas at [t]'s scale, [reach] how close in pixels counts.
     * Each of [turn], [resize] and [move] says whether the gesture is changing that, so the magnet leaves alone what
     * the finger is not touching.
     */
    fun apply(t: Xform, width: Float, height: Float, canvasW: Float, canvasH: Float, reach: Float,
              move: Boolean = true, turn: Boolean = true, resize: Boolean = true): Result {
        var out = t
        var turned = false
        var sized = false
        if (turn) {
            val nearest = (t.rotation / 45f).roundToInt() * 45f
            if (abs(t.rotation - nearest) <= DEGREES) {
                out = out.copy(rotation = nearest)
                turned = true
            }
        }
        var w = width
        var h = height
        if (resize && abs(t.scale - 1f) <= SIZE) {
            out = out.copy(scale = 1f)
            w /= t.scale
            h /= t.scale
            sized = true
        }
        var guideX: Float? = null
        var guideY: Float? = null
        if (move) {
            val radians = Math.toRadians(out.rotation.toDouble())
            val c = abs(cos(radians)).toFloat()
            val s = abs(sin(radians)).toFloat()
            axis(out.x * canvasW, (w * c + h * s) / 2, canvasW, reach)?.let { (offset, line) ->
                out = out.copy(x = offset / canvasW); guideX = line
            }
            axis(out.y * canvasH, (w * s + h * c) / 2, canvasH, reach)?.let { (offset, line) ->
                out = out.copy(y = offset / canvasH); guideY = line
            }
        }
        return Result(out, guideX, guideY, turned, sized)
    }

    /** Offset from the centre and guide position for the closest of: centred, start edges flush, end edges flush. */
    private fun axis(offset: Float, half: Float, canvas: Float, reach: Float): Pair<Float, Float>? =
        listOf(0f to 0.5f, (half - canvas / 2) to 0f, (canvas / 2 - half) to 1f)
            .filter { abs(offset - it.first) <= reach }
            .minByOrNull { abs(offset - it.first) }
}
