# Tạm ngưng, hoãn và leech cho thẻ ôn tập — thiết kế

Ngày: 2026-12-16. Repo: Backend + Frontend, nhánh `feat/suspend-bury-leech` ở cả hai.

## Vì sao

Người dùng muốn phần ôn tập giống Anki hơn (mục 5 trong danh sách "1, 4, 5, 6"; mục 1 hạn mức đã xong). Ba thứ còn thiếu:

- **Tạm ngưng (suspend):** thẻ không bao giờ xuất hiện khi ôn cho tới khi bật lại.
- **Hoãn đến mai (bury):** thẻ ẩn hôm nay, tự quay lại ở ngày ôn kế tiếp.
- **Leech:** thẻ quên quá nhiều lần được đánh dấu để người dùng biết cần học lại theo cách khác.

## Mục tiêu / không làm / chống mục tiêu

- Mục tiêu: hai nút trong phiên ôn (hoãn, tạm ngưng), nhãn + nút gỡ + bộ lọc trên trang chi tiết bộ, leech tự đánh dấu theo số lần quên, cài đặt leech trong Cài đặt ôn tập.
- Không làm: trang "Thẻ của tôi" kiểu Browser của Anki (người dùng chọn chỉ hiện nhãn trên trang chi tiết bộ); tự hoãn thẻ "anh em" (hệ thống không có khái niệm note); cài đặt leech theo từng bộ; nút "Bỏ hoãn" trên ô bộ/thư mục; sửa nội dung thẻ từ chỗ đánh dấu leech.
- Chống mục tiêu: tạm ngưng/hoãn làm thay đổi lịch FSRS (bật lại phải tiếp tục đúng lịch cũ); trạng thái của người này ảnh hưởng người khác; số trên ô bộ/thư mục lệch với số thẻ trong phiên; thẻ bị tạm ngưng mà người dùng không hay biết.

## Cách đã cân nhắc

- **A. Bảng riêng `UserQuestionFlags` (đã chọn).** Dùng được cho cả thẻ mới (chưa có dòng lịch), lịch FSRS không bị đụng, mọi chỗ đếm chỉ thêm một điều kiện loại thẻ có cờ.
- B. Thêm cột vào `UserQuestionReviews`: muốn tạm ngưng thẻ mới phải tạo dòng lịch giả, phá quy ước "có dòng lịch = đã bắt đầu học" mà số thẻ mới và hạn mức thẻ mới dựa vào. Bỏ.
- C. Cột cho thẻ đã ôn + bảng riêng cho thẻ mới: hai nơi lưu, mọi truy vấn xét cả hai. Bỏ.

## Dữ liệu

Bảng `UserQuestionFlags` (entity `UserQuestionFlag` trong `ReviewEntities.cs`):

| Cột | Kiểu | Ý nghĩa |
|---|---|---|
| `UserId` | Guid, PK cùng `QuestionId`, FK → User cascade | của riêng từng người |
| `QuestionId` | Guid, FK → Question cascade | |
| `SuspendedAt` | DateTimeOffset? | khác null = đang tạm ngưng |
| `BuriedUntil` | DateTimeOffset? | thẻ ẩn khi `BuriedUntil > now` |
| `IsLeech` | bool | đang mang nhãn leech |

- Dòng chỉ tồn tại khi có ít nhất một cờ: sau mỗi thao tác, nếu `SuspendedAt == null`, `BuriedUntil` null hoặc đã qua, và `IsLeech == false` thì xoá dòng.
- `UserReviewSetting` thêm `LeechThreshold` (int, mặc định 8, khoảng 1..99) và `LeechAction` (enum `TagOnly = 0`, `Suspend = 1`, mặc định `TagOnly`). Một migration cho cả hai thay đổi.

## Quy tắc

1. **Loại thẻ có cờ:** thẻ đang tạm ngưng (`SuspendedAt != null`) hoặc đang hoãn (`BuriedUntil > now`) bị loại khỏi phiên ôn (mọi scope), `POST Counts`, `GET Due`, và khỏi ứng viên khi phân bổ hạn mức. Cách làm: thêm điều kiện `NOT EXISTS` theo `UserId` vào truy vấn câu hỏi dùng chung cho các chỗ này (hiện là `ReviewService.ReviewableQuestionsAsync`); kiểm quyền của API cờ dùng bản không lọc cờ. Lượt "đã dùng hôm nay" vẫn tính từ `ReviewLog` như cũ.
2. **Hoãn đến mai:** `BuriedUntil = day.EndUtc` của ngày ôn hiện tại (đầu ngày ôn kế tiếp, 4 giờ sáng theo múi giờ người dùng, lấy từ `ReviewService.GetDayStateAsync`). Bỏ hoãn = đặt null.
3. **Tạm ngưng:** `SuspendedAt = now`; bật lại = null. Lịch FSRS (`UserQuestionReviews`) không đổi: thẻ bật lại tiếp tục đúng lịch cũ, thẻ quá hạn được ôn trước theo thứ tự `Due` như hiện nay.
4. **Leech (trong `SubmitReviewCommand`):** sau khi `Lapses++` (chỉ khi thẻ ở Review và bấm Again, như hiện nay), gọi `T = LeechThreshold`, `step = max(1, T / 2)`. Nếu `Lapses >= T` và `(Lapses - T) % step == 0` thì đây là một **lần báo leech**: đặt `IsLeech = true`; nếu `LeechAction == Suspend` thì thêm `SuspendedAt = now`. Với T = 8: báo ở lần quên thứ 8, 12, 16…
5. **Bỏ leech:** `IsLeech = false`, `Lapses` giữ nguyên, nên thẻ lại thành leech ở mốc báo kế tiếp (ví dụ 12).
6. **Chấm thẻ có cờ** (tab cũ còn giữ thẻ): vẫn chấm bình thường, cờ không đổi.
7. **Quyền:** cờ là của riêng người đặt. Ai ôn được câu (câu thuộc bộ Quiz mà người đó xem được, như `ReviewableQuestionsAsync` không lọc cờ) thì đặt được cờ cho câu đó. Bộ Essay không áp dụng.

## API (nhóm `/api/Review`)

- `GET Flags?questionSetId=` → `{ questionId, suspended: bool, buried: bool, isLeech: bool, lapses: int }[]`, chỉ những câu có ít nhất một cờ đang hiệu lực (hoãn đã hết hạn coi như không có). Cần quyền xem bộ: `QUESTION_SET_NOT_FOUND` / `COMMON_FORBIDDEN` / guard Quiz giống `GET/PUT Limits`.
- `PUT Flags` `{ questionIds: Guid[] (1..500), action: "Suspend" | "Unsuspend" | "Bury" | "Unbury" | "ClearLeech" }` → trả về danh sách cờ sau thao tác của các câu đó (cùng dạng GET). Câu nào không ôn được (không tồn tại, đã xoá, không có quyền, bộ Essay) thì cả request bị từ chối, không ghi gì.
- `POST Answer` (`ReviewCardStateDto`) thêm `leechAlert: int?` (= `Lapses` khi lần chấm này là một lần báo leech, ngược lại null) và `suspended: bool` (true khi lần chấm vừa tự tạm ngưng thẻ).
- `GET/PUT Settings` thêm `leechThreshold` và `leechAction` (`"TagOnly"` | `"Suspend"`). Trong PUT hai trường này không bắt buộc; thiếu thì giữ giá trị đang có.

## Frontend

**Phiên ôn (`views/user/review/index.vue`):** hàng nút dưới thẻ, cạnh 👍/👎:

```
[👍][👎]   [⏸ Hoãn đến mai (-)]  [⛔ Tạm ngưng (@)]
```

- Bấm (hoặc phím `-` / `@`, dòng gợi ý phím tắt cập nhật theo) → gọi `PUT Flags` cho câu hiện tại, bỏ thẻ khỏi hàng đợi, số đếm trên thanh tiêu đề giảm, hiện thông báo "Đã hoãn đến mai · Hoàn tác" / "Đã tạm ngưng · Hoàn tác". Hoàn tác gọi thao tác ngược và đưa thẻ trở lại đầu hàng đợi.
- `POST Answer` trả `leechAlert` → thông báo "Thẻ này bạn đã quên {n} lần"; nếu `suspended` thì thêm "và đã được tạm ngưng" và bỏ thẻ khỏi hàng đợi (nếu không nó sẽ quay lại sau 10 phút relearn).

**Trang chi tiết bộ (`views/user/question_sets/detail.vue`):**

```
[Tất cả] [Cần sửa] [Tạm ngưng 3] [Leech 2] [Đang hoãn 1]   [Bỏ hoãn tất cả]
 12. abandon   ⛔ Tạm ngưng  🐛 Leech        [Bật lại] [Bỏ leech]
 13. ability   ⏸ Hoãn đến mai               [Bỏ hoãn]
 14. abroad                                  [Tạm ngưng]
```

- Tải cờ bằng `GET Flags?questionSetId=` cùng lúc với phản hồi 👍/👎 đang có; lỗi thì không hiện nhãn, không chặn trang.
- Bộ lọc nằm cạnh bộ lọc "Cần sửa" hiện có, chỉ hiện khi số > 0. "Bỏ hoãn tất cả" chỉ hiện khi có thẻ đang hoãn, gửi `Unbury` cho các câu đó.
- Mỗi câu: nhãn theo cờ, nút gỡ tương ứng (Bật lại / Bỏ hoãn / Bỏ leech), và nút "Tạm ngưng" cho câu chưa bị tạm ngưng.
- Hiện cho mọi người dùng đã đăng nhập xem được bộ (không chỉ chủ bộ).
- Sau thao tác, cập nhật nhãn theo phản hồi của `PUT Flags`.

**Cài đặt ôn tập:** thêm "Ngưỡng leech" (số 1..99) và "Khi thành leech" (Chỉ đánh dấu / Đánh dấu + tạm ngưng).

Mọi chuỗi mới có key ở cả `en.json` và `vn.json`; màu dùng biến CSS.

## Test

- Backend functional:
  - Tạm ngưng thẻ mới và thẻ đến hạn → biến mất khỏi phiên (scope Set/Folder/Due), `Counts`, `GET Due`; bật lại → quay lại, lịch (`Due`, `Stability`) không đổi.
  - Hoãn → biến mất; đổi giờ (`SetUtcNow`) sang sau 4 giờ sáng hôm sau → quay lại; bỏ hoãn → quay lại ngay.
  - Leech: T = 8, quên 8 lần → `leechAlert = 8`, `IsLeech`; lần 9–11 không báo, lần 12 báo; `LeechAction = Suspend` → thẻ bị tạm ngưng, `suspended = true`; bỏ leech giữ `Lapses`.
  - Cờ của người A không ảnh hưởng người B cùng bộ (bộ chia sẻ).
  - `PUT Flags` với câu không có quyền / bộ Essay / quá 500 id → bị từ chối, không ghi dòng nào; dòng bị xoá khi không còn cờ.
  - Hạn mức: thẻ tạm ngưng không chiếm chỗ trong hạn mức của phiên; số `Counts` vẫn khớp số thẻ phiên khi có thẻ bị tạm ngưng.
  - `PUT Settings` không gửi trường leech → giữ giá trị cũ; ngưỡng ngoài 1..99 bị từ chối.
- Backend unit: hàm quyết định lần báo leech (T = 8 → 8, 12, 16; T = 1 → mọi lần; T = 3 → 3, 4, 5…).
- Frontend Vitest: nút hoãn/tạm ngưng gọi API và bỏ thẻ khỏi hàng đợi, hoàn tác đưa thẻ lại; nhãn và bộ lọc trên trang chi tiết bộ từ dữ liệu cờ.

## Quyết định khi soát thiết kế (của Claude)

- **Chỗ nào lọc cờ:** chỉ phiên ôn, `Counts`, `GET Due` (và phân bổ hạn mức bên trong chúng) dùng bản truy vấn có lọc cờ. `SubmitReviewCommand` (quy tắc 6), bộ lọc "Đang ôn" của thư viện trong `QuestionSetService` và kiểm quyền của API cờ dùng bản không lọc cờ. Gợi ý: giữ `ReviewableQuestionsAsync` như cũ, thêm một hàm/tham số riêng cho bản có lọc.
- **Không để cờ leech làm mất lượt chấm:** `SubmitReviewCommand` đang coi mọi lỗi trùng khoá (23505) là "đã chấm rồi". Dòng cờ leech phải được ghi sao cho đụng độ với `PUT Flags` (cùng `UserId, QuestionId`) không bị hiểu nhầm thành chấm trùng: ví dụ lưu lượt chấm trước, rồi upsert cờ riêng (`INSERT … ON CONFLICT DO UPDATE` hoặc đọc-rồi-ghi có thử lại).
- **API cờ không kiểm gói `CanLearn`:** chỉ cần đăng nhập + quyền xem bộ/câu, vì nó chỉ sửa cờ của chính người dùng và nhãn phải hiện cho mọi người xem được bộ.

## Để người làm tự quyết

Tên lớp/handler, cách tổ chức file trong `Application/Reviews` (gợi ý thư mục `Flags/`), vị trí chính xác của nút trong giao diện, biểu tượng, hiển thị trên màn hình hẹp.
