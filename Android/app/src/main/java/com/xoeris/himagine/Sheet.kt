package com.xoeris.himagine

import android.app.Activity
import android.graphics.Color
import android.graphics.drawable.GradientDrawable
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.WindowManager
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.TextView
import xime.ui.bar.LinearProgressBar
import xime.ui.dialog.BottomDialog

private val GOLD = Color.parseColor("#FFD600")

/** A blurred glass bottom sheet with a title, any content and a row of buttons. */
class Sheet(private val activity: Activity, title: String) {

    val dialog = BottomDialog(activity)
    private val view: View = activity.layoutInflater.inflate(R.layout.sheet_glass, null)
    private val buttons: LinearLayout = view.findViewById(R.id.sheetButtons)
    private val density = activity.resources.displayMetrics.density

    init {
        view.findViewById<TextView>(R.id.sheetTitle).text = title
    }

    fun content(child: View): Sheet {
        view.findViewById<FrameLayout>(R.id.sheetBody).addView(child, FrameLayout.LayoutParams(-1, -2))
        return this
    }

    fun message(text: String): Sheet = content(TextView(activity).apply {
        this.text = text
        textSize = 14f
        setTextColor(0xCCFFFFFF.toInt())
    })

    /** Adds a button after the ones already there. [primary] is the filled gold one; [closes] dismisses the sheet. */
    fun button(label: String, primary: Boolean = false, closes: Boolean = true, onClick: () -> Unit = {}): Sheet {
        buttons.addView(TextView(activity).apply {
            text = label
            textSize = 14f
            gravity = Gravity.CENTER
            setTextColor(if (primary) Color.BLACK else GOLD)
            if (primary) background = GradientDrawable().apply { cornerRadius = 20 * density; setColor(GOLD) }
            setPadding((22 * density).toInt(), 0, (22 * density).toInt(), 0)
            setOnClickListener {
                if (closes) dialog.dismiss()
                onClick()
            }
        }, LinearLayout.LayoutParams(-2, (40 * density).toInt()).apply { marginStart = (8 * density).toInt() })
        return this
    }

    /**
     * Shows the sheet. [dim] darkens the screen behind it; [onCancel] runs when it is closed by Back, a swipe or a tap
     * outside; with [cancelable] false only its buttons close it.
     */
    fun show(dim: Boolean = true, cancelable: Boolean = true, onCancel: () -> Unit = {}): BottomDialog {
        dialog.setContentView(view as View)
        dialog.setCancelable(cancelable)
        dialog.setOnCancelListener { onCancel() }
        dialog.behavior.isDraggable = cancelable
        dialog.window?.apply {
            if (!dim) clearFlags(WindowManager.LayoutParams.FLAG_DIM_BEHIND)
            setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
        }
        dialog.show()
        (view.parent as? ViewGroup)?.setBackgroundColor(Color.TRANSPARENT)
        return dialog
    }
}

/** XIME's progress bar in the app's colours. With [onChange] set it is a slider; [text] replaces the percentage. */
fun progressBar(
    activity: Activity, max: Int, value: Int, text: ((Int) -> String)? = null,
    onChange: ((Int) -> Unit)? = null, onRelease: () -> Unit = {},
) = LinearProgressBar(activity).apply {
    val density = activity.resources.displayMetrics.density
    setProgressStyle(2)
    setShowIndicator(false)
    setProgressHeight(16 * density)
    setProgressColor(GOLD)
    setTrackColor(0x33FFFFFF)
    setMax(max)
    setProgress(value)
    if (text != null) setValueFormatter { text(it) }
    if (onChange != null) setOnSeekBarChangeListener(object : LinearProgressBar.OnSeekBarChangeListener {
        override fun onProgressChanged(linearTrackBar: LinearProgressBar, progress: Int, fromUser: Boolean) {
            if (fromUser) onChange(progress)
        }
        override fun onStartTrackingTouch(linearTrackBar: LinearProgressBar) = Unit
        override fun onStopTrackingTouch(linearTrackBar: LinearProgressBar) = onRelease()
    })
}
