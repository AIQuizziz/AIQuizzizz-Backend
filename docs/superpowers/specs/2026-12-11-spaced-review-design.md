# Chế độ ôn tập kiểu Anki (lặp lại ngắt quãng)

Ngày: 2026-12-11. Phạm vi: AIQuizzizz-Backend, AIQuizzizz-Frontend, một thay đổi nhỏ ở luồng Extension phía Backend.

## 1. Mục đích

Chế độ Learn hiện tại học tới khi thuộc hết bộ: mỗi câu chỉ có cờ đúng/sai, đúng một lần là không bao giờ quay lại (kể cả khi đúng ở lượt làm lại ngay sau khi vừa xem đáp án). Nó giúp làm quen một bộ, không giúp nhớ lâu.

Thêm chế độ **Ôn tập** kiểu Anki: mỗi người có lịch ôn riêng cho từng câu, câu đã thuộc vẫn quay lại sau những khoảng ngày tăng dần, câu quên thì được hỏi lại sớm hơn. Áp dụng cho **mọi loại câu** của bộ trắc nghiệm, không riêng thẻ từ vựng.

Hệ thống, cũng như Anki, xoay quanh **danh sách bộ**: Thư viện và Thư mục hiện số câu Mới / Đến hạn của từng bộ, bấm vào là ôn. Trang chủ có thêm một ô "Ôn tất cả câu đến hạn".

Người dùng chưa nêu đối tượng/lý do cụ thể ngoài việc muốn có cơ chế học giống Anki. Dữ liệu production lúc viết: ~5.000 câu (4.037 trắc nghiệm, 652 điền ngắn, 203 ghép đôi, 155 sắp xếp, 57 thẻ từ vựng), 3 thư mục, 1 người dùng Extension ở chế độ bộ theo ngày (3 bộ `Flashcards yyyy-MM-dd`).

## 2. Mục tiêu / không làm / không được xảy ra

**Mục tiêu**
- Lịch ôn theo từng cặp (người dùng, câu hỏi), tính bằng FSRS.
- Ôn trong một bộ, trong một thư mục, hoặc "tất cả câu đến hạn".
- Thư viện, Thư mục hiện số Mới / Đến hạn; Thư viện có bộ lọc "Đang ôn".
- Thẻ từ vựng: lật thẻ + tự chấm 4 mức. Loại khác: làm câu, máy chấm; sai → Again, đúng → người dùng chọn Hard / Good / Easy.
- Giới hạn mỗi ngày theo người dùng: số câu mới, số lượt ôn.
- Bộ do Extension tự tạo theo kỳ tự vào thư mục riêng để ôn một lần là hết.

**Không làm (đợt này)**
- Thư mục lồng nhiều cấp (giữ một cấp như hiện tại).
- Tối ưu tham số FSRS theo lịch sử từng người (chỉ ghi log để làm sau).
- Giới hạn/cài đặt riêng cho từng bộ; công tắc bật/tắt ôn cho bộ; tạm ngưng (suspend) từng câu; hoàn tác lần chấm (undo); nhãn/bộ lọc tuỳ chỉnh kiểu filtered deck.
- Thống kê/biểu đồ (heatmap, dự báo tải ôn).
- Ôn trong Extension, ôn offline.
- Thay đổi chế độ Learn và Luyện thi hiện có.
- Câu hỏi ngược (nghĩa → từ) cho thẻ từ vựng.
- Bộ tự luận (`Kind = Essay`) không tham gia ôn tập.

**Không được xảy ra**
- Mất hoặc đổi lịch sử Learn cũ (`UserQuestionSetHistory`) và câu trả lời tự luận; "Học lại từ đầu" của Learn làm mất lịch ôn.
- Thấy hoặc ôn câu của bộ mình không còn quyền xem (bộ chuyển Private, bị bỏ chia sẻ, bị xoá), hay lộ dữ liệu ôn của người khác.
- Một lần bấm chấm bị tính hai lần (bấm đúp, mạng chập chờn gửi lại) làm lịch nhảy hai bước.
- Một câu xuất hiện hai lần trong cùng phiên khi ôn thư mục (một bộ có thể nằm trong nhiều thư mục; một câu chỉ thuộc một bộ nhưng phiên thư mục gộp nhiều bộ).
- Thư viện chậm đi rõ rệt vì đếm số Mới / Đến hạn (không được đếm từng bộ một bằng truy vấn riêng).

## 3. Các cách đã cân nhắc

**Cách chấm câu không phải thẻ từ vựng**

| Cách | Mô tả | Đánh đổi |
|---|---|---|
| 1 | Lật thẻ cho mọi loại, tự chấm | Giống Anki nhất; trắc nghiệm phải giấu lựa chọn, ghép đôi/sắp xếp tự nhớ gần như vô nghĩa |
| 2 | Làm câu, máy chấm: đúng = Good, sai = Again | Không thêm nút; không phân biệt "đúng nhờ đoán" với "đúng ngay", lịch kém chính xác |
| **3 (đã chọn)** | Thẻ từ vựng lật + tự chấm; loại khác làm câu, sai = Again, đúng thì chọn Hard/Good/Easy | Giữ tương tác quen của từng loại, lịch gần chính xác như Anki |

**Câu mới vào lịch ôn từ đâu**

| Cách | Mô tả | Đánh đổi |
|---|---|---|
| 1 | Câu mới chỉ vào khi mở ôn trong một bộ | Đơn giản; thẻ Extension rải nhiều bộ phải mở từng bộ |
| 2 | Công tắc "ôn tập" cho từng bộ, trang chung tự lấy câu mới | Một nơi duy nhất mỗi ngày; thêm công tắc, bảng lưu trạng thái; bộ tự tạo bật sẵn dễ tràn |
| **3 (đã chọn)** | Như Anki: danh sách bộ/thư mục có số Mới/Đến hạn, bấm vào để ôn; thư mục một cấp đóng vai bộ cha; trang chủ có "Ôn tất cả câu đến hạn" (không lấy câu mới) | Giống Anki, không cần công tắc, tận dụng Thư viện và Thư mục sẵn có |

**Lưu lịch ôn**

| Cách | Mô tả | Đánh đổi |
|---|---|---|
| **A (đã chọn)** | Bảng mới `UserQuestionReview` (trạng thái hiện tại) + `ReviewLog` (mỗi lần chấm) | Tách hẳn khỏi Learn; đếm nhanh bằng index; có log để thống kê/tối ưu sau |
| B | Thêm cột vào `UserQuestionSetHistory` | Bảng đã gánh Learn + câu trả lời tự luận; reset Learn xoá luôn lịch; không có log |
| C | Chỉ lưu log, tính lịch khi cần | Chậm: đếm Đến hạn phải chạy lại FSRS cho hàng nghìn câu |

Thư mục lồng nhiều cấp đã được bàn và **để lại** (người dùng: "tạm thời folder 1 cấp là đủ").

## 4. Mô hình dữ liệu

### 4.1 `UserQuestionReview` (mới)
Một dòng cho mỗi (người dùng, câu hỏi) **đã được ôn ít nhất một lần**. Câu chưa có dòng = câu Mới.

| Cột | Kiểu | Ghi chú |
|---|---|---|
| `UserId`, `QuestionId` | Guid | Khoá chính ghép; FK tới `AspNetUsers`/`Questions` |
| `State` | enum chuỗi `Learning` / `Review` / `Relearning` | Không có `New` (chưa có dòng = mới) |
| `Step` | int? | Bước hiện tại trong learning/relearning steps |
| `Stability`, `Difficulty` | double | Theo FSRS |
| `Due` | timestamptz | Thời điểm đến hạn (UTC) |
| `LastReview` | timestamptz | |
| `Reps`, `Lapses` | int | Số lần ôn, số lần quên (Again khi đang `Review`) |

Index: `(UserId, Due)`. Câu hỏi bị xoá mềm/bộ bị xoá: **giữ dòng**, chỉ lọc khi đọc (khôi phục câu thì lịch còn nguyên).

Tác giả sửa câu (giữ nguyên `Id`, kể cả khi đổi loại câu): lịch ôn của người học **giữ nguyên**, không đặt lại.

### 4.2 `ReviewLog` (mới)
Mỗi lần chấm một dòng: `Id`, `UserId`, `QuestionId`, `Rating` (1–4), `StateBefore` (gồm cả `New`), `DueBefore?`, `StabilityAfter`, `DifficultyAfter`, `DueAfter`, `ReviewedAt`, `DurationMs?` (thời gian từ lúc hiện câu tới lúc chấm, Frontend gửi, có thể null), `ClientReviewId` (Guid, **unique** theo `UserId`: chống tính hai lần).

Index: `(UserId, ReviewedAt)` để đếm số câu mới / lượt ôn trong ngày.

### 4.3 `UserReviewSetting` (mới)
`UserId` (khoá), `NewCardsPerDay` (mặc định 20, 0–9999), `MaxReviewsPerDay` (mặc định 200, 0–9999), `TimeZone` (mặc định `Asia/Ho_Chi_Minh`, kiểm tra hợp lệ như `ExtensionSettings.TimeZone`). Chưa có dòng = dùng mặc định. Tạo khi người dùng lưu cài đặt lần đầu.

Không đụng `UserQuestionSetHistory`, `Question`, `QuestionSet`, `Folder*`. Migration EF Core mới (tự áp khi khởi động).

## 5. Lịch ôn (FSRS)

- **Thuật toán**: FSRS, viết lại bằng C# (không thêm package), theo bản tham chiếu `py-fsrs` của open-spaced-repetition (MIT). Dùng phiên bản thuật toán mới nhất của bản tham chiếu tại thời điểm làm, **tham số mặc định** của nó; ghi rõ phiên bản và bộ tham số trong code.
- `desired_retention = 0.9`, khoảng tối đa 36.500 ngày, **có fuzz** (dao động khoảng ôn để các câu học cùng ngày không đến hạn dồn cùng ngày).
- **Learning steps** `[1 phút, 10 phút]`, **relearning steps** `[10 phút]` (mặc định của Anki).
- **Test**: các ca kiểm thử của bản tham chiếu (chuỗi chấm → `Stability`/`Difficulty`/khoảng ngày kỳ vọng) chép thành unit test C#; fuzz tắt được trong test (seed cố định hoặc tắt hẳn).
- **"Ngày"**: bắt đầu lúc **4 giờ sáng** theo `TimeZone` của người dùng (như Anki). "Đến hạn hôm nay" = `Due` < 4 giờ sáng ngày mai (giờ địa phương). Giới hạn mỗi ngày tính trong khung [4h hôm nay, 4h mai).
- Khoảng ôn của câu `Review` tính theo ngày; câu `Learning/Relearning` theo phút.

## 6. Chấm điểm

| Loại câu | Hiện | Chấm |
|---|---|---|
| Thẻ từ vựng (`LanguageFlashcard`) | Mặt trước (từ) → nút "Hiện đáp án" → mặt sau (dùng thành phần hiển thị mặt sau có sẵn) | 4 nút: Lại / Khó / Được / Dễ |
| Trắc nghiệm, ghép đôi, sắp xếp, điền ngắn | Làm câu như ở Learn (dùng lại thành phần và hàm chấm hiện có) → hiện kết quả, đáp án đúng, giải thích | Sai: tự tính **Lại**, chỉ có nút "Tiếp". Đúng: 3 nút Khó / Được / Dễ |

- Mỗi nút ghi sẵn khoảng tiếp theo (vd "10 phút", "4 ngày"), Backend tính sẵn và trả kèm câu hỏi.
- Nút "Không biết" (trước khi trả lời) = hiện đáp án + tính **Lại**.
- Việc chấm đúng/sai của các loại câu vẫn làm ở Frontend như Learn; Backend nhận `Rating` (1–4) và tin Frontend (ôn tập là tự học, gian lận chỉ hại chính mình).
- Phím tắt: Space/Enter = hiện đáp án / "Được"; 1–4 = 4 mức. (Theo Anki.)
- Thẻ từ vựng nháp (chưa có nghĩa) không được đưa vào ôn (dùng `FlashcardQuizBuilder.IsPlayable`).

## 7. Phiên ôn

**Phạm vi phiên** (`scope`):
- `set:<id>`: câu của một bộ.
- `folder:<id>`: câu của mọi bộ trong thư mục (người dùng phải là thành viên thư mục), gộp và loại trùng theo `QuestionId`.
- `due`: mọi câu **đã có lịch** và đến hạn của người dùng, trên mọi bộ. **Không** lấy câu mới.

**Điều kiện một câu được tính** (cho cả phiên và số đếm): câu chưa xoá, bộ chưa xoá, `Kind = Quiz`, người dùng hiện **xem được** bộ (`CanUserViewQuestionSet` / luật tương đương viết bằng truy vấn), câu chơi được (`IsPlayable`). Câu rơi khỏi điều kiện thì ẩn, lịch giữ nguyên.

**Nội dung phiên**:
1. Câu `Learning/Relearning` đã đến hạn (theo phút).
2. Câu `Review` đến hạn hôm nay, cũ nhất trước, tối đa phần còn lại của `MaxReviewsPerDay`.
3. Câu mới (chỉ với `set`/`folder`), tối đa phần còn lại của `NewCardsPerDay`, theo thứ tự bộ (với thư mục: bộ thêm vào thư mục trước lấy trước) rồi `Question.Order`.
- Câu mới được trộn đều vào giữa các câu ôn (mặc định "mix" của Anki).
- Bấm **Lại**/câu còn ở learning step: câu quay lại trong cùng phiên khi tới giờ (Frontend xếp lại sau vài câu; nếu hết câu khác mà chưa tới giờ thì vẫn cho hiện sớm, tương tự "learn ahead" 20 phút của Anki).
- Hết câu: màn hình "Xong phần hôm nay" + tóm tắt (số câu đã ôn, số câu Lại) + số câu còn lại ngày mai (nếu dễ tính).

**Chấm** (`POST`): nhận `QuestionId`, `Rating`, `ClientReviewId`, `DurationMs?`. Kiểm tra quyền xem câu như trên. Trùng `ClientReviewId` → trả lại kết quả đã lưu, không chấm lần hai. Trả về lịch mới của câu (để Frontend biết khi nào cho câu learning quay lại).

**Gói dịch vụ**: cùng luật `IPlanService.CanLearn` cho phiên và chấm. Số đếm vẫn hiện cho mọi người; bấm Ôn tập khi chưa có gói thì hiện thông báo nâng cấp như Learn.

## 8. Giao diện

- **Thư viện** (`views/user/question_sets/index.vue`): mỗi thẻ bộ thêm dòng `Mới N · Đến hạn M` và nút **Ôn tập**. Thêm lựa chọn lọc **Đang ôn** (bộ có ít nhất một `UserQuestionReview` của mình, kể cả bộ công khai của người khác). Số đếm lấy **một lần cho cả trang** (một API nhận danh sách id bộ hoặc trả kèm danh sách).
  - "Mới" của một bộ = min(số câu chưa có lịch của bộ, phần câu mới còn lại hôm nay). "Đến hạn" = câu có lịch, `Due` trong hôm nay.
- **Trang chi tiết bộ**: thêm nút **Ôn tập** cạnh Learn / Luyện thi, kèm số đếm.
- **Thư mục** (danh sách và trang chi tiết thư mục): mỗi thư mục hiện tổng `Mới · Đến hạn` (loại trùng) và nút **Ôn tập**.
- **Trang chủ** (`views/user/dashboards.vue`): ô `Hôm nay: M câu đến hạn ở K bộ   [Ôn tất cả]`. Không có câu đến hạn thì hiện trạng thái trống ngắn gọn (vd "Không có câu nào đến hạn").
- **Trang ôn** (route mới, vd `/user/review?scope=...`): trang mới, không sửa `learn.vue`. Dùng lại các thành phần hiển thị câu hỏi, hàm chấm, giải thích, mặt sau thẻ từ vựng hiện có (tách hàm chấm khỏi `learn.vue` ra service dùng chung nếu cần). Thanh tiến độ: còn bao nhiêu câu Mới / Đang học / Ôn trong phiên.
- **Cài đặt** (`views/user/settings`): mục "Ôn tập": số câu mới mỗi ngày, số lượt ôn tối đa mỗi ngày, múi giờ.
- Mọi chuỗi mới có key ở cả `en.json` và `vn.json`. Nhãn 4 nút: vn `Lại / Khó / Được / Dễ`, en `Again / Hard / Good / Easy`. Màu chỉ dùng biến CSS.

## 9. Extension: thư mục cho bộ theo kỳ

- Khi `CaptureFlashcardCommand.ResolveTargetSet` **tạo mới** một bộ theo kỳ (Daily/Weekly/Monthly), thêm bộ đó vào thư mục của người dùng tên **`Flashcards (Extension)`** (tạo thư mục nếu chưa có; tìm theo tên trong các thư mục người dùng sở hữu, như `CreateFolderCommand` kiểm tra trùng tên).
- Người dùng xoá thư mục đó thì lần tạo bộ kỳ tiếp theo tạo lại thư mục mới (chấp nhận).
- Chế độ `Fixed` không đổi.
- **Dữ liệu cũ**: các bộ hiện có của Extension (tên đúng mẫu của `PeriodSetNamer`, người sở hữu có `ExtensionSettings`) được đưa vào thư mục này một lần khi triển khai (production: 3 bộ, 1 người dùng).

## 10. Phần để người làm tự quyết

- Tên endpoint, tên DTO, cách chia command/query.
- Cách viết điều kiện "xem được bộ" thành truy vấn tập hợp (cho số đếm nhiều bộ cùng lúc), miễn là khớp `CanUserViewQuestionSet`.
- Cách chạy bước đưa bộ Extension cũ vào thư mục (data migration SQL hay việc chạy một lần lúc khởi động), miễn là chạy lại không nhân đôi.
- Bố cục chi tiết của trang ôn và ô ở trang chủ, theo `docs/UI-DESIGN-LANGUAGE.md`.
- Cách Frontend xếp lại câu learning trong phiên (miễn đúng mục 7).

## 11. Kiểm thử

- **Unit (Backend)**: FSRS theo các ca của bản tham chiếu; tính ranh giới ngày 4 giờ sáng theo múi giờ (gồm múi giờ không hợp lệ → mặc định); trộn câu mới.
- **Functional (Backend)**: chấm tạo/cập nhật lịch và log; trùng `ClientReviewId` không chấm hai lần; giới hạn câu mới/lượt ôn mỗi ngày; câu của bộ mất quyền xem / bộ bị xoá / bộ tự luận / thẻ nháp không vào phiên và số đếm; phiên thư mục loại trùng; `due` không có câu mới; reset Learn không đụng lịch ôn; gói dịch vụ chặn phiên; Extension tạo bộ kỳ mới thì bộ vào thư mục.
- **Frontend (vitest)**: luồng chấm (sai → Lại tự động, đúng → 3 nút; thẻ từ vựng → 4 nút); xếp lại câu Lại trong phiên; hiển thị khoảng ngày trên nút.
- Chạy thử trên stack test ở Docker của `thanh-ubuntu` (không dùng Docker Desktop laptop).
