package vn.mocsinh.mstrans.ui

import android.app.Activity
import android.app.AlertDialog
import android.app.KeyguardManager
import android.content.Intent
import android.os.Bundle
import android.text.InputType
import android.util.Patterns
import android.view.View
import android.view.WindowManager
import android.widget.ScrollView
import vn.mocsinh.mstrans.AppLock
import vn.mocsinh.mstrans.MSTransApp

/** Private screen. The IME only needs the address index. No password goes to the clipboard. */
class AccountsActivity : Activity() {
    private val secrets get() = MSTransApp.of(this).store.secrets
    private var pending: (() -> Unit)? = null
    private var reveal: AlertDialog? = null

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        window.addFlags(WindowManager.LayoutParams.FLAG_SECURE)
        if (!AppLock.active(this)) return finish()
        draw()
    }

    private fun draw() {
        val c = colors
        val address = field("Địa chỉ Gmail").apply {
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS
            importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO
            isSaveEnabled = false
        }
        val password = field("Mật khẩu (không bắt buộc)", secret = true)
        val save = pill("Lưu trên máy này", style = PillStyle.PRIMARY) {
            val email = address.text.toString().trim().lowercase()
            if (email.length > 254 || !Patterns.EMAIL_ADDRESS.matcher(email).matches()) {
                toast("Kiểm tra lại địa chỉ email.")
                return@pill
            }
            val store = {
                val saved = secrets.save(email, password.text.toString())
                password.text.clear()
                if (saved) draw() else toast("Chưa lưu được. Kiểm tra khóa màn hình rồi thử lại.")
            }
            if (password.text.isEmpty()) store() else authenticate(store)
        }
        val body = vertical(12).apply {
            setPadding(dp(16), dp(12), dp(16), dp(32))
            addView(section("Thêm hoặc cập nhật", "Chỉ địa chỉ hiện trên bàn phím khi điền email. Để trống mật khẩu nếu muốn giữ mật khẩu đã lưu.",
                listOf(address, password)))
            addView(save, matchWidth())
            for (email in secrets.emails()) {
                val rows = mutableListOf<View>()
                rows.add(row(email, null, c.green) { address.setText(email); password.text.clear() })
                if (secrets.hasPassword(email)) rows.add(row("Xem mật khẩu", null) {
                    authenticate { showPassword(email) }
                })
                rows.add(row("Xóa khỏi máy", null, c.red) {
                    confirm("Xóa $email?", "Địa chỉ và mật khẩu sẽ bị xóa khỏi MSTrans.", "Xóa") {
                        if (secrets.remove(email)) draw() else toast("Chưa xóa được.")
                    }
                })
                addView(section(null, null, rows))
            }
        }
        setContentView(vertical().apply {
            setBackgroundColor(c.page)
            addView(topBar("Gmail và mật khẩu", { finish() }), matchWidth())
            addView(ScrollView(context).apply { addView(body) }, matchWidth())
        })
    }

    @Suppress("DEPRECATION")
    private fun authenticate(action: () -> Unit) {
        val intent = getSystemService(KeyguardManager::class.java)
            ?.createConfirmDeviceCredentialIntent("MSTrans", "Xác thực để truy cập mật khẩu trên máy")
            ?: return toast("Cần thiết lập khóa màn hình điện thoại trước.")
        pending = action
        startActivityForResult(intent, 101)
    }

    @Deprecated("Activity result callback for platform credential confirmation")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode != 101) return
        val action = pending
        pending = null
        if (resultCode == RESULT_OK && AppLock.active(this)) action?.invoke()
    }

    private fun showPassword(email: String) {
        val value = secrets.password(email) ?: return toast("Không mở được mật khẩu. Kiểm tra khóa màn hình.")
        val dialog = AlertDialog.Builder(this).setTitle(email).setMessage(value).setPositiveButton("Đóng", null).create()
        dialog.window?.addFlags(WindowManager.LayoutParams.FLAG_SECURE)
        dialog.show()
        reveal = dialog
        dialog.window?.decorView?.postDelayed({ dialog.dismiss() }, 15_000)
    }

    override fun onPause() {
        reveal?.dismiss()
        reveal = null
        super.onPause()
    }

    override fun onResume() {
        super.onResume()
        if (!AppLock.active(this)) finish()
    }
}
