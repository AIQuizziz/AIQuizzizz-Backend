using CleanArchitectureBase.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CleanArchitectureBase.Infrastructure.Data.Configurations;

public class UserQuestionReviewConfiguration : IEntityTypeConfiguration<UserQuestionReview>
{
    public void Configure(EntityTypeBuilder<UserQuestionReview> builder)
    {
        builder.HasKey(x => new { x.UserId, x.QuestionId });
        builder.HasIndex(x => new { x.UserId, x.Due });

        builder.Property(x => x.State).HasConversion<string>().HasMaxLength(20);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.Question)
            .WithMany()
            .HasForeignKey(x => x.QuestionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class ReviewLogConfiguration : IEntityTypeConfiguration<ReviewLog>
{
    public void Configure(EntityTypeBuilder<ReviewLog> builder)
    {
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.UserId, x.ClientReviewId }).IsUnique();
        builder.HasIndex(x => new { x.UserId, x.ReviewedAt });

        builder.Property(x => x.StateBefore).HasConversion<string>().HasMaxLength(20);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Question>()
            .WithMany()
            .HasForeignKey(x => x.QuestionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class UserReviewSettingConfiguration : IEntityTypeConfiguration<UserReviewSetting>
{
    public void Configure(EntityTypeBuilder<UserReviewSetting> builder)
    {
        builder.HasKey(x => x.UserId);
        builder.Property(x => x.TimeZone).IsRequired().HasMaxLength(64);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
