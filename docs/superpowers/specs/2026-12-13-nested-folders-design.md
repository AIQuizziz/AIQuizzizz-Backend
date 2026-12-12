# Thư mục lồng nhiều cấp — thiết kế

Ngày: 2026-12-13. Phạm vi: Backend + Frontend.

## Mục đích

Người dùng muốn hệ thống **đơn giản, tránh phức tạp**; khi có lựa chọn ngang nhau, chọn cách ít khái niệm mới hơn.

Người dùng muốn thư mục chứa được thư mục con, lồng nhiều cấp như bộ thẻ của Anki (`Tiếng Anh › IELTS › Writing`), và chia sẻ theo kiểu Google Drive: **chia sẻ thư mục cha thì mọi thư mục con được chia sẻ theo** (người dùng chốt). Trước đó (2026-12-11) họ để việc này lại và giữ một cấp; nay làm tiếp.

## Mục tiêu

- Thư mục có thư mục cha (hoặc nằm ở gốc). Tối đa **100 cấp** (người dùng chốt, theo giới hạn của Google Drive). Thư mục gốc là cấp 1.
- Quyền kế thừa: quyền hiệu lực của một người trên thư mục F = quyền **cao nhất** họ được cấp trực tiếp ở F hoặc ở bất kỳ thư mục tổ tiên nào của F. Thứ tự: Owner > Editable > ViewOnly.
- Mọi chỗ đang dùng "là thành viên thư mục" (xem bộ, xem ảnh/video, ôn tập, đếm câu đến hạn) chuyển sang quyền kế thừa.
- "Ôn cả thư mục" và số câu mới/đến hạn của một thư mục tính **cả cây con**.
- Giao diện: đường dẫn, mục thư mục con, tạo thư mục con, chuyển thư mục, hộp chia sẻ hiện quyền kế thừa.

## Không làm

- Khôi phục thư mục đã xoá.
- Kéo thả để chuyển thư mục.
- Chuyển thư mục sang cây của người khác.
- Đổi luật "một bộ nằm được ở nhiều thư mục": giữ như hiện tại. Người dùng chốt ưu tiên đơn giản, tránh phức tạp (một-thư-mục sẽ cần chuyển dữ liệu và khái niệm lối tắt vì thư mục chứa cả bộ của người khác).
- Dòng "Nằm trong: ..." ở trang bộ câu hỏi (bỏ để giữ đơn giản).
- Hạ quyền ở thư mục con xuống thấp hơn quyền kế thừa từ cha (không hỗ trợ, giống Drive).

## Phản mục tiêu (coi là hỏng dù chạy được)

- Một người mất quyền xem thứ họ đang xem được hôm nay (thư mục một cấp phải hoạt động y như cũ sau migration).
- Người chỉ có quyền ở thư mục con nhìn thấy tên/nội dung thư mục cha.
- Tạo được vòng lặp trong cây, hoặc vượt 100 cấp.
- Kiểm quyền chậm đi rõ rệt khi cây sâu.

## Hiện trạng (đọc từ code ngày 2026-12-13)

- `Folder` (`Domain/Entities/QuestionEntities.cs`): `Id`, `Name`, `IsDeleted`; **không có query filter**, truy vấn tự lọc `!IsDeleted`. `FolderUser(UserId, FolderId, ShareMode, IsViewed)`, `FolderQuestionSet(FolderId, QuestionSetId)`.
- Người tạo thư mục có một dòng `FolderUser` với `ShareMode = Owner`. Chia sẻ chỉ cấp được `Editable`/`ViewOnly` (validator của `UpdateSharingInFolderCommand`).
- `FolderTestService` (`Application/FolderTest/Service/IFolderTestService.cs`): `CanDeleteOrEditFolderTest` = Owner trực tiếp hoặc Admin/Moderator (dùng cho xoá). `IsOwnerOrEditor` = Owner/Editable trực tiếp (dùng cho đổi tên, xem/sửa chia sẻ, thêm bộ).
- `UpdateSharingInFolderCommand` bảo vệ chủ bằng `folder.CreatedBy`.
- Tên thư mục không trùng (không phân biệt hoa thường) trong các thư mục mà người đó là Owner (`CreateFolderCommand`, `UpdateFolderCommand`, mã `FOLDER_ALREADY_EXISTS`).
- `GET /api/Folder` (`SearchFolderQuery`) liệt kê các thư mục người gọi có dòng `FolderUser`, lọc `Owner || IsViewed`. `GET /api/Folder/{id}/QuestionSets` yêu cầu dòng `FolderUser` trực tiếp và đặt `IsViewed = true`.
- Bốn chỗ kiểm "là thành viên thư mục chứa bộ":
  1. `Infrastructure/DomainServices/QuestionSetService.cs:93` (quyền xem bộ, `CanUserViewQuestionSet`).
  2. `Application/MediaFiles/QuestionMediaExtensions.cs:49` (quyền xem ảnh/video).
  3. `Application/Reviews/Services/ReviewService.cs:83` (quyền ôn).
  4. `Application/Reviews/Queries/GetReviewSessionQuery.cs:134-147` (phạm vi Folder) và `ReviewCountQueries.cs:136-180` (đếm theo thư mục): đều yêu cầu dòng `FolderUser` trực tiếp và chỉ lấy bộ nằm thẳng trong thư mục.
- `Application/Extension/ExtensionFolder.cs` tìm thư mục `Flashcards (Extension)` theo tên trong các thư mục người dùng là Owner.
- Frontend: `views/user/folder/index.vue` (danh sách), `views/user/folder/detail.vue` (chi tiết), `shared/modals/ChooseFolderModal.vue` (tạo/sửa đề: chọn thư mục rồi chọn bộ), `shared/modals/ShareToFolder.vue` (thêm bộ vào thư mục từ trang bộ), `api/ApiFolder.ts`.
- Production: chưa tới 5 thư mục, 1 lượt chia sẻ.

## Các cách đã cân nhắc

| Cách | Mô tả | Đánh đổi |
|---|---|---|
| A | Chỉ thêm `ParentId`, đi đệ quy khi cần | Ghi rẻ nhất; đọc chậm dần theo độ sâu, cần SQL đệ quy viết tay ở cả 4 chỗ kiểm quyền |
| **B (chọn)** | `ParentId` + bảng closure `(Tổ tiên, Con cháu, Độ sâu)` | Đọc lên/xuống đều là một lần tra chỉ mục, không phụ thuộc độ sâu; tạo/chuyển phải cập nhật bảng phụ |
| C | `ParentId` + chuỗi đường dẫn `/id/id/` | Tìm xuống nhanh, tìm lên phải so chuỗi; chuyển = UPDATE đầu chuỗi |
| ltree | Kiểu đường dẫn có chỉ mục của PostgreSQL | Nhanh gần bằng B nhưng phải bật extension |

Người dùng hỏi cách nào tối ưu nhất (không quan tâm kiến trúc); hệ thống đọc nhiều hơn ghi rất nhiều nên **B** là tối ưu. Google Drive cũng lưu kiểu A rồi dựa vào một lớp lưu sẵn (giống B) để đọc nhanh.

## Thiết kế

### Dữ liệu

- `Folder.ParentId: Guid?` — khoá ngoại tự tham chiếu, `OnDelete Restrict`, có chỉ mục.
- Bảng mới `FolderClosure(AncestorId, DescendantId, Depth)`, khoá chính `(AncestorId, DescendantId)`, chỉ mục thêm trên `DescendantId`. Mỗi thư mục có dòng của chính nó (`Depth = 0`) và một dòng cho mỗi tổ tiên (`Depth` = số cấp cách nhau). Khoá ngoại tới `Folder` cả hai cột.
- Migration: thêm cột và bảng; chèn dòng `(Id, Id, 0)` cho **mọi** thư mục đã có (kể cả đã xoá). Không đổi dữ liệu khác.
- Cấp của thư mục = 1 + số tổ tiên = 1 + `max(Depth)` trong các dòng có `DescendantId` là nó.

### Chủ của cây

- Chủ của thư mục gốc là chủ của cả cây, kể cả thư mục con do người có quyền Editable tạo.
- Dòng `FolderUser` Owner **chỉ tồn tại ở thư mục gốc**. Thư mục con không có dòng Owner; quyền Owner đến từ kế thừa. Khi chuyển một thư mục gốc vào trong thư mục khác thì xoá dòng Owner của nó; khi đưa một thư mục con ra gốc thì thêm dòng Owner cho chủ.
- Chỗ nào đang lấy chủ bằng `folder.CreatedBy` (ví dụ `UpdateSharingInFolderCommand`) đổi sang "chủ của cây" (dòng Owner ở thư mục gốc của cây).

### Quyền hiệu lực

Một hàm dùng chung (đặt trong `FolderTestService` hoặc một lớp mới cạnh nó) trả quyền hiệu lực của người gọi trên một thư mục: lấy các dòng `FolderUser` của người đó có `FolderId` thuộc tổ tiên-hoặc-chính-nó (qua `FolderClosure`), thư mục chưa xoá, lấy quyền cao nhất. Admin/Moderator vẫn được xoá như hiện nay.

| Hành động | Quyền hiệu lực cần |
|---|---|
| Xem thư mục, bộ bên trong, thư mục con; ôn tập | bất kỳ |
| Đổi tên, thêm/gỡ bộ, tạo thư mục con, xem/sửa chia sẻ | Owner hoặc Editable |
| Xoá | Owner (hoặc Admin/Moderator) |
| Chuyển | Owner của cây chứa thư mục **và** Owner của cây đích (tức cùng chủ) |

Bốn chỗ kiểm "thành viên thư mục chứa bộ" đổi thành: bộ nằm trong thư mục F chưa xoá, và người dùng có dòng `FolderUser` ở một tổ tiên-hoặc-chính F (nối `FolderQuestionSets` → `FolderClosure` theo `DescendantId` → `FolderUsers` theo `AncestorId`).

### Chia sẻ

- Chia sẻ riêng một thư mục con được. Người nhận thấy nó như một thư mục gốc, không thấy thư mục cha.
- Không cho cấp ở thư mục con quyền thấp hơn quyền người đó đã kế thừa: lưu được, nhưng quyền hiệu lực vẫn là quyền cao hơn; giao diện không cho chọn mức thấp hơn.
- `GET /api/Folder/{id}/Sharing` trả thêm các quyền kế thừa: mỗi dòng có `InheritedFromFolderId`/`InheritedFromFolderName` (null nếu cấp trực tiếp). Nếu một người vừa có quyền trực tiếp vừa kế thừa thì trả quyền cao hơn và nguồn của nó. `PATCH .../Sharing` chỉ sửa các dòng trực tiếp của thư mục đó.

### Danh sách và chi tiết

- `GET /api/Folder` không có tham số tên: trả các **thư mục gốc theo góc nhìn của người gọi** — thư mục người đó có quyền trực tiếp (Owner, hoặc được chia sẻ và `IsViewed`) mà không có tổ tiên nào người đó cũng có quyền.
- `GET /api/Folder?folderName=...`: tìm trong mọi thư mục người gọi xem được, ở mọi cấp; mỗi kết quả kèm đường dẫn.
- `GET /api/Folder?parentId=...`: các thư mục con trực tiếp (dùng cho hộp chọn dạng cây). Người gọi phải có quyền xem `parentId`.
- Mỗi phần tử danh sách có thêm `ParentId`, `HasChildren`, `ShareMode` hiệu lực, và đường dẫn `Path: [{id, name}]` từ thư mục cao nhất người gọi xem được xuống tới nó (không bao giờ lộ tổ tiên người gọi không có quyền).
- Chi tiết thư mục: `GET /api/Folder/{id}/QuestionSets` (hoặc một endpoint `GET /api/Folder/{id}` mới, builder chọn) trả thêm đường dẫn (cắt như trên), quyền hiệu lực, và danh sách thư mục con trực tiếp. Mở một thư mục đặt `IsViewed = true` cho dòng chia sẻ trực tiếp của người gọi ở thư mục đó (nếu có), như hiện nay.

### `IsViewed` và bộ lọc quyền (quyết định của Claude)

- **Quyền truy cập không phụ thuộc `IsViewed`** (như hiện nay: mở thư mục chỉ cần có dòng chia sẻ). `IsViewed` chỉ ảnh hưởng **danh sách**.
- Một dòng `FolderUser` là "hiện trong danh sách" nếu `Owner` hoặc `IsViewed`. Danh sách gốc và điểm bắt đầu của `Path` dùng **cùng một định nghĩa**: tổ tiên chỉ được tính (để ẩn thư mục con khỏi gốc, hoặc để đường dẫn đi lên tới nó) nếu người gọi có dòng "hiện trong danh sách" ở tổ tiên đó. Ví dụ: được chia sẻ cha (chưa mở) và con (đã mở) → con hiện như thư mục gốc, đường dẫn bắt đầu từ con; khi người đó mở cha thì cha thành gốc và con nằm bên trong.
- Mở một thư mục chỉ đặt `IsViewed` cho dòng trực tiếp của người gọi ở chính thư mục đó, không đụng tổ tiên.
- Bộ lọc `shareMode` của `GET /api/Folder` (Frontend có ô chọn Tất cả/Owner/Editable/ViewOnly) lọc theo **quyền hiệu lực** của các thư mục được trả về.

### Tạo, đổi tên, chuyển, xoá

- **Tạo:** `POST /api/Folder` nhận thêm `ParentId` (tuỳ chọn). Cần quyền Owner/Editable ở cha; cấp mới ≤ 100. Chèn dòng closure: chính nó, và `(tổ tiên của cha kể cả cha, mới, độ sâu + 1)`. Thư mục gốc mới có dòng Owner cho người tạo; thư mục con thì không.
- **Tên:** không trùng (không phân biệt hoa thường) giữa các thư mục **anh em** chưa xoá (cùng `ParentId`). Với thư mục gốc: giữa các thư mục gốc của cùng chủ. Áp cho tạo, đổi tên, chuyển. Giữ mã lỗi `FOLDER_ALREADY_EXISTS`.
- **Chuyển:** endpoint mới, ví dụ `PATCH /api/Folder/{id}/Parent` với `{ parentId: Guid | null }` (null = đưa ra gốc). Kiểm:
  - người gọi là chủ cây chứa thư mục và chủ cây đích;
  - đích không phải chính nó hay con cháu của nó (mã lỗi mới, ví dụ `FOLDER_MOVE_INTO_ITSELF`);
  - cấp của đích + chiều cao nhánh được chuyển ≤ 100 (mã lỗi mới, ví dụ `FOLDER_TOO_DEEP`, cũng dùng cho tạo);
  - tên không trùng ở chỗ mới.

  Cập nhật closure trong một transaction: xoá các dòng nối tổ tiên cũ (bên ngoài nhánh) với nhánh; chèn tích (tổ tiên của đích kể cả đích) × (các nút trong nhánh) với `Depth = depth(a, đích) + 1 + depth(thư mục, d)`. Chia sẻ trực tiếp trên các thư mục trong nhánh giữ nguyên.
- **Xoá:** xoá mềm thư mục **và toàn bộ cây con** (đặt `IsDeleted = true` cho mọi con cháu). Bộ câu hỏi không bị xoá. Nhờ vậy mọi chỗ đang lọc `!Folder.IsDeleted` theo từng thư mục vẫn đúng.

### Ôn tập

- Phạm vi Folder (`GetReviewSessionQuery`): cần quyền hiệu lực bất kỳ trên thư mục; các bộ = bộ trong mọi thư mục thuộc cây con chưa xoá (qua `FolderClosure.AncestorId = id`), bỏ trùng.
- `ReviewCountQueries` (đếm theo `FolderIds`): mỗi thư mục đếm trên cây con của nó, với cùng kiểm quyền hiệu lực. Bộ nằm ở nhiều thư mục con chỉ đếm một lần cho mỗi thư mục cha.

### Thư mục của Extension

- `Flashcards (Extension)` vẫn được tạo ở gốc. Tìm theo tên trong các thư mục người dùng làm chủ ở **mọi cấp** (người dùng có thể đã chuyển nó vào trong thư mục khác); nếu có nhiều thì lấy cái tạo sớm nhất. `HasFolderEverAsync` giữ nghĩa như cũ.

### Frontend

- **Danh sách** (`folder/index.vue`): chỉ hiện thư mục gốc; khi gõ tìm thì hiện kết quả mọi cấp với đường dẫn dưới tên.
- **Chi tiết** (`folder/detail.vue`):
  ```
  Thư mục › Tiếng Anh › IELTS                    [Ôn tập] [Chia sẻ] [Thêm bộ] [⋯]
                                                                  (⋯: Đổi tên, Chuyển, Xoá)
  ── Thư mục con ─────────────────────────────── [+ Thư mục con]
   📁 Writing   12 đến hạn [Ôn]     📁 Speaking   3 mới [Ôn]
  ── Bộ câu hỏi ─────────────────────────────────
   📖 IELTS Vocab 1     40 câu   ...
  ```
  Mỗi cấp trên đường dẫn bấm được. Số đến hạn/nút Ôn tính cả cây con. Nút nào hiện tuỳ quyền hiệu lực (bảng trên).
- **Hộp Chuyển thư mục:** cây thư mục của người dùng (nạp dần theo `parentId`), có lựa chọn "Đưa ra gốc"; chính thư mục và con cháu của nó bị làm mờ.
- **Hộp Chia sẻ:** dòng kế thừa hiện mờ với "từ <tên thư mục>", không sửa được ở đây; dòng trực tiếp sửa như hiện nay.
- **`ChooseFolderModal`, `ShareToFolder`** (và `ChooseFolderQuestionSetModal` mở từ `ChooseFolderModal`, chỉ cần hiện đường dẫn): đi được vào thư mục con (hoặc hiện dạng cây) và hiện đường dẫn để phân biệt thư mục trùng tên.
- Chuỗi mới có ở cả `en.json` và `vn.json`. Màu dùng biến CSS.

## Kiểm thử (tối thiểu)

Functional test Backend (Testcontainers, chạy trên Docker của thanh-ubuntu):
- Chia sẻ thư mục cha → người nhận xem được bộ ở thư mục cháu, ảnh của câu trong bộ đó, và ôn được.
- Chỉ được chia sẻ thư mục con → không thấy thư mục cha trong danh sách hay đường dẫn.
- Quyền hiệu lực lấy mức cao nhất (ViewOnly ở cha + Editable ở con → sửa được ở con, không sửa được ở cha).
- Chuyển thư mục vào chính con cháu của nó bị từ chối; vượt 100 cấp bị từ chối (cả tạo lẫn chuyển).
- Chuyển nhánh: closure đúng sau khi chuyển (quyền kế thừa theo chỗ mới, mất theo chỗ cũ).
- Xoá thư mục cha → thư mục con bị xoá, bộ vẫn còn.
- Đếm ôn tập theo thư mục tính cả cây con, bộ trùng không đếm hai lần.
- Tên trùng giữa anh em bị từ chối; trùng ở hai thư mục cha khác nhau thì được.
- Thư mục một cấp cũ (sau migration) hoạt động như trước.

Frontend: test vitest cho phần logic mới (ví dụ dựng đường dẫn, lọc đích hợp lệ khi chuyển); build qua.

## Phần để builder quyết

- Tên endpoint/DTO cụ thể, endpoint chi tiết mới hay mở rộng endpoint cũ.
- Hàm quyền hiệu lực đặt ở đâu và viết bằng LINQ hay SQL.
- Cách hiển thị cây trong hai hộp chọn thư mục ở Frontend.

## Quy trình

- Nhánh `feat/nested-folders` ở cả Backend và Frontend, merge `--no-ff`, không push. Ghi `CHANGELOG.md` mục `[Unreleased]` ở cả hai repo. Deploy `backend frontend` qua `deploy.sh` sau khi xong. Cập nhật ghi chú `vault/Module/Backend - Lớp học và thư mục.md` (và các ghi chú quyền/ôn tập liên quan).
