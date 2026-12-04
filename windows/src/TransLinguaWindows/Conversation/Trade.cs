using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace TransLinguaWindows.Conversation;

/// <summary>
/// Hội thoại's own terms for the user's trade: the import and export of frozen seafood, frozen meat and
/// fresh fruit, with Chinese and English partners. GPT gets all of them after its instructions; Soniox,
/// for the partners' language, as many as its context has room for after the user's own glossary.
/// (Ported from the Android core.)
/// </summary>
public static class Trade
{
	/// <summary>English is empty when English has no word for it of its own (a Chinese border town).</summary>
	public sealed record Term(string Vietnamese, string Chinese, string English);

	/// <summary>Most needed first: Soniox gets those its context has room for.</summary>
	public static readonly IReadOnlyList<Term> Terms = new List<Term>
	{
		new Term("hàng đông lạnh", "冻品", "frozen goods"),
		new Term("cấp đông rời (IQF)", "单冻", "IQF"),
		new Term("đông block", "块冻", "block frozen"),
		new Term("mạ băng", "包冰", "glazing"),
		new Term("trọng lượng tịnh", "净重", "net weight"),
		new Term("trọng lượng cả bì", "毛重", "gross weight"),
		new Term("container lạnh", "冷柜", "reefer container"),
		new Term("kho lạnh", "冷库", "cold storage"),
		new Term("chuỗi lạnh", "冷链", "cold chain"),
		new Term("tôm thẻ chân trắng", "南美白对虾", "vannamei shrimp"),
		new Term("tôm sú", "黑虎虾", "black tiger shrimp"),
		new Term("tôm nguyên con (HOSO)", "带头虾", "HOSO"),
		new Term("tôm bỏ đầu (HLSO)", "去头虾", "HLSO"),
		new Term("tôm nõn (PD)", "虾仁", "peeled deveined"),
		new Term("cá tra (basa)", "巴沙鱼", "pangasius"),
		new Term("phi lê", "鱼片", "fillet"),
		new Term("mực ống", "鱿鱼", "squid"),
		new Term("mực nang", "墨鱼", "cuttlefish"),
		new Term("bạch tuộc", "章鱼", "octopus"),
		new Term("cá ngừ", "金枪鱼", "tuna"),
		new Term("ghẹ", "梭子蟹", "blue swimming crab"),
		new Term("tôm hùm", "龙虾", "lobster"),
		new Term("chân gà", "鸡爪", "chicken feet"),
		new Term("cánh gà", "鸡翅", "chicken wings"),
		new Term("chân giò", "猪蹄", "pork trotters"),
		new Term("sầu riêng", "榴莲", "durian"),
		new Term("sầu riêng Monthong", "金枕榴莲", "Monthong durian"),
		new Term("sầu riêng Musang King", "猫山王", "Musang King"),
		new Term("thanh long", "火龙果", "dragon fruit"),
		new Term("thanh long ruột đỏ", "红心火龙果", "red dragon fruit"),
		new Term("nhãn", "龙眼", "longan"),
		new Term("vải", "荔枝", "lychee"),
		new Term("măng cụt", "山竹", "mangosteen"),
		new Term("chôm chôm", "红毛丹", "rambutan"),
		new Term("chanh leo (chanh dây)", "百香果", "passion fruit"),
		new Term("mít", "菠萝蜜", "jackfruit"),
		new Term("dứa", "菠萝", "pineapple"),
		new Term("bưởi", "柚子", "pomelo"),
		new Term("na (mãng cầu)", "释迦", "sugar apple"),
		new Term("độ chín", "熟度", "ripeness"),
		new Term("độ ngọt (Brix)", "糖度", "Brix"),
		new Term("quả hỏng", "烂果", "rotten fruit"),
		new Term("tỷ lệ hao hụt", "损耗率", "loss rate"),
		new Term("ủ chín", "催熟", "ripening"),
		new Term("vận đơn", "提单", "bill of lading"),
		new Term("thông quan", "清关", "customs clearance"),
		new Term("khai báo hải quan", "报关", "customs declaration"),
		new Term("Tổng cục Hải quan Trung Quốc (GACC)", "海关总署", "GACC"),
		new Term("giấy chứng nhận kiểm dịch thực vật", "植物检疫证书", "phytosanitary certificate"),
		new Term("chứng thư vệ sinh (health certificate)", "卫生证书", "health certificate"),
		new Term("giấy chứng nhận xuất xứ (C/O)", "原产地证", "certificate of origin"),
		new Term("mã số vùng trồng", "果园注册号", "orchard registration code"),
		new Term("mã số cơ sở đóng gói", "包装厂注册号", "packing house code"),
		new Term("xông hơi khử trùng", "熏蒸", "fumigation"),
		new Term("kiểm tra xác suất", "抽检", "random inspection"),
		new Term("cửa khẩu", "口岸", "border gate"),
		new Term("chính ngạch", "正关", "official customs channel"),
		new Term("tiểu ngạch", "边贸", "border trade"),
		new Term("ùn ứ xe ở cửa khẩu", "压车", ""),
		new Term("cửa khẩu Hữu Nghị", "友谊关", ""),
		new Term("Bằng Tường", "凭祥", ""),
		new Term("Pò Chài (đối diện Tân Thanh)", "浦寨", ""),
		new Term("Đông Hưng (đối diện Móng Cái)", "东兴", ""),
		new Term("Hà Khẩu (đối diện Lào Cai)", "河口", ""),
		new Term("chủ hàng", "货主", "cargo owner"),
		new Term("báo giá", "报价", "quotation"),
		new Term("tiền cọc", "定金", "deposit"),
		new Term("tiền thanh toán nốt", "尾款", "balance payment"),
		new Term("thư tín dụng (L/C)", "信用证", "letter of credit"),
		new Term("chuyển tiền T/T", "电汇", "T/T"),
		new Term("giá CIF", "到岸价", "CIF price"),
		new Term("giá FOB", "离岸价", "FOB price"),
		new Term("số lượng đặt tối thiểu (MOQ)", "起订量", "MOQ"),
		new Term("thời gian giao hàng", "交期", "lead time"),
		new Term("lịch tàu", "船期", "shipping schedule"),
		new Term("quy cách", "规格", "specification"),
		new Term("hàng loại A", "A级", "grade A"),
		new Term("khiếu nại bồi thường", "索赔", "claim"),
		new Term("hạn sử dụng", "保质期", "shelf life"),
		new Term("hàng lẻ ghép container (LCL)", "拼柜", "LCL"),
		new Term("container 40 feet cao", "40尺高柜", "40ft high cube"),
	};

	/// <summary>For Soniox's general context.</summary>
	public static readonly (string Key, string Value) About = ("domain", "Import and export of frozen seafood, frozen meat and fresh fruit: products, prices, containers, customs and quality");

	/// <summary>After GPT's instructions.</summary>
	public static readonly string Prompt = BuildPrompt();

	private static string BuildPrompt()
	{
		var text = new StringBuilder();
		text.Append("The meeting is about the import and export of frozen seafood, frozen meat and fresh fruit. Translate in the words of this trade:\n");
		text.Append("- 柜 (一柜, 一个柜) is a container, in this trade usually a reefer (冷柜); 件 and 箱 are cartons; 一票 and 一批 are a shipment (lô hàng).\n");
		text.Append("- Prices go per kg, per ton (吨) or per carton, in USD (美金, 美元) or 元 (tệ). Keep trade terms and codes as they are said: ");
		text.Append("CIF, FOB, CFR, EXW, T/T, L/C, IQF, HOSO, Ri6, grades (A级 = loại A) and shrimp sizes such as 16/20 or 21/25.\n");
		text.Append("Standard translations (Chinese / English = Vietnamese), in whichever direction you translate:");
		foreach (Term term in Terms)
		{
			text.Append('\n').Append(term.Chinese);
			if (term.English.Length > 0) text.Append(" / ").Append(term.English);
			text.Append(" = ").Append(term.Vietnamese);
		}
		return text.ToString();
	}

	/// <summary>The terms for a Soniox session whose other language is `code` (Soniox's), Vietnamese first.</summary>
	public static List<(string Vietnamese, string Other)> Pairs(string code) => code switch
	{
		"zh" => Terms.Select(t => (t.Vietnamese, t.Chinese)).ToList(),
		"en" => Terms.Where(t => t.English.Length > 0).Select(t => (t.Vietnamese, t.English)).ToList(),
		_ => new List<(string, string)>(),
	};
}
