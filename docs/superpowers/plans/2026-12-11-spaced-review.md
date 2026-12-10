# Ôn tập kiểu Anki (FSRS) — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Thêm chế độ Ôn tập lặp lại ngắt quãng (FSRS) cho mọi loại câu của bộ trắc nghiệm: lịch ôn riêng từng người, ôn theo bộ / thư mục / tất cả câu đến hạn, số Mới·Đến hạn hiện ở Thư viện, Thư mục, trang chủ.

**Architecture:** Backend thêm khu `src/Application/Reviews` (FSRS thuần C#, MediatR query/command, một service dùng chung để lọc câu được ôn và tính hạn mức trong ngày) và 3 bảng mới (`UserQuestionReviews`, `ReviewLogs`, `UserReviewSettings`); API `/api/Review`. Frontend thêm trang `/user/review` (không sửa `learn.vue`) với các service thuần có test (chấm đáp án, hàng đợi phiên, định dạng khoảng ngày) và gắn số đếm/nút vào Thư viện, chi tiết bộ, Thư mục, trang chủ, Cài đặt. Extension: bộ theo kỳ tự vào thư mục `Flashcards (Extension)`.

**Tech Stack:** .NET 8 (MediatR, FluentValidation, EF Core + PostgreSQL, NUnit + Testcontainers), Vue 3 + TS + ant-design-vue + vue-draggable-plus + vitest.

**Spec:** `AIQuizzizz-Backend/docs/superpowers/specs/2026-12-11-spaced-review-design.md`

## Global Constraints

- Repo: `AIQuizzizz-Backend` (nhánh `feat/spaced-review`, đã có, spec đã commit) và `AIQuizzizz-Frontend` (tạo nhánh `feat/spaced-review` từ `master`). Xong: `git merge --no-ff` vào `master`. Không thêm dòng `Co-Authored-By`/`Claude-Session`. Không push.
- Commit: Backend tiền tố `feat:`/`fix:` tiếng Việt; Frontend câu thường không tiền tố. Ghi `CHANGELOG.md` mục `[Unreleased]` ở cả hai repo.
- Backend: `TreatWarningsAsErrors`; khai báo kiểu tường minh (không `var` ở code mới), Allman, namespace file-scoped. Build nhanh: `dotnet build -p:SkipNSwag=True`. Enum lưu DB dạng chuỗi (`HasConversion<string>()`).
- **Test Backend chạy trên Docker của `thanh-ubuntu`**, không dùng Docker Desktop laptop: `bash .superpowers/sdd/2026-12-09-essay-question-set/essaytest/test.sh '<args dotnet test>'` (filter có `|` phải đặt trong `"..."` bên trong nháy đơn). Không chạy `sudo` trên Ubuntu.
- FSRS: tham số mặc định FSRS-6 của `py-fsrs` (chép nguyên ở Task 2), `desired_retention = 0.9`, khoảng tối đa 36500 ngày, fuzz bật ở production, learning steps `[1 phút, 10 phút]`, relearning steps `[10 phút]`. Làm tròn khoảng ngày bằng `Math.Round(x, MidpointRounding.ToEven)` (khớp `round()` của Python).
- Ngày ôn bắt đầu **4 giờ sáng** theo `TimeZone` của người dùng; mặc định `Asia/Ho_Chi_Minh`; múi giờ không tìm thấy → `Asia/Ho_Chi_Minh`, nếu máy cũng thiếu tzdata → offset cố định +07:00.
- Mặc định `NewCardsPerDay = 20`, `MaxReviewsPerDay = 200`, mỗi giá trị trong `[0, 9999]`.
- Câu được ôn: câu chưa xoá, bộ chưa xoá, `Kind = Quiz`, người dùng xem được bộ (luật của `CanUserViewQuestionSet`), câu chơi được (`FlashcardQuizBuilder.IsPlayable`). Bộ tự luận không bao giờ vào ôn tập.
- Gói: phiên ôn và chấm dùng `IPlanService.CanLearn` (lỗi `PLAN_REQUIRE_PLAN`); số đếm, cài đặt không cần gói.
- Không đụng `UserQuestionSetHistory`, chế độ Learn, Luyện thi, `learn.vue`, `test.vue`.
- Frontend: Prettier 4 dấu cách, nháy kép, rộng 100; chuỗi mới có key ở cả `src/locales/en.json` và `src/locales/vn.json`; màu chỉ dùng biến CSS; test `npx vitest run <file>`; `npm run build` phải qua. Không chạy `npm run lint`/`format` cho cả dự án. Không cài gói mới.
- Nhãn 4 nút: vn `Lại / Khó / Được / Dễ`, en `Again / Hard / Good / Easy`. Thư mục Extension: tên đúng `Flashcards (Extension)`.

## Review Focus

1. **Bấm đúp / gửi lại cùng một lần chấm** (`ClientReviewId` trùng, kể cả hai request song song): lịch chỉ đi một bước, request sau nhận lại đúng trạng thái đã lưu, không lỗi 500. Test ở Task 6.
2. **Ôn quanh nửa đêm và 4 giờ sáng**: ôn lúc 1 giờ sáng vẫn tính vào hạn mức của "hôm qua"; câu hẹn 1 ngày ôn lúc 23 giờ thì sáng hôm sau đến hạn. Test ở Task 3 (ranh giới ngày) và Task 5 (đếm câu mới đã học trong ngày).
3. **Mất quyền xem bộ khi đã có lịch** (bộ chuyển Private, bị gỡ khỏi thư mục chia sẻ, bộ bị xoá, câu bị xoá): câu biến khỏi số đếm, phiên và "Ôn tất cả"; chấm câu đó bị từ chối; dòng lịch vẫn còn. Test ở Task 4 và Task 6.
4. **Thư mục chứa bộ của người khác / cùng câu xuất hiện qua nhiều đường** (bộ công khai trong thư mục, bộ vừa được chia sẻ vừa nằm trong thư mục): mỗi câu đúng một lần trong phiên và trong tổng số đếm. Test ở Task 4 và Task 5.
5. **Thẻ từ vựng nháp (chưa có nghĩa)** trong bộ đang ôn: không tính vào "Mới", không vào phiên, không làm lệch số "Mới" so với số câu thật sự hiện ra. Test ở Task 4.

---

## Backend (`AIQuizzizz-Backend`)

### Task 1: Mô hình dữ liệu, migration, đồng hồ giả cho test

**Files:**
- Create: `src/Domain/Entities/ReviewEntities.cs`
- Create: `src/Infrastructure/Data/Configurations/ReviewConfiguration.cs`
- Modify: `src/Application/Common/Interfaces/IApplicationDbContext.cs`, `src/Infrastructure/Data/ApplicationDbContext.cs` (3 `DbSet`)
- Create: migration `src/Infrastructure/Data/Migrations/<timestamp>_SpacedReview.cs` (+ Designer, snapshot)
- Modify: `src/Domain/Constants/ErrorCodes.cs`
- Create: `tests/Application.FunctionalTests/Fakes/MutableTimeProvider.cs`; Modify: `tests/Application.FunctionalTests/CustomWebApplicationFactory.cs`, `tests/Application.FunctionalTests/Testing.cs`
- Test: `tests/Application.FunctionalTests/Reviews/ReviewDataModelTests.cs`

**Interfaces:**
- Produces (namespace `CleanArchitectureBase.Domain.Entities`):
  - `public enum ReviewState { New = 0, Learning = 1, Review = 2, Relearning = 3 }` (`New` chỉ dùng trong log; bảng lịch không lưu `New`).
  - `UserQuestionReview { Guid UserId; Guid QuestionId; ReviewState State; int? Step; double Stability; double Difficulty; DateTimeOffset Due; DateTimeOffset LastReview; int Reps; int Lapses; Question? Question }` — khoá `(UserId, QuestionId)`, index `(UserId, Due)`, FK `Question` (Cascade), FK `User` (Cascade).
  - `ReviewLog { Guid Id; Guid UserId; Guid QuestionId; int Rating; ReviewState StateBefore; DateTimeOffset? DueBefore; double StabilityAfter; double DifficultyAfter; DateTimeOffset DueAfter; DateTimeOffset ReviewedAt; int? DurationMs; Guid ClientReviewId }` — unique `(UserId, ClientReviewId)`, index `(UserId, ReviewedAt)`.
  - `UserReviewSetting { Guid UserId (khoá); int NewCardsPerDay = 20; int MaxReviewsPerDay = 200; string TimeZone = "Asia/Ho_Chi_Minh" }` — `TimeZone` max 64.
  - Mã lỗi: `REVIEW_QUESTION_NOT_FOUND`, `REVIEW_INVALID_SCOPE`.
  - Test: `MutableTimeProvider : TimeProvider` (singleton, `SetUtcNow(DateTimeOffset)`, `Reset()` về giờ hệ thống) thay `TimeProvider` trong factory; `Testing.SetUtcNow(DateTimeOffset)`; `ResetState()` gọi `Reset()`.

- [ ] **Step 1: Viết test lỗi** `ReviewDataModelTests`:
  - `ShouldPersistReviewRowsAndSetting`: thêm `UserQuestionReview { State = ReviewState.Relearning, Step = 0, Stability = 1.5, Difficulty = 6.2, Due, LastReview, Reps = 3, Lapses = 1 }`, `ReviewLog { StateBefore = ReviewState.New, Rating = 3 }`, `UserReviewSetting { NewCardsPerDay = 5 }` → đọc lại đúng giá trị, `State == Relearning`, `StateBefore == New`.
  - `DuplicateClientReviewId_IsRejectedByDatabase`: hai `ReviewLog` cùng `UserId` + `ClientReviewId` → `DbUpdateException`.
- [ ] **Step 2: Chạy** `test.sh 'tests/Application.FunctionalTests --filter FullyQualifiedName~ReviewDataModelTests'` → FAIL (không biên dịch).
- [ ] **Step 3: Thêm entity, config, `DbSet`, mã lỗi, `MutableTimeProvider`**; tạo migration `dotnet ef migrations add SpacedReview -p src/Infrastructure -s src/Web -o Data/Migrations`. Kiểm tra migration chỉ tạo 3 bảng + index, không đụng bảng cũ.
- [ ] **Step 4: Chạy lại** → PASS. Chạy thêm `--filter FullyQualifiedName~EssaySets` → PASS (đồng hồ giả không phá audit).
- [ ] **Step 5: Commit** `feat: bảng lịch ôn, nhật ký ôn và cài đặt ôn tập`

### Task 2: FSRS scheduler (thuần, không DB)

**Files:**
- Create: `src/Application/Reviews/Fsrs/FsrsScheduler.cs`, `src/Application/Reviews/Fsrs/FsrsCard.cs`
- Test: `tests/Application.UnitTests/Reviews/FsrsSchedulerTests.cs`

**Interfaces:**
- Produces (namespace `CleanArchitectureBase.Application.Reviews.Fsrs`):
  - `public enum FsrsRating { Again = 1, Hard = 2, Good = 3, Easy = 4 }`
  - `public sealed record FsrsCard(ReviewState State, int? Step, double? Stability, double? Difficulty, DateTimeOffset Due, DateTimeOffset? LastReview)` với `public static FsrsCard New(DateTimeOffset now)` = `(Learning, 0, null, null, now, null)` (giống `Card()` của py-fsrs).
  - `public sealed class FsrsScheduler` — ctor `(bool enableFuzzing = true, Func<double>? random = null)` (`random` trả `[0,1)`, mặc định `Random.Shared.NextDouble`); `FsrsCard Review(FsrsCard card, FsrsRating rating, DateTimeOffset now)`; `TimeSpan PreviewInterval(FsrsCard card, FsrsRating rating, DateTimeOffset now)` (= `Review` với fuzz tắt, trả `Due - now`); `double Retrievability(FsrsCard card, DateTimeOffset now)`.

Port **đúng từng nhánh** `Scheduler.review_card` của py-fsrs (FSRS-6) theo các hằng số và công thức dưới đây. `days_since_last_review` và `elapsed_days` = số ngày nguyên của `(now - lastReview)` (`TimeSpan.Days`).

```text
W = [0.212, 1.2931, 2.3065, 8.2956, 6.4133, 0.8334, 3.0194, 0.001, 1.8722, 0.1666, 0.796,
     1.4835, 0.0614, 0.2629, 1.6483, 0.6014, 1.8729, 0.5425, 0.0912, 0.0658, 0.1542]
DECAY = -W[20];  FACTOR = 0.9^(1/DECAY) - 1;  STABILITY_MIN = 0.001;  D ∈ [1, 10]
R(t,S)          = (1 + FACTOR * t / S)^DECAY
S0(G)           = max(W[G-1], STABILITY_MIN)
D0(G)           = W[4] - e^(W[5]*(G-1)) + 1            (clamp khi khởi tạo; không clamp khi làm mục tiêu mean-reversion)
next_D(D,G)     = clamp( W[7]*D0(Easy) + (1-W[7]) * (D + (10-D) * (-W[6]*(G-3)) / 9) )
short_S(S,G)    = max(STABILITY_MIN, S * inc),  inc = e^(W[17]*(G-3+W[18])) * S^(-W[19]),  inc = max(inc,1) nếu G ≥ Hard
recall_S        = S * (1 + e^W[8] * (11-D) * S^(-W[9]) * (e^((1-R)*W[10]) - 1) * (G==Hard ? W[15] : 1) * (G==Easy ? W[16] : 1))
forget_S        = min( W[11] * D^(-W[12]) * ((S+1)^W[13] - 1) * e^((1-R)*W[14]),  S / e^(W[17]*W[18]) )
next_S          = max(STABILITY_MIN, G==Again ? forget_S : recall_S)
interval(S)     = clamp( round_even( S/FACTOR * (0.9^(1/DECAY) - 1) ), 1, 36500 ) ngày
Learning/Relearning (steps L): Again → step 0, L[0];  Hard → step giữ nguyên, step 0: (L[0]+L[1])/2 nếu |L|≥2, L[0]*1.5 nếu |L|=1, còn lại L[step];
  Good → step+1 == |L| ? sang Review + interval(S) : step+1, L[step+1];  Easy → Review + interval(S);
  thẻ chưa có S/D → S0, D0(clamp); <1 ngày từ lần trước → short_S + next_D; ngược lại next_S(R) + next_D.
Review: <1 ngày → short_S, ngược lại next_S(R); luôn next_D; Again → Relearning step 0, relearning L[0]; còn lại interval(S).
Fuzz (chỉ khi kết quả ở Review và interval ≥ 2.5 ngày): delta = 1 + Σ factor*max(min(ivl,end)-start, 0) với
  (2.5,7,0.15),(7,20,0.1),(20,∞,0.05); min = max(2, round_even(ivl-delta)); max = min(round_even(ivl+delta), 36500); min = min(min,max);
  ivl' = min(floor(random()*(max-min+1) + min), 36500).
Due = now + interval; LastReview = now.
```

- [ ] **Step 1: Viết test lỗi** `FsrsSchedulerTests` (fuzz tắt trừ khi ghi khác):
  - `RatingSequence_MatchesReferenceIntervals`: bắt đầu `FsrsCard.New(2022-11-29 12:30:00Z)`, chuỗi `Good×6, Again, Again, Good×5`, mỗi lần ôn tại `Due` của lần trước; `(Due - LastReview).Days` lần lượt = `[0, 2, 11, 46, 163, 498, 0, 0, 2, 4, 7, 12, 21]`.
  - `RepeatedEasy_DifficultyFloorsAtOne`: 10 lần `Easy` tại `2022-11-29 12:30:00Z + i` tick → `Difficulty == 1.0`.
  - `MemoState_MatchesReference`: `Again, Good×5` với khoảng cách ngày `[0, 0, 1, 3, 8, 21]` cộng dồn từ `2022-11-29 12:30:00Z` (fuzz bật) → `Stability ≈ 53.62691`, `Difficulty ≈ 6.3574867` (sai số 1e-4).
  - `LearningSteps`: thẻ mới `Again` → `Due - now == 1 phút`, `State == Learning`; thẻ mới `Hard` → 5,5 phút; thẻ mới `Good` → 10 phút, `Step == 1`; thẻ mới `Easy` → `State == Review`.
  - `ReviewAgain_GoesToRelearningTenMinutes`: thẻ `Review` (S=10, D=5, LastReview 10 ngày trước) `Again` → `Relearning`, `Step == 0`, `Due - now == 10 phút`.
  - `Fuzz_StaysInsideRange`: `random = () => 0.0` và `() => 0.999999` cho thẻ Review ra interval gốc 46 ngày → kết quả nằm trong `[min,max]` tính theo công thức fuzz; `PreviewInterval` không đổi theo `random`.
- [ ] **Step 2: Chạy** `dotnet test tests/Application.UnitTests --filter "FullyQualifiedName~FsrsSchedulerTests"` (unit test chạy được trên laptop, không cần Docker) → FAIL.
- [ ] **Step 3: Cài `FsrsScheduler`** theo khối công thức trên.
- [ ] **Step 4: Chạy lại** → PASS.
- [ ] **Step 5: Commit** `feat: lập lịch FSRS-6 cho ôn tập`

### Task 3: Ngày ôn, cài đặt ôn tập, API `/api/Review/Settings`

**Files:**
- Create: `src/Application/Reviews/ReviewDay.cs`
- Create: `src/Application/Reviews/Settings/ReviewSettingCommands.cs` (query + command + validator + DTO)
- Create: `src/Web/Endpoints/ReviewEndpoints.cs`
- Test: `tests/Application.UnitTests/Reviews/ReviewDayTests.cs`, `tests/Application.FunctionalTests/Reviews/ReviewSettingTests.cs`

**Interfaces:**
- Produces:
  - `public static class ReviewDay { public const int DayStartHour = 4; public const string DefaultTimeZone = "Asia/Ho_Chi_Minh"; public static (DateTimeOffset StartUtc, DateTimeOffset EndUtc) Window(DateTimeOffset nowUtc, string? timeZoneId); }`
  - `ReviewSettingDto { int NewCardsPerDay; int MaxReviewsPerDay; string TimeZone }`; `GetReviewSettingQuery : IRequest<ReviewSettingDto>` (chưa có dòng → mặc định); `UpdateReviewSettingCommand { int NewCardsPerDay; int MaxReviewsPerDay; string TimeZone } : IRequest<ReviewSettingDto>` (upsert). Validator: hai số trong `[0, 9999]`; `TimeZone` hợp lệ theo `ExtensionValidation.IsTimeZoneId`.
  - Endpoint group `Review` (`/api/Review`): `GET Settings`, `PUT Settings`. `[Authorize]` trên cả hai.

- [ ] **Step 1: Viết test lỗi**
  - `ReviewDayTests`: `Window(2026-12-11T20:30Z, "Asia/Ho_Chi_Minh")` → `(2026-12-10T21:00Z, 2026-12-11T21:00Z)`; `Window(2026-12-11T21:00Z, ...)` → `(2026-12-11T21:00Z, 2026-12-12T21:00Z)`; `"Invalid/Zone"` và `null` cho cùng kết quả như `Asia/Ho_Chi_Minh`; `"UTC"` với `2026-12-11T03:59Z` → bắt đầu `2026-12-10T04:00Z`.
  - `ReviewSettingTests`: `Get_WithoutRow_ReturnsDefaults` (20, 200, `Asia/Ho_Chi_Minh`); `Update_ThenGet_ReturnsSaved`; `Update_RejectsOutOfRange` (`NewCardsPerDay = 10000` → `ValidationException`); `Update_RejectsBadTimeZone`.
- [ ] **Step 2: Chạy** unit test trên laptop và functional qua `test.sh '... --filter FullyQualifiedName~ReviewSettingTests'` → FAIL.
- [ ] **Step 3: Cài** `ReviewDay`, query/command, endpoint.
- [ ] **Step 4: Chạy lại** → PASS.
- [ ] **Step 5: Commit** `feat: ngày ôn bắt đầu 4 giờ sáng và cài đặt ôn tập`

### Task 4: Lọc câu được ôn, hạn mức trong ngày, số đếm

**Files:**
- Create: `src/Application/Reviews/Services/ReviewService.cs` (interface + class); Modify: `src/Infrastructure/DependencyInjection.cs` (đăng ký scoped)
- Create: `src/Application/Reviews/Queries/ReviewCountQueries.cs` (`GetReviewCountsQuery`, `GetReviewDueSummaryQuery`, DTO)
- Modify: `src/Web/Endpoints/ReviewEndpoints.cs`
- Test: `tests/Application.FunctionalTests/Reviews/ReviewCountTests.cs`

**Interfaces:**
- Consumes: entity Task 1, `ReviewDay` Task 3.
- Produces:
  - `public sealed record ReviewDayState(DateTimeOffset StartUtc, DateTimeOffset EndUtc, int NewRemaining, int ReviewRemaining)`.
  - `public interface IReviewService`:
    - `Task<ReviewDayState> GetDayStateAsync(Guid userId, DateTimeOffset nowUtc, CancellationToken ct)` — đọc cài đặt (hoặc mặc định), `NewRemaining = max(0, NewCardsPerDay - số ReviewLog trong cửa sổ có StateBefore == New)`, `ReviewRemaining = max(0, MaxReviewsPerDay - số ReviewLog trong cửa sổ có StateBefore == Review)`.
    - `Task<IQueryable<Question>> ReviewableQuestionsAsync(Guid userId, CancellationToken ct)` — câu `!IsDeleted`, bộ `!IsDeleted && Kind == Quiz`, bộ xem được: Admin/Moderator (`IIdentityService.IsInAnyRoleAsync`, gọi một lần) xem tất cả; còn lại `Public` ∨ có `QuestionSetUser` ∨ thuộc lớp có `ClassUser` là mình ∨ nằm trong thư mục chưa xoá có `FolderUser` là mình. **Chưa** lọc `IsPlayable` (không dịch được sang SQL).
    - `static bool IsPlayable(Question q)` = `FlashcardQuizBuilder.IsPlayable(q)`; mọi chỗ đếm "Mới" lọc thẻ `LanguageFlashcard` trong bộ nhớ (chỉ đọc `Id, QuestionSetId, Type, DataJson` của câu `LanguageFlashcard` chưa có lịch), các loại khác đếm bằng SQL.
  - `GetReviewCountsQuery { List<Guid> QuestionSetIds; List<Guid> FolderIds } : IRequest<ReviewCountsDto>`; validator mỗi danh sách tối đa 100 phần tử. `ReviewCountsDto { List<ReviewCountItemDto> Sets; List<ReviewCountItemDto> Folders }`, `ReviewCountItemDto { Guid Id; int New; int Due }`.
    - `Due` = câu có lịch, `Due < EndUtc`: phần `Learning/Relearning` tính hết + phần `Review` tối đa `ReviewRemaining`. `New` = `min(số câu chơi được chưa có lịch, NewRemaining)`.
    - Thư mục: chỉ thư mục mình là thành viên (khác → bỏ qua, không lỗi); gộp câu các bộ trong thư mục, mỗi `QuestionId` một lần.
    - Bộ không xem được / không tồn tại → trả `New = 0, Due = 0` (không lỗi). Truy vấn **cố định số lượng** theo request, không theo số bộ.
  - `GetReviewDueSummaryQuery : IRequest<ReviewDueSummaryDto>`, `ReviewDueSummaryDto { int Due; int SetCount }` — mọi câu có lịch được ôn, cùng luật `Due` ở trên; `SetCount` = số bộ có câu đến hạn.
  - Endpoint: `POST /api/Review/Counts` (body = query), `GET /api/Review/Due`.

- [ ] **Step 1: Viết test lỗi** `ReviewCountTests` (dùng `SetUtcNow`, tạo lịch trực tiếp bằng `AddAsync`):
  - `Counts_NewIsCappedByDailyLimit`: bộ 30 câu, cài đặt `NewCardsPerDay = 20`, đã có 5 `ReviewLog` `StateBefore = New` hôm nay → bộ `New = 15`.
  - `Counts_DueIncludesLearningAndCapsReview`: 3 câu `Review` quá hạn + 2 câu `Relearning` đến hạn, `MaxReviewsPerDay = 2` → `Due = 4`; câu `Review` hạn ngày mai không tính.
  - `Counts_ExcludesDraftFlashcardsDeletedAndEssay`: thẻ từ vựng chưa có nghĩa, câu đã xoá, bộ tự luận → không tính.
  - `Counts_LostAccess_ReturnsZero`: bộ Private của người khác có lịch của mình → `New = 0, Due = 0`; `GetReviewDueSummary` cũng không tính.
  - `Counts_Folder_DedupesAndSkipsNonMember`: thư mục gồm bộ A (của mình) + bộ B (công khai của người khác) → tổng đúng, câu không đếm hai lần; thư mục của người khác (không chia sẻ) → không có trong `Folders`.
  - `DueSummary_CountsSets`: câu đến hạn ở 2 bộ → `Due` đúng, `SetCount = 2`.
  - `DayState_CountsLogsInsideWindowOnly`: log lúc `2026-12-11T20:59Z` (03:59 giờ VN) không tính vào ngày bắt đầu `2026-12-11T21:00Z`.
- [ ] **Step 2: Chạy** `test.sh '... --filter FullyQualifiedName~ReviewCountTests'` → FAIL.
- [ ] **Step 3: Cài** `ReviewService`, hai query, endpoint.
- [ ] **Step 4: Chạy lại** → PASS.
- [ ] **Step 5: Commit** `feat: đếm câu mới và câu đến hạn cho bộ, thư mục, toàn bộ`

### Task 5: Phiên ôn

**Files:**
- Create: `src/Application/Reviews/Queries/GetReviewSessionQuery.cs` (query, validator, handler, DTO)
- Modify: `src/Web/Endpoints/ReviewEndpoints.cs`
- Test: `tests/Application.FunctionalTests/Reviews/ReviewSessionTests.cs`

**Interfaces:**
- Consumes: `IReviewService` (Task 4), `FsrsScheduler.PreviewInterval` (Task 2), `QuestionResponseDto.Mapper.FromEntity(question, isCorrect: null, flashcardPool: ...)` (thẻ từ vựng thành trắc nghiệm có `OriginalType = "LanguageFlashcard"` và `questionData.flashcard`, media được ký sẵn).
- Produces:
  - `public enum ReviewScopeKind { Set, Folder, Due }`; `GetReviewSessionQuery { ReviewScopeKind Scope; Guid? Id } : IRequest<ReviewSessionDto>`; validator: `Id` bắt buộc khi `Set`/`Folder`, rỗng khi `Due`.
  - `ReviewSessionDto { List<ReviewCardDto> Cards; int NewRemaining; int ReviewRemaining; DateTimeOffset DayEndUtc; string? Title }` (`Title` = tên bộ/thư mục).
  - `ReviewCardDto { QuestionResponseDto Question; Guid QuestionSetId; string State; DateTimeOffset? Due; ReviewPreviewDto Preview }` — `State` = `ReviewState.ToString()` (API không có `JsonStringEnumConverter` nên enum trong DTO trả ra phải là chuỗi, như `QuestionResponseDto.Type`); câu mới `"New"`.; `ReviewPreviewDto { long AgainSeconds; long HardSeconds; long GoodSeconds; long EasySeconds }`.
  - Endpoint `GET /api/Review/Session?scope=Set|Folder|Due&id=` (`scope` nhận tên enum, không phân biệt hoa thường; giá trị khác → `REVIEW_INVALID_SCOPE`).
- Quy tắc:
  - Quyền: `Set` → `CanUserViewQuestionSet` + `Kind == Quiz` (khác → `QUESTION_SET_NOT_FOUND`/`COMMON_FORBIDDEN`/`QUESTION_SET_KIND_NOT_SUPPORTED` như Learn); `Folder` → phải là `FolderUser` của thư mục chưa xoá (khác → `FOLDER_NOT_FOUND`); rồi `CanLearn` (khác → `PLAN_REQUIRE_PLAN`).
  - Tối đa **50 thẻ** mỗi lần gọi; Frontend gọi lại khi hết. Thứ tự lấy: (1) `Learning/Relearning` có `Due < EndUtc`, `Due` tăng dần; (2) `Review` có `Due < EndUtc`, `Due` tăng dần, tối đa `ReviewRemaining`; (3) với `Set`/`Folder`: câu chơi được chưa có lịch, tối đa `NewRemaining`, theo (`FolderQuestionSet.Created` tăng dần khi là thư mục) rồi `Question.Order`, `Question.Created`, `Question.Id`.
  - Trộn: nhóm (1) đứng đầu; câu mới chèn đều vào giữa nhóm (2): câu mới thứ `k` (từ 0) đứng sau `floor((k+1) * n2 / (m+1))` câu ôn (`n2` câu ôn, `m` câu mới).
  - `Preview` tính tại thời điểm gọi bằng `PreviewInterval` (fuzz tắt); câu mới dùng `FsrsCard.New(now)`.

- [ ] **Step 1: Viết test lỗi** `ReviewSessionTests`:
  - `SetSession_OrdersLearningThenMixesNewIntoReviews`: 1 câu `Learning` đến hạn, 4 câu `Review` đến hạn, 2 câu mới → thẻ 0 là câu Learning; câu mới nằm ở vị trí sau câu ôn thứ 1 và thứ 2 theo công thức (`floor(1*4/3)=1`, `floor(2*4/3)=2`).
  - `SetSession_RespectsLimitsAndCap50`: bộ 80 câu mới, `NewCardsPerDay = 9999` → 50 thẻ; `NewCardsPerDay = 3` → 3 thẻ mới.
  - `DueSession_HasNoNewCards`: bộ có câu mới + câu đến hạn → `Due` chỉ trả câu đến hạn.
  - `FolderSession_DedupesAndOrdersBySetAddedTime`: bộ thêm vào thư mục trước có câu mới đứng trước.
  - `Session_PreviewMatchesScheduler`: câu mới → `AgainSeconds = 60`, `HardSeconds = 330`, `GoodSeconds = 600`, `EasySeconds = 691200` (S0(Easy) = 8.2956 → 8 ngày).
  - `Session_RejectsWithoutPlan` (`RunAsUserWithPlanAsync(canLearn: false)` → `PLAN_REQUIRE_PLAN`); `Session_RejectsEssaySet`; `FolderSession_RejectsNonMember`.
  - `Session_FlashcardIsQuizViewWithBack`: thẻ từ vựng có nghĩa → `Question.OriginalType == "LanguageFlashcard"`, có `QuestionData.Flashcard`.
- [ ] **Step 2: Chạy** `test.sh '... --filter FullyQualifiedName~ReviewSessionTests'` → FAIL.
- [ ] **Step 3: Cài** query + endpoint.
- [ ] **Step 4: Chạy lại** → PASS.
- [ ] **Step 5: Commit** `feat: phiên ôn theo bộ, thư mục và tất cả câu đến hạn`

### Task 6: Chấm một câu

**Files:**
- Create: `src/Application/Reviews/Commands/SubmitReviewCommand.cs`
- Modify: `src/Web/Endpoints/ReviewEndpoints.cs`
- Test: `tests/Application.FunctionalTests/Reviews/SubmitReviewTests.cs`

**Interfaces:**
- Consumes: `IReviewService.ReviewableQuestionsAsync`, `FsrsScheduler` (đăng ký singleton `FsrsScheduler` fuzz bật trong `Infrastructure/DependencyInjection.cs`; test functional không khẳng định giá trị fuzz).
- Produces:
  - `SubmitReviewCommand { Guid QuestionId; int Rating; Guid ClientReviewId; int? DurationMs } : IRequest<ReviewCardStateDto>`; validator: `Rating` 1–4, `ClientReviewId` khác rỗng, `DurationMs` null hoặc `[0, 3600000]`.
  - `ReviewCardStateDto { Guid QuestionId; string State; DateTimeOffset Due; ReviewPreviewDto Preview }` (`State` dạng chuỗi như Task 5) (`Preview` tính cho lần ôn tiếp theo tại `Due`, dùng cho câu quay lại trong phiên).
  - Endpoint `POST /api/Review/Answer`.
- Quy tắc: câu không nằm trong `ReviewableQuestionsAsync` hoặc không chơi được → `REVIEW_QUESTION_NOT_FOUND`; `CanLearn` sai → `PLAN_REQUIRE_PLAN`. Đã có `ReviewLog` cùng `(UserId, ClientReviewId)` → trả trạng thái hiện tại, không ghi gì. Ghi lịch + log trong một `SaveChanges`; gặp vi phạm unique `(UserId, ClientReviewId)` (`PostgresException.SqlState == "23505"`) → bỏ thay đổi, đọc lại và trả trạng thái hiện tại. `Reps += 1`; `Lapses += 1` khi `Again` ở trạng thái `Review`; `StateBefore = New` khi chưa có dòng lịch.

- [ ] **Step 1: Viết test lỗi** `SubmitReviewTests`:
  - `FirstGood_CreatesLearningRowAndLog`: câu mới, `Rating = 3` → dòng `State = Learning`, `Step = 1`, `Due = now + 10 phút`, `Reps = 1`; log `StateBefore = New`.
  - `AgainOnReview_CountsLapseAndRelearns`: dòng `Review` → `Again` → `Relearning`, `Lapses = 1`, `Due = now + 10 phút`.
  - `SameClientReviewId_IsIdempotent`: gửi hai lần cùng `ClientReviewId` → một log, `Reps = 1`, hai kết quả bằng nhau; gửi song song (`Task.WhenAll`) → vẫn một log, không ném lỗi.
  - `Rejects_LostAccess_Deleted_Essay_Draft`: bộ thành Private của người khác, câu đã xoá, câu tự luận, thẻ nháp → `REVIEW_QUESTION_NOT_FOUND`; dòng lịch cũ không đổi.
  - `Rejects_WithoutPlan`; `Rejects_InvalidRating` (`0`, `5` → `ValidationException`).
  - `LearnReset_DoesNotTouchReviews`: có lịch ôn, gọi `ResetQuestionSetHistoryCommand` của Learn → dòng lịch còn nguyên.
- [ ] **Step 2: Chạy** `test.sh '... --filter FullyQualifiedName~SubmitReviewTests'` → FAIL.
- [ ] **Step 3: Cài** command + endpoint.
- [ ] **Step 4: Chạy lại** → PASS; chạy `--filter FullyQualifiedName~Reviews` → PASS.
- [ ] **Step 5: Commit** `feat: chấm câu ôn tập, chống chấm trùng`

### Task 7: Thư viện lọc "Đang ôn", Extension đưa bộ theo kỳ vào thư mục

**Files:**
- Modify: `src/Application/QuestionSets/Queries/SearchOwnAndSharedQuestionSetQuery.cs` (validator nhận `"Reviewing"`), `src/Infrastructure/DomainServices/QuestionSetService.cs` (`SearchOwnAndSharedQuestionSetsAsync`)
- Create: `src/Application/Extension/ExtensionFolder.cs`; Modify: `src/Application/Extension/CaptureFlashcardCommand.cs` (`ResolveTargetSet`), `src/Web/Program.cs` (backfill lúc khởi động)
- Test: `tests/Application.FunctionalTests/Reviews/ReviewingFilterTests.cs`, `tests/Application.FunctionalTests/Reviews/ExtensionFolderTests.cs`

**Interfaces:**
- Consumes: `IReviewService.ReviewableQuestionsAsync`.
- Produces:
  - `FilterBy == "Reviewing"`: bộ `Kind == Quiz` có ít nhất một `UserQuestionReview` của mình **và** nằm trong `ReviewableQuestionsAsync` (không đòi `QuestionSetUser`); sắp xếp/phân trang như các bộ lọc khác.
  - `public static class ExtensionFolder { public const string Name = "Flashcards (Extension)"; public static Task AddSetAsync(IApplicationDbContext db, Guid userId, Guid questionSetId, CancellationToken ct); public static Task<int> BackfillAsync(IApplicationDbContext db, CancellationToken ct); }`
    - `AddSetAsync`: tìm thư mục chưa xoá mình sở hữu tên đúng `Name` (không phân biệt hoa thường, như `CreateFolderCommand`), chưa có thì tạo (`Folder` + `FolderUser Owner`), thêm `FolderQuestionSet` nếu chưa có. Không tự `SaveChanges` (người gọi lưu).
    - `BackfillAsync`: với mỗi người có `ExtensionSettings`, mọi bộ chưa xoá họ sở hữu có tên khớp `^Flashcards \d{4}-(\d{2}-\d{2}|W\d{2}|\d{2})$` mà chưa nằm trong thư mục đó → thêm; trả số bộ đã thêm; chạy lại trả 0.
  - `ResolveTargetSet` gọi `AddSetAsync` **chỉ khi vừa tạo** bộ theo kỳ mới. `Program.cs` gọi `BackfillAsync` trong scope lúc khởi động (cạnh `LoadLegacyKeysAsync`), ghi log số bộ.

- [ ] **Step 1: Viết test lỗi**
  - `ReviewingFilterTests`: `Reviewing_ListsPublicSetOfOthersWithMyReviews` (bộ công khai người khác + mình có lịch → có trong kết quả; bộ mình sở hữu chưa ôn → không có); `Reviewing_HidesSetAfterLostAccess`.
  - `ExtensionFolderTests`: `Capture_NewPeriodSet_AddsToExtensionFolder` (chế độ Daily, bắt thẻ đầu tiên → thư mục `Flashcards (Extension)` chứa bộ mới); `Capture_SecondCardSameDay_DoesNotDuplicate`; `Capture_FixedMode_NoFolder`; `Backfill_IsIdempotent` (2 bộ kỳ cũ + 1 bộ tên khác → lần 1 trả 2, lần 2 trả 0).
- [ ] **Step 2: Chạy** `test.sh '... --filter "FullyQualifiedName~ReviewingFilterTests|FullyQualifiedName~ExtensionFolderTests"'` → FAIL.
- [ ] **Step 3: Cài** bộ lọc, `ExtensionFolder`, gọi trong `ResolveTargetSet` và `Program.cs`.
- [ ] **Step 4: Chạy lại** → PASS; chạy thêm `--filter FullyQualifiedName~Extension` (unit) và `FullyQualifiedName~QuestionSets` (functional) → PASS.
- [ ] **Step 5: Commit** `feat: lọc bộ đang ôn và thư mục cho bộ Extension theo kỳ`; cập nhật `CHANGELOG.md` `[Unreleased]` (Added: ôn tập FSRS, API `/api/Review`, bộ lọc `Reviewing`, thư mục Extension) trong cùng commit hoặc commit `docs:` riêng.

---

## Frontend (`AIQuizzizz-Frontend`, nhánh `feat/spaced-review`)

### Task 8: API, model và các service thuần

**Files:**
- Create: `src/api/ApiReview.ts`, `src/models/response/review.ts`, `src/models/request/review.ts`
- Create: `src/services/AnswerCheckService.ts`, `src/services/ReviewQueueService.ts`, `src/services/ReviewIntervalService.ts`
- Test: `src/services/__tests__/AnswerCheckService.spec.ts`, `ReviewQueueService.spec.ts`, `ReviewIntervalService.spec.ts`

**Interfaces:**
- Consumes: API Task 3–6. JSON camelCase; `state` là chuỗi `"New" | "Learning" | "Review" | "Relearning"`.
- Produces:
  - `ApiReview`: `getSession(scope: "Set" | "Folder" | "Due", id?: string)`, `answer(body: ReviewAnswerBody)`, `getCounts(questionSetIds: string[], folderIds: string[])`, `getDue()`, `getSettings()`, `updateSettings(body)` (cùng kiểu `Api.get/post/put` như `ApiEssaySet.ts`).
  - Kiểu: `ReviewCard`, `ReviewPreview`, `ReviewSession`, `ReviewCardState`, `ReviewCountItem`, `ReviewCounts`, `ReviewDueSummary`, `ReviewSetting`, `ReviewAnswerBody { questionId; rating: 1|2|3|4; clientReviewId; durationMs? }`.
  - `AnswerCheckService` (chép **nguyên logic** từ `learn.vue`, dạng hàm thuần nhận câu hỏi + câu trả lời): `checkMultipleChoice(question, selectedIds: string[]): boolean`, `checkOrdering(userOrder: {correctOrder:number}[]): boolean`, `checkMatching(question, leftIds: string[], rightIds: string[]): boolean`, `normalizeShortText(text: string): string`, `checkShortText(question, answer: string): boolean`.
  - `ReviewQueueService` (không phụ thuộc Vue):
    - `class ReviewQueue { constructor(cards: ReviewCard[]); current(): ReviewCard | null; next(): ReviewCard | null; requeue(card: ReviewCard, dueUtc: Date, now: Date): void; get remaining(): { new: number; learning: number; review: number }; append(cards: ReviewCard[]): void }`.
    - `requeue`: câu còn học (Learning/Relearning, `due` trước `dayEnd`) chèn vào hàng đợi **không sớm hơn 3 thẻ** sau vị trí hiện tại và không trước khi tới `due`; nếu hàng đợi không còn thẻ nào khác thì thẻ học lại được lấy ngay dù chưa tới `due` (học trước, tối đa 20 phút). `append` bỏ qua `questionId` đã có trong hàng đợi.
    - `newClientReviewId(): string` dùng `crypto.randomUUID()`.
  - `ReviewIntervalService.formatInterval(seconds: number, t): string`: `< 3600` → phút (làm tròn, tối thiểu 1) `review.interval.minutes`; `< 86400` → giờ; `< 30 ngày` → ngày; `< 365 ngày` → tháng (1 chữ số thập phân nếu < 10); còn lại → năm (1 chữ số thập phân nếu < 10).

- [ ] **Step 1: Tạo nhánh** `git checkout -b feat/spaced-review` trong Frontend.
- [ ] **Step 2: Viết test lỗi**:
  - `AnswerCheckService.spec`: các ca đúng/sai cho từng loại, gồm điền ngắn khác hoa thường/khoảng trắng/dấu nháy cong vẫn đúng; trắc nghiệm chọn thiếu một đáp án đúng → sai.
  - `ReviewQueueService.spec`: `requeue` thẻ `Again` khi còn 5 thẻ → thẻ đó quay lại sau ít nhất 3 thẻ; khi hàng đợi chỉ còn chính nó → `next()` trả nó ngay; `append` không nhân đôi; `remaining` đếm đúng theo `state`.
  - `ReviewIntervalService.spec`: `60 → "1 phút"`, `330 → "6 phút"` (vn), `600 → "10 phút"`, `86400*4 → "4 ngày"`, `86400*45 → "1,5 tháng"` (vn) / `"1.5 mo"` (en), `86400*800 → "2,2 năm"`.
- [ ] **Step 3: Chạy** `npx vitest run src/services/__tests__/AnswerCheckService.spec.ts src/services/__tests__/ReviewQueueService.spec.ts src/services/__tests__/ReviewIntervalService.spec.ts` → FAIL.
- [ ] **Step 4: Cài** API, model, 3 service; thêm key i18n `review.interval.*` ở `en.json` và `vn.json`.
- [ ] **Step 5: Chạy lại** → PASS.
- [ ] **Step 6: Commit** `thêm api ôn tập và các hàm chấm đáp án, hàng đợi phiên ôn, định dạng khoảng ôn`

### Task 9: Trang ôn tập

**Files:**
- Create: `src/views/user/review/index.vue`
- Create: `src/shared/components/Review/ReviewAnswerInput.vue` (ô trả lời 4 loại: trắc nghiệm, ghép đôi, sắp xếp, điền ngắn — chép giao diện từ `learn.vue` dòng ~817–1065, dùng `AnswerCheckService`), `src/shared/components/Review/ReviewFlipCard.vue`, `src/shared/components/Review/ReviewRatingBar.vue`
- Modify: `src/router/route-user.ts` (route `User_Review`, path `/user/review`, cùng cấp với `User_QuestionSet_Learn`, `meta.title: "review"`), `src/locales/en.json`, `src/locales/vn.json`
- Test: `src/shared/components/Review/__tests__/ReviewRatingBar.spec.ts`

**Interfaces:**
- Consumes: Task 8; `RichContent`, `QuestionMediaView`, `FlashcardBack`/`FlashcardAnswerCard`, `mergeQuestionMedia` + `ApiQuestionSet` lấy lại media khi URL hết hạn (như `learn.vue` `reloadQuestionMedia`, theo `card.questionSetId`).
- Produces:
  - Query của route: `?scope=Set&id=<setId>` | `?scope=Folder&id=<folderId>` | `?scope=Due`.
  - `ReviewRatingBar` props `{ preview: ReviewPreview; mode: "flashcard" | "correct" | "wrong" }`, emit `rate(rating: 1|2|3|4)`: `flashcard` → 4 nút; `correct` → Khó/Được/Dễ; `wrong` → một nút "Tiếp" (emit `1`). Mỗi nút ghi `formatInterval`.
  - `ReviewFlipCard` props `{ card: ReviewCard; revealed: boolean }`: mặt trước = `question.questionText`, mặt sau = `FlashcardBack` của `questionData.flashcard`.
- Hành vi trang:
  - Tải `getSession`; lỗi `PLAN_REQUIRE_PLAN` → `router.back()` như Learn; `QUESTION_SET_NOT_FOUND`/`FOLDER_NOT_FOUND` → trang 404.
  - Thẻ từ vựng (`originalType === "LanguageFlashcard"`): mặt trước → nút "Hiện đáp án" → `ReviewRatingBar mode="flashcard"`.
  - Loại khác: `ReviewAnswerInput` → "Kiểm tra" → hiện đúng/sai, đáp án, giải thích (`explainText`) → `mode` `correct`/`wrong`. Nút "Không biết" trước khi trả lời = hiện đáp án + `mode="wrong"`.
  - Chấm: gửi `answer` với `clientReviewId` sinh **một lần cho mỗi lượt hiện thẻ** (bấm lại/gửi lại dùng cùng id), khoá nút tới khi có phản hồi; nhận `ReviewCardState` → nếu `Learning/Relearning` và `due < dayEndUtc` → `queue.requeue` với `preview` mới; thẻ tiếp theo.
  - Phím tắt: `Space`/`Enter` = hiện đáp án / Kiểm tra / "Được" (hoặc "Tiếp" khi sai); `1`–`4` = 4 mức (chỉ các mức đang hiện).
  - Hàng đợi hết → gọi lại `getSession` một lần; vẫn rỗng → màn "Xong phần hôm nay" (số thẻ đã ôn, số lần "Lại") + nút về trang trước.
  - Thanh trên: tên bộ/thư mục (hoặc "Tất cả câu đến hạn") + `remaining` Mới / Đang học / Ôn.
- [ ] **Step 1: Viết test lỗi** `ReviewRatingBar.spec`: `mode="flashcard"` có 4 nút với nhãn và khoảng đúng; `mode="correct"` không có nút "Lại"; `mode="wrong"` chỉ một nút, bấm emit `1`.
- [ ] **Step 2: Chạy** `npx vitest run src/shared/components/Review/__tests__/ReviewRatingBar.spec.ts` → FAIL.
- [ ] **Step 3: Cài** 3 component, trang, route, i18n (`review.*`: tiêu đề, nút, thông báo xong, nhãn phạm vi).
- [ ] **Step 4: Chạy lại** → PASS; `npm run build` → qua.
- [ ] **Step 5: Commit** `thêm trang ôn tập kiểu anki`

### Task 10: Số đếm và lối vào ở Thư viện, chi tiết bộ, Thư mục, trang chủ, Cài đặt

**Files:**
- Modify: `src/views/user/question_sets/index.vue` (số đếm + nút Ôn tập trên mỗi thẻ bộ; lựa chọn lọc `Reviewing`), `src/views/user/question_sets/detail.vue` (nút Ôn tập + số đếm cạnh Learn/Luyện thi)
- Modify: `src/views/user/folder/index.vue`, `src/views/user/folder/detail.vue` (số đếm + nút Ôn tập cho thư mục)
- Modify: `src/views/user/dashboards.vue` (ô "Hôm nay: M câu đến hạn ở K bộ [Ôn tất cả]")
- Create: `src/views/user/settings/review.vue`; Modify: `src/views/user/settings/settings.vue` (tab `review`)
- Create: `src/shared/components/Review/ReviewCountBadge.vue`
- Modify: `src/locales/en.json`, `src/locales/vn.json`, `CHANGELOG.md`
- Test: `src/shared/components/Review/__tests__/ReviewCountBadge.spec.ts`

**Interfaces:**
- Consumes: `ApiReview.getCounts`, `getDue`, `getSettings`, `updateSettings`; route `User_Review`.
- Produces: `ReviewCountBadge` props `{ counts: { new: number; due: number } | null }` → `Mới N · Đến hạn M`; cả hai bằng 0 → "Không có gì cần ôn"; `null` → không hiện.
- Quy tắc:
  - Mỗi trang gọi `getCounts` **một lần** với toàn bộ id đang hiển thị (sau khi danh sách tải xong, và lại khi đổi trang/bộ lọc); không gọi theo từng thẻ.
  - Nút Ôn tập điều hướng `User_Review` với `scope` tương ứng; `scope=Due` ở trang chủ.
  - Ô trang chủ: `due == 0` → "Không có câu nào đến hạn" (vẫn hiện ô, ẩn nút).
  - Cài đặt: 2 ô số `[0, 9999]` + chọn múi giờ (danh sách IANA từ `Intl.supportedValuesOf("timeZone")`, mặc định giá trị server trả), nút Lưu; lỗi validation hiện từ server.
- [ ] **Step 1: Viết test lỗi** `ReviewCountBadge.spec` (3 trường hợp trên).
- [ ] **Step 2: Chạy** → FAIL.
- [ ] **Step 3: Cài** badge, sửa các trang, tab cài đặt, i18n; `CHANGELOG.md` `[Unreleased]` (Added: chế độ ôn tập kiểu Anki).
- [ ] **Step 4: Chạy** `npx vitest run` (toàn bộ) → PASS; `npm run build` → qua.
- [ ] **Step 5: Commit** `hiện số câu cần ôn và nút ôn tập ở thư viện, thư mục, trang chủ, thêm cài đặt ôn tập`

---

### Task 11: Kiểm tra toàn nhánh, chạy thử, merge, deploy

- [ ] **Step 1:** Backend: `dotnet test tests/Application.UnitTests` (laptop) → PASS; functional toàn bộ qua `test.sh 'tests/Application.FunctionalTests'` → số test hỏng không vượt mức nền của `master` (lần trước: 36 test hỏng sẵn), không test `Reviews` nào hỏng.
- [ ] **Step 2:** Dựng stack thử trên Ubuntu (`essaytest/up.sh`, đổi sang nhánh này), chạy thực tế: tạo bộ 5 câu đủ 4 loại + 1 thẻ từ vựng; ôn bằng 2 tài khoản; kiểm "Lại" quay lại trong phiên, nút ghi khoảng ngày, số đếm ở Thư viện/Thư mục/trang chủ, "Ôn tất cả", Cài đặt đổi giới hạn; console không lỗi. Gỡ stack (`down.sh`).
- [ ] **Step 3:** Review toàn nhánh (một reviewer mới), sửa một lượt.
- [ ] **Step 4:** `git merge --no-ff feat/spaced-review` vào `master` ở cả hai repo (không push).
- [ ] **Step 5:** `bash deploy/deploy.sh backend frontend` (log ra file như skill `/deploy`); kiểm migration `SpacedReview` đã áp, log backfill thư mục Extension (production: 3 bộ), mọi đường dẫn qua tên miền trả 200.
