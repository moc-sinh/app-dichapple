# Cài và dùng MSTrans (không cần Mac, không cần tài khoản trả phí)

Dùng cá nhân thì chỉ cần **Apple ID miễn phí** và một **máy tính Windows** (hoặc Mac). GitHub tự build file cài `.ipa`; **AltStore** ký file đó bằng Apple ID của bạn rồi cài vào iPhone.

> **Không dùng Sideloadly hay Feather để cài MSTrans.** Trên iOS 26, hai công cụ này ký lại phần bàn phím thiếu cờ “main binary” và không kèm hồ sơ ký riêng. iOS tắt bàn phím ngay khi mở (nhật ký lỗi ghi `CODESIGNING · Invalid Page`) rồi quay về bàn phím Apple, dù app vẫn mở được. AltStore và SideStore ký đúng.

## Giới hạn của Apple ID miễn phí

- App hết hạn sau **7 ngày**, phải làm mới trong AltStore (máy tính chạy AltServer cùng mạng Wi-Fi).
- Tối đa **3 app** cài kiểu này đang hoạt động trên một máy (AltStore tính là 1) và **10 mã ứng dụng mỗi 7 ngày**. MSTrans dùng 2 mã (app và bàn phím).
- Không dùng được TestFlight.

## 1. Lấy file cài

GitHub › repo `app-dichapple` › **Actions** › **iOS** › chọn lần chạy mới nhất có dấu xanh › mục **Artifacts** › tải **MSTrans-ipa**. File tải về là `.zip`, giải nén ra `MSTrans.ipa`.

## 2. Cài AltStore

1. Trên Windows, cài **iTunes** và **iCloud** bản tải từ trang Apple (không dùng bản Microsoft Store).
2. Tải **AltServer** (AltStore Classic) tại <https://altstore.io>, cài rồi mở. AltServer nằm ở khay hệ thống, góc dưới bên phải.
3. Cắm iPhone bằng cáp, mở khóa, chọn **Tin cậy**. Trong iTunes, chọn iPhone, bật **Đồng bộ với iPhone này qua Wi-Fi** để sau này làm mới không cần cáp.
4. Bấm biểu tượng AltServer › **Install AltStore** › chọn iPhone, nhập Apple ID. Nên dùng một Apple ID phụ.
5. Trên iPhone: bật **Chế độ nhà phát triển** (Cài đặt › Quyền riêng tư & Bảo mật › Chế độ nhà phát triển, rồi khởi động lại máy) và tin cậy Apple ID (Cài đặt › Cài đặt chung › **VPN & Quản lý thiết bị** › chọn Apple ID › **Tin cậy**).

## 3. Cài MSTrans

1. Đã cài MSTrans hoặc Dịch Apple bằng Sideloadly: **xóa app đó trước** (giữ biểu tượng › Xóa app), rồi khởi động lại iPhone.
2. Chép `MSTrans.ipa` vào iPhone, vào app **Tệp** (ví dụ qua iCloud Drive, hoặc gửi file cho chính mình rồi chọn Lưu vào Tệp).
3. Mở **AltStore** › tab **My Apps** › nút **+** góc trên › chọn `MSTrans.ipa`. Máy tính chạy AltServer phải bật, cùng mạng Wi-Fi.
4. Nếu AltStore hỏi có gỡ app extension không: chọn **giữ lại**. Bàn phím chính là app extension.

SideStore cũng ký đúng (dùng bản phát hành từ tháng 9/2026 trở đi) và làm mới được không cần máy tính, nhưng cài lần đầu phức tạp hơn: <https://sidestore.io>.

## 4. Thiết lập trong app

Mở MSTrans › tab **Cài đặt**, mục **Bắt đầu** có sẵn từng bước:

1. Thêm bàn phím MSTrans: Cài đặt › Cài đặt chung › Bàn phím › Bàn phím › Thêm bàn phím mới › MSTrans. Chạm MSTrans trong danh sách, bật **Cho phép truy cập đầy đủ**.
2. Dán API key OpenAI ở mục **OpenAI**, bấm **Kiểm tra kết nối**.
3. Mục **Về bạn**: chọn giới tính, ghi cách xưng hô (ví dụ “tôi xưng em, gọi đối tác là anh”) và vài dòng về công việc. Tab **Thuật ngữ**: thêm tên sản phẩm, thuật ngữ ngành để bản dịch luôn dùng đúng từ.
4. Cài đặt iPhone › MSTrans › **Dán từ ứng dụng khác** › **Cho phép**. Không đặt thì lần đầu dịch tin đã sao chép iOS hỏi “Cho phép dán”, và chạm vào ô trả lời là phải chạm thêm một lần nữa.
5. Mục **Tin đối tác gửi** › **Tự dịch tin vừa sao chép** bật sẵn: sao chép tin rồi chạm vào ô trả lời là bản dịch hiện ngay, không cần chạm thêm. Tắt đi thì bàn phím chỉ báo "Có tin vừa sao chép · chạm để dịch".

Bước “Cho phép truy cập đầy đủ” được đánh dấu xong sau khi bạn mở bàn phím MSTrans lần đầu.

Bàn phím báo **Cần API key** dù đã dán key trong app: app và bàn phím chưa dùng chung dữ liệu (công cụ cài bỏ mất App Group). Sao chép API key, rồi bấm **Dán API key** ngay trên bàn phím.

## 5. Dùng hằng ngày

**Trả lời đối tác**
1. Trong Zalo, WhatsApp, WeChat, Messenger…, chạm quả địa cầu để chuyển sang bàn phím MSTrans (có logo Mộc Sinh ở góc trái), gõ tiếng Việt (kiểu Telex).
2. Bấm **Dịch** (nút xanh): cả đoạn đổi sang ngôn ngữ đối tác. Để **Tự động**, bàn phím tự trả lời đúng ngôn ngữ đối tác đang dùng. Bản dịch vào ô ngay khi AI viết xong nó, không chờ phần dịch ngược.
3. Một dòng hiện lên trên thanh Dịch: "Đã dịch sang …", rồi một lát sau đổi thành **Nghĩa** (dấu tích xanh): câu đối tác sẽ đọc, dịch ngược lại tiếng Việt. Chạm vào để xem đầy đủ, hoặc bấm **Hoàn tác** để lấy lại câu gốc. Gõ tiếp là dòng này ẩn đi: lúc bình thường bàn phím chỉ có thanh Dịch.

**Đọc tin đối tác** (biểu tượng màu cam)
- Nhấn giữ tin › **Sao chép**, rồi chạm vào ô trả lời. Đã bật **Tự dịch tin vừa sao chép** (mặc định): bản dịch tiếng Việt hiện ngay trên dòng trên cùng của bàn phím, chạy dần từng chữ khi AI đang viết (không chờ viết xong cả tin), phím vẫn hiện đủ để gõ trả lời; tin dài thì **chạm vào dòng đó** để đọc cả bản dịch, bấm **Xong** để quay lại phím. Đã tắt: dòng trên cùng hiện “Có tin vừa sao chép · chạm để dịch”, chạm một lần. Tin nào sao chép cũng được dịch sang tiếng Việt, kể cả tin có tên người Việt. Thứ vừa sao chép trông như mật khẩu, mã, link hay email thì bàn phím không tự gửi đi dịch, chỉ hiện dòng “chạm để dịch”. Dịch lỗi (mất mạng) thì gõ tiếp một phím là dòng “chạm để dịch” hiện lại để thử lần nữa.
- Chạm **logo MSTrans** bất cứ lúc nào để xem cùng lúc: tin đối tác vừa dịch, câu bạn vừa gửi (kèm nghĩa) và các tin đang dùng làm ngữ cảnh. Nút **Cuộc mới** xóa ngữ cảnh khi chuyển sang nói chuyện với người khác.

**Không thấy MSTrans trong một app (ví dụ Zalo)**

App đã mở từ trước khi cài (hoặc cài lại) MSTrans vẫn giữ danh sách bàn phím cũ, nên giữ quả địa cầu không thấy MSTrans. Vuốt lên từ cạnh dưới màn hình, gạt app đó đi rồi mở lại. Vẫn chưa có thì khởi động lại iPhone.

**Dịch bằng chạm lưng iPhone** (mọi app, không cần mở bàn phím)

Một lần thiết lập:
1. Mở app **Phím tắt** › **+** › thêm thao tác **Dịch tin đã sao chép** (của MSTrans) › Xong.
2. Cài đặt › Trợ năng › Cảm ứng › **Chạm vào mặt sau** › **Chạm hai lần** › chọn phím tắt vừa tạo.

Từ đó, cùng một cái chạm làm cả hai chiều:
- **Đọc**: giữ tin đối tác › Sao chép › gõ hai lần vào lưng iPhone: bản dịch tiếng Việt hiện lên.
- **Trả lời**: gõ tiếng Việt bằng bàn phím bất kỳ › chạm giữ ô chat › **Chọn tất cả** › **Cắt** › gõ hai lần vào lưng iPhone: MSTrans dịch sang tiếng đối tác và chép sẵn bản dịch › chạm giữ ô chat › **Dán** › gửi.

Nếu thông báo “chưa đọc được tin đã sao chép”: mở phím tắt vừa tạo, thêm thao tác **Lấy bảng tạm** lên trước thao tác MSTrans. Nếu báo “chưa tự chép được”: thêm thao tác **Sao chép vào bảng tạm** sau thao tác MSTrans.

**Họp, nói chuyện trực tiếp: tab Hội thoại** (trong app, không phải bàn phím: Apple không cho bàn phím dùng micro)
- Bấm **nút tròn bên trái** để bắt đầu nghe, đặt iPhone giữa bàn. Mọi người nói gì, bản dịch **tiếng Việt hiện trên màn hình**, từng câu một. Nhiều người nói xen nhau vẫn được; ai nói tiếng Việt thì hiện nguyên văn (viền xám), người nước ngoài viền cam. Với Soniox, mỗi câu ghi **Người 1, Người 2…** theo giọng từng người (đôi khi nhầm, nhất là hai giọng giống nhau). Câu chỉ hiện khi đã nhận ra chữ (tiếng ho, tiếng kéo ghế không hiện lên rồi biến mất); trong lúc chờ, dòng "Đang nhận câu vừa nói…" ở cuối.
- Màn hình tự cuộn theo câu mới. Kéo lên đọc câu cũ thì nó đứng yên; có câu mới thì hiện nút **Câu mới ↓**.
- **Chữ gọn, đọc được nhiều**: các câu liền nhau của cùng một người (cùng thứ tiếng, cách nhau dưới 1 phút, tối đa 6 câu) gộp vào **một khung**, tên người và giờ chỉ ghi một lần. Mỗi câu: bản dịch, dưới là câu gốc chữ nhỏ (tắt ở **⋯ › Hiện câu gốc** để thấy nhiều hơn nữa). Bản dịch còn **mờ** là bản tạm (của Soniox hoặc GPT dịch trước), **đậm lại** khi GPT dịch xong bản cuối. Không còn nút trên từng câu: **giữ ngón tay** trên một câu để Đọc lại, Hiện to (câu của bạn) hoặc Chép. **⋯ › Cỡ chữ**: Nhỏ, Vừa (mặc định, nhỏ hơn bản trước), Lớn, Rất lớn.
- Lời đối phương mặc định **chỉ hiện chữ, không đọc** (hợp cuộc họp nhiều người nói liên tục; với Soniox, app tắt khử tiếng vọng nên micro nghe người ngồi xa rõ hơn). Muốn nghe đọc, bật **⋯ › Đọc to lời đối phương**:
  - Bản dịch tiếng Việt được **đọc to qua loa**, đúng thứ tự mọi người nói. Với Chính xác, điện thoại chờ người nói ngừng rồi mới đọc, trong lúc nó đọc app tạm không nghe; câu nào chờ 10 giây mà phòng vẫn nói liên tục thì chỉ hiện chữ. Với Dịch liền và Soniox, điện thoại vẫn nghe trong lúc đọc. Khi nhiều người nói liên tục, giọng đọc **nhanh hơn** (tới 1,35 lần) và **bỏ qua câu đã chậm quá 6 giây**; chữ vẫn hiện đủ.
  - **Câu của bạn luôn đọc trước**: câu của phòng dịch xong trong lúc bạn đang nói (hoặc lúc câu của bạn đang dịch) không đọc nữa, chỉ hiện chữ, để đối tác nghe câu của bạn ngay.
- **Họp 4–5 người**: dùng **Soniox** (lời đối phương chỉ hiện chữ), đặt iPhone giữa bàn. App giữ riêng lượt nói theo mã người nói Soniox nhận diện, kể cả lời đáp ngắn như “đúng”, “yes”, “对”; có key OpenAI thì GPT dịch lại câu theo ngữ cảnh. Mã người nói tạm thời có thể được Soniox sửa lại. Người nói chồng nhau hoặc có giọng giống nhau vẫn có thể bị nhận nhầm.
- **Chủ đề cuộc họp** (menu **⋯**, nên ghi trước khi bấm nghe): vài chữ về nội dung, đối tác, sản phẩm, ví dụ "báo giá máy CNC với nhà cung cấp Thâm Quyến". Soniox nghe đúng thuật ngữ hơn, GPT hiểu đúng ngữ cảnh hơn; chủ đề cũng ghi vào biên bản và tóm tắt. Soniox còn được biết bạn là ai (Cài đặt › Về bạn). GPT dùng chủ đề mới ngay; Soniox dùng từ lần bấm nghe sau.
- GPT dịch mỗi câu cùng 8 câu trước đó: ai nói, nói gì và **đã dịch thế nào**, nên tên người, tên hàng, thuật ngữ được dịch giống nhau suốt buổi; nó biết câu đang dịch là của ai và hiểu câu bị cắt giữa chừng là phần tiếp của câu trước. Nó không được tóm tắt hay bỏ ý nào. Mạng chậm làm GPT chưa trả lời sau 2,5 giây thì app hỏi thêm một lần nữa và lấy câu trả lời về trước.
- Muốn nói: **giữ nút Tôi nói** trong lúc nói rồi thả tay (hoặc chạm một lần, nói xong chạm lần nữa). Câu tiếng Việt của bạn được dịch sang tiếng đối tác và **đọc to qua loa iPhone** bằng giọng OpenAI cho mọi người nghe (viền xanh), dù lời đối phương có được đọc hay không. Nói dài bao lâu cũng được: cứ khoảng 20 giây, phần đã nói được dịch trước (cắt ở chỗ ngừng lấy hơi), thả tay là đọc lần lượt. Chạm vào câu đó để **Hiện to** cho đối tác đọc; giữ ngón tay trên câu nào cũng **Đọc lại** được, cả sau khi đã dừng nghe. Câu đã đọc rồi thì đọc lại ngay, không tốn thêm tiền.
- Đang đọc mà bạn bấm Tôi nói thì điện thoại dừng ngay; bản dịch nào xong trong lúc bạn đang nói thì chờ bạn thả tay mới đọc. Trong lúc đọc câu của bạn, app tạm không nghe (để không dịch lại chính giọng của nó). Với Soniox và Dịch liền, thả tay xong app còn nghe thêm khoảng 0,35 giây cho câu của bạn rồi mới chốt, để không mất tiếng cuối ("…được không" không thành "…được").
- Với Soniox (có key OpenAI), trong lúc bạn giữ Tôi nói app **vẫn nghe phòng**: đối tác chen vào hay nói nốt câu khi bạn vừa bấm vẫn được dịch; giọng của bạn được lọc ra (nó đã được dịch ở câu của bạn). Bấm Tôi nói ngay khi đối tác vừa hỏi xong thì câu hỏi được dịch ngay, không chờ bạn nói xong.
- **Tiếng của đối tác**: Tự động (theo người nước ngoài vừa nói một câu đủ dài) hoặc chọn hẳn một thứ tiếng.
- **Họp với đối tác Lào, Campuchia**: chọn hẳn **ລາວ (tiếng Lào)** hoặc **ខ្មែរ (tiếng Khmer)** và dùng Cách dịch **Chính xác**: Soniox và Dịch liền chưa nghe được hai tiếng này (app báo ngay khi bấm nghe). Để đọc câu của bạn cho đối tác nghe, chọn giọng OpenAI: giọng iPhone và giọng Google có thể không đọc được tiếng Lào, Khmer.
- Menu **⋯** › **Cách dịch**:
  - **Chính xác** (mặc định, nên dùng khi họp): chữ hiện sau mỗi câu, khoảng 2–3 giây; dùng từ điển Thuật ngữ, ngữ cảnh cuộc họp và giọng điệu bạn chọn.
  - **Dịch liền**: chữ (và giọng, nếu chọn Đọc to) chạy ngay khi người khác đang nói, nhờ dịch giọng nói trực tiếp của OpenAI; câu của bạn được đọc ra gần như cùng lúc bạn nói. Lúc phòng im lặng app không gửi tiếng đi. Đọc được tiếng Anh, Trung, Nhật, Hàn, Indonesia, Nga, Pháp, Đức, Tây Ban Nha, Hindi (không có tiếng Thái, Lào, Khmer, Mã Lai, Ả Rập: dùng Chính xác). Người nói nhỏ, ngồi xa vẫn được gửi đi. Chữ được cắt thành từng câu (sau dấu chấm), bản dịch đi đúng câu của nó; hết mỗi câu, GPT dịch lại phần chữ cho chuẩn theo ngữ cảnh cuộc họp và Thuật ngữ (giọng đã đọc thì giữ nguyên). Câu đã có dấu chấm thì sau 0,8 giây im lặng là được dịch lại. Giọng đọc chậm quá 6 giây so với người nói thì bỏ bớt để theo kịp.
  - **Soniox** (cần key Soniox trong Cài đặt › Soniox): chữ chạy từng chữ khi mọi người đang nói. App dùng mô hình thời gian thực v6, giữ riêng lượt của từng người và gắn bản dịch đến muộn theo người nói/ngôn ngữ nguồn khi xác định được, kể cả khi không có key OpenAI. App gửi tiếng liên tục, cả lúc im lặng, để hạn chế bỏ sót người nói nhỏ, ngồi xa hay tiếng đầu câu. Có key OpenAI thì GPT dịch lại câu với ngữ cảnh cuộc họp và Thuật ngữ; trong lúc chờ, bản dịch của Soniox hiện tạm. Không có key OpenAI thì dùng bản dịch của Soniox. Tốc độ và độ chính xác thực tế phụ thuộc mạng, micro và mức độ nói chồng nhau.
    - **Bản dịch theo kịp người nói** (có key OpenAI): Soniox chỉ dịch những chữ nó đã chắc, nên trong phòng ồn, nhiều người, bản dịch của Soniox có lúc chậm vài giây sau chữ gốc. Chữ gốc nào hiện ra mà chờ quá khoảng 1,2 giây chưa có bản dịch thì app nhờ GPT (Luna, nhanh) **dịch trước** phần câu đang nói, và dịch tiếp mỗi khi người đó nói thêm; bản nào dịch được xa hơn thì hiện, nên bản dịch có thể đổi vài chữ trong lúc câu còn đang nói. Người nói ngừng giữa câu thì GPT cũng dịch ngay phần đã nói; hết câu đúng như vậy thì bản dịch cuối hiện **ngay lúc hết câu**, không phải chờ thêm. Soniox dịch kịp thì GPT không bị hỏi thêm. Chi phí thêm thường chỉ vài xu mỗi giờ.
    - Người nói ngừng giữa câu (sau dấu phẩy, "如果你们订五百台，…") rồi nói tiếp thì app cố giữ đủ ý trước khi chốt. Khi micro vẫn nghe thấy tiếng nói, việc Soniox chậm trả chữ không được xem như người đó đã im lặng. Lời chen ngang ngắn có mã người nói riêng được giữ thành lượt riêng, thay vì gộp vào người trước. Chữ tạm thời có thể được sửa khi Soniox xác nhận.
    - Câu đối tác nhắc lại đúng lời điện thoại vừa đọc (để xác nhận số lượng, giá, ngày) được giữ, không bị bỏ nhầm là tiếng vọng.
    - Mất mạng giữa chừng: app thử nối lại và gửi lại phần Soniox chưa kịp nhận trong bộ đệm 15 giây gần nhất. Bấm dừng: app gửi tín hiệu hết âm thanh và chờ Soniox báo hoàn tất để nhận nốt lời cuối; thời gian chờ có giới hạn để không treo khi mất mạng.
- Menu **⋯** › **Dịch lời đối phương** (Chính xác, và câu GPT dịch lại của Dịch liền, Soniox): **Tiết kiệm · GPT-6 Luna** (mặc định, nhanh và rẻ hơn khoảng 20 lần) hoặc **Chuẩn nhất · GPT-6.1 Sol**. Câu của bạn (Tôi nói) luôn dịch bằng model bạn chọn trong Cài đặt, vì đó là câu đối tác nghe.
- **Thuật ngữ đông lạnh, hoa quả** (menu **⋯**, mặc định bật): app có sẵn khoảng 80 thuật ngữ xuất nhập khẩu thủy sản, thịt đông lạnh và hoa quả bằng tiếng Việt, tiếng Trung, tiếng Anh: hàng đông lạnh (冻品), cấp đông rời IQF (单冻), mạ băng (包冰), container lạnh (冷柜), tôm thẻ chân trắng (南美白对虾), cá tra (巴沙鱼), chân gà (鸡爪), sầu riêng Monthong (金枕榴莲), thanh long, chanh leo (百香果), mít (菠萝蜜, khác dứa 菠萝), vận đơn, kiểm dịch thực vật, mã số vùng trồng, chính ngạch (正关), tiểu ngạch (边贸), Pò Chài (浦寨), tiền cọc (定金), giá CIF/FOB… GPT luôn dịch theo đúng các từ này; Soniox được đưa các từ của tiếng đối tác để nghe đúng và dịch tạm đúng (từ lần bấm nghe sau). Thuật ngữ bạn tự thêm trong Cài đặt › Thuật ngữ được ưu tiên hơn. Bộ thuật ngữ đi kèm mỗi lần hỏi GPT nhưng OpenAI đọc lại từ bộ nhớ đệm, nên gần như không chậm thêm, tiền thêm rất ít.
- **Số tiền, số lượng, tên người Trung Quốc**: GPT được dặn đổi đúng đơn vị đếm của tiếng Trung (5万 = 50 nghìn, 100万 = 1 triệu, 1亿 = 100 triệu, 10亿 = 1 tỷ; chiều ngược lại 1 triệu = 100万), viết số kiểu Việt (2,5 triệu), 元/块 là tệ, 斤 là "cân (0,5 kg)"; tên người, địa danh Trung Quốc đọc theo Hán Việt (王 Vương, 深圳 Thâm Quyến). Nói tiếng Anh thì nghìn/triệu/tỷ thành thousand/million/billion, viết số kiểu Anh (2.5). Tiếng Thái, Lào, Khmer: số viết bằng chữ số thường (2,500,000), giữ nguyên đơn vị tiền (đồng, kíp ₭, bạt ฿, riel ៛); chữ số Thái, Lào, Khmer trong tin đối tác được đổi ra chữ số thường; địa danh đọc theo cách người Việt gọi (Viêng Chăn, Phnôm Pênh). Tiếng Trung bị nghe nhầm chữ đồng âm thì GPT chọn chữ đúng theo ngữ cảnh.
- **Chi phí OpenAI ước tính** mỗi giờ có người nói (khoảng lặng không tính):
  - Chính xác, Tiết kiệm, chỉ chữ: khoảng 0,35 USD. Đọc to bằng giọng OpenAI thêm khoảng 0,9 USD; giọng iPhone miễn phí.
  - Chính xác, Chuẩn nhất: khoảng 2,5 USD (cộng tiền đọc to như trên).
  - Dịch liền: khoảng 2 USD, cộng khoảng 0,08 USD GPT dịch lại (Tiết kiệm).
  - Soniox: khoảng 0,18 USD tiền Soniox mỗi giờ họp (tính cả lúc im lặng), cộng khoảng 0,15 USD GPT dịch lại và dịch trước (Tiết kiệm) nếu có key OpenAI.
  - Menu **⋯** ghi cuộc họp đang mở đã tốn bao nhiêu; Cuộc họp đã lưu cũng ghi.
- Cũng trong menu **⋯**: **Chủ đề cuộc họp** (xem trên), **Ngừng bao lâu là hết câu** (0,4–1,4 giây; phòng họp nói chậm thì để 1,0), **Giọng đọc** (Marin nữ, Cedar nam của OpenAI, hoặc **Giọng iPhone** miễn phí, kém tự nhiên hơn; muốn hay hơn thì tải giọng "Nâng cao" trong Cài đặt › Trợ năng › Nội dung được đọc › Giọng nói), **Cỡ chữ** (Vừa, Lớn, Rất lớn, để đọc khi iPhone nằm trên bàn), **Tóm tắt cuộc họp** (nội dung chính, đã thống nhất, việc cần làm, còn bỏ ngỏ), **Chia sẻ biên bản**, **Cuộc họp mới** (bấm được khi đã dừng nghe và các câu cuối đã dịch xong), **Cuộc họp đã lưu** (mọi cuộc họp tự lưu trên iPhone, vuốt trái để xóa).
- Thấy dịch chậm hay sai: ngay sau buổi họp bấm **⋯** › **Sao chép nhật ký tốc độ** rồi gửi cho người hỗ trợ. Nhật ký chỉ ghi thời gian từng bước của mỗi câu (với Soniox: chữ gốc hiện sau bao lâu kể từ lúc người đó bắt đầu nói, chữ và bản dịch của Soniox chậm nhất bao nhiêu giây sau lời nói, GPT dịch trước mấy lần, bản dịch đầu tiên hiện sau bao lâu, bản GPT hiện sau bao lâu kể từ lúc họ ngừng nói; mỗi nửa phút Soniox nghe và chốt chữ chậm bao nhiêu; GPT dịch mất bao lâu, giọng đọc chờ bao lâu, câu nào bị bỏ đọc), thứ tiếng và số âm tiết, **không ghi lời nói**; nó chỉ nằm trên iPhone này và hết khi tắt app.
- Khóa màn hình vẫn nghe tiếp (thanh đỏ micro hiện trên cùng). Có cuộc gọi đến thì tạm dừng, gác máy là nghe tiếp. Đeo tai nghe vẫn dùng micro và loa của iPhone, để cả phòng nghe được.

**Trong app MSTrans**
- **Dịch**: dịch đoạn dài, hai chiều (nút ⇄ đổi chiều), có nút dán, sao chép và chia sẻ; bên dưới là 3 bản dịch gần nhất, chạm để xem và chép lại.
- **Lịch sử**: mọi tin đã dịch (xanh là bạn gửi, cam là đối tác), tìm kiếm, vuốt phải để đánh dấu câu hay dùng, vuốt trái để xóa. Tắt lưu lịch sử trong Cài đặt › Dữ liệu nếu không muốn giữ.
- **Thuật ngữ**: cặp từ luôn dịch cố định, ví dụ 主轴 → trục chính.

**Gõ phím**
- Giữ một nguyên âm để chọn dấu (á à ả ã ạ ă â…).
- Giữ phím cách rồi kéo để di chuyển con trỏ.
- Chạm hai lần Shift để khóa chữ hoa (cả lúc Shift đang tự bật ở đầu câu); khóa chữ hoa giữ nguyên khi qua trang 123 rồi về. Về trang chữ ở đầu câu thì Shift tự bật. Chạm hai lần phím cách để thêm dấu chấm.
- Giữ phím xóa: xóa từng chữ, giữ lâu thì xóa cả từ.
- Bỏ dấu ở đâu trong từ cũng được: `hofang` → hoàng, `tosan` → toán, `dduocwj` → được.
- Gõ tiếng Anh: từ không thể là tiếng Việt (facebook, order, class…) tự giữ nguyên; từ lỡ bị thêm dấu lúc gõ (gôgle) tự trở lại như đã gõ khi bạn gõ dấu cách hay dấu câu (google). Muốn gõ một chữ trùng phím dấu, gõ phím đó hai lần: `tesst` → `test`, `sorrry` → `sorry`, `ww` → `w`; ba chữ w liền nhau giữ nguyên (`www`).
- Gõ lạc phím trong từ tiếng Việt (`đưng` + d thay vì f): chữ lạc hiện ngay sau từ (`đưngd`), bấm ⌫ một lần là từ về như cũ và gõ tiếp bình thường (`đừng`). Chỉ khi bạn gõ dấu cách luôn thì cả từ mới trở lại các phím đã gõ.
- Xóa dấu cách ngay sau một từ là sửa tiếp được từ đó: `thays` cách ⌫ `a` → thấy.
- Lỡ gõ thừa một chữ làm từ tiếng Việt hiện thành phím gõ (`khoongk`): bấm ⌫ là từ trở lại `không`. Trong từ tiếng Anh, ⌫ chỉ xóa đúng chữ cuối (`are` ⌫ → `ar`).
- Gõ nhanh bao nhiêu cũng được: bàn phím tự nhớ chữ đang gõ, không phụ thuộc app cập nhật ô nhập nhanh hay chậm. Lúc đang gõ, bàn phím không tin những gì app báo lại (có app như Spotlight báo sai trong chốc lát). Dừng gõ nửa giây, bàn phím mới so lại với ô nhập.
- Gửi tin rồi gõ tin mới ngay (bằng nút Gửi của app hay phím Gửi): tin mới bắt đầu sạch, không dính chữ của tin vừa gửi, kể cả khi vừa bấm ⌫ trên ô trống.
- Gõ lấn hai ngón (ngón này chưa nhấc, ngón kia đã chạm): phím chạm trước luôn vào trước, kể cả phím Gửi và phím cách.
- Ô nhập email, đường link, tên đăng nhập hay mã (OTP, số thẻ, số điện thoại): chữ vào đúng như gõ, không bỏ dấu Telex (`dd` vẫn là `dd`). Ô chỉ nhận số thì bàn phím mở sẵn trang số.
- Bấm **Dịch** rồi gõ tiếp: chữ gõ trong lúc bàn phím đang đọc ô được giữ lại rồi chèn vào cuối; bản dịch đang chờ bị hủy để không ghi đè chữ mới gõ.
- Chạm hơi cao trên hàng phím đầu vẫn ra chữ, không bấm nhầm vào thanh dịch hay nút đổi ngôn ngữ. Chạm nhanh mà iOS hủy giữa chừng cũng vẫn ra chữ.
- Chữ vào ô nhập ngay khi ngón tay vừa chạm phím, không chờ nhấc tay, nên gõ nhanh thấy chữ hiện tức thì. Giữ nguyên âm vẫn chọn được dấu, giữ phím cách vẫn di được con trỏ (chữ vừa gõ tự rút lại). Phím xuống dòng/Gửi vẫn chờ nhấc tay để không gửi nhầm. Muốn giống bàn phím Apple (chữ vào khi nhấc tay), tắt **Ra chữ ngay khi chạm phím** trong Cài đặt › Bàn phím.
- Phím đang bấm chỉ sáng lên, không hiện chữ nổi che các phím bên cạnh (như bàn phím Apple khi tắt Xem trước ký tự). Muốn có chữ nổi, bật **Chữ nổi khi bấm phím** trong Cài đặt › Bàn phím.
- Mỗi phím nằm đúng chỗ, đúng cỡ như trên bàn phím iPhone (đo trên chính iPhone Pro Max của bạn: phím cao 45 pt, hàng cách nhau 56 pt), nên ngón tay quen bàn phím iPhone bấm trúng ngay. Muốn phím cao hơn: Cài đặt › Bàn phím › **Cỡ bàn phím** › Cao hơn một chút / Cao hơn. Đổi xong, mở lại bàn phím là thấy.

## Khi gõ bị sai hay mất chữ

**Gõ không ra tiếng Việt** (hay gặp trên trình duyệt: Safari, Chrome): bấm nút **↻** trên thanh Dịch, cạnh nút Dịch. Bàn phím đọc lại ô đang gõ từ đầu, như lúc vừa chạm vào ô; nút hiện dấu ✓ một lát là xong, gõ tiếp. Nếu bấm ↻ rồi mà vẫn không được, làm như dưới đây để gửi nhật ký.

Gõ tiếp cho đến khi lỗi hiện ra. Sau đó mở app MSTrans › Cài đặt › **Chẩn đoán bàn phím**, bấm **Sao chép nhật ký gõ** và gửi cho người hỗ trợ. Nhật ký ghi từng phím, chữ bàn phím đã sửa và chữ app báo lại, nên có đoạn cuối những gì vừa gõ. Chữ số luôn được thay bằng `#` (số điện thoại, số tài khoản, mã), và ô email, mật khẩu, mã, số thẻ chỉ ghi dấu `•`. Nó chỉ nằm trên iPhone này, và **Xóa nhật ký gõ** xóa nó đi.

Nhật ký cũng ghi chỗ chậm: phím đến bàn phím trễ (⌛ … đến trễ), chạm bị iOS giữ lại tới lúc nhấc tay (⌛ … iOS giữ lại), bàn phím bị nghẽn quá một khung hình (⏱ bàn phím bận … ms · việc bàn phím đang làm lúc đó, ví dụ phím, kiểm tra ô, thanh dịch; “không rõ” là lúc đó không có việc nào của MSTrans được ghi tên: iOS tự làm, hoặc vẽ lại), rung lâu (⏱ rung mất … ms), và lúc app chat báo lại chữ (⌛ app báo lại chữ chậm nhất sau … ms; nhiều app chỉ thỉnh thoảng mới báo, nên đây không hẳn là lúc chữ hiện). Nhờ vậy biết chậm do bàn phím hay do app đang chat. Mỗi lần Dịch có một dòng ⇄ ghi số ký tự và thời gian từng phần: đọc ô, OpenAI (tới lúc bản dịch viết xong; “gửi ngay lúc bấm” là đã gửi đi trong lúc bàn phím còn đọc ô), thay ô, tổng; rồi dòng “⇄ Nghĩa đến sau bản dịch … ms”. Tin đối tác: thời gian OpenAI và “chữ đầu sau … ms” (lúc chữ đầu tiên hiện), hoặc “đã dịch trước đó”. Nhờ vậy biết Dịch chậm ở đâu.

Chữ bị mất cũng có dấu vết: ngón tay trượt từ phím vừa gõ sang phím khác mà không nhấc lên (↝ d trượt sang a, không gõ a), hay giữ phím lâu nên hiện bảng dấu (… giữ d: bảng dấu, rồi … bảng dấu đóng). Không có dòng nào cho chữ bị mất thì iOS đã không chuyển cú chạm đó cho bàn phím.

## 6. Mỗi 7 ngày

Mở AltStore › **My Apps** › **Refresh All** khi máy tính đang chạy AltServer cùng mạng Wi-Fi. Làm mới giữ nguyên API key, cài đặt và lịch sử.

Có bản mới: tải artifact mới ở bước 1, rồi trong AltStore bấm **+** và chọn file mới để cài đè.

## Khi bàn phím không hiện

Chọn MSTrans mà iPhone tự quay về bàn phím Apple:

1. Mở app MSTrans › Cài đặt › **Chẩn đoán bàn phím**. Dòng có dấu ✗ là chỗ lỗi. Nếu có dòng “thiếu cờ main binary”, “không có hồ sơ ký riêng” hoặc “ký bằng mã của app chính”, công cụ cài đã ký sai: xóa app rồi cài lại bằng AltStore (bước 2 và 3).
2. Cài đặt › Cài đặt chung › Bàn phím › Bàn phím: xóa MSTrans, thêm lại, bật lại **Cho phép truy cập đầy đủ**. Khởi động lại iPhone.
3. Vẫn lỗi: bấm **Sao chép báo cáo** trong Chẩn đoán bàn phím, và gửi kèm nhật ký lỗi ở Cài đặt › Quyền riêng tư & Bảo mật › Phân tích & Cải tiến › **Dữ liệu phân tích** (mục bắt đầu bằng `MSTransKeyboard`; cần bật **Chia sẻ phân tích iPhone** trước).

## Chất lượng và chi phí

- **Chuẩn nhất** (nhãn lựa chọn hiện có): GPT-6.1 Sol. Chi phí phụ thuộc lượng chữ, ngữ cảnh và token xử lý thực tế.
- **Nhanh** (nhãn lựa chọn hiện có): GPT-6 Luna. Từ bản 1.19.0, dịch văn bản dùng mức suy luận **high** sẵn trong API, ưu tiên đúng chủ thể, phủ định, mức độ chắc chắn, con số, điều kiện và sắc thái. Không cần bật thêm chế độ; một yêu cầu dịch thông thường vẫn dùng một lượt gọi API. Thời gian chờ và phí có thể tăng so với `none`, tùy số token suy luận thực tế; không có hệ số chi phí cố định cho mọi tin. Dịch hội thoại giữ cấu hình suy luận ưu tiên độ trễ riêng.
- Cả hai model đều được dặn kỹ cách nhắn tin của người Việt: xưng hô anh/chị/em đúng người, "nhé/nha/ạ" không biến thành câu hỏi, "chưa" là "chưa (not yet)", số tiền kiểu "2tr5" = 2.500.000, "500k" = 500.000, "củ" = 1 triệu, ngày viết ngày/tháng (15/12), "thứ 6"/"T6" = thứ Sáu, "3h chiều" = 15 giờ; không đổi đơn vị tiền, không làm tròn.
- Mỗi tin của đối tác chỉ dịch một lần; app nhớ bản dịch nên không gọi lại.
- Gửi kèm tối đa 10 tin gần nhất làm ngữ cảnh (tin dài thì giữ phần cuối). OpenAI không lưu tin vào tài khoản của bạn (`store: false`).
- Bản dịch kèm nghĩa dịch ngược để bạn đối chiếu. Với Luna, app có thể hiện tiến độ trong lúc nhận chữ nhưng chỉ thay nội dung ô chat khi API báo phản hồi đã hoàn tất. Nếu phản hồi bị cắt hoặc mất mạng trước đó, app giữ bản nháp để tránh chèn một bản dịch chưa hoàn chỉnh.
- Kết nối tới OpenAI được mở sẵn khi bàn phím hiện và giữ mở trong lúc gõ, nên bấm Dịch không phải chờ bắt tay mạng (thường 0,2–0,5 giây trên 4G).

## Cách app giữ nhẹ

- Bàn phím viết bằng UIKit thuần, không thư viện ngoài, build tối ưu tốc độ; dùng khoảng 20 MB bộ nhớ (đo trên trình giả lập iOS 26.2).
- Toàn bộ phím nằm trong một view; chạm là phản hồi ngay, không có khe chết giữa các phím. Nền bàn phím không hoàn toàn trong suốt (mắt không thấy): iOS chuyển cú chạm vào chỗ trong suốt cho app phía sau, nên trước đây chạm vào khe giữa phím hay dải trống cạnh chữ a có lúc mất chữ.
- Trang chữ, trang 123 và trang ký hiệu được tạo một lần rồi giữ lại: bấm 123/ABC chỉ đổi trang đang hiện, không dựng lại 33 phím. Chữ hoa và chữ thường trên phím được vẽ sẵn, nên đầu câu không phải vẽ lại cả bàn phím.
- Bộ gõ Telex là TelexCore của VietTelex (mã nguồn mở, giấy phép MIT): gõ đúng cả 400 từ tiếng Việt và giữ đúng gần như mọi từ tiếng Anh trong bộ 9.091 trường hợp thử của VietTelex, bộ thử này chạy lại mỗi lần build. Mỗi phím mất khoảng 0,004 mili giây.
- Phím sát mép màn hình (q, a, z, p, l, xóa, phím cách) không bị iOS giữ lại để chờ thao tác vuốt hệ thống; tiếng click và rung chạy sau khi phím đã hiện.
- Tiếng click do bàn phím tự phát ở một luồng riêng (có Truy cập đầy đủ): cách phát cũ của iOS bắt phím phải chờ dịch vụ âm thanh, có lúc tới gần 0,1 giây, và đó là cảm giác khựng khi gõ nhanh. Phím chữ, phím xóa và các phím khác có tiếng riêng như bàn phím iPhone. Tắt trong Cài đặt › Bàn phím › **Âm thanh khi gõ**; gạt nút im lặng của iPhone cũng tắt tiếng.
- Bàn phím đọc bộ nhớ tạm ở luồng nền (khi bạn chạm để dịch, hoặc ngay lúc mở nếu bật Dịch ngay), nên dù iOS có hỏi quyền dán thì phím vẫn hiện và gõ được.
- Mở bàn phím là kết nối tới OpenAI được mở sẵn, nên lần bấm Dịch đầu tiên không mất thêm thời gian bắt tay mạng. Mạng rớt hay máy chủ bận thì tự thử lại một lần.
- Bấm Dịch là dịch cả tin, kể cả khi tin có nhiều dòng (iOS chỉ đưa cho bàn phím đoạn đang gõ, bàn phím tự đọc hết các đoạn còn lại).

## Cần thử trên máy thật

- Bàn phím đọc được bao nhiêu chữ trong ô nhập của Messenger, WeChat (iOS có thể chỉ trả một phần).
- Tab Hội thoại: micro iPhone nghe rõ người ngồi xa bao nhiêu trong phòng họp; câu của bạn đọc qua loa có bị tính là người khác nói không; Dịch liền có dùng được với API key của bạn không (OpenAI có thể chưa mở `gpt-realtime-translate` cho mọi tài khoản; khi đó app báo và bạn dùng Chính xác).

## Sau này nếu có tài khoản Apple Developer trả phí

App hết hạn sau 1 năm thay vì 7 ngày, cài được qua TestFlight, và Apple ký đúng mọi phần nên không phụ thuộc công cụ cài. Cần thêm 4 secret `ASC_KEY_ID`, `ASC_ISSUER_ID`, `ASC_KEY_P8`, `TEAM_ID` trong Settings › Secrets and variables › Actions của repo, rồi chạy **Run workflow** với tùy chọn **Upload to TestFlight**.

## Bản Android

1. Trên điện thoại Android, mở `https://github.com/moc-sinh/app-dichapple/releases/latest/download/MSTrans.apk` (link này luôn là bản mới nhất). Tải xong, mở tệp `MSTrans.apk` để cài; lần đầu Android hỏi cho phép trình duyệt (hoặc trình quản lý tệp) cài ứng dụng: bật cho phép rồi quay lại cài. Bản sau cài đè lên bản trước, giữ nguyên key và cuộc họp đã lưu.
2. Mở MSTrans › **Cài đặt**: dán key OpenAI, key Soniox (và key Google nếu dùng giọng Google), điền **Về bạn** và **Thuật ngữ** như trên iPhone.
3. Tab **Hội thoại** dùng y như trên iPhone (xem mục "Họp, nói chuyện trực tiếp" ở trên): Soniox, lời đối phương chỉ hiện chữ, cho họp 4–5 người, mỗi câu ghi Người 1, Người 2…, GPT dịch lại từng câu với ngữ cảnh, **⋯ › Chủ đề cuộc họp**, **⋯ › Sao chép nhật ký tốc độ**. Lần đầu bấm nút tròn, Android hỏi quyền micro: chọn **Cho phép**.
4. Khi lời đối phương chỉ hiện chữ, micro nghe theo kiểu nhận giọng nói (nghe xa hơn); khi bật Đọc to lời đối phương và với Dịch liền, điện thoại chuyển sang kiểu cuộc gọi có khử tiếng vọng, tiếng đọc ra loa ngoài.
5. Câu của bạn (Tôi nói) không còn phải xếp hàng sau các bản dịch của phòng: trước đây Android chỉ cho 5 yêu cầu tới OpenAI chạy cùng lúc, họp đông thì câu của bạn phải chờ.
6. Bàn phím, tab Dịch và cửa sổ **Dịch bằng MSTrans** (bôi đen chữ › MSTrans) giống iPhone: bản dịch câu của bạn vào ô (hay được chép sẵn) ngay khi AI viết xong, nghĩa dịch ngược hiện sau một lát; bản dịch tin đối tác chạy dần từng chữ; kết nối tới OpenAI được mở sẵn khi bàn phím hiện và trong lúc gõ.
7. Bàn phím Android cũng có nút **↻** cạnh nút Dịch: bấm khi gõ không ra tiếng Việt (xem "Khi gõ bị sai hay mất chữ" ở trên).
