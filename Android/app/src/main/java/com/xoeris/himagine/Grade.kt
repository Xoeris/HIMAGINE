package com.xoeris.himagine

import hlib.imaging.Editing

/** A clip's colour: a look from HLIB plus the manual adjustments, both as HLIB.Imaging.Editing numbers. */
object Grade {
    val adjustments get() = Editing.ADJUSTMENTS

    /** The numbers a look and the clip's own adjustments make together. */
    fun values(filter: Int, strength: Float, adjust: List<Float>): FloatArray {
        val look = Editing.filterValues(filter, strength)
        return FloatArray(adjustments) { i -> look[i] + adjust.getOrElse(i) { 0f } }
    }

    /** The 4x5 colour matrix, or null when nothing changes. */
    fun matrix(clip: TimelineClip): FloatArray? {
        if (clip.filter == 0 && clip.adjust.all { it == 0f }) return null
        return Editing.adjustMatrix(values(clip.filter, clip.filterStrength, clip.adjust))
    }

    /** The same matrix with its offsets in 0..255, which is what android.graphics.ColorMatrix wants. */
    fun forView(matrix: FloatArray): FloatArray = matrix.copyOf().also { for (r in 0 until 4) it[r * 5 + 4] *= 255f }
}
