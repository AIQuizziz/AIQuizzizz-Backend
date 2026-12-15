using System.Data.Common;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.Reviews.Flags;

/// <summary>
/// Nơi duy nhất ghi bảng UserQuestionFlags: dòng chỉ tồn tại khi còn ít nhất một cờ hiệu lực
/// (tạm ngưng, hoãn chưa hết hạn, hoặc leech).
/// </summary>
public static class QuestionFlagWriter
{
    private const string UniqueViolation = "23505";

    /// <summary>Dòng còn cờ hiệu lực tại <paramref name="now"/> (hoãn đã hết hạn coi như không có).</summary>
    public static bool HasActiveFlag(UserQuestionFlag flag, DateTimeOffset now)
    {
        return flag.SuspendedAt != null || flag.BuriedUntil > now || flag.IsLeech;
    }

    /// <summary>
    /// Áp <paramref name="change"/> lên cờ của từng câu (tạo dòng nếu chưa có), xoá dòng không còn cờ hiệu lực rồi lưu.
    /// Đụng độ với request khác (cùng tạo một dòng: trùng khoá 23505; dòng vừa bị xoá: lỗi đồng thời) thì bỏ các dòng
    /// đang theo dõi và làm lại một lần trên dữ liệu mới.
    /// Trả về các dòng còn lại sau thao tác.
    /// </summary>
    public static async Task<List<UserQuestionFlag>> ApplyAsync(IApplicationDbContext context, Guid userId,
        IReadOnlyCollection<Guid> questionIds, Action<UserQuestionFlag> change, DateTimeOffset now, CancellationToken ct)
    {
        List<Guid> ids = questionIds.Distinct().ToList();
        for (int attempt = 0; ; attempt++)
        {
            List<UserQuestionFlag> rows = await context.UserQuestionFlags
                .Where(f => f.UserId == userId && ids.Contains(f.QuestionId))
                .ToListAsync(ct);
            HashSet<Guid> existing = rows.Select(f => f.QuestionId).ToHashSet();
            List<UserQuestionFlag> touched = new List<UserQuestionFlag>(rows);

            List<UserQuestionFlag> kept = new List<UserQuestionFlag>();
            foreach (UserQuestionFlag row in rows)
            {
                change(row);
                if (HasActiveFlag(row, now))
                {
                    kept.Add(row);
                }
                else
                {
                    context.UserQuestionFlags.Remove(row);
                }
            }

            foreach (Guid id in ids.Where(id => !existing.Contains(id)))
            {
                UserQuestionFlag row = new UserQuestionFlag { UserId = userId, QuestionId = id };
                change(row);
                if (HasActiveFlag(row, now))
                {
                    context.UserQuestionFlags.Add(row);
                    touched.Add(row);
                    kept.Add(row);
                }
            }

            try
            {
                await context.SaveChangesAsync(ct);
                return kept;
            }
            catch (DbUpdateException ex) when (attempt == 0
                                                && (ex is DbUpdateConcurrencyException
                                                    || ex.InnerException is DbException { SqlState: UniqueViolation }))
            {
                // Request khác vừa tạo (trùng khoá) hoặc vừa xoá dòng của cùng câu: bỏ phần đang theo dõi, đọc lại và làm lại
                foreach (UserQuestionFlag row in touched)
                {
                    context.UserQuestionFlags.Entry(row).State = EntityState.Detached;
                }
            }
        }
    }
}
