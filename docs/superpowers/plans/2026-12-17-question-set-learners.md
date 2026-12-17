# Tab "Người học" Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Chủ bộ / người có quyền sửa xem được danh sách người đã học bộ câu hỏi kèm tiến độ Học và Ôn tập, không lộ email.

**Architecture:** Một query MediatR mới gom số liệu từ `UserQuestionSetHistories` + `UserQuestionReviews` (+ `UserQuestionFlags` cho thẻ tạm hoãn) theo người, endpoint `GET QuestionSet/{id}/Learners`. Frontend thêm component `QuestionSetLearners.vue` và bọc phần danh sách câu hỏi của `detail.vue` bằng `a-tabs`.

**Tech Stack:** .NET 8 + EF Core (PostgreSQL), NUnit functional tests (Testcontainers); Vue 3 + TS + ant-design-vue 4, vitest + @vue/test-utils.

**Spec:** `AIQuizzizz-Backend/docs/superpowers/specs/2026-12-17-question-set-learners-design.md`

## Global Constraints

- Nhánh `feat/question-set-learners` ở Backend (đã có, chứa commit spec) và Frontend (tạo từ `master` ở Task 2). Merge `--no-ff` vào `master` rồi push (controller làm). Không thêm dòng `Co-Authored-By` / `Claude-Session`.
- Commit tiếng Việt: Backend `feat:`/`fix:`, Frontend câu thường không tiền tố. CHANGELOG `[Unreleased]` ở cả hai repo.
- Backend: `TreatWarningsAsErrors`, Allman, file-scoped namespace, kiểu tường minh (không `var`). Build: `dotnet build CleanArchitectureBase.sln -p:SkipNSwag=True`.
- Response KHÔNG chứa email, KHÔNG chứa UserId. `DisplayName` cắt phần từ "@" trở đi ngay trên server.
- Quyền: `IQuestionSetService.CanUserEditQuestionSet(userId, setId)`; thiếu quyền → `ErrorCodeException(ErrorCodes.USER_NOT_HAVE_PERMISSION, ...)`; bộ không có/đã xoá → `ErrorCodes.QUESTION_SET_NOT_FOUND`.
- "Bây giờ" lấy từ `TimeProvider` được inject (test đặt bằng `SetUtcNow`).
- Frontend: chuỗi mới có ở cả `src/locales/en.json` và `src/locales/vn.json`; màu chỉ biến CSS; Prettier 4 dấu cách, nháy kép, rộng 100; `npx vitest run [file]`; `npm run build` phải qua; không chạy `npm run lint` cho cả dự án.
- Test functional chạy trên Ubuntu: từ `D:/Work/AiQuizziz` chạy `bash AiQuizziz/AIQuizzizz-Backend/.superpowers/sdd/2026-12-09-essay-question-set/essaytest/test.sh 'tests/Application.FunctionalTests --filter FullyQualifiedName~QuestionSetLearners'`.

## Review Focus

- Một người có cả history lẫn review trên cùng câu → chỉ một dòng người học, số đếm không nhân đôi (test `SameUser_HistoryAndReview_OneRowNoDoubleCount`).
- Câu đã xoá mềm trong bộ → không tính vào TotalQuestions lẫn số đếm (test `DeletedQuestion_NotCounted`).
- Thẻ tạm hoãn của người A không làm giảm `ReviewDue` của người B cùng câu (test `Suspended_OnlyAffectsOwner`).
- Tên rỗng/null hoặc bắt đầu bằng "@" → `DisplayName` rỗng, frontend hiện nhãn "Người dùng" (test backend `DisplayName_Masking` + spec frontend).
- Người có quyền sửa nhưng không phải chủ (được chia sẻ Editable) vẫn xem được (test `Editor_CanView`).

---

### Task 1: Backend — query + endpoint `Learners`  (model: opus)

**Files:**
- Create: `src/Application/QuestionSets/Queries/GetQuestionSetLearnersQuery.cs` (query, handler, 2 DTO, static helper `MaskDisplayName`)
- Modify: `src/Web/Endpoints/QuestionSetEndpoints.cs` (thêm `group.MapGet(GetLearners, "{questionSetId}/Learners");` + method)
- Test: `tests/Application.FunctionalTests/QuestionSets/Queries/QuestionSetLearnersTests.cs`
- Modify: `CHANGELOG.md` (`[Unreleased]` → Added)

**Interfaces:**
- Produces (JSON camelCase qua `ApiResponse<T>`):
  - `public record GetQuestionSetLearnersQuery : IRequest<QuestionSetLearnersDto> { public Guid QuestionSetId { get; init; } }`
  - `public class QuestionSetLearnersDto { int TotalQuestions; List<QuestionSetLearnerDto> Learners }`
  - `public class QuestionSetLearnerDto { string DisplayName; bool IsMe; int LearnCorrect; int ReviewStarted; int ReviewDue; DateTimeOffset LastActivity }`
  - `public static string MaskDisplayName(string? fullName)` trong `QuestionSetLearnerNames` (static class cùng file): null/khoảng trắng → `""`; có "@" → phần trước "@" đầu tiên, trim; còn lại → trim.
  - Endpoint trả `Ok<ApiResponse<QuestionSetLearnersDto>>`, theo mẫu `GetPermissions`.

- [ ] **Step 1: Viết test functional (đỏ)** trong `QuestionSetLearnersTests : BaseTestFixture`, dùng `ReviewTestData.CreateSetAsync/AddReviewAsync`, `AddAsync<UserQuestionSetHistory>`, `AddAsync<UserQuestionFlag>`, `SetUtcNow(Now)`:
  - `Owner_SeesLearnersWithCounts`: bộ 4 câu của owner; user B (FullName `"b.learner@example.com"`) history đúng q0,q1 + sai q2, review q0 (Due = Now-1d) và q1 (Due = Now+2d); owner review q3 Due = Now-1h. Gọi query bằng owner → `TotalQuestions == 4`; B: `DisplayName == "b.learner"`, `IsMe == false`, `LearnCorrect == 2`, `ReviewStarted == 2`, `ReviewDue == 1`; owner: `IsMe == true`, `ReviewStarted == 1`, `ReviewDue == 1`; người đầu danh sách có `LastActivity` lớn nhất.
  - `Response_HasNoEmailOrUserId`: serialize kết quả bằng `System.Text.Json` → chuỗi không chứa `"@example.com"` và không chứa Id của B.
  - `SameUser_HistoryAndReview_OneRowNoDoubleCount`, `DeletedQuestion_NotCounted`, `Suspended_OnlyAffectsOwner` (theo Review Focus).
  - `NoActivity_NotListed`: user có quyền nhưng chưa học → không có trong `Learners`.
  - `NonEditor_Throws`: user khác không có quyền sửa → `ErrorCodeException` có key `USER_NOT_HAVE_PERMISSION`.
  - `Editor_CanView`: user được chia sẻ quyền sửa (dùng cách chia sẻ bộ mà các test chia sẻ hiện có dùng) gọi được.
  - `DisplayName_Masking` (thuần, không DB): `MaskDisplayName(null) == ""`, `("  ") == ""`, `("@abc") == ""`, `("an.nguyen@gmail.com") == "an.nguyen"`, `("Admin") == "Admin"`, `(" Lan ") == "Lan"`.
- [ ] **Step 2: Chạy test → đỏ** (lệnh trong Global Constraints): không biên dịch / FAIL vì chưa có query.
- [ ] **Step 3: Cài đặt query + endpoint.** Truy vấn theo tập: lấy id câu chưa xoá của bộ; gom history (đếm `IsCorrect`, max(`LastModified`, `Created`)) và review (đếm, đếm `Due <= now` mà không có flag `SuspendedAt != null` của chính user đó, max `LastReview`) theo `UserId` bằng `GroupBy` phía DB; ghép với `DomainUsers` chưa xoá; không N+1. Sắp `LastActivity` giảm dần.
- [ ] **Step 4: Build + chạy test → xanh.** `dotnet build CleanArchitectureBase.sln -p:SkipNSwag=True` 0 warning; test `~QuestionSetLearners` PASS.
- [ ] **Step 5: CHANGELOG + commit** `feat: API danh sách người học của bộ câu hỏi`.

### Task 2: Frontend — tab "Người học"  (model: sonnet)

**Files:**
- Create: `src/shared/components/QuestionSet/QuestionSetLearners.vue`
- Create: `src/shared/components/QuestionSet/__tests__/QuestionSetLearners.spec.ts`
- Create: `src/models/response/question_set/learners.ts` (`QuestionSetLearner`, `QuestionSetLearners` khớp DTO Task 1, camelCase)
- Modify: `src/api/ApiQuestionSet.ts` (`GET_LEARNERS: "QuestionSet/{questionSetId}/Learners"`, `GetLearners = async (questionSetId: string)` theo mẫu `GetPermissions`)
- Modify: `src/views/user/question_sets/detail.vue` (bọc khối `.content-item` danh sách câu hỏi — bắt đầu ở dòng có `detail_QS.other.questions` — bằng `a-tabs`)
- Modify: `src/locales/en.json`, `src/locales/vn.json` (khối `detail_QS.learners.*`), `CHANGELOG.md`

**Interfaces:**
- Consumes: endpoint Task 1, JSON `{ totalQuestions, learners: [{ displayName, isMe, learnCorrect, reviewStarted, reviewDue, lastActivity }] }`.
- Produces: `<QuestionSetLearners :question-set-id="string" @loaded="(count: number) => void" />` — tự gọi API khi mount (component chỉ mount khi tab mở lần đầu).

- [ ] **Step 1: Viết spec (đỏ)** với API mock (`vi.mock("@/api/ApiQuestionSet")`), i18n thật:
  - hiện `"b.learner"`, `"2/4"` (Học), `"2/4"` + `"1"` đến hạn (Ôn tập); người `isMe` có nhãn "(bạn)"/"(you)";
  - `displayName: ""` → hiện nhãn i18n `detail_QS.learners.unnamed` ("Người dùng"/"User");
  - `learners: []` → hiện chuỗi trống `detail_QS.learners.empty` ("Chưa có ai học bộ này"/"No one has studied this set yet");
  - emit `loaded` với số người.
- [ ] **Step 2: `npx vitest run src/shared/components/QuestionSet/__tests__/QuestionSetLearners.spec.ts` → FAIL.**
- [ ] **Step 3: Cài component + API + model + i18n.** Desktop (≥768px): bảng 4 cột Người học | Học (thanh `a-progress` nhỏ + `x/y`) | Ôn tập (`x/y thẻ · n đến hạn`) | Hoạt động (`dayjs` relativeTime theo ngôn ngữ hiện tại; dùng plugin relativeTime + locale `vi` nếu dự án đã nạp, nếu không thì định dạng ngày `DD/MM/YYYY HH:mm`). <768px: mỗi người một thẻ dọc. Trạng thái đang tải `a-skeleton`.
- [ ] **Step 4: Tích hợp vào `detail.vue`:** `a-tabs` với tab `questions` (nội dung cũ, không đổi hành vi lọc) và tab `learners` chỉ khi `permission.canEdit`, nhãn `detail_QS.learners.tab` + số người sau khi `loaded` (vd "Người học (3)"). Pane learners render lười (`v-if` theo tab đã mở). Không có quyền sửa → không có thanh tab, trang như cũ.
- [ ] **Step 5: Kiểm tra** `npx vitest run` toàn bộ xanh; `npm run build` qua.
- [ ] **Step 6: CHANGELOG + commit** `thêm tab người học trong chi tiết bộ câu hỏi`.

(Sau Task 2 controller tự chụp màn hình desktop/điện thoại sáng/tối, review cả nhánh, merge, push, deploy backend + frontend, cập nhật vault.)
