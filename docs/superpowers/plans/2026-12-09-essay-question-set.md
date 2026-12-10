# Bộ câu hỏi tự luận + ảnh WebP — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Thêm bộ câu hỏi tự luận (mỗi tài khoản một câu trả lời, đọc ẩn danh bài người khác, nội dung PlainText/Markdown/Html có ảnh) dùng chung bảng `QuestionSet`/`Question`/`UserQuestionSetHistory`, và chuyển mọi ảnh sang WebP.

**Architecture:** Tách ở mức bộ bằng `QuestionSet.Kind` (`Quiz`/`Essay`); luồng trắc nghiệm cũ lọc hoặc từ chối bộ `Essay`. API riêng `EssaySets` (MediatR, thư mục `src/Application/EssaySets`). Ảnh trong nội dung là tham chiếu `media:<guid>`; Backend trả nội dung gốc kèm bản đồ `media` (guid → presigned URL), Frontend thay khi hiển thị/soạn. MediaAI lưu WebP; ảnh JPEG cũ được chuyển bằng job Hangfire của Backend gọi MediaAI.

**Tech Stack:** .NET 8 (MediatR, FluentValidation, EF Core + PostgreSQL, Hangfire, NUnit + Testcontainers), Vue 3 + TS + ant-design-vue + TipTap 2 + vitest, Python FastAPI + Pillow.

**Spec:** `AIQuizzizz-Backend/docs/superpowers/specs/2026-12-09-essay-question-set-design.md`

## Global Constraints

- Repo: `AIQuizzizz-Backend` (nhánh `feat/essay-question-set`, đã có), `AIQuizzizz-Frontend` và `AIQuizzizz-MediaAI` (MediaAI không có git: sửa trực tiếp). Frontend tạo nhánh `feat/essay-question-set`. Xong: `git merge --no-ff` vào `master`. Không thêm dòng `Co-Authored-By`/`Claude-Session`. Không push.
- Commit: Backend tiền tố `feat:`/`fix:` tiếng Việt; Frontend câu thường không tiền tố.
- Backend: `TreatWarningsAsErrors`; khai báo kiểu tường minh (không `var` ở code mới), Allman, namespace file-scoped. Build nhanh: `dotnet build -p:SkipNSwag=True`.
- Enum lưu DB dạng chuỗi (như `VisibilityMode`). `QuestionType.Essay` thêm **cuối** enum.
- Giới hạn: nội dung câu hỏi và câu trả lời ≤ 20000 ký tự; tên bộ ≤ 200; mô tả ≤ 500; phân trang câu trả lời 20/trang, mới nhất trước, bài của mình ghim đầu.
- Ẩn danh: không DTO nào của khu tự luận chứa `UserId`, tên, avatar, `CreatedBy`, `LastModifiedBy` của người trả lời.
- Ảnh: tham chiếu `media:<guid>` (guid dạng 36 ký tự có gạch). Markdown `![](media:<guid>)`, Html `<img src="media:<guid>">`, PlainText là một dòng riêng `![](media:<guid>)`. Quyền upload giữ theo gói (`CanUploadImage`).
- WebP: chất lượng mặc định 80 (`WEBP_QUALITY`), khung tối đa 1920×1080, giữ trong suốt, key `img/<id>.webp`, content-type `image/webp`. Thumbnail video giữ `vid/<id>.jpg`.
- Frontend: Prettier 4 dấu cách, nháy kép, rộng 100; chuỗi mới có key ở cả `src/locales/en.json` và `src/locales/vn.json` (mã lỗi trong mục `ERROR_CODE`); màu dùng biến CSS; test bằng `npx vitest run <file>`; `npm run build` phải qua (vue-tsc).
- Gói mới được duyệt: chỉ `@tiptap/extension-image` bản 2.x khớp TipTap 2.23. Không cài gói nào khác (MediaAI test dùng `unittest` của Python, không cài pytest).
- Ghi `CHANGELOG.md` mục `[Unreleased]` ở Backend, Frontend, MediaAI.

## Review Focus

1. **Hai request "trả lời" gửi cùng lúc** (bấm đúp): phải còn đúng một bài và request thứ hai nhận `ESSAY_ALREADY_ANSWERED`, không phải lỗi 500. Test trong Task 6.
2. **Sửa bài/câu hỏi giữ nguyên ảnh của người khác**: chủ bộ sửa câu hỏi do cộng tác viên chèn ảnh, hoặc người dùng sửa bài có ảnh cũ; ảnh đã có trong nội dung trước phải được chấp nhận dù không phải của người sửa. Test trong Task 3.
3. **Ảnh đã bị xoá/vi phạm vẫn còn tham chiếu trong nội dung**: hiển thị không được vỡ (ảnh biến mất, chữ còn); bản đồ `media` không chứa guid đó. Test trong Task 3 (Backend) và Task 10 (Frontend).
4. **Người dùng gỡ hết nội dung chỉ còn ảnh, hoặc chỉ khoảng trắng**: câu trả lời rỗng/chỉ khoảng trắng bị từ chối; chỉ có ảnh thì hợp lệ. Test trong Task 6.
5. **Bộ Private bị đổi quyền sau khi đã có câu trả lời**: người không còn quyền xem bộ không đọc/sửa/xoá được gì (kể cả bài của mình qua `Answers/Mine`). Test trong Task 6.

---

## Backend (`AIQuizzizz-Backend`)

### Task 1: Mô hình dữ liệu + migration

**Files:**
- Modify: `src/Domain/Entities/QuestionEntities.cs` (enum `QuestionType`, `QuestionSet`, `UserQuestionSetHistory`; thêm enum `QuestionSetKind`)
- Modify: `src/Infrastructure/Data/Configurations/DataConfiguration.cs` (`QuestionSetConfiguration`, `UserQuestionSetHistoryConfiguration`)
- Create: migration `src/Infrastructure/Data/Migrations/<timestamp>_EssayQuestionSet.cs` (+ Designer, snapshot)
- Modify: `src/Domain/Constants/ErrorCodes.cs`
- Test: `tests/Application.FunctionalTests/EssaySets/EssayDataModelTests.cs`

**Interfaces:**
- Produces:
  - `public enum QuestionSetKind { Quiz = 0, Essay = 1 }`; `QuestionSet.Kind` (mặc định `Quiz`, lưu chuỗi, cột not null default `'Quiz'`).
  - `QuestionType.Essay` (cuối enum).
  - `UserQuestionSetHistory.AnswerText` (`string?`, kiểu `text`), `AnswerFormat` (`TextFormat?`, lưu chuỗi), `AnswerEditedAt` (`DateTimeOffset?`: chỉ gán khi chính người viết sửa; không dùng `LastModified` để tránh "đã sửa" khi hệ thống gỡ ảnh vi phạm).
  - Mã lỗi: `QUESTION_SET_KIND_NOT_SUPPORTED`, `ESSAY_ALREADY_ANSWERED`, `ESSAY_ANSWER_NOT_FOUND`, `ESSAY_QUESTION_NOT_FOUND`, `ESSAY_MEDIA_NOT_ALLOWED`.

- [ ] **Step 1: Viết test lỗi** `EssayDataModelTests`:
  - `ShouldPersistEssayKindAndAnswer`: thêm `QuestionSet { Kind = QuestionSetKind.Essay }`, `Question { Type = QuestionType.Essay, TextFormat = TextFormat.Markdown }`, `UserQuestionSetHistory { IsCorrect = true, AnswerText = "abc", AnswerFormat = TextFormat.PlainText }`; đọc lại → `Kind == Essay`, `AnswerText == "abc"`, `AnswerFormat == PlainText`, `AnswerEditedAt == null`.
  - `ExistingSetsDefaultToQuiz`: `QuestionSet` tạo không gán `Kind` → đọc lại `Kind == Quiz`.
- [ ] **Step 2: Chạy** `dotnet test tests/Application.FunctionalTests --filter "FullyQualifiedName~EssayDataModelTests"` → FAIL (không biên dịch được).
- [ ] **Step 3: Thêm entity/enum/config/mã lỗi**, tạo migration: `dotnet ef migrations add EssayQuestionSet -p src/Infrastructure -s src/Web -o Data/Migrations`. Kiểm tra migration chỉ thêm 4 cột (`QuestionSets.Kind` default `'Quiz'`, `UserQuestionSetHistories.AnswerText/AnswerFormat/AnswerEditedAt`).
- [ ] **Step 4: Chạy lại test** → PASS. Chạy thêm `--filter "FullyQualifiedName~QuestionSets"` → toàn bộ PASS (không phá test cũ).
- [ ] **Step 5: Commit** `feat: thêm Kind cho bộ câu hỏi, loại câu Essay và cột câu trả lời tự luận`

### Task 2: Chặn bộ tự luận khỏi luồng trắc nghiệm

**Files:**
- Create: `src/Application/QuestionSets/QuestionSetKindGuard.cs`
- Modify (lọc `Kind == QuestionSetKind.Quiz` trong truy vấn danh sách): `SearchPublicQuestionSetQuery.cs`, `SearchOwnAndSharedQuestionSetQuery.cs`, `SearchRecentQuestionSetQuery.cs`, `src/Application/Classes/SearchQuestionSetQuery.cs`, `src/Application/Extension/GetRecentFlashcardsQuery.cs`, `src/Application/Extension/Settings.cs` (nếu liệt kê bộ)
- Modify (gọi guard, từ chối bộ `Essay`): `UpdateQuestionSetHistory.cs`, `ResetQuestionSetHistoryCommand.cs`, `GetQuestionSetLearnQuestionsQuery.cs`, `GetQuestionSetQuestionsQuery.cs`, `GetQuestionSetQuestionsForEditQuery.cs`, `GetQuestionSetQuestionsForCopyQuery.cs`, `GetTestFromQuestionSetQuery.cs`, `GetTypeOfQuestionInQuestionSetQuery.cs`, `UpdateQuestionSetCommand.cs`, `CreateRatingCommand.cs`, `QuestionJson/QuestionJsonCommands.cs` (export), `AddQuestionSetToClassCommand.cs`, `AddQuestionSetToFolderCommand.cs`, `src/Application/Tests/CreateTestCommand.cs`, `UpdateTestCommand.cs` (nguồn câu hỏi từ bộ), `src/Application/AiGenerate/GenerateQuestionWithAiCommand.cs` (khi ghi vào bộ có sẵn), `src/Application/Extension/CaptureFlashcardCommand.cs`, xuất PDF trong `src/Application/Pdf` (nếu nhận `questionSetId`)
- Test: `tests/Application.FunctionalTests/EssaySets/EssayKindGuardTests.cs`

**Interfaces:**
- Produces: `public static class QuestionSetKindGuard { public static void EnsureQuiz(QuestionSet set); public static void EnsureEssay(QuestionSet set); }` — ném `ErrorCodeException(ErrorCodes.QUESTION_SET_KIND_NOT_SUPPORTED)`.
- Người làm rà `grep -rn "QuestionSets" src/Application` và áp dụng cho mọi chỗ liệt kê/dùng bộ theo cùng nguyên tắc; chỗ nào bỏ qua thì ghi lý do trong commit message.
- Lưu ý: validator `CreateUpdateQuestionDto` đã chỉ cho 5 loại cũ, nên tạo/sửa/nhập câu trắc nghiệm loại `Essay` đã bị chặn — không sửa.

- [ ] **Step 1: Viết test lỗi** `EssayKindGuardTests` (mỗi test tạo một bộ `Essay` public có 1 câu `Essay`):
  - `SearchPublic_ExcludesEssaySets`, `SearchOwnAndShared_ExcludesEssaySets`, `SearchRecent_ExcludesEssaySets` → kết quả không chứa id bộ `Essay`.
  - `UpdateLearnHistory_RejectsEssaySet`, `ResetLearnHistory_RejectsEssaySet`, `LearnQuestions_RejectsEssaySet`, `AddToClass_RejectsEssaySet`, `AddToFolder_RejectsEssaySet`, `CreateRating_RejectsEssaySet` → `ErrorCodeException` có key `QUESTION_SET_KIND_NOT_SUPPORTED`.
  - `ResetLearnHistory_KeepsEssayAnswers`: gọi reset trên bộ `Essay` (bị từ chối) → dòng history của câu `Essay` vẫn còn.
- [ ] **Step 2: Chạy** `dotnet test tests/Application.FunctionalTests --filter "FullyQualifiedName~EssayKindGuardTests"` → FAIL.
- [ ] **Step 3: Viết `QuestionSetKindGuard`, thêm bộ lọc/guard** vào các file trên.
- [ ] **Step 4: Chạy** test mới → PASS; chạy toàn bộ `dotnet test tests/Application.FunctionalTests` → PASS.
- [ ] **Step 5: Commit** `feat: chặn bộ tự luận khỏi các luồng trắc nghiệm`

### Task 3: Tham chiếu ảnh trong nội dung

**Files:**
- Create: `src/Application/EssaySets/Media/MediaRefs.cs`
- Create: `src/Application/EssaySets/Media/EssayMediaService.cs` (interface + implementation trong Application, đăng ký ở `src/Application/DependencyInjection.cs`)
- Test: `tests/Application.UnitTests/EssaySets/MediaRefsTests.cs`, `tests/Application.FunctionalTests/EssaySets/EssayMediaServiceTests.cs`

**Interfaces:**
- Produces:
  - `public static class MediaRefs`:
    - `IReadOnlyList<Guid> Extract(string? content)` — mọi guid trong `media:<guid>` (không phân biệt hoa thường, không trùng, giữ thứ tự xuất hiện).
    - `string Strip(string content, Guid mediaId)` — bỏ `![...](media:<id>)`, thẻ `<img ... src="media:<id>" ...>`, rồi mọi `media:<id>` còn sót.
  - `public interface IEssayMediaService`:
    - `Task EnsureAllowedAsync(string? newContent, string? previousContent, Guid userId, CancellationToken ct)` — mỗi guid mới phải là `Media` loại ảnh, chưa xoá, không `Violated`, và (`OwnerId == userId` **hoặc** guid có trong `previousContent`). Sai → `ErrorCodeException(ESSAY_MEDIA_NOT_ALLOWED)`.
    - `Task<Dictionary<Guid, string>> BuildUrlMapAsync(IEnumerable<string?> contents, CancellationToken ct)` — guid hợp lệ (chưa xoá, không `Violated`) → `MediaKeys.SignedUrl(MediaKeys.MainKey(id, MediaType.Image), MediaKeys.ImageTtl)`; guid không hợp lệ không có trong map.

- [ ] **Step 1: Viết test lỗi** `MediaRefsTests`:
  - `Extract_FindsMarkdownHtmlAndPlainRefs` với `"a ![](media:{g1})\n<img src=\"media:{g2}\">\n![](MEDIA:{g1})"` → `[g1, g2]`.
  - `Extract_IgnoresInvalidGuid` `"media:123"` → rỗng.
  - `Strip_RemovesMarkdownImage` `"x ![](media:{g1}) y"` → `"x  y"`.
  - `Strip_RemovesHtmlImg` `"<p>a<img src=\"media:{g1}\" alt=\"\">b</p>"` → `"<p>ab</p>"`.
  - `Strip_KeepsOtherRefs` (g1, g2 → strip g1 → còn g2).
- [ ] **Step 2: Viết test lỗi** `EssayMediaServiceTests`:
  - `EnsureAllowed_AcceptsOwnImage`, `EnsureAllowed_RejectsOthersImage` (`ESSAY_MEDIA_NOT_ALLOWED`), `EnsureAllowed_AcceptsOthersImageAlreadyInPreviousContent`, `EnsureAllowed_RejectsViolatedOrDeleted`.
  - `BuildUrlMap_SkipsDeletedAndViolated`: 3 ảnh (1 hợp lệ, 1 `IsDeleted`, 1 `Violated`) → map có đúng 1 key, URL chứa `img/{id}.webp`.
- [ ] **Step 3: Chạy** `dotnet test tests/Application.UnitTests --filter "FullyQualifiedName~MediaRefsTests"` và functional `--filter "FullyQualifiedName~EssayMediaServiceTests"` → FAIL.
- [ ] **Step 4: Cài đặt** `MediaRefs` (regex `media:([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})`) và `EssayMediaService`. (Test URL `.webp` sẽ PASS sau Task 8; trong lúc chờ, assert chỉ `ContainKey`, Task 8 thêm assert `.webp`.)
- [ ] **Step 5: Chạy lại** → PASS. **Commit** `feat: kiểm tra và ký URL ảnh tham chiếu trong nội dung tự luận`

### Task 4: CRUD bộ tự luận

**Files:**
- Create: `src/Application/EssaySets/Commands/CreateEssaySetCommand.cs`, `UpdateEssaySetCommand.cs`, `DeleteEssaySetCommand.cs`
- Create: `src/Application/EssaySets/Queries/SearchEssaySetsQuery.cs`, `GetEssaySetDetailQuery.cs`
- Create: `src/Application/EssaySets/Dtos/EssaySetDtos.cs`
- Create: `src/Web/Endpoints/EssaySetEndpoints.cs`
- Test: `tests/Application.FunctionalTests/EssaySets/EssaySetCrudTests.cs`

**Interfaces:**
- Consumes: `QuestionSetKindGuard.EnsureEssay`, `IQuestionSetService.CanUserViewQuestionSet/CanUserEditQuestionSet/CanUserDeleteQuestionSet`, `IEssayMediaService.BuildUrlMapAsync`.
- Produces:
  - `CreateEssaySetCommand { string? Name; string? Description; QuestionSetVisibilityMode VisibilityMode } : IRequest<Guid>` — tạo `QuestionSet { Kind = Essay, QuestionCount = 0 }` + `QuestionSetUser Owner`. Cho phép tạo bộ rỗng.
  - `UpdateEssaySetCommand { Guid EssaySetId; string? Name; string? Description; QuestionSetVisibilityMode VisibilityMode } : IRequest<Guid>`
  - `DeleteEssaySetCommand { Guid EssaySetId } : IRequest<Guid>` — xoá mềm như `DeleteQuestionSetCommand`.
  - `SearchEssaySetsQuery { string? Keyword; EssaySetScope Scope (Public | Mine); int PageNumber = 1; int PageSize = 20 } : IRequest<PaginatedList<EssaySetListItemDto>>`; `Mine` = sở hữu hoặc được chia sẻ.
  - `EssaySetListItemDto { Guid Id; string Name; string? Description; string VisibilityMode; int QuestionCount; int AnsweredCount; DateTimeOffset Created }` (`AnsweredCount` = số câu mình đã trả lời trong bộ; khách = 0).
  - `GetEssaySetDetailQuery { Guid EssaySetId } : IRequest<EssaySetDetailDto>`; `EssaySetDetailDto { Guid Id; string Name; string? Description; string VisibilityMode; bool CanEdit; bool CanDelete; List<EssayQuestionDto> Questions; Dictionary<Guid,string> Media }`.
  - `EssayQuestionDto { Guid Id; int Order; string Content; string Format; int AnswerCount; bool AnsweredByMe; DateTimeOffset Created }` (`Content` là nội dung gốc còn `media:<guid>`).
  - Endpoint group `EssaySets` (route tiền tố theo `EndpointGroupBase`): `GET Public`, `GET Mine`, `POST /`, `PUT {essaySetId}`, `DELETE {essaySetId}`, `GET {essaySetId}`. Chia sẻ dùng lại `QuestionSet/{id}/Sharing` hiện có (kiểm tra nó không phụ thuộc Kind; nếu có, mở cho `Essay`).

- [ ] **Step 1: Viết test lỗi** `EssaySetCrudTests`: `Create_CreatesEssayKindOwnedByUser`; `Create_RejectsEmptyName`; `Update_ByNonEditor_Forbidden` (`COMMON_FORBIDDEN`); `Delete_SoftDeletes`; `SearchPublic_ReturnsOnlyEssayPublicSets` (có 1 bộ Quiz public, 1 Essay public, 1 Essay private của người khác → chỉ bộ Essay public); `SearchMine_IncludesSharedSets`; `Detail_OnQuizSet_Rejected` (`QUESTION_SET_KIND_NOT_SUPPORTED`); `Detail_PrivateSetOfOther_Forbidden`.
- [ ] **Step 2: Chạy** `--filter "FullyQualifiedName~EssaySetCrudTests"` → FAIL.
- [ ] **Step 3: Cài đặt** commands/queries/validators (tên ≤200, mô tả ≤500), endpoints theo mẫu `CommentEndpoints` (`result.ToOk()`).
- [ ] **Step 4: Chạy** → PASS; `dotnet build -p:SkipNSwag=True` sạch cảnh báo.
- [ ] **Step 5: Commit** `feat: API tạo, sửa, xoá và tìm bộ câu hỏi tự luận`

### Task 5: CRUD câu hỏi tự luận

**Files:**
- Create: `src/Application/EssaySets/Commands/CreateEssayQuestionCommand.cs`, `UpdateEssayQuestionCommand.cs`, `DeleteEssayQuestionCommand.cs`, `ReorderEssayQuestionsCommand.cs`
- Modify: `src/Web/Endpoints/EssaySetEndpoints.cs`
- Test: `tests/Application.FunctionalTests/EssaySets/EssayQuestionCrudTests.cs`

**Interfaces:**
- Consumes: `IEssayMediaService.EnsureAllowedAsync`, `QuestionSetKindGuard.EnsureEssay`, `CanUserEditQuestionSet`, `TextFormatHelper.Resolve`.
- Produces:
  - `CreateEssayQuestionCommand { Guid EssaySetId; string? Content; string? Format } : IRequest<Guid>` — `Question { Type = Essay, QuestionText = Content, TextFormat = Format, Order = max+1, Score = 0 }`, tăng `QuestionCount`.
  - `UpdateEssayQuestionCommand { Guid EssaySetId; Guid QuestionId; string? Content; string? Format } : IRequest<Guid>` — `previousContent` = `QuestionText` cũ.
  - `DeleteEssayQuestionCommand { Guid EssaySetId; Guid QuestionId } : IRequest<Guid>` — `IsDeleted = true`, giảm `QuestionCount`.
  - `ReorderEssayQuestionsCommand { Guid EssaySetId; List<Guid> QuestionIds } : IRequest<Unit>` — `Order` = chỉ số trong danh sách; danh sách phải đúng tập câu chưa xoá của bộ.
  - Validator: `Content` không rỗng/khoảng trắng (trừ khi có ít nhất một `media:` ref), ≤ 20000; `Format` ∈ `PlainText|Markdown|Html`.
  - Endpoints: `POST {essaySetId}/Questions`, `PUT {essaySetId}/Questions/{questionId}`, `DELETE {essaySetId}/Questions/{questionId}`, `PUT {essaySetId}/Questions/Order`.

- [ ] **Step 1: Viết test lỗi** `EssayQuestionCrudTests`: `Create_AppendsWithIncreasingOrder`; `Create_ByViewerOnly_Forbidden`; `Create_RejectsOver20000Chars`; `Create_RejectsOthersMedia` (`ESSAY_MEDIA_NOT_ALLOWED`); `Update_KeepsCollaboratorImage` (câu do user B chèn ảnh của B; chủ A sửa chữ giữ nguyên ref → thành công); `Update_BumpsVersion`; `Delete_HidesQuestionFromDetail_AndDecrementsCount`; `Reorder_RejectsForeignOrMissingIds`.
- [ ] **Step 2: Chạy** `--filter "FullyQualifiedName~EssayQuestionCrudTests"` → FAIL.
- [ ] **Step 3: Cài đặt.**
- [ ] **Step 4: Chạy** → PASS.
- [ ] **Step 5: Commit** `feat: API thêm, sửa, xoá, sắp xếp câu hỏi tự luận`

### Task 6: Câu trả lời

**Files:**
- Create: `src/Application/EssaySets/Commands/CreateMyEssayAnswerCommand.cs`, `UpdateMyEssayAnswerCommand.cs`, `DeleteMyEssayAnswerCommand.cs`
- Create: `src/Application/EssaySets/Queries/GetEssayAnswersQuery.cs`
- Create: `src/Application/EssaySets/AnswerKey.cs`
- Modify: `src/Web/Endpoints/EssaySetEndpoints.cs`
- Test: `tests/Application.FunctionalTests/EssaySets/EssayAnswerTests.cs`

**Interfaces:**
- Consumes: `IEssayMediaService`, `CanUserViewQuestionSet`, `QuestionSetKindGuard.EnsureEssay`.
- Produces:
  - `AnswerKey.For(Guid userId, Guid questionId) -> string` — HMAC-SHA256 với secret 32 byte ngẫu nhiên sinh một lần mỗi tiến trình (static), hex 16 ký tự đầu. Không cấu hình.
  - `GetEssayAnswersQuery { Guid EssaySetId; Guid QuestionId; int PageNumber = 1; int PageSize = 20 } : IRequest<EssayAnswerPageDto>`; `EssayAnswerPageDto { EssayAnswerDto? Mine; PaginatedList<EssayAnswerDto> Others; Dictionary<Guid,string> Media }` (`Mine` tách riêng = ghim đầu; `Others` không chứa bài của mình, sắp `Created` giảm dần). Khách chưa đăng nhập: `Mine = null`.
  - `EssayAnswerDto { string Key; string Content; string Format; DateTimeOffset CreatedAt; DateTimeOffset? EditedAt; bool IsMine }`.
  - `CreateMyEssayAnswerCommand { Guid EssaySetId; Guid QuestionId; string? Content; string? Format } : IRequest<Unit>` — thêm `UserQuestionSetHistory { IsCorrect = true }`; đã có → `ESSAY_ALREADY_ANSWERED`; bắt `DbUpdateException` do trùng khoá (PostgreSQL `23505`) → cũng `ESSAY_ALREADY_ANSWERED`.
  - `UpdateMyEssayAnswerCommand` (cùng trường) — không có → `ESSAY_ANSWER_NOT_FOUND`; gán `AnswerEditedAt = now`; `previousContent` = `AnswerText` cũ.
  - `DeleteMyEssayAnswerCommand { Guid EssaySetId; Guid QuestionId } : IRequest<Unit>` — xoá hẳn dòng.
  - Mọi lệnh: câu hỏi phải thuộc bộ, chưa xoá, loại `Essay` (sai → `ESSAY_QUESTION_NOT_FOUND`); người gọi phải xem được bộ.
  - Validator giống câu hỏi (không rỗng trừ khi có ảnh, ≤ 20000, Format hợp lệ).
  - Endpoints: `GET {essaySetId}/Questions/{questionId}/Answers` (cho phép khách nếu bộ Public), `POST|PUT|DELETE {essaySetId}/Questions/{questionId}/Answers/Mine`.

- [ ] **Step 1: Viết test lỗi** `EssayAnswerTests`:
  - `Create_Twice_SecondFailsAlreadyAnswered`.
  - `Create_Concurrent_OnlyOneRowAndSecondGetsAlreadyAnswered`: gửi 2 lệnh song song bằng `Task.WhenAll` (2 scope) → đúng 1 dòng; lệnh còn lại `ESSAY_ALREADY_ANSWERED`.
  - `Create_RejectsWhitespaceOnly`; `Create_AcceptsImageOnly` (nội dung chỉ `![](media:{ownImage})`).
  - `Update_SetsEditedAt_DeleteAllowsAnswerAgain`.
  - `Answers_AreAnonymous`: serialize `EssayAnswerPageDto` ra JSON → không chứa chuỗi `UserId` của người viết, không có thuộc tính `userId`/`createdBy`.
  - `Answers_MinePinnedAndOthersNewestFirst_PageSize20`: 25 bài của người khác + 1 của mình → `Mine != null`, `Others.Items.Count == 20`, `Others.TotalCount == 25`, giảm dần theo `CreatedAt`.
  - `LostAccess_CannotReadOrEditOwnAnswer`: bộ đổi sang Private, người trả lời không còn trong `QuestionSetUsers` → GET/PUT/DELETE đều `COMMON_FORBIDDEN` (hoặc `USER_NOT_ACCESS_TO_QUESTION_SET` theo `CanUserViewQuestionSet`).
  - `Delete_OnlyAffectsOwnRow`.
- [ ] **Step 2: Chạy** `--filter "FullyQualifiedName~EssayAnswerTests"` → FAIL.
- [ ] **Step 3: Cài đặt.**
- [ ] **Step 4: Chạy** → PASS.
- [ ] **Step 5: Commit** `feat: API trả lời, sửa, xoá và xem câu trả lời tự luận ẩn danh`

### Task 7: Kiểm duyệt ảnh trong nội dung tự luận

**Files:**
- Modify: `src/Application/MediaFiles/Services/ModerationService.cs` (`HandleViolationAsync`)
- Test: `tests/Application.FunctionalTests/EssaySets/EssayModerationTests.cs`

**Interfaces:**
- Consumes: `MediaRefs.Strip`.
- Thêm vào `HandleViolationAsync`, trước `RecordStrikeAsync`: câu `Essay` chưa xoá có `QuestionText` chứa `media:{id}` → `QuestionText = MediaRefs.Strip(...)`; dòng history có `AnswerText` chứa `media:{id}` → `AnswerText = MediaRefs.Strip(...)` (không đụng `AnswerEditedAt`). Số câu tự luận/bài bị gỡ ảnh không tính vào `DeletedQuestionCount`. Thông báo cho chủ ảnh giữ nguyên câu cũ.

- [ ] **Step 1: Viết test lỗi** `EssayModerationTests.Violation_StripsImageFromEssayQuestionAndAnswer_KeepsThem`: upload ảnh tên `violate.png` qua `UploadMediaCommand` (FakeMediaAiClient coi là vi phạm), chèn vào câu `Essay` và một câu trả lời, chạy `IModerationService.ModerateImageAsync(mediaId)` → câu hỏi `IsDeleted == false`, không còn `media:{id}`; câu trả lời còn, không còn ref, `AnswerEditedAt == null`; có một `UserViolation`.
- [ ] **Step 2: Chạy** → FAIL.
- [ ] **Step 3: Cài đặt.**
- [ ] **Step 4: Chạy** → PASS; chạy lại `--filter "FullyQualifiedName~Avatar|FullyQualifiedName~Moderation"` → PASS.
- [ ] **Step 5: Commit** `feat: gỡ ảnh vi phạm khỏi nội dung tự luận thay vì xoá câu`

### Task 8: Ảnh WebP phía Backend + chuyển ảnh cũ

**Files:**
- Modify: `src/Application/MediaFiles/Dtos/QuestionMediaDto.cs` (`MediaKeys.MainKey`)
- Modify: `src/Application/Common/Interfaces/IMediaAiClient.cs`, `src/Infrastructure/MediaStorage/MediaAiClient.cs`
- Modify: `src/Application/Common/Settings/MediaSettings.cs`
- Create: `src/Application/MediaFiles/Services/LegacyImageConverter.cs`
- Create: `src/Application/MediaFiles/Commands/CleanupLegacyJpegCommand.cs` (admin)
- Modify: `src/Web/Program.cs` (enqueue job khi bật cấu hình), `src/Web/Endpoints/MediaEndpoints.cs` (`POST Media/CleanupLegacyJpeg`, chỉ Administrator)
- Modify: `tests/Application.FunctionalTests/Fakes/FakeMediaAiClient.cs`
- Test: `tests/Application.FunctionalTests/MediaFiles/LegacyImageConverterTests.cs` (+ cập nhật assert `.webp` ở `EssayMediaServiceTests`)

**Interfaces:**
- Produces:
  - `MediaKeys.MainKey(id, Image) == $"img/{id}.webp"`; video không đổi.
  - `IMediaAiClient.ConvertToWebpAsync(Guid mediaId, CancellationToken ct) -> Task<MediaProcessResult>` — gọi `POST media/convert-webp` body `{ mediaId }` (Task 9).
  - `MediaSettings.ConvertLegacyJpegOnStartup` (`bool`, mặc định `false`).
  - `public interface ILegacyImageConverter { Task<int> ConvertAllAsync(CancellationToken ct); }` — duyệt `Media` có `Type == Image` và `ObjectKey` kết thúc `.jpg`, theo lô 50, gọi `ConvertToWebpAsync`, cập nhật `ObjectKey`, `ContentType = "image/webp"`, `Size`, `Width`, `Height`; lỗi một ảnh thì log và bỏ qua; trả số ảnh đã chuyển. Chạy lại không làm gì với ảnh đã `.webp`. Program.cs: nếu cờ bật → `BackgroundJob.Enqueue<ILegacyImageConverter>(c => c.ConvertAllAsync(CancellationToken.None))`.
  - `CleanupLegacyJpegCommand : IRequest<int>` (`[Authorize(Roles = Administrator)]`) — nếu còn `Media` ảnh có `ObjectKey` `.jpg` → từ chối (`MEDIA_PROCESS_FAILED` kèm thông điệp "còn ảnh chưa chuyển"); không còn → gọi `DeleteAsync` với `img/{id}.jpg` của mọi ảnh, theo lô 200; trả số key đã gửi xoá.
  - `FakeMediaAiClient`: `ProcessAsync` ảnh → `img/{id}.webp`, `image/webp`; thêm `ConvertToWebpAsync` trả `img/{id}.webp`.

- [ ] **Step 1: Viết test lỗi** `LegacyImageConverterTests`: `ConvertAll_UpdatesJpegRowsOnly_AndIsIdempotent` (2 ảnh `.jpg`, 1 `.webp`, 1 video → lần 1 trả 2, các dòng ảnh thành `.webp`/`image/webp`, video không đổi; lần 2 trả 0); `Cleanup_RefusesWhileJpegRowsRemain`; `Cleanup_DeletesJpegKeysAfterConversion` (kiểm tra `FakeMediaAiClient.DeletedKeys` chứa `img/{id}.jpg`). Thêm vào `EssayMediaServiceTests` assert URL chứa `img/{id}.webp`.
- [ ] **Step 2: Chạy** `--filter "FullyQualifiedName~LegacyImageConverterTests|FullyQualifiedName~EssayMediaServiceTests"` → FAIL.
- [ ] **Step 3: Cài đặt.**
- [ ] **Step 4: Chạy** → PASS; chạy toàn bộ `dotnet test tests/Application.FunctionalTests` và `tests/Application.UnitTests` → PASS (sửa test cũ nào assert `.jpg` cho ảnh, ví dụ `AvatarTests`).
- [ ] **Step 5: Ghi `CHANGELOG.md` [Unreleased]** (bộ tự luận, WebP, cờ `Media__ConvertLegacyJpegOnStartup`, lệnh dọn JPEG). **Commit** `feat: ảnh lưu WebP và job chuyển ảnh JPEG cũ`

## MediaAI (`AIQuizzizz-MediaAI`)

### Task 9: Lưu WebP + endpoint chuyển ảnh cũ

**Files:**
- Modify: `app/config.py` (`webp_quality: int = _int("WEBP_QUALITY", 80)`; bỏ `jpeg_quality`)
- Modify: `app/image_proc.py` (`normalize_image` → trả WebP; giữ alpha)
- Modify: `app/main.py` (`_process_image_sync` key `img/{id}.webp`; endpoint mới)
- Create: `tests/test_image_proc.py` (unittest)
- Modify: `README.md`, `CHANGELOG.md`

**Interfaces:**
- Produces:
  - `normalize_image(data: bytes) -> tuple[bytes, int, int]` trả WebP (`format="WEBP", quality=settings.webp_quality, method=6`). Ảnh có alpha → giữ RGBA; không alpha → RGB. `_to_rgb` đổi thành `_normalize_mode(img) -> Image` (không trải nền trắng nữa). `decode_image` (dùng cho kiểm duyệt) vẫn trả RGB như cũ.
  - `POST /media/convert-webp` body `{ "mediaId": "<guid>" }` → đọc `img/<id>.jpg`, `normalize_image`, ghi `img/<id>.webp` (`image/webp`), **không xoá** JPEG; trả cùng dạng JSON với `/media/process` (`objectKey`, `contentType`, `size`, `width`, `height`). Đã có `.webp` thì vẫn ghi đè (idempotent). Không có JPEG → lỗi `NOT_FOUND` theo `_err`.

- [ ] **Step 1: Viết test lỗi** `tests/test_image_proc.py` (`unittest`, dùng Pillow tạo ảnh trong bộ nhớ):
  - `test_outputs_webp`: PNG 100×50 → kết quả mở bằng Pillow có `format == "WEBP"`, kích thước 100×50.
  - `test_keeps_alpha`: PNG RGBA có pixel trong suốt → WebP mở ra có `mode` chứa `A` và pixel đó alpha 0.
  - `test_downscales_to_1920x1080`: 4000×1000 → 1920×480.
  - `test_moderation_decode_still_rgb`: `decode_image(png_rgba).mode == "RGB"`.
- [ ] **Step 2: Chạy** `python -m unittest discover -s tests -v` (trong thư mục MediaAI, môi trường có `requirements.txt`) → FAIL.
- [ ] **Step 3: Cài đặt** image_proc, config, main (endpoint + key mới).
- [ ] **Step 4: Chạy** → PASS. Build image Docker local thử: `docker build -t aiquizz-media-ai:test .` thành công.
- [ ] **Step 5:** Ghi README (biến `WEBP_QUALITY`, endpoint mới) và CHANGELOG [Unreleased]. (Không có git: không commit.)

## Frontend (`AIQuizzizz-Frontend`, nhánh `feat/essay-question-set`)

### Task 10: Dịch vụ nội dung tự luận + hiển thị ảnh

**Files:**
- Create: `src/services/EssayContentService.ts`
- Modify: `src/services/RichContentService.ts` (tuỳ chọn cho phép ảnh)
- Test: `src/services/__tests__/EssayContentService.spec.ts`, bổ sung `RichContentService.spec.ts`

**Interfaces:**
- Produces:
  - `RenderOptions.allowImages?: boolean` trong `RichContentService`: khi `true`, `img` không bị cấm; hook DOMPurify xoá `img` có `src` không bắt đầu bằng `https://` hoặc `http://` (chặn `data:`, `javascript:`, `media:` còn sót); khoá cache có thêm cờ này. Mặc định `false` → hành vi cũ không đổi.
  - `export type MediaMap = Record<string, string>;`
  - `toDisplay(content: string, media: MediaMap): string` — thay `media:<guid>` có trong map bằng URL; ref không có trong map: Markdown/PlainText bỏ cả `![...](media:<guid>)`, Html bỏ cả thẻ `<img>` (dùng chung hàm `stripMissingRefs`).
  - `toStorage(content: string, media: MediaMap): string` — thay ngược URL trong map → `media:<guid>` (so khớp chính xác chuỗi URL).
  - `renderEssayContent(content: string, format: string, media: MediaMap): RenderedContent` — `toDisplay` rồi: Markdown/Html → `renderContent(..., { allowImages: true })`; PlainText → mỗi dòng đúng dạng `![](https://...)` thành `<img>`, dòng khác escape và nối bằng `<br>`, qua `sanitizeHtml` cho phép ảnh, `kind: "html"`.
  - `MEDIA_REF = /media:([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})/g`.

- [ ] **Step 1: Viết test lỗi** `EssayContentService.spec.ts`:
  - `toDisplay replaces known refs` (`"![](media:G1)"`, map `{G1: "https://h/img/G1.webp?sig"}` → `"![](https://h/img/G1.webp?sig)"`).
  - `toDisplay drops unknown markdown and html refs` → không còn `media:`, chữ còn.
  - `toStorage reverses toDisplay` cho cả 3 định dạng.
  - `renderEssayContent PlainText renders image line and escapes text` (`"<b>x</b>\n![](media:G1)"` → HTML có `&lt;b&gt;` và một `img` src = URL).
  - `renderEssayContent blocks data: and javascript: img src`.
- [ ] **Step 2: Bổ sung** `RichContentService.spec.ts`: `img still stripped without allowImages`; `img with https kept when allowImages`.
- [ ] **Step 3: Chạy** `npx vitest run src/services/__tests__/EssayContentService.spec.ts src/services/__tests__/RichContentService.spec.ts` → FAIL.
- [ ] **Step 4: Cài đặt.**
- [ ] **Step 5: Chạy** → PASS; `npx vitest run` toàn bộ → PASS. **Commit** `thêm dịch vụ hiển thị nội dung tự luận có ảnh`

### Task 11: API, route, menu, trang danh sách và tạo/sửa bộ

**Files:**
- Create: `src/api/ApiEssaySet.ts`, `src/models/response/essay_set/essaySet.ts`, `src/models/request/essay_set/essaySet.ts`
- Modify: `src/router/route-user.ts`, `src/shared/components/UserSidebar.vue`, `src/locales/en.json`, `src/locales/vn.json`
- Create: `src/views/user/essay_sets/index.vue` (danh sách: tab "Của tôi" / "Công khai", tìm theo tên, phân trang), `src/views/user/essay_sets/form.vue` (tạo/sửa: tên, mô tả, Public/Private)

**Interfaces:**
- Consumes: endpoint Task 4.
- Produces:
  - `ApiEssaySet` với `SearchPublic(params)`, `SearchMine(params)`, `Create(body)`, `Update(id, body)`, `Delete(id)`, `GetDetail(id)`, `CreateQuestion(id, body)`, `UpdateQuestion(id, qid, body)`, `DeleteQuestion(id, qid)`, `ReorderQuestions(id, ids)`, `GetAnswers(id, qid, page)`, `CreateMyAnswer(id, qid, body)`, `UpdateMyAnswer(id, qid, body)`, `DeleteMyAnswer(id, qid)` — đường dẫn khớp Task 4–6.
  - Kiểu TS khớp DTO Backend: `EssaySetListItem`, `EssaySetDetail`, `EssayQuestion`, `EssayAnswer`, `EssayAnswerPage` (`media: MediaMap`).
  - Route: `User_EssaySet` `/user/essay-set` (trong layout user), `User_EssaySet_Create` `/user/essay-set/create`, `User_EssaySet_Update` `/user/essay-set/:id/update`, `User_EssaySet_Detail` `/user/essay-set/:id`, `User_EssaySet_Question` `/user/essay-set/:id/question/:questionId`.
  - Sidebar: mục mới sau "Thư viện quiz", icon `bx bx-edit`, key `sidebar.navigators.essay` = "Bộ tự luận" / "Essay sets".
  - Mã lỗi mới trong `ERROR_CODE` (cả 2 file): `QUESTION_SET_KIND_NOT_SUPPORTED`, `ESSAY_ALREADY_ANSWERED`, `ESSAY_ANSWER_NOT_FOUND`, `ESSAY_QUESTION_NOT_FOUND`, `ESSAY_MEDIA_NOT_ALLOWED`.

- [ ] **Step 1:** Viết API + model + route + sidebar + i18n + 2 trang. Trang theo `docs/UI-DESIGN-LANGUAGE.md` và `docs/THEME-AND-RESPONSIVE.md`, chỉ dùng biến CSS.
- [ ] **Step 2: Kiểm tra** `npm run build` → thành công; `npx eslint src/api/ApiEssaySet.ts src/views/user/essay_sets` không lỗi (không chạy `npm run lint` vì nó tự sửa file cả dự án).
- [ ] **Step 3: Kiểm tra tay** (Backend local + `npm run dev`): tạo bộ, sửa tên, đổi Public, thấy trong tab đúng, xoá; ở giao diện sáng và tối, màn hình 375px và 1280px.
- [ ] **Step 4: Commit** `thêm khu bộ tự luận: danh sách, tạo và sửa bộ`

### Task 12: Editor tự luận + trang chi tiết bộ (CRUD câu hỏi)

**Files:**
- Modify: `package.json`, `package-lock.json` (`npm install @tiptap/extension-image@^2.23.0`)
- Create: `src/shared/components/Essay/EssayEditor.vue`
- Modify: `src/shared/components/Common/InputEditor.vue` (prop `allowImages`, đăng ký `Image` extension khi bật; mặc định tắt → editor câu hỏi cũ không đổi)
- Create: `src/views/user/essay_sets/detail.vue`
- Modify: `src/locales/en.json`, `src/locales/vn.json`

**Interfaces:**
- Consumes: `toDisplay`, `toStorage`, `MediaMap` (Task 10); `ApiMedia.Upload`, `useMediaStore().loadPermission()`; `ContentEditor` hiện có cho Markdown.
- Produces:
  - `EssayEditor.vue`: props `modelValue: string` (nội dung lưu trữ, có `media:`), `format: "PlainText" | "Markdown" | "Html"`, `media: MediaMap`, `maxLength = 20000`; emits `update:modelValue`, `update:format`, `update:media` (thêm URL ảnh vừa upload). Ba chế độ: Văn bản thường (textarea), Markdown (`ContentEditor` chế độ markdown), Rich text (`InputEditor` với `allowImages`). Nội bộ hiển thị `toDisplay(model, media)`, phát ra `toStorage(...)`. Nút chèn ảnh chỉ hiện khi `permission.canUploadImage`; upload xong chèn tại con trỏ: Markdown/PlainText `\n![](media:<id>)\n`, Rich text node ảnh `src=URL`. Đổi chế độ giữa chừng: Rich ↔ Markdown dùng chuyển đổi có sẵn trong `ContentModeService`; sang/từ PlainText giữ nguyên chuỗi.
  - `detail.vue`: tên/mô tả bộ, danh sách câu hỏi (render bằng `renderEssayContent`, số câu trả lời, đã trả lời chưa, link sang trang câu hỏi); người có quyền sửa: thêm, sửa (inline bằng `EssayEditor`), xoá (xác nhận), kéo đổi thứ tự (gọi `ReorderQuestions`), nút Chia sẻ dùng lại modal chia sẻ bộ câu hỏi hiện có.

- [ ] **Step 1:** Cài `@tiptap/extension-image@^2.23.0` (đã được duyệt); kiểm tra `package.json` khớp phiên bản 2.x.
- [ ] **Step 2:** Viết `EssayEditor.vue`, sửa `InputEditor.vue`, viết `detail.vue`, i18n.
- [ ] **Step 3: Kiểm tra** `npm run build` → thành công; `npx vitest run` → PASS.
- [ ] **Step 4: Kiểm tra tay:** thêm câu ở cả 3 chế độ có chèn ảnh (tài khoản có gói) → lưu, tải lại trang, ảnh hiện đúng; tài khoản không có gói không thấy nút ảnh; người chỉ xem không thấy nút sửa; editor câu hỏi trắc nghiệm cũ vẫn không chèn được ảnh.
- [ ] **Step 5: Commit** `thêm editor tự luận có ảnh và trang chi tiết bộ tự luận`

### Task 13: Trang câu hỏi + câu trả lời

**Files:**
- Create: `src/views/user/essay_sets/question.vue`
- Modify: `src/locales/en.json`, `src/locales/vn.json`, `CHANGELOG.md`

**Interfaces:**
- Consumes: `ApiEssaySet.GetAnswers/CreateMyAnswer/UpdateMyAnswer/DeleteMyAnswer`, `EssayEditor`, `renderEssayContent`.
- Produces (hành vi):
  - Đầu trang: đề (render), nút về bộ, nút câu trước/sau theo `Order`.
  - Khu "Bài của bạn": chưa có → `EssayEditor` + nút Gửi; có rồi → hiện bài (ghim đầu, nhãn "Bài của bạn", "đã sửa {ngày}" nếu `editedAt`), nút Sửa (mở editor với nội dung gốc) và Xoá (xác nhận). Khách chưa đăng nhập: nút "Đăng nhập để trả lời".
  - Khu "Câu trả lời khác ({totalCount})": danh sách ẩn danh "Người dùng ẩn danh", ngày, nội dung render; phân trang 20 (`a-pagination`); `:key` = `answer.key`.
  - Ảnh hết hạn: tải lại trang câu trả lời hiện tại khi tab được hiển thị lại sau ≥ 10 phút (`visibilitychange`) hoặc khi một `img` lỗi tải (gọi lại tối đa 1 lần mỗi 60 giây).
  - Lỗi `ESSAY_ALREADY_ANSWERED` khi gửi → tải lại dữ liệu và hiện bài đã có.

- [ ] **Step 1:** Viết `question.vue` + i18n.
- [ ] **Step 2: Kiểm tra** `npm run build` → thành công.
- [ ] **Step 3: Kiểm tra tay** với 2 tài khoản: A trả lời, B thấy bài A ẩn danh và chưa trả lời vẫn đọc được; A sửa → B thấy "đã sửa"; A xoá → A trả lời lại được; bấm Gửi hai lần nhanh → chỉ một bài; giao diện sáng/tối, 375px/1280px.
- [ ] **Step 4:** Ghi `CHANGELOG.md` [Unreleased]. **Commit** `thêm trang trả lời và xem câu trả lời tự luận ẩn danh`

## Hoàn tất (sau khi mọi task xong)

### Task 14: Merge, deploy, chuyển ảnh cũ

- [ ] **Step 1:** Backend: `dotnet build -p:SkipNSwag=True` và toàn bộ `dotnet test tests/Application.UnitTests` + `tests/Application.FunctionalTests` → PASS. Frontend: `npx vitest run` + `npm run build` → PASS. MediaAI: `python -m unittest discover -s tests` → PASS.
- [ ] **Step 2:** `git merge --no-ff feat/essay-question-set` vào `master` ở Backend và Frontend.
- [ ] **Step 3:** Đặt `Media__ConvertLegacyJpegOnStartup=true` cho container backend trong cấu hình deploy (file env/compose trong `deploy/`, không in file secret). Deploy cùng một lần: `bash deploy/deploy.sh media-ai backend frontend`.
- [ ] **Step 4: Kiểm tra:** `https://thanhkhac.id.vn/aiquizziz/` trả 200; ảnh câu hỏi cũ vẫn hiện (lúc này đã là `.webp` hoặc `.jpg` còn nguyên); upload ảnh mới → URL `.webp`; log Hangfire job chuyển ảnh xong (số ảnh đã chuyển) và truy vấn `Media` không còn ảnh `.jpg`.
- [ ] **Step 5:** Tắt cờ `Media__ConvertLegacyJpegOnStartup`, deploy lại backend; gọi `POST Media/CleanupLegacyJpeg` bằng tài khoản Administrator → trả số key đã xoá; ảnh cũ vẫn hiện.
- [ ] **Step 6:** Thử luồng đầy đủ trên site thật: tạo bộ tự luận, câu hỏi có ảnh, 2 tài khoản trả lời, xem ẩn danh.
