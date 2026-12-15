# Hạn mức ôn tập theo bộ / thư mục — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Người dùng đặt hạn mức thẻ mới/ngày và lượt ôn/ngày riêng cho từng bộ/thư mục; phiên ôn, `POST Counts` và `GET Due` tôn trọng các hạn mức đó và luôn khớp nhau.

**Architecture:** Bảng `ReviewLimits` riêng từng người. Một lớp thuần `ReviewQuota` trừ hạn mức dọc đường đi (thư mục gốc phiên → … → thư mục chứa bộ → bộ) cộng trần chung. `ReviewLimitLoader` nạp một lần mọi dữ liệu cần (hạn mức, lượt đã dùng hôm nay theo bộ, đường đi của từng bộ) rồi tạo quota mới cho từng gốc. Phiên ôn chạy thẻ ứng viên qua quota; bộ đếm chạy số đếm theo bộ qua cùng quota (`TakeMany`). Hạn mức kiểu laminar nên tham lam theo thứ tự nào cũng ra cùng tổng, vì vậy hai bên khớp nhau.

**Tech Stack:** .NET 8 (MediatR, FluentValidation, EF Core + Npgsql, NUnit + FluentAssertions); Vue 3 + TS + ant-design-vue + vue-i18n, Vitest.

**Spec:** `docs/superpowers/specs/2026-12-15-review-limits-design.md`

## Global Constraints

- Nhánh `feat/review-limits` ở cả Backend (đã có, chứa commit spec) và Frontend. Merge `--no-ff` vào `master`, rồi push. Không thêm dòng `Co-Authored-By` / `Claude-Session`.
- Commit tiếng Việt: Backend dùng `feat:`/`fix:`, Frontend viết câu thường. Ghi CHANGELOG `[Unreleased]` ở cả hai repo.
- Backend: `TreatWarningsAsErrors`, Allman, file-scoped namespace, kiểu tường minh (không `var`).
- Hạn mức: `int?`, null = không giới hạn riêng, cho phép 0, tối đa `UpdateReviewSettingCommandValidator.MaxPerDay` (9999). Đúng một trong `FolderId` / `QuestionSetId` khác null.
- Câu Learning/Relearning không bị hạn mức (giữ nguyên).
- Quy tắc phạm vi:
  - Bấm ôn thư mục X: áp hạn mức X + cây con của X + chung; bỏ qua thư mục phía trên X.
  - Bấm ôn bộ S: áp hạn mức S + chung.
  - `scope=Due` và `GET Due`: chỉ áp hạn mức lượt ôn của từng bộ + chung, không áp hạn mức thư mục.
- "Đã dùng hôm nay" của một nút: số `ReviewLog` của user trong khung `ReviewDay.Window` có `StateBefore = New` (thẻ mới) hoặc `Review` (lượt ôn), với câu thuộc các bộ trong cây con của nút (bộ trùng tính 1 lần).
- Mỗi bộ thuộc đúng một đường đi trong cây phạm vi: thư mục chứa đầu tiên theo thứ tự (Depth, `FolderQuestionSets.Created`, QuestionSetId), giống `FolderReviewScope.SetIdsBySubtreeAsync`.
- Ứng viên câu ôn cho phiên: mỗi bộ tối đa `MaxCards` (50) câu đến hạn, quá hạn lâu nhất trước, gộp lại rồi sắp theo `Due`, sau đó mới qua quota.
- `PUT Limits` cho bộ không phải Quiz trả lỗi như `QuestionSetKindGuard.EnsureQuiz`. FE ẩn mục với bộ Essay.
- Frontend: chuỗi mới có ở cả `en.json` và `vn.json`. Màu chỉ dùng biến CSS. Prettier 4 dấu cách, nháy kép.
- Test functional chạy trên Ubuntu: `bash AiQuizziz/AIQuizzizz-Backend/.superpowers/sdd/2026-12-09-essay-question-set/essaytest/test.sh 'tests/Application.FunctionalTests --filter FullyQualifiedName~Review'`, chạy từ `D:/Work/AiQuizziz` (xem `vault/Cách làm/Test functional trên Ubuntu.md`; 37 test hỏng sẵn trên master ghi trong `baseline-master-failed.txt`).

## Review Focus

1. **Hạn mức 0 ở thư mục cha**, các con có hạn mức lớn: phiên thư mục cha không đưa thẻ mới nào; ôn trực tiếp bộ con thì vẫn được (thư mục cha phía trên không tính). Test ở Task 4.
2. **Bộ nằm ở hai thư mục con của cùng gốc**: chỉ trừ theo đường đầu tiên, không tính đôi thẻ, không mất thẻ. Test ở Task 2 (quota) và Task 4 (phiên).
3. **Người được chia sẻ thư mục** không bị hạn mức của chủ. Test ở Task 4.
4. **Đặt cả hai giá trị null** thì dòng bị xoá; GET sau đó trả null. Test ở Task 3.
5. **Lượt chấm hôm nay qua phiên của bộ S** trừ vào thư mục chứa S khi mở phiên thư mục. Test ở Task 4.

---

### Task 1: Bảng `ReviewLimits`

**Files:**
- Modify: `src/Domain/Entities/ReviewEntities.cs` (thêm lớp `ReviewLimit`)
- Modify: `src/Infrastructure/Data/Configurations/ReviewConfiguration.cs`
- Modify: `src/Application/Common/Interfaces/IApplicationDbContext.cs`, `src/Infrastructure/Data/ApplicationDbContext.cs`
- Create: migration `AddReviewLimit` trong `src/Infrastructure/Data/Migrations`

**Interfaces:**
- Produces: `public class ReviewLimit { Guid Id = Guid.NewGuid(); Guid UserId; Guid? FolderId; Folder? Folder; Guid? QuestionSetId; QuestionSet? QuestionSet; int? NewCardsPerDay; int? MaxReviewsPerDay; }` và `DbSet<ReviewLimit> ReviewLimits`.

- [ ] **Step 1:** Thêm entity và cấu hình:
  - bảng `ReviewLimits`;
  - unique index `(UserId, FolderId)` và `(UserId, QuestionSetId)` (Npgsql coi NULL khác nhau nên hai index độc lập không đụng nhau);
  - check constraint `CK_ReviewLimits_Target`: `("FolderId" IS NULL) <> ("QuestionSetId" IS NULL)`;
  - FK Folder, QuestionSet và User (bảng user giống các entity review khác), `OnDelete(Cascade)`.
- [ ] **Step 2:** `dotnet ef migrations add AddReviewLimit` theo `vault/Cách làm/Thêm migration.md`. Kiểm tra migration chỉ tạo bảng, index và check, không đụng bảng khác.
- [ ] **Step 3:** `dotnet build -p:SkipNSwag=True` không cảnh báo. Commit `feat: bảng hạn mức ôn tập ReviewLimits`.

### Task 2: Quota thuần `ReviewQuota`

**Files:**
- Create: `src/Application/Reviews/Limits/ReviewQuota.cs`
- Test: `tests/Application.UnitTests/Reviews/ReviewQuotaTests.cs`

**Interfaces:**
- Produces:
  - `public sealed class ReviewQuota`
    - `ReviewQuota(int globalRemaining, IReadOnlyDictionary<Guid, int> nodeRemaining)`: nút không có trong từ điển = không giới hạn;
    - `bool TryTake(IReadOnlyList<Guid> path)`: nhận nếu chung > 0 và mọi nút có giới hạn trên `path` > 0, rồi trừ 1 ở chung và các nút đó;
    - `int TakeMany(IReadOnlyList<Guid> path, int count)`: nhận `min(count, chung, min các nút trên path)`, trừ đúng số đó, trả số nhận;
    - `int GlobalRemaining { get; }`;
    - `int RemainingFor(IReadOnlyList<Guid> path)` = min(chung, các nút có giới hạn trên path).
  - Phần còn lại âm khi dựng thì coi như 0.

- [ ] **Step 1: Viết test đỏ**:
  - `TryTake_StopsWhenAnyNodeOnPathIsExhausted`: chung 10; F=2; path [F,S1] nhận 2 lần, lần 3 false; path [S2] (không qua F) vẫn true.
  - `TryTake_GlobalCapsEverything`: chung 1; không nút nào; lần 2 false.
  - `TakeMany_IsMinOfCountGlobalAndPath`: chung 30; X=25, F=10, S=40; `TakeMany([X,F,S], 15)` = 10; tiếp `TakeMany([X,S2], 20)` = 15; `GlobalRemaining` = 5.
  - `ZeroLimitBlocks`: F=0 → `TryTake([F,S])` false, `TakeMany([F,S], 5)` = 0.
  - `GreedyOrderDoesNotChangeTotal`: cùng dữ liệu, chạy `TryTake` xen kẽ hai path so với `TakeMany` từng path; tổng bằng nhau.
- [ ] **Step 2:** `dotnet test tests/Application.UnitTests --filter "FullyQualifiedName~ReviewQuota"` → FAIL (chưa có lớp).
- [ ] **Step 3:** Cài đặt `ReviewQuota`.
- [ ] **Step 4:** Chạy lại → PASS. Commit `feat: quota hạn mức ôn tập theo đường thư mục`.

### Task 3: API `GET/PUT /api/Review/Limits`

**Files:**
- Create: `src/Application/Reviews/Limits/ReviewLimitCommands.cs` (DTO, query, command, validator, handler)
- Modify: `src/Web/Endpoints/ReviewEndpoints.cs`
- Modify (nếu cần mã lỗi mới): `ErrorCodes`
- Test: `tests/Application.FunctionalTests/Reviews/ReviewLimitTests.cs`

**Interfaces:**
- Produces:
  - `ReviewLimitDto { Guid? FolderId; Guid? QuestionSetId; int? NewCardsPerDay; int? MaxReviewsPerDay }`;
  - `GetReviewLimitQuery { Guid? FolderId; Guid? QuestionSetId }` → `ReviewLimitDto` (chưa đặt thì hai giá trị null);
  - `UpdateReviewLimitCommand { Guid? FolderId; Guid? QuestionSetId; int? NewCardsPerDay; int? MaxReviewsPerDay }` → `ReviewLimitDto`;
  - endpoint `GET Limits`, `PUT Limits`.
- Luật:
  - validator: đúng một trong hai id; mỗi giá trị null hoặc 0..9999;
  - thư mục: `FolderTree.GetEffectiveShareModesAsync` có quyền (mọi mức), không thì `FOLDER_NOT_FOUND`;
  - bộ: `IQuestionSetService.GetActiveQuestionSet` + `CanUserViewQuestionSet` (không thì `QUESTION_SET_NOT_FOUND` / `COMMON_FORBIDDEN`) + `QuestionSetKindGuard.EnsureQuiz`;
  - cả hai giá trị null thì xoá dòng nếu có.

- [ ] **Step 1: Test đỏ**:
  - `Put_ThenGet_ReturnsLimit`;
  - `Put_BothNull_DeletesRow` (đếm `ReviewLimits` = 0);
  - `Put_OnSharedFolder_IsPerUser`: chủ đặt 5, người được chia sẻ GET thấy null, rồi đặt 7, chủ vẫn 5;
  - `Put_FolderWithoutAccess_Fails`;
  - `Put_EssaySet_Fails`;
  - `Put_BothIds_FailsValidation`;
  - `Put_Over9999_FailsValidation`.
  - Dữ liệu mẫu dùng helper có sẵn trong `ReviewTestData.cs`, thêm helper nếu thiếu.
- [ ] **Step 2:** Chạy `...test.sh 'tests/Application.FunctionalTests --filter FullyQualifiedName~ReviewLimitTests'` → FAIL.
- [ ] **Step 3:** Cài đặt handler + endpoint.
- [ ] **Step 4:** PASS. Commit `feat: API đặt hạn mức ôn tập cho bộ/thư mục`.

### Task 4: Áp hạn mức vào phiên ôn, `POST Counts`, `GET Due`

**Files:**
- Create: `src/Application/Reviews/Limits/ReviewLimitLoader.cs`
- Modify: `src/Application/Reviews/Queries/ReviewCountQueries.cs` (thêm `FolderReviewScope.SetPathsBySubtreeAsync`, sửa hai handler)
- Modify: `src/Application/Reviews/Queries/GetReviewSessionQuery.cs`
- Test: `tests/Application.FunctionalTests/Reviews/ReviewLimitScopeTests.cs`

**Interfaces:**
- Consumes: `ReviewQuota` (Task 2), `ReviewLimit` (Task 1), `ReviewDayState` (có sẵn).
- Produces:
  - `FolderReviewScope.SetPathsBySubtreeAsync(IApplicationDbContext, IReadOnlyCollection<Guid> folderIds, CancellationToken)` → `Dictionary<Guid, Dictionary<Guid, List<Guid>>>`: gốc → (bộ → các thư mục từ gốc tới thư mục chứa, gồm cả gốc). Thư mục chứa theo cùng thứ tự với `SetIdsBySubtreeAsync`.
  - `internal sealed class ReviewLimitLoader`:
    - `static Task<ReviewLimitLoader> LoadAsync(IApplicationDbContext, Guid userId, ReviewDayState day, IReadOnlyCollection<Guid> rootFolderIds, IReadOnlyCollection<Guid> setIds, CancellationToken)`. Một lần nạp:
      - mọi `ReviewLimits` của user;
      - lượt đã dùng hôm nay theo bộ (một truy vấn gom nhóm `ReviewLogs` join `Questions` trong `[day.StartUtc, day.EndUtc)`);
      - cây con (`SetIdsBySubtreeAsync`) của các thư mục có hạn mức;
      - `SetPathsBySubtreeAsync` của các gốc.
    - `IReadOnlyList<Guid> PathFor(Guid? rootFolderId, Guid setId)`: gốc là thư mục thì đường đi + bộ; null thì `[setId]`.
    - `(ReviewQuota New, ReviewQuota Review) QuotasFor(Guid? rootFolderId, bool includeFolderLimits)`: quota mới mỗi lần gọi. Phần còn lại của nút = hạn mức − đã dùng. Chỉ đưa vào các nút thuộc phạm vi gốc (thư mục trong cây con của gốc, nếu `includeFolderLimits`) và mọi bộ có hạn mức. Trần chung lấy từ `day.NewRemaining` / `day.ReviewRemaining`.
- Hành vi:
  - **Phiên ôn:**
    - câu Review ứng viên = mỗi bộ tối đa `MaxCards` câu đến hạn (`State == Review`, `Due < day.EndUtc`), quá hạn lâu nhất trước; gộp, sắp theo `(Due, QuestionId)`; giữ thẻ nào `TryTake(PathFor(...))` của quota Review true; dừng khi đủ `MaxCards - learning.Count`;
    - câu mới: `PickNewAsync` trả danh sách đã xếp (bỏ `.Take(take)`), mỗi thẻ qua `TryTake` của quota New tới khi đủ chỗ;
    - Due scope: `QuotasFor(null, false)`, không thẻ mới;
    - `NewRemaining`/`ReviewRemaining` trong DTO = `RemainingFor(path gốc)` của quota **trước khi** phân bổ, tức min(gốc, chung). Gốc là bộ thì path `[S]`, thư mục thì `[X]`, Due thì chỉ chung.
  - **Counts:**
    - với mỗi bộ trong `setIds`: quota mới `QuotasFor(null, false)`; New = `TakeMany([S], unstarted)`; Due = learning + `TakeMany([S], review)`;
    - với mỗi thư mục: quota mới `QuotasFor(X, true)`, duyệt bộ theo thứ tự `SetIdsBySubtreeAsync`, cộng `TakeMany(PathFor(X,S), ...)`.
  - **`GET Due`:** một quota `QuotasFor(null, false)`, cộng learning + `TakeMany([S], review)` mỗi bộ; `SetCount` = số bộ có kết quả > 0.

- [ ] **Step 1: Test đỏ** (functional; đặt giờ bằng `SetUtcNow`, tạo log hôm nay bằng cách gọi `SubmitReviewCommand` như các test review hiện có):
  - `FolderSession_RespectsChildSetNewLimit`: X chứa A (10 thẻ), B (10 thẻ); hạn mức A new=3; chung 20 → phiên X có 3 thẻ A + 10 thẻ B.
  - `FolderSession_ParentLimitCapsChildren`: X new=4, A new=10 → phiên X 4 thẻ mới.
  - `ZeroParentLimit_BlocksFolderButNotDirectSet` (Review Focus 1): F (con của X) new=0, A trong F → phiên X không có thẻ A; phiên Set A có thẻ mới.
  - `SetInTwoSubfolders_CountedOnce` (Review Focus 2): A nằm ở F1 (thêm trước) và F2 dưới X; F1 new=2, F2 new=0 → phiên X có 2 thẻ A.
  - `SharedUser_NotAffectedByOwnerLimit` (Review Focus 3).
  - `TodayLogsOfSetCountAgainstFolder` (Review Focus 5): X new=3, A trong X; chấm 2 thẻ mới qua phiên Set A → phiên X còn 1 thẻ mới.
  - `Counts_MatchSessionSizes`: cây X/F/A,B với hạn mức hỗn hợp → `POST Counts` cho X, F, A, B bằng số thẻ mới / ôn của từng phiên tương ứng (dữ liệu nhỏ hơn 50).
  - `DueScope_IgnoresFolderLimits_AppliesSetReviewLimits`: X review=1, A review=2, A có 5 câu đến hạn → phiên Due 2 câu, `GET Due` = 2; phiên X = 1.
  - `NoLimits_BehaviourUnchanged`: chạy lại các test review cũ (filter `~Review`) phải xanh.
- [ ] **Step 2:** Chạy `...test.sh 'tests/Application.FunctionalTests --filter FullyQualifiedName~ReviewLimitScopeTests'` → FAIL.
- [ ] **Step 3:** Cài đặt loader + `SetPathsBySubtreeAsync` + sửa ba handler.
- [ ] **Step 4:** Chạy filter `~Review` (cả test cũ) → PASS, không thêm test đỏ nào ngoài baseline. Commit `feat: phiên ôn và bộ đếm tôn trọng hạn mức theo bộ/thư mục`.

### Task 5: Frontend — modal "Hạn mức ôn tập"

**Files (repo Frontend, nhánh `feat/review-limits`):**
- Modify: `src/api/ApiReview.ts` (`getLimit`, `updateLimit`)
- Modify: model review (file đang chứa `ReviewCountItem`): thêm `ReviewLimit`
- Create: `src/shared/components/Review/ReviewLimitModal.vue`
- Modify: `src/views/user/folder/detail.vue` (menu thư mục: mục `review_limits`, mọi người có quyền xem đều thấy)
- Modify: `src/shared/components/Folder/FolderTile.vue` + nơi dùng (`folder/index.vue`, `folder/detail.vue`): thêm nút/mục mở modal, emit `limits`
- Modify: `src/views/user/question_sets/detail.vue` (cạnh nút Ôn tập; ẩn khi bộ là Essay)
- Modify: `src/locales/en.json`, `src/locales/vn.json` (khóa `review_limits.*`)
- Test: `src/shared/components/Review/__tests__/ReviewLimitModal.spec.ts`

**Interfaces:**
- Consumes: `GET/PUT /api/Review/Limits` (Task 3), `GET /api/Review/Settings` (có sẵn, để hiện hạn mức chung).
- Produces:
  - `ReviewLimitModal` với props `{ folderId?: string; questionSetId?: string; title: string }`, `defineExpose({ openModal })`, emit `saved`;
  - nơi gọi bắt `saved` để tải lại số đếm (`fetchFolderReviewCounts` / `loadReviewCounts`).
- Modal:
  - hai `a-input-number` (min 0, max 9999), để trống = null;
  - dòng nhắc `review_limits.global_hint` có tham số `{ new, reviews }`;
  - nút Lưu và Xoá hạn mức (gửi cả hai null).

- [ ] **Step 1: Test đỏ**:
  - mở modal gọi `getLimit` và điền sẵn giá trị;
  - xoá trắng hai ô rồi lưu gửi `{ newCardsPerDay: null, maxReviewsPerDay: null }`;
  - lưu thành công emit `saved`.
  - Mock `ApiReview` như các spec khác.
- [ ] **Step 2:** `npx vitest run src/shared/components/Review/__tests__/ReviewLimitModal.spec.ts` → FAIL.
- [ ] **Step 3:** Cài đặt modal, gắn vào ba chỗ, thêm i18n en + vn.
- [ ] **Step 4:** `npx vitest run` toàn bộ xanh; `npm run build` thành công. Commit `thêm hạn mức ôn tập cho bộ và thư mục`.

### Task 6: CHANGELOG, vault, merge, deploy

- [ ] **Step 1:** CHANGELOG `[Unreleased]` ở Backend ("Added — Hạn mức ôn tập theo bộ/thư mục": bảng, API, quy tắc phạm vi) và Frontend. Commit.
- [ ] **Step 2:** Chạy cả bộ functional một lần (`...test.sh 'tests/Application.FunctionalTests'`), so với baseline; unit test `dotnet test tests/Application.UnitTests`.
- [ ] **Step 3:** Merge `--no-ff` vào `master` ở hai repo, push. Deploy `bash deploy/deploy.sh backend frontend` (sao lưu DB trước vì có migration: `pg_dump` vào `deploy/backups/`).
- [ ] **Step 4:** Vault:
  - cập nhật `Module/Backend - Ôn tập.md` (API Limits, quy tắc phạm vi, loader/quota);
  - cập nhật `Khái niệm/FSRS và ngày ôn.md` (mục hạn mức trỏ sang);
  - cập nhật `Cách làm/Thêm migration.md` (migration mới nhất `AddReviewLimit`);
  - đổi `updated`, commit trong `vault/`.
