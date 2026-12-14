# Đánh giá chất lượng từng câu hỏi — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Nút 👍/👎 (👎 kèm lý do + ghi chú) trên từng câu/thẻ ở Ôn tập, Học, Thi thử, chi tiết bộ; lưu một dòng mỗi người mỗi câu, gắn version câu để AI sau này đọc DB và sửa câu.

**Architecture:** Backend: bảng `QuestionFeedbacks` + 2 command (lưu/bỏ) + 2 query (của mình theo lô, tổng hợp theo bộ cho người sửa được bộ) qua MediatR, nhóm minimal API `QuestionFeedback`. Frontend: một API module, một component `QuestionFeedback.vue` dùng chung, một composable nạp theo lô, gắn vào 4 màn hình.

**Tech Stack:** .NET 8 Clean Architecture (MediatR, FluentValidation, EF Core + Npgsql), Vue 3 + TS + ant-design-vue + vue-i18n, NUnit/FluentAssertions, Vitest.

**Spec:** `AIQuizzizz-Backend/docs/superpowers/specs/2026-12-15-question-feedback-design.md`

## Global Constraints

- Nhánh `feat/question-feedback` ở cả `AIQuizzizz-Backend` và `AIQuizzizz-Frontend`; xong `git merge --no-ff` vào `master`. Commit tiếng Việt: Backend tiền tố `feat:`/`fix:`, Frontend câu thường không tiền tố. KHÔNG thêm dòng `Co-Authored-By`/`Claude-Session`.
- Mỗi repo thêm mục `[Unreleased]` trong `CHANGELOG.md`.
- Backend: `TreatWarningsAsErrors`; Allman, namespace file-scoped, kiểu tường minh (không `var` trong code mới); build bằng `-p:SkipNSwag=True`. Functional test chạy trên Docker thanh-ubuntu: `bash .superpowers/sdd/2026-12-09-essay-question-set/essaytest/test.sh "tests/Application.FunctionalTests --filter 'FullyQualifiedName~QuestionFeedback'"` (từ thư mục Backend; filter có `|` phải nằm trong nháy đơn).
- Mã lý do cố định, đúng chính tả: `wrong_answer`, `bad_translation`, `ambiguous`, `typo`, `other`. Ghi chú ≤ 1000 ký tự. `Mine` tối đa 500 id.
- Chỉ câu chưa xoá, thuộc một bộ (`QuestionSetId != null`) loại `QuestionSetKind.Quiz`, mà người dùng `CanUserViewQuestionSet`. Không đòi gói trả phí.
- "Chưa xử lý" = `QuestionVersion == Question.Version` và `!Question.IsDeleted`. Không có cột trạng thái.
- Frontend: Prettier 4 dấu cách, nháy kép, rộng 100 (chỉ format file mình tạo/sửa đoạn mình viết; `learn.vue`, `test.vue`, `detail.vue` vốn chưa sạch Prettier, không format lại cả file). Chuỗi mới có key ở CẢ `src/locales/en.json` và `src/locales/vn.json`. Màu chỉ qua biến CSS. Test bằng `npx vitest run`, build `npm run build` (có `vue-tsc`).

## Review Focus

1. Người xem bộ Public (không phải chủ) chấm được, nhưng gọi Summary bị từ chối → test ở Task 2.
2. Chấm rồi chủ sửa câu (version tăng) → `Mine` trả `isOutdated = true`, Summary không đếm nữa → test ở Task 2.
3. Bấm lưu hai lần liên tiếp / đổi 👍 sang 👎 → vẫn đúng một dòng, lý do của lần 👎 không còn khi quay về 👍 → test ở Task 1.
4. Câu đã xoá mềm hoặc câu bản sao trong bài thi (`QuestionSetId = null`) hoặc bộ tự luận → từ chối với `QUESTION_FEEDBACK_NOT_ALLOWED` → test ở Task 1.
5. Màn hình 390px: popover lý do không tràn ngang, nút bấm được → kiểm bằng ảnh chụp ở Task 4 và Task 5.

---

### Task 1: Backend — bảng và lưu/bỏ đánh giá (model: opus)

**Files:**
- Create: `src/Domain/Entities/QuestionFeedback.cs`
- Create: `src/Domain/Constants/QuestionFeedbackReasons.cs`
- Modify: `src/Domain/Constants/ErrorCodes.cs` (thêm `QUESTION_FEEDBACK_NOT_ALLOWED`)
- Modify: `src/Application/Common/Interfaces/IApplicationDbContext.cs`, `src/Infrastructure/Data/ApplicationDbContext.cs` (`DbSet<QuestionFeedback> QuestionFeedbacks`)
- Create: `src/Infrastructure/Data/Configurations/QuestionFeedbackConfiguration.cs`
- Create: migration `AddQuestionFeedback` trong `src/Infrastructure/Data/Migrations` (xem vault `Cách làm/Thêm migration.md`)
- Create: `src/Application/QuestionFeedbacks/QuestionFeedbackDto.cs`, `UpsertQuestionFeedbackCommand.cs`, `DeleteQuestionFeedbackCommand.cs`
- Test: `tests/Application.FunctionalTests/QuestionFeedbacks/UpsertQuestionFeedbackTests.cs`

**Interfaces:**
- Produces:
  - `class QuestionFeedback : BaseAuditableEntity { Guid Id; Guid QuestionId; Guid UserId; int QuestionVersion; bool IsPositive; List<string> Reasons = new(); string? Note; Question? Question }` (namespace `CleanArchitectureBase.Domain.Entities`).
  - `static class QuestionFeedbackReasons { const string WrongAnswer = "wrong_answer", BadTranslation = "bad_translation", Ambiguous = "ambiguous", Typo = "typo", Other = "other"; static readonly IReadOnlySet<string> All }`.
  - `class QuestionFeedbackDto { Guid QuestionId; bool IsPositive; List<string> Reasons; string? Note; int QuestionVersion; bool IsOutdated; DateTimeOffset LastModified }` trong `CleanArchitectureBase.Application.QuestionFeedbacks`.
  - `[Authorize] class UpsertQuestionFeedbackCommand : IRequest<QuestionFeedbackDto> { Guid QuestionId; bool IsPositive; List<string>? Reasons; string? Note }`.
  - `[Authorize] class DeleteQuestionFeedbackCommand : IRequest { Guid QuestionId }`.

- [ ] **Step 1: Viết test thất bại** — `UpsertQuestionFeedbackTests : BaseTestFixture`, tạo bộ Quiz + câu theo mẫu `CreateSetAsync` trong `tests/Application.FunctionalTests/EssaySets/EssayKindGuardTests.cs` (thêm tham số visibility). Các test:
  - `Upsert_Negative_SavesReasonsNoteAndVersion`: chủ bộ gửi `{ IsPositive=false, Reasons=["wrong_answer","typo","typo"], Note="  sai nghĩa  " }` → trả `IsPositive=false`, `Reasons` = `["wrong_answer","typo"]`, `Note="sai nghĩa"`, `QuestionVersion` = version câu, `IsOutdated=false`; DB có đúng 1 dòng với `UserId` = người gửi.
  - `Upsert_Twice_KeepsOneRow_PositiveClearsReasons`: gửi 👎 có lý do rồi 👍 → `CountAsync<QuestionFeedback>() == 1`, dòng có `IsPositive=true`, `Reasons` rỗng, `Note` giữ theo lần gửi sau (null nếu không gửi).
  - `Upsert_PublicSetViewer_Allowed` và `Upsert_PrivateSetStranger_Rejected` (người dùng thứ hai `RunAsDefaultUserAsync(1)`): Public → lưu được; Private không chia sẻ → `ErrorCodeException` có key `QUESTION_FEEDBACK_NOT_ALLOWED`.
  - `Upsert_DeletedOrCopyOrEssay_Rejected`: câu `IsDeleted=true`; câu `QuestionSetId=null`; câu trong bộ `Kind=Essay` → đều `QUESTION_FEEDBACK_NOT_ALLOWED`.
  - `Upsert_InvalidInput_Rejected`: lý do `"bad"` → `ValidationException`; 👍 kèm lý do → `ValidationException`; Note 1001 ký tự → `ValidationException`.
  - `Delete_RemovesOwnRowOnly`: hai người cùng chấm một câu Public, người 1 xoá → còn 1 dòng (của người 2); xoá khi chưa có dòng không lỗi.
- [ ] **Step 2: Chạy, xác nhận thất bại** (lỗi biên dịch vì chưa có kiểu) bằng `dotnet build tests/Application.FunctionalTests -p:SkipNSwag=True`.
- [ ] **Step 3: Cài đặt** entity, hằng lý do, mã lỗi, DbSet, cấu hình (`HasKey(Id)`, `HasIndex(QuestionId, UserId).IsUnique()`, `Reasons` kiểu `text[]` qua Npgsql, `Note` max 1000, FK `Question` cascade, FK `User` (`HasOne<User>().WithMany().HasForeignKey(UserId)`) cascade — theo mẫu `ReviewConfiguration.cs`), migration, validator (FluentValidation: lý do ∈ `All`; lý do rỗng khi `IsPositive`; `Note` ≤ 1000; `QuestionId` không rỗng), handler: lấy câu kèm `QuestionSet`, kiểm điều kiện ở Global Constraints bằng `IQuestionSetService.CanUserViewQuestionSet(userId, set)`, upsert theo (QuestionId, UserId), `QuestionVersion = question.Version`, lý do distinct, `Note` trim → null nếu rỗng.
- [ ] **Step 4: Chạy test trên Ubuntu**, mong đợi tất cả PASS: `bash .superpowers/sdd/2026-12-09-essay-question-set/essaytest/test.sh "tests/Application.FunctionalTests --filter 'FullyQualifiedName~QuestionFeedback'"`.
- [ ] **Step 5: Commit** `feat: bảng đánh giá chất lượng câu hỏi, lưu và bỏ đánh giá`.

### Task 2: Backend — truy vấn và endpoint (model: sonnet)

**Files:**
- Create: `src/Application/QuestionFeedbacks/GetMyQuestionFeedbackQuery.cs`, `GetQuestionSetFeedbackSummaryQuery.cs`
- Create: `src/Web/Endpoints/QuestionFeedbackEndpoints.cs` (mẫu `CommentEndpoints.cs`, `EndpointGroupBase`, trả `ApiResponse` qua `.ToOk()`)
- Modify: `CHANGELOG.md`
- Test: `tests/Application.FunctionalTests/QuestionFeedbacks/QuestionFeedbackQueryTests.cs`

**Interfaces:**
- Consumes: Task 1 (`QuestionFeedback`, `QuestionFeedbackDto`, các command, `QUESTION_FEEDBACK_NOT_ALLOWED`).
- Produces:
  - `[Authorize] GetMyQuestionFeedbackQuery : IRequest<List<QuestionFeedbackDto>> { List<Guid> QuestionIds }` — validator `QuestionIds` không null, ≤ 500.
  - `class QuestionFeedbackSummaryDto { Guid QuestionId; int OpenDown; int OpenUp }`; `[Authorize] GetQuestionSetFeedbackSummaryQuery : IRequest<List<QuestionFeedbackSummaryDto>> { Guid QuestionSetId }`.
  - Route (nhóm `/api/QuestionFeedback`): `PUT {questionId}` body `{ isPositive, reasons, note }` → `QuestionFeedbackDto`; `DELETE {questionId}`; `GET Mine?questionIds=..&questionIds=..` → `List<QuestionFeedbackDto>`; `GET QuestionSet/{questionSetId}/Summary` → `List<QuestionFeedbackSummaryDto>`.

- [ ] **Step 1: Viết test thất bại**:
  - `Mine_ReturnsOnlyOwnRows_WithOutdatedFlag`: người 1 và 2 cùng chấm câu A; người 1 chấm câu B; tăng `Version` của câu A (cập nhật `DataJson` qua `UpdateAsync` để interceptor tăng version) → `Mine([A,B,C])` của người 1 trả 2 phần tử, A có `IsOutdated=true`, B `false`; không có dòng của người 2.
  - `Mine_TooManyIds_Rejected`: 501 id → `ValidationException`.
  - `Summary_CountsOpenOnly_ForEditor`: 2 người 👎 câu A, 1 người 👍 câu B, 1 người 👎 câu C rồi C bị sửa (version tăng) → chủ bộ nhận `[{A, OpenDown=2, OpenUp=0}, {B, 0, 1}]`, không có C.
  - `Summary_NonEditor_Rejected`: người xem bộ Public (không phải chủ/Editor) → `QUESTION_FEEDBACK_NOT_ALLOWED`.
  - `Summary_ExcludesDeletedQuestions`: câu bị `IsDeleted=true` không xuất hiện.
- [ ] **Step 2: Chạy, xác nhận thất bại** (biên dịch).
- [ ] **Step 3: Cài đặt** hai query (Summary kiểm `IQuestionSetService.CanUserEditQuestionSet(userId, questionSetId)`; chỉ câu thuộc bộ, chưa xoá, chỉ dòng có `QuestionVersion == q.Version`; bỏ câu có cả hai số 0) và endpoint (route trên; `PUT`/`DELETE` gán `QuestionId` từ route vào command).
- [ ] **Step 4: Chạy test** `--filter 'FullyQualifiedName~QuestionFeedback'` → PASS; `dotnet build src/Web -p:SkipNSwag=True` → 0 lỗi.
- [ ] **Step 5: CHANGELOG** mục `### Added — Đánh giá chất lượng câu hỏi` (bảng, 4 API, quy tắc "chưa xử lý"), commit `feat: API đánh giá chất lượng câu hỏi`.

### Task 3: Frontend — API, component, composable (model: sonnet)

**Files:**
- Create: `src/api/ApiQuestionFeedback.ts` (mẫu `src/api/ApiComment.ts`)
- Create: `src/models/questionFeedback.ts`
- Create: `src/shared/composables/useQuestionFeedback.ts`
- Create: `src/shared/components/Questions/QuestionFeedback.vue`
- Modify: `src/locales/en.json`, `src/locales/vn.json` (khối `question_feedback`)
- Test: `src/shared/components/Questions/__tests__/QuestionFeedback.spec.ts`, `src/shared/composables/__tests__/useQuestionFeedback.spec.ts`

**Interfaces:**
- Consumes: route của Task 2.
- Produces:
  - `type FeedbackReason = "wrong_answer" | "bad_translation" | "ambiguous" | "typo" | "other"`; `const FEEDBACK_REASONS: FeedbackReason[]` (đúng thứ tự trên); `interface QuestionFeedback { questionId: string; isPositive: boolean; reasons: FeedbackReason[]; note: string | null; questionVersion: number; isOutdated: boolean }`; `interface QuestionFeedbackSummary { questionId: string; openDown: number; openUp: number }`.
  - `ApiQuestionFeedback`: `save(questionId: string, body: { isPositive: boolean; reasons: FeedbackReason[]; note: string | null })`, `remove(questionId: string)`, `mine(questionIds: string[])`, `summary(questionSetId: string)` (trả promise axios như các module khác; dữ liệu ở `result.data.data`).
  - `useQuestionFeedback()` → `{ byId: Ref<Record<string, QuestionFeedback | null>>; load(questionIds: string[]): Promise<void>; set(questionId: string, value: QuestionFeedback | null): void }` — `load` chỉ gọi cho id chưa có trong `byId`, chia lô ≤ 500, lỗi mạng thì bỏ qua (không hiện lỗi), id không có đánh giá ghi `null`.
  - `<QuestionFeedback :question-id :feedback @change="(value: QuestionFeedback | null) => …" />` — `feedback` có `isOutdated=true` hiển thị như chưa chấm.
- Khoá i18n (cả `en` và `vn`): `question_feedback.good` (Câu tốt / Good question), `.bad` (Cần sửa / Needs fixing), `.reasons.wrong_answer` (Sai đáp án), `.reasons.bad_translation` (Dịch sai / thiếu nghĩa), `.reasons.ambiguous` (Câu mơ hồ), `.reasons.typo` (Lỗi chính tả), `.reasons.other` (Khác), `.note_placeholder` (Ghi chú cho lần sửa (không bắt buộc)), `.save` (Lưu), `.remove` (Bỏ đánh giá), `.outdated` (Bạn đã chấm bản trước của câu này), `.saved` (Đã lưu đánh giá), `.error` (Không lưu được đánh giá), `.need_fix_filter` (Cần sửa), `.open_down` (`{count}` người thấy cần sửa).

- [ ] **Step 1: Viết test thất bại** (mock `ApiQuestionFeedback` bằng `vi.mock`, mount với ant-design-vue + i18n như các spec sẵn có, ví dụ `src/shared/components/Folder/__tests__/FolderTile.spec.ts`):
  - bấm 👍 khi chưa chấm → gọi `save(id, { isPositive: true, reasons: [], note: null })`, phát `change` với dữ liệu trả về.
  - bấm 👍 khi đang 👍 (không outdated) → gọi `remove(id)`, phát `change(null)`.
  - bấm 👎 → hiện 5 lý do; chọn `wrong_answer`, nhập ghi chú, bấm Lưu → `save(id, { isPositive: false, reasons: ["wrong_answer"], note: "…" })`.
  - `feedback.isOutdated = true` → cả hai nút không ở trạng thái đã chọn.
  - composable: `load(["a","b"])` gọi `mine` một lần; gọi lại `load(["a","c"])` chỉ hỏi `["c"]`; id không có trong kết quả thành `null`.
- [ ] **Step 2: `npx vitest run src/shared/components/Questions/__tests__/QuestionFeedback.spec.ts src/shared/composables/__tests__/useQuestionFeedback.spec.ts`** → FAIL.
- [ ] **Step 3: Cài đặt.** Nút icon nhỏ (vùng bấm ≥ 32px), trạng thái chọn tô bằng biến CSS (`--main-color` cho 👍, màu nguy hiểm sẵn có cho 👎); 👎 mở `a-popover` (trigger click, `placement` tự lật, `max-width: min(320px, calc(100vw - 32px))`) gồm `a-checkable-tag` cho lý do, `a-textarea` (`maxlength=1000`, `auto-size`), nút Lưu và (nếu đang 👎) Bỏ đánh giá; khoá nút khi đang gửi; `message.error(t("question_feedback.error"))` khi lỗi.
- [ ] **Step 4: Chạy lại test** → PASS; `npx vitest run` toàn bộ xanh.
- [ ] **Step 5: Commit** `thêm component đánh giá chất lượng câu hỏi`.

### Task 4: Frontend — gắn vào Ôn tập, Học, Thi thử (model: sonnet)

**Files:**
- Modify: `src/views/user/review/index.vue` (hiện khi `showing.revealed` với flashcard, hoặc sau khi trả lời câu trắc nghiệm; gần các nút chấm điểm)
- Modify: `src/views/user/question_sets/learn.vue` (sau khi câu hiện tại đã trả lời, cạnh nút mở bình luận)
- Modify: `src/views/user/question_sets/test.vue` (chỉ khi `isSubmitted`, trong khối xem từng câu)
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: Task 3 (`QuestionFeedback.vue`, `useQuestionFeedback`).

- [ ] **Step 1:** Mỗi trang dùng một `useQuestionFeedback()`; gọi `load(ids)` khi đã có danh sách câu (Ôn tập: id các thẻ trong phiên; Học: id câu của lượt học; Thi thử: sau khi nộp, id các câu đề), truyền `byId[question.id]` vào component, `@change` gọi `set`.
- [ ] **Step 2:** `npx vitest run` xanh; `npm run build` xanh.
- [ ] **Step 3:** Chụp màn hình bằng headless Chrome + API giả (cách trong vault `Bẫy/Frontend - Bẫy CSS và bố cục.md`): Ôn tập đã lật thẻ, Học sau khi trả lời, Thi thử sau khi nộp; mỗi trang ở 1366px và 390px, có một ảnh popover 👎 mở ở 390px. Popover không tràn ngang, nút không đè nội dung.
- [ ] **Step 4:** CHANGELOG `### Added — Đánh giá chất lượng câu hỏi` (3 màn hình), commit `gắn nút đánh giá chất lượng vào ôn tập, học và thi thử`.

### Task 5: Frontend — chi tiết bộ: nút, số 👎, lọc "Cần sửa" (model: sonnet)

**Files:**
- Modify: `src/views/user/question_sets/detail.vue` (danh sách `.preview-question-item`, quyền `permission.canEdit`)
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: Task 3 (`ApiQuestionFeedback.summary`, component, composable).

- [ ] **Step 1:** Mỗi câu trong danh sách có `<QuestionFeedback>`. Nếu `permission.canEdit`: gọi `summary(questionSetId)`, hiện huy hiệu `t("question_feedback.open_down", { count })` trên câu có `openDown > 0`, và một nút bật/tắt "Cần sửa" (`question_feedback.need_fix_filter`) cạnh tiêu đề danh sách chỉ hiện các câu có `openDown > 0` (giữ thứ tự). Sau khi chính mình chấm/bỏ, cập nhật số đếm tại chỗ (cộng/trừ 1 phần của mình) — không cần gọi lại API.
- [ ] **Step 2:** `npx vitest run` + `npm run build` xanh.
- [ ] **Step 3:** Chụp chi tiết bộ (chủ bộ, có 2 câu bị 👎) ở 1366px và 390px, cả khi bật lọc.
- [ ] **Step 4:** CHANGELOG thêm dòng chi tiết bộ, commit `chi tiết bộ hiện số câu cần sửa và bộ lọc`.

### Sau các task (controller làm)

- Merge `feat/question-feedback` vào `master` ở hai repo, deploy `backend` rồi `frontend` (`bash deploy/deploy.sh backend frontend`), kiểm `/health` và các đường dẫn 200, push hai repo.
- Vault: thêm ghi chú module (bảng, API, quy tắc chưa xử lý, câu SQL cho AI trong spec), commit trong `vault/`.
- Nhờ người dùng thử chấm một thẻ trên production.
