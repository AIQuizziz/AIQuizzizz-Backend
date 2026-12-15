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

public class UserQuestionFlagConfiguration : IEntityTypeConfiguration<UserQuestionFlag>
{
    public void Configure(EntityTypeBuilder<UserQuestionFlag> builder)
    {
        builder.HasKey(x => new { x.UserId, x.QuestionId });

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
        builder.Property(x => x.LeechThreshold).HasDefaultValue(UserReviewSetting.DefaultLeechThreshold);
        builder.Property(x => x.LeechAction).HasConversion<int>().HasDefaultValue(LeechAction.TagOnly);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class ReviewLimitConfiguration : IEntityTypeConfiguration<ReviewLimit>
{
    public void Configure(EntityTypeBuilder<ReviewLimit> builder)
    {
        builder.ToTable("ReviewLimits", t => t.HasCheckConstraint(
            "CK_ReviewLimits_Target",
            "(\"FolderId\" IS NULL) <> (\"QuestionSetId\" IS NULL)"));

        builder.HasKey(x => x.Id);
        // Npgsql coi NULL khác nhau nên hai index unique độc lập không đụng nhau.
        builder.HasIndex(x => new { x.UserId, x.FolderId }).IsUnique();
        builder.HasIndex(x => new { x.UserId, x.QuestionSetId }).IsUnique();

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.Folder)
            .WithMany()
            .HasForeignKey(x => x.FolderId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.QuestionSet)
            .WithMany()
            .HasForeignKey(x => x.QuestionSetId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
