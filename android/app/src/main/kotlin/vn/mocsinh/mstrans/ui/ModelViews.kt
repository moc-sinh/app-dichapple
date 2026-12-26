package vn.mocsinh.mstrans.ui

import android.content.Context
import android.view.View
import vn.mocsinh.mstrans.R
import vn.mocsinh.mstrans.core.ApiTotals
import vn.mocsinh.mstrans.core.Settings
import vn.mocsinh.mstrans.core.TranslationModel

internal class ModelViews(private val activity: Context, private val settings: Settings) {
    private val c = activity.colors
    private val store = settings.store

    fun picker(build: () -> Unit, report: () -> Unit): View {
        val rows = TranslationModel.entries.chunked(2).map { pair ->
            activity.horizontal(10).apply {
                setPadding(activity.dp(12), activity.dp(8), activity.dp(12), activity.dp(8))
                for (preset in pair) {
                    val selected = preset == settings.model
                    val tint = if (selected) c.green else c.text
                    val radius = activity.dpf(14)
                    val name = preset.label.substringBeforeLast(" ")
                    val effort = preset.label.substringAfterLast(" ")
                    addView(activity.vertical(3).apply {
                        background = activity.pressable(rounded(if (selected) c.greenWash else c.fill, radius,
                            if (selected) activity.dp(1) else 0, c.green), radius)
                        setPadding(activity.dp(12), activity.dp(10), activity.dp(10), activity.dp(10))
                        addView(activity.label(name, TextSize.HEADLINE, tint, bold = true).apply {
                            if (selected) trailing(R.drawable.ic_check_circle, tint, 16, 4)
                        }, matchWidth())
                        addView(activity.label(effort, TextSize.SUBHEADLINE, if (selected) tint else c.secondary))
                        isSelected = selected
                        contentDescription = preset.label
                        setOnClickListener {
                            if (!selected) {
                                settings.model = preset
                                build()
                            }
                        }
                    }, weighted())
                }
            }
        }
        val totals = totals()
        return activity.section("Tin nhắn và bàn phím", rows = rows +
            activity.row("Chi phí API", ApiTotals.money(totals.sumOf { it.second.usd }), c.green) { report() })
    }

    private fun totals() = (TranslationModel.entries.map { it.label to it.name } +
        listOf("Giọng nói OpenAI" to ApiTotals.AUDIO, "Soniox" to ApiTotals.SONIOX))
        .map { (label, id) -> label to ApiTotals.read(store, id) }

    fun report(): View {
        val groups = totals()
        val total = groups.sumOf { it.second.usd }
        return activity.vertical(16).apply {
            addView(activity.card(c.green).apply {
                addView(activity.label("Tổng ước tính", TextSize.SUBHEADLINE, c.secondary))
                addView(activity.label(ApiTotals.money(total), TextSize.TITLE3, c.green, bold = true))
                addView(activity.label(String.format(java.util.Locale.US, "%.5f USD", total), TextSize.SUBHEADLINE, c.secondary))
            }, matchWidth())
            addView(activity.section("Theo mô hình", "Trên máy này từ bản 1.12.0. 1 USD ≈ 26.000đ. Giọng nói tính theo thời lượng.",
                groups.map { (title, amount) ->
                    activity.horizontal(10).apply {
                        setPadding(activity.dp(16), activity.dp(12), activity.dp(16), activity.dp(12))
                        addView(activity.vertical(2).apply {
                            addView(activity.label(title, TextSize.BODY))
                            if (amount.tokens > 0) addView(activity.label(
                                java.text.NumberFormat.getIntegerInstance(java.util.Locale.forLanguageTag("vi-VN")).format(amount.tokens) + " token",
                                TextSize.FOOTNOTE, c.secondary))
                        }, weighted())
                        addView(activity.label(ApiTotals.money(amount.usd), TextSize.HEADLINE, bold = true))
                    }
                }), matchWidth())
        }
    }
}
