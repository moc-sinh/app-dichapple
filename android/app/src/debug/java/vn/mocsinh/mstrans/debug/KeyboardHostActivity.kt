package vn.mocsinh.mstrans.debug

import android.app.Activity
import android.os.Bundle
import android.text.InputType
import android.view.Gravity
import android.widget.EditText
import android.widget.FrameLayout
import vn.mocsinh.mstrans.core.ApiTotals
import vn.mocsinh.mstrans.core.MemoryStore
import vn.mocsinh.mstrans.core.Settings
import vn.mocsinh.mstrans.ui.ModelViews
import vn.mocsinh.mstrans.ui.colors
import vn.mocsinh.mstrans.ui.dp
import vn.mocsinh.mstrans.ui.matchWidth
import vn.mocsinh.mstrans.ui.vertical

/**
 * Debug builds only: a message box like a chat app's, focused as it opens, so CI can take pictures
 * of the keyboard over it (android/ci/keyboard-screens.sh). `--es text "…"` puts a draft in it.
 */
class KeyboardHostActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (intent.getBooleanExtra("previewCosts", false)) {
            val sample = Settings(MemoryStore())
            ApiTotals.record(sample.store, "LUNA", 0.15, 402000)
            ApiTotals.record(sample.store, "SOL", 0.08, 12500)
            val models = ModelViews(this, sample)
            val body = vertical().apply { setPadding(dp(16), dp(40), dp(16), dp(16)) }
            fun redraw() {
                body.removeAllViews()
                body.addView(models.picker(::redraw) {}, matchWidth())
                body.addView(models.report(), matchWidth())
            }
            redraw()
            setContentView(android.widget.ScrollView(this).apply { setBackgroundColor(colors.page); addView(body) })
            return
        }
        val box = EditText(this).apply {
            hint = "Tin nhắn"
            minLines = 3
            gravity = Gravity.TOP
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_MULTI_LINE or InputType.TYPE_TEXT_FLAG_CAP_SENTENCES
            setText(intent.getStringExtra("text") ?: "")
            setSelection(text.length)
        }
        val density = resources.displayMetrics.density
        setContentView(FrameLayout(this).apply {
            setPadding((16 * density).toInt(), (72 * density).toInt(), (16 * density).toInt(), 0)
            addView(box)
        })
        box.requestFocus()
    }
}
