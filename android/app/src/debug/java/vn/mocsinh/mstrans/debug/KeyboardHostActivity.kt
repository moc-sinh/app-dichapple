package vn.mocsinh.mstrans.debug

import android.app.Activity
import android.os.Bundle
import android.text.InputType
import android.view.Gravity
import android.widget.EditText
import android.widget.FrameLayout

/**
 * Debug builds only: a message box like a chat app's, focused as it opens, so CI can take pictures
 * of the keyboard over it (android/ci/keyboard-screens.sh). `--es text "…"` puts a draft in it.
 */
class KeyboardHostActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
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
