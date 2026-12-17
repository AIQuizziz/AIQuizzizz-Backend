# Changelog — AIQuizzizz-Backend

Định dạng theo [Keep a Changelog](https://keepachangelog.com/vi/1.1.0/). Nhánh gốc: `master` (`a0a8fe1`).

## [Unreleased] — 2026-10-19

### Added — Danh sách người học của bộ câu hỏi
- `GET /api/QuestionSet/{questionSetId}/Learners` → `{ totalQuestions, learners: [{ displayName, isMe, learnCorrect, reviewStarted, reviewDue, lastActivity }] }`. Chỉ chủ bộ hoặc người được chia sẻ quyền sửa: thiếu quyền trả `USER_NOT_HAVE_PERMISSION`, bộ không có/đã xoá trả `QUESTION_SET_NOT_FOUND`.
- Chỉ tính các câu chưa xoá của bộ (`totalQuestions` = số câu đó). Người học = người dùng chưa xoá, chưa bị khoá có ít nhất một dòng lịch sử Học hoặc một thẻ Ôn tập trên các câu đó, gồm cả người gọi (`isMe`). `learnCorrect` = số câu Học trả lời đúng; `reviewStarted` = số thẻ Ôn tập; `reviewDue` = số thẻ có `Due <= bây giờ` mà chính người đó không tạm ngưng và không đang hoãn (`BuriedUntil` chưa tới), khớp bộ đếm Ôn tập của họ; `lastActivity` = lần Học (`LastModified`/`Created`) hoặc ôn (`LastReview`) gần nhất. Sắp theo `lastActivity` giảm dần.
- Không trả email hay UserId: `displayName` là `FullName` bỏ phần từ "@" đầu tiên trở đi và cắt khoảng trắng (không có tên thì chuỗi rỗng).

### Added — Leech khi chấm và cài đặt leech
- `POST /api/Review/Answer` trả thêm `leechAlert` (số lần quên khi lần chấm này là một lần báo leech, ngược lại null) và `suspended` (true khi lần chấm vừa tự tạm ngưng thẻ). Chỉ tính khi thẻ ở Review và bấm Again: với ngưỡng T và bước `max(1, T/2)`, báo khi `Lapses >= T` và `(Lapses - T)` chia hết cho bước (T = 8: lần 8, 12, 16...). Thẻ được đặt `IsLeech`, và tạm ngưng nếu hành động là `Suspend`. Cờ ghi SAU khi lượt chấm đã lưu; gửi lại cùng `ClientReviewId` không báo lại.
- `GET/PUT /api/Review/Settings` thêm `leechThreshold` (1..99, mặc định 8) và `leechAction` (`"TagOnly"` | `"Suspend"`, không phân biệt hoa thường khi gửi, mặc định `TagOnly`). Hai trường này không bắt buộc trong PUT: thiếu thì giữ giá trị cũ. Giá trị sai trả `COMMON_INVALID_MODEL`.

### Added — Tạm ngưng và hoãn thẻ ôn, API `Flags`
- `GET /api/Review/Flags?questionSetId=` → `[{ questionId, suspended, buried, isLeech, lapses }]`: cờ đang hiệu lực của chính người dùng cho các câu chưa xoá của một bộ trắc nghiệm (hoãn đã hết hạn coi như không có; `lapses` = số lần quên, 0 nếu chưa có lịch). Cần quyền xem bộ: `QUESTION_SET_NOT_FOUND` / `COMMON_FORBIDDEN` / `QUESTION_SET_KIND_NOT_SUPPORTED` như `Limits`.
- `PUT /api/Review/Flags` `{ questionIds (1..500), action: "Suspend" | "Unsuspend" | "Bury" | "Unbury" | "ClearLeech" }` (chỉ nhận tên, không phân biệt hoa thường; số như `"1"` hay danh sách ghép `"Suspend,Bury"` trả `COMMON_INVALID_MODEL`) → cờ còn hiệu lực của các câu đó sau thao tác. Hoãn = tới đầu ngày ôn kế tiếp (4 giờ sáng theo múi giờ người dùng). Một câu không ôn được (không tồn tại, đã xoá, không có quyền, bộ Essay) thì cả request trả `REVIEW_QUESTION_NOT_FOUND` và không ghi gì. Không cần gói học. Bỏ leech giữ nguyên `Lapses`.
- Thẻ đang tạm ngưng hoặc đang hoãn không có trong `GET Session` (mọi scope), `POST Counts`, `GET Due` và không chiếm chỗ hạn mức. Lịch FSRS không đổi: bật lại / hết hoãn thì thẻ tiếp tục đúng lịch cũ. Cờ là của riêng từng người. Dòng `UserQuestionFlags` bị xoá khi không còn cờ hiệu lực.

### Added — Cờ thẻ ôn (tạm ngưng / hoãn / leech) và cài đặt leech (bảng dữ liệu)
- Migration `AddQuestionFlags`: bảng `UserQuestionFlags` (khoá `(UserId, QuestionId)`; `SuspendedAt`, `BuriedUntil`, `IsLeech`; xoá user hoặc câu hỏi thì xoá theo) và hai cột mới của `UserReviewSettings`: `LeechThreshold` (mặc định 8) và `LeechAction` (int: 0 = `TagOnly`, 1 = `Suspend`; mặc định 0). Dòng cũ nhận giá trị mặc định. Chưa có API.

### Changed — Phiên ôn và bộ đếm tôn trọng hạn mức theo thư mục/bộ
- `GET /api/Review/Session`: ôn thư mục X áp hạn mức của X và mọi thư mục/bộ trong cây con (thư mục phía trên X không tính); ôn bộ S áp hạn mức của S; `scope=Due` chỉ áp hạn mức lượt ôn của từng bộ. Hạn mức chung luôn là trần cuối. Lượt chấm hôm nay của một bộ trừ vào bộ đó và mọi thư mục chứa nó (bộ trùng trong cây con tính một lần). Bộ nằm ở nhiều thư mục con chỉ trừ theo thư mục chứa đầu tiên. `NewRemaining`/`ReviewRemaining` là phần còn lại hiệu lực của gốc phiên (min của gốc và chung).
- `POST /api/Review/Counts` và `GET /api/Review/Due` dùng cùng cách phân bổ nên số trên ô bộ/thư mục khớp số thẻ phiên đưa ra (khi chưa chạm trần 50 thẻ). Câu đang học/học lại vẫn không bị hạn mức. Không đặt hạn mức riêng thì kết quả như trước.

### Added — API hạn mức ôn tập theo thư mục/bộ
- `GET /api/Review/Limits?folderId=|questionSetId=` và `PUT /api/Review/Limits` (body `{ folderId?, questionSetId?, newCardsPerDay?, maxReviewsPerDay? }`): đọc/đặt hạn mức riêng của chính người dùng cho một thư mục hoặc một bộ trắc nghiệm. Đúng một trong hai id; mỗi giá trị null hoặc 0..9999 (null = dùng hạn mức chung); cả hai null thì xoá dòng. Thư mục cần có quyền hiệu lực (mọi mức, kể cả kế thừa) nếu không `FOLDER_NOT_FOUND`; bộ cần xem được và là bộ trắc nghiệm. Hạn mức theo từng người, thư mục chia sẻ không ảnh hưởng người khác.

### Added — Hạn mức ôn tập theo thư mục/bộ (bảng dữ liệu)
- Migration `AddReviewLimit`: bảng `ReviewLimits` (hạn mức riêng của một người cho một thư mục hoặc một bộ câu hỏi: `NewCardsPerDay`, `MaxReviewsPerDay`, null = dùng hạn mức chung). Unique `(UserId, FolderId)` và `(UserId, QuestionSetId)`; check `CK_ReviewLimits_Target` bắt buộc đúng một trong `FolderId`/`QuestionSetId`; xoá user, thư mục hoặc bộ thì xoá theo.

### Added — `import-wordlist` chế độ bộ phẳng
- File nhập có `"flat": true`: mỗi mục trong `Levels` thành một bộ đặt thẳng trong thư mục cuối của `FolderPath` (không tạo thư mục con theo cấp, không chia phần), thẻ giữ thứ tự như trong danh sách; mục quá 500 từ thì báo lỗi. Dùng cho sách chia theo bài (ETS "LC Test 01"…).

### Added — Đánh giá chất lượng câu hỏi
- **Dữ liệu** (migration `AddQuestionFeedback`): bảng `QuestionFeedbacks` (mỗi người một dòng cho mỗi câu, khoá `(QuestionId, UserId)`): 👍/👎 (`IsPositive`), lý do (`Reasons`: `wrong_answer`, `bad_translation`, `ambiguous`, `typo`, `other`; chỉ khi 👎, không trùng), ghi chú ≤ 1000 ký tự và `QuestionVersion` (Version của câu lúc chấm).
- **API `/api/QuestionFeedback`**: `PUT {questionId}` `{ isPositive, reasons, note }` (thêm hoặc đổi đánh giá của mình, ghi lại Version hiện tại của câu); `DELETE {questionId}` (bỏ đánh giá, chưa có thì không làm gì); `GET Mine?questionIds=..&questionIds=..` (đánh giá của mình cho tối đa 500 câu, kèm `isOutdated`); `GET QuestionSet/{questionSetId}/Summary` (số đánh giá chưa xử lý theo từng câu, chỉ chủ bộ hoặc người được sửa).
- Chỉ chấm được câu chưa xoá của bộ trắc nghiệm (không phải bộ Essay, không phải bản sao trong bài thi) mà mình xem được; ngoài ra trả `QUESTION_FEEDBACK_NOT_ALLOWED`.
- **"Chưa xử lý"**: một đánh giá còn tính khi `QuestionVersion` bằng Version hiện tại của câu. Câu được sửa (Version tăng) thì đánh giá cũ thành `isOutdated` và rơi khỏi `Summary`; người chấm lưu lại thì Version được cập nhật theo bản mới. `Summary` bỏ câu đã xoá và câu không còn đánh giá chưa xử lý.
- Mã lỗi mới: `QUESTION_FEEDBACK_NOT_ALLOWED`.

### Fixed — Nghĩa của thẻ từ vựng

- Bản dịch lấy từ đầu tiên của mỗi nghĩa trong bảng dịch Wiktionary (tối đa 3 từ) thay vì chỉ một nghĩa: `bill` thành "dự luật, hoá đơn, mỏ" thay vì "dự luật, dự thảo".
- Định nghĩa bỏ qua nghĩa cổ / hiếm trong cùng nhóm từ loại, kể cả khi Wiktionary chỉ ghi "(Now obsolete…)" trong chữ mà không gắn tag.
- Định nghĩa giữ mỗi từ loại ít nhất một nghĩa trước khi thêm nghĩa thứ hai cùng từ loại (`fine` không còn mất nghĩa tính từ vì 4 nghĩa danh từ chiếm hết chỗ).
- Kết quả tra từ trả về bản sao thay vì đối tượng trong cache: trước đây gắn bản dịch vào thẻ này làm bẩn thẻ cùng từ ở bộ khác (`bill` ở B2, `book` ở A2 có bản dịch ở hai nghĩa).
- `import-wordlist` gắn bản dịch theo từ loại (bảng dịch Wiktionary có ghi từ loại) vào nghĩa đầu tiên cùng từ loại, thay vì luôn gắn vào nghĩa đầu: `book` (động từ) không còn đi kèm "sách", `fine` (tính từ) không còn đi kèm "tiền phạt".
- `import-wordlist`: nghĩa dạng biến đổi ("plural of pan", "past participle of rin") xếp sau nghĩa gốc, vì danh sách từ là từ gốc (`pen`, `run`, `sheep` không còn mở đầu bằng nghĩa rác). Từ chỉ có nghĩa dạng biến đổi (`could`) giữ nguyên.
- `import-wordlist ... --refresh`: tra lại và thay mặt sau của các thẻ đã nhập mà chưa ai sửa (Version = 1), giữ Id nên tiến độ ôn tập còn nguyên.

### Fixed — Lệnh chạy một lần
- `import-wordlist` / `import-questions` chạy như chưa đăng nhập sau khi tách phần giả lập người dùng ra hàm async (HttpContext nằm trong AsyncLocal, mất khi hàm trả về). `CliUser.Impersonate` giờ là hàm đồng bộ.

### Added — Lệnh nhập bộ câu hỏi từ JSON
- `dotnet CleanArchitectureBase.Web.dll import-questions <file.json> <userId> [folderId]`: chạy một lần rồi thoát, tạo một bộ câu hỏi riêng tư từ file JSON định dạng `aiquizzizz/questions` (giống nút Nhập JSON trên web) theo tài khoản `userId`, tùy chọn đưa vào thư mục `folderId`. Đi qua đúng parser và `CreateQuestionSetCommand` như web; một câu lỗi hoặc không có quyền sửa thư mục thì không tạo gì, in lỗi từng câu và thoát mã 1.

### Added — Lệnh nhập danh sách từ
- `dotnet CleanArchitectureBase.Web.dll import-wordlist <file.json> <userId>`: chạy một lần rồi thoát (không mở cổng HTTP), ghi thẳng vào database theo tài khoản `userId`. File có `folderPath` (ví dụ `["TOEIC", "Oxford 3000-5000"]`), `from`/`to`, `sourceUrl`/`sourceTitle` và `levels` (`name`, `words[{word, pos[]}]`).
- Mỗi cấp thành một thư mục con chứa các bộ `LanguageFlashcard` riêng tư, ≤ 500 thẻ mỗi bộ, chia đều theo thứ tự chữ cái (`A1 · Phần 1`, `A1 · Phần 2`...). Thẻ tra từ điển (WiktAPI) + dịch như Extension; nghĩa đúng từ loại của danh sách được đưa lên trước; tra không được thì chỉ có bản dịch. Chạy lại được: thư mục/bộ/thẻ trùng thì bỏ qua.

### Added — Thư mục lồng nhiều cấp
- **Dữ liệu** (migration `NestedFolders`): `Folders.ParentId` và bảng closure `FolderClosures (AncestorId, DescendantId, Depth)`; migration chèn dòng `(Id, Id, 0)` cho mọi thư mục đã có. Tối đa 100 cấp (`FOLDER_TOO_DEEP`).
- **Quyền kế thừa**: quyền trên một thư mục = quyền cao nhất ở chính nó hoặc thư mục cha bất kỳ (Owner > Editable > ViewOnly). Xem bộ, ảnh/video của câu, ôn tập đều theo quyền kế thừa; chia sẻ ở thư mục cha đã xoá không còn cấp quyền. Dòng Owner chỉ ở thư mục gốc, chủ thư mục gốc là chủ cả cây.
- **API**: `POST /api/Folder` nhận `parentId` (tạo thư mục con, cần Owner/Editable ở cha); `PATCH /api/Folder/{id}/Parent` `{ parentId | null }` chuyển thư mục (chỉ chủ cả hai cây; vào chính nó/con cháu → `FOLDER_MOVE_INTO_ITSELF`); `GET /api/Folder` trả thư mục gốc theo góc nhìn người gọi, `parentId=` trả thư mục con, `folderName=` tìm ở mọi cấp; mỗi thư mục có `parentId`, `hasChildren`, `shareMode` (hiệu lực), `path` (không lộ thư mục cha người gọi không thấy). Chi tiết `GET /api/Folder/{id}/QuestionSets` thêm `path`, `shareMode`, `subFolders`. `GET .../Sharing` trả thêm dòng kế thừa (`inheritedFromFolderId`, `inheritedFromFolderName`).
- Xoá thư mục xoá mềm cả cây con (bộ câu hỏi không bị xoá). Tên thư mục chỉ không trùng giữa các thư mục cùng cha.
- Ôn tập phạm vi thư mục và số đếm theo thư mục tính cả cây con (bộ trùng chỉ tính một lần). Thư mục `Flashcards (Extension)` được tìm ở mọi cấp sau khi bị chuyển.

### Fixed — Thư mục lồng nhiều cấp
- Thư mục `Flashcards (Extension)` chỉ nhận thư mục do chính chủ tạo (hoặc thư mục cũ không có người tạo): người được chia sẻ quyền Editable tạo thư mục con cùng tên trong cây của chủ không còn chuyển hướng được bộ thẻ riêng tư của chủ vào đó.
- `GET .../Sharing` sắp dòng chia sẻ ổn định (quyền, trực tiếp trước kế thừa, tên, UserId); danh sách thư mục không còn lấy `parentId` thẳng từ DB, chỉ trả theo đường dẫn người dùng thấy.

### Added — Ôn tập ngắt quãng (FSRS)
- **Dữ liệu** (migration `SpacedReview`): `UserQuestionReviews` (lịch ôn mỗi người × câu: trạng thái, bước, độ ổn định, độ khó, hạn), `ReviewLogs` (mỗi lần chấm, khoá `(UserId, ClientReviewId)` chống chấm trùng), `UserReviewSettings` (câu mới / ngày mặc định 20, lượt ôn / ngày 200, múi giờ mặc định `Asia/Ho_Chi_Minh`).
- **Lập lịch FSRS-6** (`FsrsScheduler`, chuyển từ py-fsrs, khớp vector tham chiếu): bước học 1 phút, 10 phút; bước học lại 10 phút; độ nhớ mong muốn 0.9; khoảng tối đa 36500 ngày; có fuzz. Ngày ôn bắt đầu lúc 4 giờ sáng theo múi giờ người dùng.
- **API `/api/Review`**: `GET|PUT Settings`; `POST Counts` (số câu mới / đến hạn cho tối đa 100 bộ và 100 thư mục, đã trừ hạn mức hôm nay); `GET Due` (tổng câu đến hạn và số bộ); `GET Session?scope=Set|Folder|Due&id=` (tối đa 50 thẻ: câu đang học, câu ôn quá hạn lâu nhất trước, câu mới trộn đều; kèm khoảng xem trước cho 4 mức chấm); `POST Answer` (`questionId`, `rating` 1–4, `clientReviewId`, `durationMs`; gửi lại cùng `clientReviewId` trả trạng thái đã lưu).
- Chỉ ôn câu của bộ trắc nghiệm còn xem được (công khai, được chia sẻ, qua lớp hoặc thư mục); thẻ từ vựng nháp (chưa có nghĩa) bị bỏ qua. Phiên ôn và chấm cần gói được học (`PLAN_REQUIRE_PLAN`). Làm lại bộ (Learn) không xoá lịch ôn.
- Thư viện: bộ lọc `FilterBy=Reviewing` (bộ có câu mình đang ôn, kể cả bộ công khai của người khác).
- Extension: bộ thẻ theo ngày / tuần / tháng mới tạo được đưa vào thư mục `Flashcards (Extension)`; lúc khởi động backend đưa các bộ theo kỳ đã có vào thư mục này (chạy lại vô hại).
- Mã lỗi mới: `REVIEW_QUESTION_NOT_FOUND`, `REVIEW_INVALID_SCOPE`.

### Added — Bộ câu hỏi tự luận (Essay)
- **Dữ liệu** (migration `EssayQuestionSet`): `QuestionSet.Kind` (`Quiz` mặc định / `Essay`), `QuestionType.Essay`, `UserQuestionSetHistory.AnswerText` / `AnswerFormat` / `AnswerEditedAt`; `Questions.QuestionText` nới lên 20000 ký tự (validator trắc nghiệm vẫn 5000). Câu `Essay` lưu `DataJson = "{}"`, `Score = 0`.
- **API `/api/EssaySet`**: `GET Public`, `GET Mine`, `POST`, `PUT|DELETE {id}`, `GET {id}` (chi tiết + câu hỏi); câu hỏi `POST {id}/Questions`, `PUT|DELETE {id}/Questions/{qid}`, `PUT {id}/Questions/Order`; câu trả lời `GET {id}/Questions/{qid}/Answers` (khách xem được bộ công khai, 20/trang, bài của mình tách riêng `mine`), `POST|PUT|DELETE .../Answers/Mine`. Chia sẻ dùng lại `QuestionSet/{id}/Sharing`.
- Mỗi tài khoản một câu trả lời / câu (khoá `(UserId, QuestionId)`; trả lời trùng hoặc gửi đồng thời -> `ESSAY_ALREADY_ANSWERED`); sửa ghi `AnswerEditedAt`, xoá thì trả lời lại được. Câu trả lời **ẩn danh**: chỉ có `key` (HMAC, không suy ra người viết), nội dung, định dạng, ngày, `isMine`.
- **Ảnh trong nội dung** `media:<guid>` (Markdown `![](media:..)`, Html `<img src="media:..">`): chỉ nhận ảnh đã tải lên (ảnh từ trang khác bị từ chối); lưu thì kiểm tra ảnh là của người lưu hoặc đã có trong nội dung trước; đọc thì trả kèm `media` (guid -> presigned URL), ảnh đã xoá / vi phạm bị bỏ khỏi map. Ảnh vi phạm chỉ bị gỡ khỏi câu hỏi / câu trả lời tự luận (không xoá câu, không tính "đã sửa").
- Nội dung chỉ có thẻ HTML rỗng (`<p></p>`, `&nbsp;`) bị coi là trống. Sửa bộ phải gửi `visibilityMode` (thiếu không còn ngầm thành Public).
- Bộ `Essay` bị lọc khỏi tìm kiếm, gần đây, lớp, thư mục, Extension và bị từ chối ở học, lịch sử học, làm lại, đề thi, đánh giá, sao chép, xuất JSON (`QUESTION_SET_KIND_NOT_SUPPORTED`).
- Mã lỗi mới: `QUESTION_SET_KIND_NOT_SUPPORTED`, `ESSAY_ALREADY_ANSWERED`, `ESSAY_ANSWER_NOT_FOUND`, `ESSAY_QUESTION_NOT_FOUND`, `ESSAY_MEDIA_NOT_ALLOWED`.

### Changed — Ảnh lưu WebP
- Ảnh mới lưu `img/{id}.webp` (media-ai lưu WebP, giữ nền trong suốt). **Ảnh JPEG cũ không bị vỡ khi deploy**: lúc khởi động backend nạp id các ảnh còn `.jpg` và vẫn ký URL `img/{id}.jpg` cho tới khi ảnh đó được chuyển. `Media__ConvertLegacyJpegOnStartup` (docker: `${MEDIA_CONVERT_LEGACY_JPEG:-true}`) xếp job Hangfire `ILegacyImageConverter` khi còn ảnh JPEG: gọi `POST media/convert-webp` của media-ai cho từng ảnh rồi cập nhật `Media` (chạy lại vô hại, bỏ qua ảnh đã xoá / mất file); media-ai chưa sẵn sàng thì job chuyển nốt ảnh khác rồi báo lỗi để Hangfire tự thử lại. Chuyển xong gọi **`POST /api/Media/CleanupLegacyJpeg`** (Administrator) để xoá file `img/*.jpg` (từ chối nếu còn ảnh chưa chuyển; không đụng thumbnail video).

### Fixed — Lịch sử học ghi vào câu hỏi của bộ khác
- `POST QuestionSet/{id}/LearnHistory` chỉ ghi các câu thuộc chính bộ `{id}` (chưa xoá). Trước đây gửi id câu của bộ khác (kể cả bộ Private không xem được) vẫn tạo dòng lịch sử, với câu tự luận thì thành một "câu trả lời" rỗng ẩn danh.
- Thông báo ảnh vi phạm ghi riêng số câu hỏi bị xoá và số câu hỏi / câu trả lời tự luận bị gỡ ảnh.

### Added — Xuất / nhập câu hỏi dạng JSON
- **Định dạng công khai** `aiquizzizz/questions` v1 (`QuestionJsonFormat`): `questionSet` {`name`, `description`, `tags`} + `questions` [{`type`, `content`, `textFormat`, `points`, `explanation`, `options` [{`text`, `correct`}] | `pairs` [{`left`, `right`}] | `items` (theo thứ tự đúng) | `answer` | `flashcard`}]. Không có id / thứ tự xáo trộn như `DataJson` nội bộ; giữ nguyên tiếng Việt khi ghi (không `\uXXXX`).
- **`GET /api/QuestionSet/{id}/ExportJson`**: cần quyền sửa bộ; người không phải chủ bộ còn cần gói cho phép sao chép bộ câu hỏi (`PLAN_REQUIRE_PLAN`), vì xuất rồi nhập lại tương đương sao chép. Câu đã xoá bị bỏ qua; ảnh / video không được xuất.
- **`POST /api/QuestionSet/ImportJson`** `{ json }`: chỉ đọc + kiểm tra (không lưu), trả `validQuestions` / `invalidQuestions` (mỗi câu có `index`, `errors`, `warnings`) + `questionSet` để client điền sẵn khi tạo bộ — cùng luồng với nhập Excel. Kiểm tra bằng đúng validator lúc lưu.
- **Đọc dễ dãi để dán thẳng kết quả AI** (`QuestionJsonParser`): bỏ ```` ```json ```` và lời dẫn trước / sau, cho phép dấu phẩy thừa và comment; gốc là mảng hoặc object (`questions` / `items` / `quiz` / `data`); tên trường không phân biệt hoa thường / gạch dưới và có bí danh (`question`, `text`, `choices`, `isCorrect`, `score`...); `type` viết kiểu `mcq`, `short_answer`...; thiếu `type` thì tự đoán; đáp án đúng có thể đánh dấu `*` đầu lựa chọn hoặc trường `answer` riêng (chữ cái, số thứ tự, nội dung, mảng); cặp ghép dạng `"a = b"` / `"a -> b"`; mục sắp xếp có `order`. ShortText nhiều đáp án -> giữ đáp án đầu + cảnh báo.
- Lỗi: `QUESTION_JSON_EMPTY`, `QUESTION_JSON_INVALID` (kèm dòng / cột), `QUESTION_JSON_TOO_LARGE` (> 500 câu); nội dung tối đa 2 triệu ký tự.
- Test: unit `QuestionJsonParserTests` (18 ca), functional `QuestionSets/Queries/QuestionJsonTests` (9 ca: chủ bộ, thứ tự + thẻ, xuất rồi nhập lại, không có quyền, người sửa có / không có gói, không tồn tại, tách câu hợp lệ / lỗi, JSON hỏng, chưa đăng nhập).

### Changed — Kiểm duyệt ảnh bắt cả ảnh 18+ dạng tranh vẽ / anime
- media-ai 1.1.0 chạy thêm model phân loại cả ảnh (Falconsai/nsfw_image_detection, ngưỡng `NSFW_THRESHOLD` 0.85) cạnh NudeNet: một ảnh đại diện hentai được NudeNet chấm 0.515 (dưới ngưỡng 0.6) nên đã lọt; model mới chấm 0.99. `ModerationResult.Nsfw` (`label`, `score`) được lưu trong `ModerationResultJson` / `UserViolation.DetailJson`; lý do `nsfw` hiển thị là "khiêu dâm" trong vi phạm, email cảnh báo, lý do khoá tự động (vi / en).
- Functional test: ảnh vẽ 18+ bị từ chối, vi phạm ghi "(khiêu dâm)" kèm điểm.

### Fixed — Ảnh / video không tải được khi vào bằng tên miền (https://thanhkhac.id.vn)
- Presigned URL luôn ký theo `PublicS3Endpoint` (`http://100.86.165.118:8090`). Vào bằng tên miền HTTPS (Caddy -> nginx) thì trình duyệt tự nâng link ảnh thành `https://100.86.165.118:8090/...` -> `ERR_SSL_PROTOCOL_ERROR`; dùng đúng tên miền thì MinIO báo `SignatureDoesNotMatch` vì Caddy giữ Host `thanhkhac.id.vn` (SigV4 ký cả Host). Ảnh câu hỏi, video, ảnh đại diện đều hỏng.
- Nay URL ký theo địa chỉ trình duyệt đang dùng: middleware chọn trong danh sách `PublicS3Endpoint` + **`Media:PublicOrigins`** (mới, cách nhau bởi dấu phẩy) theo tên host của request (`MediaRequestOrigin`, `MediaPublicOrigins`); scheme / cổng lấy từ cấu hình nên Host giả mạo không tạo được URL ngoài danh sách; không khớp -> `PublicS3Endpoint` như cũ. Docker: `Media__PublicOrigins: ${PUBLIC_ORIGINS:-}`. Unit test `MediaPublicOriginsTests`.

### Added — Ảnh đại diện có kiểm duyệt
- **`User.AvatarMediaId`** (migration `AddUserAvatar`: cột uuid null, FK tới `Media`, xoá media -> SET NULL). Ảnh lưu như media ảnh câu hỏi (media-ai chuẩn hoá JPEG, MinIO `img/{id}.jpg`).
- **API** (`AccountEndpoints`): `POST /api/Account/Avatar` (multipart `file`, mọi gói, tối đa `MaxImageSizeMb`), `DELETE /api/Account/Avatar`, `GET /api/Account/Avatar/{id}` (không cần đăng nhập vì thẻ `<img>` không gửi token; 302 tới presigned URL, `Cache-Control: private, max-age=300`; chỉ trả ảnh đang là avatar của tài khoản còn hoạt động, ảnh cũ / tài khoản bị khoá -> `AVATAR_NOT_FOUND`).
- **Kiểm duyệt ngay lúc upload** (`IModerationService.ModerateAvatarAsync`, không qua hàng đợi): hợp lệ -> gán avatar, ảnh cũ bị đánh dấu xoá + xoá file; vi phạm (khoả thân / bạo lực) -> `AVATAR_VIOLATED`, xoá file, **tính 1 vi phạm** như ảnh câu hỏi (email cảnh báo, đủ `StrikesToBan` thì tự khoá); media-ai lỗi -> `AVATAR_MODERATION_FAILED`, xoá file, không tính vi phạm. Phần ghi vi phạm / khoá / email tách thành hàm dùng chung với luồng ảnh câu hỏi.
- **`AvatarId`** trong: hồ sơ (`Account/Profile`), người bình luận (`CommentDto.CreateBy`), thành viên lớp (`SearchStudentInClassQuery`), danh sách tài khoản admin (`UserForListDto`).
- Functional test `Accounts/AvatarTests` (9 ca: hợp lệ, thay ảnh, vi phạm + strike, đủ 3 vi phạm bị khoá, media-ai lỗi, không phải ảnh, xoá, chưa đăng nhập, tài khoản bị khoá). Test dùng `FakeMediaAiClient`, `FakeMediaUrlSigner` và `IEmailService` giả (đăng ký trong `CustomWebApplicationFactory`, không gọi ra ngoài).

### Fixed — Tra từ WiktAPI: chữ hoa đầu từ, thứ tự nghĩa, ví dụ, bản dịch y nguyên
- **Chữ hoa / thường**: WiktAPI phân biệt hoa/thường nên "Created" không tìm thấy (chỉ có "created"), "Junior"/"Middle" ra tên thị trấn / vùng đất. Nay chữ thường hoặc hoa chữ đầu tra cả hai dạng, lấy dạng nhiều nghĩa hơn (bằng nhau giữ chữ đã gõ): "Junior" -> "junior", "House" -> "house", "English" giữ nguyên, "london" -> "London"; dạng khác (FOMO, iPhone) thử đúng chữ gốc trước. Phần dịch dùng lại mục từ đã chọn.
- **Cache theo đúng chữ đã gõ** (trước gộp về chữ thường): kết quả sai của "Junior" từng bị dùng lại cho "junior" trong 24 giờ, "Created" (không tìm thấy) cho "created" trong 10 phút.
- **Thứ tự nghĩa**: dạng biến đổi ("simple past of run") lên đầu, nghĩa hiếm / cổ / cách viết khác xuống cuối, rồi danh từ > động từ > tính từ > trạng từ. "ran" không còn mở đầu bằng "Yarns coiled on a spun-yarn winch".
- **Ví dụ**: bỏ trích dẫn sách / báo (có `ref`, hoặc không ghi type mà mở đầu bằng năm / dài quá 200 ký tự, vd "1821-1822, Vicesimus Knox, Remarks on…"), chỉ giữ câu ví dụ ngắn.
- **Bản dịch y nguyên**: LibreTranslate trả lại đúng từ gốc ("ephemeral" -> "ephemeral") thì coi là không dịch được.
- Test: 6 test mới trong `WiktapiServiceTests`, cập nhật test cũ theo số request mới; unit 186/186.

### Changed — Tra từ / dịch từ cho thẻ ghi nhớ: WiktAPI tự host thay Free Dictionary API + MyMemory
- **`WiktapiService`** (`IDictionaryLookupService` + phần dịch từ) gọi WiktAPI tự host (github.com/TheAlexLichter/wiktapi.dev @886100d, dữ liệu Wiktionary qua kaikki.org): định nghĩa + ví dụ ngắn (`/definitions`), IPA + file phát âm Wikimedia Commons (`/pronunciations`). Dịch từ tiếng Anh: bảng `translations` của Wiktionary tiếng Anh (nghĩa đầu tiên có bản dịch, tối đa 3); từ ngôn ngữ khác -> tiếng Anh: gloss tiếng Anh. Nghĩa xếp ưu tiên danh từ > động từ > tính từ > trạng từ (Wiktionary có thể để tính từ trước, vd "nhà" -> "domestic"). Cache 24h (không có từ: 10 phút, lỗi: không cache).
- **`WordTranslationService`**: Wiktionary không có bản dịch (vd "serendipity" -> vi) thì dịch bằng LibreTranslate (cũng tự host); từ không có trong từ điển thì không gọi máy dịch (tránh "dịch" chuỗi vô nghĩa). Câu dài vẫn dịch bằng LibreTranslate như trước.
- Cấu hình `Wiktapi__BaseUrl` (+ `Wiktapi__Editions`, mặc định `en,vi`); bỏ trống thì dùng lại Free Dictionary API + MyMemory (dịch vụ ngoài, cho môi trường dev). `IDictionaryLookupService.Provider`: thẻ ghi `lookup.provider = "wiktionary"` thay cho `dictionaryapi.dev` hằng số.
- Triển khai: service `wiktapi` trong `deploy/docker-compose.yml` (chỉ nội bộ); dữ liệu tạo bằng `deploy/wiktapi-setup.sh`: Wiktionary tiếng Anh lọc còn mục từ en + vi (10,9 triệu -> 1,54 triệu dòng) + Wiktionary tiếng Việt -> SQLite 1.962.901 mục từ, 2,29 GB; container dùng ~71 MB RAM, tra 8–20 ms (lần đầu chưa cache ~200 ms).
- Test: `WiktapiServiceTests` (7, JSON lấy từ phản hồi thật). Unit 180/180 trên server. Gọi thử endpoint dịch của extension trên production: house -> "nhà, nhà ở"; serendipity -> "may mắn" (dự phòng LibreTranslate); nhà -> "house; home; dwelling"; câu -> LibreTranslate; chuỗi vô nghĩa -> unavailable.

### Changed — Bỏ mẫu đề thi; thư mục chứa bộ câu hỏi; câu hỏi có phiên bản, bài test giữ bản sao
- **Bỏ `TestTemplate`** (entity, `Application/TestTemplates`, `/api/TestTemplate`, test liên quan). Nhập câu hỏi từ Excel chuyển sang `POST /api/Test/ImportFile` (`ImportFileTestCommand`, cùng xử lý).
- **Thư mục chứa bộ câu hỏi**: bảng `FolderQuestionSets` (thay `FolderTestTemplates`); `GET /api/Folder/{id}/QuestionSets`, `POST|DELETE /api/Folder/{id}/QuestionSet/{questionSetId}`. Thêm vào thư mục cần quyền sửa bộ + Owner/Editable trong thư mục. **Thành viên thư mục xem được các bộ trong thư mục** (`CanUserViewQuestionSet` thêm nhánh thư mục) nên chọn được câu của bộ khi tạo đề.
- **Phiên bản câu hỏi**: `Question.Version` (mặc định 1), `ContentHash` (SHA-256), `SourceQuestionId` (FK tự tham chiếu, restrict, có index), `SourceVersion`. `QuestionContentInterceptor` tính hash ở mọi đường lưu; câu thuộc bộ câu hỏi đổi nội dung thì `Version + 1`. Hash dùng nội dung đã chuẩn hoá (`QuestionContent`: bỏ id đáp án / `ShuffleOrder` vì mỗi lần lưu `QuestionTypeSerializer` sinh mới; không gồm `Score`), nên lưu lại y nguyên không tăng version. Câu cũ: hash tính bằng C# lúc khởi động (`ApplicationDbContextInitialiser.BackfillQuestionContentHashAsync`, chỉ ghi cột hash, không đổi `LastModified`).
- **Tạo đề luôn chép câu**: chọn câu từ bộ câu hỏi (bộ xem được: của mình / được chia sẻ / công khai / trong lớp / trong thư mục) -> câu mới thuộc riêng bài test, ghi `SourceQuestionId` + `SourceVersion`. Sửa bộ câu hỏi không đổi đề đã giao; sửa câu trong đề (trước giờ mở bài) **sửa tại chỗ**, không đụng bộ câu hỏi. Dữ liệu cũ dùng chung (thời mẫu đề thi) vẫn tách bản sao khi sửa.
- **Cập nhật theo bản gốc**: `POST /api/Test/{testId}/Questions/{questionId}/SyncWithSource` chép nội dung mới nhất của câu gốc vào câu trong đề (giữ điểm trong đề), chỉ trước giờ mở bài; câu gốc đã xoá / hết quyền -> `SOURCE_QUESTION_NOT_FOUND`. Chi tiết bài test trả thêm `sourceQuestionId`, `sourceVersion`, `latestSourceVersion`, `sourceQuestionSetId/Name`; `QuestionResponseDto.Version`.
- Media: câu trong bài test mình quản lý giữ được ảnh/video của người khác dù bộ gốc đổi quyền / bị xoá; thêm nhánh thư mục cho media của bộ câu hỏi.
- Migration `AddQuestionVersioning`: thêm cột + `FolderQuestionSets`; **chuyển mẫu đề thi cũ thành bộ câu hỏi riêng tư** (cùng Id, chép câu, chuyển quyền chia sẻ + vị trí trong thư mục) rồi mới xoá bảng mẫu đề thi. Đã áp thử trên bản sao DB thật (1618 câu, 48 bộ, 1 thư mục): thành công.
- Test: unit `QuestionContentTests` (4); functional `FolderQuestionSetTests` (3), `QuestionVersioningTests` (5), cập nhật `TestQuestionsTests`. Chạy trên server: unit 173/173; functional 628/665 — 37 fail **trùng khớp với `master`**, không có lỗi mới. Thử giao diện thật trên staging tạm (bản sao DB, đã dỡ): thêm vào thư mục, chọn câu từ thư mục khi tạo đề, nhãn bản mới + Cập nhật theo bản gốc, gỡ khỏi thư mục.

### Changed — Bản gốc của bài test: bảng `TestQuestions` (bỏ quy ước "TestVersion No = 0")
- **Bảng mới `TestQuestions` (`TestId`, `QuestionId`, `Score` numeric(5,2), `Order`)**, unique (`TestId`, `QuestionId`), FK `Tests` cascade / `Questions` restrict. Đây là bản gốc của bài test: danh sách câu, thứ tự gốc và **điểm tối đa của câu trong bài này** (trước đây dùng `Question.Score`, nên cùng một câu không thể có điểm khác nhau giữa các bài). `TestVersions` chỉ còn là các bản trộn phát cho học sinh, luôn sinh lại từ `TestQuestions` (`TestVersionBuilder`: bản đầu tiên giữ thứ tự gốc như trước, các bản sau trộn ngẫu nhiên).
- Migration `AddTestQuestions` kèm backfill từ version 0 cũ (thứ tự đánh lại 0..n-1, câu trùng chỉ giữ lần đầu, điểm lấy từ `Question.Score`); đã chạy thử backfill trên Postgres 16 với dữ liệu mẫu.
- Đọc bản gốc thay cho version 0: chi tiết bài test (trang sửa), kết quả lớp, lịch sử làm bài, danh sách bài test của lớp (số câu), xem lại bài làm (điểm tối đa), làm bài (điểm hiển thị từng câu). **Chấm điểm** (`SubmitTestAttemptCommand`) dùng `TestQuestion.Score`.
- Sửa bài test (`UpdateTestCommand`): chỉ đổi điểm / thứ tự thì giữ nguyên câu hỏi và cập nhật `TestQuestions` (trước đây đổi riêng điểm bị bỏ qua vì phép so sánh câu không xét điểm); câu mới hoặc đổi nội dung vẫn tạo câu mới; các bản trộn sinh lại toàn bộ (trước đây câu mới chỉ được nối vào cuối các bản trộn). Có bài làm thì không cho sửa (phòng thủ, bình thường đã chặn bởi giờ mở bài). Tạo/sửa từ chối chọn trùng một câu (`TestQuestionRules`). Chọn câu từ mẫu đề thi chỉ so nội dung, không so điểm.
- Kiểm duyệt: gỡ câu vi phạm khỏi `TestQuestions` (và các bản trộn), số câu bài test tính theo bản gốc.
- Test: unit `TestVersionBuilderTests` (3); functional `TestQuestionsTests` (5: tạo, đổi điểm, đổi nội dung + đảo thứ tự + xoá + đổi số bản trộn, chặn trùng, chấm điểm theo bản gốc). Chạy trên server (container SDK 8 + Testcontainers): unit 169/169; nhóm Tests 124/135 — 11 test fail **giống hệt trên `master` trước khi sửa** (start attempt bằng tài khoản owner, lịch kiểm tra, vài validator), không phát sinh lỗi mới.

### Added — Thẻ ghi nhớ ngôn ngữ (`LanguageFlashcard`) và API cho extension trình duyệt
- `QuestionType.LanguageFlashcard` (enum lưu dạng chuỗi nên cột `Type` không cần migration). Mặt trước = `QuestionText`; mặt sau = `DataJson` (`QTypeLanguageFlashcard`, `v`=1: `back.meanings[]` {pos, definition, translation, examples, synonyms}, `phonetic`, `audioUrl`, `lang`, `source` {url, title, context, capturedAt}, `lookup`). Giới hạn: ≤5 nghĩa, ≤3 ví dụ/nghĩa, chuỗi ≤1000 ký tự, `audioUrl`/`source.url` chỉ nhận https; thẻ không có nghĩa nào vẫn hợp lệ (thẻ nháp).
- Học / luyện tập: `FlashcardQuizBuilder` dựng thẻ thành **trắc nghiệm** (đáp án đúng = bản dịch nếu có, không thì định nghĩa; tối đa 3 đáp án nhiễu từ các thẻ khác trong bộ — ưu tiên cùng từ loại, bỏ nghĩa gần trùng, chọn tất định theo hash nên không cần lưu). Response trả `type = "MultipleChoice"`, `originalType = "LanguageFlashcard"`, kèm `questionData.flashcard`. Xem/sửa bộ giữ `type = "LanguageFlashcard"`. `GET .../Test` nhận thêm `LanguageFlashcard` trong `QuestionTypes`.
- **Chưa hỗ trợ** trong bài kiểm tra của lớp / test template (validator từ chối).
- Extension (`/api/Extension`, giới hạn 60 request/phút/người dùng): `GET|PUT Settings`, `GET QuestionSets` (bộ được sửa), `POST Flashcards` (thêm thẻ từ từ được bôi đen), `DELETE Flashcards/{id}` (xoá một thẻ: nút Hoàn tác / Xoá của extension; cần quyền sửa bộ chứa thẻ).
- Bảng `ExtensionSettings` (migration `AddExtensionSettings`): bộ đích Fixed/Daily/Weekly/Monthly, bật/tắt dịch + cặp ngôn ngữ, lưu ngữ cảnh, múi giờ. Bộ theo kỳ tự tạo (Private) tên `Flashcards 2026-10-19` / `Flashcards 2026-W43` / `Flashcards 2026-10` theo múi giờ người dùng; cùng từ (không phân biệt hoa thường) trong cùng bộ không tạo thêm thẻ; tối đa 500 câu/bộ.
- Tra nghĩa phía server: Free Dictionary API (timeout 4s, cache 24h) + dịch MyMemory (timeout 5s, cache 24h), host cố định. **Tắt dịch = không tra gì, thẻ tạo với phần nghĩa trống** (đúng spec). Lỗi dịch vụ ngoài không chặn việc lưu thẻ: `lookup.status` = `found` | `not_found` | `error` | `skipped`.
- `POST /api/Extension/Translate` (tab Dịch của extension): một từ (không có khoảng trắng, ≤40 ký tự) → Free Dictionary + dịch từ (MyMemory); câu / cụm nhiều từ (≤1000 ký tự) → **LibreTranslate tự host** (`LibreTranslate:BaseUrl`, tuỳ chọn `LibreTranslate:ApiKey`; chưa cấu hình / lỗi → `translationStatus = unavailable`, không ném lỗi). Trả kèm `back` dựng sẵn để thêm flashcard không phải tra lại. Docker compose (`deploy/docker-compose.yml`) có thêm service `libretranslate` (chỉ nạp en,vi qua `LT_LOAD_ONLY`, không mở port).
- `GET /api/Extension/Flashcards/Recent?limit=` (mặc định 10, tối đa 50): thẻ flashcard do chính người dùng thêm gần đây (mới nhất trước), chưa bị xoá, trong bộ chưa bị xoá và còn quyền sửa. Nguồn dữ liệu tab "Vừa thêm" của extension.
- Thông báo rõ khi bộ đích cố định của extension đã bị xoá / mất quyền sửa.
- Free Dictionary API hay trả 5xx thoáng qua (HTTP 530 "error code: 1033" của Cloudflare, kể cả với từ có thật): tra từ điển thử lại tối đa 3 lần ngắn khi gặp 5xx; 404 / timeout không thử lại; lỗi tạm thời không được cache.
- Giới hạn đã biết: tạo thẻ đồng thời cùng một từ trong cùng bộ có thể lọt qua kiểm tra trùng (kiểm tra rồi mới ghi, không có ràng buộc DB); Free Dictionary API treo với một số từ (đã gặp với "documentation", "candid"); chưa có hạn mức theo gói cho thẻ.
- Thẻ nháp (chưa có nghĩa) bị loại khỏi Learn / luyện tập; bản dịch trùng đúng từ gốc (MyMemory trả lại khi không dịch được) mà từ điển cũng không có thì không lưu.
- Unit test: `LanguageFlashcardTests`, `CaptureFlashcardCommandTests` (tổng 135).

## [Unreleased] — 2026-10-02

### Added — Chế độ nội dung Markdown cho câu hỏi
- `TextFormat` có giá trị **`Markdown`** (đổi tên từ `MarkDown` chưa từng được dùng; thứ tự / giá trị số giữ nguyên: Markdown=0, PlainText=1, Html=2). EF vẫn lưu dạng chuỗi nên **không cần migration**; converter đọc không phân biệt hoa thường (`Enum.Parse(..., true)`) nên dòng cũ "MarkDown" nếu có vẫn đọc được.
- `CreateUpdateQuestionDto.TextFormat` (tuỳ chọn: "PlainText" | "Html" | "Markdown", không phân biệt hoa thường; validator từ chối giá trị khác). Thêm `TextFormatHelper` (`IsValid`, `Normalize`, `Resolve`).
- Dùng ở mọi nơi tạo / sửa `Question`: `CreateQuestionSetCommand`, `UpdateQuestionSetCommand` (cả nhánh sửa lẫn nhánh thêm), `CreateTestTemplateCommand`, `UpdateTestTemplateCommand`, `CreateTestCommand`, `UpdateTestCommand`. Không gửi `TextFormat` thì giữ mặc định cũ của từng lệnh (Html / PlainText) nên client cũ không đổi hành vi.
- `Deserializer.Deserialize(question)` (response dạng `CreateUpdateQuestionDto`, dùng cho sửa / copy câu hỏi) trả về `TextFormat`. `QuestionResponseDto`, `QuestionAttemptDetailDto`, `ReviewQuestionDto` đã có sẵn `TextFormat`.
- `CompareQuestion` (copy câu hỏi vào test / template, kiểm tra câu nào thực sự đổi): khác `TextFormat` được coi là câu hỏi khác; client cũ không gửi `TextFormat` thì bỏ qua so sánh này.
- Import xlsx: cột **tuỳ chọn** `Text Format` (PlainText | Html | Markdown) trong `FileService`; không có cột / ô trống = như cũ, giá trị lạ làm dòng đó vào danh sách không hợp lệ. File mẫu cũ vẫn dùng được.
- Unit test: `TextFormatTests` (validator, `Resolve`/`Normalize`, enum + converter, `Deserializer`, `Compare`), `ImportTextFormatColumnTests` (xlsx tạo tại chỗ có / không có cột).
- Lưu ý triển khai: backend cần được triển khai trước hoặc cùng frontend; backend cũ bỏ qua `textFormat` và lưu câu Markdown thành Html.


### Fixed — QA vòng 2 (đợt sửa lỗi tài khoản / xác thực)
- **D1 — Khoá tài khoản không nhập lý do**: `BanAccountCommand` lưu `NULL` thay vì chuỗi tiếng Việt mặc định; giao diện tự hiển thị "không có lý do" theo ngôn ngữ.
- **D1 — Lý do auto-ban có mã ổn định**: `ModerationService` lưu `AUTO_BAN_STRIKES:{số vi phạm}:{số ngày}` để frontend dịch vi/en (dữ liệu cũ dạng văn bản tự do vẫn hiển thị bình thường). Email gửi cho user vẫn là văn bản song ngữ VI / EN.
- **N2 — Cửa sổ 401 sau khi mở khoá**: `IUserStatusService.Invalidate(userId)` + `UserStatusService.CacheKey`; `IdentityService` xoá cache trạng thái khi `BanUser` (khoá VÀ mở khoá) và khi đăng nhập thành công (email/mật khẩu, Google, đăng ký) — `IMemoryCache` được thêm vào constructor dưới dạng tham số tuỳ chọn nên test cũ không bị ảnh hưởng. Thêm unit test `Invalidate_ReloadsStatus_AfterBanAndUnban`.
- **N10 — Đổi mật khẩu trùng mật khẩu hiện tại**: `ChangePasswordAsync` trả lỗi mới `ACCOUNT_NEW_PASSWORD_SAME_AS_CURRENT` (mật khẩu hiện tại sai vẫn trả `ACCOUNT_WRONG_PASSWORD`).


### Added — Media cho câu hỏi (ảnh/video) + kiểm duyệt
- **Upload media** `POST /api/Media/Upload` (multipart `file`) và `GET /api/Media/Permissions`.
  - Ảnh được service `media-ai` chuyển sang **JPEG**, thu nhỏ vừa **1920×1080** nếu lớn hơn (không phóng to), xoá metadata.
  - Video được transcode sang **MP4 H.264 ≤720p, `+faststart`** kèm ảnh poster.
  - File lưu trên **MinIO** (bucket private). Kích thước tối đa: ảnh 15MB, video 200MB / 10 phút (cấu hình `Media__*`).
- **Presigned URL ngắn hạn (AWS SigV4)**: `S3PresignedUrlSigner` ký URL cục bộ.
  - Thời hạn: ảnh 15 phút, video 120 phút, để Range request không đứt khi đang xem.
  - URL chỉ xuất hiện trong response của các API đã kiểm tra quyền xem câu hỏi, nên quyền xem media đi theo quyền xem câu hỏi.
  - Thời điểm ký được làm tròn theo cửa sổ 5 phút để URL ổn định, giúp trình duyệt cache được.
- **Gắn media vào câu hỏi**: `CreateUpdateQuestionDto.mediaId`; response có `media { id, type, url, thumbnailUrl, expiresAt }`.
  - Áp dụng cho: question set, test template, test (create/update), attempt và review.
  - `ResolveQuestionMediaAsync` chỉ cho gắn media mình sở hữu, hoặc media nằm trong câu hỏi mình có quyền xem (trường hợp copy câu hỏi). Điều này chặn việc dùng `mediaId` của người khác để tự sinh URL mới.
- **Phân quyền theo gói**: `Plan.CanUploadImage`, `Plan.CanUploadVideo`.
  - Có trong API tạo/sửa/xem gói (Admin).
  - Seed mặc định: *AIQ Plus* được upload ảnh; *AIQ Pro* được upload ảnh và video.
  - Không bị ảnh hưởng bởi `PlanSettings:FreeAccess`.
- **Kiểm duyệt ảnh sau upload** (`ModerationService`, Hangfire):
  - User đăng câu hỏi bình thường. Ngay sau upload sẽ có job kiểm duyệt bằng NudeNet và `jaranohaal/vit-base-violence-detection`.
  - Job `media-moderation-sweep` (5 phút/lần) quét lại các ảnh còn Pending, có retry (tối đa 5 lần, sau đó đánh dấu Failed).
  - Khi ảnh vi phạm:
    - Xoá file trên MinIO.
    - Soft-delete **mọi câu hỏi dùng ảnh** (kể cả bản copy trong test/test template), gỡ khỏi test version và cập nhật lại `QuestionCount`.
    - Ghi một **vi phạm (strike)** cho người upload và gửi email cảnh báo.
- **Strike & auto-ban** (tương tự YouTube):
  - Mỗi vi phạm hết hiệu lực sau **90 ngày**.
  - Job `violation-daily-review` (hằng ngày 02:00 UTC) gỡ dần các vi phạm hết hạn.
  - Có **≥3 vi phạm còn hiệu lực** thì tài khoản **tự động bị ban**, lưu lý do và gửi email.
- **Lý do ban hiển thị khi đăng nhập**: `UserAccount.BanReason` và `User.BanReason/BannedAt`.
  - Login và Google login trả `errors.ACCOUNT_BANNED = ["<lý do>"]`.
  - Admin ban thủ công (`PATCH Users/{id}/Ban`) giờ lưu `message` làm lý do.
- Entity mới `Media` và `UserViolation`, kèm migration `MediaModerationAndFixes`.
- Hook chỉ dùng khi test: `Moderation__TestViolationFilePrefix`. File có tên bắt đầu bằng tiền tố này bị coi là vi phạm, để test luồng strike/ban mà không cần nội dung xấu thật. Mặc định tắt.

### Changed
- **Auth không dùng HttpOnly cookie nữa**:
  - Login, Google login và refresh trả token trong body.
  - Client gửi `Authorization: Bearer <accessToken>`.
  - `RefreshToken` nhận `{accessToken, refreshToken}`, `RevokeToken` nhận `{refreshToken}` trong body.
  - JWT chỉ đọc từ header.
- `RUN_MIGRATIONS=true` cho phép tự migrate và seed khi chạy Production.
- Thêm `PlanSettings:FreeAccess`: mở khoá learn, tạo test và copy câu hỏi khi chưa có cổng thanh toán.
- Thiếu credential AI (Gemini/Google) thì API AI trả 400 `GENERATE_CONTENT_FAILED` thay vì crash khi resolve service.
- Seed bản ghi `SystemSetting` mặc định (trang admin system-settings trước đây báo `SYSTEM_SETTING_NOT_FOUND`).
- Cột điểm `Attempt`, `AttemptQuestion`, `TestGrade`: `numeric(5,2)` → `numeric(9,2)`. Bài có tổng điểm ≥1000 trước đây lỗi khi nộp.
- Validator điểm câu hỏi: tối đa `999`, khớp với cột `numeric(5,2)`. Trước đây cho phép 1000 nhưng lưu lỗi.
- NuGet audit warning (NU1901–NU1904) không còn chặn build. Còn tồn tại: AutoMapper 13.0.1 có advisory, cần nâng cấp.

### Fixed
- **Chấm điểm**:
  - Trắc nghiệm (Partial): ID trùng làm nhân điểm (`[A,A,A]`), điểm có thể vượt điểm tối đa. Nay khử trùng, bỏ ID lạ và giới hạn trong `[0, score]`.
  - Ghép cặp: gửi cặp trùng hoặc gửi mọi tổ hợp vẫn được điểm tối đa (kể cả AllOrNothing). Nay mỗi item trái chỉ tính một cặp.
  - Trả lời ngắn: không còn phân biệt hoa/thường và khoảng trắng thừa.
  - Dữ liệu trả lời `null`, `questionId` trùng hoặc `type` không khớp không còn gây 500. Server lưu theo loại câu hỏi thật.
- **Review bài làm**: hiển thị điểm tổng (`TestGrade`) thay vì điểm của chính attempt đó.
- **HighestScore**: điểm tổng không bao giờ được cập nhật, vì query trả về chính attempt đang tracked.
- **Nộp bài quá giờ**: trước đây chỉ dựa vào job auto-submit.
  - Nay chặn nộp sau `TimeStart + TimeLimit + 30s`.
  - Attempt "đang làm" mà đã quá giờ được chốt lại khi Start.
  - Đồng hồ `TimeRemaining` không vượt quá giờ đóng test.
- **Đáp án lộ khi còn lượt làm**: học viên chỉ thấy đáp án đúng trong review khi đã hết lượt hoặc test đã đóng.
- **Bản ghi trùng do autosave song song**:
  - Thêm unique index `AttemptQuestions(AttemptId, QuestionId)` và `TestGrades(UserId, TestId)`.
  - Start và Review chịu được dữ liệu trùng cũ (không còn `ToDictionary` duplicate key → 500).
- **Copy câu hỏi vào test/template**: so sánh ShortText luôn trả "giống" (`!= null ||`), nên sửa đáp án bị bỏ qua và có thể NullReference. Nay cũng so sánh `Type` và `MediaId`.
- **UpdateTest đổi số bản xáo trộn (NumberOfShuffles)**:
  - Tăng số bản: tạo sai số version (`Range(count+1, n+1)`), và version mới còn chứa câu vừa xoá.
  - Giảm số bản: câu mới bị gắn vào chính các version đang bị xoá.
- **Folder**: user chỉ có quyền ViewOnly có thể thêm template vào folder để share lại. Nay yêu cầu Owner/Editable.
- **Share folder**: `userId` không tồn tại gây lỗi FK (500). Nay trả `USER_NOTFOUND`.
- **Chia cho 0** trong lịch sử làm bài và kết quả lớp khi tổng điểm test = 0.
- `BuyPlan` mua được cả gói đã bị admin tắt (`IsActive = false`).
- Xoá dòng `Console.WriteLine(JwtSettings.SecretKey)`, vốn ghi secret ra log.
- **Đổi mật khẩu sai mật khẩu hiện tại** (`POST /api/Authentication/ChangePassword`): trả `COMMON_SERVER_INTERNAL_ERROR` do so sánh sai mã lỗi Identity (đã đổi sang `IDENTITY_PASSWORD_MISMATCH` qua `CustomIdentityErrorDescriber`). Nay trả `ACCOUNT_WRONG_PASSWORD`.
- **User bị khoá/xoá vẫn dùng được access token còn hạn**: thêm `UserStatusMiddleware` (sau `UseAuthentication`) kiểm tra `IsBanned`/`IsDeleted` qua `UserStatusService` (cache `IMemoryCache` 30 giây). Bị khoá trả HTTP 401 `ACCOUNT_BANNED` kèm lý do, bị xoá/không tồn tại trả 401 `COMMON_UNAUTHORIZED`. `BanUser` xoá toàn bộ refresh token của user bị khoá (`RefreshToken` vốn đã chặn user bị khoá). Có thể mất tối đa 30 giây để hiệu lực do cache.
- **System Settings nhận giá trị không hợp lệ**: `CreateSystemSettingCommand` yêu cầu chi phí input/output và max token >= 1 (phí hệ thống cố định >= 0); giữ trần hiện có. Ghi system settings và tạo/sửa/xoá gói (`CreateUpdatePlanCommand`, `DeletePlanCommand`) nay chỉ Administrator (trước đây Moderator cũng ghi được); đọc vẫn cho Moderator.
- **Mật khẩu**: Register/Reset/Change/SetPassword dùng chung rule `MustBeValidPassword` (tối thiểu 8 ký tự, có chữ cái và chữ số) thay cho `MinimumLength(6)`. `IdentityOptions.Password.RequiredLength` giữ nguyên 2 vì seed dev dùng mật khẩu ngắn.
- **Banned không có lý do**: login/Google login trả `ACCOUNT_BANNED` với lý do rỗng thay vì chuỗi tiếng Việt cố định để frontend hiển thị bản dịch mặc định. Lý do auto-ban giữ nguyên.
- **Quên mật khẩu lộ việc email có tồn tại**: `RequestPasswordReset` trả thành công im lặng khi email không tồn tại hoặc đã bị xoá (chỉ gửi mail khi có tài khoản, giữ nguyên rate-limit); `ResetPassword` với email lạ trả `ACCOUNT_INVALID_RESET_CODE` thay vì `ACCOUNT_NOTFOUND`.
- **Nạp tiền QR**: `GetQrCodeQuery` cho phép số tiền đúng bằng 5000 (>= 5000), thống nhất với frontend.
- **Danh sách bộ câu hỏi công khai lộ email chủ sở hữu**: `QuestionSetForListResponseDto.CreateBy` che email (`a***@domain`) khi FullName đang là email (mặc định lúc đăng ký), qua `DisplayNameHelper.MaskIfEmail`.
- `GET /api/Plan/CurrentPlan` trả danh sách gói còn hạn sắp theo ngày hết hạn giảm dần (phần tử đầu là gói hiện tại).

### Sửa lỗi (QA đợt 2)
- **Thứ tự câu hỏi/đáp án không được giữ sau khi lưu**: thêm `Question.Order` (gán theo index mảng gửi lên khi tạo/cập nhật question set và template); mọi truy vấn chi tiết/edit/copy/learn/test template/test version sắp xếp theo `Order`, rồi `Created`, `Id`. Item JSON có thêm `Position` (thứ tự tác giả); `ShuffleOrder` chỉ dùng khi giao đề (learn/practice/attempt). Dữ liệu cũ (không có `Position`) tự rơi về thứ tự mảng.
- **Practice test 500** khi `numberOfQuestion` vượt số câu có sẵn: `GetTestFromQuestionSetQuery` clamp theo số câu còn lại, bỏ câu đã xoá, không bao giờ ném lỗi; `QuestionSet/{id}/Types` trả thêm `count` mỗi loại (chỉ tính câu chưa xoá).
- **Import .xlsx hỏng** trả 400 `INVALID_FILE_FORMAT` thay vì 500 (`FileService`).
- **Thứ tự danh sách thư viện/tìm kiếm công khai** có tiebreaker `Created` giảm dần rồi `Id` để ổn định.
- **Folder**: không cho tạo folder trùng tên (không phân biệt hoa thường) cùng chủ sở hữu (`FOLDER_ALREADY_EXISTS`), trim tên, chặn tên toàn khoảng trắng khi tạo/sửa.
- **Test template**: `PATCH TestTemplate/{id}` giờ lưu `Description`.
- **Validator câu hỏi**: trắc nghiệm không được có đáp án trùng nội dung (không phân biệt hoa thường, đã trim).
- Test đơn vị mới: `tests/Application.UnitTests/Questions/QuestionOrderingTests.cs`.

### Sửa lỗi (QA đợt 3: lớp/bài kiểm tra)
- **Lịch kiểm tra lệch ngày (UTC+7)**: `GetTestScheduleQuery` trả thêm `TimeStart`/`TimeFinish` thật (`DateTimeOffset`) cho từng bài; khoảng lọc tháng mở rộng ±1 ngày (UTC) để không sót bài sát biên tháng; frontend tự gom/lọc theo ngày địa phương. Nhóm `date` của server vẫn giữ (theo UTC) nên API tương thích ngược.
- **Lịch rỗng với chủ lớp/giáo viên**: schedule giờ gồm cả lớp mà user là `Owner`/`Teacher` (trước chỉ `Student`); loại bỏ test/lớp đã xoá.
- **`UpdateTestCommand` đếm sai `QuestionCount`** (trừ `DeleteQuestionIds` hai lần): đếm theo số câu thực tế của version gốc sau cập nhật.
- **Thứ tự câu hỏi của test không được giữ**: `CreateTestCommand` không còn xáo version gốc (No = 0, trang sửa test đọc version này); `UpdateTestCommand` đặt lại `Order` của version gốc theo đúng thứ tự client gửi (câu được sửa không bị đẩy xuống cuối).
- **`GetReviewTestQuery`** từ chối (`TEST_NOT_FOUND`) khi test hoặc lớp đã bị xoá.
- **`SearchTestInClassQuery`** trả thêm `TimeFinish`, `MaxAttempt`, `UserAttemptCount`, `HasInProgressAttempt` của user hiện tại để frontend ẩn nút làm bài khi hết lượt.
- Test đơn vị: `GetTestScheduleQueryTests` (vai trò Student/Teacher/Owner, người ngoài lớp, lớp/test đã xoá, `TimeStart`/`TimeFinish` thật, biên tháng, tháng 12).

### Sửa lỗi (QA vòng 2, đợt 2)
- **M3 – Review lộ đúng/sai khi đáp án bị ẩn**: `GET /Test/{attemptId}/Review` khi `isShowCorrectAnswer = false` trả `Questions[].Score = null` (`ReviewQuestionDto.Score` đổi sang `float?`); điểm tổng và `Status` giữ nguyên (là điểm học viên được quyền biết). Test đơn vị: `ReviewQuestionDtoTests`.
- **L3 – Đổi tên thư mục trùng tên**: `UpdateFolderCommand` kiểm tra trùng tên không phân biệt hoa thường với các thư mục khác của cùng chủ sở hữu (loại trừ chính nó) → `FOLDER_ALREADY_EXISTS`.
- **L2 – Owner/Teacher không được làm bài**: `StartAttemptTestCommand` từ chối (`NOT_FOUND_STUDENT_IN_CLASS`) khi người dùng là Owner/Teacher của lớp (dùng `ITestService.GetRoleUserInTest`); frontend đã ẩn nút Attempt cho các vai trò này.


### Database
- Migration mới `AddQuestionOrder`: thêm cột `Questions.Order` (int, mặc định 0) và backfill xác định bằng `ROW_NUMBER() OVER (PARTITION BY QuestionSetId ORDER BY Created, Id)` (câu của test template: theo `TestTemplateQuestions`). **Cần chạy migration khi deploy.** Thứ tự đáp án của dữ liệu cũ không khôi phục được (đã bị xáo trộn lúc lưu); chỉ dữ liệu lưu sau bản này mới giữ đúng thứ tự.

### Tests
- Thêm `UserStatusServiceTests`, `PasswordRuleTests`, `DisplayNameHelperTests`; cập nhật functional test quên/đặt lại mật khẩu cho email không tồn tại. `Application.UnitTests`: 48/48 pass.
- Thêm unit test `CheckUserAnswerTests` (chấm điểm, chống gian lận) và `S3PresignedUrlSignerTests`. Toàn bộ `Application.UnitTests`: 35/35 pass.

### Deploy
- Bộ file deploy ở `../deploy`: `docker-compose.yml` (postgres, redis, minio, media-ai, backend, nginx), `nginx.conf` và `deploy.sh`.
- nginx proxy `/aiquizz-media/*` sang MinIO, giữ nguyên Host để chữ ký presigned hợp lệ. Chỉ cho GET/HEAD và hỗ trợ Range.
