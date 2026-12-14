# Đánh giá chất lượng từng câu hỏi / flashcard

Ngày: 2026-12-15. Phạm vi: Backend + Frontend. Quy mô: tính năng cỡ vừa.

## Ý định

Khi học, ôn hoặc xem lại bộ, người dùng muốn đánh dấu nhanh câu nào tốt, câu nào có vấn đề, kèm lý do và ghi chú nếu cần. Dữ liệu này để **sau này AI (Claude Code) đọc thẳng database**, lấy các câu bị chê còn chưa xử lý, đọc lý do/ghi chú rồi sửa câu. Người dùng chính là chủ site (sa@gmail.com), chủ yếu chấm bộ của chính mình (ví dụ 5.316 thẻ Oxford).

## Mục tiêu

- Nút 👍/👎 nhỏ trên từng câu/thẻ. 👍 lưu ngay. 👎 mở khung nhỏ: chọn nhanh lý do (không bắt buộc) + ô ghi chú (không bắt buộc) + Lưu. Tổng 1–2 lần bấm.
- Lý do cố định: `wrong_answer` (Sai đáp án), `bad_translation` (Dịch sai / thiếu nghĩa), `ambiguous` (Câu mơ hồ), `typo` (Lỗi chính tả), `other` (Khác).
- Mỗi người một đánh giá cho mỗi câu; bấm lại để đổi hoặc bỏ.
- Đánh giá ghi **version của câu lúc chấm**. Câu được sửa (version tăng) thì đánh giá cũ tự thành "đã xử lý" (không cần cột trạng thái); nút hiện lại trạng thái trống để chấm bản mới.
- Có ở: **Ôn tập** (flashcard), **Học**, **Thi thử** (chỉ sau khi đã có đáp án, không lộ đáp án khi đang làm), **trang chi tiết bộ** (từng câu trong danh sách).
- Trang chi tiết bộ, với người có quyền sửa bộ: mỗi câu hiện số 👎 chưa xử lý (của mọi người chấm) và có bộ lọc "Cần sửa".
- Quyền thấy: người chấm thấy đánh giá của mình; người có quyền sửa bộ thấy số đếm. Người khác không thấy gì.

## Không làm (lần này)

- Không lệnh xuất/nhập (`export-feedback`, `apply-questions`), không MCP: người dùng chọn để AI đọc thẳng database và sửa bằng SQL/lệnh có sẵn.
- Không chấm câu trong bài thi của lớp (câu bản sao, `QuestionSetId = null`): API từ chối. Không chấm câu tự luận trong bộ tự luận (chỉ bộ Quiz). Không chấm trong Extension.
- Không thông báo, không hiển thị công khai, không đụng `Comments` (thảo luận công khai) hay `QuestionSetRatings` (sao cho cả bộ).
- Không đòi gói trả phí để chấm.

## Cách đã cân nhắc

- **Bảng riêng `QuestionFeedbacks` (đã chọn).** Đúng một dòng mỗi người mỗi câu, mang được 👍/👎, lý do, version.
- Dùng lại `Comments` thêm cột loại: bỏ. Đó là luồng thảo luận công khai có trả lời lồng nhau, hiện cho mọi người ở trang Học; trộn vào thì phải lọc khắp nơi và vẫn thiếu trạng thái 👍/👎 / đã xử lý.
- Gắn vào `UserQuestionSetHistory`: bỏ. Bảng ghi mỗi lần trả lời (nhiều dòng mỗi câu), còn đánh giá cần một dòng sửa được.
- Đường cho AI: (1) chỉ lưu, AI đọc DB — **đã chọn**; (2) lệnh CLI xuất/nhập; (3) MCP. Người dùng chọn (1).

## Dữ liệu

`QuestionFeedback : BaseAuditableEntity` (bảng `QuestionFeedbacks`):

| Cột | Kiểu | Ghi chú |
|---|---|---|
| Id | Guid | |
| QuestionId | Guid | FK `Questions`, xoá câu (xoá cứng) thì xoá theo |
| UserId | Guid | người chấm; unique (QuestionId, UserId) |
| QuestionVersion | int | `Question.Version` lúc lưu (mỗi lần lưu lại cập nhật) |
| IsPositive | bool | 👍 = true |
| Reasons | text[] | mã lý do ở trên, chỉ khi IsPositive = false, không trùng |
| Note | text null | ≤ 1000 ký tự, cắt khoảng trắng, rỗng thì null |
| Created/LastModified... | | từ BaseAuditableEntity |

Đã kiểm trong code: sửa bộ (`UpdateQuestionSetCommand`) cập nhật câu tại chỗ theo `QuestionId` (giữ Id, interceptor tăng Version), câu bị bỏ khỏi bộ thì `IsDeleted = true`; nên đánh giá không mất khi sửa bộ. Mọi màn hình (Học, Thi thử, Ôn tập, chi tiết) nhận câu qua `QuestionResponseDto` đã có `Id` và `Version`; trong Ôn tập, câu trắc nghiệm dựng từ flashcard vẫn mang Id của thẻ.

"Chưa xử lý" = `QuestionVersion = Question.Version` và câu chưa bị xoá (`IsDeleted = false`). Lý do lưu dạng chữ để đọc bằng SQL dễ.

Câu AI cần (ghi vào vault khi xong):

```sql
select q."Id", qs."Name", q."QuestionText", f."Reasons", f."Note", q."DataJson"
from "QuestionFeedbacks" f join "Questions" q on q."Id" = f."QuestionId" join "QuestionSets" qs on qs."Id" = q."QuestionSetId"
where not f."IsPositive" and f."QuestionVersion" = q."Version" and not q."IsDeleted";
```

## API (minimal API, nhóm mới `QuestionFeedback`, cần đăng nhập)

- `PUT /api/QuestionFeedback/{questionId}` body `{ isPositive, reasons?, note? }` → upsert đánh giá của mình, trả đánh giá đã lưu. Điều kiện: câu tồn tại, chưa xoá, thuộc một bộ (`QuestionSetId != null`) và mình `CanUserViewQuestionSet`. Không thì lỗi như các API khác (mã lỗi mới, ví dụ `QUESTION_FEEDBACK_NOT_ALLOWED`). Validator: lý do thuộc danh sách, không có lý do khi 👍, note ≤ 1000.
- `DELETE /api/QuestionFeedback/{questionId}` → bỏ đánh giá của mình (không có thì vẫn OK).
- `GET /api/QuestionFeedback/Mine?questionIds=...` (tối đa 500 id) → đánh giá của mình cho các câu đó, kèm `isOutdated` (version cũ hơn câu hiện tại). Dùng cho Ôn tập (phiên trộn nhiều bộ), Học, Thi thử.
- `GET /api/QuestionFeedback/QuestionSet/{questionSetId}/Summary` → chỉ người có quyền sửa bộ: mỗi câu có 👎/👍 chưa xử lý: `{ questionId, openDown, openUp }`. Người không có quyền sửa: 403/lỗi quyền.

## Frontend

- Component dùng chung (ví dụ `shared/components/Questions/QuestionFeedback.vue`): props `questionId`, `questionVersion`, `feedback` (của mình, có thể null); phát sự kiện khi lưu/bỏ để trang cập nhật. 👍/👎 dạng nút icon nhỏ; trạng thái đã chấm thì tô màu. 👎 mở popover của ant (`a-popover`) với lý do dạng tag chọn được + `a-textarea` + nút Lưu / Bỏ đánh giá. Đánh giá `isOutdated` hiện như chưa chấm (tooltip: đã chấm bản trước).
- Một composable/service gọi API, nạp `Mine` theo lô cho các câu đang hiển thị.
- Gắn vào: Ôn tập (sau khi lật/hiện đáp án), Học (sau khi trả lời, cạnh nút bình luận), Thi thử (phần xem kết quả/đáp án), chi tiết bộ (mỗi câu trong danh sách + huy hiệu số 👎 + bộ lọc "Cần sửa" khi có quyền sửa).
- Chuỗi mới có key ở cả `en.json` và `vn.json`; màu qua biến CSS; dùng được trên di động (vùng bấm ≥ 32px, popover không tràn màn hình 390px).

## Kiểm tra

- Functional test (Backend, chạy trên Docker thanh-ubuntu): lưu 👍/👎 và đổi ý (upsert một dòng); lý do không hợp lệ / lý do kèm 👍 bị từ chối; người không xem được bộ bị từ chối; câu bản sao trong bài thi bị từ chối; sửa câu (version tăng) → `isOutdated` và không còn trong Summary; Summary chỉ cho người sửa được bộ; DELETE.
- Vitest cho component (bấm 👍 gọi lưu; 👎 mở khung; lưu lý do + ghi chú; trạng thái outdated). `npm run build` xanh.
- Chụp màn hình Ôn tập, Học, chi tiết bộ ở 1366px và 390px.
- Deploy backend + frontend. Không có mật khẩu tài khoản thật nên Claude không tự chấm trên production; người dùng thử một thẻ sau khi deploy.

## Để người làm tự quyết

Tên file/component/route cụ thể, icon, cách popover hiện trên di động, chỗ đặt nút chính xác trong từng màn hình, migration name, có gộp Summary vào API chi tiết bộ hay để riêng.
