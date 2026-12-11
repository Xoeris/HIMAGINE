package com.xoeris.himagine

import android.app.Activity
import android.content.Context
import android.graphics.Color
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.TextView
import hlib.imaging.Editing
import xime.ui.common.Switch
import xime.ui.layout.BlurLayout
import xime.ui.layout.FlowLayout
import xime.ui.layout.ReflectLayout

/** What to export: a step on each of HLIB's scales, kept between projects. */
class ExportSettings(context: Context) {
    private val prefs = context.getSharedPreferences("export", Context.MODE_PRIVATE)

    var resolutionStep = prefs.getInt("resolution", 2)
        set(v) { field = v; prefs.edit().putInt("resolution", v).apply() }
    var frameRateStep = prefs.getInt("frameRate", 2)
        set(v) { field = v; prefs.edit().putInt("frameRate", v).apply() }
    /** -1 follows what suits the resolution and frame rate. */
    var chosenMbpsStep = prefs.getInt("mbps", -1)
        set(v) { field = v; prefs.edit().putInt("mbps", v).apply() }
    var opticalFlow = prefs.getBoolean("opticalFlow", false)
        set(v) { field = v; prefs.edit().putBoolean("opticalFlow", v).apply() }

    val shortSide get() = Editing.resolution(resolutionStep)
    val frameRate get() = Editing.frameRate(frameRateStep)
    val recommendedMbpsStep get() = Editing.recommendedMbpsStep(shortSide, frameRate)
    val mbps get() = Editing.mbps(if (chosenMbpsStep < 0) recommendedMbpsStep else chosenMbpsStep)

    val label get() = resolutionName(resolutionStep).uppercase()

    companion object {
        fun resolutionName(step: Int) = when (Editing.resolution(step)) {
            1440 -> "2k"
            2160 -> "4k"
            else -> "${Editing.resolution(step)}p"
        }
    }
}

/** The export settings, in a blurred panel that drops down under the header. */
class ExportPanel(
    private val activity: Activity, private val settings: ExportSettings, private val durationMs: Long,
    private val onChange: () -> Unit, private val onClose: () -> Unit,
) {
    private val d = activity.resources.displayMetrics.density
    private val root = activity.findViewById<FrameLayout>(android.R.id.content)
    private var overlay: FrameLayout? = null
    private lateinit var resolutionNote: TextView
    private lateinit var bitrateNote: TextView
    private lateinit var size: TextView

    val isOpen get() = overlay != null

    private fun dp(v: Int) = (v * d).toInt()

    /** Opens below [anchor]. */
    fun show(anchor: View) {
        val top = IntArray(2).also(anchor::getLocationInWindow)[1] + anchor.height -
            IntArray(2).also(root::getLocationInWindow)[1]
        val column = LinearLayout(activity).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(22), dp(18), dp(22), dp(16))
        }
        resolutionNote = note()
        bitrateNote = note()
        size = note().apply { gravity = Gravity.CENTER }

        val bitrate = slider(settings.chosenMbpsStep.takeIf { it >= 0 } ?: settings.recommendedMbpsStep,
            { "${Editing.mbps(it)}M" }) { settings.chosenMbpsStep = it; refresh() }
        fun follow() { if (settings.chosenMbpsStep < 0) bitrate.setProgress(settings.recommendedMbpsStep) }

        column.addView(heading("Resolution", resolutionNote))
        column.addView(slider(settings.resolutionStep, { ExportSettings.resolutionName(it) }) {
            settings.resolutionStep = it; follow(); refresh()
        })
        column.addView(scale { ExportSettings.resolutionName(it) })

        column.addView(heading("Frame rate", note().apply { text = "Higher is smoother" }))
        column.addView(slider(settings.frameRateStep, { "${Editing.frameRate(it)} fps" }) {
            settings.frameRateStep = it; follow(); refresh()
        })
        column.addView(scale { "${Editing.frameRate(it)}" })

        column.addView(LinearLayout(activity).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            addView(LinearLayout(activity).apply {
                orientation = LinearLayout.VERTICAL
                addView(title("Optical flow"))
                addView(note().apply { text = "Builds in-between frames from motion. Exports slower." ; gravity = Gravity.START })
            }, LinearLayout.LayoutParams(0, -2, 1f))
            addView(Switch(activity).apply {
                isChecked = settings.opticalFlow
                contentDescription = "Optical flow"
                setOnCheckedChangeListener { _, on -> settings.opticalFlow = on }
            })
        }, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(18) })

        column.addView(heading("Bitrate (Mbps)", bitrateNote))
        column.addView(bitrate)
        column.addView(scale { "${Editing.mbps(it)}" })
        column.addView(size, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(18) })
        refresh()

        val panel = activity.layoutInflater.inflate(R.layout.dropdown_glass, root, false)
        panel.findViewById<FrameLayout>(R.id.dropdownBody).addView(ReflectLayout(activity).apply {
            setOrientation(ReflectLayout.ORIENTATION_VERTICAL)
            addView(FlowLayout(activity).apply { addView(column) }, ViewGroup.LayoutParams(-1, -2))
        }, FrameLayout.LayoutParams(-1, -2))
        panel.isClickable = true
        // Blur the editor under the panel; by default it would blur only its own parent, the dimmed overlay.
        (panel as BlurLayout).setBlurRootView(activity.findViewById(R.id.editorRoot))

        overlay = FrameLayout(activity).apply {
            setBackgroundColor(0x66000000)
            setOnClickListener { dismiss() }
            addView(panel, FrameLayout.LayoutParams(-1, -2).apply { setMargins(dp(8), dp(6), dp(8), dp(8)) })
        }
        // It starts under the header, so Export and the resolution button stay in reach.
        root.addView(overlay, FrameLayout.LayoutParams(-1, -1).apply { topMargin = top })
        overlay?.alpha = 0f
        panel.translationY = -dp(40).toFloat()
        overlay?.animate()?.alpha(1f)?.setDuration(180)?.start()
        panel.animate().translationY(0f).setDuration(220).start()
    }

    fun dismiss() {
        val open = overlay ?: return
        overlay = null
        open.animate().alpha(0f).setDuration(150).withEndAction { root.removeView(open) }.start()
        onClose()
    }

    private fun refresh() {
        resolutionNote.text = when (settings.shortSide) {
            480 -> "Small files, soft picture"
            720 -> "Standard definition for sharing"
            1080 -> "Full HD, right for most videos"
            1440 -> "Sharper than Full HD"
            else -> "Ultra HD, large files"
        }
        bitrateNote.text = "Recommended for this video (${Editing.mbps(settings.recommendedMbpsStep)})"
        val megabytes = Editing.bytes(durationMs, settings.mbps) / 1_000_000
        size.text = "Estimated file size: $megabytes MB"
        onChange()
    }

    private fun title(text: String) = TextView(activity).apply {
        this.text = text
        textSize = 16f
        setTextColor(Color.WHITE)
    }

    private fun note() = TextView(activity).apply {
        textSize = 12f
        setTextColor(0x80FFFFFF.toInt())
        gravity = Gravity.END
    }

    private fun heading(text: String, note: TextView) = LinearLayout(activity).apply {
        orientation = LinearLayout.HORIZONTAL
        gravity = Gravity.CENTER_VERTICAL
        addView(title(text))
        addView(note, LinearLayout.LayoutParams(0, -2, 1f).apply { marginStart = dp(12) })
        layoutParams = LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(14); bottomMargin = dp(10) }
    }

    private fun slider(step: Int, name: (Int) -> String, onStep: (Int) -> Unit) =
        progressBar(activity, Editing.STEPS - 1, step, text = name, onChange = onStep)

    /** The five values under a slider, the ends flush with its ends. */
    private fun scale(name: (Int) -> String) = LinearLayout(activity).apply {
        orientation = LinearLayout.HORIZONTAL
        for (i in 0 until Editing.STEPS) {
            val end = i == 0 || i == Editing.STEPS - 1
            addView(TextView(activity).apply {
                text = name(i)
                textSize = 11f
                setTextColor(0x99FFFFFF.toInt())
                gravity = if (i == 0) Gravity.START else if (end) Gravity.END else Gravity.CENTER
            }, LinearLayout.LayoutParams(0, -2, if (end) 0.5f else 1f))
        }
        layoutParams = LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(6) }
    }
}
