using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VKeeper.Infraestrutura.Persistencia.Migracoes
{
    /// <inheritdoc />
    public partial class AddNoteCollaborators : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "NoteCollaborators",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    InvitedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    NormalizedEmail = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    InvitationToken = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    AcceptedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NoteCollaborators", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NoteCollaborators_AspNetUsers_InvitedByUserId",
                        column: x => x.InvitedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_NoteCollaborators_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_NoteCollaborators_Notes_NoteId",
                        column: x => x.NoteId,
                        principalTable: "Notes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_NoteCollaborators_InvitedByUserId",
                table: "NoteCollaborators",
                column: "InvitedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_NoteCollaborators_NormalizedEmail_Pending",
                table: "NoteCollaborators",
                column: "NormalizedEmail",
                filter: "[UserId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_NoteCollaborators_UserId_NoteId",
                table: "NoteCollaborators",
                columns: new[] { "UserId", "NoteId" },
                filter: "[UserId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_NoteCollaborators_InvitationToken",
                table: "NoteCollaborators",
                column: "InvitationToken",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_NoteCollaborators_NoteId_NormalizedEmail",
                table: "NoteCollaborators",
                columns: new[] { "NoteId", "NormalizedEmail" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "NoteCollaborators");
        }
    }
}
