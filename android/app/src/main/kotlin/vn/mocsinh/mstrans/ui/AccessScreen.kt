package vn.mocsinh.mstrans.ui

import android.text.InputFilter
import android.text.InputType
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.inputmethod.EditorInfo
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import kotlinx.coroutines.Job
import kotlinx.coroutines.MainScope
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import vn.mocsinh.mstrans.AppLock
import vn.mocsinh.mstrans.MainActivity
import vn.mocsinh.mstrans.R
import vn.mocsinh.mstrans.core.Access
import vn.mocsinh.mstrans.core.Access.State

/**
 * The only screen until the owner approves this phone (see `Access`): a name and an email to ask
 * with, the code sent to the email, then the wait for the owner. Approved, `done` opens the app.
 */
class AccessScreen(private val activity: MainActivity, private val done: () -> Unit) {
    private val c = activity.colors
    private val scope = MainScope()
    private val access = AppLock.access(activity)
    private val body = activity.vertical(18).apply {
        gravity = Gravity.CENTER_HORIZONTAL
        setPadding(activity.dp(28), activity.dp(24), activity.dp(28), activity.dp(24))
    }
    private val message = activity.label("", TextSize.FOOTNOTE, c.red).apply { gravity = Gravity.CENTER }
    private var busy = false
    private var polling: Job? = null
    /** Asking again with another email (the code went to a wrong one). */
    private var admin = false
    private var pin: android.widget.EditText? = null
    private var changing = false

    val view: View = ScrollView(activity).apply {
        isFillViewport = true
        addView(FrameLayout(activity).apply {
            addView(body, FrameLayout.LayoutParams(FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.WRAP_CONTENT, Gravity.CENTER))
        })
    }

    init {
        draw()
    }

    /** The app came to the front: the owner may have decided meanwhile. */
    fun shown() {
        if (admin) return
        if (access.state != State.NONE && !changing) refresh(quiet = true)
        if (access.state == State.PENDING) poll()
    }

    fun hidden() {
        pin?.text?.clear()
        polling?.cancel()
        polling = null
    }

    private fun draw(note: String? = null) {
        body.removeAllViews()
        body.addView(ImageView(activity).apply {
            setImageDrawable(activity.getDrawable(R.drawable.logo))
            layoutParams = LinearLayout.LayoutParams(activity.dp(64), activity.dp(64))
        })
        val state = if (changing) State.NONE else access.state
        if (admin) adminForm() else {
            when (state) {
                State.VERIFY -> codeForm()
                State.PENDING -> waiting()
                State.APPROVED -> recheck()
                else -> askForm(state)
            }
            button("Nhập mã quản trị", PillStyle.PLAIN) {
                hidden()
                admin = true
                draw()
            }
        }
        message.text = note.orEmpty()
        message.visibility = if (note.isNullOrEmpty()) View.GONE else View.VISIBLE
        body.addView(message, matchWidth())
    }

    private fun title(text: String) =
        body.addView(activity.label(text, TextSize.TITLE, bold = true).apply { gravity = Gravity.CENTER })

    private fun detail(text: String) =
        body.addView(activity.label(text, TextSize.SUBHEADLINE, c.secondary).apply { gravity = Gravity.CENTER })

    private fun button(text: String, style: PillStyle = PillStyle.PRIMARY, action: () -> Unit) =
        activity.pill(text, style = style, size = TextSize.BODY) { if (!busy) action() }.also {
            body.addView(it, LinearLayout.LayoutParams(activity.dp(260), LinearLayout.LayoutParams.WRAP_CONTENT))
        }

    private fun boxed(field: android.widget.EditText) = field.apply {
        background = rounded(c.card, activity.dpf(14))
        body.addView(this, LinearLayout.LayoutParams(activity.dp(260), LinearLayout.LayoutParams.WRAP_CONTENT))
    }

    private fun askForm(state: State) {
        title("Xin quyền dùng MSTrans")
        when (state) {
            State.REVOKED -> body.addView(activity.noteBox("Chủ app đã thu hồi quyền dùng MSTrans trên điện thoại này. Muốn dùng lại, gửi yêu cầu mới."))
            State.REJECTED -> body.addView(activity.noteBox("Chủ app chưa đồng ý cho điện thoại này dùng MSTrans. Có thể gửi lại yêu cầu."))
            else -> Unit
        }
        detail("MSTrans chỉ chạy khi chủ app (Mộc Sinh) đồng ý. Nhập tên và email của bạn: một mã 6 số sẽ gửi tới email đó để xác minh, rồi yêu cầu được gửi cho chủ app duyệt.")
        val name = boxed(activity.field("Tên của bạn", access.name).apply {
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PERSON_NAME or InputType.TYPE_TEXT_FLAG_CAP_WORDS
            filters = arrayOf(InputFilter.LengthFilter(60))
        })
        val email = boxed(activity.field("Email (Gmail)", access.email).apply {
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS
            imeOptions = EditorInfo.IME_ACTION_SEND
        })
        lateinit var send: android.widget.TextView
        send = button("Gửi mã xác minh") {
            val n = name.text.toString().trim()
            val e = email.text.toString().trim()
            when {
                n.isEmpty() -> say("Nhập tên của bạn.")
                !Regex("[^\\s@]+@[^\\s@]+\\.[^\\s@]+").matches(e) -> say("Email chưa đúng. Kiểm tra lại.")
                else -> run(send, "Đang gửi…") { access.request(n, e, AppLock.platform, AppLock.appVersion(activity)) }
            }
        }
        email.setOnEditorActionListener { _, _, _ ->
            send.performClick()
            true
        }
        if (changing) button("Huỷ", PillStyle.PLAIN) {
            changing = false
            draw()
        }
    }

    private fun adminForm() {
        title("Mở bằng mã quản trị")
        val field = boxed(activity.field("Mã bảo mật 7 số", secret = true).apply {
            inputType = InputType.TYPE_CLASS_NUMBER or InputType.TYPE_NUMBER_VARIATION_PASSWORD
            filters = arrayOf(InputFilter.LengthFilter(7))
            gravity = Gravity.CENTER
            imeOptions = EditorInfo.IME_ACTION_DONE or EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING
            importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO
            isSaveEnabled = false
        })
        pin = field
        lateinit var unlock: android.widget.TextView
        unlock = button("Mở MSTrans") {
            val entered = field.text.toString()
            if (entered.length != 7) say("Nhập đủ 7 số.") else {
                field.text.clear()
                run(unlock, "Đang mở…") { access.admin(entered, AppLock.platform, AppLock.appVersion(activity)) }
            }
        }
        field.setOnEditorActionListener { _, _, _ -> unlock.performClick(); true }
        button("Quay lại", PillStyle.PLAIN) {
            field.text.clear()
            pin = null
            admin = false
            draw()
        }
        field.requestFocus()
        field.post { activity.getSystemService(android.view.inputmethod.InputMethodManager::class.java)
            ?.showSoftInput(field, 0) }
    }

    private fun codeForm() {
        title("Nhập mã xác minh")
        detail("Mã 6 số đã gửi tới ${access.email}. Mở email (xem cả mục Thư rác, Quảng cáo), rồi nhập mã vào đây. Mã dùng được 15 phút.")
        val code = boxed(activity.field("••••••").apply {
            inputType = InputType.TYPE_CLASS_NUMBER
            filters = arrayOf(InputFilter.LengthFilter(7))
            gravity = Gravity.CENTER
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 24f)
            letterSpacing = 0.2f
            imeOptions = EditorInfo.IME_ACTION_DONE
        })
        lateinit var confirm: android.widget.TextView
        confirm = button("Xác nhận") {
            val digits = code.text.toString().filter { it.isDigit() }
            if (digits.length != 6) say("Nhập đủ 6 số.") else run(confirm, "Đang kiểm tra…") { access.verify(digits) }
        }
        code.setOnEditorActionListener { _, _, _ ->
            confirm.performClick()
            true
        }
        lateinit var again: android.widget.TextView
        again = button("Gửi lại mã", PillStyle.PLAIN) {
            run(again, "Đang gửi…", "Đã gửi mã mới tới ${access.email}.") {
                access.request(access.name, access.email, AppLock.platform, AppLock.appVersion(activity))
            }
        }
        button("Đổi email", PillStyle.PLAIN) {
            changing = true
            draw()
        }
    }

    private fun waiting() {
        title("Đang chờ chủ app duyệt")
        detail("Email ${access.email} đã được xác minh và yêu cầu đã gửi cho chủ app. Khi chủ app đồng ý, MSTrans tự mở; không cần làm gì thêm.")
        body.addView(activity.spinner(c.secondary, 28))
        lateinit var check: android.widget.TextView
        check = button("Kiểm tra lại", PillStyle.PLAIN) { run(check, "Đang kiểm tra…") { access.refresh(AppLock.appVersion(activity)) } }
        button("Đổi email", PillStyle.PLAIN) {
            changing = true
            draw()
        }
        poll()
    }

    private fun recheck() {
        title("Cần kiểm tra lại quyền dùng")
        detail("Đã lâu MSTrans chưa kiểm tra được quyền dùng với chủ app. Bật mạng rồi bấm Kiểm tra lại.")
        lateinit var check: android.widget.TextView
        check = button("Kiểm tra lại") { run(check, "Đang kiểm tra…") { access.refresh(AppLock.appVersion(activity)) } }
    }

    /** While waiting for the owner: asks every 15 seconds, while the app is in front. */
    private fun poll() {
        if (polling?.isActive == true) return
        polling = scope.launch {
            while (true) {
                delay(15_000)
                if (access.state != State.PENDING) break
                refresh(quiet = true)
            }
        }
    }

    private fun refresh(quiet: Boolean) {
        if (busy) return
        scope.launch {
            val before = access.state
            val answer = access.refresh(AppLock.appVersion(activity))
            if (busy) return@launch
            after(answer, quietly = quiet && before == access.state)
        }
    }

    /** One request with the button showing it is under way; then the screen for what was answered. */
    private fun run(button: android.widget.TextView, working: String, success: String? = null, ask: suspend () -> Access.Answer) {
        busy = true
        activity.hideKeyboard()
        val text = button.text
        button.text = working
        button.alpha = 0.6f
        scope.launch {
            val answer = ask()
            busy = false
            button.text = text
            button.alpha = 1f
            if (answer is Access.Answer.Ok) changing = false
            after(answer, note = success)
        }
    }

    private fun after(answer: Access.Answer, quietly: Boolean = false, note: String? = null) {
        if (access.active) {
            hidden()
            scope.cancel()
            activity.toast("MSTrans đã được cấp quyền")
            done()
            return
        }
        when (answer) {
            is Access.Answer.Failed -> if (quietly) Unit else say(answer.message)
            is Access.Answer.Ok -> if (!quietly) draw(note)
        }
        if (access.state != State.PENDING) hidden()
    }

    private fun say(text: String) {
        message.text = text
        message.visibility = View.VISIBLE
    }
}
