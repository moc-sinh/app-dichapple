package vn.mocsinh.mstrans.core

import java.util.Locale

/** Per-installation totals. No messages, request identifiers or account data. */
object ApiTotals {
    const val AUDIO = "audio"
    const val SONIOX = "soniox"
    data class Total(val tokens: Long = 0, val usd: Double = 0.0)

    @Synchronized fun read(store: KeyValueStore, group: String): Total {
        val raw = store.get("apiTotals.v1." + group)?.split('|') ?: return Total()
        return Total(raw.firstOrNull()?.toLongOrNull() ?: 0, raw.getOrNull(1)?.toDoubleOrNull() ?: 0.0)
    }

    @Synchronized fun record(store: KeyValueStore, group: String, usd: Double, tokens: Long = 0) {
        if (!usd.isFinite() || usd < 0 || tokens < 0) return
        val before = read(store, group)
        store.set("apiTotals.v1." + group, (before.tokens + tokens).toString() + "|" + (before.usd + usd))
    }

    fun money(usd: Double): String {
        val dong = usd * 26000
        return if (dong > 0 && dong < 1) "<1đ" else String.format(Locale.US, "%,.0f", dong).replace(',', '.') + "đ"
    }

    fun receipt(model: TranslationModel, usage: TokenUsage) =
        model.label + " · " + (usage.input + usage.output) + " token · " + money(usage.dollars(model))
}
