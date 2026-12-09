package com.xoeris.himagine

import android.graphics.Bitmap
import android.os.Bundle
import android.widget.ImageView
import android.widget.TextView
import androidx.appcompat.app.AppCompatActivity
import hlib.imaging.HlibImaging
import java.nio.ByteBuffer

class EditorActivity : AppCompatActivity() {
    private var imaging: HlibImaging? = null
    private lateinit var previewBitmap: Bitmap
    private lateinit var rgbaBytes: ByteArray
    private lateinit var previewView: ImageView
    private lateinit var txtTimecode: TextView
    private lateinit var timelineView: TimelineView

    private val previewW = 360
    private val previewH = 202

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_editor)

        previewView = findViewById(R.id.previewView)
        txtTimecode = findViewById(R.id.txtTimecode)
        timelineView = findViewById(R.id.timelineView)

        previewBitmap = Bitmap.createBitmap(previewW, previewH, Bitmap.Config.ARGB_8888)
        rgbaBytes = ByteArray(previewW * previewH * 4)

        imaging = HlibImaging(1920, 1080, 60.0).apply {
            val vTrack = addTrack("Main Video", 0)
            addClip(vTrack, "Main Shot", "media/main.mp4", 0.0, 10.0, 0xFFFFD600.toInt())
        }

        findViewById<TextView>(R.id.btnClose).setOnClickListener { finish() }
        timelineView.onScrubChanged = { sec -> renderAt(sec) }
        renderAt(0.0)
    }

    private fun renderAt(sec: Double) {
        imaging?.renderFrame(sec, previewW, previewH, rgbaBytes)
        previewBitmap.copyPixelsFromBuffer(ByteBuffer.wrap(rgbaBytes))
        previewView.setImageBitmap(previewBitmap)
        val total = timelineView.durationSec.toInt()
        val cur = sec.toInt()
        txtTimecode.text = String.format("%02d:%02d / %02d:%02d", cur / 60, cur % 60, total / 60, total % 60)
    }

    override fun onDestroy() {
        imaging?.close()
        imaging = null
        super.onDestroy()
    }
}
