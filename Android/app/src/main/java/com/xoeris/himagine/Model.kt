package com.xoeris.himagine

import android.net.Uri
import org.json.JSONArray
import org.json.JSONObject
import xime.studio.Effects
import xime.studio.Transform
import hlib.imaging.Transition

const val LOOK_SIZE = 10

/** The transition from the item before, and the effects at the item's start and end (HLIB.Transition ids). */
data class Fx(val between: Int = 0, val enter: Int = 0, val exit: Int = 0) {
    val isNone: Boolean get() = between == 0 && enter == 0 && exit == 0

    fun toStudio(): Effects = if (isNone) Effects.NONE else Effects(
        between, Transition.defaultMs(between), enter, Transition.defaultMs(enter), exit, Transition.defaultMs(exit))
}

/** Where a visual item sits: offset from the centre (fractions of the canvas), size, clockwise turn and opacity. */
data class Xform(
    val x: Float = 0f,
    val y: Float = 0f,
    val scale: Float = 1f,
    val rotation: Float = 0f,
    val opacity: Float = 1f,
) {
    fun toStudio(grade: FloatArray? = null, crop: FloatArray? = null, look: FloatArray? = null) =
        Transform(x, y, scale, rotation, opacity, grade, crop, look)
}

/** One clip on the main track: a range of a source video placed back to back with the others. */
data class TimelineClip(
    val id: Long,
    val uri: Uri,
    val name: String,
    val sourceInMs: Long,
    val durationMs: Long,
    val sourceDurationMs: Long,
    val muted: Boolean = false,
    val volume: Float = 1f,
    val transform: Xform = Xform(),
    /** 0.5 is half speed. [durationMs] is the length on the timeline, after the change. */
    val speed: Float = 1f,
    /** Below normal speed, make in-between frames instead of repeating them. */
    val smooth: Boolean = true,
    val fx: Fx = Fx(),
    /** A look from HLIB.Imaging.Editing (0 is none) and how strongly it applies. */
    val filter: Int = 0,
    val filterStrength: Float = 1f,
    /** Manual colour adjustments in HLIB order; empty means none. */
    val adjust: List<Float> = emptyList(),
    /** Share cut from the left, top, right and bottom; empty means the whole picture. */
    val crop: List<Float> = emptyList(),
    /** HLIB look: mask kind, feather, invert, size, x, y, turn, sharpen, denoise, motion blur; empty means none. */
    val look: List<Float> = emptyList(),
    /** HLIB combo animation kind; 0 is none. */
    val combo: Int = 0,
    /** HLIB voice tool for the clip's own sound; 0 is none. */
    val clean: Int = 0,
) {
    /** The source position shown [offsetMs] into the clip. */
    fun sourceAt(offsetMs: Long): Long = sourceInMs + (offsetMs * speed.toDouble()).toLong()
}

/** Music or a voiceover, placed freely on the timeline. Any number may overlap. */
data class AudioClip(
    val id: Long,
    val uri: Uri,
    val name: String,
    val startMs: Long,
    val sourceInMs: Long,
    val durationMs: Long,
    val sourceDurationMs: Long,
    val volume: Float = 1f,
    val muted: Boolean = false,
    val voice: Boolean = false,
    val clean: Int = 0,
)

enum class LayerKind { TEXT, IMAGE, VIDEO }

/** Something drawn over the main video. Later layers in the list are drawn on top. */
data class Layer(
    val id: Long,
    val kind: LayerKind,
    val name: String,
    val startMs: Long,
    val durationMs: Long,
    val uri: Uri? = null,
    val text: String = "",
    val color: Int = -1,
    val sourceInMs: Long = 0,
    /** Length of the video behind a VIDEO layer; 0 for text and pictures, which can be any length. */
    val sourceDurationMs: Long = 0,
    val volume: Float = 1f,
    val muted: Boolean = false,
    val transform: Xform = Xform(),
    val fx: Fx = Fx(),
)

/** Everything an edit can change. */
data class Timeline(
    val clips: List<TimelineClip> = emptyList(),
    val audio: List<AudioClip> = emptyList(),
    val layers: List<Layer> = emptyList(),
) {
    val totalMs: Long get() = clips.sumOf { it.durationMs }
    val maxId: Long get() = (clips.map { it.id } + audio.map { it.id } + layers.map { it.id }).maxOrNull() ?: 0
    val isEmpty: Boolean get() = clips.isEmpty() && audio.isEmpty() && layers.isEmpty()
}

/** A project as stored by XIME.Studio's ProjectStore. A draft is one that was never saved by name. */
data class Project(
    val name: String,
    val saved: Boolean,
    val portrait: Boolean,
    val timeline: Timeline,
    /** Canvas width / height; 0 follows the first clip's orientation. */
    val ratio: Float = 0f,
) {
    fun toJson(): String = JSONObject()
        .put("version", 1)
        .put("name", name)
        .put("saved", saved)
        .put("portrait", portrait)
        .put("ratio", ratio.toDouble())
        .put("clips", JSONArray(timeline.clips.map {
            JSONObject().put("id", it.id).put("uri", it.uri.toString()).put("name", it.name).put("in", it.sourceInMs)
                .put("duration", it.durationMs).put("sourceDuration", it.sourceDurationMs).put("muted", it.muted)
                .put("volume", it.volume.toDouble()).put("transform", it.transform.toJson())
                .put("speed", it.speed.toDouble()).put("smooth", it.smooth).put("fx", it.fx.toJson())
                .put("filter", it.filter).put("filterStrength", it.filterStrength.toDouble())
                .put("adjust", JSONArray(it.adjust.map { v -> v.toDouble() }))
                .put("crop", JSONArray(it.crop.map { v -> v.toDouble() }))
                .put("look", JSONArray(it.look.map { v -> v.toDouble() })).put("combo", it.combo).put("clean", it.clean)
        }))
        .put("audio", JSONArray(timeline.audio.map {
            JSONObject().put("id", it.id).put("uri", it.uri.toString()).put("name", it.name).put("start", it.startMs)
                .put("in", it.sourceInMs).put("duration", it.durationMs).put("sourceDuration", it.sourceDurationMs)
                .put("volume", it.volume.toDouble()).put("muted", it.muted).put("voice", it.voice).put("clean", it.clean)
        }))
        .put("layers", JSONArray(timeline.layers.map {
            JSONObject().put("id", it.id).put("kind", it.kind.name).put("name", it.name).put("start", it.startMs)
                .put("duration", it.durationMs).put("uri", it.uri?.toString() ?: "").put("text", it.text)
                .put("color", it.color).put("in", it.sourceInMs).put("sourceDuration", it.sourceDurationMs)
                .put("volume", it.volume.toDouble()).put("muted", it.muted).put("transform", it.transform.toJson()).put("fx", it.fx.toJson())
        }))
        .toString()

    companion object {
        fun fromJson(text: String): Project? = runCatching {
            val o = JSONObject(text)
            val clips = o.getJSONArray("clips").objects().map {
                TimelineClip(it.getLong("id"), Uri.parse(it.getString("uri")), it.getString("name"), it.getLong("in"),
                    it.getLong("duration"), it.getLong("sourceDuration"), it.getBoolean("muted"),
                    it.getDouble("volume").toFloat(), xform(it.getJSONObject("transform")),
                    it.optDouble("speed", 1.0).toFloat(), it.optBoolean("smooth", true), fx(it.optJSONArray("fx")),
                    it.optInt("filter", 0), it.optDouble("filterStrength", 1.0).toFloat(),
                    it.optJSONArray("adjust")?.let { a -> (0 until a.length()).map { i -> a.getDouble(i).toFloat() } }
                        ?: emptyList(),
                    it.optJSONArray("crop")?.let { a -> (0 until a.length()).map { i -> a.getDouble(i).toFloat() } }
                        ?: emptyList(),
                    it.optJSONArray("look")?.let { a -> (0 until a.length()).map { i -> a.getDouble(i).toFloat() } }
                        ?: emptyList(), it.optInt("combo", 0), it.optInt("clean", 0))
            }
            val audio = o.getJSONArray("audio").objects().map {
                AudioClip(it.getLong("id"), Uri.parse(it.getString("uri")), it.getString("name"), it.getLong("start"),
                    it.getLong("in"), it.getLong("duration"), it.getLong("sourceDuration"),
                    it.getDouble("volume").toFloat(), it.getBoolean("muted"), it.getBoolean("voice"),
                    it.optInt("clean", 0))
            }
            val layers = o.getJSONArray("layers").objects().map {
                Layer(it.getLong("id"), LayerKind.valueOf(it.getString("kind")), it.getString("name"),
                    it.getLong("start"), it.getLong("duration"),
                    it.getString("uri").takeIf { u -> u.isNotEmpty() }?.let(Uri::parse), it.getString("text"),
                    it.getInt("color"), it.getLong("in"), it.getLong("sourceDuration"),
                    it.getDouble("volume").toFloat(), it.getBoolean("muted"), xform(it.getJSONObject("transform")),
                    fx(it.optJSONArray("fx")))
            }
            Project(o.getString("name"), o.getBoolean("saved"), o.getBoolean("portrait"), Timeline(clips, audio, layers),
                o.optDouble("ratio", 0.0).toFloat())
        }.getOrNull()

        private fun JSONArray.objects() = (0 until length()).map { getJSONObject(it) }

        private fun Fx.toJson() = JSONArray(listOf(between, enter, exit))

        private fun fx(a: JSONArray?) = if (a == null) Fx() else Fx(a.getInt(0), a.getInt(1), a.getInt(2))

        private fun Xform.toJson() = JSONObject().put("x", x.toDouble()).put("y", y.toDouble())
            .put("scale", scale.toDouble()).put("rotation", rotation.toDouble()).put("opacity", opacity.toDouble())

        private fun xform(o: JSONObject) = Xform(o.getDouble("x").toFloat(), o.getDouble("y").toFloat(),
            o.getDouble("scale").toFloat(), o.getDouble("rotation").toFloat(), o.getDouble("opacity").toFloat())
    }
}
