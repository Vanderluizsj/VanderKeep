using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VKeeper.Infraestrutura.Persistencia.Migracoes
{
    /// <inheritdoc />
    public partial class AddNoteAppearance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BackgroundPattern",
                table: "Notes",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Color",
                table: "Notes",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BackgroundPattern",
                table: "Notes");

            migrationBuilder.DropColumn(
                name: "Color",
                table: "Notes");
        }
    }
}
