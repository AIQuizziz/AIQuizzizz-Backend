# Thư mục lồng nhiều cấp — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Thư mục chứa được thư mục con (tối đa 100 cấp), quyền chia sẻ kế thừa từ thư mục cha, ôn tập/đếm theo cả cây con, giao diện có đường dẫn, thư mục con, chuyển thư mục.

**Architecture:** Thêm `Folder.ParentId` và bảng closure `FolderClosures(AncestorId, DescendantId, Depth)`. Mọi kiểm quyền thư mục đi qua "quyền hiệu lực" = quyền cao nhất ở chính nó hoặc tổ tiên (nối qua closure). Logic cây (thêm dòng closure, chuyển nhánh, đường dẫn) gom vào một lớp `FolderTree`; quyền gom vào `FolderTestService`. Frontend thêm một service thuần có test và sửa trang/hộp thoại thư mục.

**Tech Stack:** .NET 8 (MediatR, FluentValidation, EF Core + PostgreSQL, NUnit + Testcontainers), Vue 3 + TS + ant-design-vue + vitest.

**Spec:** `AIQuizzizz-Backend/docs/superpowers/specs/2026-12-13-nested-folders-design.md`

## Global Constraints

- Repo: `AIQuizzizz-Backend` (nhánh `feat/nested-folders`, đã có, spec đã commit) và `AIQuizzizz-Frontend` (tạo nhánh `feat/nested-folders` từ `master`). Xong: `git merge --no-ff` vào `master`. Không thêm dòng `Co-Authored-By`/`Claude-Session`. Không push.
- Commit: Backend tiền tố `feat:`/`fix:` tiếng Việt; Frontend câu thường không tiền tố. Ghi `CHANGELOG.md` mục `[Unreleased]` ở cả hai repo.
- Backend: `TreatWarningsAsErrors`; khai báo kiểu tường minh (không `var` ở code mới), Allman, namespace file-scoped. Build nhanh: `dotnet build -p:SkipNSwag=True`. Migration: build với `-p:SkipNSwag=True` rồi `dotnet ef migrations add <Tên> --no-build --project src/Infrastructure --startup-project src/Web --output-dir Data/Migrations`.
- **Test Backend chạy trên Docker của `thanh-ubuntu`**: `bash .superpowers/sdd/2026-12-09-essay-question-set/essaytest/test.sh '<args dotnet test>'` (filter có `|` đặt trong `"..."` bên trong nháy đơn). Không dùng Docker Desktop laptop, không `sudo` trên Ubuntu. Baseline: 37 test functional hỏng sẵn (`.superpowers/sdd/2026-12-09-essay-question-set/baseline-master-failed.txt`); không được thêm test hỏng mới.
- Giới hạn **100 cấp**; thư mục gốc là cấp 1 (`FolderTree.MaxLevel = 100`).
- Thứ tự quyền: `Owner > Editable > ViewOnly`. `FolderShareMode` lưu DB dạng **chuỗi**, nên không so sánh/sắp thứ tự quyền trong SQL; lấy danh sách về rồi chọn trong bộ nhớ.
- Dòng `FolderUser` Owner chỉ tồn tại ở thư mục gốc; chủ thư mục gốc là chủ cả cây.
- Tên thư mục không trùng (không phân biệt hoa thường, đã `Trim`) giữa các thư mục **anh em chưa xoá**; với thư mục gốc là giữa các thư mục gốc của cùng chủ. Mã lỗi `FOLDER_ALREADY_EXISTS`.
- Mã lỗi mới: `FOLDER_MOVE_INTO_ITSELF`, `FOLDER_TOO_DEEP` (có bản dịch ở `en.json` và `vn.json` của Frontend, mục cùng chỗ với `FOLDER_ALREADY_EXISTS`).
- Xoá thư mục = xoá mềm nó và mọi con cháu; bộ câu hỏi không bị xoá. Không có khôi phục.
- Một bộ vẫn nằm được ở nhiều thư mục.
- `IsViewed`: không ảnh hưởng quyền truy cập, chỉ ảnh hưởng danh sách; dòng "hiện trong danh sách" = `Owner || IsViewed`; danh sách gốc và điểm bắt đầu đường dẫn dùng cùng định nghĩa này. Mở thư mục chỉ đặt `IsViewed` cho dòng trực tiếp của người gọi ở chính thư mục đó.
- Thư mục `Flashcards (Extension)` tạo ở gốc; tìm theo tên trong các cây người dùng làm chủ ở mọi cấp, nhiều cái thì lấy cái `Created` sớm nhất.
- Frontend: Prettier 4 dấu cách, nháy kép, rộng 100; chuỗi mới có key ở cả `src/locales/en.json` và `src/locales/vn.json`; màu chỉ dùng biến CSS; test `npx vitest run <file>`; `npm run build` phải qua. Không chạy `npm run lint`/`format` cho cả dự án. Không cài gói mới.
- Dấu ngăn đường dẫn hiển thị: ` › ` (U+203A, có dấu cách hai bên).

## Review Focus

1. **Người chỉ được chia sẻ thư mục con thấy tên thư mục cha** (qua `Path` của danh sách, chi tiết, kết quả tìm kiếm, hoặc dòng "từ ..." trong hộp chia sẻ): không bao giờ được lộ. Test ở Task 5 (`Path_StartsAtTopVisibleAncestor`) và Task 3 (`Sharing_InheritedRowNotLeakedAboveCaller`).
2. **Chuyển một thư mục gốc đang được chia sẻ vào trong thư mục khác rồi đưa ra lại gốc**: chủ vẫn là chủ (có lại dòng Owner), người được chia sẻ trực tiếp vẫn giữ quyền, không ai mất/thừa quyền. Test ở Task 4 (`Move_RootIntoOtherAndBack_KeepsOwnerAndDirectShares`).
3. **Thư mục cũ một cấp sau migration** (đã có Owner, chia sẻ, bộ bên trong, thư mục đã xoá): mọi thứ như trước, kể cả số đếm ôn tập và thư mục Extension. Kiểm ở Task 10 Step 2 (database `essaytest` có thư mục cũ trước khi áp migration) và test ở Task 6 (`ExtensionFolder_FoundAfterMovedIntoSubfolder`).
4. **Người có quyền Editable tạo thư mục con rồi bị gỡ chia sẻ**: thư mục con vẫn thuộc chủ cây, người đó mất quyền ở cả nhánh. Test ở Task 2 (`EditorCreatesSubfolder_OwnedByTreeOwner`).
5. **Bộ nằm ở cả thư mục cha và thư mục con, hoặc ở hai thư mục con**: phiên ôn của thư mục cha có mỗi câu đúng một lần, số đếm không cộng trùng. Test ở Task 6.

---

## Backend (`AIQuizzizz-Backend`)

### Task 1: Mô hình dữ liệu, migration, lớp `FolderTree`

**Files:**
- Modify: `src/Domain/Entities/QuestionEntities.cs` (`Folder`, thêm `FolderClosure`)
- Modify: `src/Infrastructure/Data/Configurations/DataConfiguration.cs` (`FolderConfiguration`, thêm `FolderClosureConfiguration`)
- Modify: `src/Application/Common/Interfaces/IApplicationDbContext.cs`, `src/Infrastructure/Data/ApplicationDbContext.cs` (`DbSet<FolderClosure> FolderClosures`)
- Create: migration `src/Infrastructure/Data/Migrations/<timestamp>_NestedFolders.cs` (+ Designer, snapshot)
- Modify: `src/Domain/Constants/ErrorCodes.cs`
- Create: `src/Application/FolderTest/Service/FolderTree.cs`
- Test: `tests/Application.FunctionalTests/FolderTest/FolderTreeTests.cs`

**Interfaces:**
- Produces (namespace `CleanArchitectureBase.Domain.Entities`):
  - `Folder` thêm `Guid? ParentId`, `Folder? Parent`, `List<Folder> Children`, `List<FolderClosure> AncestorLinks` (các dòng có `DescendantId == Id`), `List<FolderClosure> DescendantLinks` (các dòng có `AncestorId == Id`).
  - `public class FolderClosure { Guid AncestorId; Guid DescendantId; int Depth; Folder? Ancestor; Folder? Descendant; }` — khoá `(AncestorId, DescendantId)`, index `DescendantId`, FK cả hai cột tới `Folder` (Cascade). `Folder.ParentId` FK tự tham chiếu `Restrict`, có index. Không kế thừa `BaseAuditableEntity`.
  - Mã lỗi `FOLDER_MOVE_INTO_ITSELF`, `FOLDER_TOO_DEEP`.
- Produces (namespace `CleanArchitectureBase.Application.FolderTest.Service`), `public static class FolderTree`:
  - `const int MaxLevel = 100;`
  - `Task AddLeafAsync(IApplicationDbContext db, Guid folderId, Guid? parentId, CancellationToken ct)` — thêm (không `SaveChanges`) dòng `(folderId, folderId, 0)` và `(a, folderId, d + 1)` cho mỗi dòng `(a, parentId, d)`.
  - `Task<int> GetLevelAsync(IApplicationDbContext db, Guid folderId, CancellationToken ct)` — số dòng `DescendantId == folderId` (gốc = 1).
  - `Task<int> GetHeightAsync(IApplicationDbContext db, Guid folderId, CancellationToken ct)` — `max(Depth)` của các dòng `AncestorId == folderId` (lá = 0).
  - `Task<List<Guid>> GetSubtreeIdsAsync(IApplicationDbContext db, Guid folderId, CancellationToken ct)` — gồm chính nó.

- [ ] **Step 1: Viết test lỗi** `FolderTreeTests`:
  - `CreateRootFolder_HasSelfRow`: tạo thư mục bằng `CreateFolderCommand` → có đúng 1 dòng closure `(id, id, 0)`. (Phần chèn dòng cho thư mục cũ trong migration được kiểm ở Task 10 Step 2 trên database thật.)
  - `AddLeaf_BuildsAncestorRows`: dựng tay 3 thư mục A ⊃ B ⊃ C bằng `AddLeafAsync` → closure của C là `{(A,2),(B,1),(C,0)}`; `GetLevelAsync(C) == 3`; `GetHeightAsync(A) == 2`; `GetSubtreeIdsAsync(B)` = `{B, C}`.
- [ ] **Step 2: Chạy test, thấy lỗi biên dịch/thiếu bảng.** `test.sh '--filter "FullyQualifiedName~FolderTreeTests"'`
- [ ] **Step 3: Thêm entity, cấu hình, `DbSet`, mã lỗi, migration `NestedFolders`** — `Up` thêm cột/bảng rồi chạy `migrationBuilder.Sql("INSERT INTO \"FolderClosures\" (\"AncestorId\",\"DescendantId\",\"Depth\") SELECT \"Id\",\"Id\",0 FROM \"Folders\";")` (mọi thư mục, kể cả đã xoá).
- [ ] **Step 4: Viết `FolderTree`.** `CreateFolderCommand` hiện tại gọi `FolderTree.AddLeafAsync(db, newId, null, ct)` trước `SaveChangesAsync` để thư mục mới luôn có dòng closure.
- [ ] **Step 5: Chạy test xanh**, cả `~FolderTest` cũ.
- [ ] **Step 6: Commit** `feat: thêm cây thư mục (ParentId, bảng closure)`

### Task 2: Quyền hiệu lực, tạo thư mục con, tên theo anh em

**Files:**
- Modify: `src/Application/FolderTest/Service/IFolderTestService.cs`
- Modify: `src/Application/FolderTest/CreateFolderCommand.cs`, `src/Application/FolderTest/UpdateFolderCommand.cs`
- Test: `tests/Application.FunctionalTests/FolderTest/NestedFolderPermissionTests.cs`; sửa test cũ trong `FolderTest/Commands` nếu luật tên đổi kết quả

**Interfaces:**
- Consumes: `FolderTree` (Task 1).
- Produces trên `IFolderTestService` (người gọi = `_user.UserId`):
  - `Task<FolderShareMode?> GetEffectiveShareModeAsync(Guid folderId, CancellationToken ct)` — null nếu thư mục không có/đã xoá hoặc người gọi không có dòng nào ở tổ tiên-hoặc-chính nó.
  - `Task<FolderShareMode?> GetEffectiveShareModeAsync(Guid folderId, Guid userId, CancellationToken ct)` — như trên cho người bất kỳ.
  - `Task<Guid?> GetTreeOwnerIdAsync(Guid folderId, CancellationToken ct)` — `UserId` của dòng Owner ở tổ tiên-hoặc-chính nó.
  - `Task<bool> SiblingNameExistsAsync(Guid? parentId, Guid ownerId, string name, Guid? excludeFolderId, CancellationToken ct)` — `parentId == null`: so trong các thư mục gốc chưa xoá có dòng Owner của `ownerId`; khác null: so trong con trực tiếp chưa xoá của `parentId`.
  - `IsOwnerOrEditor` và `CanDeleteOrEditFolderTest` giữ chữ ký, đổi sang quyền hiệu lực (Admin/Moderator vẫn được xoá).
  - `CreateFolderCommand` thêm `Guid? ParentId`.

- [ ] **Step 1: Viết test lỗi** `NestedFolderPermissionTests`:
  - `CreateSubfolder_InheritsViewFromParentShare`: chủ tạo A, con B trong A; chia sẻ A ViewOnly cho M → với M, `GetEffectiveShareModeAsync(B) == ViewOnly`; không có dòng `FolderUser` nào ở B.
  - `EffectiveMode_TakesHighest`: M có ViewOnly ở A, Editable ở B (B ⊂ A) → M đổi tên B được, đổi tên A bị `USER_NOT_HAVE_PERMISSION_IN_FOLDER`.
  - `EditorCreatesSubfolder_OwnedByTreeOwner`: M (Editable ở A) tạo C trong A → `GetTreeOwnerIdAsync(C) == chủ`; gỡ chia sẻ của M ở A → M gọi `SearchQuestionSetInFolderQuery { FolderId = C }` bị `USER_NOT_HAVE_PERMISSION_IN_FOLDER`.
  - `ViewOnlyCannotCreateSubfolder`: M ViewOnly ở A tạo con → `USER_NOT_HAVE_PERMISSION_IN_FOLDER`.
  - `CreateBeyondMaxLevel_Throws`: dựng chuỗi 100 cấp (dùng `AddAsync` + `FolderTree.AddLeafAsync` trong scope để nhanh), tạo con của cấp 100 → `FOLDER_TOO_DEEP`; con của cấp 99 thì được.
  - `SiblingNames`: hai con trùng tên (khác hoa thường) trong A → `FOLDER_ALREADY_EXISTS`; cùng tên ở A/x và B/x được; con tên trùng thư mục gốc được; đổi tên trùng anh em → `FOLDER_ALREADY_EXISTS`.
- [ ] **Step 2: Chạy, thấy đỏ.**
- [ ] **Step 3: Cài các method và sửa `CreateFolderCommand`/`UpdateFolderCommand`.** Tạo con: cần `IsOwnerOrEditor(parentId)`; `GetLevelAsync(parent) + 1 > MaxLevel` → `FOLDER_TOO_DEEP`; không thêm dòng Owner cho thư mục con; kiểm tên dùng chủ cây (`GetTreeOwnerIdAsync(parent)`) khi là gốc. Gốc: như cũ + dòng Owner.
- [ ] **Step 4: Chạy `~FolderTest` xanh.**
- [ ] **Step 5: Commit** `feat: quyền kế thừa và tạo thư mục con`

### Task 3: Kiểm quyền xem bộ/ảnh/ôn theo cây, chia sẻ có dòng kế thừa

**Files:**
- Modify: `src/Infrastructure/DomainServices/QuestionSetService.cs:92-97`, `src/Application/MediaFiles/QuestionMediaExtensions.cs:49-50`, `src/Application/Reviews/Services/ReviewService.cs:83-84`
- Modify: `src/Application/FolderTest/SearchQuestionSetInFolderQuery.cs` (kiểm quyền), `GetSharingInFolderQuery.cs`, `UpdateSharingInFolderCommand.cs`, `Dto/ResourceShareDto.cs`
- Test: `tests/Application.FunctionalTests/FolderTest/NestedFolderAccessTests.cs`

**Interfaces:**
- Consumes: Task 2.
- Thay mọi điều kiện "người dùng có dòng `FolderUser` ở thư mục F chứa bộ" bằng: F chưa xoá **và** `F.AncestorLinks.Any(c => c.Ancestor!.FolderUsers.Any(u => u.UserId == userId))`.
- `SharingModelDto` thêm `Guid? InheritedFromFolderId`, `string? InheritedFromFolderName` (null khi cấp trực tiếp).
- `GetSharingInFolderQuery`: trả dòng trực tiếp của F + dòng ở tổ tiên thật sự của F; mỗi người một dòng, quyền cao nhất, hoà thì ưu tiên trực tiếp, kế thừa thì lấy nguồn gần F nhất. Chỉ đưa tổ tiên nằm trong phần cây người gọi thấy (từ tổ tiên cao nhất mà người gọi có dòng trở xuống); dòng ở tổ tiên cao hơn thì vẫn tính quyền nhưng `InheritedFromFolderName` là tên tổ tiên cao nhất người gọi thấy.
- `UpdateSharingInFolderCommand`: `ownerId` = `GetTreeOwnerIdAsync(F)` (thay `folder.CreatedBy`); chỉ sửa dòng trực tiếp của F.
- `SearchQuestionSetInFolderQuery`: quyền = `GetEffectiveShareModeAsync != null`; đặt `IsViewed = true` cho dòng trực tiếp nếu có.

- [ ] **Step 1: Viết test lỗi** `NestedFolderAccessTests`:
  - `ParentShare_GrantsViewOfPrivateSetInGrandchild`: bộ riêng tư trong C (A ⊃ B ⊃ C), chia sẻ A cho M → M `GetQuestionSetQuestionsQuery` được; trước khi chia sẻ thì lỗi.
  - `ParentShare_GrantsMediaOfQuestionInGrandchild`: như trên với câu có ảnh → M lấy được ảnh qua đường kiểm của `QuestionMediaExtensions` (theo mẫu test media hiện có trong `tests/Application.FunctionalTests/MediaFiles`).
  - `ParentShare_AllowsReviewOfGrandchildSet`: M `GetReviewSessionQuery { Scope = "Set", Id = set }` có thẻ.
  - `DeletedSubtree_RevokesAccess`: xoá A (Task 4 chưa có xoá cây → đặt `IsDeleted = true` cho cả A, B, C bằng `UpdateAsync`) → M mất quyền xem bộ.
  - `Sharing_ShowsInheritedRows`: chủ xem chia sẻ của B → có dòng M `ViewOnly` với `InheritedFromFolderName == "A"` và dòng chủ `Owner` kế thừa từ A.
  - `Sharing_InheritedRowNotLeakedAboveCaller`: M có Editable trực tiếp ở B (không có gì ở A), X có ViewOnly ở A → M xem chia sẻ của C: dòng X có `InheritedFromFolderName == "B"` (không phải `"A"`).
  - `UpdateSharing_ProtectsTreeOwner`: Editable ở A gửi xoá chủ khỏi B (`DeleteUserIds` chứa chủ) → chủ vẫn còn quyền Owner hiệu lực.
- [ ] **Step 2: Chạy, thấy đỏ.**
- [ ] **Step 3: Sửa 3 điều kiện quyền và các handler thư mục.**
- [ ] **Step 4: Chạy `~FolderTest|~Reviews|~MediaFiles|~QuestionSets` xanh (trừ baseline).**
- [ ] **Step 5: Commit** `feat: quyền xem bộ, ảnh, ôn tập theo cây thư mục`

### Task 4: Chuyển và xoá thư mục

**Files:**
- Create: `src/Application/FolderTest/MoveFolderCommand.cs`
- Modify: `src/Application/FolderTest/Service/FolderTree.cs` (thêm `MoveAsync`), `src/Application/FolderTest/DeleteFolderCommand.cs`, `src/Web/Endpoints/FolderEndpoints.cs`
- Test: `tests/Application.FunctionalTests/FolderTest/MoveDeleteFolderTests.cs`

**Interfaces:**
- Consumes: Task 1–2.
- Produces: `MoveFolderCommand : IRequest<Guid> { Guid FolderId; Guid? ParentId }` (ParentId null = ra gốc); endpoint `PATCH /api/Folder/{FolderId}/Parent` body `{ "parentId": "<guid>|null" }`.
- `FolderTree.MoveAsync(IApplicationDbContext db, Guid folderId, Guid? newParentId, CancellationToken ct)` — trong cùng transaction với handler: xoá các dòng `(a, d)` với `d` ∈ cây con của folder và `a` ∉ cây con; chèn `(a, d, depth(a, newParent) + 1 + depth(folder, d))` cho mọi `a` ∈ tổ tiên-hoặc-chính `newParent` và `d` ∈ cây con; đặt `ParentId`.
- Luật chuyển (theo thứ tự): thư mục tồn tại chưa xoá (`FOLDER_NOT_FOUND`); người gọi có quyền hiệu lực `Owner` ở thư mục và ở đích (`USER_NOT_HAVE_PERMISSION_IN_FOLDER`); đích ∈ cây con của thư mục → `FOLDER_MOVE_INTO_ITSELF`; `level(đích) + 1 + height(thư mục) > 100` → `FOLDER_TOO_DEEP`; tên trùng anh em ở chỗ mới → `FOLDER_ALREADY_EXISTS`; đích = cha hiện tại → không đổi gì. Gốc → trong: xoá dòng Owner của thư mục được chuyển. Trong → gốc: thêm dòng Owner cho người gọi.
- Xoá: quyền `CanDeleteOrEditFolderTest`; đặt `IsDeleted = true` cho mọi thư mục trong `GetSubtreeIdsAsync`.

- [ ] **Step 1: Viết test lỗi** `MoveDeleteFolderTests`:
  - `Move_UpdatesClosureAndInheritance`: A, B gốc; C ⊂ A; M được chia sẻ A. Chuyển C vào B → closure của C = `{(B,1),(C,0)}`; M mất quyền ở C; chia sẻ B cho N → N có quyền ở C.
  - `Move_IntoOwnDescendant_Throws`: chuyển A vào C (C ⊂ A) → `FOLDER_MOVE_INTO_ITSELF`; chuyển A vào chính A → cùng mã.
  - `Move_TooDeep_Throws`: nhánh cao 2 cấp chuyển vào thư mục cấp 98 → `FOLDER_TOO_DEEP`; vào cấp 97 được.
  - `Move_RequiresOwnerOfBothTrees`: Editable ở A không chuyển được C; chủ A không chuyển C vào thư mục của người khác → `USER_NOT_HAVE_PERMISSION_IN_FOLDER`.
  - `Move_RootIntoOtherAndBack_KeepsOwnerAndDirectShares`: A gốc chia sẻ trực tiếp M Editable; chuyển A vào B → không còn dòng Owner ở A, chủ vẫn Owner hiệu lực, M vẫn Editable; đưa A ra gốc → có lại dòng Owner ở A, M vẫn Editable.
  - `Move_SiblingNameConflict_Throws`.
  - `Delete_SoftDeletesSubtreeKeepsSets`: xoá A → A, B, C đều `IsDeleted`; bộ trong C vẫn còn (`IsDeleted == false`).
- [ ] **Step 2: Chạy, thấy đỏ.**
- [ ] **Step 3: Cài `MoveAsync`, `MoveFolderCommand` (+ validator `FolderId` khác rỗng), endpoint, sửa xoá.**
- [ ] **Step 4: Chạy `~FolderTest` xanh.**
- [ ] **Step 5: Commit** `feat: chuyển thư mục và xoá cả cây con`

### Task 5: Danh sách, tìm kiếm, chi tiết có đường dẫn và thư mục con

**Files:**
- Modify: `src/Application/FolderTest/SearchFolderQuery.cs`, `src/Application/FolderTest/SearchQuestionSetInFolderQuery.cs`, `src/Application/FolderTest/Service/FolderTree.cs` (thêm `GetVisiblePathAsync`), `src/Web/Endpoints/FolderEndpoints.cs` (tham số `parentId`)
- Test: `tests/Application.FunctionalTests/FolderTest/NestedFolderListTests.cs`; sửa `FolderTest/Queries/SearchFolderQueryTests.cs` nếu cần

**Interfaces:**
- Produces:
  - `public class FolderPathItemDto { Guid Id; string Name; }`
  - `SearchFolderTestDto` thêm `Guid? ParentId`, `bool HasChildren` (có con chưa xoá), `string? ShareMode` (hiệu lực), `List<FolderPathItemDto> Path` (từ tổ tiên cao nhất người gọi thấy tới **chính nó**, gồm nó).
  - `SearchFolderQuery` thêm `Guid? ParentId`. Ngữ nghĩa:
    - `ParentId` có giá trị: con trực tiếp chưa xoá của nó, cần quyền hiệu lực ở `ParentId`; vẫn áp `FolderName`, `ShareMode`.
    - `ParentId` null, `FolderName` rỗng: "gốc theo góc nhìn người gọi" = thư mục chưa xoá có dòng hiện-trong-danh-sách (`Owner || IsViewed`) của người gọi mà không tổ tiên thật nào có dòng hiện-trong-danh-sách của người gọi.
    - `ParentId` null, `FolderName` có: mọi thư mục chưa xoá thuộc cây con của một dòng hiện-trong-danh-sách của người gọi, tên chứa chuỗi tìm.
    - `ShareMode` lọc theo quyền hiệu lực. Sắp theo `Name`. Dữ liệu mỗi người ít: được phép tính trong bộ nhớ rồi phân trang.
  - `FolderTree.GetVisiblePathAsync(IApplicationDbContext db, Guid folderId, Guid userId, CancellationToken ct) : Task<List<FolderPathItemDto>>` — điểm bắt đầu = tổ tiên-hoặc-chính có dòng hiện-trong-danh-sách của người gọi ở xa nhất; nếu không có thì tổ tiên-hoặc-chính có dòng bất kỳ ở xa nhất.
  - `SearchQuestionSetInFolderDto` thêm `List<FolderPathItemDto> Path`, `string? ShareMode`, `List<SearchFolderTestDto> SubFolders` (con trực tiếp chưa xoá, theo `Name`).

- [ ] **Step 1: Viết test lỗi** `NestedFolderListTests`:
  - `Roots_OnlyTopLevel`: chủ có A ⊃ B → danh sách không tham số chỉ có A, `HasChildren == true`; `ParentId = A` trả B với `Path` = `[A, B]`.
  - `SharedChildOnly_AppearsAsRoot`: M được chia sẻ B (đã mở B) → danh sách của M có B, `Path == [B]`.
  - `UnviewedParentShare_ChildViewed`: M có dòng A (`IsViewed = false`) và B (`IsViewed = true`) → gốc của M là B; sau khi M mở A (`SearchQuestionSetInFolderQuery A`) → gốc là A, không còn B.
  - `Path_StartsAtTopVisibleAncestor`: M chỉ có B; chi tiết C (C ⊂ B ⊂ A) → `Path == [B, C]`, không có A.
  - `Search_AllLevelsWithPath`: tìm "Writing" trả C ở cấp 3 với `Path` đầy đủ.
  - `ShareModeFilter_UsesEffectiveMode`: M Editable ở A → lọc `ShareMode = "Editable"` có A; lọc `"ViewOnly"` không có.
  - `Detail_HasSubFoldersAndShareMode`.
- [ ] **Step 2: Chạy, thấy đỏ.**
- [ ] **Step 3: Cài.**
- [ ] **Step 4: Chạy `~FolderTest` xanh.**
- [ ] **Step 5: Commit** `feat: danh sách thư mục theo cây, đường dẫn, thư mục con`

### Task 6: Ôn tập theo cây con, thư mục Extension

**Files:**
- Modify: `src/Application/Reviews/Queries/GetReviewSessionQuery.cs:134-158`, `src/Application/Reviews/Queries/ReviewCountQueries.cs:136-180`, `src/Application/Extension/ExtensionFolder.cs`
- Test: `tests/Application.FunctionalTests/Reviews/ReviewSessionTests.cs`, `ReviewCountTests.cs`, `ExtensionFolderTests.cs` (thêm test)

**Interfaces:**
- Consumes: `GetEffectiveShareModeAsync`, `FolderTree.GetSubtreeIdsAsync`.
- Phạm vi Folder: quyền hiệu lực khác null (không thì `FOLDER_NOT_FOUND` như cũ); bộ = `FolderQuestionSets` của mọi thư mục chưa xoá trong cây con, thứ tự `(Depth trong closure, fqs.Created, QuestionSetId)`, bỏ trùng giữ lần đầu.
- Đếm theo `FolderIds`: mỗi thư mục người gọi có quyền hiệu lực, đếm trên tập bộ (bỏ trùng) của cây con.
- `ExtensionFolder`: tìm/`HasFolderEverAsync` theo tên trong các thư mục mà người dùng là chủ cây (qua closure tới dòng Owner), lấy `Created` sớm nhất; tạo mới thì ở gốc.

- [ ] **Step 1: Viết test lỗi**:
  - `Session_FolderIncludesSubfolders_NoDuplicates` (ReviewSessionTests): bộ X ở A, bộ Y ở B ⊂ A, bộ X cũng ở B → phiên của A có câu của X và Y, mỗi câu một lần.
  - `Session_FolderViaParentShare`: M được chia sẻ A, ôn B → có thẻ.
  - `Counts_FolderIncludesSubtree` (ReviewCountTests): số `New` của A = tổng câu của X + Y (không cộng X hai lần).
  - `ExtensionFolder_FoundAfterMovedIntoSubfolder` (ExtensionFolderTests): chuyển thư mục Extension vào A rồi bắt thẻ tiếp → không tạo thư mục Extension thứ hai, bộ mới vào đúng thư mục đã chuyển.
- [ ] **Step 2: Chạy, thấy đỏ.**
- [ ] **Step 3: Cài.**
- [ ] **Step 4: Chạy `~Reviews|~Extension|~FolderTest` xanh.**
- [ ] **Step 5: Commit** `feat: ôn tập và đếm theo cả cây thư mục`

---

## Frontend (`AIQuizzizz-Frontend`, nhánh `feat/nested-folders` từ `master`)

### Task 7: Model, API, service thuần

**Files:**
- Modify: `src/models/response/folder/folder.ts`, `src/models/request/folder/folderPageParams.ts`, `src/api/ApiFolder.ts`
- Create: `src/services/FolderTreeService.ts`, `src/services/__tests__/FolderTreeService.spec.ts`
- Modify: `src/locales/en.json`, `src/locales/vn.json` (mã lỗi mới)

**Interfaces:**
- Produces:
  - `export interface FolderPathItem { id: string; name: string }`; `Folder` thêm `parentId: string | null; hasChildren: boolean; shareMode: string; path: FolderPathItem[]`.
  - Kiểu trả về chi tiết (`GetAllQuestionSetByLimit`): thêm `path`, `shareMode`, `subFolders: Folder[]`.
  - `FolderPageParams` thêm `parentId?: string`. `ApiFolder.GetAllByLimit` gửi `parentId` khi có; `ApiFolder.Move(folderId: string, parentId: string | null)` → `PATCH Folder/{FolderId}/Parent`; `Create` nhận `{ folderName, parentId? }`.
  - Kiểu dòng chia sẻ mà `ShareModal.vue` dùng thêm `inheritedFromFolderId?: string | null; inheritedFromFolderName?: string | null`.
  - `FolderTreeService.ts`: `formatFolderPath(path: FolderPathItem[]): string` (nối tên bằng `" › "`), `canEditFolder(shareMode: string): boolean` (Owner/Editable), `isFolderOwner(shareMode: string): boolean`, `isMoveTargetDisabled(targetId: string, movingId: string): boolean` (chính nó; con cháu không hiện vì nút của nó không mở được).
- [ ] **Step 1: Test lỗi** `FolderTreeService.spec.ts`: `formatFolderPath([{id:"1",name:"Tiếng Anh"},{id:"2",name:"IELTS"}]) === "Tiếng Anh › IELTS"`; mảng rỗng → `""`; `canEditFolder("ViewOnly") === false`, `("Editable") === true`, `("Owner") === true`; `isFolderOwner("Editable") === false`; `isMoveTargetDisabled("a","a") === true`, `("b","a") === false`.
- [ ] **Step 2: `npx vitest run src/services/__tests__/FolderTreeService.spec.ts` đỏ.**
- [ ] **Step 3: Cài.** Bản dịch: `FOLDER_MOVE_INTO_ITSELF` vn "Không thể chuyển thư mục vào chính nó hoặc thư mục con của nó", en "Cannot move a folder into itself or one of its subfolders"; `FOLDER_TOO_DEEP` vn "Thư mục lồng quá 100 cấp", en "Folders cannot be nested more than 100 levels deep".
- [ ] **Step 4: Test xanh, `npm run build` qua.**
- [ ] **Step 5: Commit** `thêm model, api và service cho thư mục lồng`

### Task 8: Trang danh sách, trang chi tiết, hộp chuyển thư mục

**Files:**
- Modify: `src/views/user/folder/index.vue`, `src/views/user/folder/detail.vue`
- Create: `src/shared/modals/MoveFolderModal.vue`
- Modify: `src/locales/en.json`, `src/locales/vn.json`

**Interfaces:**
- Consumes: Task 7.
- `MoveFolderModal`: props `folderId: string`; emit `moved`. Hiện cây thư mục có `shareMode === "Owner"` (gốc lấy bằng `GetAllByLimit({ shareMode: "Owner" })`, mở nút thì `GetAllByLimit({ parentId })`), có lựa chọn "Đưa ra gốc"; nút có `isMoveTargetDisabled` thì mờ và không mở được.

- [ ] **Step 1: Danh sách** — không tìm: như cũ (giờ chỉ là thư mục gốc); khi có chữ tìm: dưới tên hiện `formatFolderPath(path.slice(0, -1))` nếu không rỗng.
- [ ] **Step 2: Chi tiết** — theo sơ đồ trong spec mục Frontend: đường dẫn bấm được (`User_Folder_Detail`, mục đầu "Thư mục" về trang danh sách); mục "Thư mục con" dùng lại kiểu ô thư mục và `ReviewCountBadge`/nút Ôn của trang danh sách (số đếm lấy theo `FolderIds` của các thư mục con); nút "+ Thư mục con" (khi `canEditFolder`) mở hộp tạo như trang danh sách, gửi `parentId`; menu `⋯`: Đổi tên (`canEditFolder`), Chuyển (`isFolderOwner`), Xoá (`isFolderOwner`). Nút Chia sẻ/Thêm bộ chỉ hiện khi `canEditFolder`. Khi `route.params.id` đổi thì nạp lại.
- [ ] **Step 3: `MoveFolderModal`.**
- [ ] **Step 4: Chuỗi mới ở cả `en.json`/`vn.json`; `npx vitest run` toàn bộ xanh; `npm run build` qua.**
- [ ] **Step 5: Commit** `thư mục con, đường dẫn và chuyển thư mục ở trang thư mục`

### Task 9: Hộp chia sẻ và các hộp chọn thư mục

**Files:**
- Modify: `src/shared/modals/ShareModal.vue` (chế độ `folder`), `src/shared/modals/ChooseFolderModal.vue`, `src/shared/modals/ChooseFolderQuestionSetModal.vue`, `src/shared/modals/ShareToFolder.vue`
- Modify: `src/locales/en.json`, `src/locales/vn.json`

- [ ] **Step 1: `ShareModal` (folder)** — dòng có `inheritedFromFolderName` hiện mờ, kèm "từ {tên}" (key mới), không có ô đổi quyền/xoá, **không** đưa vào `sharingModels` hay `deleteUserIds` khi lưu. Khi thêm người mới, không cho chọn mức thấp hơn mức họ đang kế thừa (nếu họ có dòng kế thừa).
- [ ] **Step 2: `ChooseFolderModal`, `ShareToFolder`** — mỗi thư mục có `hasChildren` hiện nút mở để đi vào con (`GetAllByLimit({ parentId })`), có đường dẫn quay lên; khi tìm theo tên thì hiện `formatFolderPath`. `ShareToFolder` chỉ cho chọn thư mục `canEditFolder`. `ChooseFolderQuestionSetModal` hiện `formatFolderPath(path)` làm tiêu đề.
- [ ] **Step 3: `npx vitest run` xanh; `npm run build` qua.**
- [ ] **Step 4: Commit** `chia sẻ kế thừa và chọn thư mục con trong các hộp thoại`

---

### Task 10: Kiểm tra toàn nhánh, CHANGELOG, merge, deploy, vault

- [ ] **Step 1:** Backend: `test.sh` toàn bộ functional — số hỏng đúng bằng baseline 37 và cùng tên; unit test xanh. Frontend: `npx vitest run`, `npm run build`.
- [ ] **Step 2:** Chạy thử trên stack `essaytest` của `thanh-ubuntu` (`up.sh`). Ngay sau khi backend mới khởi động (migration đã áp), `select count(*) from "FolderClosures"` bằng `select count(*) from "Folders"` và mọi dòng có `Depth = 0`. Rồi tạo A ⊃ B ⊃ C, chia sẻ A cho tài khoản thứ hai, kiểm bằng API: tài khoản hai thấy A ở gốc, xem được bộ trong C, ôn A có thẻ của C; chuyển C ra gốc, xoá A.
- [ ] **Step 3:** `CHANGELOG.md` `[Unreleased]` cả hai repo (thư mục lồng nhiều cấp, chia sẻ kế thừa, chuyển thư mục, ôn theo cây). Commit.
- [ ] **Step 4:** `git merge --no-ff feat/nested-folders` vào `master` ở cả hai repo. Không push.
- [ ] **Step 5:** `bash deploy/deploy.sh backend frontend`; kiểm migration `NestedFolders` đã áp (log backend) và các URL 200.
- [ ] **Step 6:** Cập nhật vault: `vault/Module/Backend - Lớp học và thư mục.md` (cây, closure, quyền hiệu lực, chuyển/xoá), ghi chú ôn tập liên quan; đổi `updated`; `node vault/scripts/vault-check.mjs` không lỗi mới; commit trong `vault/`.
