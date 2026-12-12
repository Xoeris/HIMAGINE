package com.xoeris.himagine

import android.graphics.RenderEffect
import android.graphics.RuntimeShader
import android.os.Build
import android.view.View
import hlib.imaging.Editing

/**
 * Shows HLIB's look shader (mask, sharpen, denoise, motion blur, colour) on a view, the same code the exporter runs on
 * the GPU, so the preview and the saved video match. Needs Android 13; older phones show the colour only.
 */
object LookEffect {
    val available get() = Build.VERSION.SDK_INT >= 33

    private val source: String by lazy {
        """
        uniform shader uFrame;
        uniform float2 uSize;
        uniform float2 uTap;
        uniform float4 uLook0;
        uniform float4 uLook1;
        uniform float4 uLook2;
        uniform float4 uG0;
        uniform float4 uG1;
        uniform float4 uG2;
        uniform float uGraded;
        vec4 frameAt(vec2 d) { return vec4(uFrame.eval(float2(d.x * uSize.x, (1.0 - d.y) * uSize.y))); }
        ${Editing.lookGlsl()}
        half4 main(float2 fc) {
          vec2 d = float2(fc.x / uSize.x, 1.0 - fc.y / uSize.y);
          vec4 c = lookApply(d);
          return half4(c.rgb * c.a, c.a);
        }
        """.trimIndent()
    }

    private val shaders = HashMap<View, Pair<RuntimeShader, String>>()

    /** Applies [look] and [grade] to [view], which is [w] by [h] pixels; both null removes the effect. */
    fun apply(view: View, look: FloatArray?, grade: FloatArray?, w: Int, h: Int) {
        if (!available) return
        if (look == null && grade == null) {
            if (shaders.remove(view) != null) view.setRenderEffect(null)
            return
        }
        val l = look ?: FloatArray(Editing.LOOK)
        val key = l.contentToString() + (grade?.contentToString() ?: "-") + "$w,$h"
        val have = shaders[view]
        if (have != null && have.second == key) return
        val shader = have?.first ?: RuntimeShader(source)
        shader.setFloatUniform("uSize", w.toFloat(), h.toFloat())
        shader.setFloatUniform("uTap", 1f / w, 1f / h)
        shader.setFloatUniform("uLook0", l[0], l[1], l[2], l[3])
        shader.setFloatUniform("uLook1", l[4], l[5], l[6], l[7])
        shader.setFloatUniform("uLook2", l[8], l[9], w.toFloat() / h, 0f)
        val g = grade
        shader.setFloatUniform("uGraded", if (g != null) 1f else 0f)
        shader.setFloatUniform("uG0", g?.get(0) ?: 0f, g?.get(1) ?: 0f, g?.get(2) ?: 0f, g?.get(4) ?: 0f)
        shader.setFloatUniform("uG1", g?.get(5) ?: 0f, g?.get(6) ?: 0f, g?.get(7) ?: 0f, g?.get(9) ?: 0f)
        shader.setFloatUniform("uG2", g?.get(10) ?: 0f, g?.get(11) ?: 0f, g?.get(12) ?: 0f, g?.get(14) ?: 0f)
        shaders[view] = shader to key
        view.setRenderEffect(RenderEffect.createRuntimeShaderEffect(shader, "uFrame"))
    }
}
