package vn.mocsinh.mstrans

import android.content.Context
import android.os.Build
import vn.mocsinh.mstrans.core.Access
import vn.mocsinh.mstrans.core.Activation

/**
 * Who may use MSTrans on this phone: the app, the keyboard's translations, "Dịch bằng MSTrans" and
 * Dịch Web work only once it is allowed.
 *
 * Built with the owner's access address (the MSTRANS_ACCESS_URL secret in GitHub: see `Access` and
 * docs/HUONG-DAN-CAP-QUYEN.md), the owner approves each phone and can take it back. Built without
 * one, the activation code below is asked for, as before: only its salted hash is here; changing the
 * code means making a new salt and hash (PBKDF2-SHA256, the same rounds).
 */
object AppLock {
    private val LOCK = Activation.Lock(
        salt = Activation.bytes("7bb93762ce8b828a7cb11dad2ffb2db9"),
        hash = Activation.bytes("7dfd100efd0c539d9978e2078b78f5e32a9baf62e6acf3b3511e2ac9267194b4"),
        iterations = 200_000,
    )

    /** The address given at build time, if it is one of Apps Script's. */
    private val ACCESS_URL: String = BuildConfig.ACCESS_URL.trim().takeIf { it.startsWith("https://script.google.com/") }.orEmpty()

    fun of(context: Context) = Activation(MSTransApp.of(context).store, LOCK)

    fun access(context: Context) = Access(MSTransApp.of(context).store, ACCESS_URL)

    fun active(context: Context): Boolean {
        val access = access(context)
        return if (access.configured) access.active else of(context).active
    }

    /** What the keyboard and "Dịch bằng MSTrans" say while MSTrans may not be used. */
    fun lockedMessage(context: Context): String {
        val access = access(context)
        if (!access.configured) return "Mở app MSTrans và nhập mã kích hoạt do Mộc Sinh cung cấp, rồi quay lại đây."
        return when (access.state) {
            Access.State.APPROVED -> "Lâu rồi MSTrans chưa kiểm tra được quyền dùng. Bật mạng rồi mở app MSTrans một lần."
            Access.State.REVOKED -> "Chủ app đã thu hồi quyền dùng MSTrans trên điện thoại này."
            Access.State.REJECTED -> "Chủ app chưa đồng ý cho dùng MSTrans trên điện thoại này."
            Access.State.PENDING -> "Đang chờ chủ app duyệt. Mở app MSTrans để xem."
            else -> "Mở app MSTrans để xin quyền dùng, rồi quay lại đây."
        }
    }

    /** Sent with each request, so the owner sees which phone asks. */
    val platform: String get() = "Android ${Build.VERSION.RELEASE} · ${Build.MANUFACTURER} ${Build.MODEL}"

    fun appVersion(context: Context): String =
        runCatching { context.packageManager.getPackageInfo(context.packageName, 0).versionName }.getOrNull() ?: "?"
}
