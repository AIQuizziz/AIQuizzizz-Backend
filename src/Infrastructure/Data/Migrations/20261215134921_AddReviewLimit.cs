using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CleanArchitectureBase.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddReviewLimit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReviewLimits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    FolderId = table.Column<Guid>(type: "uuid", nullable: true),
                    QuestionSetId = table.Column<Guid>(type: "uuid", nullable: true),
                    NewCardsPerDay = table.Column<int>(type: "integer", nullable: true),
                    MaxReviewsPerDay = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReviewLimits", x => x.Id);
                    table.CheckConstraint("CK_ReviewLimits_Target", "(\"FolderId\" IS NULL) <> (\"QuestionSetId\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_ReviewLimits_DomainUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "DomainUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ReviewLimits_Folders_FolderId",
                        column: x => x.FolderId,
                        principalTable: "Folders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ReviewLimits_QuestionSets_QuestionSetId",
                        column: x => x.QuestionSetId,
                        principalTable: "QuestionSets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReviewLimits_FolderId",
                table: "ReviewLimits",
                column: "FolderId");

            migrationBuilder.CreateIndex(
                name: "IX_ReviewLimits_QuestionSetId",
                table: "ReviewLimits",
                column: "QuestionSetId");

            migrationBuilder.CreateIndex(
                name: "IX_ReviewLimits_UserId_FolderId",
                table: "ReviewLimits",
                columns: new[] { "UserId", "FolderId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReviewLimits_UserId_QuestionSetId",
                table: "ReviewLimits",
                columns: new[] { "UserId", "QuestionSetId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReviewLimits");
        }
    }
}
