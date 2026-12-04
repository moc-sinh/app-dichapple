using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TransLinguaWindows;

// "Tin đi dịch sang: Tự động theo đối tác" (as on the phones, LanguageDetector.kt): the user's message goes out in
// the language the partner writes in. Writing systems tell most languages apart (Chinese, Japanese, Korean, Thai,
// Lao, Khmer, Russian, Arabic, Hindi); Latin-script ones are told by their common words.
public static class PartnerLanguage
{
	// The language to write to the partner in: the chosen one, or with "auto" the partner's own (from the chat's
	// latest messages, else the one seen last, else English).
	public static string Target(string chosen, ChatContextSnapshot? context, string lastSeen)
	{
		if (chosen != "auto")
		{
			return chosen;
		}
		string? detected = FromContext(context);
		if (detected != null)
		{
			return detected;
		}
		return LanguageCatalog.All.Any(x => x.Code == lastSeen) && lastSeen != "vi" ? lastSeen : "zh-Hans";
	}

	// The partner's language from their latest messages (up to 4). Without reliable speakers, the newest messages that
	// are not Vietnamese stand for them: the user writes Vietnamese.
	public static string? FromContext(ChatContextSnapshot? context)
	{
		if (context == null || context.Messages.Count == 0)
		{
			return null;
		}
		List<string> texts = new List<string>();
		for (int i = context.Messages.Count - 1; i >= 0 && texts.Count < 4; i--)
		{
			ChatContextMessage message = context.Messages[i];
			if (context.SpeakerReliable)
			{
				if (message.Speaker == ChatSpeakers.Them)
				{
					texts.Insert(0, message.Text);
				}
			}
			else
			{
				string? one = Detect(message.Text);
				if (one != null && one != "vi")
				{
					texts.Insert(0, message.Text);
				}
			}
		}
		return Language(string.Join("\n", texts));
	}

	// The language of text as a catalog code, unless it is Vietnamese, too short to tell or not in the catalog.
	public static string? Language(string text)
	{
		string? code = Detect(text);
		if (code == null || code == "vi")
		{
			return null;
		}
		return LanguageCatalog.All.Any(x => x.Code == code) ? code : null;
	}

	// "vi", "zh-Hans", "en"…; null when too short to tell.
	public static string? Detect(string text)
	{
		if (text == null || text.Trim().Length < 2)
		{
			return null;
		}
		int latin = 0, han = 0, kana = 0, hangul = 0, thai = 0, lao = 0, khmer = 0, cyrillic = 0, arabic = 0, devanagari = 0;
		for (int i = 0; i < text.Length; i++)
		{
			int cp = CodePoint(text, ref i);
			if (In(cp, 0x3040, 0x30FF) || In(cp, 0x31F0, 0x31FF) || In(cp, 0xFF66, 0xFF9F)) kana++;
			else if (In(cp, 0x4E00, 0x9FFF) || In(cp, 0x3400, 0x4DBF) || In(cp, 0xF900, 0xFAFF)) han++;
			else if (In(cp, 0xAC00, 0xD7AF) || In(cp, 0x1100, 0x11FF) || In(cp, 0x3130, 0x318F)) hangul++;
			else if (In(cp, 0x0E00, 0x0E7F)) thai++;
			else if (In(cp, 0x0E80, 0x0EFF)) lao++;
			else if (In(cp, 0x1780, 0x17FF) || In(cp, 0x19E0, 0x19FF)) khmer++;
			else if (In(cp, 0x0400, 0x04FF)) cyrillic++;
			else if (In(cp, 0x0600, 0x06FF) || In(cp, 0x0750, 0x077F)) arabic++;
			else if (In(cp, 0x0900, 0x097F)) devanagari++;
			else if (IsLetter(cp) && (cp < 0x250 || In(cp, 0x1E00, 0x1EFF))) latin++;
		}
		// A character of Chinese, Japanese or Korean says about as much as a word of letters.
		(string Script, int Weight)[] scripts =
		{
			("cjk", (han + kana) * 3), ("ko", hangul * 2), ("th", thai), ("lo", lao), ("km", khmer),
			("ru", cyrillic), ("ar", arabic), ("hi", devanagari), ("latin", latin)
		};
		(string script, int weight) = scripts.Aggregate((a, b) => b.Weight > a.Weight ? b : a);
		if (weight == 0)
		{
			return null;
		}
		return script switch
		{
			"cjk" => kana > 0 && kana * 10 >= han + kana ? "ja" : (IsTraditional(text) ? "zh-Hant" : "zh-Hans"),
			"latin" => LatinLanguage(text),
			_ => script
		};
	}

	// About a quarter of the letters in Vietnamese carry a mark; an English message with a Vietnamese name has few.
	public static bool HasVietnameseMarks(string text)
	{
		int letters = 0, marked = 0;
		for (int i = 0; i < text.Length; i++)
		{
			int cp = CodePoint(text, ref i);
			if (!IsLetter(cp)) continue;
			if (cp < 0x80) letters++;
			else if (In(cp, 0xC0, 0x24F) || In(cp, 0x1E00, 0x1EFF)) { letters++; marked++; }
		}
		return letters > 0 && (double)marked / letters >= 0.1;
	}

	private static bool In(int cp, int low, int high) => cp >= low && cp <= high;

	private static bool IsLetter(int cp)
	{
		if (cp > 0xFFFF)
		{
			return char.IsLetter(char.ConvertFromUtf32(cp), 0);
		}
		return char.IsLetter((char)cp);
	}

	// Code point at i, moving i past a surrogate pair; an unpaired surrogate counts as itself.
	private static int CodePoint(string text, ref int i)
	{
		if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
		{
			int cp = char.ConvertToUtf32(text[i], text[i + 1]);
			i++;
			return cp;
		}
		return text[i];
	}

	private static bool HasVietnameseLetters(string text) => text.Any(c => (c >= 0x1EA0 && c <= 0x1EF9) || "ăĂđĐĩĨũŨơƠưƯ".IndexOf(c) >= 0);

	private static string Folded(string word)
	{
		string decomposed = word.Replace('đ', 'd').Normalize(NormalizationForm.FormD);
		StringBuilder kept = new StringBuilder(decomposed.Length);
		foreach (char c in decomposed)
		{
			if (c < 0x300 || c > 0x36F) kept.Append(c);
		}
		return kept.ToString();
	}

	private static readonly Regex Words = new Regex("[^\\p{L}']+", RegexOptions.Compiled);

	private static string? LatinLanguage(string text)
	{
		if (HasVietnameseLetters(text) && HasVietnameseMarks(text))
		{
			return "vi";
		}
		string[] words = Words.Split(text.ToLowerInvariant()).Where(w => w.Length > 0).ToArray();
		if (words.Length == 0)
		{
			return null;
		}
		Dictionary<string, int> scores = new Dictionary<string, int>();
		void Add(string code, int n) => scores[code] = scores.TryGetValue(code, out int v) ? v + n : n;
		foreach (string word in words)
		{
			foreach ((string code, HashSet<string> list) in CommonWords)
			{
				if (list.Contains(word) || (code == "vi" && list.Contains(Folded(word)))) Add(code, 1);
			}
		}
		foreach (char c in text.ToLowerInvariant())
		{
			switch (c)
			{
				case 'ñ': case '¿': case '¡': Add("es", 2); break;
				case 'ß': case 'ä': case 'ö': case 'ü': Add("de", 2); break;
				case 'ç': case 'œ': case 'è': case 'ê': case 'î': case 'ï': case 'û': case 'ë': Add("fr", 1); break;
			}
		}
		int vietnamese = scores.TryGetValue("vi", out int vv) ? vv : 0;
		if (vietnamese > 0 && scores.All(x => x.Key == "vi" || x.Value < vietnamese))
		{
			return "vi";
		}
		if (scores.Count == 0)
		{
			return words.Sum(w => w.Length) >= 3 ? "en" : null;
		}
		KeyValuePair<string, int> best = scores.Aggregate((a, b) => b.Value > a.Value ? b : a);
		// Malay and Indonesian share most words: Indonesian unless a word only Malay uses tips it.
		if (best.Key == "ms" && scores.TryGetValue("id", out int id) && id >= best.Value)
		{
			return "id";
		}
		// The catalog has Portuguese twice; Latin text it cannot tell goes out in English.
		return best.Key;
	}

	private static readonly (string Code, HashSet<string> Words)[] CommonWords =
	{
		("en", Set("the and is are you we i to of for it this that have has will can please thanks thank what how with be not do does our your my me on in at yes hello hi price order send when would could need there they was were if just let know sure good morning")),
		("fr", Set("le la les des est et je vous nous pour pas une un du que qui avec merci bonjour sur dans ce cette mais oui non très votre notre")),
		("de", Set("der die das und ist ich sie wir nicht mit für ein eine danke bitte ja nein auf zu den dem es haben sind wie auch noch ihr ihnen")),
		("es", Set("el la los las es y que de en por para con no sí gracias hola usted una un del pero muy está como su le lo al")),
		("id", Set("yang dan di ini itu saya anda kami tidak ada untuk dengan bisa sudah akan terima kasih apa ke dari juga karena harga bapak ibu mau belum sekarang barang kirim kita dong nggak gak")),
		("ms", Set("yang dan di ini itu saya anda kami tidak ada untuk dengan boleh sudah akan terima kasih apa ke dari juga kerana harga encik puan mahu sahaja awak kita belum sekarang barang hantar tak")),
		("vi", Set("anh em chi ban khong ko duoc dc roi nhe nha oi gi la cua cho voi toi minh nao bao nhieu gia hang gui lam co va cac nhung mot nay thi se da dang ve ben chua sao vay ak luon ma chao cam xin oke hom mai qua nua biet lai ngay tuan thang"))
	};

	private static HashSet<string> Set(string words) => new HashSet<string>(words.Split(' '), StringComparer.Ordinal);

	private static readonly HashSet<char> SimplifiedOnly;

	private static readonly HashSet<char> TraditionalOnly;

	static PartnerLanguage()
	{
		const string simplified = "们这说个来时会对发为后过还么样问请谢东买卖钱货价运单订产质关开门见号话现经给应该实际联系书车长马万与专业" +
			"两义乐习乡乱亚亲从众优伙传体儿党兰兴养写军农决况净减处击则刚创别办务动劳势区医华协厂历压厅县参双变叶听启员围国" +
			"图圆场坏块坚报壮声复够头夹奖妈学宝实审宽寻导将尔尽层岁岛币师带帮广庆库张弹强归录总恶惊惯态战户执扩扫扬护担拥择" +
			"挂换据损摆数断无旧显晓暂术机杀杂权条杨极构标树桥检楼欢欧气汇汉沟没泽洁浅测济浓涨温湾满滚灭灯灵炼烟热爱牵状独猪" +
			"环电画疗盖监盘确础礼离种积称稳穷竞笔简类粮紧红级纪纳纸线练组细织终结络绝统继续维综绿网罗罚职联肃肠肤胜脑脚脸节" +
			"艺药获营萝虽补装观规视览觉计认让议讨记讲许论设访证评识诉词译试详语误读课谁调谈谋谱贝负财责败账购贯费贵贸资赔赛" +
			"赶跃践转轮软轻载较辆输边达进远违连迟适选递遗邮释针钟钢铁银锁错键间闻阳阴阶陆陈险随难雾静韩页顶项顺须顾预领频题" +
			"颜额风飞饭饮驾验鱼鸟鸡麦黄齐齿龙们";
		const string traditional = "們這說個來時會對發為後過還麼樣問請謝東買賣錢貨價運單訂產質關開門見號話現經給應該實際聯繫書車長馬萬與專業" +
			"兩義樂習鄉亂亞親從眾優夥傳體兒黨蘭興養寫軍農決況淨減處擊則剛創別辦務動勞勢區醫華協廠歷壓廳縣參雙變葉聽啟員圍國" +
			"圖圓場壞塊堅報壯聲復夠頭夾獎媽學寶實審寬尋導將爾盡層歲島幣師帶幫廣慶庫張彈強歸錄總惡驚慣態戰戶執擴掃揚護擔擁擇" +
			"掛換據損擺數斷無舊顯曉暫術機殺雜權條楊極構標樹橋檢樓歡歐氣匯漢溝沒澤潔淺測濟濃漲溫灣滿滾滅燈靈煉煙熱愛牽狀獨豬" +
			"環電畫療蓋監盤確礎禮離種積稱穩窮競筆簡類糧緊紅級紀納紙線練組細織終結絡絕統繼續維綜綠網羅罰職聯肅腸膚勝腦腳臉節" +
			"藝藥獲營蘿雖補裝觀規視覽覺計認讓議討記講許論設訪證評識訴詞譯試詳語誤讀課誰調談謀譜貝負財責敗賬購貫費貴貿資賠賽" +
			"趕躍踐轉輪軟輕載較輛輸邊達進遠違連遲適選遞遺郵釋針鐘鋼鐵銀鎖錯鍵間聞陽陰階陸陳險隨難霧靜韓頁頂項順須顧預領頻題" +
			"顏額風飛飯飲駕驗魚鳥雞麥黃齊齒龍";
		HashSet<char> s = new HashSet<char>(simplified);
		HashSet<char> t = new HashSet<char>(traditional);
		SimplifiedOnly = new HashSet<char>(s.Where(c => !t.Contains(c)));
		TraditionalOnly = new HashSet<char>(t.Where(c => !s.Contains(c)));
	}

	private static bool IsTraditional(string text)
	{
		int simplified = 0, traditional = 0;
		foreach (char c in text)
		{
			if (SimplifiedOnly.Contains(c)) simplified++;
			else if (TraditionalOnly.Contains(c)) traditional++;
		}
		return traditional > simplified;
	}
}
