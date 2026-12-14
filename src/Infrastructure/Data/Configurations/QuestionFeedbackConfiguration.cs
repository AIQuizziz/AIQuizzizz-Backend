using CleanArchitectureBase.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CleanArchitectureBase.Infrastructure.Data.Configurations;

public class QuestionFeedbackConfiguration : IEntityTypeConfiguration<QuestionFeedback>
{
    public void Configure(EntityTypeBuilder<QuestionFeedback> builder)
    {
        builder.HasKey(x => x.Id);
        // Mỗi người một đánh giá cho mỗi câu
        builder.HasIndex(x => new { x.QuestionId, x.UserId }).IsUnique();

        // Mảng chữ để đọc thẳng bằng SQL (Npgsql)
        builder.Property(x => x.Reasons).HasColumnType("text[]");
        builder.Property(x => x.Note).HasMaxLength(1000);

        builder.HasOne(x => x.Question)
            .WithMany()
            .HasForeignKey(x => x.QuestionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
