# Bộ câu hỏi tự luận (Essay) + chuyển ảnh sang WebP

Ngày: 2026-12-09. Phạm vi: AIQuizzizz-Backend, AIQuizzizz-Frontend, AIQuizzizz-MediaAI.

## 1. Mục đích

Thêm loại **bộ câu hỏi tự luận**: người dùng tạo bộ gồm các câu hỏi mở (kiểu câu hỏi phỏng vấn). Mỗi tài khoản viết **một** câu trả lời cho mỗi câu hỏi. Mọi người xem được bộ thì đọc được câu trả lời của người khác dưới dạng **ẩn danh**, kể cả khi mình chưa trả lời: đây là kho tham khảo, không phải bài thi.

Câu hỏi và câu trả lời nhập được văn bản thường, Markdown hoặc rich text, có chèn ảnh.

Đi kèm: ảnh upload chuyển từ JPEG sang **WebP** (nhẹ hơn, giữ nền trong suốt, chữ trong ảnh chụp màn hình sắc hơn). Áp dụng cho mọi ảnh của hệ thống, không chỉ bộ tự luận.

Người dùng chưa nêu lý do/đối tượng cụ thể ngoài mô tả trên.

## 2. Mục tiêu / không làm / không được xảy ra

**Mục tiêu**
- Tạo, sửa, xoá bộ tự luận và câu hỏi tự luận theo cách đơn giản.
- Mỗi tài khoản một câu trả lời cho mỗi câu hỏi; sửa và xoá được bài của mình; xoá rồi thì trả lời lại được.
- Đọc câu trả lời của người khác, ẩn danh.
- Ảnh trong câu hỏi và câu trả lời; ảnh mới lưu WebP.

**Không làm (đợt này)**
- Trộn câu tự luận với câu trắc nghiệm trong cùng một bộ.
- Đưa bộ tự luận vào lớp, thư mục, bài test, chế độ học, luyện thi, AI sinh câu, nhập/xuất JSON, xuất PDF, Extension.
- Đánh giá sao, bình luận, chấm điểm, vote câu trả lời, báo cáo bài xấu.
- Theo dõi câu trả lời được viết cho phiên bản cũ của câu hỏi.

**Không được xảy ra**
- Lộ danh tính người trả lời qua bất kỳ API nào (kể cả qua `CreatedBy`/`LastModifiedBy`).
- Mất câu trả lời vì thao tác của tính năng học cũ (nút "Làm lại", lưu lịch sử học).
- Bộ hoặc câu tự luận lọt vào các luồng trắc nghiệm cũ (tìm kiếm bộ trắc nghiệm, tạo đề, học, AI...) gây lỗi hoặc tính điểm sai.
- Ảnh cũ bị hỏng link sau khi chuyển sang WebP.

## 3. Các cách đã cân nhắc

| Cách | Câu hỏi | Câu trả lời | Đánh đổi |
|---|---|---|---|
| A | Bảng riêng | Bảng riêng | Gọn nhất, không đụng tính năng cũ; mất sẵn có chia sẻ/quyền |
| B | Bảng `Question` | Bảng riêng | Dùng lại chia sẻ/quyền; phải chặn câu tự luận ở nhiều luồng |
| **C (đã chọn)** | Bảng `Question` + `QuestionSet` | Bảng `UserQuestionSetHistory` | Không thêm bảng; phải chặn các thao tác học làm mất bài |

**Người dùng chọn C**: dùng chung bảng, giao diện tách riêng. Để giảm rủi ro của C, việc tách được làm **ở mức bộ** (cột `Kind`) thay vì kiểm tra từng câu, và các lệnh học cũ từ chối bộ tự luận.

## 4. Mô hình dữ liệu

### 4.1 `QuestionSet`
- Thêm `Kind` (enum `QuestionSetKind { Quiz = 0, Essay = 1 }`), lưu dạng chuỗi như các enum khác, mặc định `Quiz`. Mọi bộ cũ là `Quiz`.
- `Kind` đặt lúc tạo, **không đổi được** sau đó.
- Bộ `Essay` chỉ chứa câu `QuestionType.Essay`; bộ `Quiz` không chứa câu `Essay` (kiểm tra ở mọi lệnh tạo/sửa/nhập câu hỏi).

### 4.2 `Question`
- Thêm `Essay` vào **cuối** enum `QuestionType` (không đổi thứ tự giá trị cũ).
- Câu `Essay` dùng: `QuestionText`, `TextFormat` (PlainText / Markdown / Html), `Order`, `IsDeleted`, `Version`/`ContentHash` (cơ chế có sẵn, tự cập nhật). Bỏ trống: `Score` = 0, `DataJson` = null, `ExplainText` = null, `MediaId` = null (ảnh nằm trong nội dung, xem mục 6).
- `QuestionContent.Hash` phải xử lý được loại `Essay`.

### 4.3 `UserQuestionSetHistory`
- Thêm `AnswerText` (`text`, cho phép null) và `AnswerFormat` (`TextFormat?`, lưu chuỗi, null với dòng trắc nghiệm).
- Dòng tự luận: `IsCorrect = true` mang nghĩa "đã trả lời". Không đổi `IsCorrect` thành nullable.
- Khoá `(UserId, QuestionId)` có sẵn bảo đảm một bài/người/câu.
- `Created` = lúc trả lời; `LastModified` > `Created` (sai khác quá vài giây) = "đã sửa". Interceptor audit có sẵn tự gán.
- Migration EF Core mới (tự áp khi khởi động).

## 5. Quy tắc và quyền

| Thao tác | Ai được |
|---|---|
| Tạo bộ tự luận | Mọi tài khoản đã đăng nhập |
| Sửa/xoá bộ, thêm/sửa/xoá câu hỏi | Như bộ trắc nghiệm: chủ bộ và người được chia sẻ quyền sửa (`CanUserEditQuestionSet`), xoá bộ theo `CanUserDeleteQuestionSet` |
| Public/Private, chia sẻ | Dùng lại `VisibilityMode` + `QuestionSetUser` như bộ trắc nghiệm |
| Xem bộ, câu hỏi và **mọi câu trả lời** | Ai xem được bộ (`CanUserViewQuestionSet`). Bộ Public: cả khách chưa đăng nhập xem được (giống bộ trắc nghiệm public, nếu hiện tại cho phép) |
| Trả lời | Người đã đăng nhập, xem được bộ, chưa có bài cho câu đó |
| Sửa/xoá câu trả lời | **Chỉ chính người viết**. Chủ bộ không sửa/xoá được bài người khác |

- Trả lời khi đã có bài → lỗi "đã trả lời" (mã lỗi mới trong `ErrorCodes`). Hai request đồng thời: bắt lỗi trùng khoá của PostgreSQL và trả cùng mã lỗi.
- Xoá câu trả lời = xoá hẳn dòng history (người đó trả lời lại được).
- Xoá câu hỏi/bộ: xoá mềm như hiện nay; câu trả lời của câu đã xoá không hiện nữa (không cần xoá dòng).
- `UpdateQuestionSetHistory` (`POST {id}/LearnHistory`) và `ResetQuestionSetHistory` (`DELETE {id}/LearnHistory`) **từ chối** bộ `Essay`.
- **Ẩn danh**: DTO câu trả lời chỉ gồm một `key` không suy ra người (xem mục 9), nội dung, định dạng, `createdAt`, `editedAt?`, `isMine`. Không trả `UserId`, tên, avatar, `CreatedBy`, `LastModifiedBy`.
- Sắp xếp câu trả lời: mới nhất trước, bài của mình ghim đầu. Phân trang 20 bài.
- Giới hạn độ dài: nội dung câu hỏi và câu trả lời tối đa 20.000 ký tự (đếm cả markup).

## 6. Ảnh trong nội dung

- Câu hỏi và câu trả lời chèn **nhiều** ảnh, nằm ngay trong nội dung, tham chiếu bằng `media:<guid>`:
  - Markdown: `![](media:<guid>)`
  - Html (TipTap): `<img src="media:<guid>">`
  - PlainText: một dòng riêng đúng dạng `![](media:<guid>)`; khi hiển thị, dòng đó thành ảnh, phần còn lại hiện như văn bản thường.
- **Lưu**: Backend tìm mọi `media:<guid>` trong nội dung và kiểm tra từng ảnh: chưa xoá, chưa vi phạm, và (là của người đang lưu **hoặc** đã có sẵn trong phiên bản trước của chính nội dung này). Ảnh không hợp lệ → lỗi, không lưu.
- **Đọc**: Backend thay mọi `media:<guid>` hợp lệ bằng presigned URL (TTL ảnh hiện tại 15 phút) trước khi trả về. Ảnh đã xoá/vi phạm → thay bằng chuỗi rỗng (ảnh biến mất). Frontend không tự ký URL.
- **Quyền upload**: giữ nguyên theo gói (`CanUploadImage`: AIQ Plus, AIQ Pro). Không có gói thì ẩn nút chèn ảnh; vẫn trả lời bằng chữ được.
- **Kiểm duyệt**: ảnh vi phạm trong nội dung tự luận **không** làm xoá câu hỏi hay câu trả lời. `HandleViolationAsync` bổ sung: tìm câu `Essay` (`QuestionText`) và dòng history (`AnswerText`) chứa `media:<guid>`, gỡ tham chiếu đó khỏi nội dung (bỏ cả cú pháp ảnh bao quanh), vẫn ghi vi phạm cho chủ ảnh và thông báo như cũ. Khi gỡ khỏi `QuestionText`, `Version` câu hỏi tăng theo cơ chế có sẵn (chấp nhận).

## 7. Chuyển ảnh sang WebP

- **MediaAI** (`app/image_proc.py`, `app/main.py`): ảnh lưu WebP thay JPEG. Giữ khung tối đa 1920×1080, bỏ metadata, xoay theo EXIF. **Giữ kênh trong suốt** (không trải nền trắng nữa). Chất lượng mặc định 80, cấu hình qua biến `WEBP_QUALITY` (thay `JPEG_QUALITY`). Key `img/<id>.webp`, content-type `image/webp`. GIF động vẫn chỉ lấy khung đầu.
- Ảnh đưa vào model kiểm duyệt vẫn decode như hiện tại; chỉ đổi định dạng lưu.
- Thumbnail video giữ JPEG `vid/<id>.jpg` (không đổi).
- **Backend**: `MediaKeys.MainKey` trả `img/{id}.webp` cho ảnh. Avatar dùng chung hàm nên tự đổi theo.
- **Ảnh cũ** (`img/<id>.jpg`), chia hai bước để không lúc nào link ảnh chết:
  1. **Chuyển đổi (không xoá gì):** MediaAI thêm endpoint nội bộ chuyển một ảnh: đọc `img/<id>.jpg` trên MinIO, ghi `img/<id>.webp`, trả về size/width/height. Backend có một job chạy nền lúc khởi động (bật bằng cấu hình), duyệt các `Media` loại ảnh có `ObjectKey` đuôi `.jpg`, gọi endpoint đó qua `IMediaAiClient` có sẵn, rồi cập nhật `ObjectKey`/`ContentType`/`Size`. Chạy lại được nhiều lần (bỏ qua ảnh đã chuyển). MediaAI không cần kết nối database hay thêm thư viện mới.
  2. **Dọn JPEG:** chỉ sau khi Backend mới (dùng key `.webp`) đã chạy và mọi ảnh đã chuyển xong, một lệnh riêng (endpoint nội bộ của MediaAI, gọi tay) xoá các `img/<id>.jpg` đã có bản `.webp`.
- MediaAI mới và Backend mới lên **cùng một lần** `deploy.sh` (một lệnh `up`), nên khoảng hở "MediaAI lưu `.webp` mà Backend cũ còn trỏ `.jpg`" chỉ vài giây. Ảnh cũ trong khoảng đó vẫn còn `.jpg` nên không chết.
- Lý do chuyển hết ảnh cũ thay vì lưu định dạng theo từng ảnh: `Question` chỉ lưu `MediaType` để dựng URL mà không cần join `Media`; một quy tắc key duy nhất giữ nguyên được điều đó. Ảnh cũ bị nén lại lần hai (JPEG → WebP), mất mát chất lượng nhỏ, chấp nhận được.

## 8. Chặn bộ tự luận khỏi các luồng trắc nghiệm

Lọc `Kind == Quiz` (hoặc từ chối bộ `Essay`) ở các truy vấn/lệnh liệt kê hoặc dùng bộ câu hỏi, gồm ít nhất:
- Tìm kiếm: `SearchPublicQuestionSetQuery`, `SearchOwnAndSharedQuestionSetQuery`, `SearchRecentQuestionSetQuery`, `Classes/SearchQuestionSetQuery`.
- Thêm vào lớp/thư mục: `AddQuestionSetToClassCommand`, `AddQuestionSetToFolderCommand`.
- Học và luyện: `GetQuestionSetLearnQuestionsQuery`, `UpdateQuestionSetHistory`, `ResetQuestionSetHistoryCommand`, luyện thi.
- Đề thi: `CreateTestCommand`, `UpdateTestCommand`, `ImportFileTestCommand`, `GetTestFromQuestionSetQuery`, `TestQuestionFactory`/`TestQuestionRules`.
- AI và Extension: `GenerateQuestionWithAiCommand`, `CaptureFlashcardCommand` và các query Extension liên quan.
- Nhập/xuất: `QuestionJson*`, `GetQuestionSetQuestionsForCopyQuery`, xuất PDF.
- Đánh giá: `CreateRatingCommand`, `GetRatingQuery`.

Danh sách lấy từ chỗ dùng `QuestionSets` trong `src/Application`; người làm rà lại toàn bộ (`grep QuestionSets`) và quyết từng chỗ. Frontend tương ứng: trang thư viện, tìm kiếm, chi tiết bộ trắc nghiệm không hiện bộ `Essay`.

## 9. API mới (Backend)

Nhóm endpoint riêng `EssaySets` (không trộn vào `QuestionSetEndpoints`), dùng MediatR như phần còn lại:

- `GET EssaySets/Public`, `GET EssaySets/SharedOrOwned`: danh sách bộ tự luận (tìm theo tên, phân trang), kèm số câu hỏi và số câu mình đã trả lời.
- `POST EssaySets`, `PUT EssaySets/{id}`, `DELETE EssaySets/{id}`: tạo/sửa (tên, mô tả, Public/Private)/xoá bộ. Chia sẻ dùng lại API sharing có sẵn nếu nó không phụ thuộc loại bộ; nếu phụ thuộc thì mở cho cả `Essay`.
- `GET EssaySets/{id}`: chi tiết bộ + danh sách câu hỏi (nội dung đã thay URL ảnh), mỗi câu kèm số câu trả lời và mình đã trả lời chưa.
- `POST EssaySets/{id}/Questions`, `PUT EssaySets/{id}/Questions/{questionId}`, `DELETE ...`, `PUT EssaySets/{id}/Questions/Order`: CRUD từng câu (không lưu cả bộ một lần như trắc nghiệm).
- `GET EssaySets/{id}/Questions/{questionId}/Answers?page=`: câu trả lời ẩn danh.
- `POST`, `PUT`, `DELETE EssaySets/{id}/Questions/{questionId}/Answers/Mine`: tạo/sửa/xoá bài của mình (dùng `Mine` thay vì id → không cần lộ id dòng).
- DTO câu trả lời: `{ key, content, format, createdAt, editedAt, isMine }`. `key` là chuỗi ngẫu nhiên ổn định chỉ để làm key hiển thị phía client: băm `UserId:QuestionId` với một secret phía server (HMAC), không suy ngược được.
- `QuestionSetCount`/`QuestionCount` cập nhật như bộ trắc nghiệm.

## 10. Frontend

- Khu riêng, route mới dưới `/user/essay-set` (danh sách bộ: của tôi + public), `/user/essay-set/create`, `/user/essay-set/:id` (chi tiết), `/user/essay-set/:id/update`, `/user/essay-set/:id/question/:questionId` (đề + ô trả lời/bài của mình + danh sách câu trả lời ẩn danh).
- Lối vào: mục "Bộ tự luận" trên menu điều hướng người dùng (cạnh Thư viện).
- Editor: dùng lại editor hiện có (TipTap cho rich text, chế độ Markdown như editor câu hỏi), thêm chế độ **Văn bản thường** và nút **chèn ảnh**. Rich text chèn ảnh bằng gói `@tiptap/extension-image` bản 2.x khớp TipTap 2.23 (người dùng đã đồng ý cài) (upload qua `POST Media/Upload`, chèn `media:<id>` vào nội dung, xem trước bằng URL trả về từ upload).
- Hiển thị qua `RichContentService` (đã sanitize). Bổ sung: hỗ trợ dòng ảnh trong PlainText; cho phép `img` với URL MinIO trong DOMPurify nếu đang bị chặn.
- Ảnh hết hạn (TTL 15 phút) khi để trang lâu: tải lại dữ liệu khi người dùng quay lại tab hoặc khi ảnh lỗi tải (cách cụ thể do người làm chọn).
- Chuỗi hiển thị mới có key ở cả `src/locales/en.json` và `src/locales/vn.json`. Màu dùng biến CSS. Theo `docs/UI-DESIGN-LANGUAGE.md`, `docs/THEME-AND-RESPONSIVE.md`.

## 11. Kiểm thử

- Backend: test cho một bài/người/câu (kể cả hai request đồng thời), sửa/xoá chỉ của mình, ẩn danh (response không chứa `UserId`/tên), `LearnHistory` từ chối bộ `Essay`, bộ `Essay` không hiện trong các truy vấn trắc nghiệm, kiểm tra ảnh trong nội dung (ảnh của người khác bị từ chối), gỡ ảnh vi phạm khỏi nội dung.
- MediaAI: test ảnh ra WebP, giữ trong suốt, script chuyển đổi chạy lại không lỗi.
- Frontend: unit test cho phần render PlainText có ảnh và thay `media:` trong editor.
- Ghi `CHANGELOG.md` mục `[Unreleased]` ở Backend, Frontend, MediaAI.

## 12. Để người làm quyết

- Bố cục và thiết kế các trang trong khu tự luận.
- Cách làm mới URL ảnh hết hạn.
- Cách tách lớp code (service dùng chung giữa câu hỏi tự luận và trắc nghiệm hay viết riêng).
- Thứ tự commit/nhánh trong từng repo (mỗi repo một nhánh `feat/*`, merge `--no-ff`).

## 13. Các quyết định do Claude đề xuất (người dùng đã đồng ý chung bằng "ok")

- Tách ở mức bộ bằng `Kind`; bộ tự luận không vào lớp, thư mục, đề thi, học, AI, JSON, PDF, Extension, đánh giá.
- `IsCorrect = true` cho dòng tự luận.
- Chủ bộ không sửa/xoá bài người khác.
- Ảnh tham chiếu `media:<guid>` trong nội dung; Backend thay URL lúc đọc.
- Quyền upload ảnh giữ theo gói.
- Ảnh vi phạm chỉ bị gỡ khỏi nội dung, không xoá câu hỏi/câu trả lời.
- Chuyển toàn bộ ảnh cũ sang WebP: MediaAI chỉ chuyển file, Backend cập nhật database; xoá JPEG ở bước riêng sau khi deploy.
- Không hiện "đã sửa" khi nội dung đổi do hệ thống gỡ ảnh vi phạm (chỉ tính lần sửa của chính người viết).
- Giới hạn 20.000 ký tự, phân trang 20, mới nhất trước.
