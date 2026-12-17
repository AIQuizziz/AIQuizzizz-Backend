# Tab "Người học" trong chi tiết bộ câu hỏi — thiết kế

Ngày: 2026-12-17. Phạm vi: Backend + Frontend. Cỡ: thay đổi nhỏ.

## Mục đích
Chủ bộ (và người có quyền sửa) muốn xem ai đã học bộ câu hỏi mình chia sẻ và mỗi người đi được bao xa, ví dụ để theo dõi bạn bè được chia sẻ thư mục TOEIC. Không được lộ email người dùng.

## Mục tiêu / không làm
- Có: tab thứ 2 "Người học (N)" cạnh tab "Câu hỏi" ở trang chi tiết bộ; mỗi người: tên, tiến độ Học, tiến độ Ôn tập, hoạt động gần nhất.
- Không: điểm Kiểm tra (phương án C bị loại), xem chi tiết từng câu của người khác, phân trang server, thông báo.
- Phản mục tiêu: email (hoặc id người dùng) xuất hiện trong response hay giao diện; người học thường xem được tiến độ của người khác.

## Phương án
- A. Chỉ tiến độ Học: gọn nhưng người chỉ dùng Ôn tập trông như không học → loại.
- **B. Học + Ôn tập (người dùng chọn).**
- C. Thêm điểm Kiểm tra: bảng dày → loại.
Cách dựng: một endpoint backend gom số liệu (API cũ chỉ trả tiến độ của chính người gọi; bảng thống kê lưu sẵn là thừa).

## Backend
`GET /api/QuestionSet/{questionSetId}/Learners` → `QuestionSetLearnersDto { TotalQuestions, Learners: List<QuestionSetLearnerDto> }`.
- Quyền: `IQuestionSetService.CanUserEditQuestionSet(userId, setId)`; không đủ quyền → `ErrorCodeException(ErrorCodes.USER_NOT_HAVE_PERMISSION)`. Bộ không có/đã xoá → lỗi không tìm thấy như các query khác của bộ.
- Câu tính: các `Question` chưa xoá thuộc bộ. `TotalQuestions` = số câu đó.
- Người học: người dùng chưa xoá (`DomainUsers.IsDeleted = false`) có ≥1 dòng `UserQuestionSetHistories` hoặc `UserQuestionReviews` trên các câu đó. Gồm cả người gọi.
- Mỗi người (`QuestionSetLearnerDto`):
  - `DisplayName`: `FullName`; chứa "@" thì chỉ giữ phần trước "@" (cắt trên server); rỗng thì chuỗi rỗng (frontend hiện nhãn "người dùng").
  - `IsMe`: là người gọi.
  - `LearnCorrect`: số câu có history `IsCorrect = true`.
  - `ReviewStarted`: số dòng `UserQuestionReviews`.
  - `ReviewDue`: số dòng review có `Due <= now` (đồng hồ `TimeProvider` của app) mà chính người đó không tạm ngưng (`SuspendedAt`) và không đang hoãn (`BuriedUntil > now`), khớp bộ đếm Ôn tập của họ (quyết định khi làm).
  - `LastActivity`: max(`LastModified` hoặc `Created` của history, `LastReview` của review).
- Không trả email, không trả UserId.
- Sắp theo `LastActivity` giảm dần.

## Frontend
- `detail.vue` bộ câu hỏi: bọc phần danh sách câu hỏi hiện có bằng `a-tabs`: tab "Câu hỏi" (nội dung cũ, không đổi), tab "Người học (N)" chỉ khi `permission.canEdit`. Tải dữ liệu lần đầu khi mở tab.
- Desktop: bảng 4 cột — Người học (tên, "(bạn)" nếu IsMe) | Học (thanh tiến độ + `x/y`) | Ôn tập (`x/y thẻ · n đến hạn`) | Hoạt động (ngày giờ `DD/MM/YYYY HH:mm`; quyết định khi làm: dự án chưa nạp plugin relativeTime của dayjs). Điện thoại (<768px): mỗi người một thẻ xếp dọc.
- Trạng thái trống "Chưa có ai học bộ này"; trạng thái đang tải; lỗi do interceptor.
- Chuỗi mới có ở cả `en.json` và `vn.json`; màu chỉ qua biến CSS.

## Kiểm thử
- Functional test backend: tổng hợp số liệu (2 người, history đúng/sai, review đến hạn/chưa, tạm hoãn), cắt tên có "@", không đủ quyền bị chặn, người không hoạt động không có trong danh sách, câu đã xoá không tính.
- Vitest frontend cho component tab (hiển thị số liệu, trống).
- Chụp màn hình desktop + điện thoại, sáng + tối.

## Để người làm tự quyết
Tên lớp/khóa i18n, cách viết truy vấn EF (miễn đúng số liệu, không N+1 theo người).
