package vn.mocsinh.mstrans.core

object LocalEmail {
    fun suffix(email: String, before: String?, after: String?, selected: Boolean): String? {
        if (selected || before == null || after != "" || !email.startsWith(before, ignoreCase = true)) return null
        return email.drop(before.length).ifEmpty { null }
    }
}
