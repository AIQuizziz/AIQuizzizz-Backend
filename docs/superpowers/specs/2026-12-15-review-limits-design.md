# Hạn mức ôn tập theo bộ / thư mục — thiết kế

Ngày: 2026-12-15. Phạm vi: Backend + Frontend. Đây là mục 1 trong nhóm "ôn tập giống Anki hơn"; thống kê, suspend/bury/leech và chỉnh FSRS là các thiết kế riêng, làm sau.

## Vì sao
Người dùng học số lượng thẻ lớn: `TOEIC › Oxford 3000-5000` (5.316 thẻ) và `TOEIC › ETS › ETS 2024 › Vocab` (1.600 thẻ). Hiện chỉ có một hạn mức chung mỗi tài khoản (`UserReviewSetting`: mặc định 20 thẻ mới, 200 lượt ôn mỗi ngày), nên không thể chia nhịp kiểu "ETS 30 thẻ mới/ngày, Oxford 10". Anki cho đặt hạn mức theo từng deck; người dùng chọn cách Anki (phương án A).

## Mục tiêu
- Người dùng đặt được hạn mức **thẻ mới/ngày** và **lượt ôn/ngày** cho từng bộ hoặc thư mục, chỉ có hiệu lực với chính họ.
- Phiên ôn và các số "mới / đến hạn" ở Thư viện tôn trọng các hạn mức đó, và hai bên luôn khớp nhau.

## Không làm
- Không làm preset dùng chung kiểu "options group" của Anki; mỗi bộ/thư mục một dòng riêng.
- Không đổi bộ lập lịch FSRS, bước học, ngày ôn 4 giờ sáng.
- Không giới hạn câu đang học/học lại (Learning/Relearning). Hiện tại chúng cũng không bị tính vào hạn mức, giữ nguyên.

## Điều không được xảy ra
- Số hiển thị trên ô bộ/thư mục khác số thẻ phiên ôn thực sự đưa ra.
- Hạn mức của người này ảnh hưởng tới người được chia sẻ cùng thư mục/bộ.
- Phiên ôn chậm rõ rệt với thư mục lớn (Oxford: 12 bộ, 5.316 thẻ).

## Cách làm đã chọn và các cách đã loại
- **Chọn:** bảng hạn mức riêng của từng người (`ReviewLimit`), cộng một hàm phân bổ thuần (không chạm DB) dùng chung cho phiên ôn và bộ đếm.
- *Loại:* ghi hạn mức thẳng lên `Folder`/`QuestionSet`. Thư mục và bộ có thể được chia sẻ, còn hạn mức là chuyện cá nhân.
- *Loại:* tính toàn bộ bằng SQL. Phải đi theo cây thư mục, một bộ có thể nằm ở nhiều thư mục, nên SQL rất rối. Làm trong bộ nhớ trên số đếm theo bộ thì dễ test hơn.

## Quy tắc (người dùng đã duyệt)
1. **Bấm ôn thư mục X:** áp dụng hạn mức của X và của mọi thư mục/bộ bên trong cây con của X. Thư mục **phía trên** X không bị tính, giống Anki khi bấm deck con. Hạn mức chung của tài khoản luôn là trần cuối cùng.
2. **Bấm ôn một bộ S:** áp dụng hạn mức của S và hạn mức chung.
3. **"Ôn tất cả đến hạn" (`scope=Due`, vốn không lấy thẻ mới):** áp dụng hạn mức chung và hạn mức lượt ôn riêng của từng bộ, **không** áp hạn mức thư mục (một bộ có thể nằm ở nhiều thư mục nên không biết lấy thư mục nào).
4. Nút không đặt hạn mức (giá trị null) thì không giới hạn riêng ở nút đó.

## Mức dùng trong ngày
- "Đã dùng hôm nay" của một nút = số `ReviewLog` trong khung ngày ôn (`ReviewDay.Window`) của các câu thuộc **các bộ trong cây con của nút đó**:
  - `StateBefore = New` tính vào thẻ mới;
  - `StateBefore = Review` tính vào lượt ôn.
  - Đây là cùng cách đếm với hạn mức chung trong `ReviewService.GetDayStateAsync`, chỉ thêm việc lọc theo bộ.
- Với thư mục, bộ trùng trong cây con chỉ tính một lần. Câu thuộc về bộ qua `Question.QuestionSetId`.
- Còn lại của nút = `max(0, hạn mức − đã dùng)`. Lượt chấm trong phiên khác (ví dụ ôn bộ S trực tiếp) vẫn trừ vào thư mục chứa S, giống Anki.

## Thuật toán phân bổ (hàm thuần)
Đầu vào:
- Cây phạm vi: nút gốc (X hoặc S), các thư mục con và các bộ.
  - Đi từ X theo `FolderClosure`/`ParentId`, chỉ thư mục chưa xoá.
  - Mỗi bộ gắn vào **một** đường duy nhất: đường đầu tiên theo thứ tự `FolderReviewScope.SetIdsBySubtreeAsync` (Depth, ngày thêm, id).
- Phần còn lại của mỗi nút có hạn mức, và phần còn lại chung.
- Danh sách thẻ ứng viên theo đúng thứ tự phiên hiện tại:
  - câu ôn đến hạn: quá hạn lâu nhất trước;
  - câu mới: theo thứ tự bộ rồi `Order`.
  - Mỗi thẻ mang `SetId`.

Cách chạy: duyệt ứng viên theo thứ tự. Nhận một thẻ nếu mọi nút trên đường từ gốc tới bộ của nó (kể cả bộ) và phần chung đều còn > 0, rồi trừ 1 ở tất cả các nút đó. Thẻ mới và lượt ôn dùng hai bộ đếm riêng. Phiên vẫn cắt ở `MaxCards` (50).

**Bộ đếm Thư viện** (`POST Counts`): dùng cùng mô hình nhưng trên số đếm thay vì từng thẻ.
- Số của một bộ = `min(số có sẵn, còn lại của bộ, còn lại chung)`.
- Số của một thư mục = `min(còn lại của thư mục, tổng số của các con)`, đệ quy. Bộ trùng chỉ tính ở đường đầu tiên. Kết quả cắt theo còn lại chung.
- Số câu đang học cộng thêm, không cắt (như `DueTally.Capped` hiện tại).
- Với dữ liệu không có thẻ trùng giữa các bộ, kết quả đếm phải bằng số thẻ phiên `Folder`/`Set` đưa ra khi không vướng `MaxCards`. Test phải khẳng định điều này.

## Dữ liệu
- Bảng mới `ReviewLimits` gồm:
  - `Id`, `UserId`;
  - `FolderId?`, `QuestionSetId?`: đúng một trong hai khác null (check constraint);
  - `NewCardsPerDay int?`, `MaxReviewsPerDay int?`: null = không giới hạn riêng, cho phép 0; trần 9999 giống validator của settings chung nếu có, nếu không thì dùng 9999.
- Unique `(UserId, FolderId)` và `(UserId, QuestionSetId)`.
- FK tới Folder/QuestionSet cascade.
- Không có dòng = không giới hạn riêng. Đặt cả hai giá trị về null thì xoá dòng.

## API (`/api/Review`)
- `GET Limits?folderId=|questionSetId=`: hạn mức của mình cho một nút (null nếu chưa đặt).
- `PUT Limits` `{ folderId?, questionSetId?, newCardsPerDay?, maxReviewsPerDay? }`: đặt hoặc xoá.
  - Phải xem được nút: thư mục cần quyền hiệu lực (`FolderTree.GetEffectiveShareModesAsync`), bộ cần `CanUserViewQuestionSet`.
  - Được đặt cả trên thư mục/bộ được chia sẻ, vì hạn mức chỉ của mình.
- Lỗi dùng mã có sẵn kiểu `COMMON_INVALID_MODEL` / not-found theo quy ước hiện có. Mã lỗi mới (nếu cần) thêm vào ErrorCodes và i18n FE.
- `GET Session`, `POST Counts` và `GET Due` (ô "Ôn tất cả" ở trang chủ, `GetReviewDueSummaryQuery`) đổi hành vi theo quy tắc trên. `GET Due` áp hạn mức lượt ôn riêng của từng bộ (quy tắc 3) cho cả tổng lẫn `SetCount`, để khớp phiên `scope=Due` *(quyết định của Claude)*.
- `PUT Limits` cho bộ không phải Quiz (bộ Essay) thì trả lỗi như phiên ôn (`QuestionSetKindGuard.EnsureQuiz`), và FE ẩn mục menu với bộ đó *(quyết định của Claude)*. DTO giữ nguyên hình dạng; `NewRemaining`/`ReviewRemaining` của phiên trả phần còn lại **hiệu lực** của gốc phiên, tức min(gốc, chung).

## Frontend
- Ở menu thư mục (trang `folder/detail.vue` và tile thư mục) và menu bộ, thêm mục **"Hạn mức ôn tập"**. Mục này mở modal gồm:
  - 2 ô số "Thẻ mới mỗi ngày" và "Lượt ôn mỗi ngày", để trống = không giới hạn riêng;
  - dòng nhắc "Hạn mức chung của tài khoản: X / Y (Cài đặt ôn tập)".
- Lưu xong thì làm mới số đếm (`ReviewCountService`).
- Chuỗi mới có ở cả `en.json` và `vn.json`. Màu chỉ dùng biến CSS.

## Hiệu năng
- Đếm "đã dùng hôm nay" theo bộ: một truy vấn gom nhóm `ReviewLog` join `Question` trong khung ngày, chỉ cho người dùng hiện tại. Log mỗi ngày nhỏ (vài trăm dòng).
- Ứng viên câu ôn cho phiên: hiện lấy `Take(reviewTake)`. Khi có hạn mức theo nút, phải lấy nhiều hơn (mọi câu đến hạn trong phạm vi, chỉ `QuestionId`, `SetId`, `Due`) rồi lọc trong bộ nhớ.
  - Lấy theo **trần từng bộ**: mỗi bộ tối đa `MaxCards` (50) câu đến hạn, quá hạn lâu nhất trước, rồi gộp và sắp lại theo `Due` *(quyết định của Claude)*.
  - Phiên chỉ nhận tối đa 50 thẻ, nên 50 câu cũ nhất của mỗi bộ là đủ để ra đúng kết quả như khi lấy tất cả. Không có trần chung, nên Counts luôn khớp phiên kể cả khi đến hạn hàng nghìn câu.
- Thẻ mới tương tự: lấy ứng viên theo thứ tự bộ, mỗi bộ tối đa `min(còn lại của bộ, MaxCards)` thẻ, rồi phân bổ.

## Test
- Unit test cho hàm phân bổ:
  - cây lồng 3 cấp;
  - hạn mức ở cha nhỏ hơn tổng con;
  - hạn mức 0;
  - bộ trùng ở hai thư mục;
  - thư mục phía trên gốc bị bỏ qua;
  - phần chung chặn cuối cùng;
  - Due scope bỏ qua hạn mức thư mục.
- Functional test:
  - PUT/GET Limits, gồm quyền và việc xoá dòng khi cả hai giá trị null;
  - phiên Folder tôn trọng hạn mức con;
  - Counts khớp số thẻ phiên;
  - log hôm nay của bộ S trừ vào thư mục chứa S;
  - người được chia sẻ không bị ảnh hưởng bởi hạn mức của chủ.
- FE: Vitest cho modal (lưu, xoá, giá trị trống).

## Để lại cho người làm
- Tên file/handler, cấu trúc lớp phân bổ, cách nối vào `GetReviewSessionQuery` và `ReviewCountQueries`.
- Vị trí chính xác của mục menu trên các trang FE, theo kiểu menu đang có.
