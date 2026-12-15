# Tạm ngưng, hoãn và leech — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Người dùng tạm ngưng / hoãn đến mai từng thẻ ôn, thẻ quên nhiều tự được đánh dấu leech; thẻ có cờ bị loại khỏi phiên ôn và mọi bộ đếm; nhãn và nút gỡ hiện trên trang chi tiết bộ.

**Architecture:** Bảng `UserQuestionFlags` (PK `UserId, QuestionId`) giữ cờ riêng từng người, tách khỏi lịch FSRS. Một helper `QuestionFlagWriter` là chỗ duy nhất ghi cờ (tạo / sửa / xoá dòng rỗng, thử lại khi trùng khoá), dùng chung cho `PUT Flags` và cho leech trong `SubmitReviewCommand`. `IReviewService` có thêm bản truy vấn câu ôn được **đã loại thẻ có cờ** cho phiên ôn, `Counts`, `GET Due`; các chỗ khác giữ bản cũ.

**Tech Stack:** .NET 8 (MediatR, FluentValidation, EF Core + Npgsql, NUnit + FluentAssertions); Vue 3 + TS + ant-design-vue + vue-i18n, Vitest.

**Spec:** `docs/superpowers/specs/2026-12-16-suspend-bury-leech-design.md`

## Global Constraints

- Nhánh `feat/suspend-bury-leech` ở Backend (đã có, chứa commit spec) và Frontend (tạo từ `master` ở Task 4). Merge `--no-ff` vào `master` rồi push. Không thêm dòng `Co-Authored-By` / `Claude-Session`.
- Commit tiếng Việt: Backend dùng `feat:`/`fix:`, Frontend câu thường không tiền tố. Ghi CHANGELOG `[Unreleased]` ở cả hai repo.
- Backend: `TreatWarningsAsErrors`, Allman, file-scoped namespace, kiểu tường minh (không `var`). Build: `dotnet build CleanArchitectureBase.sln -p:SkipNSwag=True`.
- Cờ là của riêng từng người; dòng `UserQuestionFlags` chỉ tồn tại khi có ít nhất một cờ hiệu lực (`SuspendedAt != null`, hoặc `BuriedUntil > now`, hoặc `IsLeech`).
- Thẻ hiệu lực bị loại: `SuspendedAt != null || BuriedUntil > now`. Chỉ phiên ôn (mọi scope), `POST Counts`, `GET Due` dùng bản lọc cờ; `SubmitReviewCommand`, bộ lọc "Đang ôn" trong `QuestionSetService`, kiểm quyền API cờ dùng `ReviewableQuestionsAsync` cũ.
- Hoãn: `BuriedUntil = (await GetDayStateAsync(userId)).EndUtc`.
- Leech: `T = LeechThreshold` (mặc định 8, 1..99), `step = max(1, T / 2)`; lần báo khi `Lapses >= T && (Lapses - T) % step == 0`, chỉ xét ngay sau `Lapses++`. `LeechAction`: `TagOnly = 0` (mặc định), `Suspend = 1`.
- Lịch FSRS (`UserQuestionReviews`) không bao giờ bị đổi bởi thao tác cờ.
- API cờ: `[Authorize]`, không kiểm `CanLearn`.
- Frontend: chuỗi mới có ở cả `src/locales/en.json` và `src/locales/vn.json`; màu chỉ dùng biến CSS; Prettier 4 dấu cách, nháy kép, rộng 100; test `npx vitest run [file]`; `npm run build` phải qua; không chạy `npm run lint` cho cả dự án.
- Test functional chạy trên Ubuntu: từ `D:/Work/AiQuizziz` chạy `bash AiQuizziz/AIQuizzizz-Backend/.superpowers/sdd/2026-12-09-essay-question-set/essaytest/test.sh 'tests/Application.FunctionalTests --filter FullyQualifiedName~Review'` (37 test hỏng sẵn trên master, không có test nào thuộc `~Review`).

## Review Focus

1. **Thẻ đang học (Learning/Relearning) bị tạm ngưng giữa chừng:** biến mất khỏi phiên và `Counts`; bật lại thì quay về với `Due` cũ (đã quá hạn → ôn ngay). Test ở Task 2.
2. **Hoãn qua mốc 4 giờ sáng:** trước 4 giờ vẫn ẩn, sau 4 giờ tự xuất hiện mà không cần gọi API; `GET Flags` không còn liệt kê nó. Test ở Task 2.
3. **Thẻ tự tạm ngưng vì leech trong phiên:** `Answer` trả `suspended = true`, phiên lần tải sau không còn thẻ; FE bỏ nó khỏi hàng đợi thay vì đợi relearn 10 phút. Test ở Task 3 (BE) và Task 4 (FE).
4. **`PUT Flags` trộn câu hợp lệ với một câu không có quyền:** từ chối cả request, không ghi dòng nào. Test ở Task 2.
5. **Hạn mức + thẻ tạm ngưng:** thẻ tạm ngưng không chiếm chỗ hạn mức trong phiên; `Counts` vẫn khớp số thẻ phiên. Test ở Task 2.

---

### Task 1: Dữ liệu — `UserQuestionFlags` và cài đặt leech

**Files:**
- Modify: `src/Domain/Entities/ReviewEntities.cs` (thêm `UserQuestionFlag`, enum `LeechAction`, hai thuộc tính trong `UserReviewSetting`)
- Modify: `src/Infrastructure/Data/Configurations/ReviewConfiguration.cs`
- Modify: `src/Application/Common/Interfaces/IApplicationDbContext.cs`, `src/Infrastructure/Data/ApplicationDbContext.cs`
- Create: migration `AddQuestionFlags` trong `src/Infrastructure/Data/Migrations`
- Modify: `CHANGELOG.md`

**Interfaces:**
- Produces:
  - `public enum LeechAction { TagOnly = 0, Suspend = 1 }`
  - `public class UserQuestionFlag { Guid UserId; Guid QuestionId; DateTimeOffset? SuspendedAt; DateTimeOffset? BuriedUntil; bool IsLeech; Question? Question; }`, `DbSet<UserQuestionFlag> UserQuestionFlags`
  - `UserReviewSetting`: `public const int DefaultLeechThreshold = 8; public int LeechThreshold { get; set; } = DefaultLeechThreshold; public LeechAction LeechAction { get; set; } = LeechAction.TagOnly;`

- [ ] **Step 1:** Thêm entity và cấu hình: bảng `UserQuestionFlags`, khoá chính `(UserId, QuestionId)`, FK `Question` và User (giống `UserQuestionReview`) `OnDelete(Cascade)`. Hai cột mới của `UserReviewSettings` có `HasDefaultValue(8)` và `HasDefaultValue(LeechAction.TagOnly)` (lưu int) để dòng cũ nhận mặc định.
- [ ] **Step 2:** Tạo migration `AddQuestionFlags` theo `vault/Cách làm/Thêm migration.md`. Kiểm tra migration chỉ tạo bảng mới và thêm hai cột.
- [ ] **Step 3:** Build sạch. Ghi CHANGELOG. Commit `feat: bảng cờ thẻ ôn UserQuestionFlags và cài đặt leech`.

### Task 2: Ghi cờ, API `Flags`, loại thẻ có cờ khỏi phiên và bộ đếm

**Files:**
- Create: `src/Application/Reviews/Flags/QuestionFlagWriter.cs`
- Create: `src/Application/Reviews/Flags/ReviewFlagCommands.cs` (DTO, `GetReviewFlagsQuery`, `UpdateReviewFlagsCommand` + validator + handler)
- Modify: `src/Application/Reviews/Services/ReviewService.cs` (thêm `ActiveReviewQuestionsAsync`)
- Modify: `src/Application/Reviews/Queries/GetReviewSessionQuery.cs:119`, `src/Application/Reviews/Queries/ReviewCountQueries.cs:242,304` (dùng bản lọc cờ)
- Modify: `src/Web/Endpoints/ReviewEndpoints.cs` (`GET Flags`, `PUT Flags`)
- Test: `tests/Application.FunctionalTests/Reviews/ReviewFlagTests.cs`
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: Task 1 entity/DbSet.
- Produces:
  - `IReviewService.Task<IQueryable<Question>> ActiveReviewQuestionsAsync(Guid userId, CancellationToken ct)` = `ReviewableQuestionsAsync` + `!_context.UserQuestionFlags.Any(f => f.UserId == userId && f.QuestionId == q.Id && (f.SuspendedAt != null || f.BuriedUntil > now))` (`now` từ `TimeProvider`).
  - `public static class QuestionFlagWriter { public static Task<List<UserQuestionFlag>> ApplyAsync(IApplicationDbContext context, Guid userId, IReadOnlyCollection<Guid> questionIds, Action<UserQuestionFlag> change, DateTimeOffset now, CancellationToken ct); }` — nạp dòng có sẵn, tạo dòng thiếu, gọi `change`, xoá dòng không còn cờ hiệu lực (theo `now`), `SaveChangesAsync`; nếu trùng khoá (23505) thì bỏ các entity đang theo dõi của các dòng này và làm lại một lần. Trả về các dòng còn lại sau thao tác.
  - `public class ReviewFlagDto { Guid QuestionId; bool Suspended; bool Buried; bool IsLeech; int Lapses; }` (`Buried` = `BuriedUntil > now`, `Lapses` từ `UserQuestionReviews`, 0 nếu chưa có).
  - `public enum ReviewFlagAction { Suspend, Unsuspend, Bury, Unbury, ClearLeech }` API không có `JsonStringEnumConverter`: command nhận `string Action`, validator parse bằng `Enum.TryParse(ignoreCase: true)` + `Enum.IsDefined`, giống `GetReviewSessionQuery.Scope`.
  - `GetReviewFlagsQuery { Guid QuestionSetId } : IRequest<List<ReviewFlagDto>>` — kiểm quyền bộ giống `GetReviewLimitQuery` cho bộ (`GetActiveQuestionSet` → `CanUserViewQuestionSet` → `EnsureQuiz`); chỉ trả câu chưa xoá của bộ có cờ hiệu lực.
  - `UpdateReviewFlagsCommand { List<Guid> QuestionIds; string Action } : IRequest<List<ReviewFlagDto>>` — validator: 1..500 id; handler: mọi id (distinct) phải có trong `ReviewableQuestionsAsync(userId)`, thiếu một cái thì `ErrorCodes.REVIEW_QUESTION_NOT_FOUND` và không ghi gì; rồi `QuestionFlagWriter.ApplyAsync`; trả DTO của các id đó (chỉ những id còn cờ hiệu lực).

- [ ] **Step 1: Viết test functional `ReviewFlagTests`** (dùng helper trong `ReviewTestData.cs`, `SetUtcNow`, gọi qua `SendAsync`):
  - `Suspend_NewAndDueCards_DisappearEverywhere`: bộ có 2 câu mới + 2 câu đến hạn; tạm ngưng 1 mới + 1 đến hạn → phiên scope Set/Folder/Due chỉ còn 1 mới + 1 ôn (Due scope: 1 ôn); `Counts` của bộ và thư mục `New=1, Due=1`; `GET Due` `Due=1`.
  - `Unsuspend_RestoresWithSameSchedule`: lưu `Due`/`Stability` trước, tạm ngưng rồi bật lại → thẻ quay lại phiên, `UserQuestionReviews` không đổi; bảng `UserQuestionFlags` không còn dòng.
  - `SuspendLearningCard_ComesBackOverdue`: thẻ Relearning tạm ngưng → không trong phiên/`Counts`; `SetUtcNow` +1 ngày, bật lại → có trong phiên như thẻ đang học.
  - `Bury_HiddenUntilNextDayStart`: giờ 10:00 (Asia/Ho_Chi_Minh), hoãn thẻ đến hạn → không trong phiên; `SetUtcNow` 03:59 hôm sau → vẫn ẩn; 04:01 → có lại, `GET Flags` không liệt kê câu đó.
  - `Unbury_ReturnsImmediately`.
  - `ClearLeech_KeepsLapses`: đặt sẵn `IsLeech = true` và `Lapses = 9` trong DB; `ClearLeech` → không còn dòng cờ, `Lapses` vẫn 9.
  - `GetFlags_ReturnsOnlyActiveFlagsWithLapses`: một câu tạm ngưng, một câu hoãn đã hết hạn, một câu leech → trả 2 dòng với `Suspended`/`IsLeech`/`Lapses` đúng.
  - `Flags_ArePerUser`: thư mục chia sẻ cho B; A tạm ngưng → phiên của B vẫn có thẻ, `GET Flags` của B rỗng.
  - `Put_RejectsWhenAnyQuestionNotReviewable`: 1 câu hợp lệ + 1 câu của bộ riêng tư người khác → `REVIEW_QUESTION_NOT_FOUND`, `CountAsync<UserQuestionFlag>() == 0`; câu thuộc bộ Essay → cũng bị từ chối; 501 id → `COMMON_INVALID_MODEL`.
  - `SuspendedCards_DoNotUseLimitSlots`: bộ hạn mức thẻ mới 2, có 4 câu mới, tạm ngưng 2 câu đầu → phiên có 2 thẻ mới là 2 câu còn lại; `Counts New=2`.
  - `Flags_DoNotRequirePlan`: người không có gói học vẫn `PUT`/`GET Flags` được (theo cách các test hiện có tạo người không có gói, nếu có helper; nếu không thì bỏ test này và ghi trong báo cáo).
- [ ] **Step 2:** Chạy `~ReviewFlag` → thất bại (chưa có lớp).
- [ ] **Step 3:** Cài đặt các phần trong Interfaces; đổi ba chỗ gọi trong phiên/`Counts`/`Due` sang `ActiveReviewQuestionsAsync`; thêm endpoint `group.MapGet(GetReviewFlags, "Flags")` (`[FromQuery] Guid questionSetId`) và `group.MapPut(UpdateReviewFlags, "Flags")`.
- [ ] **Step 4:** Chạy `~Review` → mọi test xanh (test cũ không đổi hành vi khi không có cờ). Build sạch.
- [ ] **Step 5:** CHANGELOG. Commit `feat: tạm ngưng và hoãn thẻ ôn, API Flags`.

### Task 3: Leech khi chấm và cài đặt leech

**Files:**
- Create: `src/Application/Reviews/Flags/LeechRule.cs`
- Modify: `src/Application/Reviews/Commands/SubmitReviewCommand.cs` (DTO + handler)
- Modify: `src/Application/Reviews/Settings/ReviewSettingCommands.cs`
- Test: `tests/Application.UnitTests/Reviews/LeechRuleTests.cs`, `tests/Application.FunctionalTests/Reviews/LeechTests.cs`, cập nhật `ReviewSettingTests.cs` nếu cần
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: Task 1 (`LeechAction`, `UserReviewSetting.LeechThreshold/LeechAction`), Task 2 (`QuestionFlagWriter.ApplyAsync`).
- Produces:
  - `public static class LeechRule { public static bool IsAlert(int lapses, int threshold); }`
  - `ReviewCardStateDto`: `public int? LeechAlert { get; set; }`, `public bool Suspended { get; set; }`.
  - `ReviewSettingDto`: `public int LeechThreshold`, `public string LeechAction` (`"TagOnly"`/`"Suspend"`). `UpdateReviewSettingCommand`: `public int? LeechThreshold`, `public string? LeechAction` — null = giữ giá trị cũ; validator `LeechThreshold` 1..99 khi khác null; `LeechAction` khác null thì phải parse được (không phân biệt hoa thường) thành enum `LeechAction`.

- [ ] **Step 1: Unit test `LeechRuleTests`:** `IsAlert(lapses, 8)` true với 8, 12, 16, false với 7, 9, 10, 11, 13; `IsAlert(n, 1)` true với 1, 2, 3; `IsAlert(n, 3)` true với 3, 4, 5, false với 2.
- [ ] **Step 2: Functional test `LeechTests`** (ngưỡng đặt qua `UpdateReviewSettingCommand`):
  - `ReachingThreshold_MarksLeechAndAlerts`: ngưỡng 2; thẻ ở Review, bấm Again (đưa về Review lại giữa hai lần bằng cách chấm Good khi đến hạn, hoặc đặt sẵn `Lapses = 1` trong DB) → lần quên thứ 2 trả `LeechAlert = 2`, `Suspended = false`, cờ `IsLeech = true`; lần quên thứ 3 trả `LeechAlert = null`.
  - `SuspendAction_SuspendsCard`: `LeechAction = Suspend`, ngưỡng 1 → lần quên đầu trả `LeechAlert = 1`, `Suspended = true`; phiên sau không còn thẻ.
  - `ClearedLeech_AlertsAgainAtNextStep`: ngưỡng 8, `Lapses = 9` đặt sẵn, `IsLeech = false` → Again ở lần 10, 11 không báo, lần 12 báo.
  - `AgainOnNewOrLearningCard_NoLeech`: Again khi thẻ ở New/Learning không tăng `Lapses`, không báo.
  - `GradingFlaggedCard_StillGrades`: thẻ đang tạm ngưng vẫn chấm được (tạo `ReviewLog`), cờ giữ nguyên.
  - `PutSettings_WithoutLeechFields_KeepsValues`: đặt ngưỡng 5 + `Suspend`, rồi PUT chỉ có `NewCardsPerDay`/`MaxReviewsPerDay` → GET vẫn 5 + `"Suspend"`; ngưỡng 0 và 100 → `COMMON_INVALID_MODEL`; GET mặc định trả 8 + `"TagOnly"`.
- [ ] **Step 3:** Chạy hai nhóm test → thất bại.
- [ ] **Step 4:** Cài đặt. Trong `SubmitReviewCommand`: chỉ tính leech khi vừa `Lapses++`; đọc cài đặt người dùng (mặc định nếu chưa có dòng); **sau khi** `SaveChangesAsync` của lượt chấm thành công mới gọi `QuestionFlagWriter.ApplyAsync` (đặt `IsLeech = true`, và `SuspendedAt = now` nếu `Suspend`), để trùng khoá của dòng cờ không rơi vào nhánh "đã chấm rồi". Nhánh trả trạng thái cũ (`CurrentStateAsync`) không báo leech.
- [ ] **Step 5:** Chạy `dotnet test tests/Application.UnitTests --filter "FullyQualifiedName~Review"` và functional `~Review` → xanh. Build sạch.
- [ ] **Step 6:** CHANGELOG. Commit `feat: đánh dấu leech khi quên nhiều lần, cài đặt ngưỡng leech`.

### Task 4: Frontend — phiên ôn và cài đặt

**Files:**
- Modify: `src/api/ApiReview.ts` (+ kiểu trong file model đang dùng cho review)
- Modify: `src/services/ReviewQueueService.ts`, test `src/services/__tests__/ReviewQueueService.spec.ts`
- Modify: `src/views/user/review/index.vue`
- Modify: `src/views/user/settings/review.vue`
- Modify: `src/locales/en.json`, `src/locales/vn.json`, `CHANGELOG.md`

**Interfaces:**
- Consumes: API của Task 2–3.
- Produces:
  - `ApiReview.getFlags(questionSetId: string)`, `ApiReview.updateFlags(body: { questionIds: string[]; action: ReviewFlagAction })`; `type ReviewFlagAction = "Suspend" | "Unsuspend" | "Bury" | "Unbury" | "ClearLeech"`; `interface ReviewFlag { questionId: string; suspended: boolean; buried: boolean; isLeech: boolean; lapses: number }`.
  - `ReviewQueue.drop(questionId: string): ReviewCard | null` — bỏ thẻ khỏi active/items/pending, trả bản đang có (bản trong pending nếu có); nếu là thẻ đang hiện thì `current()` thành null cho tới khi gọi `next()`.
  - `ReviewQueue.restore(card: ReviewCard): void` — đưa thẻ lên đầu `items` (bỏ bản trùng nếu có).

- [ ] **Step 0:** Tạo nhánh `feat/suspend-bury-leech` từ `master` ở repo Frontend.
- [ ] **Step 1: Test `ReviewQueueService.spec.ts`:** `drop` thẻ đang hiện → `next()` trả thẻ kế tiếp, `remaining` giảm 1; `drop` thẻ trong pending → không bao giờ hiện lại; `restore` sau `drop` → thẻ là thẻ kế tiếp được `next()` trả; `drop` id không có → null, hàng đợi không đổi.
- [ ] **Step 2:** Cài đặt `drop`/`restore`, chạy test → xanh.
- [ ] **Step 3:** `review/index.vue`:
  - Hai nút "Hoãn đến mai" / "Tạm ngưng" trong `.review-footer` cạnh `QuestionFeedback`, phím `-` và `@` (bỏ qua khi `shouldIgnoreReviewKey`), cập nhật `review.shortcuts_hint`.
  - Bấm: `updateFlags` cho câu hiện tại; thành công → `drop` + `next()`, thông báo `message` có nút "Hoàn tác" (gọi thao tác ngược `Unbury`/`Unsuspend`, thành công thì `restore`); lỗi → giữ thẻ (interceptor đã báo lỗi).
  - Kết quả `answer` có `leechAlert` → thông báo cảnh báo `review.leech_alert` `{ n }`; có `suspended` → thêm `review.leech_suspended` và `drop` thẻ thay vì `requeue`.
- [ ] **Step 4:** `settings/review.vue`: thêm ô số "Ngưỡng leech" (1..99) và lựa chọn "Khi thành leech" (Chỉ đánh dấu / Đánh dấu + tạm ngưng), gửi kèm khi lưu.
- [ ] **Step 5:** i18n cả hai file. `npx vitest run` và `npm run build` → xanh. CHANGELOG. Commit `ôn tập: hoãn đến mai, tạm ngưng thẻ và báo leech trong phiên`.

### Task 5: Frontend — nhãn trên trang chi tiết bộ

**Files:**
- Modify: `src/views/user/question_sets/detail.vue`
- Create: `src/shared/composables/useReviewFlags.ts`, test `src/shared/composables/__tests__/useReviewFlags.spec.ts` (theo chỗ đặt test của `useQuestionFeedback` nếu khác)
- Modify: `src/locales/en.json`, `src/locales/vn.json`, `CHANGELOG.md`

**Interfaces:**
- Consumes: `ApiReview.getFlags/updateFlags`, `ReviewFlag`, `ReviewFlagAction` (Task 4).
- Produces: `useReviewFlags()` → `{ byId: Ref<Record<string, ReviewFlag>>, counts: ComputedRef<{ suspended: number; leech: number; buried: number }>, load(questionSetId: string): Promise<void>, apply(questionIds: string[], action: ReviewFlagAction): Promise<boolean> }` — `apply` thay cờ của các id đó bằng phản hồi (id không có trong phản hồi = không còn cờ).

- [ ] **Step 1: Test `useReviewFlags.spec.ts`:** `load` điền `byId` và `counts`; `apply(["a"], "Unsuspend")` với phản hồi rỗng → `byId.a` bị xoá, `counts.suspended` giảm; lỗi API → `apply` trả false, `byId` không đổi; `load` lỗi → `byId` rỗng, không ném lỗi.
- [ ] **Step 2:** Cài đặt composable, test xanh.
- [ ] **Step 3:** `detail.vue`:
  - Gọi `load(quiz.id)` cùng chỗ `loadFeedback` (dòng ~420).
  - Bộ lọc "Tạm ngưng n" / "Leech n" / "Đang hoãn n" cạnh bộ lọc "Cần sửa" (dòng ~589), chỉ hiện khi số > 0, chọn một bộ lọc thì danh sách chỉ còn câu có cờ đó (cùng cách lọc của `needFixOnly`, dòng ~401); nút "Bỏ hoãn tất cả" khi `counts.buried > 0`.
  - Mỗi câu (`.question-item-feedback`, dòng ~640): nhãn theo cờ, nút "Bật lại" / "Bỏ hoãn" / "Bỏ leech" tương ứng, nút "Tạm ngưng" khi câu chưa tạm ngưng. Hiện cho mọi người xem được bộ (không cần `permission.canEdit`).
- [ ] **Step 4:** i18n cả hai file. `npx vitest run`, `npm run build` → xanh. CHANGELOG. Commit `trang bộ: nhãn tạm ngưng, hoãn, leech và nút gỡ`.

### Task 6: Hoàn tất (controller)

- [ ] **Step 1:** Chạy toàn bộ unit test Backend và functional (so với baseline 37), `npx vitest run` + `npm run build` Frontend.
- [ ] **Step 2:** Merge `--no-ff` cả hai nhánh vào `master`, push.
- [ ] **Step 3:** Sao lưu DB production (`pg_dump` → `deploy/backups/`, có migration), rồi `bash deploy/deploy.sh backend frontend`; kiểm migration `AddQuestionFlags` đã áp và các trang 200.
- [ ] **Step 4:** Vault: `Module/Backend - Ôn tập.md` (mục cờ thẻ, API `Flags`, leech, bản truy vấn lọc cờ), `Khái niệm/FSRS và ngày ôn.md` (thẻ có cờ bị loại khỏi bộ đếm), `Cách làm/Thêm migration.md` (migration gần nhất `AddQuestionFlags`); đổi `updated`, commit trong `vault/`.
